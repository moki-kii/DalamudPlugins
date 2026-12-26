namespace DeepReadDuo.Core;

/// <summary>本机对象表中一个剑源/转折点的只读线扫描结果；原始对象 ID 只留在本帧内存。</summary>
public sealed record SwordWillActorObservation(ulong GameObjectId, uint BaseId, bool IsAlive, TetherScan Tethers);

public enum SwordWillScanState { Ok, Unavailable, Failed }

/// <summary>Ok + 空列表表示成功扫描但未发现两类对象；不可用或失败都不能当成没有 TID 371。</summary>
public sealed record SwordWillObservation(SwordWillScanState State, IReadOnlyList<SwordWillActorObservation> Actors, string Note)
{
    public static SwordWillObservation Ok(IReadOnlyList<SwordWillActorObservation> actors) => new(SwordWillScanState.Ok, actors, "");
    public static SwordWillObservation Unavailable(string note) => new(SwordWillScanState.Unavailable, Array.Empty<SwordWillActorObservation>(), note);
    public static SwordWillObservation Failed(string note) => new(SwordWillScanState.Failed, Array.Empty<SwordWillActorObservation>(), note);
}

public enum SwordWillRelation { None, FirstLegOnly, Attributed, Invalid }

/// <summary>
/// 剑士 B2 的只读有向关系投影。Attributed 只说明本帧最后一段读到追谁；
/// 不包含几何朝向、受击、交接、解除或安全判断。
/// </summary>
public sealed record SwordWillProjection(
    SwordWillRelation Relation, bool LocalTargeted, bool PartnerTargeted,
    bool LocalFirstLegObserved, bool PartnerFirstLegObserved,
    int FirstLegEdges, int TerminalEdges, string Reason);

/// <summary>
/// 只把本帧真实读到的 TID 371 有向边按剑源→转折点→玩家投影。
/// 最后一段归被追者本人；只读到最后一段仍可报归属，但不能宣称第一段不存在、交接完成、已命中或已解除。
/// 任一相关线容器不完整、剑源→转折点端点异常或同一玩家被多个转折点追时阻断，不沿用旧归属。
/// </summary>
public static class SwordWillPolicy
{
    public const ushort TetherId = 371;
    public const uint SourceBaseId = 0x4B19;
    public const uint PivotBaseId = 0x4B1E;
    private const int MaxActors = 32;
    private const int MaxSamplesPerActor = 64;

    public static SwordWillProjection Resolve(SwordWillObservation? observation, ulong localId, ulong partnerId)
    {
        static SwordWillProjection Invalid(string reason) =>
            new(SwordWillRelation.Invalid, false, false, false, false, 0, 0, reason);

        if (observation == null) return Invalid("本帧尚未采集剑源/转折点的 TID 371 线容器");
        if (observation.State != SwordWillScanState.Ok)
            return Invalid(observation.State == SwordWillScanState.Unavailable ? "剑源/转折点观察不可用" : "剑源/转折点线扫描失败");
        if (observation.Actors == null || observation.Actors.Count == 0)
            return new(SwordWillRelation.None, false, false, false, false, 0, 0, "");
        if (observation.Actors.Count > MaxActors) return Invalid("剑源/转折点候选对象数量异常");
        if (localId == 0 || partnerId == 0 || localId == partnerId) return Invalid("两名真实玩家的对象身份不完整");

        var byId = new Dictionary<ulong, SwordWillActorObservation>();
        foreach (var actor in observation.Actors)
        {
            if (actor == null) return Invalid("剑源/转折点样本为空");
            if (actor.GameObjectId == 0) return Invalid("剑源/转折点对象身份为空");
            if (actor.BaseId is not (SourceBaseId or PivotBaseId)) return Invalid("扫描结果中含有未知基础 ID 的候选对象");
            if (!byId.TryAdd(actor.GameObjectId, actor)) return Invalid("对象表中出现重复的剑源/转折点身份");
        }

        var first = new HashSet<(ulong Source, ulong Pivot)>();
        var terminal = new HashSet<(ulong Pivot, ulong Player)>();
        foreach (var actor in byId.Values)
        {
            if (!actor.IsAlive) continue; // 死亡对象的残留线容器不是本帧活跃关系。
            var scan = actor.Tethers;
            if (scan == null || scan.State != TetherScanState.Ok || scan.Values == null)
                return Invalid("至少一个存活剑源/转折点的线容器读取不完整");
            if (scan.Values.Count > MaxSamplesPerActor) return Invalid("单个剑源/转折点的线样本数量异常");
            foreach (var sample in scan.Values)
            {
                if (sample.Id != TetherId) continue;
                if (sample.SourceGameObjectId != actor.GameObjectId)
                    return Invalid("TID 371 样本的来源与所属对象不一致");
                if (actor.BaseId == SourceBaseId)
                {
                    if (!byId.TryGetValue(sample.TargetGameObjectId, out var target) ||
                        !target.IsAlive || target.BaseId != PivotBaseId)
                        return Invalid("TID 371 的剑源没有指向本帧存活且可读的转折点（不存在、已死亡或角色不符）");
                    first.Add((actor.GameObjectId, target.GameObjectId));
                }
                else
                {
                    // 玩家不在这份候选对象表里；最后一段只允许直接指向两名真实队员之一。
                    if (sample.TargetGameObjectId != localId && sample.TargetGameObjectId != partnerId)
                        return Invalid("TID 371 的转折点没有指向本帧两名真实队员之一");
                    terminal.Add((actor.GameObjectId, sample.TargetGameObjectId));
                }
            }
        }

        if (terminal.Count == 0)
        {
            return first.Count == 0
                ? new(SwordWillRelation.None, false, false, false, false, 0, 0, "")
                : new(SwordWillRelation.FirstLegOnly, false, false, false, false, first.Count, 0, "");
        }

        var byPivot = terminal.GroupBy(edge => edge.Pivot).ToArray();
        if (byPivot.Any(group => group.Select(edge => edge.Player).Distinct().Count() != 1))
            return Invalid("同一个转折点的 TID 371 最后一段同时指向两名玩家");
        var localPivots = terminal.Where(edge => edge.Player == localId).Select(edge => edge.Pivot).Distinct().ToArray();
        var partnerPivots = terminal.Where(edge => edge.Player == partnerId).Select(edge => edge.Pivot).Distinct().ToArray();
        if (localPivots.Length > 1 || partnerPivots.Length > 1)
            return Invalid("多个不同转折点的 TID 371 最后一段追向同一名玩家");

        var localTargeted = localPivots.Length == 1;
        var partnerTargeted = partnerPivots.Length == 1;
        var localChain = localTargeted && first.Any(edge => edge.Pivot == localPivots[0]);
        var partnerChain = partnerTargeted && first.Any(edge => edge.Pivot == partnerPivots[0]);
        return new(SwordWillRelation.Attributed, localTargeted, partnerTargeted, localChain, partnerChain,
            first.Count, terminal.Count, "");
    }
}
