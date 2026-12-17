namespace WeiyueSearch.Core;

/// <summary>One searchable item, independent of any game or UI framework.</summary>
public sealed record ItemRecord(
    uint Id,
    string Name,
    bool Marketable,
    ushort IconId,
    byte Rarity,
    bool CanBeHq);

public readonly record struct SearchHit(ItemRecord Item, int Rank);

public sealed record SearchResponse(IReadOnlyList<SearchHit> Hits, int TotalMatches)
{
    public static readonly SearchResponse Empty = new(Array.Empty<SearchHit>(), 0);
}
