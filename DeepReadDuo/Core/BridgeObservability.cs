using System.Collections.ObjectModel;

namespace DeepReadDuo.Core;

/// <summary>本机桥数据源报告的失败类别；只有固定枚举，不接受任意异常消息。</summary>
public enum BridgeSourceFailure
{
    None,
    Disconnected,
    ReadTimeout,
    MalformedOutcome,
}

/// <summary>最近一次会话快照的相位；Unknown 表示尚无观察或读数无法识别。</summary>
public enum BridgeSessionPhase
{
    Unknown,
    Idle,
    Active,
    Faulted,
    Ended,
}

/// <summary>对外显示的健康结论。它只描述观测到的事实，不证明网络、游戏客户端或战斗状态正常。</summary>
public enum BridgeHealthStatus
{
    Unknown,
    Healthy,
    Degraded,
    Expired,
    Faulted,
    Stopped,
    Unresponsive,
}

/// <summary>一条脱敏的健康变化记录；不包含原始回执理由、令牌、目标或异常文本。</summary>
public sealed record BridgeHealthTransition(
    long ClockMs,
    BridgeHealthStatus PreviousStatus,
    BridgeHealthStatus Status,
    BridgeSessionPhase SessionPhase,
    string? ReasonCode);

/// <summary>
/// 只读诊断报告。RejectionsByCode 的值是累计次数；字典与历史列表均为独立只读副本。
/// 报告可以安全展示，不携带原始转录或原始回执正文。
/// </summary>
public sealed record BridgeHealthReport(
    long ClockMs,
    bool IsFrozen,
    BridgeHealthStatus Status,
    string? ReasonCode,
    BridgeSessionPhase SessionPhase,
    long SessionEpoch,
    long LastPlanId,
    long LeaseExpiresAtMs,
    long LeaseRemainingMs,
    long NextExpectedEventSequence,
    bool LastAckShadowOnly,
    long ObservedOperations,
    long AcceptedOperations,
    long RejectedOperations,
    long CancelledOperations,
    long SweepObservations,
    long ShadowPlanAcks,
    long ShadowEmptyCandidateAcks,
    long UnexpectedCandidates,
    long ShadowContractViolations,
    long InvalidInputs,
    IReadOnlyDictionary<string, int> RejectionsByCode,
    IReadOnlyList<BridgeHealthTransition> RecentTransitions);

/// <summary>
/// P1 离线健康观测器：消费现有 RecordingBridgeSession 的归一化结果、数据源心跳时刻与失败类别，
/// 形成限额内存的脱敏报告。它没有网络、线程、计时器、游戏读取、派发或写文件能力；
/// 心跳与失败由未来传输宿主显式告知，未收到心跳绝不推断为健康。
/// </summary>
public sealed class BridgeHealthMonitor
{
    public const long DefaultHeartbeatTimeoutMs = 1500;
    public const int MaxTransitions = 32;
    private const int MaxRejectionLabels = 24;
    private const string UnclassifiedReject = "UnclassifiedReject";
    private const string OverflowReject = "OtherReject";

    // 仅允许本仓库 BridgeSessionCore 已定义的归一化代码进入报告；任何其他字符串（包括被篡改的令牌）都不保留。
    private static readonly HashSet<string> SafeCodes = new(StringComparer.Ordinal)
    {
        "InvalidAdvertisement", "MissingRequest", "AlreadyActive", "ProtocolMismatch", "IdentityMismatch",
        "InvalidOwnerToken", "InvalidDutyCode", "InvalidCapabilities", "UnsupportedCapability", "MissingCapability",
        "InvalidTimeout", "LeaseExpired", "NoActiveSession", "SessionFaulted", "OwnerMismatch", "StaleSessionEpoch",
        "DuplicateOrOutOfOrderFrame", "FrameGap", "WorldRevisionRegressed", "MissingEvents", "TooManyEvents",
        "InvalidEventSequenceOrEnvelope", "StaleOrUnknownFrame", "StaleOrUnknownPlan", "RevisionMismatch",
        "PlanExpired", "OwnerOrEpochMismatch",
    };

    private readonly long _heartbeatTimeoutMs;
    private readonly List<BridgeHealthTransition> _transitions = new();
    private readonly SortedDictionary<string, int> _rejections = new(StringComparer.Ordinal);
    private long _lastClock;
    private bool _clockRegressed;
    private bool _heartbeatSeen;
    private long _lastHeartbeatAtMs;
    private BridgeSourceFailure _sourceFailure;
    private BridgeSessionPhase _phase = BridgeSessionPhase.Unknown;
    private long _epoch;
    private long _planId;
    private long _leaseExpiresAtMs;
    private long _nextExpectedEventSequence;
    private bool _lastAckShadowOnly;
    private long _observed;
    private long _accepted;
    private long _rejected;
    private long _cancelled;
    private long _sweeps;
    private long _shadowPlanAcks;
    private long _shadowEmptyCandidates;
    private long _unexpectedCandidates;
    private long _shadowViolations;
    private long _invalidInputs;
    private bool _frozen;
    private BridgeHealthReport? _frozenReport;

    public BridgeHealthMonitor(long heartbeatTimeoutMs = DefaultHeartbeatTimeoutMs)
    {
        if (heartbeatTimeoutMs <= 0) throw new ArgumentOutOfRangeException(nameof(heartbeatTimeoutMs));
        _heartbeatTimeoutMs = heartbeatTimeoutMs;
        _lastClock = long.MinValue;
    }

    public long HeartbeatTimeoutMs => _heartbeatTimeoutMs;
    public bool IsFrozen => _frozen;

    /// <summary>记录一次有效数据源心跳；时间倒退或已冻结时不接受。</summary>
    public bool Heartbeat(long nowMs)
    {
        if (_frozen || !Advance(nowMs)) return false;
        _heartbeatSeen = true;
        _lastHeartbeatAtMs = nowMs;
        _sourceFailure = BridgeSourceFailure.None;
        Touch(nowMs);
        return true;
    }

    /// <summary>数据源主动报告断开、超时或畸形；None 不是失败，拒绝作为失败输入。</summary>
    public bool ReportSourceFailure(long nowMs, BridgeSourceFailure failure)
    {
        if (failure == BridgeSourceFailure.None) throw new ArgumentOutOfRangeException(nameof(failure));
        if (_frozen || !Advance(nowMs)) return false;
        _sourceFailure = failure;
        Touch(nowMs);
        return true;
    }

    /// <summary>
    /// 消费一条 RecordingBridgeSession 结果。只读取归一化枚举、计数与状态字段，从不保存 Outcome.Reason。
    /// null、未知操作或非法状态失败关闭并计入异常输入；它们不会让报告变成健康。
    /// </summary>
    public bool Observe(BridgeRecordedOutcome? outcome)
    {
        if (_frozen) return false;
        if (outcome == null)
        {
            _invalidInputs++;
            _sourceFailure = BridgeSourceFailure.MalformedOutcome;
            Touch(_lastClock == long.MinValue ? 0 : _lastClock);
            return false;
        }
        if (!Advance(outcome.ClockMs)) return false;
        _observed++;
        var validOperation = true;
        switch (outcome.Operation)
        {
            case BridgeTranscriptOperation.Begin:
            case BridgeTranscriptOperation.SubmitPlanFrame:
            case BridgeTranscriptOperation.ChooseAction:
                if (outcome.Accepted)
                {
                    _accepted++;
                    if (outcome.Operation == BridgeTranscriptOperation.SubmitPlanFrame)
                    {
                        if (outcome.AckShadowOnly) _shadowPlanAcks++;
                        else _shadowViolations++;
                    }
                    if (outcome.Operation == BridgeTranscriptOperation.ChooseAction)
                    {
                        if (outcome.CandidateReturned) _unexpectedCandidates++;
                        else _shadowEmptyCandidates++;
                    }
                }
                else
                {
                    _rejected++;
                    AddRejection(outcome.Code);
                }
                break;
            case BridgeTranscriptOperation.Cancel:
                if (outcome.Cleaned) _cancelled++;
                else
                {
                    _rejected++;
                    AddRejection(outcome.Code);
                }
                break;
            case BridgeTranscriptOperation.SweepExpired:
                _sweeps++;
                break;
            default:
                validOperation = false;
                _invalidInputs++;
                _rejected++;
                AddRejection(UnclassifiedReject);
                _sourceFailure = BridgeSourceFailure.MalformedOutcome;
                break;
        }

        _phase = MapPhase(outcome.StateAfter);
        _epoch = outcome.AckSessionEpoch;
        _planId = outcome.LastPlanId;
        _leaseExpiresAtMs = outcome.LeaseExpiresAtMs;
        _nextExpectedEventSequence = outcome.NextExpectedEventSequenceAfter;
        _lastAckShadowOnly = outcome.AckShadowOnly;
        if (_phase == BridgeSessionPhase.Unknown)
        {
            _invalidInputs++;
            _sourceFailure = BridgeSourceFailure.MalformedOutcome;
        }
        Touch(outcome.ClockMs);
        return validOperation && outcome.StateAfter is DuoBridgeSessionState.Idle or DuoBridgeSessionState.Active
            or DuoBridgeSessionState.Faulted or DuoBridgeSessionState.Ended;
    }

    /// <summary>读取当前结论并推进虚拟时钟；只可能让活动租约到期或心跳超时显现，不修改会话内核。</summary>
    public BridgeHealthReport Poll(long nowMs)
    {
        if (_frozen) return _frozenReport!;
        Advance(nowMs);
        return Touch(nowMs);
    }

    /// <summary>停止观测并冻结最终报告；之后心跳、失败、观察、轮询与再次冻结都不再改变计数。</summary>
    public BridgeHealthReport Freeze(long nowMs, string reasonCode = "HostStopped")
    {
        if (_frozen) return _frozenReport!;
        Advance(nowMs);
        var current = Touch(nowMs);
        var safeReason = IsSafeReasonCode(reasonCode) ? reasonCode : "HostStopped";
        var stopped = current with { Status = BridgeHealthStatus.Stopped, ReasonCode = safeReason, IsFrozen = true };
        if (current.Status != BridgeHealthStatus.Stopped || current.ReasonCode != safeReason)
            AppendTransition(new BridgeHealthTransition(_lastClock, current.Status, BridgeHealthStatus.Stopped, current.SessionPhase, safeReason));
        stopped = stopped with { RecentTransitions = SnapshotTransitions() };
        _frozenReport = stopped;
        _frozen = true;
        return stopped;
    }

    /// <summary>清空全部统计、异常与冻结状态，用于下一次明确的新观测会话；不会触碰 BridgeSessionCore。</summary>
    public void Reset()
    {
        _transitions.Clear();
        _rejections.Clear();
        _lastClock = long.MinValue;
        _clockRegressed = false;
        _heartbeatSeen = false;
        _lastHeartbeatAtMs = 0;
        _sourceFailure = BridgeSourceFailure.None;
        _phase = BridgeSessionPhase.Unknown;
        _epoch = 0;
        _planId = 0;
        _leaseExpiresAtMs = 0;
        _nextExpectedEventSequence = 0;
        _lastAckShadowOnly = false;
        _observed = _accepted = _rejected = _cancelled = _sweeps = 0;
        _shadowPlanAcks = _shadowEmptyCandidates = _unexpectedCandidates = _shadowViolations = _invalidInputs = 0;
        _frozen = false;
        _frozenReport = null;
    }

    private bool Advance(long nowMs)
    {
        if (nowMs < _lastClock)
        {
            _clockRegressed = true;
            Touch(_lastClock);
            return false;
        }
        _lastClock = nowMs;
        return true;
    }

    private BridgeHealthReport Touch(long nowMs)
    {
        var report = Compute();
        var last = _transitions.Count == 0 ? null : _transitions[_transitions.Count - 1];
        if (last == null || last.Status != report.Status || last.ReasonCode != report.ReasonCode ||
            last.SessionPhase != report.SessionPhase)
        {
            // 时间推进但结论未变时不追加记录；只有结论、原因或相位变化才占限额历史。
            AppendTransition(new BridgeHealthTransition(nowMs, last?.Status ?? report.Status, report.Status, report.SessionPhase, report.ReasonCode));
            // Compute 返回的历史快照在追加之前生成；重新取一次让调用方立即看到本次转移。
            report = Compute();
        }
        return report;
    }

    private void AppendTransition(BridgeHealthTransition transition)
    {
        if (_transitions.Count >= MaxTransitions) _transitions.RemoveAt(0);
        _transitions.Add(transition);
    }

    private BridgeHealthReport Compute()
    {
        BridgeHealthStatus status;
        string? reason = null;
        var phase = _phase;
        if (_clockRegressed)
        {
            status = BridgeHealthStatus.Unknown;
            reason = "ClockRegressed";
        }
        else if (_sourceFailure != BridgeSourceFailure.None)
        {
            status = BridgeHealthStatus.Unknown;
            reason = _sourceFailure.ToString();
        }
        else if (phase == BridgeSessionPhase.Faulted)
        {
            status = BridgeHealthStatus.Faulted;
            reason = "SessionFaulted";
        }
        else if (phase == BridgeSessionPhase.Ended)
        {
            status = BridgeHealthStatus.Stopped;
            reason = "SessionEnded";
        }
        else if (!_heartbeatSeen)
        {
            status = BridgeHealthStatus.Unknown;
            reason = "HeartbeatNeverSeen";
        }
        else if (_lastClock > _lastHeartbeatAtMs && _lastClock - _lastHeartbeatAtMs > _heartbeatTimeoutMs)
        {
            status = BridgeHealthStatus.Unresponsive;
            reason = "HeartbeatTimeout";
        }
        else if (phase == BridgeSessionPhase.Unknown)
        {
            status = BridgeHealthStatus.Unknown;
            reason = "NoSessionObservation";
        }
        else if (phase == BridgeSessionPhase.Idle)
        {
            status = BridgeHealthStatus.Stopped;
            reason = "SessionIdle";
        }
        else if (phase == BridgeSessionPhase.Active)
        {
            if (_lastClock >= _leaseExpiresAtMs)
            {
                status = BridgeHealthStatus.Expired;
                reason = "LeaseExpired";
            }
            else if (_shadowViolations > 0)
            {
                status = BridgeHealthStatus.Degraded;
                reason = "ShadowContractViolation";
            }
            else if (_unexpectedCandidates > 0)
            {
                status = BridgeHealthStatus.Degraded;
                reason = "UnexpectedCandidate";
            }
            else
            {
                status = BridgeHealthStatus.Healthy;
            }
        }
        else
        {
            status = BridgeHealthStatus.Unknown;
            reason = "UnknownSessionPhase";
        }

        long remaining = 0;
        if (_phase == BridgeSessionPhase.Active && _lastClock != long.MinValue && _leaseExpiresAtMs > _lastClock)
            remaining = _leaseExpiresAtMs - _lastClock;
        return new BridgeHealthReport(
            _lastClock == long.MinValue ? 0 : _lastClock, false, status, reason, _phase, _epoch, _planId, _leaseExpiresAtMs,
            remaining, _nextExpectedEventSequence, _lastAckShadowOnly, _observed, _accepted, _rejected, _cancelled, _sweeps,
            _shadowPlanAcks, _shadowEmptyCandidates, _unexpectedCandidates, _shadowViolations, _invalidInputs,
            new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(_rejections, StringComparer.Ordinal)),
            SnapshotTransitions());
    }

    private IReadOnlyList<BridgeHealthTransition> SnapshotTransitions()
    {
        var copy = new BridgeHealthTransition[_transitions.Count];
        _transitions.CopyTo(copy);
        return Array.AsReadOnly(copy);
    }

    private void AddRejection(string? code)
    {
        var safe = code != null && SafeCodes.Contains(code) ? code : UnclassifiedReject;
        if (!_rejections.ContainsKey(safe) && _rejections.Count >= MaxRejectionLabels)
        {
            _rejections.TryGetValue(OverflowReject, out var overflow);
            _rejections[OverflowReject] = overflow + 1;
            return;
        }
        _rejections.TryGetValue(safe, out var count);
        _rejections[safe] = count + 1;
    }

    private static BridgeSessionPhase MapPhase(DuoBridgeSessionState state) => state switch
    {
        DuoBridgeSessionState.Idle => BridgeSessionPhase.Idle,
        DuoBridgeSessionState.Active => BridgeSessionPhase.Active,
        DuoBridgeSessionState.Faulted => BridgeSessionPhase.Faulted,
        DuoBridgeSessionState.Ended => BridgeSessionPhase.Ended,
        _ => BridgeSessionPhase.Unknown,
    };

    private static bool IsSafeReasonCode(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 32) return false;
        foreach (var c in text)
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))) return false;
        return true;
    }
}
