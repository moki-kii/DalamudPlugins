namespace AutoInspect;

internal enum Step { Wait, Select, Confirm, Repeat, CloseResult }
internal enum Phase { Idle, Ready, Requested, Confirmed, Closing }
internal readonly record struct Frame(int Free, int Stock, bool Ready, bool Prompt, bool Result, bool CanRepeat = false, long Generation = 0, bool PromptReady = true, long FrameNumber = 0);

internal sealed class Batch
{
    public static bool Box(uint id) => id is 22508 or 23142 or 23379 or 24141 or 24142
        or 24848 or 24849 or 31357 or 33797;
    public static bool Record(uint id) => id is >= 50411 and <= 50413 or >= 52093 and <= 52095;
    public static bool RequiresSpace(uint id) => Box(id) || Record(id) || !Supported(id);
    public static bool Supported(uint id) => Box(id) || Record(id) || id is >= 24007 and <= 24014 or 24809
        or >= 30884 and <= 30899 or >= 32162 and <= 32165 or >= 32831 and <= 32834
        or >= 33768 and <= 33779;

    public uint Target { get; private set; }
    public int Done { get; private set; }
    public string Status { get; private set; } = "";
    public Phase State { get; private set; }
    public bool Running => State != Phase.Idle;
    private int before;
    private long deadline, started, lastResult, checkFrame;
    public int Remaining { get; private set; }
    public int Initial { get; private set; }
    public double SteadyRate { get; private set; }
    private long first;
    public double Rate { get; private set; }

    public bool NeedsSpace => RequiresSpace(Target);
    public void Start(uint id, long now, bool singleItemRow = false)
    {
        if (id == 0 || (!Supported(id) && !singleItemRow) || Running) return;
        Target = id;
        Done = 0;
        State = Phase.Ready;
        Status = "等待列表就绪";
        started = now;
        Initial = Remaining = 0;
        SteadyRate = 0;
        checkFrame = -1;
        Rate = 0;
        lastResult = -1;
        deadline = now + 12000;
    }

    public Step Stop(string reason)
    {
        State = Phase.Idle;
        Status = reason;
        return Step.Wait;
    }

    private Step Send(Phase state, Step action, string message, long now)
    {
        State = state;
        Status = message;
        deadline = now + 15000;
        return action;
    }

    public Step Tick(Frame f, long now)
    {
        if (!Running) return Step.Wait;
        if (f.Free < 0 || f.Stock < 0) return Stop("无法读取普通背包");
        if (now >= deadline) return Stop("等待超时，请检查游戏提示");
        Remaining = f.Stock;
        if (State == Phase.Closing)
        {
            if (f.Result) return Step.Wait;
            lastResult = -1;
            State = Phase.Ready;
        }
        if (State == Phase.Ready)
        {
            if (NeedsSpace && f.Free == 0) return Stop("普通背包已满");
            if (f.Stock == 0) return Stop("所选物品已用完");
            if (f.Prompt || f.Result) return Stop("请先处理已有对话框");
            if (!f.Ready) return Step.Wait;
            before = f.Stock;
            if (Done == 0) Initial = before;
            return Send(Phase.Requested, Step.Select, Box(Target) ? "等待开箱" : "等待鉴定", now);
        }
        if (f.Stock > before || f.Stock < before - 1) return Stop("物品数量异常");
        if (f.Result && f.Stock == before - 1 && !f.Prompt)
        {
            // A result can remain visible while the next inventory update arrives.
            if (lastResult == f.Generation) return Step.Wait;
            // When only one slot remains, let the reward inventory update land
            // and re-read all four bags on the next framework frame.
            bool needsSpace = NeedsSpace;
            if (needsSpace && f.Free == 1 && f.Stock > 0 && f.CanRepeat)
            {
                if (checkFrame < 0) checkFrame = f.FrameNumber;
                if (checkFrame == f.FrameNumber) return Step.Wait;
            }
            checkFrame = -1;
            lastResult = f.Generation;
            Done++;
            Rate = 1000.0 * Done / Math.Max(1, now - started);
            if (Done == 1) first = now;
            else SteadyRate = 1000.0 * (Done - 1) / Math.Max(1, now - first);
            if ((!needsSpace || f.Free > 0) && f.Stock > 0 && f.CanRepeat)
            {
                before = f.Stock;
                return Send(Phase.Confirmed, Step.Repeat, Box(Target) ? "连续开箱中" : "连续鉴定中", now);
            }
            return Send(Phase.Closing, Step.CloseResult, "已结算，等待列表刷新", now);
        }
        if (State == Phase.Requested && f.Prompt && !f.Result && f.Stock == before)
        {
            if (NeedsSpace && f.Free == 0) return Stop(Box(Target) ? "普通背包已满，未确认开箱" : "普通背包已满，未确认鉴定");
            if (!f.PromptReady) return Step.Wait;
            return Send(Phase.Confirmed, Step.Confirm, "等待结算", now);
        }
        return Step.Wait;
    }
}

internal sealed class Timing
{
    public int Repeats { get; private set; }
    public int Fallbacks { get; private set; }
    public bool Active { get; private set; }
    public string Summary { get; private set; } = "";
    private long sent, inventory, result;
    private int baseline, completed, samples;
    private long inventorySum, resultSum, afterSum;
    public uint Territory { get; private set; }
    public string Averages => samples == 0 ? "samples=0" :
        $"samples={samples} stockMs={inventorySum / (double)samples:F1} resultMs={resultSum / (double)samples:F1} afterBothMs={afterSum / (double)samples:F1}";

    public void Start(uint territory = 0)
    {
        Territory = territory;
        completed = samples = 0;
        inventorySum = resultSum = afterSum = 0;
        Active = true;
        Repeats = Fallbacks = 0;
        Summary = "";
        Submit(0, Environment.TickCount64);
    }

    public void Submit(int stock, long now)
    {
        baseline = stock;
        sent = now;
        inventory = result = -1;
    }

    public void Result(long now)
    {
        if (result < 0) result = now - sent;
    }

    public void Inventory(int stock, long now)
    {
        if (inventory < 0 && stock == baseline - 1) inventory = now - sent;
    }

    public void Complete(Step step, int stock, long now, bool full = false)
    {
        // Omit first-use latency. Both signals are measured from the same submit.
        if (++completed > 1 && inventory >= 0 && result >= 0)
        {
            samples++;
            inventorySum += inventory;
            resultSum += result;
            afterSum += Math.Max(0, now - sent - Math.Max(inventory, result));
        }
        if (step == Step.Repeat) Repeats++;
        else if (stock > 0 && !full) Fallbacks++;
        string Show(long value) => value < 0 ? "—" : value.ToString();
        Summary = $"提交后（毫秒）  扣减 {Show(inventory)}   结果 {Show(result)}   处理 {now - sent}";
    }

    public void End() => Active = false;
}
