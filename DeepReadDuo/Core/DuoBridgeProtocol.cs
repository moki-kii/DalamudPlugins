namespace DeepReadDuo.Core;

/// <summary>
/// P1 本机桥协议的数据能力位。仅表示桥声明可提供的数据或执行边界，
/// 不代表 DeepReadDuo 已实现对应执行器。未知位一律拒绝，便于后续显式迁移。
/// </summary>
[Flags]
public enum DuoBridgeCapability
{
    None = 0,
    ReadEvents = 1 << 0,
    WorldSnapshots = 1 << 1,
    Receipts = 1 << 2,
    PathQueries = 1 << 3,
    MovementGoals = 1 << 4,
    FacingRequests = 1 << 5,
    ActionCandidates = 1 << 6,
    TargetControl = 1 << 7,
}

public static class DuoBridgeContract
{
    public const int ProtocolVersion = 1;
    public const int MaxIdentityLength = 128;
    public const int MaxOwnerTokenLength = 128;
    public const int MaxDutyCodeLength = 64;
    public const int MaxTargetsPerEvent = 64;
    public const int MaxEventsPerFrame = 4096;
    public const long MinTimeoutMs = 50;
    public const long MaxTimeoutMs = 60_000;
    public const DuoBridgeCapability KnownCapabilities = DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots |
        DuoBridgeCapability.Receipts | DuoBridgeCapability.PathQueries | DuoBridgeCapability.MovementGoals |
        DuoBridgeCapability.FacingRequests | DuoBridgeCapability.ActionCandidates | DuoBridgeCapability.TargetControl;
    public const DuoBridgeCapability ShadowRequired = DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots |
        DuoBridgeCapability.Receipts;

    public static bool IsSafeText(string? value, int maxLength, int minLength = 1)
    {
        if (value == null || value.Length < minLength || value.Length > maxLength) return false;
        if (value.Trim().Length != value.Length) return false;
        foreach (var c in value) if (char.IsControl(c)) return false;
        return true;
    }
}

/// <summary>桥自报的协议版本、构建身份、运行实例与能力。原版 BossMod 没有此契约。</summary>
public sealed record DuoBridgeCapabilitiesV1(int ProtocolVersion, string? BuildIdentity, long RuntimeInstanceId,
    DuoBridgeCapability Supported);

public sealed record DuoBridgeCapabilityAssessment(bool Valid, bool ShadowReady, bool MovementReady, bool FacingReady,
    bool ActionReady, string Reason);

public static class DuoBridgeCapabilityRules
{
    public static DuoBridgeCapabilityAssessment Assess(DuoBridgeCapabilitiesV1? advertised)
    {
        if (advertised == null) return Invalid("缺少能力声明");
        if (advertised.ProtocolVersion != DuoBridgeContract.ProtocolVersion) return Invalid("协议版本不匹配");
        if (!DuoBridgeContract.IsSafeText(advertised.BuildIdentity, DuoBridgeContract.MaxIdentityLength)) return Invalid("桥构建身份缺失或格式非法");
        if (advertised.RuntimeInstanceId <= 0) return Invalid("桥运行实例号缺失");
        if ((advertised.Supported & ~DuoBridgeContract.KnownCapabilities) != 0) return Invalid("能力声明含未知位");
        if ((advertised.Supported & DuoBridgeContract.ShadowRequired) != DuoBridgeContract.ShadowRequired) return Invalid("缺少影子观察所需的事件、快照或回执能力");
        var movement = (advertised.Supported & (DuoBridgeCapability.PathQueries | DuoBridgeCapability.MovementGoals | DuoBridgeCapability.Receipts)) ==
            (DuoBridgeCapability.PathQueries | DuoBridgeCapability.MovementGoals | DuoBridgeCapability.Receipts);
        var facing = (advertised.Supported & (DuoBridgeCapability.FacingRequests | DuoBridgeCapability.Receipts)) ==
            (DuoBridgeCapability.FacingRequests | DuoBridgeCapability.Receipts);
        var action = (advertised.Supported & (DuoBridgeCapability.ActionCandidates | DuoBridgeCapability.TargetControl | DuoBridgeCapability.Receipts)) ==
            (DuoBridgeCapability.ActionCandidates | DuoBridgeCapability.TargetControl | DuoBridgeCapability.Receipts);
        return new(true, true, movement, facing, action, "协议与基础能力核对通过；仅为数据能力声明");
    }

    private static DuoBridgeCapabilityAssessment Invalid(string reason) => new(false, false, false, false, false, reason);
}

public enum DuoBridgeSessionState { Idle, Active, Faulted, Ended }

public sealed record DuoBridgeBeginRequest(int ProtocolVersion, string? BuildIdentity, long RuntimeInstanceId,
    string? OwnerToken, string? DutyCode, DuoBridgeCapability AllowedCapabilities, long TimeoutMs);

public sealed record DuoBridgeBeginAck(bool Accepted, string Code, long SessionEpoch, long ExpiresAtMs, string Reason);

/// <summary>单个不可变事件信封。原始游戏对象不跨桥传递，只传对象标识与整数值。</summary>
public sealed record DuoBridgeEventV1(long Sequence, long AtMsFromStart, ulong SourceGameObjectId, uint EventKind,
    uint ActionOrStatusId, IReadOnlyList<ulong>? TargetGameObjectIds);

/// <summary>桥在原生世界更新后送入的整帧信封；Events 必须是连续事件序号的一段。</summary>
public sealed record DuoBridgePlanFrameV1(string? OwnerToken, long SessionEpoch, long Frame, long WorldRevision,
    IReadOnlyList<DuoBridgeEventV1>? Events);

public sealed record DuoBridgePlanAck(bool Accepted, string Code, string Reason, long SessionEpoch, long Frame,
    long PlanId, long ValidUntilMs, bool ShadowOnly, long NextExpectedEventSequence);

public sealed record DuoBridgeChooseActionV1(string? OwnerToken, long SessionEpoch, long Frame, long PlanId,
    long WorldRevision);

public sealed record DuoBridgeActionCandidateV1(uint ActionId, ulong TargetGameObjectId, long ValidUntilMs);

public sealed record DuoBridgeChooseAck(bool Accepted, string Code, string Reason, long SessionEpoch, long Frame,
    long PlanId, DuoBridgeActionCandidateV1? Candidate, bool ShadowOnly);

public sealed record DuoBridgeCancelV1(string? OwnerToken, long SessionEpoch, string? Reason);

public sealed record DuoBridgeCancelAck(bool Cleaned, string Code, string Reason, long SessionEpoch);
