namespace DeepReadDuo.Core;

internal readonly record struct SkillPermit(uint Action, uint Adjusted, ulong Target)
{
    public bool Matches(uint id, ulong target) =>
        Action!=0 && (id==Action || id==Adjusted) && target==Target;
}

internal sealed class ActionExclusivity
{
    private long until;
    private SkillPermit queued;
    private long expires;
    public bool Active(long now) => now<Volatile.Read(ref until);
    public void Refresh(long now)
    {
        if (!Active(now)) queued=default;
        Volatile.Write(ref until,now+800);
    }
    public void Release()
    {
        Volatile.Write(ref until,0);
        queued=default;
    }
    public void Remember(SkillPermit permit,long now)
    {
        queued=permit;
        expires=now+1000;
    }
    public bool Allows(long now,uint id,ulong target,SkillPermit current,bool replay)
        => id<=8 || !Active(now) || current.Matches(id,target) ||
           (replay && now<expires && queued.Matches(id,target));
}
