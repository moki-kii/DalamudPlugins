using System.Text.RegularExpressions;
using DeepReadDuo.Core;

internal static class B4EchoingHeatTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== B4 剑士引火/延迟十字/八向线/单体强击：真实首领读条只读提示与快照阻断 ==");
        const string code = SwordEchoingHeatLiveHintEvaluator.Code;
        const uint heat = SwordEchoingHeatLiveHintEvaluator.EchoingHeatCast;
        const uint wolf = SwordEchoingHeatLiveHintEvaluator.WolfsCrossingCast;
        const uint eight = SwordEchoingHeatLiveHintEvaluator.EchoingEightCast;
        const uint sting = SwordEchoingHeatLiveHintEvaluator.StingOfTheScorpionCast;
        var sword = BossCatalog.Swordmaster;
        const ulong L = 6101, P = 6202;

        ObservationSnapshot Snap(DuoSlot? slot, uint bossCast = heat, bool targetCasting = true,
            DuoSlot? partnerSlot = null, BossProfile? profile = null, bool matched = true,
            bool partyValid = true, bool ready = true, bool localAlive = true, bool localVisible = true,
            bool partnerAlive = true, bool partnerVisible = true, bool localPresent = true, bool partnerPresent = true,
            ulong localContent = 10, ulong partnerContent = 20, ulong? partnerId = 20, bool includeTarget = true,
            uint? targetBase = null, bool targetAlive = true, bool clearPartnerSlot = false, ulong? castTarget = null,
            Planar? localPos = null, Planar? partnerPos = null, bool partnerFirst = false)
        {
            var b = profile ?? sword;
            var local = new ObservedPlayer(localContent, L, 11, true, localAlive, localVisible, localPos ?? new Planar(1, 0),
                localAlive ? 100U : 0U, 100, 0, false, new List<ObservedStatus>(), null);
            var partner = new ObservedPlayer(partnerContent, P, 22, false, partnerAlive, partnerVisible, partnerPos ?? new Planar(2, 0),
                partnerAlive ? 100U : 0U, 100, 0, false, new List<ObservedStatus>(), null);
            var players = new List<ObservedPlayer>();
            if (partnerFirst) { if (partnerPresent) players.Add(partner); if (localPresent) players.Add(local); }
            else { if (localPresent) players.Add(local); if (partnerPresent) players.Add(partner); }
            var pSlot = clearPartnerSlot ? null : partnerSlot ?? (slot is DuoSlot s ? s.Other() : null);
            var party = new PartyResolution(partyValid, ready, slot, pSlot,
                partnerId is null ? null : new PartyMember(partnerId.Value, P, false, true, true), "synthetic");
            var target = new ObservedTarget(9001, 33, targetBase ?? b.Oid, b.Oid, targetAlive, true,
                new(0, 0), bossCast, targetCasting, 100000, 100000, null, castTarget);
            return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", includeTarget ? target : null, "",
                new BossMatch(matched, b, matched ? "synthetic" : "unmatched"), party, players, "", null, null, null);
        }
        LiveHint Eval(ObservationSnapshot? s) => SwordEchoingHeatLiveHintEvaluator.Evaluate(s);

        // 一、常量与无快照/门禁：不启用时只返回 None，绝不返回行动或阻断。
        check(code == "B4-echoing-heat-live" && heat == 46666 && wolf == 46668 && eight == 46670 && sting == 46646,
            "B4 常量：提示代码唯一，读条为 46666/46668/46670/46646（不含助手 46669/46671/46747/46667）");
        var noSnapshot = Eval(null);
        check(noSnapshot is { Kind: LiveHintKind.None, Code: code, Headline: "暂无实时机制提示", MarkedSlot: null, MeasuredDistance: null } &&
              noSnapshot.Detail.Contains("尚未开始观察"),
            "null 快照：只返回暂无可提示，不推断任何 B4 进度");
        check(Eval(Snap(DuoSlot.One, matched: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, profile: BossCatalog.Pari)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, profile: BossCatalog.Darya)).Kind == LiveHintKind.None,
            "未匹配或非剑士模块（帕里/海女）：即使当前目标读条 46666 也不启用 B4 提示");
        check(Eval(Snap(DuoSlot.One, partyValid: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, ready: false)).Kind == LiveHintKind.None &&
              Eval(Snap(null)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, clearPartnerSlot: true)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, partnerSlot: DuoSlot.One)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, partnerSlot: DuoSlot.Two)).Kind == LiveHintKind.Action,
            "B4 提示需要有效双人队、就绪且两槽位不同；槽位缺失/相同不启用，正常一/二号位可用");
        check(Eval(Snap(DuoSlot.One, includeTarget: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, targetBase: BossCatalog.Pari.Oid)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, targetAlive: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, targetCasting: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, bossCast: 0)).Kind == LiveHintKind.None,
            "当前目标缺失、非已识别剑士首领、首领死亡、未在读条或读条号为 0：一律 None，不沿用旧读条");
        var unrelated = new uint[]
        {
            47562, 47563, 47564, 47565, 46658, 46659, 46660, 46661, 46662, 46663, 46664, 46665,
            46747, 46667, 46669, 46671, 46672, 46673, 46674, 47762, 46675, 46676, 46677, 46678, 46679, 46680,
            46681, 46682, 46683, 46684, 46652,
        };
        check(unrelated.All(id => Eval(Snap(DuoSlot.One, bossCast: id)).Kind == LiveHintKind.None) &&
              unrelated.All(id => Eval(Snap(DuoSlot.Two, bossCast: id)).Kind == LiveHintKind.None),
            "仅 46666/46668/46670/46646 四个首领读条启用：B3 读条、助手圈 46747/46667、助手十字 46669/46671、方向盘、剑墙、后续机制全部不触发 B4");
        check(Eval(Snap(DuoSlot.One, bossCast: 46669, partnerPresent: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, bossCast: 46747, localAlive: false)).Kind == LiveHintKind.None,
            "非 B4 读条即使快照不完整也只返回 None，不误报 B4 阻断");

        // 二、46666 Echoing Heat 起手：只按固定槽位给路线原则，不宣称本轮锁定。
        var heatOne = Eval(Snap(DuoSlot.One, heat));
        var heatTwo = Eval(Snap(DuoSlot.Two, heat));
        check(heatOne is { Kind: LiveHintKind.Action, Code: code, MarkedSlot: null, MeasuredDistance: null } &&
              heatOne.Headline == "剑士 B4 · 46666 引火开始：一号位按默认顺时针路线引，先靠近同一安全边缘",
            "46666 一号位：行动提示，标题给默认顺时针引火路线与同一安全边缘");
        check(heatTwo is { Kind: LiveHintKind.Action, Code: code, MarkedSlot: null, MeasuredDistance: null } &&
              heatTwo.Headline == "剑士 B4 · 46666 引火开始：二号位先预选搭档的同一落点，看到圈锁定才一起离开",
            "46666 二号位：行动提示，标题给预选同一落点与看到圈锁定才一起离开");
        check(heatOne.Headline != heatTwo.Headline && heatOne.Detail == heatTwo.Detail &&
              !heatOne.Headline.Contains("二号位") && !heatTwo.Headline.Contains("一号位按默认顺时针"),
            "46666 两槽位标题按本人固定槽位区分，详情共用同一份机制说明，不把槽位当点名归属");
        check(heatOne.Detail.Contains("本帧真实读到首领读条 46666（Echoing Heat 起手）") &&
              heatOne.Detail.Contains("B4 有三轮引火") && heatOne.Detail.Contains("两人先贴近同一个安全边缘") &&
              heatOne.Detail.Contains("把圈尽量重叠放边") && heatOne.Detail.Contains("给场中留通路") &&
              heatOne.Detail.Contains("一号位按默认顺时针路线引") && heatOne.Detail.Contains("二号位与一号位预选同一落点") &&
              heatOne.Detail.Contains("看到各自圈锁定才一起离开") && heatOne.Detail.Contains("不要持续追对方坐标") &&
              heatOne.Detail.Contains("不要分头领圈") && heatOne.Detail.Contains("具体安全边缘、圈落点与实际锁定时刻以 BossMod 原生绘图和游戏内提示为准"),
            "46666 详情：三轮引火重叠放边留通路、一号顺时针、二号预选同一落点不持续追人，落点时机以原生为准");
        check(heatOne.Detail.Contains("本提示只读当前 46666 首领读条与固定槽位") && heatOne.Detail.Contains("没有读取 46747/46667 的助手圈") &&
              heatOne.Detail.Contains("任何地面圈落点或锁定回执") && heatOne.Detail.Contains("不能确认当前是第几轮、圈已锁定或已结算") &&
              heatOne.Detail.Contains("不提前推断后续 46668/46670/46646"),
            "46666 边界：未读助手圈/地面落点/锁定回执，不确认轮次、锁定或结算，不提前推断后续读条");
        check(heatOne.Detail.Contains("不读取或推断图标归属") && heatOne.Detail.Contains("不输出世界坐标") &&
              heatOne.Detail.Contains("不转向、不移动、不写 BossMod、不派发动作") && !heatOne.Detail.Contains("你被点"),
            "46666 边界：不认图标归属、不输出坐标、不转向不移动不写 BossMod 不派发，不宣称任何人被点");

        // 三、46668 Wolf's Crossing：第三轮引火同期的延迟十字，只有原则性避险，不读助手十字。
        var wolfOne = Eval(Snap(DuoSlot.One, wolf));
        var wolfTwo = Eval(Snap(DuoSlot.Two, wolf));
        check(wolfOne is { Kind: LiveHintKind.Action, Code: code, MarkedSlot: null, MeasuredDistance: null } &&
              wolfOne.Headline == "剑士 B4 · 46668 延迟十字：第三轮引火同期还有十字，别把圈结束当危险结束",
            "46668 一号位：行动提示，标题指出第三轮引火同期的延迟十字与圈结束不等于危险结束");
        check(wolfOne == wolfTwo && wolfOne.Detail == wolfTwo.Detail,
            "46668 两槽位同为原则上提示，不因槽位不同而臆造不同站位");
        check(wolfOne.Detail.Contains("本帧真实读到首领读条 46668（Wolf's Crossing）") && wolfOne.Detail.Contains("按离线机制计划") &&
              wolfOne.Detail.Contains("B4 第三轮引火同期会出现 46668/46669 延迟十字") && wolfOne.Detail.Contains("脚下圈和延迟十字是两套危险") &&
              wolfOne.Detail.Contains("不能把圈刚炸完当成危险已结束") && wolfOne.Detail.Contains("不能只沿引火路线或固定方向躲") &&
              wolfOne.Detail.Contains("先离开爆点") && wolfOne.Detail.Contains("继续按 BossMod 原生范围绘图避开实际出现的十字并选安全位置"),
            "46668 详情：第三轮引火同期还有延迟十字，两套危险都需避让，先离开爆点并按原生范围绘图选安全位置");
        check(wolfOne.Detail.Contains("本条只读当前 46668 首领读条") && wolfOne.Detail.Contains("不读取 46669 助手十字的位置、数量、范围、激活、命中或延迟时刻") &&
              wolfOne.Detail.Contains("不推断当前实际是第几轮") && wolfOne.Detail.Contains("不推断当前实际是第几轮、该走哪条路线或哪一格安全") &&
              wolfOne.Detail.Contains("也不宣布引火已结算") && wolfOne.Detail.Contains("实际十字落点、范围与移动时机以 BossMod 原生绘图及真实结算为准") &&
              wolfOne.Detail.Contains("不读取或推断图标归属") && wolfOne.Detail.Contains("不输出世界坐标") && wolfOne.Detail.Contains("不写 BossMod、不派发动作"),
            "46668 边界：只读 46668 首领读条，不读 46669 助手十字的位置/数量/范围/激活/命中/延迟，不推断轮次、路线、安全格或已结算，不指定坐标");

        // 四、46670 Echoing Eight：最后一组脚下圈关联八向线，离开爆点后按实际十字并集选缝，再准备 B3。
        var eightOne = Eval(Snap(DuoSlot.One, eight));
        var eightTwo = Eval(Snap(DuoSlot.Two, eight));
        check(eightOne is { Kind: LiveHintKind.Action, Code: code, MarkedSlot: null, MeasuredDistance: null } &&
              eightOne.Headline == "剑士 B4 · 46670 八向线起手：最后这组脚下圈离开爆点后，按实际十字并集选缝，再准备 B3",
            "46670 一号位：行动提示，标题指出八向线起手、离开爆点、按实际十字并集选缝并准备 B3");
        check(eightOne == eightTwo && eightOne.Detail == eightTwo.Detail,
            "46670 两槽位提示一致：一起离开爆点、共同选缝，不按槽位硬分方向");
        check(eightOne.Detail.Contains("本帧真实读到首领读条 46670（Echoing Eight 起手）") && eightOne.Detail.Contains("脚下圈会关联随后八向线的起点") &&
              eightOne.Detail.Contains("脚下圈爆完不等于危险结束") && eightOne.Detail.Contains("两人要一起离开刚站过的爆点") &&
              eightOne.Detail.Contains("按所有实际出现的十字危险区的并集选两人共同可行的一条缝") && eightOne.Detail.Contains("准备剑士 B3 的近/远与一剑/两剑") &&
              eightOne.Detail.Contains("不要把这组十字误当作 B3 起手"),
            "46670 详情：脚下圈关联八向线起点，爆完不等于结束，两人一起离开爆点并按所有实际十字并集选共同缝，之后再准备 B3 剑数/远近");
        check(eightOne.Detail.Contains("本条只读当前 46670 首领读条") && eightOne.Detail.Contains("不读取 46671 助手十字的位置、数量、激活、命中或剩余时间") &&
              eightOne.Detail.Contains("不推断地面圈何时锁定或已结算") && eightOne.Detail.Contains("不指定往哪个方向、走哪条缝或何时移动") &&
              eightOne.Detail.Contains("实际十字并集、共同安全缝与时机以 BossMod 原生绘图及真实结算为准") &&
              eightOne.Detail.Contains("不读取或推断图标归属") && eightOne.Detail.Contains("不输出世界坐标") && eightOne.Detail.Contains("不移动、不写 BossMod、不派发动作"),
            "46670 边界：只读 46670 首领读条，不读 46671 助手十字位置/数量/激活/命中/剩余时间，不推断锁定/结算/安全缝/方向/时机，不宣布已可行动");

        // 五、46646 Sting of the Scorpion：单体重击，实际被点者自行减伤，另一人不为分摊靠近；插件不认点名。
        var stingOne = Eval(Snap(DuoSlot.One, sting));
        var stingTwo = Eval(Snap(DuoSlot.Two, sting));
        check(stingOne is { Kind: LiveHintKind.Action, Code: code, MarkedSlot: null, MeasuredDistance: null } &&
              stingOne.Headline == "剑士 B4 · 46646 单体强击：只由实际被点者按原生提示减伤，另一人不要为了分摊靠近",
            "46646 一号位：行动提示，标题指出单体重击只由实际被点者减伤，另一人不要为分摊靠近");
        check(stingOne == stingTwo && stingOne.Detail == stingTwo.Detail,
            "46646 两槽位提示一致：不因固定槽位推断谁被单体点名");
        check(stingOne.Detail.Contains("本帧真实读到首领读条 46646（Sting of the Scorpion）") && stingOne.Detail.Contains("这是单体重击") &&
              stingOne.Detail.Contains("只有实际被点者按自身职业技能与原生减伤提示处理") && stingOne.Detail.Contains("另一人不需要、也不应为了分摊而靠近被点者") &&
              stingOne.Detail.Contains("插件不从本读条推断谁被点名") && stingOne.Detail.Contains("不读取施法目标") &&
              stingOne.Detail.Contains("不指定集合、站位或减伤时机") && stingOne.Detail.Contains("两人仍先按 BossMod 原生范围提示完成必要避险") &&
              stingOne.Detail.Contains("实际点名归属与减伤以游戏内提示及 BossMod 为准") && stingOne.Detail.Contains("本提示不代表任何减伤已开启、伤害已结算或安全"),
            "46646 详情：单体重击由实际被点者按职业技能与原生提示减伤，另一人不必也不应为分摊靠近；仍需先按原生范围避险；不指定集合/站位/时机或减伤状态");
        var stingCastLocal = Eval(Snap(DuoSlot.One, sting, castTarget: L));
        var stingCastPartner = Eval(Snap(DuoSlot.One, sting, castTarget: P));
        var stingCastZero = Eval(Snap(DuoSlot.One, sting, castTarget: 0));
        var stingCastNone = Eval(Snap(DuoSlot.One, sting, castTarget: null));
        check(stingCastLocal == stingCastPartner && stingCastPartner == stingCastZero && stingCastZero == stingCastNone &&
              stingCastLocal.MarkedSlot == null && stingCastLocal.MeasuredDistance == null && stingCastLocal.Kind == LiveHintKind.Action &&
              !stingCastLocal.Detail.Contains("你被点") && !stingCastLocal.Headline.Contains("一号位被点") && !stingCastLocal.Headline.Contains("二号位被点"),
            "46646 即使快照里施法目标指向本地/搭档/空/未读，提示文本与 MarkedSlot 完全不变：不推断、不标注谁被点");
        check(stingCastLocal.Detail.Contains("不读取或推断图标归属") && stingCastLocal.Detail.Contains("不输出世界坐标") &&
              stingCastLocal.Detail.Contains("不转向、不移动、不写 BossMod、不派发动作"),
            "46646 边界：不读取或推断图标归属、不输出坐标、不转向不移动不写 BossMod 不派发");

        // 六、四个读条的通用输出边界：无坐标、无实测距离、无倒计时数字、无槽位/位置依赖。
        var allHints = new List<LiveHint>();
        foreach (var cast in new[] { heat, wolf, eight, sting })
            foreach (var slot in new[] { DuoSlot.One, DuoSlot.Two })
                allHints.Add(Eval(Snap(slot, cast)));
        var coordLike = new Regex(@"[（(]\s*-?\d+(\.\d+)?\s*[,，]\s*-?\d+(\.\d+)?\s*[)）]");
        check(allHints.Count == 8 && allHints.All(h => h.Kind == LiveHintKind.Action && h.Code == code && h.MarkedSlot == null && h.MeasuredDistance == null),
            "四个读条 × 两个槽位全部为 Action，Code 唯一；MarkedSlot 与 MeasuredDistance 永远为空，不捏造橙标归属或实测距离");
        check(allHints.All(h => !coordLike.IsMatch(h.Headline + h.Detail)) && allHints.All(h => !h.Headline.Contains("秒") && !h.Detail.Contains("秒")),
            "所有 B4 提示文本不含坐标对、不含秒数倒计时：不输出世界坐标、不宣称剩余/结算时间");
        check(allHints.All(h => h.Detail.Contains("不读取或推断图标归属") && h.Detail.Contains("不输出世界坐标") && h.Detail.Contains("不写 BossMod、不派发动作")),
            "所有 B4 提示详情都带统一只读边界：不认图标、不输出坐标、不写 BossMod、不派发动作");
        var movedOne = Eval(Snap(DuoSlot.One, heat, localPos: new Planar(100.5f, -75.25f), partnerPos: new Planar(-88.5f, 42.75f), partnerFirst: true));
        var movedTwo = Eval(Snap(DuoSlot.Two, wolf, localPos: new Planar(-33f, 91f), partnerPos: new Planar(12f, -4f), partnerFirst: true));
        check(movedOne == heatOne && movedTwo == wolfOne,
            "把两人坐标大幅改动并颠倒玩家列表顺序，46666/46668 输出逐字不变：只认固定槽位与身份，不消费位置或列表顺序");
        var reversedOne = Eval(Snap(DuoSlot.One, eight, partnerFirst: true));
        var reversedTwo = Eval(Snap(DuoSlot.Two, sting, partnerFirst: true));
        check(reversedOne == eightOne && reversedTwo == stingOne,
            "玩家列表顺序颠倒时 46670/46646 输出仍逐字不变：按 IsLocal 与 Party.Partner.ContentId 绑定，不按列表下标认人");

        // 七、真实读条下双人快照不完整：Blocked 保守阻断，不给协同站位，也不猜测槽位。
        bool IsBlockedFor(LiveHint h, string problem) =>
            h is { Kind: LiveHintKind.Blocked, Code: code, MarkedSlot: null, MeasuredDistance: null } &&
            h.Headline == "剑士 B4：双人快照不完整，不给出本次读条的协同提示" &&
            h.Detail.Contains("本次识别到剑士首领 B4 相关真实读条，但" + problem) &&
            h.Detail.Contains("不能可靠绑定两名队员与固定槽位，不猜测谁是一号位/二号位，也不沿用旧提示") &&
            h.Detail.Contains("保留 BossMod 原生读条、危险区与安全区绘图；实际站位与减伤以原生绘图和真实结算为准");
        var missingLocal = Eval(Snap(DuoSlot.One, heat, localPresent: false));
        var missingPartner = Eval(Snap(DuoSlot.One, heat, partnerPresent: false));
        var duplicateContent = Eval(Snap(DuoSlot.One, heat, localContent: 20, partnerContent: 20, partnerId: 20));
        var nullPartnerId = Eval(Snap(DuoSlot.One, heat, partnerId: null));
        var zeroPartnerId = Eval(Snap(DuoSlot.One, heat, partnerId: 0));
        check(IsBlockedFor(missingLocal, "搭档快照不完整"), "46666 本地玩家快照缺失：Blocked，标题与详情说明无法绑定固定槽位并保留原生绘图");
        check(IsBlockedFor(missingPartner, "搭档快照不完整"), "46666 搭档玩家快照缺失：Blocked，不把单人读数当双人协同");
        check(IsBlockedFor(duplicateContent, "搭档快照不完整"), "本地与搭档 ContentId 相同：Blocked，不把同一人当两人");
        check(IsBlockedFor(nullPartnerId, "搭档身份为空") && IsBlockedFor(zeroPartnerId, "搭档身份为空"),
            "Party.Partner 为空或 ContentId 为 0：Blocked 且原因明确为搭档身份为空，不猜测谁是一/二号位");
        var deadLocal = Eval(Snap(DuoSlot.One, heat, localAlive: false));
        var hiddenLocal = Eval(Snap(DuoSlot.One, heat, localVisible: false));
        var deadPartner = Eval(Snap(DuoSlot.One, heat, partnerAlive: false));
        var hiddenPartner = Eval(Snap(DuoSlot.Two, heat, partnerVisible: false));
        check(IsBlockedFor(deadLocal, "角色存活/可见前景不完整") && IsBlockedFor(hiddenLocal, "角色存活/可见前景不完整") &&
              IsBlockedFor(deadPartner, "角色存活/可见前景不完整") && IsBlockedFor(hiddenPartner, "角色存活/可见前景不完整"),
            "本地/搭档任一人死亡或不可见：Blocked（两槽位都覆盖），不给本次读条的协同站位");
        check(new[] { heat, wolf, eight, sting }.All(cast => IsBlockedFor(Eval(Snap(DuoSlot.Two, cast, partnerPresent: false)), "搭档快照不完整")) &&
              new[] { heat, wolf, eight, sting }.All(cast => IsBlockedFor(Eval(Snap(DuoSlot.One, cast, localVisible: false)), "角色存活/可见前景不完整")),
            "四个 B4 读条都执行同一快照门禁：搭档缺失与本地不可见分别 Blocked，不因机制不同而放松");
        var blockedWithStingTarget = Eval(Snap(DuoSlot.Two, sting, partnerAlive: false, castTarget: P));
        check(IsBlockedFor(blockedWithStingTarget, "角色存活/可见前景不完整") && blockedWithStingTarget.MarkedSlot == null,
            "46646 阻断时即使施法目标指向搭档，也不输出被点者归属");
        check(Eval(Snap(DuoSlot.One, heat, partnerPresent: false, targetCasting: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, wolf, localPresent: false, targetAlive: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, eight, partnerPresent: false, includeTarget: false)).Kind == LiveHintKind.None,
            "双人快照不完整但当前没有真实 B4 读条（停读/首领死亡/无目标）：返回 None 而非 Blocked，不沿用旧阻断");

        // 八、统一列表接入：LiveHintEvaluator.EvaluateAll 唯一列出 B4，并保留 None 回退。
        var integrated = new bool[8];
        var idx = 0;
        foreach (var cast in new[] { heat, wolf, eight, sting })
            foreach (var slot in new[] { DuoSlot.One, DuoSlot.Two })
            {
                var list = LiveHintEvaluator.EvaluateAll(Snap(slot, cast));
                var expected = Eval(Snap(slot, cast));
                integrated[idx++] = list.Count(h => h.Code == code) == 1 && list.Any(h => h.Code == code && h.Kind == LiveHintKind.Action && h.Headline == expected.Headline && h.Detail == expected.Detail) &&
                    !list.Any(h => h.Code == code && h.Kind == LiveHintKind.Blocked);
            }
        check(integrated.All(x => x), "EvaluateAll 已接入：四个读条 × 两槽位都在统一列表中恰好出现一条 B4 Action，标题详情与直接评估一致，无重复或伪阻断");
        var listCount = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, heat));
        var listNone = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, 46747));
        var listUnmatched = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, heat, matched: false));
        check(listCount.Any(h => h.Code == code) && listCount.All(h => h.Kind != LiveHintKind.None || h.Code == code),
            "B4 读条活跃时统一列表含 B4 提示，不回退成“暂无实时机制提示”");
        check(listNone.Count >= 1 && listNone.All(h => h.Code != code) &&
              listUnmatched.Count == 1 && listUnmatched[0].Kind == LiveHintKind.None && listUnmatched[0].Code != code,
            "助手读条 46747 时不输出 B4 提示且不干扰其他既有提示；剑士未匹配时统一列表只保留原来的单条通用 None 回退");
        var listBlocked = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, eight, partnerVisible: false));
        var listBlockedOther = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, 46747, partnerVisible: false));
        check(listBlocked.Count(h => h.Code == code) == 1 && listBlocked.Any(h => h.Code == code && h.Kind == LiveHintKind.Blocked) &&
              !listBlocked.Any(h => h.Code == code && h.Kind == LiveHintKind.Action) &&
              listBlockedOther.All(h => h.Code != code),
            "B4 读条活跃但搭档不可见时统一列表只列一条 Blocked；非 B4 读条不出现该阻断，不误伤其他机制提示");
    }
}
