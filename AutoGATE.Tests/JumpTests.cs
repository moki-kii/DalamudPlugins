using System.Numerics;
using AutoGATE;

static class JumpTests
{
    public static void Run(Action<bool,string> check)
    {
        static Flight Simulate(int fps, float height, float speed, int flags = 1, int level = 0)
        {
            var r = new JumpRecorder();
            List<Flight> measured = [];
            for (int i = -fps; i < fps * 2; i++)
            {
                double t = i / (double)fps;
                float x = (float)t * speed;
                float y = t <= 0 ? 0 : t >= 1 ? height : (float)(6*t*(1-t) + height*t);
                var f = r.Step(new JumpFrame(100+t, new Vector3(x*.6f, y, x*.8f),
                    i > 0 && i <= fps + 2 ? flags : 0, .2f), i < fps/2 ? level : 10);
                if (f is {} jump) measured.Add(jump);
            }
            return measured.Single();
        }
        foreach (var fps in new[] { 30, 60, 90, 144, 240 })
        {
            var flight = Simulate(fps, 0, 6);
            check(Math.Abs(flight.Distance-6)<.001, $"落地后继续跑不计入 {fps}");
            check(Math.Abs(flight.Approach-6)<.001, $"助跑速度 {fps}");
            check(Math.Abs(flight.Fps-fps)<.01 && Math.Abs(flight.Seconds-1)<.001, $"时间与帧率 {fps}");
            check(flight.Quality == "有效" && flight.Level == 0, "采集时档位固定");
        }
        check(Simulate(60, 0, 0).Distance == 0, "原地跳");
        check(Simulate(60, .5f, 4, 2).Height == .5f, "上台阶");
        check(Simulate(60, -1f, 4, 0).Height == -1f, "无状态位的下台阶跳跃");
        check(Simulate(60, -3, 4).Quality == "大落差", "掉落隔离");
        check(Simulate(60, 0, 3, 1, 5).Level == 5, "编号档位");
        var recorder = new JumpRecorder();
        for (int i = 0; i < 200; i++)
        {
            var f = recorder.Step(new JumpFrame(i/60d,new Vector3(0,Math.Min(0,1-i/60f),0),0,0),0);
            if (f != null) throw new Exception("单纯走下平台不应记跳");
        }
        check(!recorder.InAir, "走下平台");
        recorder.Reset();
        recorder.Step(new(0, Vector3.Zero, 0,0),0);
        recorder.Step(new(.02,new(0,.15f,0),1,0),0);
        check(recorder.InAir, "开始腾空");
        recorder.Step(new(.04,new(100,2,20),1,0),0);
        check(!recorder.InAir && recorder.Rejection != null,"传送不生成跳跃");
        recorder.Step(new(.05, Vector3.Zero, 0,0),0);
        recorder.Step(new(.08,new(0,.15f,0),1,0),0);
        recorder.Reset();
        check(!recorder.InAir,"读图重置");
        var stats = Calibration.Summary(new float[]{4,4.05f,4.1f,8,3.95f}.Select(x => new CalibrationSample{Distance=x}));
        check(stats.Count == 5 && stats.Median == 4.05f && Math.Abs(stats.Mad-.05f)<.001, "异常样本与中位偏差");
        check(Calibration.Group(new(){Height=.03f,Speed=6,Distance=4.2f,Seconds=.7,Movement="普通"}) == "普通全速 平地","平地容差");
        check(Calibration.Group(new(){Speed=0,Distance=2}) != Calibration.Group(new(){Speed=0,Distance=0}),"原地与静起前跳分组");
        check(Calibration.Group(new(){Height=.5f,Level=6}) != Calibration.Group(new(){Height=-.5f,Level=6}),"按高度分组");
        check(Calibration.Group(new(){Level=6}) != Calibration.Group(new(){Level=7}),"档位隔离");
    }
}
