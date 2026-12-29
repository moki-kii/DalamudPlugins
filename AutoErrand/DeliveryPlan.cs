namespace AutoErrand;

public readonly record struct DeliveryPreferences(
    bool MainHand, bool OffHand, bool Armor, bool Accessories, bool AllowHq);

// 仅在已发出交付操作后的短暂刷新期内，允许列表消失、重建或暂时为空。
internal struct DeliveryRefresh
{
    private long until;
    public void Submitted(long now) => until = now + 4000;
    public void Settling(long now) => until = now + 1500;
    public bool Waiting(long now) => now < until;
}

internal readonly record struct DeliveryPlan(
    int Filter, bool AllowHq, bool ExchangeWhenFull, uint ExchangeItemId,
    int ExchangeQuantity, Dictionary<uint, int> Items)
{
    public bool Valid => Filter is >= 0 and <= 2 && Items is { Count: > 0 }
        && (!ExchangeWhenFull || (ExchangeItemId != 0 && ExchangeQuantity is >= 1 and <= 999));

    public int Remaining => Items?.Values.Sum() ?? 0;

    public bool Includes(uint id) => Items != null && Items.GetValueOrDefault(id) > 0;

    public void Delivered(uint id)
    {
        if (Includes(id)) Items[id]--;
    }

    public bool CanExchange(bool capBlocked) => capBlocked && ExchangeWhenFull && Valid;

    public static bool QualityAllowed(bool allowHq, int hqCount) => allowHq || hqCount == 0;
}
