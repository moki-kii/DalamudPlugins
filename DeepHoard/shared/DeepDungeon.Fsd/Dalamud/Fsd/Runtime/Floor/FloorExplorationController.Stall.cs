using System.Numerics;
using DeepDungeon.Fsd.Core;
using DeepDungeon.Fsd.Dalamud.Coord;
using DeepDungeon.Fsd.Dalamud.GameState;
using DeepDungeon.Fsd.Runtime;
using Gameplay.Dalamud.Movement;
using global::Dalamud.Game.ClientState.Conditions;

namespace DeepDungeon.Fsd.Dalamud.Runtime.Floor;

internal sealed partial class FloorExplorationController
{
    private readonly FloorStallWatch _stall = new();

    private bool WatchesHoard => _ctx.FarmingPlan is { Mode: FarmingMode.Hoard, SaveUse: SaveUse.Create }
        && Service.PartyList.Length <= 1 && !IsDisposed && Kind == FloorRuntimeKind.Normal
        && _phase == FloorPhase.FloorActive && _ctx.EntryReadyForDuty && _ctx.Duty.IsInDuty
        && !_ctx.DutyFailureObserved && !_ctx.DutyCompletionObserved && !_ctx.AttemptAborted
        && !_ctx.StatusIsError && _ctx.RunOptions.Current.LeaveMode == LeaveMode.AfterFinishDungeon;

    private unsafe bool RecoverStall(long ms, Vector3 position, int room, in WorkResult result)
    {
        var driver = _siteDriver!;
        var nav = _navigation!;
        var duty = _ctx.Duty;
        bool eligible = WatchesHoard && FloorStallWatch.CanRun(duty.RemainingSeconds,
            duty.IsTransitioning || duty.StateReadFailed || DutyState.IsClientTransitioning,
            _normalActivity.InCombat || Service.Condition[ConditionFlag.InCombat],
            result.Outcome.HasValue || result.Protect || driver.CommitProtected ||
            Retreating || nav.Receipt.HazardIntervening || nav.NeedsSafetyPlan || nav.UnsafeStep.HasValue ||
            ItemUse.Pending != null || _reliefOrigin.HasValue || _groundPull.TargetId != 0 ||
            UserMovementInput.IsActive || Service.LocalPlayer is not { IsDead: false, IsCasting: false, IsTargetable: true } ||
            Service.Condition[ConditionFlag.Casting] || Service.Condition[ConditionFlag.OccupiedInEvent] ||
            Service.Condition[ConditionFlag.OccupiedInQuestEvent] || Service.Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
            _wait.Reason != ObjectiveSiteDriver.WaitFor.None ||
            driver.Head?.Kind is ObjectiveSiteKind.Passage or ObjectiveSiteKind.BandedHoard or ObjectiveSiteKind.ConfirmedChest);
        var action = _stall.Sample(ms, new(position.X, position.Z), eligible);
        if (action == StallAction.None) return false;

        Service.Log.Warning($"[FloorStall] floor={Floor} room={room} idle={_stall.Seconds}s action={action} " +
            $"pos={position} passage={duty.PassageOpen} remaining={duty.RemainingSeconds:F1} " +
            $"work={driver.HeadToken.Key} wait={result.WaitingFor} nav={nav.Receipt.Status} " +
            $"failure={nav.Receipt.FailureReason} chase={_chaseHelper.LastTarget?.GameObjectId} " +
            $"selected={Service.TargetManager.Target?.GameObjectId} status={_status}");
        ObjectEvidence.Invalidate();
        driver.MarkRouteDirty();
        if (_chaseHelper.LastTarget is { } target) _chaseHelper.ReleaseTarget(target.GameObjectId);
        if (action == StallAction.Refresh) return false;

        CancelCoordMovement();
        ResetEngagedTargetProgress();
        driver.ClearCommit();
        if (action >= StallAction.Patrol)
        {
            _quota.Reset();
            _siteSearch!.RestartPatrol();
        }
        if (action == StallAction.Rebuild)
        {
            // Replace only transient search state. Retain knowledge, item receipts,
            // chest ledger, safety exclusions, and the current run and save binding.
            _siteSearch = new SiteSearchBoundary(driver, () => _scopeDd,
                () => Service.LocalPlayer?.Position ?? Vector3.Zero, () => ObjectEvidence.Current);
            _chaseHelper.Reset();
            Objectives.ClearObjectiveDecision();
        }
        return true;
    }
}
