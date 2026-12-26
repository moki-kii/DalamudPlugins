namespace DeepReadDuo.Core;

/// <summary>
/// 剑士 B4 的只读机制起手提示。只消费当前目标确认为存活剑士首领时的真实首领读条
/// 46666（Echoing Heat）、46668（Wolf's Crossing）、46670（Echoing Eight）与 46646（Sting of the Scorpion）
/// 及真实双人固定槽位。不扫描助手对象或范围几何，不读取图标、受击、剩余时间、位置或朝向；
/// 不输出坐标，不推断轮次、地面圈归属、安全缝、点名对象或结算时刻，也不写 BossMod、移动或派发动作。
/// </summary>
public static class SwordEchoingHeatLiveHintEvaluator
{
    public const string Code = "B4-echoing-heat-live";
    public const uint EchoingHeatCast = 46666;
    public const uint WolfsCrossingCast = 46668;
    public const uint EchoingEightCast = 46670;
    public const uint StingOfTheScorpionCast = 46646;

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        if (s == null) return None("尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.LoneSwordmaster)
            return None("当前未确认为剑士模块；不启用 B4 读条提示");
        if (!s.Party.Valid || !s.Party.Ready ||
            s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.LocalSlot == s.Party.PartnerSlot)
            return None("真实双人队未就绪或未固定有效槽位；不启用 B4 读条提示");

        var target = s.Target;
        if (target == null || target.BaseId != s.Match.Profile.Oid)
            return None("本帧未读到已识别剑士首领作为当前目标；不推断 B4 开始、结束或已结算");
        if (!target.IsAlive)
            return None("剑士首领当前已死亡；不沿用上一帧的 B4 读条");
        if (!target.IsCasting || !IsB4Cast(target.CastActionId))
            return None("本帧首领没有读到 B4 相关的当前读条 46666/46668/46670/46646；不推断引火、延迟十字、八向线或单体强击的进度");

        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        if (partnerId == 0)
            return WrongPair("搭档身份为空");
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return WrongPair("搭档快照不完整");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return WrongPair("角色存活/可见前景不完整");

        var castId = target.CastActionId;
        var slot = s.Party.LocalSlot!.Value;
        return castId switch
        {
            EchoingHeatCast => EchoingHeat(slot),
            WolfsCrossingCast => WolfsCrossing(),
            EchoingEightCast => EchoingEight(),
            StingOfTheScorpionCast => StingOfTheScorpion(),
            _ => None("未识别 B4 读条；不推断机制进度"),
        };
    }

    private static LiveHint EchoingHeat(DuoSlot slot) =>
        new(Code, LiveHintKind.Action,
            slot == DuoSlot.One
                ? "剑士 B4 · 46666 引火开始：一号位按默认顺时针路线引，先靠近同一安全边缘"
                : "剑士 B4 · 46666 引火开始：二号位先预选搭档的同一落点，看到圈锁定才一起离开",
            "本帧真实读到首领读条 46666（Echoing Heat 起手）。B4 有三轮引火：两人先贴近同一个安全边缘，把圈尽量重叠放边，给场中留通路。一号位按默认顺时针路线引；二号位与一号位预选同一落点、跟同一条路线，看到各自圈锁定才一起离开，不要持续追对方坐标，也不要分头领圈或提前乱跑。"
            + "具体安全边缘、圈落点与实际锁定时刻以 BossMod 原生绘图和游戏内提示为准。"
            + OpeningCaveat);

    private static LiveHint WolfsCrossing() =>
        new(Code, LiveHintKind.Action,
            "剑士 B4 · 46668 延迟十字：第三轮引火同期还有十字，别把圈结束当危险结束",
            "本帧真实读到首领读条 46668（Wolf's Crossing）。按离线机制计划，B4 第三轮引火同期会出现 46668/46669 延迟十字；脚下圈和延迟十字是两套危险，不能把圈刚炸完当成危险已结束，也不能只沿引火路线或固定方向躲。先离开爆点，再继续按 BossMod 原生范围绘图避开实际出现的十字并选安全位置。"
            + GeometryCaveat + "本条只读当前 46668 首领读条，不读取 46669 助手十字的位置、数量、范围、激活、命中或延迟时刻，不推断当前实际是第几轮、该走哪条路线或哪一格安全，也不宣布引火已结算；实际十字落点、范围与移动时机以 BossMod 原生绘图及真实结算为准。");

    private static LiveHint EchoingEight() =>
        new(Code, LiveHintKind.Action,
            "剑士 B4 · 46670 八向线起手：最后这组脚下圈离开爆点后，按实际十字并集选缝，再准备 B3",
            "本帧真实读到首领读条 46670（Echoing Eight 起手）。这组脚下圈会关联随后八向线的起点；脚下圈爆完不等于危险结束，两人要一起离开刚站过的爆点，不要留在原地或分头乱跑。按所有实际出现的十字危险区的并集选两人共同可行的一条缝，处理完再准备剑士 B3 的近/远与一剑/两剑，不要把这组十字误当作 B3 起手。"
            + GeometryCaveat + "本条只读当前 46670 首领读条，不读取 46671 助手十字的位置、数量、激活、命中或剩余时间，不推断地面圈何时锁定或已结算，不指定往哪个方向、走哪条缝或何时移动；实际十字并集、共同安全缝与时机以 BossMod 原生绘图及真实结算为准。");

    private static LiveHint StingOfTheScorpion() =>
        new(Code, LiveHintKind.Action,
            "剑士 B4 · 46646 单体强击：只由实际被点者按原生提示减伤，另一人不要为了分摊靠近",
            "本帧真实读到首领读条 46646（Sting of the Scorpion）。这是单体重击：只有实际被点者按自身职业技能与原生减伤提示处理；另一人不需要、也不应为了分摊而靠近被点者。插件不从本读条推断谁被点名，不读取施法目标，不指定集合、站位或减伤时机。两人仍先按 BossMod 原生范围提示完成必要避险，实际点名归属与减伤以游戏内提示及 BossMod 为准；本提示不代表任何减伤已开启、伤害已结算或安全。"
            + GeometryCaveat);

    private const string OpeningCaveat =
        "本提示只读当前 46666 首领读条与固定槽位，没有读取 46747/46667 的助手圈、任何地面圈落点或锁定回执，不能确认当前是第几轮、圈已锁定或已结算，也不提前推断后续 46668/46670/46646。"
        + GeometryCaveat;

    private const string GeometryCaveat =
        "不读取或推断图标归属，不输出世界坐标，不转向、不移动、不写 BossMod、不派发动作。";

    private static bool IsB4Cast(uint castId) =>
        castId is EchoingHeatCast or WolfsCrossingCast or EchoingEightCast or StingOfTheScorpionCast;

    private static LiveHint WrongPair(string problem) =>
        new(Code, LiveHintKind.Blocked, "剑士 B4：双人快照不完整，不给出本次读条的协同提示",
            $"本次识别到剑士首领 B4 相关真实读条，但{problem}；不能可靠绑定两名队员与固定槽位，不猜测谁是一号位/二号位，也不沿用旧提示。保留 BossMod 原生读条、危险区与安全区绘图；实际站位与减伤以原生绘图和真实结算为准。");

    private static LiveHint None(string detail) => new(Code, LiveHintKind.None, "暂无实时机制提示", detail);
}
