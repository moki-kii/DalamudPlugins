using System.Text.Json;

namespace WeiyueSearch.Core;

public sealed record StorageSnapshot(string Label, DateTimeOffset Seen, Dictionary<uint, int> Items);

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

    public static void Add(Dictionary<uint, int> items, uint id, int quantity)
    {
        if (id is >= 1_000_000 and < 1_500_000) id -= 1_000_000;
        else if (id is >= 500_000 and < 1_000_000) id -= 500_000;
        if (id != 0 && quantity > 0)
            items[id] = checked(items.GetValueOrDefault(id) + quantity);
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
        Locations[key] = new(label, now, items);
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
