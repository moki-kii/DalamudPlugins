namespace PyrosBunny.Core;

// Pure decision layer for Dancer in the level-70 Eureka bunny FATE.
// Native levels above 70 still execute only this level-70 kit: no Flourish,
// Saber Dance, Fan Dance IV, Starfall Dance or Last Dance.
internal readonly record struct DncState(
    bool Area,
    int Level,
    uint ComboAction,
    bool IsDancing,
    bool TechnicalDance,
    int CompletedSteps,
    uint NextStep,
    bool StepReady,
    bool FinishReady,
    int Feathers,
    bool SilkenSymmetry,
    bool SilkenFlow,
    bool ThreefoldFanDance,
    bool StandardStepReady,
    bool TechnicalStepReady,
    bool DevilmentReady,
    bool FanDanceThreeReady,
    bool FanDanceReady,
    bool TechnicalFinishActive);

internal static class DncRotation
{
    public const int MaxLevel = 70;

    public const uint Cascade = 15989;
    public const uint Fountain = 15990;
    public const uint ReverseCascade = 15991;
    public const uint Fountainfall = 15992;
    public const uint Windmill = 15993;
    public const uint Bladeshower = 15994;
    public const uint RisingWindmill = 15995;
    public const uint Bloodshower = 15996;
    public const uint StandardStep = 15997;
    public const uint TechnicalStep = 15998;
    public const uint Emboite = 15999;
    public const uint Entrechat = 16000;
    public const uint Jete = 16001;
    public const uint Pirouette = 16002;
    public const uint StandardFinish = 16003;
    public const uint TechnicalFinish = 16004;
    public const uint FanDance = 16007;
    public const uint FanDanceII = 16008;
    public const uint FanDanceIII = 16009;
    public const uint Devilment = 16011;

    public const uint SilkenSymmetryStatus = 2693;
    public const uint SilkenFlowStatus = 2694;
    public const uint ThreefoldFanDanceStatus = 1820;
    public const uint TechnicalFinishStatus = 1822;

    public static bool IsDanceStep(uint action) =>
        action is Emboite or Entrechat or Jete or Pirouette;

    // Only the four gauge-provided steps are sent verbatim.
    public static bool IsRawDanceAction(uint action) =>
        IsDanceStep(action);

    // Only requested after the gauge confirms all two/four steps.
    public static uint FullFinish(uint intent,uint adjusted) => intent switch
    {
        StandardFinish when adjusted is StandardStep or StandardFinish or 16192 => 16192u,
        TechnicalFinish when adjusted is TechnicalStep or TechnicalFinish or 16196 => 16196u,
        StandardFinish or TechnicalFinish => 0,
        _ => adjusted
    };

    public static bool IsGcdAction(uint action) => action is
        Cascade or Fountain or ReverseCascade or Fountainfall or
        Windmill or Bladeshower or RisingWindmill or Bloodshower or
        >= 16191 and <= 16196 or StandardStep or TechnicalStep or StandardFinish or TechnicalFinish or
        Emboite or Entrechat or Jete or Pirouette;

    public static uint Weaponskill(DncState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);
        if (level < 15) return s.IsDancing ? 0u : (level >= 2 && s.ComboAction == Cascade ? Fountain : Cascade);

        // While dancing, only the requested next step advances the dance and
        // only the matching finish may close it. Never emit an ordinary
        // weaponskill halfway through Standard or Technical Step.
        if (s.IsDancing)
        {
            var requiredSteps = s.TechnicalDance ? 4 : 2;
            if (s.CompletedSteps < requiredSteps)
                return s.StepReady && IsDanceStep(s.NextStep) ? s.NextStep : 0u;
            if (!s.FinishReady) return 0u;
            return s.TechnicalDance ? TechnicalFinish : StandardFinish;
        }

        // Technical Finish aligns the 20-second burst window with Devilment.
        // Standard Step has a much shorter 30-second cooldown and keeps the
        // 60-second personal Standard Finish buff rolling between windows.
        if (level >= 70 && s.TechnicalStepReady) return TechnicalStep;
        if (level >= 15 && s.StandardStepReady) return StandardStep;

        if (s.Area)
        {
            if (level >= 45 && s.SilkenFlow) return Bloodshower;
            if (level >= 35 && s.SilkenSymmetry) return RisingWindmill;
            if (level >= 25) return s.ComboAction == Windmill ? Bladeshower : Windmill;
            if (level >= 15) return Windmill;
            // Below Windmill's level there is no area weaponskill yet.
        }
        else
        {
            // Fountainfall and Bloodshower are the stronger half of each proc
            // pair, so spend Flow before Symmetry when both are present.
            if (level >= 40 && s.SilkenFlow) return Fountainfall;
            if (level >= 20 && s.SilkenSymmetry) return ReverseCascade;
        }

        if (level >= 2 && s.ComboAction == Cascade) return Fountain;
        return Cascade;
    }

    public static IEnumerable<uint> OffGlobals(DncState s)
    {
        if (s.Level < 1 || s.IsDancing) yield break;
        var level = Math.Min(s.Level, MaxLevel);

        // Devilment is a 20-second critical/direct-hit buff. At level 70 hold
        // it for Technical Finish instead of burning it while dancing.
        if (level >= 62 && s.DevilmentReady &&
            (level < 70 || s.TechnicalFinishActive || !s.TechnicalStepReady))
            yield return Devilment;

        // Threefold Fan Dance is a free, higher-potency Fan Dance III. Spend
        // it before ordinary Fan Dances so the proc cannot be overwritten.
        if (level >= 66 && s.ThreefoldFanDance && s.FanDanceThreeReady)
            yield return FanDanceIII;

        if (level >= 30 && s.Feathers > 0 && s.FanDanceReady)
            yield return level >= 50 && s.Area ? FanDanceII : FanDance;
    }

    public static bool IsOffGlobal(uint action) => action is Devilment or FanDance or FanDanceII or FanDanceIII;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0f || weavesUsed < 0 || weavesUsed >= 2) return false;
        if (!IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.8f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    // Standard Finish, Technical Finish and Fan Dance III are self/target
    // centred effects that deal their full listed potency to the primary
    // target. Fan Dance II remains restricted to genuine three-target packs.
    public static bool CanUseOnSingleTarget(uint action) =>
        action is >= 16191 and <= 16196 or StandardFinish or TechnicalFinish or FanDanceIII;
}
