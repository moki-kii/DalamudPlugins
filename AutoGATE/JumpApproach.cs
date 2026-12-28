using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private double sprintDeadline;
    private Vector3 sprintOrigin;
    private bool sprintAligned;

    private ShortJump? FitRun(Vector3 from,Vector3 to,float speed)
    {
        var pace=speed==currentPace.Top()?currentPace:Pace.Sprint;
        float d=JumpRecorder.Horizontal(from,to),dy=to.Y-from.Y;
        if(speed!=pace.Top() || !ShortJump.Eligible(pace,d,dy))return null;
        return ShortJump.Fit(cfg.JumpSamples,pace,d,dy,motion.FrameTime(),useDefaults:true);
    }

    private static bool SupportedLanding(Vector3 p)=>FootRay(p+Vector3.UnitY*.18f,-Vector3.UnitY,out var hit,.38f) &&
        Math.Abs(hit.Point.Y-p.Y)<=.085f;

    // Return true when a movement or Sprint action was started. The next
    // stationary frame must plan again from the real position and speed.
    private bool JointApproach(JumpFrame f,ref Vector3 goal,bool aligned)
    {
        var from=f.Position;
        var marker=goal;
        double t=f.Time;
        float dt=motion.FrameTime(),distance=JumpRecorder.Horizontal(from,marker);
        if(distance is <1.58f or >5 || !float.IsFinite(dt) || Ballistics.Validate(from,marker)!="" ||
            !Ground(marker,out var center,.28f,.58f,.12f) || !BodyClear(center))return false;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        bool moving=!aligned && IsGrounded(from) && (!leapRunning || retreatStep!=step || retreatCount<2);
        bool course=leapRunning && birdSite==null && route!=null;
        var windows=new Dictionary<Pace,JumpGeometry.LandingWindow>();
        var details=new System.Text.StringBuilder();
        var fits=new Dictionary<(Pace,int,int),ShortJump?>();
        Vector3 chosen=marker,launch=from;
        Vector3? Stand(Vector3 point)
        {
            if(point==from)return from;
            if(!Ground(point,out var g,.36f,.72f,.22f) || JumpRecorder.Horizontal(point,g)>.025f || !BodyClear(g) ||
                !SlopeWalk(from,g) || !SafeBirdWalk(from,g,t))
            {details.Append($" stand={point:F2}:unsafe");return null;}
            return g;
        }
        bool Accept(JumpGeometry.Option opt)
        {
            var start=opt.Start;
            float speed=opt.Mode.Top();
            var g=marker;
            bool Fail(string why){details.Append(why);return false;}
            if(opt.Offset==(course ? 0 : .32f))details.Append($" start={start:F2}/{opt.Mode}");
            details.Append($" {opt.Offset:F2}=");
            if(opt.Offset>0 && (!Ground(opt.Goal,out g,.23f,.48f,.10f) ||
                JumpRecorder.Horizontal(g,marker)>1.2001f || JumpRecorder.Horizontal(g,opt.Goal)>.025f))
                return Fail("floor");
            float d=JumpRecorder.Horizontal(start,g),dy=g.Y-start.Y;
            if(!ShortJump.Eligible(opt.Mode,d,dy))return Fail("range");
            var key=(opt.Mode,(int)MathF.Round(d*2,MidpointRounding.AwayFromZero),
                (int)MathF.Round(dy*4,MidpointRounding.AwayFromZero));
            if(!fits.TryGetValue(key,out var cached))
                fits[key]=cached=ShortJump.Fit(cfg.JumpSamples,opt.Mode,d,dy,dt,true);
            if(cached is not {} model)return Fail("fit");
            if(course)
            {
                if(!windows.TryGetValue(opt.Mode,out var area))
                    windows[opt.Mode]=area=JumpGeometry.LandingWindow.From(cfg.JumpSamples,opt.Mode,marker.Y-from.Y,dt);
                if(!WallClear(g) || CourseBarrier.Blocked(route!.Duty,start,g))return Fail("wall");
                if(!area.Supported(start,g,SupportedLanding))return Fail("edge");
            }
            if(opt.Offset>0)
            {
                float margin=Math.Max(.24f,model.Margin(dt)+.06f);
                if(Math.Abs(g.Y-marker.Y)>.04f || !course && !JumpGeometry.StableLanding(g,marker,margin,SupportedLanding))return Fail("edge");
                if(!BodyClear(g) || !SlopeWalk(g,center))return Fail("connection");
                // Verify the straight connection even where walking permits a seam.
                int count=(int)Math.Ceiling(opt.Offset/.08f);
                for(int n=1;n<count;n++)
                    if(!SupportedLanding(Vector3.Lerp(g,center,n/(float)count)))return Fail("gap");
                if(leapRunning && route!=null && step+1<route.Steps.Length)
                {
                    var next=route.Steps[step+1];
                    if((next.Action==LeapAction.Walk || course && next.Action==LeapAction.Pickup) &&
                        !WalkSurface(g,next.Point,out _))return Fail("next");
                    if(course && next.Action==LeapAction.Jump &&
                       (Ballistics.Validate(g,next.Point)!="" ||
                        JumpRecorder.Horizontal(g,next.Point)>JumpRecorder.Horizontal(marker,next.Point)+.12f))
                        return Fail("nextJump");
                }
            }
            if(SlopeAt(start,g))
            {
                if(SearchSlope(start,g,false,t,speed) is not {} p)return Fail("slope");
                launch=p.Lift;
            }
            else
            {
                string reason="unstable";
                if(!Runway(start,g,speed,out launch,model,dt,lead,r=>reason=r))return Fail(reason);
                if(!SweepArc(launch,g,out reason))return Fail(reason);
                if(g.Y-launch.Y< -2.5f && !ClearDrop(launch,g))return Fail("drop");
            }
            if(course && RepeatsMiss(launch,g))return Fail("repeat");
            if(leapRunning && route!=null && (g.Y-start.Y<route.MinHeight || g.Y-launch.Y<route.MinHeight))
                return Fail("height");
            if(birdSite!=null && birdHazards.Any(b=>Bird.JumpThreat(start,launch,g,b,
                t+(start==from?0:JumpRecorder.Horizontal(from,start)/6+.35),speed)))return Fail("bomb");
            chosen=g;
            details.Append("ok");
            return true;
        }
        bool sprint=currentPace is Pace.Jog or Pace.Normal;
        for(int pass=0;pass<2;pass++)
        {
            var result=JumpGeometry.Joint(from,marker,currentPace,sprint,moving,Stand,Accept,course);
            trace.Event("JOINT_CHECK",$"zone={captureZone} from={from:F3} marker={marker:F3} ms={timer.Elapsed.TotalMilliseconds:F2} checks={details}");
            if(result is not {} pick)return false;
            if(course && windows.TryGetValue(pick.Mode,out var window))
                trace.Event("LEAP_WINDOW",$"step={step} mode={pick.Mode} n={window.Count} short={window.Short:F3} long={window.Long:F3} side={window.Side:F3}");
            trace.Event("JOINT_PLAN",$"auto={leapRunning} from={from:F3} start={pick.Start:F3} mode={pick.Mode} launch={launch:F3} marker={marker:F3} landing={chosen:F3} offset={pick.Offset:F2}");
            if(pick.Mode!=currentPace)
            {
                if(!leapRunning && ManualSprint(f,aligned))return true;
                if(leapRunning && SendSprint(t)){stepSince=t;nextTryAt=t+.65;return true;}
                trace.Event("JOINT_RETRY","sprint unavailable");
                sprint=false;details.Clear();continue;
            }
            if(pick.Start!=from)
            {
                if(!leapRunning)AlignManual(f,pick.Start,true);
                else
                {
                    if(retreatStep!=step){retreatStep=step;retreatCount=0;}
                    preciseRetreat=true;retreat=pick.Start;retreatStart=t;retreatCount++;
                }
                return true;
            }
            goal=chosen;
            return false;
        }
        return false;
    }

    private bool FlightFits(Vector3 from,Vector3 to,float speed,out Vector3 lift,out string reason)
    {
        reason="runway";
        if(leapRunning && birdSite==null && route!=null &&
           (!WallClear(to) || CourseBarrier.Blocked(route.Duty,from,to)))
        {lift=from;reason="wall";return false;}
        if(!Runway(from,to,speed,out lift,FitRun(from,to,speed),motion.FrameTime(),lead))return false;
        if(!SweepArc(lift,to,out reason))return false;
        if(to.Y-lift.Y< -2.5f && !ClearDrop(lift,to)){reason="drop";return false;}
        return true;
    }

    private bool AngleStart(Vector3 pos,Vector3 goal,float speed,double time,out Vector3 start)
    {
        start=default;
        if(!IsGrounded(pos) || !BodyClear(goal))return false;
        int attempts=0;
        foreach(var point in JumpGeometry.Starts(pos,goal))
        {
            attempts++;
            if(!Ground(point,out var g,.55f,1.1f,.48f) || !SlopeWalk(pos,g) ||
                !BodyClear(g) || SlopeAt(g,goal) || !SafeBirdWalk(pos,g,time))continue;
            var side=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,goal-g))*.16f;
            if(!Ground(g+side,out _,.25f,.52f,.2f) || !Ground(g-side,out _,.25f,.52f,.2f))continue;
            if(leapRunning && birdSite==null && FitRun(g,goal,speed)!=null &&
                !JumpGeometry.LandingWindow.From(cfg.JumpSamples,speed==currentPace.Top()?currentPace:Pace.Sprint,
                    goal.Y-g.Y,motion.FrameTime()).Supported(g,goal,SupportedLanding))continue;
            if(!FlightFits(g,goal,speed,out var lift,out _) || !SlopeWalk(g,JumpGeometry.SupportEnd(g,goal,speed)))continue;
            if(leapRunning && route!=null && goal.Y-lift.Y<route.MinHeight || RepeatsMiss(lift,goal))continue;
            if(birdSite!=null && birdHazards.Any(b=>Bird.JumpThreat(g,lift,goal,b,
                time+JumpRecorder.Horizontal(pos,g)/6+.35,speed)))continue;
            trace.Event("JUMP_ANGLE",$"zone={captureZone} candidates={attempts} from={pos:F3} start={g:F3} launch={lift:F3} goal={goal:F3} speed={speed:F1}");
            start=g;
            return true;
        }
        trace.State("JUMP_ANGLE_BLOCK",$"zone={captureZone} candidates={attempts}",2,$" from={pos:F3} goal={goal:F3}");
        return false;
    }

    private bool RouteAngle(Vector3 pos,Vector3 goal,double t)
    {
        if(retreatStep!=step){retreatCount=0;retreatStep=step;}
        if(retreatCount>=2 || !AngleStart(pos,goal,currentPace.Top(),t,out var dest))return false;
        preciseRetreat=false;retreat=dest;retreatStart=t;retreatCount++;detourGoal=goal;
        return true;
    }

    private bool SendSprint(double t)
    {
        if(t<nextSprint || currentPace==Pace.Sprint || TrialBlock()!="")return false;
        var actions=ActionManager.Instance();
        if(actions==null || actions->ActionQueued || actions->AnimationLock>0 ||
           actions->GetActionStatus(ActionType.GeneralAction,4)!=0 ||
           !actions->UseAction(ActionType.GeneralAction,4))return false;
        if(leapRunning && birdSite!=null)birdSprintUntil=t+.68;
        nextSprint=t+2;
        trace.Event("JUMP_SPRINT",$"zone={captureZone} auto={leapRunning} step={step} from={currentPace}");
        return true;
    }

    private bool ManualSprint(JumpFrame f,bool aligned)
    {
        if(leapRunning || !SendSprint(f.Time))return false;
        sprintOrigin=f.Position;
        sprintDeadline=f.Time+2;
        sprintAligned=aligned;
        trialMessage="等待疾跑生效，站稳后重新检查路线";
        return true;
    }

    private void AlignManual(JumpFrame f,Vector3 start,bool precise=false)
    {
        var reason=travel.BeginTrial(start,manualPlatform);
        if(reason!=""){RejectTrial(reason);return;}
        slopeAlign=!precise;manualRunup=start;runupStart=f.Time;settling=false;
        trialMessage="正在调整助跑角度，站稳后重新检查路线";
    }
}
