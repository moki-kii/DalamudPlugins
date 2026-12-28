using System.Numerics;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private readonly WalkFailures walkFailures=new();
    private uint walkMemoryZone;
    private Vector3? bendTarget;
    private bool AvoidWalk(Vector3 a,Vector3 b,double t)=>birdSite==null && walkFailures.Contains(a,b,t);

    private void MarkWalkFailure(Vector3 pos,Vector3 goal,double t)
    {
        if(birdSite!=null)return;
        walkFailures.Add(pos,goal,t);
        trace.Event("LEAP_BLOCKED_WALK",$"step={step} pos={pos:F3} goal={goal:F3} ttl=18");
    }

    // A bend is temporary. It must never complete a trophy, pad or finish step.
    private bool TryWalkBend(Vector3 pos,Vector3 goal,double t)
    {
        if(birdSite!=null || !IsGrounded(pos))return false;
        foreach(var probe in WalkFailures.Bends(pos,goal))
        {
            if(AvoidWalk(pos,probe,t) || AvoidWalk(probe,goal,t) ||
                !Ground(probe,out var mid,.48f,1f,.44f) ||
                !SlopeWalk(pos,mid) || !SlopeWalk(mid,goal))continue;
            if(travel.BeginTrial(mid)!="")return false;
            bendTarget=mid;walkSince=lastProgress=t;bestRemaining=JumpRecorder.Horizontal(pos,mid);
            walking=true;walkOrigin=pos;walkEnd=mid;chainLast=-1;
            trace.Event("LEAP_BEND",$"step={step} pos={pos:F3} via={mid:F3} goal={goal:F3}");
            return true;
        }
        return false;
    }

    private void TickBend(Vector3 pos,Vector3 mid,double t)
    {
        float remain=JumpRecorder.Horizontal(pos,mid);
        if(remain<bestRemaining-.05f){bestRemaining=remain;lastProgress=t;}
        if(remain<.22f && Math.Abs(pos.Y-mid.Y)<.42f ||
           walkOrigin is {} origin && LeapPath.Passed(origin,mid,pos))
        {
            StopWalk();walkRetryAt=t+.06;return;
        }
        if(t-lastProgress>.8 || t-walkSince>3 || t-walkSince>.3 && !travel.OnTrialRoute())
        {
            if(walkOrigin is {} start)MarkWalkFailure(start,mid,t);
            MarkWalkFailure(pos,mid,t);
            StopWalk();walkRetryAt=t+.15;
        }
    }

    private Vector3? lastStanding,walkOrigin,retreat;
    private Vector3 walkEnd;
    private double nextLocate,lastProgress,retreatStart,walkRetryAt;
    private float bestRemaining;
    private int retreatStep=-1,retreatCount,stallCount;
    private bool leftGround;

    private LeapPath? collectSource,fastSource;
    private readonly HashSet<(Vector3 From,Vector3 To)> blockedLegs=new();
    private bool refreshTargets;
    private int chainLast=-1;
    private double chainProbe;
    private bool RefreshPlan(bool blocked=false)
    {
        if(route==null || collectSource==null || fastSource==null || step<=0 || step>=route.Steps.Length)return false;
        refreshTargets=false;
        if(!route.Collect && !blocked)return false;
        var prev=route.Steps[step-1].Point;
        if(lastStanding is {} here && Vector3.Distance(here,prev)>1.6f && !blocked)
        {
            // Mid-course takeover: retain the current target until the first real arrival.
            refreshTargets=true;
            return false;
        }
        var dest=route.Steps[step].Point;
        if(blocked)blockedLegs.Add((prev,dest));
        var wanted=collectSource.Steps.Where(s=>route.Collect && s.Action==LeapAction.Pickup && TrophyAt(s.Point)?.Wanted==true)
            .Select(s=>s.Point).ToHashSet();
        var suffix=collectSource.PlanFrom(fastSource,prev,wanted,blockedLegs);
        if(blocked && suffix.Length==0 && wanted.Count>0)
            suffix=collectSource.PlanFrom(fastSource,prev,[],blockedLegs);
        if(suffix.Length==0 || blocked && suffix[0].Point==dest)
        {
            if(blocked)blockedLegs.Remove((prev,dest));
            return false;
        }
        if(route.Steps.AsSpan(step).SequenceEqual(suffix))return false;
        route=route with {Steps=[..route.Steps.Take(step),..suffix]};
        trace.Event("LEAP_REPLAN",$"i={step} live={wanted.Count} pending={suffix.Count(s=>s.Action==LeapAction.Pickup)} blocked={blocked} old={dest:F2} next={suffix[0].Point:F2} count={suffix.Length}");
        if(blocked){failedStepCount=retries=stallCount=0;failedStep=-1;stepSince=ClockSeconds();}
        return true;
    }

    private void StopWalk()
    {
        walking=false;bendTarget=null;chainLast=-1;birdChain=[];walkOrigin=null;ClearSideTrip();
        travel.Stop();
    }

    private readonly Queue<JumpGeometry.Miss> missedJumps=new();
    private bool RepeatsMiss(Vector3 lift,Vector3 goal)=>leapRunning && birdSite==null &&
        missedJumps.Any(m=>m.Repeats(lift,goal));

    private void ResetWalk()
    {
        ClearPlanner();missedJumps.Clear();bendTarget=null;
        collectSource=fastSource=null;blockedLegs.Clear();refreshTargets=false;chainLast=-1;ClearSideTrip();lastStanding=walkOrigin=retreat=null;
        nextLocate=walkRetryAt=0; retreatStep=-1;retreatCount=stallCount=0;
        leftGround=false;
    }

    private bool Rejoin(Vector3 pos,double t,bool airborne)
    {
        if(airborne){leftGround=true;return false;}
        if(!IsGrounded(pos)){leftGround=true;return false;}
        var prior=lastStanding??pos;
        bool moved=JumpRecorder.Horizontal(prior,pos)>5 || Math.Abs(pos.Y-prior.Y)>3;
        bool fell=pos.Y<prior.Y-1.3f && (moved || leftGround || attempting);
        if(attempting && (Vector3.Distance(pos,detourGoal ?? route!.Steps[step].Point)<.86f ||
            birdSite==null && LeapPath.CanFinishWalking(pos,detourGoal ?? route!.Steps[step].Point,sentAt>0 && sawJumpFlag)))
        {lastStanding=pos;leftGround=false;return false;}
        if(birdSite==null && !plannerOff && graphWork!=null && (fell || moved) &&
           route!.Steps[step].Action!=LeapAction.Pad && !LeapPath.AtEntrance(captureZone,pos) &&
           !(step+1<route.Steps.Length && route.Steps[step+1].Action==LeapAction.Pad))
        {
            if(fell && attempting){FlagEdge(prior);if(!leapRunning)return true;}
            StopWalk();attempting=false;retreat=detourGoal=null;stepSince=t;
            lastStanding=pos;leftGround=false;needsRoute=true;
            trace.Event("GRID_REJOIN",$"step={step} pos={pos:F2} fall={fell}");return true;
        }
        bool landed=leftGround;
        leftGround=false;lastStanding=pos;
        if((retreat!=null || sideTrophy!=null || walking && chainLast>=step) && !moved && !fell)return false;
        if(!moved && !fell && !landed && t<nextLocate)return false;
        nextLocate=t+.15;
        var path=route!;
        int index=path.Arrival(pos,step,moved || landed && JumpRecorder.Horizontal(prior,pos)>4,fell);
        if(birdSite!=null && index<0 && (fell || moved || Vector3.Distance(pos,path.Steps[step].Point)>5))
        {
            int near=path.Locate(pos,step,3.4f,.95f,-1);
            if(near>=0 && (near>step || fell) && (fell || path.CanBypass(step,near) || moved || landed))
                index=near;
        }
        if(index<0 || index==step)return false;
        bool pad=index>0 && path.Steps[index-1].Action==LeapAction.Pad &&
            Vector3.Distance(pos,path.Steps[index-1].Point)<2.1f;
        var dest=path.Steps[index].Point;
        if(!pad && !WalkSurface(pos,dest,out _))return false;
        if(!pad && !fell && path.Steps[step].Action==LeapAction.Pickup && !moved)return false;
        if(!pad && !fell && !moved && (index<step ||
           Vector3.Distance(pos,dest)+.65f>=Vector3.Distance(pos,path.Steps[step].Point)))return false;
        if(!pad && !fell && !moved && !landed && JumpRecorder.Horizontal(pos,path.Steps[step].Point)<3 &&
           !path.CanBypass(step,index))return false;
        if(!pad && !fell && !moved && path.Steps.Skip(step).Take(index-step).Any(s=>
            s.Action==LeapAction.Pickup && TrophyAt(s.Point)?.Wanted==true))return false;
        trace.Event("LEAP_REJOIN",$"from={step} to={index} pad={pad} fall={fell} moved={moved} prior={prior:F3} pos={pos:F3} dest={dest:F3}");
        chainLast=-1;ClearSideTrip();travel.Stop();walking=attempting=false;retreat=detourGoal=null;
        step=index;stepSince=t;failedStep=-1;failedStepCount=retries=stallCount=0;
        nextTryAt=t+.2;nextRecoverAt=0;
        return true;
    }

    // Combine only walk segments with continuous terrain and clear space at body height.
    private static bool BodyClear(Vector3 feet)=>
        !FootRay(feet+Vector3.UnitY*.09f,Vector3.UnitY,out _,1.36f);

    private static bool WallClear(Vector3 p)
    {
        for(int i=0;i<8;i++)
        {
            var dir=Ballistics.Forward(i*MathF.PI/4);
            if(FootRay(p+Vector3.UnitY*.34f,dir,out _,.26f) ||
               FootRay(p+Vector3.UnitY*1.04f,dir,out _,.26f))return false;
        }
        return true;
    }

    private bool WalkSurface(Vector3 from,Vector3 to,out Vector3 corrected)
    {
        corrected=to;
        if(route!=null && CourseBarrier.Blocked(route.Duty,from,to))return false;
        return ProbeWalk(from,to,out corrected,leapRunning && birdSite==null);
    }

    private static bool ProbeWalk(Vector3 from,Vector3 to,out Vector3 corrected,bool walls=false)
    {
        corrected=to;
        float d=JumpRecorder.Horizontal(from,to);
        if(d>14 || d<.05f && Math.Abs(from.Y-to.Y)>1.3f)return false;
        var q=from;
        int n=Math.Max(1,(int)Math.Ceiling(d/.20f));
        int seam=0;
        for(int i=1;i<=n;i++)
        {
            var sample=Vector3.Lerp(from,to,i/(float)n);
            sample.Y=q.Y;
            if(!Ground(sample,out var ground,.52f,1.16f,.55f) || Math.Abs(ground.Y-q.Y)>(seam==0?.36f:.5f))
            {
                if(i==n || ++seam>1)return false;
                continue;
            }
            var delta=ground-q;
            var len=delta.Length();
            if(len>.02f && (FootRay(q+Vector3.UnitY*.68f,delta/len,out _,len) ||
                FootRay(q+Vector3.UnitY*1.4f,delta/len,out _,len)))return false;
            if(walls && len>.02f)
            {
                var dir=delta/len;
                var side=Vector3.Cross(dir,Vector3.UnitY)*.17f;
                var at=q+Vector3.UnitY*.45f;
                if(FootRay(at+side,dir,out _,len) || FootRay(at-side,dir,out _,len))return false;
            }
            q=ground;seam=0;
        }
        if(Math.Abs(q.Y-to.Y)>.55f || !BodyClear(q) || walls && !WallClear(q))return false;
        corrected=new(to.X,q.Y,to.Z);
        return true;
    }

    private void MergeWalk(Vector3 pos,double t)
    {
        var path=route!;
        var steps=path.Steps;
        if(walking || detourGoal!=null || steps[step].Action!=LeapAction.Walk || t<walkRetryAt)return;
        for(int k=Math.Min(step+5,steps.Length-1);k>step;k--)
        {
            if(!path.CanBypass(step,k))continue;
            var end=steps[k].Point;
            if(AvoidWalk(pos,end,t) || JumpRecorder.Horizontal(pos,end)>8 || !WalkSurface(pos,end,out var actual))continue;
            // Do not cut across a turn or walk along the unsupported lip of a narrow ledge.
            var line=Ballistics.Flat(end-pos);
            if(line.LengthSquared()<.09f)continue;
            var right=Vector3.Normalize(Vector3.Cross(line,Vector3.UnitY))*.14f;
            bool ok=true;
            for(int j=step;j<k;j++)
            {
                var v=Ballistics.Flat(steps[j].Point-pos);
                var f=Math.Clamp(Vector3.Dot(v,line)/line.LengthSquared(),0,1);
                if((v-line*f).Length()>.65f){ok=false;break;}
            }
            if(!ok || !SafeBirdWalk(pos,actual,t) || !WalkSurface(pos+right,actual+right,out var a) ||
                !WalkSurface(pos-right,actual-right,out var b) || Math.Abs(a.Y-b.Y)>.42f)continue;
            trace.Event("LEAP_MERGE",$"from={step} to={k} pos={pos:F2} end={actual:F2}");
            step=k;stepSince=t;retries=0;break;
        }
    }

    private bool BeginChain(Vector3 pos,Vector3 end,double t)
    {
        chainLast=-1;
        if(route==null || (route.Steps[step].Action!=LeapAction.Walk &&
           !(birdSite!=null && route.Steps[step].Action==LeapAction.Start)) ||
           detourGoal!=null || stallCount>0 || birdSite==null && failedStep==step)return false;
        float pace=Math.Max(6f,currentPace.Top());
        var points=new List<Vector3>{end};
        float length=Vector3.Distance(pos,end);
        for(int i=step+1;i<route.Steps.Length && points.Count<8;i++)
        {
            var s=route.Steps[i];
            if(s.Action!=LeapAction.Walk || AvoidWalk(points[^1],s.Point,t) || !WalkSurface(points[^1],s.Point,out var actual))break;
            if(!SafeBirdWalk(points[^1],actual,t+length/pace))break;
            length+=Vector3.Distance(points[^1],actual);
            if(length>(birdSite==null?12:23) || Math.Abs(actual.Y-pos.Y)>4)break;
            points.Add(actual);
        }
        if(points.Count<2)return false;
        int count=points.Count;
        var final=points[^1];
        var aligned=AlignWalk(points[^2],final,step+count-1,t+length/pace);
        points[^1]=final=aligned;
        if(birdSite!=null)
        {
            if(Bird.ChainThreat(pos,points,0,birdHazards,t,pace))return false;
            birdChain=points.ToArray();
        }
        if(travel.BeginPath(points)!="")return false;
        chainLast=step+count-1;chainProbe=t+.08;
        walking=true;walkSince=lastProgress=stepSince=t;walkOrigin=pos;walkEnd=final;
        bestRemaining=Vector3.Distance(pos,points[0]);
        trace.Event("LEAP_CHAIN",$"first={step} last={chainLast} points={count} length={length:F2} end={final:F3}");
        return true;
    }

    private bool CanAdvanceWalk(Vector3 pos,int index,double t)
    {
        if(route==null || index+1>=route.Steps.Length ||
           route.Steps[index].Action!=LeapAction.Walk || !FlowWindow.NearWalk(pos,route.Steps[index].Point))return false;
        var next=route.Steps[index+1];
        if(next.Action==LeapAction.Jump)
        {
            if(t-lastProgress<.16 && walking)return false;
            if(!Ground(next.Point,out var goal) || Math.Abs(goal.Y-next.Point.Y)>.38f ||
               !RouteJump(pos,goal,currentPace.Top(),out var lift))return false;
            return birdSite==null || !birdHazards.Any(b=>Bird.JumpThreat(pos,lift,goal,b,t,BirdSpeed));
        }
        return next.Action is LeapAction.Walk or LeapAction.Pickup or LeapAction.Finish &&
            !AvoidWalk(pos,next.Point,t) && WalkSurface(pos,next.Point,out var floor) && SafeBirdWalk(pos,floor,t);
    }

    private bool InsertHop(Vector3 pos,Vector3 targetPoint,double t)
    {
        if(route==null || birdSite!=null || !FlowWindow.CanHop(pos,targetPoint) ||
           !Ground(targetPoint,out var goal,.5f,1.1f,.48f) || !BodyClear(goal) ||
           !SupportedLanding(goal) || RepeatsMiss(pos,goal))return false;
        var action=route.Steps[step].Action;
        if(action is not (LeapAction.Finish or LeapAction.Pickup or LeapAction.Walk) ||
           step>0 && route.Steps[step-1].Action==LeapAction.Jump &&
           Vector3.Distance(route.Steps[step-1].Point,goal)<.35f)return false;
        StopWalk();detourGoal=null;attempting=false;
        route=route with {Steps=[..route.Steps.Take(step),new LeapStep(LeapAction.Jump,goal),
            ..route.Steps.Skip(action==LeapAction.Walk?step+1:step)]};
        stepSince=t;failedStep=-1;failedStepCount=0;
        trace.Event("GRID_HOP",$"i={step} kind={action} from={pos:F2} goal={goal:F2}");
        return true;
    }

    private bool TickChain(Vector3 pos,double t)
    {
        if(!walking || chainLast<step)return false;
        if(t<chainProbe)return true;
        chainProbe=t+(birdSite==null?.07:.04);
        int left=travel.RemainingWaypoints();
        float gap=Vector3.Distance(pos,walkEnd);
        if(left<=1 && (gap<.38f || gap<=.79f && CanAdvanceWalk(pos,chainLast,t)))
        {
            int next=chainLast+1;
            chainLast=-1;
            Advance(pos,next);return true;
        }
        if(left>0 && left<=chainLast-step+1)
        {
            int current=chainLast-left+1;
            if(current>step){step=current;lastProgress=stepSince=t;bestRemaining=float.MaxValue;}
            var d=Vector3.Distance(pos,route!.Steps[step].Point);
            if(d<bestRemaining-.08f){bestRemaining=d;lastProgress=t;}
        }
        if(!LeapPath.ContinueWalk(left,gap,t-walkSince,t-lastProgress))
        {
            trace.Event("LEAP_CHAIN_STOP",$"i={step} last={chainLast} left={left} pos={pos:F3} gap={gap:F2}");
            if(left>0 && t-lastProgress>.6)MarkWalkFailure(pos,route!.Steps[step].Point,t);
            StopWalk();stallCount++;walkRetryAt=t+.1;
        }
        return true;
    }

    private bool BackUp(Vector3 pos,Vector3 goal,double t,string why)
    {
        if(!IsGrounded(pos) || !float.IsFinite(goal.LengthSquared()) ||
           !Ground(goal,out var supportedGoal,.45f,.92f,.4f) || !BodyClear(supportedGoal))return false;
        if(retreatStep!=step){retreatStep=step;retreatCount=0;}
        if(retreatCount>=2 || JumpRecorder.Horizontal(pos,goal)<.15f || t-leapSince>565)return false;
        var away=Vector3.Normalize(Ballistics.Flat(pos-goal));
        var side=Vector3.Cross(away,Vector3.UnitY);
        bool small=JumpRecorder.Horizontal(pos,goal)<1.5f || FitRun(pos,goal,currentPace.Top())!=null;
        foreach(float d in JumpGeometry.RetreatDistances(true,small))
        {
            if(!WalkSurface(pos,pos+away*d,out var dest) || Math.Abs(dest.Y-pos.Y)>.65f)continue;
            bool solid=true;
            foreach(var offset in new[]{away,-away,side,-side})
                if(!Ground(dest+offset*.26f,out _,.35f,.75f,.34f)){solid=false;break;}
            if(!solid || !RouteJump(dest,supportedGoal,currentPace.Top(),out var launch))continue;
            if(birdSite!=null && (!SafeBirdWalk(pos,dest,t) ||
               birdHazards.Any(b=>Bird.JumpThreat(dest,launch,goal,b,t+d/6+.4,currentPace.Top()))))continue;
            travel.Stop();walking=attempting=false;
            preciseRetreat=small;retreat=dest;retreatStart=t;retreatCount++;
            trace.Event("LEAP_BACKUP",$"step={step} attempt={retreatCount} from={pos:F3} to={dest:F3} launch={launch:F3} goal={goal:F3} reason={why}");
            return true;
        }
        trace.State("LEAP_BACKUP_BLOCK",$"step={step}",2,$" pos={pos:F3} goal={goal:F3} reason={why}");
        return false;
    }

    private bool preciseRetreat;
    private void TickRetreat(Vector3 pos,Vector3 dest,double t)
    {
        if(Vector3.Distance(pos,dest)<(preciseRetreat?.04f:.22f) || t-retreatStart>2 ||
            walking && (t-walkSince>.25 && !travel.OnTrialRoute() || LeapPath.Passed(walkOrigin??pos,dest,pos)))
        {
            trace.Event("LEAP_BACKUP_END",$"step={step} pos={pos:F3} remain={Vector3.Distance(pos,dest):F2}");
            travel.Stop();walking=false;retreat=null;nextTryAt=t+.3;stepSince=t;
            return;
        }
        if(!walking && WalkSurface(pos,dest,out _) && travel.BeginTrial(dest)=="")
        { walking=true;walkSince=t;walkOrigin=pos;walkEnd=dest; }
    }
}
