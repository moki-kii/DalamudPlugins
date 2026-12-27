using AutoGATE;
using System.Numerics;

static class StabilityTests
{
    public static void Run(Action<bool,string> check)
    {
        var x = Vector3.UnitX;
        check(Ballistics.SuspectImpact(0,.554f,0) && Ballistics.SuspectImpact(.14f,0,.203f) &&
            !Ballistics.SuspectImpact(.01f,.02f,.01f),"过滤两次实测撞障碍记录");
        var buckets = new List<CalibrationSample>();
        for(int i=0;i<5;i++)
        {
            buckets.Add(new(){ShortKey="Jog/6/0",Fps=100,ShortResidual=.10f,ShortLag=.075f,ShortEffectiveLag=.07f});
            buckets.Add(new(){ShortKey="Jog/6/0",Fps=60,ShortResidual=-.10f,ShortLag=.067f,ShortEffectiveLag=.062f});
        }
        var fast=ShortJump.Fit(buckets,Pace.Jog,3,0,.010f)!.Value;
        var slow=ShortJump.Fit(buckets,Pace.Jog,3,0,.0167f)!.Value;
        check(fast.Count==5 && slow.Count==5 && fast.Lag>slow.Lag && fast.Bias>0 && slow.Bias<0,"帧率分组隔离");
        check(ShortJump.Fit(buckets,Pace.Jog,3,0,.025f)?.Count==10,"没有同帧率数据时回退");
        var jog=ShortJump.Fit([],Pace.Jog,3,0)!.Value;
        check(jog.Decide(.0489f,3,.709f,7.2f,.0096f,.0618f,1).Reason=="短跳等待下一帧","慢跑3米防提前");
        check(jog.Decide(.067f,3,.709f,7.2f,.0096f,.0714f,1).Step==TrialStep.Jump,"慢跑等待后起跳");
        check(jog.Decide(.0489f,3,.709f,7.2f,.0096f,.0618f,2).Reason!="短跳等待下一帧","手调提前帧优先");
        TakeoffPlan Jog() => new(Vector3.Zero,7*x,Pace.Jog,1);
        foreach(var speed in new[]{8.169f,8.592f})
        {
            var plan = Jog();
            check(plan.Evaluate(.8f*x,speed*x,76,.01f,.25).Step==TrialStep.Wait,"孤立尖峰等待");
            check(plan.Evaluate(.87f*x,7.2f*x,0,.01f,.26).Step==TrialStep.Wait,"尖峰恢复");
            check(plan.Evaluate(1.41f*x,7.2f*x,0,.01f,.33).Step==TrialStep.Jump,"恢复后起跳");
            plan=Jog();
            plan.Evaluate(.8f*x,speed*x,76,.01f,.25);
            check(plan.Evaluate(.88f*x,speed*x,76,.01f,.26).Step==TrialStep.Cancel,"持续异常取消");
        }
        check(Jog().Evaluate(x,10*x,0,.01f,.3).Step==TrialStep.Cancel,"极端速度不等待");
        check(Jog().Evaluate(7*x,8.2f*x,0,.01f,.3).Step==TrialStep.Cancel,"越界不等待");
        var motion = new MotionHistory();
        float v=0,run=0;
        motion.Add(new(0,Vector3.Zero,0,0),Pace.Normal);
        for (int i=1;i<=8;i++)
        {
            v+=.3f;
            run+=v*.01f;
            motion.Add(new(i*.01,run*x,0,0),Pace.Normal);
        }
        check(Math.Abs(motion.RunAcceleration(0,run)-30)<.01,"离散加速度");
        var rows=new List<CalibrationSample>();
        ShortJump Model(Pace pace) => ShortJump.Fit(rows,pace,3,0)!.Value;
        var before=Model(Pace.Jog);
        for(int i=0;i<6;i++)
        {
            var row=new CalibrationSample{Distance=2.85f,Seconds=.71,ShortKey=before.Key};
            before.Observe(row,.06f,.26f,.076,.011f,7.2f,30.6f);
            rows.Add(row);
        }
        var after=Model(Pace.Jog);
        check(after.Lag>.075 && after.EffectiveLag>.068 && after.Accel>30.5,"分档延迟和加速度");
        check(Model(Pace.Normal).Lag==before.Lag && Model(Pace.Sprint).Accel==30,"移速独立");
        check(after.Margin(.01f)>=.26f && after.Margin(.03f)>after.Margin(.01f),"误差范围随采样变化");
        var low=after.Decide(.06f,3,.709f,7.2f,.01f,.07f,1);
        check(low.NextError>low.PredictedError && low.PredictedError>before.Decide(.06f,3,.709f,7.2f,.01f,.07f,1).PredictedError,"延迟反馈影响决策");
        // Logged trigger frames, relative horizontal distances only.
        void Long(Pace pace,float distance,float at,float speed,float accel,float dt,double time,float error)
        {
            var p=new TakeoffPlan(Vector3.Zero,distance*x,pace,1,ShortJump.Fit(rows,pace,distance,0));
            var d=p.Evaluate(at*x,speed*x,accel,dt,time);
            check(p.Short==null && d.Step==TrialStep.Jump && Math.Abs(d.PredictedError-error)<.0025f,"长跳指令帧与原误差一致");
        }
        Long(Pace.Sprint,7f,0.9424f,7.817f,33.48f,0.0094f,0.255,-0.008f);
        Long(Pace.Jog,6.999f,1.3885f,7.2f,92.21f,0.01f,0.318,-0.024f);
        Long(Pace.Jog,7f,1.4176f,7.2f,66.01f,0.0092f,0.321,-0.001f);
        Long(Pace.Jog,6.134f,0.5599f,5.86f,119.24f,0.0102f,0.198,-0.030f);
        Long(Pace.Jog,5.571f,0.329f,4.582f,74.25f,0.0095f,0.153,0.188f);
        Long(Pace.Jog,7f,1.394f,7.2f,-40.80f,0.0102f,0.319,-0.016f);
        Long(Pace.Jog,7f,1.4225f,7.2f,57.30f,0.0131f,0.324,0.031f);
        Long(Pace.Jog,7f,1.382f,7.2f,-35.80f,0.0138f,0.319,-0.003f);
        Long(Pace.Jog,6.913f,1.3092f,7.2f,-4.45f,0.0133f,0.309,0.006f);
        Long(Pace.Jog,7.001f,1.3879f,7.2f,-13.29f,0.0117f,0.319,-0.012f);
    }
}
