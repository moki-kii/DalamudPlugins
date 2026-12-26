namespace DeepReadDuo.Core;

/// <summary>
/// 插件内自持的功能作用域：启用期间登记清理动作，停止时按登记逆序执行且只执行一次。
/// 设计参考公开 TreeTools 的 FeatureLifetime 使用方式，不依赖其程序集或源码。
/// 清理期间禁止新增长期资源；清理过程中追加的动作会立即执行，避免留下悬空订阅。
/// </summary>
public sealed class FeatureLifetime : IDisposable
{
    private readonly object _sync = new();
    private readonly List<Action> _cleanups = new();
    private int _state; // 0 = active, 1 = stopping, 2 = disposed

    public bool IsActive => Volatile.Read(ref _state) == 0;
    public bool IsStopping => Volatile.Read(ref _state) != 0;
    public int CleanupCount { get { lock (_sync) return _cleanups.Count; } }

    /// <summary>登记一个必须在作用域结束时执行的清理动作。</summary>
    public void Add(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        var runNow = false;
        lock (_sync)
        {
            if (_state == 0) _cleanups.Add(cleanup);
            else runNow = true;
        }
        if (runNow) cleanup();
    }

    /// <summary>与作者框架的 OnStopping 同名语义：登记停止阶段要执行的清理或撤销动作。</summary>
    public void OnStopping(Action cleanup) => Add(cleanup);

    /// <summary>登记并返回一个可释放资源；作用域结束时释放它。</summary>
    public T Track<T>(T resource) where T : IDisposable
    {
        ArgumentNullException.ThrowIfNull(resource);
        Add(resource.Dispose);
        return resource;
    }

    /// <summary>在启动新资源前调用；已进入停止流程后不得继续建立长期订阅。</summary>
    public void ThrowIfStopping()
    {
        if (!IsActive) throw new ObjectDisposedException(nameof(FeatureLifetime), "功能作用域已进入停止流程，不能新增资源。");
    }

    /// <summary>
    /// 停止作用域。始终尝试执行全部清理，再以 AggregateException 汇报失败；重复调用为空操作。
    /// </summary>
    public void Dispose()
    {
        Action[] pending;
        lock (_sync)
        {
            if (_state != 0) return;
            _state = 1;
            pending = _cleanups.ToArray();
            _cleanups.Clear();
        }

        List<Exception>? errors = null;
        for (var i = pending.Length - 1; i >= 0; i--)
        {
            try { pending[i](); }
            catch (Exception ex)
            {
                errors ??= new List<Exception>();
                errors.Add(ex);
            }
        }
        Volatile.Write(ref _state, 2);
        if (errors != null) throw new AggregateException("功能作用域清理时出现异常；其余清理仍已执行。", errors);
    }
}
