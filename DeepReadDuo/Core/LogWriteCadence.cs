namespace DeepReadDuo.Core;

/// <summary>一条日志被写出的原因，写入 JSONL 便于回放时区分事件驱动、连续采样与心跳。</summary>
public enum LogWriteReason { First, Event, Continuous, Heartbeat }

/// <summary>日志节流：新状态在最小间隔后写入，持续不变的状态只按心跳低频写入。</summary>
public sealed class LogWriteCadence
{
    private readonly long _minGapMs;
    private readonly long _heartbeatMs;
    private string? _lastKey;
    private string? _lastEventKey;
    private long _lastWriteMs = long.MinValue;

    public long MinGapMs => _minGapMs;
    public long HeartbeatMs => _heartbeatMs;

    public LogWriteCadence(long minGapMs = 100, long heartbeatMs = 5000)
    {
        if (minGapMs < 0 || heartbeatMs < minGapMs) throw new ArgumentOutOfRangeException(nameof(minGapMs));
        _minGapMs = minGapMs;
        _heartbeatMs = heartbeatMs;
    }

    public bool ShouldWrite(string key, long nowMs)
    {
        if (_lastKey == null || nowMs < _lastWriteMs)
        {
            _lastKey = key; _lastWriteMs = nowMs; return true;
        }
        var elapsed = nowMs - _lastWriteMs;
        if (key == _lastKey)
        {
            if (elapsed < _heartbeatMs) return false;
        }
        else if (elapsed < _minGapMs) return false;
        _lastKey = key; _lastWriteMs = nowMs; return true;
    }

    /// <summary>
    /// 关键事件（提示/状态增减/线端/读条/死亡/识别失败）变化时立即写入，不受最小间隔限制；
    /// 只有位置、血量、剩余秒数等连续量变化时才遵守最小间隔，完全不变时按心跳写入。
    /// </summary>
    public bool ShouldWrite(string key, string eventKey, long nowMs)
        => Decide(key, eventKey, nowMs) is not null;

    /// <summary>
    /// 与 ShouldWrite(key,eventKey,nowMs) 相同的判定，但返回本次写入原因（null = 本帧不写）。
    /// 时间倒退视为新基线，保证每次 Reset 或时钟回绕后的首条记录必写。
    /// </summary>
    public LogWriteReason? Decide(string key, string eventKey, long nowMs)
    {
        if (_lastEventKey == null || _lastKey == null || nowMs < _lastWriteMs)
        {
            _lastKey = key; _lastEventKey = eventKey; _lastWriteMs = nowMs; return LogWriteReason.First;
        }
        var elapsed = nowMs - _lastWriteMs;
        if (eventKey != _lastEventKey)
        {
            _lastKey = key; _lastEventKey = eventKey; _lastWriteMs = nowMs; return LogWriteReason.Event;
        }
        if (key == _lastKey)
        {
            if (elapsed < _heartbeatMs) return null;
            _lastWriteMs = nowMs; return LogWriteReason.Heartbeat;
        }
        if (elapsed < _minGapMs) return null;
        _lastKey = key; _lastWriteMs = nowMs; return LogWriteReason.Continuous;
    }

    public bool CanSample(string eventKey,long nowMs) =>
        _lastKey==null || eventKey!=_lastEventKey || nowMs<_lastWriteMs || nowMs-_lastWriteMs>=_minGapMs;

    public void Reset() { _lastKey = null; _lastEventKey = null; _lastWriteMs = long.MinValue; }
}
