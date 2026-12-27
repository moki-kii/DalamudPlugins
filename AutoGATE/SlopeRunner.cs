using System.Numerics;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private SlopePlan? slopePlan;
    private bool slopeAlign;

    private static Vector3? SlopeFloor(Vector3 at)
    {
        if(!FootRay(at+Vector3.UnitY*.32f,-Vector3.UnitY,out var h,1.25f))return null;
        return h.Point;
    }
    private static bool SlopeAt(Vector3 pos,Vector3 goal)
    {
        var axis=Ballistics.Flat(goal-pos);
        if(axis.LengthSquared()<1.4f)return false;
        var probe=Vector3.Normalize(axis)*.18f;
        return SlopePlan.Relevant(pos,goal,pos.Y-(SlopeFloor(pos+probe)?.Y??pos.Y),
            (SlopeFloor(pos-probe)?.Y??pos.Y)-pos.Y);
    }

    private static bool SlopeWalk(Vector3 from,Vector3 to)
    {
        var axis=Ballistics.Flat(to-from);
        if(axis.LengthSquared()<.0004f)return true;
        if(!WalkSurface(from,to,out var end) || Math.Abs(end.Y-to.Y)>.10f)return false;
        var side=Vector3.Cross(Vector3.Normalize(axis),Vector3.UnitY)*.105f;
        return WalkSurface(from+side,to+side,out var a) && WalkSurface(from-side,to-side,out var b) &&
            Math.Abs(a.Y-end.Y)<.20f && Math.Abs(b.Y-end.Y)<.20f;
    }

    private static bool SlopeClear(Vector3 lift,Vector3 goal)
    {
        return BodyClear(lift) && BodyClear(goal) && ClearArc(lift,goal);
    }

    private SlopePlan? SearchSlope(Vector3 pos,Vector3 goal,bool move,double t,float? speed=null)
    {
        if(!IsGrounded(pos) || !Ground(goal,out var floor,.26f,.54f,.12f) || !BodyClear(floor))return null;
        int blocked=0;
        bool Clear(Vector3 lift,Vector3 end)
        {
            if(RepeatsMiss(lift,end) || !SlopeClear(lift,end)){blocked++;return false;}
            return true;
        }
        float top=speed??currentPace.Top();
        var candidate=SlopePlan.Find(pos,goal,top,move,SlopeFloor,SlopeWalk,Clear);
        trace.Event("SLOPE_PLAN",$"zone={captureZone} move={move} from={pos:F3} goal={goal:F3} pace={currentPace} top={top:F1} blocked={blocked} start={candidate?.Start:F3} lift={candidate?.Lift:F3} speed={candidate?.Speed:F3} error={candidate?.Error:F3}");
        if(candidate is {} p && birdSite!=null && (!SafeBirdWalk(pos,p.Start,t) ||
            birdHazards.Any(b=>Bird.JumpThreat(p.Start,p.Lift,goal,b,t+JumpRecorder.Horizontal(pos,p.Start)/6+.4,top))))
            return null;
        return candidate;
    }
}
