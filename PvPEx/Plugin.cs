using System.Globalization;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;
using AMDelegates = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Delegates;
using SMDelegates = FFXIVClientStructs.FFXIV.Client.Game.StatusManager.Delegates;

namespace PvPEx;

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private const string Command = "/pvpex";
    private const string TargetGameVersion = "2026.11.25.0000.0000";

    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly IGameInteropProvider interop;
    private readonly IGameGui gameGui;
    private readonly IDataManager data;
    private readonly Configuration config;
    private readonly bool registered;
    private readonly EspOverlay esp;

    private bool visible;
    private string statusEditBuffer;
    private string lastCcString = "\0";
    private readonly List<string> initErrors = new();

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IChatGui chat,
        IClientState client, IObjectTable objects, IFramework framework, IPluginLog log,
        IGameInteropProvider interop, IGameGui gameGui, IDataManager data)
    {
        this.plugin = plugin;
        this.commands = commands;
        this.chat = chat;
        this.client = client;
        this.objects = objects;
        this.framework = framework;
        this.log = log;
        this.interop = interop;
        this.gameGui = gameGui;
        this.data = data;

        config = plugin.GetPluginConfig() as Configuration ?? new Configuration();
        statusEditBuffer = config.CcStatusIds ?? string.Empty;
        esp = new EspOverlay(objects, gameGui, data, log);

        registered = commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "PvP实验室设置。on / off / status / tp（传送到目标）/ tpx X Y Z。",
        });
        if (!registered)
            log.Warning("命令 /pvpex 已被占用，请从插件设置打开面板。");

        plugin.UiBuilder.OpenConfigUi += Open;
        plugin.UiBuilder.Draw += Draw;
        framework.Update += Update;

        // 软版本提示：FFXIVClientStructs 偏移随版本变化，钩子地址由签名解析，字段偏移则依赖当前版本。
        try
        {
            var exe = Environment.ProcessPath;
            if (exe != null)
            {
                var verFile = Path.Combine(Path.GetDirectoryName(exe)!, "ffxivgame.ver");
                if (File.Exists(verFile) && File.ReadAllText(verFile).Trim() != TargetGameVersion)
                    initErrors.Add($"客户端版本与开发目标 {TargetGameVersion} 不同，结构体偏移可能失效，请谨慎使用。");
            }
        }
        catch
        {
            // 版本提示失败不影响功能
        }

        RefreshBlockedStatuses();
        InitializeHooks();
        InitializeDiagnostics();
    }

    private void Open() => visible = true;

    private void Update(IFramework _)
    {
        try
        {
            var local = objects.LocalPlayer;
            var inPvp = config.Enabled && client.IsLoggedIn && client.IsPvP && local != null;
            LogModeIfChanged(local, inPvp);

            UpdateEffectSnapshot(inPvp ? local!.EntityId : 0, inPvp);
            UpdateStatusFilter(inPvp ? local : null, inPvp);

            if (inPvp && local != null)
            {
                ApplyActionTweaks(local, config.NoCooldown, config.NoAnimationLock, config.InstantCast);
                ApplyFallGuard(local, config);
            }
            else
            {
                cooldownBypassActive = false;
                castAcceleratedThisCast = false;
                fallWasEnabled = false;
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "PvPEx 更新异常");
        }
    }

    private void Save()
    {
        try
        {
            plugin.SavePluginConfig(config);
        }
        catch (Exception ex)
        {
            log.Error(ex, "无法保存 PvPEx 设置");
            chat.PrintError("[PvP实验室] 设置仅本次生效，无法保存。", "PvP实验室");
        }
    }

    private void OnCommand(string command, string args)
    {
        var parts = args.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            visible = true;
            return;
        }

        switch (parts[0].ToLowerInvariant())
        {
            case "on":
                config.Enabled = true;
                Save();
                Print(StatusLine());
                break;
            case "off":
                config.Enabled = false;
                Save();
                Print("已关闭总开关，所有功能待机（ESP 同步隐藏）。");
                break;
            case "status":
                Print(StatusLine());
                break;
            case "tp":
                TeleportToTarget();
                break;
            case "tpx":
                if (parts.Length == 4 &&
                    float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                    float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                    float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                    DoTeleport(new Vector3(x, y, z), "坐标");
                else
                    Print("用法：/pvpex tpx X Y Z");
                break;
            default:
                Print("/pvpex [on | off | status | tp | tpx X Y Z]，不加参数打开设置面板。");
                break;
        }
    }

    private string StatusLine()
    {
        if (!config.Enabled) return "已关闭";
        if (!client.IsLoggedIn) return "未登录";
        if (!client.IsPvP) return "等待进入 PVP 区域（当前待机）";
        var active = new List<string>();
        if (config.AntiKnockback) active.Add("防击退");
        if (config.AntiDrawIn) active.Add("防吸引");
        if (config.StatusFilter) active.Add($"状态过滤({blockedStatuses.Length})");
        if (config.NoCooldown) active.Add("无复唱");
        if (config.NoAnimationLock) active.Add("无动画锁");
        if (config.InstantCast) active.Add("瞬发读条");
        if (config.NoFallDamage) active.Add("防坠落");
        if (config.TeleportEnabled) active.Add("传送");
        if (config.EspEnabled) active.Add("ESP");
        var text = active.Count == 0 ? "PVP区域运行中，未勾选任何功能" : "PVP区域运行中：" + string.Join("、", active);
        if (initErrors.Count > 0) text += $"（{initErrors.Count} 条初始化提示）";
        return text;
    }

    private void Print(string msg) => chat.Print($"[PvP实验室] {msg}", "PvP实验室");

    public void Dispose()
    {
        LogSessionEnd("dispose");
        framework.Update -= Update;
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenConfigUi -= Open;
        Volatile.Write(ref effectSnapshot, 0);
        Volatile.Write(ref localStatusManager, 0);
        statusFilterActive = false;
        cooldownBypassActive = false;
        DisposeHooks();
        if (registered)
            commands.RemoveHandler(Command);
    }
}
