using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Party;
using Dalamud.Plugin.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace SpeedUp;

/// <summary>
/// 通过 Hook 游戏内的“状态移速倍率”计算函数来加速玩家移动，不写入游戏内存。
/// 平时不加速（Hook 系数为 1）；只有按住热键（或开启“不按键也加速”）、且附近没有其他玩家时才把系数设为配置倍率，
/// 松开热键（或取消常驻加速）或检测到附近有其他玩家时立即把系数归 1。
/// 基础速度字段只用于界面读取显示（如坐骑会更高），不再被写入，因此坐骑、状态等其他倍率自然保留。
/// Hook 签名与游戏版本相关：AFTER GAME PATCHES THE SIGNATURE MUST BE UPDATED.
/// </summary>
public sealed unsafe class SpeedManager : IDisposable
{
    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly IPartyList partyList;
    private readonly IKeyState keyState;
    private readonly SpeedHook speedHook;

    private IntPtr moduleBase;
    private int moduleSize;
    private bool available;

    private bool applied;
    private float lastKnownValue;
    private bool warnedInvalid;
    private bool warnedNearbyCheck;
    private bool warnedPartyCheck;

    public SpeedManager(Configuration config, IGameInteropProvider gameInteropProvider, IClientState clientState, IObjectTable objectTable, IPartyList partyList, IKeyState keyState, IPluginLog log)
    {
        this.config = config;
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.partyList = partyList;
        this.keyState = keyState;
        this.log = log;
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
    /// 游戏当前基础速度（只读，仅用于界面显示）；读不到有效值时回退显示 6.0。
    /// </summary>
    public float BaseSpeed => IsValidBaseSpeed(this.lastKnownValue) ? this.lastKnownValue : 6.0f;

    /// <summary>开启加速后的预计速度 = 基础速度 × 倍率（由 Hook 在游戏移速倍率上再乘）。</summary>
    public float BoostSpeed => this.BaseSpeed * this.config.Multiplier;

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
            this.NearbyPlayerDetected = this.HasNearbyPlayer(localPlayer, out var nearest);
            this.NearestPlayerDistance = nearest;
        }
        else
        {
            this.NearbyPlayerDetected = false;
            this.NearestPlayerDistance = -1f;
        }

        // 两种触发方式：按住热键，或开启“不按键也加速”（常驻加速）。
        // 之后的附近玩家检测、检测半径、忽略小队队员、倍率等逻辑完全共用。
        var boostRequested = this.config.BoostWithoutKey || hotkeyHeld;

        var shouldBoost = this.config.Enabled &&
                          loggedIn &&
                          localPlayer != null &&
                          boostRequested &&
                          !(this.config.PauseNearPlayers && this.NearbyPlayerDetected);

        // 只有 Hook 安装成功、且倍率确实不是 1x 才算“加速中”。
        var active = shouldBoost &&
                     this.speedHook.Available &&
                     Math.Abs(this.config.Multiplier - 1f) > 0.0001f;

        this.speedHook.SetFactor(active ? this.config.Multiplier : 1f);
        this.applied = active;

        // 基础速度字段只用于界面显示（上下坐骑、状态变化等），不再写入。
        this.RefreshKnownValue();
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

    private bool HasNearbyPlayer(IPlayerCharacter localPlayer, out float nearest)
    {
        nearest = -1f;

        try
        {
            var origin = localPlayer.Position;
            var radius = Math.Clamp(this.config.PlayerCheckRadius, 0.5f, 200f);
            var radiusSq = radius * radius;
            var localId = localPlayer.GameObjectId;
            var localEntityId = localPlayer.EntityId;
            var partyEntityIds = this.GetPartyEntityIds();
            var minSq = float.MaxValue;
            var found = false;

            foreach (var player in this.objectTable.PlayerObjects)
            {
                if (player == null)
                {
                    continue;
                }

                try
                {
                    if (player.GameObjectId == localId || player.EntityId == localEntityId)
                    {
                        continue;
                    }

                    // 自己的小队队员不算“其他玩家”：跳过，不触发恢复速度。
                    if (partyEntityIds != null && partyEntityIds.Contains(player.EntityId))
                    {
                        continue;
                    }

                    var distSq = Vector3.DistanceSquared(player.Position, origin);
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

            if (minSq < float.MaxValue)
            {
                nearest = MathF.Sqrt(minSq);
            }

            return found;
        }
        catch (Exception ex)
        {
            if (!this.warnedNearbyCheck)
            {
                this.warnedNearbyCheck = true;
                this.log.Warning(ex, "[SpeedUp] 扫描附近玩家失败，加速期间将保守地按“附近有玩家”处理");
            }

            // 扫描失败时保守处理：不加速，避免在有玩家时被看到。
            return true;
        }
    }

    /// <summary>
    /// 返回自己小队所有成员的 EntityId 集合（与 IGameObject.EntityId 对应）；
    /// 未开启忽略小队或未在队伍中时返回空集合。获取失败时返回空集合（保守地按普通“其他玩家”处理）。
    /// </summary>
    private HashSet<uint> GetPartyEntityIds()
    {
        var ids = new HashSet<uint>();
        if (!this.config.IgnorePartyMembers)
        {
            return ids;
        }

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
