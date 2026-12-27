namespace DeepReadDuo.Core;

// Both players drop three circles. Keep the whole set through the spread and return,
// even after the helpers disappear. Do not carry a previous pull into the next one.
public sealed class AquaBallTrail
{
    private readonly List<Planar> centers=new(6);
    private long last,expires,generation;
    private ulong boss;
    public void Reset() { centers.Clear(); last=expires=generation=0; boss=0; }
    public IReadOnlyList<Planar> Update(ObservationSnapshot s,ArenaFrame frame)
    {
        long now=s.CollectedAtMs;
        if(s.Match.Profile?.Key!=BossKey.Darya || s.Target is not {IsAlive:true} target)
        { Reset(); return centers; }
        if(now<last || now>=expires || generation!=s.SessionGeneration || boss!=target.GameObjectId)
            { centers.Clear(); expires=0; }
        last=now; generation=s.SessionGeneration; boss=target.GameObjectId;
        foreach(var o in frame.Actors)
        {
            if(o.Cast!=45835 || !o.Ground.Inside(BossCatalog.Darya,-1)) continue;
            if(!centers.Any(p=>p.DistanceTo(o.Ground)<.35f)) centers.Add(o.Ground);
            var remaining=float.IsFinite(o.Remaining)?Math.Clamp(o.Remaining,0,3):0;
            expires=Math.Max(expires,now+(long)MathF.Ceiling(remaining*1000)+1000);
        }
        return centers;
    }
}
