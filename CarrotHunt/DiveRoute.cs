using System.Numerics;

namespace CarrotHunt;

// Horizontal patrol planning for North Horn (1346). While every floating-island carrot
// selection is off, the southwest pocket below the islands is treated as a no-go area.
// Its boundary comes from the user's manual return along the northeast coast in
// trace-1346-20270102-124745-898-fcd534.csv, extended beyond the map edges. The convex hull
// deliberately keeps the small indentations of that flight on the forbidden side; it can only
// move the route farther northeast onto the main land, never into the pocket. Selecting any
// floating-island point (A, B or C) removes the restriction for the whole run.
internal static class DiveRoute
{
    private const double Clearance = 6.0;
    private const double Eps = 1e-7;

    // Closed convex polygon in (world X, world Z), extending the measured flight southwest
    // beyond the map edges. The measured coast itself is the northeast boundary from vertex 1
    // through vertex 4; the other vertices only close the off-map southwest side.
    public static readonly Vector2[] SouthwestFloatingIslands =
    [
        new(-2000f, 386f),
        new(-878.6f, 385.8f),
        new(-503.9f, 754.7f),
        new(-422.3f, 845.5f),
        new(-343.1f, 960.6f),
        new(0f, 2000f),
        new(-2000f, 2000f),
    ];

    // Moving each polygon vertex along the sum of its adjacent outward normals places the
    // navigation vertices just outside the forbidden region by Clearance.
    private static readonly Vector2[] GuardVertices = MakeGuardVertices();

    private static Vector2[] MakeGuardVertices()
    {
        var result = new Vector2[SouthwestFloatingIslands.Length];
        int n = SouthwestFloatingIslands.Length;
        for (int i = 0; i < n; i++)
        {
            Vector2 prev = SouthwestFloatingIslands[(i + n - 1) % n];
            Vector2 at = SouthwestFloatingIslands[i];
            Vector2 next = SouthwestFloatingIslands[(i + 1) % n];
            Vector2 e1 = at - prev, e2 = next - at;
            // The polygon is counter-clockwise: the outward (right-hand) normal of (dx,dz)
            // is (dz,-dx).
            var n1 = Vector2.Normalize(new Vector2(e1.Y, -e1.X));
            var n2 = Vector2.Normalize(new Vector2(e2.Y, -e2.X));
            result[i] = at + (float)Clearance * (n1 + n2);
        }
        return result;
    }

    // Only the four vertices on the measured northeast coast are useful routing nodes. The
    // off-map southwest extensions are deliberately not escape targets: leaving through those
    // would mean travelling deeper into the covered pocket.
    private static readonly Vector2[] CoastGuards = GuardVertices[1..5];

    public static bool AvoidSouthwest(OptionalSpot enabled) =>
        (enabled & (OptionalSpot.NorthFloatingIslandA | OptionalSpot.NorthFloatingIslandB |
                    OptionalSpot.NorthFloatingIslandC)) == 0;

    public static Vector2[] Plan(Vector3 from, Vector3 to, bool avoidSouthwestFloatingIslands) =>
        Plan(new Vector2(from.X, from.Z), new Vector2(to.X, to.Z), avoidSouthwestFloatingIslands);

    public static Vector2[] Plan(Vector2 from, Vector2 to, bool avoidSouthwestFloatingIslands)
    {
        if (!avoidSouthwestFloatingIslands || !SegmentBlocked(from, to)) return [to];
        if (SegmentBlocked(from, to) && SegmentBlocked(from, from))
        {
            // Starting inside the restricted pocket is outside the normal route plan. Leave
            // toward the nearest main-land guard on the measured coast, never deeper southwest.
            int nearest = 0;
            for (int i = 1; i < CoastGuards.Length; i++)
                if (Vector2.DistanceSquared(from, CoastGuards[i]) <
                    Vector2.DistanceSquared(from, CoastGuards[nearest])) nearest = i;
            return [CoastGuards[nearest], .. Plan(CoastGuards[nearest], to, true)];
        }

        // For ordinary outside-to-outside detours the complete offset hull is a valid
        // visibility graph (including the off-map extension vertices). Only the "started
        // inside" escape above is restricted to the main-land coast.
        int guards = GuardVertices.Length;
        int target = guards + 1;
        var nodes = new Vector2[guards + 2];
        nodes[0] = from;
        nodes[target] = to;
        Array.Copy(GuardVertices, 0, nodes, 1, guards);

        var distance = new double[nodes.Length];
        var previous = new int[nodes.Length];
        var used = new bool[nodes.Length];
        Array.Fill(distance, double.PositiveInfinity);
        Array.Fill(previous, -1);
        distance[0] = 0;

        for (int step = 0; step < nodes.Length; step++)
        {
            int current = -1;
            for (int i = 0; i < nodes.Length; i++)
                if (!used[i] && (current < 0 || distance[i] < distance[current])) current = i;
            if (current < 0 || double.IsPositiveInfinity(distance[current])) break;
            used[current] = true;
            if (current == target) break;
            for (int next = 0; next < nodes.Length; next++)
            {
                if (used[next]) continue;
                var candidate = distance[current] + Vector2.Distance(nodes[current], nodes[next]);
                if (candidate >= distance[next] || SegmentBlocked(nodes[current], nodes[next])) continue;
                distance[next] = candidate;
                previous[next] = current;
            }
        }

        // A convex pocket always has a path through its outward-offset coast vertices. If the
        // visibility graph somehow cannot find one (for example invalid input), fail closed by
        // staying at the current position rather than returning the unsafe direct target.
        if (previous[target] < 0) return [from];
        var path = new List<Vector2>();
        for (int at = target; at > 0; at = previous[at]) path.Add(nodes[at]);
        path.Reverse();
        return [.. path];
    }

    public static float PathLength(Vector3 from, Vector3 to, bool avoidSouthwestFloatingIslands)
    {
        var a = new Vector2(from.X, from.Z);
        float total = 0f;
        foreach (var point in Plan(from, to, avoidSouthwestFloatingIslands))
        {
            total += Vector2.Distance(a, point);
            a = point;
        }
        return total;
    }

    // True when the closed segment touches or enters the measured convex pocket. The
    // clearance nodes lie outside this original polygon; visibility is tested against the
    // measured boundary, so their connecting segments remain on the safe side.
    private static bool SegmentBlocked(Vector2 a, Vector2 b)
    {
        double lo = 0.0, hi = 1.0;
        var polygon = SouthwestFloatingIslands;
        for (int i = 0; i < polygon.Length; i++)
        {
            Vector2 p = polygon[i], q = polygon[(i + 1) % polygon.Length];
            double ex = q.X - p.X, ez = q.Y - p.Y;
            double atA = ex * (a.Y - p.Y) - ez * (a.X - p.X);
            double atB = ex * (b.Y - p.Y) - ez * (b.X - p.X);
            if (Math.Abs(atB - atA) < Eps)
            {
                if (atA < -Eps) return false; // wholly outside this supporting half-plane
                continue;
            }
            double crossing = atA / (atA - atB);
            if (atB > atA) lo = Math.Max(lo, crossing);
            else hi = Math.Min(hi, crossing);
            if (lo > hi + Eps) return false;
        }
        return lo <= hi + Eps;
    }
}
