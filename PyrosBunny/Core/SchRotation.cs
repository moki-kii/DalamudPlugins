namespace PyrosBunny.Core;

// Pure decision layer for Scholar in the southern bunny FATE.  The FATE is
// level-synced to 70, so the highest damaging kit is Bio II, Broil II, Art of
// War, Aetherflow, Energy Drain and Chain Stratagem.  Biolysis, Broil III/IV,
// Ruin IV and the healing/party-mitigation actions are deliberately excluded.
internal readonly record struct SchState(
    bool Area,
    int Level,
    float DotRemaining,
    int Aetherflow,
    bool AetherflowReady,
    bool EnergyDrainReady,
    bool ChainStratagemReady);

internal static class SchRotation
{
    public const int MaxLevel = 70;
    public const float RefreshAt = 4.0f;
    public const uint BioIIStatus = 189;

    public const uint Bio = 17864;
    public const uint BioII = 17865;
    public const uint Ruin = 17869;
    public const uint RuinII = 17870;
    public const uint Aetherflow = 166;
    public const uint EnergyDrain = 167;
    public const uint ArtOfWar = 16539;
    public const uint Broil = 3584;
    public const uint BroilII = 7435;
    public const uint ChainStratagem = 7436;

    // Bio II is not worth clipping at level 70; refresh only as the last tick is
    // about to expire.  A single target always opens with the DoT.
    public static uint Weaponskill(SchState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // At 61-70 the guide's breakpoint is three targets: on one or two
        // targets maintain Bio II first, then fill; at 3+ use Art of War only.
        // The battle geometry exposes area as the 3+ pack decision.
        if (!s.Area || level < 46)
        {
            if (level >= 26 && s.DotRemaining <= RefreshAt) return BioII;
            if (level is >= 2 and < 26 && s.DotRemaining <= RefreshAt) return Bio;
        }

        if (s.Area && level >= 46) return ArtOfWar;
        if (level >= 64) return BroilII;
        if (level >= 54) return Broil;
        if (level >= 38) return RuinII;
        return Ruin;
    }

    // Offensive oGCDs only.  Aetherflow is never refreshed with stacks left.
    // Spend spare stacks on Energy Drain (also in packs: its primary hit is
    // useful and it is the only level-70 offensive Aetherflow spender).
    public static IEnumerable<uint> OffGlobals(SchState s)
    {
        var level = Math.Min(s.Level, MaxLevel);
        if (level < 45) yield break;
        if (level >= 66 && s.ChainStratagemReady) yield return ChainStratagem;
        if (s.Aetherflow <= 0)
        {
            if (s.AetherflowReady) yield return Aetherflow;
        }
        else if (s.EnergyDrainReady)
        {
            yield return EnergyDrain;
        }
    }

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2) return false;
        if (action is not (Aetherflow or EnergyDrain or ChainStratagem)) return false;
        var needed = weavesUsed == 0 ? 0.8f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
