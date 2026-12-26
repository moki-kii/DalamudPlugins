namespace DeepReadDuo.Core;

// 水墙首发有读条，后续只有命中。按命中所在位置匹配两列，逐列修正推进，不假定两列同帧。
public sealed class CurrentWaves
{
    private sealed record Lane(SceneActor Source,Planar Next,int Left,long Due);
    private readonly Dictionary<ulong,Lane> lanes = new();
    private long last;
    private ulong bossId;
    public void Reset() { lanes.Clear(); last=0; }
    public ArenaFrame Update(ObservationSnapshot s,ArenaFrame frame)
    {
        long now=s.CollectedAtMs;
        if (s.Match.Profile?.Key!=BossKey.Darya || !s.Party.Ready || s.Target==null)
        { Reset(); return frame; }
        if(now<last || now-last>800 || bossId!=s.Target.GameObjectId) Reset();
        last=now; bossId=s.Target.GameObjectId;
        foreach (var o in frame.Actors)
            if (o.Cast==45824 && float.IsFinite(o.Remaining))
                lanes[o.Id]=new(o,o.Pos,5,now+(long)(1000*o.Remaining));
        foreach (var e in frame.Events)
        {
            if(e.Kind!=0 || e.Id is not (45824 or 45825)) continue;
            var match=lanes.Values.OrderBy(l=>l.Next.DistanceTo(e.Pos)).FirstOrDefault();
            if(match==null || match.Next.DistanceTo(e.Pos)>3) continue;
            if(match.Left==1) {lanes.Remove(match.Source.Id); continue;}
            var next=new Planar(e.Pos.X+8*MathF.Sin(match.Source.Angle),e.Pos.Z+8*MathF.Cos(match.Source.Angle));
            lanes[match.Source.Id]=match with {Next=next,Left=match.Left-1,Due=now+2100};
        }
        if (lanes.Count==0) return frame;
        var output=frame.Actors.ToList();
        foreach (var l in lanes.Values.ToArray())
        {
            if(now>l.Due+450) {lanes.Remove(l.Source.Id);continue;}
            if(l.Left==5) continue;
            output.Add(l.Source with { Cast=45825,Pos=l.Next,Ground=l.Next,Remaining=Math.Max(0,(l.Due-now)/1000f) });
        }
        return new(output,frame.Events);
    }
}
