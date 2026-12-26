namespace DeepReadDuo.Core;

/// <summary>
/// P0 纯内存授权运行时门面：把外层副本绑定、单场授权、机制步骤和提交账本收在同一个生命周期入口。
/// 它只在宿主显式调用时改变内存状态，不读取游戏、定时、写文件、联网或执行任何动作。
/// 统一作用：任何成功改变授权代（授权/撤销）、结束当前战斗或统一停止，都立即把当时的活动票据
/// 标为 Cancelled/CancelledByHost；动作类步骤的旧帧、超时或旧修订仍由提交账本按需/由 Sweep 校验撤销。
/// 票据本身仍只是可被调用方提交的数据，不构成真实执行权限或安全隔离。
/// </summary>
public sealed class DutyAuthorityRuntime
{
    private readonly DutySessionCore _session;

    private DutyAuthorityRuntime(DutySessionCore session)
    {
        _session = session;
        Ledger = new DutySubmissionLedger();
    }

    /// <summary>唯一的活动票据账本；结束当前战斗、授权集合变化与统一停止由本运行时负责清扫。</summary>
    public DutySubmissionLedger Ledger { get; }
    public bool IsActive => _session.IsActive;
    public long DutyEpoch => _session.DutyEpoch;
    public int RouteIndex => _session.RouteIndex;
    public long PullsStarted => _session.PullsStarted;
    public long DefeatedCount => _session.DefeatedCount;
    public long RetryCount => _session.RetryCount;
    public string? ExpectedEncounterKey => _session.ExpectedEncounterKey;
    public bool HasActivePull => _session.IsActive && _session.CurrentPull != null;
    public DutyCapability ActiveCapabilities => _session.IsActive ? _session.CurrentPull?.AuthorizedCapabilities ?? DutyCapability.None : DutyCapability.None;
    public long ActivePullEpoch => _session.IsActive ? _session.CurrentPull?.PullEpoch ?? 0 : 0;
    public long ActiveAuthorizationEpoch => _session.IsActive ? _session.CurrentPull?.AuthorizationEpoch ?? 0 : 0;
    public long ActiveFrame => _session.IsActive ? _session.CurrentPull?.CurrentFrame ?? -1 : -1;
    public int OpenMechanicCount => _session.IsActive ? _session.CurrentPull?.OpenMechanicCount ?? 0 : 0;

    /// <summary>按原有字段校验创建一次副本生命周期；不提供重开，新的副本应创建新实例。</summary>
    public static DutyAuthorityRuntime? TryCreate(DutySessionBinding? binding, long nowMs, out DutySessionError error)
    {
        var session = DutySessionCore.TryOpen(binding, nowMs, out error);
        return session == null ? null : new DutyAuthorityRuntime(session);
    }

    public bool BeginPull(string? observedEncounterKey, long nowMs, out DutySessionError error) =>
        _session.BeginPull(observedEncounterKey, nowMs, out error) != null;

    /// <summary>成功结束本场（无论重试或击败）后立即取消全部活动票据；失败不改动票据。</summary>
    public bool FinishPull(bool defeated, string? reason, long nowMs, out DutySessionError error)
    {
        var ok = _session.FinishPull(defeated, reason, nowMs, out error);
        if (ok) Ledger.CancelAll("pull finished");
        return ok;
    }

    /// <summary>统一停止：成功后永久关闭外层并立即取消全部活动票据；重复调用保持幂等。</summary>
    public bool End(string? reason, long nowMs, out DutySessionError error)
    {
        var ok = _session.End(reason, nowMs, out error);
        if (ok) Ledger.CancelAll("session ended");
        return ok;
    }

    /// <summary>成功授权会递增授权代，使本场全部旧步骤许可失效，因此立即取消现有活动票据。</summary>
    public bool Authorize(DutyCapability capability, string? purpose, long nowMs, out DutySessionError error)
    {
        var pull = ActivePull();
        if (pull == null) { error = DutySessionError.NoActivePull; return false; }
        if (!pull.Authorize(capability, purpose, nowMs, out error)) return false;
        Ledger.CancelAll("authorization changed");
        return true;
    }

    /// <summary>成功撤销同样递增授权代，并立即取消现有活动票据；失败的撤销不影响票据。</summary>
    public bool Revoke(DutyCapability capability, string? reason, long nowMs, out DutySessionError error)
    {
        var pull = ActivePull();
        if (pull == null) { error = DutySessionError.NoActivePull; return false; }
        if (!pull.Revoke(capability, reason, nowMs, out error)) return false;
        Ledger.CancelAll("authorization changed");
        return true;
    }

    /// <summary>推进决策帧；成功后清扫因旧帧、撤销、过期或旧修订而失效的活动票据，返回本次取消数。</summary>
    public bool AdvanceFrame(long frame, long nowMs, out DutyStepError error, out int cancelled)
    {
        cancelled = 0;
        var pull = ActivePull();
        if (pull == null) { error = DutyStepError.PullClosed; return false; }
        if (!pull.AdvanceFrame(frame, nowMs, out error)) return false;
        cancelled = Ledger.Sweep(nowMs);
        return true;
    }

    public MechanicContext? BeginMechanic(string? ownerToken, string? mechanicKey, long nowMs, out DutyStepError error)
    {
        var pull = ActivePull();
        if (pull == null) { error = DutyStepError.PullClosed; return null; }
        return pull.BeginMechanic(ownerToken, mechanicKey, nowMs, out error);
    }

    /// <summary>宿主在显式时间推进后可选调用：仅把已失效的活动票据永久标为取消，不复活任何终态。</summary>
    public int Sweep(long nowMs) => Ledger.Sweep(nowMs);

    private PullContext? ActivePull() => _session.IsActive ? _session.CurrentPull : null;
}
