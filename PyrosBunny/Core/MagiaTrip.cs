using System.Numerics;
namespace PyrosBunny.Core;

internal readonly record struct MagiaState(int Fire,int Ice,int Wind,int Earth,int Lightning,int Water,int Charge)
{
    public int Peak=>Math.Max(Math.Max(Fire,Ice),Math.Max(Math.Max(Wind,Earth),Math.Max(Lightning,Water)));
    public bool Aligned(bool north)=>(north ? Water : Lightning)==Peak;
}
internal interface IMagia
{
    MagiaState? Read();
    bool Attack(bool north);
    void Spin(bool left);
    bool Open();
    void Close();
    void Report(string message);
}

internal sealed class MagiaTrip(IMagia ui,Navigation nav,ICoffers game,Func<bool> enabled)
{
    internal static readonly Vector3 Device=new(-223.4989f,680.6592f,135.1492f);
    internal static readonly Vector3 Approach=Device+new Vector3(0,0,1.6f);
    private readonly ShardWarper warp=new();
    private MountRequest? ride;
    private long deadline,retry,next,openedAt,spinAt;
    private int attempts,spins;
    private bool triedWarp,triedAttack,secondStep,left;
    private bool? adjustingNorth;
    private int unchanged;
    private string lastCommand="";
    private MagiaState? previous;
    public bool Active {get; private set;}
    public string Status {get; private set;}="";
    public bool Warping(long now)=>warp.Warping(now);

    public void Cancel()
    {
        ResetRotation();
        if (Active && (nav.ToMelderActive || warp.Active && nav.HeadingToShard)) nav.Stop("");
        if (openedAt!=0) ui.Close();
        Active=false;
        openedAt=0;
        warp.Reset();
        ride=null;
        triedWarp=false;
        attempts=0;
    }

    private bool Finish(long now,string reason,bool success=false)
    {
        Cancel();
        retry=now+(success ? 10000 : 90000);
        ui.Report(reason);
        return false;
    }

    private void ResetRotation()
    {
        adjustingNorth=null;
        spins=unchanged=0;
        previous=null;
        spinAt=0;
        secondStep=triedAttack=false;
    }

    private static string Describe(MagiaState b)=>
        $"火{b.Fire} 冰{b.Ice} 风{b.Wind} 土{b.Earth} 雷{b.Lightning} 水{b.Water} 以太{b.Charge}";

    private void Adjust(MagiaState board,bool north,long now)
    {
        var target=north ? "北兔水" : "南兔雷";
        if (adjustingNorth!=north) ResetRotation();
        adjustingNorth=north;
        if (board.Aligned(north))
        {
            if (previous!=null) ui.Report($"{target}已确认，{lastCommand}后 {Describe(board)}");
            ResetRotation();
            return;
        }
        if (now<spinAt) return;
        if (previous is { } prior && !secondStep)
        {
            // A change in available aether alone is not a new allocation.
            if ((prior with { Charge=board.Charge })==board)
            {
                unchanged++;
                ui.Report($"{target}，{lastCommand}后属性未变，{Describe(board)}");
            }
            else unchanged=0;
        }
        if (unchanged>=2 || spins>=7)
        {
            ui.Report($"{target}仍未确认，暂停 30 秒。{Describe(board)}");
            spins=unchanged=0;
            triedAttack=secondStep=false;
            previous=null;
            spinAt=now+30000;
            return;
        }
        previous=board;
        spins++;
        if (!triedAttack && ui.Attack(north))
        {
            lastCommand="魔素板攻势";
            spinAt=now+5500;
        }
        else
        {
            // Lightning -> water is two clockwise steps. Issue only the
            // intended pair within the spin window, then allow the board to
            // settle. Never queue a second step from stale data after a pause.
            if (secondStep && now-spinAt<1000)
                secondStep=false;
            else
            {
                left=!north && board.Water==board.Peak;
                secondStep=unchanged==0 && (left || north && board.Lightning==board.Peak);
            }
            ui.Spin(left);
            lastCommand=left ? "逆时针" : "顺时针";
            spinAt=now+(secondStep ? 550 : 5500);
        }
        triedAttack=true;
        ui.Report($"{target}，请求{lastCommand}，操作前 {Describe(board)}");
    }

    // Only take navigation ownership between hunts. Never interrupt a live
    // fight or a pending transfer to spend a charge.
    public bool Tick(Vector3 p,bool north,long now,bool combat,bool running,IWestGate? gate,INavmesh? mesh,bool allowWarp,bool afterChest=false)
    {
        if (warp.Active && !warp.Committed && ui.Read() is {Charge: >0})
            return Finish(now,"前往传送点时魔素以太已恢复，恢复兔子路线。",true);
        if (warp.Active)
        {
            var result=warp.Tick(p,nav,mesh!,game,gate!,allowWarp && enabled(),now,combat);
            Status=warp.Status;
            if (result==WarpResult.Working) return true;
            ride=null;
        }
        if (!enabled()) { if (Active) Cancel(); else ResetRotation(); return false; }
        var snapshot=ui.Read();
        if (openedAt!=0)
        {
            if (snapshot is {Charge: >0} filled && now-openedAt>=1200)
                return Finish(now,$"魔素融合器补充后剩余 {filled.Charge} 格。",true);
            if (now-openedAt>6000) return Finish(now,"未确认魔素补充，继续兔子循环。");
            Status="等待魔素融合器恢复以太。";
            return true;
        }
        if (snapshot is not {Peak: >0} board)
        {
            if (Active) return Finish(now,"魔素板数据不可用，继续兔子循环。");
            return false;
        }
        if (board.Charge>0)
        {
            if (Active) Finish(now,"途中魔素以太已自然恢复，恢复兔子路线。",true);
            if (!afterChest && !game.Occupied) Adjust(board,north,now);
            return false;
        }
        ResetRotation();
        if (!Active)
        {
            if (!afterChest || combat || running || now<retry || game.Occupied || !nav.CanAutoStart) return false;
            Active=true;
            deadline=now+240000;
            next=now;
        }
        if (now>=deadline) return Finish(now,"魔素补充超时，继续兔子循环。");
        Status="魔素以太耗尽，前往北点魔素融合器。";
        if (nav.Active || game.Occupied || now<next) return true;
        if (Vector3.Distance(p,Device)<=4.3f)
        {
            if (combat) return true;
            if (game.Mounted) { game.Dismount(); next=now+900; return true; }
            if (ui.Open()) openedAt=now;
            else if (++attempts>=6) return Finish(now,"未找到可交互的魔素融合器，继续兔子循环。");
            next=now+800;
            return true;
        }
        if (!nav.CanAutoStart) return true;
        if (Vector3.Distance(p,Device)>45 && !(ride??=new(game,now)).Ready(now,combat)) return true;
        if (!triedWarp && allowWarp && !combat && mesh!=null && gate!=null &&
            NorthRoutePlan.ReturnWarp(p,true) is { } leg)
        {
            triedWarp=true;
            if (warp.Start(leg.From,leg.To,p,nav,mesh,now,"补充魔素",false)) return true;
        }
        if (++attempts>3) return Finish(now,"魔素融合器路线受阻，继续兔子循环。");
        nav.ToMelder(p,now);
        next=now+1000;
        return true;
    }
}
