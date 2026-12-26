using System.Numerics;

namespace DeepReadDuo.Core;

public enum DuoSlot
{
    Unassigned = 0,
    One = 1,
    Two = 2,
    [Obsolete("旧主机/客户端角色不再用于分工；读入时清除。")]
    Silent = 99,
}

public enum BossKey { Darya, LoneSwordmaster, PariOfPlenty }

public static class DuoSlots
{
    public static DuoSlot Other(this DuoSlot slot) => slot switch
    {
        DuoSlot.One => DuoSlot.Two,
        DuoSlot.Two => DuoSlot.One,
        _ => DuoSlot.Unassigned,
    };
    public static string Label(this DuoSlot slot) => slot switch
    {
        DuoSlot.One => "一号位",
        DuoSlot.Two => "二号位",
        _ => "未选位",
    };
}

public sealed record BossProfile(
    BossKey Key, string DisplayName, string ModuleType, uint Oid, uint NameId,
    Vector2 Center, float HalfExtent = 20f);

public static class BossCatalog
{
    public const uint AdvancedGroupId = 1084;
    public const uint CriterionGroupId = 1079;
    public const string AdvancedGroupType = "CFC";
    public const string StrategyVersion = "duo-fixed-1.0";

    public static readonly BossProfile Darya = new(
        BossKey.Darya, "海女 Darya", "BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad012DaryaTheSeamaid.Ad012DaryaTheSeamaid",
        (uint)Encounters.Sea.OID.DaryaTheSeaMaid, 14291, new Vector2(375, 530));
    public static readonly BossProfile Swordmaster = new(
        BossKey.LoneSwordmaster, "剑士 Lone Swordmaster", "BossMod.Dawntrail.Advanced.Ad01MerchantsTale.Ad013LoneSwordmaster.Ad013LoneSwordmaster",
        (uint)Encounters.Sword.OID.LoneSwordmaster, 14323, new Vector2(170, -815));
    public static readonly BossProfile Pari = new(
        BossKey.PariOfPlenty, "帕里 Pari of Plenty", "BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad011PariofPlenty.PariOfPlenty",
        (uint)Encounters.Pari.OID.PariOfPlenty, 14274, new Vector2(-760, -805));
    public static readonly IReadOnlyList<BossProfile> All = new[] { Darya, Swordmaster, Pari };
}

public sealed record BossEvidence(
    bool? ModuleActive, string? ModuleType, bool PrimaryActorAvailable,
    uint PrimaryOid, uint PrimaryNameId = 0, uint? GroupId = null, string? GroupType = null,
    ulong? PrimaryInstanceId = null, ulong? ExpectedInstanceId = null);

public sealed record BossMatch(bool Matched, BossProfile? Profile, string Reason)
{
    public static BossMatch Fail(string why) => new(false, null, why);
}

public static class BossRecognizer
{
    public static BossMatch Match(BossEvidence evidence)
    {
        if (evidence.ModuleActive != true) return BossMatch.Fail("BossMod 没有活动的深读模块（空闲、过场或读取失败）");
        if (string.IsNullOrEmpty(evidence.ModuleType)) return BossMatch.Fail("未读到模块全名");
        if (evidence.GroupId is { } gid && gid != BossCatalog.AdvancedGroupId)
            return BossMatch.Fail(gid == BossCatalog.CriterionGroupId ? "拒绝异闻组 1079" : $"拒绝未知分组 {gid}");
        if (!string.IsNullOrEmpty(evidence.GroupType) && !string.Equals(evidence.GroupType, BossCatalog.AdvancedGroupType, StringComparison.Ordinal))
            return BossMatch.Fail("不是 CFC 深读分组");
        // Ordinal：不允许错误大小写或用后缀模糊匹配冒充。
        var p = BossCatalog.All.FirstOrDefault(x => string.Equals(x.ModuleType, evidence.ModuleType, StringComparison.Ordinal));
        if (p == null) return BossMatch.Fail("模块全名不是深读商客奇谭的三个首领模块之一");
        if (!evidence.PrimaryActorAvailable) return BossMatch.Fail("缺少当前首领实例");
        if (evidence.PrimaryOid != p.Oid) return BossMatch.Fail($"首领 OID 不匹配：模块 {p.Key}，对象 0x{evidence.PrimaryOid:X}");
        if (evidence.PrimaryNameId != 0 && evidence.PrimaryNameId != p.NameId) return BossMatch.Fail("首领 NameID 不匹配");
        if (evidence.PrimaryInstanceId is { } iid && iid == 0) return BossMatch.Fail("首领实例无效");
        if (evidence.ExpectedInstanceId is { } expected && evidence.PrimaryInstanceId is { } actual && expected != actual)
            return BossMatch.Fail("首领实例已替换");
        return new BossMatch(true, p, $"已识别 {p.DisplayName} / {p.Oid:X} / 策略 {BossCatalog.StrategyVersion}");
    }
}

public sealed record PartyMember(ulong ContentId, ulong GameObjectId, bool IsLocal, bool IsAlive, bool IsVisible);

public sealed record PartyResolution(
    bool Valid, bool Ready, DuoSlot? LocalSlot, DuoSlot? PartnerSlot, PartyMember? Partner, string Reason);

/// <summary>游戏原始队伍槽位：空槽保留为 null，不能用“非空队员数=2”掩盖第三人。</summary>
public sealed record PartyRosterReading(
    int RawSlotCount, IReadOnlyList<PartyMember?> Slots, bool Complete, string Error = "");

public static class PartyResolver
{
    public static PartyResolution ResolveRaw(ulong localContentId, PartyRosterReading? raw, DuoSlot preference)
    {
        if (raw == null) return new(false, false, null, null, null, "队伍原始列表不可用");
        if (!raw.Complete || raw.Error.Length > 0 || raw.RawSlotCount != raw.Slots.Count)
            return new(false, false, null, null, null, "队伍原始列表读取不完整：" + raw.Error);
        if (raw.RawSlotCount != 2)
            return new(false, false, null, null, null, $"原始队伍必须恰为 2 个槽位（当前 {raw.RawSlotCount}）；空槽/离线第三人不算双人队");
        var members = new List<PartyMember>(2);
        for (var i = 0; i < raw.Slots.Count; i++)
        {
            var m = raw.Slots[i];
            if (m == null) return new(false, false, null, null, null, $"原始队伍 2 个槽位中有空槽（槽位 {i + 1}）；拒绝双人解");
            members.Add(m);
        }
        return Resolve(localContentId, members, preference);
    }

    /// <summary>先验证真正参加副本的人数=2且身份唯一，再谈存活/可见及位置。</summary>
    public static PartyResolution Resolve(ulong localContentId, IReadOnlyList<PartyMember>? roster, DuoSlot preference)
    {
        if (roster == null || roster.Count != 2)
            return new(false, false, null, null, null, $"参加副本的玩家必须恰为 2 人（当前 {roster?.Count ?? 0}）；满队减员不算双人队");
        if (localContentId == 0) return new(false, false, null, null, null, "本机 ContentId 不可用");
        var locals = roster.Where(x => x.IsLocal).ToList();
        if (locals.Count != 1 || locals[0].ContentId != localContentId)
            return new(false, false, null, null, null, "队伍中的本机身份异常");
        if (roster.Select(x => x.ContentId).Distinct().Count() != 2 || roster.Any(x => x.ContentId == 0) ||
            roster.Select(x => x.GameObjectId).Distinct().Count() != 2 || roster.Any(x => x.GameObjectId == 0))
            return new(false, false, null, null, null, "两名队员身份或当前对象不唯一");
        var partner = roster.Single(x => !x.IsLocal);
        if (partner.ContentId == localContentId || partner.GameObjectId == locals[0].GameObjectId)
            return new(false, false, null, null, null, "搭档与本机身份重复");
        if (preference is not (DuoSlot.One or DuoSlot.Two))
            return new(true, false, null, null, partner, "队伍有效；请先选择本人是一号位还是二号位");
        if (!locals[0].IsAlive || !partner.IsAlive)
            return new(true, false, preference, preference.Other(), partner, "有一名队员倒地：暂停，不切换搭档或启用单人解法");
        if (!locals[0].IsVisible || !partner.IsVisible)
            return new(true, false, preference, preference.Other(), partner, "有一名队员当前不可见：撤销建议，等待重新确认");
        return new(true, true, preference, preference.Other(), partner,
            $"{preference.Label()} 是本机偏好；另一人由本机推定为{preference.Other().Label()}，未收到对方确认");
    }
}
