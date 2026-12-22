using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Runtime.InteropServices;
using WeiyueSearch.Core;
using WeiyueSearch.Services;
using WeiyueSearch.UI;

namespace WeiyueSearch;

public sealed class PluginServices
{
    // Dalamud fills the [PluginService] properties when Plugin calls pluginInterface.Create<PluginServices>().
    public IDalamudPluginInterface PluginInterface { get; set; } = null!;
    public IUiBuilder UiBuilder => this.PluginInterface.UiBuilder;
    [PluginService] public IFramework Framework { get; set; } = null!;
    [PluginService] public ICommandManager Commands { get; set; } = null!;
    [PluginService] public IDataManager Data { get; set; } = null!;
    [PluginService] public ITextureProvider Textures { get; set; } = null!;
    [PluginService] public IObjectTable Objects { get; set; } = null!;
    [PluginService] public IKeyState Keys { get; set; } = null!;
    [PluginService] public IPluginLog Log { get; set; } = null!;
    [PluginService] public IGameGui GameGui { get; set; } = null!;
    internal StorageTracker Storage { get; set; } = null!;
    [PluginService] public IPlayerState PlayerState { get; set; } = null!;
    [PluginService] public IClientState ClientState { get; set; } = null!;
}

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/isearchbar";
    private const int MouseLeftKey = 0x01;
    private const int MouseRightKey = 0x02;

    private readonly PluginServices services;
    private readonly UniversalisClient universalis;
    private readonly MainWindow mainWindow;
    private readonly WindowSystem windowSystem;
    private readonly HashSet<int> dalamudKeys;
    private readonly HashSet<int> supportedKeys;
    private Configuration configuration;
    private bool hotkeyWasDown;
    private bool captureAwaitingRelease;
    private bool captureWasActive;

    public string Name => "卫月速搜";

    public Plugin(IDalamudPluginInterface pluginInterface)
        : this(CreateServices(pluginInterface))
    {
    }

    private static PluginServices CreateServices(IDalamudPluginInterface pluginInterface)
    {
        var services = pluginInterface.Create<PluginServices>()
            ?? throw new InvalidOperationException("Dalamud could not create the Weiyue Search service container.");
        services.PluginInterface = pluginInterface;
        return services;
    }

    internal Plugin(PluginServices services)
    {
        this.services = services;
        this.universalis = new UniversalisClient();
        var worlds = WorldDirectory.Default;
        var items = BuildItems(services.Data);
        // Only immutable snapshots and embedded resources are accessed off the game thread.
        var index = Task.Run(() => new SearchIndex(items));
        var wiki = Task.Run(ItemWiki.LoadDefault);
        // Dalamud's key indexer throws for keys it does not track. Ask it which keys are
        // available instead of probing the whole virtual-key range, and only expose those
        // to capture/matching. This includes extended keys such as mouse buttons 4/5.
        this.dalamudKeys = services.Keys.GetValidVirtualKeys()
            .Concat(services.Keys.GetExtendedVirtualKeys())
            .Select(key => (int)key)
            .ToHashSet();
        // Dalamud deliberately excludes left/right mouse from its extended key buffer.
        // Read those two buttons as a foreground-only fallback so any mouse button can
        // be recorded without probing unsupported Dalamud key codes.
        this.supportedKeys = new HashSet<int>(this.dalamudKeys) { MouseLeftKey, MouseRightKey };
        this.configuration = services.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.configuration.Hotkey = HotkeyLogic.Sanitize(this.configuration.Hotkey, this.supportedKeys);
        var mapMarkers = new MapMarkerService(
            services.Framework, services.GameGui, services.ClientState, services.Objects, services.Data, services.Log);
        services.Storage = new StorageTracker(services);
        this.mainWindow = new MainWindow(services, index, items, worlds, this.universalis, wiki, mapMarkers, this.configuration);
        this.windowSystem = new WindowSystem("WeiyueSearch");
        this.windowSystem.AddWindow(this.mainWindow);

        services.UiBuilder.Draw += this.windowSystem.Draw;
        services.UiBuilder.OpenMainUi += this.OpenFromUi;
        services.UiBuilder.OpenConfigUi += this.OpenFromUi;
        services.Framework.Update += this.OnFrameworkUpdate;
        services.Commands.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "打开或关闭卫月速搜物品搜索栏。用法：/isearchbar。默认快捷键 Alt+I，可在窗口右上角自定义键盘或鼠标热键。",
            ShowInHelp = true,
        });

        services.Log.Information("Weiyue Search loaded with {ItemCount} searchable items; summon hotkey: {Hotkey}; supported keys: {KeyCount}.",
            items.Count, HotkeyLogic.Format(this.configuration.Hotkey), this.supportedKeys.Count);
    }

    private static IReadOnlyList<ItemRecord> BuildItems(IDataManager data)
    {
        var items = new List<ItemRecord>(52_000);
        foreach (var row in data.GetExcelSheet<Lumina.Excel.Sheets.Item>())
        {
            var rawName = row.Name.ToString();
            if (!ItemCatalog.IsSearchable(row.RowId, rawName))
                continue;

            var name = rawName.Trim();
            var marketable = ItemCatalog.IsMarketable(row.IsUntradable, row.ItemSearchCategory.RowId);
            items.Add(new ItemRecord(
                row.RowId,
                name,
                marketable,
                row.Icon,
                (byte)row.Rarity,
                marketable && row.CanBeHq));
        }
        return items;
    }

    private void OpenFromUi() => this.mainWindow.OpenSearch();

    private void OnCommand(string command, string arguments) => this.mainWindow.ToggleSearch();

    private void SaveConfiguration() => this.services.PluginInterface.SavePluginConfig(this.configuration);

    private void OnFrameworkUpdate(IFramework framework)
    {
        this.services.Storage.Tick();
        try
        {
            if (this.mainWindow.IsCapturingHotkey)
            {
                if (!this.mainWindow.IsOpen)
                {
                    this.mainWindow.CancelHotkeyCapture();
                    return;
                }

                // Do not immediately capture the button press that opened capture mode.
                if (!this.captureWasActive)
                {
                    this.captureWasActive = true;
                    this.captureAwaitingRelease = true;
                }
                this.hotkeyWasDown = true;
                if (this.captureAwaitingRelease)
                {
                    if (!HotkeyLogic.AnyTriggerDown(this.IsKeyDown))
                        this.captureAwaitingRelease = false;
                    return;
                }

                if (this.IsKeyDown((int)VirtualKey.ESCAPE))
                {
                    this.mainWindow.CancelHotkeyCapture();
                    this.captureWasActive = false;
                    return;
                }

                var captured = HotkeyLogic.TryCapture(this.IsKeyDown);
                if (captured != null)
                {
                    this.configuration.Hotkey = captured;
                    try
                    {
                        this.SaveConfiguration();
                    }
                    catch (Exception ex)
                    {
                        this.services.Log.Warning(ex, "Saved hotkey could not be written to disk.");
                    }
                    this.mainWindow.CompleteHotkeyCapture(captured);
                    this.captureWasActive = false;
                    this.services.Log.Information("Weiyue Search hotkey changed to {Hotkey}.", HotkeyLogic.Format(captured));
                }
                return;
            }

            this.captureWasActive = false;
            var down = HotkeyLogic.IsPressed(this.configuration.Hotkey, this.IsKeyDown);
            if (down && !this.hotkeyWasDown)
                this.mainWindow.ToggleSearch();
            this.hotkeyWasDown = down;
        }
        catch (Exception ex)
        {
            this.services.Log.Debug(ex, "Hotkey polling failed.");
        }
    }

    private bool IsKeyDown(int keyCode)
    {
        if (this.dalamudKeys.Contains(keyCode))
            return this.services.Keys[(VirtualKey)keyCode];
        if (keyCode is not (MouseLeftKey or MouseRightKey))
            return false;

        // The native mouse fallback is only active while this game process owns the
        // foreground window, so right-clicking another application cannot open the bar.
        return IsGameWindowForeground() && (GetAsyncKeyState(keyCode) & 0x8000) != 0;
    }

    private static bool IsGameWindowForeground()
    {
        var foreground = GetForegroundWindow();
        if (foreground == nint.Zero)
            return false;
        _ = GetWindowThreadProcessId(foreground, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    public void Dispose()
    {
        this.services.UiBuilder.Draw -= this.windowSystem.Draw;
        this.services.UiBuilder.OpenMainUi -= this.OpenFromUi;
        this.services.UiBuilder.OpenConfigUi -= this.OpenFromUi;
        this.services.Framework.Update -= this.OnFrameworkUpdate;
        this.services.Commands.RemoveHandler(CommandName);
        this.windowSystem.RemoveAllWindows();
        this.services.Storage.Dispose();
        this.mainWindow.Dispose();
        this.universalis.Dispose();
    }
}
