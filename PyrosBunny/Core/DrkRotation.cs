namespace PyrosBunny.Core;

// Pure level-70 Dark Knight decision layer for the southern bunny FATE.
// Native levels above 70 are capped to the level-70 kit. In particular,
// The Blackest Night is deliberately not requested (it is a defensive cooldown),
// and Shadowbringer / Oblation / Salt and Darkness / Shadowed Vigil (71+),
// as well as level-78+ Scarlet Delirium / Impalement, are excluded.
internal readonly record struct DrkState(
    bool Area,
    int Level,
    uint Combo,
    int Blood,
    int Mp,
    float DarksideRemaining,
    bool HasDarkArts,
    int DeliriumStacks,
    bool BloodWeaponActive,
    bool BuffReady,
    bool SaltedEarthReady,
    bool SharedAbilityReady);

internal static class DrkRotation
{
    public const int MaxLevel = 70;
    public const int ManaCost = 3000;
    public const int ManaDumpThreshold = 8000;
    public const float DarksideRefresh = 30f;
    public const float Gcd = 2.5f;

    public const uint HardSlash = 3617;
    public const uint SyphonStrike = 3623;
    public const uint Souleater = 3632;
    public const uint Unleash = 3621;
    public const uint StalwartSoul = 16468;
    public const uint Bloodspiller = 7392;
    public const uint Quietus = 7391;

    public const uint BloodWeapon = 3625;
    public const uint Delirium = 7390;
    public const uint SaltedEarth = 3639;
    public const uint AbyssalDrain = 3641;
    public const uint CarveAndSpit = 3643;
    public const uint FloodOfDarkness = 16466;
    public const uint EdgeOfDarkness = 16467;

    public const uint DarksideStatus = 751;
    public const uint BloodWeaponStatus = 742;
    public const uint DarkArtsStatus = 752;
    public const uint DeliriumStatus = 1972;
    public const uint HighDeliriumStatus = 3836;

    private static int ClampLevel(int level) => Math.Min(level, MaxLevel);

    public static uint Weaponskill(DrkState s)
    {
        if (s.Level < 1) return 0;
        var level = ClampLevel(s.Level);
        var area = s.Area && level >= 6;

        if (area)
        {
            // Delirium turns the blood spender into a free weaponskill. At 70
            // it is still Quietus (240 per target), not the level-78+ successor.
            if (level >= 64 && (s.DeliriumStacks > 0 || s.Blood >= 50)) return Quietus;
            return level >= 40 && s.Combo == Unleash ? StalwartSoul : Unleash;
        }

        // At 62-70 Bloodspiller (600) beats every normal combo step. Under
        // Delirium its blood cost is nullified, so low Blood does not block it.
        if (level >= 62 && (s.DeliriumStacks > 0 || s.Blood >= 50)) return Bloodspiller;
        if (level >= 26 && s.Combo == SyphonStrike) return Souleater;
        if (level >= 2 && s.Combo == HardSlash) return SyphonStrike;
        return HardSlash;
    }

    // Ordered offensive oGCD candidates. BuffReady is the live action-manager
    // readiness of Delirium at 68+ or Blood Weapon below 68; SharedAbilityReady
    // is the readiness of whichever Carve and Spit / Abyssal Drain button the
    // current mode uses. Edge/Flood stay passive MP/Blood checks because they
    // share a one-second recast and the action layer validates each use.
    public static IEnumerable<uint> OffGlobals(DrkState s)
    {
        if (s.Level < 1) yield break;
        var level = ClampLevel(s.Level);
        var area = s.Area && level >= 6;

        if (level >= 68)
        {
            if (s.BuffReady && s.DeliriumStacks == 0 && !s.BloodWeaponActive)
                yield return Delirium;
        }
        else if (level >= 35)
        {
            if (s.BuffReady && !s.BloodWeaponActive) yield return BloodWeapon;
        }

        if (level >= 52 && s.SaltedEarthReady) yield return SaltedEarth;

        if (level >= 30)
        {
            var hasMana = s.HasDarkArts || s.Mp >= ManaCost;
            // Refreshing Darkside early clips the 60-second cap. Hold mana while
            // the buff is healthy, unless the mana bar itself risks overflowing.
            var worthCasting = s.HasDarkArts || s.Mp >= ManaDumpThreshold ||
                s.DarksideRemaining <= DarksideRefresh;
            if (hasMana && worthCasting)
                yield return area || level < 40 ? FloodOfDarkness : EdgeOfDarkness;
        }

        if (level >= 56 && s.SharedAbilityReady)
        {
            if (area || level < 60) yield return AbyssalDrain;
            else yield return CarveAndSpit;
        }
    }

    public static bool IsOffGlobal(uint action) => action is
        BloodWeapon or Delirium or SaltedEarth or AbyssalDrain or CarveAndSpit or
        FloodOfDarkness or EdgeOfDarkness;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
