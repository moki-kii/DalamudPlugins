namespace DeepReadDuo.Core;

/// <summary>BossMod 官方 IPC 的最小写入/读取通道；由 Services 层适配 Dalamud，Core 不依赖 Dalamud。</summary>
public interface IBossModControlBus
{
    bool HasPauseMovement { get; }
    bool HasConfiguration { get; }
    bool TryReadFlag(string fieldName, out bool value);
    bool TryWriteFlag(string fieldName, bool value);
    bool TrySetMovementPaused(bool paused);
}

public sealed record BossModControlDiagnostic(
    bool MovementEndpointsAvailable,
    bool ConfigurationAvailable,
    bool? MovementPaused,
    bool? ActionsForbidden,
    bool MovementCaptured,
    bool? MovementOwned);

/// <summary>
/// 原生移动暂停/停手开关的控制租约。参考公开 TreeTools 的 BossModControlLease 设计，独立实现并加严：
/// 只走 BossMod 官方 IPC；首次写入前保存原值；每次写入后回读确认；发现用户/其他插件改写即放弃所有权；
/// 恢复只回写自己最后确认写入的值。仅管理 AI 移动暂停与新旧两代停手字段，不触碰寻路评分、预设或技能派发。
/// 本类不是线程安全的，只应在游戏框架线程调用；它不是派发许可，调用方仍须先通过 RunGate 租约。
/// </summary>
public sealed class BossModControlLease
{
    private readonly IBossModControlBus _bus;
    private bool _readbackUncertain;

    public BossModControlLease(IBossModControlBus bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    public bool IsMovementCaptured { get; private set; }
    public bool PreviousMovementPaused { get; private set; }
    public bool AppliedMovementPaused { get; private set; }

    public bool IsMovementControlAvailable
    {
        get { try { return _bus.HasPauseMovement && _bus.HasConfiguration; } catch { return false; } }
    }

    private bool ConfigurationAvailable
    {
        get { try { return _bus.HasConfiguration; } catch { return false; } }
    }

    private bool TryReadFlag(string fieldName, out bool value)
    {
        value = false;
        if (!ConfigurationAvailable) return false;
        try { return _bus.TryReadFlag(fieldName, out value); }
        catch { value = false; return false; }
    }

    private bool TryWriteFlag(string fieldName, bool value)
    {
        if (!ConfigurationAvailable) return false;
        try { return _bus.TryWriteFlag(fieldName, value); }
        catch { return false; }
    }

    private bool TryInvokePauseMovement(bool paused)
    {
        try { return _bus.HasPauseMovement && _bus.TrySetMovementPaused(paused); }
        catch { return false; }
    }

    public bool TryReadMovementPaused(out bool paused) => TryReadFlag("ForbidMovement", out paused);

    /// <summary>
    /// 新版读 AllowActions（取反为“被禁止”），旧版读 ForbidActions。两者都不可读时返回 false，不猜测语义。
    /// </summary>
    public bool TryReadActionsForbidden(out bool forbidden)
    {
        forbidden = false;
        if (TryReadFlag("AllowActions", out var allowed))
        {
            forbidden = !allowed;
            return true;
        }
        return TryReadFlag("ForbidActions", out forbidden);
    }

    /// <summary>写入并回读确认。只读诊断不会调用本方法；当前版本也没有任何命令调用它。</summary>
    public bool TryWriteActionsForbidden(bool forbidden)
    {
        if (TryReadFlag("AllowActions", out _))
        {
            var target = !forbidden;
            if (!TryWriteFlag("AllowActions", target)) return false;
            return TryReadFlag("AllowActions", out var applied) && applied == target;
        }
        if (TryReadFlag("ForbidActions", out _))
        {
            if (!TryWriteFlag("ForbidActions", forbidden)) return false;
            return TryReadFlag("ForbidActions", out var applied) && applied == forbidden;
        }
        return false;
    }

    /// <summary>只读取当前状态做诊断，不捕获、不写入、不改变租约状态。</summary>
    public BossModControlDiagnostic InspectReadOnly()
    {
        bool? paused = TryReadMovementPaused(out var p) ? p : null;
        bool? forbidden = TryReadActionsForbidden(out var a) ? a : null;
        bool? owned = IsMovementCaptured ? ValidateMovementOwnership() : null;
        return new BossModControlDiagnostic(IsMovementControlAvailable, ConfigurationAvailable, paused, forbidden,
            IsMovementCaptured, owned);
    }

    /// <summary>仅记录当前暂停值，不写入。读不到时保持原状态并返回 false。</summary>
    public bool TryCaptureMovement()
    {
        if (IsMovementCaptured) return true;
        if (!TryReadMovementPaused(out var current)) return false;
        PreviousMovementPaused = current;
        AppliedMovementPaused = current;
        _readbackUncertain = false;
        IsMovementCaptured = true;
        return true;
    }

    public void ForgetMovementCapture()
    {
        IsMovementCaptured = false;
        _readbackUncertain = false;
        PreviousMovementPaused = false;
        AppliedMovementPaused = false;
    }

    public bool ValidateMovementOwnership()
    {
        if (!IsMovementCaptured) return true;
        if (!TryReadMovementPaused(out var current) || current != AppliedMovementPaused) return false;
        // 之前写入后回读失败；现在成功读到的值仍等于我们最后写入的值，可恢复确认。
        _readbackUncertain = false;
        return true;
    }

    /// <summary>
    /// 设置原生移动暂停。captureOnlyOnChange=true 时本来无需改变就不建立捕获；
    /// validateOwnership=true 时写前复核当前值仍等于自己上次写入的值，否则放弃捕获且不写。
    /// 返回 true 表示目标值已被回读确认（或本来就是目标值）。
    /// </summary>
    public bool TrySetMovementPaused(bool paused, bool captureOnlyOnChange = false, bool validateOwnership = false)
    {
        if (!TryReadMovementPaused(out var before)) return false;
        var wasCaptured = IsMovementCaptured;
        if (validateOwnership && wasCaptured && before != AppliedMovementPaused)
        {
            ForgetMovementCapture();
            return false;
        }
        if (validateOwnership && wasCaptured) _readbackUncertain = false;

        if (before == paused)
        {
            if (IsMovementCaptured)
            {
                AppliedMovementPaused = paused;
                _readbackUncertain = false;
            }
            else if (!captureOnlyOnChange)
            {
                PreviousMovementPaused = before;
                AppliedMovementPaused = before;
                IsMovementCaptured = true;
                _readbackUncertain = false;
            }
            return true;
        }

        // 即将改变原生状态：先保存原值，保证即使 IPC 抛异常也能依据回读判断是否需要恢复。
        if (!IsMovementCaptured)
        {
            PreviousMovementPaused = before;
            AppliedMovementPaused = before;
            IsMovementCaptured = true;
        }
        else if (validateOwnership && before != AppliedMovementPaused)
        {
            ForgetMovementCapture();
            return false;
        }

        var invoked = TryInvokePauseMovement(paused);
        if (!TryReadMovementPaused(out var after))
        {
            // 结果未知：乐观记录“可能已写入目标值”，但标记不可验证，直到回读成功才恢复所有权。
            AppliedMovementPaused = paused;
            _readbackUncertain = true;
            return false;
        }
        _readbackUncertain = false;
        if (after == paused)
        {
            AppliedMovementPaused = paused;
            return invoked;
        }
        if (after == before)
        {
            // 写入未生效且原生值仍等于进入本次调用前的值：不声称拥有一个没有改变的状态。
            if (!wasCaptured) ForgetMovementCapture();
            return false;
        }
        // 出现了既不是原值也不是目标值的第三方改写：放弃所有权，绝不覆盖。
        ForgetMovementCapture();
        return false;
    }

    /// <summary>
    /// 恢复捕获前的暂停值并回读确认，成功后清除捕获。
    /// onlyIfOwned=true 时仅在当前值仍等于自己最后写入/确认的值时才回写；所有权已被外部改写时只放弃捕获。
    /// 读取失败或回读未确认时保留捕获以便稍后重试，绝不盲目回写。
    /// </summary>
    public bool RestoreMovement(bool onlyIfOwned = true)
    {
        if (!IsMovementCaptured) return false;
        if (!IsMovementControlAvailable || !TryReadMovementPaused(out var current)) return false;
        if (onlyIfOwned && current != AppliedMovementPaused)
        {
            ForgetMovementCapture();
            return false;
        }
        if (_readbackUncertain)
        {
            if (current != AppliedMovementPaused)
            {
                ForgetMovementCapture();
                return false;
            }
            _readbackUncertain = false;
        }
        if (current == PreviousMovementPaused)
        {
            ForgetMovementCapture();
            return true;
        }
        var invoked = TryInvokePauseMovement(PreviousMovementPaused);
        if (!TryReadMovementPaused(out var after) || after != PreviousMovementPaused)
        {
            // 未确认恢复：保留捕获，下次可在回读确认仍归自己所有时重试。
            return false;
        }
        ForgetMovementCapture();
        return invoked || after == PreviousMovementPaused;
    }
}
