using System.Collections.ObjectModel;

namespace DeepReadDuo.Core;

/// <summary>P1 离线记录/回放操作种类；不包含任何游戏执行入口。</summary>
public enum BridgeTranscriptOperation
{
    Begin,
    SubmitPlanFrame,
    ChooseAction,
    Cancel,
    SweepExpired,
}

/// <summary>
/// 一次桥内核调用的完整归一化结果：回执字段加调用后的全部会话快照。
/// 回放时用同一套 Capture 从新内核重新取值并逐字段比较，以发现行为漂移。
/// </summary>
public sealed record BridgeRecordedOutcome(
    long ClockMs,
    BridgeTranscriptOperation Operation,
    bool Accepted,
    bool Cleaned,
    bool Swept,
    string Code,
    string Reason,
    long AckSessionEpoch,
    long AckFrame,
    long AckPlanId,
    long AckValidUntilMs,
    long AckNextExpectedEventSequence,
    bool AckShadowOnly,
    bool CandidateReturned,
    DuoBridgeSessionState StateAfter,
    long LeaseExpiresAtMs,
    long LastAcceptedFrame,
    long LastPlanId,
    long NextExpectedEventSequenceAfter,
    DuoBridgeCapability AllowedAfter)
{
    internal static BridgeRecordedOutcome CaptureBegin(long clockMs, BridgeSessionCore core, DuoBridgeBeginAck ack) =>
        Capture(clockMs, BridgeTranscriptOperation.Begin, core, ack.Accepted, false, false, ack.Code, ack.Reason,
            ack.SessionEpoch, core.LastAcceptedFrame, 0, ack.ExpiresAtMs, 0, false, false);

    internal static BridgeRecordedOutcome CapturePlan(long clockMs, BridgeSessionCore core, DuoBridgePlanAck ack) =>
        Capture(clockMs, BridgeTranscriptOperation.SubmitPlanFrame, core, ack.Accepted, false, false, ack.Code, ack.Reason,
            ack.SessionEpoch, ack.Frame, ack.PlanId, ack.ValidUntilMs, ack.NextExpectedEventSequence, ack.ShadowOnly, false);

    internal static BridgeRecordedOutcome CaptureChoose(long clockMs, BridgeSessionCore core, DuoBridgeChooseAck ack) =>
        Capture(clockMs, BridgeTranscriptOperation.ChooseAction, core, ack.Accepted, false, false, ack.Code, ack.Reason,
            ack.SessionEpoch, ack.Frame, ack.PlanId, 0, 0, ack.ShadowOnly, ack.Candidate != null);

    internal static BridgeRecordedOutcome CaptureCancel(long clockMs, BridgeSessionCore core, DuoBridgeCancelAck ack) =>
        Capture(clockMs, BridgeTranscriptOperation.Cancel, core, false, ack.Cleaned, false, ack.Code, ack.Reason,
            ack.SessionEpoch, core.LastAcceptedFrame, core.LastPlanId, 0, 0, false, false);

    internal static BridgeRecordedOutcome CaptureSweep(long clockMs, BridgeSessionCore core, bool swept) =>
        Capture(clockMs, BridgeTranscriptOperation.SweepExpired, core, false, false, swept,
            swept ? "LeaseExpired" : "NoExpiryObserved", core.LastReason,
            core.SessionEpoch, core.LastAcceptedFrame, core.LastPlanId, 0, 0, false, false);

    private static BridgeRecordedOutcome Capture(
        long clockMs, BridgeTranscriptOperation operation, BridgeSessionCore core,
        bool accepted, bool cleaned, bool swept, string code, string reason,
        long ackSessionEpoch, long ackFrame, long ackPlanId, long ackValidUntilMs, long ackNextExpectedEventSequence,
        bool ackShadowOnly, bool candidateReturned) =>
        new(clockMs, operation, accepted, cleaned, swept, code, reason, ackSessionEpoch, ackFrame, ackPlanId,
            ackValidUntilMs, ackNextExpectedEventSequence, ackShadowOnly, candidateReturned,
            core.State, core.LeaseExpiresAtMs, core.LastAcceptedFrame, core.LastPlanId, core.NextExpectedEventSequence,
            core.AllowedCapabilities);
}

/// <summary>
/// 一条不可变操作记录。请求保留调用时内容；帧事件列表与目标列表已深拷贝，调用方之后修改原列表不会污染记录。
/// 注意：记录含原始所有者令牌与事件目标，属于本机内存中的敏感排障数据；本版不落盘、不联网、不输出到日志。
/// </summary>
public sealed record BridgeTranscriptEntry(
    BridgeRecordedOutcome Outcome,
    DuoBridgeBeginRequest? BeginRequest,
    DuoBridgePlanFrameV1? PlanFrame,
    DuoBridgeChooseActionV1? ChooseAction,
    DuoBridgeCancelV1? CancelRequest);

/// <summary>完整的纯内存操作转录；不完整转录（记录达到上限后截断）拒绝回放，不能把截断历史宣称为完整。</summary>
public sealed class BridgeTranscript
{
    private readonly ReadOnlyCollection<BridgeTranscriptEntry> _entries;

    public BridgeTranscript(DuoBridgeCapabilitiesV1? advertisedCapabilities, IReadOnlyList<BridgeTranscriptEntry> entries, bool complete = true)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        AdvertisedCapabilities = advertisedCapabilities;
        var copy = new BridgeTranscriptEntry[entries.Count];
        for (var i = 0; i < entries.Count; i++) copy[i] = entries[i];
        _entries = Array.AsReadOnly(copy);
        Complete = complete;
    }

    public DuoBridgeCapabilitiesV1? AdvertisedCapabilities { get; }
    public bool Complete { get; }
    public int Count => _entries.Count;
    public IReadOnlyList<BridgeTranscriptEntry> Entries => _entries;
}

/// <summary>
/// 可选的记录外壳：把同一组调用原样转交现有 BridgeSessionCore，并记录每次返回后的结果。
/// 它没有新增传输、调度、派发或游戏写入；不改变内核任何判定。记录达到上限后停止追加并标记转录不完整。
/// </summary>
public sealed class RecordingBridgeSession
{
    public const int MaxRecordedOperations = 100000;
    private readonly DuoBridgeCapabilitiesV1? _advertised;
    private readonly Func<long> _sourceClock;
    private readonly BridgeSessionCore _session;
    private readonly List<BridgeTranscriptEntry> _entries = new();
    private long _observedClock;
    private bool _complete = true;

    public RecordingBridgeSession(DuoBridgeCapabilitiesV1? advertisedCapabilities, Func<long>? clockMs = null)
    {
        _advertised = advertisedCapabilities;
        _sourceClock = clockMs ?? (() => Environment.TickCount64);
        _session = new BridgeSessionCore(advertisedCapabilities, () => _observedClock = _sourceClock());
    }

    public BridgeSessionCore Session => _session;
    public bool RecordingComplete => _complete;
    public int RecordedCount => _entries.Count;

    public BridgeTranscript Snapshot() => new(_advertised, _entries, _complete);

    public DuoBridgeBeginAck Begin(DuoBridgeBeginRequest? request)
    {
        var ack = _session.Begin(request);
        Add(new(BridgeRecordedOutcome.CaptureBegin(_observedClock, _session, ack), request, null, null, null));
        return ack;
    }

    public DuoBridgePlanAck SubmitPlanFrame(DuoBridgePlanFrameV1? request)
    {
        var snapshot = SnapshotPlanFrame(request);
        var ack = _session.SubmitPlanFrame(request);
        Add(new(BridgeRecordedOutcome.CapturePlan(_observedClock, _session, ack), null, snapshot, null, null));
        return ack;
    }

    public DuoBridgeChooseAck ChooseAction(DuoBridgeChooseActionV1? request)
    {
        var ack = _session.ChooseAction(request);
        Add(new(BridgeRecordedOutcome.CaptureChoose(_observedClock, _session, ack), null, null, request, null));
        return ack;
    }

    public DuoBridgeCancelAck Cancel(DuoBridgeCancelV1? request)
    {
        var ack = _session.Cancel(request);
        Add(new(BridgeRecordedOutcome.CaptureCancel(_observedClock, _session, ack), null, null, null, request));
        return ack;
    }

    public bool SweepExpired()
    {
        var swept = _session.SweepExpired();
        Add(new(BridgeRecordedOutcome.CaptureSweep(_observedClock, _session, swept), null, null, null, null));
        return swept;
    }

    private void Add(BridgeTranscriptEntry entry)
    {
        if (!_complete) return;
        if (_entries.Count >= MaxRecordedOperations)
        {
            _complete = false;
            return;
        }
        _entries.Add(entry);
    }

    private static DuoBridgePlanFrameV1? SnapshotPlanFrame(DuoBridgePlanFrameV1? request)
    {
        if (request == null) return null;
        if (request.Events == null) return request with { Events = null! };
        var events = new DuoBridgeEventV1[request.Events.Count];
        for (var i = 0; i < events.Length; i++)
        {
            var e = request.Events[i];
            if (e == null)
            {
                events[i] = null!;
                continue;
            }
            if (e.TargetGameObjectIds == null)
            {
                events[i] = e with { TargetGameObjectIds = null! };
                continue;
            }
            var targets = new ulong[e.TargetGameObjectIds.Count];
            for (var t = 0; t < targets.Length; t++) targets[t] = e.TargetGameObjectIds[t];
            events[i] = e with { TargetGameObjectIds = targets };
        }
        return request with { Events = events };
    }
}

/// <summary>回放结果：只报告是否逐字段一致、已重放条数、首处不一致及期望/实际值。</summary>
public sealed record BridgeReplayReport(
    bool Matched,
    int TotalEntries,
    int ReplayedEntries,
    int? MismatchOrdinal,
    string? Detail,
    BridgeRecordedOutcome? Expected,
    BridgeRecordedOutcome? Actual);

/// <summary>
/// 纯内存确定性回放：用记录的时间戳驱动一个全新的 BridgeSessionCore，按原顺序重发操作，
/// 将每个回执与调用后状态同记录比较。不接触游戏、不派发、不修改转录。
/// </summary>
public static class BridgeTranscriptReplayer
{
    public static BridgeReplayReport Replay(BridgeTranscript? transcript)
    {
        if (transcript == null) return new(false, 0, 0, null, "MissingTranscript", null, null);
        if (!transcript.Complete) return new(false, transcript.Count, 0, null, "TranscriptIncomplete", null, null);
        long clockMs = 0;
        var core = new BridgeSessionCore(transcript.AdvertisedCapabilities, () => clockMs);
        for (var i = 0; i < transcript.Count; i++)
        {
            var entry = transcript.Entries[i];
            if (entry?.Outcome == null) return new(false, transcript.Count, i, i, "MalformedEntry", null, null);
            var expected = entry.Outcome;
            clockMs = expected.ClockMs;
            BridgeRecordedOutcome actual;
            switch (expected.Operation)
            {
                case BridgeTranscriptOperation.Begin:
                    actual = BridgeRecordedOutcome.CaptureBegin(clockMs, core, core.Begin(entry.BeginRequest));
                    break;
                case BridgeTranscriptOperation.SubmitPlanFrame:
                    actual = BridgeRecordedOutcome.CapturePlan(clockMs, core, core.SubmitPlanFrame(entry.PlanFrame));
                    break;
                case BridgeTranscriptOperation.ChooseAction:
                    actual = BridgeRecordedOutcome.CaptureChoose(clockMs, core, core.ChooseAction(entry.ChooseAction));
                    break;
                case BridgeTranscriptOperation.Cancel:
                    actual = BridgeRecordedOutcome.CaptureCancel(clockMs, core, core.Cancel(entry.CancelRequest));
                    break;
                case BridgeTranscriptOperation.SweepExpired:
                    var swept = core.SweepExpired();
                    actual = BridgeRecordedOutcome.CaptureSweep(clockMs, core, swept);
                    break;
                default:
                    return new(false, transcript.Count, i, i, "UnknownOperation", expected, null);
            }
            if (!Equals(expected, actual))
                return new(false, transcript.Count, i, i, "OutcomeMismatch", expected, actual);
            if (!MatchesFinalSnapshot(entry, core))
                return new(false, transcript.Count, i, i, "RequestSnapshotMismatch", expected, actual);
        }
        return new(true, transcript.Count, transcript.Count, null, null, null, null);
    }

    private static bool Equals(BridgeRecordedOutcome a, BridgeRecordedOutcome b) =>
        a.ClockMs == b.ClockMs && a.Operation == b.Operation && a.Accepted == b.Accepted && a.Cleaned == b.Cleaned &&
        a.Swept == b.Swept && string.Equals(a.Code, b.Code, StringComparison.Ordinal) &&
        string.Equals(a.Reason, b.Reason, StringComparison.Ordinal) && a.AckSessionEpoch == b.AckSessionEpoch &&
        a.AckFrame == b.AckFrame && a.AckPlanId == b.AckPlanId && a.AckValidUntilMs == b.AckValidUntilMs &&
        a.AckNextExpectedEventSequence == b.AckNextExpectedEventSequence && a.AckShadowOnly == b.AckShadowOnly &&
        a.CandidateReturned == b.CandidateReturned && a.StateAfter == b.StateAfter && a.LeaseExpiresAtMs == b.LeaseExpiresAtMs &&
        a.LastAcceptedFrame == b.LastAcceptedFrame && a.LastPlanId == b.LastPlanId &&
        a.NextExpectedEventSequenceAfter == b.NextExpectedEventSequenceAfter && a.AllowedAfter == b.AllowedAfter;

    // 记录与回放必须使用同一份请求内容（深拷贝后的帧事件）；防止未来有人把回放输入换成另一份请求却只比回执。
    private static bool MatchesFinalSnapshot(BridgeTranscriptEntry entry, BridgeSessionCore core)
    {
        var outcome = entry.Outcome;
        return outcome.StateAfter == core.State && outcome.LeaseExpiresAtMs == core.LeaseExpiresAtMs &&
               outcome.LastAcceptedFrame == core.LastAcceptedFrame && outcome.LastPlanId == core.LastPlanId &&
               outcome.NextExpectedEventSequenceAfter == core.NextExpectedEventSequence &&
               outcome.AllowedAfter == core.AllowedCapabilities;
    }
}
