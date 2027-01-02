using System.Numerics;

namespace CarrotHunt;

internal enum TerrainMoveState
{
    WaitingForGround,
    Adjusting,
    Moving,
    Arrived,
}

internal readonly record struct TerrainMove(Vector3 Position, TerrainMoveState State);

internal delegate bool GroundProbe(float x, float z, out float groundY);

// Pure follower used only for legs that must stay underground. The target's Y is ignored: X/Z
// locate the destination and the live probe supplies its ground height. Once below the configured
// ceiling, every update stays at or below ground - Depth (the initial dive starts at the surface).
// While cruising it advances horizontally and tracks the destination's trusted ground in the same
// update: up to 24 m/s horizontally, downward or upward. Only a drop larger than one frame's downward
// budget pauses horizontal travel to deepen. The game still applies gravity between updates:
// pausing horizontal progress for ordinary corrections caused fall/catch-up sawtooth.
//
// A ground-only ray sees the highest collision surface, not necessarily the terrain under our feet.
// When a tower wall or overhanging structure appears in the ray, its roof is immediately metres
// above the last trusted terrain. That discontinuity is NOT ground under our feet: accept only the
// bounded rise of a continuous slope (plus a small time-based allowance for a moving lift), and
// treat a larger jump as a roof. While underneath it the trusted terrain is retained, so the body
// stays buried at the old depth until the probe comes back down. This deliberately prefers being
// deeper than requested over following a roof up through the surface. The memory lives for the
// whole dive (including Hold/Hover and resume), not just one frame.
internal sealed class TerrainFollower
{
    public const float ArrivalRadius = 0.12f;
    public const float Tolerance = 0.002f;
    // Restore the mounted reference run's 24 m/s ceiling for horizontal, descending and ascending
    // motion. The earlier disconnect was caused by the emergency teleport back to the start, not
    // by this sustained movement speed; the user confirmed stable real runs at 12 m/s without it.
    public const float Speed = 24f;
    public const float AscentSpeed = 24f;
    // Natural rolling ground in the live map is well below this rise budget. A vertical wall or
    // roof jump is far above it. This is a safety ceiling on how quickly "ground" may rise under
    // the character per metre travelled, not a navigation limit on reaching the destination.
    public const float MaxTrustedRisePerMetre = 1.6f;
    public const float TrustedLiftPerSecond = 2f;
    // A new dive is seeded with the surface Y where the player actually started. The first
    // raycast may hit a canopy or roof above that starting point; allow only a small step up from
    // the observed surface before the normal slope rules take over.
    public const float InitialSurfaceAllowance = 2f;

    private bool hasTrustedGround;
    private float trustedGround, lastGroundX, lastGroundZ;

    public float Depth { get; }
    public float TrustedGround => trustedGround;

    public TerrainFollower(float depth, float? knownSurfaceY = null)
    {
        Depth = Math.Clamp(depth, 1f, 200f);
        if (knownSurfaceY is float surface && float.IsFinite(surface))
        {
            hasTrustedGround = true;
            trustedGround = surface;
            lastGroundX = lastGroundZ = float.NaN;
        }
    }

    // Anchored mode is used by Hold and once the horizontal destination is reached.
    public TerrainMove Step(Vector3 current, Vector3 target, bool anchored, float deltaSeconds, GroundProbe probe)
    {
        float dt = Math.Clamp(deltaSeconds, 0.001f, 0.1f);
        float step = Speed * dt;
        float ascentStep = AscentSpeed * dt;
        float dx = target.X - current.X, dz = target.Z - current.Z;
        float horizontalSq = dx * dx + dz * dz;
        if (anchored || horizontalSq <= ArrivalRadius * ArrivalRadius)
            return RegulateAt(current, target, step, ascentStep, dt, probe);

        if (!probe(current.X, current.Z, out float rawHere))
            return Missing(current);
        float groundHere = AcceptGround(rawHere, current.X, current.Z, dt);
        float allowedHere = groundHere - Depth;

        // Too shallow directly below us: descend without moving sideways. This is also the initial
        // descent from the surface and the return below ground after releasing the engine.
        if (current.Y > allowedHere + Tolerance)
        {
            float y = MathF.Max(allowedHere, current.Y - step);
            return new(new Vector3(current.X, y, current.Z), TerrainMoveState.Adjusting);
        }

        float horizontal = MathF.Sqrt(horizontalSq);
        float advance = MathF.Min(step, horizontal);
        float nextX = current.X + dx / horizontal * advance;
        float nextZ = current.Z + dz / horizontal * advance;
        float remainingX = target.X - nextX, remainingZ = target.Z - nextZ;
        if (remainingX * remainingX + remainingZ * remainingZ <= ArrivalRadius * ArrivalRadius)
        {
            nextX = target.X;
            nextZ = target.Z;
        }
        if (!probe(nextX, nextZ, out float rawAhead))
            return Missing(current);
        float groundAhead = AcceptGround(rawAhead, nextX, nextZ, dt);
        float allowedAhead = groundAhead - Depth;

        // The ceiling ahead is lower. Usually we can descend to it while advancing in this same
        // update. Only when the required drop exceeds the downward budget do we stop advancing and
        // deepen vertically at the current column. Pausing for every small drop caused another
        // gravity-driven cycle: sink a full step, catch back up, sink again.
        if (allowedAhead < current.Y - step)
        {
            float y = current.Y - step;
            return new(new Vector3(current.X, y, current.Z), TerrainMoveState.Adjusting);
        }

        // Advance and track the destination ceiling in the same update. Clamp toward allowedAhead
        // using the down/up budgets: never above the trusted ceiling, never more than AscentSpeed
        // upward or Speed downward in one command.
        float nextY = Math.Clamp(allowedAhead, current.Y - step, current.Y + ascentStep);
        return new(new Vector3(nextX, nextY, nextZ), TerrainMoveState.Moving);
    }

    private TerrainMove RegulateAt(Vector3 current, Vector3 anchor, float step, float ascentStep, float dt, GroundProbe probe)
    {
        if (!probe(anchor.X, anchor.Z, out float raw))
            return Missing(current);
        float ground = AcceptGround(raw, anchor.X, anchor.Z, dt);
        float desired = ground - Depth;
        float difference = desired - current.Y;
        float y = current.Y + Math.Clamp(difference, -step, ascentStep);
        TerrainMoveState state = difference >= -Tolerance && MathF.Abs(desired - y) <= Tolerance
            ? TerrainMoveState.Arrived
            : TerrainMoveState.Adjusting;
        return new(new Vector3(anchor.X, y, anchor.Z), state);
    }

    // Called once for the current column and once for the next column in travel order. A lower
    // probe is always accepted (cliffs, valleys, leaving a roof). A higher one is accepted only up
    // to the rise possible from the last accepted terrain sample across the distance just probed.
    // lastGroundX/Z move even when a roof is rejected, so allowance does not accumulate while
    // walking a long way underneath one.
    private float AcceptGround(float raw, float x, float z, float dt)
    {
        if (!hasTrustedGround)
        {
            hasTrustedGround = true;
            trustedGround = raw;
            lastGroundX = x;
            lastGroundZ = z;
            return trustedGround;
        }
        float allowance;
        if (float.IsNaN(lastGroundX))
        {
            // Seeded with the starting surface but no probe coordinates yet. Do not give this
            // first sample travel credit: it may be the first roof hit over the starting point.
            allowance = InitialSurfaceAllowance + TrustedLiftPerSecond * dt;
        }
        else
        {
            float dx = x - lastGroundX, dz = z - lastGroundZ;
            float travelled = MathF.Sqrt(dx * dx + dz * dz);
            allowance = MaxTrustedRisePerMetre * travelled + TrustedLiftPerSecond * dt;
        }
        lastGroundX = x;
        lastGroundZ = z;
        float allowed = trustedGround + allowance;
        if (raw <= allowed) trustedGround = raw;
        return trustedGround;
    }

    private static TerrainMove Missing(Vector3 current) => new(current, TerrainMoveState.WaitingForGround);
}

// Owns the trusted-terrain history for one active native-control session. The same follower must
// survive intentional direct movement (Ascend) followed by an emergency return underground
// (Retreat): recreating it mid-ascent would make the first roof hit the new "ground" and could
// lift the character through the surface. Only resetting the session or changing depth replaces it.
internal sealed class TerrainMemory
{
    private TerrainFollower? follower;

    public TerrainFollower Follower => follower ??
        throw new InvalidOperationException("地形跟随尚未在本次地下会话中启用");

    public TerrainFollower Enter(float depth, float? initialSurfaceY = null)
    {
        if (follower == null)
        {
            follower = initialSurfaceY is float surface && float.IsFinite(surface)
                ? new TerrainFollower(depth, surface)
                : new TerrainFollower(depth);
        }
        else if (MathF.Abs(follower.Depth - depth) > 0.001f)
        {
            // The old trusted height is still the best known ground baseline. A depth change alone
            // must not turn an overhead roof into a fresh initial sample.
            follower = new TerrainFollower(depth, follower.TrustedGround);
        }
        return follower;
    }

    public void Reset() => follower = null;
}

// Shared limits for every native position write, including emergency states. A position packet is
// only for continuing the small per-frame motion the game itself already allows. It must never
// turn into an instant relocation: the server sees a displacement divided by a single frame.
internal static class DiveMotionGuard
{
    // Larger than the fastest legal frame step (24 m/s * 0.1 s = 2.4 m) with headroom for a small
    // gravity correction or floating-point drift, but far below any useful "teleport to safety".
    public const float MaxCommandStep = 3f;

    public static bool WithinStep(Vector3 from, Vector3 to)
    {
        if (!float.IsFinite(from.X) || !float.IsFinite(from.Y) || !float.IsFinite(from.Z) ||
            !float.IsFinite(to.X) || !float.IsFinite(to.Y) || !float.IsFinite(to.Z)) return false;
        return Vector3.Distance(from, to) <= MaxCommandStep;
    }

    // Smooth surface return advances only upward, at most AscentSpeed per elapsed second. A frame
    // hitch is clamped to 0.1 s, so no single frame can exceed 2.4 m. The caller decides when the
    // ground height has been reached and only then restores native collision.
    public static float NextAscentY(float currentY, float groundY, float deltaSeconds)
    {
        if (!float.IsFinite(currentY) || !float.IsFinite(groundY)) return currentY;
        var dt = Math.Clamp(deltaSeconds, 0.001f, 0.1f);
        var next = currentY + TerrainFollower.AscentSpeed * dt;
        return MathF.Min(groundY, next);
    }
}

// Horizontal continuation used only while a terrain-following leg temporarily cannot see ground.
// It never guesses a new altitude: the caller keeps the last observed Y and collision bypass, so
// the character stays underground on its original straight line to the candidate. A successful
// probe lets the normal TerrainFollower take over again on that same frame.
internal readonly record struct CoastMove(Vector3 Position, float Remaining);

internal static class DiveCoast
{
    public const float Speed = TerrainFollower.Speed;

    public static CoastMove Next(Vector3 current, Vector3 goal, float deltaSeconds)
    {
        var stay = new CoastMove(current, 0f);
        if (!float.IsFinite(current.X) || !float.IsFinite(current.Y) || !float.IsFinite(current.Z) ||
            !float.IsFinite(goal.X) || !float.IsFinite(goal.Z)) return stay;
        float dx = goal.X - current.X, dz = goal.Z - current.Z;
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        if (!float.IsFinite(distance) || distance <= TerrainFollower.ArrivalRadius) return stay;
        float dt = Math.Clamp(deltaSeconds, 0.001f, 0.1f);
        float advance = MathF.Min(Speed * dt, distance);
        float remaining = distance - advance;
        if (remaining <= TerrainFollower.ArrivalRadius)
            return new(new Vector3(goal.X, current.Y, goal.Z), 0f);
        return new(new Vector3(current.X + dx / distance * advance, current.Y, current.Z + dz / distance * advance),
            remaining);
    }
}
