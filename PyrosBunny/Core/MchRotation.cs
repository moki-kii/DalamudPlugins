namespace PyrosBunny.Core;

// Pure level-70 Machinist damage policy for the southern bunny FATE.
// At level 70 the kit has two Gauss Round/Ricochet charges, one Drill charge,
// one Rook of 50-100 Battery, five Overheated stacks and Wildfire at reduced
// level-70 scaling. Dismantle, Tactician, Flamethrower and every 71+ action or
// trait upgrade are intentionally left out of this DPS rotation.
internal readonly record struct MchState(
    bool Area,
    int Level,
    uint Combo,
    int Heat,
    int Battery,
    bool Overheated,
    bool Hypercharged,
    bool DrillReady,
    bool HotShotReady,
    bool BarrelReady,
    bool HyperchargeReady,
    bool WildfireReady,
    bool RookReady,
    bool RookActive,
    bool GaussReady,
    bool RicochetReady,
    bool PreferGauss);

internal static class MchRotation
{
    public const int MaxLevel = 70;
    public const int MaxHeat = 100;
    public const int MaxBattery = 100;
    public const int RookBatteryCost = 50;
    public const int HeatBlastCost = 50;

    public const uint SplitShot = 2866;
    public const uint HeatedSplitShot = 7411;
    public const uint SlugShot = 2868;
    public const uint HeatedSlugShot = 7412;
    public const uint CleanShot = 2873;
    public const uint HeatedCleanShot = 7413;
    public const uint SpreadShot = 2870;
    public const uint HotShot = 2872;
    public const uint Drill = 16498;
    public const uint HeatBlast = 7410;
    public const uint BlazingShot = 36978;
    public const uint AutoCrossbow = 16497;

    public const uint GaussRound = 2874;
    public const uint Ricochet = 2890;
    public const uint RookAutoturret = 2864;
    public const uint Reassemble = 2876;
    public const uint Wildfire = 2878;
    public const uint BarrelStabilizer = 7414;
    public const uint Hypercharge = 17209;

    public const uint ReassembledStatus = 851;
    public const uint HyperchargedStatus = 3864;

    private static bool IsSplit(uint action) => action is SplitShot or HeatedSplitShot;
    private static bool IsSlug(uint action) => action is SlugShot or HeatedSlugShot;

    public static bool IsGcdAction(uint action) => action is
        SplitShot or HeatedSplitShot or SlugShot or HeatedSlugShot or
        CleanShot or HeatedCleanShot or SpreadShot or HotShot or Drill or
        HeatBlast or BlazingShot or AutoCrossbow;

    private static uint SingleTarget(MchState s, int level)
    {
        // Reassemble is intentionally not emitted here. The live adapter uses
        // it immediately before a ready Drill, so it cannot be spent on filler
        // or clipped by a different weaponskill.
        if (level >= 58 && s.DrillReady) return Drill;
        if (level >= 4 && s.HotShotReady) return HotShot;

        if (level >= 26)
        {
            if (IsSplit(s.Combo)) return level >= 60 ? HeatedSlugShot : SlugShot;
            if (IsSlug(s.Combo)) return level >= 64 ? HeatedCleanShot : CleanShot;
            return level >= 54 ? HeatedSplitShot : SplitShot;
        }
        if (level >= 2)
        {
            if (IsSplit(s.Combo)) return SlugShot;
            return SplitShot;
        }
        return SplitShot;
    }

    public static uint Weaponskill(MchState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // The Overheated window is reserved for its five fast weaponskills.
        // Heat Blast unlocks at 35 and Auto Crossbow at 52; below those gates
        // the ordinary rotation is better than requesting an unknown action.
        if (s.Overheated && level >= 35)
        {
            if (s.Area && level >= 52) return AutoCrossbow;
            if (!s.Area) return level >= 68 ? BlazingShot : HeatBlast;
        }

        if (s.Area && level >= 18)
        {
            // At level 70 Drill and Hot Shot remain worth their GCD on three
            // targets; Spread Shot replaces only the basic combo afterwards.
            if (level >= 58 && s.DrillReady) return Drill;
            if (level >= 4 && s.HotShotReady) return HotShot;
            return SpreadShot;
        }
        return SingleTarget(s, level);
    }

    // One fresh-state offensive oGCD at a time. The live adapter applies the
    // weave budget and re-reads gauges after every successful action.
    public static IEnumerable<uint> OffGlobals(MchState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);
        var heat = Math.Clamp(s.Heat, 0, MaxHeat);
        var battery = Math.Clamp(s.Battery, 0, MaxBattery);

        // Wildfire is placed before the burst so its ten-second window counts
        // the five fast shots. ActionReady is false while Detonator is active.
        if (level >= 45 && s.WildfireReady) yield return Wildfire;

        // In 7.x Barrel Stabilizer grants one heat-free Hypercharge instead of
        // adding 50 Heat. Never overwrite an unused Hypercharged grant.
        if (level >= 66 && s.BarrelReady && !s.Hypercharged) yield return BarrelStabilizer;

        if (level >= 30 && !s.Overheated && s.HyperchargeReady &&
            (heat >= HeatBlastCost || s.Hypercharged)) yield return Hypercharge;

        // Rook locks its 50-100 Battery cost in on execution and runs for nine
        // seconds. Rook Overdrive is automatic, so no extra ability is needed.
        if (level >= 40 && s.RookReady && !s.RookActive && battery >= RookBatteryCost)
            yield return RookAutoturret;

        var gauss = level >= 15 && s.GaussReady;
        var ricochet = level >= 50 && s.RicochetReady;
        if (s.PreferGauss)
        {
            if (gauss) yield return GaussRound;
            if (ricochet) yield return Ricochet;
        }
        else
        {
            if (ricochet) yield return Ricochet;
            if (gauss) yield return GaussRound;
        }
    }

    public static bool IsOffGlobal(uint action) => action is
        Wildfire or BarrelStabilizer or Hypercharge or RookAutoturret or
        GaussRound or Ricochet;

    // MCH uses one weave between 1.5-second Overheated weaponskills, and up to
    // two between ordinary 2.5-second weaponskills. Never double weave while
    // a fast recast is still winding down after the last Overheated shot.
    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed, bool fastGcd)
    {
        if (gcdRemaining <= 0f || weavesUsed < 0 || !IsOffGlobal(action)) return false;
        if (weavesUsed >= (fastGcd ? 1 : 2)) return false;
        if (weavesUsed >= 1 && gcdRemaining <= 1.55f) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
