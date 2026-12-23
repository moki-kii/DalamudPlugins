using DeepDungeon.Fsd.Core;

namespace DeepDungeon.Fsd.Dalamud
{
    public sealed partial class FsdApplication
    {
        public bool CanUseTravelActions => _module.CanUseTravelActions;
    }

    internal partial class FsdEngine
    {
        internal bool CanUseTravelActions => _ddHost is { FsdActive: true } host &&
            host.FloorController.CanUseTravelActions;
    }
}

namespace DeepDungeon.Fsd.Dalamud.Runtime.Floor
{
    internal sealed partial class FloorExplorationController
    {
        // Permit long approaches, but yield near chests, hoard markers and exits.
        internal bool IsTravelSegment => !Retreating && _siteDriver?.Head is { } site &&
            Service.LocalPlayer is { } player &&
            System.Numerics.Vector3.DistanceSquared(player.Position, site.Position) > 36;
    }

    public sealed partial class FloorPhaseController
    {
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
