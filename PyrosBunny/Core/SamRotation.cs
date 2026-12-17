namespace PyrosBunny.Core;

// Level-70 Samurai decision layer for the southern bunny FATE. The live
// character can be above 70 natively, so only actions learned by 70 are
// emitted. Tsubame-gaeshi (74), Senei (72), Ogi Namikiri chains (76+) and the
// level-100 Tendo upgrades are deliberately outside this kit.
internal readonly record struct SamState(
    bool Area,
    int Level,
    uint Combo,
    int Kenki,
    bool Getsu,
    bool Ka,
    bool Setsu,
    int MeikyoStacks,
    float Fugetsu,
    float Fuka,
    float DotRemaining,
    bool IkishotenReady,
    bool GurenReady,
    bool MeikyoReady);

internal static class SamRotation
{
    public const int MaxLevel = 70;
    public const uint MeikyoStatus = 1233;
    public const float BuffRefresh = 10f;
    public const float DotRefresh = 16f;

    public const uint Hakaze = 7477;
    public const uint Jinpu = 7478;
    public const uint Shifu = 7479;
    public const uint Yukikaze = 7480;
    public const uint Gekko = 7481;
    public const uint Kasha = 7482;
    public const uint Fuga = 7483;
    public const uint Mangetsu = 7484;
    public const uint Oka = 7485;
    public const uint Iaijutsu = 7867;
    public const uint Shinten = 7490;
    public const uint Kyuten = 7491;
    public const uint Guren = 7496;
    public const uint MeikyoShisui = 7499;
    public const uint Ikishoten = 16482;

    public static uint Weaponskill(SamState s)
    {
        if (s.Level < 1) return 0;
        var level = Math.Min(s.Level, MaxLevel);
        var sen = SenCount(s);

        // Iaijutsu chooses its result from the number of stored Sen. Single
        // target waits for three Sen (Midare) instead of spending two on Tenka;
        // an active-due or missing Higanbana takes one or two Sen before that.
        if (level >= 40 && s.Area && sen >= 2) return Iaijutsu;
        if (level >= 50 && sen >= 3) return Iaijutsu;
        if (level >= 40 && level < 50 && !s.Area && sen >= 2) return Iaijutsu;
        if (level >= 30 && !s.Area && sen is >= 1 and < 3 && s.MeikyoStacks == 0 &&
            s.DotRemaining <= DotRefresh) return Iaijutsu;

        if (s.Area)
        {
            if (level < 26) return 0;
            if (level >= 50 && s.MeikyoStacks > 0) return AreaFinisher(s, level);
            if (level >= 35 && s.Combo == Fuga) return AreaFinisher(s, level);
            return Fuga;
        }

        // Meikyo lets any weaponskill combo land. Pick only missing Sen, in
        // the order that establishes Fugetsu, then Fuka, then Setsu.
        if (level >= 50 && s.MeikyoStacks > 0)
        {
            if (!s.Getsu) return Gekko;
            if (!s.Ka) return Kasha;
            if (!s.Setsu) return Yukikaze;
        }

        if (s.Combo == Jinpu && level >= 30) return Gekko;
        if (s.Combo == Shifu && level >= 40) return Kasha;
        if (s.Combo == Hakaze) return Opener(s, level);
        return Hakaze;
    }

    private static uint Opener(SamState s, int level)
    {
        if (level < 2) return 0;
        if (level < 4) return Jinpu;

        // At one Sen, finish a nearly expired Higanbana quickly with the
        // two-GCD Hakaze -> Yukikaze route instead of refreshing both buffs.
        if (level >= 50 && s.DotRemaining <= DotRefresh && !s.Setsu) return Yukikaze;

        var fuUrgent = !s.Getsu || s.Fugetsu <= BuffRefresh;
        var fukaUrgent = !s.Ka || s.Fuka <= BuffRefresh;
        if (fuUrgent && fukaUrgent)
            return s.Fugetsu <= s.Fuka ? Jinpu : level >= 18 ? Shifu : Jinpu;
        if (fuUrgent) return Jinpu;
        if (fukaUrgent) return level >= 18 ? Shifu : Jinpu;
        if (level >= 50 && !s.Setsu) return Yukikaze;
        if (level >= 50 && !s.Getsu) return Jinpu;
        if (level >= 40 && !s.Ka) return Shifu;
        return Jinpu;
    }

    private static uint AreaFinisher(SamState s, int level)
    {
        // Below 45 only Mangetsu is available. At 70 alternate the finishers
        // to build two Sen for Tenka while keeping both 13% buffs alive.
        if (level < 45) return Mangetsu;
        var fuUrgent = !s.Getsu || s.Fugetsu <= BuffRefresh;
        var fukaUrgent = !s.Ka || s.Fuka <= BuffRefresh;
        if (fuUrgent && fukaUrgent)
            return s.Fugetsu <= s.Fuka ? Mangetsu : Oka;
        if (fuUrgent) return Mangetsu;
        if (fukaUrgent) return Oka;
        return s.Fugetsu <= s.Fuka ? Mangetsu : Oka;
    }

    // Ordered single-weave candidates. A ready Meikyo is held briefly when a
    // one-Sen single-target Higanbana is due, so the burst cannot eat the Sen
    // needed to refresh the DoT. Ikishoten waits until there is room for its
    // 50 Kenki; Guren is a single-target gain over Shinten because it deals
    // 400 versus 250 for the same 25 Kenki.
    public static IEnumerable<uint> OffGlobals(SamState s)
    {
        if (s.Level < 1) yield break;
        var level = Math.Min(s.Level, MaxLevel);
        var savingDot = !s.Area && level >= 30 && s.DotRemaining > 0 && s.DotRemaining <= DotRefresh &&
            SenCount(s) < 3;
        if (level >= 50 && s.MeikyoReady && s.MeikyoStacks == 0 && !savingDot)
            yield return MeikyoShisui;
        if (level >= 68 && s.IkishotenReady && s.Kenki <= 50)
            yield return Ikishoten;
        if (level >= 70 && s.GurenReady && s.Kenki >= 25)
            yield return Guren;
        if (s.Kenki < 25) yield break;
        if (s.Area && level >= 62) yield return Kyuten;
        else if (level >= 52) yield return Shinten;
    }

    public static bool IsOffGlobal(uint action) =>
        action is MeikyoShisui or Ikishoten or Guren or Shinten or Kyuten;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;

    // Guren is a line, not a point-blank AoE. It may replace Shinten against
    // one target, while Kyuten still goes through the >=3-target geometry.
    public static bool CanUseOnSingleTarget(uint action) => action == Guren;

    private static int SenCount(SamState s) =>
        (s.Getsu ? 1 : 0) + (s.Ka ? 1 : 0) + (s.Setsu ? 1 : 0);
}
