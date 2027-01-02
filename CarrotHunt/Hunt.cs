using System.Numerics;
namespace CarrotHunt;

internal sealed class MarkerBook
{
    private readonly List<Vector3> points = [];
    public IReadOnlyList<Vector3> Points => points;
    public void Reset() => points.Clear();

    public bool Remember(Sight sight)
    {
        var p = sight.Pos;
        if (sight.Type != Hunt.Marker || !float.IsFinite(p.X) || !float.IsFinite(p.Y) ||
            !float.IsFinite(p.Z) || points.Any(x => Vector3.DistanceSquared(x, p) < 1)) return false;
        points.Add(p);
        return true;
    }
}

internal readonly record struct Sight(ulong Id, uint Type, Vector3 Pos, bool Targetable);
internal enum Act { Wait, Move, Use, Open, Stop }
internal readonly record struct Order(Act Action, string Label, Vector3 Goal = default, ulong Id = 0);

internal sealed class Hunt(uint zone, bool repeat, OptionalSpot enabledSpots = OptionalSpot.All)
{
    public const uint Marker = 2010139, Box = 2012936, Item = 48096;
    private readonly List<Vector3> remaining = [.. Spots.For(zone, enabledSpots)];
    private readonly List<Vector3> skipped = [];
    private readonly HashSet<ulong> used = [];
    private Vector3? waypoint, anchor;
    private ulong markerId, boxId;
    private long arrived, issued, lastClick, missing;
    private int clicks;
    public int Left => remaining.Count;
    public bool RoundComplete { get; private set; }
    // Normal completion only: enables the automatic camp return in single-box and one-round modes.
    public bool ReturnReady { get; private set; }
    public UseCheck Use { get; private set; } = new();
    public int Done { get; private set; }

    public Order Next(long now, Vector3 player, int stock, Sight[] visible)
    {
        if (anchor is Vector3 origin)
        {
            Use.Observe(0, stock);
            Use.ObserveBox(origin, visible);
            var chest = visible.Where(s => s.Type == Box && Vector3.Distance(s.Pos, origin) <= 10
                    && s.Targetable && (boxId == 0 || s.Id == boxId))
                .OrderBy(s => Vector3.DistanceSquared(s.Pos, origin)).FirstOrDefault();
            if (chest.Type == Box)
            {
                missing = 0;
                boxId = chest.Id;
                if (now - issued > 60000) return new(Act.Stop, "兔箱交互超时，请手动检查");
                if (Vector3.Distance(player, chest.Pos) > 2)
                    return new(Act.Move, "靠近兔箱", chest.Pos);
                if (clicks > 0 && now - lastClick < 2500) return new(Act.Wait, "等待开箱结果");
                if (clicks >= 3) return new(Act.Stop, "兔箱仍可交互，请手动检查");
                return new(Act.Open, "尝试开启兔箱", chest.Pos, chest.Id);
            }
            if (clicks > 0)
            {
                if (Vector3.Distance(player, origin) > 13) return new(Act.Stop, "已远离兔箱，结果未知");
                if (missing == 0) missing = now;
                if (now - missing < 1800) return new(Act.Wait, "确认兔箱消失");
                Done++;
                if (!Use.Activated) return new(Act.Stop, "未见胡萝卜生效或兔箱出现，兔箱却已消失，请核对掉落");
                if (!repeat)
                {
                    ReturnReady = true;
                    return new(Act.Stop, "兔箱已消失，开箱流程完成");
                }
                used.Add(markerId);
                anchor = null;
                Use = new();
                boxId = 0;
                clicks = 0;
                missing = 0;
                return new(Act.Wait, "继续巡查");
            }
            if (now - issued >= 25000)
                return new(Act.Stop, Use.Timeout);
            var decision = Use.Decide(now, stock, player, origin, markerId, visible, 1.8f);
            if (decision == UseDecision.Stop) return new(Act.Stop, Use.Failure);
            if (decision == UseDecision.Retry) return new(Act.Use, "重试使用胡萝卜", origin, markerId);
            return new(Act.Wait, Use.Activated ? "已确认胡萝卜生效，等待兔箱" : "等待道具生效");
        }

        if (stock <= 0) return new(Act.Stop, "没有胡萝卜（48096）");
        var marker = visible.Where(s => s.Type == Marker && !used.Contains(s.Id)
                && !skipped.Any(p => Vector3.Distance(p, s.Pos) < 3))
            .OrderBy(s => Vector3.DistanceSquared(s.Pos, player)).FirstOrDefault();
        if (marker.Type == Marker)
        {
            arrived = 0;
            if (Vector3.Distance(player, marker.Pos) > 1.8f)
                return new(Act.Move, "走向胡萝卜标记", marker.Pos);
            if (visible.Any(s => s.Type == Box && Vector3.Distance(s.Pos, marker.Pos) <= 10))
                return new(Act.Stop, "附近已有兔箱，请先手动核对");
            return new(Act.Use, "使用胡萝卜", marker.Pos, marker.Id);
        }
        if (remaining.Count == 0)
        {
            RoundComplete = repeat;
            ReturnReady = true;
            return new(Act.Stop, "本轮候选点已查完");
        }
        waypoint ??= remaining.MinBy(p => Vector3.DistanceSquared(p, player));
        if (Vector3.Distance(player, waypoint.Value) > 15)
        {
            arrived = 0;
            return new(Act.Move, "巡查候选点", waypoint.Value);
        }
        if (arrived == 0) arrived = now;
        if (now - arrived >= 2500) Skip(waypoint.Value);
        return new(Act.Wait, "等待附近标记加载");
    }

    public void Sent(Order order, long now, int stock)
    {
        if (order.Action == Act.Open)
        {
            clicks++;
            lastClick = now;
        }
        else if (order.Action == Act.Use)
        {
            Use.Sent(now, stock);
            anchor = order.Goal;
            markerId = order.Id;
            issued = now;
        }
    }

    public bool Skip(Vector3 goal)
    {
        if (anchor != null) return false;
        skipped.Add(goal);
        remaining.RemoveAll(p => Vector3.Distance(p, goal) < 15);
        waypoint = null;
        arrived = 0;
        return true;
    }
}

internal static class Danger
{
    public static bool Near(Vector3 from, Vector3 toward, Vector3 enemy)
    {
        var delta = toward - from;
        var len = delta.Length();
        if (len < 0.01f) return Vector3.Distance(enemy, from) < 14;
        var dir = delta / len;
        var closest = from + dir * Math.Clamp(Vector3.Dot(enemy - from, dir), 0, Math.Min(len, 10));
        return Vector3.Distance(enemy, closest) < 14;
    }
}
