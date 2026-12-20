using System.Numerics;

namespace PyrosBunny.Core;

// A live open-world combat NPC. Position and HitboxRadius come from the game
// object table; Padding is the extra horizontal berth kept around it.
// Pursuing includes a brief target gap during an ongoing chase.
internal readonly record struct NorthThreat(ulong Id, Vector3 Position, float HitboxRadius, bool Pursuing = false,
    Sense Detection=Sense.Unknown, float Yaw=0,uint Cast=0,int Shape=0,float Length=0,float Width=0,uint NameId=0,bool Returning=false,ulong TargetId=0,bool InCombat=false)
{
    public bool TurnBuffer {get;init;}
    public bool Grizzly=>NameId==7829 && Detection==Sense.Sight;
    public bool Hearing=>Detection is Sense.Sound or Sense.Hawk or Sense.SleepingDragon;
    public float HearingRange=>HitboxRadius+(Detection switch { Sense.SleepingDragon=>11f, Sense.Hawk=>8.5f, _=>9f });
    public float Contact=>HitboxRadius+(Detection switch
    {
        Sense.Hawk=>2.3f, Sense.Sound=>1.75f, Sense.SleepingDragon=>1.75f,
        Sense.Sight=>TurnBuffer ? 5f : 0.3f, _=>1.5f
    });
}

internal readonly record struct NorthDanger(ulong Id, Vector3 Position, float Radius, int Segment, float Along);

// Sight uses the current yaw. Quiet paths keep contact clearance even while walking.
internal sealed class NorthAvoidance
{
    public const float DefaultPadding = 8f;
    public const float DefaultDetourMargin = 0.5f;
    public float Padding { get; }
    public float DetourMargin { get; }

    public NorthAvoidance(float padding = DefaultPadding, float detourMargin = DefaultDetourMargin)
    {
        if (!float.IsFinite(padding) || padding < 0) throw new ArgumentOutOfRangeException(nameof(padding));
        if (!float.IsFinite(detourMargin) || detourMargin <= 0) throw new ArgumentOutOfRangeException(nameof(detourMargin));
        Padding = padding;
        DetourMargin = detourMargin;
    }

    public bool CanWalk {get;set;}
    internal float Margin(NorthThreat threat)=>threat.Detection==Sense.SleepingDragon ? 0.3f : DetourMargin;
    public float DangerRadius(NorthThreat threat) =>
        threat.Hearing ? (CanWalk && !threat.Pursuing ? threat.Contact : threat.HearingRange) :
        MathF.Max(0, threat.HitboxRadius) + (threat.Detection==Sense.Sight ? NorthSenses.SightProfile(threat.NameId).Edge : Padding);

    // A retreat path is not a normal destination route: it must move away from
    // anything already targeting the player while also staying outside every
    // other monster's safety circle (using species-specific sight cones for non-pursuing
    // sight mobs so their backs do not wall off the whole canyon).
    public bool EvacuationClear(Vector3 player, IReadOnlyList<Vector3> path,
        IReadOnlyList<NorthThreat> threats, float minimumGain = 1.5f)
    {
        if (path.Count == 0 || !Finite(player) || !float.IsFinite(minimumGain)) return false;
        foreach (var vertex in path) if (!Finite(vertex)) return false;
        foreach (var threat in threats)
        {
            if (!Finite(threat.Position) || !float.IsFinite(threat.HitboxRadius)) continue;
            if (MathF.Abs(player.Y - threat.Position.Y) > 10f &&
                path.All(v => MathF.Abs(v.Y - threat.Position.Y) > 10f)) continue;
            var radius = DangerRadius(threat);
            var clearance = radius + DetourMargin;
            var startDistance = Locator.Horizontal(player - threat.Position);
            var endDistance = Locator.Horizontal(path[^1] - threat.Position);
            if (threat.Pursuing)
            {
                var minDistance = startDistance;
                var previous = player;
                foreach (var vertex in path)
                {
                    var (distance, _) = Distance(previous, vertex, threat.Position);
                    if (distance < minDistance) minDistance = distance;
                    previous = vertex;
                }
                if (endDistance < clearance - 1e-4f) return false;
                if (endDistance < startDistance + minimumGain - 1e-4f) return false;
                if (minDistance < startDistance - 0.05f) return false;
            }
            else if (threat.Detection == Sense.Sight && float.IsFinite(threat.Yaw))
            {
                var contactClear = threat.Contact + 1f;
                var endNeed = NorthSenses.InCone(path[^1], path[^1], threat) != null ? clearance : contactClear;
                if (endDistance < endNeed - 1e-4f) return false;
                var previous = player;
                foreach (var vertex in path)
                {
                    var (distance, _) = Distance(previous, vertex, threat.Position);
                    if (distance < MathF.Min(startDistance, contactClear) - 0.05f) return false;
                    if (NorthSenses.InCone(previous, vertex, threat) is float t)
                    {
                        var coneDist = Locator.Horizontal(Vector3.Lerp(previous, vertex, t) - threat.Position);
                        var coneLimit = NorthSenses.InCone(player, player, threat) != null
                            ? MathF.Min(startDistance, clearance) : clearance;
                        if (coneDist < coneLimit - 0.05f) return false;
                    }
                    previous = vertex;
                }
            }
            else
            {
                var minDistance = startDistance;
                var previous = player;
                foreach (var vertex in path)
                {
                    var (distance, _) = Distance(previous, vertex, threat.Position);
                    if (distance < minDistance) minDistance = distance;
                    previous = vertex;
                }
                if (endDistance < clearance - 1e-4f) return false;
                if (minDistance < MathF.Min(startDistance, clearance) - 0.05f) return false;
            }
        }
        return true;
    }

    // Continuous check while already running a retreat leg: tolerates small terrain
    // curves and nearing the leg endpoint so the player does not brake every 150ms
    // and get hit repeatedly. Still aborts if heading into a pursuer or bystander.
    public bool EvacuationSafeToContinue(Vector3 player, IReadOnlyList<Vector3> path,
        IReadOnlyList<NorthThreat> threats)
    {
        if (path.Count == 0 || !Finite(player)) return false;
        foreach (var vertex in path) if (!Finite(vertex)) return false;
        foreach (var threat in threats)
        {
            if (!Finite(threat.Position) || !float.IsFinite(threat.HitboxRadius)) continue;
            if (MathF.Abs(player.Y - threat.Position.Y) > 10f &&
                path.All(v => MathF.Abs(v.Y - threat.Position.Y) > 10f)) continue;
            var startDistance = Locator.Horizontal(player - threat.Position);
            var endDistance = Locator.Horizontal(path[^1] - threat.Position);
            if (threat.Pursuing)
            {
                // Keep running as long as we are not doubling back into the pursuer.
                if (endDistance < startDistance - 1.5f) return false;
                var previous = player;
                foreach (var vertex in path)
                {
                    var (distance, _) = Distance(previous, vertex, threat.Position);
                    if (distance < startDistance - 2.0f) return false;
                    previous = vertex;
                }
            }
            else
            {
                var radius = DangerRadius(threat);
                var contactClear = threat.Contact + 0.5f;
                var previous = player;
                foreach (var vertex in path)
                {
                    var (distance, along) = Distance(previous, vertex, threat.Position);
                    if (MathF.Abs(previous.Y + (vertex.Y - previous.Y) * along - threat.Position.Y) > 8f)
                    { previous = vertex; continue; }
                    if (threat.Detection == Sense.Sight && float.IsFinite(threat.Yaw))
                    {
                        if (distance < MathF.Min(startDistance, contactClear) - 0.05f) return false;
                        if (NorthSenses.InCone(previous, vertex, threat) is float t)
                        {
                            var coneDist = Locator.Horizontal(Vector3.Lerp(previous, vertex, t) - threat.Position);
                            if (coneDist < MathF.Min(startDistance, radius) - 0.05f) return false;
                        }
                    }
                    else if (distance < MathF.Min(startDistance, radius) - 0.05f)
                        return false;
                    previous = vertex;
                }
            }
        }
        return true;
    }

    // Matching path verifier for emergency breakout (both initial validation and mid-run):
    // keeps clear of every bystander's contact circle while moving away from all pursuers.
    public bool EmergencyClear(Vector3 player, IReadOnlyList<Vector3> path,
        IReadOnlyList<NorthThreat> threats, bool continuing = false, float minimumGain = 4f)
    {
        if (path.Count == 0 || !Finite(player)) return false;
        foreach (var vertex in path) if (!Finite(vertex)) return false;
        foreach (var threat in threats)
        {
            if (!Finite(threat.Position) || !float.IsFinite(threat.HitboxRadius)) continue;
            if (MathF.Abs(player.Y - threat.Position.Y) > 10f &&
                path.All(v => MathF.Abs(v.Y - threat.Position.Y) > 10f)) continue;
            var startDistance = Locator.Horizontal(player - threat.Position);
            var endDistance = Locator.Horizontal(path[^1] - threat.Position);
            var previous = player;
            if (threat.Pursuing)
            {
                var minEnd = continuing ? startDistance - 1.5f : startDistance + minimumGain - 1e-4f;
                var minAlong = continuing ? startDistance - 2.0f : startDistance - 1.5f;
                if (endDistance < minEnd) return false;
                foreach (var vertex in path)
                {
                    var (distance, _) = Distance(previous, vertex, threat.Position);
                    if (distance < minAlong) return false;
                    previous = vertex;
                }
            }
            else
            {
                var contactClear = threat.Contact + (continuing ? 0.5f : 1f);
                if (!continuing && endDistance < contactClear - 1e-4f) return false;
                foreach (var vertex in path)
                {
                    var (distance, along) = Distance(previous, vertex, threat.Position);
                    if (MathF.Abs(previous.Y + (vertex.Y - previous.Y) * along - threat.Position.Y) > 8f)
                    { previous = vertex; continue; }
                    if (distance < MathF.Min(startDistance, contactClear) - 0.05f) return false;
                    previous = vertex;
                }
            }
        }
        return true;
    }

    // Last-resort escape candidates when boxed in by nearby bystanders: keep clear of
    // every monster's body contact circle while decisively moving away from pursuers.
    public IReadOnlyList<Vector3> EmergencyRetreatPoints(Vector3 player, float distance,
        IReadOnlyList<NorthThreat> threats, float minimumGain = 4f)
    {
        if (!Finite(player) || !float.IsFinite(distance) || distance <= 0) return [];
        var chasers = threats.Where(t => t.Pursuing && Finite(t.Position) && float.IsFinite(t.HitboxRadius)).ToArray();
        if (chasers.Length == 0) return [];
        var options = new List<(Vector3 Point, float WeakestGain, float TotalGain)>();
        const int steps = 24;
        for (var i = 0; i < steps; i++)
        {
            var angle = i * MathF.Tau / steps;
            var raw = new Vector3(player.X + MathF.Cos(angle) * distance, player.Y,
                player.Z + MathF.Sin(angle) * distance);
            if (!EmergencyClear(player, [raw], threats, false, minimumGain)) continue;
            var weakest = float.PositiveInfinity;
            var total = 0f;
            foreach (var chaser in chasers)
            {
                var gain = Locator.Horizontal(raw - chaser.Position) - Locator.Horizontal(player - chaser.Position);
                if (gain < weakest) weakest = gain;
                total += gain;
            }
            options.Add((raw, weakest, total));
        }
        return options.OrderByDescending(o => o.WeakestGain).ThenByDescending(o => o.TotalGain)
            .Select(o => o.Point).ToArray();
    }

    // Ground goals on a ring around the player, ordered by how much closer they
    // get to leaving every current pursuer behind. The caller still projects
    // each goal onto reachable mesh and checks the actual returned path with
    // EvacuationClear. No projection, facing or packet trick is done here.
    public IReadOnlyList<Vector3> RetreatPoints(Vector3 player, float distance,
        IReadOnlyList<NorthThreat> threats, float minimumGain = 1.5f)
    {
        if (!Finite(player) || !float.IsFinite(distance) || distance <= 0 || !float.IsFinite(minimumGain)) return [];
        var chasers = threats.Where(t => t.Pursuing && Finite(t.Position) && float.IsFinite(t.HitboxRadius)).ToArray();
        if (chasers.Length == 0) return [];
        var options = new List<(Vector3 Point, float WeakestGain, float TotalGain)>();
        const int steps = 24;
        for (var i = 0; i < steps; i++)
        {
            var angle = i * MathF.Tau / steps;
            var raw = new Vector3(player.X + MathF.Cos(angle) * distance, player.Y,
                player.Z + MathF.Sin(angle) * distance);
            if (!EvacuationClear(player, [raw], threats, minimumGain)) continue;
            var weakest = float.PositiveInfinity;
            var total = 0f;
            foreach (var chaser in chasers)
            {
                var gain = Locator.Horizontal(raw - chaser.Position) - Locator.Horizontal(player - chaser.Position);
                if (gain < weakest) weakest = gain;
                total += gain;
            }
            options.Add((raw, weakest, total));
        }
        return options.OrderByDescending(o => o.WeakestGain).ThenByDescending(o => o.TotalGain)
            .Select(o => o.Point).ToArray();
    }

    public NorthDanger? FirstBlocked(Vector3 player, IReadOnlyList<Vector3> path, IReadOnlyList<NorthThreat> threats)
    {
        if (path.Count == 0 || threats.Count == 0) return null;
        var current = player;
        NorthDanger? first = null;
        for (var segment = 0; segment < path.Count; segment++)
        {
            var next = path[segment];
            // Fail closed if geometry is malformed. The navigator already refuses
            // non-finite mesh vertices; this is a second guard against ever
            // treating an unusable polyline as a verified-clear route.
            if (!Finite(current) || !Finite(next))
                return new NorthDanger(0, player, float.PositiveInfinity, segment, 0);
            foreach (var threat in threats)
            {
                if (!Finite(threat.Position) || !float.IsFinite(threat.HitboxRadius)) continue;
                var radius = DangerRadius(threat);
                var start = Locator.Horizontal(player - threat.Position);
                var (distance, along) = Distance(current, next, threat.Position);
                if (threat.Detection==Sense.Sight && float.IsFinite(threat.Yaw) && distance>threat.Contact)
                {
                    if (NorthSenses.InCone(current,next,threat) is not float t) continue;
                    along=t;
                    distance=Locator.Horizontal(Vector3.Lerp(current,next,t)-threat.Position);
                }
                // A player already inside the radius may move away, never cut closer.
                if (start<=radius && distance>=start-0.05f &&
                    (threat.Detection!=Sense.Sight || !float.IsFinite(threat.Yaw) ||
                     start<=threat.Contact || NorthSenses.InCone(player,player,threat)!=null)) continue;
                if (distance >= radius - 1e-4f ||
                    MathF.Abs(current.Y+(next.Y-current.Y)*along-threat.Position.Y)>8f) continue;
                if (first is not { } existing || segment < existing.Segment ||
                    segment == existing.Segment && along < existing.Along)
                    first = new(threat.Id, threat.Position, radius, segment, along);
            }
            current = next;
        }
        return first;
    }

    public bool IsClear(Vector3 player, IReadOnlyList<Vector3> path, IReadOnlyList<NorthThreat> threats) =>
        FirstBlocked(player, path, threats) == null;

    // Candidate ground waypoints around one blocking circle. They are ordered
    // by total walking distance and are still unprojected: the router asks
    // vnavmesh to project each one onto reachable mesh before trying it. Going
    // around the side of a circle cannot pass through that same circle because
    // both the start and the destination lie outside its convex disk. Paths to
    // a candidate are validated again, so other/nearby monsters are handled by
    // rejecting the candidate rather than assuming a single-obstacle world.
    public IReadOnlyList<Vector3> BypassPoints(Vector3 player, Vector3 destination, NorthDanger blocked,
        IReadOnlyList<NorthThreat> threats)
    {
        if (!Finite(player) || !Finite(destination) || !Finite(blocked.Position) ||
            !float.IsFinite(blocked.Radius) || blocked.Radius <= 0) return [];
        var center = blocked.Position;
        var toDestination = Locator.Horizontal(destination - center);
        if (toDestination <= blocked.Radius + 0.05f &&
            !threats.Any(t=>t.Id==blocked.Id && t.Detection==Sense.Sight)) return [];
        var blocking = threats.Where(t=>t.Id==blocked.Id).ToArray();
        var sight = blocking.Length==1 && blocking[0].Detection==Sense.Sight && float.IsFinite(blocking[0].Yaw);
        var direction = MathF.Atan2(destination.Z - center.Z, destination.X - center.X);
        var margin=blocking.Length==1 ? Margin(blocking[0]) : DetourMargin;
        var radius = blocked.Radius + margin;
        ReadOnlySpan<float> radii = sight ? [blocking[0].Contact + DetourMargin, radius] : [radius];
        var points = new List<Vector3>(32);
        // Prefer sides roughly perpendicular to the direction of travel, then
        // widen toward the far side and narrow toward the near side. For sight
        // threats, also allow tight rear-clearance points outside the cone.
        ReadOnlySpan<float> offsets = [90f, 75f, 105f, 60f, 120f, 45f, 135f, 30f, 150f, 20f, 160f];
        foreach (var r in radii)
        foreach (var offset in offsets)
        foreach (var sign in new[] { -1f, 1f })
        {
            var angle = direction + sign * offset * MathF.PI / 180f;
            var point = new Vector3(center.X + MathF.Cos(angle) * r, center.Y,
                center.Z + MathF.Sin(angle) * r);
            if (Locator.Horizontal(point - player) < 1.5f) continue;
            if (!IsClear(player, [point], threats)) continue;
            // Another obstacle farther down the road is handled on the next leg.
            if (!IsClear(point, [destination], blocking)) continue;
            if (points.Any(existing => Vector3.DistanceSquared(existing, point) < 0.25f)) continue;
            points.Add(point);
        }
        points.Sort((a, b) => RouteLength(player, a, destination).CompareTo(RouteLength(player, b, destination)));
        return points;
    }

    private static float RouteLength(Vector3 a, Vector3 b, Vector3 c) =>
        Vector3.Distance(a, b) + Vector3.Distance(b, c);

    internal static (float Distance, float Along) Distance(Vector3 a, Vector3 b, Vector3 center)
    {
        var ab = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        var ac = new Vector3(center.X - a.X, 0, center.Z - a.Z);
        var lengthSq = ab.LengthSquared();
        var t = lengthSq < 1e-10f ? 0 : Math.Clamp(Vector3.Dot(ac, ab) / lengthSq, 0f, 1f);
        var closest = new Vector3(a.X + ab.X * t, 0, a.Z + ab.Z * t);
        var horizontal = new Vector3(center.X - closest.X, 0, center.Z - closest.Z);
        return (horizontal.Length(), t);
    }

    private static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
}
