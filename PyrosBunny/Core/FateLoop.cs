using System.Numerics;

namespace PyrosBunny.Core;

internal interface IFateBattle
{
    bool Running { get; }
    string? Problem => null;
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

internal sealed class FateLoop(Hunt hunt, Navigation nav, ICoffers game, IFateBattle battle, Func<bool>? scatter=null, Func<bool>? spread=null, Func<bool>? dismountAtHome=null, Func<int>? delaySeconds=null, SouthTiming? clock=null)
{
    public bool Enabled { get; private set; }
    public string Status { get; private set; } = "";
    private readonly FatePosition spacing=new(Random.Shared);
    private enum ApproachKind { EnterEvent, Follow, FiringPosition, InwardDetour }
    private ApproachKind approachKind;
    private ulong focus,followRabbit;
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
        if (hunt.State is HuntState.Outside or HuntState.North)
        { Status="请进入涌火之地，持有北兔时无法开始南兔循环。"; return; }
        approaching=hunt.State==HuntState.Waiting && !NearEvent(player);
        inbound=null;
        Enabled=true;
        nextAction=nextPath=returnAfter=0;
        Status=approaching ? "准备前往南兔 FATE。" : "已开启本次南兔循环。";
    }

    // EventRange 7669653 is a cylinder. Sloped terrain must not shrink its horizontal radius.
    internal static bool NearEvent(Vector3 p)=>FateBoundary.Inside(p,FateBoundary.Event);

    private void Release()
    {
        if (nav.Fighting || returning && nav.Active) nav.Stop("");
        returning=false;
        followRabbit=0;
        ReleaseTarget();
    }

    private void ReleaseTarget()
    {
        if (focus!=0) battle.Release();
        focus=0;
        spacing.Reset();
        approaches=0;
    }

    public void Stop(string reason="")
    {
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
        if (locked || hunt.State is HuntState.Outside or HuntState.North)
        { Stop("角色或区域已改变，南兔循环已停止。"); return; }
        if (hunt.State==HuntState.South || hunting)
        {
            LeaveEventCombat();
            Status=hunting ? "本轮寻宝中，返回后继续等待南兔。" : "已获得南兔，正在准备出发。";
            return;
        }
        if (approaching)
        {
            if (returning)
            {
                if (nav.Active) return;
                returning=false;
                if (!NearEvent(player)) { Stop("前往南兔的路线已中断。"); return; }
                if (!inCombat && !battle.Running && Vector3.Distance(player,nav.Home)<=6)
                    MountRequest.ArriveHome(game,dismountAtHome);
            }
            if (!NearEvent(player))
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
        var outside=!NearEvent(player);
        if (recovering && !outside && !battle.Running)
        {
            Release();
            recovering=false;
        }
        if (!recovering && (outside && (fighting || battle.Running) ||
            battle.Running && nav.Fighting && approachKind!=ApproachKind.EnterEvent &&
            !FateBoundary.Inside(player,FateBoundary.Warning)))
        {
            Release();
            recovering=true;
            syncAttempts=0;
            nextSync=nextPath=now;
        }
        if (recovering)
        {
            if (!FateBoundary.Inside(player,FateBoundary.Normal))
            {
                Status="接近或越过南兔边界，正在返回圈内。";
                if (!game.Occupied) Approach(player,Hunt.SouthSpawn,now,ApproachKind.EnterEvent);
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
            lobsterSeen=false;
            nextDash=dashUntil=0;
            var delay=Math.Clamp(delaySeconds?.Invoke()??0,0,DelayLimit);
            engageAt=(clock?.RecentStart(now)??now)+delay*1000L;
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
            if (focus!=0 || nav.Fighting && approachKind==ApproachKind.FiringPosition) Release();
            if (sync==SyncState.Outside)
            {
                Status="等待进入南兔 FATE 等级同步范围。";
                if (!game.Occupied && !Navigation.Arrived(player,Hunt.SouthSpawn))
                    Approach(player,Hunt.SouthSpawn,now,ApproachKind.EnterEvent);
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
        if (now<engageAt)
        {
            Status=$"已同步，距离开始参战还有 {(engageAt-now+999)/1000} 秒。";
            return;
        }
        if (game.Occupied) return;
        var units=battle.Nearby().Where(u=>u.Enemy || u.Friend).DistinctBy(u=>u.Id).ToArray();
        if (units.Any(u=>u.Lobster)) lobsterSeen=true;
        if (lobsterSeen && !units.Any(u=>u.Enemy))
        {
            Release();
            Status="涌火龙虾阶段已无可攻击目标，原地等待事件结束。";
            return;
        }
        if (now<dashUntil) return;
        var singleRange=BasicActions.Range(battle.Job,true);
        var pick=FateTarget.Choose(units,player,singleRange,focus);
        var aim=new CombatAim(pick.Enemy,0);
        if (!battle.Delegated && pick.Enemy.Enemy && units.Count(u=>u.Enemy)>=CombatAim.Threshold)
        {
            var best=battle.BasicArea.Best(player,pick.Enemy,units);
            aim=best.Area ? best : new(pick.Enemy,best.Hits);
            pick=pick with { Enemy=aim.Target };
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
        var followed=followRabbit==0 ? default : units.FirstOrDefault(u=>u.Id==followRabbit && u.Kind==UnitKind.Rabbit);
        if (followed.Id!=0 && nav.Fighting && nav.Target is { } leg &&
            !FateMotion.BehindGuide(player,followed,leg.World))
        {
            nav.Stop("");
            nextPath=now;
            followRabbit=0;
        }
        var finishLeg=!battle.Delegated && nav.Fighting &&
            (approachKind is ApproachKind.FiringPosition or ApproachKind.InwardDetour || approachKind==ApproachKind.Follow && foe.Enemy);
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
                distance>=7 && FateMotion.Dash(battle.Job)!=0 && nav.GroundReady &&
                FateMotion.BehindGuide(player,followed,foe.Position))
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
            if (Enabled) SprintWhenFollowing(player,units,now);
            return;
        }
        if (foe.Id==0 && pick.Guide.Id==0)
        {
            Release();
            Status="南兔 FATE 进行中，等待下一波目标。";
            return;
        }
        if (foe.Id==0)
        {
            Status="等待下一波，跟随附近的兔子或玩家。";
            if (FateTarget.ShouldFollow(player,pick.Guide))
            {
                Approach(player,FateMotion.Behind(player,pick.Guide),now,ApproachKind.Follow);
                if (nav.Fighting && approachKind==ApproachKind.Follow)
                    followRabbit=pick.Guide.Kind==UnitKind.Rabbit ? pick.Guide.Id : 0;
                SprintWhenFollowing(player,units,now);
            }
            else if (nav.Fighting) nav.Stop("");
            return;
        }
        var closeCombo=aim.Area && !battle.Delegated && battle.Job is 37 or 41 && !inReach;
        var range=aim.Area && !closeCombo ? BasicActions.Range(battle.Job,false) : singleRange;
        if (!battle.Delegated && !aim.Area) range=Math.Min(range,battle.PreferredRange);
        if (range<=0) { Stop("当前职业没有可用的基础循环。"); return; }
        if (range>3 && now-lastAttack>9000) range=2.8f;
        // Don't give up a usable group shot to move to a different firing position.
        var destination=aim.Area && !closeCombo && now-lastAttack<=9000 ? null : spread?.Invoke()==true && nav.GroundReady
            ? spacing.Destination(pick,player,range,now,nav.CombatGround)
            : Vector3.Distance(player,foe.Position)>range+foe.Radius ? pick.Approach(player) : (Vector3?)null;
        if (destination.HasValue)
        {
            Status=pick.Guide.Id!=0 ? "接近友方正在攻击的南兔目标。" : "接近南兔 FATE 目标。";
            if (nav.IsMoving) lastAttack=now;
            var point=destination.Value;
            if (FateBoundary.Radius(point)>FateBoundary.Normal)
                point=FateBoundary.Inward(foe.Position,range+foe.Radius);
            Approach(player,point,now,ApproachKind.FiringPosition);
            SprintWhenFollowing(player,units,now);
            return;
        }
        if (nav.Fighting) nav.Stop("");
        spacing.Reset();
        Attack(aim,units,now,false);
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

    private void SprintWhenFollowing(Vector3 player,IReadOnlyList<FateUnit> units,long now)
    {
        if (now<nextSprint || !nav.Fighting || !nav.IsMoving ||
            nav.Target is not { } path || game.Mounted || game.Occupied) return;
        var rabbit=units.Where(u=>u.Friend && u.Kind==UnitKind.Rabbit)
            .OrderBy(u=>Vector3.DistanceSquared(player,u.Position)).FirstOrDefault();
        if (rabbit.Id==0 || !FateTarget.ShouldFollow(player,rabbit) ||
            Vector3.DistanceSquared(path.World,rabbit.Position)>=Vector3.DistanceSquared(player,rabbit.Position)) return;
        nextSprint=now+(battle.TrySprint() ? 60000 : 1000);
    }

    private void Approach(Vector3 player,Vector3 to,long now,ApproachKind kind)
    {
        if (now<nextPath) return;
        if (kind==ApproachKind.Follow) to=FateBoundary.Inward(to);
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
            if (FateBoundary.Radius(player)>5)
            {
                var inner=Vector3.Lerp(player,Hunt.SouthSpawn,0.5f);
                to=nav.CombatGround(inner) ?? Hunt.SouthSpawn;
                kind=ApproachKind.InwardDetour;
            }
        }
        if (kind!=ApproachKind.EnterEvent && Navigation.Arrived(player,to) &&
            (kind==ApproachKind.Follow || Locator.Horizontal(player-to)<=0.5f))
        {
            if (nav.Fighting) nav.Stop("");
            return;
        }
        if (nav.Fighting && Vector3.Distance(nav.Target!.Value.World,to)>4) nav.Stop("");
        if (nav.Active || !nav.CanAutoStart) return;
        // Replanning for a moving ally is normal. Count only requests without movement.
        if (Vector3.DistanceSquared(player,pathStart)>4) approaches=0;
        if (++approaches>6) { Stop("连续无法移动，南兔循环已停止。"); return; }
        pathStart=player;
        followRabbit=0;
        nav.Engage(to,player,now);
        approachKind=kind;
        nextPath=now+1100;
    }
}
