namespace PyrosBunny.Core;

// Pure decision layer for Dragoon in the level-70 Eureka bunny FATE.
// Actions learned above 70 are intentionally absent: even if the live character
// reports a higher native level, this module never requests a post-70 skill.
internal readonly record struct DrgState(
    bool Area,
    int Level,
    uint Combo,
    float PowerSurgeRemaining,
    float ChaosDotRemaining,
    bool LotDActive,
    bool NastrondReady,
    bool LifeSurgeActive,
    float LanceChargeRemaining,
    float BattleLitanyRemaining);

internal static class DrgRotation
{
    public const int MaxLevel = 70;

    public static uint Weaponskill(DrgState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);
        if (s.Area)
        {
            if (level < 40) return 0;
            if (level < 62) return 86; // Doom Spike
            return s.Combo == 86 ? 7397u : 86u; // Doom Spike -> Sonic Thrust -> Doom Spike
        }

        switch (s.Combo)
        {
            case 0:
                return 75; // True Thrust
            case 75:
                if (level < 18) return 78;
                // Power Surge comes from Disembowel; Chaos Thrust applies the DoT.
                var needsBuffs = s.PowerSurgeRemaining <= 8f ||
                    level >= 50 && s.ChaosDotRemaining <= 8f;
                return needsBuffs ? 87u : 78u;
            case 78:
                return level >= 26 ? 84u : 75u; // Vorpal Thrust -> Full Thrust
            case 87:
                return level >= 50 ? 88u : 75u; // Disembowel -> Chaos Thrust
            case 84:
                return level >= 56 ? 3554u : 75u; // Full Thrust -> Fang and Claw
            case 88:
                return level >= 58 ? 3556u : 75u; // Chaos Thrust -> Wheeling Thrust
            case 3554 or 3556:
                return level >= 64 ? 36952u : 75u; // -> Drakesbane
            default:
                return 75;
        }
    }

    // Ordered single-weave candidates. The live adapter tries them in order on
    // each animation-lock tick and stops once the per-GCD weave budget is used.
    public static IEnumerable<uint> OffGlobals(DrgState s)
    {
        var level = Math.Min(s.Level, MaxLevel);
        if (level >= 30 && s.LanceChargeRemaining <= 0) yield return 85;
        if (level >= 52 && s.BattleLitanyRemaining <= 0) yield return 3557;
        if (level >= 60 && !s.LotDActive) yield return 3555; // Geirskogul opens Life of the Dragon

        // A strong weaponskill is coming next: spend Life Surge directly before it.
        if (level >= 6 && !s.LifeSurgeActive && IsStrongLifeSurgeTarget(Weaponskill(s))) yield return 83;

        if (s.LotDActive && level >= 70 && s.NastrondReady) yield return 7400;
        if (level >= 30) yield return 92; // Jump
        if (level >= 50) yield return 96; // Dragonfire Dive
    }

    private static bool IsStrongLifeSurgeTarget(uint weaponskill) => weaponskill is
        84 or // Full Thrust
        88 or // Chaos Thrust
        36952; // Drakesbane

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
