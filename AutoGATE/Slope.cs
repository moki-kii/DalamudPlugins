using System.Numerics;

namespace AutoGATE;

internal readonly record struct SlopePlan(Vector3 Start,Vector3 Lift,Vector3 Goal,float Speed,float Error)
{
    public float Run=>JumpRecorder.Horizontal(Start,Lift);
    public Vector3 Direction=>Vector3.Normalize(Ballistics.Flat(Goal-Start));
    // 6.754 m/s after 0.824 m of downhill run gives an effective 27.68 m/s².
    public const float Acceleration=27.7f;

    public static bool Relevant(Vector3 pos,Vector3 goal,float down,float up)
    {
        float d=JumpRecorder.Horizontal(pos,goal);
        return d is >=1.2f and <=20.001f && goal.Y-pos.Y is >=-2.5f and <=2.5f &&
            (down is >=.035f and <=.26f || up is >=.035f and <=.26f);
    }

    // Sample continuous ground from the player, never snap through gaps.
    public static SlopePlan? Find(Vector3 pos,Vector3 goal,float top,bool reposition,
        Func<Vector3,Vector3?> floor,Func<Vector3,Vector3,bool> walk,
        Func<Vector3,Vector3,bool> clear)
    {
        if(top<=0 || !float.IsFinite(top) || Ballistics.ValidateTarget(pos,goal)!="")return null;
        float length=JumpRecorder.Horizontal(pos,goal);
        bool compact=length is >=1.5f and <=5f && length<=top*Ballistics.Duration(goal.Y-pos.Y)+top*top/60f;
        var axis=Vector3.Normalize(Ballistics.Flat(goal-pos));
        var right=Vector3.Cross(axis,Vector3.UnitY);
        List<(SlopePlan Plan,float Cost)> possible=[];
        int samples=0;
        foreach(float offset in new float[]{0,.18f,-.18f,.34f,-.34f})
        {
            if(!reposition && offset!=0)break;
            var prev=pos;
            for(int n=0;n<=(reposition?17:0);n++)
            {
                float back=n*.10f;
                var probe=pos-axis*back+right*offset;
                probe.Y=prev.Y;
                if(floor(probe) is not {} start || Math.Abs(start.Y-prev.Y)>.19f)break;
                prev=start;
                float shift=JumpRecorder.Horizontal(pos,start);
                if(samples>4800)break;
                if(shift>1.71f || shift>.02f && shift<(compact?.19f:.25f) || start.Y<pos.Y-.10f)continue;
                var direction=Vector3.Normalize(Ballistics.Flat(goal-start));
                var lift=start;
                float distance=JumpRecorder.Horizontal(start,goal);
                for(int j=1;j<=Math.Min(240,(distance-.6f)/.04f);j++)
                {
                    if(++samples>4800)break;
                    float run=j*.04f;
                    var at=start+direction*run;at.Y=lift.Y;
                    if(floor(at) is not {} g || Math.Abs(g.Y-lift.Y)>.085f)break;
                    lift=g;
                    float dy=goal.Y-lift.Y;
                    if(dy>Ballistics.DirectRise || dy < -2.5f || run<.14f)continue;
                    float speed=Math.Min(top,MathF.Sqrt(2*Acceleration*run));
                    float error=run+speed*Ballistics.Duration(dy)-distance;
                    if(Math.Abs(error)>.15f)continue;
                    float cost=Math.Abs(error)+.07f*shift+.08f*Math.Abs(offset)+
                        Math.Max(0,dy-1.70f)*1.2f+.01f*run;
                    possible.Add((new(start,lift,goal,speed,error),cost));
                }
            }
        }
        foreach(var (plan,_) in possible.OrderBy(x=>compact ? MathF.Round(JumpRecorder.Horizontal(pos,x.Plan.Start)*10) : 0).ThenBy(x=>x.Cost).Take(32))
        {
            if(!walk(pos,plan.Start) || !walk(plan.Start,plan.Lift) || !clear(plan.Lift,goal))continue;
            return plan;
        }
        return null;
    }

    public static bool ClearSweep(Vector3 lift,Vector3 goal,Func<Vector3,bool> bodyClear,
        Func<Vector3,Vector3,float,bool> blocked)
    {
        return JumpGeometry.Sweep(lift,goal,bodyClear,blocked,out _);
    }

    public static (float Length,float Speed) Project(float speed,float top,float delay)
    {
        speed=Math.Clamp(speed,0,top);
        float accelerating=Math.Min(delay,(top-speed)/Acceleration);
        float v=speed+Acceleration*accelerating;
        return ((v+speed)*.5f*accelerating+v*(delay-accelerating),v);
    }

    public Decision Timing(Vector3 pos,Vector3 velocity,float top,float dt,float lead,
        Func<Vector3,Vector3?> floor,out Vector3 predicted)
    {
        predicted=pos;
        var direction=Direction;
        float speed=Vector3.Dot(velocity,direction);
        float along=Vector3.Dot(pos-Start,direction);
        if(!float.IsFinite(speed+dt+along) || dt is <=0 or >.08f || speed<-.4f || speed>top*1.35f ||
           (Ballistics.Flat(pos-Start)-direction*along).Length()>.18f)
            return new(TrialStep.Cancel,"斜坡助跑偏离");
        if(speed<.25f)return new(TrialStep.Wait,"等待斜坡加速");
        float delay=TakeoffPlan.Windup+dt*lead;
        var now=Project(speed,top,delay);
        var next=Project(speed,top,delay+dt);
        if(floor(pos+direction*now.Length) is not {} lift || Math.Abs(lift.Y-pos.Y)>now.Length*1.4f+.05f)
            return new(TrialStep.Cancel,"预计离地处无连续支撑");
        predicted=lift;
        float height=Goal.Y-lift.Y;
        if(height>Ballistics.DirectRise)return new(TrialStep.Cancel,"已错过斜坡起跳高度");
        float error=now.Speed*Ballistics.Duration(height)-JumpRecorder.Horizontal(lift,Goal);
        float nextError=float.NaN;
        if(floor(pos+direction*next.Length) is {} later && Goal.Y-later.Y<=Ballistics.DirectRise)
            nextError=next.Speed*Ballistics.Duration(Goal.Y-later.Y)-JumpRecorder.Horizontal(later,Goal);
        float past=along+now.Length-Run;
        if(past>.22f)return new(TrialStep.Cancel,"错过斜坡离地点",error);
        if(past<-.12f)return new(TrialStep.Wait,"接近斜坡起跳区",error,nextError);
        if(Math.Abs(error)<=.21f && (!float.IsFinite(nextError) || Math.Abs(error)<=Math.Abs(nextError)))
            return new(TrialStep.Jump,"斜坡起跳",error,nextError);
        if(!float.IsFinite(nextError))return new(TrialStep.Cancel,"斜坡起跳余量不足",error);
        return new(TrialStep.Wait,"复核斜坡起跳时机",error,nextError);
    }
}
