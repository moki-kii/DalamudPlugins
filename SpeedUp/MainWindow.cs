using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using System;
using System.Globalization;
using System.Numerics;

namespace SpeedUp;

public sealed class MainWindow : Window
{
    private readonly Configuration config;
    private readonly SpeedManager speedManager;
    private readonly IClientState clientState;
    private readonly IKeyState keyState;
    private readonly Action saveConfig;

    private bool awaitingKey;
    private bool confirmClearWhitelist;
    private bool confirmClearTerritories;
    private string multiplierInput = string.Empty;
    private string openWorldMaxInput = string.Empty;
    private bool editingMultiplierInput;
    private bool editingOpenWorldMaxInput;

    public MainWindow(Configuration config, SpeedManager speedManager, IClientState clientState, IKeyState keyState, Action saveConfig)
        : base("移速插件 SpeedUp###SpeedUpMain")
    {
        this.config = config;
        this.speedManager = speedManager;
        this.clientState = clientState;
        this.keyState = keyState;
        this.saveConfig = saveConfig;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 260),
            MaximumSize = new Vector2(1600, 1200),
        };
        this.Size = new Vector2(480, 640);

        // FirstUseEver：只在首次使用时套用上面的初始尺寸，之后用户拖动调整的尺寸会被保留；
        // 默认的 ImGuiCond.None 会被 ImGui 当成 Always，导致每帧强制改回初始尺寸。
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var enabled = this.config.Enabled;
        if (ImGui.Checkbox("启用插件", ref enabled))
        {
            this.config.Enabled = enabled;
            if (!enabled)
            {
                this.speedManager.Restore();
            }

            this.saveConfig();
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"状态: {this.GetStateText()}");

        ImGui.TextWrapped("通过 Hook 游戏内的移速倍率计算函数实现加速（不写入游戏内存）：平时保持正常移速；按住加速键时加速，松开按键立即恢复。加速途中附近出现其他玩家也会恢复正常速度，玩家离开且仍按住按键时再次加速。也可以开启下方「不按键也加速」：不用按键就持续加速，附近玩家检测与按住加速完全相同，按住加速键的功能仍然保留。附近检测默认只忽略白名单里的玩家，小队队员默认也按“其他玩家”处理；白名单可在窗口下方从「自身周围的人」中添加，并保存在本机配置中，重启游戏后仍然保留。");

        ImGui.Separator();

        var boostWithoutKey = this.config.BoostWithoutKey;
        if (ImGui.Checkbox("不按键也加速（常驻加速）", ref boostWithoutKey))
        {
            this.config.BoostWithoutKey = boostWithoutKey;
            this.saveConfig();
        }

        ImGui.TextDisabled("开启后不用按加速键也会持续加速；附近出现其他玩家同样会恢复，玩家离开后再恢复加速。按住加速键的功能仍然保留。");
        ImGui.Separator();

        this.HandleKeyCapture();

        ImGui.Text("加速按键（需按住）:");
        ImGui.SameLine();
        if (this.awaitingKey)
        {
            ImGui.Text("请按下要设置的按键（Esc 取消）...");
            ImGui.SameLine();
            if (ImGui.Button("取消##hotkeyCancel"))
            {
                this.awaitingKey = false;
            }
        }
        else
        {
            ImGui.Text(this.GetHotkeyName());
            ImGui.SameLine();
            if (ImGui.Button("设置按键##hotkeySet"))
            {
                this.awaitingKey = true;
            }
        }

        var multiplier = this.config.Multiplier;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderFloat("##multiplierSlider", ref multiplier, TerritorySpeedPolicy.MinMultiplier, TerritorySpeedPolicy.MaxMultiplier, "%.2fx"))
        {
            this.config.Multiplier = Math.Clamp(multiplier, TerritorySpeedPolicy.MinMultiplier, TerritorySpeedPolicy.MaxMultiplier);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            this.saveConfig();
        }

        ImGui.SameLine();
        if (this.DrawMultiplierInput("##multiplierInput", "加速倍率", ref this.multiplierInput, ref this.editingMultiplierInput, this.config.Multiplier, out var typedMultiplier))
        {
            this.config.Multiplier = typedMultiplier;
            this.saveConfig();
        }

        if (this.speedManager.TerritorySpeedLimited)
        {
            var reasonText = TerritorySpeedPolicy.GetReasonLabel(this.speedManager.MatchedLimitReason);
            ImGui.Text($"当前基础速度: {this.speedManager.BaseSpeed:0.00}    实际倍率: {this.speedManager.EffectiveMultiplier:0.00}x（{reasonText}限速，原 {this.config.Multiplier:0.00}x）    加速后: {this.speedManager.BoostSpeed:0.00}");
        }
        else
        {
            ImGui.Text($"当前基础速度: {this.speedManager.BaseSpeed:0.00}    加速后: {this.speedManager.BoostSpeed:0.00}");
        }

        ImGui.TextDisabled("基础速度自动取游戏当前值（坐骑等会更高）；Hook 在游戏自己的移速倍率上再乘加速倍率，不写入内存，坐骑/冲刺等其他倍率会保留。");

        ImGui.Separator();
        ImGui.Text("快捷倍率:");
        foreach (var preset in new[] { 1.5f, 2.0f, 3.0f, 5.0f, 8.0f })
        {
            if (ImGui.Button($"{preset:0.#}x##preset{preset}"))
            {
                this.config.Multiplier = preset;
                this.saveConfig();
            }

            ImGui.SameLine();
        }

        ImGui.NewLine();

        this.DrawTerritoryLimitSection();

        ImGui.Separator();

        var pauseNear = this.config.PauseNearPlayers;
        if (ImGui.Checkbox("附近有其他玩家时恢复正常速度", ref pauseNear))
        {
            this.config.PauseNearPlayers = pauseNear;
            this.saveConfig();
        }

        if (this.config.PauseNearPlayers)
        {
            var radius = this.config.PlayerCheckRadius;
            ImGui.SetNextItemWidth(220);
            if (ImGui.SliderFloat("玩家检测半径 (米)", ref radius, 1.0f, 200.0f, "%.0f 米"))
            {
                this.config.PlayerCheckRadius = Math.Clamp(radius, 1.0f, 200.0f);
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                this.saveConfig();
            }

            var ignoreParty = this.config.IgnorePartyMembers;
            if (ImGui.Checkbox("同时忽略自己的小队队员（旧版行为）", ref ignoreParty))
            {
                this.config.IgnorePartyMembers = ignoreParty;
                this.saveConfig();
            }

            ImGui.TextDisabled("默认关闭：小队队员也算“其他玩家”，靠近时会恢复正常速度。开启后小队队员才和白名单里的玩家一样不算“其他玩家”（可继续加速），请自行评估风险。");
        }

        if (this.clientState.IsLoggedIn)
        {
            if (this.speedManager.NearestPlayerDistance >= 0f)
            {
                ImGui.Text($"最近的其他玩家: {this.speedManager.NearestPlayerDistance:0.0} 米{(this.speedManager.NearbyPlayerDetected ? "（检测半径内）" : "")}");
            }
            else
            {
                ImGui.Text("附近未检测到其他玩家");
            }
        }

        ImGui.TextDisabled("只能检测游戏已加载的其他玩家；游戏未加载的远处玩家无法检测。上方显示的“最近的其他玩家”不包含白名单里的玩家；开启“同时忽略自己的小队队员”后也不包含小队队员。");

        this.DrawWhitelistSection();

        ImGui.Separator();
        ImGui.Text($"基础速度字段: {this.speedManager.LastKnownValue:0.00} {(this.speedManager.Applied ? "(Hook 加速中)" : "(正常)")}");
        ImGui.Text($"基础速度地址（仅用于读取显示）: 0x{this.speedManager.Address.ToInt64():X}");
        ImGui.Text($"移速 Hook: {(this.speedManager.HookAvailable ? $"已安装 0x{this.speedManager.HookAddress.ToInt64():X}" : "未安装（游戏更新导致签名失效？）")}");

        ImGui.Separator();
        ImGui.TextDisabled("高级选项");

        var offset = this.config.Offset;
        ImGui.SetNextItemWidth(220);
        if (ImGui.DragInt("基础速度偏移 (hex，仅用于显示)", ref offset, 1.0f, 0, int.MaxValue, "0x%X"))
        {
            this.config.Offset = offset;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            this.saveConfig();
        }

        ImGui.SameLine();
        if (ImGui.Button("重置默认"))
        {
            this.config.Offset = 0x2AA7B98;
            this.saveConfig();
        }

        if (ImGui.Button("恢复速度"))
        {
            this.speedManager.Restore();
        }

        ImGui.SameLine();
        if (ImGui.Button("保存配置"))
        {
            this.saveConfig();
        }

        ImGui.Spacing();
        ImGui.TextWrapped("注意：加速通过 Hook 游戏内的移速倍率计算函数（国服 7.x / 2026.11.25，RVA 0x8D5060）实现，Hook 签名与游戏版本相关，更新后若窗口显示“Hook 未安装”或移速不生效，需要重新校准签名（见 SpeedHook.cs 的 Signature）。基础速度偏移（默认 0x2AA7B98）仅用于窗口中的基础速度显示，不影响加速功能。使用 Hook 存在封号风险，请自行评估。");
    }

    private void DrawWhitelistSection()
    {
        ImGui.Separator();
        ImGui.Text("玩家白名单（只忽略名单里的玩家）");
        ImGui.TextWrapped("白名单里的玩家不算“其他玩家”：附近出现他们时会继续加速；其他任何人（包括未列入白名单的小队队员）靠近都会恢复正常速度。白名单只保存在本机配置中，重启游戏后仍然保留。仅在上方“附近有其他玩家时恢复正常速度”开启时生效。");

        this.DrawWhitelistEntries();

        ImGui.Spacing();
        this.DrawNearbyPlayers();
    }

    private void DrawWhitelistEntries()
    {
        var entries = this.config.Whitelist;
        var count = entries?.Count ?? 0;

        ImGui.Text($"白名单（{count} 人）");
        if (count > 0)
        {
            ImGui.SameLine();
            if (this.confirmClearWhitelist)
            {
                if (ImGui.Button("确认清空##wlClearConfirm"))
                {
                    entries!.Clear();
                    this.confirmClearWhitelist = false;
                    this.saveConfig();
                }

                ImGui.SameLine();
                if (ImGui.Button("取消##wlClearCancel"))
                {
                    this.confirmClearWhitelist = false;
                }
            }
            else if (ImGui.Button("清空白名单##wlClear"))
            {
                this.confirmClearWhitelist = true;
            }
        }
        else
        {
            this.confirmClearWhitelist = false;
        }

        if (entries == null || count == 0)
        {
            ImGui.TextDisabled("白名单为空：附近出现任何其他玩家（已勾选忽略的小队队员除外）都会恢复正常速度。");
            return;
        }

        WhitelistEntry? toRemove = null;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry == null)
            {
                continue;
            }

            ImGui.PushID(i);
            ImGui.BulletText(entry.DisplayName);
            ImGui.SameLine();
            if (ImGui.Button("移出白名单##wlRemove"))
            {
                toRemove = entry;
            }

            ImGui.PopID();
        }

        if (toRemove != null && this.speedManager.RemoveFromWhitelist(toRemove))
        {
            this.saveConfig();
        }
    }

    private void DrawNearbyPlayers()
    {
        var radius = Math.Clamp(this.config.PlayerCheckRadius, 0.5f, 200f);

        if (!this.clientState.IsLoggedIn)
        {
            ImGui.TextDisabled($"自身周围的人：登录游戏后在这里显示检测半径（{radius:0} 米）内的玩家，可从列表中加入白名单。");
            return;
        }

        var nearby = this.speedManager.NearbyPlayers;
        ImGui.Text($"自身周围的人（{nearby.Count} 人，检测半径 {radius:0} 米内）");

        if (nearby.Count == 0)
        {
            ImGui.TextDisabled("检测半径内没有其他玩家。");
            return;
        }

        ImGui.TextDisabled("按距离由近到远排列；点击「加入白名单」即可添加，小队队员带有 [小队] 标记。");

        for (var i = 0; i < nearby.Count; i++)
        {
            var player = nearby[i];
            var tags = (player.IsPartyMember ? " [小队]" : string.Empty) + (player.IsWhitelisted ? " [白名单]" : string.Empty);
            var displayName = string.IsNullOrEmpty(player.Name) ? "(名字未加载)" : player.DisplayName;
            var canWhitelist = !string.IsNullOrEmpty(player.Name) && player.HomeWorldId != 0;

            ImGui.PushID(i);
            ImGui.BulletText($"{displayName}  {player.Distance:0.0} 米{tags}");
            ImGui.SameLine();

            if (!canWhitelist)
            {
                ImGui.TextDisabled("角色信息尚未加载，暂不能加入");
            }
            else if (player.IsWhitelisted)
            {
                if (ImGui.Button("移出白名单##nearbyRemove"))
                {
                    var entry = this.speedManager.FindWhitelistEntry(player);
                    if (entry != null && this.speedManager.RemoveFromWhitelist(entry))
                    {
                        this.saveConfig();
                    }
                }
            }
            else if (ImGui.Button("加入白名单##nearbyAdd"))
            {
                if (this.speedManager.AddToWhitelist(player))
                {
                    this.saveConfig();
                }
            }

            ImGui.PopID();
        }
    }

    private string GetStateText()
    {
        if (!this.config.Enabled)
        {
            return "已禁用";
        }

        if (!this.speedManager.HookAvailable)
        {
            return "Hook 未安装（游戏版本更新？）";
        }

        if (!this.clientState.IsLoggedIn)
        {
            return "未登录";
        }

        if (this.speedManager.Applied)
        {
            if (this.speedManager.TerritorySpeedLimited)
            {
                var reasonText = TerritorySpeedPolicy.GetReasonLabel(this.speedManager.MatchedLimitReason);
                return $"加速中（{reasonText}限速 {this.speedManager.EffectiveMultiplier:0.00}x）";
            }

            return "加速中";
        }

        if ((this.config.BoostWithoutKey || this.speedManager.HotkeyHeld) && this.config.PauseNearPlayers && this.speedManager.NearbyPlayerDetected)
        {
            return "附近有其他玩家，已恢复正常速度";
        }

        if ((this.config.BoostWithoutKey || this.speedManager.HotkeyHeld) && this.speedManager.TerritorySpeedLimited && Math.Abs(this.speedManager.EffectiveMultiplier - 1f) <= 0.0001f)
        {
            var reasonText = TerritorySpeedPolicy.GetReasonLabel(this.speedManager.MatchedLimitReason);
            return $"{reasonText}已限速为 1.00x";
        }

        return this.config.BoostWithoutKey ? "常驻加速待机" : "待机（未按加速键）";
    }

    private void DrawTerritoryLimitSection()
    {
        ImGui.Separator();
        ImGui.Text("地图自动限速（防超速掉线）");

        var maxCap = this.config.OpenWorldMaxMultiplier;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderFloat("##openWorldCapSlider", ref maxCap, TerritorySpeedPolicy.MinMultiplier, TerritorySpeedPolicy.MaxMultiplier, "%.2fx"))
        {
            this.config.OpenWorldMaxMultiplier = Math.Clamp(maxCap, TerritorySpeedPolicy.MinMultiplier, TerritorySpeedPolicy.MaxMultiplier);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            this.saveConfig();
        }

        ImGui.SameLine();
        if (this.DrawMultiplierInput("##openWorldCapInput", "限速上限", ref this.openWorldMaxInput, ref this.editingOpenWorldMaxInput, this.config.OpenWorldMaxMultiplier, out var typedMaxCap))
        {
            this.config.OpenWorldMaxMultiplier = typedMaxCap;
            this.saveConfig();
        }

        ImGui.SameLine();
        if (ImGui.Button("默认 1.12x##resetOpenWorldCap"))
        {
            this.config.OpenWorldMaxMultiplier = TerritorySpeedPolicy.DefaultMaxMultiplier;
            this.saveConfig();
        }

        var limitOpenWorld = this.config.LimitOpenWorldSpeed;
        if (ImGui.Checkbox("大世界野外（默认）", ref limitOpenWorld))
        {
            this.config.LimitOpenWorldSpeed = limitOpenWorld;
            this.saveConfig();
        }

        ImGui.SameLine();
        var limitCity = this.config.LimitCitySpeed;
        if (ImGui.Checkbox("主城/城镇", ref limitCity))
        {
            this.config.LimitCitySpeed = limitCity;
            this.saveConfig();
        }

        ImGui.SameLine();
        var limitHousing = this.config.LimitHousingSpeed;
        if (ImGui.Checkbox("住宅区", ref limitHousing))
        {
            this.config.LimitHousingSpeed = limitHousing;
            this.saveConfig();
        }

        var limitFieldOp = this.config.LimitFieldOpSpeed;
        if (ImGui.Checkbox("特殊探索区（优雷卡/博兹雅/新月/宇宙）", ref limitFieldOp))
        {
            this.config.LimitFieldOpSpeed = limitFieldOp;
            this.saveConfig();
        }

        ImGui.SameLine();
        var limitGoldSaucer = this.config.LimitGoldSaucerSpeed;
        if (ImGui.Checkbox("金碟", ref limitGoldSaucer))
        {
            this.config.LimitGoldSaucerSpeed = limitGoldSaucer;
            this.saveConfig();
        }

        ImGui.SameLine();
        var limitPvp = this.config.LimitPvpSpeed;
        if (ImGui.Checkbox("PvP", ref limitPvp))
        {
            this.config.LimitPvpSpeed = limitPvp;
            this.saveConfig();
        }

        if (this.clientState.IsLoggedIn && this.speedManager.CurrentTerritoryId != 0)
        {
            var territoryLabel = string.IsNullOrEmpty(this.speedManager.CurrentTerritoryName)
                ? $"ID {this.speedManager.CurrentTerritoryId}"
                : $"{this.speedManager.CurrentTerritoryName} (ID {this.speedManager.CurrentTerritoryId})";
            var limitNote = this.speedManager.TerritorySpeedLimited
                ? $" · 已限速至 {this.speedManager.EffectiveMultiplier:0.00}x"
                : this.speedManager.MatchedLimitReason != SpeedLimitReason.None
                    ? " · 已在限速范围"
                    : string.Empty;
            ImGui.Text($"当前地图: {territoryLabel} [{this.speedManager.CurrentTerritoryCategory}]{limitNote}");

            var customLimited = this.speedManager.IsCurrentTerritoryCustomLimited();
            if (ImGui.Checkbox("对当前地图单独启用限速##customCurrentTerritory", ref customLimited))
            {
                if (this.speedManager.SetCurrentTerritoryCustomLimited(customLimited))
                {
                    this.saveConfig();
                }
            }

            if (this.speedManager.MatchedLimitReason is not (SpeedLimitReason.None or SpeedLimitReason.CustomTerritory))
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"（已由「{TerritorySpeedPolicy.GetReasonLabel(this.speedManager.MatchedLimitReason)}」限速）");
            }
        }

        var customList = this.config.CustomLimitedTerritories;
        var customCount = customList?.Count ?? 0;
        if (customCount > 0)
        {
            ImGui.Text($"自选限速地图（{customCount} 张）");
            ImGui.SameLine();
            if (this.confirmClearTerritories)
            {
                if (ImGui.Button("确认清空##terrClearConfirm"))
                {
                    customList!.Clear();
                    this.confirmClearTerritories = false;
                    this.saveConfig();
                }

                ImGui.SameLine();
                if (ImGui.Button("取消##terrClearCancel"))
                {
                    this.confirmClearTerritories = false;
                }
            }
            else if (ImGui.Button("清空自选地图##terrClear"))
            {
                this.confirmClearTerritories = true;
            }

            LimitedTerritoryEntry? toRemove = null;
            for (var i = 0; i < customList!.Count; i++)
            {
                var entry = customList[i];
                if (entry == null)
                {
                    continue;
                }

                ImGui.PushID($"terr_{i}");
                ImGui.BulletText(entry.DisplayName);
                ImGui.SameLine();
                if (ImGui.Button("移除##terrRemove"))
                {
                    toRemove = entry;
                }

                ImGui.PopID();
            }

            if (toRemove != null && this.speedManager.RemoveCustomLimitedTerritory(toRemove))
            {
                this.saveConfig();
            }
        }
        else
        {
            this.confirmClearTerritories = false;
        }

        ImGui.TextDisabled("命中上方勾选的类别或自选地图时，若上方加速倍率高于限速上限，会自动压低至上限；离开后自动恢复原倍率。");
    }

    private bool DrawMultiplierInput(string id, string label, ref string buffer, ref bool editing, float currentValue, out float parsedValue)
    {
        parsedValue = currentValue;
        if (!editing)
        {
            buffer = currentValue.ToString("0.00", CultureInfo.InvariantCulture);
        }

        ImGui.SetNextItemWidth(76);
        var entered = ImGui.InputTextWithHint(id, "如 1.12", ref buffer, 16, ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.EnterReturnsTrue);
        editing = ImGui.IsItemActive();
        var committed = entered || ImGui.IsItemDeactivatedAfterEdit();

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("可直接输入倍率（0.10–10.00），回车或点击空白处生效");
        }

        ImGui.SameLine();
        ImGui.TextUnformatted(label);

        if (!committed)
        {
            return false;
        }

        editing = false;
        if (TerritorySpeedPolicy.TryParseMultiplier(buffer, out var parsed))
        {
            parsedValue = parsed;
            buffer = parsed.ToString("0.00", CultureInfo.InvariantCulture);
            return Math.Abs(parsed - currentValue) > 0.0001f;
        }

        buffer = currentValue.ToString("0.00", CultureInfo.InvariantCulture);
        return false;
    }

    private string GetHotkeyName()
    {
        var key = (VirtualKey)this.config.HotkeyKey;
        return key == VirtualKey.NO_KEY ? "未设置" : key.GetFancyName();
    }

    private static bool IsMouseButton(VirtualKey key)
    {
        return key == VirtualKey.LBUTTON ||
               key == VirtualKey.RBUTTON ||
               key == VirtualKey.MBUTTON ||
               key == VirtualKey.XBUTTON1 ||
               key == VirtualKey.XBUTTON2;
    }

    private void HandleKeyCapture()
    {
        if (!this.awaitingKey)
        {
            return;
        }

        try
        {
            foreach (var key in this.keyState.GetValidVirtualKeys())
            {
                if (key == VirtualKey.NO_KEY || IsMouseButton(key))
                {
                    continue;
                }

                if (!this.keyState[key])
                {
                    continue;
                }

                if (key == VirtualKey.ESCAPE)
                {
                    this.awaitingKey = false;
                    return;
                }

                this.config.HotkeyKey = (int)key;
                this.awaitingKey = false;
                this.saveConfig();
                return;
            }
        }
        catch
        {
            this.awaitingKey = false;
        }
    }
}
