using System.Numerics;

namespace PyrosBunny.Core;

internal static class ProbePlanner
{
    // Low ice pocket at X23.2 Y30.7. Mesh projection can snap onto the
    // inaccessible patch across the wall. Do not exclude the upper floor.
    private static readonly Vector3 IcePocket=new(87,722,462);
    internal static readonly Vector3 EastSlope=new(153.25f,721.25f,496.75f);

    private static bool ApproachingSlope(Vector3 player,IReadOnlyList<Location> candidates) =>
        player.X is >80 and <210 && player.Y is >700 and <734 && player.Z is >330 and <480 &&
        candidates.Any(c=>c.Number==13);

    // Model the eight possible replies. A chest near a sector boundary can
    // survive either reply. Count it in both buckets to avoid fragile splits.
    public static float Cost(Vector3 point, Vector3 player, Locator locator)
    {
        var candidates = locator.Candidates;
        if (!float.IsFinite(point.LengthSquared()) || (candidates[0].World.Z<0 ? point.Z > -10 : point.Z < 10) || Vector3.Distance(player,point) < 12 ||
            locator.Samples.Any(s => Locator.Horizontal(point-s.Origin) < 12)) return float.PositiveInfinity;
        if (Math.Abs(point.Y-IcePocket.Y)<8 && Locator.Horizontal(point-IcePocket)<12)
            return float.PositiveInfinity;
        Span<int> buckets = stackalloc int[8];
        buckets.Clear();
        float onward = 0;
        foreach (var chest in candidates)
        {
            var d = chest.World - point;
            var distance = Locator.Horizontal(d);
            // Avoid triggering a coffer at an intermediate stop.
            if (distance < 11) return float.PositiveInfinity;
            onward += d.Length();
            var angle = MathF.Atan2(d.X,-d.Z) / (MathF.PI / 4);
            int nearest = (int)MathF.Round(angle);
            buckets[nearest & 7]++;
            var deviation = angle - nearest;
            if ((0.5f - MathF.Abs(deviation)) * MathF.PI/4 < MathF.Asin(7f / distance))
                buckets[(nearest + Math.Sign(deviation)) & 7]++;
        }
        var n = candidates.Count;
        int sum = 0, max = 0;
        foreach (var count in buckets) { sum += count*count; max = Math.Max(max,count); }
        var move = point - player;
        // Prefer a useful split along the way. If no confident split exists,
        // still allow a change of angle or a different distance band.
        // Allow a useful probe at the ascent to beat a shorter detour back
        // north. Never give this preference to a point that cannot split the set.
        var onRoute=max<n && (Vector3.DistanceSquared(point,EastSlope)<4 && ApproachingSlope(player,candidates) ||
            Vector3.DistanceSquared(point,NorthRoutePlan.NorthSplitProbe)<4 && NorthRoutePlan.NeedsNorthSplitProbe(player,candidates));
        return move.Length() + 1.5f*Math.Abs(move.Y) + 0.72f*onward/n +
               320f*sum/(n*n) + 75f*max/n + (max == n ? 240 : 0) - (onRoute ? 100 : 0);
    }

    public static Queue<Vector3> Rank(Vector3 player, Locator locator)
    {
        var pool = new List<Vector3>();
        var candidates = locator.Candidates;
        Vector3 centre = default;
        foreach (var c in candidates) centre += c.World;
        centre /= candidates.Count;
        // The southern ascent is already on the route to #13 from the east.
        // Score it like every other probe, including after terrain projection.
        if (ApproachingSlope(player,candidates))
            pool.Add(EastSlope);
        if (NorthRoutePlan.NeedsNorthSplitProbe(player,candidates))
            pool.Add(NorthRoutePlan.NorthSplitProbe);
        pool.Add(centre);
        void Ring(Vector3 anchor, int radius)
        {
            for (int i=0; i<8; i++)
            {
                var angle = i*MathF.PI/4;
                pool.Add(anchor + radius*new Vector3(MathF.Cos(angle),0,MathF.Sin(angle)));
            }
        }
        foreach (var r in new[]{24,55,105}) { Ring(centre,r); Ring(player,r); }
        for (int i=0; i<candidates.Count; i++)
        {
            var c = candidates[i].World;
            Ring(c,18);
            Ring(c,42);
            pool.Add(Vector3.Lerp(player,c,0.65f));
            for (int j=0;j<i;j++)
                pool.Add((c+candidates[j].World)*0.5f);
        }
        var spaced = new List<Vector3>();
        foreach (var p in pool.Select(p => (Point:p, Score:Cost(p,player,locator)))
                     .Where(p => float.IsFinite(p.Score)).OrderBy(p => p.Score))
        {
            if (spaced.Any(s => Vector3.DistanceSquared(p.Point,s)<100)) continue;
            spaced.Add(p.Point);
            if (spaced.Count == 48) break;
        }
        return new(spaced);
    }
}
