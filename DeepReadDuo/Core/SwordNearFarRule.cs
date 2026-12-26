namespace DeepReadDuo.Core;

/// <summary>B3 近/远两拍中的当前拍。两剑首拍结算后仍在同一轮的第二拍，不等待下一次 475xx 读条。</summary>
public enum SwordNearFarBeat { First, Second }
public enum SwordAssistantBand { Outer, Inner }
public enum SwordPairRelation { Separate, Stacked }

/// <summary>
/// 47562–47565 的纯数值约束：内/外只相对施法助手半径 8；一剑两人相距 &gt;5，二剑相距 ≤5。
/// Near 首拍在外、次拍在内；Far 首拍在内、次拍在外。两剑第二拍不是“重新读条”，更不是沿用旧读条。
/// 本类型不使用中文文案作输入，不输出执行许可。
/// </summary>
public sealed record SwordNearFarRule(
    uint CastId, DuoSlot? MarkedSlot, bool Near, bool TwoSwords, SwordNearFarBeat Beat,
    SwordAssistantBand RequiredBand, SwordPairRelation Relation,
    float AssistantRadius = 8f, float TargetCircleRadius = 5f)
{
    public static bool TryCreate(uint castId, DuoSlot? target, SwordNearFarBeat beat, out SwordNearFarRule? rule, out string error)
    {
        rule = null;
        error = "";
        if (beat is not (SwordNearFarBeat.First or SwordNearFarBeat.Second))
        {
            error = "拍类型未知：只允许首拍或同一轮第二拍";
            return false;
        }
        if (castId is not (47562 or 47563 or 47564 or 47565))
        {
            error = "未知读条：不是 B3 起手读条 47562–47565";
            return false;
        }
        var two = castId is 47564 or 47565;
        if (!two && target is not (DuoSlot.One or DuoSlot.Two))
        {
            error = "一剑缺少目标：必须在读取到真实点名者后才能判断分散职责";
            return false;
        }
        var near = castId is 47562 or 47564;
        var firstBand = near ? SwordAssistantBand.Outer : SwordAssistantBand.Inner;
        var band = beat == SwordNearFarBeat.First ? firstBand : firstBand == SwordAssistantBand.Outer ? SwordAssistantBand.Inner : SwordAssistantBand.Outer;
        rule = new SwordNearFarRule(castId, two ? null : target, near, two, beat, band,
            two ? SwordPairRelation.Stacked : SwordPairRelation.Separate);
        return true;
    }

    public string Stage => $"{(TwoSwords ? "Two" : "One")}:{(Near ? "Near" : "Far")}:{Beat}:{RequiredBand}";
}

public sealed record SwordNearFarRole(
    DuoSlot Slot, bool InRequiredAssistantBand, bool RelationSatisfied, bool Satisfied,
    float AssistantDistance, float PartnerDistance, string Action, string Detail);

public sealed record SwordNearFarEvaluation(
    SwordNearFarRule Rule, bool Valid, string Reason, SwordNearFarRole One, SwordNearFarRole Two);

public static class SwordNearFarEvaluator
{
    public static SwordNearFarEvaluation Assess(SwordNearFarRule rule, Planar assistant, Planar one, Planar two)
    {
        if (!float.IsFinite(assistant.X) || !float.IsFinite(assistant.Z) || !float.IsFinite(one.X) || !float.IsFinite(one.Z) ||
            !float.IsFinite(two.X) || !float.IsFinite(two.Z))
            return Invalid(rule, "位置含非有限值，拒绝几何断言");
        var d1 = one.DistanceTo(assistant);
        var d2 = two.DistanceTo(assistant);
        var within = rule.AssistantRadius + 0.001f;
        var oneIn = d1 <= within;
        var twoIn = d2 <= within;
        var pair = one.DistanceTo(two);
        // 两剑须同吃点名圈，间距 ≤5；一剑只有被点者吃圈，另一人必须 >5。等于 5 按圈内处理。
        var relation = rule.Relation == SwordPairRelation.Stacked
            ? pair <= rule.TargetCircleRadius + 0.001f
            : pair > rule.TargetCircleRadius + 0.001f;
        bool BandOk(bool inside) => rule.RequiredBand == SwordAssistantBand.Inner ? inside : !inside;
        var oneOk = BandOk(oneIn) && relation;
        var twoOk = BandOk(twoIn) && relation;
        var bandZh = rule.RequiredBand == SwordAssistantBand.Inner ? "内（助手半径 8 以内）" : "外（助手半径 8 以外）";
        var relationZh = rule.Relation == SwordPairRelation.Stacked ? "两人间距 ≤5，同吃点名圈" : "两人间距 >5，仅被点者吃点名圈";
        var detail = $"475xx={rule.CastId}，{(rule.Near ? "近" : "远")}/{(rule.TwoSwords ? "两剑" : "一剑")}，{(rule.Beat == SwordNearFarBeat.First ? "首拍" : "首拍结算后的第二拍")}：两人当前都须在助手半径 8 {bandZh}；{relationZh}。";
        var targetSlot = rule.MarkedSlot;
        string Action(DuoSlot slot)
        {
            var who = rule.TwoSwords ? "两剑·共同" : targetSlot == slot ? "一剑·被点者独吃" : "一剑·未被点";
            return $"B3 {rule.Stage} {who}：去助手半径 8 {bandZh}，{relationZh}";
        }
        var oneRole = new SwordNearFarRole(DuoSlot.One, BandOk(oneIn), relation, oneOk, d1, pair, Action(DuoSlot.One), detail);
        var twoRole = new SwordNearFarRole(DuoSlot.Two, BandOk(twoIn), relation, twoOk, d2, pair, Action(DuoSlot.Two), detail);
        var valid = oneOk && twoOk;
        var reason = valid ? "当前数值满足本拍" : $"当前不满足：一号{(oneOk ? "符合" : "不符合")}，二号{(twoOk ? "符合" : "不符合")}；不得把危险区当作已通过";
        return new SwordNearFarEvaluation(rule, valid, reason, oneRole, twoRole);
    }

    private static SwordNearFarEvaluation Invalid(SwordNearFarRule rule, string reason)
    {
        var role = new SwordNearFarRole(DuoSlot.One, false, false, false, float.NaN, float.NaN, "保持原生避险", reason);
        return new SwordNearFarEvaluation(rule, false, reason, role, role with { Slot = DuoSlot.Two });
    }
}
