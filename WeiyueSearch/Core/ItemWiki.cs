using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WeiyueSearch.Core;

public sealed class WikiSource
{
    public string Kind { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Detail { get; set; } = string.Empty;

    /// <summary>Game NPC linked to this shop entry, when known.</summary>
    public uint NpcId { get; set; }

    public uint TerritoryId { get; set; }

    public uint MapId { get; set; }

    public float MapX { get; set; }

    public float MapY { get; set; }

    public float MapZ { get; set; }

    public string Location { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasMap => TerritoryId != 0 && MapId != 0
        && float.IsFinite(MapX) && float.IsFinite(MapY) && float.IsFinite(MapZ)
        && !(MapX == 0 && MapY == 0 && MapZ == 0);
}

public sealed class WikiIngredient
{
    public uint Item { get; set; }

    public int Amount { get; set; }
}

public sealed class WikiRecipe
{
    public uint Id { get; set; }

    public string Job { get; set; } = string.Empty;

    public int Level { get; set; }

    public uint Result { get; set; }

    public int Yield { get; set; }

    public bool HighQuality { get; set; }

    public List<WikiIngredient> Ingredients { get; set; } = new();
}

public sealed class ItemWikiData
{
    public Dictionary<uint, List<WikiSource>> Sources { get; set; } = new();

    public List<WikiRecipe> Recipes { get; set; } = new();
}

/// <summary>Offline item encyclopedia indexed by item, result recipe and ingredient recipe.</summary>
public sealed class ItemWiki
{
    public const string ResourceName = "WeiyueSearch.Data.item-wiki.json.gz";

    // Gathering/fishing tables prefix some readable spot names with internal ids such
    // as "e3f1 · 小林丸附近". They mean nothing to players and only add noise.
    private static readonly Regex InternalSpotPrefix = new(@"^[a-z0-9]{4}\s*·\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Lazy<ItemWiki> Default = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Dictionary<uint, IReadOnlyList<WikiSource>> sources;
    private readonly Dictionary<uint, IReadOnlyList<WikiRecipe>> recipesByResult;
    private readonly Dictionary<uint, IReadOnlyList<WikiRecipe>> recipesByIngredient;

    private ItemWiki(ItemWikiData data)
    {
        this.sources = new Dictionary<uint, IReadOnlyList<WikiSource>>(data.Sources.Count);
        foreach (var (itemId, entries) in data.Sources)
        {
            // GatheringItem contains a handful of spearfishing placeholder rows whose
            // localized titles are garbled. The dedicated SpearfishingItem rows below
            // carry the real sources, so omit those placeholders.
            var cleaned = (entries ?? new List<WikiSource>())
                .Where(source => source != null && !string.IsNullOrWhiteSpace(source.Title))
                .Where(source => !(source.Kind == "gather" && (source.Title.Contains('銛') || source.Title.Contains('●'))))
                .GroupBy(source => (source.Kind, source.Title, source.Detail, source.NpcId, source.TerritoryId, source.MapId,
                    source.HasMap ? MathF.Round(source.MapX, 1) : 0f,
                    source.HasMap ? MathF.Round(source.MapY, 1) : 0f))
                .Select(group =>
                {
                    var cleanedSource = group.First();
                    if (cleanedSource.Kind is "fishing" or "spear" or "gather")
                        cleanedSource.Detail = InternalSpotPrefix.Replace(cleanedSource.Detail ?? string.Empty, string.Empty).Trim();
                    return cleanedSource;
                })
                .ToList();
            // GilShop/SpecialShop rows without an NPC link are emitted as a fallback so
            // the item is not lost. When the same offer is also tied to a named NPC, the
            // fallback is only noise; keep the located entry (or the named unlocated NPC).
            var concrete = cleaned.Where(source => source.NpcId != 0).ToList();
            if (concrete.Count > 0)
            {
                cleaned.RemoveAll(source =>
                    ((source.Kind == "vendor" && source.Title == "NPC 商店")
                        || (source.Kind == "exchange" && source.Title == "特殊商店兑换"))
                    && concrete.Any(entry => entry.Kind == source.Kind && entry.Detail == source.Detail));
            }
            if (cleaned.Count > 0)
                this.sources[itemId] = cleaned;
        }

        var byResult = new Dictionary<uint, List<WikiRecipe>>();
        var byIngredient = new Dictionary<uint, List<WikiRecipe>>();
        var validRecipes = 0;
        foreach (var recipe in data.Recipes)
        {
            if (recipe == null || recipe.Result == 0)
                continue;
            recipe.Ingredients ??= new List<WikiIngredient>();
            validRecipes++;
            if (!byResult.TryGetValue(recipe.Result, out var results))
                byResult[recipe.Result] = results = new List<WikiRecipe>();
            results.Add(recipe);

            foreach (var ingredientId in recipe.Ingredients.Where(ingredient => ingredient != null).Select(ingredient => ingredient.Item).Distinct())
            {
                if (ingredientId == 0)
                    continue;
                if (!byIngredient.TryGetValue(ingredientId, out var uses))
                    byIngredient[ingredientId] = uses = new List<WikiRecipe>();
                uses.Add(recipe);
            }
        }

        this.RecipeCount = validRecipes;
        this.recipesByResult = byResult.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<WikiRecipe>)pair.Value);
        this.recipesByIngredient = byIngredient.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<WikiRecipe>)pair.Value);
        this.SourceItemCount = this.sources.Count;
    }

    public int SourceItemCount { get; }

    public int RecipeCount { get; }

    public IReadOnlyList<WikiSource> GetSources(uint itemId) =>
        this.sources.GetValueOrDefault(itemId) ?? Array.Empty<WikiSource>();

    /// <summary>Recipes whose output is the item (how to craft it).</summary>
    public IReadOnlyList<WikiRecipe> GetRecipesMaking(uint itemId) =>
        this.recipesByResult.GetValueOrDefault(itemId) ?? Array.Empty<WikiRecipe>();

    /// <summary>Recipes that consume the item (what it can be used to craft).</summary>
    public IReadOnlyList<WikiRecipe> GetRecipesUsing(uint itemId) =>
        this.recipesByIngredient.GetValueOrDefault(itemId) ?? Array.Empty<WikiRecipe>();

    public static ItemWiki LoadDefault()
    {
        using var stream = typeof(ItemWiki).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException($"缺少内置百科资源：{ResourceName}");
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var data = JsonSerializer.Deserialize<ItemWikiData>(gzip)
            ?? throw new InvalidDataException("内置百科数据为空。");
        return new ItemWiki(data);
    }

    public static ItemWiki FromJson(string json)
    {
        var data = JsonSerializer.Deserialize<ItemWikiData>(json)
            ?? throw new InvalidDataException("百科数据为空。");
        return new ItemWiki(data);
    }

    public static ItemWiki LoadForTests(Func<Stream> openResource)
    {
        using var stream = openResource();
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var data = JsonSerializer.Deserialize<ItemWikiData>(gzip)
            ?? throw new InvalidDataException("内置百科数据为空。");
        return new ItemWiki(data);
    }
}
