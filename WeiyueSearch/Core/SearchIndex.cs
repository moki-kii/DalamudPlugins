namespace WeiyueSearch.Core;

/// <summary>In-memory search over all items using Chinese text, full pinyin or initials.</summary>
public sealed class SearchIndex
{
    private readonly List<Entry> entries;
    private readonly PinyinData pinyin;

    private sealed class Entry
    {
        public required ItemRecord Item { get; init; }
        public required string Normalized { get; init; }
        public required string[] Full { get; init; }
        public required string[] Initials { get; init; }
    }

    public SearchIndex(IEnumerable<ItemRecord> items)
        : this(items, PinyinData.LoadDefault())
    {
    }

    public SearchIndex(IEnumerable<ItemRecord> items, PinyinData pinyin)
    {
        this.pinyin = pinyin;
        this.entries = new List<Entry>();
        foreach (var item in items)
        {
            var normalized = TextNormalizer.Normalize(item.Name);
            if (normalized.Length == 0)
                continue;

            var (full, initials) = PinyinConverter.Convert(normalized, pinyin);
            this.entries.Add(new Entry
            {
                Item = item,
                Normalized = normalized,
                Full = full,
                Initials = initials,
            });
        }
        this.entries.Sort((a, b) =>
        {
            var length = a.Item.Name.Length.CompareTo(b.Item.Name.Length);
            return length != 0 ? length : a.Item.Id.CompareTo(b.Item.Id);
        });
    }

    public int Count => this.entries.Count;

    public int DictionaryCharacterCount => this.pinyin.CharacterCount;

    public static Task<SearchResponse> SearchAsync(Task<SearchIndex> ready, string query, int limit, CancellationToken token)
        => Task.Run(async () =>
        {
            var search = await ready.WaitAsync(token).ConfigureAwait(false);
            return search.Search(query, limit, token);
        }, token);

    public SearchResponse Search(string? query, int limit = 200, CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
            return SearchResponse.Empty;

        var normalizedQuery = TextNormalizer.Normalize(query);
        if (normalizedQuery.Length == 0)
            return SearchResponse.Empty;

        var containsHan = TextNormalizer.ContainsHan(normalizedQuery);
        // Entries already follow the tie-break order. Bound each rank bucket by the display limit.
        var buckets = new List<SearchHit>?[71];
        var total = 0;

        foreach (var entry in this.entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rank;
            if (containsHan)
                rank = RankText(entry.Normalized, normalizedQuery);
            else
                rank = RankPinyin(entry, normalizedQuery);

            if (rank < 0)
                continue;
            total++;
            var bucket = buckets[rank] ??= new List<SearchHit>();
            if (bucket.Count < limit)
                bucket.Add(new SearchHit(entry.Item, rank));
        }

        var hits = new List<SearchHit>(Math.Min(limit, total));
        foreach (var bucket in buckets)
        {
            if (bucket == null)
                continue;
            for (var i = 0; i < bucket.Count && hits.Count < limit; i++)
                hits.Add(bucket[i]);
            if (hits.Count == limit)
                break;
        }
        return new SearchResponse(hits, total);
    }

    private static int RankPinyin(Entry entry, string query)
    {
        var best = int.MaxValue;

        var direct = RankDirect(entry.Normalized, query);
        if (direct >= 0)
            best = Math.Min(best, direct);

        foreach (var full in entry.Full)
        {
            if (full.Length == query.Length && full.Equals(query, StringComparison.Ordinal))
                best = Math.Min(best, 1);
            else if (full.StartsWith(query, StringComparison.Ordinal))
                best = Math.Min(best, 30);
            else if (full.Contains(query, StringComparison.Ordinal))
                best = Math.Min(best, 60);
        }

        foreach (var initial in entry.Initials)
        {
            if (initial.Length == query.Length && initial.Equals(query, StringComparison.Ordinal))
                best = Math.Min(best, 10);
            else if (initial.StartsWith(query, StringComparison.Ordinal))
                best = Math.Min(best, 40);
            else if (initial.Contains(query, StringComparison.Ordinal))
                best = Math.Min(best, 70);
        }

        return best == int.MaxValue ? -1 : best;
    }

    private static int RankText(string normalizedName, string query) =>
        RankDirect(normalizedName, query);

    private static int RankDirect(string normalizedName, string query)
    {
        if (normalizedName.Equals(query, StringComparison.Ordinal))
            return 0;
        if (normalizedName.StartsWith(query, StringComparison.Ordinal))
            return normalizedName.Length == query.Length ? 0 : 20;
        if (normalizedName.Contains(query, StringComparison.Ordinal))
            return 50;
        return -1;
    }

}
