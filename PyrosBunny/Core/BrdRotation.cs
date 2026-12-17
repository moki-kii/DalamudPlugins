namespace PyrosBunny.Core;

// Pure decision layer for Bard in the level-70 Eureka bunny FATE.
// Native levels above 70 are clamped to the level-70 kit: no Burst Shot,
// Shadowbite, Apex Arrow, Radiant Finale or later upgrades are requested.
internal readonly record struct BrdState(
    bool Area,
    int Level,
    float CausticBiteRemaining,
    float StormbiteRemaining,
    int Repertoire,
    uint SongTimerMs,
    bool InWanderersMinuet,
    bool ProcReady,
    bool WideVolleyReady,
    bool PitchPerfectReady,
    bool RagingStrikesReady,
    bool BattleVoiceReady,
    bool BarrageReady,
    bool EmpyrealArrowReady,
    bool SidewinderReady,
    bool BloodletterReady,
    bool WanderersMinuetReady,
    bool MagesBalladReady,
    bool ArmysPaeonReady);

internal static class BrdRotation
{
    public const int MaxLevel = 70;
    // Iron Jaws refreshes both songs at once. Four seconds leaves room for one
    // more GCD or a late weave without clipping the DoTs a full tick early.
    public const float RefreshAt = 4.0f;
    public const uint PitchPerfectTailMs = 3000;

    public const uint HeavyShot = 97;
    public const uint StraightShot = 98;
    public const uint VenomousBite = 100;
    public const uint RagingStrikes = 101;
    public const uint QuickNock = 106;
    public const uint Barrage = 107;
    public const uint Bloodletter = 110;
    public const uint Windbite = 113;
    public const uint MagesBallad = 114;
    public const uint ArmysPaeon = 116;
    public const uint RainOfDeath = 117;
    public const uint BattleVoice = 118;
    public const uint EmpyrealArrow = 3558;
    public const uint WanderersMinuet = 3559;
    public const uint IronJaws = 3560;
    public const uint Sidewinder = 3562;
    public const uint PitchPerfect = 7404;
    public const uint CausticBite = 7406;
    public const uint Stormbite = 7407;
    public const uint RefulgentArrow = 7409;
    public const uint WideVolley = 36974;

    // Both old and newer status rows are recognised in the native adapter.
    // Keeping the constants here makes the target-status contract explicit.
    public const uint CausticBiteStatus = 1200;
    public const uint StormbiteStatus = 1201;
    public const uint AlternateCausticBiteStatus = 1321;
    public const uint AlternateStormbiteStatus = 1322;
    public const uint VenomousBiteStatus = 124;
    public const uint WindbiteStatus = 129;

    public static uint Weaponskill(BrdState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // Quick Nock outdamages single-target DoTs on a real three-target pack.
        // Hawk's Eye / Barrage make Wide Volley the stronger button there.
        if (s.Area && level >= 18)
            return level >= 25 && s.WideVolleyReady ? WideVolley : QuickNock;

        var stormActive = s.StormbiteRemaining > 0f;
        var causticActive = s.CausticBiteRemaining > 0f;
        // Iron Jaws only resets effects already present, so never use it to
        // apply a missing DoT. Once both are up, one button refreshes both.
        if (level >= 56 && stormActive && causticActive &&
            MathF.Min(s.StormbiteRemaining, s.CausticBiteRemaining) <= RefreshAt)
            return IronJaws;

        if (level >= 64)
        {
            // Apply a missing DoT before refreshing a different one that is
            // still ticking. Both missing: Stormbite is the stronger opener.
            if (s.StormbiteRemaining <= 0f) return Stormbite;
            if (s.CausticBiteRemaining <= 0f) return CausticBite;
            if (s.StormbiteRemaining <= RefreshAt) return Stormbite;
            if (s.CausticBiteRemaining <= RefreshAt) return CausticBite;
        }
        else
        {
            if (level >= 30 && s.StormbiteRemaining <= 0f) return Windbite;
            if (level >= 6 && s.CausticBiteRemaining <= 0f) return VenomousBite;
            if (level >= 30 && s.StormbiteRemaining <= RefreshAt) return Windbite;
            if (level >= 6 && s.CausticBiteRemaining <= RefreshAt) return VenomousBite;
        }

        if (level >= 70) return s.ProcReady ? RefulgentArrow : HeavyShot;
        if (level >= 2 && s.ProcReady) return StraightShot;
        return HeavyShot;
    }

    // Offensive and damage-amplifying abilities only. Troubadour, Nature's
    // Minne, Warden's Paean and Repelling Shot are support/movement tools and
    // are deliberately absent from this DPS layer.
    public static IEnumerable<uint> OffGlobals(BrdState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        // Songs may only be started in combat and while no song is active.
        // Trying Wanderer's Minuet first yields WM -> Ballad -> Paeon for a
        // clean cycle; a song on cooldown is skipped without delaying the GCD.
        if (s.SongTimerMs == 0)
        {
            if (level >= 52 && s.WanderersMinuetReady) yield return WanderersMinuet;
            else if (level >= 30 && s.MagesBalladReady) yield return MagesBallad;
            else if (level >= 40 && s.ArmysPaeonReady) yield return ArmysPaeon;
        }

        // Burst buffs go before raw oGCD damage so the same weave window and
        // following weaponskills all benefit from them.
        if (level >= 4 && s.RagingStrikesReady) yield return RagingStrikes;
        if (level >= 50 && s.BattleVoiceReady) yield return BattleVoice;
        if (level >= 38 && s.BarrageReady) yield return Barrage;

        // Pitch Perfect is strongest at three stacks. At one or two stacks it
        // is still correct to spend them before the Minuet expires.
        if (level >= 52 && s.InWanderersMinuet && s.SongTimerMs > 0 && s.PitchPerfectReady &&
            s.Repertoire > 0 &&
            (s.Repertoire >= 3 || s.SongTimerMs <= PitchPerfectTailMs))
            yield return PitchPerfect;

        if (level >= 54 && s.EmpyrealArrowReady) yield return EmpyrealArrow;
        if (level >= 60 && s.SidewinderReady) yield return Sidewinder;
        if (level >= 12 && s.BloodletterReady)
        {
            if (level >= 45 && s.Area) yield return RainOfDeath;
            else yield return Bloodletter;
        }
    }

    public static bool IsOffGlobal(uint action) => action is
        RagingStrikes or Barrage or Bloodletter or MagesBallad or ArmysPaeon or
        RainOfDeath or BattleVoice or EmpyrealArrow or WanderersMinuet or
        Sidewinder or PitchPerfect;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0f || weavesUsed < 0 || weavesUsed >= 2) return false;
        if (!IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.8f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    // Pitch Perfect splashes around the primary target and deals full potency
    // to it, so it remains valid in a one-target FATE even though its shape
    // is a target-centred area.
    public static bool CanUseOnSingleTarget(uint action) => action == PitchPerfect;
}
