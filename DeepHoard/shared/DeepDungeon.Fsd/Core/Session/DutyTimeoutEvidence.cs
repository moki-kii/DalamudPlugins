namespace DeepDungeon.Fsd.Core;

// One instance per attempt. A zero during director setup/teardown is not a timeout.
public sealed class DutyTimeoutEvidence
{
    private long? _deadline, _lastPositive, _exitStarted;
    private float _lastSeconds;

    public void Observe(long now, float seconds)
    {
        _exitStarted = null;
        if (!float.IsFinite(seconds) || seconds > 60 || seconds < -1)
        {
            _deadline = _lastPositive = null;
            return;
        }
        if (seconds <= 0) return;
        var projected = now + (long)(seconds * 1000);
        if (seconds >= 10) _deadline = projected;
        else if (_deadline is long expected && Math.Abs(projected - expected) > 1500)
            _deadline = null;
        _lastPositive = now;
        _lastSeconds = seconds;
    }

    // Loading time must not turn an early departure into a timeout.
    public void BeginExit(long now) => _exitStarted ??= now;

    public bool ExpiredAtExit(long now) =>
        _deadline is long deadline && _lastPositive is long last &&
        _lastSeconds <= 1.25f && (_exitStarted ?? now) >= deadline &&
        now >= last + (long)(_lastSeconds * 1000) && now - deadline <= 120_000;
}
