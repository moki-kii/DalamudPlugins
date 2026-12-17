namespace PyrosBunny.Core;

// Pure decision layer for the level-70 Black Mage bunny FATE rotation.
// Native levels above 70 still use the level-70 kit only.
internal readonly record struct BlmState(
    bool Area,
    int Level,
    uint Mp,
    bool InAstralFire,
    bool InUmbralIce,
    int UmbralHearts,
    int Polyglot,
    bool Firestarter,
    bool Thunderhead,
    float ThunderRemaining,
    int FlareCasts,
    bool RiddleOfFireReady,
    bool LeyLinesReady,
    bool ManafontReady,
    bool TransposeReady);

internal static class BlmRotation
{
    public const int MaxLevel = 70;
    public const float ThunderRefreshAt = 3.0f;

    public const uint Fire = 141;
    public const uint Blizzard = 142;
    public const uint Thunder = 144;
    public const uint FireII = 147;
    public const uint Transpose = 149;
    public const uint FireIII = 152;
    public const uint ThunderIII = 153;
    public const uint BlizzardIII = 154;
    public const uint Manafont = 158;
    public const uint Freeze = 159;
    public const uint Flare = 162;
    public const uint ThunderII = 7447;
    public const uint LeyLines = 3573;
    public const uint BlizzardIV = 3576;
    public const uint FireIV = 3577;
    public const uint RiddleOfFire = 7395;
    public const uint ThunderIV = 7420;
    public const uint Foul = 7422;
    public const uint BlizzardII = 25793;

    public const uint ThunderStatus = 161;
    public const uint ThunderIIStatus = 162;
    public const uint ThunderIIIStatus = 163;
    public const uint ThunderIVStatus = 1210;
    public const uint FirestarterStatus = 165;
    public const uint LeyLinesStatus = 737;
    public const uint ThunderheadStatus = 3870;

    public static int FlaresPerCycle(int level) => level >= 58 ? 2 : level >= 50 ? 1 : 0;

    // Umbral Hearts cancel Astral Fire's cost increase for a fire spell.
    public static uint FireCost(int hearts) => hearts > 0 ? 800u : 1600u;

    // Flare is only worth using after a Freeze setup. Keep a conservative
    // threshold here; the client still performs the authoritative check.
    public static uint FlareCost(int hearts) => hearts > 0 ? 800u : 1600u;

    public static uint FireIICost(int hearts) => hearts > 0 ? 1500u : 3000u;

    public static uint SingleThunder(int level, bool thunderhead, float remaining)
    {
        if (!thunderhead || remaining > ThunderRefreshAt) return 0;
        if (level >= 45) return ThunderIII;
        if (level >= 6) return Thunder;
        return 0;
    }

    public static uint AreaThunder(int level, bool thunderhead, float remaining)
    {
        if (!thunderhead || remaining > ThunderRefreshAt) return 0;
        if (level >= 64) return ThunderIV;
        if (level >= 26) return ThunderII;
        return 0;
    }

    private static bool CanContinueLowFire(BlmState s, int level)
    {
        if (level < 2) return false;
        if (s.Area && level >= 18 && s.Mp >= FireIICost(s.UmbralHearts)) return true;
        return s.Mp >= FireCost(s.UmbralHearts);
    }

    private static uint SingleTarget(BlmState s, int level)
    {
        if (!s.InAstralFire && !s.InUmbralIce)
        {
            if (level >= 70 && s.Polyglot > 0) return Foul;
            if (level >= 35) return BlizzardIII; // enter UI III, then Blizzard IV
            if (level >= 4) return Blizzard;       // enter UI I and refill MP
            if (level >= 2 && s.Mp >= 800) return Fire;
            return Blizzard;
        }

        if (s.InUmbralIce)
        {
            if (level >= 70 && s.Polyglot > 0) return Foul;
            var thunder = SingleThunder(level, s.Thunderhead, s.ThunderRemaining);
            if (thunder != 0) return thunder;

            if (level >= 58)
            {
                if (s.UmbralHearts < 3 || s.Mp < 8000) return BlizzardIV;
                return FireIII;
            }
            if (level >= 35)
            {
                if (s.Mp < 8000) return Blizzard;
                return FireIII;
            }
            if (level >= 4)
            {
                if (s.Mp < 8000) return Blizzard;
                // At full MP, let OffGlobals cast Transpose when it is ready.
                if (s.TransposeReady) return 0;
                return Blizzard;
            }
            if (level >= 2)
            {
                if (s.Mp >= 8000) return Fire;
                return Blizzard;
            }
            return Blizzard;
        }

        // Astral Fire
        if (level >= 70 && s.Polyglot > 0) return Foul;
        var fireThunder = SingleThunder(level, s.Thunderhead, s.ThunderRemaining);
        if (fireThunder != 0) return fireThunder;

        if (level >= 35 && s.Firestarter) return FireIII;
        if (level >= 60 && s.Mp >= FireCost(s.UmbralHearts)) return FireIV;

        if (level >= 35)
        {
            if (level < 60 && s.Mp >= FireCost(s.UmbralHearts)) return Fire;
            return BlizzardIII; // free in Astral Fire, enters UI III
        }
        if (level >= 2)
        {
            if (s.Mp >= FireCost(s.UmbralHearts)) return Fire;
            // Without Transpose (levels 2-3), Blizzard both swaps and refills.
            if (level < 4) return Blizzard;
            if (s.TransposeReady) return 0;
            return Blizzard;
        }
        return Blizzard;
    }

    private static uint AreaTarget(BlmState s, int level)
    {
        if (level < 12) return SingleTarget(s, level);

        if (level >= 50)
        {
            if (!s.InAstralFire && !s.InUmbralIce)
            {
                if (level >= 70 && s.Polyglot > 0) return Foul;
                return BlizzardIII;
            }

            if (s.InUmbralIce)
            {
                // Freeze first: it supplies the MP and three Hearts needed for
                // the following pair of Flares.
                if (s.UmbralHearts < 3 || s.Mp < 8000) return Freeze;
                var thunder = AreaThunder(level, s.Thunderhead, s.ThunderRemaining);
                if (thunder != 0) return thunder;
                if (level >= 70 && s.Polyglot > 0) return Foul;
                if (s.TransposeReady) return 0;
                return Freeze; // damage filler while Transpose is not ready
            }

            var maxFlares = FlaresPerCycle(level);
            if (s.FlareCasts < maxFlares && s.Mp >= FlareCost(s.UmbralHearts)) return Flare;
            var fireThunder = AreaThunder(level, s.Thunderhead, s.ThunderRemaining);
            if (fireThunder != 0) return fireThunder;
            if (level >= 70 && s.Polyglot > 0) return Foul;
            if (s.FlareCasts >= maxFlares && s.TransposeReady) return 0;
            if (s.Mp >= FireIICost(s.UmbralHearts)) return FireII;
            return BlizzardIII; // safe exit to UI III if Transpose is late
        }

        if (level >= 40)
        {
            if (s.InUmbralIce) return Freeze;
            if (s.InAstralFire)
            {
                if (s.Mp >= FireIICost(s.UmbralHearts)) return FireII;
                return BlizzardIII;
            }
            return BlizzardIII;
        }

        if (level >= 35)
        {
            if (s.InUmbralIce) return BlizzardII;
            if (s.InAstralFire)
            {
                if (s.Mp >= FireIICost(s.UmbralHearts)) return FireII;
                return BlizzardIII;
            }
            return BlizzardIII;
        }

        // Levels 12-34: Blizzard II establishes UI III and restores MP;
        // Fire II is the fire-phase spender once it unlocks at 18.
        if (s.InAstralFire)
        {
            if (level >= 18 && s.Mp >= FireIICost(s.UmbralHearts)) return FireII;
            if (level >= 2 && s.Mp >= FireCost(s.UmbralHearts)) return Fire;
            if (s.TransposeReady) return 0;
            return Blizzard;
        }
        if (s.InUmbralIce)
        {
            if (s.Mp < 8000) return BlizzardII;
            if (s.TransposeReady) return 0;
            return BlizzardII;
        }
        return BlizzardII;
    }

    public static uint Weaponskill(BlmState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);
        if (s.Area) return AreaTarget(s, level);
        return SingleTarget(s, level);
    }

    public static IEnumerable<uint> OffGlobals(BlmState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        if (level >= 68 && s.RiddleOfFireReady) yield return RiddleOfFire;
        if (level >= 52 && s.LeyLinesReady) yield return LeyLines;

        // Manafont extends the tail of an Astral Fire phase. In the high-level
        // AoE loop it resets the Flare count so another pair of Flares follows.
        // It must be offered before Transpose at that same tail.
        if (level >= 30 && s.InAstralFire && s.ManafontReady)
        {
            var onCooldownTail = s.Area && level >= 50 && s.FlareCasts >= FlaresPerCycle(level);
            var outOfMana = s.Mp < FireCost(s.UmbralHearts);
            if (onCooldownTail || outOfMana) yield return Manafont;
        }

        if (level >= 4 && s.TransposeReady)
        {
            if (s.Area && level >= 50)
            {
                var maxFlares = FlaresPerCycle(level);
                if (s.InAstralFire && s.FlareCasts >= maxFlares) yield return Transpose;
                if (s.InUmbralIce && s.UmbralHearts >= 3 && s.Mp >= 8000) yield return Transpose;
            }
            else if (s.Area && level >= 12 && level < 40)
            {
                if (s.InUmbralIce && s.Mp >= 8000) yield return Transpose;
                if (s.InAstralFire && level < 35 && !CanContinueLowFire(s, level)) yield return Transpose;
            }
            else if ((!s.Area || level < 12) && level < 35)
            {
                if (s.InUmbralIce && s.Mp >= 8000) yield return Transpose;
            }
        }

        // Levels below 35 use Transpose to leave a depleted fire phase; at
        // 35+ Blizzard III handles the single-target transition for free.
        if (level >= 4 && level < 35 && !s.Area && s.InAstralFire && s.TransposeReady && !CanContinueLowFire(s, level))
            yield return Transpose;
        if (level >= 4 && level < 12 && s.Area && s.InAstralFire && s.TransposeReady && !CanContinueLowFire(s, level))
            yield return Transpose;
    }

    public static bool IsOffGlobal(uint action) =>
        action is RiddleOfFire or LeyLines or Manafont or Transpose;

    public static bool IsGcdAction(uint action) => action is
        Fire or Blizzard or Thunder or FireII or FireIII or ThunderIII or
        BlizzardIII or Freeze or Flare or ThunderII or BlizzardIV or
        FireIV or ThunderIV or Foul or BlizzardII;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0f || weavesUsed < 0 || weavesUsed >= 2) return false;
        if (!IsOffGlobal(action)) return false;
        // Most level-70 casts are shorter than the GCD. Allow one modestly
        // clipped weave after a hardcast instead of never using Riddle/Ley Lines;
        // a second weave still needs the larger remaining window after an instant.
        var needed = weavesUsed == 0 ? 0.4f : 1.25f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    // Foul is a target-centred splash with full primary-target potency, so it
    // is correct to use on one rabbit as well as in a pack. All other BLM
    // area spells are only selected by the area branch.
    public static bool CanUseOnSingleTarget(uint action) => action == Foul;
}
