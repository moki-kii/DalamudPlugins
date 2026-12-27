using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.UI;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private BirdSite? birdSite;
    private readonly List<BirdHazard> birdHazards=new();
    private readonly Dictionary<ulong,BirdHazard> bombTracked=new();
    private readonly HashSet<(uint,uint)> birdObjects=new();
    private readonly HashSet<ulong> loggedStaleBombs=new();
    private double scanBirdAt,evadeSince,birdNext,blockedSince,nextDodgeRetry;
    private Vector3? escapeTo;
    private double lastBombScan,nextBirdBypass;
    private Vector3 lastBombObserver;
    private Vector3[] birdChain=[];
    private ulong rescueId;
    private bool arrived;
    private int rescueAttempts;
    private long birdSlot=-1;
    private int birdRestarts;
    private bool returningToDesk;
    private const double BirdSettle=.095;
    private double birdSprintUntil, nextEscapeCheck, escapeLock;
    private float BirdSpeed=>Math.Max(6f,currentPace.Top());

    // Check two successive exits before committing to a small platform.
    // This is a time budget only. Actual launches still use the normal trajectory solver.
    private bool BirdTrap(Vector3 pos,Vector3 goal,double now)
    {
        var path=route!;
        if(step+1>=path.Steps.Length || birdHazards.Count==0)return false;
        double arrival=now;
        Vector3 prev=pos;
        for(int i=step;i<=step+1 && i+1<path.Steps.Length;i++)
        {
            var p=i==step?goal:path.Steps[i].Point;
            var next=path.Steps[i+1];
            double Leg(Vector3 a,Vector3 b,bool jump)=>jump
                ? Math.Max(.76,JumpRecorder.Horizontal(a,b)/BirdSpeed+.17)
                : JumpRecorder.Horizontal(a,b)/BirdSpeed+.08;
            arrival+=Leg(prev,p,path.Steps[i].Action==LeapAction.Jump);
            double leave=Leg(p,next.Point,next.Action==LeapAction.Jump)+BirdSettle;
            foreach(var b in birdHazards)
            {
                if(!Bird.Trapped(pos,p,next.Point,b,arrival,leave))continue;
                // A later bottleneck can be handled on a safe intermediate platform.
                if(i>step && Bird.Distance(goal,b)>Bird.BombRadius+.18f)continue;
                trace.State("BIRD_LOOKAHEAD",$"step={step} trap={i} bomb={b.Id:X}",1,
                    $" arrival={arrival-now:F2} exit={leave:F2} impact={Bird.ImpactIn(b,now):F2}");
                return true;
            }
            prev=p;arrival+=BirdSettle;
        }
        return false;
    }

    private double nextBirdPreview;
    private void PreviewBirdSprint(Vector3 pos,double t)
    {
        if(t<nextBirdPreview || t<nextSprint || birdSprintUntil>t ||
           currentPace is Pace.Unknown or Pace.Sprint || plan!=null || retreat!=null || escapeTo!=null)return;
        var path=route!;
        int i=step;
        if(path.Steps[i].Action==LeapAction.Walk && JumpRecorder.Horizontal(pos,path.Steps[i].Point)<2.4f)i++;
        if(i>=path.Steps.Length || path.Steps[i].Action!=LeapAction.Jump)return;
        nextBirdPreview=t+.20;
        var from=i==step?pos:path.Steps[i-1].Point;
        var goal=path.Steps[i].Point;
        if(!Bird.SummitSprint(path,i) && RouteJump(from,goal,currentPace.Top(),out _))return;
        if(!RouteJump(from,goal,Pace.Sprint.Top(),out var lift) ||
           birdHazards.Any(b=>Bird.JumpThreat(from,lift,goal,b,t+.25,Pace.Sprint.Top())))return;
        if(SendSprint(t))trace.Event("BIRD_PRESPRINT",$"step={step} jump={i} distance={JumpRecorder.Horizontal(from,goal):F2}");
    }

    private bool EscapeJump(Vector3 pos,Vector3 goal,double t)
    {
        if(t<nextEscapeCheck || !motion.Ready || !IsGrounded(pos) ||
           JumpRecorder.Horizontal(pos,goal)<1.2f)return false;
        nextEscapeCheck=t+.12;
        var axis=Vector3.Normalize(Ballistics.Flat(goal-pos));
        var side=Vector3.Cross(Vector3.UnitY,axis);
        // Prefer the far edge or a lateral exit on the same supported platform.
        foreach(var offset in new[]{0f,.38f,.68f,.95f})
        foreach(var lateral in new[]{0f,.42f,-.42f})
        {
            var aim=goal+offset*axis+lateral*side;
            if(!Ground(aim,out var g,.28f,.58f,.14f) || Math.Abs(g.Y-goal.Y)>.14f ||
               !SupportedLanding(g) || !SupportedLanding(g+.25f*axis) || !SupportedLanding(g-.25f*axis) ||
               !SupportedLanding(g+.25f*side) || !SupportedLanding(g-.25f*side) ||
               (JumpRecorder.Horizontal(g,goal)>.05f && !WalkSurface(g,goal,out _)) || SlopeAt(pos,g))continue;
            if(birdHazards.Any(b=>Bird.Distance(g,b)<=b.Radius+.20f && Bird.WillDetonateSoon(b,1.85,t)))continue;
            if(!RouteJump(pos,g,BirdSpeed,out var lift) ||
               birdHazards.Any(b=>Bird.JumpThreat(pos,lift,g,b,t,BirdSpeed)))continue;
            detourGoal=g;blockedSince=0;
            trace.Event("BIRD_ESCAPE_JUMP",$"step={step} from={pos:F2} landing={g:F2} speed={BirdSpeed:F1}");
            return true;
        }
        return false;
    }

    private void RetryBird()
    {
        if(birdRestarts>=2 || rescueId!=0 || !Schedule.Open(Gate.Bird,now-birdSlot))
        { EndLeap("已掉出营救平台，停止本场自动重试");return; }
        birdRestarts++;
        EndLeap($"掉出平台，返回报名点重试 {birdRestarts}/2");
        trace.Event("BIRD_RETRY",$"attempt={birdRestarts}");
        ResetJoin();handled=-1;joining=Gate.Bird;
        returningToDesk=true;
        nextClick=now+1;
    }
    private void StartBird(uint marker,int location)
    {
        if(leapRunning || !session.Running || playing!=Gate.Bird)return;
        var site=Bird.Site(marker,location);
        if(site==null){leapMessage="未识别小雏鸟场地";return;}
        ResetMotion();recorder.Reset();InitPaces();
        route=Bird.Load().Single(r=>r.Duty==site.Marker);
        ResetWalk();birdSite=site;
        captureZone=144;capturePlayer=PlayerState.ContentId;
        step=retries=recoveries=rescueAttempts=0;
        failedStep=-1;failedStepCount=0;
        nextRecoverAt=nextTryAt=nextDodgeRetry=0;detourGoal=null;
        leapRunning=true;walking=attempting=arrived=false;
        escapeTo=null;rescueId=0;
        nextBirdPreview=birdSprintUntil=nextEscapeCheck=escapeLock=evadeSince=0;
        scanBirdAt=blockedSince=birdNext=lastBombScan=nextBirdBypass=0;birdChain=[];
        birdHazards.Clear();bombTracked.Clear();birdObjects.Clear();loggedStaleBombs.Clear();
        leapSince=stepSince=ClockSeconds();
        leapMessage=site.Name+" · 等待进入平台";
        trace.Event("BIRD_START",$"site={site.Name} steps={route.Steps.Length} start={route.Steps[0].Point:F2} end={route.Steps[^1].Point:F2}");
    }

    private void ObserveBombs(GFateDirector* director,Vector3 playerPos,double time)
    {
        if(time<scanBirdAt)return;
        scanBirdAt=time+.075;
        bool continuous=lastBombScan>0 && time-lastBombScan<.25 && Vector3.Distance(playerPos,lastBombObserver)<2;
        lastBombScan=time;lastBombObserver=playerPos;
        var summit=route!.Steps[^1].Point;
        foreach(var o in Objects)
        {
            if(o.ObjectKind is not (ObjectKind.EventObj or ObjectKind.BattleNpc or ObjectKind.EventNpc or ObjectKind.AreaObject) ||
                o.Address==0 || Bird.Attendant(o.BaseId) || Bird.Chick(o.BaseId) ||
                JumpRecorder.Horizontal(o.Position,summit)>24 || o.Position.Y<route.Steps[0].Point.Y-2) continue;
            var actor=(NativeActor*)o.Address;
            uint gimmick=actor->GimmickId;
            bool tracked=o.EntityId is not (0 or 0xE0000000) && director->ObjectIds.Contains(o.EntityId);
            var name=o.Name.TextValue;
            bool knownBomb=o.BaseId==Bird.BombBaseId ||
                name.Contains("炸弹") || name.Contains("爆弹") || name.Contains("爆弾") ||
                name.Contains("Bomb",StringComparison.OrdinalIgnoreCase);
            bool casting=false;
            uint castAction=0;
            float castElapsed=0,castTotal=0;
            Vector3 center=o.Position;
            if(o.ObjectKind==ObjectKind.BattleNpc && o is IBattleChara caster && caster.IsCasting)
            {
                casting=true;
                castAction=caster.CastActionId;
                castElapsed=caster.CurrentCastTime;
                castTotal=caster.TotalCastTime;
                Vector3 location=((FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)o.Address)->CastInfo.TargetLocation;
                if(float.IsFinite(location.LengthSquared()) && JumpRecorder.Horizontal(location,summit)<24 &&
                   location.LengthSquared()>1)
                    center=location;
                knownBomb=true;
            }
            if(o.ObjectKind==ObjectKind.AreaObject && tracked) knownBomb=true;
            if(birdObjects.Add((o.BaseId,gimmick)))
                trace.Event("BIRD_OBJECT",$"kind={o.ObjectKind} base={o.BaseId} gimmick={gimmick} tracked={tracked} suspect={knownBomb} targetable={o.IsTargetable} draw={actor->DrawObject!=null} state={actor->EventState} pos={center:F2}");
            if(!knownBomb) continue;
            bool active=actor->DrawObject!=null || casting;
            bool hasPrev=bombTracked.TryGetValue(o.GameObjectId,out var prev);
            bool same=hasPrev && time-prev.LastSeen<.25 && prev.BaseId==o.BaseId &&
                Vector3.Distance(prev.Position,center)<.5f && !(active && !prev.Active && time-prev.FirstSeen>.35);
            double firstSeen=same ? prev.FirstSeen : time;
            if(hasPrev && !same)loggedStaleBombs.Remove(o.GameObjectId);
            bool observed=hasPrev ? prev.ObservedSpawn && continuous && active && prev.Active && !casting && time-prev.LastSeen<.25 && Vector3.Distance(prev.Position,center)<.5f :
                continuous && time-leapSince>1 && active && Vector3.Distance(playerPos,center)<19 && !casting;
            // Nearby spawn may enter the object table a frame before its draw object.
            if(same && !prev.Active && active && !casting && !prev.Casting &&
               time-firstSeen<=.35 && time-prev.LastSeen<.2 && continuous && time-leapSince>1 &&
               Vector3.Distance(playerPos,center)<19 && Vector3.Distance(prev.Position,center)<.5f)
            {
                observed=true;
                trace.Event("BIRD_VISIBLE",$"id={o.GameObjectId:X} delay={time-firstSeen:F2}");
            }
            var entry=new BirdHazard(o.GameObjectId,o.BaseId,center,firstSeen,time,casting,castAction,castElapsed,castTotal,Bird.BombRadius,active,observed,birdSite==Bird.Pillar);
            if(!hasPrev)
            {
                trace.Event("BIRD_BOMB_SPAWN",$"id={o.GameObjectId:X} base={o.BaseId} kind={o.ObjectKind} pos={center:F2} draw={actor->DrawObject!=null} state={actor->EventState} cast={casting} action={castAction} total={castTotal:F2} fresh={observed} site={birdSite?.Name}");
            }
            else if(casting && (!prev.Casting || prev.CastActionId!=castAction))
            {
                trace.Event("BIRD_BOMB_CAST",$"id={o.GameObjectId:X} base={o.BaseId} action={castAction} elapsed={castElapsed:F2} total={castTotal:F2} pos={center:F2}");
            }
            if(hasPrev && prev.Casting && !casting)
                trace.Event("BIRD_CAST_END",$"id={o.GameObjectId:X} action={prev.CastActionId} elapsed={prev.CastElapsed:F2} total={prev.CastTotal:F2} age={entry.Age(time):F2}");
            bombTracked[o.GameObjectId]=entry;
        }
        birdHazards.Clear();
        int localActive=0,localCasting=0;
        foreach(var key in bombTracked.Keys.ToArray())
        {
            var h=bombTracked[key];
            if(time-h.LastSeen>.35)
            {
                trace.Event("BIRD_BOMB_END",$"id={h.Id:X} base={h.BaseId} life={h.LastSeen-h.FirstSeen:F2}s cast={h.Casting} action={h.CastActionId} pos={h.Position:F2}");
                bombTracked.Remove(key);
                loggedStaleBombs.Remove(key);
                continue;
            }
            if(Bird.Spent(h))
            {
                if(loggedStaleBombs.Add(key))
                    trace.Event("BIRD_FUSE_EXPIRED",$"id={h.Id:X} age={h.Age(time):F2} observed={h.ObservedSpawn}");
                continue;
            }
            if(!h.Casting && h.Age(time)>Bird.StaleNoCastSeconds && loggedStaleBombs.Add(key))
                trace.Event("BIRD_BOMB_STALE",$"id={h.Id:X} base={h.BaseId} age={h.Age(time):F1}s pos={h.Position:F2}");
            birdHazards.Add(h);
            if(Math.Abs(h.Position.Y-playerPos.Y)<=Bird.VerticalWindow && Bird.WillDetonateSoon(h,1.2,time))
            {
                localActive++;
                if(h.Casting) localCasting++;
            }
        }
        trace.State("BIRD_SCAN",$"total={birdHazards.Count} local={localActive} casting={localCasting} types={birdObjects.Count}",5);
    }

    // Never initiate a dodge in mid-air. A jump already sent must release
    // the navigation input through TickTrial before a new move is considered.
    private bool BirdFrame(JumpFrame frame)
    {
        var t=frame.Time;var pos=frame.Position;
        var mgr=GoldSaucerManager.Instance();
        var director=mgr==null?null:mgr->CurrentGFateDirector;
        if(director!=null && (Gate)director->GateType==Gate.Bird &&
            !director->Flags.HasFlag(GFateDirectorFlag.IsFinished) && arrived && rescueId==0 &&
            pos.Y<route!.Steps[0].Point.Y-1.25f && frame.Flags==0 &&
            (!director->Flags.HasFlag(GFateDirectorFlag.IsJoined) || stillSince>0 && t-stillSince>.3))
        {RetryBird();return true;}
        if(director==null || (Gate)director->GateType!=Gate.Bird ||
            !director->Flags.HasFlag(GFateDirectorFlag.IsJoined) || director->Flags.HasFlag(GFateDirectorFlag.IsFinished) ||
            Bird.Site(director->MapMarkerLevelId,(int)director->GatePositionType)!=birdSite)
        {EndLeap("小雏鸟任务状态已结束");return true;}
        var steps=route!.Steps;
        if(!arrived)
        {
            if(t-leapSince>20){EndLeap("未找到营救起点，请检查 BIRD_SPAWN");return true;}
            trace.State("BIRD_SPAWN",$"site={birdSite!.Name}",3,$" pos={pos:F2}");
            var startTalk=Addon("Talk");
            if(t>=birdNext && t-leapSince<8 && npcId!=0 && Targets.Target?.GameObjectId==npcId &&
                Vector3.Distance(pos,birdSite.Desk)<6 && startTalk!=null)
            {
                startTalk->FireCallbackInt(0);birdNext=t+1;return true;
            }
            if(t-leapSince<.6 || Busy() || frame.Flags!=0 || recorder.InAir)return true;
            int near=route.Nearest(pos,0);
            if(near<0 || Vector3.Distance(pos,steps[near].Point)>5 || Math.Abs(pos.Y-steps[near].Point.Y)>1 || !WalkSurface(pos,steps[near].Point,out _))
            {
                near=Enumerable.Range(0,steps.Length)
                    .Where(i=>Vector3.DistanceSquared(pos,steps[i].Point)<25 && Math.Abs(pos.Y-steps[i].Point.Y)<1)
                    .OrderBy(i=>Vector3.DistanceSquared(pos,steps[i].Point))
                    .FirstOrDefault(i=>WalkSurface(pos,steps[i].Point,out _),-1);
                if(near<0)return true;
            }
            arrived=true;step=Math.Max(0,near);stepSince=t;
            trace.Event("BIRD_LAND",$"pos={pos:F2} step={step}");
        }
        if(t-leapSince>570){EndLeap("营救超时");return true;}
        ObserveBombs(director,pos,t);
        if(frame.Flags!=0 || recorder.InAir || plan!=null && sentAt>0)
        {leftGround=true;return false;}
        if(rescueId!=0 && t<birdNext+6 && Targets.Target?.GameObjectId==rescueId &&
            Vector3.Distance(pos,steps[^1].Point)<4)
        {
            if(t<birdNext)return true;
            var yes=(AddonSelectYesno*)Addon("SelectYesno");
            if(yes!=null)
            {
                var text=yes->PromptText==null?"":yes->PromptText->NodeText.ExtractText();
                bool ok=Schedule.JoinChoice(Gate.Bird,text) && text.Contains("雏鸟");
                trace.RegistrationPrompt(Gate.Bird,interaction,text,ok);
                if(ok && yes->YesButton!=null && yes->YesButton->IsEnabled)yes->FireCallbackInt(0);
                birdNext=t+1;return true;
            }
            var talk=Addon("Talk");
            if(talk!=null){talk->FireCallbackInt(0);birdNext=t+1;return true;}
        }
        if(TrialBlock()!="")
        { if(escapeTo!=null){travel.Stop();escapeTo=null;}return false; }
        if(birdSprintUntil>0 && (currentPace==Pace.Sprint || t>=birdSprintUntil))
        {
            if(currentPace==Pace.Sprint)nextTryAt=Math.Min(nextTryAt,t);
            birdSprintUntil=0;
        }
        // A confirmed landing must advance before evaluating the next threat.
        if(attempting && plan==null && step<steps.Length && steps[step].Action==LeapAction.Jump &&
           IsGrounded(pos) &&
           JumpRecorder.Horizontal(pos,detourGoal ?? steps[step].Point)<.85f &&
           Math.Abs(pos.Y-(detourGoal ?? steps[step].Point).Y)<.45f)
        {
            if(stillSince==0 || t-stillSince<BirdSettle)return true;
            Advance(pos,step+1);blockedSince=0;
            if(!leapRunning || step>=steps.Length)return true;
        }
        if(plan==null && escapeTo==null && Rejoin(pos,t,false))
        { blockedSince=0;return true; }
        if(escapeTo is {} escape)
        {
            if(t<escapeLock && Vector3.Distance(pos,escape)>.28f &&
               !birdHazards.Any(b=>Bird.Distance(pos,b)>b.Radius && Bird.Threat(pos,escape,b,false,t,BirdSpeed)) &&
               Bird.Clearance(escape,birdHazards,t+JumpRecorder.Horizontal(pos,escape)/BirdSpeed)>=
               Bird.Clearance(pos,birdHazards,t))return true;
            if(t-evadeSince<1.8 && Vector3.Distance(pos,escape)>.28f && travel.OnTrialRoute() &&
                (Bird.Clearance(pos,birdHazards,t)>0 ?
                !birdHazards.Any(b=>Bird.Threat(pos,escape,b,false,t)) : Bird.Escape(pos,escape,birdHazards,t)))return true;
            travel.Stop();escapeTo=null;stepSince=t;
            if(Rejoin(pos,t,false)){blockedSince=0;return true;}
        }
        var s=steps[step];
        var nextGoal=retreat ?? plan?.Goal ?? detourGoal ?? (walking && chainLast<step ? walkEnd : s.Point);
        if(walking && chainLast>=step && birdChain.Length>0)
        {
            int first=Math.Max(0,birdChain.Length-(chainLast-step+1));
            // Keep the verified prefix moving. A blocked later segment is checked
            // again as we approach its turn, before the navigator enters it.
            if(Bird.ApproachBlocked(pos,birdChain,first,birdHazards,t,BirdSpeed))
            {
                trace.Event("BIRD_CHAIN_STOP",$"step={step} last={chainLast} pos={pos:F2}");
                StopWalk();walkRetryAt=t+.08;
            }
        }
        bool jump=s.Action==LeapAction.Jump && !walking && retreat==null;
        bool exposed=birdHazards.Any(b=>Bird.Distance(pos,b)<=b.Radius+.15f && Bird.WillDetonateSoon(b,1.55,t));
        if(jump && !attempting && plan==null && !exposed && BirdTrap(pos,nextGoal,t))
        {
            stepSince=t;leapMessage="等待后续平台安全";return true;
        }
        if(!exposed && !attempting && (jump || walking))PreviewBirdSprint(pos,t);
        if(jump && plan==null && birdSprintUntil>t && !exposed)return true;
        var threat=birdHazards.FirstOrDefault(b=>Bird.Threat(pos,nextGoal,b,jump,t,BirdSpeed));
        bool stepThreatened=threat.Active;
        if(stepThreatened)
        {
            if(jump && exposed && plan==null && !attempting && EscapeJump(pos,s.Point,t))
            {
                nextTryAt=Math.Min(nextTryAt,t);
                return false;
            }
            if(blockedSince==0)blockedSince=t;
            CancelTrial("避让炸弹");
            if(walking)StopWalk();
            attempting=false;chainLast=-1;retreat=null;detourGoal=null;
            stepSince=t;
            double waited=t-blockedSince;
            int localDanger=birdHazards.Count(b=>Math.Abs(b.Position.Y-pos.Y)<=Bird.VerticalWindow && Bird.WillDetonateSoon(b,1.2,t));
            leapMessage=$"{birdSite!.Name} · 等炸弹 ({waited:F0}s · 本层 {localDanger} 个)";
            trace.State("BIRD_WAIT",$"step={step} waited={waited:F0}s local={localDanger} total={birdHazards.Count}",3,$" pos={pos:F2} goal={nextGoal:F2} bomb={threat.Id:X} center={threat.Position:F2} remain={Bird.ImpactIn(threat,t):F2} estimated={Bird.Timed(threat)} age={threat.Age(t):F2}");
            // If standing inside an imminent bomb radius, dodge immediately (preferring forward/sideways).
            if((Bird.Clearance(pos,birdHazards,t)<=0.15f || exposed && jump) && t>=evadeSince+.32 && t>=nextDodgeRetry)
            {
                Dodge(pos,nextGoal,t);
                return true;
            }
            // Prefer lateral bypasses leading to a verified point further along the course.
            if(waited>=.12 && s.Action is LeapAction.Walk or LeapAction.Start && t>=nextBirdBypass)
            {
                nextBirdBypass=t+(waited>.85?.38:.24);
                for(int k=step+1;k<=Math.Min(steps.Length-1,step+(waited>.85?5:2));k++)
                {
                    if(!route.CanBypass(step,k)) break;
                    if(!birdHazards.Any(b=>Bird.Threat(pos,steps[k].Point,b,false,t)) &&
                       WalkSurface(pos,steps[k].Point,out _))
                    {
                        trace.Event("BIRD_BYPASS",$"from={step} to={k} waited={waited:F1}s");
                        step=k; stepSince=t; blockedSince=0; detourGoal=null;
                        return false;
                    }
                }
                if(TryBirdDetour(pos,t))return true;
            }
            return true;
        }
        blockedSince=0;
        if(Vector3.Distance(pos,steps[^1].Point)<2.45f && Math.Abs(pos.Y-steps[^1].Point.Y)<.85f)
        {
            travel.Stop();walking=false;CancelTrial("接近雏鸟");
            if(rescueAttempts>=3 || t-stepSince>16){EndLeap("请核对雏鸟交互和结算");return true;}
            var chick=Objects.Where(o=>o.Address!=0 && o.ObjectKind==ObjectKind.EventNpc && Bird.Chick(o.BaseId) &&
                o.IsTargetable && Vector3.Distance(o.Position,pos)<3 && Vector3.Distance(o.Position,steps[^1].Point)<3)
                .MinBy(o=>Vector3.DistanceSquared(pos,o.Position));
            leapMessage="等待救援雏鸟";
            if(chick!=null && t>=birdNext)
            {
                Targets.Target=chick;rescueId=chick.GameObjectId;rescueAttempts++;
                birdNext=t+2;
                trace.Event("BIRD_RESCUE",$"base={chick.BaseId} attempt={rescueAttempts}");
                TargetSystem.Instance()->InteractWithObject((NativeActor*)chick.Address,false);
            }
            return true;
        }
        return false;
    }

    private bool SafeBirdWalk(Vector3 from,Vector3 to,double time)
    {
        if(birdSite==null)return true;
        foreach(var h in birdHazards)if(Bird.Threat(from,to,h,false,time,BirdSpeed))return false;
        return true;
    }

    private bool TryBirdDetour(Vector3 pos,double t)
    {
        var path=route!;
        bool extended=blockedSince>0 && t-blockedSince>=.85;
        int last=step;
        while(last<Math.Min(step+(extended?5:3),path.Steps.Length-1) && path.CanBypass(step,last+1))last++;
        float best=float.MaxValue;
        Vector3 side=default;
        int resume=-1;
        // One temporary bend at a time. Re-check the next segment on arrival.
        int angles=extended?24:16;
        float[] radii=extended?[1.1f,2.1f,3f,4.2f,5.1f]:[2.1f,3.6f,5.1f];
        for(int i=0;i<angles;i++)
        foreach(float radius in radii)
        {
            var aim=pos+Ballistics.Forward(i*MathF.Tau/angles)*radius;
            if(!Ground(aim,out var floor,.9f,2.1f,1) || !SafeBirdWalk(pos,floor,t))continue;
            for(int k=last;k>=step;k--)
            {
                var dest=path.Steps[k].Point;
                float remaining=JumpRecorder.Horizontal(floor,dest);
                if(remaining>11 || remaining>JumpRecorder.Horizontal(pos,dest)+.35f)continue;
                float score=remaining+radius-(k-step)*2;
                if(score>=best || !SafeBirdWalk(floor,dest,t+radius/BirdSpeed+.12))continue;
                if(!WalkSurface(pos,floor,out var actual) || Math.Abs(actual.Y-floor.Y)>.3f ||
                    !WalkSurface(actual,dest,out var arrivedAt) || Math.Abs(arrivedAt.Y-dest.Y)>.45f)continue;
                var wing=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,actual-pos))*.25f;
                if(!Ground(actual+wing,out _) || !Ground(actual-wing,out _))continue;
                side=actual;resume=k;best=score;break;
            }
        }
        if(resume<0 && extended && blockedSince>0)
        {
            // Advance to a supported holding point even when the destination is still blocked.
            var dest=path.Steps[step].Point;
            best=JumpRecorder.Horizontal(pos,dest)-.85f;
            for(int i=0;i<16;i++)
            foreach(float d in new[]{1.4f,2.6f,3.8f})
            {
                var aim=pos+Ballistics.Forward(i*MathF.PI/8)*d;
                float left=JumpRecorder.Horizontal(aim,dest);
                if(left>=best || left<.75f || !WalkSurface(pos,aim,out var floor) ||
                   Math.Abs(floor.Y-pos.Y)>.8f || !SafeBirdWalk(pos,floor,t) ||
                   Bird.Clearance(floor,birdHazards,t+d/6+.6)<.65f) continue;
                var wing=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,floor-pos))*.32f;
                if(!Ground(floor+wing,out var a) || !Ground(floor-wing,out var b) ||
                   Math.Abs(a.Y-floor.Y)>.35f || Math.Abs(b.Y-floor.Y)>.35f)continue;
                best=left;side=floor;resume=step;
            }
            trace.State("BIRD_HOLD",$"step={step} found={resume>=0}",2,$" via={side:F2}");
        }
        if(resume<0 || travel.BeginTrial(side)!="")return false;
        trace.Event("BIRD_SIDE",$"from={step} resume={resume} pos={pos:F2} via={side:F2} dest={path.Steps[resume].Point:F2}");
        step=resume;escapeLock=t+.25;escapeTo=side;evadeSince=t;detourGoal=null;blockedSince=0;stepSince=t;
        return true;
    }

    private void Dodge(Vector3 pos,Vector3 goal,double t)
    {
        Vector3? best=null;
        float bestScore=float.NegativeInfinity;
        for(int i=0;i<16;i++)
        for(float d=1.2f;d<=4.6f;d+=1.1f)
        {
            var candidate=pos+d*Ballistics.Forward(i*MathF.Tau/16);
            if(!Ground(candidate,out var actual))continue;
            float score=Bird.ScoreEscape(pos,actual,goal,birdHazards,t);
            if(float.IsNegativeInfinity(score))continue;
            // Prefer leaving the entire blast over shuffling inside the same radius.
            foreach(var bomb in birdHazards)
                if(Bird.WillDetonateSoon(bomb,1.5,t) && Bird.Distance(pos,bomb)<=bomb.Radius+.15f)
                {
                    float delta=Bird.Distance(actual,bomb)-Bird.Distance(pos,bomb);
                    if(delta<-.05f){score=float.NegativeInfinity;break;}
                    score+=Math.Clamp(delta,0,3)*1.2f+(Bird.Distance(actual,bomb)>bomb.Radius+.2f?4:0);
                }
            if(score<=bestScore || !WalkSurface(pos,actual,out _))continue;
            bool supported=true;
            for(int k=0;k<4;k++)if(!Ground(actual+.32f*Ballistics.Forward(k*MathF.PI/2),out _)){supported=false;break;}
            if(supported){best=actual;bestScore=score;}
        }
        if(best is not {} dest){trace.State("BIRD_DODGE","没有可走的避让点",2);evadeSince=t;return;}
        var error=travel.BeginTrial(dest);
        if(error!="")
        {
            // If vnavmesh hasn't cleared running state on the same frame after Stop(), retry next frame.
            nextDodgeRetry=t+.05;
            trace.State("BIRD_DODGE_WAIT",$"reason={error}",2);
            return;
        }
        evadeSince=t;
        escapeLock=t+.38;
        escapeTo=dest;
        float prog=JumpRecorder.Horizontal(pos,goal)-JumpRecorder.Horizontal(dest,goal);
        trace.Event("BIRD_DODGE",$"from={pos:F2} to={dest:F2} progress={prog:+0.00;-0.00;0} score={bestScore:F2}");
    }

    private void DrawRouteOverlay()
    {
        if(!leapRunning || !cfg.Overlay || Loading() || route==null || Objects.LocalPlayer is not {} me) return;
        var draw=ImGui.GetBackgroundDrawList();
        var pos=me.Position;
        var t=ClockSeconds();
        var steps=route.Steps;
        int endIndex=Math.Min(steps.Length-1,step+10);
        for(int i=step;i<=endIndex;i++)
        {
            var from=i==step ? pos : steps[i-1].Point;
            var to=i==step ? retreat ?? detourGoal ?? steps[i].Point : steps[i].Point;
            uint color=steps[i].Action switch
            {
                LeapAction.Jump=>0xffffee55u,
                LeapAction.Pad=>0xffff66eeu,
                LeapAction.Finish=>0xff44ff88u,
                LeapAction.Pickup=>0xff66ccffu,
                _=>0xff77ee77u
            };
            if(Gui.WorldToScreen(from,out var a) && Gui.WorldToScreen(to,out var b))
                draw.AddLine(a,b,color,i==step ? 3f : 1.8f);
            if(Gui.WorldToScreen(to,out var pt))
                draw.AddCircleFilled(pt,i==step ? 5f : 3f,color);
        }
        if(escapeTo is {} esc)
        {
            if(Gui.WorldToScreen(pos,out var a) && Gui.WorldToScreen(esc,out var b))
                draw.AddLine(a,b,0xff00ff99u,3f);
            Ring3D(draw,esc,0.35f,0xff00ff99u,16);
        }
        if(birdSite==null) return;
        foreach(var h in birdHazards)
        {
            if(Math.Abs(h.Position.Y-pos.Y)>Bird.VerticalWindow+1.0f) continue;
            bool dangerous=Bird.WillDetonateSoon(h,1.2,t);
            uint col=h.Casting
                ? (h.Remaining<=1.6 ? 0xd03030ffu : 0xc030e0ffu)
                : (dangerous ? 0xc03090ffu : 0x70999999u);
            float r=dangerous ? (h.Radius>0 ? h.Radius : Bird.BombRadius) : 0.6f;
            Ring3D(draw,h.Position,r,col,24);
            if(Gui.WorldToScreen(h.Position+Vector3.UnitY*0.6f,out var labelPos))
            {
                string label=h.Casting && h.CastTotal>0 ? $"约{h.Remaining:F1}s" :
                    Bird.Timed(h) ? (Bird.ImpactIn(h,t)>0 ? $"预计爆炸 {Bird.ImpactIn(h,t):F1}s" : "爆炸缓冲") :
                    !h.ObservedSpawn ? "未知时机" : dangerous ? $"危险 · {h.Age(t):F1}s" : $"新出现 · {h.Age(t):F1}s";
                draw.AddText(labelPos,col,label);
            }
        }

        static void Ring3D(ImDrawListPtr dl,Vector3 center,float radius,uint color,int segments)
        {
            for(int i=0;i<segments;i++)
            {
                var p1=center+Ballistics.Forward(i*MathF.Tau/segments)*radius;
                var p2=center+Ballistics.Forward((i+1)*MathF.Tau/segments)*radius;
                if(Gui.WorldToScreen(p1,out var s1) && Gui.WorldToScreen(p2,out var s2))
                    dl.AddLine(s1,s2,color,2f);
            }
        }
    }
}
