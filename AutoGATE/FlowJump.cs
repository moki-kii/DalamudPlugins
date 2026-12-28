using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private Vector3 AlignWalk(Vector3 pos,Vector3 end,int index,double t)
    {
        if(route==null || index+1>=route.Steps.Length || detourGoal!=null || retreat!=null ||
           route.Steps[index].Action!=LeapAction.Walk || route.Steps[index+1].Action!=LeapAction.Jump ||
           Bird.SummitSprint(route,index+1) && currentPace!=Pace.Sprint)return end;
        var mark=route.Steps[index+1].Point;
        if(!FlowWindow.Align(pos,end,mark,currentPace.Top(),out var candidate) ||
           AvoidWalk(pos,candidate,t) || !WalkSurface(pos,candidate,out var floor) ||
           Math.Abs(floor.Y-pos.Y)>.08f || !SafeBirdWalk(pos,floor,t) ||
           !WalkSurface(floor,end,out _) || !SupportedLanding(floor) ||
           !SupportedLanding(floor+Vector3.Normalize(Ballistics.Flat(mark-pos))*.16f))return end;
        trace.Event("ROLL_ALIGN",$"step={index} original={end:F2} end={floor:F2} goal={mark:F2}");
        return floor;
    }

    private bool RollJump(JumpFrame f)
    {
        if(!walking || plan!=null || route==null || retreat!=null || detourGoal!=null ||
           sideTrophy!=null || !motion.Ready || recorder.InAir || f.Flags!=0 ||
           !travel.OnTrialRoute() || currentPace.Top()<=0 || TrialBlock()!="")return false;
        int last=chainLast>=step?chainLast:step;
        int next=last+1;
        if(next>=route.Steps.Length || route.Steps[last].Action!=LeapAction.Walk ||
           route.Steps[next].Action!=LeapAction.Jump || chainLast>=step && travel.RemainingWaypoints()>1 ||
           Bird.SummitSprint(route,next) && currentPace!=Pace.Sprint)return false;
        var pos=f.Position;
        var mark=route.Steps[next].Point;
        var v=Ballistics.Flat(motion.ApproachVelocity());
        bool Reject(string reason)
        {
            if(JumpRecorder.Horizontal(pos,walkEnd)<3.2f)
                trace.State("ROLL_REJECT",$"i={next} reason={reason}",1,
                    $" speed={v.Length():F2} top={currentPace.Top():F2} dt={motion.Latest.Dt:F3} end={walkEnd:F2} from={pos:F2} to={mark:F2}");
            return false;
        }
        if(!FlowWindow.Predict(pos,walkEnd,mark,v,currentPace.Top(),motion.Latest.Dt,out var lift,out var landing))
            return Reject(landing==default?"speed/heading":"range");
        if(!IsGrounded(pos) || !Ground(lift,out var floor,.27f,.55f,.11f) || Math.Abs(floor.Y-pos.Y)>.06f ||
           !WalkSurface(pos,lift,out _))return Reject("runway");
        if(!Ground(landing,out var g,.31f,.65f,.17f) || Math.Abs(g.Y-mark.Y)>.12f ||
           !SupportedLanding(mark) || !SupportedLanding(Vector3.Lerp(g,mark,.5f)))return Reject("floor");
        if(!WallClear(g) || CourseBarrier.Blocked(route.Duty,lift,g))return Reject("wall");
        if(!BodyClear(g) || RepeatsMiss(lift,g) || !SweepArc(lift,g,out _,false))return Reject("collision");
        for(int k=0;k<8;k++)if(!SupportedLanding(g+.30f*Ballistics.Forward(k*MathF.PI/4)))return Reject("margin");
        if(birdSite!=null && (birdHazards.Any(b=>Bird.JumpThreat(pos,lift,g,b,f.Time,BirdSpeed)) ||
           birdHazards.Any(b=>Bird.Distance(g,b)<b.Radius+.2f && Bird.WillDetonateSoon(b,1.65,f.Time))))return Reject("bomb");
        var manager=ActionManager.Instance();
        if(manager==null || manager->ActionQueued || manager->AnimationLock>0 ||
           manager->GetActionStatus(ActionType.GeneralAction,2)!=0 ||
           !manager->UseAction(ActionType.GeneralAction,2))return Reject("action");
        step=next;started=sentAt=stepSince=f.Time;sentPosition=pos;
        chainLast=-1;walking=false;walkOrigin=null;birdChain=[];
        crestRise=0;slopePlan=null;ledgeGoal=null;shortClean=false;movementReleased=sawJumpFlag=false;
        target=mark;plan=new TakeoffPlan(pos,g,currentPace,lead);attempting=true;trialId++;
        trace.Event("ROLL_JUMP",$"id={trialId} step={step} from={pos:F3} lift={lift:F3} predicted={g:F3} marker={mark:F3} speed={v.Length():F2}");
        return true;
    }

    private bool LinkLanding(Vector3 pos,double t)
    {
        if(route==null || !attempting || plan!=null || walking || recorder.InAir ||
           step+1>=route.Steps.Length || route.Steps[step].Action!=LeapAction.Jump ||
           !IsGrounded(pos) || TrialBlock()!="")return false;
        var mark=detourGoal ?? route.Steps[step].Point;
        if(Math.Abs(pos.Y-mark.Y)>.35f || JumpRecorder.Horizontal(pos,mark)>.77f)return false;
        var next=route.Steps[step+1];
        if(next.Action!=LeapAction.Walk || !WalkSurface(pos,next.Point,out var floor) ||
           AvoidWalk(pos,floor,t) || !SafeBirdWalk(pos,floor,t))return false;
        Advance(pos,step+1);lastStanding=pos;leftGround=false;
        WalkLeap(pos,floor,t);
        trace.Event("LINK_LAND",$"step={step} walking={walking} to={floor:F2}");
        return true;
    }
}
