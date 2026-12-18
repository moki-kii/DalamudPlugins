namespace PyrosBunny.Core;

// Seals belong to the player, not to the current enemy.
internal sealed class NinSequence
{
    public NinjutsuKind Plan {get;private set;}
    public int Step {get;private set;}
    public int TenChiJinStep {get;private set;}
    private long sealUntil,tcjUntil,suitonUntil,expires;
    private ulong owner;
    private long? trickSince;
    public bool HoldingTenChiJin(long now)=>now<tcjUntil;
    public bool ReserveTrick(long now,bool due)
    {
        if (!due) { trickSince=null; return false; }
        trickSince??=now;
        return now-trickSince.Value<1200;
    }

    public bool Waiting(ulong player,long now,bool mudra,bool tcj)
    {
        if (owner!=player || now>=expires)
        {
            owner=player;
            expires=now+6500;
            trickSince=null;
            Plan=NinjutsuKind.None;
            Step=TenChiJinStep=0;
            sealUntil=tcjUntil=suitonUntil=0;
        }
        if (tcj)
        {
            Plan=NinjutsuKind.None;
            Step=0;
            tcjUntil=sealUntil=0;
            return false;
        }
        if (now<tcjUntil) return true;
        TenChiJinStep=0;
        if (mudra) sealUntil=0;
        else if (Step>0)
        {
            if (now<sealUntil) return true;
            Plan=NinjutsuKind.None;
            Step=0;
        }
        return false;
    }

    public void Seal(NinjutsuKind plan,long now)
    {
        if (Step==0) Plan=plan;
        Step++;
        sealUntil=now+900;
        expires=now+6500;
    }
    public void Finish(long now)
    {
        if (Plan==NinjutsuKind.Suiton) suitonUntil=now+1200;
        Step=0;
        Plan=NinjutsuKind.None;
        expires=now+6500;
    }
    public bool AwaitShadow(long now,bool shadow)
    {
        if (shadow) suitonUntil=0;
        return now<suitonUntil;
    }
    public void StartTenChiJin(long now)
    {
        TenChiJinStep=0;
        tcjUntil=now+900;
        expires=now+6500;
    }
    public void AdvanceTenChiJin(long now)
    {
        if (++TenChiJinStep==3) suitonUntil=now+1200;
        expires=now+6500;
    }
}
