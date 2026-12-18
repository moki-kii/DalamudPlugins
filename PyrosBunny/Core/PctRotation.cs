namespace PyrosBunny.Core;

/// <summary>
/// Level-70 Pictomancer decisions for the built-in bunny-FATE mode.
/// Only damage actions learned at or below level 70 are returned. The live
/// adapter resolves adjusted motif, Muse and hammer actions and supplies
/// status/charge state; this class contains the deterministic priorities.
/// </summary>
internal readonly record struct PctState(
    bool Area,
    int Level,
    int PaletteGauge,
    bool CreatureMotifDrawn,
    bool WeaponMotifDrawn,
    bool LandscapeMotifDrawn,
    bool MooglePortraitReady,
    bool Aetherhues,
    bool AetherhuesII,
    int SubtractiveStacks,
    int HammerStacks,
    bool LivingMuseReady,
    bool StrikingMuseReady,
    bool StarryMuseReady,
    bool SubtractivePaletteReady,
    bool MogReady, bool FreePalette=false)
{
    public int Hue => AetherhuesII ? 2 : Aetherhues ? 1 : 0;
}

internal static class PctRotation
{
    public const int MaxLevel = 70;

    // Pictomancer (job 42). Hidden upgrade/adjusted rows are kept here so the
    // adapter can pass the real current action to the timing and geometry
    // checks without guessing from the base RGB buttons.
    public const uint FireInRed = 34650;
    public const uint AeroInGreen = 34651;
    public const uint WaterInBlue = 34652;
    public const uint BlizzardInCyan = 34653;
    public const uint StoneInYellow = 34654;
    public const uint ThunderInMagenta = 34655;
    public const uint FireIIinRed = 34656;
    public const uint AeroIIinGreen = 34657;
    public const uint WaterIIinBlue = 34658;
    public const uint BlizzardIIinCyan = 34659;
    public const uint StoneIIinYellow = 34660;
    public const uint ThunderIIinMagenta = 34661;

    public const uint CreatureMotif = 34689;
    public const uint WeaponMotif = 34690;
    public const uint LandscapeMotif = 34691;
    public const uint PomMuse = 34670;
    public const uint WingedMuse = 34671;
    public const uint StrikingMuse = 34674;
    public const uint StarryMuse = 34675;
    public const uint MogOfTheAges = 34676;
    public const uint HammerStamp = 34678;
    public const uint SubtractivePalette = 34683;
    public const uint LivingMuse = 35347;
    public const uint SteelMuse = 35348;
    public const uint ScenicMuse = 35349;

    public const uint SubtractivePaletteStatus = 3674;
    public const uint AetherhuesStatus = 3675;
    public const uint AetherhuesIIStatus = 3676;
    public const uint HammerTimeStatus = 3680;

    private static uint SubtractiveSpell(int level, bool area, int hue)
    {
        if (level < 60) return 0;
        if (area)
            return hue == 2 ? ThunderIIinMagenta : hue == 1 ? StoneIIinYellow : BlizzardIIinCyan;
        return hue == 2 ? ThunderInMagenta : hue == 1 ? StoneInYellow : BlizzardInCyan;
    }

    private static uint AetherhueSpell(int level, bool area, int hue)
    {
        // Below level 45 Water II / Aero II are not all available; use the
        // complete single-target colour loop there and on single targets.
        var packed = area && level >= 45;
        if (hue == 2 && level >= 15)
            return packed ? WaterIIinBlue : WaterInBlue;
        if (hue == 1 && level >= 5)
            return packed ? AeroIIinGreen : AeroInGreen;
        if (packed && level >= 25)
            return FireIIinRed;
        return FireInRed;
    }

    public static bool IsMotif(uint action)=>action is LandscapeMotif or CreatureMotif or WeaponMotif;

    public static uint Weaponskill(PctState s,bool allowMotifs=true)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // Paint a burst anchor first, then spend hammer charges. Motifs are
        // only painted while their Muse has a charge available: painting one
        // during the 40s/60s recharge would waste a buff GCD that cannot be
        // converted into its Muse yet.
        if (allowMotifs && level >= 70 && !s.LandscapeMotifDrawn && s.StarryMuseReady)
            return LandscapeMotif;
        if (level >= 50 && s.HammerStacks > 0)
            return HammerStamp;
        if (allowMotifs && level >= 30 && !s.CreatureMotifDrawn && s.LivingMuseReady)
            return CreatureMotif;
        if (allowMotifs && level >= 50 && s.HammerStacks == 0 && !s.WeaponMotifDrawn && s.StrikingMuseReady)
            return WeaponMotif;

        if (level >= 60 && s.SubtractiveStacks > 0)
            return SubtractiveSpell(level, s.Area && level >= 60, s.Hue);
        return AetherhueSpell(level, s.Area, s.Hue);
    }

    public static IEnumerable<uint> OffGlobals(PctState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        if (level >= 70 && s.LandscapeMotifDrawn && s.StarryMuseReady)
            yield return StarryMuse;
        // Spend gauge before printing plain RGB and immediately enter the
        // Blue combo. This also beats Muses in the weave order when several
        // abilities become ready together.
        if (level >= 60 && (s.PaletteGauge >= 50 || s.FreePalette) && s.SubtractiveStacks <= 0 &&
            s.SubtractivePaletteReady)
            yield return SubtractivePalette;
        if (level >= 30 && s.MooglePortraitReady && s.MogReady)
            yield return MogOfTheAges;
        if (level >= 30 && s.CreatureMotifDrawn && s.LivingMuseReady)
            yield return LivingMuse;
        if (level >= 50 && s.WeaponMotifDrawn && s.StrikingMuseReady && s.HammerStacks == 0)
            yield return SteelMuse;
    }

    public static bool IsOffGlobal(uint action) =>
        action is StarryMuse or PomMuse or WingedMuse or MogOfTheAges or StrikingMuse or
            SubtractivePalette or LivingMuse or SteelMuse or ScenicMuse;

    public static bool IsGcdAction(uint action) =>
        action is FireInRed or AeroInGreen or WaterInBlue or BlizzardInCyan or StoneInYellow or
            ThunderInMagenta or FireIIinRed or AeroIIinGreen or WaterIIinBlue or BlizzardIIinCyan or
            StoneIIinYellow or ThunderIIinMagenta or CreatureMotif or WeaponMotif or LandscapeMotif or
            HammerStamp;

    // Splash actions with full primary-target potency are useful even when a
    // lone rabbit is the only target. Ordinary AoE hue spells remain pack-only.
    public static bool CanUseOnSingleTarget(uint action) =>
        action is PomMuse or WingedMuse or MogOfTheAges or HammerStamp;

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        gcdRemaining >= 0 && (!gcdActive || gcdRemaining <= 0.05f);

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed < 0 || weavesUsed >= 2 || !IsOffGlobal(action))
            return false;
        var needed = weavesUsed == 0 ? 0.4f : 1.25f;
        return gcdRemaining >= needed;
    }
}
