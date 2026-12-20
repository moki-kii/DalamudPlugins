using System.Numerics;

namespace PyrosBunny.Core;

internal interface IFateBattle
{
    bool Running { get; }
    NorthCasts ReadNorthCasts()=>default;
    string? Problem => null;
    bool Casting => false;
    bool Delegated => false;
    bool HoldingTenChiJin => false;
    SyncState Sync { get; }
    void RequestSync();
    IEnumerable<FateUnit> Nearby();
    IEnumerable<FateUnit> Attackers();
    bool Defend(FateUnit attacker);
    int LastHits => 0;
    uint Job { get; }
    float PreferredRange => float.MaxValue;
    AreaShape BasicArea { get; }
    bool TrySprint();
    bool PreparePet(long now)=>false;
    bool TryDash(FateUnit foe,IReadOnlyList<FateUnit> units,Vector3 destination,Func<Vector3,Vector3?> ground)=>false;
    bool AttackMoving(CombatAim aim,IReadOnlyList<FateUnit> units)=>Attack(aim,units);
    bool Attack(CombatAim aim, IReadOnlyList<FateUnit> units);
    void Release();
}

internal sealed partial class FateLoop(Hunt hunt, Navigation nav, ICoffers game, IFateBattle battle, Func<bool>? scatter=null, Func<bool>? spread=null, Func<bool>? dismountAtHome=null, Func<int>? delaySeconds=null, SouthTiming? clock=null, Random? searchRandom=null)
{
    public IWestGate? Gate { get; set; }
    public Func<bool>? UseWarp { get; set; }
    public INavmesh? WarpMesh { get; set; }
    public SouthTiming? Clock { get; set; } = clock;
    public bool Enabled { get; private set; }
    public MagiaTrip? Magia {get;set;}
    public LootRun? RegionTravel {get;set;}
    public bool Warping(long now) => approachWarp.Warping(now) || Magia?.Warping(now)==true;
    public bool Idle(long now) => Enabled && Magia?.Active!=true && !approaching && !fighting && !recovering &&
        !battle.Running && !approachWarp.Active && now >= returnAfter;
    public string Status { get; private set; } = "";
    private readonly FatePosition spacing=new(Random.Shared,hunt);
    private readonly ShardWarper approachWarp=new();
    private bool triedApproachWarp;
    private enum ApproachKind { Hawk, Mechanic, EnterEvent, Search, FiringPosition, InwardDetour }
    private ApproachKind approachKind;
    private bool clearingHawk;
    private long hawkProgress,hawkRetry;
    private ulong delayedHawk;
    private float hawkDistance;
    private ulong focus;
    private long missingSince=-1,searchRetry;
    private bool searched;
    private bool lobsterSeen;
    private long nextDash,dashUntil;
    private long nextAction, nextPath, returnAfter, lastAttack;
    private bool fighting, returning, approaching, recovering;
    private MountRequest? inbound;
    private long inboundSince;
    private int dismounts, approaches, syncAttempts;
    public const int DelayLimit=120;
    private long nextSync, nextSprint, engageAt;
    private Vector3 pathStart;

    public void Start(Vector3 player)
    {
        if (Enabled) return;
        if (hunt.State==HuntState.Outside || hunt.WrongRegion)
        { Status="请进入涌火之地，持有另一区域的兔子时无法开始循环。"; return; }
        approaching=hunt.State==HuntState.Waiting && !NearEvent(player,hunt.North);
        inbound=null;
        approachWarp.Reset();
        triedApproachWarp=false;
        Enabled=true;
        nextAction=nextPath=returnAfter=hawkRetry=0;
        Status=approaching ? "准备前往南兔 FATE。" : "已开启本次南兔循环。";
    }

    // EventRange 7669653 is a cylinder. Sloped terrain must not shrink its horizontal radius.
    internal static bool NearEvent(Vector3 p,bool north=false)=>FateBoundary.Inside(p,FateBoundary.Event,north);

    private void AdvanceApproachWarp(Vector3 player, long now, bool inCombat)
    {
        var result = approachWarp.Tick(player, nav, WarpMesh!, game, Gate!, UseWarp?.Invoke() == true, now, inCombat);
        Status = approachWarp.Status;
        if (result == WarpResult.Working) return;
        triedApproachWarp = true;
        inbound = null;
        if (result == WarpResult.Reached)
            Status = $"已传送至{NorthRoutePlan.ShardName(approachWarp.To)}，准备前往{(hunt.North ? "北兔" : "南兔")}。";
    }

    private void Release()
    {
        if (Magia?.Active==true) Magia.Cancel();
        if (nav.Fighting || returning && nav.Active || approachWarp.Active && nav.HeadingToShard)
            nav.Stop("");
        approachWarp.Reset();
        ResetNorthCasts();
        returning=false;
        ReleaseTarget();
    }

    private void ReleaseTarget()
    {
        if (focus!=0) battle.Release();
        focus=0;
        clearingHawk=false;
        spacing.Reset();
        approaches=0;
    }

    public void Stop(string reason="")
    {
        Magia?.Cancel();
        Enabled=false;
        fighting=recovering=false;
        Release();
        Status=reason;
    }

    public void LeaveEventCombat()
    {
        Release();
        fighting=recovering=false;
        approaching=false;
    }

    public void Tick(Vector3 player, bool locked, bool inCombat, bool hunting, long now)
    {
        if (!Enabled) return;
        if (approachWarp.Active && approachWarp.Sent)
        {
            if (hunt.State==HuntState.Outside || hunt.WrongRegion)
            { Stop("角色或区域已改变，南兔循环已停止。"); return; }
            AdvanceApproachWarp(player,now,inCombat);
            return;
        }
        if (locked || hunt.State==HuntState.Outside || hunt.WrongRegion)
        { Stop("角色或区域已改变，南兔循环已停止。"); return; }
        if (hunt.Guided || hunting)
        {
            LeaveEventCombat();
            Status=hunting ? "本轮寻宝中，返回后继续等待南兔。" : "已获得南兔，正在准备出发。";
            return;
        }
        if (approaching && hunt.North && !approachWarp.Committed && Magia?.Active!=true &&
            RegionTravel is { Active:false } travel && (returning || approachWarp.Active || !nav.Active) &&
            travel.TurnSouth(player,now,inCombat))
        {
            approachWarp.Reset();
            inbound=null;
            approaching=returning=false;
            Status=travel.Status;
            return;
        }
        if (Magia is { } magia && !approachWarp.Active && !returning)
        {
            var refilling=magia.Active;
            if (magia.Tick(player,hunt.North,now,inCombat,battle.Running || fighting || recovering,Gate,WarpMesh,UseWarp?.Invoke()==true))
            {
                Status=magia.Status;
                return;
            }
            if (refilling)
            {
                inbound=null;
                triedApproachWarp=false;
                approaching=!NearEvent(player,hunt.North);
            }
        }
        if (hunt.North && approaching && (returning || approachWarp.Active && nav.HeadingToShard) &&
            nav.Active && inbound?.NeedsRemount(inCombat)==true && approachWarp.FarFromShard(player) &&
            !NearEvent(player,true))
        {
            nav.Stop("");
            approachWarp.Reset();
            inbound=null;
            returning=false;
            Status="前往北兔途中已步行，重新召唤坐骑。";
            return;
        }
        if (approachWarp.Active)
        {
            AdvanceApproachWarp(player,now,inCombat);
            return;
        }
        if (approaching)
        {
            if (returning)
            {
                if (nav.Active) return;
                returning=false;
                if (!NearEvent(player,hunt.North)) { Stop("前往南兔的路线已中断。"); return; }
                if (!inCombat && !battle.Running && Vector3.Distance(player,nav.Home)<=6)
                    MountRequest.ArriveHome(game,dismountAtHome);
            }
            if (!NearEvent(player,hunt.North))
            {
                Status="准备前往南兔，等待寻路就绪。";
                if (!nav.CanAutoStart || game.Occupied) return;
                if (inbound==null)
                {
                    inbound=new(game,now);
                    inboundSince=now;
                    nav.ChooseHome(scatter?.Invoke()==true);
                }
                if (now-inboundSince>30000) { Stop("前往南兔时召唤坐骑超时。"); return; }
                if (!inbound.Ready(now,inCombat)) { Status=inbound.Status; return; }
                if (!triedApproachWarp && Gate!=null && WarpMesh!=null && UseWarp?.Invoke()==true &&
                    NorthRoutePlan.ReturnWarp(player,false,hunt.North) is { } leg &&
                    approachWarp.Start(leg.From,leg.To,player,nav,WarpMesh,now,hunt.North ? "跨区前往北兔" : "跨区前往南兔"))
                {
                    Status=approachWarp.Status;
                    return;
                }
                nav.ReturnHome(player,now);
                returning=nav.Active;
                if (!returning) Stop("未能开始前往南兔。");
                else Status="正在前往南兔 FATE 范围。";
                return;
            }
            approaching=false;
        }
        // Waiting is free movement. Only recover an excursion during the fight
        // or a return already in progress when the event ended.
        var outside=!NearEvent(player,hunt.North);
        if (recovering && !outside && !battle.Running)
        {
            Release();
            recovering=false;
        }
        if (!recovering && (outside && (fighting || battle.Running) ||
            battle.Running && nav.Fighting && approachKind!=ApproachKind.EnterEvent &&
            !FateBoundary.Inside(player,FateBoundary.Warning,hunt.North)))
        {
            Release();
            recovering=true;
            syncAttempts=0;
            nextSync=nextPath=now;
        }
        if (recovering)
        {
            if (!FateBoundary.Inside(player,FateBoundary.Normal,hunt.North))
            {
                Status="接近或越过南兔边界，正在返回圈内。";
                if (!game.Occupied) Approach(player,hunt.Center,now,ApproachKind.EnterEvent);
                return;
            }
            Release();
            recovering=false;
            nextAction=nextPath=nextSync=now;
        }
        if (outside) { Stop("已离开南兔事件范围，循环停止。"); return; }
        if (!battle.Running)
        {
            if (fighting)
            {
                Release();
                fighting=recovering=false;
                returnAfter=now+5000;
            }
            if (hunt.North && ClearHawk(player,now)) return;
            if (!battle.Delegated && battle.Job==27 && !inCombat && now>=returnAfter &&
                !game.Mounted && !game.Occupied && !nav.Active && nav.CanAutoStart && battle.PreparePet(now))
            {
                Status="等待南兔，正在召唤宝石兽。";
                return;
            }
            // Home is a trip destination, not an anchor while waiting inside the FATE.
            Status=now<returnAfter ? "南兔事件已结束，等待发放兔子。" : "等待南兔 FATE 刷新，可在范围内自由移动。";
            return;
        }
        if (!fighting)
        {
            Release();
            fighting=true;
            lobsterSeen=searched=false;
            missingSince=-1;
            searchRetry=0;
            nextDash=dashUntil=0;
            var delay=Math.Clamp(delaySeconds?.Invoke()??0,0,DelayLimit);
            engageAt=(Clock?.RecentStart(now)??now)+delay*1000L;
            nextAction=nextPath=nextSync=now;
            dismounts=syncAttempts=0;
        }
        if (nav.Active && !nav.Fighting) return;
        var sync=battle.Sync;
        if (sync!=SyncState.Outside && game.Mounted)
        {
            if (nav.Fighting) nav.Stop("");
            if (game.Occupied) return;
            Status="已进入南兔事件，正在下坐骑。";
            if (now>=nextAction)
            {
                if (++dismounts>3) { Stop("无法下坐骑，南兔循环已停止。"); return; }
                game.Dismount();
                nextAction=now+1500;
            }
            return;
        }
        dismounts=0;
        if (sync!=SyncState.Ready)
        {
            if (focus!=0 || nav.Fighting && approachKind!=ApproachKind.EnterEvent) Release();
            if (sync==SyncState.Outside)
            {
                Status="等待进入南兔 FATE 等级同步范围。";
                if (!game.Occupied && !Navigation.Arrived(player,hunt.Center))
                    Approach(player,hunt.Center,now,ApproachKind.EnterEvent);
                return;
            }
            if (nav.Fighting) nav.Stop("");
            Status="等待南兔等级同步生效。";
            if (game.Occupied || now<nextSync) return;
            if (syncAttempts>=3) { Status="等级同步未确认，请手动同步，确认后自动继续。"; return; }
            syncAttempts++;
            nextSync=now+2500;
            battle.RequestSync();
            Status=$"已请求南兔等级同步（{syncAttempts}/3）。";
            return;
        }
        syncAttempts=0;
        if (hunt.North && HandleNorthCasts(player,now)) return;
        if (now<engageAt)
        {
            Status=$"已同步，距离开始参战还有 {(engageAt-now+999)/1000} 秒。";
            return;
        }
        if (game.Occupied) return;
        var units=battle.Nearby().Where(u=>u.Enemy || u.Player).DistinctBy(u=>u.Id).ToArray();
        if (units.Any(u=>u.Lobster)) lobsterSeen=true;
        if (!units.Any(u=>u.Enemy))
        {
            WaitForEnemy(player,units,now);
            return;
        }
        if (missingSince>=0)
        {
            if (nav.Fighting && approachKind==ApproachKind.Search) nav.Stop("");
            missingSince=-1;
            searched=false;
            nextPath=now;
        }
        if (now<dashUntil) return;
        var singleRange=BasicActions.Range(battle.Job,true);
        var pick=FateTarget.Choose(units,player,singleRange,focus);
        var aim=new CombatAim(pick,0);
        if (!battle.Delegated && pick.Enemy && units.Count(u=>u.Enemy)>=CombatAim.Threshold)
        {
            var best=battle.BasicArea.Best(player,pick,units);
            aim=best.Area ? best : new(pick,best.Hits);
        }
        var hold=battle.HoldingTenChiJin;
        if (hold)
        {
            if (nav.Fighting) nav.Stop("");
            var target=units.Where(u=>u.Enemy && Vector3.Distance(player,u.Position)<=20+u.Radius)
                .OrderBy(u=>u.Id==focus ? -1f : Vector3.DistanceSquared(player,u.Position)).FirstOrDefault();
            if (!target.Enemy) { Status="天地人期间原地等待可攻击目标。"; return; }
            aim=new CombatAim(target,1);
        }
        var foe=aim.Target;
        // The navigation request owns the destination, even while vnavmesh is still planning.
        // When enemies appear during pursuit, keep that leg through retargets and wave gaps.
        var inReach=foe.Enemy && Vector3.Distance(player,foe.Position)<=singleRange+foe.Radius;
        var finishLeg=!battle.Delegated && nav.Fighting &&
            approachKind is ApproachKind.FiringPosition or ApproachKind.InwardDetour;
        if (focus!=foe.Id)
        {
            if (finishLeg) ReleaseTarget();
            else Release();
            focus=foe.Id;
            lastAttack=now;
            nextPath=now;
        }
        if (hold) { Attack(aim,units,now,false); return; }
        if (finishLeg)
        {
            approachKind=ApproachKind.FiringPosition;
            var distance=Vector3.Distance(player,foe.Position)-foe.Radius;
            if (foe.Enemy && nav.IsMoving && nav.Target is { } route && now>=nextDash &&
                distance>=7 && FateMotion.Dash(battle.Job)!=0 && nav.GroundReady)
            {
                nextDash=now+400;
                if (battle.TryDash(foe,units,route.World,nav.CombatGround))
                {
                    nav.Stop("");
                    spacing.Reset();
                    nextPath=nextAction=dashUntil=now+650;
                    nextDash=now+3500;
                    lastAttack=now;
                    Status="已使用位移技能接近敌怪，等待落地。";
                    return;
                }
            }
            var mobileReach=inReach || aim.Area || foe.Enemy && FateMotion.Throw(battle.Job)!=0 &&
                distance<=(battle.Job==39 ? 25 : 20);
            if (!mobileReach)
            {
                lastAttack=now;
                Status="继续前往原定点位，等待敌怪进入射程。";
            }
            if (mobileReach && Attack(aim,units,now,true)) return;
            if (Enabled) SprintOnApproach(player,foe,now);
            return;
        }
        var closeCombo=aim.Area && !battle.Delegated && battle.Job is 37 or 41 && !inReach;
        var range=aim.Area && !closeCombo ? BasicActions.Range(battle.Job,false) : singleRange;
        if (!battle.Delegated && !aim.Area) range=Math.Min(range,battle.PreferredRange);
        if (range<=0) { Stop("当前职业没有可用的基础循环。"); return; }
        if (range>3 && now-lastAttack>9000) range=2.8f;
        var keepArea=aim.Area && !closeCombo && now-lastAttack<=9000;
        if (battle.Casting) return;
        var useSpacing=spread?.Invoke()==true && nav.GroundReady;
        var destination=useSpacing && (!keepArea || inReach)
            ? spacing.Destination(foe,player,range,now,nav.CombatGround,units,keepArea ? battle.BasicArea : null)
            : !keepArea && Vector3.Distance(player,foe.Position)>range+foe.Radius ? foe.Position : (Vector3?)null;
        if (destination.HasValue)
        {
            Status=inReach ? "调整战斗站位，避开附近玩家。" : "接近南兔 FATE 目标。";
            if (nav.IsMoving) lastAttack=now;
            var point=destination.Value;
            if (FateBoundary.Radius(point,hunt.North)>FateBoundary.Normal)
                point=FateBoundary.Inward(foe.Position,range+foe.Radius,hunt.North);
            Approach(player,point,now,ApproachKind.FiringPosition);
            SprintOnApproach(player,foe,now);
            return;
        }
        if (nav.Fighting) nav.Stop("");
        spacing.Reset();
        Attack(aim,units,now,false);
    }

    // Attackers() only returns live, attackable overworld mobs targeting us.
    // Never chase a bee out of the FATE or pull an unengaged pack.
    private bool ClearHawk(Vector3 player,long now)
    {
        var range=BasicActions.Range(battle.Job,true);
        var bee=battle.Attackers().Where(t=>t.Name==7833 && t.Fate==0 &&
            (t.Id!=delayedHawk || now>=hawkRetry) &&
            (Vector3.Distance(player,t.Position)<=range+t.Radius ||
             Vector3.Distance(player,t.Position)<=25 && FateBoundary.Inside(t.Position,FateBoundary.Normal,true)))
            .OrderBy(t=>Vector3.DistanceSquared(player,t.Position)).FirstOrDefault();
        if (bee.Id==0 || range<=0)
        {
            if (clearingHawk)
            {
                if (nav.Fighting && approachKind==ApproachKind.Hawk) nav.Stop("");
                ReleaseTarget();
                nextPath=now;
            }
            return false;
        }
        if (game.Occupied || battle.Casting || nav.Active && !nav.Fighting) return true;
        var distance=Vector3.Distance(player,bee.Position);
        if (focus!=bee.Id)
        {
            ReleaseTarget();
            focus=bee.Id;
            clearingHawk=true;
            hawkProgress=now;
            hawkDistance=distance;
            nextPath=now;
        }
        if (distance<hawkDistance-1)
        {
            hawkDistance=distance;
            hawkProgress=now;
        }
        if (now-hawkProgress>=10000)
        {
            // An unreachable bee should not monopolize the FATE.
            delayedHawk=bee.Id;
            hawkRetry=now+3000;
            if (nav.Fighting && approachKind==ApproachKind.Hawk) nav.Stop("");
            ReleaseTarget();
            return false;
        }
        Status="优先清理正在攻击自己的涌火鹰蜂。";
        if (game.Mounted)
        {
            if (now>=nextAction) { game.Dismount(); nextAction=now+1000; }
            return true;
        }
        var reach=range+bee.Radius;
        if (distance>reach)
        {
            if (nav.Fighting && (approachKind!=ApproachKind.Hawk ||
                Vector3.Distance(nav.Target!.Value.World,bee.Position)>reach)) nav.Stop("");
            if (now>=nextPath && nav.CanAutoStart && !battle.HoldingTenChiJin)
            {
                nextPath=now+900;
                if (nav.CombatGround(bee.Position) is { } ground &&
                    FateBoundary.Inside(ground,FateBoundary.Normal,true))
                {
                    approachKind=ApproachKind.Hawk;
                    nav.Engage(ground,player,now,true);
                }
            }
            return true;
        }
        if (nav.Fighting) nav.Stop("");
        if (now>=nextAction)
        {
            nextAction=now+250;
            if (battle.Defend(bee)) hawkProgress=lastAttack=now;
            if (battle.Problem is { } issue) Stop(issue);
        }
        return true;
    }

    private bool Attack(CombatAim aim,IReadOnlyList<FateUnit> units,long now,bool moving)
    {
        if (now<nextAction) return false;
        nextAction=now+250;
        var used=moving ? battle.AttackMoving(aim,units) : battle.Attack(aim,units);
        if (used) { lastAttack=now; approaches=0; }
        if (battle.Problem is { } issue) { Stop(issue); return false; }
        if (now-lastAttack>30000) { Stop("持续无法出招，南兔循环已停止。"); return false; }
        var hits=used && battle.LastHits>0 ? battle.LastHits : aim.Hits;
        Status=now-lastAttack>9000 ? "未能出招，请检查技能、视线及目标。" :
            battle.Delegated ? "已选中事件怪，技能由输出插件负责。" :
            hits>=CombatAim.Threshold ? $"群体攻击，预计命中 {hits} 只南兔事件怪。" : "正在单体攻击南兔事件怪。";
        if (moving) Status=used ? "移动中 · "+Status : "前往原定点位，等待可用瞬发技能。";
        return used;
    }

    private void WaitForEnemy(Vector3 player,IReadOnlyList<FateUnit> units,long now)
    {
        if (missingSince<0)
        {
            missingSince=now;
            // Sample once per gap, never on each framework update.
            searchRetry=now+(searchRandom??Random.Shared).Next(15000,25001);
            ReleaseTarget();
        }
        if (lobsterSeen || battle.HoldingTenChiJin)
        {
            if (nav.Fighting) nav.Stop("");
            Status=lobsterSeen ? "涌火龙虾阶段已无可攻击目标，原地等待事件结束。" : "天地人期间原地等待可攻击目标。";
            return;
        }
        // Keep the committed leg through a brief object-table gap only.
        if (nav.Fighting && approachKind!=ApproachKind.Search && now-missingSince>=1000) nav.Stop("");
        Status="等待下一波南兔事件怪。";
        if (nav.Fighting && approachKind==ApproachKind.Search)
        {
            Status="正在向南兔场地中心搜索敌怪。";
            return;
        }
        if (FateBoundary.Radius(player,hunt.North)<=20) searched=true;
        if (searched || now<searchRetry || !nav.CanAutoStart || battle.Casting) return;
        searchRetry=now+10000;
        var goal=spacing.Search(units,nav.CombatGround);
        nav.Engage(goal,player,now);
        if (nav.Fighting)
        {
            approachKind=ApproachKind.Search;
            Status="正在向南兔场地中心搜索敌怪。";
        }
    }

    private void SprintOnApproach(Vector3 player,FateUnit foe,long now)
    {
        if (now<nextSprint || !nav.Fighting || !nav.IsMoving || game.Mounted || game.Occupied || battle.Casting ||
            nav.Target is not { } path || Vector3.Distance(player,path.World)<8 ||
            Vector3.DistanceSquared(path.World,foe.Position)>=Vector3.DistanceSquared(player,foe.Position)) return;
        nextSprint=now+(battle.TrySprint() ? 60000 : 1000);
    }

    private void Approach(Vector3 player,Vector3 to,long now,ApproachKind kind)
    {
        if (now<nextPath) return;
        if (nav.Fighting && approachKind==ApproachKind.InwardDetour) return;
        if (nav.BoundaryBlocked && !nav.Active && approaches>=4)
        {
            Status="圈边暂无安全路线，等待目标移动后重试。";
            approaches=0;
            nextPath=now+2000;
            return;
        }
        if (kind!=ApproachKind.EnterEvent && nav.BoundaryBlocked && !nav.Active)
        {
            spacing.Reset();
            // Retry from the inside instead of repeatedly following the same detour.
            if (FateBoundary.Radius(player,hunt.North)>5)
            {
                var inner=Vector3.Lerp(player,hunt.Center,0.5f);
                to=nav.CombatGround(inner) ?? hunt.Center;
                kind=ApproachKind.InwardDetour;
            }
        }
        if (kind!=ApproachKind.EnterEvent && Navigation.Arrived(player,to) &&
            Locator.Horizontal(player-to)<=0.5f)
        {
            if (nav.Fighting) nav.Stop("");
            return;
        }
        if (nav.Fighting && Vector3.Distance(nav.Target!.Value.World,to)>4) nav.Stop("");
        if (nav.Active || !nav.CanAutoStart) return;
        // Replanning for a moving enemy is normal. Count only requests without movement.
        if (Vector3.DistanceSquared(player,pathStart)>4) approaches=0;
        if (++approaches>6) { Stop("连续无法移动，南兔循环已停止。"); return; }
        pathStart=player;
        nav.Engage(to,player,now);
        approachKind=kind;
        nextPath=now+1100;
    }
}
