using System.Text.Json;
using DeepReadDuo.Core;
using DeepReadDuo.Services;

public static class P0LoggingTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P0 本地回放：关键事件即时写入、连续量限频、分段保留开场 ==");

        static ObservationLogRecord Rec(long frame, long at, float localX = 1f, uint localHp = 1000, uint castId = 0, bool casting = false,
            bool partnerAlive = true, bool partnerMarch = true, string tetherTarget = "boss", uint progress = 10,
            string? hintCode = null, LiveHintKind hintKind = LiveHintKind.Action, bool moduleActive = true, bool partyValid = true)
        {
            var remain = 20f - at / 1000f;
            var local = new ObservationLogActor("L", "One", true, true, true, localX, 2f, localHp, 2000, castId, casting,
                new[] { new ObservedStatus(2161, 0, remain) }, "Ok");
            var partnerStatuses = partnerMarch
                ? new[] { new ObservedStatus(2162, 0, remain) }
                : Array.Empty<ObservedStatus>();
            var partner = new ObservationLogActor("P", "Two", false, partnerAlive, true, -1f, -2f, partnerAlive ? 1500u : 0u, 2000, 0, false,
                partnerStatuses, "Ok");
            var hints = hintCode == null
                ? Array.Empty<ObservationLogHint>()
                : new[] { new ObservationLogHint(hintCode, hintKind.ToString(), "One", "测试提示", "仅用于日志投影的合成文本") };
            return new ObservationLogRecord("local-observation", "0.26.0-test", 7, frame, at, "darya", moduleActive, "", "darya",
                partyValid ? "ok" : "mismatch", partyValid, partyValid, "One", "Two", partyValid ? "ok" : "双人固定队无效",
                new[] { local, partner }, "", TetherSummary: "Projection=Complete; synthetic; Dark=None",
                TetherEdges: new[] { $"376:L->{tetherTarget}:p{progress}" }, Hints: hints);
        }

        // 只有连续量变化时，关键事件键保持不变；完整键仍能记录这些低频读数。
        var b = Rec(1, 1000);
        var bk = ObservationLogPolicy.EventKey(b);
        check(bk == ObservationLogPolicy.EventKey(Rec(99, 1750)), "P0 日志：帧号、位置、血量、状态剩余秒与线进度的连续变化不触发关键事件");
        check(ObservationLogPolicy.FullKey(b) != ObservationLogPolicy.FullKey(Rec(2, 1000, localX: 1.25f)), "P0 日志：完整键保留位置等连续量供限频续写");
        check(bk != ObservationLogPolicy.EventKey(Rec(1, 1000, castId: 46666, casting: true)), "P0 日志：读条开始/读条编号变化是关键事件");
        check(bk != ObservationLogPolicy.EventKey(Rec(1, 1000, partnerMarch: false)), "P0 日志：状态增减是关键事件");
        check(bk != ObservationLogPolicy.EventKey(Rec(1, 1000, partnerAlive: false)), "P0 日志：倒地是关键事件");
        check(bk != ObservationLogPolicy.EventKey(Rec(1, 1000, tetherTarget: "helper")), "P0 日志：连线端点变化是关键事件");
        check(bk == ObservationLogPolicy.EventKey(Rec(1, 1000, progress: 73)), "P0 日志：仅连线进度变化不冒充线端事件");
        check(bk != ObservationLogPolicy.EventKey(b with { Recognition = "mismatch" }), "P0 日志：首领识别失败是关键事件");
        check(bk != ObservationLogPolicy.EventKey(b with { ModuleActive = false }), "P0 日志：活动模块失效是关键事件");
        check(bk != ObservationLogPolicy.EventKey(b with { PartyValid = false }), "P0 日志：队伍不完整是关键事件");
        check(bk != ObservationLogPolicy.EventKey(Rec(1, 1000, hintCode: "A4-water-knockback")), "P0 日志：提示出现/代码变化是关键事件");
        check(bk != ObservationLogPolicy.EventKey(b with { NativeOutputSignals = new Dictionary<string, bool?> { ["IsNavigating"] = true } }),
              "P0 日志：原生预检单项信号由未知变为存在时立即记录，即使摘要文本相同");
        check(ObservationLogPolicy.EventKey(Rec(1, 1000, hintCode: "C3-dark-resistance")) !=
              ObservationLogPolicy.EventKey(Rec(1, 1000, hintCode: "C3-dark-resistance", hintKind: LiveHintKind.Blocked)),
              "P0 日志：提示 Action 降级为 Blocked 是关键事件");
        var h1 = Rec(1, 1000, hintCode: "A4-water-knockback");
        var h2 = h1 with { Hints = new[] { h1.Hints![0] with { Detail = "仅连续读数变化" } } };
        check(ObservationLogPolicy.EventKey(h1) == ObservationLogPolicy.EventKey(h2) && ObservationLogPolicy.FullKey(h1) != ObservationLogPolicy.FullKey(h2),
              "P0 日志：提示代码/类型/槽位不变而仅说明文本变化时按连续量限频");
        var snapshot = ObservationLogPolicy.HintSnapshot(new[] { new LiveHint("C4-test", LiveHintKind.Action, "标题", "原因", DuoSlot.Two) });
        check(snapshot.Count == 1 && snapshot[0].Code == "C4-test" && snapshot[0].Kind == "Action" && snapshot[0].MarkedSlot == "Two" &&
              snapshot[0].Headline == "标题" && snapshot[0].Detail == "原因", "P0 日志：实际显示提示投影包含代码、类型、匿名槽位、标题与原因");

        var cadence = new LogWriteCadence(250, 5000);
        check(cadence.ShouldWrite("pos0", "eventA", 0), "P0 日志节流：首帧必写");
        check(!cadence.ShouldWrite("pos1", "eventA", 16), "P0 日志节流：仅连续量变化在最小间隔内不写");
        check(cadence.ShouldWrite("pos2", "eventB", 32), "P0 日志节流：关键事件不等待最小间隔，立即写入");
        check(!cadence.ShouldWrite("pos3", "eventB", 48), "P0 日志节流：关键事件之后的普通连续帧仍受限");
        check(cadence.ShouldWrite("pos4", "eventB", 282), "P0 日志节流：关键事件后满最小间隔可续写连续量");
        cadence.Reset();
        check(cadence.ShouldWrite("again", "again", 10), "P0 日志节流：新观察会话重置后首帧必写");

        // 合成 10 分钟双人战斗：16ms 帧，位置/血量/剩余秒/线进度逐帧变化，穿插读条、状态消失、倒地、提示和线端事件。
        var root = Path.Combine(Path.GetTempPath(), "DeepReadDuo-logtest-" + Guid.NewGuid().ToString("N"));
        var smallRoot = Path.Combine(Path.GetTempPath(), "DeepReadDuo-logtest-small-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 旧整场用例固定沿用 0.33 的 2 MiB × 32 轮转参数；0.34 默认上限单独在新用例验证。
            var log = new LocalObservationLog(root, maxBytes: 2 * 1024 * 1024, maxArchives: 32);
            var simulated = new LogWriteCadence(250, 5000);
            var stamps = new List<long>();
            long frame = 0;
            for (long at = 0; at <= 600000; at += 16, frame++)
            {
                var casting = at >= 12000 && at < 15000;
                var partnerAlive = !(at >= 60000 && at < 90000);
                var partnerMarch = at < 24000;
                var hint = at >= 30000 && at < 45000 ? "A4-water-knockback" : null;
                var target = at >= 400000 ? "helper" : "boss";
                var rec = Rec(frame, at, localX: 1f + (float)Math.Sin(at / 700.0) * 3f, localHp: (uint)(1600 - (at / 1000) % 500),
                    castId: casting ? 46666u : 0u, casting: casting, partnerAlive: partnerAlive, partnerMarch: partnerMarch,
                    tetherTarget: target, progress: (uint)(at / 1000), hintCode: hint);
                var fullKey = ObservationLogPolicy.FullKey(rec);
                var eventKey = ObservationLogPolicy.EventKey(rec);
                if (!simulated.ShouldWrite(fullKey, eventKey, at)) continue;
                log.Append(rec);
                stamps.Add(at);
            }
            check(log.LastError == "" && log.WrittenLines == stamps.Count, "P0 合成整场：本地日志写入无错误且计数与判定一致");
            check(stamps.Count >= 2300 && stamps.Count <= 2600, "P0 合成整场：10 分钟逐帧观察只写入约 2300–2600 条记录，而非逐帧 37501 条");
            check(stamps.Contains(0) && stamps.Contains(12000) && stamps.Contains(24000) && stamps.Contains(30000) && stamps.Contains(60000),
                  "P0 合成整场：读条开始、状态消失、提示出现/撤回、倒地等关键事件在发生的帧立即写入");
            check(stamps.Contains(15008) && stamps.Contains(45008), "P0 合成整场：读条结束与提示撤回同样不等待节流窗口");

            var files = Directory.GetFiles(root, "*.jsonl").OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var archives = files.Where(x => Path.GetFileName(x) != "observations.jsonl").ToArray();
            var lines = files.SelectMany(File.ReadLines).Where(x => x.Length > 0).ToArray();
            var ats = lines.Select(line =>
            {
                using var doc = JsonDocument.Parse(line);
                return doc.RootElement.GetProperty("AtMsFromStart").GetInt64();
            }).ToList();
            long totalBytes = files.Sum(x => new FileInfo(x).Length);
            Console.WriteLine($"  [合成整场实测] 写入={stamps.Count} 行；总字节={totalBytes}；归档段={archives.Length}；记录时间=[{ats.Min()},{ats.Max()}]ms");
            check(archives.Length >= 1 && archives.Length <= 32, "P0 合成整场：超过单段 2 MiB 后使用递增归档段，段数不超上限");
            check(totalBytes > 2 * 1024 * 1024 && totalBytes < 32L * 3 * 1024 * 1024, "P0 合成整场：落盘体积远低于逐帧观测且保留上限内全部段");
            check(lines.Length == stamps.Count && ats.Min() == 0 && ats.Max() >= 599000, "P0 合成整场：全部已写记录保留，最早开场与末尾均在磁盘中");
            var firstArchive = Path.Combine(root, "observations.0001.jsonl");
            check(File.Exists(firstArchive) && File.ReadLines(firstArchive).First().Contains("\"AtMsFromStart\":0"),
                  "P0 合成整场：第一段归档保留第 0ms 的开场记录");
            using (var doc = JsonDocument.Parse(lines.First(x => JsonDocument.Parse(x).RootElement.GetProperty("AtMsFromStart").GetInt64() == 30000)))
            {
                var h = doc.RootElement.GetProperty("Hints");
                check(h.GetArrayLength() == 1 && h[0].GetProperty("Code").GetString() == "A4-water-knockback" &&
                      h[0].GetProperty("Kind").GetString() == "Action" && h[0].GetProperty("MarkedSlot").GetString() == "One",
                      "P0 合成整场：JSONL 实际记录当帧提示 Code、Kind、匿名槽位与原因文本");
            }
            check(!File.Exists(Path.Combine(root, "observations.jsonl.prev")), "P0 合成整场：不再用单个 .prev 覆盖旧记录");

            var small = new LocalObservationLog(smallRoot, maxBytes: 256, maxArchives: 2);
            for (var i = 0; i < 19; i++) small.Append(Rec(i, i * 16));
            var smallArchives = Directory.GetFiles(smallRoot, "observations.*.jsonl");
            var smallLines = Directory.GetFiles(smallRoot, "observations*.jsonl").SelectMany(File.ReadLines).Count(x => x.Length > 0);
            check(small.LastError == "" && smallArchives.Length == 2 && smallLines == 3, "P0 日志轮转上限：只保留最新两段归档加当前段，旧段按上限清理");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            try { if (Directory.Exists(smallRoot)) Directory.Delete(smallRoot, true); } catch { }
        }
    }
}
