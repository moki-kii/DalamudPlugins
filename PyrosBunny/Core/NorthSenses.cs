using System.Numerics;

namespace PyrosBunny.Core;

internal enum Sense { Unknown, Sight, Sound, SleepingDragon, Hawk }

internal static class NorthSenses
{
    // BNpcName, not BNpcBase. Only open-world combatants in territory 795.
    // Sources and limitations in README. Unknown includes mixed senses.
    public static Sense Classify(uint name) => name switch
    {
        7828 or 7831 or 7834 => Sense.Sound,
        7833 => Sense.Hawk,
        7849 => Sense.SleepingDragon,
        7829 or 7830 or 7832 or 7835 or 7836 or 7837 or 7838 or 7839 or 7840 or 7841
            or 7842 or 7843 or 7844 or 7845 or 7846 or 7847 or 7848 => Sense.Sight,
        _ => Sense.Unknown
    };

    // Eureka open-world mobs do not aggro when 2+ elemental levels below the player.
    // Sprites aggro only on spellcasts; nighttime Ashkin aggro on low HP.
    public static bool NonAggro(uint name, int mobLevel, int playerLevel, float hpRatio=1f, bool pursuing=false)
    {
        if (pursuing) return false;
        // Route exclusions only. Still track either mob if it actually targets us.
        if (name is 7845 or 7848) return true;
        if (name is 7248 or 11309 or 7764) return true;
        if (name is 7771 or 7772 or 7773 or 7774) return true;
        if (name is >= 7776 and <= 7785) return hpRatio >= 0.85f;
        return mobLevel > 0 && playerLevel > 0 && mobLevel <= playerLevel - 2;
    }

    // Routing estimates, not server thresholds. See SenseCalibrationChecks for
    // recorded angle/distance pairs. Uncertain species keep the old defaults.
    internal static (int Degrees,float Edge) SightProfile(uint name) => name switch
    {
        7829 or 7830 => (90,9f),
        7832 or 7837 => (90,9.25f),
        7840 => (95,10f),
        7843 => (96,9.5f),
        7844 or 7847 => (95,9f),
        _ => (95,9.5f)
    };
    private static readonly float HalfConeSlope=MathF.Tan(47.5f*MathF.PI/180f);
    private static readonly float BullSlope=MathF.Tan(48f*MathF.PI/180f);
    // Clip the segment to both half planes of the sight cone. FFXIV yaw 0 faces +Z.
    // Return the closest point in the clipped interval, including narrow crossings.
    public static float? InCone(Vector3 a,Vector3 b,NorthThreat mob)
    {
        var forward=new Vector3(MathF.Sin(mob.Yaw),0,MathF.Cos(mob.Yaw));
        var side=new Vector3(forward.Z,0,-forward.X);
        var start=a-mob.Position;
        var delta=b-a;
        start.Y=delta.Y=0;
        float lo=0,hi=1;
        bool Clip(Vector3 n)
        {
            float offset=Vector3.Dot(start,n), slope=Vector3.Dot(delta,n);
            if (MathF.Abs(slope)<0.00001f) return offset>=0;
            if (slope>0) lo=Math.Max(lo,-offset/slope);
            else hi=Math.Min(hi,-offset/slope);
            return lo<=hi;
        }
        var coneSlope=SightProfile(mob.NameId).Degrees switch
        {
            90=>1f, 96=>BullSlope, _=>HalfConeSlope
        };
        if (!Clip(forward*coneSlope+side) || !Clip(forward*coneSlope-side)) return null;
        return Math.Clamp(-Vector3.Dot(start,delta)/Math.Max(0.000001f,delta.LengthSquared()),lo,hi);
    }
}

internal interface IWalkMode
{
    bool? Walking { get; }
    bool Set(bool walk);
}

internal sealed class QuietWalk
{
    public IWalkMode? Mode { get; set; }
    internal Action<NorthThreat,Vector3>? OnEnter {get;set;}
    private bool owned;
    public bool Active { get; private set; }

    public void Release()
    {
        Active=false;
        if (!owned) return;
        if (Mode?.Walking==true) Mode.Set(false);
        owned=false;
    }

    internal static bool Near(Vector3 player,NorthThreat t,bool active)
    {
        if (!t.Hearing || t.Pursuing || Math.Abs(player.Y-t.Position.Y)>12) return false;
        // Leave the normal mounted lead, with less hysteresis beyond the bee pack.
        var hive=t.Detection==Sense.Hawk && player.X is >115 and <230 && player.Z is >-490 and <-350;
        return Locator.Horizontal(player-t.Position)<=t.HearingRange+(active ? hive ? 8 : 10 : 7);
    }

    public bool Prepare(Vector3 player,IReadOnlyList<NorthThreat> threats)
    {
        var mode=Mode;
        if (mode?.Walking is not bool walking) { Release(); return false; }
        NorthThreat? near=null;
        foreach (var t in threats)
        {
            if (Near(player,t,Active))
            { near=t; break; }
        }
        if (near==null) { Release(); return true; }
        if (!walking)
        {
            if (!mode.Set(true)) { Release(); return false; }
            owned=true;
            if (mode.Walking!=true) { Release(); return false; }
        }
        if (!Active) OnEnter?.Invoke(near.Value,player);
        Active=true;
        return true;
    }
}
