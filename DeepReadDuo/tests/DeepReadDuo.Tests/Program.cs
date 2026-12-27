using System.Text.Json;
using DeepReadDuo.Core;

if(args is ["--profile-worker",var tempRoot,var worker]) return CharacterProfileTests.Worker(tempRoot,worker);
var passed = 0; var failed = 0;
void Check(bool ok, string name)
{
    if (ok) { passed++; Console.WriteLine("  PASS " + name); }
    else { failed++; Console.WriteLine("  FAIL " + name); }
}
void Section(string name) => Console.WriteLine("\n== " + name + " ==");
bool Blocked(RolePlan p) => p.State == PlanState.Blocked && p.One == null && p.Two == null && p.ResolveLocal(DuoSlot.One) == null && p.ResolveLocal(DuoSlot.Two) == null;
bool Ready(RolePlan p) => p.IsReady && p.One?.Slot == DuoSlot.One && p.Two?.Slot == DuoSlot.Two;
var pari = BossCatalog.Pari; var sword = BossCatalog.Swordmaster; var darya = BossCatalog.Darya;

Section("T01 精确识别、双人身份与槽位");
{
    BossEvidence Good(BossProfile p) => new(true, p.ModuleType, true, p.Oid, p.NameId, BossCatalog.AdvancedGroupId, BossCatalog.AdvancedGroupType, 99UL, 99UL);
    foreach (var p in BossCatalog.All) Check(BossRecognizer.Match(Good(p)).Matched && BossRecognizer.Match(Good(p)).Profile == p, "精确接受 " + p.Key);
    Check(!BossRecognizer.Match(Good(darya) with { ModuleActive = null }).Matched, "模块未读到不当成空闲");
    Check(!BossRecognizer.Match(Good(darya) with { ModuleType = darya.ModuleType.ToLowerInvariant() }).Matched, "大小写不匹配拒绝");
    Check(!BossRecognizer.Match(Good(darya) with { ModuleType = darya.ModuleType + ".Clone" }).Matched, "不按后缀猜模块");
    Check(!BossRecognizer.Match(Good(darya) with { PrimaryOid = 0x4A6D }).Matched, "错误 OID 拒绝");
    Check(!BossRecognizer.Match(Good(darya) with { GroupId = 1079 }).Matched, "异闻组 1079 拒绝");
    Check(!BossRecognizer.Match(Good(darya) with { GroupType = "OTHER" }).Matched, "非 CFC 拒绝");
    Check(!BossRecognizer.Match(Good(darya) with { ExpectedInstanceId = 100 }).Matched, "首领实例替换拒绝");
    var one = new PartyMember(10, 100, true, true, true); var two = new PartyMember(20, 200, false, true, true);
    var r1 = PartyResolver.Resolve(10, new[] { one, two }, DuoSlot.One);
    Check(r1.Valid && r1.Ready && r1.LocalSlot == DuoSlot.One && r1.PartnerSlot == DuoSlot.Two && r1.Partner == two, "恰好两人且已选一号");
    var r2 = PartyResolver.Resolve(10, new[] { one, two }, DuoSlot.Two);
    Check(r2.Ready && r2.LocalSlot == DuoSlot.Two && r2.PartnerSlot == DuoSlot.One, "本机明确选二号");
    Check(!PartyResolver.Resolve(10, new[] { one, two }, DuoSlot.Unassigned).Ready, "未选槽位不就绪");
    Check(!PartyResolver.Resolve(10, new[] { one }, DuoSlot.One).Valid, "单人不是双人队");
    Check(!PartyResolver.Resolve(10, new[] { one, two, new PartyMember(30, 300, false, true, true) }, DuoSlot.One).Valid, "三人拒绝");
    Check(!PartyResolver.Resolve(10, new[] { one, two with { IsAlive = false } }, DuoSlot.One).Ready, "搭档倒地不启用单人方案");
    Check(!PartyResolver.Resolve(10, new[] { one, two with { IsVisible = false } }, DuoSlot.One).Ready, "搭档失明撤建议");
    Check(!PartyResolver.Resolve(10, new[] { one, two with { GameObjectId = 100 } }, DuoSlot.One).Valid, "重复对象身份拒绝");
}

Section("T02 配置迁移、运行闸门与零派发");
{
    var old = new DuoConfig { Version = 3, PreferredSlot = DuoSlot.Two, EnableEmbeddedRotation = true, EnableAutoTether = true, EnableBossModOverride = true, PeerHost = "127.0.0.1", Port = 27182, RoomCode = "secret", StateRateHz = 10, TargetRotationJob = 24 };
    Check(old.Migrate() && old.Version == 5 && old.PreferredSlot == DuoSlot.Two, "迁移保留显式槽位并升到v5");
    Check(!old.EnableEmbeddedRotation && !old.EnableAutoTether && !old.EnableBossModOverride && old.PeerHost == null && old.Port == 0 && old.RoomCode == null && old.StateRateHz == 0 && old.TargetRotationJob == 0, "迁移清除所有网络/执行旧字段");
    Check(!old.EnableReadOnlyCoreProbe, "旧版升级必须关闭新的只读核心开关，不继承为授权");
    var tampered = new DuoConfig { Version = 5, PreferredSlot = DuoSlot.One, EnableEmbeddedRotation = true, EnableReadOnlyCoreProbe = true, PeerHost = "x", Port = 1, RoomCode = "r" };
    Check(!tampered.Migrate(), "同级版本不重写偏好");
    tampered.Sanitize();
    Check(!tampered.EnableEmbeddedRotation && tampered.PreferredSlot == DuoSlot.One && tampered.PeerHost == null && tampered.Port == 0, "每次加载净化已篡改执行字段");
    Check(tampered.EnableReadOnlyCoreProbe, "同级v5保留用户显式只读探测偏好；与旧执行字段独立");
    var legacyWithNewFlag = new DuoConfig { Version = 4, EnableReadOnlyCoreProbe = true };
    Check(legacyWithNewFlag.Migrate() && !legacyWithNewFlag.EnableReadOnlyCoreProbe, "旧v4即使被写入新字段也不能升级成开启");
    long clock = 1000;
    var gate = new RunGate(() => clock);
    Check(!gate.Authorize(RunCapability.Movement, "不得从停止偷授权") && !gate.Allows(RunCapability.Movement), "停止时不能授权");
    Check(gate.BeginObservation() && gate.Phase == RunPhase.Observing && !gate.AnyAuthorized, "观察没有移动/输出权限");
    Check(gate.Authorize(RunCapability.Movement, "synthetic movement"), "观察后可显式授权移动");
    var oldLease = gate.TryAcquire(RunCapability.Movement, "test")!;
    Check(oldLease is not null, "合成测试领取移动租约");
    Check(gate.Validate(oldLease), "当前租约有效");
    gate.InvalidateForRun("假人测试：首领替换");
    Check(!gate.Validate(oldLease) && !gate.Allows(RunCapability.Movement) && gate.Phase == RunPhase.Observing, "换首领/死亡使旧租约失效且仅回观察");
    gate.Authorize(RunCapability.Rotation, "synthetic rotation"); var rotationLease = gate.TryAcquire(RunCapability.Rotation, "test")!;
    gate.Stop(); gate.BeginObservation(); gate.Authorize(RunCapability.Rotation, "new generation");
    Check(!gate.Validate(rotationLease) && gate.Generation > rotationLease.Generation, "重启换代后旧租约不能复活");
    SubmissionContext Ctx(RunLease? l, RunCapability cap) => new(
        Lease: l, Capability: cap, CombatSerial: 7, ActiveBoss: BossKey.Darya, ExpectedBossInstanceId: 99, ExpectedBossOid: darya.Oid,
        CurrentTargetId: 99, DecisionTargetId: 99, LocalPlayerId: 10, InCombat: true, PlayerAlive: true, TargetAliveAndTargetable: true, BossObjectStillMatches: true,
        ActionQueueClear: true, AnimationLocked: false, NativeMovePending: false, MechanicPause: false, ExternalRotationLoaded: false,
        CoreStateKnown: true, CoreHealthy: true, JobChangedOrNull: null);
    var ctx = Ctx(rotationLease, RunCapability.Rotation);
    Check(!SubmissionGate.CanDispatch(ctx, gate, out var why) && why.Contains("授权"), "过期租约拒绝");
    var validLease = gate.TryAcquire(RunCapability.Rotation, "synthetic")!;
    Check(SubmissionGate.CanDispatch(Ctx(validLease, RunCapability.Rotation), gate, out _), "全部验证通过的合成上下文才允许");
    Check(!SubmissionGate.CanDispatch(Ctx(validLease, RunCapability.Movement), gate, out _), "能力类型不匹配拒绝");
    Check(!SubmissionGate.CanDispatch(Ctx(validLease, RunCapability.Rotation) with { NativeMovePending = true }, gate, out _), "即将移动暂停输出");
    Check(!SubmissionGate.CanDispatch(Ctx(validLease, RunCapability.Rotation) with { ExternalRotationLoaded = true }, gate, out _), "外部输出冲突拒绝");
    Check(!SubmissionGate.CanDispatch(Ctx(validLease, RunCapability.Rotation) with { CurrentTargetId = 123 }, gate, out _), "目标不是首领拒绝");
    int dispatch = 0;
    var fake = new SyntheticExecution(c => SubmissionGate.CanDispatch(c, gate, out _), (_, _) => { dispatch++; return true; });
    fake.Tick(() => Ctx(rotationLease, RunCapability.Rotation), () => 12345); // 旧租约：核心可被问，但派发必须为0
    Check(fake.CoreCalls == 1 && fake.DispatchCalls == 0 && fake.Accepted == 0 && dispatch == 0, "T17 过期授权即使核心返回动作也零派发");
    fake.Tick(() => Ctx(validLease, RunCapability.Rotation) with { AnimationLocked = true }, () => 12345);
    Check(fake.DispatchCalls == 0 && dispatch == 0, "动作锁占用零派发");
    fake.Tick(() => Ctx(validLease, RunCapability.Rotation), () => 12345);
    Check(fake.DispatchCalls == 1 && fake.Accepted == 1 && dispatch == 1, "仅全通过合成上下文才发生一次派发（纯测试假函数）");
}

Section("T03 Darya / 剑士 共享危险与方向规则");
{
    Check(TetherRules.Classify(BossKey.Darya, 376) == TetherMeaning.DaryaStretch376, "Darya 376 距离不足");
    Check(TetherRules.Classify(BossKey.Darya, 377) == TetherMeaning.DaryaGood377, "Darya 377 合格保持");
    var edge = new TetherObservation(1, 2, 3, 376, 0, 1, 2, TetherRead.Ok, BossKey.Darya);
    var health = edge with { TetherId = 377 };
    Check(edge.IsPlayerEdge && health.Meaning == TetherMeaning.DaryaGood377, "端点保留、376/377 都是玩家线语义");
    Check(TetherLedger.Combine(TetherRead.Ok, TetherRead.None) == TetherRead.ReadFailed || TetherLedger.Combine(TetherRead.Ok, TetherRead.None) == TetherRead.Conflict, "消失/新观测不静默当一致");
    Check(TetherLedger.Combine(TetherRead.Unknown, TetherRead.None) == TetherRead.Unknown, "未知不折叠成无");
    Check(Blocked(SwordPolicy.ResolveB1(sword, DuoSlot.One, 371, new(true, 0), new(true, 0))), "371 绝不当作可交接绿线");
    Check(Blocked(SwordPolicy.ResolveB1(sword, DuoSlot.One, 355, new(true, 0), new(true, 0))), "未知/无关线不触发交接");
    Check(SwordPolicy.LineDirection(357) == Cardinal.North && SwordPolicy.LineDirection(358) == Cardinal.East && SwordPolicy.LineDirection(359) == Cardinal.West && SwordPolicy.LineDirection(360) == Cardinal.South, "357 N / 358 E / 359 W / 360 S");
    Check(!SwordWheel.DecodeSid(4772).Known && !SwordWheel.DecodeSid(4788).Known && SwordWheel.DecodeSid(4773) == new SwordWheel(true, DirectionMask.East) && SwordWheel.DecodeSid(4787) == new SwordWheel(true, (DirectionMask)15), "方向盘仅解码 4773–4787");
    var clean = new SwordWheel(true, 0); var redNorth = clean.Hit(Cardinal.North);
    var keep = SwordPolicy.ResolveB1(sword, DuoSlot.One, 357, clean, redNorth);
    Check(keep.IsReady && keep.Stage == "Keep" && keep.One!.Action.Contains("保持"), "持线人未红则保留，即使搭档也有资格");
    var give = SwordPolicy.ResolveB1(sword, DuoSlot.Two, 358, clean, clean.Hit(Cardinal.East));
    Check(give.IsReady && give.Stage == "GiveTwoTakeOne" && give.One!.Action.Contains("截线") && give.Two!.Action.Contains("让出"), "持线人该向已红才传给未红搭档");
    Check(Blocked(SwordPolicy.ResolveB1(sword, DuoSlot.One, 357, redNorth, redNorth)), "两人同向都红拒绝盲接");
    Check(Blocked(SwordPolicy.ResolveB1(sword, DuoSlot.One, 357, SwordWheel.Unknown, clean)), "任一方盘未知拒绝");
    Check(Blocked(SwordPolicy.ResolveB1(sword, DuoSlot.One, 357, clean, clean, true)), "端点冲突取消交接");
    var hit = SwordPolicy.ResolveB1AfterHit(sword, DuoSlot.One, 358, clean, clean, DuoSlot.One, Cardinal.East);
    Check(hit.IsReady && hit.Stage == "GiveOneTakeTwo", "实际命中才刷新红区并改变资格");
    var redEast = clean.Hit(Cardinal.East); var redSouth = clean.Hit(Cardinal.South);
    var ewFull = new SwordWheel(true, DirectionMask.East | DirectionMask.West);
    var nsFull = new SwordWheel(true, DirectionMask.North | DirectionMask.South);
    Check(!clean.HasFullAxis && !redNorth.HasFullAxis && ewFull.HasFullAxis && nsFull.HasFullAxis &&
          redNorth.WouldSealFirstAxis(Cardinal.South) && !redNorth.WouldSealFirstAxis(Cardinal.East) &&
          !nsFull.WouldSealFirstAxis(Cardinal.South) && !clean.WouldHaveFullAxisAfter(Cardinal.North) &&
          redNorth.WouldHaveFullAxisAfter(Cardinal.South) && ewFull.WouldHaveFullAxisAfter(Cardinal.South),
          "B1 封轴算术：只有新增相对面形成整轴全红才叫本刀封轴；已封轴、单面红或方向已红不混算");
    var preventNorthSouth = SwordPolicy.ResolveB1(sword, DuoSlot.One, 360, redNorth, redEast);
    Check(preventNorthSouth.IsReady && preventNorthSouth.Stage == "PreventSealGiveOneTakeTwo" &&
          preventNorthSouth.One!.Action.Contains("封死南北轴") && preventNorthSouth.One.Action.Contains("主动向外让出") && preventNorthSouth.One.Action.Contains("提前转交") &&
          preventNorthSouth.Two!.Action.Contains("截线") && preventNorthSouth.Two.Action.Contains("不会形成整轴全红") &&
          preventNorthSouth.One.Detail.Contains("首次整轴全红") && preventNorthSouth.Two.Detail.Contains("不把建议当作交接成功"),
          "B1 离线提前转交：一号北红、二号东红、南线；一号吃下首次封死南北轴而二号吃下不会封轴");
    var preventEastWest = SwordPolicy.ResolveB1(sword, DuoSlot.Two, 359, redNorth, redEast);
    Check(preventEastWest.IsReady && preventEastWest.Stage == "PreventSealGiveTwoTakeOne" &&
          preventEastWest.Two!.Action.Contains("封死东西轴") && preventEastWest.Two.Action.Contains("主动向外让出") &&
          preventEastWest.One!.Action.Contains("进入首领与持线人之间截线") && preventEastWest.One.Action.Contains("当前西面未红"),
          "B1 离线提前转交反向：二号东红持西线会封死东西轴，交给北红但西面未红的一号可避免");
    var bothWouldSeal = SwordPolicy.ResolveB1(sword, DuoSlot.One, 360, redNorth, redNorth);
    Check(bothWouldSeal.IsReady && bothWouldSeal.Stage == "Keep" && bothWouldSeal.One!.Action.Contains("保持") && bothWouldSeal.Two!.Action.Contains("不抢"),
          "B1 两人吃下都会封轴：不存在“交给另一人可避免”，仍保留当前持线人");
    var earlyReceiverRed = SwordPolicy.ResolveB1(sword, DuoSlot.One, 360, redNorth, redSouth);
    Check(earlyReceiverRed.IsReady && earlyReceiverRed.Stage == "Keep", "B1 持线人吃下会封轴但搭档该面已红：不可提前转交，仍保留当前可承受的持线人");
    var earlyHolderAlreadySealed = SwordPolicy.ResolveB1(sword, DuoSlot.One, 360, ewFull, redEast);
    Check(earlyHolderAlreadySealed.IsReady && earlyHolderAlreadySealed.Stage == "Keep", "B1 持线人已有整轴全红：本刀不算首次封轴，不触发提前转交");
    var earlyReceiverAlreadySealed = SwordPolicy.ResolveB1(sword, DuoSlot.One, 360, redNorth, ewFull);
    Check(earlyReceiverAlreadySealed.IsReady && earlyReceiverAlreadySealed.Stage == "Keep", "B1 搭档吃下后仍存在整轴全红：不视为可避免，保留当前持线人");
    var ordinaryHolderSafe = SwordPolicy.ResolveB1(sword, DuoSlot.One, 358, redNorth, clean.Hit(Cardinal.West));
    Check(ordinaryHolderSafe.IsReady && ordinaryHolderSafe.Stage == "Keep" && ordinaryHolderSafe.One!.Action.Contains("保持"),
          "B1 双方都能承受且持线人吃下不会封轴：没有提前转交条件，默认保留");
    var guided = SwordPolicy.ResolveGuidedSword(sword, DuoSlot.Two, Cardinal.North, clean, true, true);
    Check(guided.IsReady && guided.Two!.Action.Contains("靠近剑源"), "371 只给被追者引导，来源未红可靠近");
    var redNorthWestEast = new SwordWheel(true, DirectionMask.North | DirectionMask.West | DirectionMask.East);
    Check(Blocked(SwordPolicy.ResolveGuidedSword(sword, DuoSlot.Two, Cardinal.North, redNorthWestEast, true, true)), "来源红且无可用直角面阻止硬冲");
    Check(Blocked(SwordPolicy.ResolveGuidedSword(sword, null, Cardinal.North, clean, true, true)), "无被追目标不猜");
    Check(Blocked(SwordPolicy.ResolveNearFar(sword, 47562, null, false)), "近远读条缺目标不猜");
    var nearOne = SwordPolicy.ResolveNearFar(sword, 47562, DuoSlot.One, false);
    Check(nearOne.IsReady && nearOne.Stage == "One:Near:First:Outer" && nearOne.One!.Action.Contains("被点者独吃") && nearOne.Two!.Action.Contains("未被点者"), "近/一剑首拍：两人都在助手8外，间距>5，仅被点者吃点名圈");
    var farOne = SwordPolicy.ResolveNearFar(sword, 47563, DuoSlot.Two, false);
    Check(farOne.IsReady && farOne.Stage == "One:Far:First:Inner" && farOne.Two!.Action.Contains("被点者独吃") && farOne.One!.Action.Contains("未被点者"), "远/一剑首拍：两人都在助手8内但间距>5");
    var farOneAfter = SwordPolicy.ResolveNearFar(sword, 47563, DuoSlot.Two, true);
    Check(farOneAfter.IsReady && farOneAfter.Stage == "One:Far:Second:Outer", "远/一剑第二拍反向出圈，不等新读条");
    var twoNear = SwordPolicy.ResolveNearFar(sword, 47564, DuoSlot.Two, false);
    Check(twoNear.IsReady && twoNear.One!.Action.Contains("两剑") && twoNear.Two!.Action.Contains("两剑") && twoNear.Stage == "Two:Near:First:Outer", "近/两剑首拍：两人同在助手8外且≤5同吃");
    var twoNearSecond = SwordPolicy.ResolveNearFar(sword, 47564, DuoSlot.Two, true);
    Check(twoNearSecond.IsReady && twoNearSecond.Stage == "Two:Near:Second:Inner", "两剑首拍后继续处理同一轮第二拍，不等待新读条");
    var twoFarSecond = SwordPolicy.ResolveNearFar(sword, 47565, DuoSlot.Two, true);
    Check(twoFarSecond.IsReady && twoFarSecond.Stage == "Two:Far:Second:Outer", "远/两剑第二拍反向出圈");
    Check(Blocked(SwordPolicy.ResolveNearFar(sword, 999, DuoSlot.One, false)), "未知读条拒绝");
    Check(Blocked(SwordPolicy.ResolveNearFar(darya, 47562, DuoSlot.One, false)), "跨首领模块拒绝");
    Check(SwordPolicy.ResolveEchoingHeat(sword, 1, false, false).Stage == "Round1:Preposition" && SwordPolicy.ResolveEchoingHeat(sword, 1, true, true).Stage == "Round1:LockedTogether", "三轮火圈按锁定阶段提示");
    Check(Blocked(SwordPolicy.ResolveEchoingHeat(sword, 4, true, true)), "三轮与四轮剑墙不混用");
    Check(SwordPolicy.ResolveEightWayDodge(sword, DirectionMask.East | DirectionMask.North).Stage == "North,East", "八向只走已知共同安全方向");
    Check(Blocked(SwordPolicy.ResolveEightWayDodge(sword, DirectionMask.None)), "没有共同安全射线不编造");
    var zones = new[] { ("NE", Cardinal.North, Cardinal.East), ("SW", Cardinal.South, Cardinal.South), ("NW", Cardinal.North, Cardinal.West) };
    var zonesDict = new Dictionary<DuoSlot, SwordWheel> { [DuoSlot.One] = clean.Hit(Cardinal.North), [DuoSlot.Two] = clean.Hit(Cardinal.West | Cardinal.East) };
    var hz = SwordPolicy.ResolveCardinalHorizons(sword, 1, zonesDict, zones);
    Check(hz.IsReady && hz.Stage == "Round1:SW", "按各自来向红区选共同合法交叠区，不按固定东西");
    Check(Blocked(SwordPolicy.ResolveCardinalHorizons(sword, 1, zonesDict, null)), "交叠区未知不猜");
    Check(SwordPolicy.ResolveB6Corners(sword, true, true, true, true).Stage == "Preferred" && SwordPolicy.ResolveB6Corners(sword, false, false, true, true).Stage == "Alternate", "角落优先东北/西南，其次西北/东南");
    Check(Blocked(SwordPolicy.ResolveB6Corners(sword, true, false, false, false)), "只有一个角不硬凑成对");
    Check(Blocked(SwordPolicy.ResolveB7Chain(sword, clean, clean, 163, null, DuoSlot.One, true)), "163 仍在不按秒数/距离断链交接");
    Check(Blocked(SwordPolicy.ResolveB7Chain(sword, clean, clean, null, 357, DuoSlot.One, false)), "边缘地火未清四角不当可用");
    Check(SwordPolicy.ResolveB7Chain(sword, clean, clean, null, 357, DuoSlot.One, true).Stage == "Keep", "旧链解除、火清后按最新方向盘重算");
}

Section("T04 帕里 斩飞/反跑/暗线");
{
    Check(PariPolicy.SafeSideOfFlight(45426, Cardinal.North) == Cardinal.West && PariPolicy.SafeSideOfFlight(45427, Cardinal.North) == Cardinal.East, "斩右去左/斩左去右（北向）");
    Check(PariPolicy.SafeSideOfFlight(45426, Cardinal.South) == Cardinal.East && PariPolicy.SafeSideOfFlight(45427, Cardinal.West) == Cardinal.North, "每段按实际飞行方向旋转左右");
    var fly = PariPolicy.ResolveFlightSegment(pari, 45426, Cardinal.East, 1, true);
    Check(fly.IsReady && fly.One!.Action.Contains("北侧"), "向东飞斩右→去左侧即北侧未被扫");
    Check(Blocked(PariPolicy.ResolveFlightSegment(pari, 47025, Cardinal.East, 1, true)), "假路径读条不得算真飞行");
    Check(Blocked(PariPolicy.ResolveFlightSegment(pari, 45426, Cardinal.East, 0, true)), "无段号不猜");
    Check(Blocked(PariPolicy.ResolveFlightSegment(pari, 45426, Cardinal.East, 1, false)), "真实连续轨迹未确认不沿假路");
    Check(Blocked(PariPolicy.ResolveFlightSegment(pari, 45426, Cardinal.East, 1, true, 355)), "355 是路线辅助，不玩家交接");
    Check(Blocked(PariPolicy.ResolveDonutDrop(pari, false)) && PariPolicy.ResolveDonutDrop(pari, true).IsReady, "45447 仅真实落点内可同站躲圈");
    Check(Blocked(PariPolicy.ResolveDoubling(pari, null, true, false, 1)) && Blocked(PariPolicy.ResolveDoubling(pari, Cardinal.East, false, false, 1)), "C2 斩面未知/未见真 TID9 不提前拉");
    Check(Blocked(PariPolicy.ResolveDoubling(pari, Cardinal.East, true, true, 1)), "真实断链回中，不继续向墙");
    var d1 = PariPolicy.ResolveDoubling(pari, Cardinal.East, true, false, 1); var d2 = PariPolicy.ResolveDoubling(pari, Cardinal.East, true, false, 2);
    Check(d1.IsReady && d2.IsReady && d1.One.PreferredPoint!.Value.X > pari.Center.X && d1.One.PreferredPoint.Value.Z < pari.Center.Y && d1.Two!.PreferredPoint!.Value.Z > pari.Center.Y && d2.One.PreferredPoint.Value.X > pari.Center.X && d2.One.PreferredPoint.Value.Z > pari.Center.Y && d1.One.PreferredPoint.Value.DistanceTo(d2.One.PreferredPoint.Value) > 8, "一号优先东北/东南，二号同半场另一轴；两轮重算");
    Check(Blocked(PariPolicy.ResolveDoubling(pari, Cardinal.North, true, false, 3)), "只允许两轮");
    var far45518 = PariPolicy.ResolveAfterDoubling45518(pari, DuoSlot.Two);
    Check(far45518.IsReady && far45518.Two.Action.Contains("远离") && far45518.One.Action.Contains("离开"), "45518 是点名远离而非分摊");
    Check(Blocked(PariPolicy.ResolveAfterDoubling45518(pari, null)), "45518 缺目标不猜");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 0, Cardinal.East, DuoSlot.One, 0, DuoSlot.Unassigned, false, null)), "非一/二号端点不认 84 暗线");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 1, Cardinal.West, DuoSlot.One, 0, DuoSlot.Two, false, null)), "未实际命中 45475 不凭空记刀");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 0, Cardinal.East, DuoSlot.One, 0, null, false, null)), "暗线端点缺失不盲接");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 0, Cardinal.East, DuoSlot.One, 0, DuoSlot.One, null, null)), "3619 状态未读不当无状态");
    var hold = PariPolicy.ResolveLongNightsRound(pari, 0, Cardinal.East, DuoSlot.One, 0, DuoSlot.One, false, null);
    Check(hold.IsReady && hold.Stage == "Beat1" && hold.One.Action.Contains("维持") && hold.Two.Action.Contains("外侧"), "首刀线在预定持线者且无 3619：维持待真实命中");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 1, Cardinal.West, DuoSlot.One, 1, DuoSlot.Two, true, null)), "第二刀接手者仍有 3619 不接");
    var intercept = PariPolicy.ResolveLongNightsRound(pari, 1, Cardinal.West, DuoSlot.One, 1, DuoSlot.One, false, null);
    Check(intercept.IsReady && intercept.Stage == "Beat2" && intercept.Two!.Action.Contains("截") && intercept.One!.Action.Contains("让出"), "3619 实消后由乙在安全半场截线，甲让线");
    var third = PariPolicy.ResolveLongNightsRound(pari, 2, Cardinal.West, DuoSlot.One, 2, DuoSlot.One, false, null);
    Check(third.IsReady && third.Stage == "ThirdHoldOver" && third.One.Action.Contains("维持") && third.One.Detail.Contains("内侧") && third.Two!.Action.Contains("外侧让线") && third.Two.Detail.Contains("上一刀实际受击者"),
        "第三刀线已在接手者甲身上：甲内侧核对维持，上一刀受击者乙在外侧让线");
    var thirdIntercept = PariPolicy.ResolveLongNightsRound(pari, 2, Cardinal.West, DuoSlot.One, 2, DuoSlot.Two, false, null);
    Check(thirdIntercept.IsReady && thirdIntercept.One!.Action.Contains("内侧") && thirdIntercept.One.Action.Contains("截") && thirdIntercept.One.Detail.Contains("上一刀受击者 二号") && thirdIntercept.Two!.Action.Contains("外侧") && thirdIntercept.Two.Action.Contains("让"),
        "第三刀线还在乙：本刀接手者甲在内侧截线，上一刀受击者乙在外侧让线，附加文案不再写反");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 3, Cardinal.West, DuoSlot.One, 4, DuoSlot.One, false, null)), "四击后清空");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 1, Cardinal.West, DuoSlot.One, 1, DuoSlot.One, false, DuoSlot.One)), "45475 命中错目标撤回");
    Check(Blocked(PariPolicy.ResolveLongNightsRound(pari, 1, Cardinal.West, DuoSlot.One, 1, DuoSlot.One, false, null, false)), "半场/暗线事件失配撤回");
}

Section("T05 帕里 诅咒/双分身/火井");
{
    var a = new Planar(-748, -797); var b = new Planar(-772, -797); var close = new Planar(-760, -797);
    Check(Blocked(PariPolicy.ResolvePariCurse(pari, CurseStatus.Unknown, CurseStatus.None, a, b)), "未知不当无诅咒");
    Check(Blocked(PariPolicy.ResolvePariCurse(pari, CurseStatus.Alone4615, CurseStatus.None, a, b)), "异常单 4615 不立即集合");
    Check(Blocked(PariPolicy.ResolvePariCurse(pari, CurseStatus.Alone4616, CurseStatus.Alone4616, a, b)), "双 4616 不在标准表拒绝猜");
    Check(Blocked(PariPolicy.ResolvePariCurse(pari, CurseStatus.Alone4616, CurseStatus.None, null, b)), "缺宝石合法格不选点");
    var split = PariPolicy.ResolvePariCurse(pari, CurseStatus.Alone4615, CurseStatus.Alone4615, a, b);
    Check(split.IsReady && split.Stage == "Double4615:Split" && split.One.PreferredPoint!.Value.DistanceTo(split.Two.PreferredPoint!.Value) > 15, "双 4615 双孤独分散 >15");
    Check(Blocked(PariPolicy.ResolvePariCurse(pari, CurseStatus.Alone4615, CurseStatus.Alone4615, close, b)), "甲格距不足 15 不硬分");
    var stackOne = PariPolicy.ResolvePariCurse(pari, CurseStatus.Alone4616, CurseStatus.None, a, b);
    Check(stackOne.IsReady && stackOne.Stage == "Single4616One:Stack" && stackOne.One.Action.Contains("不要远离") && stackOne.Two.Action.Contains("即使你没有图标") && stackOne.One.PreferredPoint == stackOne.Two.PreferredPoint, "一号单 4616：无不舒服图标者也必须同格贴住");
    var stackTwo = PariPolicy.ResolvePariCurse(pari, CurseStatus.None, CurseStatus.Alone4616, a, b);
    Check(stackTwo.IsReady && stackTwo.Stage == "Single4616Two:Stack" && stackTwo.Two.Action.Contains("定点贴住") && stackTwo.One.Action.Contains("同一甲格"), "二号单 4616：甲保持乙也同点");
    Check(Blocked(PariPolicy.ResolvePariCurse(pari, CurseStatus.None, CurseStatus.None, a, b)), "确认无诅咒不凭空集合");
    Check(Blocked(PariPolicy.ResolveTwinFlight(pari, 1, Cardinal.East, Cardinal.West, false, true)), "分身归属未知不分半场");
    Check(Blocked(PariPolicy.ResolveTwinFlight(pari, 1, Cardinal.East, Cardinal.West, true, false)), "中央十字未扣不选扇区");
    var outbound = PariPolicy.ResolveTwinFlight(pari, 1, Cardinal.East, Cardinal.West, true, true);
    var inbound = PariPolicy.ResolveTwinFlight(pari, 2, Cardinal.East, Cardinal.West, true, true);
    Check(outbound.IsReady && inbound.IsReady && outbound.One.PreferredPoint == outbound.Two.PreferredPoint && outbound.One.Action.Contains("东") && inbound.One.Action.Contains("西"), "去返程重新算，两人同进同一剩余扇区");
    Check(PariPolicy.ResolveTwinFlight(pari, 3, null, null, true, true).IsReady, "回中阶段无需沿用上程安全区");
    Check(Blocked(PariPolicy.ResolveFireWell(pari, 0, true, null, false)), "318 目标未知不猜人");
    Check(Blocked(PariPolicy.ResolveFireWell(pari, 4, true, DuoSlot.One, true)), "45528 已结算解除集合");
    var well = PariPolicy.ResolveFireWell(pari, 1, true, DuoSlot.Two, false);
    Check(well.IsReady && well.Stage == "Icon318:StackImmediate" && well.Two.Action.Contains("立即") && well.One.Action.Contains("半径 6") && well.Two.Detail.Contains("结算") , "首轮见 318 立即安排同圈，不等第四轮也必进点名者6");
    var reserve = PariPolicy.ResolveFireWell(pari, 3, false, null, false);
    Check(reserve.IsReady && reserve.SharedRule.Contains("提前") && reserve.One.Action.Contains("保留"), "未见318时只引圈并提前保留集合区");
}

Section("C4 真实快照适配：只消费成功读取的状态，不把 null 当无诅咒");
{
    ObservedPlayer Player(ulong cid, bool local, List<ObservedStatus>? st, Planar? pos = null, bool visible = true) =>
        new(cid, local ? 100UL : 200UL, local ? 11UL : 22UL, local, true, visible, pos ?? new(local ? 1 : 2, 0), 100, 100, 0, false, st);
    ObservationSnapshot Snap(BossProfile profile, DuoSlot localSlot, List<ObservedStatus>? one, List<ObservedStatus>? two, bool ready = true,
        Planar? localPos = null, Planar? partnerPos = null, bool partnerVisible = true)
    {
        var local = localSlot == DuoSlot.One ? Player(10, true, one, localPos) : Player(10, true, two, localPos);
        var partner = localSlot == DuoSlot.One ? Player(20, false, two, partnerPos, partnerVisible) : Player(20, false, one, partnerPos, partnerVisible);
        return new ObservationSnapshot(7, 1, 100, true, profile.ModuleType, "", null, "", new BossMatch(true, profile, "ok"),
            new PartyResolution(true, ready, localSlot, localSlot.Other(), new PartyMember(20, 200, false, true, true), "ok"), new[] { local, partner }, "");
    }
    List<ObservedStatus> S(uint id, ushort param = 0) => new() { new ObservedStatus(id, param, 8f) };
    var none = new List<ObservedStatus>();
    Check(LiveHintEvaluator.Evaluate(null).Kind == LiveHintKind.None, "未观察无实时提示");
    Check(LiveHintEvaluator.Evaluate(Snap(darya, DuoSlot.One, S(4615), S(4615))).Kind == LiveHintKind.None, "非帕里模块不触发帕里诅咒提示");
    var unknown = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, null, none));
    Check(unknown.Kind == LiveHintKind.Blocked && unknown.Detail.Contains("不等于没有诅咒"), "状态列表读取失败阻断，不当无诅咒");
    Check(LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, null, null, false)).Kind == LiveHintKind.None, "真实双人队未就绪不出机制提示");
    Check(LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, none, none)).Kind == LiveHintKind.None, "双方成功读到零状态不触发提示");
    var splitOne = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4615, 1), S(4615, 2)));
    Check(splitOne.Kind == LiveHintKind.Action && splitOne.Headline.Contains("分开") && splitOne.Detail.Contains("大于 15") && splitOne.Detail.Contains("一号"), "双 4615 一号收到分散关系提示");
    var splitTwo = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.Two, S(4615, 1), S(4615, 2)));
    Check(splitTwo.Kind == LiveHintKind.Action && splitTwo.Detail.Contains("二号") && splitTwo.MarkedSlot == null, "同一事实在二号视角给二号职责而非本机优先");
    Check(LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4615), none)).Kind == LiveHintKind.Blocked, "只读到一人 4615 阻断");
    Check(LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4616), S(4616))).Kind == LiveHintKind.Blocked, "双 4616 阻断不猜集合");
    Check(LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4615), S(4616))).Kind == LiveHintKind.Blocked, "混搭 4615 与 4616 阻断");
    var marked = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4616), none));
    Check(marked.Kind == LiveHintKind.Action && marked.MarkedSlot == DuoSlot.One && marked.Detail.Contains("你被读为唯一 4616") && marked.Detail.Contains("15"), "一号是唯一 4616：点名者收到贴住提示");
    var unmarked = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.Two, S(4616), none));
    Check(unmarked.Kind == LiveHintKind.Action && unmarked.MarkedSlot == DuoSlot.One && unmarked.Detail.Contains("主动进入搭档") && unmarked.Detail.Contains("不能因为自己没有图标"), "二号无图标但搭档是唯一 4616：仍必须进 15 范围");
    var markedTwo = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.Two, none, S(4616)));
    var unmarkedOne = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, none, S(4616)));
    Check(markedTwo.Kind == LiveHintKind.Action && markedTwo.MarkedSlot == DuoSlot.Two && markedTwo.Detail.Contains("你被读为唯一") &&
          unmarkedOne.Kind == LiveHintKind.Action && unmarkedOne.MarkedSlot == DuoSlot.Two && unmarkedOne.Detail.Contains("主动进入搭档"), "二号是唯一 4616：两人职责随真实点名交换");
    Check(LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, new() { new(4615, 0, 8), new(4616, 0, 8) }, none)).Kind == LiveHintKind.Blocked, "同一人同时存在 4616/4615 阻断");
    var detailOnly = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, new() { new(4615, 7, 8) }, new() { new(4615, 7, 8) }));
    Check(detailOnly.Detail.Contains("不指定坐标"), "实时 4615 提示只给关系，不伪造宝石格坐标");
}

Section("实时位置距离与 C3 暗抗 3619：只报实测与风险，不越权推算");
{
    ObservedPlayer Player(ulong cid, bool local, List<ObservedStatus>? st, Planar pos, bool visible = true) =>
        new(cid, local ? 100UL : 200UL, local ? 11UL : 22UL, local, true, visible, pos, 100, 100, 0, false, st);
    ObservationSnapshot Snap(BossProfile profile, DuoSlot localSlot, List<ObservedStatus>? one, List<ObservedStatus>? two,
        Planar? localPos = null, Planar? partnerPos = null, bool partnerVisible = true)
    {
        var lp = localPos ?? new(0, 0);
        var pp = partnerPos ?? new(0, 1);
        var local = localSlot == DuoSlot.One ? Player(10, true, one, lp) : Player(10, true, two, lp);
        var partner = localSlot == DuoSlot.One ? Player(20, false, two, pp, partnerVisible) : Player(20, false, one, pp, partnerVisible);
        return new ObservationSnapshot(7, 1, 100, true, profile.ModuleType, "", null, "", new BossMatch(true, profile, "ok"),
            new PartyResolution(true, true, localSlot, localSlot.Other(), new PartyMember(20, 200, false, true, true), "ok"), new[] { local, partner }, "");
    }
    List<ObservedStatus> S(uint id, float remaining = 8f) => new() { new ObservedStatus(id, 0, remaining) };
    var none = new List<ObservedStatus>();

    var nearSplit = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4615), S(4615)));
    Check(nearSplit.MeasuredDistance is double nd && Math.Abs(nd - 1.0) < 0.001 && nearSplit.Detail.Contains("尚未超过 15"), "双 4615 实测距离 1：明确提示当前尚未超过 15");
    var farSplit = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.Two, S(4615), S(4615), new(0, 0), new(0, 20)));
    Check(farSplit.MeasuredDistance is double fd && Math.Abs(fd - 20.0) < 0.001 && farSplit.Detail.Contains("已大于 15") && farSplit.Detail.Contains("二号"), "双 4615 实测距离 20：确认读数已分开但不发坐标");
    var nearStack = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4616), none, new(3, 4), new(3, 8)));
    Check(nearStack.MeasuredDistance is double nsd && Math.Abs(nsd - 4.0) < 0.001 && nearStack.Detail.Contains("当前读数已进入 15 范围"), "唯一 4616 实测距离 4：读数已进 15 范围");
    var farStack = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.Two, S(4616), none, new(10, 10), new(22, 10)));
    Check(farStack.Kind == LiveHintKind.Action && farStack.MarkedSlot == DuoSlot.One && farStack.MeasuredDistance is double fsd && Math.Abs(fsd - 12.0) < 0.001 && farStack.Detail.Contains("当前读数已进入 15 范围"), "唯一 4616 实测距离 12：仍在 15 内，不因未贴脸误报圈外");
    var farStack19 = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4616), none, new(0, 0), new(0, 19)));
    Check(farStack19.MeasuredDistance is double f19 && Math.Abs(f19 - 19.0) < 0.001 && farStack19.Detail.Contains("当前仍超过 15"), "唯一 4616 实测距离 19：提示两人仍须靠拢");
    var noPos = LiveHintEvaluator.Evaluate(Snap(pari, DuoSlot.One, S(4616), none, new(0, 0), new(0, 99), partnerVisible: false));
    Check(noPos.Kind == LiveHintKind.Action && noPos.MeasuredDistance == null && !noPos.Detail.Contains("实测两名玩家中心平面距离"), "搭档不可见时不采用默认或旧坐标计算距离");

    var nonPari = LiveHintEvaluator.EvaluateDarkResistance(Snap(darya, DuoSlot.One, S(3619), none));
    Check(nonPari.Kind == LiveHintKind.None, "非帕里不评估暗抗提示");
    Check(LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.One, null, none)).Kind == LiveHintKind.None &&
          LiveHintEvaluator.EvaluateAll(Snap(pari, DuoSlot.One, null, none)).Count == 1, "状态读取失败时只保留 C4 阻断，不重复抛第二条 3619 提示");
    Check(LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.One, none, none)).Kind == LiveHintKind.None, "双方都没有 3619 不猜当前刀次或下一持线人");
    var localDown = LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.One, S(3619, 0), none));
    Check(localDown.Kind == LiveHintKind.Action && localDown.Headline.Contains("你仍有 3619") && localDown.Detail.Contains("不要拿剩余时间猜解除"), "本机有 3619：提示暂勿接暗线，剩余时间为 0 也不猜已解除");
    var localDownSlotTwo = LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.Two, none, S(3619, 999)));
    Check(localDownSlotTwo.Kind == LiveHintKind.Action && localDownSlotTwo.Headline.Contains("你仍有 3619"), "二号位本机有 3619 仍识别为本机，不被固定槽位映射翻转");
    var partnerDown = LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.One, none, S(3619, 0)));
    Check(partnerDown.Kind == LiveHintKind.Action && partnerDown.Headline.Contains("搭档仍有 3619") && partnerDown.Detail.Contains("不要交给仍带 3619 的搭档"), "搭档有 3619：提示不要将下一刀交给搭档，同时不自行宣布换手");
    var partnerDownSlotTwo = LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.Two, S(3619, 999), none));
    Check(partnerDownSlotTwo.Kind == LiveHintKind.Action && partnerDownSlotTwo.Headline.Contains("搭档仍有 3619"), "二号位视角同样区分搭档的 3619");
    var bothDown = LiveHintEvaluator.EvaluateDarkResistance(Snap(pari, DuoSlot.One, S(3619, 99), S(3619, 0)));
    Check(bothDown.Kind == LiveHintKind.Action && bothDown.Headline.Contains("两人都仍有 3619") && bothDown.Detail.Contains("没有人具备安全承受下一刀"), "双方均有 3619：提示当前无人可安全接，保留原生避险");
    var combined = LiveHintEvaluator.EvaluateAll(Snap(pari, DuoSlot.One, new() { new(3619, 0, 0), new(4615, 0, 8) }, S(4615)));
    Check(combined.Count == 2 && combined[0].Code == "C3-dark-resistance" && combined[1].Code == "C4-curse-status" && combined[0].Kind == LiveHintKind.Blocked && combined[1].Kind == LiveHintKind.Action, "实时列表停用旧版 C3 暗抗行动提示（降级为 Blocked），C4 双 4615 独立提示保持 Action");
    var noneAll = LiveHintEvaluator.EvaluateAll(Snap(pari, DuoSlot.One, none, none));
    Check(noneAll.Count == 1 && noneAll[0].Kind == LiveHintKind.None, "无相关状态时只显示通用暂无提示");
}

Section("C3 真实线容器投影：保留方向/未知端点，缺失与冲突不折叠");
{
    const ulong L = 111, P = 222, B = 333;
    TetherSample T(ushort id, ulong src, ulong dst, byte progress = 0) => new(id, progress, src, dst);
    TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);
    List<ObservedStatus> S(uint id) => new() { new ObservedStatus(id, 0, 8f) };
    var none = new List<ObservedStatus>();
    ObservedPlayer Player(ulong cid, bool local, List<ObservedStatus>? st, TetherScan? scan) =>
        new(cid, local ? L : P, local ? 11UL : 22UL, local, true, true, new(local ? 1 : 2, 0), 100, 100, 0, false, st, scan);
    ObservationSnapshot Snap(DuoSlot localSlot, List<ObservedStatus>? one, List<ObservedStatus>? two,
        TetherScan? localScan, TetherScan? partnerScan, TetherScan? bossScan, BossProfile? profile = null)
    {
        var b = profile ?? pari;
        var local = Player(10, true, localSlot == DuoSlot.One ? one : two, localScan);
        var partner = Player(20, false, localSlot == DuoSlot.One ? two : one, partnerScan);
        var target = new ObservedTarget(B, 33, 0x4A6D, 0x4A6D, true, true, new(0, 0), 0, false, 100000, 100000, bossScan);
        return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", target, "", new BossMatch(true, b, "ok"),
            new PartyResolution(true, true, localSlot, localSlot.Other(), new PartyMember(20, P, false, true, true), "ok"),
            new[] { local, partner }, "");
    }

    var empty = Snap(DuoSlot.One, none, none, Scan(), Scan(), Scan());
    var emptyProjection = TetherProjectionBuilder.Build(empty);
    Check(emptyProjection.Complete && emptyProjection.Edges.Count == 0 && DarkLinePolicy.Resolve(emptyProjection).State == DarkLineState.None,
        "三份 Ok 空列表：完整投影且当前确认无线");
    Check(!TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(), null, Scan())).Complete, "任一份未采集不当成无线");
    Check(!TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, new TetherScan(TetherScanState.Ok, null!, "synthetic"), Scan(), Scan())).Complete,
        "Ok 状态但列表为 null 也拒绝，不抛异常也不当无线");
    var failedPartner = Snap(DuoSlot.One, none, none, Scan(), TetherScan.Failed("synthetic"), Scan());
    Check(TetherProjectionBuilder.Build(failedPartner).Reason.Contains("搭档=Failed") && LiveHintEvaluator.EvaluateDarkTether(failedPartner).Kind == LiveHintKind.Blocked,
        "搭档读取失败：记录具体角色并阻断，不沿用旧端点");
    Check(!TetherProjectionBuilder.Build(Snap(DuoSlot.Two, none, none, Scan(), Scan(), TetherScan.Unavailable("synthetic synthetic"))).Complete,
        "二号位视角同样要求首领容器可读");
    Check(!TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(T(84, B, L)), Scan(), Scan())).Complete,
        "本机容器声称来源是首领：来源身份不符整份拒绝");
    var directional = Snap(DuoSlot.One, none, none, Scan(T(84, L, B, 7)), Scan(T(9, P, L)), Scan(T(84, B, L, 9), T(376, B, 999), T(84, B, L, 10)));
    var projected = TetherProjectionBuilder.Build(directional);
    Check(projected.Complete && projected.Edges.Any(e => e.Id == 84 && e.Source == DuoRole.Local && e.Target == DuoRole.Boss && e.Progress == 7) &&
          projected.Edges.Any(e => e.Id == 84 && e.Source == DuoRole.Boss && e.Target == DuoRole.Local && e.Progress == 9),
        "两端反向报告分别保留方向；相同定向重复样本去重");
    Check(projected.Edges.Count(e => e.Id == 84 && e.Source == DuoRole.Boss && e.Target == DuoRole.Local) == 1, "同一端点对与方向的重复读数只保留一次");
    Check(projected.Edges.Any(e => e.Id == 376 && e.Source == DuoRole.Boss && e.Target == DuoRole.Unknown), "未知目标端点保留为 Unknown，不丢线也不猜角色");
    Check(DarkLinePolicy.Resolve(projected).State == DarkLineState.Unique && DarkLinePolicy.Resolve(projected).Holder == DuoRole.Local,
        "两头都报告同一玩家时，两个定向仍归同一持线者而非伪造双持线");
    Check(DarkLinePolicy.Resolve(TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(T(84, L, B)), Scan(), Scan()))).Holder == DuoRole.Local,
        "玩家到首领方向也可归一为本机持线");
    var partnerHeld = TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(), Scan(), Scan(T(84, B, P))));
    var partnerReading = DarkLinePolicy.Resolve(partnerHeld);
    Check(partnerReading.State == DarkLineState.Unique && partnerReading.Holder == DuoRole.Partner, "首领到搭档方向识别为搭档持线");
    Check(DarkLinePolicy.Resolve(TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(T(9, L, P)), Scan(), Scan()))).State == DarkLineState.None,
        "只有其他线号的玩家连线不算 TID 84 暗线");
    Check(DarkLinePolicy.Resolve(TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(T(84, L, P)), Scan(), Scan()))).State == DarkLineState.Conflict,
        "玩家到玩家的 TID 84 不允许归给首领暗线");
    Check(DarkLinePolicy.Resolve(TetherProjectionBuilder.Build(Snap(DuoSlot.One, none, none, Scan(), Scan(), Scan(T(84, B, 999))))).State == DarkLineState.Conflict,
        "TID 84 指向未知对象：冲突不当本机/搭档无暗线");
    Check(DarkLinePolicy.Resolve(new TetherProjection(false, new[] { new DuoDirectedTether(84, 0, DuoRole.Boss, DuoRole.Local) }, "incomplete")).State == DarkLineState.Unknown,
        "不完整投影即使残留边也绝不输出 Unique");
}

Section("C3 线端 + 3619 联合提示：只说明本帧资格，不伪造受击/换手");
{
    const ulong L = 111, P = 222, B = 333;
    TetherSample T(ushort id, ulong src, ulong dst, byte progress = 0) => new(id, progress, src, dst);
    TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);
    var down = new List<ObservedStatus> { new(3619, 0, 8f) };
    var none = new List<ObservedStatus>();
    ObservedPlayer Player(ulong cid, bool local, List<ObservedStatus>? st, TetherScan? scan) =>
        new(cid, local ? L : P, local ? 11UL : 22UL, local, true, true, new(local ? 1 : 2, 0), 100, 100, 0, false, st, scan);
    ObservationSnapshot Snap(DuoSlot localSlot, List<ObservedStatus>? one, List<ObservedStatus>? two,
        TetherScan? localScan, TetherScan? partnerScan, TetherScan? bossScan, BossProfile? profile = null)
    {
        var b = profile ?? pari;
        var local = Player(10, true, localSlot == DuoSlot.One ? one : two, localScan);
        var partner = Player(20, false, localSlot == DuoSlot.One ? two : one, partnerScan);
        var target = new ObservedTarget(B, 33, 0x4A6D, 0x4A6D, true, true, new(0, 0), 0, false, 100000, 100000, bossScan);
        return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", target, "", new BossMatch(true, b, "ok"),
            new PartyResolution(true, true, localSlot, localSlot.Other(), new PartyMember(20, P, false, true, true), "ok"),
            new[] { local, partner }, "");
    }

    Check(LiveHintEvaluator.EvaluateDarkTether(null).Kind == LiveHintKind.None, "未观察不出暗线提示");
    Check(LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(), Scan(), Scan(), darya)).Kind == LiveHintKind.None,
        "非帕里模块不解释 TID 84");
    Check(LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(), Scan(), Scan())).Kind == LiveHintKind.None &&
          !LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(), Scan(), Scan())).Headline.Contains("可承接"),
        "完整投影无 TID 84 时暗线评估不出资格提示，只由 3619 风险提示给出警告");
    var localHeldDown = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(), Scan(), Scan(T(84, B, L))));
    Check(localHeldDown.Kind == LiveHintKind.Action && localHeldDown.Headline.Contains("你持线且仍有 3619") && localHeldDown.Detail.Contains("唯一具备状态条件") &&
          localHeldDown.Detail.Contains("不宣布交接成功") && localHeldDown.Detail.Contains("不提供路线或时间点"),
        "本机持线且有 3619、搭档无：只指向当前唯一具备状态条件的搭档，不宣布交接");
    var partnerHeldDown = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, none, down, Scan(), Scan(), Scan(T(84, B, P))));
    Check(partnerHeldDown.Kind == LiveHintKind.Action && partnerHeldDown.Headline.Contains("搭档持线且仍有 3619") && partnerHeldDown.Detail.Contains("你当前没有 3619") &&
          partnerHeldDown.Detail.Contains("只有你实际读到线端变为自己") && partnerHeldDown.Detail.Contains("不要当作已经接手"),
        "搭档持线且有 3619、本机无：本机是当前唯一具备状态条件者，但必须实际读到端点改变");
    var localHeldHealthyInfo = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.Two, none, none, Scan(T(84, L, B)), Scan(), Scan()));
    Check(localHeldHealthyInfo.Kind == LiveHintKind.Blocked && localHeldHealthyInfo.Detail.Contains("尚未接入 45475") && localHeldHealthyInfo.Detail.Contains("不据此宣布由谁承受"),
        "持线者无 3619 双方均无状态：报告当前端点但拒绝只凭状态决定下一刀");
    var holderHealthy = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(), Scan(), Scan(T(84, B, P))));
    Check(holderHealthy.Kind == LiveHintKind.Action && holderHealthy.Headline.Contains("搭档持线且当前无 3619") && holderHealthy.Headline.Contains("应由持线者保留这一刀") &&
          holderHealthy.Detail.Contains("不要让仍带 3619 的你抢线或承接"),
        "搭档持线无暗抗、本机仍有暗抗：要求由持线者保留，本机不抢线");
    var localHolderHealthy = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.Two, down, none, Scan(T(84, L, B)), Scan(), Scan()));
    Check(localHolderHealthy.Kind == LiveHintKind.Action && localHolderHealthy.Headline.Contains("你持线且当前无 3619") && localHolderHealthy.Headline.Contains("应由持线者保留这一刀") &&
          localHolderHealthy.Detail.Contains("搭档仍带 3619、当前不能承受下一刀") && localHolderHealthy.Detail.Contains("不要让仍带 3619 的搭档抢线或承接") && localHolderHealthy.Detail.Contains("保持由当前持线者处理这一刀"),
        "玩家到首领方向正常识别，二号位本机持线无暗抗、搭档仍有暗抗：保留给本机");
    var bothDown = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, down, Scan(), Scan(), Scan(T(84, B, L))));
    Check(bothDown.Kind == LiveHintKind.Blocked && bothDown.Headline.Contains("双方都有 3619") && !bothDown.Headline.Contains("唯一可承接") && bothDown.Detail.Contains("不要为了交接碰线或抢线"),
        "双方仍有 3619：拒绝交线建议");
    var bothClear = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, none, none, Scan(), Scan(), Scan(T(84, B, L))));
    Check(bothClear.Kind == LiveHintKind.Blocked && bothClear.Headline.Contains("双方均无 3619") && bothClear.Detail.Contains("尚未接入 45475"),
        "双方都无 3619 且持线：不把状态缺省当首刀或已可换手");
    var statusUnknown = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, null, none, Scan(), Scan(), Scan(T(84, B, L))));
    Check(statusUnknown.Kind == LiveHintKind.Blocked && statusUnknown.Headline.Contains("状态列表读取失败"), "已采线但状态读取失败：阻断资格判断");
    var partnerScanMissing = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(), null, Scan(T(84, B, L))));
    Check(partnerScanMissing.Kind == LiveHintKind.Blocked && partnerScanMissing.Headline.Contains("读取不完整") && partnerScanMissing.Detail.Contains("不沿用旧端点"),
        "任一视角未采集：不凭本机单侧看似确定的端点输出资格提示");
    var liveHeld = Snap(DuoSlot.One, down, none, Scan(T(84, L, B)), Scan(), Scan());
    var withDeadLocal = liveHeld with { Players = liveHeld.Players.Select(p => p.IsLocal ? p with { IsAlive = false } : p).ToArray() };
    var deadHint = LiveHintEvaluator.EvaluateDarkTether(withDeadLocal);
    Check(deadHint.Kind == LiveHintKind.Blocked && deadHint.Headline.Contains("存活/可见前景不完整") && deadHint.Detail.Contains("不沿用旧线"),
        "即使快照人为残留成功线扫描，角色死亡时也不输出持线资格，不沿用旧线");
    var conflict = LiveHintEvaluator.EvaluateDarkTether(Snap(DuoSlot.One, down, none, Scan(T(84, L, B)), Scan(), Scan(T(84, B, P))));
    Check(conflict.Kind == LiveHintKind.Blocked && conflict.Headline.Contains("端点冲突") && conflict.Headline.Contains("不分配交接"),
        "同时出现两个玩家端：阻断，不把多条线当交接");
    var onlyRisk = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, down, none, Scan(), Scan(), Scan(T(84, B, L))));
    Check(onlyRisk.Count == 2 && onlyRisk[0].Code == "C3-dark-resistance" && onlyRisk[1].Code == "C3-dark-tether" &&
          onlyRisk.All(h => h.Kind == LiveHintKind.Blocked) && onlyRisk.All(h => h.Headline.Contains("已停用")),
        "本机 3619 与当前暗线旧实时提示均降级为 Blocked，不给出接刀或保留动作");
    var blockedWithC4 = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, new() { new(3619, 0, 8), new(4615, 0, 8) }, new() { new(3619, 0, 8), new(4615, 0, 8) }, Scan(), Scan(), Scan(T(84, B, L))));
    Check(blockedWithC4.Count == 3 && blockedWithC4.Any(h => h.Code == "C3-dark-tether" && h.Kind == LiveHintKind.Blocked) &&
          blockedWithC4.Any(h => h.Code == "C3-dark-resistance" && h.Kind == LiveHintKind.Blocked) &&
          blockedWithC4.Any(h => h.Code == "C4-curse-status" && h.Kind == LiveHintKind.Action),
        "暗线阻断仍保留 C4 提示；旧 3619 与暗线提示均 Blocked，三条同帧显示且暗线读数不冒充换手动作");
    var collectedNoTether = Snap(DuoSlot.One, none, none, Scan(), Scan(), Scan());
    var noTetherAll = LiveHintEvaluator.EvaluateAll(collectedNoTether);
    Check(noTetherAll.Count == 1 && noTetherAll[0].Kind == LiveHintKind.None && LiveHintEvaluator.EvaluateDarkTether(collectedNoTether).Kind == LiveHintKind.None,
        "完整读到无暗线且无其他状态：只给通用暂无提示，不报阻断");
}

Section("C2 TID 9 束缚链：只确认两名玩家之间的关系，不判断安全半场/脱链时刻");
{
    const ulong L = 111, P = 222, B = 333;
    TetherSample T(ushort id, ulong src, ulong dst, byte progress = 0) => new(id, progress, src, dst);
    TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);
    var none = new List<ObservedStatus>();
    ObservedPlayer Player(ulong cid, bool local, List<ObservedStatus>? st, TetherScan? scan, bool alive = true, bool visible = true) =>
        new(cid, local ? L : P, local ? 11UL : 22UL, local, alive, visible, new(local ? 1 : 2, 0), alive ? 100U : 0U, 100, 0, false, st, scan);
    ObservationSnapshot Snap(DuoSlot localSlot, TetherScan? localScan, TetherScan? partnerScan, TetherScan? bossScan,
        BossProfile? profile = null, bool localAlive = true, bool partnerAlive = true, bool localVisible = true, bool partnerVisible = true,
        bool targetAlive = true, bool targetTargetable = true)
    {
        var b = profile ?? pari;
        var local = Player(10, true, none, localScan, localAlive, localVisible);
        var partner = Player(20, false, none, partnerScan, partnerAlive, partnerVisible);
        var target = new ObservedTarget(B, 33, 0x4A6D, 0x4A6D, targetAlive, targetTargetable, new(0, 0), 0, false, targetAlive ? 100000U : 0U, 100000, bossScan);
        return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", target, "", new BossMatch(true, b, "ok"),
            new PartyResolution(true, true, localSlot, localSlot.Other(), new PartyMember(20, P, false, true, true), "ok"),
            new[] { local, partner }, "");
    }

    Check(LiveHintEvaluator.EvaluateConstraintChain(null).Kind == LiveHintKind.None, "未观察不出束缚链提示");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), darya)).Kind == LiveHintKind.None,
        "非帕里模块不解释 TID 9");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, null, null, null)).Kind == LiveHintKind.None,
        "没有进入线扫描：不把未采集误报为断链/读取失败");
    var localToPartner = LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P, 4)), Scan(), Scan()));
    Check(localToPartner.Kind == LiveHintKind.Action && localToPartner.Headline.Contains("实际读到 TID 9 连接两名玩家") &&
          localToPartner.Detail.Contains("不是 C3 暗线") && localToPartner.Detail.Contains("朝相反方向拉开") && localToPartner.Detail.Contains("脱链后立刻停止继续向墙移动") &&
          localToPartner.Detail.Contains("不判断安全半场") && localToPartner.Detail.Contains("不规定断链距离") && localToPartner.Detail.Contains("不宣布已经脱链"),
        "本机出线到搭档：确认束缚链，只说明反向拉开/脱链即停，不越权给安全缝或断链距离");
    var partnerToLocal = LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.Two, Scan(), Scan(T(9, P, L)), Scan()));
    Check(partnerToLocal.Kind == LiveHintKind.Action && partnerToLocal.Detail.Contains("朝相反方向拉开"),
        "只有搭档出线到本机（一号位/二号位视角均可）仍判两人成链");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(T(9, P, L)), Scan())).Kind == LiveHintKind.Action,
        "两端互相报告 TID 9：仍是同一条两人链，不报端点冲突");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(355, L, P)), Scan(), Scan())).Kind == LiveHintKind.None,
        "TID 355 飞毯辅助线不算束缚链");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(84, L, B)), Scan(), Scan())).Kind == LiveHintKind.None,
        "C3 暗线 TID 84 不误报为 C2 束缚链");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(), Scan(), Scan())).Kind == LiveHintKind.None,
        "三份容器完整且无 TID 9：才返回暂无束缚链提示");
    var localToBoss = LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, B)), Scan(), Scan()));
    Check(localToBoss.Kind == LiveHintKind.Blocked && localToBoss.Headline.Contains("端点异常") && localToBoss.Detail.Contains("保留 BossMod 原生锁链提示"),
        "TID 9 指向首领：端点异常阻断，不改称两人束缚链");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, P, 999)), Scan(), Scan())).Kind == LiveHintKind.Blocked,
        "TID 9 指向未知对象：阻断");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P), T(9, B, 999)), Scan(), Scan())).Kind == LiveHintKind.Blocked,
        "合法两人链混合不可归属 TID 9：整体阻断，不挑一条看似正常的输出");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), profile: darya)).Kind == LiveHintKind.None,
        "即使线号碰巧相同，非帕里模块/策略也不输出");
    var failedScan = LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), TetherScan.Failed("synthetic"), Scan()));
    Check(failedScan.Kind == LiveHintKind.Blocked && failedScan.Headline.Contains("读取不完整") && failedScan.Detail.Contains("不等于没有锁链") && failedScan.Detail.Contains("不沿用旧端点"),
        "任一副本角色容器读取失败：即使本机看到 TID 9 也阻断，不沿用旧端点");
    var dead = LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), localAlive: false));
    Check(dead.Kind == LiveHintKind.Blocked && dead.Headline.Contains("存活/可见前景不完整"),
        "本机死亡：遗留 TID 9 不继续输出束缚链建议");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), partnerAlive: false)).Kind == LiveHintKind.Blocked, "搭档死亡：不启用双人束缚链");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), partnerVisible: false)).Kind == LiveHintKind.Blocked, "搭档当前不可见：阻断");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), targetAlive: false)).Kind == LiveHintKind.Blocked, "首领已死亡：不沿用遗留束缚链");
    Check(LiveHintEvaluator.EvaluateConstraintChain(Snap(DuoSlot.One, Scan(T(9, L, P)), Scan(), Scan(), targetTargetable: false)).Kind == LiveHintKind.Blocked, "首领不可选中：阻断");
}

Section("C2 Fire of Victory 45518：只从当前首领实际读条识别单人远离");
{
    const ulong L = 111, P = 222, B = 333;
    var down = new List<ObservedStatus> { new(3619, 0, 8f) };
    var none = new List<ObservedStatus>();
    TetherSample T(ushort id, ulong src, ulong dst, byte progress = 0) => new(id, progress, src, dst);
    TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);
    ObservationSnapshot Snap(DuoSlot localSlot, uint targetCast, bool targetCasting, uint targetBase = 0x4A6D,
        bool targetAlive = true, bool targetTargetable = true, TetherScan? localScan = null, TetherScan? partnerScan = null, TetherScan? bossScan = null,
        List<ObservedStatus>? one = null, List<ObservedStatus>? two = null)
    {
        var local = new ObservedPlayer(10, L, 11, true, true, true, new(1, 0), 100, 100, 0, false, localSlot == DuoSlot.One ? one : two, localScan);
        var partner = new ObservedPlayer(20, P, 22, false, true, true, new(2, 0), 100, 100, 0, false, localSlot == DuoSlot.One ? two : one, partnerScan);
        var target = new ObservedTarget(B, 33, targetBase, targetBase, targetAlive, targetTargetable, new(0, 0), targetCast, targetCasting, targetAlive ? 100000U : 0U, 100000, bossScan);
        return new ObservationSnapshot(7, 1, 100, true, pari.ModuleType, "", target, "", new BossMatch(true, pari, "ok"),
            new PartyResolution(true, true, localSlot, localSlot.Other(), new PartyMember(20, P, false, true, true), "ok"), new[] { local, partner }, "");
    }

    Check(LiveHintEvaluator.EvaluateFireOfVictory(null).Kind == LiveHintKind.None, "未观察不出单点远离提示");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45518, true, targetBase: 0x4A6D) with { Match = new BossMatch(false, null, "no") }).Kind == LiveHintKind.None,
        "未确认帕里双人队：即使目标读条 ID 巧合为 45518 也不启用");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45518, true, targetBase: 0x4A74)).Kind == LiveHintKind.None,
        "读条者不是帕里本体（例如飞毯）：不把其他对象的 45518 当本条");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45518, false)).Kind == LiveHintKind.None,
        "仅保留上次 CastActionId 但 IsCasting=false：不报正在读条");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45520, true)).Kind == LiveHintKind.None,
        "正在读条其他技能（如 Paris’ Curse 45520）：不误报 Fire of Victory");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45518, true, targetAlive: false)).Kind == LiveHintKind.None,
        "死亡首领不报单点远离");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45518, true, targetTargetable: false)).Kind == LiveHintKind.None,
        "不可选中首领不报单点远离");
    var cast = LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.One, 45518, true));
    Check(cast.Kind == LiveHintKind.Action && cast.Headline.Contains("45518") && cast.Headline.Contains("不是双人分摊") &&
          cast.Detail.Contains("点名单人的圆形远离") && cast.Detail.Contains("被点者远离搭档") && cast.Detail.Contains("另一人不要贴过去") &&
          cast.Detail.Contains("本次施法目标未读取") && cast.Detail.Contains("不宣布谁被点名") &&
          cast.Detail.Contains("只以 BossMod 原生标记/绘图及实际结算为准") && cast.Detail.Contains("原生避险"),
        "帕里本体正在读条 45518 且本次未读施法目标：确认单人圆形远离、非分摊；不虚报被点者");
    var castFromTwo = LiveHintEvaluator.EvaluateFireOfVictory(Snap(DuoSlot.Two, 45518, true));
    Check(castFromTwo.Kind == LiveHintKind.Action && castFromTwo.Headline == cast.Headline, "二号位视角同样从首领实际读条得到提示");
    var all = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, 45518, true, localScan: Scan(T(9, L, P)), partnerScan: Scan(), bossScan: Scan(T(84, B, L)), one: down, two: none));
    Check(all.Count == 4 && all.Any(h => h.Code == "C3-dark-resistance" && h.Kind == LiveHintKind.Blocked) &&
          all.Any(h => h.Code == "C3-dark-tether" && h.Kind == LiveHintKind.Blocked) &&
          all.Any(h => h.Code == "C2-charmed-chain" && h.Kind == LiveHintKind.Action) &&
          all.Any(h => h.Code == "C2-fire-of-victory" && h.Kind == LiveHintKind.Action),
        "C2 单点远离与 C2 束缚链保持 Action，旧 C3 暗抗与暗线实时提示同帧降级 Blocked，四条互不覆盖");
    var noScan = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, 45518, true, one: none, two: none));
    Check(noScan.Count == 1 && noScan[0].Code == "C2-fire-of-victory" && noScan[0].Kind == LiveHintKind.Action,
        "尚未采线时仍可只凭首领实际读条显示 45518；不会顺带声称存在/不存在锁链");
}

Section("C2 Fire of Victory 施法目标归属：只按实际对象 ID 指认，空/异常目标阻断");
{
    const ulong L = 111, P = 222, B = 333;
    ObservationSnapshot Snap(ulong? castTarget, uint cast = 45518, bool casting = true, DuoSlot localSlot = DuoSlot.One,
        bool partnerAlive = true, bool partnerVisible = true, bool localAlive = true, bool localVisible = true,
        ulong localObjectId = L, ulong partnerObjectId = P, Planar? localPos = null, Planar? partnerPos = null, bool recognized = true)
    {
        var none = new List<ObservedStatus>();
        var local = new ObservedPlayer(10, localObjectId, 11, true, localAlive, localVisible, localPos ?? new(1, 0), localAlive ? 100U : 0U, 100, 0, false, none);
        var partner = new ObservedPlayer(20, partnerObjectId, 22, false, partnerAlive, partnerVisible, partnerPos ?? new(2, 0), partnerAlive ? 100U : 0U, 100, 0, false, none);
        var target = new ObservedTarget(B, 33, 0x4A6D, 0x4A6D, true, true, new(0, 0), cast, casting, 100000, 100000, null, castTarget);
        return new ObservationSnapshot(7, 1, 100, true, pari.ModuleType, "", target, "", new BossMatch(recognized, recognized ? pari : null, "ok"),
            new PartyResolution(true, true, localSlot, localSlot.Other(), new PartyMember(20, P, false, partnerAlive, partnerVisible), "ok"), new[] { local, partner }, "");
    }

    var localMarked = LiveHintEvaluator.EvaluateFireOfVictory(Snap(L));
    Check(localMarked.Kind == LiveHintKind.Action && localMarked.Headline.Contains("你被 45518 点名") && localMarked.MarkedSlot == DuoSlot.One &&
          localMarked.Detail.Contains("你被读为本帧 45518 的施法目标") && localMarked.Detail.Contains("半径 4") && localMarked.Detail.Contains("让搭档处于以你为中心的半径 4 之外") &&
          localMarked.Detail.Contains("不是对结算时是否命中或已经安全的保证") && localMarked.MeasuredDistance == 1 &&
          localMarked.Detail.Contains("中心平面距离约 1.0") && localMarked.Detail.Contains("尚未超过 4"),
        "实际读到目标对象 ID=本机：明确指出你被点名、应远离搭档，并报告双方可见时当前中心距离未超过 4");
    var localMarkedSlotTwo = LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, localSlot: DuoSlot.Two));
    Check(localMarkedSlotTwo.MarkedSlot == DuoSlot.Two && localMarkedSlotTwo.Headline.Contains("你被 45518 点名") && localMarkedSlotTwo.Detail.StartsWith("你被读为本帧"),
        "二号位视角本机被点名：标记仍绑定本机固定槽位二号，不因姓名或槽位反转被认成搭档");
    var alreadyApart = LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, localPos: new(0, 0), partnerPos: new(5, 0)));
    Check(alreadyApart.MeasuredDistance == 5 && alreadyApart.Detail.Contains("中心平面距离约 5.0") && alreadyApart.Detail.Contains("当前读数已大于 4") && alreadyApart.Detail.Contains("继续保持分开"),
        "本机被点名且当前距离大于 4：只报告实测已超过阈值，仍提醒继续保持分开");
    var boundary = LiveHintEvaluator.EvaluateFireOfVictory(Snap(P, localPos: new(0, 0), partnerPos: new(4, 0)));
    Check(boundary.MeasuredDistance == 4 && boundary.Detail.Contains("尚未超过 4") && !boundary.Detail.Contains("已大于 4"),
        "距离恰为 4：不谎称已经严格大于 4");
    var partnerMarked = LiveHintEvaluator.EvaluateFireOfVictory(Snap(P));
    Check(partnerMarked.Kind == LiveHintKind.Action && partnerMarked.Headline.Contains("搭档被 45518 点名") && partnerMarked.Headline.Contains("你应离开搭档周围") &&
          partnerMarked.MarkedSlot == DuoSlot.Two && partnerMarked.Detail.Contains("搭档被读为本帧") && partnerMarked.Detail.Contains("你应主动离开搭档周围") &&
          partnerMarked.Detail.Contains("不要追着搭档贴过去") && partnerMarked.MeasuredDistance == 1,
        "实际读到目标对象 ID=搭档：点名者标记为搭档槽位，本机得到远离搭档、不要追逐的明确职责");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(P, localSlot: DuoSlot.Two)).MarkedSlot == DuoSlot.One, "二号位视角搭档被点名：点名者标为一号位");
    var partnerHidden = LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, partnerVisible: false));
    Check(partnerHidden.Kind == LiveHintKind.Action && partnerHidden.MeasuredDistance == null && !partnerHidden.Detail.Contains("实测"),
        "目标身份仍可读但搭档不可见：保留点名职责，不给默认/旧坐标距离");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, partnerAlive: false)).MeasuredDistance == null, "搭档死亡：不计算点名者与搭档的中心距离");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, localVisible: false)).MeasuredDistance == null, "本机不可见：不计算中心距离");
    var zeroTarget = LiveHintEvaluator.EvaluateFireOfVictory(Snap(0));
    Check(zeroTarget.Kind == LiveHintKind.Blocked && zeroTarget.Headline.Contains("施法目标为空") && zeroTarget.Detail.Contains("不能判断你或搭档谁被点名") &&
          zeroTarget.MarkedSlot == null && zeroTarget.MeasuredDistance == null,
        "读到 45518 但目标对象 ID=0：阻断点名归属，不假定分摊或靠自己猜");
    var otherTarget = LiveHintEvaluator.EvaluateFireOfVictory(Snap(999));
    Check(otherTarget.Kind == LiveHintKind.Blocked && otherTarget.Headline.Contains("不属于当前两名真实队员") && otherTarget.MarkedSlot == null &&
          otherTarget.Detail.Contains("不能据此指定移动或分摊"),
        "目标 ID 指向其他对象：阻断，不改认成任一玩家");
    var duplicateIds = LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, localObjectId: L, partnerObjectId: L));
    Check(duplicateIds.Kind == LiveHintKind.Blocked && duplicateIds.Headline.Contains("对象身份不完整"), "两名玩家对象 ID 重复：无法归属目标则阻断");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, localObjectId: 0, partnerObjectId: P)).Kind == LiveHintKind.Blocked, "本机对象 ID 为空：不凭读取偶然相等归属");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(999, cast: 45520)).Kind == LiveHintKind.None, "其他技能读条上残留的非队员目标不触发 45518 提示");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, casting: false)).Kind == LiveHintKind.None, "仅残留 CastTarget 而 IsCasting=false：不报点名");
    Check(LiveHintEvaluator.EvaluateFireOfVictory(Snap(L, recognized: false)).Kind == LiveHintKind.None, "未确认真实深读帕里队伍：即使目标 ID 匹配也不指认点名");

    Check(LiveHintEvaluator.DescribeCastTargetRole(null) == "unknown" && LiveHintEvaluator.DescribeCastTargetRole(Snap(null) with { Target = null }) == "unknown", "日志目标角色：无快照/无目标为 unknown");
    Check(LiveHintEvaluator.DescribeCastTargetRole(Snap(null)) == "not-read", "日志目标角色：未读施法目标与空目标分开，为 not-read");
    Check(LiveHintEvaluator.DescribeCastTargetRole(Snap(0)) == "none", "日志目标角色：读到空目标为 none");
    Check(LiveHintEvaluator.DescribeCastTargetRole(Snap(L)) == "local" && LiveHintEvaluator.DescribeCastTargetRole(Snap(P)) == "partner" &&
          LiveHintEvaluator.DescribeCastTargetRole(Snap(999)) == "other", "日志目标角色：只输出 local/partner/other，不输出原始对象 ID");
    Check(LiveHintEvaluator.DescribeCastTargetRole(Snap(L, recognized: false)) == "unbound", "日志目标角色：未确认绑定真实双人队时为 unbound");
    var log = new ObservationLogRecord("observe", "0.11.0", 1, 1, 0, pari.ModuleType, true, "", "pari", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", TargetCastId: 45518, TargetCasting: true, TargetCastTargetRole: LiveHintEvaluator.DescribeCastTargetRole(Snap(L)));
    var json = JsonSerializer.Serialize(log);
    Check(json.Contains("\"TargetCastTargetRole\":\"local\"") && json.Contains("\"TargetCastId\":45518") && !json.Contains("111") && !json.Contains("222"),
        "脱敏日志可记录施法目标角色 local，同时不含原始玩家对象 ID");
    var blockedAll = LiveHintEvaluator.EvaluateAll(Snap(0));
    Check(blockedAll.Count == 1 && blockedAll[0].Code == "C2-fire-of-victory" && blockedAll[0].Kind == LiveHintKind.Blocked,
        "目标归属异常时仍显示阻断项，不悄悄退回普通提醒或通用暂无提示");
}

Section("T17 原生输出准入预检：只读信号的严格三态与未授权边界");
{
    var clear = new NativeOutputSignals(false, false, false, false, false, false, false, false);
    var unknown = NativeOutputGuard.Evaluate(null);
    Check(unknown.Verdict == NativeOutputVerdict.Unknown && unknown.Reason.Contains("尚未取得") && unknown.Present.Count == 0,
        "未观察/未取得信号为 Unknown，不当成无停手条件");
    var allUnknown = NativeOutputGuard.Evaluate(NativeOutputSignals.Unknown);
    Check(allUnknown.Verdict == NativeOutputVerdict.Unknown && allUnknown.Unread.Count == 8 && allUnknown.Reason.Contains("未读全") && allUnknown.Reason.Contains("未知不得当作可输出"),
        "八个信号全部未读到：Unknown 并逐类列为未读，不当成 Clear");
    var allClear = NativeOutputGuard.Evaluate(clear);
    Check(allClear.Verdict == NativeOutputVerdict.Clear && allClear.Present.Count == 0 && allClear.Unread.Count == 0 &&
          allClear.Reason.Contains("仅表示未发现原生停手条件") && allClear.Reason.Contains("不代表已授权派发"),
        "八个信号均为明确否：只读预检 Clear，同时保留不等于派发授权的边界");
    var singleUnknown = NativeOutputGuard.Evaluate(clear with { Navigating = null });
    Check(singleUnknown.Verdict == NativeOutputVerdict.Unknown && singleUnknown.Unread.Count == 1 && singleUnknown.Unread[0] == "原生寻路中" && !singleUnknown.Reason.Contains("原生机制停读条"),
        "仅寻路信号未读到：Unknown 且只标记该未知项");
    var noneButUnknown = NativeOutputGuard.Evaluate(new NativeOutputSignals(true, null, null, null, null, null, null, null));
    Check(noneButUnknown.Verdict == NativeOutputVerdict.Blocked && noneButUnknown.Present.SequenceEqual(new[] { "原生机制停读条" }) && noneButUnknown.Unread.Count == 7,
        "读到任一明确停手信号即 Blocked，即使其余信号未知；不要求先证明全量可读");
    foreach (var (name, signals, label) in new[]
    {
        ("原生机制停读条", clear with { CancelCastMechanic = true }, "原生机制停读条"),
        ("原生其他停读条", clear with { CancelCastOther = true }, "原生其他停读条"),
        ("AI 机制停读条", clear with { AICancelCastMechanic = true }, "AI 机制停读条"),
        ("AI 其他停读条", clear with { AICancelCastOther = true }, "AI 其他停读条"),
        ("BossMod 非手动动作队列", clear with { NonManualActionQueue = true }, "BossMod 非手动动作队列"),
        ("强制移动或禁止读条", clear with { ForcedMovementOrHold = true }, "强制移动或禁止读条"),
        ("原生移动请求", clear with { MoveRequested = true }, "原生移动请求"),
        ("原生寻路中", clear with { Navigating = true }, "原生寻路中"),
    })
    {
        var each = NativeOutputGuard.Evaluate(signals);
        Check(each.Verdict == NativeOutputVerdict.Blocked && each.Present.SequenceEqual(new[] { label }) && each.Reason.Contains(label) && each.Reason.Contains("不得派发"),
            "单独出现即阻断：" + name);
    }
    var mixed = NativeOutputGuard.Evaluate(new NativeOutputSignals(false, true, null, false, true, null, false, false));
    Check(mixed.Verdict == NativeOutputVerdict.Blocked && mixed.Present.SequenceEqual(new[] { "原生其他停读条", "BossMod 非手动动作队列" }) &&
          mixed.Unread.SequenceEqual(new[] { "AI 机制停读条", "强制移动或禁止读条" }) && mixed.Reason.Contains("原生其他停读条、BossMod 非手动动作队列"),
        "混合三态：优先报告已读到的停手信号并保留未读项，不把未读当否");
    var views = clear.Views();
    Check(views.Count == 8 && views.Select(v => v.Label).Distinct().Count() == 8 && views[0].Label == "原生机制停读条" && views[7].Label == "原生寻路中",
        "八个公开信号有固定顺序与唯一中文标签");
    var map = new NativeOutputSignals(true, false, null, false, true, false, null, false).ToLogMap();
    Check(map.Count == 8 && map["CancelCastMechanic"] == true && map["CancelCastOther"] == false && map["AICancelCastMechanic"] == null &&
          map["NonManualActionQueue"] == true && map["MoveRequested"] == null && map["Navigating"] == false,
        "原生日志映射保留 true/false/null 三态与固定键名");
    Check(NativeOutputGuard.Display(true).Contains("是") && NativeOutputGuard.Display(false) == "否" && NativeOutputGuard.Display(null) == "未读到",
        "面板对三态使用不同文案");
    var nativeLog = new ObservationLogRecord("local-observation", "0.11.0", 1, 1, 0, pari.ModuleType, true, "", "pari", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", NativeOutputVerdict: mixed.Verdict.ToString(), NativeOutputReason: mixed.Reason,
        NativeOutputSignals: map);
    var nativeJson = JsonSerializer.Serialize(nativeLog);
    Check(nativeJson.Contains("\"NativeOutputVerdict\":\"Blocked\"") && nativeJson.Contains("\"NativeOutputReason\"") &&
          nativeJson.Contains("\"CancelCastMechanic\":true") && nativeJson.Contains("\"AICancelCastMechanic\":null") && nativeJson.Contains("\"NonManualActionQueue\":true"),
        "脱敏日志记录原生预检结论和三态信号，null 不被序列化成 false");
}

Section("T18 内置核心只读探测：显式、手动初始化与条件式求值");
{
    var clear = NativeOutputGuard.Evaluate(new NativeOutputSignals(false, false, false, false, false, false, false, false));
    var blocked = NativeOutputGuard.Evaluate(new NativeOutputSignals(true, false, false, false, false, false, false, false));
    var unknown = NativeOutputGuard.Evaluate(new NativeOutputSignals(false, false, false, false, false, false, false, null));
    var ready = RotationProbePolicy.Evaluate(true, true, true, true, true, true, clear);
    Check(ready.ShouldSample && ready.State == RotationProbeState.Sample && ready.Reason.Contains("只读") && ready.Reason.Contains("不派发"),
        "全部只读条件齐备才进入 Sample，文案不把候选当成已派发");
    var off = RotationProbePolicy.Evaluate(false, true, true, true, true, true, clear);
    Check(!off.ShouldSample && off.State == RotationProbeState.Disabled && off.Reason.Contains("未开启"), "默认开关关闭时不采样");
    var notObserving = RotationProbePolicy.Evaluate(true, false, true, true, true, true, clear);
    Check(!notObserving.ShouldSample && notObserving.State == RotationProbeState.NotObserving, "未进入观察不采样");
    var notAttached = RotationProbePolicy.Evaluate(true, true, false, true, true, true, clear);
    Check(!notAttached.ShouldSample && notAttached.State == RotationProbeState.CoreNotAttached && notAttached.Reason.Contains("不会隐式加载"), "开开关但未手动初始化不自动加载或采样");
    foreach (var (boss, target, duo, label) in new[] { (false, true, true, "未确认首领"), (true, false, true, "目标无效"), (true, true, false, "双人未就绪") })
    {
        var held = RotationProbePolicy.Evaluate(true, true, true, boss, target, duo, clear);
        Check(!held.ShouldSample && held.State == RotationProbeState.WaitingForTarget && held.Reason.Contains("不调用核心"), "只读条件不齐不采样：" + label);
    }
    foreach (var (native, label) in new[] { (blocked, "原生阻断"), (unknown, "原生未读全"), ((NativeOutputAssessment?)null, "没有原生评估") })
    {
        var held = RotationProbePolicy.Evaluate(true, true, true, true, true, true, native);
        Check(!held.ShouldSample && held.State == RotationProbeState.HeldByNative && held.Reason.Contains("不调用核心"), "原生预检不是明确全否就不采样：" + label);
    }
    const ulong bossId = 0xAAAA, localId = 0xBBBB;
    Check(RotationProbePolicy.ClassifyCandidate(0, 0, bossId, localId) == CoreCandidateTarget.None, "零动作表示没有候选，不看成可用输出");
    Check(RotationProbePolicy.ClassifyCandidate(123, 0, bossId, localId) == CoreCandidateTarget.Rejected, "非零动作返回零目标必须拒绝");
    Check(RotationProbePolicy.ClassifyCandidate(123, bossId, bossId, localId) == CoreCandidateTarget.CurrentBoss, "非零动作指向当前首领为允许的候选归属");
    Check(RotationProbePolicy.ClassifyCandidate(456, localId, bossId, localId) == CoreCandidateTarget.LocalPlayer, "非零动作指向本机角色为允许的候选归属");
    Check(RotationProbePolicy.ClassifyCandidate(123, 0xCCCC, bossId, localId) == CoreCandidateTarget.Rejected, "非零动作指向未授权第三目标必须拒绝");
    Check(RotationProbePolicy.ClassifyCandidate(123, bossId, 0, localId) == CoreCandidateTarget.Rejected, "请求首领身份未知时不能归类为当前首领");
    Check(RotationProbePolicy.ClassifyCandidate(123, 0, bossId, 0) == CoreCandidateTarget.Rejected, "返回目标未知时拒绝");
    var reading = new CoreProbeReading(123, 456, "PariTestRotation", "", 1.5f, 0.25f, CoreCandidateTarget.CurrentBoss);
    Check(reading.UsableCandidate && !(reading with { TargetKind = CoreCandidateTarget.Rejected }).UsableCandidate &&
          !(reading with { Action = 0 }).UsableCandidate && !(reading with { TargetKind = CoreCandidateTarget.None }).UsableCandidate,
        "仅非零动作且目标为当前首领或本机角色才可显示为可用候选");
    var probeLog = new ObservationLogRecord("local-observation", "0.12.0", 1, 1, 0, pari.ModuleType, true, "", "pari", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", CoreProbeState: RotationProbeState.Sample.ToString(), CoreProbeAction: reading.Action,
        CoreProbeNextGcd: reading.NextGcd, CoreProbeRotation: reading.Rotation, CoreProbeReason: reading.Reason,
        CoreProbeTargetRole: reading.TargetKind.ToString(), CoreProbeRemaining: reading.Remaining, CoreProbeAhead: reading.Ahead);
    var probeJson = JsonSerializer.Serialize(probeLog);
    Check(probeJson.Contains("\"CoreProbeState\":\"Sample\"") && probeJson.Contains("\"CoreProbeAction\":123") &&
          probeJson.Contains("\"CoreProbeNextGcd\":456") && probeJson.Contains("\"CoreProbeRotation\":\"PariTestRotation\"") &&
          probeJson.Contains("\"CoreProbeTargetRole\":\"CurrentBoss\"") && !probeJson.Contains("AAAA") && !probeJson.Contains("BBBB"),
        "脱敏日志只保存匿名目标归属与候选读数，不含原始目标对象 ID");
    var heldLog = new ObservationLogRecord("local-observation", "0.12.0", 1, 1, 0, pari.ModuleType, true, "", "pari", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", CoreProbeState: RotationProbeState.HeldByNative.ToString());
    var heldJson = JsonSerializer.Serialize(heldLog);
    Check(heldJson.Contains("\"CoreProbeState\":\"HeldByNative\"") && heldJson.Contains("\"CoreProbeAction\":null") && !heldJson.Contains("\"CoreProbeAction\":0"),
        "未采样时日志保留空读数，不伪造零动作或成功候选");
}

Section("T19 原生导航基线：只读遥测的变化分类、未知边界与脱敏日志");
{
    var origin = new Planar(0, 0);
    var trace = new NativeNavigationTrace();
    var unobserved = NativeNavigationView.Unobserved;
    Check(!unobserved.Readable && !unobserved.IdleConfirmed && unobserved.Availability == NativeNavigationAvailability.Unreadable &&
          unobserved.Change == NativeNavigationChange.Unknown && unobserved.DistanceToDestination == null && unobserved.LocalDisplacement == null &&
          unobserved.Text.Contains("尚未观察"), "未开始观察：导航遥测为未读到，不伪造空闲或距离");
    var probeFailed = trace.Observe(NativeNavigationSample.Unread("probe unavailable"));
    Check(!probeFailed.Readable && !probeFailed.IdleConfirmed && probeFailed.Availability == NativeNavigationAvailability.Unreadable &&
          probeFailed.Change == NativeNavigationChange.Unknown && probeFailed.DistanceToDestination == null && probeFailed.Text.Contains("probe unavailable") &&
          probeFailed.Text.Contains("清除旧基线") && probeFailed.Text.Contains("不推断原生未寻路"), "端点失败：导航遥测未读到，不当成无目标");
    var idle1 = trace.Observe(new NativeNavigationSample(true, null, origin));
    Check(idle1.Readable && idle1.IdleConfirmed && idle1.Availability == NativeNavigationAvailability.NoDestination &&
          idle1.Change == NativeNavigationChange.Unknown && idle1.DistanceToDestination == null && idle1.LocalDisplacement == null,
          "首次明确空目标：NoDestination，但无可读基线不比较历史变化");
    var idle2 = trace.Observe(new NativeNavigationSample(true, null, origin));
    Check(idle2.IdleConfirmed && idle2.Change == NativeNavigationChange.Unchanged && idle2.LocalDisplacement == 0f,
          "连续明确空目标：Unchanged，本机位移为零");
    var appeared = trace.Observe(new NativeNavigationSample(true, new Planar(3, 4), origin));
    Check(appeared.Readable && !appeared.IdleConfirmed && appeared.Availability == NativeNavigationAvailability.Destination &&
          appeared.Change == NativeNavigationChange.Appeared && MathF.Abs(appeared.DistanceToDestination!.Value - 5f) < 0.001f,
          "从明确空到出现导航点：Appeared，距离按当前本机平面计算");
    var nudged = trace.Observe(new NativeNavigationSample(true, new Planar(3.05f, 4), origin));
    Check(nudged.Change == NativeNavigationChange.Unchanged && nudged.DistanceToDestination is { } nudgedDistance && MathF.Abs(nudgedDistance - MathF.Sqrt(25.3025f)) < 0.001f,
          "导航点变化不超过 0.1 米：视为未变化，不制造目标抖动");
    var moved = trace.Observe(new NativeNavigationSample(true, new Planar(6, 8), new Planar(1, 0)));
    Check(moved.Change == NativeNavigationChange.Moved && MathF.Abs(moved.DistanceToDestination!.Value - MathF.Sqrt(89f)) < 0.001f &&
          MathF.Abs(moved.LocalDisplacement!.Value - 1f) < 0.001f,
          "导航点变化超过阈值：Moved；距离与位移分别计算");
    var noLocal = trace.Observe(new NativeNavigationSample(true, new Planar(7, 8), new Planar(float.NaN, 0)));
    Check(noLocal.Readable && noLocal.Availability == NativeNavigationAvailability.Destination && noLocal.Change == NativeNavigationChange.Moved &&
          noLocal.DistanceToDestination == null && noLocal.LocalDisplacement == null && noLocal.Text.Contains("本机位置不可用"),
          "仅本机位置非有限：不计算距离或位移，但不把已读到的原生导航点误报为端点失败");
    var cleared = trace.Observe(new NativeNavigationSample(true, null, new Planar(1, 0)));
    Check(cleared.IdleConfirmed && cleared.Change == NativeNavigationChange.Cleared && cleared.DistanceToDestination == null &&
          cleared.LocalDisplacement == null, "从导航点到明确空：Cleared；上次本机位置不可用时不补造位移");
    var idle3 = trace.Observe(new NativeNavigationSample(true, null, new Planar(2, 0)));
    Check(idle3.Change == NativeNavigationChange.Unchanged && MathF.Abs(idle3.LocalDisplacement!.Value - 1f) < 0.001f,
          "读数为空时仍可比较连续本机实际位移，但不把位移归因于原生寻路");
    var lost = trace.Observe(new NativeNavigationSample(false, new Planar(6, 8), new Planar(2, 0), "ipc failed"));
    Check(!lost.Readable && lost.Availability == NativeNavigationAvailability.Unreadable && lost.DistanceToDestination == null && lost.LocalDisplacement == null,
          "已出现目标后再失败：立即清除旧目标基线，不复用上一帧导航点");
    var reappeared = trace.Observe(new NativeNavigationSample(true, new Planar(6, 8), new Planar(1, 0)));
    Check(reappeared.Readable && reappeared.Change == NativeNavigationChange.Unknown && reappeared.DistanceToDestination is not null,
          "失败后的新可读帧：从新基线开始，未知变化不伪报 Appeared/Moved");
    var afterBaselineEmpty = trace.Observe(new NativeNavigationSample(true, null, new Planar(1, 0)));
    Check(afterBaselineEmpty.Change == NativeNavigationChange.Cleared, "新基线之后再次清空：正常报告 Cleared");
    var malformed = trace.Observe(new NativeNavigationSample(true, new Planar(float.NaN, 8), origin));
    Check(!malformed.Readable && !malformed.IdleConfirmed && malformed.Text.Contains("清除旧基线"), "端点返回非有限目标：按未读到阻断遥测，不伪装成明确空闲");
    var afterMalformed = trace.Observe(new NativeNavigationSample(true, new Planar(6, 8), origin));
    Check(afterMalformed.Change == NativeNavigationChange.Unknown, "异常返回值之后旧基线不得恢复");

    var navLog = new ObservationLogRecord("local-observation", "0.13.0", 1, 1, 0, pari.ModuleType, true, "", "pari", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", NativeNavigationAvailability: NativeNavigationAvailability.Destination.ToString(),
        NativeNavigationChange: NativeNavigationChange.Moved.ToString(), NativeNavigationDistance: 9.43f, NativeLocalDisplacement: 1.25f);
    var navJson = JsonSerializer.Serialize(navLog);
    Check(navJson.Contains("\"NativeNavigationAvailability\":\"Destination\"") && navJson.Contains("\"NativeNavigationChange\":\"Moved\"") &&
          navJson.Contains("\"NativeNavigationDistance\":9.43") && navJson.Contains("\"NativeLocalDisplacement\":1.25") &&
          !navJson.Contains("123.456") && !navJson.Contains("987.654"),
          "脱敏日志只写导航状态、变化、距离与位移标量，不含导航点或本机原始坐标");
}

Section("T20 海女 A5：辅助读条只读投影、双分散关系提示与撤销边界");
{
    var unavailableProjection = DaryaCastProjector.Classify(null);
    Check(unavailableProjection.State == LiveCastScanState.Unavailable && unavailableProjection.Spread45811Count == null &&
          unavailableProjection.Unexpected47089Count == null, "没有读条样本：不可用，计数为空而不是零");
    var oneSpread = DaryaCastProjector.Classify(new[]
    {
        new LiveCastSample(111, 45811, true),
        new LiveCastSample(111, 45811, true), // 同一施法者同帧重复出现不能算两份。
        new LiveCastSample(222, 45811, false), // 残留 CastActionId 但不在读条，不算。
        new LiveCastSample(333, 99999, true), // 无关技能不算。
        new LiveCastSample(444, 47089, false)
    });
    Check(oneSpread.State == LiveCastScanState.Ok && oneSpread.Spread45811Count == 1 && oneSpread.Unexpected47089Count == 0,
          "投影只数 IsCasting=true 的目标 ID，并去重同一施法者");
    var twoAndUnexpected = DaryaCastProjector.Classify(new[]
    {
        new LiveCastSample(111, 45811, true), new LiveCastSample(222, 45811, true),
        new LiveCastSample(333, 47089, true), new LiveCastSample(444, 47089, true), new LiveCastSample(444, 47089, true)
    });
    Check(twoAndUnexpected.State == LiveCastScanState.Ok && twoAndUnexpected.Spread45811Count == 2 &&
          twoAndUnexpected.Unexpected47089Count == 2, "两个不同 45811 施法者与两个不同 47089 施法者分别计数");
    var zeroId = DaryaCastProjector.Classify(new[] { new LiveCastSample(111, 45811, true), new LiveCastSample(0, 45811, true) });
    Check(zeroId.State == LiveCastScanState.Failed && zeroId.Spread45811Count == null && zeroId.Unexpected47089Count == null &&
          zeroId.Note.Contains("身份为空"), "相关活跃读条施法者身份为空：整帧失败，不保留部分计数");
    var irrelevantZeroId = DaryaCastProjector.Classify(new[]
    {
        new LiveCastSample(0, 99999, true), new LiveCastSample(0, 45811, false), new LiveCastSample(111, 45811, true)
    });
    Check(irrelevantZeroId.State == LiveCastScanState.Ok && irrelevantZeroId.Spread45811Count == 1,
          "无关技能或未在读条的空身份对象不污染目标读条计数");

    ObservedPlayer P(ulong cid, ulong objectId, bool local, bool alive, bool visible) =>
        new(cid, objectId, objectId + 1, local, alive, visible, new Planar(local ? 0 : 20, 0), 100, 100, 0, false, Array.Empty<ObservedStatus>());
    ObservationSnapshot Ds(DaryaCastObservation? casts, DuoSlot slot = DuoSlot.One, bool ready = true,
        bool localAlive = true, bool localVisible = true, bool partnerAlive = true, bool partnerVisible = true,
        BossProfile? profile = null, bool matched = true, bool includePartner = true, bool includeLocal = true)
    {
        var roster = new[] { P(10, 100, true, localAlive, localVisible), P(20, 200, false, partnerAlive, partnerVisible) };
        var players = new List<ObservedPlayer>();
        if (includeLocal) players.Add(roster[0]);
        if (includePartner) players.Add(roster[1]);
        return new ObservationSnapshot(9, 1, 100, true, (profile ?? darya).ModuleType, "", null, "",
            new BossMatch(matched, profile ?? darya, "ok"),
            new PartyResolution(true, ready, slot, slot.Other(), new PartyMember(20, 200, false, true, true), "ok"),
            players, "", casts);
    }
    DaryaCastObservation Casts(int spread, int unexpected) => new(LiveCastScanState.Ok, spread, unexpected, "");
    var two = Casts(2, 0);
    var hint = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two));
    Check(hint.Kind == LiveHintKind.Action && hint.Code == DaryaLiveHintEvaluator.SwimmingInTheAirCode &&
          hint.Headline.Contains("双分散") && hint.Detail.Contains("不是双人分摊") && hint.Detail.Contains("不要合拢") &&
          hint.Detail.Contains("中心距离大于 15") && hint.Detail.Contains("不指定坐标") && hint.MarkedSlot == null &&
          hint.MeasuredDistance == null, "两份 45811：只提示双分散大圈、别合拢、中心距离大于 15，不给坐标或点名归属");
    var hintSlotTwo = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, DuoSlot.Two));
    Check(hintSlotTwo.Kind == LiveHintKind.Action && hintSlotTwo.Headline == hint.Headline && hintSlotTwo.Detail == hint.Detail,
          "一号位与二号位视角得到相同的双分散关系提示，不分派坐标");
    var allTwo = LiveHintEvaluator.EvaluateAll(Ds(two));
    Check(allTwo.Count == 1 && allTwo[0].Code == DaryaLiveHintEvaluator.SwimmingInTheAirCode && allTwo[0].Kind == LiveHintKind.Action,
          "综合实时提示包含海女 A5 双分散提示，且不被帕里提示覆盖");

    var one = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(1, 0)));
    Check(one.Kind == LiveHintKind.None && one.Detail.Contains("只读到一份") && one.Detail.Contains("不足以确认双分散") &&
          !one.Detail.Contains("不要合拢"), "只读到一份 45811：不报双分散，也不外推靠近或没有机制");
    var zero = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(0, 0)));
    Check(zero.Kind == LiveHintKind.None && zero.Detail.Contains("未读到活跃") && zero.Detail.Contains("不据此判断"),
          "成功读到零个目标读条：不报提示，不推断 A5 已结束或可以合拢");
    var tooMany = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(3, 0)));
    Check(tooMany.Kind == LiveHintKind.Blocked && tooMany.Headline.Contains("数量异常") && !tooMany.Headline.Contains("合拢到"),
          "45811 超过两份：阻断，不套用双人双分散");

    var withdrawn = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(2, 1)));
    Check(withdrawn.Kind == LiveHintKind.Blocked && withdrawn.Headline.Contains("47089") && withdrawn.Headline.Contains("撤销双分散预判") &&
          withdrawn.Detail.Contains("不要继续按 45811") && withdrawn.Detail.Contains("原生分摊/分散") &&
          !withdrawn.Detail.Contains("两人不要合拢"), "双 45811 同时出现 47089：撤销双分散预判，交回原生分摊");
    var unexpectedOnly = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(0, 1)));
    Check(unexpectedOnly.Kind == LiveHintKind.Blocked && unexpectedOnly.Headline.Contains("47089") && unexpectedOnly.Detail.Contains("不判断谁应分摊"),
          "只有 47089：仍阻断并提示交回原生，不因 45811 为零而静默");
    var unexpectedMany = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(2, 2)));
    Check(unexpectedMany.Kind == LiveHintKind.Blocked && unexpectedMany.Headline.Contains("撤销"), "47089 计数大于一仍撤销，不忽略意外读条");

    Check(DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(null).Kind == LiveHintKind.None, "未观察：不出海女 A5 提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, profile: pari)).Kind == LiveHintKind.None &&
          LiveHintEvaluator.EvaluateAll(Ds(two, profile: pari)).All(h => h.Code != DaryaLiveHintEvaluator.SwimmingInTheAirCode),
          "非海女模块：即使合成快照带读条计数也不出 A5 提示，不污染帕里");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, matched: false)).Kind == LiveHintKind.None, "未精确识别模块：不出海女 A5 提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, ready: false)).Kind == LiveHintKind.None, "真实双人队未就绪：不出海女 A5 提示");
    var uncollected = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(null));
    Check(uncollected.Kind == LiveHintKind.None && uncollected.Detail.Contains("未采集") && uncollected.Detail.Contains("不沿用"),
          "本帧未采集：不沿用旧帧，也不把未采集当扫描失败或没有机制");
    var scanUnavailable = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(DaryaCastObservation.Unavailable("synthetic")));
    Check(scanUnavailable.Kind == LiveHintKind.Blocked && scanUnavailable.Headline.Contains("不可用") && scanUnavailable.Detail.Contains("不等于没有点名"),
          "扫描不可用：阻断 A5 提示，不当成安全或零读条");
    var scanFailed = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(DaryaCastObservation.Failed("synthetic")));
    Check(scanFailed.Kind == LiveHintKind.Blocked && scanFailed.Headline.Contains("扫描失败") && scanFailed.Detail.Contains("不沿用上一帧"),
          "扫描失败：阻断 A5 提示，不沿用上一帧");
    var malformedNull = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(new DaryaCastObservation(LiveCastScanState.Ok, null, 0, "")));
    var malformedNegative = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(-1, 0)));
    Check(malformedNull.Kind == LiveHintKind.Blocked && malformedNegative.Kind == LiveHintKind.Blocked &&
          malformedNull.Headline.Contains("结果不完整"), "扫描状态为 Ok 但计数缺失或为负：阻断，不当作零或双分散");
    var deadLocal = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, localAlive: false));
    var hiddenPartner = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, partnerVisible: false));
    var deadPartnerWithUnexpected = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(Casts(2, 1), partnerAlive: false));
    Check(deadLocal.Kind == LiveHintKind.Blocked && deadLocal.Headline.Contains("存活/可见") &&
          hiddenPartner.Kind == LiveHintKind.Blocked && deadPartnerWithUnexpected.Kind == LiveHintKind.Blocked &&
          deadPartnerWithUnexpected.Detail.Contains("不沿用旧读条"), "本机倒地/搭档不可见：不发布双分散行动提示，保留原生避险");
    var missingPartner = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(Ds(two, includePartner: false));
    Check(missingPartner.Kind == LiveHintKind.Blocked && missingPartner.Headline.Contains("搭档快照不完整"), "队伍声称就绪但搭档快照缺失：阻断，不静默当无机制");

    var daryaLog = new ObservationLogRecord("local-observation", "0.14.0", 1, 1, 0, darya.ModuleType, true, "", "darya", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", DaryaCastScan: LiveCastScanState.Ok.ToString(), Spread45811Count: 2, Unexpected47089Count: 0);
    var daryaJson = JsonSerializer.Serialize(daryaLog);
    Check(daryaJson.Contains("\"DaryaCastScan\":\"Ok\"") && daryaJson.Contains("\"Spread45811Count\":2") &&
          daryaJson.Contains("\"Unexpected47089Count\":0") && !daryaJson.Contains("CasterGameObjectId") &&
          !daryaJson.Contains("987654321") && !daryaJson.Contains("123456789"),
          "脱敏日志只写扫描状态和两个读条计数，不写施法者 ID、目标或坐标");
    var failedLog = new ObservationLogRecord("local-observation", "0.14.0", 1, 1, 0, darya.ModuleType, true, "", "darya", "ok", true, true, "one", "two", "ok",
        Array.Empty<ObservationLogActor>(), "", DaryaCastScan: LiveCastScanState.Failed.ToString(), Spread45811Count: null, Unexpected47089Count: null);
    var failedJson = JsonSerializer.Serialize(failedLog);
    Check(failedJson.Contains("\"DaryaCastScan\":\"Failed\"") && failedJson.Contains("\"Spread45811Count\":null") &&
          failedJson.Contains("\"Unexpected47089Count\":null") && !failedJson.Contains("\"Spread45811Count\":0"),
          "失败帧日志计数为 null，不伪造零读条");
}

Section("T21 海女 A4/A6：TID 376/377 双人线距只读提示");
{
    TetherScan Scan(params TetherSample[] values) => TetherScan.Ok(values);
    TetherSample TL(ushort id, ulong target) => new(id, 0, 100, target);
    TetherSample TP(ushort id, ulong target) => new(id, 0, 200, target);
    ObservedPlayer P(ulong cid, ulong oid, bool local, TetherScan? scan, bool alive = true, bool visible = true) =>
        new(cid, oid, oid + 1, local, alive, visible, new Planar(local ? 0 : 25, 0), 100, 100, 0, false,
            Array.Empty<ObservedStatus>(), scan);
    ObservationSnapshot Ds(TetherScan? localScan, TetherScan? partnerScan, TetherScan? bossScan,
        DuoSlot slot = DuoSlot.One, BossProfile? profile = null, bool matched = true, bool ready = true,
        bool localAlive = true, bool localVisible = true, bool partnerAlive = true, bool partnerVisible = true,
        bool includePartner = true, DaryaCastObservation? casts = null)
    {
        var players = new List<ObservedPlayer> { P(10, 100, true, localScan, localAlive, localVisible) };
        if (includePartner) players.Add(P(20, 200, false, partnerScan, partnerAlive, partnerVisible));
        var target = new ObservedTarget(900, 901, 0x4A94, 0x4A94, true, true, new Planar(0, 0), 0, false, 100, 100, bossScan);
        return new ObservationSnapshot(9, 1, 100, true, (profile ?? darya).ModuleType, "", target, "",
            new BossMatch(matched, profile ?? darya, "ok"),
            new PartyResolution(true, ready, slot, slot.Other(), new PartyMember(20, 200, false, true, true), "ok"),
            players, "", casts);
    }
    ObservationSnapshot Full(TetherScan? local, TetherScan? partner, TetherScan? boss = null, DuoSlot slot = DuoSlot.One) =>
        Ds(local, partner, boss ?? Scan(), slot);

    Check(DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(null).Kind == LiveHintKind.None, "未观察：不出海女 A4 拉距提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(), null, profile: pari)).Kind == LiveHintKind.None &&
          LiveHintEvaluator.EvaluateAll(Ds(Scan(TL(376, 200)), Scan(), null, profile: pari)).All(h => h.Code != DaryaLiveHintEvaluator.SeaShacklesCode),
          "非海女模块：即使合成快照有 TID 376 也不出 A4 提示，不污染帕里");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(), null, matched: false)).Kind == LiveHintKind.None,
          "未精确识别海女模块：不出 A4 提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(), null, ready: false)).Kind == LiveHintKind.None,
          "真实双人队未就绪：不出 A4 提示");
    var noTethers = Full(Scan(), Scan());
    var none = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(noTethers);
    Check(none.Kind == LiveHintKind.None && none.Detail.Contains("未读到 TID 376/377") && none.Detail.Contains("不推断"),
          "三份线容器成功读到零条相关线：不出提示，也不推断机制开始/结束/合格/可合拢");
    var unrelated = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(9, 200), TL(84, 900), TL(377 + 100, 200)), Scan()));
    Check(unrelated.Kind == LiveHintKind.None && unrelated.Detail.Contains("未读到 TID 376/377"),
          "其他线号（包括 9、84 与 477）绝不当作海女拉线");

    var bad = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 200)), Scan()));
    Check(bad.Kind == LiveHintKind.Action && bad.Code == DaryaLiveHintEvaluator.SeaShacklesCode &&
          bad.Headline.Contains("376") && bad.Headline.Contains("线距不足") && bad.Headline.Contains("互补") &&
          bad.Detail.Contains("不要继续贴在一起") && bad.Detail.Contains("不指定左右") && bad.Detail.Contains("A6") &&
          bad.Detail.Contains("不按固定距离或秒数") && bad.Detail.Contains("不自行宣布已安全") &&
          bad.MarkedSlot == null && bad.MeasuredDistance == null,
          "本机读到 376：只提示线距不足、沿互补安全方向拉开，不给左右/安全格/固定秒数");
    var badSlotTwo = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 200)), Scan(), slot: DuoSlot.Two));
    Check(badSlotTwo.Kind == LiveHintKind.Action && badSlotTwo.Headline == bad.Headline && badSlotTwo.Detail == bad.Detail,
          "两槽位对 376 得到相同的关系提示，不把拉线误作定身或各自坐标");
    var badPartnerOnly = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(), Scan(TP(376, 100))));
    Check(badPartnerOnly.Kind == LiveHintKind.Action && badPartnerOnly.Headline == bad.Headline,
          "仅搭档容器报告 376→本机：同样识别为两人的线距不足");
    var good = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(377, 200)), Scan()));
    Check(good.Kind == LiveHintKind.Action && good.Code == DaryaLiveHintEvaluator.SeaShacklesCode &&
          good.Headline.Contains("377") && good.Headline.Contains("合格") && good.Headline.Contains("保持拉开") &&
          good.Detail.Contains("不要主动靠近") && good.Detail.Contains("不需要把好线拉断") &&
          good.Detail.Contains("377 若变回 376") && good.Detail.Contains("不要按固定秒数") &&
          good.MarkedSlot == null && good.MeasuredDistance == null,
          "读到 377：只提示当前合格、保持距离、不主动靠近也不要求拉断，不靠剩余时间宣布解除");
    var goodPartner = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(), Scan(TP(377, 100))));
    Check(goodPartner.Kind == LiveHintKind.Action && goodPartner.Headline == good.Headline,
          "仅搭档容器报告 377→本机：同样识别为当前合格");
    var bothDirections = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 200)), Scan(TP(376, 100))));
    var bothGoodDirections = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(377, 200)), Scan(TP(377, 100))));
    Check(bothDirections.Kind == LiveHintKind.Action && bothDirections.Headline == bad.Headline &&
          bothGoodDirections.Kind == LiveHintKind.Action && bothGoodDirections.Headline == good.Headline,
          "双方各自容器都报告同一方向状态：去重后不误判为冲突，也不叠加两条提示");
    var mixed = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 200)), Scan(TP(377, 100))));
    var mixedReverse = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(377, 200)), Scan(TP(376, 100))));
    Check(mixed.Kind == LiveHintKind.Blocked && mixed.Headline.Contains("同帧读到 376 与 377") &&
          mixed.Detail.Contains("不是可以任选其一") && mixed.Detail.Contains("不要据此靠近") &&
          mixedReverse.Kind == LiveHintKind.Blocked && mixedReverse.Headline == mixed.Headline,
          "同帧同时出现 376 与 377（无论来自哪个容器）：阻断，不任选拉开或保持");

    var atBoss = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 900)), Scan()));
    var unknown = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(377, 999)), Scan()));
    var self = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 100)), Scan()));
    var bossToPlayer = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(), Scan(), Scan(new TetherSample(377, 0, 900, 200))));
    Check(atBoss.Kind == LiveHintKind.Blocked && atBoss.Headline.Contains("端点异常") && atBoss.Detail.Contains("指向首领、未知对象或自身") &&
          unknown.Kind == LiveHintKind.Blocked && unknown.Headline.Contains("端点异常") &&
          self.Kind == LiveHintKind.Blocked && self.Headline.Contains("端点异常") &&
          bossToPlayer.Kind == LiveHintKind.Blocked && bossToPlayer.Headline.Contains("端点异常"),
          "TID 376/377 指向首领、未知对象、自身或由首领发出：阻断，不按两人拉距解读");
    var mixedIrrelevant = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 200), TL(9, 200)), Scan(TP(84, 900))));
    Check(mixedIrrelevant.Kind == LiveHintKind.Action && mixedIrrelevant.Headline == bad.Headline,
          "其他合法或无关线号与 376 并存时不污染海女拉距判断");

    var uncollected = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(
        new ObservationSnapshot(9, 1, 100, true, darya.ModuleType, "", null, "", new BossMatch(true, darya, "ok"),
            new PartyResolution(true, true, DuoSlot.One, DuoSlot.Two, new PartyMember(20, 200, false, true, true), "ok"),
            new[] { P(10, 100, true, null), P(20, 200, false, null) }, ""));
    Check(uncollected.Kind == LiveHintKind.None && uncollected.Detail.Contains("未采集") && uncollected.Detail.Contains("不沿用"),
          "本帧未采集线容器：不沿用旧线，也不当扫描失败或没有拉线");
    var localMissing = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(null, Scan(), null));
    var partnerMissing = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(), null, null));
    var bossMissing = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(), null));
    Check(localMissing.Kind == LiveHintKind.Blocked && localMissing.Headline.Contains("读取不完整") &&
          partnerMissing.Kind == LiveHintKind.Blocked && partnerMissing.Headline.Contains("读取不完整") &&
          bossMissing.Kind == LiveHintKind.Blocked && bossMissing.Headline.Contains("读取不完整") &&
          bossMissing.Detail.Contains("不沿用旧帧端点") && bossMissing.Detail.Contains("保留 BossMod 原生"),
          "本机/搭档/首领任一未采集或 Unavailable：阻断，不把部分线关系当作真实拉距");
    var tetherReadFailed = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Full(Scan(TL(376, 200)), TetherScan.Failed("synthetic")));
    Check(tetherReadFailed.Kind == LiveHintKind.Blocked && tetherReadFailed.Headline.Contains("读取不完整") && tetherReadFailed.Detail.Contains("搭档=Failed") &&
          tetherReadFailed.Detail.Contains("不等于没有拉线"),
          "一方线容器读取失败：即使另一方读到 376 也不给行动提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(TP(376, 100)), Scan(), localAlive: false)).Kind == LiveHintKind.Blocked &&
          DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(TP(376, 100)), Scan(), partnerVisible: false)).Kind == LiveHintKind.Blocked,
          "本机倒地或搭档不可见：阻断，不沿用旧拉线提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(Ds(Scan(TL(376, 200)), Scan(), Scan(), includePartner: false)).Kind == LiveHintKind.Blocked,
          "队伍声称就绪但搭档快照缺失：阻断");

    var allBad = LiveHintEvaluator.EvaluateAll(Full(Scan(TL(376, 200)), Scan()));
    Check(allBad.Count == 1 && allBad[0].Code == DaryaLiveHintEvaluator.SeaShacklesCode && allBad[0].Kind == LiveHintKind.Action,
          "综合实时提示包含海女 A4 拉距提示；未采集 A5 读条时不会制造 A5 提示");
    var allNone = LiveHintEvaluator.EvaluateAll(noTethers);
    Check(allNone.Count == 1 && allNone[0].Kind == LiveHintKind.None, "海女 A4 无相关线且 A5 未采集：只保留通用暂无提示");
}

Section("T22 海女 A7：Alluring Order 方向状态与固定槽位面向表");
{
    ObservedStatus St(uint id) => new(id, 0, 0);
    TetherScan Scan() => TetherScan.Ok(Array.Empty<TetherSample>());
    ObservedPlayer P(ulong cid, ulong oid, bool local, IReadOnlyList<ObservedStatus>? statuses, bool alive = true, bool visible = true) =>
        new(cid, oid, oid + 1, local, alive, visible, new Planar(local ? 0 : 20, 0), 100, 100, 0, false, statuses, Scan());
    ObservationSnapshot Ds(IReadOnlyList<ObservedStatus>? localStatuses, IReadOnlyList<ObservedStatus>? partnerStatuses,
        DuoSlot slot = DuoSlot.One, BossProfile? profile = null, bool matched = true, bool ready = true,
        bool localAlive = true, bool localVisible = true, bool partnerAlive = true, bool partnerVisible = true,
        bool includePartner = true)
    {
        var players = new List<ObservedPlayer> { P(10, 100, true, localStatuses, localAlive, localVisible) };
        if (includePartner) players.Add(P(20, 200, false, partnerStatuses, partnerAlive, partnerVisible));
        var target = new ObservedTarget(900, 901, 0x4A94, 0x4A94, true, true, new Planar(0, 0), 0, false, 100, 100, Scan());
        return new ObservationSnapshot(9, 1, 100, true, (profile ?? darya).ModuleType, "", target, "",
            new BossMatch(matched, profile ?? darya, "ok"),
            new PartyResolution(true, ready, slot, slot.Other(), new PartyMember(20, 200, false, true, true), "ok"),
            players, "", null);
    }
    ObservedStatus[] S(params uint[] ids) => ids.Select(St).ToArray();
    var names = new Dictionary<uint, string> { [2161] = "前进", [2162] = "后退", [2163] = "左转", [2164] = "右转" };
    var one = new Dictionary<uint, string> { [2161] = "东", [2162] = "西", [2163] = "南", [2164] = "北" };
    var two = new Dictionary<uint, string> { [2161] = "西", [2162] = "东", [2163] = "北", [2164] = "南" };
    foreach (var id in new uint[] { 2161, 2162, 2163, 2164 })
    {
        var a = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(id), Array.Empty<ObservedStatus>(), DuoSlot.One));
        Check(a.Kind == LiveHintKind.Action && a.Code == DaryaLiveHintEvaluator.AlluringOrderCode &&
              a.Headline.Contains(names[id]) && a.Headline.Contains($"面向{one[id]}") && a.Headline.Contains("向东") &&
              a.Detail.Contains($"一号位") && a.Detail.Contains($"{names[id]}（{id}）") && a.Detail.Contains("不自动转向"),
              $"一号位 {id} {names[id]}：固定目标向东，按表应面向{one[id]}");
        var b = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(id), Array.Empty<ObservedStatus>(), DuoSlot.Two));
        Check(b.Kind == LiveHintKind.Action && b.Headline.Contains(names[id]) && b.Headline.Contains($"面向{two[id]}") && b.Headline.Contains("向西") &&
              b.Headline.Contains("期望向西移动") && b.Detail.Contains("二号位") && b.Detail.Contains("固定目标为向西"),
              $"二号位本机 {id} {names[id]}：即使本机是二号，也按二号槽位映射面向{two[id]}、目标向西");
        Check(one[id] != two[id], $"{names[id]}：两个固定槽位所需面向不同，不能共用一张朝向表");
    }
    var bothForwardOne = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), DuoSlot.One));
    var bothForwardTwo = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), DuoSlot.Two));
    Check(bothForwardOne.Kind == LiveHintKind.Action && bothForwardTwo.Kind == LiveHintKind.Action &&
          bothForwardOne.Headline.Contains("一号位应面向东") && bothForwardOne.Headline.Contains("二号位应面向西") &&
          bothForwardTwo.Headline.Contains("一号位应面向东") && bothForwardTwo.Headline.Contains("二号位应面向西") &&
          bothForwardOne.Detail.Contains("一号位本帧读到前进（2161）") && bothForwardOne.Detail.Contains("二号位读到前进（2161）") &&
          bothForwardTwo.Detail.Contains("二号位本帧读到前进（2161）") && bothForwardTwo.Detail.Contains("一号位读到前进（2161）") &&
          !bothForwardTwo.Headline.Contains("一号位应面向西") && !bothForwardTwo.Headline.Contains("二号位应面向东"),
          "双方都前进：一号朝东、二号朝西；双端视角给出同一事实，不按观察者翻转固定槽位");
    var bothLeft = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2163), S(2163), DuoSlot.Two));
    Check(bothLeft.Kind == LiveHintKind.Action && !bothLeft.Headline.Contains("一号位应面向北") && !bothLeft.Headline.Contains("二号位应面向南") &&
          bothLeft.Headline.Contains("一号位应面向南") && bothLeft.Headline.Contains("二号位应面向北"),
          "双方都左转：一号面向南以向东，二号面向北以向西");
    var bothRight = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2164), S(2164), DuoSlot.One));
    Check(bothRight.Kind == LiveHintKind.Action && bothRight.Headline.Contains("一号位应面向北") && bothRight.Headline.Contains("二号位应面向南"),
          "双方都右转：一号面向北以向东，二号面向南以向西");
    var bothBack = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2162), S(2162), DuoSlot.One));
    Check(bothBack.Kind == LiveHintKind.Action && bothBack.Headline.Contains("一号位应面向西") && bothBack.Headline.Contains("二号位应面向东"),
          "双方都后退：一号面向西但目标是向东，二号面向东但目标是向西");
    var mixedDirections = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2163), DuoSlot.One));
    Check(mixedDirections.Kind == LiveHintKind.Action && mixedDirections.Headline.Contains("一号位应面向东") && mixedDirections.Headline.Contains("二号位应面向北") &&
          mixedDirections.Detail.Contains("各按自己的真实状态") && mixedDirections.Detail.Contains("不因站位相近就照搬"),
          "两人各自方向状态不同：分别按自己的状态和槽位反推，不强行要求相同朝向");
    var duplicate = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2163, 2163, 9999), S(1257, 2163), DuoSlot.One));
    Check(duplicate.Kind == LiveHintKind.Action && duplicate.Headline.Contains("一号位应面向南") && duplicate.Headline.Contains("二号位应面向北"),
          "重复的同一方向状态与无关 SID（含 1257、9999）不造成冲突，也不替代方向状态");
    var localConflict = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161, 2164), S(2161)));
    var partnerConflict = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2163, 2164)));
    Check(localConflict.Kind == LiveHintKind.Blocked && localConflict.Headline.Contains("多个不同方向状态") && localConflict.Detail.Contains("本次本机同时") &&
          partnerConflict.Kind == LiveHintKind.Blocked && partnerConflict.Detail.Contains("本次搭档同时") &&
          !localConflict.Detail.Contains("一号位应面向") && !partnerConflict.Detail.Contains("一号位应面向"),
          "同一人或搭档同时存在多个不同方向状态：阻断，不任意挑一个也不发布另一个人的行动提示");
    var localOnly = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2164), Array.Empty<ObservedStatus>(), DuoSlot.One));
    Check(localOnly.Kind == LiveHintKind.Action && localOnly.Detail.Contains("搭档的状态列表本帧可读，但尚未读到") &&
          localOnly.Detail.Contains("不推断搭档没有强制移动") && localOnly.Detail.Contains("不替搭档指定面向"),
          "只读到本机方向状态：仅本机按真实状态提示，不推断搭档无状态或替其指定");
    var partnerMissingList = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2164), null, DuoSlot.One));
    Check(partnerMissingList.Kind == LiveHintKind.Action && partnerMissingList.Headline == localOnly.Headline &&
          partnerMissingList.Detail.Contains("搭档的状态列表本帧不可读") && partnerMissingList.Detail.Contains("不推断搭档没有强制移动"),
          "搭档状态列表读取失败但本机真实读到方向：本机仍可得到自己的面向提示，不编造搭档读数");
    var localMissing = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(Array.Empty<ObservedStatus>(), S(2163), DuoSlot.One));
    var localMissingNull = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(null, S(2163), DuoSlot.Two));
    Check(localMissing.Kind == LiveHintKind.Blocked && localMissing.Headline.Contains("不照搬朝向") &&
          localMissing.Detail.Contains("本机状态列表可读但尚未读到") && localMissing.Detail.Contains("不能把搭档的朝向套用到你身上") &&
          localMissingNull.Kind == LiveHintKind.Blocked && localMissingNull.Headline == localMissing.Headline &&
          localMissingNull.Detail.Contains("本机状态列表不可读"), "只读到搭档方向、本机尚未读到：阻断且禁止照搬搭档朝向");
    var none = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(1257), Array.Empty<ObservedStatus>()));
    var unreadable = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(null, null));
    Check(none.Kind == LiveHintKind.None && none.Detail.Contains("两人的状态列表里都未读到") &&
          unreadable.Kind == LiveHintKind.None && unreadable.Detail.Contains("至少一人的状态列表不可读") && unreadable.Detail.Contains("不据此判断"),
          "无可读方向状态：不出朝向提示；全不可读也不当成没有机制");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(null).Kind == LiveHintKind.None &&
          DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), profile: pari)).Kind == LiveHintKind.None &&
          LiveHintEvaluator.EvaluateAll(Ds(S(2161), S(2161), profile: pari)).All(h => h.Code != DaryaLiveHintEvaluator.AlluringOrderCode) &&
          DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), matched: false)).Kind == LiveHintKind.None &&
          DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), ready: false)).Kind == LiveHintKind.None,
          "未观察、非海女模块、未精确识别或双人队未就绪：不出 A7 提示");
    Check(DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), localAlive: false)).Kind == LiveHintKind.Blocked &&
          DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), localVisible: false, partnerAlive: false)).Kind == LiveHintKind.Blocked &&
          DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), partnerVisible: false)).Kind == LiveHintKind.Blocked &&
          DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(Ds(S(2161), S(2161), includePartner: false)).Kind == LiveHintKind.Blocked,
          "本机倒地、任一方不可见或搭档快照缺失：阻断 A7，不发布行动提示");
    var allOne = LiveHintEvaluator.EvaluateAll(Ds(S(2164), S(2163), DuoSlot.Two));
    Check(allOne.Count == 1 && allOne[0].Code == DaryaLiveHintEvaluator.AlluringOrderCode && allOne[0].Kind == LiveHintKind.Blocked && allOne[0].Headline.Contains("已停用"),
          "综合实时提示保留海女 A7 的停用阻断，不再输出旧固定面向行动；不会制造未采集的 A5 或没有线的 A4 提示");
    var allPartnerMissing = LiveHintEvaluator.EvaluateAll(Ds(Array.Empty<ObservedStatus>(), S(2163), DuoSlot.One));
    Check(allPartnerMissing.Count == 1 && allPartnerMissing[0].Code == DaryaLiveHintEvaluator.AlluringOrderCode && allPartnerMissing[0].Kind == LiveHintKind.Blocked,
          "A7 阻断提示进入综合列表，不被通用暂无提示覆盖");
}

Section("B1 剑士实时方向盘与单传递线：只按真实状态和归一后的线端给建议");
{
    const ulong L = 111, P = 222, B = 333;
    TetherSample T(ushort id, ulong src, ulong dst, byte progress = 0) => new(id, progress, src, dst);
    TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);
    List<ObservedStatus> Wheel(params uint[] ids) => ids.Select(id => new ObservedStatus(id, 0, 8f)).ToList();
    var clean = new List<ObservedStatus>();
    ObservedPlayer Player(ulong cid, bool local, List<ObservedStatus>? st, TetherScan? scan, bool alive, bool visible) =>
        new(cid, local ? L : P, local ? 11UL : 22UL, local, alive, visible, new(local ? 1 : 2, 0), alive ? 100U : 0U, 100, 0, false, st, scan);
    ObservationSnapshot Snap(DuoSlot localSlot, List<ObservedStatus>? localSt, List<ObservedStatus>? partnerSt,
        TetherScan? localScan = null, TetherScan? partnerScan = null, TetherScan? bossScan = null, BossProfile? profile = null,
        bool alive = true, bool visible = true, bool partnerAlive = true, bool partnerVisible = true, bool ready = true,
        bool targetAlive = true, bool targetTargetable = true)
    {
        var b = profile ?? sword;
        var local = Player(10, true, localSt, localScan, alive, visible);
        var partner = Player(20, false, partnerSt, partnerScan, partnerAlive, partnerVisible);
        var target = new ObservedTarget(B, 33, b.Oid, b.Oid, targetAlive, targetTargetable, new(0, 0), 0, false, targetAlive ? 100000U : 0U, 100000, bossScan);
        return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", target, "", new BossMatch(true, b, "ok"),
            new PartyResolution(true, ready, localSlot, localSlot.Other(), new PartyMember(20, P, false, true, true), "ok"),
            new[] { local, partner }, "");
    }

    var unread = SwordLiveHintEvaluator.ReadWheel(null);
    Check(!unread.Readable && !unread.Conflict && !unread.Wheel.Known, "B1 方向盘 null 状态列表：未读取，不是无红区");
    var emptyWheel = SwordLiveHintEvaluator.ReadWheel(clean);
    Check(emptyWheel.Readable && !emptyWheel.Conflict && emptyWheel.Wheel.Known && emptyWheel.Wheel.Red == DirectionMask.None,
        "B1 方向盘成功读取零个相关状态：确认当前无红面");
    var ignored = SwordLiveHintEvaluator.ReadWheel(Wheel(3619, 45518, 4772, 4788));
    Check(ignored.Readable && !ignored.Conflict && ignored.Wheel.Red == DirectionMask.None, "B1 方向盘忽略范围外 SID（含 3619/4772/4788）");
    var east = SwordLiveHintEvaluator.ReadWheel(Wheel(3619, 4773, 4773));
    Check(east.Readable && !east.Conflict && east.Wheel.Red == DirectionMask.East, "B1 SID4773 解码东面红；重复同状态不算冲突");
    var full = SwordLiveHintEvaluator.ReadWheel(Wheel(4787));
    Check(full.Readable && full.Wheel.Known && full.Wheel.Red == ((DirectionMask)15), "B1 SID4787 解码四面全红");
    var wheelConflict = SwordLiveHintEvaluator.ReadWheel(Wheel(4773, 4774));
    Check(wheelConflict.Readable && wheelConflict.Conflict && !wheelConflict.Wheel.Known, "B1 同一人同时读到两个不同方向盘 SID：冲突不当任一为真");

    Check(SwordLiveHintEvaluator.Evaluate(null).Kind == LiveHintKind.None, "B1 未观察不出实时提示");
    Check(SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, profile: pari)).Kind == LiveHintKind.None &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean) with { Match = new BossMatch(false, sword, "no") }).Kind == LiveHintKind.None,
          "B1 非剑士模块或未精确识别：完全禁用，不消费 4773–4787");
    Check(SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, ready: false)).Kind == LiveHintKind.None, "B1 真实双人队未就绪：不出提示");
    Check(SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, alive: false)).Kind == LiveHintKind.Blocked &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, visible: false)).Kind == LiveHintKind.Blocked &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, partnerAlive: false)).Kind == LiveHintKind.Blocked &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, partnerVisible: false)).Kind == LiveHintKind.Blocked,
          "B1 任一方倒地或不可见：阻断，不沿用旧红面或线端");
    var readySnap = Snap(DuoSlot.One, Wheel(4773), clean);
    Check(SwordLiveHintEvaluator.Evaluate(readySnap with { Players = new[] { readySnap.Players[0] } }).Headline.Contains("搭档快照不完整") &&
          SwordLiveHintEvaluator.Evaluate(readySnap with { Party = readySnap.Party with { PartnerSlot = DuoSlot.One } }).Headline.Contains("固定槽位重复"),
          "B1 缺搭档快照或固定槽位重复：阻断，不映射到任意槽位");

    var redEastByOne = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773, 3619), clean));
    Check(redEastByOne.Kind == LiveHintKind.Action && redEastByOne.Code == SwordLiveHintEvaluator.DirectionWheelCode &&
          redEastByOne.Headline.Contains("一号位红面：东") && redEastByOne.Headline.Contains("二号位红面：无") &&
          redEastByOne.Detail.Contains("不能承受来自该面的剑击") && redEastByOne.Detail.Contains("不随人物面向旋转") &&
          redEastByOne.Detail.Contains("不判断谁持线") && redEastByOne.MeasuredDistance == null,
          "B1 仅真实红面状态、无线：读出固定一号东面红/二号无红，不给持线结论");
    var slotTwoView = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.Two, Wheel(4774), Wheel(4781)));
    Check(slotTwoView.Kind == LiveHintKind.Action && slotTwoView.Headline.Contains("一号位红面：北、东") &&
          slotTwoView.Headline.Contains("二号位红面：西") && !slotTwoView.Headline.Contains("本机红面：西"),
          "B1 二号位视角：本机状态仍按固定一二号位映射，不把本机当作一号");
    var oneWheelUnknown = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), null));
    Check(oneWheelUnknown.Kind == LiveHintKind.Action && oneWheelUnknown.Headline.Contains("二号位红面：未读取") &&
          !oneWheelUnknown.Headline.Contains("二号位红面：无") && oneWheelUnknown.Detail.Contains("标为未读取者不当作无红区"),
          "B1 一人红面可读另一人 null：只报告读数，未读取不显示成无红区也不给接交建议");
    Check(SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, null, null)).Kind == LiveHintKind.None &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(), Scan(), Scan())).Kind == LiveHintKind.None,
          "B1 全不可读不报无红；双方可读无红且完整无线：暂无 B1 提示");
    Check(SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773, 4774), clean)).Kind == LiveHintKind.Blocked &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773, 4774), clean)).Headline.Contains("状态冲突") &&
          SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, Wheel(4773, 4774))).Kind == LiveHintKind.Blocked,
          "B1 任一人的方向盘状态冲突：阻断，不挑一个红面当作事实");

    var kept = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(T(358, L, B)), Scan(), Scan()));
    Check(kept.Kind == LiveHintKind.Action && kept.Headline.Contains("一号位持 358 的东面线") && kept.Headline.Contains("保持当前持线者") &&
          kept.Detail.Contains("按默认规则保留当前持线者") && kept.Detail.Contains("即使两人都能承受") &&
          kept.Detail.Contains("不要主动进入线段截线") && !kept.Detail.Contains("需要把"),
          "B1 持线者一号该面向未红、两人都可接：默认保留当前持线人，另一人站线外不抢线");
    var partnerKept = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(), Scan(T(358, P, B)), Scan()));
    Check(partnerKept.Kind == LiveHintKind.Action && partnerKept.Headline.Contains("二号位持 358 的东面线") && partnerKept.Headline.Contains("保持当前持线者") &&
          partnerKept.Detail.Contains("搭档应留出") && partnerKept.Detail.Contains("一号位当前只应站在该传线之外"),
          "B1 搭档从玩家→首领方向报告持线且未红：归一给二号位，本机不抢线");
    var holderSafeReceiverRed = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, Wheel(4773), Scan(T(358, L, B)), Scan(), Scan()));
    Check(holderSafeReceiverRed.Kind == LiveHintKind.Action && holderSafeReceiverRed.Headline.Contains("保持当前持线者"),
          "B1 持线人该面未红而搭档该面已红：仍默认保留持线人，不强行换手");

    var preventSealSnap = Snap(DuoSlot.One, Wheel(4780), Wheel(4773), Scan(T(360, L, B)), Scan(), Scan());
    var preventSeal = SwordLiveHintEvaluator.Evaluate(preventSealSnap);
    Check(preventSeal.Kind == LiveHintKind.Action && preventSeal.Headline == "剑士 B1：一号位持 360 的南面线，吃下会封死南北轴，建议提前交给二号位" &&
          preventSeal.Detail.Contains("已有北面红") && preventSeal.Detail.Contains("首次封死一号位的南北轴") &&
          preventSeal.Detail.Contains("二号位当前南面未红，吃下后不会出现整轴全红") &&
          preventSeal.Detail.Contains("一号位（当前持线人）主动向外让出首领到自己的线") &&
          preventSeal.Detail.Contains("二号位（接手方）仅在 BossMod 原生绘图显示路线可行时") &&
          preventSeal.Detail.Contains("不是已经完成交接，也不保证后续出线一定更有利") &&
          preventSeal.MeasuredDistance == null,
          "B1 实时防封轴：一号北红、二号东红、南线；一号吃下将首次封死南北轴，交给不会整轴全红的二号，并按槽位给出让线/接手条件");
    var partnerLinePrevent = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4773), Scan(), Scan(T(359, P, B)), Scan()));
    Check(partnerLinePrevent.Kind == LiveHintKind.Action &&
          partnerLinePrevent.Headline == "剑士 B1：二号位持 359 的西面线，吃下会封死东西轴，建议提前交给一号位" &&
          partnerLinePrevent.Detail.Contains("已有东面红") && partnerLinePrevent.Detail.Contains("首次封死二号位的东西轴") &&
          partnerLinePrevent.Detail.Contains("一号位当前西面未红，吃下后不会出现整轴全红") &&
          partnerLinePrevent.Detail.Contains("二号位（当前持线人）主动向外让出首领到自己的线") &&
          partnerLinePrevent.Detail.Contains("一号位（接手方）仅在 BossMod 原生绘图显示路线可行时") &&
          partnerLinePrevent.Detail.Contains("实际危险区、走线与原生提示以 BossMod 为准，本插件不移动、不转向、不写 BossMod、不派发动作"),
          "B1 实时防封轴反向：二号位从搭档端点持西线会封死东西轴，接手的一号位北红但西面未红；提前转交只按本帧方向盘，不给实际路径或保证后续");
    var proactiveBothSeal = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4780), Scan(T(360, L, B)), Scan(), Scan()));
    Check(proactiveBothSeal.Kind == LiveHintKind.Action && proactiveBothSeal.Headline.Contains("保持当前持线者") &&
          proactiveBothSeal.Detail.Contains("按默认规则保留当前持线者") && !proactiveBothSeal.Headline.Contains("建议提前交给") &&
          proactiveBothSeal.Detail.Contains("封轴提前转交只在持线人吃下会使自己首次封死一整条轴"),
          "B1 实时防封轴不越界：两人南面都未红但吃下都会封死南北轴，守方转交不能避免封轴，仍保留当前持线人");
    var proactiveReceiverCurrentRed = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4776), Scan(T(360, L, B)), Scan(), Scan()));
    Check(proactiveReceiverCurrentRed.Kind == LiveHintKind.Action && proactiveReceiverCurrentRed.Headline.Contains("保持当前持线者") &&
          proactiveReceiverCurrentRed.Detail.Contains("二号位的南面：红，不能承受该方向") && !proactiveReceiverCurrentRed.Headline.Contains("建议提前交给"),
          "B1 实时防封轴：持线人吃下会封轴但搭档当前南面红不能接手，不提前转交，保留可承受的持线人");
    var proactiveReceiverAlreadySealed = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4775), Scan(T(360, L, B)), Scan(), Scan()));
    Check(proactiveReceiverAlreadySealed.Kind == LiveHintKind.Action && proactiveReceiverAlreadySealed.Headline.Contains("保持当前持线者") &&
          proactiveReceiverAlreadySealed.Detail.Contains("二号位的南面：未红，可承受该方向") && !proactiveReceiverAlreadySealed.Headline.Contains("建议提前交给"),
          "B1 实时防封轴：接手人当前南面未红但已有整条东西轴全红，吃下后仍存在整轴全红，不算可避免封轴");
    var proactiveHolderAlreadySealed = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4775), Wheel(4773), Scan(T(360, L, B)), Scan(), Scan()));
    Check(proactiveHolderAlreadySealed.Kind == LiveHintKind.Action && proactiveHolderAlreadySealed.Headline.Contains("保持当前持线者") &&
          !proactiveHolderAlreadySealed.Headline.Contains("建议提前交给"),
          "B1 实时防封轴：持线人已有整条东西轴全红，南面未红，本刀不新增首次封轴，不触发提前转交");
    var proactiveNoSeal = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4774), Scan(T(358, L, B)), Scan(), Scan()));
    Check(proactiveNoSeal.Kind == LiveHintKind.Action && proactiveNoSeal.Headline.Contains("保持当前持线者") &&
          proactiveNoSeal.Detail.Contains("一号位的东面：未红，可承受该方向") && !proactiveNoSeal.Headline.Contains("建议提前交给"),
          "B1 实时防封轴：双方都能承受东线且持线人吃下只增加东面，不会形成整轴全红，维持默认保留");
    var preventSealNextFrame = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4773), Scan(), Scan(T(360, P, B)), Scan()));
    Check(preventSealNextFrame.Kind == LiveHintKind.Action && preventSealNextFrame.Headline.Contains("二号位持 360 的南面线") &&
          preventSealNextFrame.Headline.Contains("保持当前持线者") && !preventSealNextFrame.Headline.Contains("建议提前交给") &&
          !preventSealNextFrame.Detail.Contains("主动向外让出"),
          "B1 实时防封轴帧间：真实端点转到二号位后，下一帧按新持线人重新判断；二号吃南线不会封轴，恢复默认保留，不沿用旧帧让线建议");

    var give = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, Scan(T(358, L, B)), Scan(), Scan()));
    Check(give.Kind == LiveHintKind.Action && give.Headline.Contains("一号位的东面已红，二号位该面未红，需要把 358 线交给二号位") &&
          give.Detail.Contains("一号位（当前持线人）向外让出") && give.Detail.Contains("二号位（接手方）") &&
          give.Detail.Contains("不是已经完成交接") && give.Detail.Contains("只有下一帧真实读到端点") && give.Detail.Contains("仅在 BossMod 原生绘图显示路线可行时"),
          "B1 持线人一号东面红、二号东面未红：仅建议按规则让线与接手，不宣称已交接或路径安全");
    var giveFromPartner = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.Two, clean, Wheel(4774), Scan(), Scan(T(359, P, B)), Scan()));
    Check(giveFromPartner.Kind == LiveHintKind.Action && giveFromPartner.Headline.Contains("一号位的西面已红，二号位该面未红，需要把 359 线交给二号位") &&
          giveFromPartner.Detail.Contains("一号位（当前持线人）向外让出") && giveFromPartner.Detail.Contains("二号位（接手方）"),
          "B1 二号位视角：搭档一号持 359 西线且西面红，建议交给本机二号；职责按槽位不按本机");
    var directionSpecific = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4773), Scan(T(357, L, B)), Scan(), Scan()));
    Check(directionSpecific.Kind == LiveHintKind.Action && directionSpecific.Headline.Contains("一号位的北面已红，二号位该面未红，需要把 357 线交给二号位") &&
          directionSpecific.Detail.Contains("二号位的北面：未红，可承受该方向") && directionSpecific.Detail.Contains("二号位方向盘：东"),
          "B1 按当前线的方向查资格：接手者东面红但北面未红，仍可接北线");
    var bothRed = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), Wheel(4780), Scan(T(357, L, B)), Scan(), Scan()));
    Check(bothRed.Kind == LiveHintKind.Blocked && bothRed.Headline.Contains("两人该面都红，取消接交建议") && bothRed.Detail.Contains("停止双人交接指令") &&
          !bothRed.Detail.Contains("（接手方）"), "B1 两人该方向都红：阻断并取消交接建议，不安排硬吃");

    var bothEndsKept = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(T(358, L, B)), Scan(), Scan(T(358, B, L))));
    Check(bothEndsKept.Kind == LiveHintKind.Action && bothEndsKept.Headline.Contains("一号位持 358 的东面线") && bothEndsKept.Headline.Contains("保持当前持线者") &&
          bothEndsKept.Detail.Contains("归一后读到唯一 TID 358"),
          "B1 玩家端与首领端分别报告同一物理线（方向相反）：归一为同一持线者，不误报多条线");
    var bothEndsPartner = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(), Scan(T(358, P, B)), Scan(T(358, B, P))));
    Check(bothEndsPartner.Kind == LiveHintKind.Action && bothEndsPartner.Headline.Contains("二号位持 358 的东面线") && bothEndsPartner.Headline.Contains("保持当前持线者"),
          "B1 搭档与首领两端都报告同一线：同样归一，不按原始方向记录数拒绝");
    var twoPlayers = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(T(357, L, B)), Scan(T(358, P, B)), Scan()));
    Check(twoPlayers.Kind == LiveHintKind.Blocked && twoPlayers.Headline.Contains("两名玩家") && twoPlayers.Detail.Contains("不要盲接、让线或抢线"),
          "B1 同一帧归一后两人各持一条传递线：阻断，不任选一个目标");
    var twoIds = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(T(357, L, B), T(358, L, B)), Scan(), Scan()));
    Check(twoIds.Kind == LiveHintKind.Blocked && twoIds.Headline.Contains("多个不同 357–360 线号") && twoIds.Detail.Contains("357、358"),
          "B1 同一玩家端点同时出现两个不同线号：阻断，不任选方向");
    var badEndpoint = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(T(357, L, P)), Scan(), Scan()));
    var unknownEndpoint = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(), Scan(), Scan(T(357, B, 999))));
    Check(badEndpoint.Kind == LiveHintKind.Blocked && badEndpoint.Headline.Contains("端点异常") && badEndpoint.Detail.Contains("另一名玩家") &&
          unknownEndpoint.Kind == LiveHintKind.Blocked && unknownEndpoint.Headline.Contains("端点异常"),
          "B1 玩家↔玩家或首领→未知对象：即使线号在 357–360 也阻断");

    var tetherWheelConflict = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773, 4774), clean, Scan(T(358, L, B)), Scan(), Scan()));
    var tetherUnknown = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, null, clean, Scan(T(358, L, B)), Scan(), Scan()));
    var receiverUnknown = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, null, Scan(T(358, L, B)), Scan(), Scan()));
    Check(tetherWheelConflict.Kind == LiveHintKind.Blocked && tetherWheelConflict.Headline.Contains("方向盘状态冲突") &&
          tetherUnknown.Kind == LiveHintKind.Blocked && tetherUnknown.Headline.Contains("至少一人方向盘未读取") && tetherUnknown.Detail.Contains("不可读不等于无红区") &&
          receiverUnknown.Kind == LiveHintKind.Blocked && receiverUnknown.Headline.Contains("至少一人方向盘未读取") && receiverUnknown.Detail.Contains("不能假定持线人可以承受或搭档可以接手"),
          "B1 有真实传线但任一方红面未读取或冲突：阻断资格与交接建议，不默认持线人能承受");
    var incompleteSnap = Snap(DuoSlot.One, Wheel(4773), clean, Scan(T(358, L, B)), Scan(), null);
    var incomplete = SwordLiveHintEvaluator.Evaluate(incompleteSnap);
    var tetherFailed = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, Scan(T(358, L, B)), TetherScan.Failed("synthetic"), Scan()));
    Check(incomplete.Kind == LiveHintKind.Blocked && incomplete.Headline.Contains("线容器读取不完整") && incomplete.Detail.Contains("不指示任何接交线") &&
          tetherFailed.Kind == LiveHintKind.Blocked && tetherFailed.Headline.Contains("线容器读取不完整") && tetherFailed.Detail.Contains("搭档=Failed"),
          "B1 三份线容器任一未采集或读取失败：阻断传线判断，保留原生提示");
    var irrelevant = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4780), clean, Scan(T(371, L, B)), Scan(T(355, P, B)), Scan(T(84, B, L))));
    Check(irrelevant.Kind == LiveHintKind.Action && irrelevant.Headline.StartsWith("剑士 B1 方向盘：") &&
          irrelevant.Detail.Contains("当前没有读到可归属的 TID 357–360 传线") && !irrelevant.Headline.Contains("371"),
          "B1 371 追人线及其他无关线号不触发交接；仍可只读显示方向盘");

    var frame0 = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, clean, clean, Scan(T(358, L, B)), Scan(), Scan()));
    var frame1 = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, Scan(T(358, L, B)), Scan(), Scan()));
    var frame2 = SwordLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, Wheel(4773), clean, Scan(), Scan(T(358, P, B)), Scan()));
    Check(frame0.Kind == LiveHintKind.Action && frame0.Headline.Contains("一号位持 358") && frame0.Headline.Contains("保持当前持线者") &&
          frame1.Kind == LiveHintKind.Action && frame1.Headline.Contains("需要把 358 线交给二号位") &&
          frame2.Kind == LiveHintKind.Action && frame2.Headline.Contains("二号位持 358") && frame2.Headline.Contains("保持当前持线者") &&
          !frame2.Headline.Contains("交给二号位"),
          "B1 每帧重算：先由一号保持；东面读红后建议转交；新帧真实端点转到二号后改为由新持线人保持，不凭旧帧宣布完成");
    var combinedSword = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, Wheel(4773), clean, Scan(T(358, L, B)), Scan(), Scan()));
    var blockedSwordAll = LiveHintEvaluator.EvaluateAll(incompleteSnap);
    Check(combinedSword.Count(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode) == 1 && combinedSword.Any(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode && h.Kind == LiveHintKind.Action) &&
          blockedSwordAll.Count(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode) == 1 && blockedSwordAll.Any(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode && h.Kind == LiveHintKind.Blocked),
          "B1 只读提示接入统一列表：同帧仅一条，方向盘可读但线端不完整时仍不被通用暂无提示覆盖");
}

B2WillTests.Run(Check);
B3NearFarTests.Run(Check);
B3NearFarCastTests.Run(Check);
B4EchoingHeatTests.Run(Check);
P0SafetyTests.Run(Check);
P0LoggingTests.Run(Check);
LoggingV2Tests.Run(Check);
P0MechanicsTests.Run(Check);
P1BridgeProtocolTests.Run(Check);
P1ReplayTests.Run(Check);
P1ObservabilityTests.Run(Check);
        P0DutySessionTests.Run(Check);
        P0DutyStepTests.Run(Check);
        P0SubmissionTests.Run(Check);
        RotationProbeSessionTests.Run(Check);
BossModPreferencePreflightTests.Run(Check);
LiveGuidanceTests.Run(Check);
ArenaTests.Run(Check);
DefenseTests.Run(Check);
AutomationPauseTests.Run(Check);
ExpeditionTests.Run(Check);
RepairSyncTests.Run(Check);
CharacterProfileTests.Run(Check);
DiagnosticsTests.Run(Check);
if(Environment.GetEnvironmentVariable("DUO_REPLAY") is string rootFolder) EncounterReplay.Run(rootFolder,Check);
ArchitectureTests.Run(Check);

Console.WriteLine($"\nTOTAL passed={passed} failed={failed}");
return failed == 0 ? 0 : 1;
