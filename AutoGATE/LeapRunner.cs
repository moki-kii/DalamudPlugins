using System.Diagnostics;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private LeapPath[]? paths;
    private LeapPath? route;
    private bool leapRunning,walking,attempting;
    private int step,retries,recoveries;
    private double stepSince,walkSince,leapSince;
    private double nextSprint,nextRecoverAt,nextTryAt;
    private int failedStep=-1,failedStepCount;
    private Vector3 lastRecoverPos;
    private Vector3? detourGoal;
    private string leapMessage="使用 /agate leap 开始自动跳";
    private static double ClockSeconds()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;

    private void StartLeap()
    {
        if(leapRunning) return;
        if(!PlayerState.IsLoaded || Objects.LocalPlayer==null || LeapLayout.Name(Client.TerritoryType)==null || Loading())
        { Chat.Print("[AutoGATE] 请在跳跳乐地图中启动"); return; }
        if(capturing) EndCapture();
        ResetMotion(); recorder.Reset(); InitPaces();
        captureZone=Client.TerritoryType; capturePlayer=PlayerState.ContentId;
        ResetWalk();walkFailures.Clear();route=null; step=retries=recoveries=0;
        failedStep=-1; failedStepCount=0;
        nextRecoverAt=nextTryAt=0; lastRecoverPos=default; detourGoal=null;
        leapRunning=true; walking=attempting=false;
        leapSince=stepSince=ClockSeconds();nextSprint=0;
        status=leapMessage="识别跳跳乐路线";
        trace.Event("LEAP_START",$"zone={captureZone} collect={cfg.LeapCollect} loop={session.Running}");
    }

    private void EndLeap(string reason)
    {
        leapRunning=false;
        birdSite=null;escapeTo=null;detourGoal=null;
        trace.Event("LEAP_STOP",$"duty={route?.Duty} step={step} reason={reason}");
        route=null;
        ResetMotion(); recorder.Reset();ResetWalk();walking=attempting=false;
        try {travel.Stop();}catch(Exception ex){trace.Failure("Leap.Stop",ex);}
        status=leapMessage=reason;
        Chat.Print("[AutoGATE] "+reason);
    }

    private static bool IsGrounded(Vector3 p)
    {
        return FootRay(p+Vector3.UnitY*.20f,-Vector3.UnitY,out var h,.38f) &&
               Math.Abs(p.Y-h.Point.Y)<=.16f;
    }

    private static bool Ground(Vector3 p,out Vector3 hit,float up=.65f,float down=1.50f,float maxDelta=.70f)
    {
        if(FootRay(p+Vector3.UnitY*up,-Vector3.UnitY,out var h,down) && Math.Abs(p.Y-h.Point.Y)<=maxDelta)
        {
            hit=h.Point;
            return true;
        }
        // Tolerate 1-2 cm mesh seams by probing within the player's foot radius.
        int hits=0;
        Vector3 sum=Vector3.Zero;
        for(int k=0;k<4;k++)
        {
            var probe=p+Ballistics.Forward(k*MathF.PI/2)*.16f;
            if(FootRay(probe+Vector3.UnitY*up,-Vector3.UnitY,out var sh,down) && Math.Abs(p.Y-sh.Point.Y)<=maxDelta)
            {
                sum+=sh.Point;
                hits++;
            }
        }
        if(hits>=2)
        {
            hit=sum/hits;
            return true;
        }
        hit=default;
        return false;
    }

    // Recalculate at the sampled launch elevation. A flat-plane estimate alone
    // overstates reach when the approach slopes down towards the edge.
    private static bool Runway(Vector3 from, Vector3 to, float speed, out Vector3 launch,ShortJump? model=null,float dt=.012f,float leadFrames=1,Action<string>? report=null)
    {
        bool Block(string cause){report?.Invoke(cause);return false;}
        launch=from;
        if(speed<=0 || Ballistics.Validate(from,to)!="")return Block("range");
        for(int pass=0;pass<4;pass++)
        {
            var level=new Vector3(from.X,launch.Y,from.Z);
            if(!float.IsFinite(Ballistics.Duration(to.Y-level.Y)))return Block("rise");
            var probe=JumpGeometry.Lift(level,to,speed);
            var support=JumpGeometry.SupportEnd(level,to,speed);
            float distance=JumpRecorder.Horizontal(level,to);
            float flight=Ballistics.Duration(to.Y-level.Y);
            if(model is {} fit && distance<=speed*flight+speed*speed/60f)
            {
                var timing=fit.Runup(distance,flight,speed,dt,leadFrames);
                var axis=Ballistics.Flat(to-level)/distance;
                probe=level+axis*timing.Lift;
                support=level+axis*JumpGeometry.CommandSupport(timing.Command,timing.Lift,distance,speed*flight,speed,dt);
            }
            if(!CanWalk(from,support,out var floor))return Block("support");
            if(model!=null && JumpRecorder.Horizontal(from,support) is >.025f and <.15f &&
                !Ground(support,out floor,.28f,.57f,.24f))return Block("shortGround");
            launch=new(probe.X,floor.Y,probe.Z);
            if(Ground(launch,out var actual,.25f,.54f,.23f))launch.Y=actual.Y;
            var span=launch-floor;
            float len=span.Length();
            if(len>.01f)
            {
                var dir=span/len;
                if(FootRay(floor+Vector3.UnitY*.23f,dir,out _,len))return Block("shin");
                if(FootRay(floor+Vector3.UnitY*.85f,dir,out _,len))return Block("torso");
                if(FootRay(floor+Vector3.UnitY*1.44f,dir,out _,len))return Block("head");
            }
            if(Math.Abs(launch.Y-level.Y)<.025f)return float.IsFinite(Ballistics.Duration(to.Y-launch.Y));
        }
        var adjusted=new Vector3(from.X,launch.Y,from.Z);
        return float.IsFinite(Ballistics.Duration(to.Y-launch.Y)) &&
            JumpRecorder.Horizontal(launch,JumpGeometry.Lift(adjusted,to,speed))<.12f;
    }

    private static bool CanWalk(Vector3 from,Vector3 to)=>CanWalk(from,to,out _);
    private static bool CanWalk(Vector3 from,Vector3 to,out Vector3 floor)
    {
        floor=from;
        float dist=JumpRecorder.Horizontal(from,to);
        if(dist<.15f) return Math.Abs(from.Y-to.Y)<=.45f;
        int n=(int)Math.Ceiling(dist/.25f);
        if(n>Math.Ceiling(PointPicker.MaxDistance/.25f)+1) return false;
        var prev=from;
        int seamMisses=0;
        for(int i=1;i<=n;i++)
        {
            var targetPoint=Vector3.Lerp(from,to,(float)i/n);
            var probe=new Vector3(targetPoint.X,prev.Y,targetPoint.Z);
            if(!Ground(probe,out var h,.70f,1.55f,.75f) || Math.Abs(h.Y-prev.Y)>(seamMisses>0 ? .48f : .38f))
            {
                seamMisses++;
                if(seamMisses>1 || i==n) return false;
                continue;
            }
            var leg=h-prev;
            if(!BodyClear(h) || leg.LengthSquared()>.0004f &&
                FootRay(prev+Vector3.UnitY*.68f,Vector3.Normalize(leg),out _,leg.Length()))return false;
            seamMisses=0;
            prev=h;
        }
        floor=prev;return Math.Abs(prev.Y-to.Y)<=.85f;
    }

    private void Advance(Vector3 pos,int next)
    {
        trace.Event("LEAP_STEP",$"duty={route!.Duty} i={step} kind={route.Steps[step].Action} pos={pos:F3} to={route.Steps[step].Point:F3} next={next}");
        StopWalk();attempting=false;detourGoal=retreat=null;
        if(next!=failedStep) { failedStep=-1; failedStepCount=0; }
        if(next>=route.Steps.Length || route.Steps[next].Action!=LeapAction.Pad)retries=0;
        step=next; stallCount=0; stepSince=ClockSeconds();
        if(step>=route.Steps.Length) EndLeap("已到终点附近，请核对结算并退出");
    }

    private bool TrySkipOrDetour(Vector3 pos,out int nextStep,out Vector3? adjusted)
    {
        nextStep=-1; adjusted=null;
        var steps=route!.Steps;
        // 1. If a nearby forward step is directly reachable by walking, skip the blocked intermediate point.
        for(int k=step+1;k<=Math.Min(steps.Length-1,step+4);k++)
        {
            if(!route.CanBypass(step,k))break;
            if(!AvoidWalk(pos,steps[k].Point,ClockSeconds()) && SafeBirdWalk(pos,steps[k].Point,ClockSeconds()) && WalkSurface(pos,steps[k].Point,out _))
            { nextStep=k; return true; }
        }
        // 2. For a blocked Walk step, look for a slightly offset walkable point near it.
        if(steps[step].Action==LeapAction.Walk || birdSite!=null && steps[step].Action is LeapAction.Pickup or LeapAction.Finish)
        {
            var goal=steps[step].Point;
            for(float r=.35f;r<=.85f;r+=.25f)
            for(int a=0;a<8;a++)
            {
                var cand=goal+Ballistics.Forward(a*MathF.PI/4)*r;
                if(Ground(cand,out var g) && !AvoidWalk(pos,g,ClockSeconds()) && WalkSurface(pos,g,out _) &&
                   (birdSite!=null || step+1>=steps.Length || steps[step+1].Action==LeapAction.Walk &&
                    WalkSurface(g,steps[step+1].Point,out _)) && JumpRecorder.Horizontal(pos,g)>.28f)
                { nextStep=step; adjusted=g; return true; }
            }
        }
        return false;
    }

    private int FindTakeoverStep(Vector3 pos,LeapPath path)
    {
        if(captureZone==1098 && LeapPath.AtEntrance(captureZone,pos))return 0;
        int landed=path.LandedJump(pos);
        if(landed>=0 && WalkSurface(pos,path.Steps[landed].Point,out _))return landed+1;
        int pad=path.Arrival(pos,0,true,false);
        if(pad>0 && path.Steps[pad-1].Action==LeapAction.Pad)return pad;
        int near=path.Locate(pos,0,4.5f,.9f,-1);
        if(near>=0 && WalkSurface(pos,path.Steps[near].Point,out _)) return near;
        int wide=path.Locate(pos,0,10f,2.0f,-1);
        if(wide>=0)
        {
            // Prefer a step we can walk to or jump to from current position.
            for(int k=Math.Max(0,wide-2);k<=Math.Min(path.Steps.Length-1,wide+3);k++)
            {
                var pt=path.Steps[k].Point;
                if(path.Steps[k].Action is LeapAction.Walk or LeapAction.Start or LeapAction.Finish or LeapAction.Pickup &&
                   WalkSurface(pos,pt,out _))
                    return k;
            }
        }
        if(LeapPath.AtEntrance(captureZone,pos) || WalkSurface(pos,path.Steps[0].Point,out _))
            return 0;
        return -1;
    }

    private void Recover(Vector3 pos,string why)
    {
        var t=ClockSeconds();
        StopWalk();attempting=false;detourGoal=retreat=null;
        if(birdSite!=null && pos.Y<route!.Steps[0].Point.Y-1.25f)
        { RetryBird();return; }
        // Prevent burning all recovery attempts in a few milliseconds without moving.
        if(t<nextRecoverAt && step==failedStep && Vector3.Distance(pos,lastRecoverPos)<.25f)
            return;
        nextRecoverAt=t+.65;walkRetryAt=t+.35;
        lastRecoverPos=pos;
        if(step==failedStep) failedStepCount++;
        else { failedStep=step; failedStepCount=1; }

        if(birdSite!=null && route!.Steps[step].Action==LeapAction.Walk && TryBirdDetour(pos,t))
        {walkRetryAt=t;return;}
        if(failedStepCount>=2 && birdSite==null)
        {
            if(!plannerOff && graphWork!=null && step<route!.Steps.Length)
            { FlagEdge(pos);stepSince=t;return; }
            if(RefreshPlan(true))return;
        }
        if(failedStepCount<=3 && TrySkipOrDetour(pos,out int bypass,out var adjusted))
        {
            trace.Event("LEAP_DETOUR",$"from={step} to={bypass} adjusted={adjusted.HasValue} reason={why}");
            if(adjusted is {} adj)
            {
                detourGoal=adj;
                stepSince=t;
                return;
            }
            step=bypass; retries=0; stepSince=t;
            return;
        }

        int index=step;
        // Keep the collection route. A previous waypoint is valid only after a detected fall.
        trace.Event("LEAP_RECOVER",$"i={step} nearest={index} failCount={failedStepCount} pos={pos:F3} goal={route!.Steps[step].Point:F3} reason={why}");
        recoveries++; retries++;
        if(retries>4 || failedStepCount>4)
        { EndLeap($"路线中断于第 {step+1} 步 · {why}，可站稳后 "+(birdSite!=null?"/agate bird":"/agate leap")+" 重试"); return; }
        step=Math.Min(route.Steps.Length-1,index); stepSince=t;
    }

    private void LeapFrame()
    {
        if(birdSite!=null && Loading())
        {
            CancelTrial("营救切图");travel.Stop();walking=attempting=false;escapeTo=null;detourGoal=null;
            recorder.Reset();motion.Reset();stillSince=0;ResetWalk();birdChain=[];lastBombScan=0;
            return;
        }
        if(!Client.IsLoggedIn || !PlayerState.IsLoaded || PlayerState.ContentId!=capturePlayer ||
            Client.TerritoryType!=captureZone || Objects.LocalPlayer is not {} me || me.IsDead || Loading())
        { EndLeap("角色不可用或切图，自动跳跃已停止"); return; }
        var t=ClockSeconds();
        var pos=me.Position;
        int flags=(Conditions[ConditionFlag.Jumping]?1:0)|(Conditions[ConditionFlag.Jumping61]?2:0);
        var f=new JumpFrame(t,pos,flags,me.Rotation);
        bool airBefore=recorder.InAir;
        var onFloor=IsGrounded(pos);
        var flight=recorder.Step(f,0,onFloor);
        if(flags==0 && onFloor && plan==null && recorder.InAir &&
           route!=null && route.Steps[step].Action==LeapAction.Walk)
        {
            recorder.Reset();airBefore=false;flight=null;
        }
        if(birdSite!=null && BirdFrame(f))
        {
            if(leapRunning && plan==null)RecordMotion(f,airBefore,flight,null);
            return;
        }
        RecordMotion(f,airBefore,flight,null);
        if(t-leapSince>570) { EndLeap("自动跳跃超时");return; }
        if(plan!=null)
        {
            if(route!=null)
            {
                if(flags!=0 || recorder.InAir)leftGround=true;
                else if(IsGrounded(pos))lastStanding=pos;
            }
            return;
        }
        if(flight!=null && LinkLanding(pos,t))return;
        if(route==null)
        {
            ScanCourse(pos);
            if(course==null || currentPace.Top()==0)
            { if(t-leapSince>12)EndLeap("未识别课程");return; }
            paths??=LeapPath.Load();
            var options=paths.Where(p=>p.Zone==captureZone && p.Duty==course.Duty && p.Filter==course.Filter && p.Collect==cfg.LeapCollect).ToArray();
            route=options.Where(p=>p.Speed<=currentPace.Top()).MaxBy(p=>p.Speed) ?? options.MinBy(p=>p.Speed);
            if(route==null)
            {
                EndLeap($"课程 {course.Course} 还没有连通路线");
                return;
            }
            int near=FindTakeoverStep(pos,route);
            if(near<0 && cfg.LeapCollect)
            {
                trace.Event("LEAP_NO_MATCH",$"duty={route.Duty} collect=True pos={pos:F3}");
                var direct=paths.Where(p=>p.Zone==captureZone && p.Duty==course.Duty && p.Filter==course.Filter && !p.Collect)
                    .OrderBy(p=>p.Speed).FirstOrDefault();
                if(direct!=null)
                {
                    int dn=FindTakeoverStep(pos,direct);
                    if(dn>=0) { route=direct; near=dn; trace.Event("LEAP_DIRECT",$"fallback={dn} reason=起点无法匹配"); }
                }
            }
            if(near<0)
            {
                offPath=true;near=0;
                trace.Event("GRID_TAKEOVER",$"duty={route.Duty} from={pos:F2}");
            }
            // Bind both graphs only after selecting the actual takeover speed.
            fastSource=paths.FirstOrDefault(x=>x.Zone==route.Zone && x.Duty==route.Duty &&
                x.Speed==route.Speed && x.Filter==route.Filter && !x.Collect);
            collectSource=paths.FirstOrDefault(x=>x.Zone==route.Zone && x.Duty==route.Duty &&
                x.Speed==route.Speed && x.Filter==route.Filter && x.Collect);
            refreshTargets=route.Collect;
            step=near;
            trace.Event("LEAP_ROUTE",$"duty={route.Duty} course={course.Course} speed={route.Speed} count={route.Steps.Length} near={near} pos={pos:F3}");
        }
        if(DynamicRoute(pos,t))return;
        if(bendTarget is {} mid)
        {
            if(flags!=0 || recorder.InAir || TrialBlock()!="" || Vector3.Distance(pos,mid)>12)StopWalk();
            else if(t-stepSince>14)Recover(pos,"绕行超时");
            else TickBend(pos,mid,t);
            return;
        }
        if(birdSite==null && route.Steps[step].Action==LeapAction.Start && walking &&
            Vector3.Distance(pos,walkEnd)>14)
        { StopWalk();stepSince=t; }
        if(birdSite==null && Rejoin(pos,t,flags!=0 || recorder.InAir))return;
        if(TrialBlock()!="" && (walking || retreat!=null || sideTrophy!=null))
        {
            StopWalk();retreat=null;
            walkRetryAt=t+.2;return;
        }
        if(RollJump(f))return;
        if(walking && chainLast>=step)
        {
            if(flags==0 && !recorder.InAir && TrialBlock()=="")
            { if(TickChain(pos,t))return; }
            else {StopWalk();}
        }
        if(flags==0 && !recorder.InAir && retreat==null && t>=walkRetryAt && TrialBlock()=="")
        {
            if(plannerOff && refreshTargets && !walking && !attempting && detourGoal==null && step>0)RefreshPlan();
            if(!urgent && TrophySideTrip(pos,t))return;
            MergeWalk(pos,t);
        }
        var s=route.Steps[step];
        var trophy=s.Action==LeapAction.Pickup ? TrophyAt(s.Point):null;
        var goalPoint=detourGoal ?? trophy?.Point ?? s.Point;
        if(!recorder.InAir && flags==0 && s.Action!=LeapAction.Pad && CourseBarrier.Blocked(route.Duty,pos,goalPoint))
        {
            StopWalk();attempting=false;detourGoal=null;
            trace.State("GRID_WALL",$"step={step}",2,$" pos={pos:F2} goal={goalPoint:F2}");
            if(plannerOff)EndLeap("预设路线经过雕像禁行区，停止移动");
            else {needsRoute=true;nextGraphTry=0;}
            return;
        }
        if(s.Action==LeapAction.Walk && step+1<route.Steps.Length && route.Steps[step+1].Action==LeapAction.Pad &&
            (flags!=0 || Vector3.Distance(pos,route.Steps[step+1].Point)<2))
        { Advance(pos,step+1);return; }
        float distance=JumpRecorder.Horizontal(pos,goalPoint),dy=Math.Abs(pos.Y-goalPoint.Y);
        status=leapMessage=$"自动跳跃 {step+1}/{route.Steps.Length} · {s.Action} · {distance:F1} 米";
        if(t-stepSince>(step==0?40:14)) {
            if(birdSite==null && !plannerOff && graphWork!=null && flags==0 && IsGrounded(pos))
            {StopWalk();attempting=false;detourGoal=retreat=null;FlagEdge(pos);stepSince=t;return;}
            EndLeap($"第 {step+1} 步超时，请在平台站稳后重试"); return; }
        if(flags!=0 || recorder.InAir)
        {
            if(walking)StopWalk();
            return;
        }
        if(TrialBlock()!="") { if(walking){travel.Stop();walking=false;} return; }
        if(retreat is {} back){TickRetreat(pos,back,t);return;}
        if(t<walkRetryAt && !walking)return;
        if(s.Action==LeapAction.Pad)
        {
            if(distance<2 && dy<1)Advance(pos,step+1);
            else if(t-stepSince>5 && step>0 && route.Steps[step-1].Action==LeapAction.Walk &&
                Vector3.Distance(pos,route.Steps[step-1].Point)<3 && retries<2)
            {
                trace.Event("LEAP_PAD_RETRY",$"step={step} pos={pos:F3}");
                step--;stepSince=t;walkRetryAt=t+.35;retries++;
            }
            else if(t-stepSince>5)Recover(pos,"未到预期装置出口");
            return;
        }
        if(birdSite==null && s.Action==LeapAction.Start && (distance>6 || dy>2))
        {
            status=leapMessage="等待进入起点平台";
            if(!LeapPath.AtEntrance(captureZone,pos))
            {
                if(walking){WalkLeap(pos,walkEnd,t);return;}
                if(!AvoidWalk(pos,goalPoint,t) && WalkSurface(pos,goalPoint,out var first))WalkLeap(pos,first,t);
                return;
            }
            var portal=LeapPath.Portal(captureZone);
            if(JumpRecorder.Horizontal(pos,portal)<.5f)
            {
                if(walking)StopWalk();
                trace.State("LEAP_PORTAL_WAIT",$"zone={captureZone}",3,$" pos={pos:F3}");
                return;
            }
            if(walking)
            {
                if(JumpRecorder.Horizontal(pos,walkEnd)<.32f || !travel.OnTrialRoute() && t-walkSince>.3)
                    StopWalk();
                else {WalkLeap(pos,walkEnd,t);return;}
            }
            var p=LeapPath.EntryLeg(captureZone,pos);
            if(!AvoidWalk(pos,p,t) && WalkSurface(pos,p,out var floor))WalkLeap(pos,floor,t);
            else if(!TryWalkBend(pos,p,t))
            {
                walkRetryAt=t+.35;
                trace.State("LEAP_ENTRY_BLOCK",$"zone={captureZone}",2,$" pos={pos:F3} next={p:F3}");
            }
            return;
        }
        if(s.Action==LeapAction.Jump)
        {
            if(walking)
            {
                if(distance<.35f && dy<.4f) Advance(pos,step+1);
                else WalkLeap(pos,walkEnd,t);
                return;
            }
            if(!motion.Ready || stillSince==0 || t-stillSince<(birdSite!=null?BirdSettle:.13) || t<nextTryAt) return;
            var manager=ActionManager.Instance();
            if(manager==null || manager->AnimationLock>0 || manager->ActionQueued ||
                manager->GetActionStatus(ActionType.GeneralAction,2)!=0) return;
            if(distance<.85f && dy<.45f && (attempting || CanWalk(pos,goalPoint))) { Advance(pos,step+1);return; }
            if(attempting)
            {
                if(birdSite==null && LeapPath.CanFinishWalking(pos,goalPoint,sentAt>0 && sawJumpFlag) &&
                    !AvoidWalk(pos,goalPoint,t) && SlopeWalk(pos,goalPoint))
                {
                    trace.Event("LEAP_LAND_WALK",$"i={step} pos={pos:F3} goal={goalPoint:F3}");
                    WalkLeap(pos,goalPoint,t);return;
                }
                if((sentAt==0 || !sawJumpFlag && !movementReleased) && BackUp(pos,goalPoint,t,trialMessage))return;
                Recover(pos,trialMessage);return;
            }
            if(distance<1.2f && !CanWalk(pos,goalPoint) && BackUp(pos,goalPoint,t,"距目标太近"))return;
            if(!Ground(goalPoint,out var goal) || Math.Abs(goal.Y-goalPoint.Y)>.45f || !BodyClear(goal) || !WallClear(goal))
            {
                trace.State("LEAP_INVALID_FLOOR",$"step={step}",2,$" planned={goalPoint:F3} hit={goal:F3}");
                if(!FindClearLanding(pos,goalPoint,out goal)){Recover(pos,"落点无支撑、错层或净空不足");return;}
                distance=JumpRecorder.Horizontal(pos,goal);
            }
            if((distance<1.2f || route.Duty==706 && distance<2.1f) && WalkSurface(pos,goal,out var across))
            { detourGoal=across;WalkLeap(pos,across,t);return; }
            bool summit=Bird.SummitSprint(route,step);
            if(!summit && detourGoal==null && JointApproach(f,ref goal,false))return;
            if(!summit && SlopeAt(pos,goal))
            {
                if(retreatStep!=step){retreatCount=0;retreatStep=step;}
                var slope=SearchSlope(pos,goal,retreatCount<1,t);
                if(slope is {} p)
                {
                    if(JumpRecorder.Horizontal(pos,p.Start)>.06f)
                    {
                        preciseRetreat=FitRun(pos,goal,currentPace.Top())!=null;retreat=p.Start;retreatStart=t;retreatCount++;
                        trace.Event("SLOPE_ALIGN",$"i={step} to={p.Start:F3}");
                        return;
                    }
                    detourGoal=goal;target=goal;BeginTrial(f,p);
                    if(plan!=null)attempting=true;
                    else nextTryAt=t+.35;
                    return;
                }
                if(RouteAngle(pos,goal,t))return;
                if(currentPace!=Pace.Sprint && (SearchSlope(pos,goal,retreatCount<1,t,Pace.Sprint.Top())!=null ||
                   retreatCount<2 && AngleStart(pos,goal,Pace.Sprint.Top(),t,out _)))
                {
                    stepSince=t;nextTryAt=t+.65;
                    if(!SendSprint(t))trace.State("LEAP_WAIT_SPRINT",$"slope step={step}",5);
                    return;
                }
                nextTryAt=t+.68;
                Recover(pos,"斜坡无可行起跳点或路径受阻");return;
            }
            // Validate the launch elevation reached on the actual runway, for each speed.
            bool fits=RouteJump(pos,goal,currentPace.Top(),out var launch);
            if(summit && currentPace!=Pace.Sprint)fits=false;
            if(!fits && !summit && RouteAngle(pos,goal,t))return;
            bool needSprint=!fits && currentPace!=Pace.Sprint &&
                (RouteJump(pos,goal,Pace.Sprint.Top(),out _) ||
                !summit && (retreatStep!=step || retreatCount<2) && AngleStart(pos,goal,Pace.Sprint.Top(),t,out _));
            if(!fits && !needSprint && !summit && FindClearLanding(pos,goal,out var alt))
            {
                trace.Event("LEAP_CLEAR_ALT",$"i={step} orig={goal:F2} alt={alt:F2}");
                goal=alt;
                fits=RouteJump(pos,goal,currentPace.Top(),out launch);
            }
            if(needSprint)
            {
                nextTryAt=t+.6;
                if(SendSprint(t))
                {
                    trace.Event("LEAP_SPRINT",$"step={step}");
                    return;
                }
                // Wait for Sprint cooldown if this jump actually requires Sprint reach/run-up.
                if(!fits)
                {
                    stepSince=t;
                    status=leapMessage=$"自动跳跃 {step+1}/{route.Steps.Length} · 等待疾跑冷却";
                    trace.State("LEAP_WAIT_SPRINT",$"step={step} dist={distance:F2}",5);
                    return;
                }
            }
            if(!fits)
            {
                if(BackUp(pos,goal,t,"助跑空间不足"))return;
                Recover(pos,"助跑空间不足或跳距超限");return;
            }
            if(goal.Y-launch.Y < -8)trace.Event("LEAP_DROP",$"i={step} from={launch:F3} to={goal:F3}");
            if(birdSite==null && (!WallClear(goal) || CourseBarrier.Blocked(route.Duty,pos,goal)))
            {Recover(pos,"目标贴墙或在禁行区");return;}
            if(birdSite!=null && birdHazards.Any(b=>Bird.JumpThreat(pos,launch,goal,b,t,currentPace.Top())))
            {
                detourGoal=goal;
                stepSince=t;
                trace.State("BIRD_ALT_WAIT",$"step={step}",2,$" goal={goal:F2}");
                return;
            }
            if(Vector3.DistanceSquared(goal,goalPoint)>.0001f)detourGoal=goal;
            target=goal;
            BeginTrial(f);
            if(plan!=null) attempting=true;
            else nextTryAt=t+.25;
            return;
        }
        {
            if(s.Action==LeapAction.Walk && detourGoal==null && distance<=.70f && CanAdvanceWalk(pos,step,t))
            { Advance(pos,step+1);return; }
            if(s.Action==LeapAction.Pickup && trophy?.Wanted!=true)
            {
                trace.Event("TROPHY_SKIP",$"step={step} id={trophy?.Range.Id} reason=not-present-or-visited");
                Advance(pos,step+1);return;
            }
            if(walking && walkOrigin.HasValue)goalPoint=walkEnd;
            else if(!AvoidWalk(pos,goalPoint,t) && WalkSurface(pos,goalPoint,out var surface))
            {
                if(Math.Abs(surface.Y-goalPoint.Y)>.18f)
                    trace.State("LEAP_SURFACE",$"step={step}",2,$" planned={goalPoint:F3} actual={surface:F3}");
                goalPoint=surface;
            }
            else if(distance>.33f || dy>.55f || s.Action==LeapAction.Pickup && distance>.19f)
            {
                if(birdSite==null)
                {
                    if(InsertHop(pos,goalPoint,t))return;
                    if(!AvoidWalk(pos,goalPoint,t))MarkWalkFailure(pos,goalPoint,t);
                    if(TryWalkBend(pos,goalPoint,t))return;
                }
                if(s.Action==LeapAction.Pickup)
                {
                    trace.Event("TROPHY_BLOCK",$"id={trophy?.Range.Id} step={step} pos={pos:F3} goal={goalPoint:F3}");
                    if(failedStep==step && failedStepCount>=2){Advance(pos,step+1);return;}
                }
                Recover(pos,"步行地面不连续");return;
            }
            distance=JumpRecorder.Horizontal(pos,goalPoint);dy=Math.Abs(pos.Y-goalPoint.Y);
        }
        float tolerance=s.Action==LeapAction.Finish?.72f:s.Action==LeapAction.Pickup?.19f:.32f;
        bool passed=walking && s.Action==LeapAction.Walk &&
            walkOrigin is {} start && LeapPath.Passed(start,goalPoint,pos);
        if(distance<=tolerance && dy<.60f || passed)
        {
            if(s.Action==LeapAction.Pickup)
            {
                trace.Event("LEAP_PICKUP",$"id={trophy?.Range.Id} candidate={s.Point:F2} actual={goalPoint:F2} distance={distance:F2} active={trophy?.Active} named={trophy?.Named} probable={trophy?.Probable}");
                var actual=trophy?.Point ?? s.Point;
                if(!LeapPath.ReachedPickup(JumpRecorder.Horizontal(pos,actual),pos.Y-actual.Y))
                {
                    StopWalk();detourGoal=null;
                    if(failedStepCount<3)return;
                    trace.Event("TROPHY_SKIP",$"step={step} reason=unreachable");
                }
                else if(trophy!=null && AwaitPickup(trophy,t))return;
            }
            Advance(pos,step+1);return;
        }
        if(!walking && !SafeBirdWalk(pos,goalPoint,t))return;
        WalkLeap(pos,goalPoint,t);
    }

    private static bool ClearArc(Vector3 from,Vector3 to) =>
        JumpGeometry.Sweep(from,to,BodyClear,static (o,d,len)=>FootRay(o,d,out _,len),out _);

    private bool SweepArc(Vector3 from,Vector3 to,out string reason,bool allowCrest=true)
    {
        static bool Blocked(Vector3 o,Vector3 d,float len)=>FootRay(o,d,out _,len);
        if(JumpGeometry.Sweep(from,to,BodyClear,Blocked,out reason))return true;
        if(!allowCrest || !leapRunning || route==null || manualPlatform || reason is not ("foot" or "knee"))return false;
        var delta=Ballistics.Flat(to-from);
        var dir=Vector3.Normalize(delta);
        var side=Vector3.Cross(dir,Vector3.UnitY)*.15f;
        var origin=from+Vector3.UnitY*.12f;
        if(!FootRay(origin,dir,out var face,1.25f))return false;
        float wall=Vector3.Distance(face.Point,origin);
        if(!JumpGeometry.CrestWindow(delta.Length(),to.Y-from.Y,wall,out var hold,out var release))return false;
        for(int k=-1;k<=1;k++)
        {
            var probe=origin+side*k;
            if(!FootRay(probe,dir,out var edge,1.25f) || Math.Abs(Vector3.Distance(edge.Point,probe)-wall)>.04f ||
               !SupportedLanding(new Vector3(edge.Point.X,to.Y,edge.Point.Z)+dir*.12f))return false;
            for(int i=0;i<=3;i++)
                if(!SupportedLanding(to+side*k-dir*((release-hold)*i/3)))return false;
        }
        if(!JumpGeometry.Sweep(from,to,BodyClear,Blocked,out reason,hold,release))return false;
        reason="crest";return true;
    }

    private bool RouteJump(Vector3 from,Vector3 to,float speed,out Vector3 launch)
    {
        launch=from;
        var fit=FitRun(from,to,speed);
        if(leapRunning && birdSite==null && fit!=null &&
            !JumpGeometry.LandingWindow.From(cfg.JumpSamples,speed==currentPace.Top()?currentPace:Pace.Sprint,
                to.Y-from.Y,motion.FrameTime()).Supported(from,to,SupportedLanding))return false;
        return route!=null && to.Y-from.Y>=route.MinHeight && BodyClear(to) && WallClear(to) &&
            !CourseBarrier.Blocked(route.Duty,from,to) &&
            Runway(from,to,speed,out launch,fit,motion.FrameTime(),lead) && to.Y-launch.Y>=route.MinHeight &&
            !RepeatsMiss(launch,to) && SweepArc(launch,to,out _) && (to.Y-launch.Y>=-2.5f || ClearDrop(launch,to));
    }

    private bool FindClearLanding(Vector3 pos,Vector3 original,out Vector3 alternative)
    {
        alternative=default;
        for(float r=.35f;r<=.90f;r+=.25f)
        for(int a=0;a<8;a++)
        {
            var cand=original+Ballistics.Forward(a*MathF.PI/4)*r;
            if(!Ground(cand,out var g,.55f,1.2f,.55f) || Math.Abs(g.Y-original.Y)>.4f) continue;
            float dist=JumpRecorder.Horizontal(pos,g);
            float dy=g.Y-pos.Y;
            if(dist is <1.2f or >PointPicker.MaxDistance || dy<route!.MinHeight || dy>Ballistics.DirectRise) continue;
            if(!JumpGeometry.StableLanding(g,original,.29f,SupportedLanding))continue;
            if(RouteJump(pos,g,currentPace.Top(),out _) &&
               (step+1>=route.Steps.Length || route.Steps[step+1].Action!=LeapAction.Walk ||
                WalkSurface(g,route.Steps[step+1].Point,out _))) { alternative=g; return true; }
        }
        return false;
    }

    private static bool ClearDrop(Vector3 from,Vector3 to)
    {
        float duration=Ballistics.Duration(to.Y-from.Y);
        var previous=from+Vector3.UnitY*.12f;
        for(int i=1;i<32;i++)
        {
            float fraction=i/32f;
            var p=Vector3.Lerp(from,to,fraction);
            p.Y=from.Y+Ballistics.Rise(fraction*duration)+.12f;
            var delta=p-previous;
            if(FootRay(previous,Vector3.Normalize(delta),out _,delta.Length()))return false;
            previous=p;
        }
        return true;
    }

    private void WalkLeap(Vector3 pos,Vector3 end,double t)
    {
        if(walking)
        {
            if(JumpRecorder.Horizontal(pos,end)>14 || Math.Abs(pos.Y-end.Y)>5)
            { Recover(pos,"步行途中位置变化");return; }
            var remaining=JumpRecorder.Horizontal(pos,end);
            if(remaining<bestRemaining-.08f){bestRemaining=remaining;lastProgress=t;}
            bool interrupted=t-walkSince>.25 && !travel.OnTrialRoute();
            if(t-lastProgress>.45 && remaining<.55f && Math.Abs(pos.Y-end.Y)<.55f &&
               route!.Steps[step].Action==LeapAction.Walk && step+1<route.Steps.Length &&
               route.Steps[step+1].Action==LeapAction.Walk &&
               !AvoidWalk(pos,route.Steps[step+1].Point,t) && WalkSurface(pos,route.Steps[step+1].Point,out _))
            {Advance(pos,step+1);return;}
            if(t-walkSince>4.5 || interrupted || t-lastProgress>.85)
            {
                trace.Event("LEAP_STALL",$"i={step} pos={pos:F3} to={end:F3} best={bestRemaining:F2} remain={remaining:F2} idle={t-lastProgress:F2} navLost={interrupted}");
                if(birdSite==null)
                {
                    if(InsertHop(pos,end,t))return;
                    MarkWalkFailure(pos,end,t);StopWalk();stallCount++;
                    if(route!.Steps[step].Action==LeapAction.Start){walkRetryAt=t+.18;return;}
                    if(TryWalkBend(pos,end,t))return;
                    Recover(pos,"步行受阻，换线");return;
                }
                if(stallCount++==0)
                {travel.Stop();walking=false;walkRetryAt=t+.18;return;}
                Recover(pos,"步行中断");
            }
            return;
        }
        if(!SafeBirdWalk(pos,end,t))return;
        if(BeginChain(pos,end,t))return;
        end=AlignWalk(pos,end,step,t);
        var reason=travel.BeginTrial(end);
        if(reason!=""){trace.State("LEAP_NAV",reason,3);return;}
        walking=true;walkSince=lastProgress=t;walkOrigin=pos;walkEnd=end;
        bestRemaining=JumpRecorder.Horizontal(pos,end);
        trace.Event("LEAP_WALK",$"i={step} pos={pos:F3} end={end:F3}");
    }
}
