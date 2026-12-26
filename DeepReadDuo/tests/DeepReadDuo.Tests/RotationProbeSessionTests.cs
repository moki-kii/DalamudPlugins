using DeepReadDuo.Core;

internal static class RotationProbeSessionTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== 内置核心只读宿主：目标身份绑定、失效重置与可信边界 ==");
        var clear = NativeOutputGuard.Evaluate(new NativeOutputSignals(false, false, false, false, false, false, false, false));
        var blocked = NativeOutputGuard.Evaluate(new NativeOutputSignals(true, false, false, false, false, false, false, false));
        var unknown = NativeOutputGuard.Evaluate(new NativeOutputSignals(false, false, false, false, false, false, false, null));
        RotationProbeGateDecision Step(RotationProbeSession s, bool enabled = true, bool observing = true, bool attached = true,
            bool bossConfirmed = true, bool targetValid = true, bool duoReady = true, NativeOutputAssessment? native = null,
            BossKey? profile = BossKey.LoneSwordmaster, ulong objectId = 0x1001, ulong entityId = 77) =>
            s.Step(enabled, observing, attached, bossConfirmed, targetValid, duoReady, native ?? clear, profile, objectId, entityId);

        // 一、禁用与尚未进入观察：门闩自身不请求求值，也不伪造重置需求。
        var disabledSession = new RotationProbeSession();
        var disabled = Step(disabledSession, enabled: false);
        check(disabled.State == RotationProbeState.Disabled && disabled.Action == RotationProbeGateAction.None &&
              !disabledSession.HasBoundTarget && !disabledSession.CoreMayHoldState,
            "门闩：开关关闭时只返回 Disabled，不求值、不绑定、不请求 ResetCore");
        var idle = new RotationProbeSession();
        var notObserving = Step(idle, observing: false);
        check(notObserving.State == RotationProbeState.NotObserving && notObserving.Action == RotationProbeGateAction.None && !idle.HasBoundTarget,
            "门闩：尚未观察时返回 NotObserving，不调用核心也不请求重置从未采样的实例");
        var detached = new RotationProbeSession();
        var notAttached = Step(detached, attached: false);
        check(notAttached.State == RotationProbeState.CoreNotAttached && notAttached.Action == RotationProbeGateAction.None && !detached.HasBoundTarget,
            "门闩：核心未手动初始化时返回 CoreNotAttached，不隐式加载");

        // 二、首次合法求值建立绑定；只有实际决定求值后由宿主 MarkSampled 才进入“可能有内存态”。
        var first = new RotationProbeSession();
        var firstDecision = Step(first);
        check(firstDecision.State == RotationProbeState.Sample && firstDecision.Action == RotationProbeGateAction.Evaluate &&
              first.HasBoundTarget && !first.CoreMayHoldState,
            "门闩：条件齐备首帧只返回一次 Evaluate 并记录绑定，尚未调用 Decide 时不假称持有核心状态");
        first.MarkSampled();
        var secondDecision = Step(first);
        check(secondDecision.Action == RotationProbeGateAction.Evaluate && first.CoreMayHoldState,
            "门闩：Decide 返回后标记可能有内存态；同一目标下一帧可再次只读求值");
        var notYetInvoked = new RotationProbeSession();
        Step(notYetInvoked);
        var abortedBeforeInvoke = Step(notYetInvoked, observing: false);
        check(abortedBeforeInvoke.Action == RotationProbeGateAction.None && !notYetInvoked.HasBoundTarget && !notYetInvoked.CoreMayHoldState,
            "门闩：只返回 Evaluate 而宿主未标记成功（例如调用前异常中止）时不请求对未调用实例做重置");

        // 三、求值之后失去资格：只重置一次，并清除上一目标的绑定。
        var leftObserve = new RotationProbeSession();
        Step(leftObserve); leftObserve.MarkSampled();
        var left = Step(leftObserve, observing: false);
        check(left.State == RotationProbeState.NotObserving && left.Action == RotationProbeGateAction.ResetCore &&
              !leftObserve.HasBoundTarget && !leftObserve.CoreMayHoldState,
            "门闩：采样后退出观察，返回 NotObserving 并请求 ResetCore、清除绑定");
        var stillIdle = Step(leftObserve, observing: false);
        check(stillIdle.Action == RotationProbeGateAction.None,
            "门闩：退出观察的后续静默帧不重复请求 ResetCore");

        var lostTarget = new RotationProbeSession();
        Step(lostTarget); lostTarget.MarkSampled();
        var invalid = Step(lostTarget, targetValid: false);
        check(invalid.State == RotationProbeState.WaitingForTarget && invalid.Action == RotationProbeGateAction.ResetCore &&
              !lostTarget.HasBoundTarget && !lostTarget.CoreMayHoldState,
            "门闩：目标死亡/不可选中后不再求值，请求 ResetCore 清除旧首领内存态");
        var invalidAgain = Step(lostTarget, targetValid: false);
        check(invalidAgain.Action == RotationProbeGateAction.None, "门闩：目标持续无效时不每帧重复 ResetCore");
        var recovered = Step(lostTarget, objectId: 0x1002, entityId: 88);
        check(recovered.Action == RotationProbeGateAction.Evaluate && lostTarget.HasBoundTarget,
            "门闩：目标恢复后从干净绑定重新求值，不继承失效前已清除的会话");

        var lostDuo = new RotationProbeSession();
        Step(lostDuo); lostDuo.MarkSampled();
        var duoInvalid = Step(lostDuo, duoReady: false);
        check(duoInvalid.State == RotationProbeState.WaitingForTarget && duoInvalid.Action == RotationProbeGateAction.ResetCore && !lostDuo.HasBoundTarget,
            "门闩：采样后双人队不完整时停止求值并请求 ResetCore，不保留旧双人上下文");
        var duoBack = Step(lostDuo);
        check(duoBack.Action == RotationProbeGateAction.Evaluate, "门闩：双人队重新完整后仅以完整快照重新求值");

        var lostBossConfirmation = new RotationProbeSession();
        Step(lostBossConfirmation); lostBossConfirmation.MarkSampled();
        var unconfirmed = Step(lostBossConfirmation, bossConfirmed: false);
        check(unconfirmed.State == RotationProbeState.WaitingForTarget && unconfirmed.Action == RotationProbeGateAction.ResetCore && !lostBossConfirmation.HasBoundTarget,
            "门闩：失去精确首领确认（例如目标变为无关对象）时阻止求值并要求清理核心状态");

        var lostAttachment = new RotationProbeSession();
        Step(lostAttachment); lostAttachment.MarkSampled();
        var unattached = Step(lostAttachment, attached: false);
        check(unattached.State == RotationProbeState.CoreNotAttached && unattached.Action == RotationProbeGateAction.None && !lostAttachment.HasBoundTarget,
            "门闩：核心实例已不在时仅报告 CoreNotAttached，不向空适配器请求重置");

        // 四、原生停手：任何“是”或未知阻断后，第一次离开采样就清理；再次全 Clear 重新求值。
        var held = new RotationProbeSession();
        Step(held); held.MarkSampled();
        var toBlocked = Step(held, native: blocked);
        check(toBlocked.State == RotationProbeState.HeldByNative && toBlocked.Action == RotationProbeGateAction.ResetCore && !held.CoreMayHoldState && !held.HasBoundTarget,
            "门闩：原生信号转为明确停手时请求 ResetCore，并丢弃目标绑定");
        var heldAgain = Step(held, native: blocked);
        check(heldAgain.State == RotationProbeState.HeldByNative && heldAgain.Action == RotationProbeGateAction.None,
            "门闩：持续被原生停手时不重复调用核心或重置");
        var toUnknown = Step(held, native: unknown);
        check(toUnknown.State == RotationProbeState.HeldByNative && toUnknown.Action == RotationProbeGateAction.None,
            "门闩：原生信号未读全仍视为不可求值，不把未知当成 Clear，也无旧状态可再重置");
        var clearAgain = Step(held, native: clear);
        check(clearAgain.Action == RotationProbeGateAction.Evaluate && held.HasBoundTarget && !held.CoreMayHoldState,
            "门闩：原生信号重新全 Clear 后以新绑定求值，必须先重新 MarkSampled 才表示可能持有状态");
        held.MarkSampled();
        var unknownAfterClear = Step(held, native: unknown);
        check(unknownAfterClear.State == RotationProbeState.HeldByNative && unknownAfterClear.Action == RotationProbeGateAction.ResetCore,
            "门闩：刚采样后的任一未知原生信号也触发 ResetCore，不放行核心状态跨过不确定帧");

        // 五、同一帧复用的身份不足为凭：对象号、实例号、模块任一变化都必须重新绑定。
        var switchObject = new RotationProbeSession();
        Step(switchObject); switchObject.MarkSampled();
        var objChanged = Step(switchObject, objectId: 0x2001, entityId: 77);
        check(objChanged.State == RotationProbeState.WaitingForTarget && objChanged.Action == RotationProbeGateAction.ResetCore &&
              objChanged.Reason.Contains("变化") && !switchObject.HasBoundTarget && !switchObject.CoreMayHoldState,
            "门闩：首领 GameObjectId 改变时本轮不把新对象当旧首领求值，先 ResetCore 并清绑定");
        var objChangedSameFrame = Step(switchObject, objectId: 0x2001, entityId: 77);
        check(objChangedSameFrame.Action == RotationProbeGateAction.Evaluate,
            "门闩：对象切换后的下一帧才允许对当前新身份建立干净绑定并 Evaluate");

        var switchEntity = new RotationProbeSession();
        Step(switchEntity); switchEntity.MarkSampled();
        var entityChanged = Step(switchEntity, objectId: 0x1001, entityId: 78);
        check(entityChanged.State == RotationProbeState.WaitingForTarget && entityChanged.Action == RotationProbeGateAction.ResetCore && !switchEntity.HasBoundTarget,
            "门闩：同一对象号但 EntityId 改变（同号替换）也要求 ResetCore 并重新绑定，不靠沿用号蒙混");
        check(Step(switchEntity, objectId: 0x1001, entityId: 78).Action == RotationProbeGateAction.Evaluate && switchEntity.HasBoundTarget,
            "门闩：新实例号在重置后的下一帧可独立建立绑定");

        var switchProfile = new RotationProbeSession();
        Step(switchProfile, profile: BossKey.LoneSwordmaster, objectId: 0x3001, entityId: 90); switchProfile.MarkSampled();
        var profileChanged = Step(switchProfile, profile: BossKey.Darya, objectId: 0x3001, entityId: 90);
        check(profileChanged.State == RotationProbeState.WaitingForTarget && profileChanged.Action == RotationProbeGateAction.ResetCore && !switchProfile.HasBoundTarget,
            "门闩：即使对象号与实例号碰巧相同，已识别模块从剑士变为海女也必须重置与重新绑定");
        check(Step(switchProfile, profile: BossKey.Darya, objectId: 0x3001, entityId: 90).Action == RotationProbeGateAction.Evaluate &&
              Step(switchProfile, profile: BossKey.Darya, objectId: 0x3001, entityId: 90).Action == RotationProbeGateAction.Evaluate,
            "门闩：新模块绑定稳定后连续同帧求值不被误判为切换");

        // 六、身份不全一律不调用；若此前持有状态则同时要求重置。
        foreach (var (label, profile, objectId, entityId) in new (string, BossKey?, ulong, ulong)[]
        {
            ("缺已识别模块", null, 0x1001UL, 77UL),
            ("对象号为零", BossKey.LoneSwordmaster, 0UL, 77UL),
            ("实例号为零", BossKey.LoneSwordmaster, 0x1001UL, 0UL),
        })
        {
            var fresh = new RotationProbeSession();
            var incomplete = Step(fresh, profile: profile, objectId: objectId, entityId: entityId);
            check(incomplete.State == RotationProbeState.WaitingForTarget && incomplete.Action == RotationProbeGateAction.None &&
                  incomplete.Reason.Contains("身份不完整") && !fresh.HasBoundTarget && !fresh.CoreMayHoldState,
                "门闩：" + label + "时即使上层布尔齐备也不 Evaluate、不绑定、不请求无意义的重置");
            Step(fresh); fresh.MarkSampled();
            var incompleteAfterSample = Step(fresh, profile: profile, objectId: objectId, entityId: entityId);
            check(incompleteAfterSample.State == RotationProbeState.WaitingForTarget && incompleteAfterSample.Action == RotationProbeGateAction.ResetCore &&
                  !fresh.HasBoundTarget && !fresh.CoreMayHoldState,
                "门闩：" + label + "发生在已采样后，要求 ResetCore 并清除旧绑定，不以未知身份继续求值");
        }

        // 七、停止/重新启用时本地会话明确清空，不把上次的绑定带给新观察。
        var reenable = new RotationProbeSession();
        Step(reenable); reenable.MarkSampled();
        var turnedOff = Step(reenable, enabled: false);
        check(turnedOff.State == RotationProbeState.Disabled && turnedOff.Action == RotationProbeGateAction.None &&
              !reenable.HasBoundTarget && !reenable.CoreMayHoldState,
            "门闩：开关关闭时 Forget 全部会话状态；由宿主 Detach 负责实例释放而不是门闩派发");
        var turnedOn = Step(reenable, objectId: 0x9001, entityId: 111);
        check(turnedOn.Action == RotationProbeGateAction.Evaluate && reenable.HasBoundTarget,
            "门闩：重新开启后对新目标重新绑定，不复用关闭前身份或可能存在的内存态");

        // 八、门闩只返回控制指令且全部绑定字段保持私有，不能从外部篡改目标归属。
        check(typeof(RotationProbeSession).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Length == 0 &&
              typeof(RotationProbeGateDecision).GetProperties().Select(p => p.Name).OrderBy(n => n).SequenceEqual(new[] { "Action", "Reason", "State" }),
            "门闩的绑定与内存态标记保持私有；外部只能读取决策，不能伪造或篡改 Reset/Evaluate 的目标归属");
    }
}
