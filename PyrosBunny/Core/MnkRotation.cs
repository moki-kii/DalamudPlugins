namespace PyrosBunny.Core;

internal enum MnkForm
{
    None,
    OpoOpo,
    Raptor,
    Coeurl
}

// Level-70 Monk decision layer for the Eureka bunny FATE. The live client
// may report a higher native level, so every branch clamps to 70 and only
// emits actions learned by level 70. Dawntrail's level-92 upgraded weaponskills
// (Leaping Opo, Rising Raptor, Pouncing Coeurl, Elixir Burst) are never used.
internal readonly record struct MnkState(
    bool Area,
    int Level,
    MnkForm Form,
    int Chakra,
    int BeastOpo,
    int BeastRaptor,
    int BeastCoeurl,
    bool PerfectBalanceActive,
    bool FormlessFistActive,
    bool RiddleOfFireActive,
    bool BrotherhoodActive,
    bool PerfectBalanceReady,
    bool RiddleOfFireReady,
    bool BrotherhoodReady);

internal static class MnkRotation
{
    public const int MaxLevel = 70;

    public const uint Bootshine = 53;
    public const uint TrueStrike = 54;
    public const uint SnapPunch = 56;
    public const uint TwinSnakes = 61;
    public const uint Demolish = 66;
    public const uint Rockbreaker = 70;
    public const uint DragonKick = 74;
    public const uint ArmOfTheDestroyer = 62;
    public const uint FourPointFury = 16473;

    public const uint PerfectBalance = 69;
    public const uint RiddleOfFire = 7395;
    public const uint Brotherhood = 7396;
    public const uint SteelPeak = 25761;
    public const uint HowlingFist = 25763;
    public const uint ForbiddenChakra = 3547;

    public const uint ElixirField = 3545;
    public const uint CelestialRevolution = 25765;
    public const uint FlintStrike = 25882;

    public static int CountBeasts(int kind,int first,int second,int third) =>
        (first==kind ? 1 : 0)+(second==kind ? 1 : 0)+(third==kind ? 1 : 0);

    public static uint Weaponskill(MnkState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);
        var beast = BeastCount(s);

        // Masterful Blitz resolves to the level-60 technique selected by the
        // actual chakra pattern. Request the base-form action ID rather than a
        // level-90/92 upgrade so the module remains strictly level-70.
        if (level >= 60 && beast >= 3)
        {
            if (ThreeSame(s)) return ElixirField;
            if (ThreeDistinct(s)) return FlintStrike;
            return CelestialRevolution;
        }

        // Perfect Balance lets any form weaponskill be used. Three Dragon Kicks
        // produce three Opo-opo chakra, guaranteeing the 800-potency Elixir
        // Field for both single-target and area pulls.
        if (level >= 50 && s.PerfectBalanceActive) return DragonKick;

        if (s.Area)
        {
            if (level < 26) return 0;
            if (s.FormlessFistActive) return level >= 30 ? Rockbreaker : ArmOfTheDestroyer;
            return s.Form switch
            {
                MnkForm.Raptor => level >= 45 ? FourPointFury : ArmOfTheDestroyer,
                MnkForm.Coeurl => level >= 30 ? Rockbreaker : ArmOfTheDestroyer,
                _ => ArmOfTheDestroyer
            };
        }

        // Formless Fist follows every Blitz. Twin Snakes is the strongest
        // unrestricted form weapon and leads directly into Demolish.
        if (s.FormlessFistActive)
            return level >= 18 ? TwinSnakes : level >= 4 ? TrueStrike : Bootshine;

        // At level 70 the Fury consumers are not learned yet. Therefore using
        // a generator because a Fury counter is non-zero would strand that
        // counter forever. Pick by current form and native potency instead.
        return s.Form switch
        {
            MnkForm.Raptor => level >= 18 ? TwinSnakes : level >= 4 ? TrueStrike : Bootshine,
            MnkForm.Coeurl => level >= 30 ? Demolish : level >= 6 ? SnapPunch : Bootshine,
            _ => Bootshine
        };
    }

    // Ordered single-weave candidates for the timed live adapter. Buffs come
    // first, then stored Perfect Balance charges, then the chakra spender.
    public static IEnumerable<uint> OffGlobals(MnkState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        if (level >= 68 && s.RiddleOfFireReady && !s.RiddleOfFireActive)
            yield return RiddleOfFire;
        if (level >= 70 && s.BrotherhoodReady && !s.BrotherhoodActive)
            yield return Brotherhood;
        if (level >= 50 && s.PerfectBalanceReady && !s.PerfectBalanceActive && BeastCount(s) == 0)
            yield return PerfectBalance;

        if (s.Chakra < 5) yield break;
        if (s.Area && level >= 40) yield return HowlingFist;
        else if (level >= 54) yield return ForbiddenChakra;
        else if (level >= 15) yield return SteelPeak;
    }

    public static bool IsOffGlobal(uint action) =>
        action is RiddleOfFire or Brotherhood or PerfectBalance or SteelPeak or HowlingFist or ForbiddenChakra;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    private static int BeastCount(MnkState s) =>
        Math.Max(0, s.BeastOpo) + Math.Max(0, s.BeastRaptor) + Math.Max(0, s.BeastCoeurl);

    private static bool ThreeSame(MnkState s) =>
        s.BeastOpo == 3 && s.BeastRaptor == 0 && s.BeastCoeurl == 0 ||
        s.BeastRaptor == 3 && s.BeastOpo == 0 && s.BeastCoeurl == 0 ||
        s.BeastCoeurl == 3 && s.BeastOpo == 0 && s.BeastRaptor == 0;

    private static bool ThreeDistinct(MnkState s) =>
        s.BeastOpo > 0 && s.BeastRaptor > 0 && s.BeastCoeurl > 0;
}
