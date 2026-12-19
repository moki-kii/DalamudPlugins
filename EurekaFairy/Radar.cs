using System.Numerics;

namespace EurekaFairy;

public sealed record Island(uint Map, uint NameId, string Name, int OffsetY = 0)
{
    public static Island? Find(uint zone) => zone switch
    {
        732 => new(414, 7184, "常风元灵"),
        763 => new(467, 7567, "恒冰元灵"),
        795 => new(484, 7764, "涌火元灵"),
        827 => new(515, 8131, "丰水元灵", 475),
        _ => null
    };
}

public sealed record Spot(uint Zone, float X, float Y, float Z, DateTimeOffset Seen, Guid Visit)
{
    public Vector3 Position => new(X, Y, Z);
    public bool Valid => Island.Find(Zone) is { } island && Math.Abs(X) <= 1024
        && Math.Abs(Z + island.OffsetY) <= 1024 && float.IsFinite(Y);
}

internal sealed class Radar(List<Spot> history)
{
    private Guid visit = Guid.NewGuid();
    private readonly HashSet<Spot> visible = [];
    public void NewVisit()
    {
        visit = Guid.NewGuid();
        visible.Clear();
    }

    public void BeginScan() => visible.Clear();
    public bool Visible(Spot point) => visible.Contains(point);
    public bool Current(Spot point, uint zone) => point.Zone == zone && point.Visit == visit;
    public IEnumerable<Spot> Points(uint zone) => history.Where(p => Current(p, zone))
        .OrderByDescending(Visible).ThenByDescending(p => p.Seen);

    public bool Observe(uint zone, Vector3 pos, DateTimeOffset now)
    {
        var point = new Spot(zone, pos.X, pos.Y, pos.Z, now, visit);
        if (!point.Valid) return false;
        var i = history.FindIndex(p => Current(p, zone) && Vector3.DistanceSquared(pos, p.Position) <= 9);
        if (i >= 0)
        {
            visible.Remove(history[i]);
            history[i] = point;
        }
        else
        {
            if (history.Count >= 256) history.Remove(history.MinBy(p => p.Seen)!);
            history.Add(point);
        }
        visible.Add(point);
        return i < 0;
    }

    public static readonly (string Name, string Command)[] Channels = [
        ("小队", "/p"), ("喊话", "/sh"), ("呼喊", "/y"), ("说话", "/s"),
        ("团队", "/a"), ("部队", "/fc"), ("新人频道", "/n"),
        .. Enumerable.Range(1,8).Select(i => ($"通讯贝 {i}", $"/l{i}")),
        .. Enumerable.Range(1,8).Select(i => ($"跨界通讯贝 {i}", $"/cwl{i}"))
    ];

    public string? Message(Spot point, uint zone, int channel)
    {
        if (!Current(point, zone) || !history.Contains(point) || (uint)channel >= Channels.Length
            || Island.Find(zone) is not { } island) return null;
        var note = Visible(point) ? "" : $"（{point.Seen.LocalDateTime:HH:mm} 最后发现）";
        return $"{Channels[channel].Command} {island.Name}{note} <flag>";
    }
}
