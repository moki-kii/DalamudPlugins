namespace PyrosBunny.Core;

// Level-70 Paladin decision layer for the bunny FATE.
// It uses only actions available at level 70. In particular, Atonement (76),
// Confiteor (80), the Confiteor combo, Blade of Honor/Valor, Expiacion and the
// 80+ defensive upgrades are never emitted.
internal readonly record struct PldState(
    bool Area,
    int Level,
    uint Combo,
    int Mana,
    int RequiescatStacks,
    bool DivineMight,
    bool GoringReady,
    bool FightOrFlightReady,
    bool RequiescatReady,
    bool CircleOfScornReady,
    bool SpiritsWithinReady);

internal static class PldRotation
{
    public const int MaxLevel = 70;
    public const int HolySpiritCost = 2000;

    public const uint FastBlade = 9;
    public const uint RiotBlade = 15;
    public const uint RageOfHalone = 21;
    public const uint GoringBlade = 3538;
    public const uint RoyalAuthority = 3539;
    public const uint HolySpirit = 7384;
    public const uint FightOrFlight = 20;
    public const uint CircleOfScorn = 23;
    public const uint SpiritsWithin = 29;
    public const uint Requiescat = 7383;

    private static int ClampLevel(int level) => Math.Min(level, MaxLevel);

    // Goring Blade is a 700-potency follow-up granted by Fight or Flight.
    // Royal Authority's Divine Might and Requiescat's four stacks both make
    // Holy Spirit instant; never hard-cast it while moving in the FATE.
    public static uint Weaponskill(PldState s)
    {
        if (s.Level < 1) return 0;
        var level = ClampLevel(s.Level);
        if (s.Area && level >= 6) return level >= 40 && s.Combo == 7381 ? 16457u : 7381u;
        if (level >= 54 && s.GoringReady) return GoringBlade;
        if (level >= 64 && s.Mana >= HolySpiritCost)
        {
            if (s.RequiescatStacks > 0) return HolySpirit;
            if (s.DivineMight) return HolySpirit;
        }
        if (s.Combo == FastBlade && level >= 4) return RiotBlade;
        if (s.Combo == RiotBlade && level >= 26)
            return level >= 60 ? RoyalAuthority : RageOfHalone;
        return FastBlade;
    }

    // Offensive oGCDs. Req is held while Divine Might/Requiescat stacks are
    // active so the two instant-Holy-Spirit sources do not overwrite each other.
    public static IEnumerable<uint> OffGlobals(PldState s)
    {
        if (s.Level < 1) yield break;
        var level = ClampLevel(s.Level);
        if (level >= 2 && s.FightOrFlightReady) yield return FightOrFlight;
        if (level >= 68 && s.RequiescatReady && s.RequiescatStacks == 0 && !s.DivineMight)
            yield return Requiescat;
        if (level >= 50 && s.CircleOfScornReady) yield return CircleOfScorn;
        if (level >= 60 && s.SpiritsWithinReady) yield return SpiritsWithin;
    }

    public static bool IsOffGlobal(uint action) =>
        action is FightOrFlight or Requiescat or CircleOfScorn or SpiritsWithin;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
