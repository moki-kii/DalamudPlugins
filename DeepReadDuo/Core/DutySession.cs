namespace DeepReadDuo.Core;

/// <summary>
/// P0 外层执行权的能力集合。每一项都是显式位；不是 Movement 的未知值不会被当成 Rotation。
/// 本枚举只用于内存授权，不包含游戏动作、寻路、施法或输入接口。
/// </summary>
[Flags]
public enum DutyCapability
{
    None = 0,
    Movement = 1 << 0,
    Rotation = 1 << 1,
    Target = 1 << 2,
    Facing = 1 << 3,
    Support = 1 << 4,
    Interaction = 1 << 5,
}

public static class DutyCapabilityRules
{
    public const DutyCapability KnownCapabilities =
        DutyCapability.Movement | DutyCapability.Rotation | DutyCapability.Target |
        DutyCapability.Facing | DutyCapability.Support | DutyCapability.Interaction;

    public static bool IsKnownSet(DutyCapability capabilities) =>
        capabilities != DutyCapability.None && (capabilities & ~KnownCapabilities) == DutyCapability.None;

    public static bool IsSingleKnown(DutyCapability capability)
    {
        var value = (int)capability;
        return value > 0 && (value & (value - 1)) == 0 &&
               (capability & ~KnownCapabilities) == DutyCapability.None;
    }

    /// <summary>显式映射；未知位一律返回 Unknown，调用方必须拒绝。</summary>
    public static string Name(DutyCapability capability) => capability switch
    {
        DutyCapability.Movement => "Movement",
        DutyCapability.Rotation => "Rotation",
        DutyCapability.Target => "Target",
        DutyCapability.Facing => "Facing",
        DutyCapability.Support => "Support",
        DutyCapability.Interaction => "Interaction",
        _ => "Unknown",
    };
}

public enum DutySessionError
{
    None,
    MissingBinding,
    InvalidInstanceId,
    InvalidDutyKey,
    InvalidLocalIdentity,
    InvalidPartnerIdentity,
    SameIdentities,
    InvalidLocalSlot,
    InvalidLoadout,
    InvalidPluginVersion,
    InvalidRoute,
    InvalidCapabilities,
    InvalidCapability,
    InvalidPurpose,
    InvalidReason,
    InvalidValidity,
    InvalidEncounterKey,
    UnexpectedEncounter,
    ClockRegressed,
    SessionEnded,
    PullAlreadyActive,
    RouteExhausted,
    NoActivePull,
    PullClosed,
    CapabilityNotAllowed,
    AlreadyAuthorized,
    NotAuthorized,
}

/// <summary>
/// 上层绑定的输入描述。TryOpen 会逐字段校验并深拷贝路线；调用方之后修改原列表不会影响已绑定会话。
/// DutyInstanceId/DutyKey/BossRoute 都是本机不透明标识，不是游戏指针；身份只用 ContentId 数值。
/// </summary>
public sealed record DutySessionBinding(
    string DutyInstanceId,
    string DutyKey,
    ulong LocalContentId,
    ulong PartnerContentId,
    DuoSlot LocalSlot,
    string LoadoutFingerprint,
    string PluginVersion,
    IReadOnlyList<string> BossRoute,
    DutyCapability AllowedCapabilities);

/// <summary>
/// 外层授权租约：只证明在签发时该本机身份在本副本、本场战斗、本次授权代内拥有某一单项能力。
/// 它不含游戏对象、委托或可执行入口，能否执行仍由未来各执行边界重新 Validate。
/// </summary>
public sealed record DutyLease(
    string DutyInstanceId,
    ulong LocalContentId,
    DuoSlot LocalSlot,
    long DutyEpoch,
    long PullEpoch,
    long AuthorizationEpoch,
    DutyCapability Capability,
    long IssuedAtMs,
    long ValidUntilMs,
    string Purpose);

/// <summary>
/// 单场战斗的内层执行权。由外层 DutySessionCore 创建，只能授予外层上限内的已知单项能力；
/// 任何能力集合变化都递增授权代，使旧租约全部失效；停止或结束战斗后该实例永久关闭。
/// 本类只管理内存中的代号和许可，不派发、不移动、不调用任何游戏/插件接口。
/// </summary>
public sealed class PullContext
{
    private readonly DutySessionCore _owner;
    private readonly DutyCapability _outerAllowed;
    private DutyCapability _authorized;
    private readonly Dictionary<long, MechanicContext> _mechanics = new();
    private long _lastFrame = -1;

    internal PullContext(DutySessionCore owner, DutySessionBinding binding, long dutyEpoch, long pullEpoch, string encounterKey, long startedAtMs)
    {
        _owner = owner;
        _outerAllowed = binding.AllowedCapabilities;
        DutyInstanceId = binding.DutyInstanceId;
        LocalContentId = binding.LocalContentId;
        LocalSlot = binding.LocalSlot;
        DutyEpoch = dutyEpoch;
        PullEpoch = pullEpoch;
        EncounterKey = encounterKey;
        StartedAtMs = startedAtMs;
    }

    public string DutyInstanceId { get; }
    public ulong LocalContentId { get; }
    public DuoSlot LocalSlot { get; }
    public long DutyEpoch { get; }
    public long PullEpoch { get; }
    public string EncounterKey { get; }
    public long StartedAtMs { get; }
    public long? EndedAtMs { get; private set; }
    public bool IsTerminal { get; private set; }
    public string? EndReason { get; private set; }
    public DutyCapability AuthorizedCapabilities => _authorized;
    public long AuthorizationEpoch { get; private set; }
    /// <summary>本场最近一次由宿主显式推进的决策帧；尚未推进时为 -1。</summary>
    public long CurrentFrame => _lastFrame;
    public int OpenMechanicCount { get { var count = 0; foreach (var m in _mechanics.Values) if (!m.IsClosed) count++; return count; } }

    /// <summary>
    /// 宿主显式推进本场决策帧。帧只能等于或大于上一帧；相同帧可重复调用。
    /// 推进帧本身不会改步骤代号：动作类旧帧许可会因帧不等而失效，Movement 路径许可可在原步骤与有效期不变的前提下续期。
    /// </summary>
    public bool AdvanceFrame(long frame, long nowMs, out DutyStepError error)
    {
        if (!IsUsable) { error = DutyStepError.PullClosed; return false; }
        if (frame < 0) { error = DutyStepError.FrameInvalid; return false; }
        if (frame < _lastFrame) { error = DutyStepError.FrameRegressed; return false; }
        if (!_owner.TryAdvanceClock(nowMs)) { error = DutyStepError.ClockRegressed; return false; }
        _lastFrame = frame;
        error = DutyStepError.None;
        return true;
    }

    /// <summary>
    /// 在当前战斗内开立一个机制实例。实例号进程内单调且不复用；
    /// 同一场可并列多个不同实例，阶段结束由 MechanicContext.Close 收回，整场结束由本类统一收回。
    /// </summary>
    public MechanicContext? BeginMechanic(string? ownerToken, string? mechanicKey, long nowMs, out DutyStepError error)
    {
        if (!IsUsable) { error = DutyStepError.PullClosed; return null; }
        if (!DutySessionCore.IsText(ownerToken, 128)) { error = DutyStepError.InvalidOwnerToken; return null; }
        if (!DutySessionCore.IsText(mechanicKey, 96)) { error = DutyStepError.InvalidMechanicKey; return null; }
        if (_lastFrame < 0) { error = DutyStepError.FrameNotEstablished; return null; }
        if (!_owner.TryAdvanceClock(nowMs)) { error = DutyStepError.ClockRegressed; return null; }
        var mechanic = new MechanicContext(this, ownerToken!, mechanicKey!, nowMs);
        _mechanics.Add(mechanic.MechanicInstanceId, mechanic);
        error = DutyStepError.None;
        return mechanic;
    }

    /// <summary>在当前战斗内授权一项已知能力；只能从外层上限取子集，不发租约。</summary>
    public bool Authorize(DutyCapability capability, string? purpose, long nowMs, out DutySessionError error)
    {
        if (IsTerminal) { error = DutySessionError.PullClosed; return false; }
        if (!_owner.IsCurrent(this)) { error = DutySessionError.PullClosed; return false; }
        if (!DutyCapabilityRules.IsSingleKnown(capability)) { error = DutySessionError.InvalidCapability; return false; }
        if ((capability & _outerAllowed) == DutyCapability.None || (_outerAllowed & capability) != capability)
        {
            error = DutySessionError.CapabilityNotAllowed;
            return false;
        }
        if (!DutySessionCore.IsReason(purpose, 96)) { error = DutySessionError.InvalidPurpose; return false; }
        if (!_owner.TryAdvanceClock(nowMs)) { error = DutySessionError.ClockRegressed; return false; }
        if ((_authorized & capability) != DutyCapability.None) { error = DutySessionError.AlreadyAuthorized; return false; }
        _authorized |= capability;
        AuthorizationEpoch++;
        error = DutySessionError.None;
        return true;
    }

    /// <summary>撤销一项已授权能力并递增授权代，旧租约即使对应仍保留的其他能力也不再有效。</summary>
    public bool Revoke(DutyCapability capability, string? reason, long nowMs, out DutySessionError error)
    {
        if (IsTerminal) { error = DutySessionError.PullClosed; return false; }
        if (!_owner.IsCurrent(this)) { error = DutySessionError.PullClosed; return false; }
        if (!DutyCapabilityRules.IsSingleKnown(capability)) { error = DutySessionError.InvalidCapability; return false; }
        if (!DutySessionCore.IsReason(reason, 128)) { error = DutySessionError.InvalidReason; return false; }
        if (!_owner.TryAdvanceClock(nowMs)) { error = DutySessionError.ClockRegressed; return false; }
        if ((_authorized & capability) == DutyCapability.None) { error = DutySessionError.NotAuthorized; return false; }
        _authorized &= ~capability;
        AuthorizationEpoch++;
        error = DutySessionError.None;
        return true;
    }

    /// <summary>
    /// 为当前授权代签发短期租约。validUntilMs 必须晚于 nowMs 且不超过 MaxLeaseWindowMs；
    /// 本方法只生成不可变值，不执行该能力。
    /// </summary>
    public DutyLease? TryAcquire(DutyCapability capability, string? purpose, long nowMs, long validUntilMs, out DutySessionError error)
    {
        if (IsTerminal || !_owner.IsCurrent(this)) { error = DutySessionError.PullClosed; return null; }
        if (!DutyCapabilityRules.IsSingleKnown(capability)) { error = DutySessionError.InvalidCapability; return null; }
        if (!DutySessionCore.IsReason(purpose, 96)) { error = DutySessionError.InvalidPurpose; return null; }
        if (validUntilMs <= nowMs || validUntilMs - nowMs > DutySessionCore.MaxLeaseWindowMs)
        {
            error = DutySessionError.InvalidValidity;
            return null;
        }
        if (!_owner.TryAdvanceClock(nowMs)) { error = DutySessionError.ClockRegressed; return null; }
        if ((_authorized & capability) == DutyCapability.None) { error = DutySessionError.NotAuthorized; return null; }
        error = DutySessionError.None;
        return new DutyLease(DutyInstanceId, LocalContentId, LocalSlot, DutyEpoch, PullEpoch, AuthorizationEpoch,
            capability, nowMs, validUntilMs, purpose!);
    }

    /// <summary>
    /// 纯校验：本场仍是外层当前战斗、该实例未结束、身份与三代代号一致、能力仍获授权且当前时刻在窗口内。
    /// 未知能力位、空租约、时钟倒退到签发前或到达到期点全部拒绝。此方法不推进时钟、不产生动作。
    /// </summary>
    public bool Validate(DutyLease? lease, long nowMs)
    {
        if (lease == null || IsTerminal || !_owner.IsCurrent(this) || !_owner.IsActive) return false;
        if (!DutyCapabilityRules.IsSingleKnown(lease.Capability)) return false;
        if (lease.DutyInstanceId != DutyInstanceId || lease.LocalContentId != LocalContentId || lease.LocalSlot != LocalSlot) return false;
        if (lease.DutyEpoch != DutyEpoch || lease.PullEpoch != PullEpoch || lease.AuthorizationEpoch != AuthorizationEpoch) return false;
        if ((_authorized & lease.Capability) == DutyCapability.None) return false;
        return nowMs >= lease.IssuedAtMs && nowMs < lease.ValidUntilMs;
    }

    internal void Terminate(string reason, long nowMs)
    {
        if (IsTerminal) return;
        IsTerminal = true;
        EndReason = reason;
        EndedAtMs = nowMs;
        _authorized = DutyCapability.None;
        AuthorizationEpoch++;
        foreach (var mechanic in _mechanics.Values) mechanic.Terminate(reason, nowMs);
        _mechanics.Clear();
    }

    internal DutySessionCore Owner => _owner;
    internal bool IsUsable => !IsTerminal && _owner.IsCurrent(this);
}

/// <summary>
/// P0 两层授权的外层：只存内存，绑定副本实例、本机与搭档 ContentId、固定槽位、技能配置指纹、插件版本、
/// 首领路线与外层能力上限。离开副本、停止或绑定不再有效时由宿主显式 End；不再有效后全部内层租约失败。
/// 每个预期的下一场战斗由 BeginPull 自动建立新的内层 PullContext 与递增 PullEpoch；
/// 重试同一首领保持路线位置，只有显式报告击败才推进路线。不读取游戏、不联网、不写文件、不执行动作。
/// </summary>
public sealed class DutySessionCore
{
    public const long MaxLeaseWindowMs = 5000;
    private static long _nextDutyEpoch;
    private long _lastClockMs;
    private int _routeIndex;

    private DutySessionCore(DutySessionBinding binding, long nowMs)
    {
        Binding = binding;
        _lastClockMs = nowMs;
        IsActive = true;
        // 进程内单调且跨 DutySession 唯一；避免两个相同绑定的会话以相同数值代号互相接受对方的租约。
        DutyEpoch = Interlocked.Increment(ref _nextDutyEpoch);
    }

    public DutySessionBinding Binding { get; }
    public bool IsActive { get; private set; }
    public long DutyEpoch { get; }
    public string? EndReason { get; private set; }
    public long? EndedAtMs { get; private set; }
    public int RouteIndex => _routeIndex;
    public string? ExpectedEncounterKey => IsActive && _routeIndex < Binding.BossRoute.Count ? Binding.BossRoute[_routeIndex] : null;
    public long PullsStarted { get; private set; }
    public long DefeatedCount { get; private set; }
    public long RetryCount { get; private set; }
    public PullContext? CurrentPull { get; private set; }

    /// <summary>逐字段校验后在内存中开立外层会话；任何畸形输入均返回 null 并给出固定错误码。</summary>
    public static DutySessionCore? TryOpen(DutySessionBinding? binding, long nowMs, out DutySessionError error)
    {
        if (binding == null) { error = DutySessionError.MissingBinding; return null; }
        if (!IsText(binding.DutyInstanceId, 128)) { error = DutySessionError.InvalidInstanceId; return null; }
        if (!IsText(binding.DutyKey, 128)) { error = DutySessionError.InvalidDutyKey; return null; }
        if (binding.LocalContentId == 0) { error = DutySessionError.InvalidLocalIdentity; return null; }
        if (binding.PartnerContentId == 0) { error = DutySessionError.InvalidPartnerIdentity; return null; }
        if (binding.LocalContentId == binding.PartnerContentId) { error = DutySessionError.SameIdentities; return null; }
        if (binding.LocalSlot is not (DuoSlot.One or DuoSlot.Two)) { error = DutySessionError.InvalidLocalSlot; return null; }
        if (!IsText(binding.LoadoutFingerprint, 256)) { error = DutySessionError.InvalidLoadout; return null; }
        if (!IsText(binding.PluginVersion, 64)) { error = DutySessionError.InvalidPluginVersion; return null; }
        if (!DutyCapabilityRules.IsKnownSet(binding.AllowedCapabilities)) { error = DutySessionError.InvalidCapabilities; return null; }
        if (binding.BossRoute == null || binding.BossRoute.Count == 0 || binding.BossRoute.Count > 64)
        {
            error = DutySessionError.InvalidRoute;
            return null;
        }
        var route = new string[binding.BossRoute.Count];
        for (var i = 0; i < route.Length; i++)
        {
            var key = binding.BossRoute[i];
            if (!IsText(key, 96)) { error = DutySessionError.InvalidRoute; return null; }
            route[i] = key;
        }
        var normalized = binding with { BossRoute = Array.AsReadOnly(route) };
        error = DutySessionError.None;
        return new DutySessionCore(normalized, nowMs);
    }

    public bool IsStillBoundBy(DutySessionBinding? observed)
    {
        if (!IsActive || observed == null) return false;
        if (observed.DutyInstanceId != Binding.DutyInstanceId || observed.DutyKey != Binding.DutyKey ||
            observed.LocalContentId != Binding.LocalContentId || observed.PartnerContentId != Binding.PartnerContentId ||
            observed.LocalSlot != Binding.LocalSlot || observed.LoadoutFingerprint != Binding.LoadoutFingerprint ||
            observed.PluginVersion != Binding.PluginVersion || observed.AllowedCapabilities != Binding.AllowedCapabilities)
            return false;
        if (observed.BossRoute == null || observed.BossRoute.Count != Binding.BossRoute.Count) return false;
        for (var i = 0; i < Binding.BossRoute.Count; i++)
            if (!string.Equals(observed.BossRoute[i], Binding.BossRoute[i], StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>
    /// 仅当外层有效且观察到的首领就是路线中预期的下一场时，才开立新一场的内层权限。
    /// 错误首领不获任何新权限也不消耗路线；同一场重试由 FinishPull(false) 后再次 BeginPull 完成。
    /// </summary>
    public PullContext? BeginPull(string? observedEncounterKey, long nowMs, out DutySessionError error)
    {
        if (!IsActive) { error = DutySessionError.SessionEnded; return null; }
        if (CurrentPull != null) { error = DutySessionError.PullAlreadyActive; return null; }
        var expected = ExpectedEncounterKey;
        if (expected == null) { error = DutySessionError.RouteExhausted; return null; }
        if (!IsText(observedEncounterKey, 96)) { error = DutySessionError.InvalidEncounterKey; return null; }
        if (!string.Equals(observedEncounterKey, expected, StringComparison.Ordinal))
        {
            error = DutySessionError.UnexpectedEncounter;
            return null;
        }
        if (!TryAdvanceClock(nowMs)) { error = DutySessionError.ClockRegressed; return null; }
        PullsStarted++;
        CurrentPull = new PullContext(this, Binding, DutyEpoch, PullsStarted, expected, nowMs);
        error = DutySessionError.None;
        return CurrentPull;
    }

    /// <summary>
    /// 结束当前战斗并收回内层全部权限与租约。defeated 仅由未来真实战斗事件确认后传入；
    /// 本模块不推断击败。未击败视为一次重试，继续要求同一首领；击败后推进到预期的下一首领。
    /// </summary>
    public bool FinishPull(bool defeated, string? reason, long nowMs, out DutySessionError error)
    {
        if (!IsActive) { error = DutySessionError.SessionEnded; return false; }
        if (CurrentPull == null) { error = DutySessionError.NoActivePull; return false; }
        if (!IsReason(reason, 128)) { error = DutySessionError.InvalidReason; return false; }
        if (!TryAdvanceClock(nowMs)) { error = DutySessionError.ClockRegressed; return false; }
        CurrentPull.Terminate(reason!, nowMs);
        CurrentPull = null;
        if (defeated)
        {
            DefeatedCount++;
            _routeIndex++;
        }
        else
        {
            RetryCount++;
        }
        error = DutySessionError.None;
        return true;
    }

    /// <summary>统一停止：总是成功且幂等，结束当前战斗、收回所有权限并永久关闭外层；旧代租约无法再验证。</summary>
    public bool End(string? reason, long nowMs, out DutySessionError error)
    {
        if (!IsActive) { error = DutySessionError.None; return true; }
        if (!IsReason(reason, 128)) { error = DutySessionError.InvalidReason; return false; }
        if (nowMs > _lastClockMs) _lastClockMs = nowMs;
        if (CurrentPull != null)
        {
            CurrentPull.Terminate(reason!, _lastClockMs);
            CurrentPull = null;
        }
        IsActive = false;
        EndReason = reason;
        EndedAtMs = _lastClockMs;
        error = DutySessionError.None;
        return true;
    }

    /// <summary>验证租约是否仍属于本外层当前有效战斗；旧 PullContext 的租约在结束、重试或停止后全部失败。</summary>
    public bool Validate(DutyLease? lease, long nowMs) => CurrentPull != null && IsActive && CurrentPull.Validate(lease, nowMs);

    internal bool IsActiveForPull => IsActive;
    internal bool IsCurrent(PullContext pull) => IsActive && ReferenceEquals(CurrentPull, pull);

    internal bool TryAdvanceClock(long nowMs)
    {
        if (nowMs < _lastClockMs) return false;
        _lastClockMs = nowMs;
        return true;
    }

    internal static bool IsReason(string? text, int maxLength) => IsText(text, maxLength) && text!.Length > 0;

    internal static bool IsText(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length > maxLength) return false;
        var hasNonWhitespace = false;
        foreach (var c in text)
        {
            if (char.IsControl(c)) return false;
            if (!char.IsWhiteSpace(c)) hasNonWhitespace = true;
        }
        return hasNonWhitespace;
    }
}
