namespace PyrosBunny.Core;

// Saved with the plugin configuration. A non-zero ContentId identifies the
// character across name and world changes; name + home world is the fallback.
[Serializable]
public sealed class NearbyWhitelistEntry
{
    public ulong ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public uint HomeWorldId { get; set; }
    public string HomeWorldName { get; set; } = string.Empty;
    public string DisplayName => string.IsNullOrEmpty(HomeWorldName) ? Name : $"{Name} @ {HomeWorldName}";

    public bool Matches(ulong contentId, string name, uint homeWorldId)
    {
        if (ContentId != 0 && contentId != 0) return ContentId == contentId;
        return HomeWorldId != 0 && HomeWorldId == homeWorldId &&
               !string.IsNullOrEmpty(Name) && string.Equals(Name, name, StringComparison.Ordinal);
    }
}

// Transient snapshot of another player inside the scan radius.
internal sealed class NearbyPlayerSnapshot
{
    public string Name { get; init; } = string.Empty;
    public string HomeWorldName { get; init; } = string.Empty;
    public uint HomeWorldId { get; init; }
    public ulong ContentId { get; init; }
    public float Distance { get; init; }
    public string DisplayName => string.IsNullOrEmpty(HomeWorldName) ? Name : $"{Name} @ {HomeWorldName}";
}

internal static class YAxisNearbyRules
{
    public const float DefaultRadiusMeters = 100f;
    public const float MinRadiusMeters = 1f;
    public const float MaxRadiusMeters = 200f;

    public static float NormalizeRadius(float meters) =>
        float.IsFinite(meters) ? Math.Clamp(meters, MinRadiusMeters, MaxRadiusMeters) : DefaultRadiusMeters;

    public static bool IsWhitelisted(IEnumerable<NearbyWhitelistEntry>? entries,
        ulong contentId, string name, uint homeWorldId)
    {
        if (entries == null) return false;
        foreach (var entry in entries)
            if (entry != null && entry.Matches(contentId, name, homeWorldId)) return true;
        return false;
    }
}
