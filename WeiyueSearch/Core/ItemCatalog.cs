namespace WeiyueSearch.Core;

/// <summary>Rules for which rows of the game's Item sheet belong in the search bar.</summary>
public static class ItemCatalog
{
    public static bool IsMarketable(bool untradable, uint category) => !untradable && category != 0;

    // ItemSearchCategory only describes entries offered by the market-board item
    // search. Many valid items have category 0: Fantasia, cracked clusters, currencies,
    // event rewards and almost every other untradable item. Keep every named row so
    // those items remain searchable and can still be looked up with /isearch.
    public static bool IsSearchable(uint rowId, string? name) =>
        rowId != 0 && !string.IsNullOrWhiteSpace(name);
}
