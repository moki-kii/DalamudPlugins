using System.Numerics;

namespace AutoGATE;

internal struct PickButtons
{
    private bool armed;
    public (bool Left, bool Right) Step(bool focused, bool left, bool right)
    {
        var accept = focused && armed;
        armed = focused && !left && !right;
        return (accept && left && !right, accept && right);
    }
}

internal static class PointPicker
{
    // The game can leave RaycastHit.Normal at zero even on walkable platforms.
    public static bool SameFloor(Vector3 hit, Vector3 ground) =>
        Vector3.DistanceSquared(hit,ground) <= .10f*.10f;

    public static bool Inside(Vector2 p, Vector2 origin, Vector2 size) =>
        p.X >= origin.X && p.Y >= origin.Y && p.X < origin.X + size.X && p.Y < origin.Y + size.Y;

    public const float MaxDistance=20f;
    public static bool InMarkerRange(Vector3 pos, Vector3 at) =>
        float.IsFinite((pos-at).LengthSquared()) && JumpRecorder.Horizontal(pos,at)<=MaxDistance+.0001f && Math.Abs(pos.Y-at.Y)<=32;

    public static float Score(Vector3 pos, Vector3 at, float pixels) =>
        !InMarkerRange(pos,at) || !float.IsFinite(pixels) || pixels>18 ? float.MaxValue :
        pixels + (Ballistics.ValidateTarget(pos,at)=="" ? 0 : 20);

    public static string Reason(bool ready, bool inside, bool captured, string ray, Vector3 pos, Vector3 at, bool mark=false) =>
        !ready ? "等待地图与角色数据" :
        !inside ? "鼠标在游戏视口外" :
        captured ? "鼠标被界面捕获" :
        ray == "miss" ? "未命中地面" :
        ray != "hit" ? "地面坐标读取异常" :
        mark ? InMarkerRange(pos,at) ? "" : "超出附近标记范围" :
        Ballistics.ValidateTarget(pos, at);
}

internal enum Pace { Unknown, Normal, Jog, Sprint }

internal readonly record struct Arc(Vector3 Origin, Vector3 Velocity, float Duration)
{
    public Vector3 Point(float seconds) =>
        Origin + Velocity * seconds + Vector3.UnitY * Ballistics.Rise(seconds);
    public Vector3 End => Point(Duration);
}

internal static class Ballistics
{
    public static bool SuspectImpact(float cross, float heightError, float detour) =>
        cross > .10f || Math.Abs(heightError) > .10f || detour > .12f;
    public const float Peak = 1.803f, ApexTime = .3545f;
    // Zone 628 observed +1.800 m. Allow for world-coordinate rounding at that boundary.
    public const float DirectRise=1.8002f;
    public static float Rise(float t) => Peak * (1 - MathF.Pow(t / ApexTime - 1, 2));
    public static float Duration(float dy) =>
        dy > Peak ? float.NaN : ApexTime * (1 + MathF.Sqrt(1 - dy / Peak));
    public static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
    public static Vector3 Forward(float yaw) => new(MathF.Sin(yaw), 0, MathF.Cos(yaw));
    public static float Top(this Pace p) => p switch
    {
        Pace.Normal => 6, Pace.Jog => 7.2f, Pace.Sprint => 7.8f, _ => 0
    };
    public static string Label(this Pace p) => p switch
    {
        Pace.Normal => "普通", Pace.Jog => "慢跑", Pace.Sprint => "疾跑", _ => "未定"
    };
    public static Pace Infer(double speed) => speed switch
    {
        >= 5.88 and <= 6.12 => Pace.Normal,
        >= 7.08 and <= 7.32 => Pace.Jog,
        >= 7.68 and <= 7.92 => Pace.Sprint,
        _ => Pace.Unknown
    };

    public static bool SupportedDescent(float y,float next,float ahead) =>
        y-next>.035f && y-next<=Math.Min(.72f,.05f+ahead*1.1f);

    public static Vector3 Launch(Vector3 from,Vector3 to,float speed)
    {
        var delta=Flat(to-from);
        float distance=delta.Length(), duration=Duration(to.Y-from.Y);
        if(distance<.001f || !float.IsFinite(duration))return from;
        return from+delta*(Math.Max(0,distance-speed*duration)/distance);
    }

    public static bool CanPrepare(Vector3 origin,Vector3 goal) =>
        Flat(goal-origin).Length() is >=.15f and <1.5f && goal.Y-origin.Y is >=-16f and <=DirectRise;

    public static string ValidateTarget(Vector3 origin, Vector3 target) => Validate(origin,target,2.5f);
    public static string Validate(Vector3 origin, Vector3 target) => Validate(origin,target,DirectRise);
    private static string Validate(Vector3 origin, Vector3 target,float maxRise)
    {
        var delta = target - origin;
        if (!float.IsFinite(delta.LengthSquared())) return "坐标无效";
        if (delta.Y > maxRise) return "目标高度过高，请换到更高的起跳位置";
        if (delta.Y < -16f) return "落差超过 16 米，仅可标记";
        if (!PointPicker.InMarkerRange(origin,target)) return "水平距离超过 20 米，请靠近目标";
        if (Flat(delta).Length()<1.1999f) return "水平距离不足 1.2 米，仅可标记";
        return "";
    }
}

internal enum TrialStep { Wait, Jump, Cancel }
internal readonly record struct Decision(TrialStep Step, string Reason, float PredictedError = 0,
    float NextError = 0, float ReferenceError = 0);

// Pure planner. Positive error = projected overshoot. The lead compensates for
// the delay between measuring position and the game consuming the action.
internal sealed class TakeoffPlan(Vector3 origin, Vector3 target, Pace pace, float leadFrames, ShortJump? shortJump = null)
{
    public readonly ShortJump? Short = shortJump;
    public readonly float Distance = JumpRecorder.Horizontal(origin,target);
    // The jumping flag precedes vertical movement by about 55-60 ms.
    public const float Windup = .057f;
    public static bool ReleaseMovement(bool airborne, float rise, double elapsed) =>
        (airborne && rise >= .15f) || elapsed >= .18;
    public static bool ReleaseMovement(bool airborne, bool grounded, float airRise, double elapsed) =>
        (airborne && !grounded && airRise >= .15f) || elapsed >= .22;

    public readonly Vector3 Goal = target;
    public readonly Vector3 Direction = Vector3.Normalize(Ballistics.Flat(target - origin));
    public readonly Pace Mode = pace;
    private bool speedSpike;
    private float meanDt;
    public Decision Evaluate(Vector3 position, Vector3 velocity, float acceleration, float dt, double elapsed, bool supported=false, float? liftHeight=null)
    {
        var offset = Ballistics.Flat(Goal - position);
        var left = Vector3.Dot(offset, Direction);
        var along = Vector3.Dot(velocity, Direction);
        var lateral = (offset - left * Direction).Length();
        if (!float.IsFinite(left + along + dt + acceleration + position.Y) || dt is <= 0 or > .080f)
            return new(TrialStep.Cancel, "采样间隔或读数异常");
        if (elapsed > Math.Max(2.4,Distance/Math.Max(1f,Mode.Top())+.65) || (elapsed > .6 && along < .15f))
            return new(TrialStep.Cancel, "助跑超时或受阻");
        var progress = Math.Max(0, Distance - left);
        var slopeAllowance = Math.Max(.18f, Math.Min(.65f, progress * .58f + .15f));
        if (supported && position.Y < origin.Y)
            slopeAllowance = Math.Max(slopeAllowance,Math.Min(1.5f,.18f+progress*.95f));
        if (lateral > .28f || Math.Abs(position.Y-origin.Y) > slopeAllowance || along < -.4f)
            return new(TrialStep.Cancel, "偏离助跑线或地面高度变化");
        if (left <= .15f) return new(TrialStep.Cancel, "已越过目标");
        if (along > Mode.Top() + .7f)
        {
            if (speedSpike || along > Mode.Top() * (Mode==Pace.Normal ? 1.40f : 1.28f) || dt > .025f)
                return new(TrialStep.Cancel, "持续超速或速度异常");
            speedSpike = true;
            return new(TrialStep.Wait, "复核速度尖峰");
        }
        speedSpike = false;
        if (Short != null) meanDt = meanDt == 0 ? dt : .7f*meanDt + .3f*dt;
        if (along < .2f || velocity.Length() > along * 1.04f) return new(TrialStep.Wait, "等待对准");
        var flight = Ballistics.Duration(Goal.Y - (liftHeight ?? position.Y));
        if (!float.IsFinite(flight)) return new(TrialStep.Cancel, "跳高不足");
        if (Short is {} model)
            return model.Decide(Distance-left, Distance, flight, Mode.Top(), dt, (float)elapsed, leadFrames, meanDt);
        float Error(float delay)
        {
            var v = Math.Clamp(along + Math.Clamp(acceleration, 0f, 38f) * delay, 0, Mode.Top());
            return v * flight + (along + v) * delay * .5f - left;
        }
        var error = Error(Windup + dt * leadFrames);
        if (error > .38f) return new(TrialStep.Cancel, "错过起跳点", error);
        var next = Error(Windup + dt * (leadFrames + 1));
        if (error >= -.28f && (error >= 0 || Math.Abs(error) <= Math.Abs(next)))
            return new(TrialStep.Jump, "起跳", error);
        return new(TrialStep.Wait, "助跑", error);
    }
}

internal readonly record struct VelocityFrame(JumpFrame Frame, Vector3 Velocity, float Dt, float Accel, Pace Mode);

internal sealed class MotionHistory
{
    private readonly Queue<VelocityFrame> history = new();
    public VelocityFrame Latest { get; private set; }
    public bool Ready => history.Count >= 3;
    public float FrameTime()
    {
        var frames=history.TakeLast(20).Where(x=>x.Dt>0).Select(x=>x.Dt).Order().ToArray();
        return frames.Length==0 ? 0 : frames[frames.Length/2];
    }
    public void Reset() { history.Clear(); Latest = default; }
    public bool Add(JumpFrame f, Pace mode)
    {
        var dt = (float)(f.Time - Latest.Frame.Time);
        var delta = f.Position - Latest.Frame.Position;
        var continuous = history.Count > 0 && dt is > .0001f and <= .30f &&
            Ballistics.Flat(delta).Length() <= .65f + 15*dt && Math.Abs(delta.Y) <= 1+30*dt;
        if (!continuous) { Reset(); dt = 0; }
        var v = continuous ? delta / dt : Vector3.Zero;
        var accel = continuous ? (Ballistics.Flat(v).Length() - Ballistics.Flat(Latest.Velocity).Length()) / dt : 0;
        Latest = new(f, v, dt, accel, mode);
        history.Enqueue(Latest);
        while (history.Peek().Frame.Time < f.Time - 5 || history.Count > 3000) history.Dequeue();
        return continuous;
    }

    public VelocityFrame[] Range(double from, double to) =>
        history.Where(x => x.Frame.Time >= from && x.Frame.Time <= to).ToArray();

    public float RunAcceleration(double start, float run)
    {
        // For semi-implicit movement x = a/2 * (sum(dt)^2 + sum(dt²)).
        // Ignore stationary frames before navigation starts and very short runs.
        float duration = 0, squares = 0;
        int frames = 0;
        foreach (var item in history)
        {
            if (item.Frame.Time <= start) continue;
            if (frames == 0 && Ballistics.Flat(item.Velocity).Length() < .10f) continue;
            duration += item.Dt;
            squares += item.Dt*item.Dt;
            frames++;
        }
        return frames >= 4 && duration > .035f ? 2*run/(duration*duration+squares) : 0;
    }

    // Check a spike against actual displacement, independent of the acceleration extrapolation.
    public bool ConfirmCruise(Vector3 direction, Pace mode, out float mean)
    {
        var from=Latest.Frame.Time-.065;
        int count=0;
        JumpFrame first=default;
        foreach(var sample in history)
        {
            if(sample.Frame.Time<from)continue;
            if(sample.Mode!=mode || sample.Frame.Flags!=0)return Fail(out mean);
            if(count++==0)first=sample.Frame;
        }
        double span=Latest.Frame.Time-first.Time;
        if(count<4 || span<.04)return Fail(out mean);
        var velocity=Ballistics.Flat(Latest.Frame.Position-first.Position)/(float)span;
        mean=Vector3.Dot(velocity,direction);
        return mean>=mode.Top()*.72f && mean<=mode.Top()*1.10f &&
               (velocity-direction*mean).Length()<.35f;
        static bool Fail(out float value){value=0;return false;}
    }

    public Vector3 ApproachVelocity()
    {
        // At cruising speed, a single long frame followed by a short one
        // can produce a false acceleration spike. Use net displacement.
        var cruise = Ballistics.Flat(Recent(.065f));
        var top = Latest.Mode.Top();
        if (top > 0 && cruise.Length() >= top * .95f && cruise.Length() <= top * 1.12f)
            return Vector3.Normalize(cruise) * top;
        // Two frames smooth input jitter. Their midpoint lags the endpoint by one frame.
        var v = Ballistics.Flat(Recent(Latest.Dt * 2.1f));
        if (v.LengthSquared() < .001f) return v;
        return v + Vector3.Normalize(v) * (Math.Clamp(Latest.Accel, 0, 38) * Latest.Dt);
    }

    // Rolling displacement reduces noise in per-frame samples.
    public Vector3 Recent(float seconds)
    {
        var end = Latest.Frame;
        JumpFrame begin = end;
        foreach (var v in history)
            if (v.Frame.Time >= end.Time - seconds) { begin = v.Frame; break; }
        return begin.Time < end.Time ? (end.Position - begin.Position) / (float)(end.Time - begin.Time) : Latest.Velocity;
    }
}
