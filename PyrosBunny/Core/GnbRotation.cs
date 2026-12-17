namespace PyrosBunny.Core;

// Pure level-70 Gunbreaker decision layer for the southern bunny FATE.
// Native levels above 70 use the level-70 kit and a conservative two-cartridge
// cap (the third cartridge is learned at 88). Fated Circle (72), Double Down
// (76), Blasting Zone (80), Hypervelocity (86) and later upgrades are excluded.
internal readonly record struct GnbState(
    bool Area,
    int Level,
    uint Combo,
    int Cartridges,
    int AmmoComboStep,
    float NoMercyRemaining,
    bool NoMercyReady,
    bool SonicBreakReady,
    bool GnashingReady,
    bool ContinuationReady,
    bool BowShockReady,
    bool DangerZoneReady);

internal static class GnbRotation
{
    public const int MaxLevel = 70;
    public const int MaxCartridges = 2;
    public const float Gcd = 2.5f;

    public const uint KeenEdge = 16137;
    public const uint BrutalShell = 16139;
    public const uint SolidBarrel = 16145;
    public const uint DemonSlice = 16141;
    public const uint DemonSlaughter = 16149;
    public const uint GnashingFang = 16146;
    public const uint SavageClaw = 16147;
    public const uint WickedTalon = 16150;
    public const uint BurstStrike = 16162;
    public const uint SonicBreak = 16153;

    public const uint NoMercy = 16138;
    public const uint BowShock = 16159;
    public const uint DangerZone = 16144;
    public const uint Continuation = 16155;
    public const uint JugularRip = 16156;
    public const uint AbdomenTear = 16157;
    public const uint EyeGouge = 16158;

    public const uint NoMercyStatus = 1831;
    public const uint ReadyToBreakStatus = 3886;
    public const uint ReadyToRipStatus = 1842;
    public const uint ReadyToTearStatus = 1843;
    public const uint ReadyToGougeStatus = 1844;

    private static int ClampLevel(int level) => Math.Min(level, MaxLevel);

    private static uint SingleTarget(GnbState s, int level)
    {
        var mercy = s.NoMercyRemaining > 0f;

        // The three-step Gnashing Fang chain must finish before any other
        // weaponskill, or the remaining steps and Continuation are lost.
        if (level >= 60 && s.AmmoComboStep > 0) return GnashingFang;

        // Only No Mercy grants Ready to Break. Use the enabled high-value GCD
        // first; Ready to Rip/Tear/Gouge are spent by OffGlobals before this
        // next weaponskill.
        if (level >= 54 && s.SonicBreakReady) return SonicBreak;

        if (mercy)
        {
            // Spend the two level-70 charges and every cartridge inside the
            // 20-second No Mercy window. Hypervelocity/Ready to Blast is not
            // available at 70, so Burst Strike is used purely as a spender.
            if (level >= 60 && s.GnashingReady && s.Cartridges > 0) return GnashingFang;
            if (level >= 30 && s.Cartridges > 0) return BurstStrike;
        }

        // Do not break a normal combo just to use a discretionary spender.
        if (level >= 4 && s.Combo == KeenEdge) return BrutalShell;
        if (level >= 26 && s.Combo == BrutalShell) return SolidBarrel;

        // Outside No Mercy, hold Gnashing Fang charges for the next 60-second
        // burst. Only dump a second cartridge to prevent overcapping, and hold
        // even that GCD for one beat while No Mercy itself is ready to weave.
        if (!mercy && !s.NoMercyReady && level >= 30 && s.Cartridges >= MaxCartridges)
            return BurstStrike;

        return KeenEdge;
    }

    private static uint AreaTarget(GnbState s, int level)
    {
        var mercy = s.NoMercyRemaining > 0f;

        if (level >= 60 && s.AmmoComboStep > 0) return GnashingFang;
        if (level >= 54 && s.SonicBreakReady) return SonicBreak;

        // Keep the demon combo intact. Its finisher is the only level-70
        // cartridge builder that cleaves.
        if (level >= 40 && s.Combo == DemonSlice) return DemonSlaughter;

        if (mercy)
        {
            // There is no area cartridge spender until Fated Circle at 72.
            // At 70 the charged Gnashing chain and Burst Strike are still
            // stronger on the primary target than low-potency Demon Slice.
            if (level >= 60 && s.GnashingReady && s.Cartridges > 0) return GnashingFang;
            if (level >= 30 && s.Cartridges > 0) return BurstStrike;
        }

        if (!mercy && !s.NoMercyReady && level >= 30 && s.Cartridges >= MaxCartridges)
            return BurstStrike;

        return level >= 40 && s.Combo == DemonSlice ? DemonSlaughter : DemonSlice;
    }

    public static uint Weaponskill(GnbState s)
    {
        if (s.Level < 1) return 0;
        var level = ClampLevel(s.Level);
        if (level < 10) return SingleTarget(s, level);
        return s.Area ? AreaTarget(s, level) : SingleTarget(s, level);
    }

    // Ordered offensive oGCD candidates. Action readiness and cooldown groups
    // are sampled by the live adapter; charges are exposed through readiness.
    public static IEnumerable<uint> OffGlobals(GnbState s)
    {
        if (s.Level < 1) yield break;
        var level = ClampLevel(s.Level);

        // Any weaponskill cancels Ready to Rip/Tear/Gouge, so Continuation
        // always has first claim on the weave window.
        if (level >= 70 && s.ContinuationReady) yield return Continuation;

        if (s.NoMercyRemaining <= 0f && s.NoMercyReady) yield return NoMercy;

        // Bow Shock is a self-centred 60-second damage oGCD whose DoT and
        // direct hit both apply in full to the primary target.
        if (level >= 62 && s.BowShockReady) yield return BowShock;

        if (level >= 18 && s.DangerZoneReady) yield return DangerZone;
    }

    public static bool IsOffGlobal(uint action) => action is
        NoMercy or BowShock or DangerZone or Continuation or
        JugularRip or AbdomenTear or EyeGouge;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
