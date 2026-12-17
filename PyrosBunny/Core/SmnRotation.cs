namespace PyrosBunny.Core;

/// <summary>
/// Level-70 Summoner decisions for the built-in bunny-FATE mode.  All actions
/// are concrete, level-capped rows: base Gemshine/Precious Brilliance would
/// auto-upgrade to Ruby Rite / Ruby Catastrophe on a native level-72+ job.
/// </summary>
internal readonly record struct SmnState(
    bool Area,
    int Level,
    bool InBahamut,
    int Attunement,
    bool IfritAttuned,
    bool TitanAttuned,
    bool GarudaAttuned,
    bool IfritReady,
    bool TitanReady,
    bool GarudaReady,
    int Aetherflow,
    bool FurtherRuin,
    bool BahamutReady,
    bool EnkindleReady,
    bool SearingLightReady,
    bool EnergyDrainReady,
    bool FesterReady,
    bool PainflareReady);

internal static class SmnRotation
{
    public const int MaxLevel = 70;

    // Summoner (job 27), all learned at or before level 70.
    public const uint Ruin = 17869;
    public const uint RuinII = 17870;
    public const uint Fester = 181;
    public const uint EnergyDrain = 16508;
    public const uint EnergySiphon = 16510;
    public const uint Painflare = 3578;
    public const uint RuinIII = 3579;
    public const uint Outburst = 16511;
    public const uint RuinIV = 7426;
    public const uint SummonIfrit = 25805;
    public const uint SummonTitan = 25806;
    public const uint SummonGaruda = 25807;
    public const uint SummonBahamut = 7427;
    public const uint EnkindleBahamut = 7429;
    public const uint SearingLight = 25801;
    public const uint Deathflare = 3582;

    // Concrete adjusted Gemshine / Precious Brilliance actions.  Using the
    // base actions (25883 / 25884) would be upgraded above level 70 by the
    // game's action adjustment on a natively higher-level character.
    public const uint RubyRuin = 25808;
    public const uint TopazRuin = 25809;
    public const uint EmeraldRuin = 25810;
    public const uint RubyRuinII = 25811;
    public const uint TopazRuinII = 25812;
    public const uint EmeraldRuinII = 25813;
    public const uint RubyOutburst = 25814;
    public const uint TopazOutburst = 25815;
    public const uint EmeraldOutburst = 25816;
    public const uint RubyRuinIII = 25817;
    public const uint TopazRuinIII = 25818;
    public const uint EmeraldRuinIII = 25819;
    public const uint AstralImpulse = 25820;
    public const uint AstralFlare = 25821;

    private static uint Gemshine(bool area, int level, bool ifrit, bool titan, bool garuda)
    {
        var splash = area && level >= 26;
        if (ifrit)
        {
            if (splash) return RubyOutburst;
            return level >= 54 ? RubyRuinIII : level >= 30 ? RubyRuinII : RubyRuin;
        }
        if (titan)
        {
            if (splash) return TopazOutburst;
            return level >= 54 ? TopazRuinIII : level >= 30 ? TopazRuinII : TopazRuin;
        }
        if (garuda)
        {
            if (splash) return EmeraldOutburst;
            return level >= 54 ? EmeraldRuinIII : level >= 30 ? EmeraldRuinII : EmeraldRuin;
        }
        return 0;
    }

    private static uint Filler(bool area, int level)
    {
        if (level >= 54) return area ? Outburst : RuinIII;
        if (area && level >= 26) return Outburst;
        if (level >= 38) return RuinII;
        return Ruin;
    }

    /// <summary>Next weaponskill/GCD, without falling through to base form actions.</summary>
    public static uint Weaponskill(SmnState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // Spend the current primal attunement before anything else.
        if (s.Attunement > 0)
        {
            if (level < 6) return 0;
            return Gemshine(s.Area, level, s.IfritAttuned, s.TitanAttuned, s.GarudaAttuned);
        }

        if (level >= MaxLevel && s.InBahamut)
            return s.Area ? AstralFlare : AstralImpulse;

        // After Dreadwyrm Trance, spend every remaining Arcanum.  Titan first
        // gives four instant GCDs under the tail of Searing Light, then Ifrit's
        // two hardcasts, then Garuda's fast stacks.  This order also avoids
        // leaving an Arcanum unspent when the next Bahamut comes off cooldown.
        if (level >= 35 && s.TitanReady) return SummonTitan;
        if (level >= 30 && s.IfritReady) return SummonIfrit;
        if (level >= 45 && s.GarudaReady) return SummonGaruda;

        // Further Ruin should not displace Bahamut's Astral Impulse/Flare.
        if (s.FurtherRuin && level >= 62) return RuinIV;
        return Filler(s.Area, level);
    }

    /// <summary>oGCD actions in weave priority order; never includes an unready resource spend.</summary>
    public static IEnumerable<uint> OffGlobals(SmnState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        // Begin the minute loop only when no Arcanum or attunement is waiting.
        if (level >= MaxLevel && s.BahamutReady && !s.InBahamut && s.Attunement == 0 &&
            !s.IfritReady && !s.TitanReady && !s.GarudaReady)
            yield return SummonBahamut;

        if (s.InBahamut)
        {
            if (level >= 66 && s.SearingLightReady) yield return SearingLight;
            if (s.EnkindleReady) yield return EnkindleBahamut;
            yield return Deathflare;
        }

        if (level >= 10)
        {
            // Do not overwrite a full Aetherflow gauge: spend with Fester /
            // Painflare first, then refill with Energy Drain / Energy Siphon.
            if (s.EnergyDrainReady && s.Aetherflow < 2)
                yield return s.Area && level >= 52 ? EnergySiphon : EnergyDrain;

            if (s.Aetherflow > 0)
            {
                if (s.Area && level >= 40)
                {
                    if (s.PainflareReady) yield return Painflare;
                }
                else if (s.FesterReady) yield return Fester;
            }
        }
    }

    public static bool IsOffGlobal(uint action) =>
        action is SummonBahamut or EnkindleBahamut or SearingLight or Deathflare
            or EnergyDrain or EnergySiphon or Fester or Painflare;

    public static bool IsSummonAction(uint action) =>
        action is SummonIfrit or SummonTitan or SummonGaruda;

    public static bool IsGcdAction(uint action) =>
        action is Ruin or RuinII or RuinIII or Outburst or RuinIV or SummonIfrit or SummonTitan or SummonGaruda
            or RubyRuin or TopazRuin or EmeraldRuin
            or RubyRuinII or TopazRuinII or EmeraldRuinII
            or RubyOutburst or TopazOutburst or EmeraldOutburst
            or RubyRuinIII or TopazRuinIII or EmeraldRuinIII
            or AstralImpulse or AstralFlare;

    /// <summary>Full-primary splash spells that are worthwhile against one bunny.</summary>
    public static bool CanUseOnSingleTarget(uint action) => action is Deathflare or RuinIV;

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (!IsOffGlobal(action) || gcdRemaining <= 0 || weavesUsed < 0 || weavesUsed >= 2) return false;
        var needed = weavesUsed == 0 ? 0.4f : 1.25f;
        return gcdRemaining >= needed;
    }
}
