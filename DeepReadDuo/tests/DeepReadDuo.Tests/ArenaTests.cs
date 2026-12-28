using DeepReadDuo.Core;

internal static class ArenaTests
{
    public static void Run(Action<bool,string> check)
    {
        uint[] jobs={19,20,21,22,23,24,25,27,28,30,31,32,33,34,35,36,37,38,39,40,41,42};
        foreach (var job in jobs)
            check(DuoBattle.Opener(job)>8,$"职业 {job} 有独立开怪技能");
        check(DuoBattle.Opener(23)==97 && DuoBattle.Opener(31)==2866 && DuoBattle.Opener(38)==15989,
            "诗人机工舞者基础单体技能");
        check(DuoBattle.Opener(27)==163 && DuoBattle.Opener(28)==17869,"召唤和学者使用各自的毁灭");
        check(DuoBattle.Opener(0)==0 && DuoBattle.Opener(8)==0 && DuoBattle.Opener(999)==0,"未知和生产职业不猜技能");
        check(jobs.Where(DuoBattle.IsRanged).SequenceEqual(new uint[]{23,24,25,27,28,31,33,35,36,38,40,42}),
            "物远法系与治疗按远程站位");
        var guard=new DisplacementGuard(true,true,true);
        var codes=new HashSet<string>();
        var empty=TetherScan.Ok([]);
        foreach(var slot in new[]{DuoSlot.One,DuoSlot.Two})
        {
            var sign=slot==DuoSlot.One ? 1 : -1;
            var boss=BossCatalog.Darya;
            Planar At(float x=0,float z=0)=>new(boss.Center.X+x,boss.Center.Y+z);
            SceneActor Cast(uint cast,float x=0,float z=0,float angle=0,ulong id=50,uint oid=0x233C,ulong target=0)
                => new(id,(uint)id,oid,At(x,z),angle,cast,At(x,z),target,2);
            var plan=new ArenaPlan();
            ObservationSnapshot Snap(ushort pair=0,ushort wire=0,uint status=0,uint theirs=0,float x=0,float z=0)
            {
                var mine=pair==0 ? empty : TetherScan.Ok([new(pair,0,11,22)]);
                var link=wire==0 ? empty : TetherScan.Ok([new(wire,0,33,22)]);
                return new(1,1,10000,true,boss.ModuleType,"",new(33,33,boss.Oid,boss.Oid,true,true,At(),0,false,100,100,link),"",
                    new(true,boss,""),new(true,true,slot,slot.Other(),new PartyMember(2,22,false,true,true),""),
                    [new(1,11,11,true,true,true,At(x,z),100,100,0,false,status==0 ? [] : [new(status,0,8)],mine),
                     new(2,22,22,false,true,true,At(10,0),100,100,0,false,theirs==0 ? [] : [new(theirs,0,8)],empty)],"",
                    DaryaCastObservation.Ok(2,0));
            }
            var valid=Snap();
            var control=new EncounterControl();
            bool Lock(bool fighting=false,bool pull=true,bool travel=false,bool enabled=true)
                => control.Sync(valid,10000,enabled,fighting,pull,travel,123);
            check(new DuoConfig().ExclusiveEncounter && Lock(),"全自动就绪时独占");
            check(control.Allows(123,10000) && control.Allows(0,10000) && !control.Allows(124,10000),"允许首领和清除目标，拒绝切换他人");
            float x=1,y=-1,turn=1;
            check(control.FilterWalk(10001,ref x,ref y,ref turn) && x==0 && y==0 && turn==0,"站定也屏蔽外部步行");
            check(!Lock(travel:true) && control.Allows(124,10000),"转场立即恢复目标");
            x=1;
            check(!control.FilterWalk(10000,ref x,ref y,ref turn) && x==1,"转场保留手动步行");
            check(!Lock(pull:false) && Lock(fighting:true,pull:false),"进战辅助不开怪，战斗中接管");
            check(!Lock(enabled:false) && !control.Active(10000),"关闭开关立即释放");
            check(Lock() && !control.Active(10350) && control.Allows(124,10350),"帧超时恢复");
            check(!control.Sync(valid,10201,true,true,true,false,123),"过期快照不接管");
            check(!control.Sync(valid,10000,true,true,true,false,0),"首领消失不接管");
            check(Lock() && control.Sync(valid with {Players=[valid.Players[0] with {IsCasting=true},valid.Players[1]]},
                10001,true,false,true,false,123),"开怪读条期间维持独占");
            control.Release();
            check(!control.Active(10001),"停止立即释放");
            var me=valid.Players[0]; var ally=valid.Players[1];
            check(DuoBattle.Ready(valid,10000,true),"双人开怪");
            check(!DuoBattle.Ready(valid with {Players=[me,ally with {IsCasting=true}]},10000,true),"搭档读条期间不抢开怪");
            check(!DuoBattle.Ready(valid with {Target=valid.Target! with {IsTargetable=false}},10000,true),"首领不可选时不开怪");
            check(!DuoBattle.Ready(valid,10201,false),"拒绝过期快照");
            check(!DuoBattle.Ready(valid with {Players=[me,ally with {IsAlive=false}]},10000,false),"倒地暂停");
            check(!DuoBattle.Ready(valid with {Players=[me,ally with {CurrentHp=60}]},10000,true),"残血不开怪");
            check(!DuoBattle.Ready(valid with {Players=[me,ally with {Position=At(30)}]},10000,true),"场外不开怪");
            check(!DuoBattle.Ready(valid with {Target=valid.Target! with {BaseId=1}},10000,false),"不打错怪");
            check(DuoBattle.Patient(me,ally)==null,"满血不奶");
            check(DuoBattle.Patient(me with {CurrentHp=65},ally)?.IsLocal==true,"自疗阈值");
            check(DuoBattle.Patient(me with {CurrentHp=35},ally with {CurrentHp=20})?.IsLocal==false,"优先救搭档");
            check(DuoDefense.Detect(valid.Target! with {IsCasting=true,CastActionId=45837},me,ally,null)==Incoming.Group,"全屏预减伤");
            check(DuoDefense.Detect(valid.Target!,me,ally,null)==Incoming.None,"平时不空放");
            check(DuoBattle.Allowed(24,CoreCandidateTarget.CurrentBoss,33,33,11),"首领攻击");
            check(!DuoBattle.Allowed(24,CoreCandidateTarget.CurrentBoss,22,33,11),"拒绝错目标");
            check(!DuoBattle.Allowed(46939,CoreCandidateTarget.LocalPlayer,11,33,11),"深读技能独立检查");
            check(DuoBattle.Approach(At(15),At(),3,false)?.DistanceTo(At())<6,"近战回位");
            check(DuoBattle.Approach(At(15),At(),3,true)==null,"远程留位");
            var early=Cast(45835,-8) with {Remaining=1};
            var late=Cast(45835) with {Remaining=3};
            ArenaRoute Layer(params SceneActor[] objects)=>new(boss,new(objects,[]),At());
            check(Layer(early,late).Safe(At()) && Layer(late,early).Safe(At()),"读条先后独立于绘制顺序");
            check(!Layer(early with {Remaining=3},late with {Remaining=1}).Safe(At()),"先炸脚下必须走");
            check(!Layer(early,late with {Remaining=2}).Safe(At()),"紧邻两波求共同安全点");
            check(!Layer(early,late with {Remaining=2.3f}).Safe(At()),"时间不够离开晚炸圈");
            check(!Layer(early,late,Cast(0,oid:0x1EBF73)).Safe(At()),"持续伤害不可借位");
            check(!Layer(late).Safe(At()),"首波之后换位");
            ArenaDecision Test(string code,ObservationSnapshot s,SceneActor[] actors, SceneEvent[]? events=null,bool require=true,bool reset=true)
            {
                if(reset) plan.Reset();
                var frame=new ArenaFrame(actors,events??[]);
                var route=new ArenaRoute(boss,frame);
                var d=plan.Evaluate(s,frame,guard,route.Safe);
                check(d.Code==code && (!require || d.Goal.HasValue),$"{slot} {code} {d.Code} {d.Text}");
                if (d.Goal is {} goal)
                {
                    codes.Add(code);
                    check(route.Safe(goal),code+" 终点不在禁区");
                    var from=s.Players.Single(p=>p.IsLocal).Position;
                    route.AdditionalClear=plan.FieldClear;
                    check(from.DistanceTo(goal)<.55f || route.Next(from,goal)!=null,code+" 终点必须能生成步行路径");
                }
                return d;
            }
            Test("A1",Snap(),[Cast(45805,0,-20)]);
            var close=Test("A1",Snap(),[Cast(45829)]);
            check(close.Goal?.DistanceTo(At())>10,"潮汐第一拍外");
            var inside=Test("A1",Snap(x:14),[],reset:false);
            check(inside.Goal?.DistanceTo(At())<10,"潮汐第二拍内");
            var music=Test("A1",Snap(),[Cast(0,0,-20,0,51,0x4A95)],[new(184,2741,33,At())]);
            check(Math.Abs(music.Goal!.Value.X-At().X)>4,"乐谱按本轮动物条形避险");
            var rings=new[]{Cast(0,0,16,0,51,0x1EBF1C),Cast(0,0,-16,0,52,0x1EBF1C),
                Cast(0,12,-12,0,53,0x1EBF1D),Cast(0,-12,-12,0,54,0x1EBF1D),
                Cast(0,12,12,0,55,0x1EBF1D),Cast(0,-12,12,0,56,0x1EBF1D)};
            var a2=Test("A2",Snap(),[Cast(45812),..rings],[new(413,0x100020,51,At(0,16))]);
            check(a2.Goal==At(12*sign,-12),"晚炸球相邻环心互补");
            Test("A3",Snap(x:0,z:4),[Cast(45836,target:22)],require:false);
            Test("A3",Snap(x:4),[Cast(45836,target:22)]);
            Test("A4",Snap(376),[]);
            check(Test("A4",Snap(377),[],require:false).Goal==null,"长线停步");
            var a5=Test("A5",Snap(),[Cast(45811),Cast(45811,id:99), Cast(0,-15,15,0,70,0x1EBF1B),Cast(0,15,15,0,71,0x1EBF1B)]);
            check(a5.Goal==At(18*sign,-18),"泡泡分角");
            Test("A6",Snap(376),[Cast(45823)]);
            Test("A6",Snap(),[Cast(45824)]);
            var waves=new CurrentWaves();
            var wave=Snap(377);
            waves.Update(wave,new([Cast(45824,0,-16),Cast(45824,0,16,MathF.PI,51)],[]));
            var second=waves.Update(wave,new([],[new(0,45824,50,At(0,-16))]));
            check(second.Actors.Count==1 && second.Actors[0].Pos==At(0,-8),"第一列水墙推进八米");
            var both=waves.Update(wave,new([],[new(0,45824,51,At(0,16))]));
            check(both.Actors.Count==2 && both.Actors.Any(o=>o.Pos.DistanceTo(At(0,8))<.1f),"第二列独立反向推进");
            check(waves.Update(wave with {CollectedAtMs=20000},new([],[])).Actors.Count==0,"断帧撤回水墙预测");
            var a4base=Snap(376,x:16,z:0);
            var a4hold=Test("A4",a4base with {Players=[a4base.Players[0],a4base.Players[1] with {Position=At(-16,0)}]},[],require:false);
            check(a4hold.Code=="A4" && a4hold.Goal==null,"A4 短线初始距离已达 26m 时原地等判定不撞墙狂拉");
            var a4sBase=Snap(376,x:8,z:0);
            var a4stretch=Test("A4",a4sBase with {Players=[a4sBase.Players[0],a4sBase.Players[1] with {Position=At(-8,0)}]},[]);
            check(a4stretch.Goal is {} a4g && a4g.DistanceTo(At(-8,0))>=26f,"A4 短线不足 26m 时拉开至目标距离");
            // 0.41.3 Darya 45818 centered 8x8 square + 0x1EBF1E anti-deepening regression
            var spearCast=Cast(45818,-16,8,0,362) with {Remaining=1.5f};
            var spearRoute=new ArenaRoute(boss,new([spearCast],[]));
            check(!spearRoute.Safe(At(-14.3f,4.8f)),"海女 45818 按居中 8x8 正方形判定（Along=-3.2 也在危险区内）");
            var spearPlan=Test("A4",Snap(x:-14.3f,z:4.8f),[spearCast]);
            check(spearPlan.Goal is {} spg && (Math.Abs(spg.X-At(-16,8).X)>=4.5f || Math.Abs(spg.Z-At(-16,8).Z)>=4.5f),"海女 45818 前半格会主动躲开");
            var vzRoute=new ArenaRoute(boss,new([Cast(0,-16,8,0,403,0x1EBF1E)],[]));
            var vzNext=vzRoute.Next(At(-11.77f,3.88f),At(-16,14));
            check(vzNext is {} vn && vn!=At(-16,14) && (Math.Abs(vn.X-At(-16,8).X)>=4f || Math.Abs(vn.Z-At(-16,8).Z)>=4f),"擦进 0x1EBF1E 缓冲带时禁止直线横穿水格中心");
            // 0.41.3 Darya A6 45827 early cone evasion even when earlier 45825 is active
            var a6Casts=new[]{Cast(45825,0,-8,0,85) with {Remaining=1.10f},Cast(45825,-8,0,MathF.PI/2,91) with {Remaining=1.10f},
                Cast(45827,0,0,-MathF.PI/4,83) with {Remaining=2.86f},Cast(45827,0,0,3*MathF.PI/4,79) with {Remaining=2.86f}};
            var a6Route=new ArenaRoute(boss,new(a6Casts,[]),At(-12.76f,4.72f));
            var a6Base=Snap(377,x:-12.76f,z:4.72f);
            var a6Snap=a6Base with {Players=[a6Base.Players[0],a6Base.Players[1] with {Position=At(18,16.6f)}]};
            var a6Plan=new ArenaPlan().Evaluate(a6Snap,new(a6Casts,[]),guard,a6Route.Safe,a6Route.Immediate);
            check(a6Plan.Code=="A6" && a6Plan.Goal is {} a6g && a6Casts[2].Along(a6g)<Math.Abs(a6Casts[2].Side(a6g)),"A6 45827 扇形读条出现后不等旧水墙结束即提前走出扇形");
            var compact=Snap(376,x:13,z:0);
            compact=compact with {Players=[compact.Players[0],compact.Players[1] with {Position=At(-13,0)}]};
            check(Test("A4",compact,[],require:false).Goal==null,"26 米等待线色刷新，不再强拉至 28.5 米");
            check(Test("A6",compact,[Cast(45823)],require:false).Goal==null,"A6 起手沿用较短的目标距离");

            // Two observed north/west walls, with both possible diagonal cone orientations.
            ArenaDecision Currents(Planar start,Planar partner,ushort tether,SceneActor[] actors)
            {
                var v=Snap(tether);
                v=v with {Players=[v.Players[0] with {Position=start},v.Players[1] with {Position=partner}]};
                var frame=new ArenaFrame(actors,[]);
                var path=new ArenaRoute(boss,frame,start);
                var decision=new ArenaPlan().Evaluate(v,frame,guard,path.Safe,path.Immediate);
                if(decision.Goal is {} g)
                    check(path.Safe(g) && path.Next(start,g)!=null,"A6 有可走路径 "+decision.Text);
                return decision;
            }
            var west=Cast(45824,-16,0,MathF.PI/2,71) with {Remaining=4.95f};
            var north=Cast(45824,0,-16,0,72) with {Remaining=4.95f};
            var se=Cast(45827,0,0,MathF.PI/4,73) with {Remaining=7.95f};
            var nw=Cast(45827,0,0,-3*MathF.PI/4,74) with {Remaining=7.95f};
            var cross=At(-16.067f,-13.573f);
            var paladin=At(9.45f,4.935f);
            bool Dry(Planar p)=>p.X>=At(-11.4f).X && p.Z>=At(0,-11.4f).Z;
            foreach (var line in new ushort[]{377,376,0})
            {
                var firstMove=Currents(cross,paladin,line,[west,north]);
                check(firstMove.Goal is {} g && Dry(g) && g.DistanceTo(cross)<8 && firstMove.HoldOffense,
                    $"09:43 首波双墙离开交叉点 {line}");
            }
            var left=west with {Remaining=3.85f};
            var top=north with {Remaining=3.85f};
            var forced=Currents(cross,At(9.878f,-.527f),377,[left,top,se,nw]);
            check(forced.Goal is {} escape && Dry(escape) && cross.DistanceTo(escape)<20,
                "09:43 后续扇形不封死双墙出口");
            var mirror=Currents(At(-11.3f,13.9f),At(13.1f,.5f),377,
                [left,top,se with {Angle=3*MathF.PI/4},nw with {Angle=-MathF.PI/4}]);
            check(mirror.Goal is {} m && Dry(m) && m.DistanceTo(At(-11.3f,13.9f))<20,
                "09:55 长线无法同时满足时仍可换格");
            var veryNear=Currents(cross,At(0,0),377,[west,north]);
            check(veryNear.Goal is {} fallback && Dry(fallback) && fallback.DistanceTo(At())<25.5f,
                "无满足线距的可达点时先脱离水墙");
            for (var quarter=0;quarter<4;quarter++)
            {
                float angle=quarter*MathF.PI/2;
                Planar Rotate(float x,float z)=>At(x*MathF.Cos(angle)+z*MathF.Sin(angle),z*MathF.Cos(angle)-x*MathF.Sin(angle));
                var col=west with {Pos=Rotate(-16,0),Angle=west.Angle+angle};
                var row=north with {Pos=Rotate(0,-16),Angle=angle};
                var from=Rotate(-16.067f,-13.573f);
                var escapePlan=Currents(from,Rotate(9.45f,4.935f),377,[row,col]);
                check(escapePlan.Goal is {} safe && Math.Abs(col.Along(safe))>=4.6f &&
                    Math.Abs(row.Along(safe))>=4.6f && safe.DistanceTo(from)<8 && safe.DistanceTo(Rotate(9.45f,4.935f))>=25.5f,
                    $"A6 旋转 {quarter} 双墙就近换格并保线");
            }
            var simultaneous=Currents(cross,paladin,377,[west,north,se with {Remaining=5},nw with {Remaining=5}]);
            check(simultaneous.Goal is {} bothSafe && Dry(bothSafe) &&
                se.Along(bothSafe)<Math.Abs(se.Side(bothSafe)) && nw.Along(bothSafe)<Math.Abs(nw.Side(bothSafe)),
                "A6 同时结算时不可借用扇形内落点");
            var saved=Test("A5",Snap(),[Cast(45809),Cast(0,-15,15,0,70,0x1EBF1B),Cast(0,15,15,0,71,0x1EBF1B)],require:false);
            var hidden=Test("A5",Snap(),[Cast(45811),Cast(45811,id:99)],reset:false);
            check(hidden.Goal==a5.Goal,"泡泡隐藏后仍记住已读位置");
            Test("A7",Snap(),[Cast(45835)]);
            var trail=new AquaBallTrail();
            var seaSnap=Snap();
            for(int i=0;i<3;i++)
                trail.Update(seaSnap with {CollectedAtMs=10000+2000*i},new([Cast(45835,10*sign,i*6-6) with {Remaining=3}],[]));
            var oldBalls=trail.Update(seaSnap with {CollectedAtMs=17500},new([],[]));
            var around=new ArenaRoute(boss,new([],[]),At(18*sign),oldBalls);
            check(oldBalls.Count==3 && !around.Safe(At(10*sign,-6)) && !around.Safe(At(10*sign,6)),"A7 回程仍记住三个黄圈");
            var pathStart=At(18*sign);
            bool avoided=true;
            for(int i=0;i<60 && pathStart.DistanceTo(At())>.55f;i++)
            {
                if(around.Next(pathStart,At()) is not {} wp) { avoided=false; break; }
                for(int j=1;j<=50;j++)
                {
                    var p=Planar.From(pathStart.Vector+(wp.Vector-pathStart.Vector)*(j/50f));
                    if(oldBalls.Any(o=>p.DistanceTo(o)<5.5f)) avoided=false;
                }
                pathStart=wp;
            }
            check(avoided && pathStart.DistanceTo(At())<.55f,"A7 能绕过三个已消失黄圈回到首领");
            check(around.Next(At(10*sign),At(17*sign))!=null,"A7 可从刚落下的圈里走出");
            check(trail.Update(seaSnap with {CollectedAtMs=18000},new([],[])).Count==0,"A7 过期不干扰下个机制");
            var guardOff=plan.Evaluate(Snap(),new([Cast(45835)],[]),new(true,true,false),_=>true);
            check(guardOff.Goal==null,"防行军关闭不估落点");
            boss=BossCatalog.Swordmaster;
            Test("B1",Snap(wire:358,theirs:4773),[]);
            Test("B2",Snap(),[Cast(46655,0,-10)]);
            var will=SwordWillObservation.Ok([new(70,0x4B19,true,TetherScan.Ok([new(371,0,70,71)])),
                new(71,0x4B1E,true,TetherScan.Ok([new(371,0,71,11)]))]);
            Test("B2",Snap(status:4780) with {SwordWill=will},[Cast(0,0,-18,0,70,0x4B19),Cast(0,0,-10,0,71,0x4B1E)]);
            {
                // North source at (180,-835), pivot tracks Z. The knight has EW red.
                var b2Snap=Snap(status:4775,theirs:4773) with {SwordWill=will};
                var knight=b2Snap.Players[0] with {Job=19,CurrentHp=175328,MaxHp=263815};
                var gunner=b2Snap.Players[1] with {Job=31};
                var blade=Cast(0,10,-20,0,70,0x4B19);
                var windup=new ArenaFrame([blade,Cast(48652,10,-20,id:75) with {Remaining=6.7f}],[]);
                var rescue=new SwordRescue();
                ObservedPlayer? Step(long ms,ObservedPlayer player,ArenaFrame? frame=null)=>
                    rescue.Update(b2Snap with {CollectedAtMs=ms,SwordWill=ms==10000?will:null},frame,player,gunner);
                check(Step(10000,knight,windup)==knight && rescue.NeedCure(knight) && !rescue.Protect &&
                    DuoBattle.Patient(knight,gunner)==knight,"B2 东西双红北剑 66% 血提前治疗");
                var full=knight with {CurrentHp=263815};
                Step(11000,full); Step(12000,full);
                check(rescue.Protect && !rescue.NeedCure(full),"B2 满血仍在剑前开减伤");
                var choices=SwordRescue.Defenses(knight,gunner,true,true,true).Select(a=>a.Id).ToArray();
                check(choices[0]==30 && choices.Contains(7531u) && choices.Contains(DuoBattle.Rampart),"B2 神圣领域优先，冷却时可退回铁壁");
                rescue.Shielded();
                for(int tick=13;tick<=17;tick++) Step(tick*1000,knight);
                check(rescue.Reserve && !rescue.Protect,"B2 连线消失仍留出急救窗口");
                Step(17200,knight,new([],[new(0,46657,71,At())]));
                check(rescue.AfterHit && !rescue.NeedCure(knight),"B2 事件先到时等实际扣血");
                var injured=knight with {CurrentHp=22096};
                Step(17500,injured);
                check(rescue.NeedCure(injured) && rescue.Reserve,"B2 折线剑扣血 153232 后立即自救");
                rescue.Healed();
                check(!rescue.NeedCure(injured) && !rescue.Reserve,"B2 成功提交后恢复常规循环");
                rescue.Reset();
                check(Step(10000,knight with {Statuses=[new(4784,0,8)]},windup)==null,"B2 南北双红遇北剑有安全面，不抢减伤");
                var east=new ArenaFrame([blade with {Pos=At(20,-10)}],[]);
                var ns=knight with {Statuses=[new(4784,0,8)]};
                check(Step(10000,ns,east)==ns,"B2 南北双红遇东剑需救援");
                rescue.Reset();
                var partnerWill=SwordWillObservation.Ok([new(70,0x4B19,true,TetherScan.Ok([new(371,0,70,71)])),
                    new(71,0x4B1E,true,TetherScan.Ok([new(371,0,71,22)]))]);
                var partnerKnight=knight with {GameObjectId=22,IsLocal=false};
                var localGunner=gunner with {GameObjectId=11,IsLocal=true};
                check(rescue.Update(b2Snap with {SwordWill=partnerWill},windup,localGunner,partnerKnight)==partnerKnight &&
                    rescue.NeedCure(partnerKnight) && SwordRescue.Defenses(localGunner,partnerKnight,false,true,false).First().Id==16889,
                    "B2 机工按实际连线帮骑士补血并优先团队减伤");
                rescue.Update(b2Snap with {SessionGeneration=99,SwordWill=null},windup,localGunner,partnerKnight);
                check(!rescue.Active,"B2 新场次清空旧救援");
            }
            // 0.41.6 B2: horizontal 0x4B19->0x4B1E rail with N red (4780) stands perpendicular north of rail instead of chasing south
            var horizWill=SwordWillObservation.Ok([new(72,0x4B19,true,TetherScan.Ok([new(371,0,72,73)])),
                new(73,0x4B1E,true,TetherScan.Ok([new(371,0,73,11)]))]);
            var b2Horiz=Test("B2",Snap(status:4780,x:5,z:-7) with {SwordWill=horizWill},[Cast(0,-5,-10,0,72,0x4B19),Cast(0,12,-10,0,73,0x4B1E)]);
            check(b2Horiz.Goal is {} b2g && b2g.Z<At(0,-10).Z-3.5f && Math.Abs(b2g.Z-At(0,-10).Z)>Math.Abs(b2g.X-At(12,-10).X),"B2 横向滑轨遇北红时站到滑轨正北安全侧，避免止步后被滑入北红");
            {
                // 15:00 双端回放。东剑追本机，末段在止步前消失，首段仍在读条。
                var first=new SwordWillActorObservation(70,0x4B19,true,TetherScan.Ok([new(371,0,70,71)]));
                var pivot=new SwordWillActorObservation(71,0x4B1E,true,empty);
                var linkedNorth=new SwordWillActorObservation(72,0x4B19,true,TetherScan.Ok([new(371,0,72,73)]));
                var linkedCross=new SwordWillActorObservation(73,0x4B1E,true,empty);
                var rails=SwordWillObservation.Ok([first,pivot,linkedNorth,linkedCross]);
                var linked=SwordWillObservation.Ok([first,will.Actors[1],linkedNorth,linkedCross]);
                var replay=new ArenaPlan();
                ArenaDecision TickB2(long ms,float z,SwordWillObservation links,bool casting=true,uint red=4777)
                {
                    var sample=Snap(status:red,theirs:4773,x:6.06f,z:z);
                    sample=sample with {CollectedAtMs=ms,SwordWill=links,
                        Players=[sample.Players[0],sample.Players[1] with {Position=At(9.74f,13.55f)}]};
                    var frame=new ArenaFrame([Cast(casting?48652u:0u,20,10,0,70,0x4B19,71),
                        Cast(0,6.04f,9.98f,0,71,0x4B1E),Cast(48652,10,-20,0,72,0x4B19,73),
                        Cast(0,9.98f,13.55f,0,73,0x4B1E)],[]);
                    var route=new ArenaRoute(boss,frame,sample.Players[0].Position);
                    return replay.Evaluate(sample,frame,guard,route.Safe);
                }
                check(TickB2(10000,10.85f,rails).Goal==null,"B2 未确认归属不猜剑");
                var startB2=TickB2(10100,7.48f,linked);
                var resume=TickB2(10300,10.85f,rails);
                bool South(ArenaDecision d)=>d.Code=="B2" && d.Goal is {} goal &&
                    goal.Z-At(0,10).Z is >=2.95f and <3.5f && Math.Abs(goal.X-At(6.06f,0).X)<.1f;
                check(South(startB2) && South(resume),"B2 东南红朝南短拉，末段消失仍避开东侧首段");
                check(TickB2(10400,12.6f,rails).Goal==null,"B2 已安全不强拉");
                check(TickB2(10500,10.85f,rails,false).Goal==null,"B2 本剑读条消失不沿用目标");
                check(TickB2(10600,10.85f,rails).Goal==null,"B2 读条重现不复用旧轮次");
                TickB2(10700,7.48f,linked);
                check(TickB2(10800,10.85f,SwordWillObservation.Failed("scan")).Goal==null,"B2 读线失败不沿用");
                TickB2(10900,7.48f,linked);
                check(TickB2(11000,10.85f,rails,red:4784).Goal==null,"B2 南北双红不强拉");
                TickB2(11100,7.48f,linked);
                replay.Reset();
                check(TickB2(11200,10.85f,rails).Goal==null,"B2 重置清除补位");
                var swapped=SwordWillObservation.Ok([first,pivot with {Tethers=TetherScan.Ok([new(371,0,71,22)])}]);
                TickB2(11300,7.48f,linked);
                check(!South(TickB2(11400,10.85f,swapped)),"B2 转折点改追搭档不补旧位");
                // dir is the player's offset. West red (4774) needs a hit from the east, so stand west.
                foreach(var (horizontal,red,dir) in new (bool,uint,int)[]{
                    (true,4777,1),(true,4781,-1),(false,4774,-1),(false,4773,1)})
                {
                    var railFrame=new ArenaFrame([Cast(48652,horizontal?20:0,horizontal?0:-20,0,70,0x4B19,71),
                        Cast(0,0,0,0,71,0x4B1E)],[]);
                    var near=Snap(status:red) with {SwordWill=will};
                    var avoid=new ArenaPlan().Evaluate(near,railFrame,guard,_=>true);
                    check(avoid.Goal is {} pt && (horizontal?pt.Z-At().Z:pt.X-At().X)*dir is >2.95f and <3.5f,
                        "B2 四向首段垂直短拉 "+red);
                }
            }
            // 0.41.7 B5 (1st 4-way, before 46681): both slots use same fixed aim so both get identical wheel & stack 46747 puddles
            var b5Same=Test("B5",Snap(status:4775),[Cast(46673,0,0,0),Cast(46673,0,0,MathF.PI),Cast(46673,0,0,MathF.PI/2),Cast(46673,0,0,-MathF.PI/2)]);
            check(b5Same.Goal is {} b5sg && b5sg.Z<At().Z-3f,"B5 第一次四向双人同向选位，保持相同红面以便后续叠放黑水");
            // 0.41.7 B7 (2nd 4-way, after 46681): Slot 1 and Slot 2 pick complementary N/S cones so they never both seal South
            var b7Plan=new ArenaPlan();
            b7Plan.Evaluate(Snap(),new([Cast(46681)],[]),guard,_=>true);
            var b7Cones=new[]{Cast(46673,0,0,0),Cast(46673,0,0,MathF.PI),Cast(46673,0,0,MathF.PI/2),Cast(46673,0,0,-MathF.PI/2)};
            var b7Split=b7Plan.Evaluate(Snap(status:4775) with {CollectedAtMs=10400},new(b7Cones,[]),guard,_=>true);
            check(b7Split.Code=="B5" && b7Split.Goal is {} b7g && (b7g.Z-At().Z)*(-sign)>3f,"B7 第二次四向（46681 后）双人同为东西红时按槽位互补选南北面");
            // 0.41.7 B7 46683 exact 00:05:37 MCH regression: status 4783 (NEW red, only S green) + edgeFire must NOT stand on Z=-815 seam between E & W red walls
            var b7WallPlan=new ArenaPlan();
            b7WallPlan.Evaluate(Snap(),new([Cast(0,0,0,0,80,0x1EBF72)],[new(413,0x10002,80,At())]),guard,_=>true);
            var b7Walls=new[]{
                Cast(46683,20,-5,-MathF.PI/2,91),Cast(46683,-5,-20,0,92),
                Cast(46683,5,20,-MathF.PI,93),Cast(46683,-20,5,MathF.PI/2,94)};
            var b7WallRes=b7WallPlan.Evaluate(Snap(status:4783,x:-6,z:7.5f) with {CollectedAtMs=10400},new(b7Walls,[]),guard,_=>true);
            check(b7WallRes.Code=="B7" && b7WallRes.Goal is {} b7wg && b7wg.Z>At(0,10.8f).Z && b7wg.X>At(0.6f,0).X && b7wg.X<At(9.4f,0).X && b7WallPlan.FieldClear(b7wg),"B7 46683 红面剑道保留 0.8m 缓冲，禁止贴在 Z=-815 双红接缝吃易伤");
            var edge=Test("B7",Snap(x:15,z:4),[Cast(0,0,0,0,80,0x1EBF72)],[new(413,0x10002,80,At())]);
            check(edge.Goal is {} escaped && (escaped.X<At(10).X || escaped.Z<At().Z) && plan.FieldClear(escaped),"边火触发后退出矩形");
            foreach(uint cast in new uint[]{47562,47563,47564,47565})
            {
                var near=cast is 47562 or 47564;
                var b3=Test("B3",Snap(),[Cast(cast),Cast(near?46662u:46663u)]);
                check(b3.Goal is {} g && (g.DistanceTo(At())>8)==near &&
                    (cast>=47564 ? g.X==At().X : (g.X-At().X)*sign>3),"首拍内外与剑数");
                Test("B3",Snap(x:near?14:0),[Cast(near?46665u:46664u)],reset:false);
            }
            Test("B4",Snap(),[Cast(46667,0,-16)]);
            Test("B5",Snap(),[Cast(47762,-20,0,MathF.PI/2),Cast(47762,0,-20)]);
            // 0.41.1 B5: avoid sealing N+S axis on 46673 when N is already red (4780)
            var avoidSeal=Test("B5",Snap(status:4780),[Cast(46673,0,0,0),Cast(46673,0,0,MathF.PI),Cast(46673,0,0,MathF.PI/2),Cast(46673,0,0,-MathF.PI/2)]);
            check(avoidSeal.Goal is {} ng && Math.Abs(ng.X-At().X)>Math.Abs(ng.Z-At().Z),"B5 已有北红时优先选东西方向不封南北轴");
            // 0.41.1 B5: when NS axis is already sealed (4784), fall back to 1-red survival instead of standing still
            var fourWalls=new[]{Cast(47762,20,-10,-MathF.PI/2,51),Cast(47762,10,20,-MathF.PI,52),Cast(47762,-10,-20,0,53),Cast(47762,-20,10,MathF.PI/2,54),Cast(46747,0,0,0,55)};
            var b5Survive=Test("B5",Snap(status:4784),fourWalls);
            check(b5Survive.Goal is {} sg && sg.DistanceTo(At())>8.7f,"B5 南北全红时降级单红保命且避开引火圈");
            // 0.41.2 B5: prefer outer quadrant corners during 47762 so persistent puddles never clog arena center
            var swWalls=new[]{Cast(47762,20,-10,-MathF.PI/2,51),Cast(47762,-10,20,-MathF.PI,52),Cast(47762,10,-20,0,53),Cast(47762,-20,10,MathF.PI/2,54)};
            var b5Outer=Test("B5",Snap(status:4773 | 4780),swWalls); // E+N red -> SW quadrant safe (from S & W)
            check(b5Outer.Goal is {} og && Math.Abs(og.X-At().X)>=11.5f && Math.Abs(og.Z-At().Z)>=11.5f,"B5 47762 优先选象限外侧放水不堵场中");
            // 0.41.2 Sword B5 18:01:10.119 exact PLD narrow-corridor regression (two 0x1EBF73 puddles 17.37m apart)
            var b5NarrowRoute=new ArenaRoute(boss,new([
                Cast(0,-1.7f,-11.5f,0,127,0x1EBF73),Cast(0,9.7f,1.6f,0,117,0x1EBF73),
                Cast(46747,-1.8f,1.5f,0,78) with {Remaining=6.81f}],[]));
            var pldStart=At(-2.14f,0.82f);
            var pldNext=b5NarrowRoute.Next(pldStart,At(10,-12));
            check(pldNext!=null,"剑士 B5 窄缝场景 0.5m 细网格可找到绕水路径不卡死");
            // 0.41.2 Extreme sealed persistent puddles: survival brush fallback finds path instead of freezing
            var b5SealedRoute=new ArenaRoute(boss,new([
                Cast(0,-2,-10,0,127,0x1EBF73),Cast(0,8,0,0,117,0x1EBF73),
                Cast(0,-12,-14,0,128,0x1EBF73),Cast(0,16,8,0,118,0x1EBF73)],[]));
            check(b5SealedRoute.Next(At(-12,12),At(14,-14))!=null,"剑士极端持续黑水封路时允许最小暴露擦边脱困");
            // 0.41.3 Sword B6 46676 three-wave proactive positioning (18:47:03 MCH regression)
            var b6ThreeWaves=new[]{
                Cast(46676,0,-13,0,301) with {Remaining=4.6f},Cast(46676,0,0,0,302) with {Remaining=4.6f},Cast(46676,0,13,0,303) with {Remaining=4.6f},
                Cast(46676,-13,-13,0,304) with {Remaining=5.6f},Cast(46676,-13,0,0,305) with {Remaining=5.6f},Cast(46676,-13,13,0,306) with {Remaining=5.6f},
                Cast(46676,13,-13,0,307) with {Remaining=6.6f},Cast(46676,13,0,0,308) with {Remaining=6.6f},Cast(46676,13,13,0,309) with {Remaining=6.6f}};
            var b6Move=Test("B6",Snap(x:-17.68f,z:-1.24f),b6ThreeWaves);
            check(b6Move.Goal is {} b6g && b6g.X>At(8).X,"B6 三穿一黄圈不滞留第二批圆内，主动移向第三批靠首批安全边缘");
            var corner=Test("B6",Snap(),[Cast(46677)]);
            check(!corner.HoldOffense && corner.Goal==At(18*sign,-18*sign) && corner.AllowsAction(97,0),"B6 固定对角仍可瞬发");
            check(!corner.AllowsAction(16461,0) && !corner.AllowsAction(7506,0) && !corner.AllowsAction(119,1.5f),"B6 放圈不突进不读条");
            var atCorner=Snap(x:18*sign,z:-18*sign);
            for(int k=1;k<=7;k++)
            {
                var hold=Test("B6",atCorner with {CollectedAtMs=10000+500*k},[],reset:false);
                check(hold.AllowsAction(119,1.5f)==(k<=4),"B6 到角后读条，预留离角时间");
                check(!hold.HoldOffense && hold.KeepPosition && hold.Goal==corner.Goal,"B6 读条结束后仍留角，不回攻击距离");
            }
            var crosses=new[]{Cast(46671,18,-18,0,51),Cast(46671,18,-18,MathF.PI/4,52),
                Cast(46671,-18,18,0,53),Cast(46671,-18,18,MathF.PI/4,54)};
            var dodge=Test("B6",atCorner with {CollectedAtMs=13600},crosses,reset:false);
            check(!dodge.HoldOffense && dodge.AllowsAction(24,0) && !dodge.AllowsAction(119,1.5f) && dodge.Goal is {} gap && crosses.All(o=>!o.Cross(gap,4.8f)),
                "B6 八向线出现立刻离角，避开两组十字");
            var combo=crosses.Append(Cast(46680,0,0,2.31f,55)).ToArray();
            var overlap=Test("B6",Snap(x:13*sign,z:-6*sign) with {CollectedAtMs=14100},combo,require:false,reset:false);
            var final=overlap.Goal ?? At(13*sign,-6*sign);
            check(!overlap.HoldOffense && overlap.AllowsAction(24,0) && combo[^1].Along(final)<-1 && crosses.All(o=>!o.Cross(final,4.8f)),
                "B6 已安全可停留，否则必须走到半场与两组十字的共同安全点");
            var halfSnap=Snap(x:13*sign,z:-6*sign) with {CollectedAtMs=14120};
            var halfFrame=new ArenaFrame([combo[^1] with {Angle=sign>0?-MathF.PI/2:MathF.PI/2,Remaining=3.3f}],[]);
            var closeHalf=plan.Evaluate(halfSnap,halfFrame,guard,new ArenaRoute(boss,halfFrame).Safe,meleeReach:7.25f);
            check(closeHalf.Goal is {} hp && hp.DistanceTo(At())<7 && halfFrame.Actors[0].Along(hp)<-1,"B6 八向线结束立即贴回安全半场");
            var settled=plan.Evaluate(Snap(x:final.X-At().X,z:final.Z-At().Z) with {CollectedAtMs=14150},
                new([combo[^1] with {Remaining=3.4f}],[]),guard,_=>true);
            check(!settled.HoldOffense && settled.AllowsAction(119,2.5f) && !settled.AllowsAction(119,3f) &&
                !settled.AllowsAction(16461,0),"B6 安全半场可读条，不放超时技能或突进");
            var freed=plan.Evaluate(Snap() with {CollectedAtMs=14200},new ArenaFrame([],[]),guard,_=>true);
            check(!freed.HoldOffense && freed.Goal==null,"B6 结算后不再回角");
            var alt=Test("B6",Snap(),[Cast(46677),Cast(46747,18*sign,-18*sign,0,52)]);
            check(alt.Goal==At(18*sign,18*sign),"B6 原角被封只换同侧另一角");
            Test("B7",Snap(163),[]);
            var blocked=Test("B1",Snap(wire:358,status:4773,theirs:4773),[],require:false);
            check(blocked.Goal==null,"同面已红不接线");
            var mixed=Test("B3",Snap(),[Cast(47564),Cast(46662),Cast(46663)],require:false);
            check(mixed.Goal==null,"近远冲突撤回");
            var bandAt=At(4.129f,9.627f);
            var realB3=new[]{Cast(47563,4.12f,9.61f),Cast(46663,4.129f,9.627f,id:71),Cast(46664,4.129f,9.627f,id:72),
                Cast(0,-6,8.6f,id:73,oid:0x1EBF73),Cast(0,11.4f,-12.2f,id:74,oid:0x1EBF73)};
            var moved=Test("B3",Snap(x:-.2f,z:2.1f),realB3);
            check(moved.Goal is {} pos3 && pos3.DistanceTo(bandAt)<7 && pos3.DistanceTo(At(-6,8.6f))>=8.5f &&
                pos3.DistanceTo(bandAt)>3.4f,"12:01:40 B3 首领偏场且西侧被残圈覆盖仍能进内圈");
            boss=BossCatalog.Pari;
            Test("C1",Snap(),[Cast(45426),Cast(0,0,0,0,40,0x4A75,41),Cast(0,0,-15,0,41,0x4A75)]);
            // 0.41.2 C1: wait for 45433 to finish before advancing flight segment after 45431
            var c1Plan=new ArenaPlan();
            var c1Lanes=new[]{Cast(0,0,-19.9f,0,40,0x4A75,41),Cast(0,0,19.9f,0,41,0x4A75,42),Cast(0,19.9f,0,0,42,0x4A75)};
            foreach(uint id in new uint[]{45427,47026})
            {
                var from=Snap(x:0,z:0) with {Target=Snap().Target! with {Position=At(0,-19.9f)}};
                var startFlight=Cast(id,0,-19.9f,0,33) with {Remaining=9.7f};
                var approach=new ArenaPlan().Evaluate(from,new([startFlight,..c1Lanes],[]),guard,_=>true,meleeReach:7.25f);
                check(approach.Goal is {} hit && hit.DistanceTo(startFlight.Pos)<7 && hit.X<At(-2.8f).X,
                    "C1 普通与复杂长读条靠近场边安全侧近战");
                var lateFlight=new ArenaPlan().Evaluate(from,new([startFlight with {Remaining=.8f},..c1Lanes],[]),guard,_=>true,meleeReach:7.25f);
                check(lateFlight.Goal is {} avoid && avoid.DistanceTo(startFlight.Pos)>10,"C1 临近结算只躲半场");
            }
            // 13:19:17 slot one waited at (+3,-13.5) until the third helper and was hit.
            // Mirror the right-hand route for the other cast direction.
            foreach(int rideSign in new[]{1,-1})
            {
                var ride=new ArenaPlan();
                var legs=new[]{Cast(0,0,-19.9f,0,40,0x4A75,41),Cast(0,0,19.9f,0,41,0x4A75,42),
                    Cast(0,19.9f*rideSign,-19.9f,0,42,0x4A75,43),Cast(0,-19.9f*rideSign,19.9f,0,43,0x4A75)};
                ArenaDecision RideAt(int ms,float x,float z,float remaining)
                {
                    var snap=Snap(x:x*rideSign,z:z) with {CollectedAtMs=ms,Target=Snap().Target! with {Position=legs[0].Pos}};
                    var start=Cast(rideSign==1?47025u:47026u,0,-19.9f,0,33) with {Remaining=remaining};
                    var frame=new ArenaFrame([start,..legs],[]);
                    return ride.Evaluate(snap,frame,guard,new ArenaRoute(boss,frame,snap.Players[0].Position).Safe,meleeReach:7.25f);
                }
                var advance=RideAt(10000,3.8f,-3.4f,9);
                check(advance.Goal is {} ap && ap.DistanceTo(legs[0].Pos)<7.25f,"C1 三段预留时间足够仍可贴近");
                var holdRide=RideAt(10500,3,-13.5f,8);
                check(holdRide.Goal==null && !holdRide.AllowFlightDetour && holdRide.CastWindow<3,"C1 三段按预站距离限制读条");
                var stage=RideAt(11000,3,-13.5f,5);
                var dest=stage.Goal ?? At();
                float dx=(dest.X-At().X)*rideSign,dz=dest.Z-At().Z;
                check(dx>3.6f && (19.9f-2*dx-dz)/MathF.Sqrt(5)>3.6f && (dx+dz)/MathF.Sqrt(2)>3.6f &&
                    stage.CastWindow==0,"13:19:17 三段飞毯起飞前预站三重安全区");
                check(RideAt(11500,3,-12,8).Goal!=null,"C1 启程后读条抖动不折返贪输出");
            }
            var c1Snap=Snap(x:-4,z:18);
            c1Plan.Evaluate(c1Snap,new([Cast(47026,0,-19.9f,0,33),..c1Lanes],[]),guard,_=>true);
            var c1Hold=c1Plan.Evaluate(c1Snap with {CollectedAtMs=10200},new([Cast(45433,0,-19.9f,0,34) with {Remaining=.3f},..c1Lanes],[new(0,45431,33,At(0,-19.9f))]),guard,_=>true);
            check(c1Hold.Code=="C1" && c1Hold.Goal==null,"C1 45431 到达时 45433 仍在读条不提前切段跨中线");
            var c1Next=c1Plan.Evaluate(c1Snap with {CollectedAtMs=10600},new([..c1Lanes],[]),guard,_=>true);
            check(c1Next.Code=="C1" && c1Next.Goal is {} c1g && c1g.X>At().X-3f,"C1 45433 结束后立刻切换下段");
            Test("C2",Snap(9),[Cast(45428),Cast(45499,0,0)]);
            // 0.41.1 C2: real edge-positioned 45428 (east facing west) -> both slots gather pre-chain, then pull opposite ends of south safe half, and keep half through 45432
            var edgeCut=Cast(45428,19.9f,0,-MathF.PI/2,61,0x4A6E);
            var preChain=Test("C2",Snap(),[Cast(45199,19.9f,19.9f),edgeCut]);
            check(preChain.Goal is {} pc && pc.Z>At().Z+2f && Math.Abs(pc.X-At().X)<4f,"C2 出链前双人靠安全半场中线集合不提前拉开");
            var pullReal=Test("C2",Snap(9),[edgeCut,Cast(45499,-5,-5,0,62),Cast(45499,5,15,0,63)],reset:false);
            check(pullReal.Goal is {} pr && pr.Z>At().Z+2f && (pr.X-At().X)*(-sign)>6f,"C2 出链后一二号沿安全南半场东西两端同时反向拉断");
            var keep45432=Test("C2",Snap(9),[Cast(45432,19.9f,0,-MathF.PI/2,64),Cast(45499,-5,-5,0,62),Cast(45499,5,15,0,63)],reset:false);
            check(keep45432.Goal is {} pk && pk.Z>At().Z+2f,"C2 45428 转 45432 后保持安全半场不丢点");
            Test("C3",Snap(),[Cast(45461)],[new(34,624,33,At())]);
            // 0.41.6 C3: 45461/45462 yellow strip runs East-West along Z=enemy.Z (perpendicular to Angle=PI), dodge before arrow and block route across it
            var lineStart=Snap(wire:84,x:-8,z:-6);
            var lineFrame=new ArenaFrame([Cast(45462,0,0,MathF.PI,33) with {Remaining=13}],[new(34,625,33,At())]);
            var closer=new ArenaPlan().Evaluate(lineStart,lineFrame,guard,_=>true,meleeReach:7.25f);
            check(closer.DirectOnly && closer.Goal is {} midPos && midPos.DistanceTo(At())<7 && midPos.Z<At(0,-3).Z,"C3 接线开场避开线段贴近首领");
            var localLine=lineStart with {Target=lineStart.Target! with {TetherScan=TetherScan.Ok([new(84,0,33,11)])}};
            var stay=new ArenaPlan().Evaluate(localLine,lineFrame,guard,_=>true,meleeReach:7.25f);
            check(stay.Goal is {} h && h.DistanceTo(At())<7 && h.DistanceTo(At(-5.32f,-3.99f))<.1f,"C3 持线沿原方向靠近不甩线");
            var c3Yellow=Test("C3",Snap(x:-10,z:-1.35f),[Cast(45462,0,0,MathF.PI,33) with {Remaining=15f}]);
            check(c3Yellow.Goal is {} yg && Math.Abs(yg.Z-At().Z)>=2.8f,"C3 四连刀前等箭头期间立即让出东西向小黄条");
            var c3StripRoute=new ArenaRoute(boss,new([Cast(45462,0,0,MathF.PI,33) with {Remaining=.5f}],[]));
            check(!c3StripRoute.Safe(At(-10,-1.35f)),"C3 东西向小黄条纳入 ArenaRoute 危险区");
            check(c3StripRoute.Next(At(-6,-8),At(-6,8))==null,"C3 小黄条临近结算时不横穿");
            // 0.41.6 C3: during ~2.4s both-3619 overlap after a slash, holder moves deep into new safe half and next interceptor pre-positions near midpoint, then intercepts early (<0.25s left)
            var c3BothBase=Snap(wire:84,status:3619,theirs:3619,x:-6,z:6);
            var c3BothSnap=c3BothBase with {Players=[c3BothBase.Players[0] with {Statuses=[new(3619,0,1.8f)]},
                c3BothBase.Players[1] with {Position=At(12,-10),Statuses=[new(3619,0,6.5f)]}]};
            var c3Pre=Test("C3",c3BothSnap,[Cast(45462,0,0,MathF.PI,33) with {Remaining=10f}],[new(34,625,33,At())]);
            check(c3Pre.Goal is {} c3pg && c3pg.Z<At().Z-3.0f && c3pg.DistanceTo(At(6,-5))<6.5f,"C3 双人同持暗抗期间接棒人立即过新安全半场贴线预站位");
            var c3EarlySnap=c3BothBase with {Players=[c3BothBase.Players[0] with {Position=At(4,-7),Statuses=[new(3619,0,0.18f)]},
                c3BothBase.Players[1] with {Position=At(12,-10),Statuses=[new(3619,0,4.8f)]}]};
            var c3Early=Test("C3",c3EarlySnap,[Cast(45462,0,0,MathF.PI,33) with {Remaining=10f}],[new(34,625,33,At())]);
            check(c3Early.Goal is {} c3eg && c3eg.Z<At().Z-3.0f && c3Early.Text.Contains("截线"),"C3 自身暗抗剩余不足 0.25s 时提前踩线拦截");
            // 0.41.2 C3: if tether holder has not crossed to new safe half yet, interceptor still moves into new safe half
            var c3HalfFallback=Test("C3",Snap(wire:84,theirs:3619,x:-10,z:3) with {Players=[Snap(x:-10,z:3).Players[0],
                Snap(theirs:3619).Players[1] with {Position=At(14,2)}]},[Cast(45462,0,0,MathF.PI,33)],[new(34,625,33,At())]);
            check(c3HalfFallback.Goal is {} hf && hf.Z<At().Z-1.3f,"C3 搭档尚未过半场时先回安全半场不卡未找到可用落点");
            // 0.41.1 C3: real dark tether hit 45473 keeps slash/hit sync across 3rd slash
            var c3Sync=new ArenaPlan();
            var c3Snap=Snap(wire:84,theirs:3619) with {Players=[Snap().Players[0],Snap(theirs:3619).Players[1] with {Position=At(8,-10)}]};
            c3Sync.Evaluate(c3Snap,new([Cast(45462)],[new(34,624,33,At()),new(34,625,33,At()),new(34,624,33,At()),new(34,625,33,At())]),guard,_=>true);
            c3Sync.Evaluate(c3Snap with {CollectedAtMs=10400},new([],[new(0,45465,33,At()),new(0,45473,93,At())]),guard,_=>true);
            var afterTwo=c3Sync.Evaluate(c3Snap with {CollectedAtMs=10800},new([],[new(0,45465,33,At()),new(0,45473,93,At())]),guard,_=>true);
            check(afterTwo.Code=="C3" && !afterTwo.Text.Contains("同步"),"C3 实机 45473 命中计数同步不锁死");
            // 0.41.3 C3 dark tether yielding holder steps deep into safe half so Boss->Holder midpoint is interceptable
            var c3yBase=Snap(status:3619,x:14,z:-1.55f);
            var c3ySnap=c3yBase with {Target=c3yBase.Target! with {TetherScan=TetherScan.Ok([new(84,0,33,11)])},
                Players=[c3yBase.Players[0],c3yBase.Players[1] with {Position=At(8,-2)}]};
            var c3Yield=Test("C3",c3ySnap,[Cast(45462,0,0,MathF.PI,33)],[new(34,625,33,At())]);
            check(c3Yield.Goal is {} cyg && cyg.Z<At().Z-4.5f,"C3 持线让线人深入安全半场（>4.5m）保证截线中段落在安全半场内");
            var c3=Test("C3",Snap(wire:84,theirs:3619) with {Players=[Snap().Players[0],
                Snap(theirs:3619).Players[1] with {Position=At(8,-10)}]},[Cast(45461)],[new(34,624,33,At())]);
            check(c3.Goal?.Z<At().Z,"持暗抗的搭档让线，本机在安全半场截线");
            var gems=new[]{Cast(47397,-15,-5),Cast(47397,5,5),Cast(47397,-15,15)};
            var c4=Test("C4",Snap(status:4615,theirs:4615),gems);
            check(c4.Goal==At(sign>0?15:-5,-15),"双孤独");
            check(Test("C4",Snap(status:4616),gems).Goal==At(15,-15),"单陪伴同格");
            Test("C5",Snap(),[Cast(46946,0,20,0,70),Cast(46947,20,0,0,71),
                Cast(0,0,20,0,40,0x4A75,41),Cast(0,0,-20,0,41,0x4A75),Cast(0,20,0,0,42,0x4A75,43),Cast(0,-20,0,0,43,0x4A75),Cast(45043)]);
            var setup5=new ArenaPlan().Evaluate(Snap(x:11),new([Cast(47024) with {Remaining=3.7f}],[]),guard,_=>true,meleeReach:7.25f);
            check(setup5.Goal is {} c5near && c5near.DistanceTo(At())<7,"C5 分身出现前先贴近首领");
            var carpet=new ArenaPlan();
            var mounts=new[]{Cast(0,0,20,0,40,0x4A75,41),Cast(0,0,-20,0,41,0x4A75),
                Cast(0,20,0,0,42,0x4A75,43),Cast(0,-20,0,0,43,0x4A75)};
            var rider1=Cast(46946,0,20,0,70);
            var rider2=Cast(46947,20,0,0,71);
            ArenaDecision Carpet(int ms,params SceneActor[] actors)=>carpet.Evaluate(Snap() with {CollectedAtMs=ms},
                new([..mounts,..actors],[]),guard,_=>true);
            var wait=Carpet(10000,rider1 with {Remaining=9},rider2 with {Remaining=9});
            check(wait.Goal==null && wait.CastWindow>1 && wait.AllowsAction(97,0),"C5 读条时间足够先输出");
            var go=Carpet(10500,rider1,rider2,Cast(45043));
            check(go.Goal!=null && go.CastWindow==0,"C5 接近结算及时走位");
            for(int i=1;i<=8;i++) Carpet(10500+500*i,rider1 with {Cast=0},rider2 with {Cast=0},Cast(45043));
            var ret1=Cast(47020,0,-20,0,80);
            var ret2=Cast(47021,-20,0,0,81);
            var cross5=Carpet(14900,ret1,ret2,Cast(45043) with {Remaining=.09f});
            check(cross5.Goal==go.Goal,"C5 十字未结算不提前穿越");
            var back5=Carpet(15000,ret1,ret2);
            check(back5.Code=="C5" && back5.Goal!=null && back5.Goal!=go.Goal,"11:56:38 C5 返程超过旧计时仍然换侧");
            check(Carpet(15500,ret1).Code=="C5" && Carpet(16000).Code=="C5","C5 一条读条结束或短暂丢帧不能回位");
            for(int i=1;i<=3;i++) Carpet(16000+500*i);
            check(Carpet(18000).Code=="","C5 最后一条返程结束后交还回位");
            Test("C6",Snap(),[Cast(45526,0,-12)]);
            // 0.41.2 C6 17:56:11.971 exact regression: never walk from outside into 1.22s 45487 fireball
            var c6Route=new ArenaRoute(boss,new([
                Cast(45526,11.7f,-14f,0,11) with {Remaining=3.68f},
                Cast(45487,15f,-5f,0,33) with {Remaining=1.22f},
                Cast(45487,5f,-5f,0,34) with {Remaining=1.22f},
                Cast(45526,0f,-15.6f,0,25) with {Remaining=1.60f}],[]));
            check(c6Route.Next(At(11.72f,-14.04f),At(14f,4f))==null,"C6 禁止从圈外直穿 1.22s 后爆炸的 45487 火球");
            var c6After=new ArenaRoute(boss,new([Cast(45526,11.7f,-14f,0,11) with {Remaining=2.2f}],[]));
            check(c6After.Next(At(11.72f,-14.04f),At(14f,4f))!=null,"C6 火球炸完后立刻穿出脚下 45526");
            Test("C6",Snap(),[Cast(45483)],require:false);
            var stack=Test("C6",Snap(x:14),[],[new(34,318,22,At(10))],reset:false);
            check(stack.Goal==At(),"分摊两端同点");
            Test("C6",Snap(),[Cast(45483)],require:false);
            var noStack=Test("C6",Snap(x:14),[],[new(34,342,22,At(10))],require:false,reset:false);
            check(noStack.Goal==null,"非分摊标记不能触发集合");
            var dead=Snap() with { Party=Snap().Party with { Ready=false } };
            check(plan.Evaluate(dead,new([Cast(45526)],[]),guard,_=>true).Goal==null,"倒地撤销");
            var path=new ArenaRoute(boss,new([Cast(0,0,0,0,99,0x1EBF73)],[]));
            check(path.Next(At(-14),At(14)) is {} next && next!=At(14) && path.Safe(next),"绕开整块残火");
            check(path.Next(At(-14),At())==null && path.Next(At(),At(15))!=null,"禁止入火，允许出火");
            check(path.Next(At(0),At(25))==null,"拒绝越界");
        }
        check(codes.Count==20,"20 组机制至少各一次生成可走终点");
    }
}
