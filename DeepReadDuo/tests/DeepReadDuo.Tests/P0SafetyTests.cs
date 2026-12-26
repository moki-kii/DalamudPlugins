using DeepReadDuo.Core;

public static class P0SafetyTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P0 独立观测、双人原始槽位、节流与授权代 ==");
        var p = BossCatalog.Darya;
        var match = BossRecognizer.Match(new BossEvidence(true, p.ModuleType, true, p.Oid));
        BossObjectObservation O(ulong id, bool alive = true, bool inside = true, bool targetable = false, uint oid = 0x4A94) =>
            new(id, id + 1000, oid, alive, inside, targetable);
        var ok = BossObservationBinder.Bind(p, match, new[] { O(7) });
        check(ok.Bound && ok.Boss?.GameObjectId == 7 && ok.CandidateIndex == 0, "P0 绑定只靠对象表：未选中/不可选中仍可唯一识别");
        check(!BossObservationBinder.Bind(p, match, new[] { O(7, alive: false) }).Bound, "P0 无存活匹配对象拒绝");
        check(!BossObservationBinder.Bind(p, match, new[] { O(7), O(8) }).Bound, "P0 两个匹配对象拒绝猜测");
        check(!BossObservationBinder.Bind(p, match, new[] { O(7, inside: false) }).Bound, "P0 场地外对象拒绝");
        check(!BossObservationBinder.Bind(p, match, new[] { O(7, oid: 0x4B17) }).Bound, "P0 OID 不符拒绝");
        check(!BossObservationBinder.Bind(p, BossMatch.Fail("x"), new[] { O(7) }).Bound, "P0 未识别模块不得绑定");
        check(BossObservationBinder.IsInsideArena(p, 375, 530) && !BossObservationBinder.IsInsideArena(p, 402, 530) &&
              !BossObservationBinder.IsInsideArena(p, float.NaN, 530), "P0 场地判定有限且保守");

        var one = new PartyMember(10, 100, true, true, true);
        var two = new PartyMember(20, 200, false, true, true);
        check(PartyResolver.ResolveRaw(10, new PartyRosterReading(2, new PartyMember?[] { one, two }, true), DuoSlot.One).Ready,
              "P0 原始槽位恰为两名真实成员才就绪");
        var ghost = PartyResolver.ResolveRaw(10, new PartyRosterReading(3, new PartyMember?[] { one, two, null }, true), DuoSlot.One);
        check(!ghost.Valid && ghost.Reason.Contains("原始队伍"), "P0 三槽其中空槽仍按三人原始队伍拒绝");
        check(!PartyResolver.ResolveRaw(10, new PartyRosterReading(2, new PartyMember?[] { one, null }, true), DuoSlot.One).Valid,
              "P0 两槽但一空拒绝双人解");
        check(!PartyResolver.ResolveRaw(10, new PartyRosterReading(2, new PartyMember?[] { one, two }, false, "读取异常"), DuoSlot.One).Valid,
              "P0 原始列表不完整拒绝");
        check(!PartyResolver.ResolveRaw(10, null, DuoSlot.One).Valid, "P0 没有原始列表拒绝");

        var cadence = new LogWriteCadence(250, 5000);
        var writes = new List<long>();
        for (long t = 0; t <= 11000; t += 16) if (cadence.ShouldWrite("A", t)) writes.Add(t);
        check(writes.Count == 3 && writes[0] == 0 && writes[1] >= 5000 && writes[2] >= 10000, "P0 状态持续不变按心跳而非逐帧写日志");
        check(!cadence.ShouldWrite("B", writes[^1] + 100) && cadence.ShouldWrite("B", writes[^1] + 250), "P0 状态变化遵守最小写入间隔");
        check(cadence.ShouldWrite("B", 20) && cadence.ShouldWrite("B", 30) == false, "P0 新会话重建后首条写入且不连写");

        long clock = 1000;
        var gate = new RunGate(() => clock);
        gate.BeginObservation();
        check(gate.Authorize(RunCapability.Movement, "m") && gate.Authorize(RunCapability.Rotation, "r"), "P0 双能力可独立授权");
        var ml = gate.TryAcquire(RunCapability.Movement, "m")!;
        var rl = gate.TryAcquire(RunCapability.Rotation, "r")!;
        gate.Authorize(RunCapability.Movement, "再次授权不换代");
        check(gate.Validate(ml) && gate.Validate(rl), "P0 重复授权不清空已有租约");
        gate.Revoke(RunCapability.Movement, "撤移动");
        check(!gate.Validate(ml) && gate.Validate(rl), "P0 撤销移动不作废旋转租约");
        gate.Authorize(RunCapability.Movement, "再授权移动");
        var ml2 = gate.TryAcquire(RunCapability.Movement, "m2")!;
        check(!gate.Validate(ml) && gate.Validate(ml2) && gate.Validate(rl), "P0 单项重新授权只更换本能力代");
        check(ml2.SessionEpoch == rl.SessionEpoch && ml2.CapabilityEpoch != rl.CapabilityEpoch, "P0 会话代与能力代分离");
        gate.InvalidateForRun("换首领");
        check(!gate.Validate(ml2) && !gate.Validate(rl), "P0 整次运行失效同时撤销双能力");

        var ledger = new OneShotDispatchLedger();
        gate.Authorize(RunCapability.Rotation, "r");
        var rl2 = gate.TryAcquire(RunCapability.Rotation, "r2")!;
        var ticket = ledger.Issue(gate, rl2, 42, 16526, 777, 100, 50);
        check(!ledger.TryConsume(ticket, gate, 43, 110, RunCapability.Rotation, 16526, 777), "P0 许可只在签发帧有效");
        check(!ledger.TryConsume(ticket, gate, 42, 110, RunCapability.Rotation, 16527, 777), "P0 动作不匹配拒绝");
        check(!ledger.TryConsume(ticket, gate, 42, 110, RunCapability.Rotation, 16526, 778), "P0 目标不匹配拒绝");
        check(!ledger.TryConsume(ticket, gate, 42, 151, RunCapability.Rotation, 16526, 777), "P0 TTL 过期拒绝");
        check(ledger.TryConsume(ticket, gate, 42, 120, RunCapability.Rotation, 16526, 777), "P0 当前帧/动作/目标/TTL 全匹配可消费");
        check(!ledger.TryConsume(ticket, gate, 42, 120, RunCapability.Rotation, 16526, 777), "P0 同一许可不可重放");
        var t2 = ledger.Issue(gate, rl2, 43, 16526, 777, 120, 50);
        gate.Revoke(RunCapability.Rotation, "撤销");
        check(!ledger.TryConsume(t2, gate, 43, 121, RunCapability.Rotation, 16526, 777), "P0 撤销后未过期许可也失效");
    }
}
