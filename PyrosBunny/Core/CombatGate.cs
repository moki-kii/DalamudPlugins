namespace PyrosBunny.Core;

internal static class CombatGate
{
    // Excel cooldown groups are one-based. ActionManager indexes from zero.
    public const int GcdGroup=58;
    public static int Index(int group)=>group>0 ? group-1 : throw new ArgumentOutOfRangeException(nameof(group));
    public static bool IsGcd(int main,int extra)=>main==GcdGroup || extra==GcdGroup;
    public static bool OwnEffect(ulong source,ulong player)=>player!=0 && source==player;
    public static bool AllowSingleInPack(uint job,uint id)=>job switch
    {
        19=>id is 7383 or 29,
        20=>id is MnkRotation.CelestialRevolution or MnkRotation.ForbiddenChakra or 74,
        21=>id is 7387 or 7386,
        22=>id is 92 or 7399,
        23=>id is 114 or 116 or 3559 or 3558 or 3562,
        28=>id is 7436 or 167,
        34=>id==7487,
        35=>id is RdmRotation.EnchantedRiposte or RdmRotation.EnchantedZwerchhau or RdmRotation.EnchantedRedoublement,
        41=>id is VprRotation.HuntersCoil or VprRotation.SwiftskinsCoil or VprRotation.DeathRattle,
        30=>id is NinRotation.TrickAttack or NinRotation.DreamWithinADream or NinRotation.Assassinate,
        31=>id is MchRotation.Drill or MchRotation.HotShot or MchRotation.Wildfire or MchRotation.GaussRound,
        25=>id==BlmRotation.BlizzardIII,
        27=>id==SmnRotation.SummonBahamut || SmnRotation.IsSummonAction(id),
        37=>id is GnbRotation.DangerZone or GnbRotation.GnashingFang or GnbRotation.SavageClaw or GnbRotation.WickedTalon or
            GnbRotation.BurstStrike or GnbRotation.SonicBreak or GnbRotation.JugularRip or
            GnbRotation.AbdomenTear or GnbRotation.EyeGouge,
        40=>id==SgeRotation.EukrasianDosis,
        39=>id==RprRotation.SoulSlice,
        _=>false
    };
    public static bool AllowSplashOnOne(uint job,uint id)=>job switch
    {
        19=>id==23,
        20=>id==MnkRotation.FlintStrike,
        31=>id==2890,
        32=>id==16466,
        39=>id is RprRotation.Guillotine or RprRotation.GrimSwathe,
        41=>id is VprRotation.HuntersDen or VprRotation.SwiftskinsDen or VprRotation.LastLash,
        _=>false
    };
    // A required stance change must still work after a long cast exhausts the weave window.
    public static bool NeedsTranspose(uint job,uint action,bool gcdActive,bool waitingForStance)=>
        job==25 && action==BlmRotation.Transpose && !gcdActive && waitingForStance;
}
