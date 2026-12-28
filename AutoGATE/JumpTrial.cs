using System.Numerics;
using System.Text;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private readonly MotionHistory motion = new();
    private readonly Dictionary<uint, Pace> paceIds = new();
    private TakeoffPlan? plan;
    private Vector3? target;
    private double started, sentAt, stillSince;
    private Vector3 sentPosition;
    private bool movementReleased, sawJumpFlag;
    private float crestRise;
    private bool shortClean;
    private bool suspectCollision;
    private float expectedError, referenceError, commandRun, commandDt, measuredAccel;
    private string learning = "";
    private bool pendingTrial, selecting, drawPrediction = true;
    private float lead = 1, forwardDistance = 7;
    private Arc? frozen;
    private double liftTime;
    private float liftY;
    private string trialMessage = "", predictionResult = "";
    private Pace currentPace;
    private int trialId;

    private void InitPaces()
    {
        if (paceIds.Count != 0) return;
        foreach (var row in Data.GetExcelSheet<Lumina.Excel.Sheets.Status>())
        {
            var name = row.Name.ToString();
            if (name is "冲刺" or "疾跑" or "Sprint") paceIds[row.RowId] = Pace.Sprint;
            if (name is "慢跑" or "Jog") paceIds[row.RowId] = Pace.Jog;
        }
        paceIds[50] = Pace.Sprint;
    }

    private Pace ReadPace()
    {
        var pace = Pace.Normal;
        foreach (var statusEffect in Objects.LocalPlayer!.StatusList)
        {
            if (!paceIds.TryGetValue(statusEffect.StatusId, out var value)) continue;
            if (value == Pace.Sprint) return value;
            pace = value;
        }
        return pace;
    }

    private Vector3? ledgeGoal,manualRunup;
    private double runupStart;
    private bool prepareRequested,settling;
    private bool TrialBusy=>sprintDeadline>0 || plan!=null || pendingTrial || ledgeGoal!=null || manualRunup!=null;

    private void PrepareRunup(JumpFrame f,Vector3 goal)
    {
        var from=f.Position;
        if(!Ballistics.CanPrepare(from,goal) || !IsGrounded(from) || !BodyClear(goal) ||
            !Ground(goal,out _,.25f,.52f,.18f))
        {RejectTrial("起点或目标不适合后退助跑");return;}
        var away=Vector3.Normalize(Ballistics.Flat(from-goal));
        var side=Vector3.Cross(away,Vector3.UnitY)*.18f;
        foreach(float d in JumpGeometry.RetreatDistances(false,true))
        {
            if(!WalkSurface(from,from+away*d,out var back) || Math.Abs(back.Y-from.Y)>.28f ||
               JumpRecorder.Horizontal(back,goal)<1.24f || !Ground(back+away*.25f,out _,.25f,.52f,.22f) ||
               !WalkSurface(from+side,back+side,out var left) || !WalkSurface(from-side,back-side,out var right) ||
               Math.Abs(left.Y-right.Y)>.24f || !Runway(back,goal,currentPace.Top(),out var lift,FitRun(back,goal,currentPace.Top()),motion.FrameTime(),lead) ||
               !ClearArc(lift,goal) || goal.Y-lift.Y< -2.5f && !ClearDrop(lift,goal))continue;
            var error=travel.BeginTrial(back,manualPlatform);
            if(error!=""){RejectTrial(error);return;}
            manualRunup=back;runupStart=f.Time;settling=false;
            trace.Event("TRIAL_BACKUP",$"zone={captureZone} from={from:F3} back={back:F3} goal={goal:F3}");
            trialMessage="正在后退，站稳后将重新检查起跳条件";
            return;
        }
        RejectTrial("身后没有足够的连续地面，请手动调整位置");
    }

    private double ledgeUntil;
    private bool ledgeWalking;

    private static bool FindLedge(Vector3 from,Vector3 goal,float speed,out Vector3 edge,out Vector3 launch)
    {
        edge=launch=default;
        var axis=Vector3.Normalize(Ballistics.Flat(from-goal));
        var side=new Vector3(-axis.Z,0,axis.X);
        bool joint=JumpRecorder.Horizontal(from,goal) is >=1.58f and <=5f &&
            goal.Y-from.Y<=Ballistics.DirectRise;
        for(int ring=1;ring<=(joint?6:9);ring++)
        for(int i=0;i<12;i++)
        {
            float angle=i*MathF.PI/6;
            var p=goal+(axis*MathF.Cos(angle)+side*MathF.Sin(angle))*(ring*.2f);
            if(!FootRay(p+Vector3.UnitY*.25f,-Vector3.UnitY,out var h,1.08f))continue;
            var g=h.Point;
            if(joint && (!JumpGeometry.StableLanding(g,goal,.26f,SupportedLanding) || !SlopeWalk(g,goal)))continue;
            if(!BodyClear(g) || g.Y>goal.Y+.03f || Ballistics.Validate(from,g)!="" ||
               !Runway(from,g,speed,out launch) || !ProbeWalk(g,goal,out var floor) ||
               Math.Abs(floor.Y-goal.Y)>.15f || !ClearArc(launch,g))continue;
            if(!Ground(g+side*.13f,out _,.2f,.42f,.2f) || !Ground(g-side*.13f,out _,.2f,.42f,.2f))continue;
            edge=g;
            return true;
        }
        return false;
    }

    private void CancelTrial(string reason)
    {
        slopePlan=null;slopeAlign=false;
        if(!TrialBusy)return;
        pendingTrial=prepareRequested=settling=false;manualRunup=null;sprintDeadline=0;
        if(ledgeGoal is {} original)target=original;
        ledgeGoal=null;
        ledgeWalking=false;
        plan = null;
        trialMessage = reason;
        trace.Event("TRIAL_END", $"id={trialId} {reason}");
        try { travel.Stop(); }
        catch (Exception ex) { trace.Failure("Trial.Stop", ex); Log.Error(ex, "试跳导航停止失败"); }
    }

    private void ResetMotion()
    {
        ClearCourse();
        CancelTrial("采集结束或地图切换");
        motion.Reset();
        target = null;
        frozen = null;
        stillSince = 0;
        currentPace = Pace.Unknown;
        EndPick("reset");
    }

    private static string TrialBlock() =>
        Objects.LocalPlayer == null || Objects.LocalPlayer.IsDead ? "角色不可用" :
        Queued(allowInContent: true) || Addon("ContentsFinderConfirm") != null ? "正在排队或等待确认" :
        Conditions[ConditionFlag.InCombat] ? "战斗中" :
        Conditions[ConditionFlag.Mounted] || Conditions[ConditionFlag.InFlight] ? "骑乘或飞行中" :
        Conditions[ConditionFlag.Casting] ? "正在咏唱" :
        Conditions[ConditionFlag.Occupied] || Busy() ? "角色忙碌、对话或切图中" : "";

    private void RejectTrial(string why)
    {
        pendingTrial=prepareRequested=false;
        trialMessage = "未开始试跳 · " + why;
        trace.Event("TRIAL_BLOCK", trialMessage);
        Chat.Print("[AutoGATE] " + trialMessage);
    }

    private void RequestTrial(string source)
    {
        if (!capturing) { Chat.Print("[AutoGATE] 请先 /agate jump 并设定目标"); return; }
        trace.Event("TRIAL_REQUEST", $"source={source} zone={captureZone} target={target:F3} selecting={selecting} queue={QueueState()}");
        if (TrialBusy) { Chat.Print("[AutoGATE] 已有试跳请求"); return; }
        if (!visible) { RejectTrial("请先 /agate 打开采集面板"); return; }
        if (selecting) { RejectTrial("请先确认或取消鼠标选点"); return; }
        if (target == null) { RejectTrial("请先设置目标"); return; }
        pendingTrial = true;
        prepareRequested=source=="backup";
        trialMessage = "正在检查试跳条件";
    }

    private void BeginTrial(JumpFrame f,SlopePlan? slope=null,bool aligned=false)
    {
        pendingTrial = false;
        if (target is not { } to || !motion.Ready) { RejectTrial("目标或运动数据未就绪"); return; }
        if (recorder.InAir || f.Flags != 0) { RejectTrial($"尚未落地 flags={f.Flags}"); return; }
        if (stillSince == 0 || f.Time - stillSince < (leapRunning ? (birdSite!=null?BirdSettle:.13) : .25)) { RejectTrial("请松开方向键并静止半秒"); return; }
        var blocked = TrialBlock();
        if (blocked != "") { RejectTrial(blocked); return; }
        if(prepareRequested && !leapRunning)
        {
            prepareRequested=false;
            if(Ballistics.Validate(f.Position,to)!="" ||
                !FlightFits(f.Position,to,currentPace.Top(),out _,out _))
            {PrepareRunup(f,to);return;}
        }
        if(!leapRunning && JointApproach(f,ref to,aligned))return;
        var requested=to;
        var why = leapRunning ? Ballistics.Validate(f.Position,to) : Ballistics.ValidateTarget(f.Position,to);
        if (why.Length > 0) { RejectTrial(why); return; }
        if(!leapRunning && (!Ground(to,out var supportedTarget,.3f,.61f,.25f) || !BodyClear(supportedTarget)))
        { RejectTrial("目标与实际地面不符或头顶空间不足");return; }
        if(!leapRunning && SlopeAt(f.Position,to))
        {
            slope=SearchSlope(f.Position,to,!aligned,f.Time);
            if(slope is {} p && JumpRecorder.Horizontal(f.Position,p.Start)>.06f)
            {
                AlignManual(f,p.Start);
                return;
            }
            if(slope==null && !aligned && AngleStart(f.Position,to,currentPace.Top(),f.Time,out var sideStart))
            {AlignManual(f,sideStart);return;}
            if(slope==null && currentPace!=Pace.Sprint &&
               (SearchSlope(f.Position,to,!aligned,f.Time,Pace.Sprint.Top())!=null ||
                !aligned && AngleStart(f.Position,to,Pace.Sprint.Top(),f.Time,out _)) && ManualSprint(f,aligned))return;
            if(slope==null && to.Y-f.Position.Y<=Ballistics.DirectRise)
            {RejectTrial("斜坡上未找到同时满足跳距、支撑和净空的起跳点");return;}
        }
        var launch=slope?.Lift ?? f.Position;
        string obstruction="clear";
        bool clear=slope!=null || FlightFits(f.Position,to,currentPace.Top(),out launch,out obstruction);
        if(!clear)
        {
            trace.Event("TRIAL_GEOMETRY",$"zone={captureZone} from={f.Position:F3} goal={requested:F3} dy={requested.Y-f.Position.Y:F4} pace={currentPace} blocked={obstruction} launch={launch:F3}");
            if(leapRunning){RejectTrial("路线起跳复核未通过");return;}
            bool sprintFits=currentPace!=Pace.Sprint &&
                FlightFits(f.Position,to,Pace.Sprint.Top(),out _,out _);
            if(obstruction=="runway" && sprintFits && ManualSprint(f,aligned))return;
            if(!aligned && AngleStart(f.Position,to,currentPace.Top(),f.Time,out var alternative))
            {AlignManual(f,alternative);return;}
            if(!aligned && currentPace!=Pace.Sprint && !sprintFits)
                sprintFits=AngleStart(f.Position,to,Pace.Sprint.Top(),f.Time,out _);
            if(JumpGeometry.NeedSprint(currentPace,clear,sprintFits) && ManualSprint(f,aligned))return;
            if(requested.Y-f.Position.Y<1.3f ||
               !FindLedge(f.Position,requested,currentPace.Top(),out to,out launch))
            {
                RejectTrial(sprintFits ? "疾跑当前不可用，冷却后可重试" :
                    requested.Y-f.Position.Y>Ballistics.DirectRise ? "目标过高，未找到可达边缘" :
                    obstruction=="runway" ? "助跑空间不足，未找到可达角度" : "起跳轨迹受阻，未找到可达角度");
                return;
            }
            trace.Event("TRIAL_LEDGE",$"requested={requested:F3} landing={to:F3} launch={launch:F3}");
        }
        trace.Event("TRIAL_REACH",$"mode={currentPace} run={JumpRecorder.Horizontal(f.Position,launch):F3} launch={launch:F3} air={JumpRecorder.Horizontal(launch,to):F3} flight={Ballistics.Duration(to.Y-launch.Y):F3}");
        var actions = ActionManager.Instance();
        if (actions == null) { RejectTrial("动作管理器未就绪"); return; }
        if (actions->ActionQueued) { RejectTrial("有动作正在排队"); return; }
        if (actions->AnimationLock > 0) { RejectTrial($"动作锁剩余 {actions->AnimationLock:F2} 秒"); return; }
        var code = actions->GetActionStatus(ActionType.GeneralAction, 2);
        if (code != 0) { RejectTrial($"跳跃不可用，状态码 {code}"); return; }

        var fit = slope!=null ? null : ShortJump.Fit(cfg.JumpSamples,currentPace,JumpRecorder.Horizontal(f.Position,to),to.Y-f.Position.Y,motion.FrameTime(),useDefaults:true);
        slopePlan=slope;
        plan = new TakeoffPlan(f.Position, to, currentPace, lead, fit);
        shortClean = fit.HasValue && lead == 1;
        learning = "";
        started = f.Time;
        sentAt = 0;
        trialId++;
        if (fit is {} model)
            trace.Event("SHORT_PLAN", $"id={trialId} key={model.Key} distance={plan.Distance:F3} count={model.Count} bias={model.Bias:F3} accel={model.Accel:F2} lagMs={model.Lag*1000:F1} effectiveMs={model.EffectiveLag*1000:F1} margin={model.Margin(motion.Latest.Dt):F3} learn={shortClean}");
        trace.Event("TRIAL_START", $"id={trialId} origin={f.Position:F3} target={to:F3} mode={currentPace} lead={lead:F2}");
        // Direct horizontal movement only. The player selects an unobstructed approach.
        var end = new Vector3(to.X, f.Position.Y, to.Z);
        var nav = travel.BeginTrial(end,manualPlatform);
        if (nav != "") { slopePlan=null;plan = null; RejectTrial(nav); return; }
        if(to!=requested){ledgeGoal=requested;target=to;}
        trialMessage = "助跑中";
        predictionResult = "";
    }

    private void TickTrial(JumpFrame f, bool continuous)
    {
        if(sprintDeadline>0)
        {
            if(!continuous || !visible || leapRunning || f.Time>=sprintDeadline || f.Flags!=0 || recorder.InAir ||
               Vector3.Distance(f.Position,sprintOrigin)>.15f || TrialBlock()!="")
            {CancelTrial("疾跑等待中断或超时");return;}
            var actionsNow=ActionManager.Instance();
            if(currentPace==Pace.Sprint && stillSince>0 && f.Time-stillSince>=.25 &&
               actionsNow!=null && !actionsNow->ActionQueued && actionsNow->AnimationLock<=0 &&
               actionsNow->GetActionStatus(ActionType.GeneralAction,2)==0)
            {
                sprintDeadline=0;
                BeginTrial(f,aligned:sprintAligned);
            }
            return;
        }
        if(manualRunup is {} back)
        {
            var backTime=f.Time-runupStart;
            float gap=Vector3.Distance(f.Position,back);
            float arrive=slopeAlign ? .105f : .04f;
            if(!continuous || !visible || leapRunning || recorder.InAir || f.Flags!=0 ||
               backTime>2.5 || TrialBlock()!="" || !IsGrounded(f.Position) || gap>(slopeAlign?2.8f:2f) ||
               settling && gap>.35f || !settling && gap>arrive && !(slopeAlign && gap<.24f) && backTime>.25 && !travel.OnTrialRoute())
            {CancelTrial("后退中断，未起跳");return;}
            if(!settling && (gap<=arrive || slopeAlign && gap<.24f && backTime>.25 && !travel.OnTrialRoute()))
            {travel.Stop();settling=true;stillSince=0;return;}
            if(settling && stillSince>0 && f.Time-stillSince>=.27)
            {manualRunup=null;settling=slopeAlign=false;BeginTrial(f,aligned:true);}
            return;
        }
        if(plan==null && ledgeGoal is {} goal)
        {
            var d=JumpRecorder.Horizontal(f.Position,goal);
            if(!continuous || !visible || leapRunning || f.Flags!=0 || recorder.InAir || f.Time>ledgeUntil ||
               d>2.4f || TrialBlock()!="" || !WalkSurface(f.Position,goal,out var floor) || Math.Abs(floor.Y-goal.Y)>.15f)
            {CancelTrial("高台步行中止");return;}
            if(d<.2f){CancelTrial("已到高台目标附近");return;}
            if(ledgeWalking && !travel.OnTrialRoute() && f.Time>ledgeUntil-1.25)
            {CancelTrial("高台步行已中断");return;}
            if(!ledgeWalking)
            {
                if(travel.BeginTrial(goal,manualPlatform)!=""){CancelTrial("高台步行启动失败");return;}
                ledgeWalking=true;
            }
            return;
        }
        if (pendingTrial)
        {
            if (visible && continuous) BeginTrial(f);
            else RejectTrial(!visible ? "采集窗口已关闭" : "帧采样中断，请重试");
            return;
        }
        if (plan == null) return;
        var dt = motion.Latest.Dt;
        var elapsed = f.Time - started;
        if (!continuous || dt > .08f || (!visible && !leapRunning))
        { CancelTrial("窗口关闭或采样中断"); return; }
        var blocked = TrialBlock();
        if (blocked != "") { CancelTrial(blocked); return; }
        if (sentAt > 0)
        {
            var delay = f.Time - sentAt;
            var rise = f.Position.Y - sentPosition.Y;
            var grounded = IsGrounded(f.Position);
            var airRise = recorder.InAir ? Math.Max(0, f.Position.Y - liftY) : 0;
            if (!sawJumpFlag && f.Flags != 0)
            {
                sawJumpFlag = true;
                trace.Event("TRIAL_FLAG", $"id={trialId} ms={delay*1000:F1} rise={rise:F3} grounded={grounded} pos={f.Position:F3}");
            }
            if (!movementReleased && (crestRise<=0 || airRise>=crestRise || delay>=.4) && TakeoffPlan.ReleaseMovement(recorder.InAir, grounded, airRise, delay))
            {
                var route = travel.OnTrialRoute();
                shortClean &= route && recorder.InAir && airRise >= .15f;
                travel.Stop();
                movementReleased = true;
                trace.Event("TRIAL_RELEASE", $"id={trialId} ms={delay*1000:F1} route={route} air={recorder.InAir} grounded={grounded} rise={rise:F3} airRise={airRise:F3} distance={JumpRecorder.Horizontal(sentPosition,f.Position):F3} speed={Ballistics.Flat(motion.Recent(.04f)).Length():F3}");
            }
            if (f.Time-sentAt > .6 && !recorder.InAir)
                CancelTrial("起跳后未确认落地");
            else if (f.Time-sentAt > 3) CancelTrial("腾空超时");
            return;
        }
        if (recorder.InAir || f.Flags != 0 || currentPace != plan.Mode)
        { CancelTrial("提前离地或移速状态改变"); return; }
        if (!travel.OnTrialRoute())
        {
            if (elapsed > .12) CancelTrial("助跑路线已中断");
            return;
        }

        var v = motion.ApproachVelocity();
        var supported=IsGrounded(f.Position);
        var rawSpeed=Vector3.Dot(v,plan.Direction);
        if(supported && dt<=.025f && rawSpeed>plan.Mode.Top()+.7f && rawSpeed<=plan.Mode.Top()*1.4f &&
           motion.ConfirmCruise(plan.Direction,plan.Mode,out var meanSpeed))
        {
            trace.Event("TRIAL_SPEED_CHECK",$"id={trialId} raw={rawSpeed:F3} mean65={meanSpeed:F3} dt={dt:F4}");
            // Preserve lateral motion and reject persistent overspeed via the independent window.
            v-=plan.Direction*(rawSpeed-Math.Min(meanSpeed,plan.Mode.Top()));
        }
        var horizon=plan.Short is {} timing ? timing.Lag+dt*(lead-1) : TakeoffPlan.Windup + dt*lead;
        var speed=Math.Clamp(Vector3.Dot(v,plan.Direction),0,plan.Mode.Top());
        var ahead=Math.Min(plan.Mode.Top()*horizon,speed*horizon+.5f*(plan.Short?.Accel??30)*horizon*horizon);
        float? liftHeight=null;
        if(slopePlan==null && supported && ahead>.025f &&
           FootRay(f.Position+plan.Direction*ahead+Vector3.UnitY*.25f,-Vector3.UnitY,out var hit,1.05f) &&
           Ballistics.SupportedDescent(f.Position.Y,hit.Point.Y,ahead))
        {
            liftHeight=hit.Point.Y;
            shortClean=false;
            trace.State("TRIAL_SLOPE",$"id={trialId}",1,$" pos={f.Position:F3} ahead={ahead:F3} liftY={liftHeight:F3} dy={plan.Goal.Y-liftHeight:F3}");
        }
        Decision result;
        if(slopePlan is {} slope)
        {
            if(!supported || elapsed>2.6 || elapsed>.6 && speed<.2f)
            {CancelTrial("斜坡失去支撑或助跑超时");return;}
            result=slope.Timing(f.Position,v,currentPace.Top(),dt,lead,SlopeFloor,out var predicted);
            liftHeight=predicted.Y;
            if(result.Step==TrialStep.Jump)
            {
                trace.Event("SLOPE_CHECK",$"id={trialId} planned={slope.Lift:F3} predicted={predicted:F3} error={result.PredictedError:F3} next={result.NextError:F3}");
                if(!SlopeWalk(f.Position,predicted) || !SlopeClear(predicted,plan.Goal) ||
                   birdSite!=null && birdHazards.Any(b=>Bird.JumpThreat(f.Position,predicted,slope.Goal,b,f.Time,currentPace.Top())))
                {CancelTrial("斜坡起跳前复核未通过");return;}
            }
        }
        else result=plan.Evaluate(f.Position, v, motion.Latest.Accel, dt, elapsed,supported,liftHeight);
        if(result.Reason=="短跳等待下一帧")
            trace.Event("SHORT_HOLD",$"id={trialId} ms={elapsed*1000:F1} predicted={result.PredictedError:F3} next={result.NextError:F3}");
        if (result.Reason == "复核速度尖峰")
            trace.Event("TRIAL_SPIKE", $"id={trialId} speed={v.Length():F3} dt={dt:F4} mode={currentPace}");
        if (result.Step != TrialStep.Wait)
            trace.Event("TRIAL_DECISION", $"id={trialId} step={result.Step} pos={f.Position:F3} grounded={supported} liftY={liftHeight??f.Position.Y:F3} v={v.Length():F3} dt={dt:F4} accel={motion.Latest.Accel:F2} projectedError={result.PredictedError:F3}");
        if (result.Step == TrialStep.Cancel) { CancelTrial(result.Reason); return; }
        if (result.Step != TrialStep.Jump) return;
        crestRise=0;
        if(slopePlan==null)
        {
            var predictedLift=f.Position+plan.Direction*ahead;
            predictedLift.Y=liftHeight??f.Position.Y;
            if(!SweepArc(predictedLift,plan.Goal,out var hitPart))
            {
                trace.Event("TRIAL_SWEEP_BLOCK",$"id={trialId} part={hitPart} lift={predictedLift:F3} goal={plan.Goal:F3}");
                CancelTrial("实际离地轨迹受阻，停止起跳");return;
            }
            if(hitPart=="crest")
            {
                shortClean=false;crestRise=plan.Goal.Y-predictedLift.Y+.08f;
                trace.Event("TRIAL_CREST",$"rise={crestRise:F2} goal={plan.Goal:F2}");
            }
        }
        var actions = ActionManager.Instance();
        if (actions == null || actions->ActionQueued || actions->AnimationLock > 0 ||
            actions->GetActionStatus(ActionType.GeneralAction,2) != 0)
        { CancelTrial("起跳动作不可用"); return; }
        sentAt = f.Time;
        expectedError = result.PredictedError;
        if (plan.Short != null)
        {
            referenceError = result.ReferenceError;
            commandRun = plan.Distance-Vector3.Dot(plan.Goal-f.Position,plan.Direction);
            commandDt = dt;
            measuredAccel = motion.RunAcceleration(started,commandRun);
            trace.Event("SHORT_SEND", $"id={trialId} run={commandRun:F4} ms={elapsed*1000:F1} predicted={expectedError:F3} next={result.NextError:F3} reference={referenceError:F3} accel={measuredAccel:F2}");
        }
        sentPosition = f.Position;
        movementReleased = sawJumpFlag = false;
        var sent = actions->UseAction(ActionType.GeneralAction,2);
        trace.Event("TRIAL_JUMP", $"id={trialId} sent={sent} speed={v.Length():F3} pos={f.Position:F3} delta={result.PredictedError:F3} elapsed={elapsed:F3}");
        if (!sent) CancelTrial("起跳请求失败");
        else trialMessage = "已发送起跳，等待落地";
    }

    private void RecordMotion(JumpFrame f, bool wasAir, Flight? landed, CalibrationSample? row)
    {
        var pace = ReadPace();
        if (pace != currentPace)
        {
            trace.Event("PACE", $"old={currentPace} new={pace} zone={captureZone}");
            currentPace = pace;
        }
        var previous = motion.Latest;
        var continuous = motion.Add(f, pace);
        if (plan?.Short != null && (!continuous || motion.Latest.Dt > .04f || pace != plan.Mode))
            shortClean = false;
        if (!continuous || motion.Latest.Velocity.Length() > .15f || f.Flags != 0) stillSince = 0;
        else if (stillSince == 0) stillSince = f.Time;

        if (recorder.InAir && !wasAir)
        {
            liftTime = previous.Frame.Time;
            liftY = previous.Frame.Position.Y;
            var from = previous.Frame.Position;
            var duration = Ballistics.Duration(target?.Y - from.Y ?? 0);
            predictionResult="";
            frozen = continuous && float.IsFinite(duration)
                ? new Arc(from, Ballistics.Flat(motion.Latest.Velocity), duration) : null;
        }
        // Lock horizontal prediction from the first ~50 ms aloft, never from landing.
        if (recorder.InAir && frozen is { } arc && f.Time-liftTime is > .001 and <= .065)
            frozen = arc with { Velocity = Ballistics.Flat(f.Position - arc.Origin) / (float)(f.Time-liftTime) };

        if (landed is {} jump)
        {
            suspectCollision = false;
            learning = "";
            if(manualRunup!=null)CancelTrial("后退期间离地，取消起跳");
            if (pendingTrial) RejectTrial("刚落地，请静止半秒再试");
            var frames = motion.Range(jump.Start.Time - .45, f.Time);
            var takeoff = frames.FirstOrDefault(v => v.Frame.Time >= jump.Start.Time);
            launchPace = takeoff.Mode;
            launchSpeed = Ballistics.Flat(takeoff.Velocity).Length();
            WriteFrames(frames, jump.Start.Time);
            var targetError = (plan?.Goal ?? target) is {} goal ? JumpRecorder.Horizontal(jump.End.Position, goal) : float.NaN;
            if (frozen is {} prediction)
            {
                var error = JumpRecorder.Horizontal(jump.End.Position, prediction.End);
                if(plan==null && target is {} marked && Math.Abs(jump.End.Position.Y-marked.Y)>.35f)
                {
                    trace.Event("PREDICT_OTHER",$"n={attempts+1} chosen={marked:F3} actual={jump.End.Position:F3} reason=other-floor");
                    predictionResult="实际落地与标记不在同一高度，本次不比较目标偏差";
                }
                else
                {
                predictionResult = $"预测水平偏差 {error:F2}  高差偏差 {jump.End.Position.Y-prediction.End.Y:+0.00;-0.00;0}";
                trace.Event("PREDICT", $"n={attempts+1} mode={launchPace} launch={launchSpeed:F3} air={prediction.Velocity.Length():F3} end={prediction.End:F3} actual={jump.End.Position:F3} error={error:F3} targetError={targetError:F3}");
                }
            }
            if (plan != null)
            {
                if(slopePlan is {} used)
                    trace.Event("SLOPE_RESULT",$"id={trialId} start={used.Start:F3} lift={used.Lift:F3} actual={jump.Start.Position:F3} liftError={Vector3.Distance(used.Lift,jump.Start.Position):F3} speed={launchSpeed:F3} targetError={targetError:F3}");
                var delta = jump.End.Position-plan.Goal;
                var along = Vector3.Dot(delta, plan.Direction);
                var cross = (Ballistics.Flat(delta)-along*plan.Direction).Length();
                if(leapRunning && birdSite==null && plan.Short!=null && delta.Y<-.45f &&
                    along<-.65f && jump.Distance<.65f*JumpRecorder.Horizontal(jump.Start.Position,plan.Goal))
                {
                    if(missedJumps.Count>=12)missedJumps.Dequeue();
                    missedJumps.Enqueue(new(jump.Start.Position,plan.Goal));
                    trace.Event("LEAP_MISS",$"step={step} lift={jump.Start.Position:F3} goal={plan.Goal:F3} along={along:F2} dy={delta.Y:F2}");
                }
                suspectCollision = Ballistics.SuspectImpact(cross,delta.Y,jump.Travel-jump.Distance);
                if(target is {} marker && marker!=plan.Goal)
                    trace.Event("SHORT_MARKER",$"id={trialId} marker={marker:F3} planned={plan.Goal:F3} markerError={JumpRecorder.Horizontal(marker,jump.End.Position):F3} plannedError={targetError:F3}");
                trace.Event("TRIAL_RESULT", $"id={trialId} n={attempts+1} err={targetError:F3} along={along:F3} cross={cross:F3} dy={delta.Y:F3} lagMs={(jump.Start.Time-sentAt)*1000:F1}");
                bool autoSample=leapRunning && row==null;
                if(autoSample && plan.Short!=null)row=jump.Sample();
                if (plan.Short is {} fit && row != null)
                {
                    bool learned = !manualPlatform && !suspectCollision && shortClean && sentAt > 0 && movementReleased && sawJumpFlag &&
                        jump.Quality == "有效" && jump.Flags != 0 &&
                        Math.Abs(jump.Peak-Ballistics.Peak) <= .08f &&
                        Math.Abs(jump.Seconds-Ballistics.Duration(jump.Height)) <= .05f &&
                        fit.Learn(row,along,cross,delta.Y,referenceError,jump.Start.Time-sentAt);
                    if (learned)
                    {
                        fit.Observe(row,commandRun,along,jump.Start.Time-sentAt,commandDt,plan.Mode.Top(),measuredAccel);
                        if(autoSample)
                        {
                            row.Movement=launchPace.Label();
                            row.LaunchSpeed=launchSpeed;
                            AppendPersonal(row);
                            SaveSamples();
                            trace.Event("SHORT_AUTO",$"key={fit.Key} personal={cfg.JumpSamples.Count}");
                        }
                    }
                    learning = learned ? $"短跳已学习 · 本组 {Math.Min(10,fit.Count+1)} 条" : "本次未用于短跳校准";
                    trace.Event("SHORT_RESULT", $"id={trialId} key={fit.Key} clean={shortClean} learned={learned} residual={along-expectedError:F3} bias={fit.Bias:F3} stored={row.ShortResidual:F3} effectiveMs={row.ShortEffectiveLag*1000:F1} accel={row.ShortAccel:F2}");
                }
                var follow=ledgeGoal;
                CancelTrial($"落点水平偏差 {targetError:F2}  纵向 {along:+0.00;-0.00;0}  高差 {delta.Y:+0.00;-0.00;0}");
                if(follow is {} finish)
                {
                    target=finish;
                    if(!leapRunning && !suspectCollision && targetError<.4f && Math.Abs(delta.Y)<.18f)
                    {ledgeGoal=finish;ledgeUntil=f.Time+1.5;trialMessage="高台边缘已落地，步行到目标";}
                }
            }
            frozen = null;
        }
        else TickTrial(f, continuous);
    }

    private Pace launchPace;
    private float launchSpeed;

    private void WriteFrames(VelocityFrame[] frames, double takeoff)
    {
        var batch = new StringBuilder();
        var part = 0;
        foreach (var v in frames)
        {
            var pos = v.Frame.Position;
            var speed = v.Velocity;
            batch.Append(FormattableString.Invariant($"{(v.Frame.Time-takeoff)*1000:F2},{pos.X:F3},{pos.Y:F3},{pos.Z:F3},{speed.X:F3},{speed.Y:F3},{speed.Z:F3},{v.Frame.Flags},{(int)v.Mode};"));
            if (batch.Length >= 610) Flush();
        }
        if (batch.Length > 0) Flush();
        void Flush()
        {
            trace.Event("JUMP_FRAMES", $"n={attempts+1} part={++part} {batch}");
            batch.Clear();
        }
    }
}
