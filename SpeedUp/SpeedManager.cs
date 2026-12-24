using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Party;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace SpeedUp;

/// <summary>
/// 通过 Hook 游戏内的“状态移速倍率”计算函数来加速玩家移动，不写入游戏内存。
/// 平时不加速（Hook 系数为 1）；只有按住热键（或开启“不按键也加速”）、且附近没有其他玩家时才把系数设为配置倍率，
/// 松开热键（或取消常驻加速）或检测到附近有其他玩家时立即把系数归 1。
/// “其他玩家”默认包含所有玩家（包括小队队员），只有白名单里的角色不算；开启“忽略小队队员”后小队成员也不算。
/// 基础速度字段只用于界面读取显示（如坐骑会更高），不再被写入，因此坐骑、状态等其他倍率自然保留。
/// Hook 签名与游戏版本相关：AFTER GAME PATCHES THE SIGNATURE MUST BE UPDATED.
/// </summary>
public sealed unsafe class SpeedManager : IDisposable
{
    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly IClientState clientState;
    private readonly IDataManager dataManager;
    private readonly IObjectTable objectTable;
    private readonly IPartyList partyList;
    private readonly IKeyState keyState;
    private readonly SpeedHook speedHook;

    private IntPtr moduleBase;
    private int moduleSize;
    private bool available;

    private bool applied;
    private float lastKnownValue;
    private uint lastTerritoryId = uint.MaxValue;
    private bool warnedInvalid;
    private bool warnedNearbyCheck;
    private bool warnedPartyCheck;
    private bool warnedTerritoryCheck;
    private IReadOnlyList<NearbyPlayerInfo> nearbyPlayers = Array.Empty<NearbyPlayerInfo>();

    public SpeedManager(Configuration config, IGameInteropProvider gameInteropProvider, IClientState clientState, IDataManager dataManager, IObjectTable objectTable, IPartyList partyList, IKeyState keyState, IPluginLog log)
    {
        this.config = config;
        this.clientState = clientState;
        this.dataManager = dataManager;
        this.objectTable = objectTable;
        this.partyList = partyList;
        this.keyState = keyState;
        this.log = log;
        this.EffectiveMultiplier = config.Multiplier;
        this.speedHook = new SpeedHook(gameInteropProvider, log);
        ResolveModule();
    }

    public bool Available => this.available;
    public bool Applied => this.applied;
    public IntPtr Address => this.available ? this.moduleBase + this.config.Offset : IntPtr.Zero;
    public float LastKnownValue => this.lastKnownValue;

    /// <summary>移速 Hook 是否安装成功（失败时不会加速）。</summary>
    public bool HookAvailable => this.speedHook.Available;

    /// <summary>被 Hook 的游戏函数地址。</summary>
    public IntPtr HookAddress => this.speedHook.Address;

    /// <summary>加速热键当前是否处于按住状态。</summary>
    public bool HotkeyHeld { get; private set; }

    /// <summary>检测半径内是否存在其他玩家（不论是否开启附近暂停）。</summary>
    public bool NearbyPlayerDetected { get; private set; }

    /// <summary>最近的其他玩家距离（米）；-1 表示没有检测到其他玩家或未登录。</summary>
    public float NearestPlayerDistance { get; private set; } = -1f;

    /// <summary>
    /// 检测半径内除自己以外的所有玩家快照（按距离由近到远排序，包含白名单里的玩家和
    /// 已忽略的小队队员），供白名单界面选择。每次 Update 刷新；未登录时为空。
    /// </summary>
    public IReadOnlyList<NearbyPlayerInfo> NearbyPlayers => this.nearbyPlayers;

    /// <summary>当前地图 ID（未登录时为 0）。</summary>
    public uint CurrentTerritoryId { get; private set; }

    /// <summary>当前地图中文名（读取不到时为空字符串）。</summary>
    public string CurrentTerritoryName { get; private set; } = string.Empty;

    /// <summary>当前地图的 TerritoryIntendedUse（读取不到时为 null）。</summary>
    public uint? CurrentTerritoryIntendedUse { get; private set; }

    /// <summary>当前地图是否标记为 PvP 区域。</summary>
    public bool CurrentTerritoryIsPvp { get; private set; }

    /// <summary>当前地图的分类名称（大世界野外/主城/住宅区/特殊探索区/金碟/PvP/其他地图）。</summary>
    public string CurrentTerritoryCategory => TerritorySpeedPolicy.GetCategoryLabel(this.CurrentTerritoryIntendedUse, this.CurrentTerritoryIsPvp);

    /// <summary>当前地图是否属于大世界野外（TerritoryIntendedUse = 1 且非 PvP）。</summary>
    public bool IsOpenWorldTerritory => TerritorySpeedPolicy.IsOpenWorld(this.CurrentTerritoryIntendedUse, this.CurrentTerritoryIsPvp);

    /// <summary>当前地图命中的限速规则（未命中为 None）。</summary>
    public SpeedLimitReason MatchedLimitReason { get; private set; }

    /// <summary>当前是否正在因地图限速规则而压低倍率。</summary>
    public bool TerritorySpeedLimited { get; private set; }

    /// <summary>当前地图实际生效的加速倍率。</summary>
    public float EffectiveMultiplier { get; private set; }

    /// <summary>
    /// 游戏当前基础速度（只读，仅用于界面显示）；读不到有效值时回退显示 6.0。
    /// </summary>
    public float BaseSpeed => IsValidBaseSpeed(this.lastKnownValue) ? this.lastKnownValue : 6.0f;

    /// <summary>开启加速后的预计速度 = 基础速度 × 实际生效倍率（由 Hook 在游戏移速倍率上再乘）。</summary>
    public float BoostSpeed => this.BaseSpeed * this.EffectiveMultiplier;

    private static bool IsValidBaseSpeed(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0.05f && value <= 200.0f;
    }

    private void ResolveModule()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var module = process.MainModule;
            if (module == null)
            {
                this.log.Warning("[SpeedUp] 无法获取游戏主模块。");
                return;
            }

            this.moduleBase = module.BaseAddress;
            this.moduleSize = module.ModuleMemorySize;
            this.available = true;
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "[SpeedUp] 解析游戏主模块失败");
        }
    }

    public void Update()
    {
        var loggedIn = this.clientState.IsLoggedIn;
        var localPlayer = loggedIn ? this.objectTable.LocalPlayer : null;

        this.RefreshTerritory(loggedIn);
        var effectiveMultiplier = TerritorySpeedPolicy.ResolveMultiplier(
            this.config,
            this.CurrentTerritoryId,
            this.CurrentTerritoryIntendedUse,
            this.CurrentTerritoryIsPvp,
            out var matchedReason,
            out var speedLimited);
        this.EffectiveMultiplier = effectiveMultiplier;
        this.MatchedLimitReason = matchedReason;
        this.TerritorySpeedLimited = speedLimited;

        var hotkeyHeld = false;
        if (loggedIn && this.config.HotkeyKey != 0)
        {
            try
            {
                hotkeyHeld = this.keyState[(VirtualKey)this.config.HotkeyKey];
            }
            catch (Exception ex)
            {
                this.log.Debug($"[SpeedUp] 读取热键状态失败: {ex.Message}");
            }
        }

        this.HotkeyHeld = hotkeyHeld;

        if (localPlayer != null)
        {
            this.RefreshNearbyPlayers(localPlayer);
        }
        else
        {
            this.nearbyPlayers = Array.Empty<NearbyPlayerInfo>();
            this.NearbyPlayerDetected = false;
            this.NearestPlayerDistance = -1f;
        }

        // 两种触发方式：按住热键，或开启“不按键也加速”（常驻加速）。
        // 之后的附近玩家检测、检测半径、白名单/小队忽略、倍率等逻辑完全共用。
        var boostRequested = this.config.BoostWithoutKey || hotkeyHeld;

        var shouldBoost = this.config.Enabled &&
                          loggedIn &&
                          localPlayer != null &&
                          boostRequested &&
                          !(this.config.PauseNearPlayers && this.NearbyPlayerDetected);

        // 只有 Hook 安装成功、且实际生效倍率确实不是 1x 才算“加速中”。
        var active = shouldBoost &&
                     this.speedHook.Available &&
                     Math.Abs(effectiveMultiplier - 1f) > 0.0001f;

        this.speedHook.SetFactor(active ? effectiveMultiplier : 1f);
        this.applied = active;

        // 基础速度字段只用于界面显示（上下坐骑、状态变化等），不再写入。
        this.RefreshKnownValue();
    }

    private void RefreshTerritory(bool loggedIn)
    {
        var territoryId = loggedIn ? this.clientState.TerritoryType : 0u;
        if (territoryId == this.lastTerritoryId)
        {
            return;
        }

        this.lastTerritoryId = territoryId;
        this.CurrentTerritoryId = territoryId;
        this.CurrentTerritoryName = string.Empty;
        this.CurrentTerritoryIntendedUse = null;
        this.CurrentTerritoryIsPvp = false;

        if (territoryId == 0)
        {
            return;
        }

        try
        {
            var sheet = this.dataManager.GetExcelSheet<TerritoryType>();
            if (sheet != null && sheet.TryGetRow(territoryId, out var row))
            {
                this.CurrentTerritoryName = row.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty;
                this.CurrentTerritoryIntendedUse = row.TerritoryIntendedUse.RowId;
                this.CurrentTerritoryIsPvp = row.IsPvpZone;
            }
        }
        catch (Exception ex)
        {
            if (!this.warnedTerritoryCheck)
            {
                this.warnedTerritoryCheck = true;
                this.log.Warning(ex, $"[SpeedUp] 读取地图 {territoryId} 信息失败");
            }
        }
    }

    public bool IsCurrentTerritoryCustomLimited()
    {
        return TerritorySpeedPolicy.IsCustomLimited(this.config, this.CurrentTerritoryId);
    }

    public bool SetCurrentTerritoryCustomLimited(bool limited)
    {
        var territoryId = this.CurrentTerritoryId;
        if (territoryId == 0)
        {
            return false;
        }

        this.config.CustomLimitedTerritories ??= new List<LimitedTerritoryEntry>();

        if (limited)
        {
            foreach (var existing in this.config.CustomLimitedTerritories)
            {
                if (existing != null && existing.TerritoryId == territoryId)
                {
                    if (string.IsNullOrEmpty(existing.Name) && !string.IsNullOrEmpty(this.CurrentTerritoryName))
                    {
                        existing.Name = this.CurrentTerritoryName;
                        return true;
                    }

                    return false;
                }
            }

            this.config.CustomLimitedTerritories.Add(new LimitedTerritoryEntry
            {
                TerritoryId = territoryId,
                Name = this.CurrentTerritoryName,
            });
            return true;
        }

        var removed = this.config.CustomLimitedTerritories.RemoveAll(e => e == null || e.TerritoryId == territoryId);
        return removed > 0;
    }

    public bool RemoveCustomLimitedTerritory(LimitedTerritoryEntry entry)
    {
        return entry != null &&
               this.config.CustomLimitedTerritories != null &&
               this.config.CustomLimitedTerritories.Remove(entry);
    }

    private void RefreshKnownValue()
    {
        if (!this.available || !this.clientState.IsLoggedIn)
        {
            return;
        }

        if (!this.TryValidateOffset(out var address))
        {
            return;
        }

        try
        {
            var current = *(float*)address;
            this.lastKnownValue = current;
        }
        catch
        {
            // 读取失败时保留上一次的已知值。
        }
    }

    /// <summary>
    /// 扫描检测半径内的玩家：刷新界面用的 NearbyPlayers 快照，并计算
    /// NearbyPlayerDetected / NearestPlayerDistance（只统计未被忽略的“其他玩家”）。
    /// 白名单里的玩家不算其他玩家；只有 config.IgnorePartyMembers 开启时小队队员才不算。
    /// </summary>
    private void RefreshNearbyPlayers(IPlayerCharacter localPlayer)
    {
        try
        {
            var origin = localPlayer.Position;
            var radius = Math.Clamp(this.config.PlayerCheckRadius, 0.5f, 200f);
            var radiusSq = radius * radius;
            var localId = localPlayer.GameObjectId;
            var localEntityId = localPlayer.EntityId;
            var ignoreParty = this.config.IgnorePartyMembers;
            var partyEntityIds = this.GetPartyEntityIds();
            var nearby = new List<NearbyPlayerInfo>();
            var minSq = float.MaxValue;
            var found = false;

            foreach (var player in this.objectTable.PlayerObjects)
            {
                // PlayerObjects 的元素是玩家角色；HomeWorld 只在 IPlayerCharacter 上公开。
                if (player is not IPlayerCharacter character)
                {
                    continue;
                }

                try
                {
                    if (character.GameObjectId == localId || character.EntityId == localEntityId)
                    {
                        continue;
                    }

                    var contentId = ReadContentId(character);
                    var name = ReadPlayerName(character);
                    ReadHomeWorld(character, out var homeWorldId, out var homeWorldName);
                    var isPartyMember = partyEntityIds.Contains(character.EntityId);
                    var isWhitelisted = this.IsWhitelisted(contentId, name, homeWorldId);

                    var distSq = Vector3.DistanceSquared(character.Position, origin);

                    // 自身周围的人：半径内的全部其他玩家（包括白名单和小队队员），供白名单界面选择。
                    if (distSq <= radiusSq)
                    {
                        nearby.Add(new NearbyPlayerInfo
                        {
                            Name = name,
                            HomeWorldId = homeWorldId,
                            HomeWorldName = homeWorldName,
                            ContentId = contentId,
                            Distance = MathF.Sqrt(distSq),
                            IsPartyMember = isPartyMember,
                            IsWhitelisted = isWhitelisted,
                        });
                    }

                    // 白名单里的玩家不算“其他玩家”；小队队员只有在开启“忽略小队队员”时才算被忽略。
                    if (isWhitelisted || (ignoreParty && isPartyMember))
                    {
                        continue;
                    }

                    if (distSq < minSq)
                    {
                        minSq = distSq;
                    }

                    if (distSq <= radiusSq)
                    {
                        found = true;
                    }
                }
                catch
                {
                    // 对象在遍历途中失效，忽略该对象。
                }
            }

            nearby.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
            this.nearbyPlayers = nearby;
            this.NearbyPlayerDetected = found;
            this.NearestPlayerDistance = minSq < float.MaxValue ? MathF.Sqrt(minSq) : -1f;
        }
        catch (Exception ex)
        {
            this.nearbyPlayers = Array.Empty<NearbyPlayerInfo>();
            this.NearbyPlayerDetected = true;
            this.NearestPlayerDistance = -1f;

            if (!this.warnedNearbyCheck)
            {
                this.warnedNearbyCheck = true;
                this.log.Warning(ex, "[SpeedUp] 扫描附近玩家失败，加速期间将保守地按“附近有玩家”处理");
            }
        }
    }

    private static ulong ReadContentId(IPlayerCharacter player)
    {
        try
        {
            var address = player.Address;
            if (address == IntPtr.Zero)
            {
                return 0;
            }

            // Dalamud 的 IPlayerCharacter 没有公开 ContentId；角色结构中它是全局唯一的角色编号。
            return ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)address)->ContentId;
        }
        catch
        {
            return 0;
        }
    }

    private static string ReadPlayerName(IPlayerCharacter player)
    {
        try
        {
            return player.Name?.TextValue ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static void ReadHomeWorld(IPlayerCharacter player, out uint homeWorldId, out string homeWorldName)
    {
        homeWorldId = 0;
        homeWorldName = string.Empty;

        try
        {
            var homeWorld = player.HomeWorld;
            if (!homeWorld.IsValid)
            {
                return;
            }

            homeWorldId = homeWorld.RowId;
            if (homeWorld.IsValid)
            {
                homeWorldName = homeWorld.Value.Name.ToString() ?? string.Empty;
            }
        }
        catch
        {
            // 玩家对象失效或 Excel 数据尚未就绪时忽略服务器信息。
        }
    }

    /// <summary>该玩家是否在白名单中（按 ContentId 匹配，缺失时回退名字 + 服务器）。</summary>
    public bool IsWhitelisted(ulong contentId, string name, uint homeWorldId)
    {
        var list = this.config.Whitelist;
        if (list == null || list.Count == 0)
        {
            return false;
        }

        foreach (var entry in list)
        {
            if (entry != null && entry.Matches(contentId, name, homeWorldId))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>在配置的白名单中查找与给定玩家对应的条目；找不到返回 null。</summary>
    public WhitelistEntry? FindWhitelistEntry(NearbyPlayerInfo player)
    {
        if (player == null)
        {
            return null;
        }

        var list = this.config.Whitelist;
        if (list == null)
        {
            return null;
        }

        foreach (var entry in list)
        {
            if (entry != null && entry.Matches(player.ContentId, player.Name, player.HomeWorldId))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// 把附近的玩家加入白名单（只修改内存中的配置；调用方负责保存配置）。
    /// 已经在名单中时不重复添加，返回 false；添加成功返回 true。
    /// </summary>
    public bool AddToWhitelist(NearbyPlayerInfo player)
    {
        if (player == null || string.IsNullOrEmpty(player.Name))
        {
            return false;
        }

        this.config.Whitelist ??= new List<WhitelistEntry>();

        foreach (var existing in this.config.Whitelist)
        {
            if (existing == null)
            {
                continue;
            }

            if (existing.Matches(player.ContentId, player.Name, player.HomeWorldId))
            {
                // 之前添加时没读到 ContentId，这次读到了就补全，下次保存配置时写入。
                if (existing.ContentId == 0 && player.ContentId != 0)
                {
                    existing.ContentId = player.ContentId;
                }

                return false;
            }
        }

        this.config.Whitelist.Add(new WhitelistEntry
        {
            ContentId = player.ContentId,
            Name = player.Name,
            HomeWorldId = player.HomeWorldId,
            HomeWorldName = player.HomeWorldName,
        });
        return true;
    }

    /// <summary>从白名单中移除指定条目（只修改内存中的配置；调用方负责保存配置）。</summary>
    public bool RemoveFromWhitelist(WhitelistEntry entry)
    {
        return entry != null &&
               this.config.Whitelist != null &&
               this.config.Whitelist.Remove(entry);
    }

    /// <summary>
    /// 返回自己小队所有成员的 EntityId 集合（与 IGameObject.EntityId 对应），用于判断小队成员
    /// 以及是否忽略他们；未在队伍中时返回空集合。获取失败时返回空集合（保守地按普通“其他玩家”处理）。
    /// </summary>
    private HashSet<uint> GetPartyEntityIds()
    {
        var ids = new HashSet<uint>();

        try
        {
            var count = this.partyList.Length;
            for (var i = 0; i < count; i++)
            {
                var member = this.partyList[i];
                if (member == null)
                {
                    continue;
                }

                var entityId = member.EntityId;
                if (entityId != 0)
                {
                    ids.Add(entityId);
                }
            }
        }
        catch (Exception ex)
        {
            if (!this.warnedPartyCheck)
            {
                this.warnedPartyCheck = true;
                this.log.Warning(ex, "[SpeedUp] 读取小队成员失败，本次按普通其他玩家处理");
            }
        }

        return ids;
    }

    /// <summary>
    /// 立即恢复正常速度：把 Hook 系数归 1。不写入任何游戏内存，
    /// 因此不会覆盖游戏自己的基础速度（上下坐骑、状态变化等）。
    /// </summary>
    public void Restore()
    {
        this.speedHook.SetFactor(1f);
        this.applied = false;
    }

    private bool TryValidateOffset(out IntPtr address)
    {
        address = IntPtr.Zero;

        if (this.config.Offset < 0 || (long)this.config.Offset + sizeof(float) > this.moduleSize)
        {
            if (!this.warnedInvalid)
            {
                this.warnedInvalid = true;
                this.log.Warning($"[SpeedUp] 偏移 0x{this.config.Offset:X} 超出游戏模块范围（大小 0x{this.moduleSize:X}），请检查配置。");
            }
            return false;
        }

        address = this.moduleBase + this.config.Offset;
        return true;
    }

    public void Dispose()
    {
        if (this.config.RestoreOnDispose)
        {
            this.Restore();
        }

        this.speedHook.Dispose();
    }
}
