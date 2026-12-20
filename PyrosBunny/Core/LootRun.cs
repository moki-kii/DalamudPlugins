using System.Numerics;

namespace PyrosBunny.Core;

internal readonly record struct Coffer(ulong Key,uint Kind,Vector3 Position,bool Targetable)
{
    public static bool Valid(uint kind) => kind is 2009530 or 2009531 or 2009532;
    public string Name => Kind switch { 2009530 => "黄金", 2009531 => "白银", _ => "青铜" };
}

internal interface ICoffers
{
    IReadOnlyList<Coffer> Nearby();
    bool Occupied { get; }
    bool Mounted { get; }
    UseResult Mount();
    void Dismount();
    bool Interact(Coffer chest);
    Shards? ReadShards()=>null;
    uint? Gil { get; }
}

internal sealed partial class LootRun(Hunt hunt, Navigation nav, INavmesh mesh, ICoffers game, RepairTrip? repair=null, Func<bool>? pause=null, Func<bool>? scatter=null, Func<bool>? repairEnabled=null, Func<bool,long,bool>? renew=null, Func<bool>? dismountAtHome=null, SouthTiming? timing=null, Func<float?>? islandLeft=null, Action<Coffer,Shards?>? opened=null)
{
    private enum Phase { Idle, Spawn, Approach, Open, Verify, Refill, Mount, Home, Return, Repair, Lost, Schedule, Skip, Warp }
    private Phase phase;
    public ReturnPlan? Plan { get; private set; }
    private bool timedReturn;
    private bool switchingRegion;
    private bool rushSouth;
    private bool approachWasDirect;

    // A cross-region transfer belongs to the loop. Ordinary treasure runs survive /tz off.
    public void CancelRegionTransfer()
    {
        if (switchingRegion) Stop("循环已关闭，已取消跨区移动。");
    }

    private void GoHome(Vector3 player,long now)
    {
        var activeTiming = Timing;
        if (timedReturn && activeTiming?.Due is long due && due>now+activeTiming.LeadSeconds*1000L && !AtHome(player) && CanStay(due-now))
        {
            Vector3? warpVia = Gate != null && UseWest?.Invoke() == true &&
                NorthRoutePlan.ReturnWarp(player, false, hunt.North) is { } w ? NorthRoutePlan.ShardPosition(w.From) : null;
            var extraMeters = warpVia != null ? (hunt.North ? 323f : 445f) : 0f;
            Plan = warpVia is { } shard
                ? new ReturnPlan(mesh, activeTiming, player, shard, due, now, extraMeters: extraMeters, extraSeconds: 15)
                : new ReturnPlan(mesh, activeTiming, player, nav.Home, due, now);
            phase=Phase.Schedule;
            Status="已开箱，正在估算返回南兔的路程。";
            return;
        }
        PrepareMount(now+600);
    }

    private bool CanStay(long milliseconds)
    {
        if (islandLeft==null) return true;
        try { return islandLeft() is float seconds && seconds*1000>milliseconds; }
        catch (Exception) { return false; }
    }

    private void ClearPlan()
    {
        Plan?.Cancel();
        Plan=null;
    }
    private readonly HashSet<ulong> existing = [];
    private Vector3 origin;
    private Coffer chest;
    private long began, next, missing, deadline;
    private int tries, dismounts, reroutes;
    private long mountStarted;
    private MountRequest? mount;
    private uint? previousGil;
    private Shards? beforeOpen;
    private bool recorded;
    private bool confirmed, shop, lost;
    private long? interactionPaused;
    private void PrepareMount(long now)
    {
        phase=Phase.Mount;
        next=mountStarted=now;
        mount=new(game,now);
    }
    public bool Active => phase != Phase.Idle;
    public bool Returned { get; private set; }

    public void ResumeRepair(Vector3 player,long now)
    {
        if (Active || hunt.State!=HuntState.Waiting || repair==null || !repair.Needed) return;
        rushSouth=lost=timedReturn=triedReturnWarp=false;
        interactionPaused=null;
        repair.Reset();
        shop=true;
        Returned=false;
        reroutes=0;
        nav.ChooseHome(scatter?.Invoke()==true);
        Status="已重新入岛，先修理装备再返回南兔。";
        if (Vector3.Distance(player,RepairTrip.Shop)<=4) { phase=Phase.Repair; next=now; }
        else PrepareMount(now);
    }

    public void ResetResult()
    {
        Returned=false;
        triedReturnWarp=false;
    }

    private void Complete(bool inCombat)
    {
        Returned=true;
        Stop(lost ? "幸福兔已消失，已回到刷新点等待下一轮。" : "已到达南兔刷新点。");
        if (!inCombat) MountRequest.ArriveHome(game,dismountAtHome);
    }
    public string Status { get; private set; } = "";

    public void Snapshot(Vector3 p)
    {
        existing.Clear();
        origin = p;
        foreach (var c in game.Nearby()) existing.Add(c.Key);
    }

    public void Begin(bool discoveryMessage, long now)
    {
        if (Active) { if (phase==Phase.Spawn) confirmed |= discoveryMessage; return; }
        Renewing=false;
        rushSouth=Returned=lost=timedReturn=triedReturnWarp=false;
        interactionPaused=null;
        nav.Stop("");
        approachWasDirect=false;
        beforeOpen=null;
        recorded=false;
        confirmed = discoveryMessage;
        phase=Phase.Spawn;
        began = now;
        next = now+300;
        missing = tries = dismounts = reroutes = 0;
        mount = null;
        repair?.Reset();
        shop=false;
        Status = "等待本轮财宝箱出现…";
    }

    public void LostBunny(long now)
    {
        if (nav.Active) nav.Stop("");
        ClearPlan();
        rushSouth=switchingRegion=false;
        lost=true;
        Returned=shop=triedReturnWarp=false;
        reroutes=0;
        interactionPaused=null;
        phase=Phase.Lost;
        next=now;
        Status="幸福兔已消失，准备返回刷新点。";
    }

    internal MagiaTrip? Magia {get;init;}

    private void AfterReward(Vector3 player,long now,bool inCombat)
    {
        if (phase==Phase.Refill && Magia?.Tick(player,hunt.North,now,inCombat,false,Gate,mesh,UseWest?.Invoke()==true,afterChest:true)==true)
        {
            Status=Magia.Status;
            return;
        }
        var openedNorth=hunt.North;
        switchingRegion=!shop && PrepareNextRegion?.Invoke(now)==true;
        rushSouth=openedNorth && switchingRegion && !hunt.North;
        ResetSouthChase(player);
        if (!inCombat) southClearAfter=now;
        nav.ChooseHome(scatter?.Invoke()==true);
        timedReturn=!switchingRegion && pause?.Invoke()==true && !inCombat;
        Status=shop ? "开箱完成，装备耐久低于 20%，准备前往修理工。"
            : switchingRegion ? $"{chest.Name}财宝箱已开启，切换前往{(hunt.North ? "北兔" : "南兔")}刷新点。"
            : $"{chest.Name}财宝箱已开启，准备召唤坐骑。";
        if (shop) PrepareMount(now+600);
        else GoHome(player,now);
    }

    public void Stop(string reason)
    {
        if (phase==Phase.Refill && Magia?.Active==true) Magia.Cancel();
        if (nav.Active) nav.Stop("");
        ClearPlan();
        rushSouth=switchingRegion=false;
        approachWasDirect=false;
        ResetWarpState();
        phase=Phase.Idle;
        Status=reason;
    }

    public void Tick(Vector3 player, bool blocked, long now, bool inCombat=false)
    {
        if (!Active) return;
        if (phase==Phase.Warp && warper.Sent)
        {
            if (hunt.State==HuntState.Outside || hunt.WrongRegion)
            { Stop("角色或区域状态变化，已停止传送返程。"); return; }
            WarpTick(player,now,inCombat);
            return;
        }
        if (blocked || hunt.State==HuntState.Outside || hunt.WrongRegion ||
            (!Skipping && phase != Phase.Spawn && hunt.State != HuntState.Waiting))
        { Stop("角色或区域状态变化，已停止开箱和返回。"); return; }
        if (phase==Phase.Refill) { AfterReward(player,now,inCombat); return; }
        if (UpdateCrossReturn(player,now,inCombat)) return;
        if (phase==Phase.Warp) { WarpTick(player,now,inCombat); return; }
        if (Skipping) { SkipTick(player,now,inCombat); return; }
        if (now < next) return;
        next = now+160;
        if (phase==Phase.Schedule)
        {
            if (!inCombat && pause?.Invoke()==true && Plan!.Wait(player,now))
            {
                if (Plan.Depart!=null) Status=$"等待返程，预计路程 {Plan.TravelSeconds} 秒，本轮目标提前 {Plan.LeadSeconds} 秒到达。";
                return;
            }
            ClearPlan();
            Status="准备返回南兔刷新点。";
            PrepareMount(now);
        }
        if (phase==Phase.Lost)
        {
            var lostNorth=hunt.North;
            switchingRegion=PrepareNextRegion?.Invoke(now)==true;
            rushSouth=lostNorth && switchingRegion && !hunt.North;
            ResetSouthChase(player);
            nav.ChooseHome(scatter?.Invoke()==true);
            PrepareMount(now);
        }
        if (phase == Phase.Spawn)
        {
            if (now-began>8000)
            {
                if (!confirmed && hunt.State==HuntState.Waiting) LostBunny(now);
                else Stop("未确认本轮新宝箱，已停止。");
                return;
            }
            if (hunt.State != HuntState.Waiting) return;
            var found=game.Nearby().Where(c => Coffer.Valid(c.Kind) && !existing.Contains(c.Key) &&
                c.Targetable && Vector3.Distance(c.Position,origin) <= (confirmed ? 10f : 6f)).ToArray();
            if (found.Length==0) return;
            if (found.Length>1) { Stop("附近出现多个新宝箱，请手动确认。"); return; }
            chest=found[0];
            phase=Phase.Open;
            Status=$"已找到{chest.Name}财宝箱。";
            // Let the next framework tick sync the chest offset before interacting.
            next=now+160;
            return;
        }
        if (phase is Phase.Open or Phase.Verify or Phase.Approach)
        {
            var distance=Vector3.Distance(player,chest.Position);
            if (inCombat && (phase==Phase.Verify || phase==Phase.Open && distance<=3.8f))
            {
                interactionPaused??=now;
                if (hunt.North && now-interactionPaused>=30000)
                { SkipNorth("开箱前持续进战，放弃本箱",now); return; }
                Status="已接近宝箱，脱战后继续开箱。";
                return;
            }
            if (interactionPaused is { } since)
            {
                began+=now-since;
                if (phase==Phase.Verify) deadline+=now-since;
                interactionPaused=null;
            }
            if (now-began>30000) { Stop("宝箱交互超时，未返回。"); return; }
            var obj=game.Nearby().FirstOrDefault(c => c.Key==chest.Key && c.Kind==chest.Kind &&
                Vector3.Distance(c.Position,chest.Position)<1.5f);
            bool present=obj.Kind!=0;
            if (phase==Phase.Verify)
            {
                if (distance>6) { Stop("角色已离开宝箱，无法核实开箱结果。"); return; }
                bool paid=previousGil is uint before && game.Gil is uint after && after>before;
                if (hunt.North && !present && !paid)
                {
                    if (now>deadline+5000) Stop("宝箱消失但未确认金币奖励，本轮不计入统计。");
                    return;
                }
                if (!present || (!obj.Targetable && paid))
                {
                    if (missing==0) missing=now;
                    if (now-missing < (paid?400:1400)) return;
                    if (!recorded && opened!=null)
                    {
                        // Allow delayed inventory packets to arrive before immediate island renewal.
                        if (now-missing<1500) return;
                        recorded=true;
                        opened(chest,beforeOpen is { } start ? game.ReadShards()?.GainFrom(start) : null);
                    }
                    shop=repairEnabled?.Invoke()!=false && repair?.Needed==true;
                    if (renew?.Invoke(shop,now)==true)
                    {
                        Renewing=true;
                        Stop("已确认开箱，准备换岛。");
                        return;
                    }
                    if (paid) phase=Phase.Refill;
                    AfterReward(player,now,inCombat);
                    return;
                }
                missing=0;
                if (now<deadline || game.Occupied || !obj.Targetable) return;
                if (tries>=3) { Stop("开箱未得到确认，未返回。请查看背包和宝箱。"); return; }
                phase=Phase.Open;
            }
            if (!present) { Stop("交互前宝箱已消失，已停止。"); return; }
            if (phase==Phase.Approach)
            {
                if(nav.Active) return;
                var replanned = nav.ConsumeYAxisReplan();
                if(distance>3.8f)
                {
                    // The offset toggled mid-route, so Navigation stopped the old
                    // strategy. Replan once with the current strategy (direct or normal).
                    // `replanned` also covers two quick toggles that return to the
                    // original mode before this tick runs.
                    if(distance<=25f && (replanned || approachWasDirect!=nav.YAxisTravel))
                    {
                        nav.ApproachChest(chest.Position,player,now);
                        if (!nav.Active) { Stop("无法走到宝箱附近，已停止。"); return; }
                        approachWasDirect=nav.YAxisTravel;
                        Status="Y 轴偏移已切换，正在重新接近财宝箱。";
                        return;
                    }
                    Stop("无法走到宝箱附近，已停止。"); return;
                }
                phase=Phase.Open;
                next=now+400;
                return;
            }
            if(game.Occupied || !obj.Targetable || mesh.Busy) return;
            if(distance>3.8f)
            {
                if(distance>25) { Stop("已离开宝箱附近，已停止。"); return; }
                nav.ApproachChest(chest.Position,player,now);
                if (!nav.Active) { Stop("无法接近宝箱，请手动开箱。"); return; }
                phase=Phase.Approach;
                approachWasDirect=nav.YAxisTravel;
                return;
            }
            if (game.Mounted)
            {
                if (++dismounts>2) { Stop("无法下坐骑，请手动开箱。"); return; }
                game.Dismount();
                next=now+1600;
                return;
            }
            if (++tries>3) { Stop("宝箱不可交互，未返回。"); return; }
            if (opened!=null) beforeOpen??=game.ReadShards();
            previousGil=game.Gil;
            if (!game.Interact(obj)) { next=now+800; return; }
            deadline=now+3600;
            phase=Phase.Verify;
            Status=$"正在确认{chest.Name}财宝箱是否开启…";
            return;
        }
        if (phase==Phase.Repair)
        {
            if (inCombat)
            {
                interactionPaused??=now;
                if (hunt.North && now-interactionPaused>=30000)
                { SkipNorth("开箱前持续进战，放弃本箱",now); return; }
                Status="已到修理工附近，脱战后继续修理。";
                return;
            }
            if (interactionPaused is { } since)
            {
                repair!.PauseFor(now-since);
                interactionPaused=null;
                Status="正在修理当前穿戴的装备。";
            }
            var result=repair!.Tick(player,now);
            if (result==RepairState.Failed) { Stop("未确认装备修理成功，请检查修理窗口或金币。"); return; }
            if (result==RepairState.Done)
            {
                shop=false;
                triedReturnWarp=false;
                reroutes=0;
                switchingRegion=PrepareNextRegion?.Invoke(now)==true;
                if (switchingRegion)
                {
                    timedReturn=false;
                    nav.ChooseHome(scatter?.Invoke()==true);
                }
                Status="装备已修好，准备返回南兔。";
                GoHome(player,now);
            }
            return;
        }
        if (phase==Phase.Mount)
        {
            if (!shop && AtHome(player)) { Complete(inCombat); return; }
            if (now-mountStarted>25000) { Stop("返程前角色或寻路仍忙碌，请手动返回。"); return; }
            if (mesh.Busy) return;
            if (!mount!.Ready(now,inCombat)) { Status=mount.Status; return; }
            Status=lost ? "幸福兔已消失，准备返回刷新点。" : shop ? "准备前往调查队的修理工。" : mount.Walking ? "无法召唤坐骑，准备步行返回。" : "已骑上坐骑，准备返回南兔刷新点。";
            phase=Phase.Home;
            next=now+400;
            return;
        }
        if (phase==Phase.Home)
        {
            if (now-mountStarted>30000) { Stop("返程前角色仍忙碌，请手动返回。"); return; }
            if (game.Occupied || mesh.Busy) return;
            if (!shop && AtHome(player)) { Complete(inCombat); return; }
            if (!inCombat && !mount!.Walking && !game.Mounted) { phase=Phase.Mount; return; }
            if (TryStartReturnWarp(player,now,shop,false)) return;
            if (shop) nav.ToRepair(player,now); else nav.ReturnHome(player,now,rushSouth);
            if (!nav.Active) { Stop("无法开始返回。"+nav.Status); return; }
            Status=lost ? "幸福兔已消失，正在返回刷新点。" : shop ? "正在前往调查队的修理工。" : game.Mounted ? "正在骑乘前往南兔刷新点。" : "坐骑不可用，正在步行返回南兔刷新点。";
            phase=Phase.Return;
            return;
        }
        if (phase==Phase.Return && !nav.Active)
        {
            if (shop && Vector3.Distance(player,RepairTrip.Shop)<=4)
            {
                phase=Phase.Repair;
                Status="正在修理当前穿戴的装备。";
                return;
            }
            if (!shop && AtHome(player)) { Complete(inCombat); return; }
            if ((nav.Stalled || nav.NoRoute) && !mesh.Busy && reroutes++==0)
            {
                if (!shop) nav.ChooseHome(false);
                if (shop) nav.ToRepair(player,now); else nav.ReturnHome(player,now,rushSouth);
                if (nav.Active) return;
            }
            Stop($"{(shop?"前往修理工":"返回")}途中停止。{nav.Status}");
        }
    }

    private bool AtHome(Vector3 p) => Vector3.Distance(p,nav.Home)<=6;
}
