using System.Collections.Concurrent;
using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;

namespace EventRoster;

internal sealed unsafe class PartyEffects : IDisposable
{
    private readonly Hook<Delegates.Receive>? hook;
    private sealed record Hit(uint Caster, uint Action, uint Sequence, long At, List<uint> Targets, Evidence Kind);
    private sealed record SprintHit(uint Caster, uint Sequence, long At);
    private volatile ConcurrentQueue<Hit>? queue;
    private volatile ConcurrentQueue<SprintHit>? sprintQueue;
    internal bool Available => hook?.IsEnabled == true;

    internal PartyEffects(IGameInteropProvider provider, IPluginLog log)
    {
        try
        {
            var address = (nint)MemberFunctionPointers.Receive;
            if (address == 0) throw new InvalidOperationException();
            hook = provider.HookFromAddress<Delegates.Receive>(address, Receive);
            hook.Enable();
        }
        catch (Exception ex)
        {
            hook?.Dispose();
            hook = null;
            log.Error(ex, "群疗与增益识别不可用");
        }
    }

    internal void Pause() { queue = null; sprintQueue = null; }

    internal void Collect(Roster roster, Dictionary<uint,string> names)
    {
        var pending = queue ??= new();
        while (pending.TryDequeue(out var hit))
            if (names.TryGetValue(hit.Caster, out var caster))
                roster.ObserveCast(caster, hit.Action, hit.Sequence, hit.At,
                    hit.Targets.Where(names.ContainsKey).Select(id => names[id]), hit.Kind);
        var sprintPending = sprintQueue ??= new();
        while (sprintPending.TryDequeue(out var hit))
            if (names.TryGetValue(hit.Caster, out var caster))
                roster.ObserveSprint(caster, hit.Sequence, hit.At);
    }

    private void Receive(uint actor, Character* caster, Vector3* pos, Header* header,
        TargetEffects* effects, GameObjectId* targets)
    {
        var original = hook!.OriginalDisposeSafe;
        try
        {
            var sprintPending = sprintQueue;
            if (sprintPending != null && caster != null && caster->ObjectKind == ObjectKind.Pc &&
                header != null && header->ActionType == 1 && header->ActionId == Roster.SprintAction &&
                targets != null && effects != null && header->NumTargets is > 0 and <= 32 &&
                sprintPending.Count < 512 && HasSprintEffect(actor, header->NumTargets, targets, effects))
                sprintPending.Enqueue(new(actor, header->GlobalSequence, Environment.TickCount64));
            var pending = queue;
            if (pending != null && caster != null && caster->ObjectKind == ObjectKind.Pc &&
                header != null && header->ActionType == 1 &&
                (Roster.IsPartyHeal(header->ActionId) || Roster.PartyStatus(header->ActionId) != 0) &&
                targets != null && effects != null && header->NumTargets is > 0 and <= 32)
            {
                if (pending.Count >= 512) return;
                var hits = new List<uint>(header->NumTargets);
                var combined = Evidence.None;
                for (int i = 0; i < header->NumTargets; i++)
                {
                    var target = (uint)targets[i].Id;
                    if (target == actor || target is 0 or 0xE0000000) continue;
                    var kind = Evidence.None;
                    foreach (var effect in effects[i].Effects)
                        kind |= Roster.Classify(header->ActionId, effect.Type, effect.Param4, effect.Value);
                    if (kind == Evidence.None) continue;
                    hits.Add(target);
                    combined |= kind;
                }
                if (hits.Count > 0)
                    pending.Enqueue(new(actor, header->ActionId, header->GlobalSequence,
                        Environment.TickCount64, hits, combined));
            }
        }
        catch (Exception) { Pause(); }
        finally { original(actor, caster, pos, header, effects, targets); }
    }

    private static bool HasSprintEffect(uint actor, byte numTargets, GameObjectId* targets, TargetEffects* effects)
    {
        for (int i = 0; i < numTargets; i++)
        {
            if ((uint)targets[i].Id != actor) continue;
            foreach (var effect in effects[i].Effects)
                if (Roster.IsSprintEffect(effect.Type, effect.Value))
                    return true;
        }
        return false;
    }

    public void Dispose()
    {
        Pause();
        hook?.Dispose();
    }
}

