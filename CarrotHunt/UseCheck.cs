using System.Numerics;

namespace CarrotHunt;

internal enum UseDecision { Wait, Retry, Stop }

// A single use cycle lasts from the first request until the chest or a terminal failure.
internal sealed class UseCheck
{
    public const int MaxAttempts = 3;
    public const long Interval = 3000;
    public int Attempts { get; private set; }
    public long Last { get; private set; }
    public int InitialStock { get; private set; }
    public bool Cast { get; private set; }
    public bool Consumed { get; private set; }
    public bool BoxSeen { get; private set; }
    // Inventory can be replenished while the chest is being opened. Keep the earlier observed
    // drop, or a chest that actually appeared after our request, instead of re-reading stock at
    // the end and treating a successful use as a failure.
    public bool Activated => Consumed || BoxSeen;
    public bool Pending => Attempts > 0 && !Cast && !Consumed && !BoxSeen;
    public string Failure { get; private set; } = "";

    public void Sent(long now, int stock)
    {
        if (Attempts == 0) InitialStock = stock;
        Last = now;
        Attempts++;
        Failure = "";
    }

    public void Observe(uint cast, int stock)
    {
        if (Attempts == 0) return;
        Cast |= cast == Hunt.Item;
        Consumed |= stock >= 0 && stock < InitialStock;
    }

    public void ObserveBox(Vector3 origin, Sight[] objects)
    {
        if (Attempts > 0 && !BoxSeen)
            BoxSeen = objects.Any(o => o.Type == Hunt.Box && Vector3.Distance(o.Pos, origin) <= 10);
    }

    public UseDecision Decide(long now, int stock, Vector3 player, Vector3 origin,
        ulong id, Sight[] objects, float radius)
    {
        if (!Pending || now - Last < Interval) return UseDecision.Wait;
        Failure = $"第 {Attempts} 次使用后 3 秒未见胡萝卜读条或消耗";
        if (Attempts >= MaxAttempts) Failure += "，已达尝试上限";
        else if (stock <= 0 || stock != InitialStock) Failure += "，无法核实原库存";
        else if (Vector3.Distance(player, origin) > radius) Failure += "，已离开使用范围";
        else if (!objects.Any(o => o.Type == Hunt.Marker && o.Id == id &&
            Vector3.Distance(o.Pos, origin) < 1 && Vector3.Distance(o.Pos, player) <= radius))
            Failure += "，原标记已不在使用范围内";
        else return UseDecision.Retry;
        return UseDecision.Stop;
    }

    public string Timeout => Consumed ? "已消耗道具，未找到可交互兔箱，请在原地检查" :
        Cast ? "曾开始胡萝卜读条，未确认消耗，已停止避免重复使用" :
        BoxSeen ? "兔箱曾出现但未能交互，已停止避免重复使用" : "未确认使用胡萝卜成功，请检查道具和站位";
}
