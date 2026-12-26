namespace DeepReadDuo.Core;

/// <summary>一条给本机玩家的战斗 HUD 指令。只展示，不进入 SubmissionGate，也不授权任何游戏动作。</summary>
public sealed record CombatHudLine(string Code, string Text, bool Primary);

/// <summary>
/// 战斗 HUD 投影：只接收 LiveHintKind.Action；Blocked/None 永不进入 HUD，详细解释只留在诊断和 JSONL。
/// 输出是面向本机玩家的短行动句，不重复机制全名、枚举值、半径数字或完整推理。
/// </summary>
public static class CombatHudPolicy
{
    public const int MaxLines = 3;

    public static IReadOnlyList<CombatHudLine> Build(IEnumerable<LiveHint>? hints, DuoSlot? localSlot = null)
    {
        var lines = new List<CombatHudLine>();
        if (hints == null) return lines;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hint in hints)
        {
            if (hint.Kind != LiveHintKind.Action) continue;
            var text = Compact(hint, localSlot);
            if (string.IsNullOrWhiteSpace(text)) continue;
            // 同一句子只显示一次；例如 3619 状态与暗抗风险同时命中时避免重复轰炸。
            text = text.Trim();
            if (!seen.Add(text)) continue;
            lines.Add(new CombatHudLine(hint.Code, text, lines.Count == 0));
            if (lines.Count >= MaxLines) break;
        }
        return lines;
    }

    /// <summary>短句生成器。优先使用评估器给出的 Hud；旧评估器按稳定的 Code/Headline 归类为动作短句。</summary>
    public static string Compact(LiveHint hint, DuoSlot? localSlot = null)
    {
        if (!string.IsNullOrWhiteSpace(hint.Hud)) return hint.Hud!;
        var h = hint.Headline;
        return hint.Code switch
        {
            "C4-curse-status" when h.Contains("双 4615", StringComparison.Ordinal) => "分散站位：离搭档超过 15",
            "C4-curse-status" when h.Contains("唯一 4616", StringComparison.Ordinal) => "同格贴住搭档",
            "C2-charmed-chain" => "拉断锁链：向相反方向拉开",
            "C2-fire-of-victory" when h.Contains("你被", StringComparison.Ordinal) => "你被点名：立刻远离搭档",
            "C2-fire-of-victory" when h.Contains("搭档被", StringComparison.Ordinal) => "离开搭档：别贴过去",
            "C2-fire-of-victory" => "单点远离：别和搭档分摊",
            "A5-swimming-in-the-air-live" => "双分散大圈：别合拢",
            "A4-sea-shackles-tether" when h.Contains("376", StringComparison.Ordinal) => "线距不足：立刻拉开",
            "A4-sea-shackles-tether" => "距离合格：保持拉开",
            "B3-heavens-confluence-live" when h.Contains("46662", StringComparison.Ordinal) => "先待外侧，首炸结束后进内圈",
            "B3-heavens-confluence-live" => "先进内圈，首炸结束后出内圈",
            "B4-echoing-heat-live" when h.Contains("46666", StringComparison.Ordinal) => "引火：先靠同一安全边缘，圈锁定再走",
            "B4-echoing-heat-live" when h.Contains("46668", StringComparison.Ordinal) => "离开爆点 · 躲延迟十字",
            "B4-echoing-heat-live" when h.Contains("46670", StringComparison.Ordinal) => "离开爆点 · 按十字选共同安全缝",
            "B4-echoing-heat-live" when h.Contains("46646", StringComparison.Ordinal) => "单体强击：按原生提示减伤，别分摊",
            _ => Fallback(h),
        };
    }

    private static string Fallback(string headline)
    {
        // 旧 B1/B2 提示的首行已经是结论；只去掉“剑士 B1 · …：”式前缀和技术枚举。
        var text = headline;
        foreach (var prefix in new[] { "剑士 B1 方向盘：", "剑士 B1：", "剑士 B2：", "剑士 B2 · ", "剑士 B3 · ", "剑士 B4 · ", "海女 A4：", "海女 A5：", "C2 单点远离：", "C2 束缚链：", "C3 暗线：", "C3 暗抗下降：" })
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal)) { text = text[prefix.Length..]; break; }
        }
        return text;
    }
}
