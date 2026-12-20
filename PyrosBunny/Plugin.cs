using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace PyrosBunny;

public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface plugin;
    private readonly BunnyRuntime runtime;

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IClientState client, IObjectTable objects, IToastGui toasts, IChatGui chat, IGameGui gui,
        ICondition conditions, IPluginLog log, IFateTable fates, ITargetManager targets, IPlayerState playerState,
        IJobGauges gauges, IDataManager data, IBuddyList buddies, IGameInteropProvider interop, ISigScanner signatures)
    {
        this.plugin=plugin;
        runtime=new BunnyRuntime(plugin, commands, framework, client, objects, toasts, chat, gui,
            conditions, log, fates, targets, playerState, gauges, data,
            plugin.GetPluginConfig() as Configuration ?? new Configuration(),
            settings=>plugin.SavePluginConfig(settings), new VNavmesh(plugin), interop:interop, signatures:signatures, buddies:buddies);
        try
        {
            plugin.UiBuilder.Draw += runtime.DrawWindow;
            plugin.UiBuilder.OpenMainUi += runtime.Open;
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        plugin.UiBuilder.Draw -= runtime.DrawWindow;
        plugin.UiBuilder.OpenMainUi -= runtime.Open;
        runtime.Dispose();
    }
}
