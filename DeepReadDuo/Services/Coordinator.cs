using System.Text.Json;
using System.Globalization;
using Dalamud.Game.ClientState.Party;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 本地观察会话，可单独启用水线步行。只读观察不控制外部插件，全自动模式由 DuoCombat 派发技能。
/// 每帧重新读取模块、目标、队伍和本机角色；任一读取异常都清空快照并停止。
/// </summary>
public sealed class Coordinator : IDisposable
{
    private const int LogSchemaVersion = 4;
    private readonly RunDiagnostics trace=new();
    private readonly ReplayIndex replays;
    private int startErrors;
    private bool fighting;
    private readonly Plugin _plugin;
    private readonly RotationHost _rotation;
    private readonly BossModuleIpc _ipc;
    private readonly IPartyList _partyList;
    private readonly IPlayerState _playerState;
    private LocalObservationLog _log => _plugin.ObservationLog;
    private readonly RunGate _gate = new();
    private readonly NativeNavigationTrace _navigationTrace = new();
    private readonly LiveHintRuntimeState _hintRuntime = new();
    private long _frame;
    private long _sessionStartMs;
    private readonly LogWriteCadence _logCadence = new();
    private string _lastError = "";
    private ObservationSnapshot? _snapshot;
    private string? _captureId;
    private long _captureStartTick;
    private long _captureStartFrame;
    private long _captureStartedAtMs;
    private int _captureRecords;

    internal IGameGui Gui {get;}
    internal ExpeditionDriver Travel { get; }
    internal DuoCombat Combat { get; }
    internal WaterLinkMovement Movement { get; }
    public bool BeginWater(bool all = false,bool pull = false)
    {
        if (_plugin.Configuration.PreferredSlot is not (DuoSlot.One or DuoSlot.Two))
        {
            TrackReason = "请先选择 slot1 或 slot2";
            return false;
        }
        if (!BeginObservation()) return false;
        if (Movement.Start(all))
        {
            Combat.Pull=all && pull;
            _plugin.SyncExternal();
            return true;
        }
        TrackReason = Movement.Status + "，仅观察";
        return false;
    }

    public DisplacementGuard Guard { get; private set; }
    public RunPhase Phase => _gate.Phase;
    public bool IsObserving => Phase != RunPhase.Stopped;
    public BossProfile? TrackedBoss => _snapshot?.Match.Profile;
    public ObservationSnapshot? Snapshot => _snapshot;
    public IReadOnlyList<LiveHint> CurrentHints { get; private set; } = LiveHintEvaluator.EvaluateAll(null);
    public NativeOutputSignals NativeSignals { get; private set; } = NativeOutputSignals.Unknown;
    public NativeOutputAssessment NativeOutput { get; private set; } = NativeOutputGuard.Evaluate(null);
    public NativeNavigationView NativeNavigation { get; private set; } = NativeNavigationView.Unobserved;
    public string TrackReason { get; private set; } = "尚未开始观察";
    public string RotationStatus => Movement.All ? Combat.Status : _rotation.Status;
    public bool RotationAvailable => Movement.All && _rotation.Available;
    public long Generation => _gate.Generation;
    public string LastError => _lastError;
    public string? ActiveCaptureId => _captureId;
    public string ReplayStatus=>replays.Status;
    public int CaptureRecords => _captureRecords;
    public string LogStatus => !_plugin.Ready ? "等待角色" : !_plugin.Configuration.LogEnabled ? "本地记录已关闭"
        : !string.IsNullOrEmpty(_log.LastError) ? "本地记录写入失败：" + _log.LastError
        : _captureId != null ? $"JSONL {_log.WrittenLines} 行，事件 {trace.Total}，丢弃 {trace.Dropped}，写错 {_log.WriteErrors}（当前捕获 {_captureRecords} 条观察）" : $"本地 JSONL 已写 {_log.WrittenLines} 行";

    public bool IsTestingRepair => Travel.Repair.Active && Travel.Repair.TestMode;
    public string RepairTestStatus => Travel.Repair.Status;

    public bool StartRepairTest()
    {
        if (!_plugin.Ready) { TrackReason = "等待当前角色配置就绪"; return false; }
        if (IsObserving) Stop("切换至修理测试");
        if (!Movement.StartWalkOnly()) { TrackReason = Movement.Status; return false; }
        Travel.Repair.Start(testMode: true);
        return true;
    }

    public void StopRepairTest()
    {
        Travel.Repair.Stop();
        if (!IsObserving) { Movement.Stop(); _plugin.Exclusive.Release(); _plugin.External.Release(); }
    }

    public void UpdateTestRepair()
    {
        if (!IsTestingRepair) return;
        try
        {
            var now = Environment.TickCount64;
            var (walkGoal, completed) = Travel.Repair.Tick(Movement.Manual, now);
            if (completed)
            {
                StopRepairTest();
                _plugin.Notice("自动传送海都并修理测试已完成！");
                return;
            }
            if (walkGoal is { } wg) Movement.DriveWorld(wg, now);
            else Movement.ClearCommand();
        }
        catch (Exception ex)
        {
            StopRepairTest();
            _plugin.Notice("修理测试异常已停止：" + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public Coordinator(Plugin plugin, RotationHost rotation, IDalamudPluginInterface pluginInterface, IPartyList partyList, IPlayerState playerState, IClientState clientState, IDataManager dataManager, IGameInteropProvider interop, IGameConfig config, ISigScanner scanner, IGameGui gui)
    {
        _plugin = plugin;
        replays=new(pluginInterface.GetPluginConfigDirectory());
        _rotation = rotation; Combat=new(rotation,trace,WatchCall,plugin.Exclusive); Gui=gui; Travel=new(gui,scanner,clientState,dataManager,trace);
        _partyList = partyList;
        _playerState = playerState;
        Movement = new(interop, config, scanner);
        Travel.Repair.Control=vendor=>{
            if (plugin.Configuration.PauseExternalAutomation && plugin.Configuration.ExclusiveEncounter)
                Movement.SyncRepair(vendor);
            else Movement.ReleaseControl();
        };
        Travel.Repair.Diagnostics=()=>plugin.Configuration.LogEnabled || plugin.Configuration.RepairLogEnabled
            ? plugin.RepairDiagnostics : null;
        Travel.Repair.ControlStatus=()=>Movement.ControlStatus+" "+plugin.External.AeControl.Status;
        _ipc = new BossModuleIpc(pluginInterface);
    }

    /// <summary>只进入观察：不申请移动或输出权限。Tick 不会自动开始。</summary>
    public bool BeginObservation()
    {
        if(!_plugin.Ready) { TrackReason="等待当前角色配置就绪"; return false; }
        if (!_plugin.Configuration.EnableHints)
        {
            TrackReason = "提示开关已关闭；未进入观察";
            return false;
        }
        _rotation.SuspendProbe();
        if (Phase != RunPhase.Stopped) Stop("重新开始观察");
        _gate.BeginObservation("开始只读观察");
        _snapshot = null;
        CurrentHints = LiveHintEvaluator.EvaluateAll(null);
        NativeSignals = NativeOutputSignals.Unknown;
        NativeOutput = NativeOutputGuard.Evaluate(null);
        _navigationTrace.Reset();
        _hintRuntime.Reset();
        NativeNavigation = NativeNavigationView.Unobserved;
        _logCadence.Reset();
        _lastError = "";
        _sessionStartMs = Environment.TickCount64;
        if (_plugin.Configuration.LogEnabled) StartCapture("开始观察", _sessionStartMs);
        TrackReason = "观察已启动：等待本地快照";
        return true;
    }

    public void Stop(string reason = "本机手动停止")
    {
        var wasAll=Movement.All;
        _plugin.Exclusive.Release(); _plugin.External.Release();
        Movement.Stop(); Combat.Stop(); Travel.Reset();
        if (wasAll && _plugin.Configuration.LogEnabled) reason+=" · "+Movement.Coverage;
        Guard = default;
        EndCapture(reason, Environment.TickCount64);
        _gate.Stop(reason); // 幂等、每次递增代号，旧异步结果不可再提交。
        _rotation.SuspendProbe();
        _snapshot = null;
        CurrentHints = LiveHintEvaluator.EvaluateAll(null);
        NativeSignals = NativeOutputSignals.Unknown;
        NativeOutput = NativeOutputGuard.Evaluate(null);
        _navigationTrace.Reset();
        _hintRuntime.Reset();
        NativeNavigation = NativeNavigationView.Unobserved;
        TrackReason = "已停止；没有残留快照或动作";
    }

    /// <summary>每个框架帧调用一次；仅 water 模式补步行输入，不派发技能、不写 BossMod。</summary>
    public unsafe void Update()
    {
        if (Phase == RunPhase.Stopped) return;
        _frame++;
        try
        {
            if (!_plugin.Configuration.EnableHints) { Stop("提示开关已关闭"); TrackReason = "提示开关已关闭，观察已停止"; return; }
            var now = Environment.TickCount64;
            SyncCapture(now);
            var readError = "";
            var local = Plugin.ObjectTable.LocalPlayer;
            if (local == null) readError = "本地角色对象不可用";
            Planar? localPosition = null;
            if (local != null)
            {
                var lp = local.Position;
                if (float.IsFinite(lp.X) && float.IsFinite(lp.Z)) localPosition = new Planar(lp.X, lp.Z);
            }
            var roster = new List<PartyMember?>();
            var players = new List<ObservedPlayer>();
            var characters = new List<ICharacter?>();
            var rosterSeen = new HashSet<ulong>();
            var rosterComplete = _partyList != null;
            var rosterError = _partyList != null ? "" : "队伍原始列表不可用";
            if (_partyList != null)
            {
                for (var i = 0; i < _partyList.Length; i++)
                {
                    IPartyMember? m = _partyList[i];
                    // 空槽必须保留为 null 并计入原始槽位数；不得过滤后误判为双人队。
                    if (m == null) { roster.Add(null); continue; }
                    var go = m.GameObject;
                    var chr = go as ICharacter;
                    var localId = local?.GameObjectId ?? 0;
                    var isLocal = localId != 0 && go?.GameObjectId == localId;
                    var gid = go?.GameObjectId ?? 0;
                    var visible = go != null && go.Address != IntPtr.Zero && go.IsTargetable;
                    var alive = go != null && !go.IsDead;
                    var contentId = m.ContentId;
                    roster.Add(new PartyMember(contentId, gid, isLocal, alive, visible));
                    rosterSeen.Add(contentId);
                    var statuses = ReadStatuses(chr);
                    var pos = go?.Position ?? default;
                    var castId = chr is IBattleChara bc ? bc.CastActionId : 0;
                    var casting = chr is IBattleChara bc2 && bc2.IsCasting;
                    var castElapsed = chr is IBattleChara bc3 ? bc3.CurrentCastTime : 0;
                    var castTotal = chr is IBattleChara bc4 ? bc4.TotalCastTime : 0;
                    players.Add(new ObservedPlayer(contentId, gid, go?.EntityId ?? 0, isLocal, alive, visible,
                        new Planar(pos.X, pos.Z), chr?.CurrentHp ?? 0, chr?.MaxHp ?? 0, castId, casting, statuses,
                        CastElapsedSeconds: castElapsed, CastTotalSeconds: castTotal,
                        Facing:go!=null && float.IsFinite(go.Rotation)?go.Rotation:null,Job:chr?.ClassJob.RowId??0));
                    characters.Add(chr);
                }
            }
            var localContentId = _playerState != null ? _playerState.ContentId : 0;
            var rawRoster = new PartyRosterReading(roster.Count, roster, rosterComplete, rosterError);
            var party = local == null
                ? new PartyResolution(false, false, null, null, null, readError)
                : PartyResolver.ResolveRaw(localContentId, rawRoster, _plugin.Configuration.PreferredSlot);
            BossModuleReading module;
            bool inDuty=false;
            if (Movement.Enabled)
            {
                var game = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
                inDuty=game!=null && game->CurrentContentFinderConditionId==BossCatalog.AdvancedGroupId;
                var here = inDuty && local != null
                    ? BossCatalog.All.FirstOrDefault(p=>new Planar(local!.Position.X, local.Position.Z).Inside(p,-6)) : null;
                // 复用已有首领键，随后必须再通过对象表唯一 OID 匹配。联测不依赖外部模块启动。
                module = new BossModuleReading(true,here!=null,here?.ModuleType,"");
            }
            else module = _ipc.Read();
            // 仅调用公开只读 IPC；每帧重读，单项失败只记为 null，绝不沿用旧 true/false。
            NativeSignals = Movement.Enabled ? NativeOutputSignals.Unknown : _ipc.ReadNativeOutputSignals();
            NativeOutput = NativeOutputGuard.Evaluate(NativeSignals);
            NativeNavigation = Movement.Enabled ? NativeNavigationView.Unobserved : _navigationTrace.Observe(_ipc.ReadNativeNavigation(localPosition));
            var selectedNpc = Plugin.TargetManager.Target as IBattleNpc;
            var targetError = "";
            ObservedTarget? observedTarget = null;
            BossMatch match;
            BossProfile? moduleProfile = null;
            if (module.Ok && module.Active && !string.IsNullOrEmpty(module.Type))
                moduleProfile = BossCatalog.All.FirstOrDefault(x => string.Equals(x.ModuleType, module.Type, StringComparison.Ordinal));
            var moduleMatch = !module.Ok
                ? BossMatch.Fail("BossMod IPC 读取失败：" + module.Error)
                : BossRecognizer.Match(new BossEvidence(module.Active, module.Type, moduleProfile != null,
                    moduleProfile?.Oid ?? 0));
            var objectRows = new List<(IBattleNpc Npc, BossObjectObservation Row)>();
            try
            {
                foreach (var obj in Plugin.ObjectTable)
                {
                    if (obj is not IBattleNpc npc) continue;
                    var np = npc.Position;
                    var inside = moduleProfile != null &&
                        BossObservationBinder.IsInsideArena(moduleProfile, np.X, np.Z);
                    objectRows.Add((npc, new BossObjectObservation(npc.GameObjectId, npc.EntityId, npc.BaseId,
                        !npc.IsDead, inside, npc.IsTargetable)));
                }
            }
            catch (Exception ex) { targetError = "对象表读取失败：" + ex.GetType().Name; }
            var binding = BossObservationBinder.Bind(moduleProfile, moduleMatch,
                targetError.Length == 0 ? objectRows.Select(x => x.Row).ToList() : null);
            IBattleNpc? boss = null;
            if (binding.Bound && targetError.Length == 0)
            {
                boss = objectRows[binding.CandidateIndex].Npc;
                var battle = (IBattleChara)boss;
                var tp = boss.Position;
                observedTarget = new ObservedTarget(boss.GameObjectId, boss.EntityId, boss.BaseId, boss.BaseId,
                    !boss.IsDead, boss.IsTargetable, new Planar(tp.X, tp.Z), battle.CastActionId, battle.IsCasting,
                    battle.CurrentHp, battle.MaxHp, null, battle.CastTargetObjectId,
                    battle.CurrentCastTime, battle.TotalCastTime);
                match = moduleMatch;
            }
            else
            {
                targetError = binding.Reason;
                match = BossMatch.Fail(targetError);
            }
            var actualBossSelected = boss != null && selectedNpc != null && selectedNpc.GameObjectId == boss.GameObjectId;
            // 只对已精确识别的帕里（C3 暗线/TID84、C2 锁链/TID9）、海女（A4/A6 拉线/TID376、377）和剑士（B1 传线/TID357–360）读取线容器。
            // 同一套匿名关系投影按首领模块隔离语义；其他首领不读，避免跨副本误用线编号。
            if (module.Ok && module.Active && match.Matched &&
                match.Profile?.Key is BossKey.PariOfPlenty or BossKey.Darya or BossKey.LoneSwordmaster)
            {
                for (var i = 0; i < players.Count; i++)
                {
                    // 死亡或当前不可见的角色不读也不沿用旧列表；保留 null（未采集），由投影阻断。
                    if (!players[i].IsAlive || !players[i].IsVisible) continue;
                    players[i] = players[i] with { TetherScan = LocalTetherReader.Read(characters[i], players[i].GameObjectId) };
                }
                if (observedTarget is { IsAlive: true, IsTargetable: true })
                    observedTarget = observedTarget with { TetherScan = LocalTetherReader.Read(boss as ICharacter, observedTarget.GameObjectId) };
            }
            // 仅在活动模块精确识别为海女且真实双人队就绪时，扫描本帧对象表的活跃读条。
            // 只保留两个技能 ID 的不同施法者计数；异常或未采集不沿用上帧，不读取目标或坐标。
            DaryaCastObservation? daryaCasts = null;
            if (module.Ok && module.Active && match.Matched && match.Profile?.Key == BossKey.Darya && party.Ready)
                daryaCasts = LocalCastReader.ScanDarya(Plugin.ObjectTable);
            // 仅在剑士活动模块且真实双人队就绪时，读取剑源/转折点自己的 TID 371 有向线。
            // 原始对象身份只留在当前快照内存做归属投影，不写日志或网络。
            SwordWillObservation? swordWill = null;
            if (module.Ok && module.Active && match.Matched && match.Profile?.Key == BossKey.LoneSwordmaster && party.Ready)
                swordWill = LocalSwordWillReader.Scan(Plugin.ObjectTable);
            // 仅在剑士活动模块且真实双人队就绪时，统计本帧对象表中 46662/46663 的活跃施法者数。
            // 原始施法者 ID 只用于本帧去重；不读取其目标、坐标、剩余读条或命中结果。
            SwordNearFarCastObservation? swordNearFarCasts = null;
            if (module.Ok && module.Active && match.Matched && match.Profile?.Key == BossKey.LoneSwordmaster && party.Ready)
                swordNearFarCasts = LocalCastReader.ScanSwordNearFar(Plugin.ObjectTable);
            var snap = new ObservationSnapshot(_gate.Generation, _frame, now, module.Ok && module.Active, module.Type,
                (module.Ok ? "" : module.Error) ?? "", observedTarget, targetError, match, party, players, readError, daryaCasts, swordWill, swordNearFarCasts);
            var previous = _snapshot;
            _snapshot = snap;
            var extGuard = _ipc.ReadGuard();
            var boost = _plugin.DutyBoost;
            Guard = new DisplacementGuard(
                boost.KnockbackActive ? true : extGuard.Knockback,
                boost.DrawInActive ? true : extGuard.DrawIn,
                boost.ForcedMoveActive ? true : extGuard.March);
            fighting=local != null &&
                (local.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) != 0;
            Movement.Record(_captureId!=null && Movement.All && inDuty);
            var travelGoal=Movement.All && Combat.Pull ? Travel.Step(snap,fighting,Movement.Manual,_plugin.Configuration,_partyList,localContentId) : null;
            if(Travel.PartyChanged) { Stop("搭档已变更"); _plugin.Notice("搭档已变更，全自动已停止"); return; }
            var cfg=_plugin.Configuration;
            if (!Travel.Repair.Active) Movement.SyncControl(snap,inDuty && !DuoCombat.Loading && cfg.PauseExternalAutomation &&
                cfg.ExclusiveEncounter,fighting,Combat.Pull,travelGoal!=null,boss);
            Movement.ShowMap=_plugin.Configuration.DrawLocalArena;
            Movement.Tick(snap,Guard,!DuoCombat.Loading && (fighting || Movement.All && Combat.CanApproach(snap)),boss?.HitboxRadius,local?.ClassJob.RowId ?? 0,travelGoal);
            if(trace.Enabled)
            {
                try
                {
                    trace.Update(snap,Movement.Scene);
                    if(Movement.All && inDuty && local!=null && replays.Due(now))
                    {
                        var name=local.Name.TextValue;
                        replays.Poll(trace,now,string.Join("_",name.Split(' ').Select(part=>part[..Math.Min(2,part.Length)])));
                    }
                    Movement.Drain(trace,now);
                    trace.Change("options",new("options",$"{Mode}/{_plugin.Configuration.PreferredSlot}/{_plugin.Configuration.FirstReward}/{_plugin.Configuration.SecondReward}",local?.ClassJob.RowId??0),now);
                }
                catch(Exception ex) {trace.Change("diagnostics",new("error",ex.GetType().Name),now,5000);}
            }
            if (Movement.All && travelGoal==null) Combat.Tick(snap,boss,fighting,Movement);
            CurrentHints = LiveHintEvaluator.EvaluateAll(snap, _hintRuntime).Select(Guard.Adapt).ToArray();
            if (Movement.All && Movement.Decision.Code.Length>0)
            {
                var d=Movement.Decision;
                CurrentHints=new[] { new LiveHint("duo-"+d.Code,LiveHintKind.Action,d.Code+" "+d.Text,
                    Movement.Status, Hud:d.Text) }.Concat(CurrentHints.Where(h=>!h.Code.StartsWith(d.Code+"-"))).ToArray();
            }
            // 候选求值是附加的可选只读探测，异常由宿主内部收口；绝不进入派发或写 BossMod/游戏状态的路径。
            if (!Movement.All) _rotation.UpdateProbe(_plugin.Configuration.EnableReadOnlyCoreProbe, true,
                match.Matched && match.Profile != null,
                observedTarget is { IsAlive: true, IsTargetable: true } && actualBossSelected, party.Ready, NativeOutput,
                actualBossSelected ? observedTarget!.GameObjectId : 0, local?.GameObjectId ?? 0,
                actualBossSelected ? observedTarget!.EntityId : 0, match.Profile?.Key);
            if (match.Matched && match.Profile != null)
            {
                TrackedBossProfileChange(previous, snap);
                TrackReason = match.Reason + "；" + party.Reason + (readError.Length > 0 ? "；" + readError : "");
            }
            else
            {
                TrackReason = match.Reason + (readError.Length > 0 ? "；" + readError : "");
            }
            if (_plugin.Configuration.LogEnabled && _captureId != null) WriteLogIfChanged(snap, now);
        }
        catch (Exception ex)
        {
            trace.Add(new("error",ex.GetType().Name));
            _lastError = ex.GetType().Name + ": " + ex.Message;
            Stop("观察异常：" + ex.GetType().Name);
            TrackReason = "观察异常，已停止：" + _lastError;
        }
    }

    /// <summary>
    /// 记录开关随观察会话动态切换：关闭时补一条带原因的会话结束，重新打开则开新的 CaptureId；
    /// 观察本身不因记录开关关闭而停止。起止/心跳元数据与控制记录不依赖任何动作授权。
    /// </summary>
    private void SyncCapture(long now)
    {
        if (_captureId == null)
        {
            if (_plugin.Configuration.LogEnabled)
            {
                _logCadence.Reset();
                StartCapture("本地记录重新启用", now);
            }
        }
        else if (!_plugin.Configuration.LogEnabled)
        {
            EndCapture("本地记录开关关闭", now);
            _logCadence.Reset();
        }
    }

    private void StartCapture(string reason, long now)
    {
        replays.Reset(); trace.Reset(true); startErrors=_log.WriteErrors;
        _captureId = Guid.NewGuid().ToString("N")[..16];
        _captureStartTick = now;
        _captureStartFrame = _frame;
        _captureStartedAtMs = Math.Max(0, now - _sessionStartMs);
        _captureRecords = 0;
        var cfg = _plugin.Configuration;
        var meta = new ObservationLogSession("observation-session", LogSchemaVersion, "start", _captureId,
            Plugin.VersionLabel, BossCatalog.StrategyVersion, _gate.Generation, _captureStartedAtMs, UtcNow(), reason,
            HintsEnabled: cfg.EnableHints, CoreProbeRequested: cfg.EnableReadOnlyCoreProbe,
            MinGapMs: _logCadence.MinGapMs, HeartbeatMs: _logCadence.HeartbeatMs,
            MaxSegmentBytes: _log.MaxSegmentBytes, MaxArchives: _log.MaxArchives);
        _log.AppendSession(meta);
    }

    private void EndCapture(string reason, long now)
    {
        if (_captureId == null) return;
        FlushEvents(now);
        var duration = Math.Max(0, now - _captureStartTick);
        var meta = new ObservationLogSession("observation-session", LogSchemaVersion, "stop", _captureId,
            Plugin.VersionLabel, BossCatalog.StrategyVersion, _gate.Generation, Math.Max(0, now - _sessionStartMs), UtcNow(), reason,
            EventCount:trace.Total,Dropped:trace.Dropped,WriteErrors:_log.WriteErrors-startErrors,
            DurationMs: duration, Frames: Math.Max(0, _frame - _captureStartFrame), RecordsWritten: _captureRecords,
            HintsEnabled: _plugin.Configuration.EnableHints, CoreProbeRequested: _plugin.Configuration.EnableReadOnlyCoreProbe,
            MinGapMs: _logCadence.MinGapMs, HeartbeatMs: _logCadence.HeartbeatMs,
            MaxSegmentBytes: _log.MaxSegmentBytes, MaxArchives: _log.MaxArchives);
        _log.AppendSession(meta);
        _captureId = null; trace.Reset(false); Movement.Record(false);
        _captureRecords = 0;
    }

    private static string UtcNow() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private void TrackedBossProfileChange(ObservationSnapshot? previous, ObservationSnapshot snap)
    {
        if (!_gate.AnyAuthorized || previous == null) return;
        // 授权期间模块或首领实例变化：只保留观察，任何旧租约/旧计划不得存活。
        if (previous.Match.Profile?.Key != snap.Match.Profile?.Key ||
            previous.Target?.EntityId != snap.Target?.EntityId ||
            previous.SessionGeneration != snap.SessionGeneration)
            _gate.InvalidateForRun("首领模块、实例或会话变化");
    }

    private string Mode=>Combat.Pull?"full":Movement.All?"auto":Movement.Enabled?"water":"observe";
    private Timer? WatchCall()
    {
        if(_captureId is not {} id) return null;
        // The callback uses immutable local values only, never game APIs on a worker thread.
        var log=_log;
        var batch=new RunBatch("local-events",LogSchemaVersion,id,_frame,Environment.TickCount64-_sessionStartMs,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),_snapshot?.Party.LocalSlot?.ToString(),
            _snapshot?.Match.Profile?.Key.ToString(),[new("rsr","decision-still-running-ms",Value:2000)]);
        return new Timer(_=>log.AppendBatch(batch),null,2000,Timeout.Infinite);
    }

    private void FlushEvents(long now)
    {
        if(_captureId==null) return;
        var events=trace.Take();
        if(events.Length>0)
            _log.AppendBatch(new("local-events",LogSchemaVersion,_captureId,_frame,now-_sessionStartMs,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),_snapshot?.Party.LocalSlot?.ToString(),
                _snapshot?.Match.Profile?.Key.ToString(),events));
    }

    private unsafe void WriteLogIfChanged(ObservationSnapshot s, long now)
    {
        try
        {
            FlushEvents(now);
            var game=FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
            var detail=new FrameDetail(Mode,game==null?0u:game->CurrentContentFinderConditionId,fighting,
                DuoCombat.Loading,Movement.EventsActive,trace.Role(Plugin.TargetManager.Target?.GameObjectId??0),
                Movement.Decision.Text,Movement.Manual,Movement.Input,Travel.Status,
                Movement.All?_rotation.Adapter.Sample:null,trace.Objects(Movement.Scene),trace.Signals(Movement.Scene),
                Movement.All && _rotation.Adapter.Sample!=null ? Environment.TickCount64-_rotation.Adapter.SampleAt : null);
            var actors = new List<ObservationLogActor>();
            var index = 0;
            foreach (var p in s.Players)
            {
                index++;
                var slot = p.IsLocal ? s.Party.LocalSlot : s.Party.PartnerSlot;
                var slotRef = p.IsLocal ? "L" : s.Party.Valid ? "P" : $"O{index}";
                actors.Add(new ObservationLogActor(p.IsLocal ? "L" : slotRef, slot?.ToString(), p.IsLocal, p.IsAlive, p.IsVisible,
                    p.Position.X, p.Position.Z, p.CurrentHp, p.MaxHp, p.CastActionId, p.IsCasting, p.Statuses,
                    p.TetherScan?.State.ToString() ?? "NotCollected", RoundSeconds(p.CastElapsedSeconds), RoundSeconds(p.CastTotalSeconds),p.Facing,p.Job));
            }
            var projection = TetherProjectionBuilder.Build(s);
            var dark = DarkLinePolicy.Resolve(projection);
            // 只写匿名角色和线号/进度；原始 GameObjectId 仅留在本帧内存，不进入本地 JSONL。
            var edges = projection.Complete
                ? projection.Edges.Select(e => $"{e.Id}:{e.Source}->{e.Target}:p{e.Progress}").ToArray()
                : null;
            var tetherSummary = $"Projection={(projection.Complete ? "Complete" : "Incomplete")}; {projection.Reason}; Dark={dark.State}{(dark.Holder is { } h ? ":" + h : "")}; Scan L={s.Players.FirstOrDefault(p => p.IsLocal)?.TetherScan?.State.ToString() ?? "NotCollected"}, B={s.Target?.TetherScan?.State.ToString() ?? "NotCollected"}";
            var hintLog = ObservationLogPolicy.HintSnapshot(CurrentHints);
            var rec = new ObservationLogRecord("local-observation", BossCatalog.StrategyVersion, s.SessionGeneration, s.Frame,
                now - _sessionStartMs, s.ModuleType, s.ModuleActive, s.IpcError ?? "", s.Match.Profile?.Key.ToString(), s.Match.Reason,
                s.Party.Valid, s.Party.Ready, s.Party.LocalSlot?.ToString(), s.Party.PartnerSlot?.ToString(), s.Party.Reason, actors, s.ReadError ?? "",
                tetherSummary, edges, s.Target?.CastActionId, s.Target?.IsCasting, LiveHintEvaluator.DescribeCastTargetRole(s),
                NativeOutput.Verdict.ToString(), NativeOutput.Reason, NativeSignals.ToLogMap(),
                _rotation.ProbeState.ToString(), _rotation.LastReading?.Action, _rotation.LastReading?.NextGcd,
                _rotation.LastReading?.Rotation, _rotation.LastReading?.Reason, _rotation.LastReading?.TargetKind.ToString(),
                _rotation.LastReading?.Remaining, _rotation.LastReading?.Ahead,
                NativeNavigationAvailability: NativeNavigation.Availability.ToString(),
                NativeNavigationChange: NativeNavigation.Change.ToString(),
                NativeNavigationDistance: RoundMetric(NativeNavigation.DistanceToDestination),
                NativeLocalDisplacement: RoundMetric(NativeNavigation.LocalDisplacement),
                DaryaCastScan: s.DaryaCasts?.State.ToString(),
                Spread45811Count: s.DaryaCasts is { State: LiveCastScanState.Ok } ? s.DaryaCasts.Spread45811Count : null,
                Unexpected47089Count: s.DaryaCasts is { State: LiveCastScanState.Ok } ? s.DaryaCasts.Unexpected47089Count : null,
                SwordWillScan: s.SwordWill?.State.ToString(),
                SwordWillSummary: DescribeSwordWill(s),
                SwordNearFarScan: s.SwordNearFarCasts?.State.ToString(),
                SwordNearInnerFirstCount: s.SwordNearFarCasts is { State: LiveCastScanState.Ok } ? s.SwordNearFarCasts.InnerFirstCount : null,
                SwordNearOuterFirstCount: s.SwordNearFarCasts is { State: LiveCastScanState.Ok } ? s.SwordNearFarCasts.OuterFirstCount : null,
                Hints: hintLog,
                SchemaVersion: LogSchemaVersion, CaptureId: _captureId,
                TargetReadError: s.TargetReadError, TargetAlive: s.Target?.IsAlive, TargetTargetable: s.Target?.IsTargetable,
                TargetX: RoundCoordinate(s.Target?.Position.X), TargetZ: RoundCoordinate(s.Target?.Position.Z),
                TargetHp: s.Target?.CurrentHp, TargetMaxHp: s.Target?.MaxHp,
                TargetCastElapsedSeconds: RoundSeconds(s.Target?.CastElapsedSeconds),
                TargetCastTotalSeconds: RoundSeconds(s.Target?.CastTotalSeconds),
                DaryaCastNote: s.DaryaCasts?.Note, SwordWillNote: s.SwordWill?.Note,
                SwordWillDetail: DescribeSwordWillDetail(s), SwordNearFarNote: s.SwordNearFarCasts?.Note,
                NativeNavigationText: NativeNavigation.Readable ? null : NativeNavigation.Text,
                GuardStatus: Guard.ToString(), WaterStatus: Movement.Status, WaterInputs: Movement.Applied,
                EncounterCode: Movement.Decision.Code, Goal: Movement.Decision.Goal,
                Detail:detail, SceneTrace: Movement.Trace, LocalEncounter: Movement.Enabled, Battle: Movement.All ? $"{Travel.Status} {Combat.Slots} {Combat.Status} / {Combat.Accepted} {Combat.Last}" : null);
            var eventKey = ObservationLogPolicy.EventKey(rec);
            if(!_logCadence.CanSample(eventKey,now)) return;
            var key = ObservationLogPolicy.FullKey(rec);
            var reason = _logCadence.Decide(key, eventKey, now);
            if (reason == null) return;
            rec = rec with { CaptureReason = reason.Value.ToString(),AtUtcMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            if (_log.Append(rec)) _captureRecords++;
        }
        catch (Exception ex) { _lastError = "日志序列化失败：" + ex.GetType().Name + ": " + ex.Message; }
    }

    private static List<ObservedStatus>? ReadStatuses(ICharacter? chr)
    {
        if (chr is not IBattleChara battle) return null;
        try
        {
            var result = new List<ObservedStatus>();
            foreach (var st in battle.StatusList)
                result.Add(new ObservedStatus(st.StatusId, (ushort)st.Param, st.RemainingTime));
            return result;
        }
        catch { return null; /* null 表示未读到；不会据此推出“无状态”。 */ }
    }

    private static string AppendError(string prior, string add) => prior.Length == 0 ? add : prior + "；" + add;

    private static string DescribeSwordWill(ObservationSnapshot s)
    {
        if (s.SwordWill == null) return "NotCollected";
        var localId = s.Players.FirstOrDefault(p => p.IsLocal)?.GameObjectId ?? 0;
        var partnerId = s.Party.Partner?.GameObjectId ?? 0;
        var projection = SwordWillPolicy.Resolve(s.SwordWill, localId, partnerId);
        // 仅输出匿名槽位标志与匿名边的数量，不把任何原始对象 ID 或线进度写进本地日志。
        return $"{s.SwordWill.State}; {projection.Relation}; Local={projection.LocalTargeted}; Partner={projection.PartnerTargeted}; " +
               $"FirstLegs={projection.FirstLegEdges}; Terminals={projection.TerminalEdges}; {projection.Reason}";
    }

    private static float? RoundMetric(float? value) => value is { } number && float.IsFinite(number) ? MathF.Round(number, 2) : null;
    private static float? RoundSeconds(float? value) => value is { } number && float.IsFinite(number) ? MathF.Round(number, 3) : null;
    private static float? RoundCoordinate(float? value) => value is { } number && float.IsFinite(number) ? MathF.Round(number, 3) : null;

    private static string DescribeSwordWillDetail(ObservationSnapshot s)
    {
        if (s.SwordWill == null) return "NotCollected";
        var localId = s.Players.FirstOrDefault(p => p.IsLocal)?.GameObjectId ?? 0;
        var partnerId = s.Party.Partner?.GameObjectId ?? 0;
        var p = SwordWillPolicy.Resolve(s.SwordWill, localId, partnerId);
        // 只输出匿名布尔归属与计数；原始剑源/转折点/玩家 GameObjectId 从不进入日志。
        return $"Relation={p.Relation}; LocalTargeted={p.LocalTargeted}; PartnerTargeted={p.PartnerTargeted}; " +
               $"LocalFirstLegObserved={p.LocalFirstLegObserved}; PartnerFirstLegObserved={p.PartnerFirstLegObserved}; " +
               $"FirstLegs={p.FirstLegEdges}; Terminals={p.TerminalEdges}; {p.Reason}";
    }

    public void Dispose() { try { Stop("插件释放/卸载"); } finally { Movement.Dispose(); } }
}
