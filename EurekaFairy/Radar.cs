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
    public Guid Id { get; init; } = Guid.NewGuid();
    public Vector3 Position => new(X, Y, Z);
    public bool Valid => Island.Find(Zone) is { } island && Math.Abs(X) <= 1024
        && Math.Abs(Z + island.OffsetY) <= 1024 && float.IsFinite(Y);
}

internal sealed record Outgoing(Spot Point, string Line);

internal sealed class Radar(List<Spot> history)
{
    private Guid visit = Guid.NewGuid();
    private readonly HashSet<Spot> visible = [];
    private readonly HashSet<Guid> muted = [];
    private readonly List<Spot> removed = [];
    private readonly Queue<Guid> echoes = [];
    private readonly Queue<Guid> shares = [];
    private int channel, number;
    private long nextMessage, nextLoud;
    public static bool Matches(Spot point, float x, float z) =>
        Math.Abs(point.X - x) < 0.01f && Math.Abs(point.Z - z) < 0.01f;
    public bool HasVisible => visible.Count > 0;
    public int Pending => shares.Count;
    public void Cancel() => shares.Clear();

    public void NewVisit()
    {
        visit = Guid.NewGuid();
        visible.Clear();
        removed.Clear();
        muted.Clear();
        echoes.Clear();
        Cancel();
    }

    public void BeginScan()
    {
        visible.Clear();
        muted.Clear();
    }

    // A deleted NPC must leave the loaded area before it can be discovered again.
    public void EndScan() => removed.RemoveAll(p => !muted.Contains(p.Id));

    public bool Delete(Spot point)
    {
        if (!history.Remove(point)) return false;
        if (visible.Remove(point)) removed.Add(point);
        for (int i = shares.Count; i > 0; i--)
        {
            var id = shares.Dequeue();
            if (id != point.Id) shares.Enqueue(id);
        }
        return true;
    }
    public bool Visible(Spot point) => visible.Contains(point);
    public bool Current(Spot point, uint zone) => point.Zone == zone && point.Visit == visit;
    public IEnumerable<Spot> Points(uint zone) => history.Where(p => Current(p, zone))
        .OrderByDescending(Visible).ThenByDescending(p => p.Seen);

    public bool Observe(uint zone, Vector3 pos, DateTimeOffset now)
    {
        bool Nearby(Spot p) => Current(p, zone) && Vector3.DistanceSquared(pos, p.Position) <= 9;
        if (removed.Find(Nearby) is { } skip)
        {
            muted.Add(skip.Id);
            return false;
        }
        var i = history.FindIndex(Nearby);
        var point = i < 0 ? new Spot(zone, pos.X, pos.Y, pos.Z, now, visit)
            : history[i] with { X = pos.X, Y = pos.Y, Z = pos.Z, Seen = now };
        if (!point.Valid) return false;
        if (i >= 0)
        {
            visible.Remove(history[i]);
            history[i] = point;
        }
        else
        {
            if (history.Count >= 256) history.Remove(history.MinBy(p => p.Seen)!);
            history.Add(point);
            echoes.Enqueue(point.Id);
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

    public bool Start(uint zone, int selected, Spot? single = null)
    {
        if (Pending != 0 || (uint)selected >= Channels.Length) return false;
        channel = selected;
        number = 0;
        foreach (var point in Points(zone))
            if (single == null || single.Id == point.Id) shares.Enqueue(point.Id);
        return Pending > 0;
    }

    public Outgoing? Take(uint zone, long ticks)
    {
        if (ticks < nextMessage) return null;
        // Only resolve a queued ID at dispatch. Scans refresh timestamps and may reorder rows.
        Spot? Next(Queue<Guid> queue)
        {
            while (queue.TryDequeue(out var id))
                if (history.Find(p => p.Id == id && Current(p, zone)) is { } point) return point;
            return null;
        }
        if (Next(echoes) is { } echo)
        {
            nextMessage = ticks + 650;
            return new(echo, "/e <flag>");
        }
        var command = Channels[channel].Command;
        var loud = command is "/sh" or "/y";
        if (loud && ticks < nextLoud) return null;
        if (Next(shares) is not { } share) return null;
        nextMessage = ticks + 650;
        if (loud) nextLoud = ticks + 2100;
        return new(share, $"{command} 元灵{++number}<flag>");
    }
}
