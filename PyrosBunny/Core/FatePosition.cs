using System.Numerics;

namespace PyrosBunny.Core;

internal sealed class FatePosition(Random rng,Hunt? hunt=null)
{
    private bool North=>hunt?.North==true;
    private Vector3? point;
    private long until,nextSpread;

    public void Reset() => point=null;

    // Avoid players on this floor. Local player is excluded by the live adapter.
    private static float Space(Vector3 p,IReadOnlyList<FateUnit> units)
    {
        var clearance=5f;
        foreach (var unit in units)
            if (unit.Player && Math.Abs(unit.Position.Y-p.Y)<=3)
                clearance=Math.Min(clearance,Locator.Horizontal(p-unit.Position));
        return clearance;
    }

    public static bool Crowded(Vector3 p,IReadOnlyList<FateUnit> units)=>Space(p,units)<1.6f;

    public Vector3? Destination(FateUnit enemy,Vector3 player,float reach,long now,
        Func<Vector3,Vector3?> ground,IReadOnlyList<FateUnit> units,AreaShape? keepArea=null)
    {
        var max=reach+enemy.Radius;
        var inRange=Vector3.Distance(player,enemy.Position)<=max;
        if (point.HasValue && (now>until || Vector3.Distance(point.Value,enemy.Position)>max))
            point=null;
        if (point is { } cached)
        {
            if (!Navigation.Arrived(player,cached)) return cached;
            point=null;
            if (inRange) return null;
            return enemy.Position;
        }

        // Only sidestep an actual overlap. Never oscillate to chase slightly more space.
        if (inRange)
        {
            if (now<nextSpread || !Crowded(player,units)) return null;
            nextSpread=now+8000;
        }
        if (!inRange && keepArea.HasValue) return null;
        var angle0=rng.NextSingle()*MathF.Tau;
        var keepHits=keepArea?.Best(player,enemy,units).Hits??0;
        float best=float.NegativeInfinity;
        for (int i=0;i<10;i++)
        {
            var angle=angle0+i*MathF.Tau/10;
            var axis=new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));
            var candidate=inRange && reach>=8
                ? player+axis*(4+rng.NextSingle()*2)
                : enemy.Position+axis*(enemy.Radius+reach*(0.35f+0.6f*rng.NextSingle()));
            if (ground(candidate) is not { } p || !FateBoundary.Inside(p,FateBoundary.Normal,North)) continue;
            var actual=Vector3.Distance(p,enemy.Position);
            var walk=Vector3.Distance(player,p);
            if (actual<enemy.Radius || actual>max || walk<3 || inRange && walk>8) continue;
            var clearance=Space(p,units);
            if (inRange && (clearance<2.6f || keepArea is { } shape && shape.Best(p,enemy,units).Hits<keepHits)) continue;
            var score=clearance-0.035f*walk-0.012f*FateBoundary.Radius(p,North)+rng.NextSingle()*1.3f;
            if (score>best) { best=score; point=p; }
        }
        if (point.HasValue) { until=now+6500; nextSpread=now+8000; }
        return point ?? (inRange ? null : enemy.Position);
    }

    public Vector3 Search(IReadOnlyList<FateUnit> units,Func<Vector3,Vector3?> ground)
    {
        var angle=rng.NextSingle()*MathF.Tau;
        var best=(hunt?.Center ?? Hunt.SouthSpawn);
        var space=-1f;
        for (int i=0;i<6;i++)
        {
            angle+=MathF.Tau/6;
            var test=(hunt?.Center ?? Hunt.SouthSpawn)+new Vector3(MathF.Cos(angle),0,MathF.Sin(angle))*(4+rng.NextSingle()*5);
            if (ground(test) is not { } p || FateBoundary.Radius(p,North)>10) continue;
            var available=Space(p,units);
            if (available>space) { space=available; best=p; }
            if (available>=5) break;
        }
        return best;
    }
}
