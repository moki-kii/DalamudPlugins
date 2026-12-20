namespace AutoInspect;

internal enum BagAction { Wait, Use, Close }
internal sealed class BagBatch
{
    public static bool IsBox(uint id) => id is 10088 or 16777 or 22357 or 32161 or 33441
        or 36635 or 36636 or 41667 or 51268 or 52450;
    public uint Id { get; private set; }
    public uint Zone { get; private set; }
    public bool Reduce => !IsBox(Id);
    public bool Running { get; private set; }
    public int Initial { get; private set; }
    public int Done { get; private set; }
    public string Status { get; private set; } = "";
    private long deadline, started;
    private bool pending, closing;
    public double Rate { get; private set; }

    public void Start(uint id, int count, uint zone, long now)
    {
        if (Running || id == 0 || count <= 0) return;
        Id = id;
        Zone = zone;
        Initial = count;
        Done = 0;
        Rate = 0;
        started = now;
        deadline = now + 15000;
        pending = closing = false;
        Running = true;
        Status = "正在核对背包";
    }

    public BagAction Stop(string reason)
    {
        Running = false;
        Status = reason;
        return BagAction.Wait;
    }

    // Result exists during the reduction animation as well as after settlement.
    public BagAction Tick(long now, int free, int count, bool ready, bool result, bool settled)
    {
        if (!Running) return BagAction.Wait;
        if (free < 0) return Stop("无法读取普通背包");
        if (now >= deadline) return Stop("等待超时，请检查游戏提示");
        int expected = Initial - Done;
        if (count > expected || count < expected - (pending ? 1 : 0))
            return Stop("物品数量异常");
        if (closing && result) return BagAction.Wait;
        closing = false;
        if (result && (!pending || !Reduce)) return Stop("请先处理已有结果窗口");
        if (pending)
        {
            if (count == expected || Reduce && !(result && settled)) return BagAction.Wait;
            Done++;
            Rate = 1000.0 * Done / Math.Max(1, now - started);
            pending = false;
            deadline = now + 15000;
            closing = Reduce;
            Status = "已结算，复核背包";
            return closing ? BagAction.Close : BagAction.Wait;
        }
        if (count == 0) return Stop("所选物品已用完");
        if (free == 0) return Stop("普通背包已满");
        if (!ready) return BagAction.Wait;
        pending = true;
        Status = Reduce ? "等待精选结果" : "等待开箱结算";
        deadline = now + 15000;
        return BagAction.Use;
    }
}
