using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepDungeon.Fsd.Dalamud;
using DeepDungeon.Fsd.Dalamud.Actions;
using DeepDungeon.Fsd.Runtime;
using FFXIVClientStructs.FFXIV.Client.Game;
using RotationSolver;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace DeepHoard;

internal sealed class EmbeddedCombat(FsdApplication app, Configuration cfg, IDalamudPluginInterface pi,
    IPluginLog log, IObjectTable objects, IPartyList party, ITargetManager targets,
    ICondition condition, Plugin host) : IDisposable
{
    private RotationCore? core;
    private long nextDecision, nextAttempt;
    private bool failed, fighting;
    private byte floor;
    private uint job;
    public bool Active { get; private set; }
    public string Status { get; private set; } = "等待单人 FSD 选敌";
    public uint NextGcd { get; private set; }
    public uint NextSkill { get; private set; }
    public bool? Accepted { get; private set; }

    private readonly Dictionary<string, int> reasons = new();
    private string reason = "";
    private string lastRejected = "";
    private uint lastRejectedSkill;
    private uint? lastRejectedStatus;
    private uint candidate, queued;
    private uint? actionStatus;
    private float? remaining, ahead, animationLock;
    private long lastDecision;
    private float? nativeGcd, estimatedGcd;
    private int correctedFrames;
    public bool Corrected => Active && core?.Corrected == true;

    private void Record(string why)
    {
        reason = why;
        if (!cfg.CombatDiagnostics || cfg.Mode != CombatMode.BuiltIn) return;
        reasons[why] = reasons.GetValueOrDefault(why) + 1;
        if (why != "客户端已接受" && candidate != 0)
        {
            lastRejected = why;
            lastRejectedSkill = candidate;
            lastRejectedStatus = actionStatus;
        }
    }

    public void ClearTrace()
    {
        reasons.Clear();
        lastRejected = "";
        lastRejectedSkill = 0;
        lastRejectedStatus = null;
        reason = "";
        candidate = queued = 0;
        actionStatus = null;
        remaining = ahead = animationLock = null;
        lastDecision = 0;
        nativeGcd = estimatedGcd = null;
        correctedFrames = 0;
    }

    public object TakeTrace(long now)
    {
        var trace = new {
            reason, candidate, actionStatus, queued, animationLock, remaining, ahead,
            estimatedGcd, nativeGcd, correctedFrames,
            decisionAgeMs = lastDecision == 0 ? -1 : now - lastDecision,
            lastRejected, lastRejectedSkill, lastRejectedStatus,
            counts = new Dictionary<string, int>(reasons)
        };
        reasons.Clear();
        lastRejected = "";
        lastRejectedSkill = 0;
        lastRejectedStatus = null;
        correctedFrames = 0;
        return trace;
    }

    public void Restart()
    {
        core?.Reset();
        NextGcd = NextSkill = 0;
        Accepted = null;
    }

    public void Tick(long now)
    {
        Active = false;
        if (failed) return;
        try
        {
            var s = app.CurrentDeepDungeonState;
            var player = objects.LocalPlayer;
            var target = targets.Target as IBattleNpc;
            bool combat = condition[ConditionFlag.InCombat];
            if (core != null && (player == null || player.IsDead || party.Length > 1 || s.IsTransitioning || !s.IsInDuty || !app.IsRunActive || floor != s.Floor || job != player?.ClassJob.RowId ||
                (fighting && !combat) || cfg.Mode != CombatMode.BuiltIn))
            {
                if (floor != 0) Restart();
                floor = 0;
            }
            fighting = combat;
            if (cfg.Mode != CombatMode.BuiltIn || !app.IsRunActive || !s.IsValid ||
                !s.IsInDuty || !s.IsInDeepDungeonTerritory || s.IsTransitioning || s.Floor == 0 ||
                s.FloorKind is not (DeepDungeonFloorKind.Mob or DeepDungeonFloorKind.Boss) ||
                player == null || !player.IsTargetable || player.IsDead || target == null ||
                target.IsDead || !target.IsTargetable || target.CurrentHp == 0 ||
                party.Length > 1 || condition[ConditionFlag.BetweenAreas] ||
                condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                condition[ConditionFlag.SufferingStatusAffliction2])
            {
                Status = "等待单人 FSD 选敌";
                reason = Status;
                return;
            }

            var obs = app.CombatObservation();
            ulong id = target.GameObjectId;
            bool conflict = pi.InstalledPlugins.Any(p => p.IsLoaded &&
                (p.InternalName.StartsWith("RotationSolver", StringComparison.OrdinalIgnoreCase) ||
                 p.InternalName is "DeepHoard" or "NewFolder3"));
            if (conflict && floor != 0)
            {
                Restart();
                floor = 0;
            }
            if (!CombatPermit.Allows(cfg.Mode, app.IsRunActive, party.Length <= 1, conflict,
                obs.Ready && obs.Gate.Length == 0, app.CombatTarget, id))
            {
                reason = conflict ? "插件冲突" : !obs.Ready ? "观测不可用" :
                    obs.Gate.Length != 0 ? "机制停手" : "FSD 未授权当前目标";
                Status = conflict ? "已暂停，请停用普通版、原版及外部 RSR" : "等待 FSD 允许攻击";
                return;
            }

            floor = s.Floor;
            job = player.ClassJob.RowId;
            core ??= new RotationCore(pi, host);
            Active = true;
            if (now < nextDecision) return;
            nextDecision = now + 50;
            var decision = core.Decide(id);
            NextGcd = core.NextGcd;
            NextSkill = decision.Action;
            Status = $"{core.Rotation} · 预计 GCD {NextGcd} · 当前动作 {NextSkill}";
            if (cfg.CombatDiagnostics)
            {
                lastDecision = now;
                candidate = core.Candidate;
                remaining = core.Remaining;
                estimatedGcd = core.EstimatedGcd;
                nativeGcd = core.NativeGcd;
                if (core.Corrected) correctedFrames++;
                ahead = core.Ahead;
                actionStatus = null;
                ReadManager();
            }
            if (NextSkill == 0) { Record(RotationCore.Reason); return; }
            if (now < nextAttempt) { Record("宿主发送间隔"); return; }
            if (player.IsCasting) { Record("宿主读条中"); return; }
            if (!CombatPermit.CanDispatch(targets.Target?.GameObjectId ?? 0, id, decision.Target, player.GameObjectId))
            {
                Record("发送前目标变化");
                return;
            }
            nextAttempt = now + 100;
            Accepted = Dispatch(NextSkill, decision.Target, decision.Target == id ? target.Address : player.Address);
        }
        catch (Exception e)
        {
            Record("内置循环异常");
            failed = true;
            Active = false;
            Status = "内置循环异常，已停止，请查看卫月日志后重载";
            log.Error(e, "[EmbeddedCombat] decision failed");
            Dispose();
        }
    }

    private unsafe void ReadManager()
    {
        var mgr = ActionManager.Instance();
        queued = mgr != null && mgr->ActionQueued ? mgr->QueuedActionId : 0;
        animationLock = mgr == null ? null : mgr->AnimationLock;
    }

    private unsafe bool Dispatch(uint action, ulong target, nint address)
    {
        var mgr = ActionManager.Instance();
        if (mgr == null) Record("动作管理器不可用");
        else if (mgr->ActionQueued) Record("宿主动作队列非空");
        else if (mgr->AnimationLock > 0) Record("宿主动画锁");
        else if (address == 0) Record("目标地址不可用");
        else if ((actionStatus = mgr->GetActionStatus(ActionType.Action, action, target)) != 0)
            Record("客户端技能状态非零");
        else if (!ActionManager.CanUseActionOnTarget(action, (NativeObject*)address))
            Record("技能不能用于目标");
        else
        {
            bool ok = FsdActionExecutor.TryUseAction(ActionType.Action, action, target, true, out var result);
            Record(result);
            return ok;
        }
        return false;
    }

    public void Dispose()
    {
        Active = false;
        try { core?.Dispose(); }
        catch (Exception e) { log.Error(e, "[EmbeddedCombat] cleanup failed"); }
        finally { core = null; }
    }
}
