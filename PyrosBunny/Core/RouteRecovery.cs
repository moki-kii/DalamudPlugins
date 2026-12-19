using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    private bool ignoreReturnThreats;
    private readonly List<Vector3> trail=[];
    private readonly List<(Vector3 Start,Vector3 Goal,Vector3 End,long Time)> failedRoutes=[];
    private long recoveryAfter;

    // Sample actual motion, never unvisited points from the planned polyline.
    private void RememberPosition(Vector3 player)
    {
        if (player.Z>=0 && !crossReturn) return;
        if (trail.Count!=0 && Vector3.DistanceSquared(trail[^1],player)<4) return;
        if (trail.Count>=32) trail.RemoveAt(0);
        trail.Add(player);
    }

    // Only suppress intermediate candidates. A full path to the original goal
    // must remain usable even when the goal was previously unreachable.
    private bool FailedArea(Vector3 point,long now) =>
        failedRoutes.Exists(f=>now-f.Time<45000 && Vector3.DistanceSquared(f.Goal,point)<16);

    private bool RecoverPartial(Vector3 player,Vector3 goal,List<Vector3>? path,Location target,long now)
    {
        if (leg!=Leg.Direct || (player.Z>=0 && !crossReturn) || Fighting || retreat ||
            Defending || guardTarget!=0 || relocation || preciseDig ||
            path is not { Count:>0 } || Arrived(path[^1],goal)) return false;

        var end=path[^1];
        failedRoutes.RemoveAll(f=>now-f.Time>=45000);
        var repeated=failedRoutes.Exists(f=>Vector3.DistanceSquared(f.Start,player)<4 &&
            Vector3.DistanceSquared(f.Goal,goal)<4 && Vector3.DistanceSquared(f.End,end)<4);
        if (failedRoutes.Count>=64) failedRoutes.RemoveAt(0);
        failedRoutes.Add((player,goal,end,now));
        var cluster=failedRoutes.Count(f=>now-f.Time<=20000 && Vector3.DistanceSquared(f.Start,player)<=225)>=3;
        if (!repeated && !cluster) return false;

        if (now>=recoveryAfter && !MakingSpace)
        {
            var threats=player.Z<0 && !ignoreReturnThreats ? Threats?.Invoke() ?? [] : [];
            if (!threats.Any(t=>t.Pursuing))
            {
                var forward=goal-player;
                forward.Y=0;
                if (forward.LengthSquared()<0.01f) forward=Vector3.UnitZ;
                forward=Vector3.Normalize(forward);
                var side=new Vector3(-forward.Z,0,forward.X);
                IEnumerable<Vector3> Options()
                {
                    if (cluster)
                        for (int i=trail.Count-1;i>=0;i--)
                        {
                            var delta=trail[i]-player;
                            if (delta.LengthSquared() is >=64 and <=169 && Vector3.Dot(delta,forward)<0)
                                yield return trail[i];
                        }
                    var stride=cluster ? 10f : 6f;
                    foreach (var dir in new[]{side,-side,side-forward,-side-forward,-forward})
                        yield return player+Vector3.Normalize(dir)*stride;
                }
                foreach (var raw in Options())
                {
                    if (mesh.Project(raw) is not { } point || !float.IsFinite(point.LengthSquared()) ||
                        Vector3.DistanceSquared(raw,point)>4 || Math.Abs(point.Y-player.Y)>3 ||
                        FailedArea(point,now) || SeenPoint(badPolys,point) || SeenPoint(attempted,point) ||
                        !avoidance.IsClear(player,[point],threats)) continue;
                    recoveryAfter=now+6000;
                    bypassQueue.Clear();
                    spaceSteps.Clear();
                    attempted.Add(point);
                    spaceSteps.Add(point);
                    stepBlocker=null;
                    StartBypass(player,point,now);
                    return true;
                }
            }
        }
        // Never accept the same truncated segment twice, even during cooldown.
        if (bypass!=null) FailBypass(player,target,now);
        else if (crossReturn) RetryCrossing(player,target,now);
        else RetryNorth(player,now);
        return true;
    }
}
