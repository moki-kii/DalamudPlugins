using AutoErrand.Automation;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Command;
using Dalamud.Game.Config;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using System;

namespace AutoErrand;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog LogService { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatService { get; private set; } = null!;
    [PluginService] internal static ICondition ConditionService { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycleService { get; private set; } = null!;

    private const string CommandName = "/autoerrand";
    private long nextTickAt;
    private uint? savedInactiveLimit;
    private bool backgroundProcessing;
    private long retryRestoreAt;

    internal string RetainerStatus => this.retainerAutomation.Status;
    internal string GcStatus => this.Gc.Status;

    public string Name => "AutoErrand";

    private readonly Configuration configuration;
    private readonly WindowSystem windowSystem = new("AutoErrand");
    private readonly MainWindow mainWindow;
    private readonly RetainerAutomation retainerAutomation = new();
    internal GcAutomation Gc { get; } = new();
    private readonly MinimizedWindow minimizedWindow = new();

    public Plugin()
    {
        Svc.PluginInterface = PluginInterface;
        Svc.ClientState = ClientState;
        Svc.CommandManager = CommandManager;
        Svc.Framework = Framework;
        Svc.GameGui = GameGui;
        Svc.Objects = ObjectTable;
        Svc.Targets = TargetManager;
        Svc.Data = DataManager;
        Svc.Log = LogService;
        Svc.ChatGui = ChatService;
        Svc.Condition = ConditionService;
        Svc.AddonLifecycle = AddonLifecycleService;

        this.configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Sanitize(this.configuration);
        Svc.Config = this.configuration;

        Svc.AddonLifecycle.RegisterListener(AddonEvent.PreSetup, GameUi.GrandCompanySupplyList, OnGcSupplyListPreSetup);

        this.mainWindow = new MainWindow(this.configuration, this)
        {
            IsOpen = false,
        };
        this.windowSystem.AddWindow(this.mainWindow);

        PluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
        PluginInterface.UiBuilder.Draw += mainWindow.DrawDelivery;
        PluginInterface.UiBuilder.OpenConfigUi += this.OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += this.OpenConfigUi;

        CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "打开 AutoErrand 窗口。用法: /autoerrand [on|off]",
        });

        Framework.Update += this.OnFrameworkUpdate;

        LogService.Information($"[AutoErrand] 已加载。自动雇员={this.configuration.AutoRetainers} 军票确认面板={this.configuration.AutoGcHandin} 兑换物品={this.configuration.ExchangeItemId}x{this.configuration.ExchangeQuantity}");
    }

    internal void SaveConfig()
    {
        Svc.SaveConfig();
    }

    private static void Sanitize(Configuration config)
    {
        if (config.ExchangeQuantity < 0) config.ExchangeQuantity = 0;
        if (config.ExchangeQuantity > 999) config.ExchangeQuantity = 999;
        config.ExpertDeliveryFilter = Math.Clamp(config.ExpertDeliveryFilter, 0, 2);
    }

    /// <summary>在专家交付列表创建前设置三个筛选选项之一，使列表直接按配置筛选。</summary>
    private unsafe void OnGcSupplyListPreSetup(AddonEvent type, AddonArgs args)
    {
        try
        {
            mainWindow.ResetDelivery();
            if (args.Addon.IsNull || !configuration.Enabled || !configuration.AutoGcHandin) return;
            var addon = (AddonGrandCompanySupplyList*)args.Addon.Address;
            addon->SelectedFilter = Gc.OnSupplySetup(configuration.ExpertDeliveryFilter);
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "设置专家交付筛选失败");
        }
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "on":
                this.configuration.Enabled = true;
                this.SaveConfig();
                Svc.ChatGui.Print("[AutoErrand] 已启用。");
                break;
            case "off":
                this.configuration.Enabled = false;
                minimizedWindow.Observe(0, 0);
                UpdateBackgroundLimit(false);
                this.retainerAutomation.Reset();
                this.Gc.Reset();
                this.SaveConfig();
                Svc.ChatGui.Print("[AutoErrand] 已停用。");
                break;
            default:
                this.OpenConfigUi();
                break;
        }
    }

    private void OpenConfigUi()
    {
        this.mainWindow.IsOpen = true;
    }

    private unsafe void UpdateBackgroundLimit(bool processing, bool minimized = false)
    {
        var game = processing ? FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance() : null;
        var active = processing && (minimized || (game != null && game->WindowInactive));
        if (active == backgroundProcessing && (active || !savedInactiveLimit.HasValue)) return;
        backgroundProcessing = active;
        const SystemConfigOption option = SystemConfigOption.FPSInActive;
        try
        {
            if (active)
            {
                if (savedInactiveLimit == null && GameConfig.TryGet(option, out uint value) && value != 0)
                {
                    savedInactiveLimit = value;
                    GameConfig.Set(option, 0u);
                }
            }
            else if (savedInactiveLimit is uint original && Environment.TickCount64 >= retryRestoreAt)
            {
                // 玩家或其他插件已经改回限帧时，不覆盖其选择。
                if (!GameConfig.TryGet(option, out uint current) || current == 0)
                    GameConfig.Set(option, original);
                savedInactiveLimit = null;
            }
        }
        catch (Exception e)
        {
            retryRestoreAt = active ? 0 : Environment.TickCount64 + 5000;
            LogService.Warning(e, "调整后台限帧失败，自动化流程继续使用低帧率超时保护。");
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn || !this.configuration.Enabled)
        {
            minimizedWindow.Observe(0, 0);
            UpdateBackgroundLimit(false);
            if (retainerAutomation.IsActive) retainerAutomation.Reset();
            if (Gc.IsBusy) Gc.Reset();
            return;
        }

        // 12.5 Hz 足够完成界面操作，避免每个渲染帧重复查询全部 addon 和解析文本。
        var now = Environment.TickCount64;
        if (now < this.nextTickAt) return;
        this.nextTickAt = now + 80;

        this.retainerAutomation.Tick();
        this.Gc.Tick();
        var monitoring = retainerAutomation.IsActive || Gc.IsBusy;
        var minimized = minimizedWindow.Observe(monitoring ? PluginInterface.UiBuilder.WindowHandlePtr : 0, now);
        UpdateBackgroundLimit(retainerAutomation.IsProcessing || Gc.IsProcessing, minimized);
    }

    public void Dispose()
    {
        Framework.Update -= this.OnFrameworkUpdate;
        minimizedWindow.Dispose();
        retryRestoreAt = 0;
        UpdateBackgroundLimit(false);
        PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= mainWindow.DrawDelivery;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= this.OpenConfigUi;
        CommandManager.RemoveHandler(CommandName);
        Svc.AddonLifecycle.UnregisterListener(AddonEvent.PreSetup, GameUi.GrandCompanySupplyList, OnGcSupplyListPreSetup);

        this.retainerAutomation.Reset();
        this.Gc.Reset();
        this.SaveConfig();

        LogService.Information("[AutoErrand] 已卸载。");
    }
}
