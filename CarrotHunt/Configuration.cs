using Dalamud.Configuration;

namespace CarrotHunt;

// Missing booleans in an older or newly created config deserialize as false. All four optional
// North Horn points are therefore excluded until the user explicitly enables them in the panel.
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool IncludeNorthFloatingIslandA { get; set; }
    public bool IncludeNorthFloatingIslandB { get; set; }
    public bool IncludeNorthFloatingIslandC { get; set; }
    public bool IncludeNorthTower { get; set; }
    // Character names the user explicitly trusts. Missing in old configs -> empty list.
    public List<string> PlayerWhitelist { get; set; } = [];
}
