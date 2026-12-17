namespace PyrosBunny.Core;

// Pure decision layer for Astrologian in the level-70 Eureka bunny FATE.
// Endwalker/Dawntrail level-70 draws only Play I deals damage: Balance from
// Astral Draw and Spear from Umbral Draw. Lord of Crowns is the damaging
// Minor Arcana; Arrow, Spire, Bole, Ewer and Lady are deliberately omitted.
internal readonly record struct AstState(
    bool Area,
    int Level,
    float DotRemaining,
    bool DpsCardDrawn,
    bool DrawReady,
    bool PlayOneReady,
    bool LordReady,
    bool DivinationReady,
    bool StarReady,
    bool StarDetonationReady);

internal static class AstRotation
{
    public const int MaxLevel = 70;
    public const float RefreshAt = 4.0f;
    public const uint CombustStatus = 838;
    public const uint CombustIIStatus = 843;
    public const uint EarthlyDominanceStatus = 1224;
    public const uint GiantDominanceStatus = 1248;

    public const uint Combust = 3599;
    public const uint CombustII = 3608;
    public const uint Malefic = 3596;
    public const uint MaleficII = 3598;
    public const uint MaleficIII = 7442;
    public const uint Gravity = 3615;
    public const uint Draw = 37017;
    public const uint PlayOne = 37019;
    public const uint MinorArcana = 37022;
    public const uint Divination = 16552;
    public const uint EarthlyStar = 7439;
    public const uint StellarDetonation = 8324;
    public const uint LordOfCrowns = 7444;
    public const uint Balance = 37023;
    public const uint Spear = 37026;

    public static uint Weaponskill(AstState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);
        // At 3+ targets Gravity outdamages a single-target DoT and is never
        // delayed for Combust. Below Gravity's unlock, maintain the DoT.
        if ((!s.Area || level < 45) && s.DotRemaining <= RefreshAt)
        {
            if (level >= 46) return CombustII;
            if (level >= 4) return Combust;
        }
        if (s.Area && level >= 45) return Gravity;
        if (level >= 64) return MaleficIII;
        if (level >= 54) return MaleficII;
        return Malefic;
    }

    // Offensive oGCDs only. Essential Dignity, Synastry, Collective
    // Unconsciousness, Aspected spells, Ascend and all utility cards are absent.
    public static IEnumerable<uint> OffGlobals(AstState s)
    {
        var level = Math.Min(s.Level, MaxLevel);
        if (level >= 50 && s.DivinationReady) yield return Divination;
        if (level >= 30 && s.PlayOneReady && s.DpsCardDrawn) yield return PlayOne;
        if (level >= 70 && s.LordReady) yield return MinorArcana;
        if (level >= 30 && s.DrawReady) yield return Draw;
        if (level >= 62 && s.StarReady) yield return EarthlyStar;
        if (level >= 62 && s.StarDetonationReady) yield return StellarDetonation;
    }

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2) return false;
        if (action is not (Draw or 37018 or PlayOne or Balance or Spear or MinorArcana or LordOfCrowns or
            Divination or EarthlyStar or StellarDetonation))
            return false;
        var needed = weavesUsed == 0 ? 0.8f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    // Lord of Crowns is an instant splash that deals full damage to its main target.
    public static bool CanUseOnSingleTarget(uint action) => action == LordOfCrowns;
}
