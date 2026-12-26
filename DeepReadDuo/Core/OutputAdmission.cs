namespace DeepReadDuo.Core;

/// <summary>
/// BossMod 公开的只读原生停手信号。true=读到明确“是”，false=读到明确“否”，null=本次未读到。
/// 这里只做输出准入预检，不读取原生决策目标，不调用任何写入端点。
/// </summary>
public sealed record NativeOutputSignals(
    bool? CancelCastMechanic,
    bool? CancelCastOther,
    bool? AICancelCastMechanic,
    bool? AICancelCastOther,
    bool? NonManualActionQueue,
    bool? ForcedMovementOrHold,
    bool? MoveRequested,
    bool? Navigating)
{
    public static NativeOutputSignals Unknown => new(null, null, null, null, null, null, null, null);

    /// <summary>固定顺序、固定字段名，供面板与脱敏本地日志使用。</summary>
    public IReadOnlyList<NativeSignalView> Views() => new[]
    {
        new NativeSignalView("CancelCastMechanic", "原生机制停读条", CancelCastMechanic),
        new NativeSignalView("CancelCastOther", "原生其他停读条", CancelCastOther),
        new NativeSignalView("AICancelCastMechanic", "AI 机制停读条", AICancelCastMechanic),
        new NativeSignalView("AICancelCastOther", "AI 其他停读条", AICancelCastOther),
        new NativeSignalView("NonManualActionQueue", "BossMod 非手动动作队列", NonManualActionQueue),
        new NativeSignalView("ForcedMovementOrHold", "强制移动或禁止读条", ForcedMovementOrHold),
        new NativeSignalView("MoveRequested", "原生移动请求", MoveRequested),
        new NativeSignalView("Navigating", "原生寻路中", Navigating),
    };

    public Dictionary<string, bool?> ToLogMap()
    {
        var result = new Dictionary<string, bool?>();
        foreach (var view in Views()) result[view.Key] = view.Value;
        return result;
    }
}

public sealed record NativeSignalView(string Key, string Label, bool? Value);

public enum NativeOutputVerdict
{
    Unknown,
    Clear,
    Blocked,
}

public sealed record NativeOutputAssessment(
    NativeOutputVerdict Verdict, string Reason, IReadOnlyList<string> Present, IReadOnlyList<string> Unread);

/// <summary>
/// 原生输出准入的安全前置条件之一。任何读到“是”即阻断；没有“是”但有未读到项仍为 Unknown；
/// 全部为“否”也只说明未发现原生停手条件，不等于宿主已授权、核心健康或允许派发。
/// </summary>
public static class NativeOutputGuard
{
    public static NativeOutputAssessment Evaluate(NativeOutputSignals? signals)
    {
        var present = new List<string>();
        var unread = new List<string>();
        if (signals != null)
        {
            foreach (var view in signals.Views())
            {
                if (view.Value == true) present.Add(view.Label);
                else if (view.Value == null) unread.Add(view.Label);
            }
        }
        if (present.Count > 0)
            return new NativeOutputAssessment(NativeOutputVerdict.Blocked,
                "BossMod 原生停手信号已出现：" + string.Join("、", present) + "。不得派发，保留原生机制处理。", present, unread);
        if (signals == null || unread.Count > 0)
            return new NativeOutputAssessment(NativeOutputVerdict.Unknown,
                (signals == null ? "尚未取得原生信号。" : "原生信号未读全：" + string.Join("、", unread) + "。") + "未知不得当作可输出。",
                present, unread);
        return new NativeOutputAssessment(NativeOutputVerdict.Clear,
            "八个 BossMod 原生只读停手信号均为明确“否”；仅表示未发现原生停手条件，不代表已授权派发。", present, unread);
    }

    public static string Display(bool? value) => value switch
    {
        true => "是（存在）",
        false => "否",
        _ => "未读到",
    };
}
