using System.Numerics;

namespace PyrosBunny.Core;

internal enum UseResult { Wait, Sent, Rejected }
internal interface ICarrot
{
    UseResult TryUse(Action beforeUse);
    string Reason => "";
}

internal sealed partial class Survey(Hunt hunt, Navigation nav, INavmesh mesh, ICarrot carrot, LootRun? loot = null, ICoffers? ride = null)
{
    private enum Phase { Off, Settle, AwaitHint, Select, Travel, Plan, Reposition, Relocating, Retreat, Guard, Transit }
    private Phase phase;
    private MountRequest? outbound;
    private long mountStarted;
    private bool departed;
    private long began, changed, stillSince, nextUse;
    private int attempts, hints, failures, roundsWithoutGain;
    private bool final, retriedFinal;
    private Vector3 anchor, destination, measuredAt;
    private Queue<Vector3> proposals = new();
    private readonly List<(Vector3 Point,float Score)> alternatives = [];
    private readonly List<Vector3> rejected = [];
    private readonly List<Vector3> stalledProbes = [];
    private long lastUse, movingRequest;
    private Vector3 movingOrigin;
    private string message = "";
    private int recoveries;
    private int shifts, direction;
    private Vector3 shiftStart;
    private readonly List<Vector3> oldStarts=[];
    private static readonly int[] Directions=[0,2,6,4,1,7,3,5];
    public int Uses { get; private set; }
    public ReturnPlan? ReturnSchedule=>loot?.Plan;
    public bool Returned => loot?.Returned == true;
    public bool Finishing => loot?.Active == true;
    public bool Active => phase != Phase.Off || Finishing;
    public string Status { get => Finishing ? loot!.Status : message; private set => message=value; }

    // A missing guide can mean a kill or a dig whose toast has not arrived yet.
    public bool GuidanceEnded(long now, bool pendingLoop=false)
    {
        if (loot==null || hunt.State!=HuntState.Waiting) return false;
        ReleaseGuard();
        if (loot.Skipping || Discovered(false,now)) return true;
        if (!Active && !nav.Active && !pendingLoop) return false;
        phase=Phase.Off;
        loot.LostBunny(now);
        return true;
    }

    public bool Discovered(bool notified, long now)
    {
        if (loot?.Skipping==true) return true;
        if (Finishing) { if(notified) loot!.Begin(true,now); return true; }
        if (!Active || loot==null || lastUse<0 || now-lastUse>7000) return false;
        ReleaseGuard();
        phase=Phase.Off;
        loot.Begin(notified,now);
        return true;
    }

    public void Begin(Vector3 player, long now)
    {
        if (Active) return;
        if (!hunt.Guided || hunt.Warning != null || nav.Active)
        { Status = "请先获得南兔，停止已有路线并处理冲突。"; return; }
        nav.SetAuto(false);
        lastExit=null;
        dodgingZone=false;
        nav.ClearTurns();
        turnStep=false;
        dodgeHeading=default;
        nextDodge=turnAfter=0;
        nav.Clear();
        ResetGuard();
        triedWest=false;
        began = now;
        outbound = null;
        departed = false;
        loot?.ResetResult();
        stalledProbes.Clear();
        oldStarts.Clear();
        shifts=0;
        ResetEscape();
        lastScanPlayer=player; lastScanTime=now; scanSpeed=-1;
        lastUse = movingRequest = -1;
        recoveries = Uses = 0;
        attempts = hints = roundsWithoutGain = 0;
        nextUse = now;
        final = retriedFinal = false;
        if (hunt.Locator.Samples.Count == 0) Settle(player,now);
        else { phase = Phase.Plan; Status = "正在分析已有测量…"; }
    }

    public void End(string message = "")
    {
        ReleaseGuard();
        phase = Phase.Off;
        if (Finishing) loot!.Stop(message);
        if (nav.Active) nav.Stop("");
        Status = message;
    }

    private void Settle(Vector3 player, long now)
    {
        phase = Phase.Settle;
        anchor = player;
        changed = stillSince = now;
        attempts = 0;
        Status = final ? "已接近唯一候选，站定后使用胡萝卜确认。" : "等待站定，准备使用幸运胡萝卜。";
    }

    public void Observe(Observation reading)
    {
        if (!Active) { nav.Observe(reading); return; }
        if (Finishing) return;
        if (movingRequest >= 0)
        {
            lastUse=-1; // A direction reply rules out a coffer for this use.
            var latency = reading.Milliseconds-movingRequest;
            movingRequest=-1;
            var moved = Vector3.Distance(movingOrigin,reading.Origin);
            if (latency>2200 || moved>25 || final) return;
            // Use the entire request/reply displacement as uncertainty. A delayed
            // moving read must not invalidate previous stationary observations.
            var beforeCount = hunt.Locator.Candidates.Count;
            var sample = new Observation((movingOrigin+reading.Origin)/2,reading.Hint,
                reading.Milliseconds,moved/2);
            if (hunt.Locator.Add(sample)!=Result.Accepted) return;
            var remaining=hunt.Locator.Candidates.Count;
            Status=$"沿途复测「{reading.Hint}」，剩余 {remaining} 处。";
            if (remaining < beforeCount) roundsWithoutGain=0;
            if (phase == Phase.Transit)
            {
                if (!openedWest && !NorthRoutePlan.WantsOutboundWest(reading.Origin, hunt.Locator.Candidates))
                    ResumeGround(reading.Origin, reading.Milliseconds, "沿途复测已排除西北传送区，改走地面路线。");
                return;
            }
            if (remaining == 1 || (!nav.YAxisTravel && WantsWest(reading.Origin)))
            {
                nav.Stop("");
                phase=Phase.Plan;
            }
            return;
        }
        if (phase != Phase.AwaitHint) return;
        lastUse=-1;
        if (Vector3.Distance(reading.Origin,measuredAt) > 3)
        { DigFailure("测量时角色移动，已停止。请站定后重试。",reading.Milliseconds); return; }
        var before = hunt.Locator.Candidates.Count;
        var result = hunt.Observe(reading with { Origin = measuredAt });
        if (result == Result.Duplicate)
        {
            if (!final && hunt.Locator.Samples.Count>0) phase=Phase.Plan;
            return;
        }
        if (result != Result.Accepted) { DigFailure("本轮测量有冲突，已停止。",reading.Milliseconds); return; }
        if (final && alternate && hunt.North && loot!=null)
        {
            alternate=false;
            phase=Phase.Guard;
            Status="当前位置仍需靠近，尝试其他安全落点。";
            return;
        }
        if (final && hunt.North && loot!=null) { SkipChest("到达后未能挖出宝箱",reading.Milliseconds); return; }
        if (final) { End("到达后仍收到方向提示，请在附近手动确认。"); return; }
        roundsWithoutGain = before == hunt.Locator.Candidates.Count ? roundsWithoutGain+1 : 0;
        hints++;
        phase = Phase.Plan;
        Status = $"收到「{reading.Hint}」，剩余 {hunt.Locator.Candidates.Count} 处。";
    }

    public void Tick(Vector3 player, bool blocked, long now, bool inCombat=false)
    {
        if (!Active) return;
        if (Finishing)
        {
            try
            {
                var chest=loot!.ChestPending;
                var returning=loot.Returning;
                loot.Tick(player,blocked,now,inCombat);
                if (!loot.Active && !loot.Returned && hunt.North && !blocked && !hunt.WrongRegion &&
                    hunt.State!=HuntState.Outside && (chest || returning) && !loot.Renewing)
                    loot.SkipNorth(chest ? "宝箱未能确认，放弃本箱" : "重新安排返程",now);
                if (!loot.Active) Status=loot.Status;
            }
            catch(Exception) { End("宝箱或寻路接口不可用，本轮停止。"); }
            return;
        }
        if (blocked || !hunt.Guided || hunt.Warning != null)
        { End("角色或兔子状态改变，已停止自动寻宝。"); return; }
        if (hunt.North && now - began > 540000 && loot != null)
        { SkipChest("寻宝超过 9 分钟", now); return; }
        else if (!hunt.North && now - began > 360000) { End("本轮超过 6 分钟，已停止。"); return; }
        try
        {
            if (phase==Phase.Transit && sentWest) { TransitTick(player,now,inCombat); return; }
            if (!mesh.Available || !mesh.Ready || !mesh.MovementAllowed)
            { End("请确认 vnavmesh 就绪并允许移动。"); return; }
            ResumeYAxisTravel(player,now);
            if (!nav.YAxisTravel && hunt.North && DodgeZone(player,now,inCombat)) return;
            if (!nav.YAxisTravel && hunt.North && Escape(player,now,inCombat)) return;
            if (movingRequest>=0 && now-movingRequest>2200) movingRequest=-1;
            if (phase==Phase.Transit) { TransitTick(player,now,inCombat); return; }
            if (!nav.YAxisTravel && hunt.North && WatchGuard(player,now,inCombat)) return;
            if (phase is not (Phase.Travel or Phase.Relocating) && mesh.Busy)
            { End("其他任务正在使用 vnavmesh，已停止。"); return; }
            if (inCombat && (phase==Phase.Settle || phase==Phase.AwaitHint && now-changed>=3000))
            {
                Settle(player,now);
                Status="已到测量点，脱战后继续使用胡萝卜。";
                return;
            }
            switch (phase)
            {
                case Phase.Settle:
                    if (now - changed > 16000)
                    {
                        var issue = now-stillSince < 800 ? "角色未站定" : carrot.Reason;
                        DigFailure($"无法使用幸运胡萝卜。{issue}。请检查角色状态或手动复测。",now);
                        return;
                    }
                    if (Vector3.DistanceSquared(anchor,player)>0.09f) { anchor=player; stillSince=now; return; }
                    if (now-stillSince < 800 || now<nextUse || movingRequest>=0) return;
                    // Arm before the call so a synchronous toast can complete this request.
                    measuredAt = player;
                    phase = Phase.AwaitHint;
                    var use = Use(player,now);
                    if (phase != Phase.AwaitHint) return;
                    if (use == UseResult.Wait) { phase = Phase.Settle; Status="等待胡萝卜可用…"; return; }
                    attempts++;
                    if (use == UseResult.Rejected)
                    {
                        if (attempts>=2) { DigFailure("游戏未接受道具请求，请手动使用胡萝卜。",now); return; }
                        phase = Phase.Settle;
                        nextUse = now+2000;
                        return;
                    }
                    changed = now;
                    Status = "已请求使用胡萝卜，等待游戏提示…";
                    break;

                case Phase.AwaitHint:
                    if (now-changed < 3000) return;
                    if (attempts >= 3) { DigFailure("没有收到方向提示，请检查宝箱或手动复测。",now); return; }
                    phase = Phase.Settle;
                    changed = stillSince = now;
                    anchor = player;
                    Status = "未收到提示，等待道具冷却后重试。";
                    break;

                case Phase.Plan:
                    if (!departed && ride != null && (hunt.Locator.Candidates.Count != 1 ||
                        !Navigation.Arrived(player,hunt.Locator.Candidates[0].World)))
                    {
                        if (outbound==null)
                        {
                            mountStarted=now;
                            outbound=new(ride,now);
                        }
                        if (now-mountStarted>25000) { End("去程骑乘超时，请检查角色状态。"); return; }
                        if (!outbound.Ready(now,inCombat)) { Status=outbound.Status; return; }
                        departed=true;
                    }
                    if (!nav.YAxisTravel && WantsWest(player)) { StartWest(player,now); return; }
                    if (hunt.Locator.Candidates.Count == 1)
                    {
                        final = true;
                        var target = hunt.Locator.Candidates[0];
                        destination = target.World;
                        if (Navigation.Arrived(player,destination)) { Settle(player,now); return; }
                        nav.Start(target,player,now);
                        if (!nav.Active) { DigFailure("未能开始最后一段寻路。",now); return; }
                        phase=Phase.Travel;
                        Status = $"已确定唯一候选 #{target.Number:00}，到达后使用胡萝卜。";
                        return;
                    }
                    if (hints >= 10 || roundsWithoutGain >= 3)
                    { DigFailure("多次测量未能定位，请检查提示或手动补测。",now); return; }
                    proposals = ProbePlanner.Rank(player,hunt.Locator);
                    alternatives.Clear();
                    rejected.Clear();
                    failures = 0;
                    phase = Phase.Select;
                    Status = "正在选择能区分候选的测量点…";
                    break;

                case Phase.Select:
                    Choose(player,now);
                    break;

                case Phase.Reposition:
                    TryReposition(player,now);
                    return;
                case Phase.Relocating:
                    if (nav.Active) return;
                    if (mesh.Busy) { End("其他任务已接管寻路，停止换位。"); return; }
                    if (Navigation.Arrived(player,destination) && Locator.Horizontal(player-shiftStart)>=3)
                    {
                        // Keep the original hints and rejected probes. A short move is not a measurement.
                        oldStarts.Add(shiftStart);
                        proposals=ProbePlanner.Rank(player,hunt.Locator);
                        alternatives.Clear();
                        failures=0;
                        phase=Phase.Select;
                        Status="已换位，正在从新位置重新规划测量路线。";
                        return;
                    }
                    if (nav.NoRoute || nav.Stalled || Navigation.Arrived(player,destination))
                    {
                        phase=Phase.Reposition;
                        return;
                    }
                    End("换位被中断。"+nav.Status);
                    return;
                case Phase.Travel:
                    if (nav.Active)
                    {
                        if (!inCombat && !final && hunt.Locator.Candidates.Count>1 && nav.IsMoving && movingRequest<0 && now>=nextUse)
                        {
                            movingOrigin = player;
                            movingRequest = now;
                            if (Use(player,now)!=UseResult.Sent) movingRequest=-1;
                        }
                        return;
                    }
                    if (nav.ConsumeYAxisReplan())
                    {
                        // The nearby-player state changed mid-route: Navigation stopped the old
                        // strategy (direct or normal avoidance). Plan again from the current spot.
                        phase=Phase.Plan;
                        Status="Y 轴偏移或附近玩家状态变化，正在重新规划路线。";
                        return;
                    }
                    if ((Navigation.Arrived(player,destination) || (!nav.YAxisTravel && final && (Navigation.AtEightBase(player,destination) ||
                        hunt.North && Locator.Horizontal(player-destination)<=3.8f && MathF.Abs(player.Y-destination.Y)<=3f))) && !mesh.Busy)
                    { Settle(player,now); return; }
                    if (!final && nav.NoRoute && !mesh.Busy && Vector3.Distance(player,destination)<=5)
                    {
                        // Stay armed for a late in-motion reply. A unique match goes
                        // straight to Plan, otherwise measure at our actual position.
                        Settle(player,now);
                        Status="已接近测量点，等待最后一次提示或站定复测。";
                        return;
                    }
                    if (nav.Stalled && !mesh.Busy && recoveries++<2)
                    {
                        if (final || hunt.Locator.Candidates.Count==1)
                        {
                            phase=Phase.Plan;
                            Status="最后一段移动停滞，正在重新规划到宝箱的路线。";
                            return;
                        }
                        stalledProbes.Add(destination);
                        movingRequest=-1;
                        final=false;
                        Settle(player,now);
                        Status="移动停滞，正在原地复测并重新规划。";
                        return;
                    }
                    if (final && nav.NoRoute && !retriedFinal && !mesh.Busy)
                    {
                        retriedFinal = true;
                        if (mesh.Project(destination) is { } ground && Navigation.Arrived(ground,destination))
                        {
                            nav.StartProbe(ground,player,now);
                            if (nav.Active)
                            {
                                Status = "宝箱原坐标不可达，改用紧邻宝箱的网格点。";
                                return;
                            }
                        }
                    }
                    if (!final && nav.NoRoute && !mesh.Busy)
                    {
                        rejected.Add(destination);
                        if (++failures>=4 && BeginReposition(player)) return;
                        phase = Phase.Select;
                        Status = "该点没有完整路线，正在选择其他测量点。";
                        return;
                    }
                    if (hunt.North && final && !nav.NoRoute && !nav.Stalled && !mesh.Busy && recoveries++<2)
                    {
                        phase=Phase.Plan;
                        Status="路线提前结束，正在重新规划到宝箱的路线。";
                        return;
                    }
                    if (hunt.North && final && loot!=null)
                    { SkipChest("宝箱路线不可达",now); return; }
                    End(nav.Status.Length>0 ? nav.Status : "寻路已中断，本轮自动寻宝已停止。");
                    break;
            }
        }
        catch (Exception) { End("游戏或 vnavmesh 接口不可用，已停止。"); }
    }

    private bool BeginReposition(Vector3 player)
    {
        if (shifts>=2) return false;
        shifts++;
        direction=0;
        shiftStart=player;
        phase=Phase.Reposition;
        Status=$"测量点连续不可达，正在寻找附近落脚点（{shifts}/2）。";
        return true;
    }

    private void TryReposition(Vector3 player,long now)
    {
        // South first, then cover the other seven directions. Project can snap to a different floor.
        while (direction<Directions.Length)
        {
            var angle=Directions[direction++]*MathF.PI/4;
            var desired=player+new Vector3(MathF.Sin(angle),0,MathF.Cos(angle))*7.5f;
            if (mesh.Project(desired) is not { } p || !float.IsFinite(p.LengthSquared()) ||
                Locator.Horizontal(p-player) is <5 or >10 || MathF.Abs(p.Y-player.Y)>2.5f ||
                Locator.Horizontal(p-desired)>2.5f || oldStarts.Any(x=>Locator.Horizontal(p-x)<4)) continue;
            destination=p;
            nav.StartProbe(p,player,now,relocate:true);
            if (!nav.Active) { DigFailure("未能开始换位。"+nav.Status,now); return; }
            phase=Phase.Relocating;
            Status=$"正在换位约 {Locator.Horizontal(p-player):F1} 码（方向 {direction}/8）。";
            return;
        }
        // A blocked ring does not invalidate other probes in the ranked queue.
        failures=0;
        shifts=2;
        phase=Phase.Select;
        Status="附近没有合适的换位路线，继续尝试其他测量点。";
    }

    private UseResult Use(Vector3 player,long now)
    {
        var previous=lastUse;
        lastUse=now;
        nextUse=now+250;
        var result=carrot.TryUse(() => loot?.Snapshot(player));
        if (result==UseResult.Sent)
        {
            Uses++;
            nextUse=now+800;
        }
        else
        {
            lastUse=previous;
            if (result==UseResult.Rejected) nextUse=now+1200;
        }
        return result;
    }

    private void Choose(Vector3 player, long now)
    {
        // Keep the other reachable-looking candidates in this batch when
        // pathfinding rejects the first one. Project at most six per update.
        if (alternatives.Count==0)
        {
            for (int i=0; i<6 && proposals.TryDequeue(out var proposal); i++)
            {
                if (mesh.Project(proposal) is not { } p ||
                    stalledProbes.Any(r=>Vector3.DistanceSquared(p,r)<225)) continue;
                var score = ProbePlanner.Cost(p,player,hunt.Locator);
                if (float.IsFinite(score)) alternatives.Add((p,score));
            }
            alternatives.Sort((a,b)=>a.Score.CompareTo(b.Score));
        }
        alternatives.RemoveAll(a=>rejected.Any(r=>Vector3.DistanceSquared(a.Point,r)<100));
        if (alternatives.Count==0)
        {
            if (proposals.Count==0 && !(failures>0 && BeginReposition(player)))
                DigFailure("已尝试可用测量路线，仍无法到达，请检查寻路网格。",now);
            return;
        }
        destination=alternatives[0].Point;
        alternatives.RemoveAt(0);
        nav.StartProbe(destination,player,now);
        if (!nav.Active) { DigFailure("未能开始测量点寻路。",now); return; }
        phase=Phase.Travel;
        Status = $"还剩 {hunt.Locator.Candidates.Count} 处，正在前往下一测量点。";
    }
}
