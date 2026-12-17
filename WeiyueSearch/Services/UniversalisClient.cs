using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using WeiyueSearch.Core;

namespace WeiyueSearch.Services;

public sealed class UniversalisException : Exception
{
    public UniversalisException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

public sealed record RegionLookup(string Region, RegionOffer? Offer, string? Error, bool? Hq = null);

public sealed record DefaultPrices(WorldQuote? Home, string? HomeError, IReadOnlyList<RegionLookup> Regions)
{
    public RegionOffer? Cheapest => UniversalisParser.Cheapest(this.Regions.Select(region => region.Offer));

    /// <summary>Cheapest NQ offer across the queried region(s).</summary>
    public RegionOffer? CheapestNq => UniversalisParser.Cheapest(
        this.Regions.Select(region => region.Offer).Where(offer => offer != null && !offer.Hq));

    /// <summary>Cheapest HQ offer across the queried region(s); null when no HQ listing exists.</summary>
    public RegionOffer? CheapestHq => UniversalisParser.Cheapest(
        this.Regions.Select(region => region.Offer).Where(offer => offer != null && offer.Hq));

    public string? CheapestWarning
    {
        get
        {
            if (!this.Regions.Any(region => region.Error != null))
                return null;
            return this.Regions.Any(region => region.Error == null)
                ? "部分国服报价查询失败，已显示成功获取的结果，请稍后刷新重试。"
                : "国服最低价查询失败，请稍后刷新重试。";
        }
    }
}

/// <summary>Universalis v2 client with a short cache and cancellation-aware requests.</summary>
public sealed class UniversalisClient : IDisposable
{
    private static readonly TimeSpan DataTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EmptyTtl = TimeSpan.FromSeconds(20);

    private readonly HttpClient http;
    private readonly WorldDirectory directory;
    private readonly QuoteCache<CacheKey, WorldQuote?> worldCache = new();
    private readonly QuoteCache<(string Region, uint ItemId), RegionOffer?> regionCache = new();
    private readonly QuoteCache<RegionCacheKey, RegionOffer?> qualityRegionCache = new();
    private readonly QuoteCache<DetailCacheKey, ListingQuote?> listingCache = new();
    private bool disposed;

    private readonly record struct CacheKey(int WorldId, uint ItemId);

    private readonly record struct RegionCacheKey(string Region, uint ItemId, bool Hq);

    private readonly record struct DetailCacheKey(string Scope, uint ItemId, bool? Hq);

    private sealed class QuoteCache<TKey, T> where TKey : notnull
    {
        private const int Capacity = 256;
        private readonly Dictionary<TKey, (T Value, DateTimeOffset Expires)> entries = new();
        private DateTimeOffset nextSweep;

        public bool TryGetFresh(TKey key, out T value)
        {
            lock (this.entries)
            {
                if (this.entries.TryGetValue(key, out var entry) && entry.Expires > DateTimeOffset.UtcNow)
                {
                    value = entry.Value;
                    return true;
                }
                this.entries.Remove(key);
                value = default!;
                return false;
            }
        }

        public void Store(TKey key, T value, bool hasData)
        {
            lock (this.entries)
            {
                var now = DateTimeOffset.UtcNow;
                if (now >= this.nextSweep || this.entries.Count >= Capacity)
                {
                    foreach (var pair in this.entries)
                        if (pair.Value.Expires <= now)
                            this.entries.Remove(pair.Key);
                    this.nextSweep = now + EmptyTtl;
                }
                if (this.entries.Count >= Capacity && !this.entries.ContainsKey(key))
                    this.entries.Remove(this.entries.MinBy(pair => pair.Value.Expires).Key);
                this.entries[key] = (value, now + (hasData ? DataTtl : EmptyTtl));
            }
        }
    }

    public UniversalisClient(WorldDirectory? directory = null, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        this.directory = directory ?? WorldDirectory.Default;
        this.http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: true);
        this.http.BaseAddress = new Uri("https://universalis.app/api/v2/");
        // Buffer the small, row-limited response under the same deadline as its headers.
        this.http.MaxResponseContentBufferSize = 8 * 1024 * 1024;
        this.http.Timeout = timeout ?? TimeSpan.FromSeconds(15);
        this.http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WeiyueSearch", "0.8.2"));
        this.http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<WorldQuote?> GetWorldAsync(int worldId, uint itemId, bool force, CancellationToken cancellationToken = default)
    {
        var key = new CacheKey(worldId, itemId);
        if (!force && this.worldCache.TryGetFresh(key, out var cached))
            return cached;

        using var response = await this.SendAsync($"{worldId}/{itemId}?listings=20&entries=0", cancellationToken).ConfigureAwait(false);
        if (response == null)
        {
            this.worldCache.Store(key, null, false);
            return null;
        }

        using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var world = this.directory.Find(worldId);
        var quote = UniversalisParser.ParseWorldQuote(json.RootElement, itemId, worldId, world?.Name);
        this.worldCache.Store(key, quote, quote.HasData);
        return quote;
    }

    public async Task<RegionOffer?> GetRegionLowestAsync(string region, uint itemId, bool force, CancellationToken cancellationToken = default)
    {
        var key = (region, itemId);
        if (!force && this.regionCache.TryGetFresh(key, out var cached))
            return cached;

        var encodedRegion = Uri.EscapeDataString(region);
        using var response = await this.SendAsync($"{encodedRegion}/{itemId}?listings=5&entries=0", cancellationToken).ConfigureAwait(false);
        if (response == null)
        {
            this.regionCache.Store(key, null, false);
            return null;
        }

        using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var offer = UniversalisParser.ParseRegionLowest(json.RootElement, region);
        this.regionCache.Store(key, offer, offer != null);
        return offer;
    }

    /// <summary>Cheapest regional listing restricted to NQ or HQ via Universalis' hq filter.</summary>
    public async Task<RegionOffer?> GetRegionLowestByQualityAsync(string region, uint itemId, bool hq, bool force, CancellationToken cancellationToken = default)
    {
        var key = new RegionCacheKey(region, itemId, hq);
        if (!force && this.qualityRegionCache.TryGetFresh(key, out var cached))
            return cached;

        var encodedRegion = Uri.EscapeDataString(region);
        var quality = hq ? "true" : "false";
        using var response = await this.SendAsync($"{encodedRegion}/{itemId}?listings=5&entries=0&hq={quality}", cancellationToken).ConfigureAwait(false);
        if (response == null)
        {
            this.qualityRegionCache.Store(key, null, false);
            return null;
        }

        using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var offer = UniversalisParser.ParseRegionLowest(json.RootElement, region, hq);
        this.qualityRegionCache.Store(key, offer, offer != null);
        return offer;
    }

    /// <summary>
    /// Detailed listings across a whole region (up to 100 rows). A null hq filter asks for
    /// both qualities; true/false restricts the query to HQ/NQ only.
    /// </summary>
    public async Task<ListingQuote?> GetRegionListingsAsync(string region, uint itemId, bool? hq, bool force, CancellationToken cancellationToken = default)
    {
        var encodedRegion = Uri.EscapeDataString(region);
        var suffix = hq.HasValue ? $"&hq={(hq.Value ? "true" : "false")}" : "";
        return await this.GetListingsCoreAsync($"region:{region}", $"{encodedRegion}/{itemId}?listings=100&entries=0{suffix}", itemId, hq, force, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Detailed listings for one world (up to 100 rows), optionally HQ/NQ-only.</summary>
    public async Task<ListingQuote?> GetWorldListingsAsync(int worldId, uint itemId, bool? hq, bool force, CancellationToken cancellationToken = default)
    {
        var suffix = hq.HasValue ? $"&hq={(hq.Value ? "true" : "false")}" : "";
        return await this.GetListingsCoreAsync($"world:{worldId}", $"{worldId}/{itemId}?listings=100&entries=0{suffix}", itemId, hq, force, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ListingQuote?> GetListingsCoreAsync(string scope, string relativeUrl, uint itemId, bool? hq, bool force, CancellationToken cancellationToken)
    {
        var key = new DetailCacheKey(scope, itemId, hq);
        if (!force && this.listingCache.TryGetFresh(key, out var cached))
            return cached;

        using var response = await this.SendAsync(relativeUrl, cancellationToken).ConfigureAwait(false);
        if (response == null)
        {
            this.listingCache.Store(key, null, false);
            return null;
        }

        using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        ListingQuote? quote;
        try
        {
            quote = UniversalisParser.ParseListings(json.RootElement, itemId, hq, this.directory);
        }
        catch (FormatException ex)
        {
            throw new UniversalisException("Universalis 返回了无法解析的数据。", ex);
        }

        this.listingCache.Store(key, quote, quote.HasData);
        return quote;
    }

    /// <summary>Home world plus the lowest NQ and HQ listings across the Chinese mainland region (国服).</summary>
    public async Task<DefaultPrices> GetDefaultsAsync(uint itemId, int homeWorldId, bool force, CancellationToken cancellationToken = default, bool supportsHq = true)
    {
        var homeTask = homeWorldId > 0
            ? this.GetWorldAsync(homeWorldId, itemId, force, cancellationToken)
            : null;
        // NQ and HQ are queried separately so a flood of cheap NQ listings can never hide
        // the cheapest HQ listing. Overseas regions are never requested here.
        var chinaNqTask = this.TryRegionAsync(WorldDirectory.ChinaRegion, itemId, false, force, cancellationToken);
        // Items that cannot be HQ are never sent an HQ query: an empty filter result for such an
        // item must not turn into a misleading warning.
        var chinaHqTask = supportsHq
            ? this.TryRegionAsync(WorldDirectory.ChinaRegion, itemId, true, force, cancellationToken)
            : null;

        WorldQuote? home = null;
        string? homeError = homeTask == null ? "暂时无法读取当前角色所在服务器，请登录角色后重试。" : null;
        if (homeTask != null)
        {
            try
            {
                home = await homeTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                homeError = DescribeError(ex);
            }
        }

        var chinaNq = await chinaNqTask.ConfigureAwait(false);
        var regions = new List<RegionLookup> { chinaNq };
        if (chinaHqTask != null)
            regions.Add(await chinaHqTask.ConfigureAwait(false));
        return new DefaultPrices(home, homeError, regions);
    }

    private async Task<RegionLookup> TryRegionAsync(string region, uint itemId, bool hq, bool force, CancellationToken cancellationToken)
    {
        try
        {
            var offer = await this.GetRegionLowestByQualityAsync(region, itemId, hq, force, cancellationToken).ConfigureAwait(false);
            return new RegionLookup(region, offer, null, hq);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new RegionLookup(region, null, DescribeError(ex), hq);
        }
    }

    private async Task<HttpResponseMessage?> SendAsync(string relativeUrl, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        HttpResponseMessage response;
        try
        {
            response = await this.http.GetAsync(relativeUrl, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UniversalisException("请求超时，请检查网络后重试。", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new UniversalisException("无法连接 Universalis，请检查网络或代理设置。", ex);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new UniversalisException(response.StatusCode == HttpStatusCode.TooManyRequests
                ? "Universalis 请求过于频繁，请稍后刷新。"
                : $"Universalis 返回错误（HTTP {status}），请稍后重试。");
        }

        return response;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new UniversalisException("Universalis 返回了无法解析的数据。", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new UniversalisException("读取 Universalis 数据时网络中断，请重试。", ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UniversalisException("读取 Universalis 数据超时，请重试。", ex);
        }
    }

    public static string DescribeError(Exception error) => error switch
    {
        UniversalisException universalis => universalis.Message,
        HttpRequestException => "无法连接 Universalis，请检查网络或代理设置。",
        JsonException => "Universalis 返回了无法解析的数据。",
        _ => "查询价格失败，请稍后重试。",
    };

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        this.http.Dispose();
    }
}
