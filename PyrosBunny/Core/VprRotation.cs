namespace PyrosBunny.Core;

/// <summary>
/// Level-70 Viper damage decisions for the built-in bunny-FATE mode.
/// Only weaponskills and abilities learned at or below level 70 are returned;
/// the live adapter supplies combo, buff, venom, and job-gauge state.
/// </summary>
internal readonly record struct VprState(
    bool Area,
    int Level,
    uint ComboAction,
    float HuntersInstinctRemaining,
    float SwiftscaledRemaining,
    bool HonedSteel,
    bool HonedReavers,
    bool Flankstung,
    bool Flanksbane,
    bool Hindstung,
    bool Hindsbane,
    bool Grimhunter,
    bool Grimskin,
    int DreadCombo,
    int SerpentCombo,
    bool TwinbladeReady);

internal static class VprRotation
{
    public const int MaxLevel = 70;

    // Viper (job 41), all learned at or before level 70.
    public const uint SteelFangs = 34606;
    public const uint ReavingFangs = 34607;
    public const uint HuntersSting = 34608;
    public const uint SwiftskinsSting = 34609;
    public const uint FlankstingStrike = 34610;
    public const uint FlanksbaneFang = 34611;
    public const uint HindstingStrike = 34612;
    public const uint HindsbaneFang = 34613;
    public const uint SteelMaw = 34614;
    public const uint ReavingMaw = 34615;
    public const uint HuntersBite = 34616;
    public const uint SwiftskinsBite = 34617;
    public const uint JaggedMaw = 34618;
    public const uint BloodiedMaw = 34619;
    public const uint Vicewinder = 34620;
    public const uint HuntersCoil = 34621;
    public const uint SwiftskinsCoil = 34622;
    public const uint Vicepit = 34623;
    public const uint HuntersDen = 34624;
    public const uint SwiftskinsDen = 34625;
    public const uint WrithingSnap = 34632;
    public const uint DeathRattle = 34634;
    public const uint LastLash = 34635;
    public const uint SerpentsTailPlaceholder = 35920;

    public const uint HuntersInstinctStatus = 3668;
    public const uint SwiftscaledStatus = 3669;
    public const uint HonedSteelStatus = 3672;
    public const uint HonedReaversStatus = 3772;
    public const uint FlankstungStatus = 3645;
    public const uint FlanksbaneStatus = 3646;
    public const uint HindstungStatus = 3647;
    public const uint HindsbaneStatus = 3648;
    public const uint GrimhunterStatus = 3649;
    public const uint GrimskinStatus = 3650;

    private static bool IsSingleStarter(uint action) => action is SteelFangs or ReavingFangs;
    private static bool IsSingleMiddle(uint action) => action is HuntersSting or SwiftskinsSting;
    private static bool IsAreaStarter(uint action) => action is SteelMaw or ReavingMaw;
    private static bool IsAreaMiddle(uint action) => action is HuntersBite or SwiftskinsBite;

    private static uint ChooseFreshBuff(float huntersRemaining, float swiftscaledRemaining,
        uint huntersAction, uint swiftsAction)
    {
        var huntersMissing = huntersRemaining <= 0f;
        var swiftsMissing = swiftscaledRemaining <= 0f;
        if (huntersMissing != swiftsMissing)
            return huntersMissing ? huntersAction : swiftsAction;
        return huntersRemaining <= swiftscaledRemaining ? huntersAction : swiftsAction;
    }

    private static uint SingleStarter(VprState s, int level)
    {
        if (level < 10) return SteelFangs;
        if (s.HonedReavers && !s.HonedSteel) return ReavingFangs;
        return SteelFangs;
    }

    private static uint SingleMiddle(VprState s, int level)
    {
        if (level < 20) return HuntersSting;
        // A pending venom determines which middle is needed to empower it.
        if (s.Hindstung || s.Hindsbane) return SwiftskinsSting;
        if (s.Flankstung || s.Flanksbane) return HuntersSting;
        return ChooseFreshBuff(s.HuntersInstinctRemaining, s.SwiftscaledRemaining,
            HuntersSting, SwiftskinsSting);
    }

    private static uint SingleFinisher(VprState s, uint comboAction)
    {
        if (comboAction == SwiftskinsSting)
        {
            if (s.Hindstung) return HindstingStrike;
            if (s.Hindsbane) return HindsbaneFang;
            return HindstingStrike;
        }
        if (s.Flankstung) return FlankstingStrike;
        if (s.Flanksbane) return FlanksbaneFang;
        return FlankstingStrike;
    }

    private static uint SingleDual(VprState s, int level)
    {
        if (level < 5) return SteelFangs;
        var combo = s.ComboAction;
        if (IsSingleStarter(combo)) return SingleMiddle(s, level);
        if (IsSingleMiddle(combo))
        {
            if (level < 30) return SingleStarter(s, level);
            return SingleFinisher(s, combo);
        }
        return SingleStarter(s, level);
    }

    private static uint AreaStarter(VprState s, int level)
    {
        if (level < 35) return SteelMaw;
        if (s.HonedReavers && !s.HonedSteel) return ReavingMaw;
        return SteelMaw;
    }

    private static uint AreaMiddle(VprState s, int level)
    {
        if (level < 45) return HuntersBite;
        return ChooseFreshBuff(s.HuntersInstinctRemaining, s.SwiftscaledRemaining,
            HuntersBite, SwiftskinsBite);
    }

    private static uint AreaFinisher(VprState s)
    {
        if (s.Grimhunter) return JaggedMaw;
        if (s.Grimskin) return BloodiedMaw;
        return JaggedMaw;
    }

    private static uint AreaDual(VprState s, int level)
    {
        if (level < 35) return SteelMaw;
        if (level < 40) return AreaStarter(s, level);
        var combo = s.ComboAction;
        if (IsAreaStarter(combo)) return AreaMiddle(s, level);
        if (IsAreaMiddle(combo))
        {
            if (level < 50) return AreaStarter(s, level);
            return AreaFinisher(s);
        }
        return AreaStarter(s, level);
    }

    /// <summary>Returns the next weaponskill, or zero when the level has no action.</summary>
    public static uint Weaponskill(VprState s)
    {
        var level = Math.Clamp(s.Level, 0, MaxLevel);
        if (level < 1) return 0;

        // Always finish a Twinblade chain that the player has already opened.
        if (level >= 65)
        {
            switch (s.DreadCombo)
            {
                case 1:
                    return ChooseFreshBuff(s.HuntersInstinctRemaining, s.SwiftscaledRemaining,
                        HuntersCoil, SwiftskinsCoil);
                case 2: return SwiftskinsCoil;
                case 3: return HuntersCoil;
            }
        }
        if (level >= 70)
        {
            switch (s.DreadCombo)
            {
                case 4:
                    return ChooseFreshBuff(s.HuntersInstinctRemaining, s.SwiftscaledRemaining,
                        HuntersDen, SwiftskinsDen);
                case 5: return SwiftskinsDen;
                case 6: return HuntersDen;
            }
        }

        // Do not interrupt a dual-wield starter/middle with a Twinblade.
        var dualCombo = IsSingleStarter(s.ComboAction) || IsSingleMiddle(s.ComboAction) ||
                        IsAreaStarter(s.ComboAction) || IsAreaMiddle(s.ComboAction);
        if (s.TwinbladeReady && level >= 65 && !dualCombo)
            return s.Area && level >= 70 ? Vicepit : Vicewinder;

        if (s.Area && level >= 25) return AreaDual(s, level);
        return SingleDual(s, level);
    }

    /// <summary>Serpent's Tail abilities granted by the preceding weaponskill.</summary>
    public static IEnumerable<uint> OffGlobals(VprState s)
    {
        var level = Math.Clamp(s.Level, 0, MaxLevel);
        if (level >= 55 && s.SerpentCombo == 1) yield return DeathRattle;
        if (level >= 60 && s.SerpentCombo == 2) yield return LastLash;
    }

    public static bool IsOffGlobal(uint action) => action is DeathRattle or LastLash;

    public static bool IsGcdAction(uint action) => action is
        SteelFangs or ReavingFangs or HuntersSting or SwiftskinsSting or
        FlankstingStrike or FlanksbaneFang or HindstingStrike or HindsbaneFang or
        SteelMaw or ReavingMaw or HuntersBite or SwiftskinsBite or JaggedMaw or BloodiedMaw or
        Vicewinder or HuntersCoil or SwiftskinsCoil or Vicepit or HuntersDen or SwiftskinsDen or
        WrithingSnap;

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining)
        => gcdRemaining >= 0 && (!gcdActive || gcdRemaining <= 0.05f);

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed < 0 || weavesUsed >= 2 || !IsOffGlobal(action))
            return false;
        var needed = weavesUsed == 0 ? 0.4f : 1.25f;
        return gcdRemaining >= needed;
    }
}
