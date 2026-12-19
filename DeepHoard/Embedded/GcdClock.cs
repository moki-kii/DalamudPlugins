using System;

namespace RotationSolver;

// One read per decision. Null means the native clock cannot be trusted.
internal static class GcdClock
{
    internal const int Slot = 58 - 1;

    internal static float? Read(bool active, float total, float elapsed)
    {
        if (!active) return 0f;
        if (!float.IsFinite(total) || !float.IsFinite(elapsed) || total <= 0 || elapsed < 0)
            return null;
        return Math.Max(0f, total - elapsed);
    }

    internal static float Resolve(float? native, float estimated) => native ?? estimated;
}
