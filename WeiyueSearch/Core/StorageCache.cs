using System.Text.Json;

namespace WeiyueSearch.Core;

public sealed record StorageSnapshot(string Label, DateTimeOffset Seen, Dictionary<uint, int> Items,
    bool QualityKnown = false)
{
    public StockCounts Lookup(uint id)
    {
        var normal = Items.GetValueOrDefault(id);
        if (Label is StorageCache.Dresser or StorageCache.Cabinet)
            return new(Stored: normal);
        if (!QualityKnown) return new(Unknown: normal);
        return new(normal, Items.GetValueOrDefault(id + StorageCache.HqOffset),
            Items.GetValueOrDefault(id + StorageCache.CollectableOffset));
    }
}

public readonly record struct StockCounts(int Nq = 0, int Hq = 0, int Collectable = 0, int Stored = 0, int Unknown = 0)
{
    public bool Any => Nq > 0 || Hq > 0 || Collectable > 0 || Stored > 0 || Unknown > 0;
    public static StockCounts operator +(StockCounts a, StockCounts b) =>
        new(a.Nq + b.Nq, a.Hq + b.Hq, a.Collectable + b.Collectable, a.Stored + b.Stored, a.Unknown + b.Unknown);

    public string Format(bool compact = false)
    {
        var result = new List<string>(5);
        if (Nq > 0) result.Add(compact ? "NQ" : $"NQ ×{Nq}");
        if (Hq > 0) result.Add(compact ? "HQ" : $"HQ ×{Hq}");
        if (Collectable > 0) result.Add(compact ? "收藏品" : $"收藏品 ×{Collectable}");
        if (Stored > 0) result.Add(compact ? "收纳" : "已收纳");
        if (Unknown > 0) result.Add(compact ? "待确认" : $"品质未知 ×{Unknown}（重新打开可更新）");
        return string.Join(compact ? "/" : "  ", result);
    }
}

public sealed class StorageCache
{
    public const string Dresser = "投影台";
    public const string Cabinet = "收藏柜";
    public const string Saddle = "陆行鸟鞍囊";
    public const string Premium = "扩容鞍囊";
    public static string Retainer(ulong id) => $"retainer-{id:X16}";

    public Dictionary<string, StorageSnapshot> Locations { get; init; } = new();
    private readonly HashSet<string> observed = new();
    private readonly Dictionary<string, Dictionary<uint, int>> pending = new();

    public const uint HqOffset = 1_000_000;
    public const uint CollectableOffset = 500_000;

    // Some sources supply a quality offset, while inventory slots use flags on a base ID.
    public static void Add(Dictionary<uint, int> items, uint id, int quantity, bool hq = false, bool collectable = false)
    {
        if (id == 0 || quantity <= 0 || id >= HqOffset + CollectableOffset) return;
        if (id >= HqOffset) { id -= HqOffset; hq = true; }
        else if (id >= CollectableOffset) { id -= CollectableOffset; collectable = true; }
        if (id == 0) return;
        var key = id + (collectable ? CollectableOffset : hq ? HqOffset : 0);
        items[key] = checked(items.GetValueOrDefault(key) + quantity);
    }

    private static bool Same(Dictionary<uint, int> a, Dictionary<uint, int> b) =>
        a.Count == b.Count && a.All(pair => b.GetValueOrDefault(pair.Key) == pair.Value);

    public bool NeedsConfirmation(string key) => pending.ContainsKey(key);

    // Closing a window invalidates the sampling session, never the saved contents.
    public void Close(string key)
    {
        observed.Remove(key);
        pending.Remove(key);
    }

    public bool Observe(string key, string label, Dictionary<uint, int>? items, DateTimeOffset now)
    {
        if (items == null)
        {
            Close(key);
            return false;
        }
        var first = !observed.Contains(key);
        if (!first && Locations.TryGetValue(key, out var previous)
            && previous.Label == label && Same(previous.Items, items))
        {
            pending.Remove(key);
            return false;
        }
        // Require two complete matching samples on first read or before clearing a location.
        if ((first || items.Count == 0) &&
            (!pending.TryGetValue(key, out var sample) || !Same(sample, items)))
        {
            pending[key] = items;
            return false;
        }
        observed.Add(key);
        pending.Remove(key);
        Locations[key] = new(label, now, items, QualityKnown: true);
        return true;
    }

    public static string FileFor(string folder, ulong character) =>
        Path.Combine(folder, $"storage-v1-{character:X16}.json");

    public static StorageCache Load(string file)
    {
        if (!File.Exists(file)) return new();
        var cache = JsonSerializer.Deserialize<StorageCache>(File.ReadAllText(file));
        if (cache?.Locations == null || cache.Locations.Any(p => p.Value?.Items == null ||
            string.IsNullOrWhiteSpace(p.Value.Label) || p.Value.Items.Any(i => i.Key == 0 || i.Value <= 0)))
            throw new InvalidDataException("Invalid storage snapshot.");
        return cache;
    }

    // Snapshots and their item maps are replaced as a whole and never edited after capture.
    public StorageCache Copy() => new() { Locations = new(Locations) };

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, file, true);
    }
}
