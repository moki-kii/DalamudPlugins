using System.Numerics;
using System.Text.Json;

namespace PyrosBunny.Core;

internal readonly record struct Location(int Number, Vector3 World)
{
    public static Location[] Load(bool north=false)
    {
        using var stream = typeof(Location).Assembly.GetManifestResourceStream(north ? "pyros-north.json" : "pyros-south.json")
                           ?? throw new InvalidDataException("兔子点位资源缺失。");
        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        if (root.GetProperty("territoryId").GetInt32() != Hunt.Pyros ||
            root.GetProperty("fateId").GetInt32() != (north ? Hunt.NorthFate : Hunt.SouthFate))
            throw new InvalidDataException("点位所属地图或临危受命错误。");
        var positions = root.GetProperty("positions").EnumerateArray()
            .Select((p, i) => new Location(i + 1, new Vector3(
                p.GetProperty("x").GetSingle(), p.GetProperty("y").GetSingle(), p.GetProperty("z").GetSingle())))
            .ToArray();
        if (positions.Length != 30 || positions.Select(x => x.World).Distinct().Count() != 30 ||
            positions.Any(x => !float.IsFinite(x.World.LengthSquared()) || (north ? x.World.Z >= 0 : x.World.Z <= 0)))
            throw new InvalidDataException("兔子点位不完整或坐标异常。");
        return positions;
    }
}
