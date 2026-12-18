// DeepHoard configuration migration, GPL-3.0
using System.Text.Json;
using System.Text.Json.Nodes;
using DeepDungeon.Fsd.Runtime;

namespace DeepHoard;

// Only transferable settings belong here. Installation identity and remote services stay local.
internal sealed record ImportSettings(
    FsdSettings Fsd, float MovementYSubtract, bool AutoYAxisAdjustment,
    bool MovementYDisableInParty, bool? CombatDiagnostics = null,
    bool? RecoverRotation = null, bool? RestartRsrInAuto = null)
{
    internal static ImportSettings Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 2 * 1024 * 1024) throw new InvalidDataException("配置文件过大。");
        using var reader = new StreamReader(file);
        var root = JsonNode.Parse(reader.ReadToEnd(), documentOptions: new() { MaxDepth = 32 });
        if (root is not JsonObject obj || obj["Fsd"] is not JsonObject fsd ||
            !(fsd.ContainsKey("Farming") || fsd.ContainsKey("NecromancerFsdScenarioIndex")))
            throw new InvalidDataException("未找到兼容的 FSD 配置。");
        // Dalamud writes Newtonsoft type metadata even inside preference dictionaries.
        StripMetadata(root);
        var settings = root.Deserialize<ImportSettings>() ?? throw new InvalidDataException("无法读取配置。");
        var value = settings.Fsd;
        FsdSettingsValidator.ValidateOrThrow(value);
        if (!float.IsFinite(settings.MovementYSubtract) || Math.Abs(settings.MovementYSubtract) > 15 ||
            value.Farming.DungeonId is < 1 or > 4 || !Enum.IsDefined(value.Farming.OrthosMode) ||
            value.Farming.OrthosStartFloor is not (1 or 21))
            throw new InvalidDataException("地宫、起始层或偏移设置超出允许范围。");
        value.UseDetailedMap = false;
        return settings;
    }

    private static void StripMetadata(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            obj.Remove("$type");
            foreach (var pair in obj) StripMetadata(pair.Value);
        }
        else if (node is JsonArray array)
            foreach (var child in array) StripMetadata(child);
    }

    internal void CopyTo(FsdSettings target)
    {
        // Keep the live object and its attached settings store.
        foreach (var property in typeof(FsdSettings).GetProperties())
            if (property.CanRead && property.CanWrite)
                property.SetValue(target, property.GetValue(Fsd));
    }

    internal static void Transfer(string source, string backup, ImportSettings current,
        Action<ImportSettings> apply, Action save, bool restore)
    {
        var next = Read(source);
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(current);
        var previous = JsonSerializer.Deserialize<ImportSettings>(snapshot)!;
        if (!restore)
        {
            var temp = backup + ".tmp";
            File.WriteAllBytes(temp, snapshot);
            File.Move(temp, backup, true);
        }
        try
        {
            apply(next);
            save();
        }
        catch
        {
            apply(previous);
            throw;
        }
    }
}
