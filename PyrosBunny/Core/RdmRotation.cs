namespace PyrosBunny.Core;

/// <summary>
/// Level-70 Red Mage damage decisions for the built-in bunny-FATE mode.
/// The game's adjusted actions (for example base Riposte becoming Enchanted
/// Riposte) are resolved by the live adapter; this class only returns
/// concrete actions learned at or below level 70.
/// </summary>
internal readonly record struct RdmState(
    bool Area,
    int Level,
    uint ComboAction,
    int BlackMana,
    int WhiteMana,
    int ManaStacks,
    bool Dualcast,
    bool AccelerationActive,
    bool AccelerationReady,
    bool VerfireReady,
    bool VerstoneReady,
    bool Swordplay,
    bool InMeleeRange,
    bool EmboldenReady,
    bool ManaficationReady,
    bool FlecheReady,
    bool ContreSixteReady,
    bool EngagementReady,
    bool CorpsACorpsReady,
    bool InMoulinetRange=false)
{
    public bool InMeleeCombo => ComboAction is RdmRotation.EnchantedRiposte or RdmRotation.BaseRiposte
        or RdmRotation.EnchantedZwerchhau or RdmRotation.BaseZwerchhau
        or RdmRotation.EnchantedMoulinet or RdmRotation.BaseMoulinet
        or RdmRotation.EnchantedMoulinetDeux;
}

internal static class RdmRotation
{
    public const int MaxLevel = 70;

    // Red Mage (job 35), all learned at or before level 70.
    public const uint Jolt = 7503;
    public const uint JoltII = 7524;
    public const uint Verthunder = 7505;
    public const uint Veraero = 7507;
    public const uint Verfire = 7510;
    public const uint Verstone = 7511;
    public const uint VerthunderII = 16524;
    public const uint VeraeroII = 16525;
    public const uint Scatter = 7509;
    public const uint Impact = 16526;

    public const uint BaseRiposte = 7504;
    public const uint BaseZwerchhau = 7512;
    public const uint BaseMoulinet = 7513;
    public const uint EnchantedRiposte = 7527;
    public const uint EnchantedZwerchhau = 7528;
    public const uint EnchantedRedoublement = 7529;
    public const uint EnchantedMoulinet = 7530;
    public const uint EnchantedMoulinetDeux = 37002;
    public const uint EnchantedMoulinetTrois = 37003;
    public const uint Verflare = 7525;
    public const uint Verholy = 7526;

    public const uint CorpsACorps = 7506;
    public const uint Fleche = 7517;
    public const uint Acceleration = 7518;
    public const uint ContreSixte = 7519;
    public const uint Embolden = 7520;
    public const uint Manafication = 7521;
    public const uint Engagement = 16527;

    public const uint VerfireReadyStatus = 1234;
    public const uint VerstoneReadyStatus = 1235;
    public const uint AccelerationStatus = 1238;
    public const uint EmboldenStatus = 1239;
    public const uint DualcastStatus = 1249;
    public const uint MagickedSwordplayStatus = 3875;

    // Kept here so lower-level safeguards and tests can reason about the
    // part of the kit the damage rotation deliberately does not press.
    public const uint Vercure = 7514;
    public const uint Verraise = 7523;
    public const uint Displacement = 7515;
    public const uint Swiftcast = 7561;

    private static uint LongSpell(int level, int black, int white)
    {
        if (level < 4) return 0;
        if (level < 10) return Verthunder;
        return black <= white ? Verthunder : Veraero;
    }

    private static uint AreaManaSpell(int level, int black, int white)
    {
        if (level < 18) return 0;
        if (level < 22) return VerthunderII;
        return black <= white ? VerthunderII : VeraeroII;
    }

    private static bool CanSpend(int black, int white, int amount)
        => black >= amount && white >= amount;

    private static uint SingleShort(RdmState s, int level)
    {
        if (level < 2) return 0;

        // Procs share Jolt II's short cast and do not need Dualcast. Prefer
        // the lower mana element and do not widen an already large imbalance
        // just to spend a proc.
        if (s.BlackMana <= s.WhiteMana)
        {
            if (level >= 26 && s.VerfireReady) return Verfire;
            if (level >= 30 && s.VerstoneReady && s.WhiteMana <= s.BlackMana + 9) return Verstone;
        }
        else
        {
            if (level >= 30 && s.VerstoneReady) return Verstone;
            if (level >= 26 && s.VerfireReady && s.BlackMana <= s.WhiteMana + 9) return Verfire;
        }
        return level >= 62 ? JoltII : Jolt;
    }

    private static uint SingleSpell(RdmState s, int level)
    {
        if (level < 2) return 0;
        var longSpell = LongSpell(level, s.BlackMana, s.WhiteMana);

        // If both Acceleration and Dualcast are up, spend Dualcast on the
        // short spell so Acceleration is not wasted on the same cast.
        if (s.AccelerationActive)
            return s.Dualcast ? SingleShort(s, level)
                : longSpell != 0 ? longSpell : SingleShort(s, level);
        if (s.Dualcast)
            return longSpell != 0 ? longSpell : SingleShort(s, level);
        return SingleShort(s, level);
    }

    private static uint AreaSpell(RdmState s, int level)
    {
        if (level < 15) return SingleSpell(s, level);
        var boostedArea = level >= 66 ? Impact : Scatter;
        var manaSpell = AreaManaSpell(level, s.BlackMana, s.WhiteMana);

        // Acceleration is reserved for Impact at 66+, and for the available
        // AoE spender at lower levels. Dualcast spends on that same spender.
        if (s.AccelerationActive || s.Dualcast) return boostedArea;
        if (manaSpell != 0) return manaSpell;
        // Level 15-17 only has Scatter as an area spell.
        return boostedArea;
    }

    private static bool CanStartMelee(RdmState s, int level, bool area, out uint starter)
    {
        starter = 0;
        var hasSwordplay = s.Swordplay;
        var canReach = s.InMeleeRange || area && level>=52 && s.InMoulinetRange;
        if (!canReach) return false;

        if (area && level >= 52)
        {
            if (hasSwordplay || CanSpend(s.BlackMana, s.WhiteMana, 50))
            {
                starter = EnchantedMoulinet;
                return true;
            }
            return false;
        }

        if (level >= 50)
        {
            if (hasSwordplay || CanSpend(s.BlackMana, s.WhiteMana, 50))
            {
                starter = EnchantedRiposte;
                return true;
            }
            return false;
        }
        if (level >= 35)
        {
            if (hasSwordplay || CanSpend(s.BlackMana, s.WhiteMana, 35))
            {
                starter = EnchantedRiposte;
                return true;
            }
            return false;
        }
        if (level >= 1 && (hasSwordplay || CanSpend(s.BlackMana, s.WhiteMana, 20)))
        {
            starter = EnchantedRiposte;
            return true;
        }
        return false;
    }

    private static uint MeleeWeaponskill(RdmState s, int level, bool area)
    {
        var continuingArea = s.ComboAction is EnchantedMoulinet or BaseMoulinet or EnchantedMoulinetDeux;
        if (s.InMeleeCombo && !s.InMeleeRange && !(continuingArea && s.InMoulinetRange))
            return area ? AreaSpell(s, level) : SingleSpell(s, level);
        var canPayNext = s.Swordplay || CanSpend(s.BlackMana, s.WhiteMana, 15);
        switch (s.ComboAction)
        {
            case EnchantedRiposte:
            case BaseRiposte:
                if (level >= 35 && canPayNext) return EnchantedZwerchhau;
                break;
            case EnchantedZwerchhau:
            case BaseZwerchhau:
                if (level >= 50 && canPayNext) return EnchantedRedoublement;
                break;
            case EnchantedMoulinet:
            case BaseMoulinet:
                if (level >= 52 && canPayNext) return EnchantedMoulinetDeux;
                break;
            case EnchantedMoulinetDeux:
                if (level >= 52 && canPayNext) return EnchantedMoulinetTrois;
                break;
        }

        if (CanStartMelee(s, level, area, out var starter)) return starter;
        return area ? AreaSpell(s, level) : SingleSpell(s, level);
    }

    /// <summary>Next GCD action, or zero when no useful action is safe.</summary>
    public static uint Weaponskill(RdmState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // Finishers are the level-68/70 payoff and must spend all three
        // stacks before another enchanted combo can begin.
        if (s.ManaStacks >= 3 && level >= 68)
            return level >= 70 && s.WhiteMana < s.BlackMana ? Verholy : Verflare;

        return MeleeWeaponskill(s, level, s.Area);
    }

    public static IEnumerable<uint> OffGlobals(RdmState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        // Party damage first so the free and paid melee combos fall inside it.
        if (level >= 58 && s.EmboldenReady) yield return Embolden;

        // Manafication cancels an active combo, so never clip a combo with it.
        if (level >= 60 && s.ManaficationReady && !s.Swordplay &&
            !s.InMeleeCombo && s.ManaStacks < 3)
            yield return Manafication;

        // One charge at level 70. Do not overwrite Dualcast or an existing
        // Acceleration charge; the next instant long spell will consume it.
        if (level >= 50 && s.AccelerationReady && !s.AccelerationActive && !s.Dualcast)
            yield return Acceleration;

        if (level >= 45 && s.FlecheReady) yield return Fleche;
        if (level >= 56 && s.ContreSixteReady) yield return ContreSixte;
        if (level >= 40 && s.EngagementReady) yield return Engagement;
        if (level >= 6 && s.CorpsACorpsReady) yield return CorpsACorps;
    }

    public static bool IsOffGlobal(uint action) => action is Embolden or Manafication or Acceleration
        or Fleche or ContreSixte or Engagement or CorpsACorps;

    public static bool IsGcdAction(uint action) => action is Jolt or JoltII or Verthunder or Veraero
        or Verfire or Verstone or VerthunderII or VeraeroII or Scatter or Impact
        or EnchantedRiposte or EnchantedZwerchhau or EnchantedRedoublement
        or EnchantedMoulinet or EnchantedMoulinetDeux or EnchantedMoulinetTrois
        or Verflare or Verholy;

    public static bool CanUseOnSingleTarget(uint action) => action is Verflare or Verholy or ContreSixte
        or EnchantedMoulinet or EnchantedMoulinetDeux or EnchantedMoulinetTrois;

    /// <summary>
    /// Fast enchanted weaponskills only expose one comfortable weave; normal
    /// spells and the finisher expose two. A modest clip after a short cast
    /// lets Embolden/Manafication land instead of drifting forever.
    /// </summary>
    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed < 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.4f : 1.25f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining)
        => gcdRemaining >= 0 && (!gcdActive || gcdRemaining <= 0.05f);
}
