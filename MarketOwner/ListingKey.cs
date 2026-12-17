namespace MarketOwner;

internal readonly record struct ListingKey(ulong Listing, ulong Retainer, uint Item, uint Price, uint Quantity, bool Hq)
{
    public static bool Usable(ulong id) => id != 0 && id != ulong.MaxValue;
    public static bool IsSelf(ulong owner, ulong current) => Usable(owner) && owner == current;

    public bool Matches(ListingKey other)
    {
        var listing = Usable(Listing) && Usable(other.Listing);
        var retainer = Usable(Retainer) && Usable(other.Retainer);
        if (listing && Listing != other.Listing || retainer && Retainer != other.Retainer) return false;
        if (listing && retainer) return true;
        return (listing || retainer) && Item != 0 && Item == other.Item &&
            Price == other.Price && Quantity == other.Quantity && Hq == other.Hq;
    }

    public int FindUnique(System.ReadOnlySpan<ListingKey> candidates)
    {
        int found = -1;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (!Matches(candidates[i])) continue;
            if (found >= 0) return -2;
            found = i;
        }
        return found;
    }
}

