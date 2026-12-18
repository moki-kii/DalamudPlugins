using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepDungeon.Fsd.Dalamud;

namespace DeepHoard;

/// <summary>
/// Explicit online-service and access-gate capabilities for this host build.
/// Public checkouts resolve to <see cref="PublicNoService"/>. Official private
/// builds may stage <c>OfficialBuildProfile.g.cs</c> to replace these values via
/// <see cref="DeepHoardBuildProfile.ProvideOfficialCapabilities"/>.
/// </summary>
internal sealed class DeepHoardBuildCapabilities
{
    public Uri? DetailedMapCatalogEndpoint { get; init; }
    public Uri? CommunityEvidenceEndpoint { get; init; }
    public Uri? UsageTelemetryEndpoint { get; init; }
    public Uri? LongRunLogEndpoint { get; init; }
    public bool ContributesAnonymousEvidence { get; init; }
    public bool DeleteCatalogsWhenDisabled { get; init; }
    public bool SupportsControlledPtSurvey { get; init; }
    public DeepHoardAccessGateFactory? CreateAccessGate { get; init; }

    public bool HasOnlineCatalogService => DetailedMapCatalogEndpoint != null;
    public bool HasCommunityEvidenceUpload => CommunityEvidenceEndpoint != null;
    public bool HasUsageTelemetry => UsageTelemetryEndpoint != null;
    public bool HasLongRunLogUpload => LongRunLogEndpoint != null;

    public static DeepHoardBuildCapabilities PublicNoService { get; } = new()
    {
        DetailedMapCatalogEndpoint = null,
        CommunityEvidenceEndpoint = null,
        UsageTelemetryEndpoint = null,
        LongRunLogEndpoint = null,
        ContributesAnonymousEvidence = false,
        DeleteCatalogsWhenDisabled = false,
        SupportsControlledPtSurvey = false,
        CreateAccessGate = null
    };
}

/// <summary>
/// Build-profile extension boundary. Without an official overlay this is the
/// public no-service profile: no catalog URI, no evidence URI, allow-all gate.
/// </summary>
internal static partial class DeepHoardBuildProfile
{
    internal static DeepHoardBuildCapabilities Capabilities { get; } = ResolveCapabilities();

    internal static IDeepHoardAccessGate CreateAccessGate(
        IDalamudPluginInterface pluginInterface,
        IPluginLog pluginLog)
    {
        ArgumentNullException.ThrowIfNull(pluginInterface);
        ArgumentNullException.ThrowIfNull(pluginLog);

        DeepHoardAccessGateFactory? factory = Capabilities.CreateAccessGate;
        if (factory != null)
            return factory(pluginInterface, pluginLog);

        return new DeepHoardAllowAllAccessGate();
    }

    internal static DetailedMapHostOptions CreateDetailedMapHostOptions(Action? drawUnavailable = null)
        => new(null, contributesAnonymousEvidence: false, deleteCatalogsWhenDisabled: false)
        {
            DrawUnavailableSettings = drawUnavailable
        };

    /// <summary>
    /// Optional official overlay hook. Implemented only by staged
    /// <c>OfficialBuildProfile.g.cs</c>; public builds leave this unimplemented.
    /// </summary>
    static partial void ProvideOfficialCapabilities(
        ref DeepHoardBuildCapabilities? capabilities);

    private static DeepHoardBuildCapabilities ResolveCapabilities()
    {
        DeepHoardBuildCapabilities? official = null;
        ProvideOfficialCapabilities(ref official);
        return official ?? DeepHoardBuildCapabilities.PublicNoService;
    }
}
