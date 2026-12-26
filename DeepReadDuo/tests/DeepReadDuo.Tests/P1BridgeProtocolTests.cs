using DeepReadDuo.Core;

public static class P1BridgeProtocolTests
{
    private const string Owner = "owner-token-00000001";
    private const string Build = "BridgeBuild-Test-0.27";
    private const long Runtime = 77;
    private const DuoBridgeCapability All = DuoBridgeContract.KnownCapabilities;

    private static DuoBridgeCapabilitiesV1 Caps(DuoBridgeCapability supported = All) => new(1, Build, Runtime, supported);
    private static DuoBridgeBeginRequest BeginReq(string owner = Owner, DuoBridgeCapability allowed = DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots | DuoBridgeCapability.Receipts, long timeout = 500, int protocol = 1, string build = Build, long runtime = Runtime, string duty = "SyntheticDuty") =>
        new(protocol, build, runtime, owner, duty, allowed, timeout);
    private static DuoBridgeEventV1 Ev(long seq, long at = 16, params ulong[] targets) => new(seq, at, 1001, 3, 45811, targets.Length == 0 ? new ulong[] { 2001 } : targets);
    private static DuoBridgePlanFrameV1 Fr(string owner, long epoch, long frame, long rev = 1, IReadOnlyList<DuoBridgeEventV1>? events = null) => new(owner, epoch, frame, rev, events ?? Array.Empty<DuoBridgeEventV1>());

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P1 本机桥协议内核：能力、所有者代、连续序号、续期与空动作影子回执 ==");
        var full = DuoBridgeCapabilityRules.Assess(Caps());
        check(full.Valid && full.ShadowReady && full.MovementReady && full.FacingReady && full.ActionReady, "P1 完整能力声明通过且仅表示数据能力齐备");
        check(!DuoBridgeCapabilityRules.Assess(Caps() with { ProtocolVersion = 2 }).Valid, "P1 协议版本不符拒绝");
        check(!DuoBridgeCapabilityRules.Assess(Caps() with { BuildIdentity = "" }).Valid && !DuoBridgeCapabilityRules.Assess(Caps() with { BuildIdentity = " x" }).Valid, "P1 构建身份为空或含首尾空白拒绝");
        check(!DuoBridgeCapabilityRules.Assess(Caps() with { RuntimeInstanceId = 0 }).Valid, "P1 运行实例缺失拒绝");
        check(!DuoBridgeCapabilityRules.Assess(Caps(All | (DuoBridgeCapability)(1 << 30))).Valid, "P1 能力未知位拒绝而不是忽略");
        var noReceipts = DuoBridgeCapabilityRules.Assess(Caps(All & ~DuoBridgeCapability.Receipts));
        check(!noReceipts.Valid && !noReceipts.ShadowReady, "P1 无回执能力不能进入影子观察");
        var noPath = DuoBridgeCapabilityRules.Assess(Caps(All & ~DuoBridgeCapability.PathQueries));
        check(noPath.Valid && noPath.ShadowReady && !noPath.MovementReady && noPath.ActionReady, "P1 缺路径查询只缺移动资格，不冒报或连带否定无关能力");
        var noAction = DuoBridgeCapabilityRules.Assess(Caps(All & ~DuoBridgeCapability.TargetControl));
        check(noAction.Valid && !noAction.ActionReady && noAction.MovementReady, "P1 缺目标控制不算动作能力齐备");

        long clock = 1000;
        var s = new BridgeSessionCore(Caps(), () => clock);
        var invalidAdv = new BridgeSessionCore(Caps() with { RuntimeInstanceId = 0 }, () => clock);
        check(!invalidAdv.Begin(BeginReq()).Accepted && invalidAdv.State == DuoBridgeSessionState.Idle, "P1 非法能力声明不能开始会话");

        var badProto = s.Begin(BeginReq(protocol: 2));
        var badBuild = s.Begin(BeginReq(build: "OtherBuild"));
        var badRuntime = s.Begin(BeginReq(runtime: 78));
        var badOwner = s.Begin(BeginReq(owner: "short") with { OwnerToken = " bad token " });
        var badDuty = s.Begin(BeginReq() with { DutyCode = "" });
        var badCaps = s.Begin(BeginReq(allowed: DuoBridgeCapability.None));
        var unknown = s.Begin(BeginReq(allowed: DuoBridgeCapability.ReadEvents | (DuoBridgeCapability)(1 << 29)));
        var tooShort = s.Begin(BeginReq(timeout: 49));
        var tooLong = s.Begin(BeginReq(timeout: 60001));
        check(!badProto.Accepted && !badBuild.Accepted && !badRuntime.Accepted && !badOwner.Accepted && !badDuty.Accepted && !badCaps.Accepted && !unknown.Accepted && !tooShort.Accepted && !tooLong.Accepted &&
              s.State == DuoBridgeSessionState.Idle && s.SessionEpoch == 0, "P1 伪造版本/身份/令牌/能力/超时均拒绝且不消耗代");

        var weak = new BridgeSessionCore(Caps(All & ~DuoBridgeCapability.PathQueries), () => clock);
        var weakMove = weak.Begin(BeginReq(allowed: DuoBridgeCapability.MovementGoals | DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots | DuoBridgeCapability.Receipts));
        var weakFace = new BridgeSessionCore(Caps(All & ~DuoBridgeCapability.FacingRequests), () => clock);
        var weakFaceR = weakFace.Begin(BeginReq(allowed: DuoBridgeCapability.FacingRequests | DuoBridgeCapability.ReadEvents));
        var weakAction = new BridgeSessionCore(Caps(All & ~DuoBridgeCapability.ActionCandidates), () => clock);
        var weakActionR = weakAction.Begin(BeginReq(allowed: DuoBridgeCapability.ActionCandidates | DuoBridgeCapability.ReadEvents));
        check(!weakMove.Accepted && weakMove.Code == "MissingCapability" && !weakFaceR.Accepted && !weakActionR.Accepted && weak.State == DuoBridgeSessionState.Idle, "P1 能力依赖不齐时拒绝声明移动、面向、动作或目标的新会话");

        var begin = s.Begin(BeginReq());
        check(begin.Accepted && begin.Code == "Started" && s.State == DuoBridgeSessionState.Active && s.SessionEpoch == 1 && s.LeaseExpiresAtMs == 1500 && s.ShadowOnly, "P1 合法所有者开始影子会话并获得单调代与到期时刻");
        var second = s.Begin(BeginReq(owner: "owner-token-00000002"));
        check(!second.Accepted && second.Code == "AlreadyActive" && s.SessionEpoch == 1, "P1 活动会话期间第二个所有者不能抢占或换代");

        var wrongOwnerFrame = s.SubmitPlanFrame(Fr("owner-token-00000002", 1, 0));
        check(!wrongOwnerFrame.Accepted && wrongOwnerFrame.Code == "OwnerMismatch" && s.State == DuoBridgeSessionState.Active && s.LeaseExpiresAtMs == 1500, "P1 错误所有者帧被拒且不顺延有效租约");
        var wrongEpoch = s.SubmitPlanFrame(Fr(Owner, 0, 0));
        check(!wrongEpoch.Accepted && wrongEpoch.Code == "StaleSessionEpoch" && s.LastPlanId == 0, "P1 旧会话代帧被拒且不产计划");
        clock = 1400;
        var frame0 = s.SubmitPlanFrame(Fr(Owner, 1, 0, 10, new[] { Ev(0), Ev(1) }));
        check(frame0.Accepted && frame0.Code == "ShadowFrameAccepted" && frame0.PlanId == 1 && frame0.ValidUntilMs == 1900 && frame0.ShadowOnly && frame0.NextExpectedEventSequence == 2 &&
              s.LastAcceptedFrame == 0 && s.NextExpectedEventSequence == 2 && s.AllowedCapabilities == (DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots | DuoBridgeCapability.Receipts), "P1 合法首帧受理并续期，只生成影子计划号");
        var dupFrame = s.SubmitPlanFrame(Fr(Owner, 1, 0, 11, new[] { Ev(2) }));
        check(!dupFrame.Accepted && dupFrame.Code == "DuplicateOrOutOfOrderFrame" && s.State == DuoBridgeSessionState.Active && s.LastPlanId == 1 && s.NextExpectedEventSequence == 2 && s.LeaseExpiresAtMs == 1900, "P1 重放已受理帧不重复续期、不推进事件、不产新计划、不使会话失活");

        var beforeReject = s.LastPlanId;
        clock = 1899;
        var choose = s.ChooseAction(new DuoBridgeChooseActionV1(Owner, 1, 0, 1, 10));
        check(choose.Accepted && choose.Code == "ShadowOnlyNoCandidate" && choose.Candidate == null && choose.ShadowOnly && s.LastPlanId == beforeReject, "P1 时效内合法询问仍固定返回空候选与影子标记");
        var badChooseFrame = s.ChooseAction(new DuoBridgeChooseActionV1(Owner, 1, 1, 1, 10));
        var badChoosePlan = s.ChooseAction(new DuoBridgeChooseActionV1(Owner, 1, 0, 2, 10));
        var badChooseRev = s.ChooseAction(new DuoBridgeChooseActionV1(Owner, 1, 0, 1, 9));
        var badChooseOwner = s.ChooseAction(new DuoBridgeChooseActionV1("owner-token-00000002", 1, 0, 1, 10));
        var badChooseEpoch = s.ChooseAction(new DuoBridgeChooseActionV1(Owner, 0, 0, 1, 10));
        check(!badChooseFrame.Accepted && !badChoosePlan.Accepted && !badChooseRev.Accepted && !badChooseOwner.Accepted && !badChooseEpoch.Accepted &&
              badChooseFrame.Code == "StaleOrUnknownFrame" && badChoosePlan.Code == "StaleOrUnknownPlan" && badChooseRev.Code == "RevisionMismatch" &&
              s.State == DuoBridgeSessionState.Active, "P1 询问必须匹配当前所有者代、帧、计划号与修订号");
        clock = 1900;
        var expiredFrame = s.SubmitPlanFrame(Fr(Owner, 1, 1, 11));
        var expiredChoose = s.ChooseAction(new DuoBridgeChooseActionV1(Owner, 1, 0, 1, 10));
        check(!expiredFrame.Accepted && expiredFrame.Code == "LeaseExpired" && !expiredChoose.Accepted && expiredChoose.Code == "SessionFaulted" && s.State == DuoBridgeSessionState.Faulted && s.LeaseExpiresAtMs == 0, "P1 到期边界起旧计划与询问同时失效");
        var afterFault = s.SubmitPlanFrame(Fr(Owner, 1, 1, 11));
        check(!afterFault.Accepted && afterFault.Code == "SessionFaulted", "P1 失活会话不能靠新帧复活");
        clock = 3000;
        var oldEpoch = s.SessionEpoch;
        var restart = s.Begin(BeginReq(owner: "owner-token-00000002"));
        var replayOld = s.SubmitPlanFrame(Fr(Owner, oldEpoch, 0, 1));
        check(restart.Accepted && restart.SessionEpoch == oldEpoch + 1 && s.State == DuoBridgeSessionState.Active && !replayOld.Accepted && replayOld.Code == "OwnerMismatch" && s.LastPlanId == 0, "P1 失活后可重新开始但代递增，旧所有者旧代帧不能作用于新会话");

        // 帧号缺口与事件序号缺口是不同边界，任一被证明缺序即失活，且不能部分提交。
        long c2 = 100;
        var gap = new BridgeSessionCore(Caps(), () => c2);
        var gb = gap.Begin(BeginReq());
        var g0 = gap.SubmitPlanFrame(Fr(Owner, gb.SessionEpoch, 0, 1, new[] { Ev(0) }));
        var gSkip = gap.SubmitPlanFrame(Fr(Owner, gb.SessionEpoch, 2, 2));
        var gAfter = gap.SubmitPlanFrame(Fr(Owner, gb.SessionEpoch, 1, 2));
        check(g0.Accepted && !gSkip.Accepted && gSkip.Code == "FrameGap" && gap.State == DuoBridgeSessionState.Faulted && gAfter.Code == "SessionFaulted", "P1 帧号缺口立即失活，随后补帧不能恢复");

        var events = new BridgeSessionCore(Caps(), () => c2);
        var eb = events.Begin(BeginReq());
        var e0 = events.SubmitPlanFrame(Fr(Owner, eb.SessionEpoch, 0, 1, new[] { Ev(0), Ev(1) }));
        var eDup = events.SubmitPlanFrame(Fr(Owner, eb.SessionEpoch, 1, 2, new[] { Ev(1), Ev(2) }));
        check(e0.Accepted && !eDup.Accepted && eDup.Code == "InvalidEventSequenceOrEnvelope" && events.State == DuoBridgeSessionState.Faulted && events.LastPlanId == 1, "P1 事件序号重复导致整帧拒绝并失活，不留下部分计划");
        var e2b = events.Begin(BeginReq());
        var gapE = events.SubmitPlanFrame(Fr(Owner, e2b.SessionEpoch, 0, 1, new[] { Ev(0), Ev(2) }));
        check(e2b.Accepted && !gapE.Accepted && gapE.NextExpectedEventSequence == 0 && events.NextExpectedEventSequence == 0 && events.State == DuoBridgeSessionState.Faulted, "P1 事件跳号不会提交缺口前的合法事件");
        var regressiveEvent = new BridgeSessionCore(Caps(), () => c2);
        var rb = regressiveEvent.Begin(BeginReq());
        var negAt = regressiveEvent.SubmitPlanFrame(Fr(Owner, rb.SessionEpoch, 0, 1, new[] { Ev(0, -1) }));
        check(negAt.Code == "InvalidEventSequenceOrEnvelope" && regressiveEvent.State == DuoBridgeSessionState.Faulted, "P1 负事件相对时间视为非法信封");
        var zeroTarget = new BridgeSessionCore(Caps(), () => c2);
        var zb = zeroTarget.Begin(BeginReq());
        var z = zeroTarget.SubmitPlanFrame(Fr(Owner, zb.SessionEpoch, 0, 1, new[] { Ev(0, 0, 0) }));
        check(z.Code == "InvalidEventSequenceOrEnvelope" && zeroTarget.State == DuoBridgeSessionState.Faulted, "P1 事件目标含空对象标识拒绝");
        var oversizedTargets = new ulong[DuoBridgeContract.MaxTargetsPerEvent + 1];
        Array.Fill(oversizedTargets, 2001UL);
        var ot = new BridgeSessionCore(Caps(), () => c2);
        var otb = ot.Begin(BeginReq());
        var otR = ot.SubmitPlanFrame(Fr(Owner, otb.SessionEpoch, 0, 1, new[] { Ev(0, 0, oversizedTargets) }));
        check(otR.Code == "InvalidEventSequenceOrEnvelope" && ot.State == DuoBridgeSessionState.Faulted, "P1 超过事件目标上限拒绝");
        var missingEvents = new BridgeSessionCore(Caps(), () => c2);
        var mb = missingEvents.Begin(BeginReq());
        var m = missingEvents.SubmitPlanFrame(new DuoBridgePlanFrameV1(Owner, mb.SessionEpoch, 0, 1, null));
        check(m.Code == "MissingEvents" && missingEvents.State == DuoBridgeSessionState.Faulted, "P1 未区分空列表与缺失事件列表，缺失视为协议违约");

        var rev = new BridgeSessionCore(Caps(), () => c2);
        var revB = rev.Begin(BeginReq());
        var r0 = rev.SubmitPlanFrame(Fr(Owner, revB.SessionEpoch, 0, 5));
        var r1 = rev.SubmitPlanFrame(Fr(Owner, revB.SessionEpoch, 1, 5));
        var rDrop = rev.SubmitPlanFrame(Fr(Owner, revB.SessionEpoch, 2, 4));
        check(r0.Accepted && r0.NextExpectedEventSequence == 0 && r1.Accepted && r1.PlanId == 2 && !rDrop.Accepted && rDrop.Code == "WorldRevisionRegressed" && rev.State == DuoBridgeSessionState.Faulted, "P1 空事件帧合法且世界修订可持平；修订倒退立即失活");

        var emptyPlan = new BridgeSessionCore(Caps(), () => c2);
        var epb = emptyPlan.Begin(BeginReq());
        var noPlan = emptyPlan.ChooseAction(new DuoBridgeChooseActionV1(Owner, epb.SessionEpoch, 0, 0, 0));
        check(!noPlan.Accepted && noPlan.Code == "StaleOrUnknownFrame" && noPlan.Candidate == null, "P1 未受理任何世界帧时不允许询问动作候选");

        var exe = new BridgeSessionCore(Caps(), () => c2);
        var xb = exe.Begin(BeginReq(allowed: All));
        var x0 = exe.SubmitPlanFrame(Fr(Owner, xb.SessionEpoch, 0, 1));
        var xa = exe.ChooseAction(new DuoBridgeChooseActionV1(Owner, xb.SessionEpoch, 0, x0.PlanId, 1));
        check(xb.Accepted && x0.Accepted && xa.Accepted && xa.Candidate == null && xa.ShadowOnly && exe.ShadowOnly && exe.LastPlanId == x0.PlanId, "P1 即使声明全部执行能力，本版仍只返回空候选与影子回执");

        var cancel = new BridgeSessionCore(Caps(), () => c2);
        var cb = cancel.Begin(BeginReq());
        cancel.SubmitPlanFrame(Fr(Owner, cb.SessionEpoch, 0, 1));
        var wrongCancel = cancel.Cancel(new DuoBridgeCancelV1("owner-token-00000002", cb.SessionEpoch, "x"));
        var oldCancel = cancel.Cancel(new DuoBridgeCancelV1(Owner, cb.SessionEpoch - 1, "x"));
        var still = cancel.Begin(BeginReq(owner: "owner-token-00000002"));
        var goodCancel = cancel.Cancel(new DuoBridgeCancelV1(Owner, cb.SessionEpoch, "manual takeover"));
        var afterCancel = cancel.SubmitPlanFrame(Fr(Owner, cb.SessionEpoch, 1, 2));
        var repeat = cancel.Cancel(new DuoBridgeCancelV1(Owner, cb.SessionEpoch, "again"));
        check(!wrongCancel.Cleaned && wrongCancel.Code == "OwnerOrEpochMismatch" && !oldCancel.Cleaned && !still.Accepted && still.Code == "AlreadyActive" &&
              goodCancel.Cleaned && goodCancel.Code == "Cancelled" && cancel.State == DuoBridgeSessionState.Ended && cancel.LastPlanId == 1 && cancel.LeaseExpiresAtMs == 0 &&
              afterCancel.Code == "NoActiveSession" && repeat.Cleaned && repeat.Code == "AlreadyInactive", "P1 只有当前所有者代能取消；取消清空计划且幂等，错误取消不误伤现行会话");
        var reBegin = cancel.Begin(BeginReq());
        check(reBegin.Accepted && reBegin.SessionEpoch == cb.SessionEpoch + 1 && cancel.LastPlanId == 0 && cancel.LeaseExpiresAtMs == c2 + 500, "P1 显式取消后可再开始且旧代已递增");

        var end = new BridgeSessionCore(Caps(), () => c2);
        var en = end.Begin(BeginReq());
        var d0 = end.SubmitPlanFrame(Fr(Owner, en.SessionEpoch, 0, 1));
        c2 += 500;
        var lateFrame = end.SubmitPlanFrame(Fr(Owner, en.SessionEpoch, 1, 2));
        var lateCancel = end.Cancel(new DuoBridgeCancelV1(Owner, en.SessionEpoch, "late"));
        check(en.Accepted && d0.Accepted && lateFrame.Code == "LeaseExpired" && lateCancel.Cleaned && lateCancel.Code == "AlreadyInactive" && end.State == DuoBridgeSessionState.Faulted, "P1 无帧续期到期后看门狗直接作废，迟到取消只能确认已不活动");
        var noBegin = end.Begin(BeginReq(timeout: 0));
        check(!noBegin.Accepted && end.Begin(BeginReq()) is { Accepted: true } && end.State == DuoBridgeSessionState.Active, "P1 在已失活会话上的非法开始不破坏后续重新开始");
    }
}
