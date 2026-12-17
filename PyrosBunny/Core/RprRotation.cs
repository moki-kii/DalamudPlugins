namespace PyrosBunny.Core;

// Pure level-70 Reaper decision layer for the southern bunny FATE.
// Native levels above 70 are capped to the level-70 kit. In particular,
// Gluttony (76), Enshroud (80), Plentiful Harvest (88), Arcane Circle (90),
// Perfectio (100) and the 90+ Gibbet/Gallows/Guillotine upgrades are excluded.
internal readonly record struct RprState(
    bool Area,
    int Level,
    uint Combo,
    int Soul,
    int ReaverStacks,
    bool EnhancedGibbet,
    bool EnhancedGallows,
    float DeathDesignRemaining,
    bool SoulReady,
    bool AvatarReady);

internal static class RprRotation
{
    public const int MaxLevel = 70;
    public const float DotRefresh = 12f;
    public const float Gcd = 2.5f;
    public const float RefreshMargin = 0.2f;

    public const uint Slice = 24373;
    public const uint WaxingSlice = 24374;
    public const uint InfernalSlice = 24375;
    public const uint SpinningScythe = 24376;
    public const uint NightmareScythe = 24377;
    public const uint ShadowOfDeath = 24378;
    public const uint WhorlOfDeath = 24379;
    public const uint SoulSlice = 24380;
    public const uint SoulScythe = 24381;
    public const uint Gibbet = 24382;
    public const uint Gallows = 24383;
    public const uint Guillotine = 24384;
    public const uint BloodStalk = 24389;
    public const uint UnveiledGibbet = 24390;
    public const uint UnveiledGallows = 24391;
    public const uint GrimSwathe = 24392;

    public const uint DeathsDesignStatus = 2586;
    public const uint SoulReaverStatus = 2587;
    public const uint EnhancedGibbetStatus = 2588;
    public const uint EnhancedGallowsStatus = 2589;

    private static int ClampLevel(int level) => Math.Min(level, MaxLevel);

    public static uint Weaponskill(RprState s)
    {
        if (s.Level < 1) return 0;
        var level = ClampLevel(s.Level);
        var area = s.Area && level >= 25;

        if (area)
        {
            var refresh = level >= 35 && s.DeathDesignRemaining <= DotRefresh;
            var next = NextAreaCombo(s.Combo, level);
            if (next != 0)
            {
                if (refresh && !CanFinishBeforeExpiry(s.DeathDesignRemaining, AreaComboSteps(s.Combo, level)))
                    return WhorlOfDeath;
                return next;
            }
            if (refresh) return WhorlOfDeath;
            if (level >= 70 && s.ReaverStacks > 0) return Guillotine;
            return SpinningScythe;
        }

        var singleRefresh = level >= 10 && s.DeathDesignRemaining <= DotRefresh;
        var singleNext = NextSingleCombo(s.Combo, level);
        if (singleNext != 0)
        {
            if (singleRefresh && !CanFinishBeforeExpiry(s.DeathDesignRemaining, SingleComboSteps(s.Combo, level)))
                return ShadowOfDeath;
            return singleNext;
        }
        if (singleRefresh) return ShadowOfDeath;
        if (level >= 70 && s.ReaverStacks > 0) return ReaverFinisher(s);
        return Slice;
    }

    // Keep a rolling weaponskill combo ahead of an early DoT refresh. The DoT
    // still wins when its remaining time cannot cover the combo's GCDs plus a
    // small safety margin, so it never clips on the finishing hit.
    private static bool CanFinishBeforeExpiry(float remaining, int steps) =>
        remaining > steps * Gcd + RefreshMargin;

    private static uint NextSingleCombo(uint combo, int level)
    {
        if (level >= 5 && combo == Slice) return WaxingSlice;
        if (level >= 30 && combo == WaxingSlice) return InfernalSlice;
        return 0;
    }

    private static int SingleComboSteps(uint combo, int level)
    {
        if (level >= 30 && combo == Slice) return 2;
        if (combo == Slice) return level >= 5 ? 1 : 0;
        if (level >= 30 && combo == WaxingSlice) return 1;
        return 0;
    }

    private static uint NextAreaCombo(uint combo, int level)
    {
        if (combo != SpinningScythe) return 0;
        return level >= 45 ? NightmareScythe : SpinningScythe;
    }

    private static int AreaComboSteps(uint combo, int level) =>
        combo == SpinningScythe ? 1 : 0;

    private static uint ReaverFinisher(RprState s)
    {
        if (s.EnhancedGibbet) return Gibbet;
        if (s.EnhancedGallows) return Gallows;
        return Gibbet;
    }

    // Ordered oGCD candidates. SoulReady is the live action-manager readiness
    // of the correct Soul Slice/Scythe button and therefore remains true while
    // the second charge is available.
    public static IEnumerable<uint> OffGlobals(RprState s)
    {
        if (s.Level < 1) yield break;
        var level = ClampLevel(s.Level);
        if (level < 50) yield break;
        var area = s.Area && level >= 25;

        if (s.AvatarReady && s.Soul >= 50 && (level < 70 || s.ReaverStacks == 0))
            yield return AvatarStrike(s);
        if (level >= 60 && s.SoulReady && s.Soul <= 50)
            yield return area && level >= 65 ? SoulScythe : SoulSlice;
    }

    private static uint AvatarStrike(RprState s)
    {
        var level = ClampLevel(s.Level);
        if (s.Area && level >= 55) return GrimSwathe;
        if (level >= 70 && s.EnhancedGibbet) return UnveiledGibbet;
        if (level >= 70 && s.EnhancedGallows) return UnveiledGallows;
        return BloodStalk;
    }

    public static bool IsOffGlobal(uint action) =>
        action is SoulSlice or SoulScythe or BloodStalk or UnveiledGibbet or UnveiledGallows or GrimSwathe;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
