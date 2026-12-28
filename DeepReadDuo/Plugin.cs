using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;
using DeepReadDuo.Services;
using DeepReadDuo.UI;

namespace DeepReadDuo;

public sealed class Plugin : IDalamudPlugin
{
    public const string CommandName = "/duodr";
    public const string VersionLabel = "1.0.13";
    public string Name => "DeepReadDuo";

    internal static ICondition Conditions { get; private set; } = null!;
    public static IObjectTable ObjectTable { get; private set; } = null!;
    public static ITargetManager TargetManager { get; private set; } = null!;

    private readonly CharacterProfiles<Configuration> profiles;
    private readonly IPlayerState player;
    private readonly IClientState client;
    private ulong CurrentId=>client.IsLoggedIn && player.IsLoaded ? player.ContentId : 0;
    public Configuration Configuration=>profiles.Settings;
    internal bool Ready=>profiles.Matches(CurrentId);
    internal string ProfileLabel=>profiles.Label;
    internal string ProfileError=>profiles.Error;
    internal RepairLog? RepairDiagnostics=>profiles.RepairDiagnostics;
    internal LocalObservationLog ObservationLog=>profiles.Log ?? throw new InvalidOperationException("未绑定角色日志");
    public BossModPreferenceProbe BossModPreference { get; } = new();
    internal ExclusiveActions Exclusive { get; }
    internal ExternalAutomation External { get; }
    public BossModControlLease BossModControl { get; }
    public RotationHost Rotation { get; }
    internal DutyAssistHooks DutyBoost { get; }
    public Coordinator Coordinator { get; }
    public DuoWindow Window { get; }
    private readonly FeatureLifetime _lifetime = new();
    private readonly FrameWorkScheduler _scheduler;
    private readonly ICommandManager _commandManager;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        IPluginLog log,
        IObjectTable objectTable,
        ITargetManager targetManager,
        IChatGui chatGui,
        ICommandManager commandManager,
        IFramework framework,
        IPartyList partyList,
        IGameInteropProvider interop, IGameConfig gameConfig, ISigScanner scanner, IPlayerState playerState, ICondition conditions, IGameGui gui, IClientState clientState, IDataManager dataManager)
    {
        Conditions=conditions; ObjectTable = objectTable;
        TargetManager = targetManager;
        player=playerState; client=clientState;
        _commandManager = commandManager;
        _chatGui = chatGui;
        _log = log;
        var cfg = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        cfg.Migrate();
        cfg.Sanitize();
        profiles=new(pluginInterface.GetPluginConfigDirectory(),cfg);
        Rotation = new RotationHost(this, pluginInterface);
        DutyBoost = new DutyAssistHooks(interop, objectTable, conditions, clientState, log);
        Exclusive=new(interop);
        Coordinator = new Coordinator(this, Rotation, pluginInterface, partyList, playerState, clientState, dataManager, interop, gameConfig, scanner,gui);
        BossModControl = new BossModControlLease(new BossModControlIpc(pluginInterface));
        External = new ExternalAutomation(pluginInterface,BossModControl,Notice);
        Window = new DuoWindow(this);
        _scheduler = new FrameWorkScheduler(TimeSpan.FromMilliseconds(4), ex =>
        {
            try { _log.Error("[DeepReadDuo] 周期任务异常（已隔离，其他任务继续）: " + ex.GetType().Name + ": " + ex.Message); }
            catch { }
        });

        // 内部生命周期：登记资源后按逆序撤销，所有帧任务由插件内自持调度器驱动。
        // 先登记 Rotation 再登记 Coordinator，停止时 Coordinator 先释放核心探测，随后 Rotation 再释放适配器。
        _lifetime.Add(Rotation.Dispose);
        _lifetime.Add(DutyBoost.Dispose);
        _lifetime.Add(Exclusive.Dispose);
        _lifetime.Add(External.AeControl.Dispose);
        _lifetime.Add(External.Release);
        _lifetime.Add(Coordinator.Dispose);
        pluginInterface.UiBuilder.Draw += Window.Draw;
        _lifetime.Add(() => pluginInterface.UiBuilder.Draw -= Window.Draw);
        pluginInterface.UiBuilder.OpenMainUi += Window.Toggle;
        _lifetime.Add(() => pluginInterface.UiBuilder.OpenMainUi -= Window.Toggle);
        pluginInterface.UiBuilder.OpenConfigUi += Window.Toggle;
        _lifetime.Add(() => pluginInterface.UiBuilder.OpenConfigUi -= Window.Toggle);
        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "深读商客奇谭本地双人提示面板：/duodr [observe|full|auto|water|stop|slot1|slot2|resetslot]",
            ShowInHelp = true,
        });
        _lifetime.Add(() => commandManager.RemoveHandler(CommandName));
        _chatGui.ChatMessage += OnChatMessage;
        _lifetime.Add(() => _chatGui.ChatMessage -= OnChatMessage);
        _scheduler.Register("observation", Coordinator.Update);
        _lifetime.Add(_scheduler.Dispose);
        framework.Update += OnFrameworkUpdate;
        _lifetime.Add(() => framework.Update -= OnFrameworkUpdate);
        log.Information("[DeepReadDuo] " + VersionLabel + " 已加载，自动战斗默认关闭。接管时可暂停外部寻路和战斗循环。");
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        // 进深读商客奇谭（CFC 1084）自动开启 2.5x 移速与防位移，出本立即自动关闭，不受观察开关影响。
        DutyBoost.Sync(Ready && Configuration.AutoDutyBoost);
        // 观察任务由插件自己的帧调度器驱动；单任务异常被隔离并记录，Coordinator 自己捕获异常并立即停止。
        var id=CurrentId;
        // A territory transition can temporarily hide the player. Do not run actions or change
        // the profile while that happens. A logout or different positive ID always closes the old session.
        if (DuoCombat.Loading) { External.AeControl.Release(); External.Ae.Sync(false,0); Exclusive.Release(); Coordinator.Movement.ReleaseControl(); }
        if(id==0 && client.IsLoggedIn && DuoCombat.Loading) return;
        profiles.Switch(id,() => {
            Coordinator.StopRepairTest();
            Coordinator.Stop("退出或切换角色");
            Rotation.ReleaseProbe();
        });
        if (!DuoCombat.Loading) SyncExternal();
        if(Ready)
        {
            if (Coordinator.IsTestingRepair) Coordinator.UpdateTestRepair();
            _scheduler.RunFrame();
        }
    }

    internal unsafe void SyncExternal()
    {
        var game=FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        var duty=game!=null && game->CurrentContentFinderConditionId==BossCatalog.AdvancedGroupId;
        var scope=PauseScope.For(Ready && Configuration.PauseExternalAutomation,duty,
            Coordinator.Movement.Enabled,Coordinator.Movement.All,Coordinator.Travel.Repair.Active);
        bool repair=scope.Movement && Coordinator.Travel.Repair.Active && Configuration.ExclusiveEncounter &&
            ObjectTable.LocalPlayer is { IsDead:false } && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] && !DuoCombat.Loading;
        if (!repair && (!scope.Combat || !Configuration.ExclusiveEncounter)) Coordinator.Movement.ReleaseControl();
        var controlAe=AeControl.Requested(scope,Coordinator.Combat.Pull,
            Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat],
            ObjectTable.LocalPlayer is { IsDead:false },DuoCombat.Loading);
        var requestSkills=controlAe && Configuration.ExclusiveSkills;
        External.AeControl.Sync(repair || controlAe && Configuration.ExclusiveEncounter,requestSkills,repair);
        Exclusive.Sync(requestSkills);
        External.Ae.Sync(requestSkills,Environment.TickCount64);
        External.Sync(scope,!Configuration.ExclusiveSkills || Exclusive.Failed);
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (!Ready || !Configuration.AutoRepair) return;
        if (message.LogKind is not (XivChatType.Party or XivChatType.CrossParty)) return;
        try
        {
            var senderName = message.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault()?.PlayerName
                ?? message.Sender.TextValue;
            Coordinator.Travel.OnPartyChat(senderName, message.Message.TextValue);
        }
        catch { }
    }

    private void OnCommand(string command, string args)
    {
        var verb = args.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
        if(verb is not ("" or "stop") && !Ready)
        {
            Notice(ProfileError.Length>0?ProfileError:"等待当前角色就绪");
            return;
        }
        switch (verb)
        {
            case "": Window.Toggle(); break;
            case "observe": Notice(Coordinator.BeginObservation() ? "已进入仅本地观察；不移动、不输出" : Coordinator.TrackReason); break;
            case "full": Notice(Coordinator.BeginWater(true,true) ? "自动转场、开箱和战斗已开启，进场就绪 3 秒后开怪，/duodr stop 停止" : Coordinator.TrackReason); break;
            case "auto": Notice(Coordinator.BeginWater(true) ? "三首领进战自动走位和战斗已开启，/duodr stop 停止" : Coordinator.TrackReason); break;
            case "water": Notice(Coordinator.BeginWater() ? "已开启自动拉水线，需本机防击退生效。/duodr stop 停止" : Coordinator.TrackReason); break;
            case "stop": Coordinator.StopRepairTest(); Coordinator.Stop(); Notice("已停止；无残留计划、动作或网络连接"); break;
            case "testrepair": Notice(Coordinator.StartRepairTest() ? "已开始测试：自动传送海都并前往 (6.3, 12.3) 修理装备" : Coordinator.TrackReason); break;
            case "slot1": case "one": SetSlot(DuoSlot.One); break;
            case "slot2": case "two": SetSlot(DuoSlot.Two); break;
            case "resetslot": case "clear": SetSlot(DuoSlot.Unassigned); break;
            default:
                Notice("water 开启自动拉水线。用法 /duodr [observe|full|auto|water|stop|slot1|slot2|resetslot]；旧 host/join/split/stack/follow/rotation 命令已禁用");
                break;
        }
    }

    internal void SetSlot(DuoSlot slot)
    {
        if (Coordinator.Movement.Enabled) Coordinator.Stop("变更槽位");
        Configuration.PreferredSlot = slot;
        if(!SaveConfig()) return;
        Notice(slot == DuoSlot.Unassigned ? "已清除当前角色槽位" : $"当前角色已保存为{slot.Label()}；搭档不会收到通知，也不代表对方已经选位");
    }

    public void Notice(string message)
    {
        try { _chatGui.Print("[深读双人] " + message); } catch { }
    }

    public bool SaveConfig()
    {
        if(profiles.Save(CurrentId)) return true;
        Notice(ProfileError.Length>0?ProfileError:"角色已切换，未保存设置");
        return false;
    }

    public void Dispose()
    {
        try { _lifetime.Dispose(); }
        catch (Exception ex)
        {
            try { _log.Error("[DeepReadDuo] 停止清理出现异常（其余清理已执行）: " + ex.GetType().Name + ": " + ex.Message); }
            catch { }
        }
    }
}
