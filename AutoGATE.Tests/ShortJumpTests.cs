using System.Numerics;
using AutoGATE;

static class ShortJumpTests
{
    public static void Run(Action<bool,string> check)
    {
        var samples = new List<CalibrationSample>();
        ShortJump Fit() => ShortJump.Fit(samples,Pace.Normal,3,0)!.Value;
        var initial = Fit();
        check(initial.Count == 0 && initial.Bias == 0,"冷启动");
        var s = new CalibrationSample { Distance=2.7f };
        check(initial.Learn(s,-.24f,0,0,-.06f,.07),"有效落点");
        samples.Add(s);
        check(Math.Abs(Fit().Bias+.06f)<.001,"去掉起跳帧自身预测误差");
        var repeat = new CalibrationSample { Distance=2.75f };
        check(Fit().Learn(repeat,-.24f,0,0,-.12f,.07) && Math.Abs(repeat.ShortResidual+.18f)<.001,"反复校准保留已有修正");
        var saved = System.Text.Json.JsonSerializer.Serialize(samples);
        var restored = System.Text.Json.JsonSerializer.Deserialize<List<CalibrationSample>>(saved)!;
        check(ShortJump.Fit(restored,Pace.Normal,3,0)==Fit(),"样本序列化恢复");
        check(ShortJump.Fit(samples,Pace.Jog,3,0)?.Count == 0 &&
              ShortJump.Fit(samples,Pace.Sprint,3,0)?.Count == 0 &&
              ShortJump.Fit(samples,Pace.Normal,3.5f,0)?.Count == 0 &&
              ShortJump.Fit(samples,Pace.Normal,3,.5f)?.Count == 0,"移速距离高差隔离");
        check(!initial.Learn(new(){Distance=2},.8f,0,0,0,.07) &&
              !initial.Learn(new(){Distance=2},0,.3f,0,0,.07) &&
              !initial.Learn(new(){Distance=2},0,0,.3f,0,.07) &&
              !initial.Learn(new(){Distance=2},0,0,0,0,.22),"异常不学习");
        samples.Clear();
        check(Fit() == initial,"撤销");
        for(int i=0;i<20;i++) samples.Add(new(){ShortKey=initial.Key,ShortResidual=.6f});
        check(Fit().Count==10 && Fit().Bias==.24f,"限幅与滑动窗口");
        float Trigger(ShortJump model)
        {
            for(int i=35;i<=80;i++)
            {
                float run=i/1000f;
                var d=model.Decide(run,3,.709f,6,.011f,MathF.Sqrt(run/15)+.005f,1);
                if(d.Step==TrialStep.Jump) return run;
            }
            throw new InvalidOperationException("未触发");
        }
        check(Trigger(Fit()) < Trigger(initial) && Trigger(initial)<Trigger(initial with {Bias=-.24f}),"偏远提早，偏近推迟");
        StabilityTests.Run(check);
        ForecastTests.Run(check);
        check(ShortJump.Fit(samples,Pace.Normal,7,0)==null && ShortJump.Fit(samples,Pace.Sprint,5.1f,0)==null &&
              ShortJump.Fit(samples,Pace.Normal,4.8f,1.5f)==null,"长跳及需要满速的目标保留原算法");
        samples.Clear();
        // Relative elapsed milliseconds and forward millimetres only.
        // Samples after the old command show the former wind-up, not new landing outcomes.
        void Replay(float distance, int oldMs, (double Ms,int Mm)[] frames)
        {
            var fit = ShortJump.Fit(samples,Pace.Normal,distance,0);
            var plan = new TakeoffPlan(Vector3.Zero,Vector3.UnitX*distance,Pace.Normal,1,fit);
            var motion = new MotionHistory();
            foreach(var (ms,mm) in frames)
            {
                var pos=Vector3.UnitX*(mm*.001f);
                if(!motion.Add(new(ms/1000,pos,0,0),Pace.Normal) || motion.Latest.Dt<.003) continue;
                var d=plan.Evaluate(pos,motion.ApproachVelocity(),motion.Latest.Accel,motion.Latest.Dt,ms/1000);
                if(d.Step==TrialStep.Wait) continue;
                Console.WriteLine($"Replay {distance} m old={oldMs} new={ms} {d.Step}");
                check(d.Step==TrialStep.Jump && (distance>5 ? Math.Abs(ms-oldMs)<1 : ms>=55 && ms<=82),"实测回放起跳时机");
                return;
            }
            check(false,"回放未触发");
        }
        Replay(7.000f,489,[(365.69,1568),(376.63,1630),(387.43,1696),(398.32,1761),(409.55,1826),(422.11,1894),(434.04,1969),(444.77,2041),(456.19,2105),(466.83,2174),(477.76,2237),(489.04,2303),(501.08,2371),(512.79,2443),(523.27,2513)]);
        Replay(7.000f,497,[(377.85,1637),(388.52,1701),(399.43,1765),(410.38,1831),(421.01,1897),(432.14,1959),(443.73,2027),(455.17,2096),(465.61,2165),(476.48,2228),(486.97,2293),(497.04,2356),(508.54,2417),(519.66,2485),(530.90,2552)]);
        Replay(6.999f,491,[(371.94,1598),(383.32,1664),(394.19,1731),(405.62,1797),(417.66,1865),(430.40,1937),(442.83,2014),(455.15,2088),(467.61,2162),(479.54,2237),(491.05,2308),(505.78,2379),(520.05,2467),(532.50,2552)]);
        Replay(2.918f,46,[(-0.16,0),(11.84,0),(23.15,4),(34.84,12),(46.01,24),(58.06,40),(69.58,60),(80.41,85)]);
        Replay(3.031f,44,[(-0.47,0),(11.01,0),(22.03,4),(33.62,12),(43.97,23),(55.73,38),(66.46,57),(77.17,79)]);
        Replay(3.030f,72,[(-0.03,0),(12.94,0),(24.76,5),(36.21,13),(47.91,25),(59.97,42),(72.00,64),(85.13,90),(98.19,123),(110.36,161)]);
        Replay(3.031f,73,[(0.44,0),(11.43,0),(21.88,4),(31.70,11),(41.69,19),(51.98,32),(62.51,47),(73.02,67),(84.16,90),(94.73,118),(105.20,147)]);
        Replay(3.031f,56,[(0.33,0),(11.86,0),(23.12,4),(34.06,12),(45.19,22),(56.04,38),(67.97,57),(78.87,80),(90.29,106)]);
        Replay(3.030f,52,[(-0.33,0),(10.37,0),(21.08,4),(30.74,9),(41.42,19),(51.96,32),(63.08,49),(73.77,70),(84.04,94),(93.55,120)]);
    }
}
