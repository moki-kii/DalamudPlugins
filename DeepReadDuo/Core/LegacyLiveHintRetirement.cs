namespace DeepReadDuo.Core;

/// <summary>
/// P0 展示层安全闸：B3 近远、A7 强制行进与 C3 暗线的旧实时提示基于不完整输入给出行动文案。
/// 在新版规则尚未接入实时数据前，统一降级为 Blocked；只影响实时提示列表，不改动离线教学/规则对象。
/// </summary>
public static class LegacyLiveHintRetirement
{
    public static readonly IReadOnlyList<string> RetiredCodes = new[]
    {
        SwordNearFarLiveHintEvaluator.Code,
        SwordNearFarRangeHintEvaluator.Code,
        DaryaLiveHintEvaluator.AlluringOrderCode,
        "C3-dark-resistance",
        "C3-dark-tether",
    };

    public static bool IsRetired(string? code) => code != null && RetiredCodes.Contains(code, StringComparer.Ordinal);

    public static LiveHint Apply(LiveHint hint)
    {
        if (hint.Kind != LiveHintKind.Action || !IsRetired(hint.Code)) return hint;
        var (what, native) = hint.Code switch
        {
            "B3-near-far-cast-live" or "B3-heavens-confluence-live" =>
                ("剑士 B3 近/远两拍", "首领近远读条、点名圈、内外圈危险区与真实结算"),
            "A7-alluring-order-facing" =>
                ("海女 A7 强制行进面向", "真实状态、原生安全区与落点"),
            _ =>
                ("帕里 C3 暗线换手", "暗线端点、半场、3619 状态及 BossMod 原生提示"),
        };
        return new(hint.Code, LiveHintKind.Blocked,
            $"旧版{what}实时提示已停用，本帧不给出行动指示",
            $"旧版实时提示仅依据{what}的部分读数（例如读条编号/固定槽位、状态或单一线端）就可能给出站位、面向或接刀建议，不能证明这些动作在当前帧安全或职责正确；新版规则尚未接入完整的实时输入。请忽略旧提示，以{native}为准，不要据旧提示转向、贴靠、换线或抢线。");
    }
}
