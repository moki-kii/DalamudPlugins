using System.Numerics;

namespace PyrosBunny.Core;

internal interface INavmesh
{
    Vector3? Project(Vector3 point);
    // A jump can land on a disconnected polygon. Ordinary paths still require reachable ground.
    Vector3? ProjectLanding(Vector3 point) => Project(point);
    bool Available { get; }
    bool Ready { get; }
    bool Busy { get; }
    bool MovementAllowed { get; }
    Task<List<Vector3>> Find(Vector3 from, Vector3 to, CancellationToken token);
    void Move(List<Vector3> path);
    List<Vector3> Waypoints();
    void Stop();
}

// All state changes and IPC calls happen on the framework thread. A path query
// cannot initiate movement itself, even if it completes after Stop or Dispose.
internal sealed partial class Navigation(Hunt hunt, INavmesh mesh, Func<bool>? jump = null,
    Func<bool>? jumpBlocked = null)
{
    private Task<List<Vector3>>? pending;
    private CancellationTokenSource? cancel;
    private Vector3 start;
    private Vector3 lastPosition;
    private Vector3? endpoint;
    private long started;
    private long lastMotion;
    private const float ProgressDistance = 1.5f;
    private const int StallJumpMs = 3000, LandingWaitMs = 1300;
    private Vector3? jumpOrigin;
    private long? retryAfter;
    private bool blocked;
    public Location? Target { get; private set; }
    public bool NoRoute { get; private set; }
    public bool Stalled { get; private set; }
    public bool IsMoving => endpoint != null && retryAfter == null && Active && leg is not (Leg.Cross or Leg.Descend);
    private string? postLabel;
    private bool probe;
    private string Label(Location point) => postLabel ?? (probe ? "测量点" : $"#{point.Number:00}");
    public bool Active => Target.HasValue;
    public bool Auto { get; private set; }
    public string Status { get; private set; } = "";
    public string Service { get; private set; } = "正在检查 vnavmesh";
    public bool CanAutoStart
    {
        get
        {
            try { return !Active && Unavailable()==null && !mesh.Busy; }
            catch (Exception) { return false; }
        }
    }
    private long nextProbe;

    public void SetAuto(bool enabled)
    {
        Auto = enabled;
        if (!enabled && Active) Stop();
    }

    public void Clear()
    {
        Stop("");
        jumpOrigin = null;
        nextProbe = 0;
    }

    public void Observe(Observation observation)
    {
        var result = hunt.Observe(observation);
        if (result == Result.Conflict)
        {
            Stop("测量冲突，已暂停寻路。");
            return;
        }
        if (result != Result.Accepted) return;
        var candidates = hunt.Locator.Candidates;
        if (Target is { } current && !candidates.Contains(current))
            Stop("原目标已排除。");
        if (Auto && !Active && candidates.Count == 1)
            Start(candidates[0], observation.Origin, observation.Milliseconds);
    }

    public void Go(Vector3 player, long now)
    {
        if (Active) return;
        if (hunt.Guided && hunt.Locator.Candidates.Count == 1)
            Start(hunt.Locator.Candidates[0], player, now);
        else Status = "尚未确定唯一候选，请继续测量或点选目标。";
    }

    public void Start(Location point, Vector3 player, long now) => Begin(point, player, now, false);

    private bool relocation;
    public void StartProbe(Vector3 point, Vector3 player, long now, bool relocate=false)
    {
        if (Active) return;
        Begin(new(0, point), player, now, true);
        relocation=relocate;
    }

    private static bool ShortRoute(Vector3 origin,List<Vector3> path,Vector3 requested)
    {
        if (Vector3.Distance(path[^1],requested)>1.5f) return false;
        var previous=origin;
        float length=0;
        foreach (var p in path)
        {
            length+=Vector3.Distance(previous,p);
            if (length>16 || Math.Abs(p.Y-origin.Y)>3) return false;
            previous=p;
        }
        return true;
    }

    public void ApproachChest(Vector3 point, Vector3 player, long now) =>
        Begin(new(0,point),player,now,true,"本轮宝箱");

    private bool ProbeRoute => probe && postLabel==null && leg==Leg.Direct;
    private const string DefenseLabel="出发前的敌怪";
    public bool Defending => Active && postLabel==DefenseLabel;
    public void Intercept(Vector3 point,Vector3 player,long now) =>
        Begin(new(0,point),player,now,true,DefenseLabel);

    public bool BoundaryBlocked {get; private set;}
    public bool Fighting => Active && postLabel=="南兔事件目标";
    private bool mechanic, dodgingSilica;
    public void Engage(Vector3 point, Vector3 player, long now,bool precise=false,bool dodgeSilica=false)
    {
        if (Active) return;
        mechanic=precise;
        Begin(new(0,point),player,now,true,"南兔事件目标");
        dodgingSilica=Active && North && dodgeSilica;
        if (!Active) mechanic=false;
    }

    public Vector3 Home { get; private set; }=hunt.Home;
    public bool North=>hunt.North;
    private bool yAxisTravel;
    public bool YAxisReplanPending { get; private set; }
    public bool ConsumeYAxisReplan()
    {
        var pending = YAxisReplanPending;
        YAxisReplanPending=false;
        return pending;
    }
    public bool YAxisTravel
    {
        get => yAxisTravel;
        set
        {
            if (yAxisTravel == value) return;
            if (!value && Active && yAxisDirect)
            {
                Stop("附近有玩家，已回到地面并恢复原有寻路。");
                YAxisReplanPending=true;
            }
            else if (value && Active && !yAxisDirect)
            {
                Stop("附近已无其他玩家，已启用 Y 轴偏移并切换为直线寻路。");
            }
            yAxisTravel = value;
            // Also flag a change while vnavmesh is between legs or momentarily
            // idle; the survey/loot state machine must replan from the current
            // position rather than finish the old strategy.
            YAxisReplanPending=true;
        }
    }
    private bool yAxisDirect;
    public bool YAxisDirectActive => yAxisDirect;
    public bool GroundReady => mesh.Available && mesh.Ready && mesh.MovementAllowed;
    public Vector3? CombatGround(Vector3 point)
    {
        if (mesh.Project(point) is not { } g || Vector3.DistanceSquared(g,point)>9 ||
            !FateBoundary.Inside(g,FateBoundary.Normal,hunt.North)) return null;
        return g;
    }

    public void ChooseHome(bool scatter)
    {
        Home=hunt.Home;
        if (!scatter) return;
        for (int i=0;i<6;i++)
        {
            var a=Random.Shared.NextSingle()*MathF.Tau;
            var p=hunt.Home+new Vector3(MathF.Cos(a),0,MathF.Sin(a))*Random.Shared.Next(7,19);
            if (mesh.Project(p) is { } g && Vector3.DistanceSquared(p,g)<16 &&
                Math.Abs(g.Y-hunt.Home.Y)<4 && Vector3.Distance(g,hunt.Home)<=20)
            { Home=g; break; }
        }
    }

    public void ReturnHome(Vector3 player, long now, bool rushSouth=false) =>
        Begin(new(0,Home),player,now,true,"南兔刷新点",rushSouth);

    private const string RunoutLabel="返程拉脱点";
    internal void ExtendReturn(Vector3 player,Vector3 direction,long now,int attempt)
    {
        var mobs=Threats?.Invoke() ?? [];
        var side=new Vector3(-direction.Z,0,direction.X);
        foreach(var distance in new[]{35f,20f,10f})
        {
            var options=avoidance.EmergencyRetreatPoints(player,distance,mobs);
            if (options.Count==0)
                options=[player+direction*distance,player+side*distance,player-side*distance];
            for(int i=0;i<options.Count;i++)
            {
                var raw=options[(i+attempt)%options.Count];
                if (mesh.Project(raw) is not { } point || !(Vector3.Distance(point,raw)<5) ||
                    !avoidance.EmergencyClear(player,[point],mobs)) continue;
                Begin(new(0,point),player,now,true,RunoutLabel);
                if (Active) return;
            }
        }
    }

    public void ToMixer(Vector3 player,long now) =>
        Begin(new(0,LogosRun.Mixer),player,now,true,"文理融合器");

    public void ToRepair(Vector3 player,long now) =>
        Begin(new(0,RepairTrip.Shop),player,now,true,"调查队修理工");

    private void Begin(Location point, Vector3 player, long now, bool isProbe, string? after = null, bool rushSouth=false, bool campDrop=false,bool zoneExit=false)
    {
        if (Active) return;
        ResetBypass();
        relocation=false;
        BoundaryBlocked = NoRoute = Stalled = bypassed = false;
        yAxisDirect = false;
        YAxisReplanPending = false;
        leg = Leg.Direct;
        postLabel = after;
        // The scheduler has already selected the destination region. Keep the
        // crossing alive even after the player reaches the other half of the map.
        crossReturn = after=="南兔刷新点" && (player.Z<0)!=(point.World.Z<0);
        ignoreReturnThreats=rushSouth && !hunt.North && after is "南兔刷新点" or ShardLabel;
        RememberPosition(player);
        probe = isProbe;
        bool valid = after==EscapeLabel ? North && hunt.Guided :
            after==ShardLabel ? hunt.Guided || hunt.State==HuntState.Waiting :
            after==SkipLabel ? North && (hunt.Guided || hunt.State==HuntState.Waiting) :
            after==DefenseLabel ? hunt.Guided && hunt.Warning==null :
            after != null ? hunt.State == HuntState.Waiting :
            hunt.Guided && (zoneExit || hunt.Locator.Samples.Count > 0) && hunt.Warning == null &&
            (probe || hunt.Locator.Candidates.Contains(point));
        if (!valid ||
            !float.IsFinite(point.World.LengthSquared()) ||
            (after is not (ShardLabel or RunoutLabel) && (hunt.North ? after is not ("文理融合器" or "调查队修理工" or MelderLabel) && point.World.Z>=0 : point.World.Z<=0)))
        { Status = "请先确认南兔状态并消除测量冲突。"; return; }
        if (blocked) { Status = "切换场景或角色无法移动。"; return; }
        if (AtDestination(player, point.World)) { Status = "已在目标附近，请使用胡萝卜。"; return; }
        try
        {
            if (Unavailable() is { } error) { Status = error; return; }
            if (mesh.Busy) { Status = "vnavmesh 正在执行其他任务，请稍后重试。"; return; }
            Target = point;
            start = player;
            started = now;
            // With the Y-axis offset active, use only ordinary vnavmesh travel to
            // the survey point or chest. The server no longer pulls nearby high-level mobs.
            if (YAxisTravel && hunt.North && ((after == null && hunt.Guided) || after == "本轮宝箱"))
            {
                yAxisDirect = true;
                routeVia = null;
                cancel = new();
                pending = mesh.Find(player, point.World, cancel.Token);
                Status = $"正在规划到{Label(point)}的地面路线…";
                return;
            }
            if (campDrop) { StartCampDrop(player,now); return; }
            // The destination region may already have switched while we are still on a southern ledge.
            if (after is ("南兔刷新点" or "调查队修理工" or MelderLabel or ShardLabel or SkipLabel) && BeginDescent(player,now)) return;
            if (!hunt.North && HomeRoute && NearSnow(player)) { BypassSnow(player,now); return; }
            if (IsNine(point))
            {
                if (OnNinth(player)) RouteLeg(player,point.World,Leg.Finish,now);
                else BeginLedge(player,now);
                return;
            }
            if (IsEighteen(point) && !OnEighteen(player))
            {
                RouteLeg(player,Step18,Leg.Step18,now);
                return;
            }
            routeVia = zoneExit ? null : CampDeparture(player,point.World,after) ?? SelectNorthVia(point, player, isProbe, after);
            cancel = new();
            pending = mesh.Find(player, routeVia ?? point.World, cancel.Token);
            Status = $"正在规划到{Label(point)}的地面路线…";
        }
        catch (Exception) { Stop("无法请求路线，请检查 vnavmesh。"); }
    }

    private string? Unavailable() =>
        !mesh.Available ? "vnavmesh 未启用或接口不兼容" :
        !mesh.Ready ? "vnavmesh 正在等待地图网格" :
        !mesh.MovementAllowed ? "vnavmesh 未允许移动" : null;

    private bool AtDestination(Vector3 player,Vector3 point) =>
        preciseDig || mechanic || postLabel=="南兔事件目标" && FateBoundary.Radius(point,hunt.North)>=74.9f
            ? Locator.Horizontal(player-point)<=0.5f && Math.Abs(player.Y-point.Y)<=3
            : Arrived(player,point);

    public static bool Arrived(Vector3 a, Vector3 b) =>
        Locator.Horizontal(a - b) <= 2.5f && Math.Abs(a.Y - b.Y) <= 3f;

    public void Tick(Vector3 player, bool unsafeToMove, long now, bool inCombat=false)
    {
        blocked = unsafeToMove;
        // Preserve the one-jump limit across automatic route restarts at the same obstacle.
        if (jumpOrigin is { } origin && Locator.Horizontal(player-origin)>=ProgressDistance)
        {
            jumpOrigin=null;
            retryAfter=null;
        }
        if (hunt.State == HuntState.Outside && !Active) return;
        try
        {
            if (now >= nextProbe)
            {
                nextProbe = now + 1500;
                Service = Unavailable() ?? "vnavmesh 已就绪";
            }
            if (Target is not { } target) return;
            if (postLabel==ShardLabel ? !hunt.Guided && hunt.State!=HuntState.Waiting :
                postLabel==SkipLabel ? !North || (!hunt.Guided && hunt.State!=HuntState.Waiting) :
                postLabel != null && postLabel!=EscapeLabel && !Defending ? hunt.State != HuntState.Waiting :
                !hunt.Guided || hunt.Warning != null || (!probe && !hunt.Locator.Candidates.Contains(target)))
            { Stop("目标已失效。"); return; }
            if (blocked) { Stop("角色状态改变，已停止寻路。"); return; }
            if (Unavailable() is { } error) { Stop(error); return; }
            if (leg==Leg.CampDrop && inCombat && !jumped && player.Y>755 && player.Z>355)
            { Stop("起跳前进战，取消高台下跳。"); return; }
            if (leg!=Leg.Direct && TickLedge(player,now)) return;
            if (AtDestination(player, target.World)) { Stop(postLabel == null ? "已到目标附近，请使用胡萝卜。" : $"已到达{postLabel}。"); return; }
            if (yAxisDirect && YAxisTravel && hunt.North && ((postLabel == null && hunt.Guided) || postLabel == "本轮宝箱") &&
                TickYAxisDirect(player, target, now)) return;
            if (endpoint!=null) RememberPosition(player);
            if (NorthStep(player,target,now)) return;
            if (corridor!=null && ContinueCorridor(player,now)) return;
            if (pending != null)
            {
                if (now - started > (retreat ? 2500 : 20000))
                {
                    if ((MakingSpace || DragonPass) && !mesh.Busy)
                    {
                        CancelQuery();
                        FailBypass(player,target,now);
                        return;
                    }
                    if (!crossReturn || !HomeRoute || mesh.Busy) { Stop("规划超时，请稍后重试。"); return; }
                    CancelQuery();
                    RetryCrossing(player,target,now);
                    return;
                }
                if (!pending.IsCompleted) return;
                if (pending.IsCanceled) { Stop("路线请求已取消。"); return; }
                if (pending.IsFaulted) _=pending.Exception;
                var path = pending.IsCompletedSuccessfully ? pending.Result : null;
                pending = null;
                cancel?.Dispose();
                cancel = null;
                if (Vector3.Distance(start, player) > (retreat ? 14f : 5f)) { Stop("起点已变化，请站定后重试。"); return; }
                if (mesh.Busy) { Stop("其他插件正在寻路，本次未出发。"); return; }
                if (path != null && path.Any(p => !float.IsFinite(p.LengthSquared())))
                { Stop("路线含无效坐标，已停止。"); return; }
                var compared=corridor!=null;
                corridor=null;
                var reviewed=previewFirst!=null;
                if (reviewed)
                {
                    path=FinishPreview(player,path,target,now);
                    if (path==null) return;
                }
                var requested = LegDestination(target);
                var gap = path is { Count: >0 } ? Vector3.Distance(path[^1],requested) : float.PositiveInfinity;
                // The IPC also returns paths that end on the last reachable polygon.
                // A survey stop must satisfy the same tolerance used on arrival.
                if (RecoverPartial(player,requested,path,target,now)) return;
                var partialNorth = AcceptPartialBypass(player, path, requested,now) ||
                    AcceptPartialRetreat(player, path, requested,now);
                if (path is not { Count: >0 } || (preciseDig || mechanic) && bypass==null && !AtDestination(path[^1],requested) ||
                    (player.Z<0 || North || crossReturn || bypass!=null) && !partialNorth && !Arrived(path[^1],requested) || (relocation || MakingSpace) && !ShortRoute(player,path,requested) ||
                    (!partialNorth && (ProbeRoute ? !Arrived(path[^1],requested) :
                        gap > (leg!=Leg.Direct ? 1.2f : IsEight(target) ? 2.5f : 5f))))
                {
                    if (bypass!=null) { FailBypass(player,target,now); return; }
                    if (routeVia!=null)
                    {
                        routeVia=null;
                        RouteLeg(player,target.World,Leg.Direct,now);
                        return;
                    }
                    if (crossReturn && HomeRoute) { RetryCrossing(player,target,now); return; }
                    if (retreat) RecordRetreatFailure(player, requested);
                    if (leg==Leg.Direct && IsEight(target))
                    {
                        RouteLeg(player,EightBase,Leg.Eight,now);
                        return;
                    }
                    NoRoute = leg==Leg.Direct;
                    Stop(leg==Leg.Direct ? "没有到达目标的完整路线，请手动接近。" : $"{LegName(target)}不可达，请手动接近。");
                    return;
                }
                if (leg is Leg.SnowWest or Leg.SnowNorth && !NearSnow(player) && CrossesSnow(player,path))
                {
                    Stop("绕行路线仍经过石沿，请检查网格。");
                    return;
                }
                if (!hunt.North && HomeRoute && CrossesSnow(player,path))
                {
                    BypassSnow(player,now);
                    return;
                }
                if (Fighting && !FateBoundary.SafePath(player,path,hunt.North))
                {
                    BoundaryBlocked=true;
                    Stop("追击路线超出南兔安全范围，取消移动。");
                    return;
                }
                if (postLabel==RunoutLabel && !avoidance.EmergencyClear(player,path,Threats?.Invoke() ?? []))
                { Stop("返程拉脱路线会撞回怪群，重新选点。"); return; }
                if (retreat && shortExit && !ShortRoute(player,path,requested))
                { Stop("撤离换位路径绕行过远，重新选点。"); return; }
                if (!compared && !reviewed && ConsiderCorridor(player,path,now,true)) return;
                if (CheckThreats(player,path,target,now)) return;
                if (!reviewed && StartPreview(path,now)) return;
                endpoint = path[^1];
                mesh.Move(path);
                lastPosition = player;
                lastMotion = now;
                Status = $"正在前往{LegName(target)}";
                return;
            }

            var current = mesh.Waypoints();
            if (current.Count == 0 || !Owns(current))
            {
                if (MakingSpace && current.Count==0 && !mesh.Busy)
                {
                    endpoint=null;
                    FailBypass(player,target,now);
                    return;
                }
                if (crossReturn && HomeRoute && current.Count==0 && !mesh.Busy)
                {
                    endpoint=null;
                    RetryCrossing(player,target,now);
                    return;
                }
                // Only recover a completed short probe, never an unrelated takeover.
                NoRoute = ProbeRoute && current.Count==0 && !mesh.Busy && endpoint is { } end &&
                          Arrived(player,end) && Vector3.Distance(player,target.World)<=5;
                endpoint = null;
                Stop(current.Count == 0 ? "路线已结束，请确认距离。" : "路线已由其他任务接管。");
                return;
            }
            if (CheckThreats(player,current,target,now)) return;
            // Vertical motion from an in-place jump is not progress along the route.
            if (Locator.Horizontal(player-lastPosition) >= ProgressDistance)
            { lastPosition = player; lastMotion = now; retryAfter=null; }
            if (!hunt.North && HomeRoute && !bypassed && now-lastMotion>2400 && NearSnow(player))
            {
                if (ReleaseLeg()) BypassSnow(player,now);
                return;
            }
            if (retreat && now-lastMotion>=1800)
            { Stop("拉脱路线停滞，切换撤离方向。"); return; }
            if (MakingSpace && now-lastMotion>=StallJumpMs)
            {
                if (ReleaseLeg()) FailBypass(player,target,now);
                return;
            }
            if (now - lastMotion > 10000 || now - started > 300000)
            {
                if (crossReturn && HomeRoute)
                {
                    if (ReleaseLeg()) RetryCrossing(player,target,now);
                    return;
                }
                Stalled = now - lastMotion > 10000;
                Stop("移动停滞或超时，请检查地形后重试。");
                return;
            }
            if (!retreat && !Quiet.Active && now-lastMotion>=StallJumpMs && RecoverStall(player,target,now)) return;
            var remaining = Locator.Horizontal((endpoint ?? target.World) - player);
            Status = (Quiet.Active ? "静步 · " : "") + $"前往{LegName(target)}  ·  直线 {remaining:F0} 码";
        }
        catch (Exception)
        {
            Service = "vnavmesh 接口暂不可用";
            if (Active) Stop(Service);
        }
    }

    // Straightforward vnavmesh travel used only while the north Y-axis offset is
    // active. Deliberately omits north detours, probes, threat scans and special legs.
    private bool TickYAxisDirect(Vector3 player, Location target, long now)
    {
        var requested = target.World;
        if (pending != null)
        {
            if (now - started > 20000) { Stop("规划超时，请稍后重试。"); return true; }
            if (!pending.IsCompleted) return true;
            if (pending.IsCanceled) { Stop("路线请求已取消。"); return true; }
            if (pending.IsFaulted) _ = pending.Exception;
            var path = pending.IsCompletedSuccessfully ? pending.Result : null;
            pending = null;
            cancel?.Dispose();
            cancel = null;
            if (Vector3.Distance(start, player) > 5f) { Stop("起点已变化，请站定后重试。"); return true; }
            if (mesh.Busy) { Stop("其他插件正在寻路，本次未出发。"); return true; }
            if (path != null && path.Any(p => !float.IsFinite(p.LengthSquared())))
            { Stop("路线含无效坐标，已停止。"); return true; }
            if (path is not { Count: > 0 } || !Arrived(path[^1], requested))
            {
                NoRoute = true;
                Stop("没有到达目标的完整路线，请手动接近。");
                return true;
            }
            endpoint = path[^1];
            mesh.Move(path);
            lastPosition = player;
            lastMotion = now;
            Status = $"正在前往{LegName(target)}";
            return true;
        }
        var current = mesh.Waypoints();
        if (current.Count == 0 || !Owns(current))
        {
            // Preserve the short-probe recovery used by the normal survey planner.
            NoRoute = ProbeRoute && current.Count == 0 && !mesh.Busy && endpoint is { } end &&
                      Arrived(player, end) && Vector3.Distance(player, requested) <= 5;
            endpoint = null;
            Stop(current.Count == 0 ? "路线已结束，请确认距离。" : "路线已由其他任务接管。");
            return true;
        }
        if (Locator.Horizontal(player - lastPosition) >= ProgressDistance)
        { lastPosition = player; lastMotion = now; }
        if (now - lastMotion > 10000 || now - started > 300000)
        {
            Stalled = now - lastMotion > 10000;
            Stop("移动停滞或超时，请检查地形后重试。");
            return true;
        }
        var remaining = Locator.Horizontal((endpoint ?? requested) - player);
        Status = $"前往{LegName(target)}  ·  直线 {remaining:F0} 码";
        return true;
    }

    private Vector3 LegDestination(Location target) => bypass ?? routeVia ?? leg switch
    {
        Leg.Lip=>Lip, Leg.Takeoff=>Takeoff, Leg.Eight=>EightBase, Leg.Step18=>Step18,
        Leg.SnowWest=>SnowWest, Leg.SnowNorth=>SnowNorth, _=>target.World
    };

    // Only called while our own ground path is active. Keep forward movement through
    // the jump. If we remain stuck, query the same leg from the landing position once.
    private bool RecoverStall(Vector3 player,Location target,long now)
    {
        if (jump==null || jumpOrigin.HasValue && !retryAfter.HasValue) return false;
        if (retryAfter is { } due)
        {
            if (now<due || jumpBlocked?.Invoke()==true) return true;
            retryAfter=null;
            if (!ReleaseLeg()) return true;
            RouteLeg(player,LegDestination(target),leg,now);
            if (pending!=null) Status=$"移动仍停滞，正在重新规划到{LegName(target)}的路线。";
            return true;
        }
        if (jumpBlocked?.Invoke()==true) return false;
        jumpOrigin=lastPosition=player;
        var sent=jump();
        retryAfter=now+(sent ? LandingWaitMs : 0);
        Status=sent ? "移动停滞 3 秒，尝试向前跳跃一次。" : "跳跃不可用，准备重新规划路线。";
        return true;
    }

    // Path.Stop is global. Never issue it for a pending query or a different destination.
    private bool Owns(List<Vector3> path) => endpoint is { } end && path.Count > 0 &&
                                            Vector3.DistanceSquared(end, path[^1]) < 0.25f;

    public void Stop(string reason = "已停止寻路。")
    {
        ResetBypass();
        dodgingSilica=mechanic=preciseDig=false;
        Status = reason;
        retryAfter = null;
        leg = Leg.Direct;
        Target = null;
        try
        {
            CancelQuery();
            if (endpoint != null && Owns(mesh.Waypoints())) mesh.Stop();
        }
        catch (Exception) { Status = "无法确认停止，请在 vnavmesh 中手动停止。"; }
        finally { endpoint=null; yAxisDirect=false; }
    }

    private void CancelQuery()
    {
        if (pending is { } request)
            _ = request.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        pending = null;
        try { cancel?.Cancel(); }
        finally
        {
            cancel?.Dispose();
            cancel = null;
        }
    }
}
