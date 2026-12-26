using static DeepReadDuo.Core.DaryaPolicy;

namespace DeepReadDuo.Core;

/// <summary>A7 预览：End 仅是强制位移预测终点，绝不是出发前要走过去的目标点。</summary>
public sealed record ForcedMarchCandidate(
    DuoSlot Slot, ForcedMarchState State, Cardinal Direction, Cardinal RequiredFacing,
    Planar Start, Planar PredictedEnd, bool IsPrimary);

public sealed record ForcedMarchPairPlan(
    bool Valid, string Reason, ForcedMarchCandidate? One, ForcedMarchCandidate? Two,
    float MinimumSeparation = 15f)
{
    public bool IsPreviewOnly => true;
}

/// <summary>
/// 枚举两人的（当前真实起点、方向、预测终点）组合后一次检验双方。绝不先各自贪心选北再判间距。
/// 方向顺序：一号东/二号西首选，之后统一次序北→南；仅返回只读预览。
/// </summary>
public static class DaryaForcedMarchPairPlanner
{
    public static ForcedMarchPairPlan Plan(BossProfile boss, ForcedMarchInput? one, ForcedMarchInput? two)
    {
        if (boss.Key != BossKey.Darya) return new(false, "不是海女模块", null, null);
        if (one == null || two == null || one.Slot != DuoSlot.One || two.Slot != DuoSlot.Two)
            return new(false, "两端固定编号输入缺失", null, null);
        var a = Candidates(boss, one);
        var b = Candidates(boss, two);
        if (a.Count == 0 || b.Count == 0)
            return new(false, "至少一人没有场界内且状态已知的预测候选：" + (a.Count == 0 ? "一号 " + Why(boss, one) : "") + (b.Count == 0 ? "二号 " + Why(boss, two) : ""), null, null);
        foreach (var ca in a)
        foreach (var cb in b)
            if (ca.PredictedEnd.DistanceTo(cb.PredictedEnd) > 15f)
                return new(true, $"成对枚举可行：一号向{CardinalMath.Zh(ca.Direction)}预测终点，二号向{CardinalMath.Zh(cb.Direction)}预测终点，终点间距 {ca.PredictedEnd.DistanceTo(cb.PredictedEnd):0.0} >15；仅为源码预测预览，非安全证明", ca, cb);
        return new(false, "所有场内成对候选的预测终点间距均不足 >15；撤回预览，不假设对方换边，保留原生处理", null, null);
    }

    public static IReadOnlyList<ForcedMarchCandidate> Candidates(BossProfile boss, ForcedMarchInput input)
    {
        var result = new List<ForcedMarchCandidate>();
        if (input.Slot is not (DuoSlot.One or DuoSlot.Two) || input.State == ForcedMarchState.Unknown ||
            input.PredictedDistance is <= 0 or > 30 || !input.Self.Inside(boss))
            return result;
        var preferred = input.Slot == DuoSlot.One ? Cardinal.East : Cardinal.West;
        var dirs = new List<(Cardinal Dir, bool Allowed, bool Primary)>();
        if (preferred == Cardinal.North) dirs.Add((Cardinal.North, !input.PrimaryBlocked && input.FallbackNorthAllowed, true));
        else if (preferred == Cardinal.South) dirs.Add((Cardinal.South, !input.PrimaryBlocked && input.FallbackSouthAllowed, true));
        else dirs.Add((preferred, !input.PrimaryBlocked, true));
        if (preferred != Cardinal.North) dirs.Add((Cardinal.North, input.FallbackNorthAllowed, false));
        if (preferred != Cardinal.South) dirs.Add((Cardinal.South, input.FallbackSouthAllowed, false));
        foreach (var (dir, allowed, primary) in dirs)
        {
            if (!allowed) continue;
            var end = input.Self.Moved(dir, input.PredictedDistance);
            if (!end.Inside(boss) || !float.IsFinite(end.X) || !float.IsFinite(end.Z)) continue;
            result.Add(new(input.Slot, input.State, dir, DaryaPolicy.RequiredFacing(dir, input.State), input.Self, end, primary));
        }
        return result;
    }

    private static string Why(BossProfile boss, ForcedMarchInput input)
    {
        if (input.State == ForcedMarchState.Unknown) return "方向 SID 未知";
        if (input.PredictedDistance is <= 0 or > 30) return "预测距离不在模型范围";
        if (!input.Self.Inside(boss)) return "起点不在场界内";
        return "所有候选方向均越界或被显式阻断";
    }
}
