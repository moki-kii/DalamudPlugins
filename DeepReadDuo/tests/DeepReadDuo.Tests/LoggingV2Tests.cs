using System.Text.Json;
using DeepReadDuo.Core;
using DeepReadDuo.Services;

/// <summary>0.34.0 取证记录：写入原因、会话边界、连续字段与脱敏序列化。</summary>
public static class LoggingV2Tests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== 0.34 取证级本地记录：原因、会话边界、字段补全与轮转容量 ==");
        var rec = new ObservationLogRecord("local-observation", "0.34-test", 3, 5, 160, "darya", true, "", "Darya", "recognized",
            true, true, "One", "Two", "ok",
            new[]
            {
                new ObservationLogActor("L", "One", true, true, true, 1.25f, 2.5f, 900, 1000, 45811, true,
                    new[] { new ObservedStatus(2161, 0, 4.5f) }, "Ok", 0.5f, 2f),
                new ObservationLogActor("P", "Two", false, true, true, -1f, -2f, 850, 1000, 0, false,
                    Array.Empty<ObservedStatus>(), "Ok", 0f, 0f)
            }, "",
            TetherSummary: "Projection=Complete; synthetic; Dark=None", TetherEdges: new[] { "376:L->boss:p10" },
            TargetCastId: 45811, TargetCasting: true, TargetCastTargetRole: "local",
            DaryaCastScan: "Ok", Spread45811Count: 1, Unexpected47089Count: 0, Hints: new[]
            {
                new ObservationLogHint("A4-test", "Action", "One", "标题", "原因", 12.346)
            },
            SchemaVersion: 2, CaptureId: "capture-A", CaptureReason: "Event",
            TargetReadError: "", TargetAlive: true, TargetTargetable: true, TargetX: 4.125f, TargetZ: -6.25f,
            TargetHp: 80000, TargetMaxHp: 100000, TargetCastElapsedSeconds: 1.25f, TargetCastTotalSeconds: 3.5f,
            DaryaCastNote: "", SwordWillNote: "unavailable-note", SwordWillDetail: "NotCollected",
            SwordNearFarNote: "failed-note", NativeNavigationText: null);

        var defaultCadence = new LogWriteCadence();
        check(defaultCadence.MinGapMs == 100 && defaultCadence.HeartbeatMs == 5000, "0.34 日志节流默认 100ms 连续采样、5000ms 心跳");
        var cadence = new LogWriteCadence(100, 5000);
        check(cadence.Decide("k0", "e0", 0) == LogWriteReason.First, "0.34 日志原因：首个基线是 First");
        check(cadence.Decide("k1", "e0", 32) == null, "0.34 日志原因：100ms 内的连续量变化不写");
        check(cadence.Decide("k1", "e1", 48) == LogWriteReason.Event, "0.34 日志原因：离散事件不受最小间隔限制");
        check(cadence.Decide("k1", "e1", 64) == null, "0.34 日志原因：事件后的普通连续帧仍受限");
        check(cadence.Decide("k2", "e1", 100) == null && cadence.Decide("k2", "e1", 148) == LogWriteReason.Continuous,
            "0.34 日志原因：满 100ms 的连续量变化标为 Continuous");
        check(cadence.Decide("k2", "e1", 5147) == null && cadence.Decide("k2", "e1", 5148) == LogWriteReason.Heartbeat,
            "0.34 日志原因：状态完全不变满 5 秒标为 Heartbeat");
        check(cadence.Decide("k2", "e2", 5150) == LogWriteReason.Event, "0.34 日志原因：心跳后事件立即写入");
        check(cadence.Decide("k3", "e3", 10) == LogWriteReason.First, "0.34 日志原因：时钟回退重建基线并必写");
        cadence.Reset();
        check(cadence.Decide("again", "again", 10) == LogWriteReason.First && cadence.ShouldWrite("again", "again", 20) == false,
            "0.34 日志原因：Reset 后首条为 First，兼容 ShouldWrite 仍遵守节流");
        check(new LogWriteCadence(250, 5000).Decide("k", "e", 0) == LogWriteReason.First, "0.34 显式传统参数仍支持旧用例");

        var hint = ObservationLogPolicy.HintSnapshot(new[]
        {
            new LiveHint("A4-test", LiveHintKind.Action, "标题", "原因", DuoSlot.One, 12.34567),
            new LiveHint("Hide", LiveHintKind.None, "隐藏", "原因", null, 1.0),
            new LiveHint("BadDistance", LiveHintKind.Blocked, "阻断", "原因", null, double.NaN)
        });
        check(hint.Count == 2 && hint[0].MeasuredDistance == 12.346 && hint[1].MeasuredDistance == null,
            "0.34 提示投影保留有限测距（三位小数）并过滤 None 与非有限值");

        var ev = ObservationLogPolicy.EventKey(rec);
        check(ev != ObservationLogPolicy.EventKey(rec with { TargetAlive = false }) &&
              ev != ObservationLogPolicy.EventKey(rec with { TargetTargetable = false }) &&
              ev != ObservationLogPolicy.EventKey(rec with { TargetReadError = "binding-failed" }),
              "0.34 事件键：目标存活/可选中/绑定错误变化立即记录");
        check(ev != ObservationLogPolicy.EventKey(rec with { TargetCastTotalSeconds = 4.5f }) &&
              ev != ObservationLogPolicy.EventKey(rec with { DaryaCastNote = "failed-reason" }) &&
              ev != ObservationLogPolicy.EventKey(rec with { SwordWillNote = "changed-note" }) &&
              ev != ObservationLogPolicy.EventKey(rec with { SwordWillDetail = "changed-detail" }) &&
              ev != ObservationLogPolicy.EventKey(rec with { SwordNearFarNote = "changed-note" }) &&
              ev != ObservationLogPolicy.EventKey(rec with { NativeNavigationText = "endpoint-error" }),
              "0.34 事件键：读条总时长、扫描说明与不可读原因变化立即记录");
        var actorTotalChanged = rec with { Players = new[] { rec.Players[0] with { CastTotalSeconds = 2.5f }, rec.Players[1] } };
        check(ev != ObservationLogPolicy.EventKey(actorTotalChanged), "0.34 事件键：角色读条总时长变化立即记录");
        check(ev == ObservationLogPolicy.EventKey(rec with
              {
                  Frame = 99, AtMsFromStart = 9999, CaptureReason = "Heartbeat",
                  TargetX = 99f, TargetZ = 99f, TargetHp = 1, TargetCastElapsedSeconds = 2.75f,
                  Players = new[] { rec.Players[0] with { CastElapsedSeconds = 1.75f, Hp = 1 }, rec.Players[1] }
              }),
              "0.34 事件键：帧号、时间、写入原因、位置、血量、读条已进行时间仍属连续量");
        var hintDistanceChanged = rec with { Hints = new[] { rec.Hints![0] with { MeasuredDistance = 99.99 } } };
        check(ev == ObservationLogPolicy.EventKey(hintDistanceChanged) && ObservationLogPolicy.FullKey(rec) != ObservationLogPolicy.FullKey(hintDistanceChanged),
              "0.34 事件键：仅提示测距变化不冒充事件，但完整键可被限频续写");

        var root = Path.Combine(Path.GetTempPath(), "DeepReadDuo-logv2-" + Guid.NewGuid().ToString("N"));
        try
        {
            var log = new LocalObservationLog(root);
            check(log.MaxSegmentBytes == 4L * 1024 * 1024 && log.MaxArchives == 64 &&
                  log.MaxSegmentBytes * (log.MaxArchives + 1) == 260L * 1024 * 1024,
                  "0.34 本地日志默认 4 MiB × 64 归档段（含当前段约 260 MiB 上限）");
            var sessionId = "capture-A";
            var start = new ObservationLogSession("observation-session", 2, "start", sessionId, "0.34.0", "0.34-test", 3, 0,
                "2026-12-19T10:00:00.0000000+00:00", "开始观察", HintsEnabled: true, CoreProbeRequested: false,
                MinGapMs: 100, HeartbeatMs: 5000, MaxSegmentBytes: log.MaxSegmentBytes, MaxArchives: log.MaxArchives);
            var stop = start with
            {
                Event = "stop", AtMsFromStart = 12345, AtUtc = "2026-12-19T10:00:12.3450000+00:00", Reason = "本机手动停止",
                DurationMs = 12345, Frames = 678, RecordsWritten = 1
            };
            check(log.AppendSession(start) && log.Append(rec) && log.AppendSession(stop) && log.WrittenLines == 3 && log.LastError == "",
                "0.34 本地日志：会话 start、观察记录、会话 stop 追加成功并统一计数");
            var lines = File.ReadAllLines(log.CurrentPath);
            check(lines.Length == 3, "0.34 本地日志：三类记录写入同一脱敏 JSONL 顺序流");
            using (var doc = JsonDocument.Parse(lines[0]))
            {
                var r = doc.RootElement;
                check(r.GetProperty("Marker").GetString() == "observation-session" && r.GetProperty("Event").GetString() == "start" &&
                      r.GetProperty("SchemaVersion").GetInt32() == 2 && r.GetProperty("CaptureId").GetString() == sessionId &&
                      r.GetProperty("PluginVersion").GetString() == "0.34.0" && r.GetProperty("AtUtc").GetString()!.EndsWith("+00:00") &&
                      r.GetProperty("Reason").GetString() == "开始观察" && r.GetProperty("MinGapMs").GetInt64() == 100 &&
                      r.GetProperty("HeartbeatMs").GetInt64() == 5000 && r.GetProperty("MaxSegmentBytes").GetInt64() == 4L * 1024 * 1024 &&
                      r.GetProperty("MaxArchives").GetInt32() == 64,
                      "0.34 会话开始记录：唯一捕获代号、UTC、版本、原因、节流与轮转配置完整");
                check(!lines[0].Contains("GameObjectId") && !lines[0].Contains("ContentId") && !lines[0].Contains("EntityId"),
                      "0.34 会话记录：不含角色或对象的原始身份字段");
            }
            using (var doc = JsonDocument.Parse(lines[1]))
            {
                var r = doc.RootElement;
                check(r.GetProperty("Marker").GetString() == "local-observation" && r.GetProperty("SchemaVersion").GetInt32() == 2 &&
                      r.GetProperty("CaptureId").GetString() == sessionId && r.GetProperty("CaptureReason").GetString() == "Event" &&
                      r.GetProperty("TargetAlive").GetBoolean() && r.GetProperty("TargetTargetable").GetBoolean() &&
                      r.GetProperty("TargetHp").GetUInt32() == 80000 && r.GetProperty("TargetMaxHp").GetUInt32() == 100000 &&
                      Math.Abs(r.GetProperty("TargetX").GetSingle() - 4.125f) < 0.0001 && r.GetProperty("TargetCastId").GetUInt32() == 45811 &&
                      r.GetProperty("TargetCastElapsedSeconds").GetSingle() == 1.25f && r.GetProperty("TargetCastTotalSeconds").GetSingle() == 3.5f &&
                      r.GetProperty("DaryaCastNote").GetString() == "" && r.GetProperty("SwordWillNote").GetString() == "unavailable-note" &&
                      r.GetProperty("SwordNearFarNote").GetString() == "failed-note",
                      "0.34 观察记录：捕获代号/原因、目标状态/位置/血量/读条与扫描说明全部落盘");
                var firstActor = r.GetProperty("Players")[0];
                check(firstActor.GetProperty("CastElapsedSeconds").GetSingle() == 0.5f && firstActor.GetProperty("CastTotalSeconds").GetSingle() == 2f &&
                      Math.Abs(r.GetProperty("Hints")[0].GetProperty("MeasuredDistance").GetDouble() - 12.346) < 0.0001,
                      "0.34 观察记录：角色读条时序与提示测距一并落盘");
                check(!lines[1].Contains("GameObjectId") && !lines[1].Contains("ContentId") && !lines[1].Contains("EntityId"),
                      "0.34 观察记录：新增字段仍不写任何原始对象/角色 ID");
            }
            using (var doc = JsonDocument.Parse(lines[2]))
            {
                var r = doc.RootElement;
                check(r.GetProperty("Event").GetString() == "stop" && r.GetProperty("DurationMs").GetInt64() == 12345 &&
                      r.GetProperty("Frames").GetInt64() == 678 && r.GetProperty("RecordsWritten").GetInt32() == 1 &&
                      r.GetProperty("Reason").GetString() == "本机手动停止" && r.GetProperty("CaptureId").GetString() == sessionId,
                      "0.34 会话停止记录：持续时长、帧数、写入条数、结束原因与捕获代号完整");
            }
            var bad = new LocalObservationLog(Path.Combine(root, "bad\0dir"));
            check(!bad.Append(rec) && bad.WrittenLines == 0 && bad.LastError.Length > 0, "0.34 日志写失败返回 false 并记录错误，不虚增计数");
        }
        finally { try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { } }
    }
}
