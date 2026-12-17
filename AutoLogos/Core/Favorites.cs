using System.Text.Json;

namespace AutoLogos.Core;

internal sealed record Favorite(string Name, Selection Choice);

internal sealed class Favorites
{
    private readonly string path;
    public IReadOnlyList<Favorite> Items { get; private set; } = [];

    public Favorites(string directory)
    {
        path = Path.Combine(directory, "favorites.json");
        if (!File.Exists(path)) return;
        var entries = JsonSerializer.Deserialize<Favorite[]>(File.ReadAllText(path));
        if (entries == null || entries.Any(f => f == null || !f.Choice.IsValid || f.Name == null))
            throw new InvalidDataException("收藏文件中有无法识别的组合。");
        Items = entries;
    }

    public void Save(Selection choice, string name)
    {
        if (!choice.IsValid) throw new ArgumentException("无效的文理组合。", nameof(choice));
        var next = Items.ToList();
        var item = new Favorite(name.Trim(), choice);
        var index = next.FindIndex(f => f.Choice == choice);
        if (index < 0) next.Add(item);
        else next[index] = item;
        Commit(next);
    }

    public void Remove(Selection choice) => Commit(Items.Where(f => f.Choice != choice).ToList());

    private void Commit(List<Favorite> next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(next));
        File.Move(temp, path, overwrite: true);
        Items = next;
    }
}
