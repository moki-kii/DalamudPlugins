using System.Diagnostics;

namespace DeepReadDuo.Core;

public readonly record struct FrameWorkReport(int Ran, int Faulted, int Deferred, double ElapsedMs);

/// <summary>
/// 插件内的单线程周期任务调度器。所有任务在游戏框架线程执行，不新建线程、不排队异步闭包。
/// 每帧按注册顺序轮转起点，超过帧预算后把剩余任务留到下一帧，避免一个慢任务长期饿死后面的任务。
/// </summary>
public sealed class FrameWorkScheduler : IDisposable
{
    private sealed class Entry
    {
        public Entry(string name, Action work) { Name = name; Work = work; }
        public string Name { get; }
        public Action Work { get; }
        public bool Enabled = true;
    }

    private sealed class Registration : IDisposable
    {
        private FrameWorkScheduler? _owner;
        private readonly Entry _entry;
        public Registration(FrameWorkScheduler owner, Entry entry) { _owner = owner; _entry = entry; }
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.Remove(_entry);
        }
    }

    private readonly object _sync = new();
    private readonly List<Entry> _entries = new();
    private readonly Action<Exception>? _onError;
    private readonly TimeSpan _frameBudget;
    private int _cursor;
    private int _state;

    public FrameWorkScheduler(TimeSpan frameBudget, Action<Exception>? onError = null)
    {
        if (frameBudget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(frameBudget));
        _frameBudget = frameBudget;
        _onError = onError;
    }

    public TimeSpan FrameBudget => _frameBudget;
    public int RegisteredCount { get { lock (_sync) return _entries.Count; } }
    public long Frames { get; private set; }
    public long LastRan { get; private set; }
    public long LastDeferred { get; private set; }
    public long TotalFaults { get; private set; }
    public string LastFault { get; private set; } = "";

    public IDisposable Register(string name, Action work)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("任务名不能为空。", nameof(name));
        ArgumentNullException.ThrowIfNull(work);
        var entry = new Entry(name, work);
        lock (_sync)
        {
            if (_state != 0) throw new ObjectDisposedException(nameof(FrameWorkScheduler));
            _entries.Add(entry);
        }
        return new Registration(this, entry);
    }

    private void Remove(Entry entry)
    {
        lock (_sync)
        {
            entry.Enabled = false;
            _entries.Remove(entry);
            if (_entries.Count == 0) _cursor = 0;
            else _cursor %= _entries.Count;
        }
    }

    /// <summary>
    /// 执行一个框架帧。即使没有任何任务完成也至少开始一个任务；单个任务异常只记账并通知宿主，不阻断其他任务。
    /// 已停止的调度器不再执行任何任务，重复停止为空操作。
    /// </summary>
    public FrameWorkReport RunFrame()
    {
        Entry[] snapshot;
        int startCursor;
        lock (_sync)
        {
            if (_state != 0 || _entries.Count == 0) return new FrameWorkReport(0, 0, 0, 0);
            snapshot = _entries.ToArray();
            _cursor %= snapshot.Length;
            startCursor = _cursor;
        }

        var start = Stopwatch.GetTimestamp();
        var ran = 0;
        var faulted = 0;
        var deferred = 0;
        var count = snapshot.Length;
        for (var offset = 0; offset < count; offset++)
        {
            // 轮转起点固定为进入本帧时的游标；循环内推进的 _cursor 只影响下一帧。
            var index = (startCursor + offset) % count;
            var entry = snapshot[index];
            if (!entry.Enabled) { _cursor = (index + 1) % count; continue; }
            try { entry.Work(); ran++; }
            catch (Exception ex)
            {
                faulted++;
                TotalFaults++;
                LastFault = entry.Name + ": " + ex.GetType().Name + ": " + ex.Message;
                try { _onError?.Invoke(ex); } catch { /* 错误上报自身失败不得中断其他周期任务。 */ }
            }
            _cursor = (index + 1) % count;
            if (Stopwatch.GetElapsedTime(start) >= _frameBudget)
            {
                deferred = count - offset - 1;
                break;
            }
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Frames++;
        LastRan = ran;
        LastDeferred = deferred;
        return new FrameWorkReport(ran, faulted, deferred, elapsedMs);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_state != 0) return;
            _state = 1;
            foreach (var entry in _entries) entry.Enabled = false;
            _entries.Clear();
            _cursor = 0;
        }
    }
}
