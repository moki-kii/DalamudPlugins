using AutoErrand.Automation;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Command;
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

    internal string RetainerStatus => this.retainerAutomation.Status;
    internal string GcStatus => this.gcAutomation.Status;

    public string Name => "AutoErrand";

    private readonly Configuration configuration;
    private readonly WindowSystem windowSystem = new("AutoErrand");
    private readonly MainWindow mainWindow;
    private readonly RetainerAutomation retainerAutomation = new();
    private readonly GcAutomation gcAutomation = new();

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
        PluginInterface.UiBuilder.OpenConfigUi += this.OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += this.OpenConfigUi;

        CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "打开 AutoErrand 窗口。用法: /autoerrand [on|off]",
        });

        Framework.Update += this.OnFrameworkUpdate;

        LogService.Information($"[AutoErrand] 已加载。自动雇员={this.configuration.AutoRetainers} 自动军票={this.configuration.AutoGcHandin} 允许HQ={this.configuration.AllowHq} 兑换物品={this.configuration.ExchangeItemId}x{this.configuration.ExchangeQuantity}");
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
    private static unsafe void OnGcSupplyListPreSetup(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (args.Addon.IsNull) return;
            var addon = (AddonGrandCompanySupplyList*)args.Addon.Address;
            addon->SelectedFilter = Math.Clamp(Svc.Config.ExpertDeliveryFilter, 0, 2);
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
                this.retainerAutomation.Reset();
                this.gcAutomation.Reset();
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

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn) return;
        if (!this.configuration.Enabled)
        {
            return;
        }

        // 12.5 Hz 足够完成界面操作，避免每个渲染帧重复查询全部 addon 和解析文本。
        var now = Environment.TickCount64;
        if (now < this.nextTickAt) return;
        this.nextTickAt = now + 80;

        this.retainerAutomation.Tick();
        this.gcAutomation.Tick();
    }

    public void Dispose()
    {
        Framework.Update -= this.OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= this.OpenConfigUi;
        CommandManager.RemoveHandler(CommandName);
        Svc.AddonLifecycle.UnregisterListener(AddonEvent.PreSetup, GameUi.GrandCompanySupplyList, OnGcSupplyListPreSetup);

        this.retainerAutomation.Reset();
        this.gcAutomation.Reset();
        this.SaveConfig();

        LogService.Information("[AutoErrand] 已卸载。");
    }
}
