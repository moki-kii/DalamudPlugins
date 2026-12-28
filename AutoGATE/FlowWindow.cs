using System.Numerics;
namespace AutoGATE;

internal static class FlowWindow
{
    public static bool NearWalk(Vector3 pos,Vector3 node) =>
        JumpRecorder.Horizontal(pos,node)<=.70f && Math.Abs(pos.Y-node.Y)<.36f;

    public static bool CanHop(Vector3 pos,Vector3 goal) =>
        JumpRecorder.Horizontal(pos,goal) is >.28f and <=4.6f && goal.Y-pos.Y is >=-2.5f and <=1.78f &&
        (Math.Abs(goal.Y-pos.Y)>.30f || JumpRecorder.Horizontal(pos,goal)>1.25f);

    // Aim down the jump axis, keeping the navigation endpoint on the takeoff platform.
    public static bool Align(Vector3 origin,Vector3 walk,Vector3 goal,float speed,out Vector3 end)
    {
        end=walk;
        var flat=Ballistics.Flat(goal-origin);
        var run=flat.Length()-speed*Ballistics.Duration(goal.Y-origin.Y);
        if(!float.IsFinite(run) || run<1.05f || speed<5.9f || goal.Y-origin.Y< -3 ||
            Math.Abs(walk.Y-origin.Y)>.18f)return false;
        var candidate=origin+Vector3.Normalize(flat)*(run+.08f);
        if(Vector3.Distance(candidate,walk)>1.25f)return false;
        end=candidate;return true;
    }

    public static bool Predict(Vector3 pos,Vector3 end,Vector3 mark,Vector3 v,float top,float dt,
        out Vector3 lift,out Vector3 landing)
    {
        lift=landing=default;
        float speed=v.Length(),flight=Ballistics.Duration(mark.Y-pos.Y);
        if(!float.IsFinite(flight+speed+dt+top) || dt is <=0 or >.035f || top<5.9f ||
           Math.Abs(speed-top)>.32f || Math.Abs(end.Y-pos.Y)>.18f || mark.Y-pos.Y< -3)return false;
        var dir=v/speed;
        var run=Ballistics.Flat(end-pos);
        float forward=Vector3.Dot(run,dir);
        if(forward is <.30f or >2.85f || (run-dir*forward).Length()>.24f)return false;
        lift=pos+dir*(top*(TakeoffPlan.Windup+dt));
        landing=lift+dir*(top*flight);landing.Y=mark.Y;
        var miss=landing-mark;
        float along=Vector3.Dot(miss,dir);
        return Math.Abs(along)<=.38f && (miss-dir*along).Length()<=.21f;
    }
}
