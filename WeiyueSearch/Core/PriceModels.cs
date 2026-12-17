using System.Text.Json;

namespace WeiyueSearch.Core;

public sealed record MarketListing(
    long PricePerUnit,
    int Quantity,
    bool Hq,
    int WorldId,
    string? WorldName,
    string? RetainerName,
    long LastReviewTime = 0);

/// <summary>A detailed market-board page: every returned listing for one item and scope.</summary>
public sealed record ListingQuote(
    uint ItemId,
    int? WorldId,
    bool? HqFilter,
    int ListingsCount,
    long LastUploadTime,
    IReadOnlyList<MarketListing> Listings)
{
    public bool HasData => this.Listings.Count > 0 || this.ListingsCount > 0;
}

/// <summary>Market-board summary for one item on one world.</summary>
public sealed record WorldQuote(
    uint ItemId,
    int WorldId,
    string WorldName,
    bool HasData,
    long MinPrice,
    long MinPriceNq,
    long MinPriceHq,
    int ListingsCount,
    long LastUploadTime,
    IReadOnlyList<MarketListing> Listings)
{
    public long? LowestNq => this.MinPriceNq > 0 ? this.MinPriceNq : null;

    public long? LowestHq => this.MinPriceHq > 0 ? this.MinPriceHq : null;

    public long? LowestAny => this.MinPrice > 0 ? this.MinPrice : null;
}

/// <summary>The lowest listing returned by the aggregate Regional API.</summary>
public sealed record RegionOffer(
    string Region,
    long PricePerUnit,
    bool Hq,
    int WorldId,
    string WorldName,
    string? RetainerName,
    long LastUploadTime);

public static class UniversalisParser
{
    public static WorldQuote ParseWorldQuote(JsonElement root, uint requestedItemId, int requestedWorldId, string? fallbackWorldName = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Universalis world response was not an object.");

        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object &&
            items.TryGetProperty(requestedItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var nested))
        {
            root = nested;
        }

        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Universalis item entry was not an object.");

        var itemId = ReadUInt(root, "itemID", requestedItemId);
        var worldId = ReadInt(root, "worldID", requestedWorldId);
        var worldName = ReadString(root, "worldName");
        if (string.IsNullOrWhiteSpace(worldName))
            worldName = fallbackWorldName ?? string.Empty;

        var listings = new List<MarketListing>();
        if (root.TryGetProperty("listings", out var listingArray) && listingArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in listingArray.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    continue;
                var price = ReadLong(element, "pricePerUnit");
                var quantity = (int)Math.Clamp(ReadLong(element, "quantity"), 0, int.MaxValue);
                if (price <= 0)
                    continue;

                var listingWorldId = ReadInt(element, "worldID", worldId);
                var listingWorldName = ReadString(element, "worldName");
                listings.Add(new MarketListing(
                    price,
                    quantity,
                    ReadBool(element, "hq"),
                    listingWorldId,
                    string.IsNullOrWhiteSpace(listingWorldName) ? worldName : listingWorldName,
                    ReadString(element, "retainerName")));
            }
        }

        var minNq = ReadLong(root, "minPriceNQ");
        var minHq = ReadLong(root, "minPriceHQ");
        var minPrice = ReadLong(root, "minPrice");
        if (minPrice <= 0)
            minPrice = listings.Count > 0 ? listings.Min(listing => listing.PricePerUnit) : 0;
        if (minHq <= 0)
            minHq = listings.Where(listing => listing.Hq).Select(listing => listing.PricePerUnit).DefaultIfEmpty(0).Min();
        if (minNq <= 0)
        {
            var nq = listings.Where(listing => !listing.Hq).Select(listing => listing.PricePerUnit).DefaultIfEmpty(0).Min();
            minNq = nq > 0 ? nq : (minHq <= 0 ? minPrice : 0);
        }

        var hasData = ReadBool(root, "hasData") || minPrice > 0 || listings.Count > 0;
        var listingsCount = (int)Math.Clamp(ReadLong(root, "listingsCount"), 0, int.MaxValue);
        if (listingsCount == 0 && listings.Count > 0)
            listingsCount = listings.Count;

        return new WorldQuote(itemId, worldId, worldName, hasData, minPrice, minNq, minHq, listingsCount,
            ReadLong(root, "lastUploadTime"), listings);
    }

    /// <summary>
    /// Parses the listings array of a Universalis v2 item response (single world or region).
    /// The hq filter is applied defensively even if a proxy or cache ignored the query flag.
    /// </summary>
    public static ListingQuote ParseListings(JsonElement root, uint requestedItemId, bool? hqFilter = null, WorldDirectory? directory = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Universalis listings response was not an object.");

        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object &&
            items.TryGetProperty(requestedItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var nested))
        {
            root = nested;
        }

        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Universalis item entry was not an object.");

        var rootWorldId = ReadInt(root, "worldID", 0);
        var rootWorldName = ReadString(root, "worldName");
        var listings = new List<MarketListing>();
        if (root.TryGetProperty("listings", out var listingArray) && listingArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in listingArray.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    continue;
                var price = ReadLong(element, "pricePerUnit");
                if (price <= 0)
                    continue;
                var hq = ReadBool(element, "hq");
                if (hqFilter.HasValue && hq != hqFilter.Value)
                    continue;

                var worldId = ReadInt(element, "worldID", rootWorldId);
                var worldName = ReadString(element, "worldName") ?? rootWorldName;
                if (string.IsNullOrWhiteSpace(worldName) && worldId > 0)
                    worldName = (directory ?? WorldDirectory.Default).Find(worldId)?.Name;
                listings.Add(new MarketListing(
                    price,
                    (int)Math.Clamp(ReadLong(element, "quantity"), 0, int.MaxValue),
                    hq,
                    worldId,
                    worldName,
                    ReadString(element, "retainerName"),
                    ReadLong(element, "lastReviewTime")));
            }
        }

        listings.Sort((a, b) =>
        {
            var order = a.PricePerUnit.CompareTo(b.PricePerUnit);
            if (order == 0) order = b.Quantity.CompareTo(a.Quantity);
            if (order == 0) order = a.WorldId.CompareTo(b.WorldId);
            return order;
        });

        var count = ReadLong(root, "listingsCount");
        var listingsCount = count > 0 ? (int)Math.Min(count, int.MaxValue) : listings.Count;
        return new ListingQuote(
            requestedItemId,
            rootWorldId > 0 ? rootWorldId : null,
            hqFilter,
            listingsCount,
            ReadLong(root, "lastUploadTime"),
            listings);
    }

    /// <summary>
    /// Returns the cheapest regional listing. When <paramref name="hq"/> is supplied,
    /// only listings of that quality are considered (HQ and NQ are reported separately).
    /// </summary>
    public static RegionOffer? ParseRegionLowest(JsonElement root, string region, bool? hq = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        if (!root.TryGetProperty("listings", out var listingArray) || listingArray.ValueKind != JsonValueKind.Array)
            return null;

        var topWorldName = ReadString(root, "worldName");
        var responseTime = ReadLong(root, "lastUploadTime");
        RegionOffer? best = null;
        foreach (var element in listingArray.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
                continue;
            var price = ReadLong(element, "pricePerUnit");
            if (price <= 0)
                continue;

            var worldId = ReadInt(element, "worldID", 0);
            var worldName = ReadString(element, "worldName") ?? topWorldName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(worldName) && worldId > 0)
                worldName = WorldDirectory.Default.Find(worldId)?.Name ?? string.Empty;

            var offer = new RegionOffer(
                region,
                price,
                ReadBool(element, "hq"),
                worldId,
                worldName,
                ReadString(element, "retainerName"),
                responseTime);
            if (hq.HasValue && offer.Hq != hq.Value)
                continue;
            if (best == null || offer.PricePerUnit < best.PricePerUnit ||
                (offer.PricePerUnit == best.PricePerUnit && offer.WorldId < best.WorldId))
                best = offer;
        }

        return best;
    }

    public static RegionOffer? Cheapest(IEnumerable<RegionOffer?> offers) =>
        offers.Where(offer => offer != null)
            .Select(offer => offer!)
            .OrderBy(offer => offer.PricePerUnit)
            .ThenBy(offer => offer.Region, StringComparer.Ordinal)
            .ThenBy(offer => offer.WorldId)
            .FirstOrDefault();

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static long ReadLong(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Number)
            return 0;
        if (value.TryGetInt64(out var integer))
            return integer;
        return value.TryGetDouble(out var real) && double.IsFinite(real) ? (long)Math.Floor(real) : 0;
    }

    private static int ReadInt(JsonElement element, string property, int fallback)
    {
        var value = ReadLong(element, property);
        return value > 0 && value <= int.MaxValue ? (int)value : fallback;
    }

    private static uint ReadUInt(JsonElement element, string property, uint fallback)
    {
        var value = ReadLong(element, property);
        return value > 0 && value <= uint.MaxValue ? (uint)value : fallback;
    }

    private static bool ReadBool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
}
