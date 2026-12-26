namespace DeepReadDuo.Core;

/// <summary>对象表中的一条只读观测。Binder 不读取插件目标，也不修改游戏对象。</summary>
public sealed record BossObjectObservation(
    ulong GameObjectId, ulong EntityId, uint Oid, bool IsAlive, bool IsInArena, bool IsTargetable);

public sealed record BossBinding(
    bool Bound, int CandidateIndex, BossObjectObservation? Boss, BossMatch Match, string Reason);

/// <summary>
/// 从“活动模块 + 对象表”独立定位唯一存活首领。SelectedTarget 不参与识别，也不得作为绑定来源。
/// 多个符合项、无存活项、越界或未识别均拒绝，不做最近目标/名称猜测。
/// </summary>
public static class BossObservationBinder
{
    public static BossBinding Bind(BossProfile? profile, BossMatch match, IReadOnlyList<BossObjectObservation>? objects)
    {
        if (profile == null || !match.Matched || match.Profile?.Key != profile.Key)
            return new(false, -1, null, match, "未识别到与活动模块一致的首领：" + match.Reason);
        if (objects == null || objects.Count == 0)
            return new(false, -1, null, match, "对象表读取不可用");
        var indices = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            var o = objects[i];
            if (o.GameObjectId == 0 || o.EntityId == 0 || o.Oid != profile.Oid) continue;
            if (!o.IsAlive || !o.IsInArena) continue;
            indices.Add(i);
        }
        if (indices.Count == 0)
            return new(false, -1, null, match, "对象表中没有存活且在场地内的匹配首领对象");
        if (indices.Count != 1)
            return new(false, -1, null, match, $"对象表存在 {indices.Count} 个匹配项，拒绝猜测或选最近目标");
        var index = indices[0];
        return new(true, index, objects[index], match, "已由活动模块与对象表唯一绑定首领；与当前选中目标无关");
    }

    /// <summary>场地是首领中心附近的保守有限矩形；未知/非有限坐标视为越界。</summary>
    public static bool IsInsideArena(BossProfile profile, float x, float z, float margin = 6f)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(margin) || margin < 0f) return false;
        var r = profile.HalfExtent + margin;
        return MathF.Abs(x - profile.Center.X) <= r && MathF.Abs(z - profile.Center.Y) <= r;
    }
}
