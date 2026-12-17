namespace WeiyueSearch.Core;

/// <summary>The search state to restore when walking back through wiki jumps.</summary>
public readonly record struct ItemHistoryEntry(uint ItemId, string Query);

/// <summary>Bounded back stack for item-to-item navigation.</summary>
public sealed class ItemNavigationHistory
{
    private readonly List<ItemHistoryEntry> entries = new();

    public ItemNavigationHistory(int capacity = 100)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        this.Capacity = capacity;
    }

    public int Capacity { get; }

    public int Count => this.entries.Count;

    public ItemHistoryEntry? Previous => this.entries.Count > 0 ? this.entries[^1] : null;

    public void Push(uint itemId, string? query)
    {
        if (itemId == 0)
            return;
        var entry = new ItemHistoryEntry(itemId, query ?? string.Empty);
        if (this.entries.Count > 0 && this.entries[^1] == entry)
            return;
        this.entries.Add(entry);
        if (this.entries.Count > this.Capacity)
            this.entries.RemoveAt(0);
    }

    public ItemHistoryEntry? Pop()
    {
        if (this.entries.Count == 0)
            return null;
        var previous = this.entries[^1];
        this.entries.RemoveAt(this.entries.Count - 1);
        return previous;
    }

    public void Clear() => this.entries.Clear();
}
