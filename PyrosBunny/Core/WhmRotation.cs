namespace PyrosBunny.Core;

// Pure decision layer for White Mage in the level-70 Eureka bunny FATE.
// At 70 the usable offensive kit is Aero II, Stone IV, Holy, Assize and
// Presence of Mind. Dia, Glare, Afflatus Misery, Glare IV and Holy III are
// intentionally absent so the module can never request a post-70 skill.
internal readonly record struct WhmState(
    bool Area,
    int Level,
    float DotRemaining,
    float AssizeCooldown,
    float PresenceCooldown);

internal static class WhmRotation
{
    public const int MaxLevel = 70;

    // Keep the last tick from falling off without clipping the 30-second timer early.
    public const float RefreshAt = 4.0f;

    public static uint Weaponskill(WhmState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // Aero is instant and ticks independently, so refresh it first even in a pack.
        if (level >= 46)
        {
            if (s.DotRemaining <= RefreshAt) return 132; // Aero II
        }
        else if (level >= 4 && s.DotRemaining <= RefreshAt)
        {
            return 121; // Aero
        }

        if (s.Area && level >= 45) return 139; // Holy
        if (level >= 64) return 7431; // Stone IV
        if (level >= 54) return 3568; // Stone III
        if (level >= 18) return 127; // Stone II
        return 119; // Stone
    }

    // Only offensive/buff oGCDs. Cure, Tetragrammaton, Benison, Temperance, Asylum,
    // Liturgy and the Lily healers are deliberately absent: emergency survival remains
    // in FateBattle's separate safety layer.
    public static IEnumerable<uint> OffGlobals(WhmState s)
    {
        var level = Math.Min(s.Level, MaxLevel);
        if (level >= 56 && s.AssizeCooldown <= 0) yield return 3571;
        if (level >= 30 && s.PresenceCooldown <= 0) yield return 136;
    }

    // Assize and Presence are short-lock oGCDs. Do not weave before a GCD is running,
    // and keep enough tail for their animation lock instead of clipping the next spell.
    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2) return false;
        if (action is not (3571 or 136)) return false;
        var needed = weavesUsed == 0 ? 0.8f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    // Assize splashes around the caster but its primary hit is valid on one enemy.
    public static bool CanUseOnSingleTarget(uint action) => action == 3571;
}
