using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;

namespace KnockbackGuard;

[Flags]
internal enum Protection { None = 0, Knockback = 1, DrawIn = 2, Both = Knockback | DrawIn }

internal static class MovementFilter
{
    internal const int MaxTargets = 32;

    internal static Protection Active(Protection selected, bool enabled, bool loggedIn, bool pvp,
        long now, long resumeAt) =>
        enabled && loggedIn && !pvp && now >= resumeAt ? selected : Protection.None;

    // Players' own movement and other players' actions (including Rescue) pass through.
    internal static bool Applies(uint player, uint caster, ObjectKind kind, int count) =>
        player is not (0 or 0xE0000000) && caster != player &&
        kind is not (ObjectKind.Pc or ObjectKind.None) && count is > 0 and <= MaxTargets;

    // See BossMod's ActionEffectType and AtSource. Never remove effects on the caster.
    private static Protection Classify(Effect effect) => (effect.Param4 & 0x80) != 0
        ? Protection.None
        : effect.Type switch
        {
            31 => Protection.Knockback,
            32 or 33 or 34 or 35 or 36 => Protection.DrawIn,
            _ => Protection.None
        };

    // Only the changed copy goes to the synchronous handler. Preserve every other
    // target and pack retained effects in order in case a reader stops at type 0.
    internal static Protection CopyFiltered(uint player, Protection selected, ReadOnlySpan<GameObjectId> ids,
        ReadOnlySpan<TargetEffects> input, Span<TargetEffects> output)
    {
        if (ids.Length != input.Length || output.Length < input.Length ||
            ids.Length is 0 or > MaxTargets || selected == Protection.None) return Protection.None;

        var removed = Protection.None;
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i].Id != player) continue;
            var effects = input[i].Effects;
            int kept = 0;
            for (int j = 0; j < effects.Length; j++)
            {
                var block = Classify(effects[j]) & selected;
                if (block != Protection.None)
                {
                    if (removed == Protection.None) input.CopyTo(output);
                    removed |= block;
                    continue;
                }
                if (j != kept) output[i].Effects[kept] = effects[j];
                kept++;
            }
            if (kept < effects.Length) output[i].Effects[kept..].Clear();
        }
        return removed;
    }
}
