namespace BagBatch;

internal record Info(string Name, uint Icon, uint Price, bool Locked, bool Valuable);
internal record StackItem(int Index, uint Id, int Count, Info Info, bool Hq, bool Special,
    ulong Crafter, ushort Condition, ushort Bond, uint Glamour, ushort Dyes, ulong Materia, ulong Grades)
{
    public bool Protected => Hq || Special || Info.Valuable || Materia != 0 || Glamour != 0 || Dyes != 0;
    public string Label => $"{Info.Name}{(Hq ? " HQ" : "")} × {Count}  [槽位 {Index+1}]";
    public bool HasSalePrice => Info.Price > 0;
    public bool Allowed(bool unlock, bool discardOnly = false) =>
        !Info.Locked && (discardOnly || HasSalePrice) && (unlock || !Protected);
}

internal enum Operation { Discard, Npc, Retainer }

internal readonly record struct RetainerSession(ulong Id, ushort WindowId)
{
    public bool Matches(RetainerSession current) => Id!=0 && WindowId!=0 && this==current;
}

internal enum Phase { Idle, Review, Ready, Menu, Waiting }

internal sealed class Batch
{
    public Phase State { get; private set; }
    public bool Running => State >= Phase.Ready;
    public Operation Mode { get; private set; }
    public string Label => Mode switch
    {
        Operation.Npc => "出售给 NPC",
        Operation.Retainer => "委托雇员出售",
        Operation.Discard => "丢弃",
        _ => throw new InvalidOperationException()
    };
    public string MenuText => Mode switch
    {
        Operation.Npc => "出售",
        Operation.Retainer => "委托雇员出售物品",
        _ => throw new InvalidOperationException()
    };
    public StackItem[] Plan { get; private set; } = [];
    public int Done { get; private set; }
    public StackItem Current => Plan[Done];
    public string Message = "";
    internal const int SaleGapMs = 300;
    private long deadline, nextSale, openedAt;
    private int menuRetries;
    public string Status { get; private set; } = "";

    public void Stop(string reason)
    {
        Message = Running ? $"已核实 {Done}/{Plan.Length} 组。{reason}" : reason;
        State = Phase.Idle;
        Plan = [];
    }

    public void Review(IEnumerable<StackItem> items, Operation mode, bool unlock)
    {
        var list = items.OrderBy(i=>i.Index).ToArray();
        if (State != Phase.Idle || list.Length == 0) return;
        if (list.Any(i=>!i.Allowed(unlock, mode == Operation.Discard)))
        {
            Message = "含受保护或无售价的物品，请先取消选择。";
            return;
        }
        Mode = mode;
        Plan = list;
        Done = 0;
        State = Phase.Review;
        Message = "";
    }

    public void Confirm(long now)
    {
        if (State != Phase.Review) return;
        State = Phase.Ready;
        nextSale = now;
        menuRetries = 0;
        Status = "准备处理";
        deadline = now + 5000;
    }

    public void Sent(long now)
    {
        if (State == Phase.Ready && Mode != Operation.Discard)
        {
            State = Phase.Menu;
            openedAt = now;
            Status = "等待出售菜单";
            deadline = now + 2500;
        }
        else
        {
            State = Phase.Waiting;
            Status = "等待背包更新";
            deadline = now + 30000;
        }
    }

    // Called only after validating the active retainer, stack and menu target.
    // A menu can be rebuilt, but a submitted transaction must never be retried.
    public bool UnavailableMenu(long now)
    {
        if (State != Phase.Menu) return false;
        if (Mode == Operation.Retainer && now - openedAt < 450)
        {
            Status = "等待雇员出售选项就绪";
            return false;
        }
        if (Mode != Operation.Retainer || menuRetries >= 2)
        {
            Stop($"没有可用的“{MenuText}”选项。");
            return false;
        }
        menuRetries++;
        State = Phase.Ready;
        Status = $"等待重开雇员菜单（{menuRetries}/2）";
        nextSale = now + 600 * menuRetries;
        deadline = nextSale + 5000;
        return true;
    }

    // Only permit a new request after the last stack disappears.
    public bool Tick(StackItem?[] slots, long now, bool uiBlocked = false, bool pending = false)
    {
        if (!Running) return false;
        if (now > deadline) { Stop($"{Status}超时，已停止。"); return false; }
        if (State == Phase.Waiting && slots[Current.Index] == null)
        {
            if (++Done == Plan.Length) { Stop("处理完成。"); return false; }
            State = Phase.Ready;
            menuRetries = 0;
            nextSale = now + (Mode == Operation.Discard ? 0 : SaleGapMs);
            deadline = now + 5000;
        }
        for (int i=Done; i<Plan.Length; i++)
            if (slots[Plan[i].Index] != Plan[i])
            {
                Stop("物品发生变化，已停止。");
                return false;
            }
        if (uiBlocked) { Status = "等待菜单或弹窗关闭"; return false; }
        if (pending && Mode != Operation.Discard) { Status = "等待上一笔背包操作完成"; return false; }
        if (State == Phase.Waiting) { Status = "等待背包更新"; return false; }
        if (now < nextSale) { Status = "等待下一组出售"; return false; }
        if (State != Phase.Menu) Status = "准备处理";
        return true;
    }
}
