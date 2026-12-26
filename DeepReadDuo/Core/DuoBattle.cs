namespace DeepReadDuo.Core;

public static class DuoBattle
{
    public const uint Cure=46939, Dart=46940, Rampart=46941, Shot=46942;
    public static bool Ready(ObservationSnapshot s,long now,bool pull)
    {
        if (now<s.CollectedAtMs || now-s.CollectedAtMs>200 || !s.ModuleActive || !s.Match.Matched ||
            s.Match.Profile is not {} b || s.ModuleType!=b.ModuleType || !string.IsNullOrEmpty(s.ReadError) ||
            !string.IsNullOrEmpty(s.IpcError) || !string.IsNullOrEmpty(s.TargetReadError) ||
            s.Target is not {IsAlive:true, GameObjectId:>0} t || t.BaseId!=b.Oid || !t.Position.Inside(b,-6) ||
            !s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot!=s.Party.LocalSlot.Value.Other() || s.Players.Count!=2 ||
            s.Players.Any(p=>!p.IsVisible || !p.IsAlive || p.CurrentHp==0 || p.MaxHp<p.CurrentHp ||
                p.GameObjectId==0 || p.GameObjectId==t.GameObjectId || !p.Position.Inside(b,pull?1:-6) ||
                (pull && (p.IsCasting || Hp(p)<.9)))) return false;
        var a=s.Players[0]; var c=s.Players[1];
        var other=a.IsLocal?c:a;
        return a.IsLocal!=c.IsLocal && a.GameObjectId!=c.GameObjectId && a.ContentId!=c.ContentId &&
            other.GameObjectId==s.Party.Partner?.GameObjectId && other.ContentId==s.Party.Partner.ContentId &&
            (!pull || t.IsTargetable);
    }

    public static double Hp(ObservedPlayer p)=>p.MaxHp==0?1:(double)p.CurrentHp/p.MaxHp;
    public static ObservedPlayer? Patient(ObservedPlayer me,ObservedPlayer ally)
    {
        var low=Hp(me)<=Hp(ally)?me:ally;
        return Hp(low)<=.65?low:null;
    }

    public static bool Shield(ObservedTarget t,ObservedPlayer me) =>
        Hp(me)<=.78 || t.IsCasting && (t.CastActionId is (uint)Encounters.Sea.AID.PiercingPlunge or (uint)Encounters.Sword.AID.SteelsbreathRelease or (uint)Encounters.Pari.AID.HeatBurst or (uint)Encounters.Pari.AID.ParisCurse or (uint)Encounters.Pari.AID.SpurningFlames or (uint)Encounters.Pari.AID.ScouringScorn or (uint)Encounters.Sword.AID.SteelsbreathReleaseArena ||
        (t.CastTargetGameObjectId==me.GameObjectId && t.CastActionId is (uint)Encounters.Pari.AID.FireOfVictory or (uint)Encounters.Sword.AID.StingOfTheScorpion or (uint)Encounters.Sea.AID._Spell_Hydrocannon));

    public static bool Allowed(uint id,CoreCandidateTarget kind,ulong target,ulong boss,ulong self) =>
        id!=0 && id is not (Cure or Rampart or Dart or Shot) && target!=0 &&
        (kind==CoreCandidateTarget.CurrentBoss && target==boss || kind==CoreCandidateTarget.LocalPlayer && target==self);

    public static Planar? Approach(Planar from,Planar to,float radius,bool ranged)
    {
        var d=from.DistanceTo(to);
        float reach=ranged?20:2.5f;
        if (!(radius>=0 && d>radius+reach)) return null;
        return Planar.From(to.Vector+(from.Vector-to.Vector)*((radius+reach-1)/d));
    }
}