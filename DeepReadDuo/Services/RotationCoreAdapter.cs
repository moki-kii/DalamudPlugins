using System.Reflection;
using System.Runtime.Loader;
using Dalamud.Plugin;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 延迟加载随包 DeepHoard.RotationCore，只绑定构造、Reset、Dispose、Decide 与只读属性。
/// 不反射 ActionManager、BossMod 写入端点、目标切换或任何派发能力；任何加载/求值异常都使实例停用，等待人工重试。
/// </summary>
public sealed class RotationCoreAdapter
{
    private object? _core;
    private MethodInfo? _decide;
    private MethodInfo? _reset;
    private PropertyInfo? _candidate;
    private PropertyInfo? _nativeGcd,_estimatedGcd,_corrected;
    public long SampleAt {get;private set;}
    public RotationSample? Sample {get;private set;}
    private PropertyInfo? _remaining;
    private PropertyInfo? _ahead;
    private PropertyInfo? _nextGcd;
    private PropertyInfo? _rotation;
    private PropertyInfo? _reason;
    private RotationCoreLoadContext? _loadContext;
    private bool _disposed;

    public bool Attached => _core != null;
    public string LastError { get; private set; } = "";

    public bool TryAttach(IDalamudPluginInterface pluginInterface, IDalamudPlugin host)
    {
        if (_disposed) { LastError = "适配器已释放"; return false; }
        if (_core != null) return true;
        LastError = "";
        RotationCoreLoadContext? loadContext = null;
        try
        {
            // Dalamud 从字节流加载插件时，插件程序集的 Assembly.Location 为空；
            // 宿主提供的 AssemblyLocation 才指向当前加载的开发版/安装版 DLL。
            // 0.34.0 误用前者，导致实机手动初始化核心时在加载核心 DLL 之前就失败。
            var directory = pluginInterface.AssemblyLocation?.DirectoryName;
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.GetDirectoryName(typeof(RotationCoreAdapter).Assembly.Location);
            if (string.IsNullOrWhiteSpace(directory))
                throw new InvalidOperationException("无法定位插件目录：宿主 AssemblyLocation 与程序集 Location 均为空");
            var path = Path.Combine(directory, "DeepHoard.RotationCore.dll");
            if (!File.Exists(path)) throw new FileNotFoundException("随包未找到 DeepHoard.RotationCore.dll");
            // 与游戏宿主隔离，避免把第三方依赖装入默认上下文；释放后尽力卸载本插件创建的上下文。
            loadContext = new RotationCoreLoadContext(directory);
            var assembly = loadContext.LoadFromAssemblyPath(path);
            var type = assembly.GetType("RotationSolver.RotationCore", throwOnError: false)
                ?? throw new TypeLoadException("未找到预期类型 RotationSolver.RotationCore");
            if (!type.IsPublic || !typeof(IDisposable).IsAssignableFrom(type)) throw new InvalidOperationException("核心类型接口不符合预期");
            var ctor = type.GetConstructor(new[] { typeof(IDalamudPluginInterface), typeof(IDalamudPlugin) })
                ?? throw new MissingMethodException("核心缺少预期构造函数");
            var decide = Require(type, "Decide", new[] { typeof(ulong) });
            var reset = Require(type, "Reset", Type.EmptyTypes);
            var dispose = Require(type, "Dispose", Type.EmptyTypes);
            var candidate = RequireProperty(type, "Candidate");
            var remaining = RequireProperty(type, "Remaining");
            var ahead = RequireProperty(type, "Ahead");
            var nextGcd = RequireProperty(type, "NextGcd");
            var rotation = RequireProperty(type, "Rotation");
            var reason = type.GetProperty("Reason", BindingFlags.Public | BindingFlags.Static | BindingFlags.GetProperty)
                ?? throw new MissingMemberException("核心缺少预期静态只读属性 Reason");
            if (candidate.PropertyType != typeof(uint) || remaining.PropertyType != typeof(float) || ahead.PropertyType != typeof(float) ||
                nextGcd.PropertyType != typeof(uint) || rotation.PropertyType != typeof(string) || reason.PropertyType != typeof(string) ||
                decide.ReturnType != typeof(ValueTuple<uint, ulong>) || dispose.GetParameters().Length != 0)
                throw new InvalidOperationException("核心只读接口签名不符合预期");
            var instance = ctor.Invoke(new object[] { pluginInterface, host });
            _core = instance ?? throw new InvalidOperationException("核心构造函数返回空实例");
            _decide = decide;
            _reset = reset;
            _candidate = candidate;
            _nativeGcd=type.GetProperty("NativeGcd");
            _estimatedGcd=type.GetProperty("EstimatedGcd");
            _corrected=type.GetProperty("Corrected");
            _remaining = remaining;
            _ahead = ahead;
            _nextGcd = nextGcd;
            _rotation = rotation;
            _reason = reason;
            _loadContext = loadContext;
            loadContext = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = Describe(ex);
            Detach(tryReset: false);
            loadContext?.Unload();
            return false;
        }
    }

    /// <summary>
    /// 调用一次核心 Decide，同时返回原始动作/目标与脱敏读数。原始结果只供同帧的内存边界使用，
    /// 不得写入日志；任何异常都会释放实例。
    /// </summary>
    public CoreEvaluation? EvaluateOnce(ulong targetObjectId, ulong localObjectId)
    {
        if (_core == null || _decide == null || _candidate == null || _remaining == null || _ahead == null ||
            _nextGcd == null || _rotation == null || _reason == null) return null;
        try
        {
            var start=Environment.TickCount64;
            var raw = _decide.Invoke(_core, new object[] { targetObjectId });
            if (raw == null) throw new InvalidOperationException("核心求值未返回结果");
            var rawType = raw.GetType();
            var action = (uint)(rawType.GetField("Item1")?.GetValue(raw) ?? throw new InvalidOperationException("核心结果缺少动作号"));
            var target = (ulong)(rawType.GetField("Item2")?.GetValue(raw) ?? throw new InvalidOperationException("核心结果缺少目标身份"));
            var kind = RotationProbePolicy.ClassifyCandidate(action, target, targetObjectId, localObjectId);
            var reading = new CoreProbeReading(action, (uint)(_nextGcd.GetValue(_core) ?? 0u),
                (string?)_rotation.GetValue(_core) ?? "", (string?)_reason.GetValue(null) ?? "",
                Finite((float)(_remaining.GetValue(_core) ?? 0f)), Finite((float)(_ahead.GetValue(_core) ?? 0f)), kind);
            try
            {
                SampleAt=Environment.TickCount64;
                Sample=new((uint)(_candidate.GetValue(_core)??0u),action,reading.NextGcd,kind.ToString(),
                    reading.Rotation,reading.Reason,_nativeGcd?.GetValue(_core) as float?,
                    _estimatedGcd?.GetValue(_core) as float?,_corrected?.GetValue(_core) is true,
                    reading.Remaining,reading.Ahead,Environment.TickCount64-start);
            }
            catch { Sample=null; }
            return new CoreEvaluation(action, target, kind, reading);
        }
        catch (Exception ex)
        {
            LastError = Describe(ex);
            Detach(tryReset: true);
            return null;
        }
    }

    /// <summary>兼容旧只读调用；生产宿主只调用 EvaluateOnce。</summary>
    public CoreProbeReading? Decide(ulong targetObjectId, ulong localObjectId) => EvaluateOnce(targetObjectId, localObjectId)?.Reading;

    /// <summary>停止观察前重置上游内存态；失败时释放实例，不尝试继续调用。</summary>
    public bool Reset()
    {
        Sample=null;
        if (_core == null || _reset == null) return true;
        try { _reset.Invoke(_core, Array.Empty<object>()); return true; }
        catch (Exception ex)
        {
            LastError = Describe(ex);
            Detach(tryReset: false);
            return false;
        }
    }

    /// <summary>先尽力重置上游内存态，再释放实例；即使重置异常也仍尝试 Dispose。</summary>
    public void Detach() => Detach(tryReset: true);

    private void Detach(bool tryReset)
    {
        var core = _core;
        var reset = _reset;
        var loadContext = _loadContext;
        Sample=null; _nativeGcd=_estimatedGcd=_corrected=null;
        _core = null;
        _loadContext = null;
        _decide = null; _reset = null; _candidate = null; _remaining = null; _ahead = null; _nextGcd = null; _rotation = null; _reason = null;
        if (core != null && tryReset && reset != null)
        {
            try { reset.Invoke(core, Array.Empty<object>()); }
            catch (Exception ex) { LastError = Append(LastError, "释放前重置异常：" + Describe(ex)); }
        }
        if (core != null)
        {
            try { if (core is IDisposable disposable) disposable.Dispose(); }
            catch (Exception ex) { LastError = Append(LastError, "释放核心时异常：" + Describe(ex)); }
        }
        // 卸载只是尽力而为；即使运行时暂时保留程序集，也不再持有核心实例或调用入口。
        loadContext?.Unload();
    }

    public void Dispose()
    {
        Detach();
        _disposed = true;
    }

    private static MethodInfo Require(Type type, string name, Type[] parameters) =>
        type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, null, parameters, null)
        ?? throw new MissingMethodException("核心缺少预期公开方法 " + name);

    private static PropertyInfo RequireProperty(Type type, string name) =>
        type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.GetProperty)
        ?? throw new MissingMemberException("核心缺少预期公开只读属性 " + name);

    private static float Finite(float value) => float.IsFinite(value) ? value : 0f;

    private static string Describe(Exception ex)
    {
        while (ex is TargetInvocationException or TypeInitializationException && ex.InnerException != null) ex = ex.InnerException;
        return ex.GetType().Name + ": " + ex.Message;
    }

    private static string Append(string old, string add) => string.IsNullOrEmpty(old) ? add : old + "；" + add;

    private sealed class RotationCoreLoadContext : AssemblyLoadContext
    {
        private readonly string _directory;

        public RotationCoreLoadContext(string directory) : base("DeepReadDuo.ReadOnlyCoreProbe", isCollectible: true)
        {
            _directory = directory;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var simpleName = assemblyName.Name;
            if (string.IsNullOrEmpty(simpleName)) return null;
            // 插件目录里只随包携带了核心自己的私有依赖；除此之外的 Dalamud/Lumina/
            // FFXIVClientStructs/Serilog 等一律优先沿用宿主已经加载的实例，不能把
            // 核心按旧 NuGet 版本编译的引用交给默认上下文重新精确绑定（实机宿主比
            // 随包核心新，0.34.1 与 0.34.2 分别暴露了 Dalamud 与 Lumina 的版本差）。
            if (simpleName == "Dalamud") return typeof(IDalamudPluginInterface).Assembly;
            if (simpleName is "ECommons" or "RebornMaterial")
                return LoadPrivate(simpleName);
            var hostAssembly = FindLoadedInHost(simpleName);
            if (hostAssembly != null) return hostAssembly;
            // 私有依赖（含随包 TerraFX）优先用已验证目录中的副本。
            var candidate = Path.Combine(_directory, simpleName + ".dll");
            if (File.Exists(candidate)) return LoadFromAssemblyPath(candidate);
            // 宿主尚未加载但随宿主发布的共享程序集，从其安装目录装入默认上下文，
            // 避免在隔离上下文中复制出第二份类型身份。
            var hostLocation = typeof(IDalamudPluginInterface).Assembly.Location;
            var hostDirectory = string.IsNullOrEmpty(hostLocation) ? null : Path.GetDirectoryName(hostLocation);
            if (!string.IsNullOrEmpty(hostDirectory))
            {
                var hostCandidate = Path.Combine(hostDirectory, simpleName + ".dll");
                if (File.Exists(hostCandidate))
                    return AssemblyLoadContext.Default.LoadFromAssemblyPath(hostCandidate);
            }
            return null;
        }

        private Assembly? LoadPrivate(string simpleName)
        {
            var path = Path.Combine(_directory, simpleName + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }

        private static Assembly? FindLoadedInHost(string simpleName)
        {
            // 宿主上下文里是 Dalamud 自带并共享的一份；默认上下文用于兼容宿主直接
            // 从默认上下文加载的依赖。先查已加载实例，不靠猜版本号。
            var hostContext = AssemblyLoadContext.GetLoadContext(typeof(IDalamudPluginInterface).Assembly);
            foreach (var context in new[] { hostContext, AssemblyLoadContext.Default })
            {
                if (context == null) continue;
                foreach (var assembly in context.Assemblies)
                    if (string.Equals(assembly.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                        return assembly;
            }
            return null;
        }
    }
}
