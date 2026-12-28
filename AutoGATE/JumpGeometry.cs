using System.Numerics;

namespace AutoGATE;

internal static class JumpGeometry
{
    internal readonly record struct LandingWindow(int Count,float Short,float Long,float Side)
    {
        public static LandingWindow From(IEnumerable<CalibrationSample> rows,Pace pace,float rise,float dt)
        {
            var prefix=pace+"/";
            var recent=rows.Where(x=>x.ShortKey?.StartsWith(prefix,StringComparison.Ordinal)==true &&
                x.ShortLag is >=.05f and <=.095f && float.IsFinite(x.ShortMiss+x.ShortResidual) &&
                Math.Abs(x.ShortMiss)<=.4f && Math.Abs(x.Height-rise)<=.55f && x.Distance>=.3f &&
                x.Fps>=35 && Math.Abs(1/x.Fps-dt)<=.005).TakeLast(12).ToArray();
            float floor=Math.Max(Radius,.045f+10*Math.Clamp(dt,.005f,.04f));
            if(recent.Length<4)return new(recent.Length,Math.Max(.26f,floor),Math.Max(.26f,floor),Math.Max(.20f,floor));
            return new(recent.Length,Math.Max(floor,.055f-recent.Min(x=>x.ShortMiss)),
                Math.Max(floor,.055f+recent.Max(x=>x.ShortMiss)),Math.Max(Radius,.04f+dt*8));
        }
        public bool Supported(Vector3 start,Vector3 goal,Func<Vector3,bool> support)
        {
            if(!support(goal) || JumpRecorder.Horizontal(start,goal)<.01f)return false;
            var axis=Vector3.Normalize(Ballistics.Flat(goal-start));
            var side=Vector3.Cross(Vector3.UnitY,axis);
            for(int i=0;i<8;i++)
            {
                float a=i*MathF.PI/4,c=MathF.Cos(a);
                var v=axis*c*(c<0?Short:Long)+side*MathF.Sin(a)*Side;
                if(!support(goal+v*.5f) || !support(goal+v))return false;
            }
            return true;
        }
    }

    // A minimum horizontal lift position is not a ground-support requirement:
    // once jump is accepted the character continues moving before rising.
    public static float CommandSupport(float command,float lift,float distance,float air,float top,float dt)
    {
        float minimum=distance-air;
        if(lift+.04f<minimum)return Math.Max(command,minimum);
        return Math.Max(command,Math.Min(minimum,command+top*Math.Clamp(dt,.005f,.025f)));
    }

    internal readonly record struct Miss(Vector3 Lift,Vector3 Target)
    {
        public bool Repeats(Vector3 lift,Vector3 target) =>
            Vector3.Distance(Lift,lift)<.23f && Vector3.Distance(Target,target)<.65f &&
            Vector3.Distance(Vector3.Lerp(Lift,Target,.3f),Vector3.Lerp(lift,target,.3f))<.19f;
    }

    internal readonly record struct Option(Vector3 Start,Vector3 Goal,Pace Mode,float Offset);
    // Keep the old short-jump boundary on the original marker. Evaluate range
    // on each landing separately, including markers beyond the jog envelope.
    public static Option? Joint(Vector3 from,Vector3 marker,Pace current,bool sprint,bool move,
        Func<Vector3,Vector3?> stand,Func<Option,bool> accept,bool course=false)
    {
        float distance=JumpRecorder.Horizontal(from,marker);
        if(current==Pace.Unknown || distance is <1.58f or >5f ||
            Ballistics.Validate(from,marker)!="")return null;
        var axis=Ballistics.Flat(marker-from)/distance;
        var side=Vector3.Cross(Vector3.UnitY,axis);
        Vector3[] starts=move ? [from,from+side*.18f,from-side*.18f,from-axis*.14f,
            from-axis*.28f,from+side*.33f,from-side*.33f] : [from];
        if(course && move)starts=[from,from+side*.32f,from-side*.32f,from-axis*.30f,
            from+side*.52f,from-side*.52f];
        Pace[] modes=sprint && current!=Pace.Sprint ? [current,Pace.Sprint] : [current];
        foreach(var probe in starts)
        {
            if(stand(probe) is not {} start)continue;
            var dir=Vector3.Normalize(Ballistics.Flat(marker-start));
            foreach(var mode in modes)
            {
                // Prefer small changes to the marker. A direct solution outranks
                // moving to a far edge. Exhaust both modes before moving the player.
                for(int i=0;i<=15;i++)
                {
                    float offset=(course ? i : i<=4 ? 4-i : i)*.08f;
                    var g=marker-dir*offset;
                    var choice=new Option(start,g,mode,offset);
                    if(accept(choice))return choice;
                    // Allow a line around the side of a post on the same platform.
                    if(course && i is 0 or 2 or 4)
                    {
                        var shift=Vector3.Cross(Vector3.UnitY,dir)*.20f;
                        foreach(int sign in new[]{1,-1})
                        {
                            var q=g+shift*sign;
                            var alt=new Option(start,q,mode,JumpRecorder.Horizontal(marker,q));
                            if(accept(alt))return alt;
                        }
                    }
                }
            }
        }
        return null;
    }

    public static IEnumerable<float> RetreatDistances(bool automatic,bool small)
    {
        if(small)
        {
            for(int i=1;i<=17;i++)yield return i*.1f;
            if(automatic)yield return 1.85f;
            yield break;
        }
        foreach(float d in automatic ? new[]{.7f,1.05f,1.4f,1.85f,.45f} : new[]{.45f,.7f,.95f,1.2f,1.45f,1.7f})
            yield return d;
    }

    public static bool StableLanding(Vector3 candidate,Vector3 original,float radius,Func<Vector3,bool> supported)
    {
        if(Math.Abs(candidate.Y-original.Y)>.04f || !supported(candidate))return false;
        for(int i=0;i<8;i++)
        {
            float a=i*MathF.PI/4;
            var offset=new Vector3(MathF.Cos(a),0,MathF.Sin(a))*radius;
            if(!supported(candidate+offset*.5f) || !supported(candidate+offset))return false;
        }
        return true;
    }

    // Sample a rounded body envelope. These are planning margins, not native hitbox data.
    public const float Radius=.16f;
    private static readonly float[] Heights=[.065f,.39f,.88f,1.44f];

    // A short jump takes off after accelerating, even if the max-speed range
    // would span the full distance. Solve d = v²/(2a) + v * flight.
    public static Vector3 Lift(Vector3 start,Vector3 goal,float top)
    {
        float f=Ballistics.Duration(goal.Y-start.Y);
        var line=Ballistics.Flat(goal-start);
        float d=line.Length();
        if(!float.IsFinite(f) || d<.001f || top<=0)return start;
        const float accel=30;
        float v=Math.Min(top,MathF.Sqrt(accel*accel*f*f+2*accel*d)-accel*f);
        return start+line*Math.Clamp(1-v*f/d,0,1);
    }

    // The jump starts accepting movement before the first upward frame.
    // Ground is required through the command, plus the full-speed minimum run.
    public static Vector3 SupportEnd(Vector3 start,Vector3 goal,float top)
    {
        var lift=Lift(start,goal,top);
        var delta=Ballistics.Flat(lift-start);
        float run=delta.Length();
        if(run<.001f)return start;
        float v=Math.Min(top,MathF.Sqrt(60*run));
        float delay=Math.Min(.066f,v/30);
        float command=run-delay*(v-15*delay);
        float minRun=JumpRecorder.Horizontal(start,Ballistics.Launch(start,goal,top));
        return start+delta*(Math.Clamp(Math.Max(command,minRun),0,run)/run);
    }

    public static bool CrestWindow(float distance,float rise,float wall,out float hold,out float release)
    {
        hold=wall-Radius-.055f;
        release=distance*(2*Ballistics.ApexTime-Ballistics.Duration(rise+.10f))/Ballistics.Duration(rise);
        return rise is >=.4f and <=1.65f && wall is >=.35f and <=1.25f &&
               distance-wall>.55f && release-hold is >0 and <=.22f;
    }

    public static bool Sweep(Vector3 lift,Vector3 goal,Func<Vector3,bool> bodyClear,
        Func<Vector3,Vector3,float,bool> blocked,out string reason,float hold=0,float release=0)
    {
        reason="invalid";
        var flat=Ballistics.Flat(goal-lift);
        float distance=flat.Length(), flight=Ballistics.Duration(goal.Y-lift.Y);
        if(!float.IsFinite(flight+distance) || distance<.01f || distance>20.1f)return false;
        var forward=flat/distance;
        var side=Vector3.Cross(Vector3.UnitY,forward);
        int steps=Math.Clamp((int)Math.Ceiling(distance/.16f),18,96);
        var prev=lift;
        for(int i=1;i<=steps;i++)
        {
            float u=i/(float)steps;
            float travel=release>0 ? Math.Min(distance*u,hold)+Math.Max(0,distance*u-release) : distance*u;
            var feet=lift+forward*travel+Vector3.UnitY*Ballistics.Rise(u*flight);
            if(!bodyClear(feet)){reason="vertical";return false;}
            var segment=feet-prev;
            float len=segment.Length();
            if(len<.00001f)return false;
            var dir=segment/len;
            foreach(float y in Heights)
            {
                var origin=prev+Vector3.UnitY*y;
                float r=y<.1f ? .085f : Radius;
                if(blocked(origin,dir,len) || blocked(origin+side*r,dir,len) ||
                   blocked(origin-side*r,dir,len) || blocked(origin+forward*r,dir,len) ||
                   blocked(origin-forward*r,dir,len))
                {
                    reason=y<.1f?"foot":y<.5f?"knee":y<1?"torso":"head";
                    return false;
                }
            }
            prev=feet;
        }
        reason="clear";
        return true;
    }

    public static IEnumerable<Vector3> Starts(Vector3 from,Vector3 goal)
    {
        var delta=Ballistics.Flat(goal-from);
        if(delta.LengthSquared()<.04f)yield break;
        var axis=Vector3.Normalize(delta);
        var side=Vector3.Cross(Vector3.UnitY,axis);
        // Small offsets first. Preserve the landing point and vary approach angle.
        foreach(float back in new[]{0f,.38f,-.23f})
        foreach(float shift in new[]{.32f,.55f,.82f,1.12f,1.42f})
        foreach(int sign in new[]{1,-1})
            yield return from-axis*back+side*(shift*sign);
    }

    public static bool NeedSprint(Pace mode,bool normalFits,bool sprintFits)=>
        mode is Pace.Normal or Pace.Jog && !normalFits && sprintFits;
}
