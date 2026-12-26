namespace DeepReadDuo.Core;

/// <summary>匿名化的对局角色。仅用于把本帧对象身份投影成关系；不是网络玩家标识。</summary>
public enum DuoRole { Unknown, Local, Partner, Boss }

/// <summary>保留内存观测方向的线关系。Unknown 端点也必须保留，不能悄悄丢弃。</summary>
public sealed record DuoDirectedTether(ushort Id, byte Progress, DuoRole Source, DuoRole Target);

/// <summary>只有三名相关角色的扫描均成功且来源身份一致时才 Complete；不完整时不输出边供策略猜测。</summary>
public sealed record TetherProjection(bool Complete, IReadOnlyList<DuoDirectedTether> Edges, string Reason);

public enum DarkLineState { Unknown, None, Unique, Conflict }

/// <summary>帕里 C3 当前 TID 84 的玩家端点；Unique 仅说明本帧线关系，不证明受击、手数或安全路线。</summary>
public sealed record DarkLineReading(DarkLineState State, DuoRole? Holder, IReadOnlyList<DuoDirectedTether> Matching, string Reason);

/// <summary>
/// 把本机实际读到的三份角色线容器归并成匿名关系。若两端都报告同一条线，同一 (Id, Source, Target) 去重；
/// 不同方向仍分别保留。任何角色不可用、读取异常、来源身份不符或重复角色 ID 都使整份投影不完整。
/// </summary>
public static class TetherProjectionBuilder
{
    public static TetherProjection Build(ObservationSnapshot? s)
    {
        if (s == null) return Incomplete("没有观察快照");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        var boss = s.Target;
        if (local == null || partner == null || boss == null)
            return Incomplete("本机、搭档或当前首领的对象绑定不完整");
        if (local.GameObjectId == 0 || partner.GameObjectId == 0 || boss.GameObjectId == 0)
            return Incomplete("至少一个相关对象的 GameObjectId 不可用");
        if (local.GameObjectId == partner.GameObjectId || local.GameObjectId == boss.GameObjectId || partner.GameObjectId == boss.GameObjectId)
            return Incomplete("本机、搭档与首领的对象身份发生重复");
        var inputs = new[]
        {
            (Role: DuoRole.Local, ObjectId: local.GameObjectId, Scan: local.TetherScan),
            (Role: DuoRole.Partner, ObjectId: partner.GameObjectId, Scan: partner.TetherScan),
            (Role: DuoRole.Boss, ObjectId: boss.GameObjectId, Scan: boss.TetherScan),
        };
        var failed = inputs.Where(x => x.Scan == null).Select(x => RoleName(x.Role) + "未采集").ToList();
        failed.AddRange(inputs.Where(x => x.Scan is { State: not TetherScanState.Ok }).Select(x => RoleName(x.Role) + "=" + x.Scan!.State));
        if (failed.Count != 0) return Incomplete("线容器读取不完整：" + string.Join("，", failed));

        var ids = new Dictionary<ulong, DuoRole>
        {
            [local.GameObjectId] = DuoRole.Local,
            [partner.GameObjectId] = DuoRole.Partner,
            [boss.GameObjectId] = DuoRole.Boss,
        };
        var edges = new List<DuoDirectedTether>();
        var seen = new HashSet<(ushort Id, DuoRole Source, DuoRole Target)>();
        foreach (var input in inputs)
        {
            if (input.Scan!.Values == null)
                return Incomplete($"{RoleName(input.Role)} 的线列表为空引用，不当作成功读到无线");
            foreach (var sample in input.Scan.Values)
            {
                // 角色容器里出现不属于该角色的来源，说明扫描到的不只是这个角色自己的线；整份不可信。
                if (sample.SourceGameObjectId != input.ObjectId)
                    return Incomplete($"{RoleName(input.Role)} 容器中出现来源身份不一致的线");
                var target = ids.TryGetValue(sample.TargetGameObjectId, out var known) ? known : DuoRole.Unknown;
                var key = (sample.Id, input.Role, target);
                if (!seen.Add(key)) continue;
                edges.Add(new DuoDirectedTether(sample.Id, sample.Progress, input.Role, target));
            }
        }
        var ordered = edges.OrderBy(e => e.Id).ThenBy(e => e.Source).ThenBy(e => e.Target).ThenBy(e => e.Progress).ToArray();
        return new TetherProjection(true, ordered, $"三份线容器读取成功：本机 {local.TetherScan!.Values.Count} 条，搭档 {partner.TetherScan!.Values.Count} 条，首领 {boss.TetherScan!.Values.Count} 条");
    }

    private static TetherProjection Incomplete(string reason) => new(false, Array.Empty<DuoDirectedTether>(), reason);
    private static string RoleName(DuoRole role) => role switch { DuoRole.Local => "本机", DuoRole.Partner => "搭档", DuoRole.Boss => "首领", _ => "未知角色" };
}

public static class DarkLinePolicy
{
    public const ushort FellSparkTether = 84;

    /// <summary>
    /// 仅在同一帧完整投影中寻找 TID 84。BossMod 允许玩家→首领或首领→玩家任一存储方向，因此二者都归一为“玩家持线”；
    /// 方向本身保留在 Matching。两名玩家同时被归为端点、端点不属于本机/搭档/首领，或不是首领—玩家关系时都拒绝判定。
    /// </summary>
    public static DarkLineReading Resolve(TetherProjection? projection)
    {
        if (projection == null || !projection.Complete)
            return new(DarkLineState.Unknown, null, Array.Empty<DuoDirectedTether>(), projection?.Reason ?? "没有完整线投影");
        var matching = projection.Edges.Where(e => e.Id == FellSparkTether).ToArray();
        var holders = new HashSet<DuoRole>();
        foreach (var e in matching)
        {
            var isBossLocal = e.Source == DuoRole.Boss && e.Target == DuoRole.Local;
            var isLocalBoss = e.Source == DuoRole.Local && e.Target == DuoRole.Boss;
            var isBossPartner = e.Source == DuoRole.Boss && e.Target == DuoRole.Partner;
            var isPartnerBoss = e.Source == DuoRole.Partner && e.Target == DuoRole.Boss;
            if (isBossLocal || isLocalBoss) holders.Add(DuoRole.Local);
            else if (isBossPartner || isPartnerBoss) holders.Add(DuoRole.Partner);
            else return new(DarkLineState.Conflict, null, matching, "TID 84 的端点无法唯一归到本机或搭档与当前首领之间");
        }
        if (holders.Count == 0) return new(DarkLineState.None, null, matching, "完整投影中未观察到 TID 84 暗线");
        if (holders.Count > 1) return new(DarkLineState.Conflict, null, matching, "同一帧出现两名玩家端：不把多条线当一次交接或独占持线");
        return new(DarkLineState.Unique, holders.Single(), matching, "观察到唯一玩家端的 TID 84；这只是当前线关系，不代表受击计数或交接成功");
    }
}
