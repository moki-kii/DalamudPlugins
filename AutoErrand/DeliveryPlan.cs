namespace AutoErrand;

internal readonly record struct DeliveryPlan(
    int Filter, bool AllowHq, bool ExchangeWhenFull, uint ExchangeItemId,
    int ExchangeQuantity, Dictionary<uint, int> Items)
{
    public bool Valid => Filter is >= 0 and <= 2 && Items is { Count: > 0 }
        && (!ExchangeWhenFull || (ExchangeItemId != 0 && ExchangeQuantity is >= 1 and <= 999));

    public bool Includes(uint id) => Items != null && Items.GetValueOrDefault(id) > 0;

    public void Delivered(uint id)
    {
        if (Includes(id)) Items[id]--;
    }

    public bool CanExchange(bool capBlocked) => capBlocked && ExchangeWhenFull && Valid;

    public static bool QualityAllowed(bool allowHq, int hqCount) => allowHq || hqCount == 0;
}
