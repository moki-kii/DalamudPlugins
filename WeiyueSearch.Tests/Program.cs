using System.Net;
using System.Text;
using System.Text.Json;
using WeiyueSearch.Core;
using WeiyueSearch.Services;

namespace WeiyueSearch.Tests;

internal static class Program
{
    // Virtual-key codes used to exercise the runtime-independent hotkey logic.
    private static class Vk
    {
        public const int LBUTTON = 0x01;
        public const int RBUTTON = 0x02;
        public const int MBUTTON = 0x04;
        public const int XBUTTON1 = 0x05;
        public const int XBUTTON2 = 0x06;
        public const int SHIFT = 0x10;
        public const int CONTROL = 0x11;
        public const int MENU = 0x12;
        public const int I = 0x49;
        public const int J = 0x4A;
        public const int F9 = 0x78;
        public const int LSHIFT = 0xA0;
        public const int RSHIFT = 0xA1;
        public const int LCONTROL = 0xA2;
        public const int RCONTROL = 0xA3;
        public const int LMENU = 0xA4;
        public const int RMENU = 0xA5;
    }

    private static int passed;
    private static readonly List<string> Failures = new();

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--live"))
            return await LiveProbe();
        var tests = new (string Name, Func<Task> Run)[]
        {
            ("品质标志、偏移编号与混合持有", Sync(TestQualityCounts)),
            ("旧缓存品质未知与重新记录", Sync(TestLegacyQuality)),
            ("库存首次确认、缺页与清空", Sync(TestStorageSync)),
            ("雇员隔离、堆叠数量与品质", Sync(TestRetainerCache)),
            ("角色隔离、磁盘恢复与损坏保护", Sync(TestStorageFiles)),
            ("索引加载期间切换搜索词", TestSearchReplacement),
            ("市场分类与搜索收录", Sync(TestMarketEligibility)),
            ("大范围检索排序、上限与取消", Sync(TestBoundedSearch)),
            ("404 缓存、强制刷新与容量淘汰", TestNegativeCache),
            ("响应正文超时与主动取消", TestBodyTimeout),
            ("文本规范化", Sync(TestNormalizer)),
            ("离线拼音词典", Sync(TestPinyinDictionary)),
            ("全拼、首字母与多音字", Sync(TestPinyinConverter)),
            ("汉字、全拼、首字母检索与排序", Sync(TestSearchIndex)),
            ("混合名称与可交易标记", Sync(TestMixedNames)),
            ("全量物品收录与不可交易物品回归", Sync(TestCatalogCoverage)),
            ("/isearch 命令构造与输入校验", Sync(TestGameCommand)),
            ("自定义键盘与鼠标热键", Sync(TestHotkey)),
            ("Universalis 单服报价解析", Sync(TestWorldParsing)),
            ("Universalis 地区最低价解析", Sync(TestRegionParsing)),
            ("Universalis 详细挂单解析（分服、品质、数量）", Sync(TestListingDetails)),
            ("国服 NQ/HQ 最低价与失败警告", Sync(TestCheapest)),
            ("本服加国服 NQ/HQ 默认报价、自选国服与缓存", TestClientRequestsAndCache),
            ("无本服、404、错误与取消", TestClientFailures),
            ("释放后拒绝请求", TestDispose),
            ("内置百科资源、索引与联动", Sync(TestItemWikiResource)),
            ("百科聚合规则与边界输入", Sync(TestItemWikiFromJson)),
            ("百科跳转历史（返回、去重与上限）", Sync(TestItemHistory)),
            ("价格与百科分栏：拖动宽度、上下限与窄窗口", Sync(TestPanelLayout)),
        };

        foreach (var (name, run) in tests)
        {
            try
            {
                await run();
                passed++;
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception ex)
            {
                Failures.Add($"{name}: {ex.Message}");
                Console.WriteLine($"FAIL  {name}: {ex}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Tests: {passed + Failures.Count}  Passed: {passed}  Failed: {Failures.Count}");
        return Failures.Count == 0 ? 0 : 1;
    }

    private static async Task<int> LiveProbe()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            using var client = new UniversalisClient();
            var home = await client.GetWorldAsync(1173, 36125, true, timeout.Token);
            Console.WriteLine($"本服 1173/36125: {(home == null ? "无记录" : $"{home.WorldName} NQ={home.LowestNq} HQ={home.LowestHq} 在售={home.ListingsCount}")}");
            var defaults = await client.GetDefaultsAsync(36125, 1173, true, timeout.Token);
            foreach (var lookup in defaults.Regions)
            {
                var o = lookup.Offer;
                var quality = lookup.Hq == true ? "HQ" : "NQ";
                Console.WriteLine($"国服 {lookup.Region} {quality}: {(o == null ? (lookup.Error ?? "暂无在售") : $"{o.PricePerUnit} {(o.Hq ? "HQ" : "NQ")} @ {o.WorldName} ({o.WorldId})")}");
            }
            var cheapest = defaults.Cheapest;
            Console.WriteLine($"国服最低 NQ: {(defaults.CheapestNq == null ? "无" : $"{defaults.CheapestNq.PricePerUnit} @ {defaults.CheapestNq.WorldName}")}; 最低 HQ: {(defaults.CheapestHq == null ? "无" : $"{defaults.CheapestHq.PricePerUnit} @ {defaults.CheapestHq.WorldName}")}");
            var custom = await client.GetWorldAsync(1183, 36125, true, timeout.Token);
            Console.WriteLine($"自选 1183/36125: {(custom == null ? "无记录" : $"{custom.WorldName} NQ={custom.LowestNq} HQ={custom.LowestHq}")}");
            var onlyChina = defaults.Regions.Count == 2 && defaults.Regions.All(lookup => lookup.Region == WorldDirectory.ChinaRegion);
            Console.WriteLine($"默认国服查询数: {defaults.Regions.Count}（NQ+HQ）；仅国服: {onlyChina}");
            return home != null && cheapest != null && custom != null && onlyChina ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"LIVE PROBE FAILED: {ex.GetType().Name}: {ex.Message}");
            if (ex.InnerException != null)
                Console.WriteLine($"  inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
            return 3;
        }
    }

    private static void TestNormalizer()
    {
        Equal("abc123", TextNormalizer.Normalize("  ＡＢＣ１２３！ "));
        Equal("传送券", TextNormalizer.Normalize("传 送 券。"));
        Equal("g1魔晶石", TextNormalizer.Normalize("G1 魔晶石"));
        Equal("", TextNormalizer.Normalize(null));
        Equal("", TextNormalizer.Normalize(" \t\n"));
        True(TextNormalizer.ContainsHan("传送券"));
        False(TextNormalizer.ContainsHan("chuansongquan"));
        True(TextNormalizer.IsHan(char.ConvertToUtf32("𠀀", 0)));
    }

    private static Func<Task> Sync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };

    private static void TestPinyinDictionary()
    {
        var data = PinyinData.LoadDefault();
        True(data.CharacterCount > 20_000, $"只加载了 {data.CharacterCount} 个汉字");
        foreach (var ch in "传送券幻象棱晶魔晶石")
            True(data.TryGetReadings(ch, out _), $"词典缺少 {ch}");
        Throws<InvalidDataException>(() => PinyinData.Parse(new StringReader("# empty\nnot a dictionary entry\n")));
    }

    private static void TestPinyinConverter()
    {
        var data = PinyinData.LoadDefault();
        var (full, initials) = PinyinConverter.Convert("传送券", data);
        Contains(full, "chuansongquan");
        Contains(initials, "csq");
        (full, initials) = PinyinConverter.Convert("幻象棱晶", data);
        Contains(full, "huanxianglengjing");
        Contains(initials, "hxlj");
        (full, initials) = PinyinConverter.Convert("", data);
        True(full.Length == 0 && initials.Length == 0);
        (full, initials) = PinyinConverter.Convert("传送A1", data);
        Contains(full, "chuansonga1");
        Contains(initials, "csa1");

        var polyphonic = PinyinData.Parse(new StringReader("957F zhang,chang\n884C xing,hang\n"));
        (full, initials) = PinyinConverter.Convert("行长", polyphonic);
        Equal(4, full.Length);
        Contains(full, "xingzhang");
        Contains(full, "hangchang");
        Contains(initials, "xz");
        Contains(initials, "hc");
        Equal(4, initials.Length);
    }

    private static void TestQualityCounts()
    {
        Dictionary<uint, int> items = new();
        StorageCache.Add(items, 42, 3);
        StorageCache.Add(items, 42, 4, hq: true);
        StorageCache.Add(items, 42, 2, collectable: true);
        StorageCache.Add(items, 1_000_042, 2, hq: true);
        StorageCache.Add(items, 500_042, 1, collectable: true);
        StorageCache.Add(items, 43, 9, hq: true);
        var snap = new StorageSnapshot("背包", DateTimeOffset.UtcNow, items, true);
        Equal(new StockCounts(3, 6, 3), snap.Lookup(42));
        Equal("NQ/HQ/收藏品", snap.Lookup(42).Format(true));
        Equal("HQ ×9", snap.Lookup(43).Format());
        False(snap.Lookup(44).Any);
        Equal(new StockCounts(Stored: 1), new StorageSnapshot(StorageCache.Cabinet,
            DateTimeOffset.UtcNow, new() { [42] = 1 }).Lookup(42));
    }

    private static void TestLegacyQuality()
    {
        var cache = JsonSerializer.Deserialize<StorageCache>(
            """{"Locations":{"bag":{"Label":"旧记录","Seen":"2026-01-01T00:00:00Z","Items":{"42":5}}}}""")!;
        Equal(new StockCounts(Unknown: 5), cache.Locations["bag"].Lookup(42));
        var now = DateTimeOffset.UtcNow;
        Dictionary<uint, int> hq = new();
        StorageCache.Add(hq, 42, 5, hq: true);
        False(cache.Observe("bag", "背包", hq, now));
        True(cache.Observe("bag", "背包", hq, now));
        var restored = JsonSerializer.Deserialize<StorageCache>(JsonSerializer.Serialize(cache))!;
        Equal(new StockCounts(Hq: 5), restored.Locations["bag"].Lookup(42));
        True(cache.Observe("bag", "背包", new() { [42] = 5 }, now));
        Equal(new StockCounts(Nq: 5), cache.Locations["bag"].Lookup(42));
    }

    private static void TestStorageSync()
    {
        var cache = new StorageCache();
        const string key = StorageCache.Saddle;
        var now = DateTimeOffset.UtcNow;
        bool Read(Dictionary<uint, int>? items) => cache.Observe(key, key, items, now);
        False(Read(null));
        False(Read(new() { [10] = 2 }));
        False(Read(new() { [10] = 3 }));
        Equal(0, cache.Locations.Count);
        True(Read(new() { [10] = 3 }));
        False(Read(new() { [10] = 3 }));
        False(Read(null));
        Equal(3, cache.Locations[key].Items[10]);
        False(Read(new()));
        cache.Close(key);
        False(Read(new()));
        Equal(3, cache.Locations[key].Items[10]);
        True(Read(new()));
        Equal(0, cache.Locations[key].Items.Count);
        True(Read(new() { [20] = 1 }));
        False(Read(new()));
        False(Read(new() { [20] = 1 }));
        False(Read(new()));
        Equal(1, cache.Locations[key].Items[20]);
    }

    private static void TestRetainerCache()
    {
        var cache = new StorageCache();
        var now = DateTimeOffset.UtcNow;
        var a = StorageCache.Retainer(1);
        var b = StorageCache.Retainer(2);
        Dictionary<uint, int> items = new();
        StorageCache.Add(items, 10, 3);
        StorageCache.Add(items, 1_000_010, 2);
        StorageCache.Add(items, 500_010, 1);
        StorageCache.Add(items, 0, 12);
        StorageCache.Add(items, 11, 0);
        Equal(3, items.Count);
        False(cache.Observe(a, "A", items, now));
        True(cache.Observe(a, "A", items, now));
        cache.Close(a);
        False(cache.Observe(b, "B", items, now));
        False(cache.Observe(b, "B", new() { [11] = 1 }, now));
        True(cache.Observe(b, "B", new() { [11] = 1 }, now));
        Equal(new StockCounts(3, 2, 1), cache.Locations[a].Lookup(10));
        False(cache.Locations[b].Items.ContainsKey(10));
        True(cache.Observe(b, "新名字", new() { [11] = 2 }, now));
        Equal(2, cache.Locations.Count);
        Equal("新名字", cache.Locations[b].Label);
    }

    private static void TestStorageFiles()
    {
        var dir = Directory.CreateTempSubdirectory("WeiyueSearch-");
        try
        {
            var file = StorageCache.FileFor(dir.FullName, 1);
            var other = StorageCache.FileFor(dir.FullName, 2);
            var now = DateTimeOffset.UtcNow;
            var cache = new StorageCache();
            foreach (var key in new[] { StorageCache.Cabinet, StorageCache.Dresser, StorageCache.Premium })
            {
                cache.Observe(key, key, new() { [21] = 1 }, now);
                cache.Observe(key, key, new() { [21] = 1 }, now);
            }
            var snapshot = cache.Copy();
            cache.Observe(StorageCache.Premium, StorageCache.Premium, new() { [22] = 1 }, now);
            snapshot.Save(file);
            var loaded = StorageCache.Load(file);
            Equal(3, loaded.Locations.Count);
            Equal(1, loaded.Locations[StorageCache.Premium].Items[21]);
            Equal(now, loaded.Locations[StorageCache.Dresser].Seen);
            Equal(0, StorageCache.Load(other).Locations.Count);
            cache.Save(file);
            False(StorageCache.Load(file).Locations[StorageCache.Premium].Items.ContainsKey(21));
            False(File.Exists(file + ".tmp"));
            File.WriteAllText(file, """{"Locations":null}""");
            Throws<InvalidDataException>(() => StorageCache.Load(file));
        }
        finally { dir.Delete(true); }
    }

    private static async Task TestSearchReplacement()
    {
        var ready = new TaskCompletionSource<SearchIndex>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var old = new CancellationTokenSource();
        var first = SearchIndex.SearchAsync(ready.Task, "传送", 200, old.Token);
        old.Cancel();
        var latest = SearchIndex.SearchAsync(ready.Task, "hxy", 200, CancellationToken.None);
        ready.SetResult(new SearchIndex(new[] { Item(1, "传送券"), Item(2, "幻想药") }));
        await ThrowsAsync<OperationCanceledException>(() => first);
        Equal(2u, (await latest).Hits.Single().Item.Id);
    }

    private static void TestMarketEligibility()
    {
        True(ItemCatalog.IsSearchable(1, "测试物品"));
        False(ItemCatalog.IsMarketable(false, 0));
        False(ItemCatalog.IsMarketable(true, 1));
        True(ItemCatalog.IsMarketable(false, 1));
    }

    private static void TestBoundedSearch()
    {
        var items = Enumerable.Range(1, 3000).Reverse()
            .Select(i => Item((uint)i, (i % 2 == 0 ? "传送券" : "返回传送券") + i)).ToArray();
        var index = new SearchIndex(items);
        foreach (var text in new[] { "传", "c", "csq", "chuansong", "传送券24" })
        {
            var all = index.Search(text, items.Length);
            var limited = index.Search(text, 200);
            Equal(all.TotalMatches, limited.TotalMatches);
            True(all.Hits.OrderBy(h => h.Rank).ThenBy(h => h.Item.Name.Length)
                .ThenBy(h => h.Item.Id).Take(200).SequenceEqual(limited.Hits));
        }
        Equal(3000, index.Search("传").TotalMatches);
        Throws<OperationCanceledException>(() => index.Search("c", 200, new CancellationToken(true)));
    }

    private static async Task TestNegativeCache()
    {
        var calls = 0;
        using var client = new UniversalisClient(handler: new StubHandler((_, _) =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        for (var i = 0; i < 100; i++)
        {
            Equal(null, await client.GetRegionListingsAsync("中国", 404, null, false));
            Equal(null, await client.GetWorldAsync(1173, 404, false));
            Equal(null, await client.GetRegionLowestByQualityAsync("中国", 404, true, false));
            Equal(null, await client.GetRegionLowestAsync("中国", 404, false));
        }
        Equal(4, calls);
        await client.GetRegionListingsAsync("中国", 404, null, true);
        Equal(5, calls);
        await Task.Delay(10);
        for (uint id = 1; id <= 256; id++)
            await client.GetWorldAsync(1173, id, false);
        await client.GetWorldAsync(1173, 404, false);
        Equal(262, calls);
    }

    private sealed class SlowBody : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => Task.Delay(3000);
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
            => Task.Delay(3000, token);
    }

    private static async Task TestBodyTimeout()
    {
        using var client = new UniversalisClient(handler: new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new SlowBody() }),
            timeout: TimeSpan.FromMilliseconds(250));
        var error = await ThrowsAsync<UniversalisException>(() => client.GetWorldAsync(1173, 1, false));
        True(error.Message.Contains("超时"));
        using var cts = new CancellationTokenSource(30);
        await ThrowsAsync<OperationCanceledException>(() => client.GetWorldAsync(1173, 1, false, cts.Token));
    }

    private static void TestSearchIndex()
    {
        var items = new[]
        {
            Item(1, "传送券"),
            Item(2, "传送网使用券"),
            Item(3, "幻想药"),
            Item(4, "传送票"),
            Item(5, "返回传送"),
            Item(6, "莫古力邮差"),
        };
        var index = new SearchIndex(items);
        Equal(6, index.Count);

        var r = index.Search("传送券");
        Equal(1UL, r.Hits[0].Item.Id);
        Equal(0, r.Hits[0].Rank);

        r = index.Search("传送");
        Equal(4, r.TotalMatches);
        Equal(1UL, r.Hits[0].Item.Id);
        Equal(20, r.Hits[0].Rank);
        True(r.Hits.Take(3).All(h => h.Rank == 20));
        True(r.Hits.Any(h => h.Item.Id == 5 && h.Rank == 50));

        r = index.Search("传送网");
        Equal(1, r.TotalMatches);
        Equal(2UL, r.Hits[0].Item.Id);

        r = index.Search("csq");
        Equal(1UL, r.Hits[0].Item.Id);
        Equal(10, r.Hits[0].Rank);
        Equal(r.TotalMatches, r.Hits.Count);
        Contains(r.Hits.Select(h => h.Item.Name).ToArray(), "传送券");

        r = index.Search("CSQ");
        Equal(1UL, r.Hits[0].Item.Id);
        r = index.Search("  ＣＳＱ！ ");
        Equal(1UL, r.Hits[0].Item.Id);

        r = index.Search("chuansongquan");
        Equal(1UL, r.Hits[0].Item.Id);
        Equal(1, r.Hits[0].Rank);
        r = index.Search("CHUANSONG");
        Equal(4, r.TotalMatches);
        True(r.Hits.Take(3).All(h => h.Rank == 30));
        Equal(1UL, r.Hits[0].Item.Id);
        True(r.Hits.Any(h => h.Item.Id == 5 && h.Rank == 60));

        r = index.Search("huanxiangyao");
        Equal(3UL, r.Hits[0].Item.Id);
        Equal(1, r.Hits[0].Rank);
        r = index.Search("hxy");
        Equal(3UL, r.Hits[0].Item.Id);
        Equal(10, r.Hits[0].Rank);
        r = index.Search("xiangyao");
        Equal(3UL, r.Hits[0].Item.Id);
        Equal(60, r.Hits[0].Rank);

        r = index.Search("mglyc");
        Equal(6UL, r.Hits[0].Item.Id);
        r = index.Search("moguli");
        Equal(6UL, r.Hits[0].Item.Id);
        Equal(30, r.Hits[0].Rank);

        Equal(0, index.Search("").TotalMatches);
        Equal(0, index.Search("   ").TotalMatches);
        Equal(0, index.Search(null).TotalMatches);
        Equal(0, index.Search("不存在的物品").TotalMatches);
        Equal(0, index.Search("zzzzzz").TotalMatches);
        Equal(0, index.Search("传送", 0).TotalMatches);
        r = index.Search("传送", 2);
        Equal(4, r.TotalMatches);
        Equal(2, r.Hits.Count);
        r = index.Search("传送", 500);
        Equal(4, r.Hits.Count);
    }

    private static void TestMixedNames()
    {
        var index = new SearchIndex(new[]
        {
            Item(10, "T恤", true),
            Item(11, "G1 魔晶石", true),
            Item(12, "不可交易的幻象棱晶", false),
        });
        var r = index.Search("txu");
        Equal(10UL, r.Hits[0].Item.Id);
        r = index.Search("tx");
        Equal(10UL, r.Hits[0].Item.Id);
        Equal(10, r.Hits[0].Rank);
        r = index.Search("g1");
        Equal(11UL, r.Hits[0].Item.Id);
        r = index.Search("g1mjs");
        Equal(11UL, r.Hits[0].Item.Id);
        Equal(10, r.Hits[0].Rank);
        r = index.Search("mojingshi");
        True(r.Hits.Any(h => h.Item.Id == 11));
        r = index.Search("不可交易");
        Equal(12UL, r.Hits[0].Item.Id);
        False(r.Hits[0].Item.Marketable);
        r = index.Search("hxlj");
        False(r.Hits[0].Item.Marketable);
    }

    private static void TestCatalogCoverage()
    {
        // 惰性晶簇 (18030) and 幻想药 (6221) have ItemSearchCategory 0 in the CN sheet.
        // Neither is marketable; both must still be indexed and searchable.
        True(ItemCatalog.IsSearchable(18030, "惰性晶簇"));
        True(ItemCatalog.IsSearchable(6221, "幻想药"));
        False(ItemCatalog.IsSearchable(0, "无效行"));
        False(ItemCatalog.IsSearchable(1, ""));
        False(ItemCatalog.IsSearchable(1, " \t "));
        False(ItemCatalog.IsSearchable(1, null));

        var index = new SearchIndex(new[]
        {
            Item(18030, "惰性晶簇", marketable: false),
            Item(6221, "幻想药", marketable: false),
            Item(43942, "惰性多棱晶簇", marketable: false),
        });
        Equal(3, index.Count);

        var r = index.Search("惰性");
        Equal(18030UL, r.Hits[0].Item.Id);
        Equal(20, r.Hits[0].Rank);
        True(r.Hits.Any(h => h.Item.Id == 43942));
        False(r.Hits[0].Item.Marketable);

        r = index.Search("dxjc");
        Equal(18030UL, r.Hits[0].Item.Id);
        Equal(10, r.Hits[0].Rank);
        r = index.Search("duoxingjingcu");
        Equal(18030UL, r.Hits[0].Item.Id);
        Equal(1, r.Hits[0].Rank);
        r = index.Search("dxdljc");
        True(r.Hits.Any(h => h.Item.Id == 43942));

        r = index.Search("幻想药");
        Equal(6221UL, r.Hits[0].Item.Id);
        Equal(0, r.Hits[0].Rank);
        r = index.Search("huanxiangyao");
        Equal(6221UL, r.Hits[0].Item.Id);
        Equal(1, r.Hits[0].Rank);
        r = index.Search("hxy");
        Equal(6221UL, r.Hits[0].Item.Id);
        Equal(10, r.Hits[0].Rank);
        False(r.Hits[0].Item.Marketable);
    }

    private static void TestGameCommand()
    {
        Equal("/isearch 传送券", GameCommand.BuildISearch("传送券"));
        Equal("/isearch 传送券", GameCommand.BuildISearch("  传送券 \t"));
        Equal("/isearch G1 魔晶石", GameCommand.BuildISearch("G1 魔晶石"));
        Throws<ArgumentException>(() => GameCommand.BuildISearch(""));
        Throws<ArgumentException>(() => GameCommand.BuildISearch("   "));
        Throws<ArgumentException>(() => GameCommand.BuildISearch("传送\n/say 注入"));
        Throws<ArgumentException>(() => GameCommand.BuildISearch("传送\0券"));
        Throws<ArgumentException>(() => GameCommand.BuildISearch("传送\r券"));
    }

    private static Func<int, bool> Down(params int[] keys) => key => keys.Contains(key);

    private static void TestHotkey()
    {
        var hotkey = HotkeyLogic.Default;
        Equal(0x49, hotkey.KeyCode);
        True(hotkey.Alt);
        False(hotkey.Ctrl || hotkey.Shift || hotkey.Win);
        Equal("Alt + I", HotkeyLogic.Format(hotkey));
        True(HotkeyLogic.IsPressed(hotkey, Down(Vk.MENU, Vk.I)));
        True(HotkeyLogic.IsPressed(hotkey, Down(Vk.RMENU, Vk.I)));
        False(HotkeyLogic.IsPressed(hotkey, Down(Vk.I)));
        False(HotkeyLogic.IsPressed(hotkey, Down(Vk.LCONTROL, Vk.I)));
        False(HotkeyLogic.IsPressed(hotkey, Down(Vk.MENU, Vk.J)));
        False(HotkeyLogic.IsPressed(hotkey, Down(Vk.MENU, Vk.LCONTROL, Vk.I)));

        var mouse = new HotkeyConfig { KeyCode = (int)Vk.XBUTTON1, Ctrl = true, Alt = false, Shift = true };
        Equal("Ctrl + Shift + 鼠标侧键 1", HotkeyLogic.Format(mouse));
        True(HotkeyLogic.IsPressed(mouse, Down(Vk.LCONTROL, Vk.RSHIFT, Vk.XBUTTON1)));
        False(HotkeyLogic.IsPressed(mouse, Down(Vk.CONTROL, Vk.XBUTTON1)));
        False(HotkeyLogic.IsPressed(mouse, Down(Vk.LCONTROL, Vk.SHIFT)));

        var rightButton = new HotkeyConfig { KeyCode = (int)Vk.RBUTTON, Alt = false };
        Equal("鼠标右键", HotkeyLogic.Format(rightButton));
        True(HotkeyLogic.IsPressed(rightButton, Down(Vk.RBUTTON)));
        False(HotkeyLogic.IsPressed(rightButton, Down(Vk.RBUTTON, Vk.SHIFT)));

        var f9 = new HotkeyConfig { KeyCode = (int)Vk.F9, Alt = false };
        Equal("F9", HotkeyLogic.Format(f9));
        True(HotkeyLogic.IsPressed(f9, Down(Vk.F9)));
        False(HotkeyLogic.IsPressed(f9, Down(Vk.MENU, Vk.F9)));

        var captured = HotkeyLogic.TryCapture(Down(Vk.LMENU, Vk.LCONTROL, Vk.XBUTTON1));
        NotEqual(null, captured);
        Equal((int)Vk.XBUTTON1, captured!.KeyCode);
        True(captured.Ctrl && captured.Alt);
        False(captured.Shift || captured.Win);
        captured = HotkeyLogic.TryCapture(Down(Vk.SHIFT, Vk.F9));
        Equal((int)Vk.F9, captured!.KeyCode);
        True(captured.Shift);
        False(captured.Ctrl || captured.Alt || captured.Win);
        Equal(null, HotkeyLogic.TryCapture(Down(Vk.LSHIFT, Vk.RMENU)));
        Equal(null, HotkeyLogic.TryCapture(Down()));
        False(HotkeyLogic.AnyTriggerDown(Down(Vk.LSHIFT, Vk.MENU)));
        True(HotkeyLogic.AnyTriggerDown(Down(Vk.LSHIFT, Vk.XBUTTON2)));

        True(HotkeyLogic.IsAllowedTrigger((int)Vk.I));
        True(HotkeyLogic.IsAllowedTrigger((int)Vk.LBUTTON));
        False(HotkeyLogic.IsAllowedTrigger(0));
        False(HotkeyLogic.IsAllowedTrigger(255));
        False(HotkeyLogic.IsAllowedTrigger((int)Vk.MENU));
        False(HotkeyLogic.IsAllowedTrigger((int)Vk.LCONTROL));
        False(HotkeyLogic.IsAllowedTrigger(int.MaxValue));

        var invalid = HotkeyLogic.Sanitize(new HotkeyConfig { KeyCode = 0 });
        Equal("Alt + I", HotkeyLogic.Format(invalid));
        var custom = new HotkeyConfig { KeyCode = (int)Vk.F9, Shift = true, Alt = false };
        var sanitized = HotkeyLogic.Sanitize(custom);
        Equal("Shift + F9", HotkeyLogic.Format(sanitized));
        NotEqual(custom, sanitized);
        NotEqual(HotkeyLogic.Default, invalid);

        // Dalamud only tracks a subset of virtual keys. The plugin passes that runtime
        // allowance set to Sanitize and guards its key callback with it.
        var readable = new HashSet<int>
        {
            Vk.I, Vk.F9, Vk.MBUTTON, Vk.XBUTTON1, Vk.XBUTTON2,
            Vk.SHIFT, Vk.CONTROL, Vk.MENU, Vk.LSHIFT, Vk.RSHIFT, Vk.LCONTROL, Vk.RMENU,
        };
        Equal("Shift + F9", HotkeyLogic.Format(HotkeyLogic.Sanitize(custom, readable)));
        Equal("Alt + I", HotkeyLogic.Format(HotkeyLogic.Sanitize(rightButton, readable)));
        var unsupported = new HotkeyConfig { KeyCode = Vk.J, Alt = false };
        Equal("Alt + I", HotkeyLogic.Format(HotkeyLogic.Sanitize(unsupported, readable)));
        var sideButton = new HotkeyConfig { KeyCode = Vk.XBUTTON2, Alt = false };
        Equal("鼠标侧键 2", HotkeyLogic.Format(HotkeyLogic.Sanitize(sideButton, readable)));
        Func<int, bool> readableDown = code => readable.Contains(code) && code == Vk.RBUTTON;
        False(HotkeyLogic.AnyTriggerDown(readableDown));
        Equal(null, HotkeyLogic.TryCapture(readableDown));
        readableDown = code => readable.Contains(code) && (code == Vk.MENU || code == Vk.XBUTTON1);
        True(HotkeyLogic.AnyTriggerDown(readableDown));
        var capturedMouse = HotkeyLogic.TryCapture(readableDown);
        NotEqual(null, capturedMouse);
        Equal("Alt + 鼠标侧键 1", HotkeyLogic.Format(capturedMouse));
    }

    private static void TestWorldParsing()
    {
        using var doc = JsonDocument.Parse("""
            {
              "itemID": 36125, "worldID": 1173, "worldName": "宇宙和音",
              "lastUploadTime": 1700000000000, "hasData": true,
              "minPrice": 1200, "minPriceNQ": 1200, "minPriceHQ": 1500, "listingsCount": 17,
              "listings": [
                {"pricePerUnit":1500,"quantity":1,"hq":true,"worldID":1173,"worldName":"宇宙和音","retainerName":"甲"},
                {"pricePerUnit":1200,"quantity":5,"hq":false,"worldID":1173,"worldName":"宇宙和音","retainerName":"乙"},
                {"pricePerUnit":0,"quantity":1,"hq":false}
              ]
            }
            """);
        var q = UniversalisParser.ParseWorldQuote(doc.RootElement, 36125, 1173);
        Equal(36125U, q.ItemId);
        Equal(1173, q.WorldId);
        Equal("宇宙和音", q.WorldName);
        True(q.HasData);
        Equal(1200L, q.MinPrice);
        Equal(1200L, q.LowestNq);
        Equal(1500L, q.LowestHq);
        Equal(1200L, q.LowestAny);
        Equal(17, q.ListingsCount);
        Equal(1700000000000L, q.LastUploadTime);
        Equal(2, q.Listings.Count);
        Equal("乙", q.Listings[1].RetainerName);
        True(q.Listings[0].Hq);
        Equal(5, q.Listings[1].Quantity);

        using var fallback = JsonDocument.Parse("""
            {"minPrice":0,"minPriceNQ":0,"minPriceHQ":0,"listingsCount":0,
             "listings":[{"pricePerUnit":5000,"quantity":3,"hq":true,"worldID":1173,"worldName":"宇宙和音"}]}
            """);
        q = UniversalisParser.ParseWorldQuote(fallback.RootElement, 99, 1173, "本服");
        True(q.HasData);
        Equal("本服", q.WorldName);
        Equal(5000L, q.MinPrice);
        Equal(0L, q.MinPriceNq);
        Equal(5000L, q.MinPriceHq);
        Equal(null, q.LowestNq);
        Equal(5000L, q.LowestHq);
        Equal(1, q.ListingsCount);
        Equal(99U, q.ItemId);

        using var nested = JsonDocument.Parse("""
            {"items":{"5333":{"itemID":5333,"worldID":1173,"worldName":"宇宙和音","hasData":true,
             "minPrice":99,"minPriceNQ":0,"minPriceHQ":99,"listingsCount":1,
             "listings":[{"pricePerUnit":99,"quantity":2,"hq":true}]}}}
            """);
        q = UniversalisParser.ParseWorldQuote(nested.RootElement, 5333, 1173);
        Equal(5333U, q.ItemId);
        Equal(99L, q.LowestHq);
        Equal(null, q.LowestNq);
        Equal("宇宙和音", q.Listings[0].WorldName);
        Equal(1173, q.Listings[0].WorldId);

        using var empty = JsonDocument.Parse("""{"itemID":1,"hasData":false,"listings":[],"minPrice":0}""");
        q = UniversalisParser.ParseWorldQuote(empty.RootElement, 1, 1173);
        False(q.HasData);
        Equal(null, q.LowestAny);
        Throws<FormatException>(() => UniversalisParser.ParseWorldQuote(JsonDocument.Parse("[]").RootElement, 1, 1));
    }

    private static void TestRegionParsing()
    {
        using var doc = JsonDocument.Parse("""
            {"itemID":36125,"worldID":0,"worldName":"","lastUploadTime":1700000000123,
             "listings":[
               {"pricePerUnit":130000,"quantity":2,"hq":true,"worldID":1186,"worldName":"神意之地","retainerName":"丙"},
               {"pricePerUnit":79999,"quantity":1,"hq":false,"worldID":1173,"worldName":"宇宙和音","retainerName":"甲"},
               {"pricePerUnit":79999,"quantity":5,"hq":true,"worldID":1183,"worldName":"银泪湖","retainerName":"乙"},
               {"pricePerUnit":0,"quantity":1,"hq":false}
             ]}
            """);
        var offer = UniversalisParser.ParseRegionLowest(doc.RootElement, "中国")!;
        Equal("中国", offer.Region);
        Equal(79999L, offer.PricePerUnit);
        False(offer.Hq);
        Equal(1173, offer.WorldId);
        Equal("宇宙和音", offer.WorldName);
        Equal("甲", offer.RetainerName);
        Equal(1700000000123L, offer.LastUploadTime);

        var cheapestNq = UniversalisParser.ParseRegionLowest(doc.RootElement, "中国", hq: false)!;
        Equal(79999L, cheapestNq.PricePerUnit);
        False(cheapestNq.Hq);
        Equal(1173, cheapestNq.WorldId);
        var cheapestHq = UniversalisParser.ParseRegionLowest(doc.RootElement, "中国", hq: true)!;
        Equal(79999L, cheapestHq.PricePerUnit);
        True(cheapestHq.Hq);
        Equal(1183, cheapestHq.WorldId);
        Equal("银泪湖", cheapestHq.WorldName);
        Equal("乙", cheapestHq.RetainerName);

        using var fallback = JsonDocument.Parse("""
            {"worldID":1173,"worldName":"宇宙和音","hasData":true,"lastUploadTime":42,"listings":[{"pricePerUnit":5,"hq":true}]}
            """);
        offer = UniversalisParser.ParseRegionLowest(fallback.RootElement, "中国")!;
        Equal("宇宙和音", offer.WorldName);
        True(offer.Hq);
        Equal(42L, offer.LastUploadTime);
        Equal(null, UniversalisParser.ParseRegionLowest(fallback.RootElement, "中国", hq: false));
        Equal(42L, UniversalisParser.ParseRegionLowest(fallback.RootElement, "中国", hq: true)!.LastUploadTime);

        using var empty = JsonDocument.Parse("""{"hasData":false,"listings":[]}""");
        Equal(null, UniversalisParser.ParseRegionLowest(empty.RootElement, "中国"));
        using var noListings = JsonDocument.Parse("""{"hasData":false}""");
        Equal(null, UniversalisParser.ParseRegionLowest(noListings.RootElement, "中国"));
        using var array = JsonDocument.Parse("[]");
        Equal(null, UniversalisParser.ParseRegionLowest(array.RootElement, "中国"));
    }

    private static void TestCheapest()
    {
        var china = new RegionOffer("中国", 79999, false, 1173, "宇宙和音", null, 1);
        var chinaHigher = new RegionOffer("中国", 90000, true, 1183, "银泪湖", null, 2);
        Equal(79999L, UniversalisParser.Cheapest(new RegionOffer?[] { null, chinaHigher, china })!.PricePerUnit);
        Equal("中国", UniversalisParser.Cheapest(new RegionOffer?[] { chinaHigher, china })!.Region);
        Equal(90000L, UniversalisParser.Cheapest(new RegionOffer?[] { chinaHigher })!.PricePerUnit);
        Equal(null, UniversalisParser.Cheapest(Array.Empty<RegionOffer?>()));
        var ok = new DefaultPrices(null, null, new[] { new RegionLookup("中国", china, null) });
        Equal(china, ok.Cheapest);
        Equal(china, ok.CheapestNq);
        Equal(null, ok.CheapestHq);
        Equal(null, ok.CheapestWarning);
        var both = new DefaultPrices(null, null, new[]
        {
            new RegionLookup("中国", china, null, false),
            new RegionLookup("中国", chinaHigher, null, true),
        });
        Equal(china, both.CheapestNq);
        Equal(chinaHigher, both.CheapestHq);
        Equal(china, both.Cheapest);
        var noOffer = new DefaultPrices(null, "本服失败", new[] { new RegionLookup("中国", null, null) });
        Equal(null, noOffer.Cheapest);
        Equal(null, noOffer.CheapestWarning);
        var failed = new DefaultPrices(null, "本服失败", new[] { new RegionLookup("中国", null, "请求超时") });
        Equal(null, failed.Cheapest);
        True(failed.CheapestWarning!.Contains("国服最低价查询失败"), failed.CheapestWarning);
        var halfFailed = new DefaultPrices(null, null, new[]
        {
            new RegionLookup("中国", china, null, false),
            new RegionLookup("中国", null, "请求超时", true),
        });
        Equal(china, halfFailed.CheapestNq);
        Equal(null, halfFailed.CheapestHq);
        NotEqual(null, halfFailed.CheapestWarning);
        Equal("部分国服报价查询失败，已显示成功获取的结果，请稍后刷新重试。", halfFailed.CheapestWarning);
    }

    private static async Task TestClientRequestsAndCache()
    {
        var directory = WorldDirectory.Default;
        True(directory.Regions.Count >= 5, $"只内置了 {directory.Regions.Count} 个地区");
        Equal(7, directory.Regions.Count);
        True(directory.Find(1173)?.Name == "宇宙和音");
        True(directory.DataCenters.Count > 5);
        True(directory.Worlds.All(w => directory.Find(w.Id) == w));

        var requests = new List<string>();
        var handler = new StubHandler((request, _) =>
        {
            var url = request.RequestUri!.OriginalString;
            lock (requests) requests.Add(url);
            if (url.Contains("/1173/"))
                return Json("""
                    {"itemID":36125,"worldID":1173,"worldName":"宇宙和音","hasData":true,
                     "minPriceNQ":120000,"minPriceHQ":150000,"minPrice":120000,"listingsCount":8,"lastUploadTime":123,
                     "listings":[{"pricePerUnit":120000,"quantity":1,"hq":false,"worldID":1173,"worldName":"宇宙和音"}]}
                    """);
            if (url.Contains("/1183/"))
                return Json("""
                    {"itemID":36125,"worldID":1183,"worldName":"银泪湖","hasData":true,
                     "minPriceNQ":88888,"minPriceHQ":0,"minPrice":88888,"listingsCount":1,"lastUploadTime":321,
                     "listings":[{"pricePerUnit":88888,"quantity":2,"hq":false,"worldID":1183,"worldName":"银泪湖"}]}
                    """);
            if (url.Contains("/" + Uri.EscapeDataString(WorldDirectory.ChinaRegion) + "/"))
                return Json("""
                    {"itemID":36125,"worldID":1183,"worldName":"银泪湖","hasData":true,"lastUploadTime":456,
                     "listings":[{"pricePerUnit":10010,"quantity":1,"hq":true,"worldID":1183,"worldName":"银泪湖","retainerName":"高"},
                                 {"pricePerUnit":10000,"quantity":2,"hq":false,"worldID":1183,"worldName":"银泪湖","retainerName":"低"}]}
                    """);
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });
        using var client = new UniversalisClient(directory, handler);
        var result = await client.GetDefaultsAsync(36125, 1173, force: false);
        Equal(3, requests.Count);
        True(requests.Contains("https://universalis.app/api/v2/1173/36125?listings=20&entries=0"));
        True(requests.Contains("https://universalis.app/api/v2/%E4%B8%AD%E5%9B%BD/36125?listings=5&entries=0&hq=false"));
        True(requests.Contains("https://universalis.app/api/v2/%E4%B8%AD%E5%9B%BD/36125?listings=5&entries=0&hq=true"));
        True(requests.All(url => url.Contains("/1173/") || url.Contains("/%E4%B8%AD%E5%9B%BD/")), string.Join(" | ", requests));
        Equal(null, result.HomeError);
        Equal("宇宙和音", result.Home!.WorldName);
        Equal(120000L, result.Home.LowestNq);
        Equal(150000L, result.Home.LowestHq);
        Equal(null, result.CheapestWarning);
        Equal(2, result.Regions.Count);
        Equal(WorldDirectory.ChinaRegion, result.Regions[0].Region);
        Equal(null, result.Regions[0].Error);
        Equal(false, result.Regions[0].Hq);
        Equal(WorldDirectory.ChinaRegion, result.Regions[1].Region);
        Equal(null, result.Regions[1].Error);
        Equal(true, result.Regions[1].Hq);
        Equal(10000L, result.Cheapest!.PricePerUnit);
        Equal("银泪湖", result.Cheapest.WorldName);
        Equal("低", result.Cheapest.RetainerName);
        False(result.Cheapest.Hq);
        Equal(456L, result.Cheapest.LastUploadTime);
        Equal(WorldDirectory.ChinaRegion, result.Cheapest.Region);
        Equal(10000L, result.CheapestNq!.PricePerUnit);
        False(result.CheapestNq.Hq);
        Equal("低", result.CheapestNq.RetainerName);
        Equal(10010L, result.CheapestHq!.PricePerUnit);
        True(result.CheapestHq.Hq);
        Equal("高", result.CheapestHq.RetainerName);
        Equal(456L, result.CheapestHq.LastUploadTime);

        await client.GetDefaultsAsync(36125, 1173, force: false);
        Equal(3, requests.Count);

        var custom = await client.GetWorldAsync(1183, 36125, force: false);
        Equal(1183, custom!.WorldId);
        Equal("银泪湖", custom.WorldName);
        Equal(88888L, custom.LowestNq);
        True(requests.Contains("https://universalis.app/api/v2/1183/36125?listings=20&entries=0"));
        await client.GetWorldAsync(1183, 36125, force: false);
        Equal(4, requests.Count);

        await client.GetDefaultsAsync(36125, 1173, force: true);
        Equal(7, requests.Count);
        True(requests.All(url => url.Contains("/1173/") || url.Contains("/1183/") || url.Contains("/%E4%B8%AD%E5%9B%BD/")), string.Join(" | ", requests));
        Equal(2, requests.Count(url => url.Contains("hq=true")));
        Equal(2, requests.Count(url => url.Contains("hq=false")));

        // Items without an HQ variant only need the home world and region NQ quotes.
        requests.Clear();
        using (var nqOnlyClient = new UniversalisClient(directory, handler))
        {
            var nqOnly = await nqOnlyClient.GetDefaultsAsync(36125, 1173, force: false, supportsHq: false);
            Equal(2, requests.Count);
            True(requests.Contains("https://universalis.app/api/v2/1173/36125?listings=20&entries=0"));
            True(requests.Contains("https://universalis.app/api/v2/%E4%B8%AD%E5%9B%BD/36125?listings=5&entries=0&hq=false"));
            False(requests.Any(url => url.Contains("hq=true")));
            Equal(1, nqOnly.Regions.Count);
            Equal(null, nqOnly.CheapestWarning);
            NotEqual(null, nqOnly.CheapestNq);
            Equal(null, nqOnly.CheapestHq);
        }
    }

    private static async Task TestClientFailures()
    {
        var directory = WorldDirectory.Default;
        var requests = new List<string>();
        var chinaOffline = true;
        var handler = new StubHandler((request, _) =>
        {
            var url = request.RequestUri!.OriginalString;
            lock (requests) requests.Add(url);
            if (url.Contains("/1173/36125"))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            if (url.Contains("/1173/404"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (url.Contains("/1173/429"))
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            if (url.Contains("/1173/50000001"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{not json", Encoding.UTF8, "application/json") };
            if (url.Contains("/1173/50000002"))
                throw new TaskCanceledException("simulated timeout");
            if (url.Contains("/1173/50000003"))
                throw new HttpRequestException("simulated offline");
            if (url.Contains("/1183/"))
                return Json("""{"itemID":1,"worldID":1183,"worldName":"银泪湖","hasData":true,"minPrice":700,"listings":[]}""");
            if (url.Contains("/9999/"))
                return Json("""{"itemID":1,"hasData":true,"minPrice":700,"listings":[]}""");
            if (url.Contains("/" + Uri.EscapeDataString("中国") + "/"))
            {
                if (chinaOffline)
                    throw new HttpRequestException("region offline");
                return Json("""
                    {"itemID":36125,"worldID":1173,"worldName":"宇宙和音","hasData":true,"lastUploadTime":9,
                     "listings":[{"pricePerUnit":650,"quantity":2,"hq":true,"worldID":1173,"worldName":"宇宙和音","retainerName":"国服HQ卖家"},
                                 {"pricePerUnit":500,"quantity":5,"hq":false,"worldID":1173,"worldName":"宇宙和音","retainerName":"国服卖家"}]}
                    """);
            }
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });
        using var client = new UniversalisClient(directory, handler);

        var result = await client.GetDefaultsAsync(36125, 1173, false);
        Equal(3, requests.Count);
        True(requests.All(url => url.Contains("/1173/") || url.Contains("/%E4%B8%AD%E5%9B%BD/")), string.Join(" | ", requests));
        NotEqual(null, result.HomeError);
        True(result.HomeError!.Contains("500"), result.HomeError);
        Equal(null, result.Home);
        NotEqual(null, result.CheapestWarning);
        Equal(null, result.Cheapest);
        Equal(2, result.Regions.Count);
        Equal("中国", result.Regions[0].Region);
        True(result.Regions[0].Error != null && result.Regions[0].Offer == null);
        True(result.Regions[1].Error != null && result.Regions[1].Offer == null);

        requests.Clear();
        chinaOffline = false;
        var noHome = await client.GetDefaultsAsync(36125, 0, true);
        Equal(2, requests.Count);
        True(requests.All(url => url.Contains("/%E4%B8%AD%E5%9B%BD/")), string.Join(" | ", requests));
        True(noHome.HomeError!.Contains("登录"));
        Equal(null, noHome.CheapestWarning);
        Equal("中国", noHome.Cheapest!.Region);
        Equal(500L, noHome.Cheapest.PricePerUnit);
        Equal("宇宙和音", noHome.Cheapest.WorldName);
        Equal("国服卖家", noHome.Cheapest.RetainerName);
        Equal(9L, noHome.Cheapest.LastUploadTime);
        Equal(500L, noHome.CheapestNq!.PricePerUnit);
        Equal(650L, noHome.CheapestHq!.PricePerUnit);
        True(noHome.CheapestHq.Hq);
        Equal("国服HQ卖家", noHome.CheapestHq.RetainerName);

        var chinaCustom = await client.GetWorldAsync(1183, 36125, false);
        Equal(700L, chinaCustom!.MinPrice);
        Equal(null, await client.GetWorldAsync(1173, 404, false));
        var ex = await ThrowsAsync<UniversalisException>(() => client.GetWorldAsync(1173, 429, false));
        True(ex.Message.Contains("频繁"));
        ex = await ThrowsAsync<UniversalisException>(() => client.GetWorldAsync(1173, 50000001, false));
        True(ex.Message.Contains("无法解析"), ex.Message);
        ex = await ThrowsAsync<UniversalisException>(() => client.GetWorldAsync(1173, 50000002, false));
        True(ex.Message.Contains("超时"), ex.Message);
        ex = await ThrowsAsync<UniversalisException>(() => client.GetWorldAsync(1173, 50000003, false));
        True(ex.Message.Contains("无法连接"), ex.Message);
        var unknown = await client.GetWorldAsync(9999, 1, false);
        Equal(700L, unknown!.MinPrice);
        Equal("", unknown.WorldName);
        Equal("无法连接 Universalis，请检查网络或代理设置。", UniversalisClient.DescribeError(new HttpRequestException()));
        Equal("查询价格失败，请稍后重试。", UniversalisClient.DescribeError(new InvalidOperationException()));
        True(requests.All(url => url.Contains("/1173/") || url.Contains("/1183/") || url.Contains("/9999/") || url.Contains("/%E4%B8%AD%E5%9B%BD/")), string.Join(" | ", requests));
    }

    private static async Task TestDispose()
    {
        var handler = new StubHandler((_, _) => Json("""{"itemID":1,"worldID":1173,"hasData":true,"minPrice":700,"listings":[]}"""));
        var client = new UniversalisClient(WorldDirectory.Default, handler);
        var first = await client.GetWorldAsync(1173, 1, false);
        Equal(700L, first!.MinPrice);
        client.Dispose();
        client.Dispose();
        await ThrowsAsync<ObjectDisposedException>(() => client.GetWorldAsync(1173, 1, true));
        await ThrowsAsync<ObjectDisposedException>(() => client.GetRegionLowestAsync("中国", 1, true));
        await ThrowsAsync<ObjectDisposedException>(() => client.GetRegionLowestByQualityAsync("中国", 1, true, true));
    }

    private static void TestListingDetails()
    {
        using var document = JsonDocument.Parse("""
            {"itemID":1,"worldID":1173,"listingsCount":4,"lastUploadTime":1700000000123,
             "listings":[
               {"pricePerUnit":5000,"quantity":5,"hq":true,"worldID":1173,"worldName":"白银乡","retainerName":"甲","lastReviewTime":1700000000000},
               {"pricePerUnit":4000,"quantity":2,"hq":false,"worldID":1173,"worldName":"白银乡","retainerName":"乙"},
               {"pricePerUnit":4500,"quantity":7,"hq":true,"worldID":1173,"worldName":"白银乡","retainerName":"丙"},
               {"pricePerUnit":0,"quantity":9,"hq":false,"worldID":1173,"worldName":"白银乡"}
             ]}
            """);
        var all = UniversalisParser.ParseListings(document.RootElement, 1);
        Equal(3, all.Listings.Count);
        Equal(4, all.ListingsCount);
        Equal("4000,4500,5000", string.Join(",", all.Listings.Select(listing => listing.PricePerUnit)));
        Equal("2,7,5", string.Join(",", all.Listings.Select(listing => listing.Quantity)));
        Equal("False,True,True", string.Join(",", all.Listings.Select(listing => listing.Hq)));
        True(all.Listings.All(listing => listing.WorldName == "白银乡" && listing.WorldId == 1173));
        Equal("甲", all.Listings[2].RetainerName);
        Equal(1700000000000L, all.Listings[2].LastReviewTime);
        Equal(1700000000123L, all.LastUploadTime);
        False(all.HqFilter.HasValue);

        var hqOnly = UniversalisParser.ParseListings(document.RootElement, 1, true);
        Equal(2, hqOnly.Listings.Count);
        Equal("4500,5000", string.Join(",", hqOnly.Listings.Select(listing => listing.PricePerUnit)));
        True(hqOnly.Listings.All(listing => listing.Hq));
        Equal<bool?>(true, hqOnly.HqFilter);
    }

    private static void TestItemWikiResource()
    {
        var wiki = ItemWiki.LoadForTests(() =>
            typeof(ItemWiki).Assembly.GetManifestResourceStream(ItemWiki.ResourceName)
            ?? throw new InvalidOperationException("百科资源没有嵌入插件程序集"));
        Equal(30_588, wiki.SourceItemCount);
        Equal(13_892, wiki.RecipeCount);

        var vialSources = wiki.GetSources(5056);
        Equal(12, vialSources.Count);
        // Every concrete vendor with this price is linked to a named NPC, so the
        // unnamed shop fallback must not appear as an extra acquisition method.
        False(vialSources.Any(source => source.Kind == "vendor" && source.Title == "NPC 商店"));
        Equal(11, vialSources.Count(source => source.Kind == "vendor" && source.Detail == "金币 9"));
        True(vialSources.Any(source => source.Title == "奥·洛约德" && source.HasMap && source.MapId == 3 && source.NpcId == 1000236));
        True(vialSources.Any(source => source.Title == "奥丝吉丝" && !source.HasMap && source.NpcId == 1000391));
        True(vialSources.Any(source => source.Kind == "craft" && source.Title == "锻冶 Lv.1 / 铸甲 Lv.1"));
        Equal(2, wiki.GetRecipesMaking(5056).Count);
        Equal(2, wiki.GetRecipesMaking(5056).Select(recipe => recipe.Job).Distinct().Count());
        Equal(76, wiki.GetRecipesUsing(5056).Count);
        True(wiki.GetRecipesUsing(5056).All(recipe => recipe.Ingredients.Any(ingredient => ingredient.Item == 5056)));

        var lumberSources = wiki.GetSources(1604);
        Equal(6, lumberSources.Count);
        Equal(5, lumberSources.Count(source => source.Kind == "vendor" && source.Detail == "金币 316"));
        True(lumberSources.Any(source => source.Kind == "vendor" && source.Title == "捷勒斯·加格诺特" && source.HasMap && source.MapId == 14));
        False(lumberSources.Any(source => source.Title == "NPC 商店"));
        var lumber = wiki.GetRecipesMaking(1604).Single();
        Equal("木工", lumber.Job);
        Equal(10, lumber.Level);
        True(lumber.HighQuality);
        Equal(1, lumber.Yield);
        Equal("5364:1,5124:1,4:1,3:1", string.Join(",", lumber.Ingredients.Select(ingredient => $"{ingredient.Item}:{ingredient.Amount}")));
        Equal(0, wiki.GetRecipesUsing(1604).Count);

        var bearSources = wiki.GetSources(36125);
        Equal(1, bearSources.Count);
        Equal("craft", bearSources[0].Kind);
        var bearRecipes = wiki.GetRecipesMaking(36125);
        Equal(2, bearRecipes.Count);
        Equal("铸甲,锻冶", string.Join(",", bearRecipes.Select(recipe => recipe.Job).OrderBy(job => job, StringComparer.Ordinal)));
        True(bearRecipes.All(recipe => recipe.Level == 60 && recipe.Yield == 1));
        True(bearRecipes.All(recipe => recipe.Ingredients.Any(ingredient => ingredient.Item == 14146 && ingredient.Amount == 3)));
        Equal(0, wiki.GetRecipesUsing(36125).Count);

        // A real item whose sources/recipes are absent must stay an explicit empty state.
        Equal(0, wiki.GetSources(24009).Count);
        Equal(0, wiki.GetRecipesMaking(24009).Count);
        Equal(0, wiki.GetRecipesUsing(24009).Count);
        Equal(0, wiki.GetSources(uint.MaxValue).Count);
        Equal(0, wiki.GetRecipesMaking(uint.MaxValue).Count);
        Equal(0, wiki.GetRecipesUsing(uint.MaxValue).Count);

        Equal(868, wiki.GetRecipesUsing(2).Count);
        Equal(1252, wiki.GetRecipesUsing(4).Count);
        True(wiki.GetSources(2).Any(source => source.Kind == "gather" && source.Detail == "盛夏滩"));
        True(wiki.GetSources(2).Any(source => source.Kind == "exchange" && source.Detail.Contains("幸运彩蛋2016")));
        Equal(0, wiki.GetSources(2).Count(source => source.Kind == "gather" && (source.Title.Contains('銛') || source.Title.Contains('●'))));
        var spearSources = wiki.GetSources(20199).Where(source => source.Kind == "spear").ToList();
        True(spearSources.Any(source => source.Detail == "小林丸附近"));
        True(spearSources.All(source => !source.Detail.StartsWith("e3f1", StringComparison.Ordinal)));
        True(wiki.GetSources(4876).Any(source => source.Kind == "fishing" && source.Detail == "利姆萨·罗敏萨下层甲板"));
    }

    private static void TestItemWikiFromJson()
    {
        var wiki = ItemWiki.FromJson("""
            {
              "Sources": {
                "1": [
                  {"Kind":"gather","Title":"●銛 Lv.70","Detail":"占位"},
                  {"Kind":"spear","Title":"刺鱼 Lv.70","Detail":"海岸"},
                  {"Kind":"vendor","Title":"NPC 商店","Detail":"金币 12"},
                  {"Kind":"vendor","Title":"NPC 商店","Detail":"金币 12"},
                  {"Kind":"vendor","Title":"","Detail":"无标题"},
                  null
                ],
                "2": [
                  {"Kind":"gather","Title":"●銛 Lv.90","Detail":"占位"},
                  {"Kind":"gather","Title":"● 无效占位","Detail":"占位"},
                  null
                ],
                "3": null,
                "4": [
                  {"Kind":"vendor","Title":"NPC 商店","Detail":"金币 12"},
                  {"Kind":"vendor","Title":"某位商人","Detail":"金币 12","NpcId":42},
                  {"Kind":"vendor","Title":"另一位商人","Detail":"金币 99","NpcId":43}
                ],
                "5": [
                  {"Kind":"fishing","Title":"钓鱼 Lv.1","Detail":"s1t2 · 利姆萨·罗敏萨下层甲板"},
                  {"Kind":"spear","Title":"刺鱼 Lv.70","Detail":"e3f1 · 小林丸附近"}
                ]
              },
              "Recipes": [
                {"Id":1,"Job":"木工","Level":10,"Result":100,"Yield":1,"HighQuality":true,
                 "Ingredients":[{"Item":10,"Amount":2},{"Item":20,"Amount":3}]},
                {"Id":2,"Job":"锻冶","Level":20,"Result":200,"Yield":2,
                 "Ingredients":[{"Item":10,"Amount":1},{"Item":20,"Amount":4}]},
                {"Id":3,"Job":"裁缝","Level":30,"Result":300,"Yield":3,
                 "Ingredients":[{"Item":10,"Amount":1},{"Item":10,"Amount":1},{"Item":20,"Amount":2}]},
                {"Id":4,"Job":"无效","Level":1,"Result":0,"Yield":1,"Ingredients":[{"Item":10,"Amount":1}]},
                null
              ]
            }
            """);

        Equal(3, wiki.SourceItemCount);
        var sources = wiki.GetSources(1);
        Equal(2, sources.Count);
        Equal("spear,vendor", string.Join(",", sources.Select(source => source.Kind)));
        Equal("金币 12", sources[1].Detail);
        Equal(0, wiki.GetSources(2).Count);
        Equal(0, wiki.GetSources(3).Count);
        Equal(0, wiki.GetSources(99).Count);
        var concreteVendors = wiki.GetSources(4);
        Equal(2, concreteVendors.Count);
        False(concreteVendors.Any(source => source.Title == "NPC 商店"));
        True(concreteVendors.All(source => source.NpcId != 0));
        var cleanedSpots = wiki.GetSources(5);
        Equal(2, cleanedSpots.Count);
        Equal("利姆萨·罗敏萨下层甲板", cleanedSpots.Single(source => source.Kind == "fishing").Detail);
        Equal("小林丸附近", cleanedSpots.Single(source => source.Kind == "spear").Detail);

        Equal(3, wiki.RecipeCount);
        var woodworking = wiki.GetRecipesMaking(100).Single();
        Equal("木工", woodworking.Job);
        True(woodworking.HighQuality);
        var blacksmith = wiki.GetRecipesMaking(200).Single();
        Equal(2, blacksmith.Yield);
        False(blacksmith.HighQuality);
        var usedByTen = wiki.GetRecipesUsing(10);
        var usedByTwenty = wiki.GetRecipesUsing(20);
        Equal(3, usedByTen.Count);
        Equal(3, usedByTwenty.Count);
        Equal(1, usedByTen.Count(recipe => recipe.Id == 3));
        Equal(0, wiki.GetRecipesMaking(0).Count);
        Equal(0, wiki.GetRecipesUsing(0).Count);
        Equal(0, wiki.GetRecipesUsing(99).Count);
    }

    private static void TestItemHistory()
    {
        var history = new ItemNavigationHistory(3);
        Equal(0, history.Count);
        False(history.Previous.HasValue);
        False(history.Pop().HasValue);
        history.Push(0, "ignored");
        history.Push(1, "csq");
        history.Push(1, "csq");
        Equal(1, history.Count);
        history.Push(2, "材料");
        history.Push(3, null);
        Equal(3, history.Count);
        var previous = history.Previous!.Value;
        Equal(3u, previous.ItemId);
        Equal("", previous.Query);
        var first = history.Pop()!.Value;
        Equal(3u, first.ItemId);
        Equal("", first.Query);
        var second = history.Pop()!.Value;
        Equal(2u, second.ItemId);
        Equal("材料", second.Query);
        Equal(1, history.Count);
        history.Push(4, "x");
        history.Clear();
        Equal(0, history.Count);
        False(history.Previous.HasValue);
        Throws<ArgumentOutOfRangeException>(() => new ItemNavigationHistory(0));
    }

    private static void TestPanelLayout()
    {
        static bool Near(float expected, float actual, float tolerance = 0.01f) => Math.Abs(expected - actual) <= tolerance;

        // 默认宽度：1160 宽窗口约为 37%，过窄时不低于 330，过宽时不超过 430。
        True(Near(429.2f, PanelLayout.ResolveRightWidth(1160f, 0f)));
        True(Near(330f, PanelLayout.ResolveRightWidth(800f, 0f)));
        True(Near(430f, PanelLayout.ResolveRightWidth(1400f, 0f)));
        True(Near(429.2f, PanelLayout.ResolveRightWidth(1160f, float.NaN)));
        True(Near(429.2f, PanelLayout.ResolveRightWidth(1160f, -10f)));

        // 用户拖动得到偏好的宽度；窗口宽度足够时允许向左拖到左栏最小 240。
        True(Near(620f, PanelLayout.ResolveRightWidth(1160f, 620f)));
        True(Near(906f, PanelLayout.ResolveRightWidth(1160f, 2000f)));
        True(Near(300f, PanelLayout.ResolveRightWidth(1160f, 100f)));
        True(Near(906f, PanelLayout.ClampRightWidth(1160f, 9000f)));
        True(Near(300f, PanelLayout.ClampRightWidth(1160f, -500f)));
        True(Near(546f, PanelLayout.ClampRightWidth(800f, 554f)));
        True(Near(720f, PanelLayout.ClampRightWidth(1200f, 720f)));
        True(Near(718f, PanelLayout.ClampRightWidth(1200f, 718f)));

        // 任意窗口宽度下两栏加间隔都不重叠，且不会出现负数宽度。
        for (var total = 41f; total <= 2000f; total += 7.5f)
        {
            var initialRight = PanelLayout.ResolveRightWidth(total, 0f);
            var initialLeft = total - PanelLayout.Gap - initialRight;
            var available = total - PanelLayout.Gap;
            var minimumRight = Math.Min(PanelLayout.MinRightWidth, available * 0.5f);
            var minimumLeft = Math.Min(PanelLayout.MinLeftWidth, available * 0.5f);
            True(initialRight >= 0f && initialLeft >= 0f, $"默认分栏在宽度 {total} 下非法");
            True(initialRight + PanelLayout.Gap + initialLeft <= total + 0.01f, $"默认分栏在宽度 {total} 下重叠");
            True(initialRight >= minimumRight - 0.01f, $"默认右栏过窄：{total}");
            True(initialLeft >= minimumLeft - 0.01f, $"默认左栏过窄：{total}");

            var widestRight = PanelLayout.ClampRightWidth(total, 100000f);
            var widestLeft = total - PanelLayout.Gap - widestRight;
            True(widestRight >= 0f && widestLeft >= 0f && widestRight + PanelLayout.Gap + widestLeft <= total + 0.01f, $"最宽分栏在 {total} 下越界");
            True(widestLeft >= minimumLeft - 0.01f, $"拖动后左栏被压到最小宽度以下：{total}");
            True(widestRight >= minimumRight - 0.01f, $"拖动后右栏过窄：{total}");

            var narrowestRight = PanelLayout.ClampRightWidth(total, -100000f);
            var narrowestLeft = total - PanelLayout.Gap - narrowestRight;
            True(narrowestRight >= 0f && narrowestLeft >= 0f && narrowestLeft + PanelLayout.Gap + narrowestRight <= total + 0.01f, $"最窄分栏在 {total} 下越界");
            True(narrowestRight >= minimumRight - 0.01f, $"拖动后右栏被压到最小宽度以下：{total}");
            True(narrowestLeft >= minimumLeft - 0.01f, $"拖动后左栏过窄：{total}");
        }

        True(Near(0f, PanelLayout.ResolveRightWidth(0f, 0f)));
        True(Near(0f, PanelLayout.ResolveRightWidth(-100f, 0f)));
        True(Near(0f, PanelLayout.ResolveRightWidth(float.NaN, 0f)));

    }

    private static async Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new Exception($"预期 {typeof(T).Name}，实际 {ex.GetType().Name}: {ex.Message}");
        }
        throw new Exception($"预期 {typeof(T).Name}，但没有抛出异常");
    }

    private static ItemRecord Item(uint id, string name, bool marketable = true) =>
        new(id, name, marketable, 1, 1, true);

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static void True(bool condition, string? detail = null)
    {
        if (!condition)
            throw new Exception(detail ?? "断言为真失败");
    }

    private static void False(bool condition, string? detail = null) => True(!condition, detail ?? "断言为假失败");

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"预期 <{expected}>，实际 <{actual}>");
    }

    private static void NotEqual<T>(T unexpected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(unexpected, actual))
            throw new Exception($"不应等于 <{unexpected}>");
    }

    private static void Contains<T>(IEnumerable<T> values, T expected)
    {
        if (!values.Contains(expected))
            throw new Exception($"缺少 <{expected}>；实际为 [{string.Join(", ", values)}]");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new Exception($"预期 {typeof(T).Name}");
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) => this.respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(this.respond(request, cancellationToken));
        }
    }
}
