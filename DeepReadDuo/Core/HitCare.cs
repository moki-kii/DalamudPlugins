namespace DeepReadDuo.Core;

// Keep the patient across the gap between cast end, damage and the following auto attack.
public sealed class HitCare
{
    private long followUntil, defendedUntil, retryAt;
    private Incoming follow, defended;
    public Incoming Warning {get;private set;}
    public bool Buster {get;private set;}
    public void Reset()
    {
        Warning=follow=defended=Incoming.None;
        followUntil=defendedUntil=retryAt=0;
        Buster=false;
    }

    public void Update(long now,ObservedTarget boss,ObservedPlayer me,ObservedPlayer ally,ArenaFrame? frame)
    {
        Warning=DuoDefense.Forecast(boss,me,ally,frame,5.2f);
        Buster=Warning!=Incoming.None && (boss.IsCasting && boss.CastActionId is 45518 or 46646 or 45801 ||
            frame?.Actors.Any(a=>a.Cast==45836 && a.Remaining is >=0 and <=5.2f)==true);
        if (Buster) { follow=Warning; followUntil=now+4200; }
        if (now>=followUntil) follow=Incoming.None;
        if (Warning==Incoming.None || now>=defendedUntil) defended=Incoming.None;
    }

    public bool Active=>Warning!=Incoming.None || follow!=Incoming.None;
    public bool NeedsDefense(long now,Incoming hit)=>now>=retryAt && hit!=Incoming.None && hit!=defended;
    public void Attempt(long now,Incoming hit,bool success)
    {
        retryAt=now+200;
        if (success) { defended=hit; defendedUntil=now+3900; }
    }

    public ObservedPlayer? Patient(ObservedPlayer me,ObservedPlayer ally)
    {
        var low=DuoBattle.Patient(me,ally);
        if (low!=null && DuoBattle.Hp(low)<=.4) return low;
        ObservedPlayer? Below(Incoming hit,double limit)
        {
            var p=hit switch {
                Incoming.Self=>me, Incoming.Partner=>ally,
                Incoming.Group=>DuoBattle.Hp(me)<=DuoBattle.Hp(ally)?me:ally,
                _=>null
            };
            return p!=null && DuoBattle.Hp(p)<limit ? p : null;
        }
        return Below(Warning,Buster ? .95 : .90) ?? Below(follow,.85) ?? low;
    }
}
