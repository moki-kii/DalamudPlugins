namespace DeepReadDuo.Core;

public readonly record struct DisplacementGuard(bool? Knockback, bool? DrawIn, bool? March)
{
    private static string State(bool? value) => value switch { true => "拦截中", false => "未拦截", _ => "未知" };
    public override string ToString() => $"本机 防击退 {State(Knockback)} / 防吸引 {State(DrawIn)} / 防行军 {State(March)}";

    public LiveHint Adapt(LiveHint h)
    {
        if (h.Kind != LiveHintKind.Action) return h;
        if (March == true && h.Code == DaryaAlluringOrderGuidanceEvaluator.Code)
            return new(h.Code, h.Kind, "海女：本机防行军生效", "不按强制移动预测落点。自行避开连续脚下圈，分两边处理后续点名。搭档状态未知。",
                Hud: "躲三次脚下圈，分开吃大圈");
        if (Knockback == true && h.Code == DaryaLiveHintEvaluator.SeaShacklesCode)
            return h with { Detail = "本机防击退生效，不等水柱推人。线短主动拉开，线长保持，继续躲水墙、扇形和水格。" };
        return h;
    }
}

public static class WaterLink
{
    public static System.Numerics.Vector2 Input(Planar from, Planar to, float reference)
    {
        var angle = MathF.Atan2(to.X - from.X, to.Z - from.Z) - reference;
        return new(MathF.Sin(angle), MathF.Cos(angle));
    }

    // 玩家重叠时用固定编号打破对称；已分开时沿现有方向延伸，避免两端交叉。
    public static Planar? Step(ObservationSnapshot s, DisplacementGuard guard, NativeOutputVerdict native)
    {
        return native==NativeOutputVerdict.Clear ? LocalStep(s,guard) : null;
    }

    public static Planar? LocalStep(ObservationSnapshot s, DisplacementGuard guard)
    {
        var boss = BossCatalog.Darya;
        if (guard.Knockback != true ||
            !s.ModuleActive || s.ModuleType != boss.ModuleType || !s.Match.Matched || s.Match.Profile != boss ||
            s.Target is not { IsAlive: true } target || target.BaseId != boss.Oid ||
            !string.IsNullOrEmpty(s.IpcError) || !string.IsNullOrEmpty(s.ReadError) || !string.IsNullOrEmpty(s.TargetReadError) ||
            !s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot != s.Party.LocalSlot.Value.Other() || s.Players.Count != 2 ||
            DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(s).Kind != LiveHintKind.Action) return null;
        var projection = TetherProjectionBuilder.Build(s);
        if (!projection.Complete || !projection.Edges.Any(e => e.Id == DaryaLiveHintEvaluator.ShacklesTooCloseTether)) return null;
        var me = s.Players[0].IsLocal ? s.Players[0] : s.Players[1];
        var other = s.Players[0].IsLocal ? s.Players[1] : s.Players[0];
        if (!me.IsLocal || other.IsLocal || me.IsCasting || me.ContentId == other.ContentId ||
            other.ContentId != s.Party.Partner?.ContentId || other.GameObjectId != s.Party.Partner.GameObjectId ||
            !me.Position.Inside(boss, 1) || !other.Position.Inside(boss)) return null;
        var a = me.Position;
        var b = other.Position;
        var d = a.DistanceTo(b);
        var x = d < 0.1f ? (s.Party.LocalSlot == DuoSlot.One ? 1f : -1f) : (a.X - b.X) / d;
        var z = d < 0.1f ? 0 : (a.Z - b.Z) / d;
        foreach (var length in new[] { 3f, 2f, 1.5f })
        {
            var end = new Planar(a.X + x * length, a.Z + z * length);
            if (end.Inside(boss, 1.5f) && end.DistanceTo(b) > d + 1f) return end;
        }
        return null;
    }
}
