using System.Numerics;
using PyrosBunny.Core.Mixing;

namespace PyrosBunny.Core;

internal enum LogosStep { Inspect, Travel, Open, Fuse, Close, Inherit, Cast, Verify }
internal enum LogosReply { Wait, Done, Skip, Error }

internal interface ILogosUi
{
    LogosSetup Setup { set; }
    uint Job { get; }
    Vector3 Position { get; }
    bool Active { get; }
    bool Equipped { get; }
    bool OtherDuty { get; }
    string Problem { get; }
    void Reset();
    LogosReply Execute(LogosStep step);
}

// Exists only as a phase of an authenticated exit -> Kugane -> Pyros round trip.
internal sealed class LogosRun(Navigation nav,ICoffers game,ILogosUi ui,Func<LogosSetup>? selection=null) : IIslandPreparation
{
    // Pyros planevent.lgb instance 7636683.
    public static readonly Vector3 Mixer=new(-283.7111f,680.7813f,120.9277f);
    public const uint ObjectId=2009623;
    private LogosSetup? setup;
    private bool skip;
    private string? skipReason;
    private LogosStep step;
    private uint job;
    private long deadline,next;
    private bool routed;
    public string Status { get; private set; }="";
    public bool Confirmed => job!=0 && ui.Job==job && (skip ||
        setup!=null && step is not (LogosStep.Fuse or LogosStep.Close) && ui.Active);

    // Only known inventory shortages and acknowledged failed rolls can skip.
    // Uncertain outcomes, user cancellation and blocked dialogs remain errors.
    internal static LogosReply FusionReply(Fusion fusion)=>fusion.Running ? LogosReply.Wait : fusion.Outcome switch
    {
        FusionOutcome.Success=>LogosReply.Done,
        FusionOutcome.InsufficientShards or FusionOutcome.AttemptsExhausted=>LogosReply.Skip,
        _=>LogosReply.Error
    };

    public static int NewSlot(int current,int previous)
    {
        int added=current & ~previous;
        return added is >0 and <64 && int.IsPow2(added) ? int.TrailingZeroCount(added) : -1;
    }

    public void Reset()
    {
        if (routed && nav.Active) nav.Stop("");
        step=LogosStep.Inspect;
        job=0;
        skip=false;
        skipReason=null;
        setup=null;
        deadline=next=0;
        routed=false;
        Status="";
        ui.Reset();
    }

    private PreparationResult Fail(string detail)
    {
        Status=detail+" 南兔循环未开启。";
        return PreparationResult.Failed;
    }

    private PreparationResult Go(LogosStep to,long now,string text,int timeout=15000)
    {
        step=to;
        Status=text;
        deadline=now+timeout;
        next=now+450;
        return PreparationResult.Waiting;
    }

    public PreparationResult Tick(long now)
    {
        if (deadline!=0 && now>deadline) return Fail($"文理准备超时。{Status} {ui.Problem}");
        if (now<next) return PreparationResult.Waiting;
        if (ui.Job==0) return PreparationResult.Waiting;
        if (job!=0 && job!=ui.Job) return Fail("准备文理技能时职业发生变化。");
        if (step==LogosStep.Inspect)
        {
            job=ui.Job;
            setup=selection?.Invoke() ?? LogosSetup.Default;
            if (setup.Disabled) { skip=true; Status="本次不合成文理。"; return PreparationResult.Ready; }
            if (!setup.Valid || !LogosRecipe.KnownJob(job)) return Fail("文理选择无效、记忆互斥或职业未知，请检查设置。");
            if (!setup.Allows(job))
            {
                skip=true;
                Status=$"当前职业不能使用「{setup.Name}」，已跳过整组文理。";
                return PreparationResult.Ready;
            }
            ui.Setup=setup;
            if (!Confirmed)
            {
                if (ui.Equipped) return Go(LogosStep.Cast,now,$"已装备「{setup.Name}」，准备使用。",40000);
                if (ui.OtherDuty) return Fail("已有其他任务指令，未覆盖。");
                return Go(LogosStep.Travel,now,"前往 X15.8 Y23.9 文理融合器。",45000);
            }
        }
        if (setup==null) return Fail("未选择文理配方。");
        if (Confirmed)
        {
            if (routed && nav.Active) nav.Stop("");
            Status=!setup.NeedsCast ? $"已装备「{setup.Name}」，留待手动使用。" : $"已确认「{setup.Name}」准备完成。";
            return PreparationResult.Ready;
        }
        if (step==LogosStep.Verify) return PreparationResult.Waiting;
        if (step==LogosStep.Travel)
        {
            if (game.Occupied) return PreparationResult.Waiting;
            if (Vector3.Distance(ui.Position,Mixer)>3.5f)
            {
                if (nav.Active) return PreparationResult.Waiting;
                if (routed) return Fail("前往文理融合器的路线已中断。"+nav.Status);
                if (!nav.CanAutoStart) return PreparationResult.Waiting;
                nav.ToMixer(ui.Position,now);
                if (!nav.Active) return Fail("无法前往文理融合器。"+nav.Status);
                routed=true;
                return PreparationResult.Waiting;
            }
            if (routed && nav.Active) nav.Stop("");
            routed=false;
            if (game.Mounted) { game.Dismount(); next=now+1600; return PreparationResult.Waiting; }
            return Go(LogosStep.Open,now,"正在打开文理融合器。");
        }
        if (step is >=LogosStep.Open and <=LogosStep.Close && Vector3.Distance(ui.Position,Mixer)>5)
            return Fail("已离开文理融合器。");
        if (step==LogosStep.Cast && game.Mounted)
        {
            if (!game.Occupied) game.Dismount();
            next=now+1600;
            return PreparationResult.Waiting;
        }
        if (step!=LogosStep.Inherit && ui.OtherDuty && !ui.Equipped) return Fail("任务指令已改变，未覆盖。");
        var result=ui.Execute(step);
        if (result==LogosReply.Error) return Fail(ui.Problem);
        if (result==LogosReply.Wait)
        {
            if (step==LogosStep.Fuse && ui.Problem.Length>0) Status=$"「{setup.Name}」{ui.Problem}";
            return PreparationResult.Waiting;
        }
        if (result==LogosReply.Skip)
        {
            if (step!=LogosStep.Fuse) return Fail("文理流程状态异常。");
            skipReason=$"「{setup.Name}」{ui.Problem}";
            return Go(LogosStep.Close,now,skipReason+" 正在关闭融合器。");
        }
        if (step==LogosStep.Close && skipReason!=null)
        {
            // The close operation waits for an empty mixer and an unoccupied character.
            skip=true;
            Status=skipReason+" 已跳过本次文理准备。";
            return PreparationResult.Ready;
        }
        return step switch
        {
            LogosStep.Open=>Go(LogosStep.Fuse,now,$"正在核对「{setup.Name}」的库存和配方。",12000+45000*setup.Attempts),
            LogosStep.Fuse=>Go(LogosStep.Close,now,"已核对提取结果，等待融合器复位。"),
            LogosStep.Close=>Go(LogosStep.Inherit,now,$"从魔素板继承「{setup.Name}」。"),
            LogosStep.Inherit=>Go(!setup.NeedsCast ? LogosStep.Verify : LogosStep.Cast,now,$"等待「{setup.Name}」任务指令就绪。",40000),
            LogosStep.Cast=>Go(LogosStep.Verify,now,$"已请求使用，等待「{setup.Name}」生效。"),
            _=>Fail("文理流程状态异常。")
        };
    }
}
