namespace DeepReadDuo.Core;

public enum DutyStepError
{
    None,
    PullClosed,
    InvalidOwnerToken,
    InvalidMechanicKey,
    FrameNotEstablished,
    FrameInvalid,
    FrameRegressed,
    ClockRegressed,
    MechanicClosed,
    InvalidCapability,
    InvalidPurpose,
    InvalidValidity,
    NotAuthorized,
    StaleStepRevision,
    StaleMechanic,
    StaleLease,
    DecisionFrameExpired,
    AlreadyClosed,
}

/// <summary>
/// 某个机制实例的特定步骤修订上的执行许可值。它没有回调、动作执行器或游戏对象引用；
/// 只是把 Owner/Duty/Pull/Mechanic/StepRevision/Frame/Capability/时间窗绑定在一起，供未来执行边界再次校验。
/// 不包含可作为凭据使用的随机数或原始游戏身份；日志若需记录只能写匿名编号。
/// </summary>
public sealed class DutyStepLease
{
    internal DutyStepLease(MechanicContext source, DutyLease underlying)
    {
        Source = source;
        Underlying = underlying;
        Owner = source.Owner;
        DutyInstanceId = underlying.DutyInstanceId;
        LocalContentId = underlying.LocalContentId;
        LocalSlot = underlying.LocalSlot;
        DutyEpoch = underlying.DutyEpoch;
        PullEpoch = underlying.PullEpoch;
        AuthorizationEpoch = underlying.AuthorizationEpoch;
        MechanicInstanceId = source.MechanicInstanceId;
        MechanicKey = source.MechanicKey;
        StepRevision = source.StepRevision;
        Frame = source.LeaseFrame;
        Capability = underlying.Capability;
        Purpose = underlying.Purpose;
        IssuedAtMs = underlying.IssuedAtMs;
        ValidUntilMs = underlying.ValidUntilMs;
    }

    public string Owner { get; }
    public string DutyInstanceId { get; }
    public ulong LocalContentId { get; }
    public DuoSlot LocalSlot { get; }
    public long DutyEpoch { get; }
    public long PullEpoch { get; }
    public long AuthorizationEpoch { get; }
    public long MechanicInstanceId { get; }
    public string MechanicKey { get; }
    public long StepRevision { get; }
    public long Frame { get; }
    public DutyCapability Capability { get; }
    public string Purpose { get; }
    public long IssuedAtMs { get; }
    public long ValidUntilMs { get; }
    internal MechanicContext Source { get; }
    internal DutyLease Underlying { get; }
}

/// <summary>
/// P0 机制实例与步骤代号。一个机制实例可以依次开立多个步骤修订；开新修订立刻使该实例旧修订许可失效。
/// Movement 路径许可可在同一修订、同一有效期链上逐帧续期；其余动作类许可必须仍处于同一决策帧。
/// Close 收回本机制全部许可但保留外层战斗；整场结束、重试或统一停止由 PullContext 一并收回。
/// 本类只保存内存代号与时间窗，不执行、不排队、不访问任何游戏或网络接口。
/// </summary>
public sealed class MechanicContext
{
    private static long _nextMechanicId;
    private readonly PullContext _pull;
    private long? _currentIssuedAtMs;
    private long? _currentValidUntilMs;

    internal MechanicContext(PullContext pull, string owner, string mechanicKey, long createdAtMs)
    {
        _pull = pull;
        MechanicInstanceId = Interlocked.Increment(ref _nextMechanicId);
        Owner = owner;
        MechanicKey = mechanicKey;
        CreatedAtMs = createdAtMs;
    }

    public long MechanicInstanceId { get; }
    public string Owner { get; }
    public string MechanicKey { get; }
    public long DutyEpoch => _pull.DutyEpoch;
    public long PullEpoch => _pull.PullEpoch;
    public long CreatedAtMs { get; }
    public bool IsClosed { get; private set; }
    public string? CloseReason { get; private set; }
    public long? ClosedAtMs { get; private set; }
    public long StepRevision { get; private set; }
    public DutyCapability ActiveStepCapability { get; private set; } = DutyCapability.None;
    public string? ActiveStepPurpose { get; private set; }
    public long? ActiveStepFrame { get; private set; }
    internal long LeaseFrame { get; private set; }

    /// <summary>
    /// 在已授权能力内开立新的步骤修订。只有此前全部校验通过后才改修订；失败不消耗修订也不签发许可。
    /// validUntilMs 必须晚于 nowMs 且窗口不超过 DutySessionCore.MaxLeaseWindowMs。
    /// </summary>
    public DutyStepLease? OpenStep(DutyCapability capability, string? purpose, long nowMs, long validUntilMs, out DutyStepError error)
    {
        if (IsClosed) { error = DutyStepError.MechanicClosed; return null; }
        if (!_pull.IsUsable) { error = DutyStepError.PullClosed; return null; }
        if (!DutyCapabilityRules.IsSingleKnown(capability)) { error = DutyStepError.InvalidCapability; return null; }
        if (!DutySessionCore.IsReason(purpose, 96)) { error = DutyStepError.InvalidPurpose; return null; }
        if (validUntilMs <= nowMs || validUntilMs - nowMs > DutySessionCore.MaxLeaseWindowMs)
        {
            error = DutyStepError.InvalidValidity;
            return null;
        }
        if (_pull.CurrentFrame < 0) { error = DutyStepError.FrameNotEstablished; return null; }
        var baseLease = _pull.TryAcquire(capability, purpose!, nowMs, validUntilMs, out var dutyError);
        if (baseLease == null)
        {
            error = Map(dutyError);
            return null;
        }
        StepRevision++;
        ActiveStepCapability = capability;
        ActiveStepPurpose = purpose;
        ActiveStepFrame = _pull.CurrentFrame;
        LeaseFrame = _pull.CurrentFrame;
        _currentIssuedAtMs = baseLease.IssuedAtMs;
        _currentValidUntilMs = baseLease.ValidUntilMs;
        error = DutyStepError.None;
        return new DutyStepLease(this, baseLease);
    }

    /// <summary>
    /// 连续帧对同一计划续期：MechanicInstanceId 与 StepRevision 不变，不重新开步骤，新窗口必须晚于当前窗口。
    /// Movement 可跨到更新帧；其余动作类要求当前帧仍等于原决策帧。已过期、旧修订、旧签发或已关闭都不可复活。
    /// </summary>
    public DutyStepLease? Renew(DutyStepLease? prior, long nowMs, long validUntilMs, out DutyStepError error)
    {
        if (IsClosed) { error = DutyStepError.MechanicClosed; return null; }
        if (!_pull.IsUsable) { error = DutyStepError.PullClosed; return null; }
        if (prior == null) { error = DutyStepError.StaleLease; return null; }
        if (!ReferenceEquals(prior.Source, this) || prior.MechanicInstanceId != MechanicInstanceId ||
            prior.DutyEpoch != DutyEpoch || prior.PullEpoch != PullEpoch) { error = DutyStepError.StaleMechanic; return null; }
        if (prior.StepRevision != StepRevision || prior.Capability != ActiveStepCapability) { error = DutyStepError.StaleStepRevision; return null; }
        if (_currentIssuedAtMs != prior.IssuedAtMs || _currentValidUntilMs != prior.ValidUntilMs) { error = DutyStepError.StaleLease; return null; }
        if (_pull.CurrentFrame < 0) { error = DutyStepError.FrameNotEstablished; return null; }
        if (nowMs < prior.IssuedAtMs) { error = DutyStepError.ClockRegressed; return null; }
        if (nowMs >= prior.ValidUntilMs) { error = DutyStepError.InvalidValidity; return null; }
        if (validUntilMs <= prior.ValidUntilMs || validUntilMs <= nowMs || validUntilMs - nowMs > DutySessionCore.MaxLeaseWindowMs)
        {
            error = DutyStepError.InvalidValidity;
            return null;
        }
        if (prior.Capability != DutyCapability.Movement && _pull.CurrentFrame != prior.Frame)
        {
            error = DutyStepError.DecisionFrameExpired;
            return null;
        }
        var baseLease = _pull.TryAcquire(prior.Capability, prior.Purpose, nowMs, validUntilMs, out var dutyError);
        if (baseLease == null)
        {
            error = Map(dutyError);
            return null;
        }
        LeaseFrame = prior.Capability == DutyCapability.Movement ? _pull.CurrentFrame : prior.Frame;
        _currentIssuedAtMs = baseLease.IssuedAtMs;
        _currentValidUntilMs = baseLease.ValidUntilMs;
        error = DutyStepError.None;
        return new DutyStepLease(this, baseLease);
    }

    /// <summary>
    /// 纯校验最终执行许可：外层/战斗仍有效、当前授权代与能力仍有效、机制版本与签发窗口仍是当前值、
    /// Movement 未倒退且动作类仍处于同一决策帧，并且 nowMs 仍在有效窗内。不推进时钟、不消费许可。
    /// </summary>
    public bool Validate(DutyStepLease? lease, long nowMs)
    {
        if (lease == null || IsClosed || !_pull.IsUsable) return false;
        if (!ReferenceEquals(lease.Source, this) || lease.MechanicInstanceId != MechanicInstanceId) return false;
        if (lease.Owner != Owner || lease.MechanicKey != MechanicKey) return false;
        if (lease.StepRevision != StepRevision || lease.Capability != ActiveStepCapability || !DutyCapabilityRules.IsSingleKnown(lease.Capability)) return false;
        if (_currentIssuedAtMs != lease.IssuedAtMs || _currentValidUntilMs != lease.ValidUntilMs) return false;
        var frame = _pull.CurrentFrame;
        if (frame < lease.Frame || (lease.Capability != DutyCapability.Movement && frame != lease.Frame)) return false;
        return _pull.Owner.Validate(lease.Underlying, nowMs) && _pull.IsUsable;
    }

    /// <summary>阶段结束收回本机制全部步骤许可；外层战斗与其他机制仍可继续。</summary>
    public bool Close(string? reason, long nowMs, out DutyStepError error)
    {
        if (IsClosed) { error = DutyStepError.AlreadyClosed; return false; }
        if (!_pull.IsUsable) { error = DutyStepError.PullClosed; return false; }
        if (!DutySessionCore.IsReason(reason, 128)) { error = DutyStepError.InvalidPurpose; return false; }
        if (!_pull.Owner.TryAdvanceClock(nowMs)) { error = DutyStepError.ClockRegressed; return false; }
        Terminate(reason!, nowMs);
        error = DutyStepError.None;
        return true;
    }

    internal void Terminate(string reason, long nowMs)
    {
        if (IsClosed) return;
        IsClosed = true;
        CloseReason = reason;
        ClosedAtMs = nowMs;
        StepRevision++;
        ActiveStepCapability = DutyCapability.None;
        ActiveStepPurpose = null;
        ActiveStepFrame = null;
        _currentIssuedAtMs = null;
        _currentValidUntilMs = null;
    }

    private static DutyStepError Map(DutySessionError error) => error switch
    {
        DutySessionError.None => DutyStepError.None,
        DutySessionError.PullClosed or DutySessionError.SessionEnded or DutySessionError.NoActivePull => DutyStepError.PullClosed,
        DutySessionError.InvalidCapability => DutyStepError.InvalidCapability,
        DutySessionError.InvalidPurpose => DutyStepError.InvalidPurpose,
        DutySessionError.InvalidValidity => DutyStepError.InvalidValidity,
        DutySessionError.ClockRegressed => DutyStepError.ClockRegressed,
        _ => DutyStepError.NotAuthorized,
    };
}
