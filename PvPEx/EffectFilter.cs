using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace PvPEx;

/// <summary>对 ActionEffectHandler.Receive 入参的纯函数过滤逻辑。</summary>
internal static class EffectFilter
{
    [Flags]
    internal enum Flags
    {
        None = 0,
        Knockback = 1,
        DrawIn = 2,
        ZeroDamage = 4,
        /// <summary>仅记录探针日志，不改动动作效果。</summary>
        Probe = 8,
    }

    internal const int MaxTargets = 32;

    internal readonly record struct Result(Flags Removed, int Zeroed)
    {
        public bool Modified => Removed != Flags.None || Zeroed > 0;
    }

    private enum Kind
    {
        None,
        Knockback,
        DrawIn,
        Damage,
    }

    // 与稳如磐石/KnockbackGuard 相同的分类：31 击退，32..36 吸引。
    // 2 = 伤害（实验性归零）。Param4 & 0x80 为内部校验标记，不处理。
    private static Kind Classify(in Effect effect)
    {
        if ((effect.Param4 & 0x80) != 0)
            return Kind.None;

        return effect.Type switch
        {
            2 => Kind.Damage,
            31 => Kind.Knockback,
            32 or 33 or 34 or 35 or 36 => Kind.DrawIn,
            _ => Kind.None,
        };
    }

    /// <summary>
    /// 只修改命中本机玩家的那一组效果，其它目标保持原样；被过滤后的剩余效果按原顺序前移并清空尾部。
    /// 返回前不会修改 input；只有需要改动时才把 input 整体复制到 output。
    /// </summary>
    internal static Result CopyFiltered(uint player, Flags flags, ReadOnlySpan<GameObjectId> ids,
        ReadOnlySpan<TargetEffects> input, Span<TargetEffects> output)
    {
        if (flags == Flags.None || ids.Length != input.Length || output.Length < input.Length ||
            ids.Length is 0 or > MaxTargets)
            return default;

        var removed = Flags.None;
        var zeroed = 0;

        for (var i = 0; i < ids.Length; i++)
        {
            if (ids[i].Id != player)
                continue;

            var src = input[i].Effects;
            var copied = false;
            var kept = 0;

            for (var j = 0; j < src.Length; j++)
            {
                var effect = src[j];
                var kind = Classify(effect);

                if (kind == Kind.Knockback && (flags & Flags.Knockback) != 0)
                {
                    if (!copied) { input.CopyTo(output); copied = true; }
                    removed |= Flags.Knockback;
                    continue;
                }

                if (kind == Kind.DrawIn && (flags & Flags.DrawIn) != 0)
                {
                    if (!copied) { input.CopyTo(output); copied = true; }
                    removed |= Flags.DrawIn;
                    continue;
                }

                if (kind == Kind.Damage && (flags & Flags.ZeroDamage) != 0)
                {
                    if (!copied) { input.CopyTo(output); copied = true; }
                    var zero = effect;
                    zero.Value = 0;
                    output[i].Effects[kept++] = zero;
                    zeroed++;
                    continue;
                }

                if (j != kept)
                {
                    if (!copied) { input.CopyTo(output); copied = true; }
                    output[i].Effects[kept] = effect;
                }

                kept++;
            }

            if (kept < src.Length)
            {
                if (!copied) { input.CopyTo(output); copied = true; }
                output[i].Effects[kept..].Clear();
            }
        }

        return new Result(removed, zeroed);
    }
}
