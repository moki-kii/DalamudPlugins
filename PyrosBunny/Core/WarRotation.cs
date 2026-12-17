namespace PyrosBunny.Core;

// Pure level-70 Warrior decision layer for the Eureka bunny FATE.
// The 71+ follow-up upgrades, Bloodwhetting/Nascent Flash and the newer
// Inner Release follow-ups are intentionally outside this kit.
internal readonly record struct WarState(
    bool Area,
    int Level,
    uint Combo,
    byte Beast,
    float SurgingRemaining,
    bool InnerReleaseActive,
    bool InfuriateReady,
    bool UpheavalReady,
    bool OnslaughtReady,
    bool InnerReleaseReady);

internal static class WarRotation
{
    public const int MaxLevel = 70;

    public const uint HeavySwing = 31;
    public const uint Maim = 37;
    public const uint StormPath = 42;
    public const uint StormEye = 45;
    public const uint Overpower = 41;
    public const uint MythrilTempest = 16462;
    public const uint InnerBeast = 49;
    public const uint SteelCyclone = 51;
    public const uint Infuriate = 52;
    public const uint FellCleave = 3549;
    public const uint Decimate = 3550;
    public const uint Onslaught = 7386;
    public const uint Upheaval = 7387;
    public const uint InnerRelease = 7389;

    private static int ClampLevel(int level) => Math.Min(level, MaxLevel);

    // Eye adds 30 seconds to Surging Tempest, capped at 60. Do not extend it
    // above 30 seconds (that would waste time) or replace a 500-potency Path
    // with Eye's 220 while the buff still has plenty of time left.
    public const float EyeRefreshAt = 30f;

    public static uint Weaponskill(WarState s)
    {
        if (s.Level < 1) return 0;
        var level = ClampLevel(s.Level);
        if (s.InnerReleaseActive)
        {
            if (s.Area)
                return level >= 60 ? Decimate : level >= 45 ? SteelCyclone : 0;
            return level >= 54 ? FellCleave : level >= 35 ? InnerBeast : 0;
        }

        if (s.Area && level >= 10)
        {
            if (level >= 60 && s.Beast >= 50) return Decimate;
            if (level is >= 45 and < 60 && s.Beast >= 50) return SteelCyclone;
            return level >= 40 && s.Combo == Overpower ? MythrilTempest : Overpower;
        }

        if (level >= 54 && s.Beast >= 50) return FellCleave;
        if (level is >= 35 and < 54 && s.Beast >= 50) return InnerBeast;

        if (s.Combo == 0) return HeavySwing;
        if (s.Combo == HeavySwing) return level >= 4 ? Maim : HeavySwing;
        if (s.Combo == Maim && level >= 26)
        {
            if (level >= 50 && s.SurgingRemaining <= EyeRefreshAt) return StormEye;
            return StormPath;
        }
        return HeavySwing;
    }

    // Ordered oGCD candidates. Charge-pool readiness is supplied by the live
    // action manager, so a second Infuriate/Onslaught charge is usable before
    // the full recharge timer has elapsed.
    public static IEnumerable<uint> OffGlobals(WarState s)
    {
        if (s.Level < 1) yield break;
        var level = ClampLevel(s.Level);
        if (level >= 50 && s.InfuriateReady && s.Beast <= 50) yield return Infuriate;
        if (level >= 70 && s.InnerReleaseReady && !s.InnerReleaseActive && s.SurgingRemaining > 0)
            yield return InnerRelease;
        if (level >= 64 && s.UpheavalReady) yield return Upheaval;
        if (level >= 62 && s.OnslaughtReady) yield return Onslaught;
    }

    public static bool IsOffGlobal(uint action) => action is Infuriate or InnerRelease or Upheaval or Onslaught;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
