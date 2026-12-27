namespace DeepReadDuo.Core;

// Tracks the assigned blade across the gap between the 371 tethers disappearing,
// the 46657 action effect and the subsequent HP update. Independent of file logging.
public sealed class SwordRescue
{
    private long generation, last, expected, impact;
    private ulong target;
    private uint previousHp;
    public bool Active => target!=0;
    public bool Defended { get; private set; }
    public bool Recovered { get; private set; }
    public bool AfterHit => impact!=0;
    public bool DamageSeen { get; private set; }
    public bool Protect => Active && !AfterHit && !Defended && expected-last<=5500;
    public bool Reserve => Active && (!AfterHit ? expected-last<=1050 :
        !Recovered && last-impact<850);
    public void Reset()
    {
        last=expected=impact=0;
        target=previousHp=0;
        DamageSeen=Defended=Recovered=false;
    }
    public void Shielded() => Defended=true;
    public void Healed() { if (AfterHit && DamageSeen) Recovered=true; }

    public static bool Conflict(SwordWheel wheel,Planar source)
    {
        var center=BossCatalog.Swordmaster.Center;
        float x=Math.Abs(source.X-center.X), z=Math.Abs(source.Z-center.Y);
        // A blade on the north/south wall ends in an east/west strike and vice versa.
        return wheel.Known && (Math.Abs(z-20)<1 && x<18 && wheel.IsRed(Cardinal.East) && wheel.IsRed(Cardinal.West)
            || Math.Abs(x-20)<1 && z<18 && wheel.IsRed(Cardinal.North) && wheel.IsRed(Cardinal.South));
    }

    public ObservedPlayer? Update(ObservationSnapshot s,ArenaFrame? frame,ObservedPlayer me,ObservedPlayer ally)
    {
        long now=s.CollectedAtMs;
        if (s.Match.Profile?.Key!=BossKey.LoneSwordmaster || !me.IsAlive || !ally.IsAlive)
        { Reset(); return null; }
        if (now<last || generation!=s.SessionGeneration || now-last>1400 ||
            Active && (AfterHit ? now-impact>3500 : now>expected+1800)) Reset();
        last=now;
        generation=s.SessionGeneration;
        if (!Active && frame!=null && s.SwordWill is {} will &&
            SwordWillPolicy.Resolve(will,me.GameObjectId,ally.GameObjectId).Relation==SwordWillRelation.Attributed)
        {
            // Both clients read the same source -> pivot -> player chain. Prefer self if both conflict.
            foreach(var actor in will.Actors)
            {
                if (!actor.IsAlive || actor.BaseId!=0x4B19) continue;
                var source=frame.Actors.FirstOrDefault(o=>o.Id==actor.GameObjectId && o.Oid==0x4B19);
                if (source==null) continue;
                foreach(var first in actor.Tethers.Values.Where(e=>e.Id==371))
                {
                    var pivot=will.Actors.FirstOrDefault(o=>o.IsAlive && o.BaseId==0x4B1E && o.GameObjectId==first.TargetGameObjectId);
                    var terminal=pivot?.Tethers.Values.FirstOrDefault(e=>e.Id==371);
                    if (terminal==null) continue;
                    var p=terminal.TargetGameObjectId==me.GameObjectId ? me : ally;
                    var wheel=SwordLiveHintEvaluator.ReadWheel(p.Statuses);
                    if (!wheel.Readable || wheel.Conflict || !Conflict(wheel.Wheel,source.Pos)) continue;
                    target=p.GameObjectId;
                    previousHp=p.CurrentHp;
                    var cast=frame.Actors.FirstOrDefault(o=>o.Cast==48652 && o.Pos.DistanceTo(source.Pos)<1);
                    expected=now+(cast!=null && float.IsFinite(cast.Remaining) ? (long)(1000*Math.Clamp(cast.Remaining,0,7)) : 6900)+500;
                }
                if (target==me.GameObjectId) break;
            }
        }
        if (!Active) return null;
        var patient=target==me.GameObjectId ? me : ally;
        bool dropped=patient.CurrentHp<previousHp;
        bool vuln=patient.Statuses?.Any(o=>o.Id==1789 && o.RemainingSeconds>57)==true;
        if (!AfterHit && (frame?.Events.Any(e=>e.Kind==0 && e.Id==46657)==true ||
            now>=expected-750 && (vuln || dropped && previousHp-patient.CurrentHp>patient.MaxHp/4)))
            impact=now;
        if (AfterHit && (dropped || vuln || now-impact>=500)) DamageSeen=true;
        previousHp=patient.CurrentHp;
        return patient;
    }

    public bool NeedCure(ObservedPlayer patient) => Active && patient.GameObjectId==target &&
        patient.CurrentHp<patient.MaxHp && (!AfterHit ? expected-last>850 : DamageSeen && !Recovered);

    public static IEnumerable<DefenseAction> Defenses(ObservedPlayer me,ObservedPlayer ally,bool self,bool rampart,bool near)
    {
        if (self && me.Job==19) yield return new(30,DefenseTarget.Self,"B2 神圣领域");
        if (!self && me.Job==31) yield return new(16889,DefenseTarget.Self,"B2 策动");
        foreach(var action in DuoDefense.Options(self?Incoming.Self:Incoming.Partner,me,ally,rampart,near))
            yield return action;
    }
}
