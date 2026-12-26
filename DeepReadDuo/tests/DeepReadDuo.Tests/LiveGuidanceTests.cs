using DeepReadDuo.Core;

public static class LiveGuidanceTests
{
    private const ulong L = 111, P = 222, B = 333;
    private static List<ObservedStatus> S(uint id, float remaining = 8f) => new() { new(id, 0, remaining) };
    private static TetherSample T(ushort id, ulong src, ulong dst, byte progress = 0) => new(id, progress, src, dst);
    private static TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);

    private static ObservationSnapshot Snap(BossProfile profile, DuoSlot slot = DuoSlot.One,
        List<ObservedStatus>? localStatuses = null, List<ObservedStatus>? partnerStatuses = null,
        uint targetCast = 0, bool targetCasting = false, ulong? castTarget = null,
        TetherScan? localScan = null, TetherScan? partnerScan = null, TetherScan? bossScan = null,
        SwordNearFarCastObservation? nearFar = null, bool valid = true, bool ready = true, bool matched = true,
        bool localAlive = true, bool localVisible = true, bool partnerAlive = true, bool partnerVisible = true,
        bool includeTarget = true, bool targetAlive = true, bool targetTargetable = true,
        long generation = 7, long frame = 1)
    {
        var local = new ObservedPlayer(10, L, 11, true, localAlive, localVisible, new(1, 0), 100, 100, 0, false,
            localStatuses ?? new List<ObservedStatus>(), localScan);
        var partner = new ObservedPlayer(20, P, 22, false, partnerAlive, partnerVisible, new(2, 0), 100, 100, 0, false,
            partnerStatuses ?? new List<ObservedStatus>(), partnerScan);
        var target = new ObservedTarget(B, 33, profile.Oid, profile.Oid, targetAlive, targetTargetable, new(0, 0),
            targetCast, targetCasting, 100000, 100000, bossScan, castTarget);
        var party = new PartyResolution(valid, ready, slot, ready ? slot.Other() : null,
            new PartyMember(20, P, false, true, true), "synthetic");
        return new ObservationSnapshot(generation, frame, 100, true, profile.ModuleType, "", includeTarget ? target : null, "",
            new BossMatch(matched, profile, matched ? "synthetic" : "unmatched"), party, new[] { local, partner }, "",
            null, null, nearFar);
    }

    public static void Run(Action<bool, string> check)
    {
        for (int i = 0; i < 360; i++)
        {
            var reference = i * MathF.PI / 180;
            var input = WaterLink.Input(new(375,530), new(378,530), reference);
            var east = input.X * MathF.Cos(reference) + input.Y * MathF.Sin(reference);
            check(MathF.Abs(east - 1f) < 0.00001f, "镜头坐标转世界东 " + i);
        }
        var guard = new DisplacementGuard(true, true, true);
        var march = DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(BossCatalog.Darya, localStatuses: S(2162)));
        check(guard.Adapt(march).Hud!.Contains("分开") && !guard.Adapt(march).Hud!.Contains("面向"), "防行军保留脚下圈与分散");
        check(default(DisplacementGuard).Adapt(march) == march && new DisplacementGuard(true,true,false).Adapt(march) == march, "未知或未拦截不假定防行军");
        ObservationSnapshot Link(DuoSlot slot, float x, float other, params ushort[] ids)
        {
            var s = Snap(BossCatalog.Darya, slot, localScan: Scan(ids.Select(id => T(id,L,P)).ToArray()), partnerScan: Scan(), bossScan: Scan());
            return s with { Players = new[] { s.Players[0] with { Position = new(x,530) }, s.Players[1] with { Position = new(other,530) } } };
        }
        const NativeOutputVerdict clear = NativeOutputVerdict.Clear;
        var link = Link(DuoSlot.One,362,378,376);
        check(WaterLink.Step(link,guard,clear) == new Planar(359,530), "历史水线一号已在西边，不交叉");
        check(WaterLink.Step(Link(DuoSlot.Two,378,362,376),guard,clear) == new Planar(381,530), "二号镜像向东");
        foreach (var slot in new[] { DuoSlot.One, DuoSlot.Two })
            check(WaterLink.Step(Link(slot,375,375,376),guard,clear)?.X == (slot == DuoSlot.One ? 378 : 372), "重叠时按编号反向 " + slot);
        foreach (var invalid in new[] { Link(DuoSlot.One,375,370,377), Link(DuoSlot.One,375,370,376,377),
            Link(DuoSlot.One,375,370), Link(DuoSlot.One,393,370,376), Link(DuoSlot.One,float.NaN,370,376),
            link with { ModuleActive=false }, link with { Target=null }, link with { ReadError="error" },
            link with { Players = new[] {link.Players[0] with {IsCasting=true},link.Players[1]} },
            link with { Players = new[] {link.Players[0],link.Players[1] with {IsAlive=false}} },
            link with { Players = new[] {link.Players[0],link.Players[1] with {TetherScan=null}} } })
            check(WaterLink.Step(invalid,guard,clear) == null, "长线、冲突、出界或异常撤销");
        check(WaterLink.Step(link,default,clear) == null && WaterLink.Step(link,guard with {Knockback=false},clear)==null, "击退拦截未确认不动");
        check(WaterLink.Step(link,guard,NativeOutputVerdict.Blocked)==null && WaterLink.Step(link,guard,NativeOutputVerdict.Unknown)==null, "原生优先");

        // 只重放脱敏位置、线向、角色和原生信号。旧日志缺少防击退及地面检测，不能证明真实步行成功。
        if (Environment.GetEnvironmentVariable("DUO_REPLAY") is string folder)
        {
            int shortRows = 0, longRows = 0, proposals = 0;
            foreach (var file in Directory.EnumerateFiles(folder, "observations*.jsonl"))
            foreach (var line in File.ReadLines(file))
            {
                if (!line.Contains("A4-sea-shackles-tether")) continue;
                var r = System.Text.Json.JsonSerializer.Deserialize<ObservationLogRecord>(line)!;
                if (r.TetherEdges is not [var edge] || r.Players.Count != 2) continue;
                bool tight = edge.StartsWith("376:");
                if (!tight && !edge.StartsWith("377:")) continue;
                if (tight) shortRows++; else longRows++;
                var a = r.Players.Single(p => p.Local);
                var b = r.Players.Single(p => !p.Local);
                var id = (ushort)(tight ? 376 : 377);
                var fromMe = edge.Contains("Local->Partner");
                var s = Snap(BossCatalog.Darya, Enum.Parse<DuoSlot>(r.LocalSlot!),
                    localScan: fromMe ? Scan(T(id,L,P)) : Scan(), partnerScan: fromMe ? Scan() : Scan(T(id,P,L)),
                    bossScan: Scan(), valid:r.PartyValid, ready:r.PartyReady);
                var pa = new Planar(a.X,a.Z);
                var pb = new Planar(b.X,b.Z);
                s = s with { Players = new[] { s.Players[0] with { Position = pa, IsCasting = a.Casting, IsAlive = a.Alive, IsVisible = a.Visible },
                    s.Players[1] with { Position = pb, IsAlive = b.Alive, IsVisible = b.Visible } } };
                var verdict = Enum.Parse<NativeOutputVerdict>(r.NativeOutputVerdict!);
                if (WaterLink.Step(s,guard,verdict) is Planar end)
                {
                    proposals++;
                    check(tight && verdict == clear && end.Inside(BossCatalog.Darya,1.5f) && end.DistanceTo(pb) > pa.DistanceTo(pb), "回放补位只增距");
                }
                else check(!tight || verdict != clear || a.Casting || !pa.Inside(BossCatalog.Darya,3.1f), "回放未补位条件");
            }
            Console.WriteLine($"REPLAY short={shortRows} long={longRows} proposals={proposals}");
            check(shortRows > 0 && longRows > 0 && proposals > 0, "双人水线回放有覆盖");
        }

        // 一、HUD 投影只允许 Action；重复句去重、最多三行、只有第一条是 Primary。
        var blocked = new LiveHint("x-blocked", LiveHintKind.Blocked, "剑士 B3：首炸读条扫描中断", "长诊断不应出现在 HUD");
        var none = new LiveHint("x-none", LiveHintKind.None, "暂无实时机制提示", "也不应出现在 HUD");
        var a1 = new LiveHint("c4", LiveHintKind.Action, "帕里 C4：双 4615", "长诊断", Hud: "分散站位：离搭档超过 15");
        var a2 = new LiveHint("c4-dup", LiveHintKind.Action, "另一个同句", "长诊断", Hud: "分散站位：离搭档超过 15");
        var a3 = new LiveHint("b3", LiveHintKind.Action, "剑士 B3：首拍", "长诊断", Hud: "两人去外侧，同点贴住");
        var a4 = new LiveHint("c3", LiveHintKind.Action, "C3 暗线", "长诊断", Hud: "你持线：留住这一刀，别交给搭档");
        var a5 = new LiveHint("extra", LiveHintKind.Action, "额外", "长诊断", Hud: "第四句不应显示");
        var hud = CombatHudPolicy.Build(new[] { blocked, none, a1, a2, a3, a4, a5 }, DuoSlot.One);
        check(hud.Count == 3 && hud[0].Primary && !hud[1].Primary && !hud[2].Primary, "战斗 HUD 只收 Action、同句去重、最多三行且仅首行 Primary");
        check(hud.All(x => x.Text != blocked.Headline && x.Text != blocked.Detail && x.Text != "长诊断" && x.Text != none.Headline),
            "战斗 HUD 绝不显示 Blocked/None 或长诊断");
        check(CombatHudPolicy.Build(new[] { blocked, none }).Count == 0 && CombatHudPolicy.Build(null).Count == 0,
            "没有任何可执行短句时 HUD 为空（界面不绘制遮罩）");
        var oldC4Split = new LiveHint("C4-curse-status", LiveHintKind.Action, "帕里 C4：双 4615 分散", "detail");
        var oldC4Stack = new LiveHint("C4-curse-status", LiveHintKind.Action, "帕里 C4：唯一 4616", "detail");
        var oldC2 = new LiveHint("C2-charmed-chain", LiveHintKind.Action, "束缚链", "detail");
        check(CombatHudPolicy.Compact(oldC4Split) == "分散站位：离搭档超过 15" && CombatHudPolicy.Compact(oldC4Stack) == "同格贴住搭档" &&
              CombatHudPolicy.Compact(oldC2) == "拉断锁链：向相反方向拉开",
            "旧评估器 Action 也能压缩为简短行动句");

        // 二、海女 A7：只用本机实际 2161–2164 与固定槽位表，搭档状态/冲突不参与推断。
        var daryaRuntime = new DaryaAlluringOrderGuidanceEvaluatorTests();
        daryaRuntime.Run(check);

        // 三、帕里 C3：唯一 TID 84 端 + 双方实际 3619 的当前动作，不伪造命中或刀次。
        var c3Runtime = new C3GuidanceTests();
        c3Runtime.Run(check);

        // 四、剑士 B3：有状态跟踪首拍、真实唯一首炸投影消失才反向、新起手/上下文变化会重置。
        var b3Runtime = new B3GuidanceTests();
        b3Runtime.Run(check);

        // 五、统一入口运行时可选、旧调用不回归；Reset 清除跨会话首炸相位。
        var runtime = new LiveHintRuntimeState();
        var sword = BossCatalog.Swordmaster;
        var first = Snap(sword, targetCast: 47564, targetCasting: true, castTarget: P);
        var allFirst = LiveHintEvaluator.EvaluateAll(first, runtime);
        check(allFirst.Any(h => h.Code == SwordNearFarGuidanceTracker.Code && h.Kind == LiveHintKind.Action) &&
              allFirst.Any(h => h.Code == SwordNearFarLiveHintEvaluator.Code && h.Kind == LiveHintKind.Blocked),
            "EvaluateAll 带运行时接入新 B3 短提示，同时旧 B3 仍由退休层降级为 Blocked");
        check(LiveHintEvaluator.EvaluateAll(first).All(h => h.Code != SwordNearFarGuidanceTracker.Code),
            "EvaluateAll 不传运行时保持旧行为（旧测试不回归）");
        runtime.SwordNearFar.Evaluate(first);
        runtime.Reset();
        var afterReset = LiveHintEvaluator.EvaluateAll(Snap(sword, targetCast: 47564, targetCasting: true), runtime);
        check(afterReset.Any(h => h.Code == SwordNearFarGuidanceTracker.Code && h.Kind == LiveHintKind.Action && h.Headline.Contains("首拍")),
            "运行时 Reset 后不沿用旧代号/旧首炸相位");
    }

    private sealed class DaryaAlluringOrderGuidanceEvaluatorTests
    {
        public void Run(Action<bool, string> check)
        {
            var d = BossCatalog.Darya;
            var mapping = new (DuoSlot slot, uint id, string facing, string name)[]
            {
                (DuoSlot.One, 2161, "东", "前进"), (DuoSlot.Two, 2161, "西", "前进"),
                (DuoSlot.One, 2162, "西", "后退"), (DuoSlot.Two, 2162, "东", "后退"),
                (DuoSlot.One, 2163, "南", "左转"), (DuoSlot.Two, 2163, "北", "左转"),
                (DuoSlot.One, 2164, "北", "右转"), (DuoSlot.Two, 2164, "南", "右转"),
            };
            foreach (var m in mapping)
            {
                var hint = DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(d, m.slot, S(m.id)));
                check(hint.Kind == LiveHintKind.Action && hint.Code == DaryaAlluringOrderGuidanceEvaluator.Code &&
                      hint.Hud == $"面向{m.facing}（{m.name} → 将向{(m.slot == DuoSlot.One ? "东" : "西")}移动）" &&
                      hint.Detail.Contains("不读取 1257") && hint.Detail.Contains("不自动转向或移动"),
                    $"A7 本机 {m.id} 在{m.slot.Label()}给面向{m.facing}并标明只读边界");
            }
            var conflict = DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(d, localStatuses: new() { new(2161, 0, 8), new(2162, 0, 8) }));
            check(conflict.Kind == LiveHintKind.Blocked && conflict.Hud == null, "A7 本机同时出现两个方向状态：阻断且不进 HUD");
            check(DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(d)).Kind == LiveHintKind.None &&
                  DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(d, partnerStatuses: S(2161))).Kind == LiveHintKind.None,
                "A7 本机没读到唯一方向时即使搭档有状态也不照搬、不猜无需转向");
            check(DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(d, localStatuses: S(2161), valid: false)).Kind == LiveHintKind.None &&
                  DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(BossCatalog.Pari, localStatuses: S(2161))).Kind == LiveHintKind.None &&
                  DaryaAlluringOrderGuidanceEvaluator.Evaluate(Snap(d, localStatuses: S(2161), localVisible: false)).Kind == LiveHintKind.Blocked,
                "A7 仅限已匹配海女且真实双人就绪；不可见过阻断且不进 HUD");
            var all = LiveHintEvaluator.EvaluateAll(Snap(d, localStatuses: S(2161)), new LiveHintRuntimeState());
            check(all.Count(h => h.Code == DaryaAlluringOrderGuidanceEvaluator.Code) == 1 &&
                  all.Any(h => h.Code == DaryaAlluringOrderGuidanceEvaluator.Code && h.Kind == LiveHintKind.Action),
                "统一列表只发布一条新 A7 可执行面向短句");
        }
    }

    private sealed class C3GuidanceTests
    {
        public void Run(Action<bool, string> check)
        {
            var pari = BossCatalog.Pari;
            var down = S(3619, 0); // 剩余时间即使为 0 也不猜已解除
            var none = new List<ObservedStatus>();
            ObservationSnapshot C(DuoSlot slot, List<ObservedStatus>? local, List<ObservedStatus>? partner, bool localHolder,
                TetherScan? localScan = null, TetherScan? partnerScan = null, bool targetTargetable = true)
            {
                var boss = Scan(localHolder ? T(84, B, L) : T(84, B, P));
                return Snap(pari, slot, local, partner, localScan: localScan ?? Scan(), partnerScan: partnerScan ?? Scan(),
                    bossScan: boss, targetTargetable: targetTargetable);
            }
            var holdLocalDown = C3GuidanceTests_Action(C(DuoSlot.One, down, none, true));
            check(holdLocalDown.Kind == LiveHintKind.Action && holdLocalDown.Hud == "你持线：退外侧，让出暗线" &&
                  holdLocalDown.Detail.Contains("仍有 3619") && holdLocalDown.Detail.Contains("不读命中、不累计刀数、不指半场"),
                "C3 本机持线且本机仍有 3619：退外侧让线，只读当前状态");
            var localHolderStays = C3GuidanceTests_Action(C(DuoSlot.Two, none, down, true));
            check(localHolderStays.Hud == "你持线：留住这一刀，别交给搭档" && localHolderStays.Detail.Contains("仍带 3619"),
                "C3 本机持线、搭档仍带 3619：留住这一刀，不沿用旧换手");
            var partnerHolderLocalCut = C3GuidanceTests_Action(C(DuoSlot.One, none, down, false));
            check(partnerHolderLocalCut.Hud == "搭档持线且仍有暗抗：进内侧截线" && partnerHolderLocalCut.Detail.Contains("搭档当前持有唯一暗线端"),
                "C3 搭档持线且搭档仍有 3619、本机无 3619：进内侧截线");
            var partnerHolderLocalDown = C3GuidanceTests_Action(C(DuoSlot.Two, down, none, false));
            check(partnerHolderLocalDown.Hud == "搭档持线：退外侧别碰线",
                "C3 搭档持线且本机仍有 3619、搭档无 3619：本机退外侧别碰线");
            var bothDown = C3GuidanceTests_Action(C(DuoSlot.One, down, down, true));
            var bothNone = C3GuidanceTests_Action(C(DuoSlot.One, none, none, true));
            check(bothDown.Kind == LiveHintKind.Blocked && bothDown.Hud == null && bothNone.Kind == LiveHintKind.Blocked && bothNone.Hud == null,
                "C3 双方都有或都没有 3619：无法区分刀次时阻断并隐藏，不猜由谁接");
            check(C3GuidanceTests_Kind(Snap(pari, localScan: null, partnerScan: null, bossScan: Scan(T(84, B, P)))) == LiveHintKind.Blocked,
                "C3 三份线容器未采齐：投影不完整，阻断隐藏");
            check(C3GuidanceTests_Kind(Snap(pari, localScan: Scan(T(84, L, B)), partnerScan: null, bossScan: null)) == LiveHintKind.Blocked,
                "C3 搭档/首领线容器未采集：即使本机残留读数也不输出行动");
            check(C3GuidanceTests_Eval(Snap(pari, localStatuses: null, partnerStatuses: none, localScan: Scan(), partnerScan: Scan(), bossScan: Scan(T(84, B, L)))).Kind == LiveHintKind.Blocked,
                "C3 任一人状态读取失败：不判断 3619 资格");
            check(C3GuidanceTests_Kind(C(DuoSlot.One, none, none, true, targetTargetable: false)) == LiveHintKind.Blocked,
                "C3 首领目标当前不可选中：不指定交线动作");
            check(C3GuidanceTests_Eval(Snap(pari, localStatuses: none, partnerStatuses: none, localScan: Scan(T(9, L, P)), partnerScan: Scan(), bossScan: Scan())).Kind == LiveHintKind.None,
                "C3 没有玩家端 TID 84 暗线：只读运行时不凭 3619 单独猜动作");
            var all = LiveHintEvaluator.EvaluateAll(C(DuoSlot.One, down, none, true), new LiveHintRuntimeState());
            check(all.Any(h => h.Code == PariDarkHandoverGuidanceEvaluator.Code && h.Kind == LiveHintKind.Action) &&
                  all.Any(h => h.Code == "C3-dark-resistance" && h.Kind == LiveHintKind.Blocked),
                "统一列表发布新 C3 行动短句，旧 C3 暗抗仍被停用为诊断 Blocked");
        }
        private static LiveHint C3GuidanceTests_Eval(ObservationSnapshot s) => PariDarkHandoverGuidanceEvaluator.Evaluate(s);
        private static LiveHint C3GuidanceTests_Action(ObservationSnapshot s) => PariDarkHandoverGuidanceEvaluator.Evaluate(s);
        private static LiveHintKind C3GuidanceTests_Kind(ObservationSnapshot s) => PariDarkHandoverGuidanceEvaluator.Evaluate(s).Kind;
    }

    private sealed class B3GuidanceTests
    {
        public void Run(Action<bool, string> check)
        {
            var sword = BossCatalog.Swordmaster;
            var tracker = new SwordNearFarGuidanceTracker();
            var first = tracker.Evaluate(Snap(sword, targetCast: 47562, targetCasting: true, castTarget: L, nearFar: SwordNearFarCastObservation.Unavailable("x")));
            check(first.Kind == LiveHintKind.Action && first.Code == SwordNearFarGuidanceTracker.Code && first.Headline.Contains("首拍") &&
                  first.Hud == "你是被点者：去外侧独站" && first.MarkedSlot == DuoSlot.One,
                "B3 近/一剑且真实读条目标为本机：首拍去外侧独站；可选辅助扫描未读到也不阻止起手原则");
            var during = tracker.Evaluate(Snap(sword, targetCast: 47562, targetCasting: true, castTarget: L, nearFar: SwordNearFarCastObservation.Ok(1, 0)));
            check(during.Kind == LiveHintKind.Action && during.Hud == first.Hud &&
                  during.Detail.Contains("不读取命中/受击/剩余秒数"),
                "B3 首炸辅助圈仍活跃：继续首拍短句，不因读到辅助读条就提前反向");
            var blockedGap = tracker.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, castTarget: null, nearFar: SwordNearFarCastObservation.Failed("synthetic")));
            check(blockedGap.Kind == LiveHintKind.Blocked && blockedGap.Hud == null && blockedGap.Headline.Contains("扫描中断"),
                "B3 曾见首炸后扫描中断：阻断隐藏，不擅自从首拍切第二拍");
            var second = tracker.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, castTarget: null, nearFar: SwordNearFarCastObservation.Ok(0, 0)));
            check(second.Kind == LiveHintKind.Action && second.Headline.Contains("第二拍") &&
                  second.Hud == "首炸结束：立刻进内圈，仍要离搭档超过 5" &&
                  second.Detail.Contains("消失只代表读条结束，不证明命中、受击或安全"),
                "B3 唯一首炸读条消失后仅按投影相位切反向第二拍，并明说消失不证明命中/受击/安全");
            var stillSecond = tracker.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, castTarget: null, nearFar: SwordNearFarCastObservation.Ok(0, 0), frame: 2));
            check(stillSecond.Kind == LiveHintKind.Action && stillSecond.Hud == second.Hud,
                "B3 第二拍状态保持到新起手或上下文失效，不因下一秒心跳帧回退首拍");
            var farOneNew = tracker.Evaluate(Snap(sword, targetCast: 47563, targetCasting: true, castTarget: L, frame: 3));
            check(farOneNew.Kind == LiveHintKind.Action && farOneNew.Headline.Contains("首拍") && farOneNew.Hud == "你是被点者：进内圈，独吃",
                "B3 新起手远/一剑立即重置为首拍：被点者先在内圈独吃");

            // 两剑：不看橙标目标归属，两人同点贴住；首拍→消失→反向。
            var two = new SwordNearFarGuidanceTracker();
            var nearTwo = two.Evaluate(Snap(sword, DuoSlot.Two, targetCast: 47564, targetCasting: true, castTarget: P, nearFar: SwordNearFarCastObservation.Ok(1, 0)));
            check(nearTwo.Kind == LiveHintKind.Action && nearTwo.Hud == "两人去外侧，同点贴住" && nearTwo.MarkedSlot == null && nearTwo.MeasuredDistance == null,
                "B3 近/两剑首拍：两人外侧同点贴住，不认单个被点者也不声称测距");
            var nearTwoSecond = two.Evaluate(Snap(sword, DuoSlot.Two, nearFar: SwordNearFarCastObservation.Ok(0, 0), frame: 2));
            check(nearTwoSecond.Kind == LiveHintKind.Action && nearTwoSecond.Headline.Contains("第二拍") && nearTwoSecond.Hud == "首炸结束：立刻进内圈，两人贴住",
                "B3 近/两剑首炸投影消失：两人反向进内圈同点贴住");
            var farTwo = new SwordNearFarGuidanceTracker();
            check(farTwo.Evaluate(Snap(sword, targetCast: 47565, targetCasting: true, nearFar: SwordNearFarCastObservation.Ok(0, 1))).Hud == "两人进内圈，同点贴住" &&
                  farTwo.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, nearFar: SwordNearFarCastObservation.Ok(0, 0), frame: 2)).Hud == "首炸结束：立刻出内圈，到外侧贴住",
                "B3 远/两剑首拍内圈→唯一外圈先炸投影消失→第二拍外侧贴住");
            var farOne = new SwordNearFarGuidanceTracker();
            check(farOne.Evaluate(Snap(sword, targetCast: 47563, targetCasting: true, castTarget: null)).Hud.StartsWith("先进内圈", StringComparison.Ordinal) &&
                  farOne.Evaluate(Snap(sword, targetCast: 47563, targetCasting: true, castTarget: null, nearFar: SwordNearFarCastObservation.Ok(0, 1))).Hud == "先进内圈；被点者独吃，离他超过 5",
                "B3 远/一剑施法目标未读到时仍先给内圈原则，标注独吃/距离但绝不自称知道谁被点");
            var conflict = new SwordNearFarGuidanceTracker().Evaluate(Snap(sword, targetCast: 47562, targetCasting: true, nearFar: SwordNearFarCastObservation.Ok(0, 1)));
            check(conflict.Kind == LiveHintKind.Blocked && conflict.Hud == null, "B3 起手与辅助圈冲突：阻断隐藏，不猜内外");
            var missedAid = new SwordNearFarGuidanceTracker();
            var castOnly = missedAid.Evaluate(Snap(sword, targetCast: 47562, targetCasting: true, castTarget: L, nearFar: SwordNearFarCastObservation.Ok(0, 0)));
            check(castOnly.Kind == LiveHintKind.Action && castOnly.Headline.Contains("首拍"), "B3 起手仍在读但还没见到首炸辅助圈：只维持首拍");
            var noTransition = missedAid.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, nearFar: SwordNearFarCastObservation.Ok(0, 0), frame: 2));
            var noReverse = missedAid.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, nearFar: SwordNearFarCastObservation.Ok(1, 0), frame: 3));
            check(noTransition.Kind == LiveHintKind.None && noReverse.Kind == LiveHintKind.None,
                "B3 从未观察到唯一首炸活跃→消失：起手结束后不推断已结算，即使后来见到圈也不中途反向");
            var resetTracker = new SwordNearFarGuidanceTracker();
            resetTracker.Evaluate(Snap(sword, targetCast: 47564, targetCasting: true, castTarget: P, nearFar: SwordNearFarCastObservation.Ok(1, 0)));
            resetTracker.Evaluate(Snap(sword, nearFar: SwordNearFarCastObservation.Ok(0, 0), frame: 2));
            var invalidated = resetTracker.Evaluate(Snap(sword, valid: false, nearFar: SwordNearFarCastObservation.Ok(0, 0), frame: 3));
            var fresh = resetTracker.Evaluate(Snap(sword, valid: true, targetCast: 47565, targetCasting: true, nearFar: SwordNearFarCastObservation.Ok(0, 1), frame: 4));
            check(invalidated.Kind == LiveHintKind.None && fresh.Kind == LiveHintKind.Action && fresh.Headline.Contains("首拍") && fresh.Hud == "两人进内圈，同点贴住",
                "B3 队伍/上下文失效会清空旧相位，新一局从首拍重新开始");
            tracker.Reset();
            check(tracker.Evaluate(Snap(sword, targetCast: 0, targetCasting: false, nearFar: SwordNearFarCastObservation.Ok(0, 0))).Kind == LiveHintKind.None,
                "B3 显式 Reset 后旧首炸状态不泄漏");
        }
    }
}
