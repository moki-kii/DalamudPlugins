using System.Numerics;

namespace PyrosBunny.Core;

internal readonly record struct Observation(Vector3 Origin, Hint Hint, long Milliseconds, float Motion = 0);
internal enum Result { Accepted, Duplicate, Conflict, Inactive }

internal sealed class Locator(Location[] locations)
{
    // A short allowance for position sampling delay and imperfect coffer coordinates.
    private const float Drift = 4f;
    private const float HalfSector = MathF.PI / 8;
    private readonly List<Observation> samples = [];
    public IReadOnlyList<Observation> Samples => samples;
    public IReadOnlyList<Location> Candidates { get; private set; } = locations;

    public Result Add(Observation sample)
    {
        if (samples.Count != 0 && samples[^1].Hint == sample.Hint &&
            (sample.Milliseconds - samples[^1].Milliseconds < 800 ||
             Vector3.DistanceSquared(sample.Origin, samples[^1].Origin) < 1f))
            return Result.Duplicate;

        var remaining = Candidates.Where(c => Matches(c.World, sample, samples)).ToArray();
        if (remaining.Length == 0) return Result.Conflict;
        samples.Add(sample);
        Candidates = remaining;
        return Result.Accepted;
    }

    public void Reset()
    {
        samples.Clear();
        Candidates = locations;
    }

    public void Undo()
    {
        if (samples.Count == 0) return;
        var previous = samples.Take(samples.Count - 1).ToArray();
        Reset();
        foreach (var sample in previous) Add(sample);
    }

    public static float Horizontal(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);

    private static bool Matches(Vector3 chest, Observation sample, List<Observation> previous)
    {
        var delta = chest - sample.Origin;
        var distance = Horizontal(delta);
        // World X grows eastward, Z southward. The angle wraps at north.
        var bearing = MathF.Atan2(delta.X, -delta.Z);
        var center = (int)sample.Hint.Bearing * MathF.PI / 4;
        var error = MathF.Abs(MathF.IEEERemainder(bearing - center, 2 * MathF.PI));
        var allowance = Drift + sample.Motion;
        if (distance > allowance && error > HalfSector + MathF.Asin(allowance / distance))
            return false;

        // No assumed thresholds. Reject a reversal only if BOTH planar and 3D
        // distances contradict the order of the two reported bands.
        foreach (var old in previous)
        {
            int order = Math.Sign((int)sample.Hint.Band - (int)old.Hint.Band);
            if (order == 0) continue;
            var before = chest - old.Origin;
            var tolerance = 2 * Drift + sample.Motion + old.Motion;
            if (order * (distance - Horizontal(before)) < -tolerance &&
                order * (delta.Length() - before.Length()) < -tolerance)
                return false;
        }
        return true;
    }
}
