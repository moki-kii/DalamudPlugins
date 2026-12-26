using System.Numerics;

namespace DeepReadDuo.Core;

/// <summary>世界平面坐标：X 向东，Z 向北为负。绝不由镜头或角色面朝推导。</summary>
public readonly record struct Planar(float X, float Z)
{
    public static Planar From(Vector2 v) => new(v.X, v.Y);
    public Vector2 Vector => new(X, Z);
    public float DistanceTo(Planar other) => Vector2.Distance(Vector, other.Vector);
    public Planar Moved(Cardinal dir, float distance) => new(X + CardinalMath.Dx(dir) * distance, Z + CardinalMath.Dz(dir) * distance);
    public bool Inside(BossProfile boss, float margin = 0f) =>
        MathF.Abs(X - boss.Center.X) <= boss.HalfExtent - margin && MathF.Abs(Z - boss.Center.Y) <= boss.HalfExtent - margin;
}

public enum Cardinal { North, East, South, West }

public static class CardinalMath
{
    public static float Dx(Cardinal d) => d == Cardinal.East ? 1 : d == Cardinal.West ? -1 : 0;
    public static float Dz(Cardinal d) => d == Cardinal.South ? 1 : d == Cardinal.North ? -1 : 0;
    public static Planar Unit(Cardinal d) => new(Dx(d), Dz(d));
    public static Cardinal Opposite(Cardinal d) => d switch { Cardinal.North => Cardinal.South, Cardinal.South => Cardinal.North, Cardinal.East => Cardinal.West, _ => Cardinal.East };
    public static Cardinal Left(Cardinal d) => d switch { Cardinal.North => Cardinal.West, Cardinal.West => Cardinal.South, Cardinal.South => Cardinal.East, _ => Cardinal.North };
    public static Cardinal Right(Cardinal d) => d switch { Cardinal.North => Cardinal.East, Cardinal.East => Cardinal.South, Cardinal.South => Cardinal.West, _ => Cardinal.North };
    public static string Zh(Cardinal d) => d switch { Cardinal.North => "北", Cardinal.East => "东", Cardinal.South => "南", _ => "西" };
    public static Planar At(BossProfile b, float dx, float dz) => new(b.Center.X + dx, b.Center.Y + dz);
    public static DirectionMask Flag(Cardinal d) => d switch { Cardinal.East => DirectionMask.East, Cardinal.West => DirectionMask.West, Cardinal.South => DirectionMask.South, _ => DirectionMask.North };
}

public sealed record RoleDirective(DuoSlot Slot, string Action, string Detail, Planar? PreferredPoint = null);

public enum PlanState { Ready, Blocked }

/// <summary>固定编号的职责表；两端用同一规则，本机只读取自己那一份。始终是提示，直接驱动走位的权限不在这里。</summary>
public sealed record RolePlan(
    string MechanicId, PlanState State, string Stage, string SharedRule,
    RoleDirective? One, RoleDirective? Two, bool PauseRotation = false, string? BlockReason = null)
{
    public static RolePlan Ready(string id, string stage, string rule, RoleDirective one, RoleDirective two, bool pauseRotation = false) =>
        new(id, PlanState.Ready, stage, rule, one, two, pauseRotation);
    public static RolePlan Blocked(string id, string stage, string reason) =>
        new(id, PlanState.Blocked, stage, "撤回双人偏好，保留 BossMod 原生避险", null, null, false, reason);
    public bool IsReady => State == PlanState.Ready;
    public RoleDirective? For(DuoSlot? local) => local == DuoSlot.One ? One : local == DuoSlot.Two ? Two : null;

    /// <summary>本机最后复核。任何非 Ready、编号缺失或未知都返回 null。</summary>
    public RoleDirective? ResolveLocal(DuoSlot? local, bool localRiskKnown = true) =>
        IsReady && localRiskKnown ? For(local) : null;
}

public static class SharedRules
{
    public static readonly string Tether376 = "376=距离不足：两人沿互补方向继续拉开，不靠近。";
    public static readonly string Tether377 = "377=当前合格：保持距离到真实解除；不主动靠近，也不故意拉断。";
    public static readonly string WorldAxis = "东=+X，北=-Z；以场心世界坐标为准，不看镜头或仇恨。";
}

public enum TetherRead { Unknown, None, Ok, UnknownId, Conflict, ReadFailed }

public enum TetherMeaning
{
    Unknown, DaryaStretch376, DaryaGood377, SwordTransferNorth357, SwordTransferEast358,
    SwordTransferWest359, SwordTransferSouth360, SwordPath371, SwordChain163,
    PariRoute355, PariChain9, PariDarkLine84,
}

/// <summary>保留来源、目标、槽位与方向；无效/未知编号不折叠成安全或无状态。</summary>
public sealed record TetherObservation(
    ulong ObserverId, ulong SourceId, ulong TargetId, uint TetherId, int Slot,
    long FirstSeenMs, long LastSeenMs, TetherRead Read, BossKey? Boss = null)
{
    public TetherMeaning Meaning => Boss is { } b ? TetherRules.Classify(b, TetherId) : TetherMeaning.Unknown;
    public bool IsPlayerEdge => Read == TetherRead.Ok && Meaning is TetherMeaning.DaryaStretch376 or TetherMeaning.DaryaGood377 or
        TetherMeaning.SwordTransferNorth357 or TetherMeaning.SwordTransferEast358 or TetherMeaning.SwordTransferWest359 or
        TetherMeaning.SwordTransferSouth360 or TetherMeaning.SwordChain163 or TetherMeaning.PariChain9 or TetherMeaning.PariDarkLine84;
}

public static class TetherRules
{
    public static TetherMeaning Classify(BossKey boss, uint id) => boss switch
    {
        BossKey.Darya when id == 376 => TetherMeaning.DaryaStretch376,
        BossKey.Darya when id == 377 => TetherMeaning.DaryaGood377,
        BossKey.LoneSwordmaster when id == 357 => TetherMeaning.SwordTransferNorth357,
        BossKey.LoneSwordmaster when id == 358 => TetherMeaning.SwordTransferEast358,
        BossKey.LoneSwordmaster when id == 359 => TetherMeaning.SwordTransferWest359,
        BossKey.LoneSwordmaster when id == 360 => TetherMeaning.SwordTransferSouth360,
        BossKey.LoneSwordmaster when id == 371 => TetherMeaning.SwordPath371,
        BossKey.LoneSwordmaster when id == 163 => TetherMeaning.SwordChain163,
        BossKey.PariOfPlenty when id == 355 => TetherMeaning.PariRoute355,
        BossKey.PariOfPlenty when id == 9 => TetherMeaning.PariChain9,
        BossKey.PariOfPlenty when id == 84 => TetherMeaning.PariDarkLine84,
        _ => TetherMeaning.Unknown,
    };

    public static Cardinal? TransferDirection(uint id) => id switch
    {
        357 => Cardinal.North, 358 => Cardinal.East, 359 => Cardinal.West, 360 => Cardinal.South, _ => null,
    };

    public static bool IsGreenTransfer(uint id) => id is 357 or 358 or 359 or 360;
}

/// <summary>按无序端点对归并多次读取；方向保留在来源/目标，不把两个方向平均成数字。</summary>
public sealed class TetherLedger
{
    private readonly Dictionary<(ulong A, ulong B, uint Id, int Slot), TetherObservation> _edges = new();

    public IReadOnlyCollection<TetherObservation> Edges => _edges.Values;
    public void Clear() => _edges.Clear();

    public void Report(TetherObservation o)
    {
        var a = Math.Min(o.SourceId, o.TargetId);
        var b = Math.Max(o.SourceId, o.TargetId);
        var key = (a, b, o.TetherId, o.Slot);
        if (!_edges.TryGetValue(key, out var old))
        {
            _edges[key] = o.Read == TetherRead.None ? o with { LastSeenMs = o.LastSeenMs } : o with { FirstSeenMs = o.FirstSeenMs };
            return;
        }
        var read = Combine(old.Read, o.Read);
        var source = read is TetherRead.Ok or TetherRead.UnknownId or TetherRead.Conflict ? o.SourceId : old.SourceId;
        var target = read is TetherRead.Ok or TetherRead.UnknownId or TetherRead.Conflict ? o.TargetId : old.TargetId;
        _edges[key] = old with
        {
            SourceId = source, TargetId = target, Read = read,
            FirstSeenMs = Math.Min(old.FirstSeenMs, o.FirstSeenMs), LastSeenMs = Math.Max(old.LastSeenMs, o.LastSeenMs),
            ObserverId = o.ObserverId, Slot = Math.Max(old.Slot, o.Slot),
        };
    }

    public static TetherRead Combine(TetherRead a, TetherRead b)
    {
        if (a == TetherRead.Conflict || b == TetherRead.Conflict) return TetherRead.Conflict;
        if (a == TetherRead.Ok && b == TetherRead.Ok) return TetherRead.Ok;
        if (a == TetherRead.Ok && b == TetherRead.None || a == TetherRead.None && b == TetherRead.Ok) return TetherRead.Conflict; // 消失与新观测冲突，需先确认
        if (a is TetherRead.ReadFailed or TetherRead.UnknownId or TetherRead.Unknown ||
            b is TetherRead.ReadFailed or TetherRead.UnknownId or TetherRead.Unknown) return TetherRead.Unknown;
        return TetherRead.None;
    }
}

public sealed record CombatSnapshot(
    long CombatSerial, BossProfile Boss, ulong BossInstanceId, long CollectedAtMs,
    PartyResolution Party, bool Valid, string InvalidReason)
{
    public bool IsFresh(long nowMs, long maxAgeMs) => Valid && nowMs >= CollectedAtMs && nowMs - CollectedAtMs <= maxAgeMs;
}

/// <summary>输出提交闸门：授权、战斗代号、模块、首领实例/OID、目标、动作锁与外部冲突任何未知都拒绝。</summary>
public sealed record SubmissionContext(
    RunLease? Lease, RunCapability Capability, long CombatSerial, BossKey? ActiveBoss, ulong ExpectedBossInstanceId,
    ulong ExpectedBossOid, ulong CurrentTargetId, ulong DecisionTargetId, ulong LocalPlayerId,
    bool InCombat, bool PlayerAlive, bool TargetAliveAndTargetable, bool BossObjectStillMatches,
    bool ActionQueueClear, bool AnimationLocked, bool NativeMovePending, bool MechanicPause,
    bool ExternalRotationLoaded, bool CoreStateKnown, bool CoreHealthy, string? JobChangedOrNull = null);

public static class SubmissionGate
{
    public static bool CanDispatch(SubmissionContext c, RunGate gate, out string reason)
    {
        bool ok; string why;
        if (!gate.Validate(c.Lease) || c.Lease!.Capability != c.Capability) (ok, why) = (false, "无本次运行授权或租约代号已失效");
        else if (!c.InCombat || !c.PlayerAlive || !c.TargetAliveAndTargetable) (ok, why) = (false, "脱战、倒地或目标失效");
        else if (c.ActiveBoss is not { } boss || c.ActiveBoss == null || c.ExpectedBossOid != (ulong)BossCatalog.All.Single(x => x.Key == boss).Oid) (ok, why) = (false, "未匹配当前深读首领 OID");
        else if (!c.BossObjectStillMatches || c.ExpectedBossInstanceId == 0) (ok, why) = (false, "首领实例变化或不可确认");
        else if (c.CurrentTargetId == 0 || c.CurrentTargetId != c.DecisionTargetId || c.DecisionTargetId != c.ExpectedBossInstanceId && c.DecisionTargetId != c.LocalPlayerId) (ok, why) = (false, "目标是其他对象或核心返回未授权目标");
        else if (!c.CoreStateKnown || !c.CoreHealthy) (ok, why) = (false, "核心状态未知或异常");
        else if (c.ExternalRotationLoaded) (ok, why) = (false, "外部输出插件冲突");
        else if (!c.ActionQueueClear || c.AnimationLocked) (ok, why) = (false, "客户端动作队列/动画锁占用");
        else if (c.NativeMovePending || c.MechanicPause) (ok, why) = (false, "即将移动或机制要求停手");
        else if (!string.IsNullOrEmpty(c.JobChangedOrNull)) (ok, why) = (false, "职业切换，等待重置: " + c.JobChangedOrNull);
        else (ok, why) = (true, "");
        reason = why;
        return ok;
    }
}

public sealed record SyntheticExecution(Func<SubmissionContext, bool> Allow, Func<uint, ulong, bool> Dispatch)
{
    public int CoreCalls, DispatchCalls, Accepted;
    public void Tick(Func<SubmissionContext> context, Func<uint> decide)
    {
        CoreCalls++;
        var action = decide();
        if (action == 0) return;
        var c = context();
        if (c.Lease != null && c.Lease.Capability == RunCapability.Rotation && Allow(c))
        {
            DispatchCalls++;
            if (Dispatch(action, c.DecisionTargetId)) Accepted++;
        }
    }
}
