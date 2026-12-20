using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System;
using System.Collections.Generic;

namespace KnockbackGuard;

/// <summary>
/// 不动如山：把防击退、防吸引、防强制行走与防小手指合为一个插件，共用总开关与临时放行。
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    public const string DisplayName = "不动如山";
    public const string PrimaryCommand = "/kbguard";
    internal static readonly string[] LegacyCommands = { "/unshaken", "/fmg" };

    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly ICondition condition;
    private readonly IKeyState keyState;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Configuration config;
    private readonly GuardState state = new(ClientCompatibility.Check(Environment.ProcessPath));
    private readonly ActionEffectHook actionEffects;
    private readonly ForceMoveHook forcedMovement;
    private readonly MisdirectionGuard misdirection;
    private readonly WindowSystem windowSystem = new("Unshaken");
    private readonly MainWindow mainWindow;
    private readonly List<string> registeredCommands = new();
    private readonly List<Action> ipcUnregister = new();

    private bool manuallySuspended;
    private long resumeAt;
    private bool wasHotkeyDown;
    private bool disposed;

    public Plugin(
        IDalamudPluginInterface plugin,
        ICommandManager commands,
        IChatGui chat,
        IClientState client,
        IObjectTable objects,
        ICondition condition,
        IKeyState keyState,
        IFramework framework,
        IPluginLog log,
        IGameInteropProvider interop)
    {
        this.plugin = plugin;
        this.commands = commands;
        this.chat = chat;
        this.client = client;
        this.objects = objects;
        this.condition = condition;
        this.keyState = keyState;
        this.framework = framework;
        this.log = log;
        this.config = plugin.GetPluginConfig() as Configuration ?? new Configuration();

        if (this.state.CompatibilityError is { } problem) log.Warning($"[{DisplayName}] {problem}");

        // 各组件只遵循共享的生效防护掩码；配置与暂停统一由本类在框架线程发布。
        this.actionEffects = new ActionEffectHook(interop, objects, log, this.state);
        this.forcedMovement = new ForceMoveHook(interop, objects, condition, log, this.state);
        this.misdirection = new MisdirectionGuard(interop, objects, log, this.state);
        this.misdirection.UpdateLocalPlayer();
        this.PublishRuntime();

        this.mainWindow = new MainWindow(this, keyState);
        this.windowSystem.AddWindow(this.mainWindow);

        this.RegisterCommands();
        this.RegisterIpc();
        plugin.UiBuilder.Draw += this.windowSystem.Draw;
        plugin.UiBuilder.OpenConfigUi += this.OpenConfigUi;
        plugin.UiBuilder.OpenMainUi += this.OpenConfigUi;
        framework.Update += this.OnFrameworkUpdate;

        log.Information(
            $"[{DisplayName}] 已加载：动作效果 {(this.actionEffects.Available ? $"已安装于 0x{this.actionEffects.Address.ToInt64():X}" : this.actionEffects.Error ?? "未安装")}；" +
            $"强制行走 {(this.forcedMovement.Available ? $"已安装于 0x{this.forcedMovement.Address.ToInt64():X}" : "未安装")}；" +
            $"小手指 {(this.misdirection.Available ? "已安装" : "未安装")}；总开关 {(this.config.Enabled ? "开" : "关")}。");
    }

    internal Configuration Config => this.config;

    internal GuardState State => this.state;

    internal ActionEffectHook ActionEffects => this.actionEffects;

    internal ForceMoveHook ForcedMovement => this.forcedMovement;

    internal MisdirectionGuard Misdirection => this.misdirection;

    internal bool ManuallySuspended => this.manuallySuspended;

    internal bool IsPausedNow => GuardPolicy.IsSuspended(this.manuallySuspended, Environment.TickCount64, this.resumeAt);

    internal long RemainingSeconds => GuardPolicy.RemainingSeconds(Environment.TickCount64, this.resumeAt);

    internal GuardFeature SelectedFeatures() => GuardPolicy.Selected(
        this.config.Knockback, this.config.DrawIn, this.config.ForcedMovement, this.config.Misdirection);

    private GuardFeature AvailableFeatures() => GuardPolicy.Selected(
        this.actionEffects.Available, this.actionEffects.Available,
        this.forcedMovement.Available, this.misdirection.Available);

    private void PublishRuntime()
    {
        if (this.disposed)
        {
            return;
        }

        if (this.state.CompatibilityError != null) return;
        var active = GuardPolicy.Resolve(
            this.config.Enabled,
            this.SelectedFeatures(),
            this.client.IsLoggedIn,
            this.client.IsPvP,
            this.manuallySuspended,
            Environment.TickCount64,
            this.resumeAt);
        var player = active == GuardFeature.None ? null : this.objects.LocalPlayer;
        var ready = player != null && player.Address != 0 && player.EntityId is not (0 or 0xE0000000);
        this.state.Publish(GuardPolicy.Ready(active, this.AvailableFeatures(), ready,
            this.misdirection.PlayerReady, ready && this.forcedMovement.Available && this.forcedMovement.IsInCutscene));
        this.actionEffects.Refresh();
    }

    /// <summary>修改持久化总开关并立即作用于四项防护；同时取消任何临时放行或限时暂停。</summary>
    internal void SetEnabled(bool enabled)
    {
        this.config.Enabled = enabled;
        this.manuallySuspended = false;
        this.resumeAt = 0;
        if (enabled && this.SelectedFeatures() == GuardFeature.None)
        {
            this.config.Knockback = this.config.DrawIn = this.config.ForcedMovement = this.config.Misdirection = true;
        }

        this.SaveConfig();
        this.log.Information($"[{DisplayName}] 总开关 = {enabled}。");
    }

    /// <summary>单独开关一项防护并持久化；总开关仍须打开，且不改变当前暂停状态。</summary>
    internal void SetFeatureEnabled(GuardFeature feature, bool enabled)
    {
        switch (feature)
        {
            case GuardFeature.Knockback:
                this.config.Knockback = enabled;
                break;
            case GuardFeature.DrawIn:
                this.config.DrawIn = enabled;
                break;
            case GuardFeature.ForcedMovement:
                this.config.ForcedMovement = enabled;
                break;
            case GuardFeature.Misdirection:
                this.config.Misdirection = enabled;
                break;
            default:
                return;
        }

        this.SaveConfig();
        this.log.Information($"[{DisplayName}] {feature} = {enabled}。");
    }

    /// <summary>限时暂停四项防护；不修改常驻配置。seconds 为 0 时立即恢复。</summary>
    internal void Pause(int seconds)
    {
        this.manuallySuspended = false;
        this.resumeAt = GuardPolicy.Deadline(Environment.TickCount64, seconds);
        this.PublishRuntime();
        this.log.Information($"[{DisplayName}] 限时暂停 {seconds} 秒。");
    }

    /// <summary>手动放行直到明确恢复（命令 / 热键 / IPC），不写配置。</summary>
    internal void SuspendIndefinitely()
    {
        this.manuallySuspended = true;
        this.resumeAt = 0;
        this.PublishRuntime();
        this.log.Information($"[{DisplayName}] 手动临时放行。");
    }

    internal void Resume()
    {
        this.manuallySuspended = false;
        this.resumeAt = 0;
        this.PublishRuntime();
        this.log.Information($"[{DisplayName}] 已恢复拦截。");
    }

    internal void SetTemporarilySuspended(bool suspended)
    {
        if (suspended)
        {
            this.SuspendIndefinitely();
        }
        else
        {
            this.Resume();
        }
    }

    internal void SetPauseHotkey(int virtualKey)
    {
        // The key just recorded can still be held on the next framework tick.
        this.wasHotkeyDown = virtualKey != 0;
        this.config.PauseHotkey = virtualKey;
        this.SaveConfig();
    }

    internal void ResetCounters()
    {
        this.actionEffects.ResetCounters();
        this.forcedMovement.ResetCounter();
        this.misdirection.ResetCounter();
    }

    internal void SaveConfig()
    {
        this.PublishRuntime();
        try
        {
            this.plugin.SavePluginConfig(this.config);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, $"[{DisplayName}] 无法保存设置。");
            this.chat.PrintError("设置仅本次生效，无法保存。", DisplayName);
        }
    }

    private void RegisterCommands()
    {
        const string help = "不动如山设置。用法：/unshaken [on|off|toggle|status|pause [1-300]|resume]，不加参数打开窗口。";
        if (this.commands.AddHandler(PrimaryCommand, new CommandInfo(this.OnCommand) { HelpMessage = help }))
        {
            this.registeredCommands.Add(PrimaryCommand);
        }
        else
        {
            this.log.Warning($"[{DisplayName}] 命令 {PrimaryCommand} 已被占用，请从插件设置打开面板。");
        }

        // 迁移旧快捷键：稳如磐石的 /kbguard 与 ForceMoveGuard 的 /fmg 都指向同一套新命令。
        foreach (var legacy in LegacyCommands)
        {
            if (this.commands.AddHandler(legacy, new CommandInfo(this.OnCommand) { HelpMessage = help }))
            {
                this.registeredCommands.Add(legacy);
            }
            else
            {
                this.log.Information($"[{DisplayName}] 旧命令别名 {legacy} 已被占用，未注册；主命令仍可用。");
            }
        }
    }

    private void OnCommand(string command, string args)
    {
        var parts = args.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (parts)
        {
            case []:
                this.OpenConfigUi();
                return;
            case ["on"]:
                this.SetEnabled(true);
                break;
            case ["off"]:
                this.SetEnabled(false);
                break;
            case ["toggle"]:
                this.SetEnabled(!this.config.Enabled);
                break;
            case ["pause"]:
                this.Pause(10);
                break;
            case ["pause", var time] when int.TryParse(time, out int seconds) && seconds is >= 1 and <= 300:
                this.Pause(seconds);
                break;
            case ["resume"]:
                this.Resume();
                break;
            case ["status"]:
                break;
            default:
                this.chat.Print($"{PrimaryCommand} [on | off | toggle | status | pause 1-300 | resume]，不加参数打开设置。", DisplayName);
                return;
        }

        this.chat.Print($"{this.GetStatusText()}。本次已拦截：击退 {this.actionEffects.KnockbackCount}、吸引 {this.actionEffects.DrawInCount}、强制行走 {this.forcedMovement.InterceptedCount}、小手指 {this.misdirection.InterceptedCount}。", DisplayName);
    }

    internal string GetStatusText()
    {
        if (this.state.CompatibilityError is { } problem) return problem;
        if (!this.config.Enabled)
        {
            return "总开关已关闭，四项防护均不生效";
        }

        if (this.manuallySuspended)
        {
            return "已临时放行；再按一次热键、点「立即恢复」或输入 /unshaken resume 恢复";
        }

        var now = Environment.TickCount64;
        var remaining = GuardPolicy.RemainingSeconds(now, this.resumeAt);
        if (remaining > 0)
        {
            return $"已暂停，{remaining} 秒后恢复";
        }

        if (this.client.IsPvP)
        {
            return "PvP 区域自动停用全部防护";
        }

        if (!this.client.IsLoggedIn)
        {
            return "未登录，等待角色就绪";
        }

        return GuardPolicy.Describe(this.SelectedFeatures(), this.AvailableFeatures(), this.state.Active,
            this.forcedMovement.Available && this.forcedMovement.IsInCutscene);
    }

    private void RegisterBoolGetter(string name, Func<bool> getter)
    {
        this.plugin.GetIpcProvider<bool>(name).RegisterFunc(getter);
        this.ipcUnregister.Add(() => this.plugin.GetIpcProvider<bool>(name).UnregisterFunc());
    }

    private void RegisterBoolSetter(string name, Action<bool> setter)
    {
        this.plugin.GetIpcProvider<bool, object>(name).RegisterAction(setter);
        this.ipcUnregister.Add(() => this.plugin.GetIpcProvider<bool, object>(name).UnregisterAction());
    }

    private void RegisterIpc()
    {
        // 新主命名空间：供自动深读等进程内插件读取状态、单独开关，或在过场/机制期间整体放行。
        this.RegisterBoolGetter("Unshaken.IsEnabled", () => this.config.Enabled);
        this.RegisterBoolGetter("Unshaken.IsPaused", () => this.IsPausedNow);
        this.RegisterBoolGetter("Unshaken.IsTemporarilySuspended", () => this.IsPausedNow);
        this.RegisterBoolSetter("Unshaken.SetEnabled", this.SetEnabled);
        this.RegisterBoolSetter("Unshaken.SetTemporarilySuspended", this.SetTemporarilySuspended);
        this.RegisterBoolGetter("Unshaken.IsKnockbackEnabled", () => this.config.Knockback);
        this.RegisterBoolGetter("Unshaken.IsDrawInEnabled", () => this.config.DrawIn);
        this.RegisterBoolGetter("Unshaken.IsForcedMovementEnabled", () => this.config.ForcedMovement);
        this.RegisterBoolGetter("Unshaken.IsMisdirectionEnabled", () => this.config.Misdirection);
        this.RegisterBoolGetter("Unshaken.IsKnockbackBlocking", () => this.actionEffects.IsKnockbackActive);
        this.RegisterBoolGetter("Unshaken.IsDrawInBlocking", () => this.actionEffects.IsDrawInActive);
        this.RegisterBoolGetter("Unshaken.IsForcedMovementBlocking", () => this.forcedMovement.IsBlockingActive);
        this.RegisterBoolGetter("Unshaken.IsMisdirectionBlocking", () => this.misdirection.IsBlockingActive);
        this.RegisterBoolGetter("Unshaken.IsActionEffectsAvailable", () => this.actionEffects.Available);
        this.RegisterBoolGetter("Unshaken.IsForcedMovementAvailable", () => this.forcedMovement.Available);
        this.RegisterBoolGetter("Unshaken.IsMisdirectionAvailable", () => this.misdirection.Available);
        this.RegisterBoolSetter("Unshaken.SetKnockbackEnabled", value => this.SetFeatureEnabled(GuardFeature.Knockback, value));
        this.RegisterBoolSetter("Unshaken.SetDrawInEnabled", value => this.SetFeatureEnabled(GuardFeature.DrawIn, value));
        this.RegisterBoolSetter("Unshaken.SetForcedMovementEnabled", value => this.SetFeatureEnabled(GuardFeature.ForcedMovement, value));
        this.RegisterBoolSetter("Unshaken.SetMisdirectionEnabled", value => this.SetFeatureEnabled(GuardFeature.Misdirection, value));

        // 原 ForceMoveGuard 0.x 的 IPC 名称保留为兼容层；旧调用方无需改动即可控制合并后的总开关与临时放行。
        this.RegisterBoolGetter("ForceMoveGuard.IsBlocking", () => this.forcedMovement.IsBlockingActive);
        this.RegisterBoolGetter("ForceMoveGuard.IsEnabled", () => this.config.Enabled);
        this.RegisterBoolGetter("ForceMoveGuard.IsTemporarilySuspended", () => this.IsPausedNow);
        this.RegisterBoolSetter("ForceMoveGuard.SetEnabled", this.SetEnabled);
        this.RegisterBoolSetter("ForceMoveGuard.SetTemporarilySuspended", this.SetTemporarilySuspended);
        this.RegisterBoolGetter("ForceMoveGuard.IsMisdirectionBlocking", () => this.misdirection.IsBlockingActive);
        this.RegisterBoolGetter("ForceMoveGuard.IsMisdirectionAvailable", () => this.misdirection.Available);
        this.RegisterBoolGetter("ForceMoveGuard.IsMisdirectionEnabled", () => this.config.Misdirection);
        this.RegisterBoolSetter("ForceMoveGuard.SetMisdirectionEnabled", value => this.SetFeatureEnabled(GuardFeature.Misdirection, value));
    }

    private void UnregisterIpc()
    {
        foreach (var unregister in this.ipcUnregister)
        {
            try
            {
                unregister();
            }
            catch (Exception ex)
            {
                this.log.Warning(ex, $"[{DisplayName}] 注销 IPC 失败。");
            }
        }

        this.ipcUnregister.Clear();
    }

    internal void OpenConfigUi()
    {
        this.mainWindow.IsOpen = true;
    }

    private void OnFrameworkUpdate(IFramework _)
    {
        if (this.disposed)
        {
            return;
        }

        if (this.state.CompatibilityError != null) return;

        // 先刷新本地玩家地址并发布统一状态，原生 Hook 只会看到当前生效的防护。
        this.misdirection.UpdateLocalPlayer();
        this.PublishRuntime();

        var hotkey = (VirtualKey)this.config.PauseHotkey;
        var usable = hotkey != VirtualKey.NO_KEY && this.config.PauseHotkey != 0 && Enum.IsDefined(hotkey);
        var down = usable && this.keyState[hotkey];
        if (down && !this.wasHotkeyDown && this.config.Enabled && !this.mainWindow.AwaitingHotkey)
        {
            if (this.IsPausedNow)
            {
                this.Resume();
                this.chat.Print(this.GetStatusText(), DisplayName);
            }
            else
            {
                this.SuspendIndefinitely();
                this.chat.Print("已临时放行四项防护；再按一次热键或输入 /unshaken resume 恢复。", DisplayName);
            }
        }

        this.wasHotkeyDown = down;
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.framework.Update -= this.OnFrameworkUpdate;
        this.plugin.UiBuilder.Draw -= this.windowSystem.Draw;
        this.plugin.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        this.plugin.UiBuilder.OpenMainUi -= this.OpenConfigUi;
        foreach (var command in this.registeredCommands)
        {
            this.commands.RemoveHandler(command);
        }

        this.registeredCommands.Clear();
        this.state.Publish(GuardFeature.None);
        this.UnregisterIpc();
        this.actionEffects.Dispose();
        this.forcedMovement.Dispose();
        this.misdirection.Dispose();
        this.log.Information($"[{DisplayName}] 已卸载。");
    }
}
