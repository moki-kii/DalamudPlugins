using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using System;
using System.Numerics;

namespace KnockbackGuard;

/// <summary>四项防护的统一控制面板。只负责展示与调用 Plugin 的公开操作，不直接改 Hook 状态。</summary>
public sealed class MainWindow : Window
{
    private readonly Plugin plugin;
    private readonly IKeyState keyState;
    private bool awaitingHotkey;

    internal bool AwaitingHotkey => this.awaitingHotkey;

    public MainWindow(Plugin plugin, IKeyState keyState)
        : base($"{Plugin.DisplayName}###UnshakenMain")
    {
        this.plugin = plugin;
        this.keyState = keyState;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(540, 360),
            MaximumSize = new Vector2(1400, 1100),
        };
        this.Size = new Vector2(680, 700);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnClose()
    {
        this.awaitingHotkey = false;
        base.OnClose();
    }

    public override void Draw()
    {
        this.HandleHotkeyCapture();
        var config = this.plugin.Config;
        var paused = this.plugin.IsPausedNow;

        ImGui.TextWrapped($"状态：{this.plugin.GetStatusText()}");
        if (this.plugin.State.CompatibilityError != null) return;
        ImGui.Separator();
        var enabled = config.Enabled;
        if (ImGui.Checkbox("常驻开启（总开关）###unshakenMaster", ref enabled))
        {
            this.plugin.SetEnabled(enabled);
        }

        ImGui.SameLine();
        ImGui.TextDisabled("关闭会取消暂停。未勾选任何项时，开启将选中全部。");

        ImGui.Text("【要拦截什么】");
        var knockback = config.Knockback;
        if (ImGui.Checkbox("防击退##unshakenKnockback", ref knockback))
        {
            this.plugin.SetFeatureEnabled(GuardFeature.Knockback, knockback);
        }

        ImGui.SameLine();
        var drawIn = config.DrawIn;
        if (ImGui.Checkbox("防吸引（拉人）##unshakenDrawIn", ref drawIn))
        {
            this.plugin.SetFeatureEnabled(GuardFeature.DrawIn, drawIn);
        }

        ImGui.SameLine();
        var forcedMovement = config.ForcedMovement;
        if (ImGui.Checkbox("防强制行走 / 行军##unshakenForced", ref forcedMovement))
        {
            this.plugin.SetFeatureEnabled(GuardFeature.ForcedMovement, forcedMovement);
        }

        ImGui.SameLine();
        var misdirection = config.Misdirection;
        if (ImGui.Checkbox("防小手指##unshakenMisdirection", ref misdirection))
        {
            this.plugin.SetFeatureEnabled(GuardFeature.Misdirection, misdirection);
        }

        ImGui.Spacing();
        ImGui.Text("【临时放行（不改常驻开关）】");
        var canPause = config.Enabled && this.plugin.SelectedFeatures() != GuardFeature.None;
        if (!canPause)
        {
            ImGui.BeginDisabled();
        }

        if (ImGui.Button(paused ? "立即恢复###unshakenPauseButton" : "暂停 10 秒###unshakenPauseButton"))
        {
            if (paused)
            {
                this.plugin.Resume();
            }
            else
            {
                this.plugin.Pause(10);
            }
        }

        if (!canPause)
        {
            ImGui.EndDisabled();
        }

        ImGui.SameLine();
        if (ImGui.Button("计数清零###unshakenReset"))
        {
            this.plugin.ResetCounters();
        }

        ImGui.SameLine();
        ImGui.TextDisabled(paused
            ? "热键 / 立即恢复：重新开始拦截。"
            : "热键 / 暂停：机制需要位移时放行，直到你恢复。");

        ImGui.TextDisabled(
            $"本次已拦截：击退 {this.plugin.ActionEffects.KnockbackCount} 次 / 吸引 {this.plugin.ActionEffects.DrawInCount} 次 / " +
            $"强制行走 {this.plugin.ForcedMovement.InterceptedCount} 次 / 小手指 {this.plugin.Misdirection.InterceptedCount} 次（含状态刷新）");

        ImGui.Separator();
        ImGui.Text("【动作效果：击退 / 吸引】");
        var effects = this.plugin.ActionEffects;
        if (effects.Available)
        {
            ImGui.TextDisabled(
                $"Hook 已安装。防击退：{(effects.IsKnockbackActive ? "生效中" : "未生效")}；" +
                $"防吸引：{(effects.IsDrawInActive ? "生效中" : "未生效")}。" +
                "未生效可能是总开关关闭、暂停、PvP、未登录，或该项没有勾选。");
            ImGui.TextWrapped("在动作效果结算前，只移除发给自己角色的击退 / 吸引条目；保留营救、发给他人的部分、伤害和其它状态。");
        }
        else
        {
            ImGui.TextWrapped($"未安装：{effects.Error ?? "动作效果入口尚不可用。"} 这一项不会改动游戏，其它已安装的防护不受影响。");
        }

        ImGui.Separator();
        ImGui.Text("【强制行走 / 强制行军】");
        var forced = this.plugin.ForcedMovement;
        if (forced.Available)
        {
            if (!config.Enabled)
            {
                ImGui.TextDisabled("未生效：总开关已关闭。");
            }
            else if (!config.ForcedMovement)
            {
                ImGui.TextDisabled("未生效：本项未勾选。");
            }
            else if (paused)
            {
                ImGui.TextDisabled("已临时放行：强制行走会照常生效。");
            }
            else if (forced.IsInCutscene)
            {
                ImGui.TextDisabled("过场动画中，自动放行强制行走。");
            }
            else if (!forced.IsBlockingActive)
            {
                ImGui.TextDisabled("等待角色就绪，或当前在自动停用的区域。");
            }
            else
            {
                ImGui.Text("正在拦截：被拉走的步行类强制位移会被拦在入口，自己的键盘 / 手柄移动不受影响。");
            }

            ImGui.TextWrapped("只在本机拦截游戏施加给本地玩家的强制行走；过场动画中始终放行。");
        }
        else
        {
            ImGui.TextWrapped("Hook 未能安装：强制行走入口的特征码可能已随游戏更新失效。此部分当前不会改动游戏，其它项不受影响。");
        }

        ImGui.Separator();
        ImGui.Text("【小手指 / Temporary Misdirection（临时误导）】");
        var mis = this.plugin.Misdirection;
        if (mis.Available)
        {
            if (!config.Enabled)
            {
                ImGui.TextDisabled("未生效：总开关已关闭。");
            }
            else if (!config.Misdirection)
            {
                ImGui.TextDisabled("未生效：本项未勾选。");
            }
            else if (paused)
            {
                ImGui.TextDisabled("已临时放行：小手指会照常生效。");
            }
            else if (!mis.IsBlockingActive)
            {
                ImGui.TextDisabled("等待角色就绪，或当前在自动停用的区域。");
            }
            else
            {
                ImGui.Text("正在拦截：本地玩家新挂上的小手指状态会被丢弃，旋转小手不会出现，移动键按自己按的方向走。");
            }

            ImGui.TextWrapped("在本地玩家的状态写入层过滤 Temporary Misdirection；只处理自己的这个状态，不碰其它状态。仅防新挂上，加载前已经挂着的小手指仍会等它自然结束。");
        }
        else
        {
            ImGui.TextWrapped("Hook 未能安装：游戏的状态写入函数或本地玩家状态地址当前不可用。此部分当前不会改动游戏，其它项不受影响。");
        }

        ImGui.Separator();
        ImGui.Text("临时放行热键（四项一起放行 / 恢复）：");
        if (this.awaitingHotkey)
        {
            ImGui.Text("请按下要设置的按键（Esc 取消）...");
            ImGui.SameLine();
            if (ImGui.Button("取消##unshakenHotkeyCancel"))
            {
                this.awaitingHotkey = false;
            }
        }
        else
        {
            ImGui.Text(this.GetHotkeyName());
            ImGui.SameLine();
            if (ImGui.Button("设置按键##unshakenHotkeySet"))
            {
                this.awaitingHotkey = true;
            }

            if (config.PauseHotkey != 0)
            {
                ImGui.SameLine();
                if (ImGui.Button("清除热键##unshakenHotkeyClear"))
                {
                    this.plugin.SetPauseHotkey(0);
                }
            }

            ImGui.TextWrapped("游戏内按一下：临时放行四项并保持放行；再按一下：恢复拦截。只影响临时状态，不改常驻开关。");
        }

        ImGui.Separator();
        ImGui.TextWrapped("PvP 区域自动停用全部四项；总开关关闭也会取消正在进行的临时放行。只在本机处理，不读也不改网络包，不替你输出位移。");
        ImGui.TextWrapped("本插件不处理魅惑（幽灵的魅惑尖啸等）、睡眠、眩晕、定身等其它状态，也不会自动解机制。使用任何过滤插件都有封号风险。");
        ImGui.TextDisabled($"命令：{Plugin.PrimaryCommand} [on | off | toggle | pause 10 | resume | status]；旧命令 {string.Join(" / ", Plugin.LegacyCommands)} 仍可使用。");
    }

    private string GetHotkeyName()
    {
        var raw = this.plugin.Config.PauseHotkey;
        var key = (VirtualKey)raw;
        if (raw == 0 || key == VirtualKey.NO_KEY || !Enum.IsDefined(key))
        {
            return "未设置（仅用按钮或命令暂停）";
        }

        return key.GetFancyName();
    }

    private static bool IsMouseButton(VirtualKey key)
    {
        return key == VirtualKey.LBUTTON ||
               key == VirtualKey.RBUTTON ||
               key == VirtualKey.MBUTTON ||
               key == VirtualKey.XBUTTON1 ||
               key == VirtualKey.XBUTTON2;
    }

    private void HandleHotkeyCapture()
    {
        if (!this.awaitingHotkey)
        {
            return;
        }

        foreach (var key in this.keyState.GetValidVirtualKeys())
        {
            if (key == VirtualKey.NO_KEY || IsMouseButton(key) || !this.keyState[key])
            {
                continue;
            }

            if (key == VirtualKey.ESCAPE)
            {
                this.awaitingHotkey = false;
                return;
            }

            this.plugin.SetPauseHotkey((int)key);
            this.awaitingHotkey = false;
            return;
        }
    }
}
