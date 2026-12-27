using AutoGATE;

static class ForecastTests
{
    public static void Run(Action<bool,string> check)
    {
        var history=new List<CalibrationSample>();
        double previous=0, current=0;
        int n=0;
        // Sequential replay at recorded command frames. No future samples used for fitting.
        void Replay(Pace pace,float d,float run,float ms,float dt,float lag,float accel,float air,float actual,float old)
        {
            var model=ShortJump.Fit(history,pace,d,0)!.Value;
            var result=model.Decide(run,d,.709f,pace.Top(),dt,ms/1000,1);
            check(result.Step!=TrialStep.Cancel && float.IsFinite(result.PredictedError),"短跳指令帧预测");
            previous+=Math.Abs(old-actual);
            current+=Math.Abs(result.PredictedError-actual);
            n++;
            var s=new CalibrationSample{Distance=air*.709f,Seconds=.709};
            if(model.Learn(s,actual,0,0,result.ReferenceError,lag/1000))
            {
                model.Observe(s,run,actual,lag/1000,dt,pace.Top(),ms>=50?accel:0);
                history.Add(s);
            }
        }
        Replay(Pace.Normal,3.031f,0.0706f,80f,0.0107f,75.5f,30.57f,4.140f,0.175f,0.133f);
        Replay(Pace.Normal,3.029f,0.055f,65.7f,0.0101f,75.8f,32.12f,3.928f,-0.021f,-0.081f);
        Replay(Pace.Normal,3.029f,0.0653f,71.4f,0.0103f,73.4f,30.51f,4.031f,0.105f,0.069f);
        Replay(Pace.Normal,3.03f,0.0645f,71.5f,0.0105f,75.4f,29.81f,4.086f,0.119f,0.068f);
        Replay(Pace.Normal,3.029f,0.059f,68.7f,0.0111f,75f,30.37f,3.983f,0.045f,0.007f);
        Replay(Pace.Sprint,3.029f,0.0662f,72.5f,0.0109f,71.6f,29.43f,4.004f,0.077f,0.054f);
        Replay(Pace.Sprint,3.03f,0.0665f,71.5f,0.0099f,72f,30.67f,4.014f,0.084f,0.06f);
        Replay(Pace.Sprint,3.03f,0.0649f,71.8f,0.0108f,75.6f,29.87f,4.109f,0.146f,0.052f);
        Replay(Pace.Sprint,3.03f,0.0526f,64.2f,0.0101f,75.5f,30.79f,3.889f,-0.034f,-0.096f);
        Replay(Pace.Jog,2f,0.0087f,30.3f,0.0105f,73.8f,28.04f,2.834f,0.131f,0.042f);
        Replay(Pace.Jog,2f,0.0091f,29.3f,0.0092f,69.2f,33.19f,2.650f,-0.007f,0.077f);
        Replay(Pace.Jog,2f,0.0096f,30.9f,0.0102f,75.9f,29.96f,2.897f,0.187f,0.078f);
        Replay(Pace.Jog,2f,0.0109f,32.4f,0.0102f,76.9f,31.97f,2.691f,0.041f,0.14f);
        Replay(Pace.Jog,2f,0.0108f,32.2f,0.0104f,70.3f,34.23f,2.770f,0.107f,0.119f);
        Replay(Pace.Jog,2f,0.0042f,23f,0.011f,67.8f,34.52f,2.384f,-0.196f,-0.125f);
        Replay(Pace.Jog,1.999f,0.0044f,22.9f,0.0107f,75.2f,38.50f,2.604f,-0.035f,-0.127f);
        Replay(Pace.Normal,2f,0.0116f,33.7f,0.011f,70.8f,30.94f,2.771f,0.103f,0.133f);
        Replay(Pace.Normal,2f,0.0105f,32.7f,0.011f,76.9f,29.54f,2.946f,0.224f,0.091f);
        Replay(Pace.Normal,2f,0.0036f,22.9f,0.012f,76.9f,24.88f,2.646f,-0.029f,-0.142f);
        Replay(Pace.Normal,2.001f,0.004f,23.3f,0.0117f,67.9f,29.27f,2.403f,-0.189f,-0.099f);
        Replay(Pace.Normal,4.009f,0.1694f,112.2f,0.0117f,74.7f,30.80f,5.249f,0.168f,0.054f);
        Replay(Pace.Sprint,4.01f,0.1651f,110.9f,0.011f,67.2f,30.25f,5.000f,-0.044f,0.021f);
        Replay(Pace.Sprint,4.01f,0.1631f,111.1f,0.0121f,68f,29.64f,5.018f,0.015f,-0.012f);
        Replay(Pace.Sprint,4.01f,0.1829f,116.9f,0.0121f,72.5f,29.71f,5.329f,0.253f,0.144f);
        Replay(Pace.Sprint,4.01f,0.1647f,110.3f,0.0114f,75.4f,31.14f,5.191f,0.118f,0.022f);
        Replay(Pace.Sprint,4.011f,0.1732f,112.9f,0.0109f,74.1f,30.66f,5.172f,0.077f,0.104f);
        Replay(Pace.Sprint,4.01f,0.1639f,111.4f,0.0128f,75f,29.22f,5.209f,0.148f,0.035f);
        Replay(Pace.Sprint,4.01f,0.1717f,113.1f,0.0123f,75.4f,30.13f,5.273f,0.201f,0.106f);
        Replay(Pace.Jog,4.01f,0.1497f,106.6f,0.0129f,67.4f,30.57f,4.775f,-0.199f,-0.098f);
        Replay(Pace.Jog,4.01f,0.1856f,119.6f,0.0143f,69.2f,29.62f,5.231f,0.209f,0.155f);
        Replay(Pace.Jog,4.01f,0.1778f,116.2f,0.0135f,75.9f,29.63f,5.389f,0.278f,0.106f);
        Replay(Pace.Jog,4.009f,0.1518f,107.3f,0.0132f,79.6f,30.69f,4.838f,-0.172f,-0.067f);
        Replay(Pace.Jog,4.009f,0.1453f,104.8f,0.0127f,68.5f,30.32f,4.779f,-0.219f,-0.139f);
        Replay(Pace.Jog,4.01f,0.1591f,108.6f,0.0115f,71.2f,30.79f,5.044f,0.027f,-0.042f);
        Console.WriteLine($"Fixed-frame replay {n}: old={previous/n:F4} new={current/n:F4}");
        check(history.Count==n,"短跳学习回放");
        check(current<previous,"历史样本上固定指令帧的平均预测误差改善");
    }
}
