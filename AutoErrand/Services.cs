using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AutoErrand;

internal static class Svc
{
    public static Configuration Config { get; set; } = new();
    public static IDalamudPluginInterface PluginInterface { get; set; } = null!;
    public static IClientState ClientState { get; set; } = null!;
    public static ICommandManager CommandManager { get; set; } = null!;
    public static IFramework Framework { get; set; } = null!;
    public static IGameGui GameGui { get; set; } = null!;
    public static IObjectTable Objects { get; set; } = null!;
    public static ITargetManager Targets { get; set; } = null!;
    public static IDataManager Data { get; set; } = null!;
    public static IPluginLog Log { get; set; } = null!;
    public static IChatGui ChatGui { get; set; } = null!;
    public static ICondition Condition { get; set; } = null!;
    public static IAddonLifecycle AddonLifecycle { get; set; } = null!;

    public static void SaveConfig() => PluginInterface.SavePluginConfig(Config);
}
