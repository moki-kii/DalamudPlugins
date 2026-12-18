namespace PyrosBunny.Core;

internal enum NinjutsuKind : byte
{
    None,
    Fuma,
    Katon,
    Raiton,
    Suiton
}

// Pure decision layer for Ninja at the level-70 Eureka bunny FATE.
// Raiju, Meisui, Bunshin, Phantom Kamaitachi, Hyosho Ranryu, Goka Mekkyaku
// and other post-70 actions are deliberately absent, even when the native
// character level is higher than 70.
internal readonly record struct NinState(
    bool Area,
    int Level,
    uint Combo,
    byte Ninki,
    byte Kazematoi,
    float TrickCooldown,
    bool ShadowWalker,
    bool KassatsuActive,
    bool TenChiJinActive,
    bool MudraActive,
    NinjutsuKind Plan,
    int MudraStep,
    bool MugReady,
    bool DreamReady,
    bool AssassinateReady,
    bool KassatsuReady,
    bool TenChiJinReady,
    bool NinkiReady);

internal static class NinRotation
{
    public const int MaxLevel = 70;
    public const int TenChiJinSteps = 3;

    public const uint SpinningEdge = 2240;
    public const uint GustSlash = 2242;
    public const uint AeolianEdge = 2255;
    public const uint ArmorCrush = 3563;
    public const uint DeathBlossom = 2254;
    public const uint HakkeMujinsatsu = 16488;
    public const uint Ten = 2259;
    public const uint Chi = 2261;
    public const uint Jin = 2263;
    public const uint Ninjutsu = 2260;
    public const uint Hide = 2245;
    public const uint TrickAttack = 2258;
    public const uint Mug = 2248;
    public const uint Assassinate = 2246;
    public const uint DreamWithinADream = 3566;
    public const uint Kassatsu = 2264;
    public const uint TenChiJin = 7403;
    public const uint HellfrogMedium = 7401;
    public const uint Bhavacakra = 7402;

    // Prepare Suiton just before Trick Attack comes back, not while it still
    // has most of its minute-long cooldown left.
    public const float SuitonLead = 2.5f;

    private static readonly uint[] FumaMudras = [Ten];
    private static readonly uint[] KatonMudras = [Chi, Ten];
    private static readonly uint[] RaitonMudras = [Ten, Chi];
    private static readonly uint[] SuitonMudras = [Ten, Chi, Jin];
    private static readonly uint[] TenChiJinMudras = [Ten, Chi, Jin];

    private static int ClampLevel(int level) => Math.Min(level, MaxLevel);

    public static NinjutsuKind ChoosePlan(NinState s)
    {
        if (s.Level < 30) return NinjutsuKind.None;
        if (s.Plan != NinjutsuKind.None) return s.Plan;
        var level = ClampLevel(s.Level);
        if (s.Area)
        {
            return level >= 35 ? NinjutsuKind.Katon : NinjutsuKind.Fuma;
        }

        var needsSuiton = level >= 45 && !s.ShadowWalker && s.TrickCooldown <= SuitonLead;
        if (needsSuiton) return NinjutsuKind.Suiton;
        return level >= 35 ? NinjutsuKind.Raiton : NinjutsuKind.Fuma;
    }

    private static uint[] MudraSequence(NinjutsuKind plan) => plan switch
    {
        NinjutsuKind.Fuma => FumaMudras,
        NinjutsuKind.Katon => KatonMudras,
        NinjutsuKind.Raiton => RaitonMudras,
        NinjutsuKind.Suiton => SuitonMudras,
        _ => []
    };

    // A normal mudra preparation: gestures are not GCDs and are fed one at a
    // time while weaponskill recast is running. Returns 0 when the sequence is
    // complete, unavailable, or the game already has an unknown Mudra status.
    public static uint NextMudra(NinState s,bool firstReady=true)
    {
        if (s.Level < 30 || s.TenChiJinActive) return 0;
        if (s.Plan == NinjutsuKind.None && (!firstReady || s.MudraActive)) return 0;
        var plan = ChoosePlan(s);
        if (plan == NinjutsuKind.None) return 0;
        var step = s.Plan == NinjutsuKind.None ? 0 : s.MudraStep;
        var sequence = MudraSequence(plan);
        return step >= 0 && step < sequence.Length ? sequence[step] : 0;
    }

    // Base Ninjutsu id; the live adapter resolves the actual transformed skill.
    public static uint NinjutsuReady(NinState s)
    {
        if (s.Level < 30 || s.TenChiJinActive) return 0;
        if (s.Plan == NinjutsuKind.None) return 0;
        return s.MudraStep >= MudraSequence(s.Plan).Length ? Ninjutsu : 0;
    }

    // Ten Chi Jin converts Ten -> Fuma Shuriken, Chi -> Raiton and Jin -> Suiton.
    public static uint TenChiJinMudra(int step) =>
        step >= 0 && step < TenChiJinMudras.Length ? TenChiJinMudras[step] : 0;

    public static bool WantsKassatsu(NinState s)
    {
        if (s.Level < 50 || s.TenChiJinActive || s.KassatsuActive || !s.KassatsuReady) return false;
        var plan = s.Plan != NinjutsuKind.None ? s.Plan : ChoosePlan(s);
        return plan is NinjutsuKind.Raiton or NinjutsuKind.Katon;
    }

    public static uint Weaponskill(NinState s)
    {
        if (s.Level < 1) return 0;
        if (s.TenChiJinActive || s.MudraActive || s.Plan != NinjutsuKind.None) return 0;
        var level = ClampLevel(s.Level);
        if (s.Area && level >= 38)
        {
            return s.Combo == DeathBlossom && level >= 52 ? HakkeMujinsatsu : DeathBlossom;
        }

        switch (s.Combo)
        {
            case 0:
                return SpinningEdge;
            case SpinningEdge:
                return level >= 4 ? GustSlash : SpinningEdge;
            case GustSlash:
                if (level >= 54 && s.Kazematoi == 0) return ArmorCrush;
                return level >= 26 ? AeolianEdge : SpinningEdge;
            default:
                return SpinningEdge;
        }
    }

    public static bool CanStartTenChiJin(NinState s,bool sealsAvailable) =>
        s.Level>=70 && s.TenChiJinReady && !s.KassatsuActive && !s.TenChiJinActive &&
        s.Plan==NinjutsuKind.None && s.MudraStep==0 && !s.MudraActive &&
        (s.Area || !sealsAvailable || s.ShadowWalker || s.TrickCooldown>SuitonLead);

    // Ordered offensive/share-buff oGCD candidates. Live use still checks the
    // game's action status. Mudras and the finishing Ninjutsu are timed
    // separately because they belong to the mudra preparation state.
    public static IEnumerable<uint> OffGlobals(NinState s)
    {
        if (s.Level < 1 || s.TenChiJinActive) yield break;
        var level = ClampLevel(s.Level);
        if (level >= 18 && s.ShadowWalker && s.TrickCooldown <= 0.05f) yield return TrickAttack;
        if (CanStartTenChiJin(s,true)) yield return TenChiJin;
        if (WantsKassatsu(s)) yield return Kassatsu;
        if (level >= 15 && s.MugReady && s.Ninki <= 60) yield return Mug;
        if (level >= 56 && s.DreamReady) yield return DreamWithinADream;
        if (level >= 40 && s.AssassinateReady) yield return Assassinate;
        if (level >= 62 && s.NinkiReady && s.Ninki >= 50)
        {
            if (s.Area || level < 68) yield return HellfrogMedium;
            else yield return Bhavacakra;
        }
    }

    public static bool IsOffGlobal(uint action) => action is
        TrickAttack or Mug or 36957 or DreamWithinADream or Assassinate or
        Kassatsu or TenChiJin or HellfrogMedium or Bhavacakra;

    public static bool CanWeave(uint action, float gcdRemaining, int weavesUsed)
    {
        if (gcdRemaining <= 0 || weavesUsed >= 2 || !IsOffGlobal(action)) return false;
        var needed = weavesUsed == 0 ? 0.7f : 1.3f;
        return gcdRemaining >= needed;
    }

    public static bool CanUseWeaponskill(bool gcdActive, float gcdRemaining) =>
        !gcdActive || gcdRemaining <= 0.05f;
}
