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
    private bool pending, closing, sawDebit;
    private long mismatchSince = -1;
    public bool Pending => pending;
    public int Expected => Initial - Done;
    public long SentAt { get; private set; }
    public string Phase => mismatchSince >= 0 ? "resync" : closing ? "closing" :
        sawDebit ? "verify" : pending ? "pending" : "ready";
    public static uint SlotParam(int page, int slot) => (uint)((page << 8) | slot);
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
        pending = closing = sawDebit = false;
        mismatchSince = -1;
        SentAt = 0;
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
        if (now >= deadline) return Stop(pending ? "等待物品结算超时" :
            closing ? "等待结果窗口关闭超时" : "等待物品可用超时");
        // The panel snapshot may predate a purchase or manual use. Only rebase
        // before the first request. Never infer a successful use from a larger delta.
        if (!Reduce && !pending && Done == 0 && count > 0) Initial = count;
        int expected = Expected;
        if (count > expected || count < expected - (pending ? 1 : 0))
        {
            if (Reduce) return Stop("物品数量异常");
            sawDebit = false;
            if (mismatchSince < 0) mismatchSince = now;
            if (now - mismatchSince >= 1200) return Stop($"库存持续异常，预期 {expected}，实际 {count}");
            Status = "等待背包数量同步";
            return BagAction.Wait;
        }
        mismatchSince = -1;
        if (closing && result) return BagAction.Wait;
        closing = false;
        if (result && (!pending || !Reduce)) return Stop("请先处理已有结果窗口");
        if (pending)
        {
            if (count == expected || Reduce && !(result && settled))
            {
                sawDebit = false;
                Status = Reduce ? "等待精选结果" : "等待开箱结算";
                return BagAction.Wait;
            }
            // A stack can disappear or move during a bag update. Require the
            // same one-item debit on two frames before another use is possible.
            if (!Reduce && !sawDebit)
            {
                sawDebit = true;
                Status = "复核开箱扣减";
                return BagAction.Wait;
            }
            sawDebit = false;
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
        if (!ready)
        {
            Status = "等待物品可用";
            return BagAction.Wait;
        }
        SentAt = now;
        pending = true;
        Status = Reduce ? "等待精选结果" : "等待开箱结算";
        deadline = now + 15000;
        return BagAction.Use;
    }
}
