namespace PyrosBunny.Core;

using static SmnRotation;

// The client can reject a pet order even after the associated gauge flag appears.
// A rejected order must not consume the entire decision tick.
internal sealed class SmnExecution
{
    public const uint Carbuncle=25798;
    private long nextPet, lastWeave;
    private int weaves;
    private float lastRemaining;
    private bool lastWasDemi;
    private long lastSpell=long.MinValue/2;

    private void HoldPet(long now)=>nextPet=now+4000;

    public static bool SelfTarget(uint action)=>action is Carbuncle or SearingLight or 7562;
    public static bool DemiActive(uint ruin,uint flow,uint area)=>
        ruin==AstralImpulse || flow==Deathflare || area==AstralFlare;

    public bool TryPet(bool hasPet,bool transitioning,long now,Func<uint,bool> cast)
    {
        if (hasPet || transitioning || now<nextPet) return false;
        nextPet=now+1000;
        if (!cast(Carbuncle)) return false;
        HoldPet(now);
        return true;
    }

    public uint Execute(SmnState s,bool hasPet,bool transitioning,float remaining,long now,Func<uint,bool> cast)
    {
        if (remaining>lastRemaining+0.3f || now-lastWeave>3000) weaves=0;
        lastRemaining=remaining;
        if (lastWasDemi && !s.InBahamut) HoldPet(now);
        lastWasDemi=s.InBahamut;
        var gcdReady=remaining<=0.05f;
        if (s.Level>=2 && gcdReady && TryPet(hasPet,transitioning || s.InBahamut || s.Attunement>0,now,cast))
            return Carbuncle;

        foreach (var ability in OffGlobals(s))
        {
            // A manual Bahamut or late frame can leave no measurable weave window.
            // Let a ready burst ability go out then, without starving the next spell.
            var recentSpell=now-lastSpell is >=0 and <=1600;
            if (!(CanWeave(ability,remaining,weaves) ||
                gcdReady && (s.InBahamut || recentSpell) && weaves==0)) continue;
            if (!cast(ability)) continue;
            weaves++;
            lastWeave=now;
            return ability;
        }
        if (!gcdReady) return 0;
        foreach (var id in Spells(s))
        {
            if (!cast(id)) continue;
            weaves=0;
            lastSpell=now;
            if (IsSummonAction(id) || id==SummonBahamut) HoldPet(now);
            return id;
        }
        return 0;
    }

    internal static IEnumerable<uint> Spells(SmnState s)
    {
        if (s.Level<1) yield break;
        if (s.InBahamut)
            yield return s.Area ? AstralFlare : AstralImpulse;
        else if (s.Attunement>0)
        {
            var gem=Weaponskill(s);
            if (gem!=0) yield return gem;
        }
        else
        {
            if (s.Level>=35 && s.TitanReady) yield return SummonTitan;
            if (s.Level>=30 && s.IfritReady) yield return SummonIfrit;
            if (s.Level>=45 && s.GarudaReady) yield return SummonGaruda;
            if (s.Level>=70 && s.BahamutReady) yield return SummonBahamut;
        }
        if (!s.InBahamut && s.Level>=62 && s.FurtherRuin) yield return RuinIV;
        if (s.Area && s.Level>=26) yield return Outburst;
        yield return s.Level>=54 ? RuinIII : s.Level>=30 ? RuinII : Ruin;
    }
}
