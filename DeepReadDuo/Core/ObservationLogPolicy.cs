using System.Text;
using System.Text.Json;

namespace DeepReadDuo.Core;

/// <summary>
/// 本地观察记录的纯投影规则。完整键保留全部脱敏读数用于低频续写；
/// 关键事件键只保留离散身份、提示、状态存在性、读条、存活与线端，忽略位置、血量、状态剩余秒等连续量。
/// </summary>
public static class ObservationLogPolicy
{
    public static IReadOnlyList<ObservationLogHint> HintSnapshot(IEnumerable<LiveHint>? hints)
    {
        if (hints == null) return Array.Empty<ObservationLogHint>();
        return hints.Where(h => h.Kind != LiveHintKind.None)
            .Select(h => new ObservationLogHint(h.Code, h.Kind.ToString(), h.MarkedSlot?.ToString(), h.Headline, h.Detail,
                h.MeasuredDistance is { } distance && double.IsFinite(distance) ? Math.Round(distance, 3) : null))
            .ToArray();
    }

    public static string FullKey(ObservationLogRecord record) =>
        JsonSerializer.Serialize(record with { Detail=record.Detail is {} detail ? detail with { RotationAgeMs=null } : null, AtUtcMs=null, Frame = 0, AtMsFromStart = 0 });

    public static string EventKey(ObservationLogRecord r)
    {
        var sb = new StringBuilder();
        void Add(string name, object? value) => sb.Append(name).Append('=').Append(value?.ToString() ?? "<null>").Append('\n');

        Add("strategy", r.StrategyVersion);
        Add("generation", r.Generation);
        Add("module.type", r.ModuleType);
        Add("module.active", r.ModuleActive);
        Add("module.ipc", r.IpcError);
        Add("identity.boss", r.BossKey);
        Add("identity.recognition", r.Recognition);
        Add("party.valid", r.PartyValid);
        Add("party.ready", r.PartyReady);
        Add("party.local", r.LocalSlot);
        Add("party.partner", r.PartnerSlot);
        Add("party.reason", r.PartyReason);
        Add("read.error", r.ReadError);
        Add("target.readError", r.TargetReadError);
        Add("target.alive", r.TargetAlive);
        Add("target.targetable", r.TargetTargetable);
        Add("cast.id", r.TargetCastId);
        Add("cast.active", r.TargetCasting);
        Add("cast.targetRole", r.TargetCastTargetRole);
        Add("cast.total", r.TargetCastTotalSeconds);
        Add("native.verdict", r.NativeOutputVerdict);
        Add("native.reason", r.NativeOutputReason);
        if (r.NativeOutputSignals != null)
            foreach (var signal in r.NativeOutputSignals.OrderBy(x => x.Key, StringComparer.Ordinal))
                Add("native.signal." + signal.Key, signal.Value);
        Add("core.state", r.CoreProbeState);
        Add("core.action", r.CoreProbeAction);
        Add("core.nextGcd", r.CoreProbeNextGcd);
        Add("core.rotation", r.CoreProbeRotation);
        Add("core.reason", r.CoreProbeReason);
        Add("core.targetRole", r.CoreProbeTargetRole);
        if(r.Detail is {} d)
        {
            Add("mode",d.Mode); Add("duty",d.Duty); Add("loading",d.Loading);
            Add("combat",d.InCombat); Add("manual",d.Manual); Add("hooks",d.EventsActive);
            Add("travel",d.Travel); Add("selected",d.Selected);
            if(d.Objects!=null) foreach(var o in d.Objects) if(o.Cast!=0)
                Add("field."+o.Ref,(o.Cast,o.Target));
            if(d.Signals!=null) foreach(var e in d.Signals) Add("signal",(e.Kind,e.Code,e.Source));
        }
        Add("guard", r.GuardStatus);
        Add("water", r.WaterStatus);
        Add("encounter", r.EncounterCode);
        if (r.SceneTrace is { } trace && !trace.EndsWith(" | ")) Add("events",trace.Split(" | ").Last());
        Add("nav.availability", r.NativeNavigationAvailability);
        Add("nav.change", r.NativeNavigationChange);
        Add("darya.scan", r.DaryaCastScan);
        Add("darya.spread", r.Spread45811Count);
        Add("darya.unexpected", r.Unexpected47089Count);
        Add("darya.note", r.DaryaCastNote);
        Add("sword.will.scan", r.SwordWillScan);
        Add("sword.will.summary", r.SwordWillSummary);
        Add("sword.will.note", r.SwordWillNote);
        Add("sword.will.detail", r.SwordWillDetail);
        Add("sword.nearFar.scan", r.SwordNearFarScan);
        Add("sword.near.inner", r.SwordNearInnerFirstCount);
        Add("sword.near.outer", r.SwordNearOuterFirstCount);
        Add("sword.nearFar.note", r.SwordNearFarNote);
        Add("nav.text", r.NativeNavigationText);
        Add("tethers.summary", r.TetherSummary);
        if (r.TetherEdges == null) Add("tethers.edges", null);
        else foreach (var edge in r.TetherEdges) Add("tethers.edge", NormalizeEdge(edge));

        foreach (var a in r.Players)
        {
            Add("actor.ref", a.Ref);
            Add("actor.slot", a.Slot);
            Add("actor.local", a.Local);
            Add("actor.alive", a.Alive);
            Add("actor.visible", a.Visible);
            Add("actor.castId", a.CastId);
            Add("actor.casting", a.Casting);
            Add("actor.castTotal", a.CastTotalSeconds);
            Add("actor.tetherRead", a.TetherRead);
            if (a.Statuses == null) { Add("actor.statuses", "<unread>"); continue; }
            // 只比较状态 Id/Param 的增减；剩余秒数变化属于连续量。
            var ids = a.Statuses.Select(s => $"{s.Id}:{s.Param}").OrderBy(x => x, StringComparer.Ordinal);
            foreach (var id in ids) Add("actor.status", id);
        }
        if (r.Hints == null) Add("hints", null);
        else foreach (var h in r.Hints.Where(h => h.Kind != nameof(LiveHintKind.None)))
        {
            Add("hint.code", h.Code);
            Add("hint.kind", h.Kind);
            Add("hint.slot", h.MarkedSlot);
        }
        return sb.ToString();
    }

    private static string NormalizeEdge(string edge)
    {
        // Projection edges are "id:source->target:p<progress>"; progress is continuous.
        var marker = edge.LastIndexOf(":p", StringComparison.Ordinal);
        return marker >= 0 ? edge[..marker] : edge;
    }
}
