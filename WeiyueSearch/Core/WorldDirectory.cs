namespace WeiyueSearch.Core;

public sealed record WorldInfo(int Id, string Name, string Region, string DataCenter);

public sealed record DataCenterInfo(string Name, string Region, IReadOnlyList<WorldInfo> Worlds);

/// <summary>Built-in snapshot of Universalis world IDs, names, regions and data centers.</summary>
public sealed partial class WorldDirectory
{
    public const string ChinaRegion = "中国";

    private static readonly Lazy<WorldDirectory> LazyDefault = new(() => new WorldDirectory());

    public static WorldDirectory Default => LazyDefault.Value;

    private readonly List<WorldInfo> worlds;
    private readonly Dictionary<int, WorldInfo> byId;
    private readonly List<DataCenterInfo> dataCenters;
    private readonly List<string> regions;

    private WorldDirectory()
    {
        this.worlds = SeedWorlds().ToList();
        this.byId = this.worlds.ToDictionary(world => world.Id);
        this.regions = RegionOrder.Where(region => this.worlds.Any(world => world.Region == region)).ToList();
        this.dataCenters = new List<DataCenterInfo>();
        foreach (var region in this.regions)
        {
            foreach (var group in this.worlds.Where(world => world.Region == region).GroupBy(world => world.DataCenter))
                this.dataCenters.Add(new DataCenterInfo(group.Key, region, group.ToList()));
        }
    }

    public IReadOnlyList<WorldInfo> Worlds => this.worlds;

    public IReadOnlyList<DataCenterInfo> DataCenters => this.dataCenters;

    public IReadOnlyList<string> Regions => this.regions;

    public WorldInfo? Find(int worldId) => this.byId.TryGetValue(worldId, out var world) ? world : null;

    public WorldInfo? FindByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        return this.worlds.FirstOrDefault(world => string.Equals(world.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static string RegionLabel(string region) => region switch
    {
        "中国" => "国服",
        "Japan" => "日服",
        "North-America" => "美服",
        "Europe" => "欧服",
        "Oceania" => "大洋洲",
        "한국" => "韩服",
        "繁中服" => "繁中服",
        _ => region,
    };
}
