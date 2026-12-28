namespace DeepReadDuo.Core;

// Renew only from a current, validated local encounter. Never retain a native object reference.
internal sealed class EncounterControl
{
    private long until;
    private nint allowed;
    public bool Active(long now)=>now<Volatile.Read(ref until);
    public bool Allows(nint target,long now)=>target==0 || !Active(now) || target==Volatile.Read(ref allowed);
    public void Release()
    {
        Volatile.Write(ref until,0);
        Volatile.Write(ref allowed,0);
    }

    public void SyncRepair(long now,nint vendor)
    {
        Volatile.Write(ref allowed,vendor);
        Volatile.Write(ref until,now+350);
    }

    public bool Sync(ObservationSnapshot s,long now,bool enabled,bool fighting,bool pull,bool travel,nint boss)
    {
        bool continuing=Active(now);
        if (!enabled || travel || boss==0 || !DuoBattle.Ready(s,now,false) ||
            (!fighting && (!pull || !(DuoBattle.Ready(s,now,true) ||
                continuing && s.Target!.IsTargetable && s.Players.Any(p=>p.IsCasting) &&
                s.Players.All(p=>p.Position.Inside(s.Match.Profile!,1) && DuoBattle.Hp(p)>=.9)))))
        {
            Release();
            return false;
        }
        Volatile.Write(ref allowed,s.Target!.IsTargetable ? boss : 0);
        Volatile.Write(ref until,now+350);
        return true;
    }

    public bool FilterWalk(long now,ref float left,ref float forward,ref float turn)
    {
        if (!Active(now)) return false;
        left=forward=turn=0;
        return true;
    }
}
