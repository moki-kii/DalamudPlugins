using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    internal Func<IReadOnlyList<NorthThreat>>? Threats { get; set; }
    internal SouthTiming? Timing { get; set; }
    internal QuietWalk Quiet {get;}=new();
    private readonly NorthAvoidance avoidance=new();
    private Vector3? bypass, routeVia;
    private bool grizzlyBypass;
    private ulong guardTarget;
    public void ApproachGuard(Vector3 player,NorthThreat mob,long now)
    {
        StartProbe(mob.Position,player,now);
        if (Active) guardTarget=mob.Id;
    }
    private bool retreat,preciseDig,crossReturn;
    private const string SkipLabel="北兔放弃返程";
    private const string ShardLabel="岛内以太之光";
    public void SkipHome(Vector3 player,long now)=>Begin(new(0,Home),player,now,true,SkipLabel);
    internal bool HeadingToShard => Active && postLabel==ShardLabel;
    public void ToShard(Vector3 point,Vector3 player,long now,bool rushSouth=false)=>Begin(new(0,point),player,now,true,ShardLabel,rushSouth);

    private Vector3 NorthGoal(Location target)=>routeVia ?? target.World;

    private Vector3? SelectNorthVia(Location point,Vector3 player,bool isProbe,string? after)
    {
        if (player.Z>=0) return null;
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

    // Keep short moves separate from ordinary waypoints: reaching within the
    // usual 2.5y tolerance may still leave us inside the monster's contact ring.
    private readonly HashSet<Vector3> spaceSteps=[];
    private bool MakingSpace => bypass is { } point && spaceSteps.Contains(point);
    private Vector3? stepBlocker;
    private Vector3 stepOrigin;
    private long stepCooldown;

    private void QueueSpaceSteps(Vector3 player,Vector3 goal,NorthDanger? danger,
        IReadOnlyList<NorthThreat> threats,long now)
    {
        if (Fighting || retreat || guardTarget!=0 || threats.Any(t=>t.Pursuing)) return;
        var mob=danger is { } d ? threats.FirstOrDefault(t=>t.Id==d.Id) : default;
        var away=player-(danger?.Position ?? goal);
        away.Y=0;
        var distance=away.Length();
        if (danger!=null && (distance>mob.Contact+3f || (!mob.Hearing && waits==0))) return;
        if (now<stepCooldown && Locator.Horizontal(player-stepOrigin)<10f) return;
        if (distance<0.01f) { away=player-goal; away.Y=0; }
        if (away.LengthSquared()<0.0001f) return;
        away=Vector3.Normalize(away);
        var side=new Vector3(-away.Z,0,away.X);
        if (Vector3.Dot(side,goal-player)<0) side=-side;
        // Back away first. Only the short leg must be reachable at this point.
        var stride=Math.Clamp(mob.Contact+(mob.Detection==Sense.Sound ? 1.75f : 1.5f),4.5f,7f);
        foreach (var dir in new[]{away,side+away,away-side,side,-side})
        {
            var raw=player+Vector3.Normalize(dir)*stride;
            if (mesh.Project(raw) is not { } point || !float.IsFinite(point.LengthSquared()) ||
                Vector3.DistanceSquared(raw,point)>4 || Math.Abs(point.Y-player.Y)>1.8f ||
                Locator.Horizontal(point-player)<3.5f ||
                danger is { } block && Locator.Horizontal(point-block.Position)<Math.Max(distance+0.5f,mob.Contact+avoidance.Margin(mob)) ||
                danger is { } obstacle && RepeatedStep(player,point,obstacle.Position,now) ||
                FailedArea(point,now) || SeenPoint(attempted,point) || SeenPoint(badPolys,point) ||
                !avoidance.IsClear(player,[point],threats)) continue;
            attempted.Add(point);
            spaceSteps.Add(point);
            bypassQueue.Enqueue(point);
        }
        if (spaceSteps.Count>0) stepBlocker=danger?.Position;
    }

    // Only after a real step, try crossing the gap between two hearing mobs.
    // The projected point and the returned mesh path still pass the usual checks.
    private IEnumerable<Vector3> GapExits(Vector3 player,NorthThreat mob,IReadOnlyList<NorthThreat> threats,long now)
    {
        if (now>=stepCooldown || !avoidance.CanWalk || mob.Detection!=Sense.Sound ||
            stepBlocker is not { } old || Vector3.DistanceSquared(old,mob.Position)>9 ||
            Locator.Horizontal(player-stepOrigin)>10) yield break;
        foreach (var other in threats)
        {
            if (other.Id==mob.Id || other.Detection!=Sense.Sound || other.Pursuing ||
                Math.Abs(other.Position.Y-mob.Position.Y)>3) continue;
            var axis=other.Position-mob.Position;
            var width=Locator.Horizontal(axis);
            if (width>16 || width<2*(Math.Max(mob.Contact,other.Contact)+avoidance.DetourMargin)) continue;
            var mid=mob.Position+axis*0.5f;
            var normal=Heading(new(-axis.Z,0,axis.X));
            if (Vector3.Dot(normal,player-mid)>0) normal=-normal;
            yield return mid+normal*8;
        }
    }

    // Remember only actual blocked sections, not whole routes or entire mobs.
    private readonly List<(ulong Id,Vector3 Center,Vector3 Hit,long Until)> blockedSections=[];
    private bool RepeatSection(Vector3 player,List<Vector3> path,NorthDanger danger,long now)
    {
        if (danger.Id==0 || !hunt.Guided || Fighting || relocation) return false;
        var a=danger.Segment==0 ? player : path[danger.Segment-1];
        var hit=Vector3.Lerp(a,path[danger.Segment],danger.Along);
        blockedSections.RemoveAll(x=>now>=x.Until || x.Id==danger.Id && Vector3.DistanceSquared(x.Center,danger.Position)>9);
        if (blockedSections.Any(x=>x.Id==danger.Id && Vector3.DistanceSquared(x.Hit,hit)<16)) return true;
        if (blockedSections.Count>=32) blockedSections.RemoveAt(0);
        blockedSections.Add((danger.Id,danger.Position,hit,now+30000));
        return false;
    }

    private static IEnumerable<Vector3> WideFlanks(Vector3 player,Vector3 goal,NorthDanger danger)
    {
        var forward=Heading(danger.Position-player);
        var side=new Vector3(-forward.Z,0,forward.X);
        if (Vector3.Dot(side,goal-player)<0) side=-side;
        foreach (var extra in new[]{4f,8f,14f})
        {
            var offset=side*(danger.Radius+extra);
            yield return danger.Position+offset;
            yield return danger.Position-offset;
        }
    }

    private void StartBypass(Vector3 player,Vector3 point,long now)
    {
        bypass=point;
        if (MakingSpace) stepOrigin=player;
        RouteLeg(player,point,Leg.Direct,now);
        if (!Active) return;
        Status=MakingSpace ? $"北区近身换位 · 障碍 {stepBlocker?.ToString() ?? "地形"} · 从 {player} 到 {point}"
            : $"北兔地面绕行，正在规划第 {bypasses} 个绕行点。";
    }

    private void ResetBypass()
    {
        corridor=null;
        hiveCompared=grizzlyBypass=false;
        precaution=exitingZone=false;
        heldPath=null;
        Quiet.Release();
        avoidance.CanWalk=false;
        guardTarget=0;
        fixedExit=forceExit=retreat=false;
        emergencyRetreat=crossReturn=false;
        ignoreReturnThreats=false;
        trail.Clear();
        failedRoutes.Clear();
        recoveryAfter=0;
        previewFirst=null;
        previewBend=false;
        stepBlocker=null;
        stepHistory.Clear();
        blockedSections.Clear();
        dragonRetry=stepCooldown=0;
        spaceSteps.Clear();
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

    // A pursuer already has aggro. During Silicify, leaving the circle
    // also takes precedence over avoiding unengaged overworld mobs.
    private IReadOnlyList<NorthThreat> RouteThreats(Vector3 player,long now)
    {
        if (North && Fighting && dodgingSilica) return [];
        var threats=Threats?.Invoke() ?? [];
        if (North && Fighting) return threats.Where(t=>!t.Pursuing).ToArray();
        if (guardTarget!=0) return threats.Where(t=>t.Id!=guardTarget).ToArray();
        return !retreat && hunt.Guided ? ApplyTurns(player,threats,now) : threats;
    }

    private bool AcceptPartialBypass(Vector3 player, List<Vector3>? path, Vector3 requested,long now)
    {
        if (bypass==null || DragonPass || MakingSpace || path is not { Count: >0 } || Arrived(path[^1], requested)) return false;
        if (Math.Abs(path[^1].Y-requested.Y)>3f || Locator.Horizontal(path[^1]-player)<2.5f) return false;
        if (Fighting && !FateBoundary.SafePath(player, path, true)) return false;
        if (!ignoreReturnThreats && Threats!=null)
        {
            var threats=RouteThreats(player,now);
            avoidance.CanWalk=!Fighting && !retreat && Quiet.Prepare(player, threats);
            if (!avoidance.IsClear(player, path, threats)) return false;
        }
        if (!SeenPoint(badPolys, requested)) badPolys.Add(requested);
        bypass=path[^1];
        return true;
    }

    private void FailBypass(Vector3 player, Location target, long now)
    {
        previewFirst=null;
        if (DragonPass) dragonRetry=now+12000;
        if (bypass is { } failed && !SeenPoint(badPolys, failed)) badPolys.Add(failed);
        bypass=null;
        while (bypassQueue.TryDequeue(out var next))
        {
            if (FailedArea(next,now) || SeenPoint(badPolys, next) || Arrived(player, next)) continue;
            StartBypass(player,next,now);
            return;
        }
        RetryNorth(player, now);
    }

    private bool NorthStep(Vector3 player,Location target,long now)
    {
        if (player.Z>=0)
        {
            Quiet.Release();
            if (bypass==null && routeVia==null && retryNorthAt==0 && heldPath==null) return false;
        }
        if (heldPath!=null)
        {
            if (NorthZone.Blocked(player,heldPath,Zones?.Invoke() ?? [])) return true;
            heldPath=null;
            RouteLeg(player,LegDestination(target),leg,now);
            return true;
        }
        if (retryNorthAt!=0)
        {
            if (now<retryNorthAt) return true;
            retryNorthAt=0;
            started=now;
            RouteLeg(player,NorthGoal(target),Leg.Direct,now);
            return true;
        }
        if (bypass is { } via && pending==null && Arrived(player,via) &&
            (!MakingSpace || Locator.Horizontal(player-via)<=1.5f) &&
            (!grizzlyBypass || Locator.Horizontal(player-via)<=1f || mesh.Waypoints().Count==0))
        {
            if (!ReleaseLeg()) return true;
            var stepped=MakingSpace;
            grizzlyBypass=false;
            spaceSteps.Clear();
            bypass=null;
            bypassQueue.Clear();
            attempted.Clear();
            if (Locator.Horizontal(player-lastBlockedAt)>=5f)
            {
                waits=0;
                badPolys.Clear();
                lastBlockedAt=player;
            }
            if (stepped)
            {
                badPolys.Add(stepOrigin);
                if (stepBlocker is { } blocker)
                    stepHistory.Add((stepOrigin,blocker,Heading(player-stepOrigin),now+45000));
                stepCooldown=now+12000;
            }
            RouteLeg(player,NorthGoal(target),Leg.Direct,now);
            return true;
        }
        if (bypass==null && routeVia is { } stage && pending==null && Arrived(player,stage))
        {
            if (!ReleaseLeg()) return true;
            routeVia=CampDeparture(player,target.World,postLabel);
            bypassQueue.Clear();
            attempted.Clear();
            badPolys.Clear();
            waits=0;
            RouteLeg(player,NorthGoal(target),Leg.Direct,now);
            return true;
        }
        return false;
    }

    private void RetryCrossing(Vector3 player,Location target,long now)
    {
        retryAfter=null;
        if (bypass!=null) { FailBypass(player,target,now); return; }
        if (routeVia!=null)
        {
            routeVia=null;
            RouteLeg(player,target.World,Leg.Direct,now);
            return;
        }

        // A disconnected direct route may have no monster-generated alternatives.
        // Try a short forward step on either side, then request the original goal.
        var forward=target.World-player;
        forward.Y=0;
        var distance=forward.Length();
        if (distance>6 && bypasses<24)
        {
            forward/=distance;
            var side=new Vector3(-forward.Z,0,forward.X);
            var stride=Math.Min(distance*0.5f,10f);
            var threats=player.Z<0 && !ignoreReturnThreats ? Threats?.Invoke() : null;
            foreach (var offset in new[]{ 0.7f,-0.7f,1.2f,-1.2f })
            {
                var raw=player+(forward+offset*side)*stride;
                if (mesh.Project(raw) is not { } via || !float.IsFinite(via.LengthSquared()) ||
                    Vector3.DistanceSquared(raw,via)>16 || Arrived(player,via) ||
                    Locator.Horizontal(target.World-via)>=distance ||
                    FailedArea(via,now) || SeenPoint(badPolys,via) || SeenPoint(attempted,via) ||
                    threats!=null && !avoidance.IsClear(player,[via],threats)) continue;
                attempted.Add(via);
                bypassQueue.Enqueue(via);
            }
            if (player.Z<0 && (bypassQueue.Count==0 || waits>0))
                QueueSpaceSteps(player,target.World,null,threats ?? [],now);
            if (bypassQueue.Count>0) bypasses++;
        }
        FailBypass(player,target,now);
    }

    private void RetryNorth(Vector3 player, long now)
    {
        grizzlyBypass=false;
        bypass=null;
        spaceSteps.Clear();
        bypassQueue.Clear();
        attempted.Clear();
        bypasses=0;
        if (lastBlockedAt==default || Locator.Horizontal(player-lastBlockedAt)>=5f)
        {
            waits=0;
            lastBlockedAt=player;
        }
        var limit=Fighting ? 6 : 30;
        if (crossReturn)
        {
            // Remain cancellable while the safe corridor is blocked. Reconsider
            // failed projections periodically in case the obstruction has moved.
            waits++;
            if (waits%6==0) badPolys.Clear();
            retryNorthAt=now+(waits>=6 ? 5000 : 2000);
            Status=$"跨区返程受阻，等待重新规划（第 {waits} 次）。";
            return;
        }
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
        if (North && hunt.Guided && Zones!=null && NorthZone.BlockingZone(player,path,Zones()) is { } zone)
        {
            LogZone("范围拦路",zone,player,now);
            if (exitingZone) { Stop("闪避路线受阻，重新选点。"); return true; }
            var remaining=new List<Vector3>(path);
            if (ReleaseLeg())
            {
                heldPath=remaining;
                Status="前方有野怪范围攻击，等待安全后继续。";
            }
            return true;
        }
        if (exitingZone)
        {
            if (!precaution) return false;
            avoidance.CanWalk=false;
            if (avoidance.IsClear(player,path,RouteThreats(player,now))) return false;
            Stop("预防转身的路线受阻。");
            return true;
        }
        if (endpoint!=null && now>=scanAt && ConsiderCorridor(player,path,now,false)) return true;
        if (postLabel==RunoutLabel || ignoreReturnThreats || player.Z>=0 || Threats==null || Defending || endpoint!=null && now<scanAt) return false;
        scanAt=now+150;
        var threats=RouteThreats(player,now);
        avoidance.CanWalk=!Fighting && !retreat && Quiet.Prepare(player,threats);
        if (retreat)
        {
            threats=RunoutThreats(threats);
            var ok = fixedExit ? FixedExitClear(player,path,threats,endpoint!=null) :
                endpoint == null ? EscapePath(player, path, threats) : EscapeStillSafe(player, path, threats);
            if (ok) return false;
            if (endpoint == null) RecordRetreatFailure(player, LegDestination(target));
            Stop("撤离路径不安全，等待重新判断。");
            return true;
        }
        if (avoidance.FirstBlocked(player,path,threats) is not { } danger) return false;
        var blocker=threats.FirstOrDefault(t=>t.Id==danger.Id);
        var repeated=RepeatSection(player,path,danger,now);
        if (repeated && bypass!=null && !DragonPass && !MakingSpace)
        {
            if (ReleaseLeg()) FailBypass(player,target,now);
            return true;
        }
        if (danger.Id!=0) LogAvoid("路线避让",blocker,player,now);
        if (!ReleaseLeg()) return true;
        if (MakingSpace || DragonPass)
        {
            FailBypass(player,target,now);
            return true;
        }
        if (!relocation && bypasses<24)
        {
            var goal=NorthGoal(target);
            bypassQueue.Clear();
            spaceSteps.Clear();
            QueueDragonPass(player,target,danger,threats,now);
            QueueSpaceSteps(player,goal,danger,threats,now);
            var alternatives=GapExits(player,blocker,threats,now);
            if (repeated && Locator.Horizontal(goal-danger.Position)>danger.Radius+0.05f)
            {
                LogAvoid("重复受阻，扩大绕行",blocker,player,now);
                alternatives=alternatives.Concat(WideFlanks(player,goal,danger));
            }
            foreach (var raw in alternatives.Concat(avoidance.BypassPoints(player,goal,danger,threats)))
            {
                if (SeenPoint(attempted, raw) || SeenPoint(badPolys, raw)) continue;
                if (mesh.Project(raw) is not { } via || !float.IsFinite(via.LengthSquared()) ||
                    Vector3.DistanceSquared(raw,via)>16 || Arrived(player,via) ||
                    RepeatedStep(player,via,danger.Position,now) ||
                    FailedArea(via,now) || SeenPoint(attempted, via) || SeenPoint(badPolys, via) ||
                    Fighting && !FateBoundary.Inside(via,FateBoundary.Warning,true) ||
                    !avoidance.IsClear(player,[via],threats)) continue;
                attempted.Add(via);
                if (Vector3.DistanceSquared(raw, via)>=1f) attempted.Add(raw);
                bypassQueue.Enqueue(via);
            }
            // On a curved path where the blocking mob is far ahead, advance along
            // the already-verified clear prefix before attempting a local bypass.
            if (!repeated && danger.Segment>0 &&
                (Locator.Horizontal(goal-danger.Position)>danger.Radius+0.05f ||
                 threats.Any(t=>t.Id==danger.Id && t.Detection==Sense.Sight)))
            {
                for (int i=danger.Segment-1;i>=0;i--)
                {
                    var stage=path[i];
                    if (Locator.Horizontal(stage-player)<4f || Arrived(player,stage)) continue;
                    if (FailedArea(stage,now) || SeenPoint(attempted, stage) || SeenPoint(badPolys, stage)) continue;
                    if (Fighting && !FateBoundary.Inside(stage,FateBoundary.Warning,true)) continue;
                    if (!avoidance.IsClear(stage,[stage],threats)) continue;
                    attempted.Add(stage);
                    bypassQueue.Enqueue(stage);
                    break;
                }
            }
            if (bypassQueue.TryDequeue(out var first))
            {
                // The usual 2.5y arrival tolerance cuts the corner and can send
                // the next path straight back into the same bear's sight cone.
                grizzlyBypass=blocker.Grizzly;
                bypasses++;
                StartBypass(player,first,now);
                return true;
            }
        }
        RetryNorth(player, now);
        return true;
    }
}
