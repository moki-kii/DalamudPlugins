using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace SpeedUp;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInteropProvider { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/speedup";

    public string Name => "SpeedUp";

    private readonly Configuration configuration;
    private readonly SpeedManager speedManager;
    private readonly WindowSystem windowSystem = new("SpeedUp");
    private readonly MainWindow mainWindow;

    public Plugin()
    {
        this.configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Sanitize(this.configuration);

        // 旧国服 6.4 默认偏移迁移到国服 7.x (2026.11.25) 的新偏移。
        if (this.configuration.Offset == 0x214A218)
        {
            this.configuration.Offset = 0x2AA7B98;
            PluginInterface.SavePluginConfig(this.configuration);
        }

        // 旧版检测半径上限是 50 米，已调到上限的配置升级到新默认值 100 米。
        if (this.configuration.PlayerCheckRadius == 50f)
        {
            this.configuration.PlayerCheckRadius = 100f;
            PluginInterface.SavePluginConfig(this.configuration);
        }

        this.speedManager = new SpeedManager(this.configuration, GameInteropProvider, ClientState, ObjectTable, PartyList, KeyState, Log);
        this.mainWindow = new MainWindow(this.configuration, this.speedManager, ClientState, KeyState, this.SaveConfig);

        this.windowSystem.AddWindow(this.mainWindow);

        PluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi += this.OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += this.OpenConfigUi;

        CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "打开移速插件窗口。用法: /speedup [on|off|toggle]",
        });

        Framework.Update += this.OnFrameworkUpdate;

        Log.Information($"[SpeedUp] 已加载（Hook 方式），移速 Hook {(this.speedManager.HookAvailable ? $"已安装于 0x{this.speedManager.HookAddress.ToInt64():X}" : "未安装")}，按住加速倍率 {this.configuration.Multiplier:0.00}x，附近玩家检测半径 {this.configuration.PlayerCheckRadius:0} 米，忽略小队队员 {this.configuration.IgnorePartyMembers}。");
    }

    private static void Sanitize(Configuration config)
    {
        if (config.Multiplier < 0.1f || config.Multiplier > 10f)
        {
            config.Multiplier = 2.0f;
        }

        if (config.PlayerCheckRadius < 1f || config.PlayerCheckRadius > 200f)
        {
            config.PlayerCheckRadius = 100f;
        }

        if (config.HotkeyKey < 0 || config.HotkeyKey > 254)
        {
            config.HotkeyKey = 16;
        }
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "on":
                this.configuration.Enabled = true;
                this.SaveConfig();
                ChatGui.Print("[SpeedUp] 已启用移速修改。");
                break;
            case "off":
                this.configuration.Enabled = false;
                this.speedManager.Restore();
                this.SaveConfig();
                ChatGui.Print("[SpeedUp] 已关闭移速修改。");
                break;
            case "toggle":
                this.configuration.Enabled = !this.configuration.Enabled;
                if (!this.configuration.Enabled)
                {
                    this.speedManager.Restore();
                }

                this.SaveConfig();
                ChatGui.Print($"[SpeedUp] 移速修改已{(this.configuration.Enabled ? "启用" : "关闭")}。");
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
        this.speedManager.Update();
    }

    private void SaveConfig()
    {
        PluginInterface.SavePluginConfig(this.configuration);
    }

    public void Dispose()
    {
        Framework.Update -= this.OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= this.OpenConfigUi;
        CommandManager.RemoveHandler(CommandName);

        this.speedManager.Dispose();
        this.SaveConfig();

        Log.Information("[SpeedUp] 已卸载。");
    }
}
