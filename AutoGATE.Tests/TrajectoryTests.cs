using System.Numerics;
using AutoGATE;

static class TrajectoryTests
{
    public static void Run(Action<bool,string> check)
    {
        var origin = new Vector3(1,2,3);
        ShortJumpTests.Run(check);
        var point = origin + Vector3.UnitZ*4;
        check(PointPicker.SameFloor(point,point),"垂直复测不依赖法线");
        check(!PointPicker.SameFloor(point,point-Vector3.UnitY*.15f),"侧壁下方不是同一表面");
        var lower = point-19*Vector3.UnitY;
        check(PointPicker.Reason(true,true,false,"hit",origin,lower,true)=="" && Ballistics.Validate(origin,lower)!="","低层可标记但禁止直接试跳");
        check(PointPicker.Score(origin,point,14)<PointPicker.Score(origin,lower,0),"优先鼠标附近可试跳的平台");
        check(PointPicker.Score(origin,point,19)==float.MaxValue,"不吸附偏远像素");
        check(!PointPicker.InMarkerRange(origin,point+159*Vector3.UnitX),"排除穿透背景");
        check(!PointPicker.InMarkerRange(origin,point+float.NaN*Vector3.UnitX),"排除无效坐标");
        check(PointPicker.Reason(true,true,true,"hit",origin,point,true)!="","标记不绕过界面捕获");
        check(PointPicker.Reason(true,true,false,"miss",origin,point,true)!="","未命中不可标记");
        var buttons = new PickButtons();
        check(!buttons.Step(true,true,false).Left, "进入选点时忽略按住");
        buttons.Step(true,false,false);
        check(buttons.Step(true,true,false).Left, "地面按下");
        check(!buttons.Step(true,true,false).Left, "按住不重复");
        buttons.Step(true,false,false);
        check(!buttons.Step(false,true,false).Left && !buttons.Step(true,true,false).Left, "失焦恢复不提交");
        buttons.Step(true,false,false);
        check(buttons.Step(true,true,true) == (false,true), "同时按下优先取消");
        check(PointPicker.Inside(new(-100,100),new(-500,50),new(500,500)), "副屏负坐标");
        check(!PointPicker.Inside(new(10,100),new(30,50),new(500,500)), "视口外");
        check(PointPicker.Reason(true,true,false,"hit",origin,point) == "", "正常地面");
        check(PointPicker.Reason(true,true,true,"hit",origin,point).Contains("捕获"), "捕获时不提交");
        check(PointPicker.Reason(true,true,false,"miss",origin,point).Contains("未命中"), "未命中");
        check(PointPicker.Reason(true,true,false,"hit",origin,origin).Contains("距离"), "目标太近");
        check(PointPicker.Reason(true,true,false,"hit",origin,point+Vector3.UnitY*3).Contains("高度"), "过高");
        check(PointPicker.Reason(false,true,false,"hit",origin,point).Contains("等待"), "切图");
        foreach (var mode in new[] { Pace.Normal, Pace.Jog, Pace.Sprint })
        {
            check(Ballistics.Infer(mode.Top()) == mode, "满速识别");
            foreach (float dy in new[] {-1.5f,0,1,1.5f,1.75f})
            {
                var arc = new Arc(origin, Vector3.UnitX*mode.Top(), Ballistics.Duration(dy));
                check(Math.Abs(arc.End.Y - origin.Y - dy) < .001, "预测终点高度");
                check(arc.Duration >= Ballistics.ApexTime, "取下降段");
            }
        }
        check(Ballistics.Infer(5.3) == Pace.Unknown, "短助跑不能假冒普通满速");
        check(Calibration.Group(new(){Movement="慢跑",Distance=2,Seconds=.7}).StartsWith("慢跑短跳"), "慢跑短助跑");
        check(Calibration.Group(new(){Movement="疾跑",Distance=2,Seconds=.7}).StartsWith("疾跑短跳"), "疾跑短助跑");
        check(Calibration.Group(new(){Distance=5.04f,Seconds=.7}).Contains("慢跑?"),"历史样本保留推测标记");
        check(Ballistics.Validate(origin,origin) != "", "重叠目标");
        check(Ballistics.Validate(origin,origin+new Vector3(7,2,0)) != "", "目标过高");
        check(Ballistics.Validate(origin,new Vector3(float.NaN,1,2)) != "", "坐标非法");
        check(float.IsNaN(Ballistics.Duration(2)), "超出跳高");
        check(Math.Abs(Ballistics.Rise(Ballistics.ApexTime)-1.803f)<.001, "模型顶点");

        var history = new MotionHistory();
        for (int i=0;i<100;i++)
            history.Add(new JumpFrame(i*.01,new Vector3(i*.06f,0,0),0,0), Pace.Normal);
        check(Math.Abs(history.Latest.Velocity.X-6)<.001,"单帧速度");
        check(Math.Abs(history.Recent(.04f).X-6)<.001,"短窗口速度");
        check(history.Range(.5,.8).Length == 31,"逐帧窗口");
        check(!history.Add(new JumpFrame(2,Vector3.Zero,0,0),Pace.Jog) && !history.Ready, "长间隔隔离");

        check(!TakeoffPlan.ReleaseMovement(false,0,.012),"跳跃标志先于离地，继续助跑");
        check(!TakeoffPlan.ReleaseMovement(true,.013f,.080),"刚离地仍保持方向");
        check(TakeoffPlan.ReleaseMovement(true,.251f,.103),"稳定上升后松开方向");
        check(TakeoffPlan.ReleaseMovement(false,0,.181),"未离地也限时停步");
        var jitter = new MotionHistory();
        for (int i=0;i<=5;i++)
            jitter.Add(new(i*.012,origin+Vector3.UnitX*(i*.072f-(i==4?.012f:0)),0,0),Pace.Normal);
        check(Math.Abs(jitter.ApproachVelocity().X-6)<.01,"满速帧抖动不误判超速");
        check(jitter.ConfirmCruise(Vector3.UnitX,Pace.Normal,out var mean) && Math.Abs(mean-6)<.01,"按多帧位移复核");
        var sustained=new MotionHistory();
        for(int i=0;i<8;i++)sustained.Add(new(i*.01,origin+Vector3.UnitX*i*.081f,0,0),Pace.Normal);
        check(!sustained.ConfirmCruise(Vector3.UnitX,Pace.Normal,out _),"持续超速不可平滑");
        foreach(float spike in new[]{8.048f,8.062f})
        {
            var trial=new TakeoffPlan(origin,origin+Vector3.UnitX*9.97f,Pace.Normal,1);
            check(trial.Evaluate(origin+.6f*Vector3.UnitX,spike*Vector3.UnitX,211,.011f,.22).Step==TrialStep.Wait,"普通速度尖峰复核");
            check(trial.Evaluate(origin+.66f*Vector3.UnitX,6*Vector3.UnitX,0,.011f,.231).Step==TrialStep.Wait,"尖峰恢复继续助跑");
        }
        foreach(float metres in new[]{.5f,11.44f,15f,20f})
        {
            var dest=origin+Vector3.UnitX*metres;
            check(PointPicker.Reason(true,true,false,"hit",origin,dest,true)=="","全地图标记 "+metres);
            check((Ballistics.Validate(origin,dest)=="")== (metres>=1.2f),"标记与试跳分离 "+metres);
        }
        check(!PointPicker.InMarkerRange(origin,origin+Vector3.UnitX*20.01f),"超过标记上限");
        var far=origin+20*Vector3.UnitX;
        foreach(var pace in new[]{Pace.Normal,Pace.Jog,Pace.Sprint})
        {
            float top=pace.Top();
            var launch=Ballistics.Launch(origin,far,top);
            check(Math.Abs(JumpRecorder.Horizontal(launch,far)-top*Ballistics.Duration(0))<.001,"动态助跑 "+pace);
            var command=launch-Vector3.UnitX*top*(TakeoffPlan.Windup+.01f);
            var trial=new TakeoffPlan(origin,far,pace,1);
            check(trial.Evaluate(command,Vector3.UnitX*top,0,.01f,(command.X-origin.X)/top+.2).Step==TrialStep.Jump,"20米助跑不误超时 "+pace);
        }
        check(Ballistics.Launch(origin,far-Vector3.UnitY*8,6).X<Ballistics.Launch(origin,far,6).X,"向下落差减少助跑");
        var p = new TakeoffPlan(origin,origin+Vector3.UnitX*7,Pace.Normal,1);
        foreach (var d in new[]{
            p.Evaluate(origin,Vector3.Zero,0,.02f,.8),
            p.Evaluate(origin+Vector3.UnitZ,Vector3.UnitX,0,.01f,.2),
            p.Evaluate(origin,Vector3.UnitX,0,.2f,.1),
            p.Evaluate(origin+Vector3.UnitY,Vector3.UnitX,0,.01f,.3),
            p.Evaluate(origin+Vector3.UnitX*6,Vector3.UnitX*6,0,.01f,.3)})
            check(d.Step == TrialStep.Cancel,"异常状态取消");

        foreach (int fps in new[] {30,60,90,144})
        foreach (var pace in new[] {Pace.Normal,Pace.Jog,Pace.Sprint})
        foreach (float high in new[] {0,1,-1})
        foreach (float distance in new[] {3f,7f})
        {
            var trial = new TakeoffPlan(origin,origin + new Vector3(distance,high,0),pace,1);
            var dt = 1f/fps;
            float at=0,v=0;
            var sim = new MotionHistory();
            for (int j=-5;j<0;j++) sim.Add(new(j/(double)fps,origin,0,0),pace);
            bool jumped=false;
            for(int i=0;i<fps*3;i++)
            {
                float next = Math.Min(v+18*dt,pace.Top());
                var here = origin+Vector3.UnitX*at;
                sim.Add(new(i/(double)fps,here,0,0),pace);
                var d = trial.Evaluate(here,sim.ApproachVelocity(),sim.Latest.Accel,dt,i*dt);
                at += (next+v)*dt/2;
                v=next;
                if(d.Step==TrialStep.Cancel) break;
                if(d.Step!=TrialStep.Jump) continue;
                var lift = Math.Min(v + 18*TakeoffPlan.Windup,pace.Top());
                var end = at + (v+lift)*.5f*TakeoffPlan.Windup + lift*Ballistics.Duration(high);
                jumped = Math.Abs(end-distance)<.4;
                break;
            }
            check(jumped,$"试跳模拟 {fps}fps {pace} 高差{high} 距离{distance}");
        }
    }
}
