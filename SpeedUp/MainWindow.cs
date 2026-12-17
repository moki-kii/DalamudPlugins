using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using System;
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
        this.Size = new Vector2(440, 360);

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

        ImGui.TextWrapped("通过 Hook 游戏内的移速倍率计算函数实现加速（不写入游戏内存）：平时保持正常移速；按住加速键时加速，松开按键立即恢复。加速途中附近出现其他玩家也会恢复正常速度，玩家离开且仍按住按键时再次加速。也可以开启下方「不按键也加速」：不用按键就持续加速，附近玩家检测与按住加速完全相同，按住加速键的功能仍然保留。");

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
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("加速倍率", ref multiplier, 0.1f, 10.0f, "%.2fx"))
        {
            this.config.Multiplier = Math.Clamp(multiplier, 0.1f, 10.0f);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            this.saveConfig();
        }

        ImGui.Text($"当前基础速度: {this.speedManager.BaseSpeed:0.00}    加速后: {this.speedManager.BoostSpeed:0.00}");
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
            if (ImGui.Checkbox("自己的小队队员不算其他玩家（可继续加速）", ref ignoreParty))
            {
                this.config.IgnorePartyMembers = ignoreParty;
                this.saveConfig();
            }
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

        ImGui.TextDisabled("只能检测游戏已加载的其他玩家；游戏未加载的远处玩家无法检测。上方显示的“最近的其他玩家”不包含自己的小队队员。");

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
            return "加速中";
        }

        if ((this.config.BoostWithoutKey || this.speedManager.HotkeyHeld) && this.config.PauseNearPlayers && this.speedManager.NearbyPlayerDetected)
        {
            return "附近有其他玩家，已恢复正常速度";
        }

        return this.config.BoostWithoutKey ? "常驻加速待机" : "待机（未按加速键）";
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
