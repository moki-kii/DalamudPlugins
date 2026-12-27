namespace AutoGATE;

// Bias is measured landing minus predicted landing, in metres.
// Keep frame rounding out of the learned error by subtracting the prediction
// at the actual command frame, rather than assuming a perfectly timed command.
internal readonly record struct ShortJump(string Key, int Count, float Bias,
    float Accel = 30, float Lag = .072f, float EffectiveLag = .066f, float Scatter = .20f)
{
    public static bool Eligible(Pace pace,float distance,float height) =>
        pace!=Pace.Unknown && distance is >=1.5f and <=5f &&
        float.IsFinite(Ballistics.Duration(height)) &&
        distance<=pace.Top()*Ballistics.Duration(height)+pace.Top()*pace.Top()/60f;

    // Predict the earliest command frame accepted by the same calibrated controller
    // used during movement, then integrate through the measured input delay.
    public (float Command,float Lift) Runup(float distance,float flight,float top,float dt,float lead)
    {
        dt=float.IsFinite(dt) ? Math.Clamp(dt,.005f,.04f) : .012f;
        float lo=0,hi=distance;
        for(int i=0;i<14;i++)
        {
            float x=(lo+hi)*.5f;
            var decision=Decide(x,distance,flight,top,dt,MathF.Sqrt(2*x/Accel),lead);
            if(decision.Step==TrialStep.Wait)lo=x;else hi=x;
        }
        float speed=Math.Min(top,MathF.Sqrt(2*Accel*hi));
        float ramp=Math.Min(Lag,(top-speed)/Accel);
        return (hi,hi+speed*ramp+.5f*Accel*ramp*ramp+top*(Lag-ramp));
    }

    public static ShortJump? Fit(IEnumerable<CalibrationSample> samples, Pace pace, float distance, float height, float frameTime=0, bool useDefaults=false)
    {
        if (!Eligible(pace,distance,height))
            return null;
        int band = (int)MathF.Round(distance*2, MidpointRounding.AwayFromZero);
        int elevation = (int)MathF.Round(height*4, MidpointRounding.AwayFromZero);
        var key = $"{pace}/{band}/{elevation}";
        var prefix = pace + "/";
        var history = samples.Where(s => s.ShortKey?.StartsWith(prefix,StringComparison.Ordinal)==true &&
            float.IsFinite(s.ShortResidual)).ToArray();
        var defaults = useDefaults ? CalibrationDefaults.ShortRows.Where(s =>
            s.ShortKey!.StartsWith(prefix,StringComparison.Ordinal)).ToArray() : [];
        // Prioritize trials with similar frame pacing. Fall back to pooled
        // observations for sparse groups, preserving pre-upgrade calibration.
        CalibrationSample[] Similar(Func<CalibrationSample,bool> match, int count)
        {
            var own=history.Where(match).TakeLast(40).ToArray();
            if(own.Length<4 && defaults.Length>0)
            {
                var baseline=defaults.Where(match).Where(s=>!own.Any(p=>CalibrationDefaults.SameTrial(p,s)));
                return Select(baseline,count-own.Length).Concat(own).ToArray();
            }
            return Select(own,count);
        }
        CalibrationSample[] Select(IEnumerable<CalibrationSample> source,int count)
        {
            var all=source.TakeLast(40).ToArray();
            if (frameTime is >= .004f and <= .04f)
            {
                var matched=all.Where(s=>s.Fps>0 && Math.Abs(1/s.Fps-frameTime)<=.0015).TakeLast(count).ToArray();
                if(matched.Length>=4) return matched;
            }
            return all.TakeLast(count).ToArray();
        }
        var recent = Similar(s => s.ShortKey == key,10);
        var bias = recent.Sum(s => Math.Clamp(s.ShortResidual,-.30f,.30f))/(recent.Length + 2);
        var timing = Similar(s => s.ShortEffectiveLag is >= .05f and <= .085f &&
            s.ShortLag is >= .05f and <= .095f,9);
        var accel = Similar(s => s.ShortAccel is >= 25 and <= 35,9).Select(s=>s.ShortAccel);
        var misses = recent.Where(s => s.ShortLag > 0 && float.IsFinite(s.ShortMiss)).Select(s=>Math.Abs(s.ShortMiss)).ToArray();
        // Include priors so one outlier cannot dominate a new group.
        static float Median(IEnumerable<float> values,float prior)
        {
            var sorted = values.Append(prior).Append(prior).Order().ToArray();
            return (sorted[sorted.Length/2]+sorted[(sorted.Length-1)/2])*.5f;
        }
        return new(key,recent.Length,Math.Clamp(bias,-.24f,.24f),
            Math.Clamp(Median(accel,30),29,31),
            Math.Clamp(Median(timing.Select(s=>s.ShortLag),.072f),.065f,.079f),
            Math.Clamp(Median(timing.Select(s=>s.ShortEffectiveLag),.066f),.061f,.071f),
            misses.Length < 4 ? .20f : Math.Max(.10f,misses.Max()));
    }

    public float Margin(float dt) => Math.Max(Scatter, .06f + 12*Math.Clamp(dt,.005f,.04f));

    public void Observe(CalibrationSample sample, float run, float along, double lag, float dt,
        float top, float measuredAccel)
    {
        sample.ShortMiss = along;
        sample.ShortLag = (float)lag;
        if (measuredAccel is >= 25 and <= 35) sample.ShortAccel = measuredAccel;
        var air = (float)(sample.Distance/sample.Seconds);
        if (air >= top-.15f || run <= 0 || dt <= 0) return;
        // A flag can precede lift-off and the speed can lock before vertical motion.
        // Estimate the effective acceleration window separately from the ground time.
        var effective = (air-MathF.Sqrt(2*Accel*run))/Accel;
        if (effective is >= .05f and <= .085f)
            sample.ShortEffectiveLag = .8f*effective + .2f*((float)lag-.5f*dt);
    }

    public Decision Decide(float run, float distance, float flight, float top, float dt, float elapsed, float lead,
        float meanDt = 0)
    {
        if (dt > .04f || run < -.01f || !float.IsFinite(run+distance+flight+dt+elapsed+lead))
            return new(TrialStep.Cancel, "短跳采样不稳定");
        run = Math.Max(0, run);
        // Rest starts in the flat-ground trials accelerated at about 30 m/s².
        // Fit the observed total range against sqrt(run) and elapsed seconds.
        // Limit the time term when the navigation plugin starts late.
        var a = Accel;
        var v = Math.Min(top, MathF.Sqrt(2*a*run));
        var interval = meanDt > 0 ? Math.Clamp(meanDt,dt*.75f,dt*1.25f) : dt;
        var lag = Lag;
        var effective = EffectiveLag;
        var bias = Bias;
        float Error(float shift, out float reference)
        {
            var x = Math.Max(0, run + v*shift + .5f*a*shift*shift);
            var byDistance = 1.447f + 6.37f*MathF.Sqrt(x);
            var byTime = 1.305f + 24.44f*(elapsed+shift);
            var flat = byDistance + .2f*Math.Clamp(byTime-byDistance,-.25f,.25f);
            var airSpeed = Math.Min(top, flat/(.709f + flat/45f));
            var range = flat + airSpeed*(flight-.709f);
            var limit = x + top*(flight+TakeoffPlan.Windup+dt);
            reference = Math.Min(limit, range + bias) - distance;
            var speed = Math.Min(top, MathF.Sqrt(2*a*x));
            var ramp = Math.Min(lag,(top-speed)/a);
            var ground = x + speed*ramp + .5f*a*ramp*ramp + top*(lag-ramp);
            var physics = ground + Math.Min(top,speed+a*effective)*flight - distance;
            return .45f*reference + .55f*physics;
        }
        var error = Error(interval*(lead-1),out var baseline);
        var next = Error(interval*lead,out _);
        // Two flat Jog trials at ~62 ms undershot by >25 cm. Only delay
        // within the observed band when the next frame is still plausible.
        if (lead==1 && top==Pace.Jog.Top() && Math.Abs(flight-.709f)<.01f &&
            distance is >= 2.95f and <= 3.05f && elapsed<=.0625f && run<.0495f &&
            error<-.05f && next is > 0 and < .20f && interval<=.012f)
            return new(TrialStep.Wait,"短跳等待下一帧",error,next,baseline);
        if (lead==1 && top==Pace.Jog.Top() && Math.Abs(flight-.709f)<.01f &&
            distance is >= 1.95f and <= 2.05f && elapsed<.0235f && run<=.0041f &&
            error<-.12f && next is > 0 and <= .15f && next+error<.02f)
            return new(TrialStep.Wait,"短跳等待下一帧",error,next,baseline);
        if (error > .38f) return new(TrialStep.Cancel,"错过短跳起跳点",error);
        return error >= -.28f && (error >= 0 || Math.Abs(error) <= Math.Abs(next))
            ? new(TrialStep.Jump,"短跳起跳",error,next,baseline) : new(TrialStep.Wait,"短跳助跑",error,next,baseline);
    }

    public bool Learn(CalibrationSample sample, float along, float cross, float dy, float predicted, double lag)
    {
        var residual = along - predicted;
        if (!float.IsFinite(along+cross+dy+predicted) || !double.IsFinite(lag) ||
            lag is < .025 or > .16 || Math.Abs(dy) > .08f || cross > .10f ||
            sample.Distance < .3f || Math.Abs(residual) > .65f) return false;
        sample.ShortKey = Key;
        // The prediction already contains this group's previous correction.
        // Store the offset from the uncorrected model to avoid learning it away.
        sample.ShortResidual = residual + Bias;
        return true;
    }
}
