namespace PyrosBunny.Core;

internal enum DoorResult { Wait, Sent, Mismatch }

internal interface IIslandDoor
{
    float? RemainingSeconds { get; }
    DoorResult Leave(bool requested,int minutes);
    DoorResult Greet();
    DoorResult Choose();
    DoorResult Confirm();
    DoorResult Commence();
}

internal enum PreparationResult { Waiting, Ready, Failed }

internal interface IIslandPreparation
{
    void Reset();
    PreparationResult Tick(long now);
    string Status { get; }
    bool Confirmed { get; }
}

internal sealed class IslandCycle(IIslandDoor door,IIslandPreparation preparation,Func<int>? threshold=null)
{
    public const uint Kugane=628, PyrosDuty=598;
    public const int DefaultMinutes=15, MaxMinutes=180;
    public static int ValidMinutes(int value)=>value is >=1 and <=MaxMinutes ? value : DefaultMinutes;
    private int minutes=DefaultMinutes;
    public static bool ShouldRenew(float? seconds,int minutes=DefaultMinutes) => seconds is >0 && seconds < ValidMinutes(minutes)*60;
    private enum Stage { Idle, Leave, Exit, Greet, Menu, Confirm, Queue, Enter, Settle, Prepare, Resume }
    private Stage stage;
    private long next,deadline;
    private ulong owner;
    private long? readySince;
    public bool Requested { get; private set; }
    public bool Preparing=>stage==Stage.Prepare;
    public bool BackInPyros=>stage is Stage.Prepare or Stage.Resume;
    public bool Active=>stage!=Stage.Idle;
    public float? LastSeconds {get;private set;}
    public bool RepairPending {get;private set;}
    public string Status {get;private set;}="";

    public bool AfterChest(bool enabled, bool repair, ulong character, long now)
    {
        if (Active || !enabled || character==0) return false;
        LastSeconds=door.RemainingSeconds;
        minutes=ValidMinutes(threshold?.Invoke() ?? DefaultMinutes);
        if (!ShouldRenew(LastSeconds,minutes)) return false;
        return Start(false,repair,character,now);
    }

    public bool Request(ulong character,long now) => Start(true,false,character,now);

    private bool Start(bool requested,bool repair,ulong character,long now)
    {
        if (Active || character==0) return false;
        Requested=requested;
        owner=character;
        RepairPending=repair;
        Set(Stage.Leave,now,30000,requested ? "已请求立即换岛，准备退出涌火之地。" : $"已开箱，剩余不足 {minutes} 分钟，准备重新进入涌火之地。");
        return true;
    }

    private void Set(Stage step,long now,int timeout,string status)
    {
        readySince=null;
        stage=step;
        next=now+600;
        deadline=now+timeout;
        Status=status;
    }

    public void Cancel(string reason="")
    {
        if (BackInPyros) preparation.Reset();
        stage=Stage.Idle;
        Requested=false;
        RepairPending=false;
        Status=reason;
    }

    public static bool PyrosMenu(string text)=>Normalize(text)=="进入“禁地优雷卡涌火之地”";
    public static bool PyrosPrompt(string text)=>Normalize(text).StartsWith("确定要进入“禁地优雷卡涌火之地”吗？",StringComparison.Ordinal);
    private static string Normalize(string text)=>string.Concat(text.Where(c=>!char.IsWhiteSpace(c)));

    // True only once, after the intended character has actually returned to Pyros.
    public bool Tick(uint zone,ulong character,bool busy,bool meshReady,long now)
    {
        if (!Active) return false;
        if (now>deadline) { Cancel("换岛等待超时，请检查窗口或手动重新入岛。"); return false; }
        if (character!=0 && owner!=character || zone is not (0 or Hunt.Pyros or Kugane))
        { Cancel("角色或区域与换岛流程不符，已停止。"); return false; }
        if (stage is Stage.Settle or Stage.Resume)
        {
            if (zone!=0 && zone!=Hunt.Pyros) { Cancel("未能留在涌火之地，循环已停止。"); return false; }
            // A single clear frame during a zone change is not sufficient to start movement.
            if (busy || zone==0 || character==0 || !meshReady)
            { readySince=null; return false; }
            readySince??=now;
            if (now-readySince<(stage==Stage.Settle ? 3000 : 2000)) return false;
            if (stage==Stage.Settle)
            {
                preparation.Reset();
                Set(Stage.Prepare,now,630000,"自动入岛完成，检查文理设置。");
                return false;
            }
            if (!preparation.Confirmed) { Cancel("入岛准备状态已变化，未恢复南兔循环。"); return false; }
            stage=Stage.Idle;
            Status="";
            return true;
        }
        if (busy || zone==0 || character==0 || now<next) return false;
        next=now+400;
        if (stage==Stage.Exit)
        {
            if(zone==Kugane) Set(Stage.Greet,now,25000,"已回黄金港，正在寻找罗德尼。");
            return false;
        }
        if (zone==Hunt.Pyros && stage is Stage.Queue or Stage.Enter)
        {
            Set(Stage.Settle,now,120000,"已回到涌火之地，等待角色和地图网格就绪。");
            return false;
        }
        if (stage==Stage.Prepare)
        {
            if (zone!=Hunt.Pyros) { Cancel("文理准备时离开涌火之地。"); return false; }
            var state=preparation.Tick(now);
            Status=preparation.Status;
            if (state==PreparationResult.Failed) Cancel(Status);
            else if (state==PreparationResult.Ready)
                Set(Stage.Resume,now,60000,Status+" 等待角色稳定后开启南兔循环。");
            return false;
        }
        if (stage==Stage.Enter) return false;
        if (zone!=(stage==Stage.Leave?Hunt.Pyros:Kugane))
        { Cancel("未按预期进出涌火之地，换岛已停止。"); return false; }
        var result=stage switch
        {
            Stage.Leave=>door.Leave(Requested,minutes),
            Stage.Greet=>door.Greet(),
            Stage.Menu=>door.Choose(),
            Stage.Confirm=>door.Confirm(),
            Stage.Queue=>door.Commence(),
            _=>DoorResult.Wait
        };
        if(result==DoorResult.Mismatch) { Cancel("未匹配涌火之地入口或确认框，已停止换岛。"); return false; }
        if(result!=DoorResult.Sent) return false;
        switch(stage)
        {
            case Stage.Leave: Set(Stage.Exit,now,90000,"已请求退出，等待返回黄金港。"); break;
            case Stage.Greet: Set(Stage.Menu,now,16000,"等待罗德尼的入岛菜单。"); break;
            case Stage.Menu: Set(Stage.Confirm,now,16000,"已选择涌火之地，正在核对入岛确认框。"); break;
            case Stage.Confirm: Set(Stage.Queue,now,180000,"已确认涌火之地，等待任务开始。"); break;
            case Stage.Queue: Set(Stage.Enter,now,120000,"已接受涌火之地，等待进岛。"); break;
        }
        return false;
    }
}
