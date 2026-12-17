namespace PyrosBunny.Core;

// Pure decision layer for Sage in the level-70 Eureka bunny FATE.
// Passive Kardia healing is left to the game; this module only chooses damage.
internal readonly record struct SgeState(
    bool Area,
    int Level,
    float DotRemaining,
    bool EukrasiaActive,
    int Addersting,
    bool PhlegmaReady,
    bool ToxikonReady,
    bool EukrasiaReady);

internal static class SgeRotation
{
    public const int MaxLevel = 70;
    public const float RefreshAt = 4.0f;
    public const uint EukrasianDosisStatus = 2614;

    public const uint Dosis = 24283;
    public const uint Phlegma = 24289;
    public const uint Eukrasia = 24290;
    public const uint EukrasianDosis = 24293;
    public const uint Dyskrasia = 24297;
    public const uint Toxikon = 24304;

    public static uint Weaponskill(SgeState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);

        // A normal Eukrasia cast does not deal damage itself. On the next GCD
        // the game replaces base Dosis with the hidden Eukrasian Dosis action.
        // Return the base action so ActionManager performs that replacement.
        if (level >= 30 && s.EukrasiaActive) return Dosis;

        // At 70 there is no Eukrasian Dyskrasia (82). In a pack, spend
        // Phlegma first, use stocked Addersting on Toxikon, then Dyskrasia.
        if (s.Area && level >= 46)
        {
            if (level >= 26 && s.PhlegmaReady) return Phlegma;
            if (level >= 66 && s.Addersting > 0 && s.ToxikonReady) return Toxikon;
            return Dyskrasia;
        }

        // Phlegma and Toxikon are splash spells with full primary-target
        // potency, so their cooldown and stocked charges are useful solo too.
        if (level >= 26 && s.PhlegmaReady) return Phlegma;
        if (level >= 66 && s.Addersting > 0 && s.ToxikonReady) return Toxikon;

        if (level >= 30 && s.DotRemaining <= RefreshAt && s.EukrasiaReady) return Eukrasia;
        return Dosis;
    }

    // Phlegma and Toxikon are CastType 2 splash spells and retain full
    // primary-target damage against one enemy.
    public static bool CanUseOnSingleTarget(uint action) => action is Phlegma or Toxikon;
}
