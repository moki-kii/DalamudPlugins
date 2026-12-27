using System.Numerics;

namespace AutoGATE;

internal readonly record struct JumpFrame(double Time, Vector3 Position, int Flags, float Facing);
internal readonly record struct Flight(JumpFrame Start, JumpFrame End, float Peak, float Approach,
    int Frames, int Flags, double LongestFrame, float Travel, int Level)
{
    public double Seconds => End.Time - Start.Time;
    public float Height => End.Position.Y - Start.Position.Y;
    public float Distance => JumpRecorder.Horizontal(Start.Position, End.Position);
    public double Fps => Frames / Seconds;
    public string Quality => LongestFrame > .12 ? "掉帧" :
        Height < -2.5f || Seconds > 1.6 ? "大落差" :
        Travel - Distance > .35f ? "转向" :
        Peak < .25f || Seconds < .24 ? "短位移" : "有效";
    public CalibrationSample Sample() => new()
    {
        Level = Level, Height = Height, Distance = Distance, Seconds = Seconds,
        Speed = Approach, Fps = Fps
    };
}

// All times are monotonic seconds. The last grounded position and first stationary
// height on descent define the measured endpoints, even if a jump flag lags.
internal sealed class JumpRecorder
{
    private JumpFrame prev, start, landing;
    private bool initialized, descending, slopeContact;
    private int frames, flags, level, landingFrames;
    private float peak, approach, travel, landingTravel;
    private double maxDt;
    private readonly Queue<JumpFrame> history = new();
    public bool InAir { get; private set; }
    public string? Rejection { get; private set; }
    public static float Horizontal(Vector3 a, Vector3 b) =>
        MathF.Sqrt((a.X-b.X)*(a.X-b.X) + (a.Z-b.Z)*(a.Z-b.Z));

    public void Reset()
    {
        initialized = InAir = descending = slopeContact = false;
        history.Clear();
        Rejection = null;
    }

    public Flight? Step(JumpFrame cur, int selected, bool grounded = false)
    {
        Rejection = null;
        if (!initialized)
        {
            history.Enqueue(prev = cur);
            initialized = true;
            return null;
        }
        var last = prev;
        prev = cur;
        var dt = cur.Time - last.Time;
        var dy = cur.Position.Y - last.Position.Y;
        var dx = Horizontal(cur.Position,last.Position);
        if (dt <= 0 || dt > .30 || dx > .65 + 15 * dt || Math.Abs(dy) > 1 + 30 * dt)
        {
            var flying = InAir;
            Reset();
            if (flying) Rejection = "时间或坐标突变";
            return null;
        }
        // True takeoff vertical velocity is ~10 m/s; running up a slope with an early
        // jump flag can exceed 0.6 m/s while still grounded. Require a real impulse.
        var riseThreshold = grounded ? 4.5 : (cur.Flags != 0 ? 2.5 : 2.8);
        var rising = dy > .0005 && dy / dt > riseThreshold;
        if (!InAir)
        {
            while (history.Count > 1 && cur.Time - history.Peek().Time > .14) history.Dequeue();
            if (!rising)
            {
                history.Enqueue(cur);
                return null;
            }
            var pre = history.Peek();
            approach = (float)(Horizontal(last.Position, pre.Position) / Math.Max(.001, last.Time - pre.Time));
            start = last;
            peak = travel = 0;
            frames = flags = landingFrames = 0;
            maxDt = 0;
            descending = false;
            InAir = true;
            level = selected;
        }
        frames++;
        flags |= cur.Flags;
        maxDt = Math.Max(maxDt, dt);
        travel += dx;
        peak = Math.Max(peak, cur.Position.Y - start.Position.Y);
        if (cur.Time - start.Time > 4)
        {
            Reset();
            Rejection = "腾空超时";
            return null;
        }
        // On a ramp the character may keep moving vertically after landing.
        // Preserve first contact only while both the ground and cleared flags persist.
        bool contact=grounded && flags!=0 && cur.Flags==0 && peak>1.4f &&
            cur.Time-start.Time>=Ballistics.ApexTime && Math.Abs(dy/dt)<4.5;
        if(slopeContact && !contact){slopeContact=false;landingFrames=0;}
        if(contact && landingFrames==0)
        {
            slopeContact=true;
            landing=cur;
            landingFrames=frames;
            landingTravel=travel;
        }
        if (!slopeContact && dy < -.0005)
        {
            descending = true;
            landingFrames = 0;
        }
        if (descending && Math.Abs(dy) <= .0005 && landingFrames == 0)
        {
            landing = last;
            landingFrames = frames - 1;
            landingTravel = travel - dx;
        }
        if (!slopeContact && landingFrames > 0 && (Math.Abs(cur.Position.Y - landing.Position.Y) > .005 || dy < -.0005))
            landingFrames = 0;
        if (landingFrames == 0 || cur.Time - landing.Time < .05) return null;
        var flight = new Flight(start, landing, peak, approach, landingFrames, flags, maxDt, landingTravel, level);
        Reset();
        initialized = true;
        history.Enqueue(prev = cur);
        if (peak < .12f || flight.Seconds < .15) return null;
        return flight;
    }
}

public sealed class CalibrationSample
{
    public string? ShortKey { get; set; }
    public float ShortResidual { get; set; }
    public float ShortAccel { get; set; }
    public float ShortLag { get; set; }
    public float ShortEffectiveLag { get; set; }
    public float ShortMiss { get; set; }
    public string? Movement { get; set; }
    public float LaunchSpeed { get; set; }
    public int Level { get; set; }
    public float Height { get; set; }
    public float Distance { get; set; }
    public double Seconds { get; set; }
    public float Speed { get; set; }
    public double Fps { get; set; }
}

internal static class CalibrationDefaults
{
    private static readonly CalibrationSample[] Rows = Load();
    public static int Count => Rows.Length;
    public static readonly IReadOnlyList<CalibrationSample> ShortRows =
        Array.AsReadOnly(Rows.Where(s=>s.ShortKey!=null).ToArray());
    public static readonly ILookup<string,CalibrationSample> Groups = Rows.ToLookup(Calibration.Group);

    private static CalibrationSample[] Load()
    {
        using var stream=typeof(CalibrationDefaults).Assembly.GetManifestResourceStream("CalibrationDefaults.json")
            ?? throw new InvalidOperationException("缺少内置跳跃数据");
        return System.Text.Json.JsonSerializer.Deserialize<CalibrationSample[]>(stream)!;
    }

    // Source measurements are rounded for distribution. Avoid counting an existing trial twice.
    public static bool SameTrial(CalibrationSample a, CalibrationSample b) =>
        a.ShortKey==b.ShortKey && Math.Abs(a.Distance-b.Distance)<.00002 &&
        Math.Abs(a.Height-b.Height)<.00002 && Math.Abs(a.Seconds-b.Seconds)<.00002 &&
        Math.Abs(a.ShortResidual-b.ShortResidual)<.000002 && Math.Abs(a.Fps-b.Fps)<.06;
}

internal static class Calibration
{
    public static string Group(CalibrationSample s)
    {
        var actual = s.Seconds > 0 ? s.Distance / s.Seconds : 0;
        var inferred = Ballistics.Infer(actual);
        var pace = s.Movement ?? ("旧·" + inferred.Label() + "?");
        var mode = s.Level > 0 ? $"{pace} 档{s.Level}" : s.Distance < .1f ? "原地" :
            pace + (Math.Abs(actual - (s.Movement switch {
                "慢跑" => 7.2, "疾跑" => 7.8, "普通" => 6, _ => inferred.Top()
            })) <= .12 ? "全速" : "短跳");
        var height = MathF.Round(s.Height * 4, MidpointRounding.AwayFromZero) / 4;
        return mode + (height == 0 ? " 平地" : $" 高差{height:+0.##;-0.##}");
    }

    public static (int Count, float Median, float Mad, float Range) Summary(IEnumerable<CalibrationSample> samples)
    {
        static float Median(float[] sorted) => (sorted[(sorted.Length-1)/2] + sorted[sorted.Length/2])/2;
        var d = samples.Select(x => x.Distance).Order().ToArray();
        if (d.Length == 0) return default;
        var median = Median(d);
        return (d.Length, median, Median(d.Select(x => Math.Abs(x-median)).Order().ToArray()), d[^1]-d[0]);
    }
}
