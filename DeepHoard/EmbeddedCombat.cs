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
            if (NextSkill == 0 || now < nextAttempt || player.IsCasting ||
                !CombatPermit.CanDispatch(targets.Target?.GameObjectId ?? 0, id, decision.Target, player.GameObjectId))
                return;
            nextAttempt = now + 100;
            Accepted = Dispatch(NextSkill, decision.Target, decision.Target == id ? target.Address : player.Address);
        }
        catch (Exception e)
        {
            failed = true;
            Active = false;
            Status = "内置循环异常，已停止，请查看卫月日志后重载";
            log.Error(e, "[EmbeddedCombat] decision failed");
            Dispose();
        }
    }

    private static unsafe bool Dispatch(uint action, ulong target, nint address)
    {
        var mgr = ActionManager.Instance();
        return mgr != null && !mgr->ActionQueued && mgr->AnimationLock <= 0 && address != 0 &&
            mgr->GetActionStatus(ActionType.Action, action, target) == 0 &&
            ActionManager.CanUseActionOnTarget(action, (NativeObject*)address) &&
            FsdActionExecutor.TryUseAction(ActionType.Action, action, target, requireReady: true);
    }

    public void Dispose()
    {
        Active = false;
        try { core?.Dispose(); }
        catch (Exception e) { log.Error(e, "[EmbeddedCombat] cleanup failed"); }
        finally { core = null; }
    }
}
