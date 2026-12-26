namespace DeepReadDuo.Core;

/// <summary>
/// P1 协议内核：只校验本机桥信封的生命周期、所有代、连续序号、持续续期与整帧时效。
/// 它不是 IPC 实现，不加载 BossMod，也没有寻路、派发或游戏写入路径。
/// 所有计划回执固定标记 ShadowOnly；ChooseAction 固定返回空候选。
/// </summary>
public sealed class BridgeSessionCore
{
    private readonly DuoBridgeCapabilitiesV1? _advertised;
    private readonly DuoBridgeCapabilityAssessment _assessment;
    private readonly Func<long> _clockMs;
    private string? _ownerToken;
    private string _dutyCode = "";
    private DuoBridgeCapability _allowed = DuoBridgeCapability.None;
    private long _timeoutMs;
    private long _epoch;
    private long _expiresAtMs;
    private long _lastFrame = -1;
    private long _lastPlanId;
    private long _lastPlanValidUntilMs;
    private long _lastWorldRevision = long.MinValue;
    private long _nextExpectedEventSequence;

    public BridgeSessionCore(DuoBridgeCapabilitiesV1? advertised, Func<long>? clockMs = null)
    {
        _advertised = advertised;
        _assessment = DuoBridgeCapabilityRules.Assess(advertised);
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        LastReason = _assessment.Reason;
    }

    public DuoBridgeSessionState State { get; private set; } = DuoBridgeSessionState.Idle;
    public string LastReason { get; private set; }
    public long SessionEpoch => _epoch;
    public long LeaseExpiresAtMs => State == DuoBridgeSessionState.Active ? _expiresAtMs : 0;
    public long LastAcceptedFrame => _lastFrame;
    public long LastPlanId => _lastPlanId;
    public long NextExpectedEventSequence => _nextExpectedEventSequence;
    public DuoBridgeCapability AllowedCapabilities => State == DuoBridgeSessionState.Active ? _allowed : DuoBridgeCapability.None;
    public DuoBridgeCapabilityAssessment Advertisement => _assessment;
    /// <summary>本版本没有任何候选人求值器接入；即使桥声明执行能力也只能走影子信封。</summary>
    public bool ShadowOnly => true;

    public DuoBridgeBeginAck Begin(DuoBridgeBeginRequest? request)
    {
        var now = _clockMs();
        SweepExpired(now);
        if (!_assessment.Valid) return BeginReject("InvalidAdvertisement", _assessment.Reason);
        if (request == null) return BeginReject("MissingRequest", "缺少开始请求");
        if (State == DuoBridgeSessionState.Active) return BeginReject("AlreadyActive", "已有本机桥所有者，先显式结束或等待过期");
        if (request.ProtocolVersion != DuoBridgeContract.ProtocolVersion) return BeginReject("ProtocolMismatch", "协议版本不匹配");
        if (_advertised == null || !string.Equals(request.BuildIdentity, _advertised.BuildIdentity, StringComparison.Ordinal) ||
            request.RuntimeInstanceId != _advertised.RuntimeInstanceId) return BeginReject("IdentityMismatch", "构建身份或运行实例不匹配能力声明");
        if (!DuoBridgeContract.IsSafeText(request.OwnerToken, DuoBridgeContract.MaxOwnerTokenLength)) return BeginReject("InvalidOwnerToken", "所有者令牌缺失或格式非法");
        if (!DuoBridgeContract.IsSafeText(request.DutyCode, DuoBridgeContract.MaxDutyCodeLength)) return BeginReject("InvalidDutyCode", "副本代号缺失或格式非法");
        if (request.AllowedCapabilities == DuoBridgeCapability.None || (request.AllowedCapabilities & ~DuoBridgeContract.KnownCapabilities) != 0)
            return BeginReject("InvalidCapabilities", "申请的能力为空或含未知位");
        if ((request.AllowedCapabilities & ~_advertised!.Supported) != 0) return BeginReject("UnsupportedCapability", "申请了桥未声明的能力");
        if ((request.AllowedCapabilities & DuoBridgeCapability.MovementGoals) != 0 && !_assessment.MovementReady)
            return BeginReject("MissingCapability", "声明移动目标缺少路径查询、移动能力或回执基础");
        if ((request.AllowedCapabilities & DuoBridgeCapability.FacingRequests) != 0 && !_assessment.FacingReady)
            return BeginReject("MissingCapability", "声明面向请求缺少面向或回执能力");
        if ((request.AllowedCapabilities & (DuoBridgeCapability.ActionCandidates | DuoBridgeCapability.TargetControl)) != 0 && !_assessment.ActionReady)
            return BeginReject("MissingCapability", "声明动作或目标能力缺少候选、目标控制或回执基础");
        if (request.TimeoutMs < DuoBridgeContract.MinTimeoutMs || request.TimeoutMs > DuoBridgeContract.MaxTimeoutMs)
            return BeginReject("InvalidTimeout", "续期超时必须在允许范围内");
        _epoch++;
        _ownerToken = request.OwnerToken;
        _dutyCode = request.DutyCode!;
        _allowed = request.AllowedCapabilities;
        _timeoutMs = request.TimeoutMs;
        _expiresAtMs = now + request.TimeoutMs;
        _lastFrame = -1;
        _lastPlanId = 0;
        _lastPlanValidUntilMs = 0;
        _lastWorldRevision = long.MinValue;
        _nextExpectedEventSequence = 0;
        State = DuoBridgeSessionState.Active;
        LastReason = "本机桥影子会话开始；只校验信封，不执行任何动作";
        return new(true, "Started", _epoch, _expiresAtMs, LastReason);
    }

    public DuoBridgePlanAck SubmitPlanFrame(DuoBridgePlanFrameV1? request)
    {
        var now = _clockMs();
        var swept = SweepExpired(now);
        var rejected = ValidateActive(request?.OwnerToken, request?.SessionEpoch ?? 0);
        if (swept) return PlanReject(request, "LeaseExpired", "续期超时，旧会话与计划已作废");
        if (rejected != null) return PlanReject(request, rejected.Value.Code, rejected.Value.Reason);
        if (request!.Frame != _lastFrame + 1)
        {
            if (request.Frame <= _lastFrame) return PlanReject(request, "DuplicateOrOutOfOrderFrame", "帧号重复或倒退；不重复续期或生成计划");
            Fault("帧号不连续，无法证明没有漏帧");
            return PlanReject(request, "FrameGap", LastReason);
        }
        if (request.WorldRevision < _lastWorldRevision)
        {
            Fault("世界修订号倒退");
            return PlanReject(request, "WorldRevisionRegressed", LastReason);
        }
        var events = request.Events;
        if (events == null)
        {
            Fault("帧缺少明确的事件列表");
            return PlanReject(request, "MissingEvents", LastReason);
        }
        if (events.Count > DuoBridgeContract.MaxEventsPerFrame)
        {
            Fault("单帧事件数超过协议上限");
            return PlanReject(request, "TooManyEvents", LastReason);
        }
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e == null || e.Sequence != _nextExpectedEventSequence + i || e.AtMsFromStart < 0 || e.TargetGameObjectIds == null ||
                e.TargetGameObjectIds.Count > DuoBridgeContract.MaxTargetsPerEvent)
            {
                Fault("事件序号重复、缺序或事件信封非法");
                return PlanReject(request, "InvalidEventSequenceOrEnvelope", LastReason);
            }
            for (var t = 0; t < e.TargetGameObjectIds.Count; t++)
                if (e.TargetGameObjectIds[t] == 0)
                {
                    Fault("事件目标含空对象标识");
                    return PlanReject(request, "InvalidEventSequenceOrEnvelope", LastReason);
                }
        }
        _lastFrame = request.Frame;
        _lastWorldRevision = request.WorldRevision;
        _nextExpectedEventSequence += events.Count;
        _lastPlanId++;
        _expiresAtMs = now + _timeoutMs;
        _lastPlanValidUntilMs = _expiresAtMs;
        LastReason = "影子帧信封已受理：只记录生命周期，不提交移动、面向或动作";
        return new(true, "ShadowFrameAccepted", LastReason, _epoch, _lastFrame, _lastPlanId, _lastPlanValidUntilMs, true, _nextExpectedEventSequence);
    }

    public DuoBridgeChooseAck ChooseAction(DuoBridgeChooseActionV1? request)
    {
        var now = _clockMs();
        var swept = SweepExpired(now);
        var rejected = ValidateActive(request?.OwnerToken, request?.SessionEpoch ?? 0);
        if (swept) return ChooseReject(request, "LeaseExpired", "续期超时，旧会话与计划已作废");
        if (rejected != null) return ChooseReject(request, rejected.Value.Code, rejected.Value.Reason);
        if (request!.Frame != _lastFrame || _lastPlanId == 0) return ChooseReject(request, "StaleOrUnknownFrame", "动作询问必须指向最近一次已受理影子帧");
        if (request.PlanId != _lastPlanId) return ChooseReject(request, "StaleOrUnknownPlan", "计划号不是当前计划");
        if (request.WorldRevision != _lastWorldRevision) return ChooseReject(request, "RevisionMismatch", "动作询问的世界修订号不是当前帧");
        if (now >= _lastPlanValidUntilMs) return ChooseReject(request, "PlanExpired", "当前影子计划已过期");
        // 尚无职业候选求值器，也尚无执行器。即使桥声明了动作/目标能力，也绝不返回猜测候选。
        const string reason = "影子模式：本版未接入职业候选求值，不返回候选也不提交";
        LastReason = reason;
        return new(true, "ShadowOnlyNoCandidate", reason, _epoch, _lastFrame, _lastPlanId, null, true);
    }

    public DuoBridgeCancelAck Cancel(DuoBridgeCancelV1? request)
    {
        var now = _clockMs();
        SweepExpired(now);
        if (request == null) return new(false, "MissingRequest", "缺少取消请求", _epoch);
        if (State == DuoBridgeSessionState.Active && string.Equals(request.OwnerToken, _ownerToken, StringComparison.Ordinal) && request.SessionEpoch == _epoch)
        {
            Clear();
            State = DuoBridgeSessionState.Ended;
            LastReason = "所有者按当前代显式取消；旧计划和执行权均已作废";
            return new(true, "Cancelled", LastReason, _epoch);
        }
        if (State == DuoBridgeSessionState.Faulted || State == DuoBridgeSessionState.Ended || State == DuoBridgeSessionState.Idle)
        {
            LastReason = "会话已不活动，没有本代待处理计划";
            return new(true, "AlreadyInactive", LastReason, _epoch);
        }
        return new(false, "OwnerOrEpochMismatch", "取消请求不属于当前所有者代；不影响当前会话", _epoch);
    }

    /// <summary>由本机看门狗主动检查过期；没有传输层心跳，只有显式帧续期。</summary>
    public bool SweepExpired()
    {
        var now = _clockMs();
        return SweepExpired(now);
    }

    private bool SweepExpired(long now)
    {
        if (State != DuoBridgeSessionState.Active || now < _expiresAtMs) return false;
        Fault("桥续期超时；旧会话、旧计划、旧动作许可全部作废");
        return true;
    }

    private (string Code, string Reason)? ValidateActive(string? ownerToken, long epoch)
    {
        if (State == DuoBridgeSessionState.Faulted) return ("SessionFaulted", LastReason);
        if (State != DuoBridgeSessionState.Active) return ("NoActiveSession", "没有活动的本机桥会话");
        if (!string.Equals(ownerToken, _ownerToken, StringComparison.Ordinal)) return ("OwnerMismatch", "所有者令牌不匹配");
        if (epoch != _epoch) return ("StaleSessionEpoch", "会话代不匹配；旧代请求已作废");
        return null;
    }

    private void Fault(string reason)
    {
        Clear();
        State = DuoBridgeSessionState.Faulted;
        LastReason = reason;
    }

    private void Clear()
    {
        _ownerToken = null;
        _allowed = DuoBridgeCapability.None;
        _expiresAtMs = 0;
        _lastPlanValidUntilMs = 0;
    }

    private DuoBridgeBeginAck BeginReject(string code, string reason)
    {
        LastReason = reason;
        return new(false, code, _epoch, 0, reason);
    }

    private DuoBridgePlanAck PlanReject(DuoBridgePlanFrameV1? request, string code, string reason)
    {
        LastReason = reason;
        return new(false, code, reason, _epoch, request?.Frame ?? -1, _lastPlanId, 0, true, _nextExpectedEventSequence);
    }

    private DuoBridgeChooseAck ChooseReject(DuoBridgeChooseActionV1? request, string code, string reason)
    {
        LastReason = reason;
        return new(false, code, reason, _epoch, request?.Frame ?? -1, request?.PlanId ?? 0, null, true);
    }
}
