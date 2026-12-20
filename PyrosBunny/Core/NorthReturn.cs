using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class LootRun
{
    public IWestGate? Gate { get; set; }
    public Func<bool>? UseWest { get; set; }
    public Func<long, bool>? PrepareNextRegion { get; set; }
    public DualScheduler? Scheduler { get; set; }

    private long? southClearAfter;
    private Vector3 lastSouthPosition,southDirection;
    private long runoutRetry;
    private bool continuingSouth;
    private int runoutAttempt;
    private void ResetSouthChase(Vector3 player)
    {
        southClearAfter=null;
        runoutRetry=runoutAttempt=0;
        continuingSouth=false;
        lastSouthPosition=player;
        southDirection=Vector3.UnitZ;
    }

    // Both the initial approach and a post-hunt return hand the southbound
    // leg to the same controller, including combat and later FATE changes.
    internal bool TurnSouth(Vector3 player,long now,bool inCombat)
    {
        if (!hunt.North || hunt.State!=HuntState.Waiting || Scheduler?.RedirectSouth(now)!=true ||
            PrepareNextRegion?.Invoke(now)!=true) return false;
        if (nav.Active) nav.Stop("");
        ResetWarpState();
        ClearPlan();
        if (!Active) lost=false;
        Renewing=Returned=shop=timedReturn=triedReturnWarp=false;
        switchingRegion=rushSouth=true;
        reroutes=0;
        ResetSouthChase(player);
        if (!inCombat) southClearAfter=now;
        nav.ChooseHome(scatter?.Invoke()==true);
        PrepareMount(now);
        Status=Scheduler.SouthRunning ? "南兔已刷新，改道前往南兔。" : "北兔已结束，按刷新预测改道前往南兔。";
        return true;
    }

    private bool UpdateCrossReturn(Vector3 player,long now,bool inCombat)
    {
        if (shop || warper.Committed || phase==Phase.Lost) return false;
        if (hunt.North && (Returning || Skipping || phase==Phase.Schedule) &&
            TurnSouth(player,now,inCombat)) return true;
        if (!switchingRegion || !Returning) return false;
        if (rushSouth && !hunt.North && Scheduler is { } dual)
        {
            var step=player-lastSouthPosition;
            step.Y=0;
            if (step.LengthSquared()>4)
            {
                southDirection=Vector3.Normalize(step);
                lastSouthPosition=player;
            }
            if (inCombat) southClearAfter=null;
            else if (southClearAfter==null) southClearAfter=now+2000;

            // Don't roll the random dismount on the same frame as a possible switch.
            if (dual.ConfirmingSouthEnd && AtHome(player) && dual.ChooseNext(now)) return true;
            var redirect=dual.RedirectNorth(now);
            if (continuingSouth && !redirect)
            {
                if (nav.Active) nav.Stop("");
                continuingSouth=false;
                PrepareMount(now);
                return true;
            }
            if (redirect && (inCombat || now<southClearAfter))
            {
                // Leave the existing ground leg intact. At the shard continue past it
                // instead of dismounting in front of pursuers or waiting for the gate.
                if (phase==Phase.Warp && (!nav.Active || !warper.FarFromShard(player)))
                {
                    if (nav.HeadingToShard) nav.Stop("");
                    ResetWarpState();
                    continuingSouth=triedReturnWarp=true;
                    phase=Phase.Return;
                }
                if (phase==Phase.Return && !nav.Active && inCombat && now>=runoutRetry && nav.CanAutoStart)
                {
                    runoutRetry=now+750;
                    continuingSouth=true;
                    nav.ExtendReturn(player,southDirection,now,runoutAttempt);
                    runoutAttempt=(runoutAttempt+1)%24;
                }
                if (phase==Phase.Return || AtHome(player))
                {
                    Status=inCombat ? "南兔已结束，继续南行拉脱追兵。" : "确认持续脱战 2 秒后重新选区。";
                    return true;
                }
            }
            else if (redirect && PrepareNextRegion?.Invoke(now)==true)
            {
                if (nav.Active) nav.Stop("");
                ResetWarpState();
                triedReturnWarp=rushSouth=false;
                reroutes=0;
                nav.ChooseHome(scatter?.Invoke()==true);
                PrepareMount(now);
                Status="南兔已结束，取消南行，重新规划北兔返程。";
                return true;
            }
        }
        if (hunt.North && (phase is Phase.Return or Phase.Warp) && nav.Active &&
            mount?.NeedsRemount(inCombat)==true && warper.FarFromShard(player) &&
            Vector3.Distance(player,nav.Home)>12f)
        {
            nav.Stop("");
            ResetWarpState();
            PrepareMount(now);
            Status="北兔返程途中已步行，重新召唤坐骑。";
            return true;
        }
        return false;
    }
    public SouthTiming? Timing { get; set; } = timing;
    public bool Renewing { get; private set; }
    public bool Skipping => phase == Phase.Skip || (phase == Phase.Warp && warpSkip);
    public bool ChestPending => phase is Phase.Spawn or Phase.Open or Phase.Approach or Phase.Verify;
    public bool ChestEngaged => phase is Phase.Approach or Phase.Open or Phase.Verify;
    public bool Returning => phase is Phase.Return or Phase.Home or Phase.Mount or Phase.Lost || (phase == Phase.Warp && !warpSkip);
    public bool Warping(long now) => phase==Phase.Refill ? Magia?.Warping(now)==true : phase == Phase.Warp && warper.Warping(now);

    private string skipReason = "";
    private int skipTrips;
    private bool arrivedSkip;

    private readonly ShardWarper warper = new();
    private bool triedReturnWarp, warpSkip;

    private void ResetWarpState()
    {
        warper.Reset();
        warpSkip = false;
    }

    private bool TryStartReturnWarp(Vector3 player, long now, bool repair, bool skip)
    {
        if ((rushSouth && southClearAfter==null && Scheduler?.RedirectNorth(now)==true) || triedReturnWarp || Gate == null || UseWest?.Invoke() != true) return false;
        if (!hunt.North && !repair && player.Z >= 0) return false;
        if (NorthRoutePlan.ReturnWarp(player, repair, hunt.North) is not { } leg) return false;
        warpSkip = skip;
        var label = repair ? "修理中转" : hunt.North ? "北兔返程" : "前往南兔";
        if (!warper.Start(leg.From, leg.To, player, nav, mesh, now, label, !skip && !repair && rushSouth))
        {
            triedReturnWarp = true;
            warpSkip = false;
            return false;
        }
        phase = Phase.Warp;
        Status = warper.Status;
        return true;
    }

    private void FinishWarp(long now, string message, bool reached)
    {
        var wasSkip = warpSkip;
        ResetWarpState();
        triedReturnWarp = true;
        Status = message;
        if (wasSkip)
        {
            phase = Phase.Skip;
            mount = new(game, now);
            next = now + (reached ? 400 : 0);
            return;
        }
        // Reset mountStarted and re-mount (after dismounting at the shard) so
        // ground return or repair never hits the 25s/30s pre-warp mount timeout.
        PrepareMount(now + (reached ? 400 : 0));
    }

    private void WarpTick(Vector3 player, long now, bool inCombat)
    {
        var toName = NorthRoutePlan.ShardName(warper.To);
        var result = warper.Tick(player, nav, mesh, game, Gate!, UseWest?.Invoke() == true, now, inCombat);
        Status = warper.Status;
        if (result == WarpResult.Working) return;
        if (result == WarpResult.Reached)
            FinishWarp(now, $"已传送到{toName}，继续{(shop ? "前往修理工" : hunt.North ? "返回北兔刷新点" : "前往南兔刷新点")}。", true);
        else
            FinishWarp(now, warper.Status, false);
    }

    public void SkipNorth(string reason, long now)
    {
        if (!hunt.North || Skipping) return;
        Stop("");
        Returned = arrivedSkip = false;
        skipReason = reason;
        skipTrips = 0;
        next = now;
        mount = new(game, now);
        nav.ChooseHome(false);
        phase = Phase.Skip;
        Status = reason + "，返回北兔刷新点。";
    }

    private void SkipTick(Vector3 player, long now, bool inCombat)
    {
        if (nav.Active || now < next) return;
        if (AtHome(player) || skipTrips > 0 && FateBoundary.Inside(player, 20, true))
        {
            if (!arrivedSkip && !inCombat) MountRequest.ArriveHome(game, dismountAtHome);
            arrivedSkip = true;
            if (hunt.Guided)
            {
                Status = "已返回北兔刷新点，等待上一只兔子的指引结束。";
                return;
            }
            Returned = true;
            Stop(skipReason + "，已返回北兔刷新点等待下一轮。");
            return;
        }
        if (!nav.CanAutoStart || game.Occupied) { Status = "放弃返程，等待角色或寻路空闲。"; return; }
        if (!mount!.Ready(now, inCombat)) { Status = mount.Status; return; }
        if (TryStartReturnWarp(player, now, false, true)) return;
        nav.ChooseHome(skipTrips > 0 || scatter?.Invoke() == true);
        nav.SkipHome(player, now);
        next = now + 3000;
        skipTrips++;
        Status = skipTrips == 1 ? skipReason + "，正在返回北兔刷新点。" : $"北兔返程受阻，正在重新规划（第 {skipTrips} 次）。";
    }
}
