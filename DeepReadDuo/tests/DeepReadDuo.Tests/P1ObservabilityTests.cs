using DeepReadDuo.Core;

public static class P1ObservabilityTests
{
    private const string OwnerA = "owner-token-observability-A1";
    private const string OwnerB = "owner-token-observability-B2";
    private const string Build = "BridgeObservability-Test-0.29";
    private const long Runtime = 89;
    private const DuoBridgeCapability Shadow = DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots | DuoBridgeCapability.Receipts;
    private const DuoBridgeCapability All = DuoBridgeContract.KnownCapabilities;

    private static DuoBridgeCapabilitiesV1 Caps(DuoBridgeCapability supported = All) => new(1, Build, Runtime, supported);
    private static DuoBridgeBeginRequest BeginReq(string owner = OwnerA, DuoBridgeCapability allowed = Shadow, long timeout = 500) =>
        new(1, Build, Runtime, owner, "SyntheticObservabilityDuty", allowed, timeout);
    private static DuoBridgeEventV1 Ev(long seq, long at = 16, params ulong[] targets) =>
        new(seq, at, 1001, 3, 45811, targets.Length == 0 ? new ulong[] { 2001 } : targets);
    private static DuoBridgePlanFrameV1 Fr(string owner, long epoch, long frame, long rev, params DuoBridgeEventV1[] events) =>
        new(owner, epoch, frame, rev, events);
    private static DuoBridgeChooseActionV1 Choose(string owner, long epoch, long frame, long plan, long rev) =>
        new(owner, epoch, frame, plan, rev);

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P1 本机桥只读健康观测：显式心跳/失败、租约到期、脱敏统计、限额历史与冻结 ==");
        const string subject = "健康观测";

        var fresh = new BridgeHealthMonitor(500);
        var freshReport = fresh.Poll(100);
        check(freshReport.Status == BridgeHealthStatus.Unknown && freshReport.ReasonCode == "HeartbeatNeverSeen" &&
              freshReport.ObservedOperations == 0 && freshReport.AcceptedOperations == 0 && freshReport.LeaseRemainingMs == 0 &&
              !freshReport.IsFrozen && freshReport.RecentTransitions.Count == 1 && freshReport.RecentTransitions[0].Status == BridgeHealthStatus.Unknown,
              subject + "：无心跳、无观察时明确为未知，不把初始零值当作健康");
        check(fresh.Heartbeat(100) && fresh.Poll(100) is { Status: BridgeHealthStatus.Unknown, ReasonCode: "NoSessionObservation" } &&
              fresh.Poll(600) is { Status: BridgeHealthStatus.Unknown, ReasonCode: "NoSessionObservation" } &&
              fresh.Poll(601) is { Status: BridgeHealthStatus.Unresponsive, ReasonCode: "HeartbeatTimeout" },
              subject + "：仅有心跳仍未知；500ms 超时边界到达时未超时，超过 1ms 即判无响应");
        try
        {
            var rejected = fresh.ReportSourceFailure(601, BridgeSourceFailure.None);
            check(!rejected, subject + "：None 不是失败类别，不能被当作失败输入");
        }
        catch (ArgumentOutOfRangeException)
        {
            check(true, subject + "：ReportSourceFailure 拒绝 None 失败类别");
        }

        // 用真实记录外壳产生的归一化结果驱动观测器，而不是手写理想状态。
        long clock = 1000;
        var rec = new RecordingBridgeSession(Caps(), () => clock);
        clock = 1000;
        rec.Begin(BeginReq());
        clock = 1100;
        rec.SubmitPlanFrame(Fr(OwnerA, 1, 0, 10, Ev(0, 16)));
        clock = 1150;
        rec.ChooseAction(Choose(OwnerA, 1, 0, 1, 10));
        var main = rec.Snapshot();
        check(main.Complete && main.Count == 3 && main.Entries.All(e => e.Outcome.Accepted), subject + "：前置记录器的开始、影子计划帧与空候选选择均被内核受理");

        var live = new BridgeHealthMonitor(500);
        live.Heartbeat(1000);
        var began = live.Observe(main.Entries[0].Outcome);
        var afterBegin = live.Poll(1000);
        check(began && afterBegin.Status == BridgeHealthStatus.Healthy && afterBegin.ReasonCode == null && afterBegin.SessionPhase == BridgeSessionPhase.Active &&
              afterBegin.SessionEpoch == 1 && afterBegin.LeaseExpiresAtMs > 1000 && afterBegin.LeaseRemainingMs == afterBegin.LeaseExpiresAtMs - 1000 &&
              afterBegin.ObservedOperations == 1 && afterBegin.AcceptedOperations == 1 && afterBegin.RejectedOperations == 0,
              subject + "：有心跳且活动租约未到期才健康，并同时显示代、到期时刻与剩余时长");
        live.Heartbeat(1100);
        live.Observe(main.Entries[1].Outcome);
        live.Heartbeat(1150);
        var afterAll = live.Observe(main.Entries[2].Outcome) ? live.Poll(1150) : freshReport;
        check(afterAll.Status == BridgeHealthStatus.Healthy && afterAll.ObservedOperations == 3 && afterAll.AcceptedOperations == 3 &&
              afterAll.RejectedOperations == 0 && afterAll.ShadowPlanAcks == 1 && afterAll.ShadowEmptyCandidateAcks == 1 &&
              afterAll.ShadowContractViolations == 0 && afterAll.UnexpectedCandidates == 0 && afterAll.LastPlanId == 1 &&
              afterAll.LastAckShadowOnly && afterAll.LeaseRemainingMs == afterAll.LeaseExpiresAtMs - 1150 && afterAll.LeaseRemainingMs > 0,
              subject + "：统计真实受理的影子计划帧与空候选，不把回执里的无候选误算作异常或真实动作");
        var expiry = afterAll.LeaseExpiresAtMs;
        live.Heartbeat(expiry - 1);
        var atExpiry = live.Poll(expiry);
        check(atExpiry.Status == BridgeHealthStatus.Expired && atExpiry.ReasonCode == "LeaseExpired" && atExpiry.LeaseRemainingMs == 0 &&
              atExpiry.SessionPhase == BridgeSessionPhase.Active,
              subject + "：即使内核尚未被调用清理，时钟到达租约到期点也就报告已到期");
        var silent = live.Poll(expiry + 500);
        check(silent.Status == BridgeHealthStatus.Unresponsive && silent.ReasonCode == "HeartbeatTimeout",
              subject + "：数据源沉默超过心跳阈值报告无响应，不用旧的健康结论掩盖");

        var source = new BridgeHealthMonitor(500);
        source.Heartbeat(1000);
        source.Observe(main.Entries[0].Outcome);
        var sourceHealthy = source.Poll(1000);
        var failedRead = source.ReportSourceFailure(1100, BridgeSourceFailure.ReadTimeout);
        var sourceBad = source.Poll(1100);
        check(sourceHealthy.Status == BridgeHealthStatus.Healthy && failedRead && sourceBad.Status == BridgeHealthStatus.Unknown &&
              sourceBad.ReasonCode == "ReadTimeout" && sourceBad.ObservedOperations == 1,
              subject + "：数据源报告读取超时立即转为未知，不伪装成健康或故障诊断");
        var sourceBack = source.Heartbeat(1200) ? source.Poll(1200) : freshReport;
        check(sourceBack.Status == BridgeHealthStatus.Healthy && sourceBack.ReasonCode == null && sourceBack.LeaseRemainingMs > 0,
              subject + "：新的有效心跳可证明数据源恢复，但只在原会话租约仍未到期时恢复健康");
        check(source.ReportSourceFailure(1250, BridgeSourceFailure.Disconnected) &&
              source.Poll(1250) is { Status: BridgeHealthStatus.Unknown, ReasonCode: "Disconnected" },
              subject + "：连接断开有独立的固定失败原因，不泄露原始异常文本");

        long rejectedClock = 2000;
        var recRejected = new RecordingBridgeSession(Caps(), () => rejectedClock);
        rejectedClock = 2000;
        recRejected.Begin(BeginReq());
        rejectedClock = 2100;
        recRejected.SubmitPlanFrame(Fr(OwnerA, 1, 0, 10, Ev(0, 16)));
        rejectedClock = 2200;
        recRejected.ChooseAction(Choose(OwnerB, 1, 0, 1, 10));
        rejectedClock = 100000;
        recRejected.ChooseAction(Choose(OwnerA, 1, 0, 1, 10));
        var rejectTranscript = recRejected.Snapshot();
        var rejectRead = new BridgeHealthMonitor(5000);
        rejectRead.Heartbeat(2000);
        rejectRead.Observe(rejectTranscript.Entries[0].Outcome);
        rejectRead.Heartbeat(2100);
        rejectRead.Observe(rejectTranscript.Entries[1].Outcome);
        rejectRead.Heartbeat(2200);
        rejectRead.Observe(rejectTranscript.Entries[2].Outcome);
        var afterForeign = rejectRead.Poll(2200);
        rejectRead.Heartbeat(100000);
        rejectRead.Observe(rejectTranscript.Entries[3].Outcome);
        var faulted = rejectRead.Poll(100000);
        check(afterForeign.Status == BridgeHealthStatus.Healthy && afterForeign.RejectedOperations == 1 &&
              afterForeign.RejectionsByCode.TryGetValue("OwnerMismatch", out var ownerMismatch) && ownerMismatch == 1 &&
              afterForeign.RejectionsByCode.Count == 1 && afterForeign.ObservedOperations == 3 && afterForeign.AcceptedOperations == 2,
              subject + "：异主选择被计入拒绝原因但当时活动租约仍健康，拒绝不掩盖会话相位");
        check(faulted.Status == BridgeHealthStatus.Faulted && faulted.ReasonCode == "SessionFaulted" && faulted.SessionPhase == BridgeSessionPhase.Faulted &&
              faulted.RejectedOperations == 2 && faulted.ObservedOperations == 4 && faulted.AcceptedOperations == 2 &&
              faulted.RejectionsByCode.TryGetValue("OwnerMismatch", out var ownerCount) && ownerCount == 1 &&
              faulted.RejectionsByCode.TryGetValue("LeaseExpired", out var leaseCount) && leaseCount == 1 && faulted.LeaseRemainingMs == 0,
              subject + "：内核到期故障后报告故障相位与两类脱敏拒绝计数，到期后剩余时间归零");

        long restartClock = 3000;
        var recRestart = new RecordingBridgeSession(Caps(), () => restartClock);
        recRestart.Begin(BeginReq());
        restartClock = 3100;
        recRestart.Cancel(new DuoBridgeCancelV1(OwnerA, 1, "synthetic-stop"));
        restartClock = 4000;
        recRestart.Begin(BeginReq(OwnerB, All));
        var restartTranscript = recRestart.Snapshot();
        var restarted = new BridgeHealthMonitor(500);
        restarted.Heartbeat(3000);
        restarted.Observe(restartTranscript.Entries[0].Outcome);
        restarted.Heartbeat(3100);
        restarted.Observe(restartTranscript.Entries[1].Outcome);
        var stopped = restarted.Poll(3100);
        restarted.Heartbeat(4000);
        restarted.Observe(restartTranscript.Entries[2].Outcome);
        var secondLife = restarted.Poll(4000);
        check(stopped.Status == BridgeHealthStatus.Stopped && stopped.ReasonCode == "SessionEnded" && stopped.SessionPhase == BridgeSessionPhase.Ended &&
              stopped.CancelledOperations == 1 && stopped.AcceptedOperations == 1 && stopped.RejectedOperations == 0 && stopped.ShadowEmptyCandidateAcks == 0,
              subject + "：成功取消计为已清理而非受理动作或拒绝，结束后显示停止相位");
        check(secondLife.Status == BridgeHealthStatus.Healthy && secondLife.SessionPhase == BridgeSessionPhase.Active && secondLife.SessionEpoch == 2 &&
              secondLife.ObservedOperations == 3 && secondLife.AcceptedOperations == 2 && secondLife.CancelledOperations == 1 && secondLife.RejectedOperations == 0 &&
              secondLife.LeaseRemainingMs > 0,
              subject + "：观察到新代开始后可重新健康，代递增且累计计数不被清零或误判为重启前故障");

        var malformed = new BridgeHealthMonitor(500);
        malformed.Heartbeat(100);
        var nullAccepted = malformed.Observe(null);
        var afterNull = malformed.Poll(100);
        check(!nullAccepted && afterNull.Status == BridgeHealthStatus.Unknown && afterNull.ReasonCode == "MalformedOutcome" &&
              afterNull.InvalidInputs == 1 && afterNull.ObservedOperations == 0 && afterNull.RejectedOperations == 0,
              subject + "：空观察结果失败关闭为畸形输入并转未知，不推进操作或拒绝统计");
        malformed.Heartbeat(110);
        var recoveredAfterNull = malformed.Poll(110);
        check(recoveredAfterNull.Status == BridgeHealthStatus.Unknown && recoveredAfterNull.ReasonCode == "NoSessionObservation",
              subject + "：畸形输入后恢复心跳只清除数据源故障，不凭空生成会话观察");
        var badOperation = main.Entries[2].Outcome with { Operation = (BridgeTranscriptOperation)999 };
        check(!malformed.Observe(badOperation) && malformed.Poll(1150) is { Status: BridgeHealthStatus.Unknown, ReasonCode: "MalformedOutcome" } afterBad &&
              afterBad.InvalidInputs == 2 && afterBad.RejectedOperations == 1 && afterBad.AcceptedOperations == 0 &&
              afterBad.RejectionsByCode.TryGetValue("UnclassifiedReject", out var unknownOp) && unknownOp == 1,
              subject + "：未知操作种类不进入任何正常分支，失败关闭并只记脱敏的未分类拒绝");

        var candidateWatch = new BridgeHealthMonitor(500);
        candidateWatch.Heartbeat(1000);
        candidateWatch.Observe(main.Entries[0].Outcome);
        candidateWatch.Heartbeat(1150);
        var candidateDrift = candidateWatch.Observe(main.Entries[2].Outcome with { CandidateReturned = true });
        var candidateReport = candidateWatch.Poll(1150);
        check(candidateDrift && candidateReport.Status == BridgeHealthStatus.Degraded && candidateReport.ReasonCode == "UnexpectedCandidate" &&
              candidateReport.UnexpectedCandidates == 1 && candidateReport.ShadowEmptyCandidateAcks == 0 && candidateReport.AcceptedOperations == 2,
              subject + "：本版影子选择若意外携带真实候选，健康降级并显式计数而不执行或掩盖");
        var shadowWatch = new BridgeHealthMonitor(500);
        shadowWatch.Heartbeat(1000);
        shadowWatch.Observe(main.Entries[0].Outcome);
        shadowWatch.Heartbeat(1100);
        var shadowDrift = shadowWatch.Observe(main.Entries[1].Outcome with { AckShadowOnly = false });
        var shadowReport = shadowWatch.Poll(1100);
        check(shadowDrift && shadowReport.Status == BridgeHealthStatus.Degraded && shadowReport.ReasonCode == "ShadowContractViolation" &&
              shadowReport.ShadowContractViolations == 1 && shadowReport.ShadowPlanAcks == 0 && shadowReport.UnexpectedCandidates == 0,
              subject + "：影子计划帧回执若否认影子属性则报告契约违例并降级，不把它计入影子确认数");

        var privacy = new BridgeHealthMonitor(5000);
        privacy.Heartbeat(2000);
        privacy.Observe(rejectTranscript.Entries[0].Outcome);
        privacy.Heartbeat(2200);
        var secret = "owner-token-RAW-SHOULD-NOT-LEAK";
        var tamperedReject = rejectTranscript.Entries[2].Outcome with { Code = "ownerSecretABCDEF", Reason = secret };
        privacy.Observe(tamperedReject);
        var privateReport = privacy.Poll(2200);
        var rendered = privateReport.ToString();
        check(privateReport.RejectedOperations == 1 && privateReport.RejectionsByCode.Count == 1 &&
              privateReport.RejectionsByCode.TryGetValue("UnclassifiedReject", out var secretCount) && secretCount == 1 &&
              privateReport.RejectionsByCode.Keys.All(k => k != "ownerSecretABCDEF" && k != "owner-token-RAW-SHOULD-NOT-LEAK") &&
              !rendered.Contains("ownerSecretABCDEF", StringComparison.Ordinal) && !rendered.Contains(secret, StringComparison.Ordinal) &&
              !rendered.Contains("owner-token-observability", StringComparison.Ordinal),
              subject + "：拒绝原因和代码只保留白名单值；被篡改的代码或原始理由中的令牌不进入报告或历史");

        var regressed = new BridgeHealthMonitor(500);
        regressed.Heartbeat(1000);
        regressed.Observe(main.Entries[0].Outcome);
        var beforeRegression = regressed.Poll(1000);
        var rejectedHeartbeat = regressed.Heartbeat(900);
        var regressedReport = regressed.Poll(900);
        regressed.Heartbeat(1100);
        regressed.Observe(main.Entries[1].Outcome);
        var stillRegressed = regressed.Poll(1100);
        check(beforeRegression.Status == BridgeHealthStatus.Healthy && !rejectedHeartbeat &&
              regressedReport.Status == BridgeHealthStatus.Unknown && regressedReport.ReasonCode == "ClockRegressed" &&
              stillRegressed.Status == BridgeHealthStatus.Unknown && stillRegressed.ReasonCode == "ClockRegressed",
              subject + "：时钟倒退的心跳不被接受并标记未知；之后即使新心跳与活动观察也不能自动洗白");
        regressed.Reset();
        var afterReset = regressed.Poll(500);
        check(afterReset.Status == BridgeHealthStatus.Unknown && afterReset.ReasonCode == "HeartbeatNeverSeen" && afterReset.ObservedOperations == 0 &&
              afterReset.AcceptedOperations == 0 && afterReset.RejectedOperations == 0 && afterReset.InvalidInputs == 0 && !afterReset.IsFrozen &&
              afterReset.RecentTransitions.Count == 1,
              subject + "：显式 Reset 清空统计、异常、冻结与回归标记，下一轮从全零未知重新开始");

        var frozenMonitor = new BridgeHealthMonitor(500);
        frozenMonitor.Heartbeat(1000);
        frozenMonitor.Observe(main.Entries[0].Outcome);
        var frozen = frozenMonitor.Freeze(1100, "HostStopped");
        var ignoredOutcome = frozenMonitor.Observe(main.Entries[1].Outcome);
        var ignoredHeartbeat = frozenMonitor.Heartbeat(1200);
        var ignoredFailure = frozenMonitor.ReportSourceFailure(1200, BridgeSourceFailure.Disconnected);
        var sameFrozen = frozenMonitor.Poll(999999);
        var sameAgain = frozenMonitor.Freeze(999999, "OtherReason");
        check(frozen.IsFrozen && frozen.Status == BridgeHealthStatus.Stopped && frozen.ReasonCode == "HostStopped" && frozen.ClockMs == 1100 &&
              frozen.ObservedOperations == 1 && frozen.AcceptedOperations == 1 && !ignoredOutcome && !ignoredHeartbeat && !ignoredFailure &&
              ReferenceEquals(frozen, sameFrozen) && ReferenceEquals(frozen, sameAgain) && frozenMonitor.IsFrozen &&
              frozen.RecentTransitions[^1].Status == BridgeHealthStatus.Stopped && frozen.RecentTransitions[^1].ReasonCode == "HostStopped",
              subject + "：停止时冻结最终脱敏快照，之后观察、心跳、失败与轮询均不能改写或解冻");
        var badReasonMonitor = new BridgeHealthMonitor(500);
        badReasonMonitor.Heartbeat(1000);
        badReasonMonitor.Observe(main.Entries[0].Outcome);
        var badReasonFrozen = badReasonMonitor.Freeze(1050, "HostStopped " + secret);
        check(badReasonFrozen.ReasonCode == "HostStopped" && !badReasonFrozen.ToString().Contains(secret, StringComparison.Ordinal),
              subject + "：冻结原因只允许短字母代码，夹带令牌或控制文本的回退为固定 HostStopped");

        var bounded = new BridgeHealthMonitor(100);
        long tick = 1000;
        for (var i = 0; i < 50; i++)
        {
            bounded.Heartbeat(tick);
            bounded.Poll(tick + 101);
            tick += 1000;
        }
        var boundedReport = bounded.Poll(tick - 1000 + 101);
        check(boundedReport.Status == BridgeHealthStatus.Unresponsive && boundedReport.ReasonCode == "HeartbeatTimeout" &&
              boundedReport.RecentTransitions.Count == BridgeHealthMonitor.MaxTransitions && boundedReport.RecentTransitions.Count == 32 &&
              boundedReport.RecentTransitions[^1].Status == BridgeHealthStatus.Unresponsive &&
              boundedReport.RecentTransitions[^1].PreviousStatus == BridgeHealthStatus.Unknown &&
              boundedReport.RecentTransitions[^1].ClockMs == tick - 1000 + 101 &&
              boundedReport.RecentTransitions.All(t => t.ReasonCode is "NoSessionObservation" or "HeartbeatTimeout"),
              subject + "：100 次真实健康变化只保留最近 32 条脱敏转移，最旧记录被限额淘汰而非无限增长");
    }
}
