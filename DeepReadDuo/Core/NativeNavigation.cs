namespace DeepReadDuo.Core;

/// <summary>
/// 一帧原生导航点读数。EndpointOk=false 表示公开端点调用失败或返回异常数值；
/// EndpointOk=true 且 Destination=null 才表示明确读到“当前没有导航点”。
/// 坐标只在内存中用于计算距离，不进入日志、UI 文本或对端消息。
/// </summary>
public sealed record NativeNavigationSample(bool EndpointOk, Planar? Destination, Planar? LocalPosition, string Error = "")
{
    public static NativeNavigationSample Unread(string error) => new(false, null, null, error);
}

public enum NativeNavigationAvailability
{
    Unreadable,
    NoDestination,
    Destination,
}

public enum NativeNavigationChange
{
    Unknown,
    Appeared,
    Moved,
    Cleared,
    Unchanged,
}

public sealed record NativeNavigationView(
    bool Readable,
    NativeNavigationAvailability Availability,
    NativeNavigationChange Change,
    float? DistanceToDestination,
    float? LocalDisplacement,
    string Text)
{
    public static NativeNavigationView Unobserved => new(false, NativeNavigationAvailability.Unreadable,
        NativeNavigationChange.Unknown, null, null, "尚未观察，未读取 BossMod 原生导航点。");

    public bool IdleConfirmed => Readable && Availability == NativeNavigationAvailability.NoDestination;

    public string AvailabilityLabel => Availability switch
    {
        NativeNavigationAvailability.Destination => "读到原生导航点",
        NativeNavigationAvailability.NoDestination => "明确读到无导航点",
        _ => "本次未读到",
    };

    public string ChangeLabel => Change switch
    {
        NativeNavigationChange.Appeared => "相对上次可读采样：新出现",
        NativeNavigationChange.Moved => "相对上次可读采样：目标点变化",
        NativeNavigationChange.Cleared => "相对上次可读采样：已清空",
        NativeNavigationChange.Unchanged => "相对上次可读采样：未变化",
        _ => "无同会话可读基线",
    };

    public string LocalDisplacementLabel => LocalDisplacement is { } moved
        ? $"上次可读采样以来本机平面位移 {moved:F2} 米"
        : "本机位移本次不可比较";
}

/// <summary>
/// BossMod 原生导航的只读基线记录器，只观察公开 AI.NaviTargetPos 和本机位置。
/// 读数失败立即清除上一帧基线；不把失败当空目标、不沿用旧目标、不写游戏或 BossMod。
/// 这里不执行寻路、不附加偏好，也不推断位移或目标变化由本插件造成。
/// </summary>
public sealed class NativeNavigationTrace
{
    public const float DestinationChangeThreshold = 0.1f;
    private bool _hasPrevious;
    private bool _previousHadDestination;
    private Planar _previousDestination;
    private Planar? _previousLocal;
    private static readonly Planar Origin = new(0, 0);

    public void Reset()
    {
        _hasPrevious = false;
        _previousHadDestination = false;
        _previousDestination = Origin;
        _previousLocal = null;
    }

    public NativeNavigationView Observe(NativeNavigationSample? sample)
    {
        if (sample is null || !sample.EndpointOk || (sample.Destination is { } rawDestination && !Finite(rawDestination)))
        {
            Reset();
            var why = sample is null ? "没有采样" : string.IsNullOrWhiteSpace(sample.Error) ? "端点或返回数值不可用" : sample.Error;
            return new(false, NativeNavigationAvailability.Unreadable, NativeNavigationChange.Unknown, null, null,
                "原生导航点本次未读到（" + why + "）；清除旧基线，不推断原生未寻路，也不推断目标曾被任何插件改变。");
        }

        var hasDestination = sample.Destination is { } destination;
        if (hasDestination) destination = sample.Destination!.Value;
        else destination = Origin;
        var hasLocal = sample.LocalPosition is { } local && Finite(local);
        var localPoint = hasLocal ? sample.LocalPosition!.Value : Origin;

        var change = NativeNavigationChange.Unknown;
        float? displacement = null;
        if (_hasPrevious)
        {
            if (hasDestination && _previousHadDestination)
                change = _previousDestination.DistanceTo(destination) > DestinationChangeThreshold
                    ? NativeNavigationChange.Moved
                    : NativeNavigationChange.Unchanged;
            else if (hasDestination) change = NativeNavigationChange.Appeared;
            else if (_previousHadDestination) change = NativeNavigationChange.Cleared;
            else change = NativeNavigationChange.Unchanged;

            if (hasLocal && _previousLocal is { } previousLocal)
                displacement = previousLocal.DistanceTo(localPoint);
        }

        float? distance = hasDestination && hasLocal ? localPoint.DistanceTo(destination) : null;
        _hasPrevious = true;
        _previousHadDestination = hasDestination;
        if (hasDestination) _previousDestination = destination;
        _previousLocal = hasLocal ? localPoint : null;

        var availability = hasDestination ? NativeNavigationAvailability.Destination : NativeNavigationAvailability.NoDestination;
        string text;
        if (!hasDestination)
        {
            text = "读到 BossMod 公开原生导航端点当前为空；只表示这一帧没有原生导航点，不证明没有移动、没有其他输出源或未来不会出现目标。";
        }
        else if (distance is { } meters)
        {
            text = $"读到 BossMod 原生导航点；本帧本机到该点的平面距离 {meters:F2} 米。仅描述原生公开计划和当前位移，不证明偏好进入正确快照、路径可到达或已实际走完。";
        }
        else
        {
            text = "读到 BossMod 原生导航点，但本帧本机位置不可用，不计算距离或位移。仅描述原生公开计划，不证明路径可到达或已实际走完。";
        }

        return new NativeNavigationView(true, availability, change, distance, displacement, text);
    }

    private static bool Finite(Planar value) => float.IsFinite(value.X) && float.IsFinite(value.Z);
}
