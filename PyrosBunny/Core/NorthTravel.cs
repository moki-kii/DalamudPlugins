using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    internal Func<IReadOnlyList<NorthThreat>>? Threats { get; set; }
    internal SouthTiming? Timing { get; set; }
    internal QuietWalk Quiet {get;}=new();
    private readonly NorthAvoidance avoidance=new();
    private Vector3? bypass, routeVia;
    private ulong guardTarget;
    public void ApproachGuard(Vector3 player,NorthThreat mob,long now)
    {
        StartProbe(mob.Position,player,now);
        if (Active) guardTarget=mob.Id;
    }
    private bool retreat,preciseDig;
    private const string SkipLabel="北兔放弃返程";
    private const string ShardLabel="岛内以太之光";
    public void SkipHome(Vector3 player,long now)=>Begin(new(0,Home),player,now,true,SkipLabel);
    internal bool HeadingToShard => Active && postLabel==ShardLabel;
    public void ToShard(Vector3 point,Vector3 player,long now)=>Begin(new(0,point),player,now,true,ShardLabel);

    private Vector3 NorthGoal(Location target)=>routeVia ?? target.World;

    private Vector3? SelectNorthVia(Location point,Vector3 player,bool isProbe,string? after)
    {
        if (!North) return null;
        Vector3? raw=!isProbe && after==null ? NorthRoutePlan.OutboundWaypoint(player,point)
            : after is "南兔刷新点" or SkipLabel ? NorthRoutePlan.ReturnWaypoint(player)
            : null;
        if (raw is not { } via) return null;
        if (mesh.Project(via) is { } floor && float.IsFinite(floor.LengthSquared()) &&
            Vector3.DistanceSquared(via,floor)<=16f)
            via=floor;
        return Arrived(player,via) ? null : via;
    }

    public void DigFrom(Vector3 player,Vector3 point,long now)
    {
        if (Active || !North) return;
        preciseDig=true;
        Begin(new(0,point),player,now,true);
        if (!Active) preciseDig=false;
    }

    internal bool WaitingOnThreat=>retryNorthAt!=0;
    private long retryNorthAt, scanAt;
    private int bypasses, waits;
    private Vector3 lastBlockedAt;
    private readonly List<Vector3> attempted=[];
    private readonly List<Vector3> badPolys=[];
    private readonly Queue<Vector3> bypassQueue=new();

    private void ResetBypass()
    {
        Quiet.Release();
        avoidance.CanWalk=false;
        guardTarget=0;
        retreat=false;
        bypass=null;
        routeVia=null;
        retryNorthAt=scanAt=bypasses=waits=0;
        lastBlockedAt=default;
        attempted.Clear();
        badPolys.Clear();
        bypassQueue.Clear();
    }

    private bool SeenPoint(List<Vector3> list, Vector3 point) =>
        list.Any(p => Vector3.DistanceSquared(point, p) < 4);

    private bool AcceptPartialBypass(Vector3 player, List<Vector3>? path, Vector3 requested)
    {
        if (bypass==null || (!North && player.Z>=0) || path is not { Count: >0 } || Arrived(path[^1], requested)) return false;
        if (Math.Abs(path[^1].Y-requested.Y)>3f || Locator.Horizontal(path[^1]-player)<2.5f) return false;
        if (Fighting && !FateBoundary.SafePath(player, path, true)) return false;
        if (Threats!=null)
        {
            var threats=Threats();
            if (guardTarget!=0) threats=threats.Where(t=>t.Id!=guardTarget).ToArray();
            avoidance.CanWalk=!Fighting && !retreat && Quiet.Prepare(player, threats);
            if (!avoidance.IsClear(player, path, threats)) return false;
        }
        if (!SeenPoint(badPolys, requested)) badPolys.Add(requested);
        bypass=path[^1];
        return true;
    }

    private void FailBypass(Vector3 player, Location target, long now)
    {
        if (bypass is { } failed && !SeenPoint(badPolys, failed)) badPolys.Add(failed);
        bypass=null;
        while (bypassQueue.TryDequeue(out var next))
        {
            if (SeenPoint(badPolys, next) || Arrived(player, next)) continue;
            bypass=next;
            RouteLeg(player, next, Leg.Direct, now);
            if (Active) Status=$"北兔地面绕行，切换备选绕行点（第 {bypasses} 段）。";
            return;
        }
        RetryNorth(player, now);
    }

    private bool NorthStep(Vector3 player,Location target,long now)
    {
        if (!North && player.Z>=0 && bypass==null && routeVia==null && retryNorthAt==0) return false;
        if (retryNorthAt!=0)
        {
            if (now<retryNorthAt) return true;
            retryNorthAt=0;
            started=now;
            RouteLeg(player,NorthGoal(target),Leg.Direct,now);
            return true;
        }
        if (bypass is { } via && pending==null && Arrived(player,via))
        {
            if (!ReleaseLeg()) return true;
            bypass=null;
            bypassQueue.Clear();
            attempted.Clear();
            if (Locator.Horizontal(player-lastBlockedAt)>=5f)
            {
                waits=0;
                badPolys.Clear();
                lastBlockedAt=player;
            }
            RouteLeg(player,NorthGoal(target),Leg.Direct,now);
            return true;
        }
        if (bypass==null && routeVia is { } stage && pending==null && Arrived(player,stage))
        {
            if (!ReleaseLeg()) return true;
            routeVia=null;
            bypassQueue.Clear();
            attempted.Clear();
            badPolys.Clear();
            waits=0;
            RouteLeg(player,target.World,Leg.Direct,now);
            return true;
        }
        return false;
    }

    private void RetryNorth(Vector3 player, long now)
    {
        bypass=null;
        bypassQueue.Clear();
        attempted.Clear();
        bypasses=0;
        if (lastBlockedAt==default || Locator.Horizontal(player-lastBlockedAt)>=5f)
        {
            waits=0;
            lastBlockedAt=player;
        }
        if (!Fighting && postLabel==null && Timing?.Due!=null)
        {
            var buffer=Timing.ReturnBufferSeconds(player, now, true) ?? 0;
            if (buffer<=0)
            {
                NoRoute=true;
                Stop("已到北兔返程截止时间，放弃当前路线。");
                return;
            }
            retryNorthAt=now+2000;
            Status=$"北兔路线被阻挡，持续重算等待让路（距返程截止约 {buffer} 秒）。";
            return;
        }
        var limit=Fighting ? 6 : 15;
        if (++waits>limit)
        {
            NoRoute=true;
            Stop("北兔路线持续被阻挡，未找到安全绕行路线。");
            return;
        }
        retryNorthAt=now+(Fighting ? 500 : 2000);
        Status=Fighting ? "北兔路线被阻挡，等待野怪移动后重新规划。"
            : $"北兔路线被阻挡，等待野怪让路（{waits}/{limit}）。";
    }

    // Check the actual IPC polyline before moving, then the remaining waypoints
    // while running. The final target stays unchanged across intermediate legs.
    private bool CheckThreats(Vector3 player,List<Vector3> path,Location target,long now)
    {
        if ((!North && player.Z>=0) || Threats==null || Defending || endpoint!=null && now<scanAt) return false;
        scanAt=now+150;
        var threats=Threats();
        if (guardTarget!=0) threats=threats.Where(t=>t.Id!=guardTarget).ToArray();
        avoidance.CanWalk=!Fighting && !retreat && Quiet.Prepare(player,threats);
        if (retreat)
        {
            if (EscapePath(player,path,threats)) return false;
            Stop("撤离路径不安全，等待重新判断。");
            return true;
        }
        if (avoidance.FirstBlocked(player,path,threats) is not { } danger) return false;
        if (!ReleaseLeg()) return true;
        if (!relocation && bypasses<24)
        {
            var goal=NorthGoal(target);
            bypassQueue.Clear();
            foreach (var raw in avoidance.BypassPoints(player,goal,danger,threats))
            {
                if (SeenPoint(attempted, raw) || SeenPoint(badPolys, raw)) continue;
                if (mesh.Project(raw) is not { } via || !float.IsFinite(via.LengthSquared()) ||
                    Vector3.DistanceSquared(raw,via)>16 || Arrived(player,via) ||
                    SeenPoint(attempted, via) || SeenPoint(badPolys, via) ||
                    Fighting && !FateBoundary.Inside(via,FateBoundary.Warning,true) ||
                    !avoidance.IsClear(player,[via],threats)) continue;
                attempted.Add(via);
                if (Vector3.DistanceSquared(raw, via)>=1f) attempted.Add(raw);
                bypassQueue.Enqueue(via);
            }
            // On a curved path where the blocking mob is far ahead, advance along
            // the already-verified clear prefix before attempting a local bypass.
            if (danger.Segment>0 &&
                (Locator.Horizontal(goal-danger.Position)>danger.Radius+0.05f ||
                 threats.Any(t=>t.Id==danger.Id && t.Detection==Sense.Sight)))
            {
                for (int i=danger.Segment-1;i>=0;i--)
                {
                    var stage=path[i];
                    if (Locator.Horizontal(stage-player)<4f || Arrived(player,stage)) continue;
                    if (SeenPoint(attempted, stage) || SeenPoint(badPolys, stage)) continue;
                    if (Fighting && !FateBoundary.Inside(stage,FateBoundary.Warning,true)) continue;
                    if (!avoidance.IsClear(stage,[stage],threats)) continue;
                    attempted.Add(stage);
                    bypassQueue.Enqueue(stage);
                    break;
                }
            }
            if (bypassQueue.TryDequeue(out var first))
            {
                bypass=first;
                bypasses++;
                RouteLeg(player,first,Leg.Direct,now);
                if (Active) Status=$"北兔地面绕行，正在规划第 {bypasses} 个绕行点。";
                return true;
            }
        }
        RetryNorth(player, now);
        return true;
    }
}
