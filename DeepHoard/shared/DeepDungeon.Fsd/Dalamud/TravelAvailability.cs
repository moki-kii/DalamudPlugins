using DeepDungeon.Fsd.Core;

namespace DeepDungeon.Fsd.Dalamud
{
    public sealed partial class FsdApplication
    {
        public string? MealBlock => _module.MealBlock;
        public bool CanUseTravelActions => _module.CanUseTravelActions;
    }

    internal partial class FsdEngine
    {
        internal string? MealBlock => _ddHost is { FsdActive: true } host
            ? host.FloorController.MealBlock : "等待 FSD";
        internal bool CanUseTravelActions => _ddHost is { FsdActive: true } host &&
            host.FloorController.CanUseTravelActions;
    }
}

namespace DeepDungeon.Fsd.Dalamud.Runtime.Floor
{
    internal sealed partial class FloorExplorationController
    {
        internal string? MealBlock
        {
            get
            {
                if (Retreating) return "正在撤退";
                if (ItemUse.Pending != null || ItemUse.DispatchedThisUpdate ||
                    DateTime.UtcNow < ItemUse.NextUseAtUtc) return "等待楼层道具";
                if (_chests?.HasPendingInteraction == true) return "等待宝箱响应";
                if (_siteDriver?.Head is { } site && Service.LocalPlayer is { } player &&
                    site.Kind is Coord.ObjectiveSiteKind.ConfirmedChest or Coord.ObjectiveSiteKind.BandedHoard
                        or Coord.ObjectiveSiteKind.Passage or Coord.ObjectiveSiteKind.Hoard or Coord.ObjectiveSiteKind.HoardIndicator &&
                    System.Numerics.Vector3.DistanceSquared(player.Position, site.Position) <= 9)
                    return "正在交互或传送";
                return null;
            }
        }

        // Permit long approaches, but yield near chests, hoard markers and exits.
        internal bool IsTravelSegment => !Retreating && _siteDriver?.Head is { } site &&
            Service.LocalPlayer is { } player &&
            System.Numerics.Vector3.DistanceSquared(player.Position, site.Position) > 36;
    }

    public sealed partial class FloorPhaseController
    {
        internal string? MealBlock =>
            CurrentPhase is not (FloorPhase.FloorSetup or FloorPhase.FloorActive) ||
            _ctx is not { StatusIsError: false } || _floorRuntime is not { IsDisposed: false } runtime
                ? "等待楼层就绪" : runtime.MealBlock;

        internal bool CanUseTravelActions => CurrentPhase == FloorPhase.FloorActive &&
            _ctx is { StatusIsError: false } &&
            _floorRuntime is { IsDisposed: false, ItemUse.Pending: null, IsTravelSegment: true } &&
            AllowsMovementChannel &&
            CurrentObjectiveDecision.Channels.Interaction == CommandChannelPermission.Blocked &&
            CurrentObjectiveDecision.PrimaryObjective is FloorObjectiveKind.DiscoverHoard
                or FloorObjectiveKind.ActivatePassage or FloorObjectiveKind.FindPassage
                or FloorObjectiveKind.CompleteKnownHoard or FloorObjectiveKind.EnterPassage
                or FloorObjectiveKind.OpenVisibleBandedChest or FloorObjectiveKind.OpenPlannedChest;
    }
}
