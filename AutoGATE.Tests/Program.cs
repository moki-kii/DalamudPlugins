using System.Numerics;
using AutoGATE;

int passed = 0;
{
    // 628, 10:37:37 n=8. Horizontal samples from rest, first jump flag,
    // first vertical frame and first landing frame. No map mesh in the trace.
    var rest=new Vector3(-40.516f,83.750f,-55.429f);
    var flag=new Vector3(-40.320f,83.750f,-54.960f);
    var lifted=new Vector3(-40.154f,83.758f,-54.558f);
    var end=new Vector3(-39.199f,85.550f,-52.223f);
    var mark=new Vector3(-38.985f,85.550f,-51.869f);
    float Dist(Vector3 a,Vector3 b)=>JumpRecorder.Horizontal(a,b);
    Check(Math.Abs(Dist(rest,flag)-.508f)<.002f && Math.Abs(Dist(rest,lifted)-.943f)<.002f &&
        Math.Abs(Dist(lifted,end)-2.522f)<.002f && Math.Abs(Dist(end,mark)-.414f)<.002f,"628 #8 实测轨迹");
    Check(!ShortJump.Eligible(Pace.Jog,Dist(rest,mark),mark.Y-rest.Y),"旧版慢跑入口漏掉目标");
    bool Reach(JumpGeometry.Option c)
    {
        var d=Dist(c.Start,c.Goal);
        var dy=c.Goal.Y-c.Start.Y;
        if(ShortJump.Fit([],c.Mode,d,dy,.012f,true) is not {} fit)return false;
        var r=fit.Runup(d,Ballistics.Duration(dy),c.Mode.Top(),.012f,1);
        return r.Command<=Dist(rest,flag) && r.Lift<=Dist(rest,lifted)+.05f;
    }
    var pick=JumpGeometry.Joint(rest,mark,Pace.Jog,true,true,p=>p,c=>Reach(c));
    Console.WriteLine($"628 #8 simulated support pick={pick}");
    Check(pick is {} opt && opt.Start==rest && Dist(opt.Goal,end)<.20f,"628 #8 不换站位");
    var sprint=JumpGeometry.Joint(rest,mark,Pace.Sprint,false,false,p=>p,Reach);
    Check(sprint is {} sp && Dist(sp.Goal,end)<.20f,"628 #8 疾跑实测落区");
    // Replay the final approach frames through the live controller at the
    // recorded frame intervals, rather than just checking an endpoint.
    var target8=sprint!.Value.Goal;
    var fit8=ShortJump.Fit([],Pace.Sprint,Dist(rest,target8),target8.Y-rest.Y,.012f,true);
    var ctrl8=new TakeoffPlan(rest,target8,Pace.Sprint,1,fit8);
    (float ms,float x,float z,float vx,float vz)[] frames8=[
        (-152.10f,-40.458f,-55.290f,1.115f,2.661f),
        (-137.58f,-40.445f,-55.257f,.956f,2.281f),
        (-127.42f,-40.424f,-55.209f,1.990f,4.751f),
        (-117.20f,-40.409f,-55.172f,1.498f,3.576f),
        (-104.04f,-40.392f,-55.133f,1.265f,3.020f),
        (-91.65f,-40.369f,-55.077f,1.897f,4.529f),
        (-79.49f,-40.345f,-55.020f,1.952f,4.660f),
        (-66.85f,-40.320f,-54.960f,1.988f,4.746f),
        (-56.36f,-40.292f,-54.893f,2.662f,6.355f)];
    float prev8=-163.44f,send8=0;
    foreach(var row in frames8)
    {
        var prediction=ctrl8.Evaluate(new(row.x,rest.Y,row.z),new(row.vx,0,row.vz),30,
            (row.ms-prev8)/1000,(row.ms+245.24)/1000,true);
        prev8=row.ms;
        if(prediction.Step==TrialStep.Jump){send8=row.ms;break;}
    }
    Console.WriteLine($"628 #8 sprint landing={target8} sendMs={send8} endDelta={Dist(target8,end):F3}");
    Check(send8 is >=-110 and <=-56,"628 #8 逐帧疾跑起跳窗口");
    var forced=JumpGeometry.Joint(rest,mark,Pace.Jog,true,true,p=>p,c=>c.Mode==Pace.Sprint && c.Offset>.32f && Reach(c));
    Check(forced is {Mode:Pace.Sprint} && forced.Value.Start==rest,"模拟慢跑受阻时原地疾跑近侧");
    foreach(var pos in new[]{new Vector3(-40.437f,83.750f,-55.316f),new Vector3(-40.683f,83.750f,-55.535f)})
    {
        var attempt=JumpGeometry.Joint(pos,mark,Pace.Jog,true,false,p=>p,Reach);
        Console.WriteLine($"628 #8 rejected origin={pos} simulated pick={attempt}");
        Check(attempt!=null,"原两处被拒站位可搜索近侧");
    }
    Check(JumpGeometry.Joint(rest,mark,Pace.Jog,false,true,p=>p,c=>c.Mode==Pace.Sprint)==null,"冷却时排除疾跑");
    var edge=JumpGeometry.Joint(rest,mark,Pace.Jog,true,true,p=>p,c=>c.Offset>1.19f);
    Check(edge!=null && Math.Abs(Dist(edge.Value.Goal,mark)-1.2f)<.001f,"近侧最远1.2米");
    Check(JumpGeometry.Joint(rest,mark,Pace.Jog,true,true,p=>p,c=>c.Offset>1.2f)==null,"不超过1.2米");
    Check(JumpGeometry.Joint(rest,mark,Pace.Jog,true,true,p=>p,c=>c.Start!=rest) is {} alt &&
        Dist(rest,alt.Start)<.2f,"侧移优先");
    foreach(float d in new[]{5.01f,7f,10f,19f})
        Check(JumpGeometry.Joint(rest,rest+Vector3.UnitX*d,Pace.Jog,true,true,p=>throw new Exception(),_=>true)==null,"长跳不进入联合规划");
}
{
    var compactModel=new ShortJump("test",0,0);
    foreach(var movement in new[]{Pace.Normal,Pace.Jog,Pace.Sprint})
    foreach(float height in new[]{0f,1.3f,1.8f})
    foreach(float distance in new[]{1.7f,2.23f,3.23f,4.06f,5f,7f})
    {
        var eligible=ShortJump.Eligible(movement,distance,height);
        Check(eligible==ShortJump.Fit([],movement,distance,height).HasValue && (distance<=5 || !eligible),"短跳边界");
        if(!eligible)continue;
        var flight=Ballistics.Duration(height);
        var r=compactModel.Runup(distance,flight,movement.Top(),.011f,1);
        Check(r.Command>=0 && r.Lift>r.Command && r.Lift<distance,"输入延迟移动");
        Check(compactModel.Decide(r.Command,distance,flight,movement.Top(),.011f,MathF.Sqrt(r.Command/15),1).Step==TrialStep.Jump,"规划帧能发出跳跃");
    }
    var high=Ballistics.Duration(1.8f);
    var exact=compactModel.Runup(3.23f,high,Pace.Sprint.Top(),.011f,1);
    var near=compactModel.Runup(2.91f,high,Pace.Sprint.Top(),.011f,1);
    Console.WriteLine($"628 #46 command={exact.Command:F3}->{near.Command:F3} lift={exact.Lift:F3}->{near.Lift:F3}");
    Check(near.Command<exact.Command && near.Lift<exact.Lift,"628 第46跳短助跑");
    Check((compactModel with{Lag=.079f}).Runup(3.23f,high,Pace.Sprint.Top(),.011f,1).Command<exact.Command,"延迟增大提前发出");
    Check(JumpGeometry.StableLanding(default,default,.26f,p=>p.Length()<.27f),"宽平台");
    Check(!JumpGeometry.StableLanding(default,default,.26f,p=>p.X<.24f),"断边");
    Check(!JumpGeometry.StableLanding(default,default,.26f,p=>Math.Abs(p.Z)<.1f),"窄台");
    Check(!JumpGeometry.StableLanding(Vector3.UnitY,default,.26f,_=>true),"不同层");
    foreach(bool auto in new[]{false,true})
    {
        var steps=JumpGeometry.RetreatDistances(auto,true).ToArray();
        Check(steps.First()==.1f && steps.SequenceEqual(steps.Order()),"最小后退优先");
        Check(JumpGeometry.RetreatDistances(auto,false).First()==(auto?.7f:.45f),"长跳后退不变");
    }
}
Check(CalibrationDefaults.Count==455 && CalibrationDefaults.ShortRows.Count==129,"内置样本数量");
Check(CalibrationDefaults.Groups.Sum(g=>g.Count())==455,"内置统计完整");
foreach(var movement in new[]{Pace.Normal,Pace.Jog,Pace.Sprint})
{
    var personal=new List<CalibrationSample>();
    var seeded=ShortJump.Fit(personal,movement,3,0,.01f,true)!.Value;
    Check(seeded.Count>0 && personal.Count==0,"新用户读取内置样本，不写配置 "+movement);
    Check(seeded==ShortJump.Fit(CalibrationDefaults.ShortRows,movement,3,0,.01f)!.Value,"已有模型与默认值等效 "+movement);
    foreach(var source in CalibrationDefaults.ShortRows.Where(x=>x.ShortKey==seeded.Key))
        personal.Add(source);
    Check(ShortJump.Fit(personal,movement,3,0,.01f,true)!.Value.Count==seeded.Count,"已有个人数据去重 "+movement);
    personal.Clear();
    for(int i=0;i<4;i++)
    {
        personal.Add(new(){ShortKey=seeded.Key,ShortResidual=.18f,ShortAccel=31,ShortEffectiveLag=.07f,ShortLag=.077f,Fps=100});
        var fitted=ShortJump.Fit(personal,movement,3,0,.01f,true)!.Value;
        if(i==0)Check(fitted.Count>1 && fitted.Bias!=seeded.Bias,"个人样本参与混合 "+movement);
        if(i==3)Check(fitted==ShortJump.Fit(personal,movement,3,0,.01f)!.Value && Math.Abs(fitted.Bias-.12f)<.0001f,"个人样本接管 "+movement);
    }
    Check(ShortJump.Fit([],movement,3,0,.01f,true)!.Value==seeded,"新配置独立 "+movement);
}
Check(ShortJump.Fit([],Pace.Normal,7,0,.01f,true)==null,"内置短跳不影响长跳");
var stage=SliceRules.Center;
Check(SliceRules.Safe(stage+new System.Numerics.Vector3(0,0,7),stage+new System.Numerics.Vector3(6,0,9),stage,stage+new System.Numerics.Vector3(10,0,0)),"远离扑击的钱堆");
Check(!SliceRules.Safe(stage+new System.Numerics.Vector3(0,0,7),stage+new System.Numerics.Vector3(6,0,-9),stage,stage+new System.Numerics.Vector3(10,0,0)),"不穿过扑击");
Check(!SliceRules.OnStage(stage+new System.Numerics.Vector3(15,0,0)),"留出舞台边距");
var rescue=Bird.Load();
Check(rescue.Length==2,"两处营救场地");
var pillar=rescue.Single(p=>p.Duty==Bird.Pillar.Marker);
Check(pillar.Steps.Count(s=>s.Action==LeapAction.Jump)==10 && pillar.Steps.Length==32,"巨人柱连续台阶取消三段折返");
Check(Bird.SummitSprint(pillar,pillar.Steps.Length-3) && !Bird.SummitSprint(pillar,11) &&
      !Bird.SummitSprint(rescue.Single(p=>p.Duty==Bird.Mountain.Marker),25),"巨人柱最后一跳单独检查疾跑");
var approach=pillar.Steps[^4].Point;
var landing=pillar.Steps[^3].Point;
var sprintLaunch=Ballistics.Launch(approach,landing,Pace.Sprint.Top());
Check(sprintLaunch.X is >39.7f and <40.1f && Math.Abs(sprintLaunch.Z-57.3f)<.05f &&
      Ballistics.Launch(approach,landing,Pace.Normal.Top()).X<39,"巨人柱顶层普通起跳越界，疾跑起跳有支撑");
var mountain=rescue.Single(p=>p.Duty==4982056);
Check(mountain.Nearest(new(-42.03f,7.34f,-62.96f),0) is 7 or 8,"科瑞尔山手动跨段后重新定位");
Check(mountain.Steps[^3].Action==LeapAction.Jump && mountain.Steps[^3].Point.Y-mountain.Steps[^4].Point.Y<1.6f &&
      mountain.Steps[^2].Action==LeapAction.Walk,"科瑞尔山终点先跳边缘再上坡");
foreach(var path in rescue)
{
    var site=Bird.Site(path.Duty,0);
    Check(site!=null && site==Bird.Site(path.Filter,0) && site==Bird.Site(0,path.Duty==4982056 ? 3:1),"报名点与雏鸟标记");
    Check(path.Zone==144 && path.Speed==6 && path.Steps[^1].Point.Y>path.Steps[0].Point.Y+10,"普通速度营救");
    for(int i=1;i<path.Steps.Length;i++)
        if(path.Steps[i].Action==LeapAction.Jump)
            Check(Ballistics.Validate(path.Steps[i-1].Point,path.Steps[i].Point)=="","营救可起跳 "+i);
}
Check(Bird.Site(123,1)==null && !Bird.Attendant(1010476) && !Bird.Chick(1010451),"不接其他目标");
Check(Schedule.JoinChoice(Gate.Bird,"要救出迷路的陆行鸟雏鸟吗？") && !Schedule.JoinChoice(Gate.Bird,"要放弃营救雏鸟吗？"),"营救问答");
Check(Bird.Threat(new(-6,0,0),new(6,0,0),new(0,0,0),false),"穿过爆炸区域");
Check(Bird.Threat(new(-6,0,0),new(0,1,0),new(0,1,0),true),"落点有炸弹");
Check(!Bird.Threat(new(-6,5,0),new(0,5,0),new(0,0,0),false),"下层炸弹");
Check(Bird.Escape(new(1,0,0),new(5,0,0),[new(0,0,0)]) && !Bird.Escape(new(1,0,0),new(5,0,0),[new(0,0,0),new(6,0,0)]),"多个炸弹避让");
Check(!Bird.Escape(new(1,0,0),new(-5,0,0),[new(0,0,0)]),"不穿过炸弹逃离");
// 0.3.11.0 Bird timing window & forward-biased evasion
var longCastBomb = new BirdHazard(1, Bird.BombBaseId, new(3, 0, 0), 10, 11, true, 1234, 0.5f, 5.0f, Bird.BombRadius, true);
var soonCastBomb = new BirdHazard(2, Bird.BombBaseId, new(3, 0, 0), 10, 11, true, 1234, 4.1f, 5.0f, Bird.BombRadius, true);
var staleBomb = new BirdHazard(3, Bird.BombBaseId, new(3, 0, 0), 1, 11, false, 0, 0, 0, Bird.BombRadius, true);
Check(!Bird.Threat(Vector3.Zero, new(4, 0, 0), longCastBomb, false, 11, 6f), "读条充裕允许通过");
Check(Bird.Threat(Vector3.Zero, new(4, 0, 0), soonCastBomb, false, 11, 6f), "即将爆炸阻断通行");
Check(!Bird.Threat(Vector3.Zero, new(4, 0, 0), staleBomb, false, 11, 6f), "科瑞尔山持续观测超过未知上界");
Check(Bird.WillDetonateSoon(staleBomb with {OnPillar=true},1,11),"巨人柱未知炸弹不套用山地上界");
Check(Bird.WillDetonateSoon(staleBomb with {LastSeen=5.7},1,12),"不能用未来行走时间推断未知炸弹已失效");
Check(Schedule.JoinChoice(Gate.Bird,"要再次进行挑战吗？") &&
      Schedule.JoinChoice(Gate.Bird," 要重新进行挑战吗? ") &&
      !Schedule.JoinChoice(Gate.Air,"要再次进行挑战吗？") &&
      !Schedule.JoinChoice(Gate.Bird,"要再次进行挑战吗？支付费用"),"重试精确匹配");
Check(!Bird.Threat(Vector3.Zero,new(4,0,0),staleBomb with {Active=false},false,11),"隐藏炸弹");
var mid=soonCastBomb with {Position=new(5,1.8f,0),CastElapsed=3.85f};
Check(Bird.Threat(Vector3.Zero,new(10,0,0),mid,true,11),"助跑途中受威胁");
Check(Bird.Threat(Vector3.Zero,new(10,0,0),mid with {Position=new(7.8f,1.8f,0),Radius=.4f},true,11),"跳跃中途受威胁");
Check(!Bird.Threat(Vector3.Zero,new(10,0,0),mid with {Position=new(7.8f,6,0)},true,11),"上层隔离");
Check(!Bird.Threat(Vector3.Zero,new(10,0,0),longCastBomb,true,11),"远期读条可跳");
Check(Bird.Threat(Vector3.Zero,new(10,0,0),mid with {Position=new(10,0,0),CastElapsed=2.9f},true,11),"计算助跑后落地危险");
Check(!Bird.Threat(Vector3.Zero,new(10,0,0),mid with {Position=new(10,0,0),CastElapsed=4.95f},true,11),"到达前已过爆炸窗口");
foreach(float speed in new[]{9.440f,9.437f})
{
    var sprintPlan=new TakeoffPlan(Vector3.Zero,new(9.37f,0,0),Pace.Sprint,1);
    Check(sprintPlan.Evaluate(Vector3.UnitX,new(speed,0,0),238,.0107f,.25).Step==TrialStep.Wait,"疾跑瞬时尖峰");
    Check(sprintPlan.Evaluate(new(1.08f,0,0),new(7.8f,0,0),0,.01f,.26).Step==TrialStep.Wait,"疾跑恢复");
    Check(sprintPlan.Evaluate(new(3.31f,0,0),new(7.8f,0,0),0,.01f,.55).Step==TrialStep.Jump,"疾跑长跳");
}
Check(Ballistics.Validate(Vector3.Zero,new(7,-16,0))=="" && Ballistics.Validate(Vector3.Zero,new(7,-16.1f,0))!="","落差边界");
Check(Ballistics.SupportedDescent(10,9.8f,.35f) && !Ballistics.SupportedDescent(10,9,.35f),"坡面与断崖");
var curvePlan=new TakeoffPlan(Vector3.Zero,new(5.1f,0,0),Pace.Normal,1);
Check(curvePlan.Evaluate(new(1.2f,-.75f,0),new(6,0,0),0,.01f,.3,true,-.9f).Step==TrialStep.Jump,"球面下降后按新高度起跳");
Check(curvePlan.Evaluate(new(1.2f,-.75f,0),new(6,0,0),0,.01f,.3).Step==TrialStep.Cancel,"无支撑不可套用坡面容差");
foreach(var kind in new[]{LeapAction.Pad,LeapAction.Jump,LeapAction.Pickup,LeapAction.Finish})
{
    var pathCheck=new LeapPath(1,1,1,6,false,[new(LeapAction.Walk,default),new(LeapAction.Walk,default),new(kind,default),new(LeapAction.Walk,default)]);
    Check(pathCheck.CanBypass(0,1) && !pathCheck.CanBypass(1,3) && !pathCheck.CanBypass(2,3),"不跳过 "+kind);
}
var sideBomb = new BirdHazard(4, Bird.BombBaseId, new(0, 0, -1.5f), 10, 11, true, 1234, 4.0f, 5.0f, Bird.BombRadius, true);
float forwardScore = Bird.ScoreEscape(Vector3.Zero, new(3.2f, 0, 2.5f), new(8, 0, 0), [sideBomb], 11);
float backwardScore = Bird.ScoreEscape(Vector3.Zero, new(-3.2f, 0, 2.5f), new(8, 0, 0), [sideBomb], 11);
Check(forwardScore > backwardScore && float.IsFinite(forwardScore), "炸弹避让优先前进不倒退");
// 0.3.11.0 Slope takeoff & segment location checks
{
    var slopeRec = new JumpRecorder();
    for (int i = 0; i < 8; i++)
    {
        double t = i * 0.012;
        // Running up a ~18 deg slope at 5 m/s (vy ~ 1.55 m/s) with early Jumping flag while still grounded
        var f = new JumpFrame(t, new Vector3((float)(t * 5), (float)(t * 1.55), 0), i >= 4 ? 1 : 0, 0);
        slopeRec.Step(f, 0, grounded: true);
        Check(!slopeRec.InAir, "斜坡接地助跑不误判腾空 " + i);
    }
    slopeRec.Step(new JumpFrame(0.096, new Vector3(0.48f, 0.149f + 0.11f, 0), 1, 0), 0, grounded: false);
    Check(slopeRec.InAir, "真实离地跃升立即识别腾空");
    Check(!TakeoffPlan.ReleaseMovement(true, true, 0.20f, 0.06), "斜坡未真离地不提前停移动");
    Check(TakeoffPlan.ReleaseMovement(true, false, 0.16f, 0.10), "真离地上升后松开移动");
    Check(TakeoffPlan.ReleaseMovement(false, true, 0f, 0.23), "离地检测超时安全兜底");
    var slopePlan = new TakeoffPlan(Vector3.Zero, new Vector3(6, 1.2f, 0), Pace.Jog, 1);
    var slopeDec = slopePlan.Evaluate(new Vector3(0.8f, 0.32f, 0), new Vector3(4.5f, 0, 0), 15, 0.012f, 0.16);
    Check(slopeDec.Step != TrialStep.Cancel, "斜坡助跑正常爬升不取消");
    var segPath = new LeapPath(899, 710, 1, 6, false, [
        new(LeapAction.Start, new(0, 0, 0)),
        new(LeapAction.Walk, new(8, 0, 0)),
        new(LeapAction.Finish, new(12, 0, 0))
    ]);
    Check(segPath.Locate(new(4, 0, 0.2f), 0, 3f, 0.65f, -1) == 1, "步行线段中点就近接管");
    Check(segPath.Locate(new(7.9f, 0, 0), 1, 5f, 1f, exclude: 1) != 1, "恢复排除当前失败步骤");
}
Check(Schedule.JoinChoice(Gate.Air,"要前往特设区域吗？") && Schedule.JoinChoice(Gate.Leap,"要前往特设区域吗？") &&
      !Schedule.JoinChoice(Gate.Wind,"要前往特设区域吗？"),"国服特设区域");
Check(Schedule.JoinChoice(Gate.Wind,"要登上舞台吗？") && !Schedule.JoinChoice(Gate.Air,"要登上舞台吗？"),"国服舞台");
Check(Schedule.JoinChoice(Gate.Leap,"要前往赛道吗？") && Schedule.JoinChoice(Gate.Leap," 要前往赛道吗 ?") &&
    !Schedule.JoinChoice(Gate.Air,"要前往赛道吗？") && !Schedule.JoinChoice(Gate.Leap,"取消前往赛道吗？"),"跳跳乐实测报名提示");
Check(Ballistics.ValidateTarget(Vector3.Zero,new(2.28f,1.89f,0))=="" &&
      Ballistics.Validate(Vector3.Zero,new(2.28f,1.89f,0))!="" &&
      Ballistics.ValidateTarget(Vector3.Zero,new(2.28f,2.51f,0))!="","可选高台仍须核对真实跳高");
var fresh=staleBomb with {FirstSeen=10,ObservedSpawn=true};
var pillarBomb=fresh with {OnPillar=true};
Check(!Bird.WillDetonateSoon(pillarBomb,1,12) && Bird.WillDetonateSoon(pillarBomb,1,13.5) &&
      Bird.WillDetonateSoon(pillarBomb with {ObservedSpawn=false},.1,10),"巨人柱新生、接近时间边界及未知炸弹");
Check(!Bird.Threat(Vector3.Zero,new(4,0,0),fresh,false,11) &&
      Bird.Threat(Vector3.Zero,new(4,0,0),fresh,false,13.45) &&
      !Bird.Threat(Vector3.Zero,new(4,0,0),fresh,false,14.4) &&
      Bird.Threat(Vector3.Zero,new(4,0,0),fresh with {ObservedSpawn=false},false,11),"无读条只允许可靠新生炸弹早期通行");
Check(Bird.ChainThreat(Vector3.Zero,[new(0,0,6),new(8,0,6)],0,[staleBomb with {FirstSeen=10,Position=new(7,0,6)}],11,6),"连续步行第二段威胁");
{
    var hazard=fresh with {FirstSeen=45.473,LastSeen=46.15,Position=new(-42.06f,9.02f,-57.01f)};
    Vector3 before=new(-42.43f,8.07f,-61.79f),perch=new(-42.48f,9.02f,-58.19f),exit=new(-42,10.15f,-53.51f);
    Check(Bird.Trapped(before,perch,exit,hazard,47.007,1.02),"实测第三跳被困，上一平台等待");
    Check(!Bird.Trapped(before,perch,exit,hazard,50,1.02),"爆炸窗口结束放行");
    Check(!Bird.Trapped(perch,perch,exit,hazard,47.0,1.02),"危险区内不能因预判继续原地等");
    Check(!Bird.Trapped(before,perch,new(-42,10,-50),hazard,47.007,1.02),"前方有安全出口");
    Check(!Bird.Spent(hazard with {LastSeen=49.70}) && Bird.Spent(hazard with {LastSeen=49.81}),"录像爆炸缓冲");
}
{
    Vector3[] chain=[new(0,0,6),new(8,0,6)];
    BirdHazard[] bombs=[pillarBomb with {ObservedSpawn=false,Position=new(7,0,6)}];
    Check(!Bird.ApproachBlocked(Vector3.Zero,chain,0,bombs,11,6),"连续路径远端危险保留安全前段");
    Check(Bird.ApproachBlocked(new(0,0,5),chain,0,bombs,11,6),"接近转弯处提前拦截");
    Check(Bird.ApproachBlocked(new(0,0,6),chain,1,bombs,11,7.8f),"疾跑进入危险段仍拦截");
    Check(!Bird.ApproachBlocked(new(0,0,6),chain,1,[staleBomb],11,6),"已过期山地炸弹不打断连续步行");
    Check(Schedule.ContinuePrompt(8,8,true,Gate.Bird,Gate.Bird,"要再次进行挑战吗？","要再次进行挑战吗？") &&
          !Schedule.ContinuePrompt(8,9,true,Gate.Bird,Gate.Bird,"要再次进行挑战吗？","要再次进行挑战吗？"),"重报弹窗归属");
}
var routes=LeapPath.Load();
var baselineRoutes=LeapPath.Load(false);
{
    var spawn=new Vector3(.269f,28.5f,23.172f);
    var portal=LeapPath.Portal(1098);
    Check(LeapPath.AtEntrance(1098,spawn) && !LeapPath.AtEntrance(1098,spawn-Vector3.UnitY*4) &&
        !LeapPath.AtEntrance(1098,spawn+Vector3.UnitX*13),"出生平台限定高度和宽度");
    for(int n=0;n<5;n++)
    {
        var next=LeapPath.EntryLeg(1098,spawn);
        Check(JumpRecorder.Horizontal(next,portal)<JumpRecorder.Horizontal(spawn,portal) &&
            Vector3.Distance(next,spawn)<=4.001f && LeapPath.AtEntrance(1098,next),"分段接近入口");
        spawn=next;
    }
    Check(JumpRecorder.Horizontal(spawn,portal)<.01f,"入口触发区");
    var path=routes.Single(p=>p.Collect && p.Duty==929);
    var shelf=new Vector3(-11.665f,17.578f,-89.179f);
    int landed=path.LandedJump(shelf);
    Check(landed>0 && path.Steps[landed+1].Action==LeapAction.Jump &&
        path.Steps[landed+1].Point==new Vector3(-3.834f,10.361f,-91.752f),"中途接管不重复起跳");
    Check(path.LandedJump(shelf-Vector3.UnitY*2)<0,"下层不能套用上层站位");
    Check(path.Steps.Any(s=>s.Point==new Vector3(24.831f,15.725f,-40.323f)),"使用实测上坡前站位");
    var shortfall=new Vector3(-28.211f,20.568f,-68.693f);
    Vector3 finishWalk=new(-28.5f,20.553f,-69.9f);
    Check(LeapPath.CanFinishWalking(shortfall,finishWalk,true) &&
        !LeapPath.CanFinishWalking(shortfall,finishWalk,false) &&
        !LeapPath.CanFinishWalking(shortfall-Vector3.UnitY,finishWalk,true),"同层近距离补走");
    foreach(var (stuck,goal) in new (Vector3,Vector3)[]{
        (new(15.295f,17.978f,-68.099f),new(15.547f,17.537f,-69.053f)),
        (new(-25.997f,20.568f,-77.634f),new(-25.2f,20.937f,-77.4f)),
        (new(-3.478f,10.361f,-105.791f),new(-6.6f,10.361f,-108))})
    {
        var memory=new WalkFailures();
        memory.Add(stuck,goal,10);
        Check(memory.Contains(stuck+Vector3.UnitZ*.02f,goal,11) &&
            !memory.Contains(goal,stuck,11) && !memory.Contains(stuck,goal,101),"同方向卡点与过期");
        Check(!memory.Contains(stuck+Vector3.UnitY*2,goal+Vector3.UnitY*2,11),"不同楼层互不干扰");
        Check(WalkFailures.Bends(stuck,goal).Any(p=>!memory.Contains(stuck,p,11) &&
            !memory.Contains(p,goal,11)),"存在不同方向的绕行候选");
        memory.Clear();
        Check(!memory.Contains(stuck,goal,12),"切图清理");
    }
}
foreach(var (raw,updated) in baselineRoutes.Zip(routes))
{
    bool sylph=raw.Zone==1098 && raw.Duty==929 && raw.Filter==0x421C3;
    Check(sylph!=raw.Steps.SequenceEqual(updated.Steps),"只学习妖精领 1-3");
    if(!sylph)continue;
    static bool Preserve(LeapStep s)=>s.Action is LeapAction.Pad or LeapAction.Start or LeapAction.Finish or LeapAction.Pickup;
    Check(raw.Steps.Where(Preserve).SequenceEqual(updated.Steps.Where(Preserve)),"保留装置、全部奖杯及起终点");
    Check(updated.Steps.Any(s=>s.Point==new Vector3(32.364f,44.737f,-113.243f)) &&
        updated.Steps.Any(s=>s.Point==new Vector3(-34.882f,64.44f,-177.45f)),"大落差站位与第二次成功过渡");
    Console.WriteLine($"Sylph 1-3 collect={raw.Collect} {raw.Steps.Length}->{updated.Steps.Length}");
}
{
    // Rounded longitudinal errors only. Exclude wrong-floor and lateral impacts.
    float[] jogging=[.072f,-.018f,-.012f,-.106f,-.063f];
    float[] sprinting=[.028f,.033f,.088f,.033f,-.047f,-.104f,.069f,-.082f,.071f,.093f,-.157f];
    CalibrationSample Row8(float error,Pace mode)=>new(){ShortKey=$"{mode}/5/6",ShortLag=.078f,ShortMiss=error,
        Fps=85,Height=1.5f,Distance=2};
    var own8=jogging.Select(x=>Row8(x,Pace.Jog)).Concat(sprinting.Select(x=>Row8(x,Pace.Sprint))).ToList();
    own8.Add(Row8(-1.89f,Pace.Jog));
    own8.Add(new(){Height=1.5f,Distance=2,Fps=85});
    var jogArea=JumpGeometry.LandingWindow.From(own8,Pace.Jog,1.5f,.011f);
    var fastArea=JumpGeometry.LandingWindow.From(own8,Pace.Sprint,1.5f,.011f);
    Check(jogArea.Count==5 && fastArea.Count==11 && fastArea.Short>fastArea.Long,"分速度筛选有效误差");
    Check(JumpGeometry.LandingWindow.From(own8,Pace.Jog,0,.011f).Count==0,"不同高度不混合");
    Check(JumpGeometry.LandingWindow.From(own8,Pace.Jog,1.5f,.032f).Short>=.35f,"帧率骤降保留余量");
    Check(fastArea.Supported(-Vector3.UnitX,default,p=>p.X>-.23f && p.X<.18f && Math.Abs(p.Z)<.17f),"窄台按纵横误差");
    Check(!fastArea.Supported(-Vector3.UnitX,default,p=>p.X>-.18f),"近沿过窄拒绝");
    var miss=new JumpGeometry.Miss(new(-40.241f,80.85f,-63.221f),new(-41.836f,82.25f,-61.616f));
    Check(miss.Repeats(new(-40.135f,80.85f,-63.361f),new(-41.851f,82.25f,-61.614f)),"两次受阻方向相近");
    Check(!miss.Repeats(new(-40.254f,80.85f,-62.990f),new(-41.926f,82.25f,-61.282f)),"允许后来成功的线路");
    Check(JumpGeometry.CommandSupport(.46f,.94f,3.72f,2.84f,7.8f,.012f)<.56f,"起跳指令后仍向前移动");
    Check(JumpGeometry.CommandSupport(.46f,.56f,3.72f,2.84f,7.8f,.012f)>.85f,"离地不足不能缩减地面");
    int reviewed=0,eligibleCount=0;
    foreach(var path in routes)
    for(int i=1;i<path.Steps.Length;i++)
    {
        if(path.Steps[i].Action!=LeapAction.Jump)continue;
        reviewed++;
        var start=path.Steps[i-1].Point;
        var finish=path.Steps[i].Point;
        var d=JumpRecorder.Horizontal(start,finish);
        var best=JumpGeometry.Joint(start,finish,Pace.Jog,true,false,p=>p,_=>true,true);
        if(d>5 || d<1.58f || Ballistics.Validate(start,finish)!="")
        {Check(best==null,"非短跳不干预");continue;}
        eligibleCount++;
        Check(best is {} b && b.Goal==finish && b.Start==start,"默认保留路线落点");
        var side=JumpGeometry.Joint(start,finish,Pace.Jog,true,false,p=>p,c=>c.Offset>.19f,true);
        Check(side is {} q && JumpRecorder.Horizontal(q.Goal,finish)<.21f,"侧方绕障");
    }
    Console.WriteLine($"Gold Saucer routes={routes.Length} markers={reviewed} joint={eligibleCount}");
}
{
    var full=routes.Single(p=>p.Duty==929 && p.Collect);
    var direct=routes.Single(p=>p.Duty==929 && !p.Collect);
    var original=baselineRoutes.Single(p=>p.Duty==929 && p.Collect);
    var wanted=new[]{6,23,58,86,112,161,173,202,215,239}.Select(i=>original.Steps[i].Point).ToHashSet();
    var run=full.PlanFrom(direct,full.Steps[0].Point,wanted,[]);
    var actual=run.Where(x=>x.Action==LeapAction.Pickup).Select(x=>x.Point).ToHashSet();
    Console.WriteLine($"Sylph observed plan={run.Length} pickups={actual.Count} exit={run[^2].Point}");
    Check(actual.SetEquals(wanted) && run[^1].Action==LeapAction.Finish,"十个已访问奖杯的组合可达终点");
    Vector3 exit=new(-7.423f,69,-205.474f);
    Check(run[^2].Point==exit,"末段从实测落点接终点");
    var blocked=full.PlanFrom(direct,exit,[],[(exit,run[^1].Point)]);
    Check(blocked.Length>1 && blocked[^1].Action==LeapAction.Finish,"末段直走失败保留绕路");
    var remaining=full.PlanFrom(direct,exit,[original.Steps[265].Point],[]);
    Check(remaining.Any(s=>s.Action==LeapAction.Pickup && s.Point==original.Steps[265].Point),"保留另一侧奖杯支线");
}
foreach(var path in routes)
for(int i=1;i<path.Steps.Length;i++)
{
    if(path.Steps[i].Action!=LeapAction.Jump)continue;
    var from=path.Steps[i-1].Point;
    var end=path.Steps[i].Point;
    Check(Ballistics.Validate(from,end)=="" && end.Y-from.Y>=path.MinHeight,"全路线跳跃范围 "+path.Duty+"/"+i);
}
Check(LeapPath.TrophyObject(2009588,0) && LeapPath.TrophyObject(2009589,.05f) &&
      LeapPath.TrophyObject(2009590,.25f) && !LeapPath.TrophyObject(2009590,1) && !LeapPath.TrophyObject(0,0),"奖杯对象与位置双重检查");
foreach(var full in routes.Where(r=>r.Collect))
{
    var directPath=routes.Single(p=>p.Duty==full.Duty && p.Filter==full.Filter && p.Speed==full.Speed && !p.Collect);
    var empty=full.PlanFrom(directPath,full.Steps[0].Point,[],[]);
    Check(empty.Length>0 && empty[^1].Action==LeapAction.Finish && empty.All(s=>s.Action!=LeapAction.Pickup),"无实物不收集 "+full.Duty);
    var picks=full.Steps.Where(s=>s.Action==LeapAction.Pickup).Select(s=>s.Point).ToHashSet();
    var allLive=full.PlanFrom(directPath,full.Steps[0].Point,picks,[]);
    Check(allLive.Length>0 && allLive[^1].Action==LeapAction.Finish &&
        picks.All(p=>allLive.Any(s=>s.Point==p && s.Action==LeapAction.Pickup)),"实物路线连通 "+full.Duty);
    if(full.Duty!=705 || full.Speed!=7.2f)continue;
    Vector3[] observed=[new Vector3(32.223f,126.515f,67.677f),new Vector3(17.967f,132.777f,87.180f),new Vector3(15.387f,147.263f,121.576f),new Vector3(8.385f,148.192f,119.494f),new Vector3(15.331f,146.471f,132.665f),new Vector3(16.520f,140.544f,164.899f),new Vector3(33.944f,139.491f,174.195f),new Vector3(36.731f,140.000f,179.103f),new Vector3(64.202f,147.060f,207.779f),new Vector3(116.270f,154.100f,189.255f)];
    var real=picks.Where(p=>observed.Any(o=>Vector3.Distance(p,o)<.05f)).ToHashSet();
    var selective=full.PlanFrom(directPath,full.Steps[0].Point,real,[]);
    var actual=selective.Where(x=>x.Action==LeapAction.Pickup).Select(x=>x.Point).ToHashSet();
    Console.WriteLine($"Nym 1-1 {full.Steps.Length} -> {selective.Length+1}, trophies {actual.Count}/{picks.Count}");
    var lastTwo=observed.TakeLast(2).Select(o=>picks.Single(p=>Vector3.Distance(p,o)<.05f)).ToArray();
    var after=full.PlanFrom(directPath,lastTwo[0],[lastTwo[1]],[]);
    Check(after.Length>0 && after.Any(s=>s.Point==lastTwo[1]) &&
          !after.Any(s=>s.Action==LeapAction.Pickup && s.Point!=lastTwo[1]),"已捡到的奖杯消失后继续接回主线");
    var noLoot=full.PlanFrom(directPath,full.Steps[0].Point,[],[]);
    Check(noLoot.SequenceEqual(directPath.Steps.Skip(1)),"无奖杯对象按直达路线运行");
    Check(real.Count==10 && actual.SetEquals(real),"尼姆只去十个实物");
    Check(!selective.Any(x=>Vector3.Distance(x.Point,new(56.7f,142.31f,202.5f))<.2f || Vector3.Distance(x.Point,new(94.5f,153f,207.6f))<.2f),"绕开两个空点支线");
}
var nym=routes.Single(p=>p.Duty==706 && p.Collect && p.Speed==6);
Check(nym.Arrival(new(62.272f,147.021f,206.348f),104,true,false)==Array.FindIndex(nym.Steps,x=>x.Action==LeapAction.Pad)+1,"尼姆提前传送从出口接续");
Check(nym.Arrival(new(13.414f,128.207f,87.508f),18,false,false)>=23,"尼姆手动超前不倒走");
Check(nym.Arrival(new(13.414f,128.207f,87.508f),55,false,true) is >=22 and <=25,"跌落后按低层位置恢复");
Check(nym.Arrival(nym.Steps[18].Point,18,false,false)==-1,"不在当前点误跳进度");
Check(nym.Arrival(nym.Steps[18].Point+Vector3.UnitY*15,18,false,false)==-1,"不匹配上下层");
Check(LeapPath.Passed(Vector3.Zero,new(1,0,0),new(1.4f,0,.1f)),"越过近点不回拉");
Check(!LeapPath.Passed(Vector3.Zero,new(1,0,0),new(1.4f,0,1)),"横向偏离");
Check(LeapPath.LikelyPickup(true,false,true,.4,2),"贴近后持续关闭仅判疑似");
Check(!LeapPath.LikelyPickup(true,false,false,.4,3) && !LeapPath.LikelyPickup(true,false,true,.4,1)
    && !LeapPath.LikelyPickup(false,false,true,.4,3) && !LeapPath.LikelyPickup(true,true,true,.4,3),"远离、闪烁、从未激活和仍激活均不可报拾取");
Check(routes.Select(p=>p.Duty).Distinct().Count()==27,"三张地图全课程覆盖");
foreach(uint duty in new uint[]{706,927,928,929})
foreach(bool collect in new[]{true,false})
{
    var coursePath=routes.Single(p=>p.Duty==duty && p.Collect==collect && p.Speed==6);
    var steps=coursePath.Steps;
    Check(steps.Any(s=>s.Action==LeapAction.Pad),"使用单向装置");
    Check(coursePath.DeepDrop==(duty!=706),"大落差限定妖精领一组");
    for(int i=1;i<steps.Length;i++)
    {
        if(steps[i].Action!=LeapAction.Jump) continue;
        var delta=steps[i].Point-steps[i-1].Point;
        Check(delta.Y>=coursePath.MinHeight && delta.Y<=1.79f &&
            Ballistics.Flat(delta).Length() is >=1.2f and <=10f,"自动起跳距离与高度 "+duty+"/"+i);
    }
}
var recordedStart=new Vector3(-51.939f,45.310f,-70.560f);
var recordedEnd=new Vector3(-49.863f,47.110f,-70.280f);
Check(Ballistics.Validate(recordedStart,recordedEnd)=="" &&
      Math.Abs(Ballistics.Duration(recordedEnd.Y-recordedStart.Y)-.379f)<.015f,"地图628第40跳高差1.80米");
Check(Ballistics.Validate(recordedStart,recordedEnd+Vector3.UnitY*.004f)!="" &&
      !float.IsFinite(Ballistics.Duration(1.804f)),"不能突破实测抛物线");
var selected628=new Vector3(-49.605f,47.110f,-70.402f);
var origin628=new Vector3(-52.459f,45.310f,-70.341f);
Check(Ballistics.Validate(origin628,selected628)=="" &&
      JumpRecorder.Horizontal(origin628,Ballistics.Launch(origin628,selected628,6)) is >.6f and <.7f,"地图628第23次选点允许计算助跑");
foreach(float slope in new[]{-1.2f,1.2f})
{
    var recorderSlope=new JumpRecorder();
    Flight? observedSlope=null;
    for(int i=0;i<=85;i++)
    {
        float time=i*.01f;
        bool air=i>0 && i<71;
        float height=air ? Ballistics.Rise(time) : i==0 ? 0 : (time-.71f)*slope;
        observedSlope=recorderSlope.Step(new JumpFrame(time,new(time*5,height,0),air ? 1 : 0,0),0,!air);
        if(observedSlope!=null)break;
    }
    Check(observedSlope is {} slopeFlight && Math.Abs(slopeFlight.Seconds-.71)<.012 &&
        Math.Abs(slopeFlight.Height)<.012,"坡面持续移动保留接触点 "+slope);
}
Check(Ballistics.CanPrepare(Vector3.Zero,new(.87f,1.79f,0)) &&
      !Ballistics.CanPrepare(Vector3.Zero,new(.02f,1,0)) && !Ballistics.CanPrepare(Vector3.Zero,new(2,0,0)) &&
      !Ballistics.CanPrepare(Vector3.Zero,new(.8f,2,0)),"地图628近点后退边界");
// Measured points, with local ground line interpolated from the successful downhill approach.
{
    Vector3 origin=new(-52.638f,67.319f,-65.681f),lift=new(-51.827f,66.829f,-65.533f),
        end=new(-48.643f,68.410f,-65.457f),low=new(-51.543f,66.677f,-65.452f);
    Vector3? Ground628(Vector3 p)=>p.X> -51.36f ? null : p with {Y=66.829f-(p.X+51.827f)*.604f};
    bool Walk628(Vector3 a,Vector3 b)=>Math.Abs(b.Y-a.Y)<1.2f;
    bool Clear628(Vector3 a,Vector3 b)=>a.X> -52.4f;
    Check(SlopePlan.Relevant(origin,end,.109f,.109f) && !SlopePlan.Relevant(origin,end,0,0),"平地保留原算法");
    var path=SlopePlan.Find(origin,end,7.2f,false,Ground628,Walk628,Clear628);
    Check(path!=null,"628 第21跳找到可行解");
    Console.WriteLine($"628 run={path!.Value.Run:F3} lift={path.Value.Lift:F3} speed={path.Value.Speed:F3} err={path.Value.Error:F3}");
    Check(Vector3.Distance(path.Value.Lift,lift)<.19f && Math.Abs(path.Value.Speed-6.754f)<.35f,"成功轨迹起跳速度与位置");
    // Synthetic overhang above the observed stall. Do not assume a real mesh from logs.
    bool Overhang(Vector3 a,Vector3 direction,float length)
    {
        Vector3 b=a+direction*length;
        return Math.Min(a.X,b.X)<=-51.87f && Math.Max(a.X,b.X)>=-51.94f && Math.Max(a.Y,b.Y)>70.5f;
    }
    Check(!SlopePlan.ClearSweep(new(-52.901f,68.044f,-65.217f),new(-49.154f,68.410f,-65.496f),
        _=>true,Overhang) && SlopePlan.ClearSweep(lift,end,_=>true,Overhang),"628 坡顶失败轨迹与低位成功轨迹净空区分");
    var measured=new (float X,float Y,float Z,float Vx,float Vz,float Dt)[]{
        (-52.457f,67.211f,-65.647f,2.516f,.483f,.01593f),
        (-52.400f,67.177f,-65.636f,4.238f,.805f,.01335f),
        (-52.348f,67.145f,-65.626f,3.799f,.705f,.01385f),
        (-52.288f,67.108f,-65.615f,4.352f,.788f,.01387f),
        (-52.221f,67.068f,-65.603f,4.886f,.875f,.01353f),
        (-52.151f,67.026f,-65.591f,5.597f,1.002f,.01249f)};
    bool sent628=false;
    foreach(var m in measured)
    {
        var decision=path.Value.Timing(new(m.X,m.Y,m.Z),new(m.Vx,0,m.Vz),7.2f,m.Dt,1,Ground628,out var projected);
        if(decision.Step!=TrialStep.Jump)continue;
        Console.WriteLine($"628 measured sendX={m.X} projected={projected:F3} deviation={Vector3.Distance(projected,lift):F3}");
        sent628=Vector3.Distance(projected,lift)<.16f;
        break;
    }
    Check(sent628,"628 逐帧手动起跳时机");
    var picked=new Vector3(-49.154f,68.410f,-65.496f);
    var corrected=SlopePlan.Find(low,picked,7.2f,true,Ground628,Walk628,Clear628);
    Check(corrected is {} adjusted && adjusted.Start.X<low.X-.25f && adjusted.Start.X> -53 && adjusted.Lift.Y>66.607f,"取消点重新选择局部助跑站位");
    Console.WriteLine($"628 retry start={corrected!.Value.Start:F3} lift={corrected.Value.Lift:F3}");
    Vector3 Rotate(Vector3 p)=>new(-p.Z+20,p.Y-100,p.X+15);
    Vector3? RotatedFloor(Vector3 p)=>Ground628(new(p.Z-15,p.Y+100,20-p.X)) is {} g ? Rotate(g) : null;
    var rotated=SlopePlan.Find(Rotate(low),Rotate(picked),7.2f,true,RotatedFloor,Walk628,(_,_)=>true);
    Check(rotated!=null && Vector3.Distance(Rotate(corrected.Value.Start),rotated.Value.Start)<.02f,"平移旋转后选点一致");
    Check(SlopePlan.Find(low,picked,7.2f,false,Ground628,Walk628,Clear628)==null,"低位无助跑空间");
    Check(SlopePlan.Find(origin,end,7.2f,true,Ground628,Walk628,(_,_)=>false)==null,"头顶全部受阻时不发跳");
    Check(SlopePlan.Find(low,picked,7.2f,true,Ground628,(_,_)=>false,Clear628)==null,"地面不连通不调整");
    foreach(float fps in new[]{60f,77f,90f,120f,144f})
    foreach(var candidate in new[]{path.Value,corrected.Value})
    {
        var dt=1/fps;
        bool jumped=false;
        for(int frame=1;frame<fps*.5;frame++)
        {
            float t=frame*dt;
            var run=SlopePlan.Project(0,7.2f,t);
            if(Ground628(candidate.Start+candidate.Direction*run.Length) is not {} p)break;
            var decision=candidate.Timing(p,candidate.Direction*run.Speed,7.2f,dt,1,Ground628,out var projected);
            if(decision.Step==TrialStep.Cancel)break;
            if(decision.Step!=TrialStep.Jump)continue;
            jumped=true;
            Check(Math.Abs(decision.PredictedError)<.21f && projected.Y>=66.607f,"斜坡发送误差 "+fps);
            break;
        }
        Check(jumped,"斜坡起跳帧 "+fps+" "+candidate.Start);
    }
}
{
    Vector3 start9=new(-41.625f,79.050f,-65.490f),end9=new(-40.186f,80.850f,-63.625f);
    var lift9=JumpGeometry.Lift(start9,end9,7.2f);
    Check(Vector3.Distance(lift9,new(-41.319f,79.069f,-65.093f))<.13f,"地图628第9跳估计实际离地位置");
    var axis=Vector3.Normalize(Ballistics.Flat(end9-start9));
    var lateral=Vector3.Cross(Vector3.UnitY,axis);
    var stall=new Vector3(-40.985f,80.092f,-64.662f);
    // Simulate a narrow vertical face at the recorded horizontal stall, below the knee.
    bool SideHit(Vector3 p,Vector3 d,float length)
    {
        var den=Vector3.Dot(d,axis);
        if(Math.Abs(den)<.001f)return false;
        float along=Vector3.Dot(stall-p,axis)/den;
        if(along<0 || along>length)return false;
        var hit=p+along*d;
        return hit.Y<80.29f && Math.Abs(Vector3.Dot(hit-stall,lateral))<.125f;
    }
    Check(!JumpGeometry.Sweep(lift9,end9,_=>true,SideHit,out var part) && part=="foot","第9跳模拟低矮侧面拦截");
    var choices=JumpGeometry.Starts(start9,end9).ToArray();
    var sideStart=choices.FirstOrDefault(p=>JumpGeometry.Sweep(JumpGeometry.Lift(p,end9,7.2f),end9,_=>true,SideHit,out _));
    Check(sideStart!=default && Vector3.Distance(start9,sideStart)<1.7f,"偏移起跑点绕开侧面");
    Console.WriteLine($"628 #9 estimated lift={lift9:F3} hit={part} alternative={sideStart:F3}");
    foreach(int sign in new[]{-1,1})
    foreach(var layer in new[]{(.39f,"knee"),(.88f,"torso"),(1.44f,"head")})
    {
        bool Rim(Vector3 o,Vector3 dir,float len)=>Math.Abs(o.Z-sign*JumpGeometry.Radius)<.001f &&
            o.X<.01f && Math.Abs(o.Y-layer.Item1)<.01f;
        Check(!JumpGeometry.Sweep(Vector3.Zero,new(3,0,0),_=>true,Rim,out var layerHit) &&
            layerHit==layer.Item2,"左右两侧碰撞 "+sign+layer.Item2);
    }
    Check(JumpGeometry.NeedSprint(Pace.Jog,false,true) && JumpGeometry.NeedSprint(Pace.Normal,false,true) &&
       !JumpGeometry.NeedSprint(Pace.Jog,false,false) && !JumpGeometry.NeedSprint(Pace.Normal,true,true) &&
       !JumpGeometry.NeedSprint(Pace.Sprint,false,true),"有可行疾跑路线才使用动作");
    var edge=new Vector3(4.11f,1.5f,0);
    var jogLift=JumpGeometry.Lift(Vector3.Zero,edge,7.2f);
    var sprintLift=JumpGeometry.Lift(Vector3.Zero,edge,7.8f);
    Check(Math.Abs(sprintLift.X-jogLift.X)<.001f,"未到速度上限时短跳离地点不因疾跑改变");
    var neededJog=JumpGeometry.SupportEnd(Vector3.Zero,edge,7.2f).X;
    var neededSprint=JumpGeometry.SupportEnd(Vector3.Zero,edge,7.8f).X;
    Console.WriteLine($"628 #4 support jog={neededJog:F3} sprint={neededSprint:F3}");
    Check(neededSprint<.45f && neededJog>.45f && Math.Abs(neededSprint-.396f)<.09f,"第4跳有限平台疾跑通过");
    Check(JumpGeometry.Lift(Vector3.Zero,new(7,0,0),7.8f).X<JumpGeometry.Lift(Vector3.Zero,new(7,0,0),7.2f).X,"长跳疾跑缩短助跑");
    foreach(float speed in new[]{6f,7.2f,7.8f})
    foreach(var sample in new[]{new Vector3(2.17f,1.8f,0),new(1.96f,1.6f,0),new(3.76f,1.3f,0),new(2.14f,.84f,0),new(2.85f,1.8f,0),new(7,0,0),new(8,-4,0)})
        Check(JumpGeometry.Sweep(JumpGeometry.Lift(Vector3.Zero,sample,speed),sample,_=>true,(_,_,_)=>false,out _),"无障碍轨迹可通过");
}
int variants=0,invalidJumps=0,missed=0;
foreach(var full in routes.Where(p=>p.Collect))
{
    var direct=routes.Single(p=>p.Duty==full.Duty && p.Speed==full.Speed && !p.Collect);
    var picks=full.Steps.Where(s=>s.Action==LeapAction.Pickup).Select(s=>s.Point).Distinct().ToArray();
    foreach(var selected in picks.Select(p=>new HashSet<Vector3>{p}).Append(picks.Where((_,i)=>i%2==0).ToHashSet()).Append(picks.Where((_,i)=>i%2!=0).ToHashSet()))
    {
        var start=full.Steps[0].Point;
        var result=full.PlanFrom(direct,start,selected,[]);
        variants++;
        Check(result.Length>0 && result[^1].Action==LeapAction.Finish,"稀疏奖杯能通往终点 "+full.Duty);
        var actual=result.Where(p=>p.Action==LeapAction.Pickup).Select(p=>p.Point).ToHashSet();
        if(!actual.SetEquals(selected))missed++;
        foreach(var leg in result)
        {
            if(leg.Action==LeapAction.Jump && (Ballistics.Validate(start,leg.Point)!="" || leg.Point.Y-start.Y<full.MinHeight))
            {
                if(invalidJumps<3)Console.WriteLine($"bad jump {full.Duty} {start}->{leg.Point}");
                invalidJumps++;
            }
            start=leg.Point;
        }
    }
}
Console.WriteLine($"Sparse replay variants={variants} invalidJumps={invalidJumps} missed={missed}");
Check(invalidJumps==0 && missed==0,"稀疏奖杯路径");
Check(Schedule.ContinuePrompt(10,10,true,Gate.Leap,Gate.Leap,"要前往赛道吗？","要前往赛道吗？"),"原报名弹窗可以持续跟踪");
foreach(var other in new[]{"参加","是否要前往赛道吗？","退出",""})
    Check(!Schedule.ContinuePrompt(10,10,true,Gate.Leap,Gate.Leap,"要前往赛道吗？",other),"弹窗变化停止续期");
Check(!Schedule.ContinuePrompt(10,10,false,Gate.Leap,Gate.Leap,"参加","参加") &&
      !Schedule.ContinuePrompt(10,11,true,Gate.Leap,Gate.Leap,"参加","参加") &&
      !Schedule.ContinuePrompt(10,10,true,Gate.Leap,Gate.Air,"参加","参加"),"NPC 离开或机遇改变停止续期");
Check(!Schedule.JoinChoice(Gate.Leap,"不想参加跳跳乐挑战") &&
      !Schedule.JoinChoice(Gate.Air,"参加机遇临门跳跳乐挑战") &&
      !Schedule.JoinChoice(Gate.Bird,"中止营救雏鸟") &&
      !Schedule.JoinChoice(Gate.Wind,"参加机遇临门快刀斩魔"),"拒绝否定或跨活动提示");
Check(LeapPath.OwnsPath([Vector3.UnitX],Vector3.UnitX,3) &&
      !LeapPath.OwnsPath([Vector3.UnitZ],Vector3.UnitX,3) &&
      !LeapPath.OwnsPath([Vector3.Zero,Vector3.UnitX],Vector3.UnitX,1) &&
      !LeapPath.OwnsPath([],Vector3.Zero,1),"识别其他插件接手导航");
Check(LeapPath.ContinueWalk(0,2,.2,.1) && !LeapPath.ContinueWalk(0,2,.26,.1) &&
      !LeapPath.ContinueWalk(2,2,1,.91) && !LeapPath.ContinueWalk(2,2,5.1,.2),"连续步行启动宽限、断开、停滞和超时");
Check(LeapPath.ReachedPickup(.16f,.22f) && !LeapPath.ReachedPickup(.38f,.1f) &&
      !LeapPath.ReachedPickup(.13f,-.68f),"靠近后闪烁或错层不标已到达");
var lateBomb=pillarBomb with {Position=new(4.5f,0,0),Radius=.6f};
Check(!Bird.Escape(Vector3.Zero,new(4.5f,0,0),[lateBomb],13.3),"闪避落点到达后新炸弹临界");
var enrollment=new GateQueue();
Check(!enrollment.Update(Gate.Air,0,true),"不接管已有队列");
for(int tick=0;tick<=210;tick++) { enrollment.Update(Gate.Air,tick,false);enrollment.Observe(Gate.Air,tick); }
Check(enrollment.Update(Gate.Air,211,true) && GateQueue.Matches(Gate.Air,1081,1335,true),"08:40 空军延迟确认");
for(int tick=212;tick<500;tick++) if(!enrollment.Update(Gate.Air,tick,true)) throw new Exception("队列跟踪过早结束");
Check(!enrollment.Update(Gate.Air,500,false) && !enrollment.Update(Gate.Air,501,true),"退队后不接管新队列");
enrollment.Observe(Gate.Air,600);
Check(!enrollment.Update(Gate.Air,661,true),"没有连续弹窗或队列时过期");
enrollment.Observe(Gate.Air,700);
Check(!enrollment.Update(Gate.Leap,701,true),"切换机遇");
Check(!GateQueue.Matches(Gate.Air,1081,832,true) && !GateQueue.Matches(Gate.Air,1081,1335,false) &&
      !GateQueue.Matches(Gate.Leap,1081,1335,true),"拒绝错误的副本与队列类型");
foreach(var (baseDuty,zoneId) in new (uint,uint)[]{(600,792),(705,899),(927,1098)})
    for(uint id=baseDuty;id<baseDuty+9;id++)
        Check(GateQueue.Matches(Gate.Leap,id,zoneId,true),"课程确认");
foreach(var path in routes)
{
    Check(path.Steps.Length>2 && path.Steps[0].Action==LeapAction.Start && path.Steps[^1].Action==LeapAction.Finish,"路线起终点");
    Check(path.Nearest(path.Steps[0].Point,0)==0 && path.Nearest(new(10000,10000,10000),0)==-1,"路线重定位");
    Check(path.Steps.Any(x=>x.Action==LeapAction.Pickup)==path.Collect,"区分收集路线");
    Check(path.Steps.All(x=>float.IsFinite(x.Point.LengthSquared())),"路线坐标");
}
Check(routes.Any(p=>p.Duty==711 && p.Collect && p.Steps.Any(x=>x.Action==LeapAction.Pad &&
    System.Numerics.Vector3.Distance(x.Point,new(140.307f,153.918f,116.777f))<.3f)),"尼姆 3-1 弹射实测");
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    passed++;
}

foreach (var (time, gate) in new[] { (0, Gate.Air), (1200, Gate.Wind), (2400, Gate.Slice),
                                    (14400, Gate.Bird), (18000, Gate.Leap) })
    Check(Schedule.Predict(time) == gate, $"Saucy forecast {time}");

foreach (var (gate, cutoff) in new[] { (Gate.Slice, 115), (Gate.Wind, 115), (Gate.Air, 595) })
{
    Check(Schedule.Open(gate, 0) && Schedule.Open(gate, cutoff - 1), "报名开放");
    Check(!Schedule.Open(gate, -1) && !Schedule.Open(gate, cutoff), "停止报名");
    Check(Schedule.MatchPrompt(gate, $"要参加{gate.Label()}吗？"), "识别报名");
    Check(!Schedule.MatchPrompt(gate, $"要退出{gate.Label()}吗？"), "不退出");
    Check(!Schedule.MatchPrompt(gate, "是否接受组队邀请？"), "无关提示");
}
Check(Schedule.Open(Gate.Bird, 5) && Schedule.Open(Gate.Leap, 5), "跳跳乐及雏鸟可报名");
Check(Schedule.Actor(Gate.Slice)==1031796 && Schedule.Actor(Gate.Wind)==1010476 && Schedule.Actor(Gate.Air)==1016306, "报名对象");
foreach(var choiceText in new[]{"是否要参加？","要接受挑战吗？","参加机遇任务","报名参加","要报名参赛吗？"})
    Check(Schedule.JoinChoice(Gate.Wind,choiceText),choiceText);
foreach(var choiceText in new[]{"是否退出？","了解喷风规则","是否接受组队邀请？","不参加","是否要参加跳跳乐？","取消报名","是否支付100金币参加喷风？"})
    Check(!Schedule.JoinChoice(Gate.Wind,choiceText),choiceText);
foreach(uint zone in new uint[]{792,899,1098})
    Check(Schedule.DutyPop(Gate.Leap,5,true,zone,"") && !Schedule.DutyPop(Gate.Air,5,true,zone,""),"核对跳跳乐地图");
Check(Schedule.DutyPop(Gate.Air,10,true,832,"") && !Schedule.DutyPop(Gate.Leap,10,true,832,""),"旧空军航线");
Check(!Schedule.DutyPop(Gate.Leap,60,true,899,"") && !Schedule.DutyPop(Gate.Leap,4,false,899,""),"过期和非普通队列");
Check(Schedule.OwnDialog(45, 45, 24), "本人交互");
Check(!Schedule.OwnDialog(0, 0, 0) && !Schedule.OwnDialog(45, 46, 2) && !Schedule.OwnDialog(45,45,25), "失去对话所有权");
Check(Schedule.AirPop(Gate.Air, 12, true, 1335, ""), "空军队列");
Check(Schedule.AirPop(Gate.Air, 12, true, 0, "空军装甲驾驶员"), "空军中文名称");
Check(!Schedule.AirPop(Gate.Air, 60, true, 1335, ""), "过期");
Check(!Schedule.AirPop(Gate.Air, 4, false, 1335, ""), "随机任务");
Check(!Schedule.AirPop(Gate.Air, 4, true, 400, "其他任务"), "其他副本");
Check(!Schedule.AirPop(Gate.Wind, 2, true, 1335, ""), "非空军时不接受");

var s = new Session();
Check(!s.Start(100, 100, false) && !s.Running, "启动时已达标");
Check(!s.Start(0, 0, true), "非法目标");
Check(s.Start(95, 100, false), "持有模式");
Check(!s.Observe(98) && s.Earned == 3, "首次增加");
Check(!s.Observe(null) && !s.Observe(98) && s.Earned == 3, "暂不可用与重复读数");
Check(s.Observe(101) && !s.Running && s.Earned == 6, "超过持有目标");
Check(!s.Observe(102) && s.Earned == 6, "停机后不重复统计");
Check(s.Start(102, 5, true) && s.Earned == 0, "新会话清零");
Check(!s.Observe(100) && !s.Observe(104) && s.Earned == 4, "消费不抵消新增");
Check(s.Observe(105) && !s.Running, "累计达到目标");
Check(s.Start(0, 3, true), "重复启动");
s.Stop();
Check(!s.Observe(9) && s.Earned == 0 && !s.Running, "手动停止");
var lease = new PresetLease();
Check(!lease.Apply("missing", null, _ => false) && !lease.Active, "预设不存在");
Check(lease.Apply("Movement Only", "original", _ => true), "切换移动预设");
Check(lease.Apply("Movement Only", "Movement Only", _ => throw new Exception()), "不重复启用");
Check(!lease.Restore("Movement Only", _ => false) && lease.Active, "恢复失败允许重试");
Check(lease.Restore("Movement Only", name => name == "original") && !lease.Active, "恢复原预设");
Check(lease.Apply("AI", null, _ => true) && lease.Restore("AI", name => name == null), "原无预设时清除");
Check(lease.Apply("AI", "old", _ => true) && lease.Restore("manual", _ => throw new Exception()), "保留手动切换");
Check(lease.Apply("AI", "AI", _ => throw new Exception()) && lease.Restore("AI", _ => throw new Exception()), "保持原有移动预设");
var temp = Path.Combine(AppContext.BaseDirectory, $"log-check-{Guid.NewGuid():N}");
Directory.CreateDirectory(temp);
try
{
    var log = new Diagnostics(temp) { Slot = 1200 };
    using (log)
    {
        log.State("STATE", "waiting");
        log.State("STATE", "waiting");
        log.State("STATE", "registered");
        log.Event("MARK", "first\r\nsecond");
        log.Enabled = false;
        log.Event("HIDDEN", "disabled");
        log.Enabled = true;
        log.Failure("test", new IOException("private-detail"));
        log.Begin();
        log.State("STATE", "registered");
    }
    var lines = File.ReadAllLines(log.FilePath);
    Check(lines.Length == 5 && log.Dropped == 0, "关闭时排空、重复状态节流");
    Check(lines.All(l => l.Contains("slot=1200")), "记录场次");
    Check(lines[2].Contains("[MARK] first second"), "多行内容保持单条记录");
    Check(lines.All(l => !l.Contains("HIDDEN") && !l.Contains("private-detail")), "关闭开关与异常脱敏");
    Check(lines[3].Contains("[ERROR]") && lines[3].Contains("IOException"), "记录异常类型");
    Check(lines[4].Contains("/1]") && lines[4].Contains("registered"), "新会话重置序号和去重");
    using (var prompts = new Diagnostics(temp))
    {
        const string sample = "是否要参加？";
        prompts.RegistrationPrompt(Gate.Wind, 1, sample, Schedule.MatchPrompt(Gate.Wind, sample));
        prompts.RegistrationPrompt(Gate.Wind, 1, sample, false);
        prompts.RegistrationPrompt(Gate.Wind, 1, "喷风\r\n\"确认？\"", true);
        prompts.RegistrationPrompt(Gate.Wind, 2, "喷风\r\n\"确认？\"", true);
        prompts.Enabled = false;
        prompts.RegistrationPrompt(Gate.Air, 3, "disabled", false);
    }
    var promptLines = File.ReadAllLines(log.FilePath).Where(l => l.Contains("[PROMPT_TEXT]")).ToArray();
    Check(promptLines.Length == 3, "同次相同弹窗去重，重试时重新记录");
    Check(promptLines[0].Contains("matched=False") && promptLines[0].EndsWith("text=\"是否要参加？\""), "未匹配弹窗保留原文且不放宽确认");
    Check(promptLines[1].Contains("matched=True") && promptLines[1].Contains("喷风\\r\\n\\\"确认？\\\""), "匹配弹窗换行和引号转义");
    Check(promptLines.All(l => !l.Contains("disabled")), "关闭日志不采集弹窗");
    using (var rotate = new Diagnostics(temp, 1))
        for (int i = 1; i <= 4; ++i) rotate.Event("ROTATE", $"part{i}");
    Check(Directory.GetFiles(temp).Length == 3, "轮换数量上限");
    Check(File.ReadAllText(log.FilePath + ".2").Contains("part2") &&
          File.ReadAllText(log.FilePath + ".1").Contains("part3") &&
          File.ReadAllText(log.FilePath).Contains("part4"), "轮换顺序");
    var broken = new Diagnostics(log.FilePath);
    using (broken) broken.Event("TEST", "cannot create folder at file");
    Check(broken.Error != null && broken.Dropped == 1, "写入失败不影响宿主");
}
finally
{
    foreach (var suffix in new[] { "", ".1", ".2" }) File.Delete(Path.Combine(temp, "AutoGATE.log" + suffix));
    Directory.Delete(temp);
}
GridTests.Run(Check);
JumpTests.Run(Check);
TrajectoryTests.Run(Check);
Console.WriteLine($"AutoGATE: {passed} checks passed");
