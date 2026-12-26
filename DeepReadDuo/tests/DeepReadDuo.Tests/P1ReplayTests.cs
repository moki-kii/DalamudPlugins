using DeepReadDuo.Core;

public static class P1ReplayTests
{
    private const string OwnerA = "owner-token-transcript-A1";
    private const string OwnerB = "owner-token-transcript-B2";
    private const string Build = "BridgeReplay-Test-0.28";
    private const long Runtime = 88;
    private const DuoBridgeCapability Shadow = DuoBridgeCapability.ReadEvents | DuoBridgeCapability.WorldSnapshots | DuoBridgeCapability.Receipts;
    private const DuoBridgeCapability All = DuoBridgeContract.KnownCapabilities;

    private static DuoBridgeCapabilitiesV1 Caps(DuoBridgeCapability supported = All) => new(1, Build, Runtime, supported);
    private static DuoBridgeBeginRequest BeginReq(string owner = OwnerA, DuoBridgeCapability allowed = Shadow, long timeout = 500) =>
        new(1, Build, Runtime, owner, "SyntheticReplayDuty", allowed, timeout);
    private static DuoBridgeEventV1 Ev(long seq, long at = 16, params ulong[] targets) =>
        new(seq, at, 1001, 3, 45811, targets.Length == 0 ? new ulong[] { 2001 } : targets);
    private static DuoBridgePlanFrameV1 Fr(string owner, long epoch, long frame, long rev, params DuoBridgeEventV1[] events) =>
        new(owner, epoch, frame, rev, events);
    private static DuoBridgeChooseActionV1 Choose(string owner, long epoch, long frame, long plan, long rev) =>
        new(owner, epoch, frame, plan, rev);

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P1 事件记录与确定性回放：转录快照、拒绝路径、篡改与不完整检测 ==");

        var empty = new RecordingBridgeSession(Caps(), () => 10);
        var emptyTranscript = empty.Snapshot();
        var emptyReport = BridgeTranscriptReplayer.Replay(emptyTranscript);
        check(emptyTranscript.Complete && emptyTranscript.Count == 0 && emptyReport.Matched && emptyReport.ReplayedEntries == 0, "P1 空转录完整且可回放，零条操作也有一致报告");

        long clock = 1000;
        var rec = new RecordingBridgeSession(Caps(), () => clock);
        var b1 = rec.Begin(BeginReq());
        clock = 1400;
        var f0 = rec.SubmitPlanFrame(Fr(OwnerA, 1, 0, 10, Ev(0, 16, 5001), Ev(1, 32, 5001, 5002)));
        clock = 1450;
        var c0 = rec.ChooseAction(Choose(OwnerA, 1, 0, 1, 10));
        clock = 1500;
        var f1 = rec.SubmitPlanFrame(Fr(OwnerA, 1, 1, 10));
        clock = 1550;
        var staleChoose = rec.ChooseAction(Choose(OwnerA, 1, 0, 2, 10));
        clock = 1600;
        var foreignChoose = rec.ChooseAction(Choose(OwnerB, 1, 1, 2, 10));
        clock = 1999;
        var c1 = rec.ChooseAction(Choose(OwnerA, 1, 1, 2, 10));
        clock = 2000;
        var expiredChoose = rec.ChooseAction(Choose(OwnerA, 1, 1, 2, 10));
        clock = 2010;
        var sweptAfterFault = rec.SweepExpired();
        clock = 3000;
        var b2 = rec.Begin(BeginReq(OwnerB, All));
        clock = 3100;
        var f2a = rec.SubmitPlanFrame(Fr(OwnerB, 2, 0, 1, Ev(0, 8, 6001)));
        clock = 3150;
        var c2 = rec.ChooseAction(Choose(OwnerB, 2, 0, 1, 1));
        clock = 3200;
        var cancel1 = rec.Cancel(new DuoBridgeCancelV1(OwnerB, 2, "synthetic-stop"));
        clock = 3210;
        var cancel2 = rec.Cancel(new DuoBridgeCancelV1(OwnerB, 2, "duplicate-stop"));
        var sweptAfterCancel = rec.SweepExpired();
        var transcript = rec.Snapshot();
        var faultedAfterExpiry = transcript.Entries[8].Outcome.StateAfter == DuoBridgeSessionState.Faulted;
        check(b1.Accepted && f0.Accepted && f0.PlanId == 1 && c0.Accepted && c0.Candidate == null && c0.ShadowOnly &&
              f1.Accepted && f1.PlanId == 2 && f1.NextExpectedEventSequence == 2 && !staleChoose.Accepted && staleChoose.Code == "StaleOrUnknownFrame" &&
              !foreignChoose.Accepted && foreignChoose.Code == "OwnerMismatch" && c1.Accepted && c1.Candidate == null &&
              !expiredChoose.Accepted && expiredChoose.Code == "LeaseExpired" && !sweptAfterFault && faultedAfterExpiry &&
              rec.Session.State == DuoBridgeSessionState.Ended,
              "P1 记录外壳不改变内核判定：受理/拒绝/自动到期路径与直接调用一致");
        check(b2.Accepted && b2.SessionEpoch == 2 && f2a.Accepted && f2a.NextExpectedEventSequence == 1 && c2.Accepted && c2.Candidate == null &&
              cancel1.Cleaned && cancel1.Code == "Cancelled" && cancel2.Cleaned && cancel2.Code == "AlreadyInactive" && !sweptAfterCancel &&
              rec.Session.State == DuoBridgeSessionState.Ended, "P1 失活后重新开始重置事件序号并递增代；取消及重复取消均被记录");
        check(transcript.Complete && transcript.Count == 15 && rec.RecordedCount == 15 && transcript.Entries[0].Outcome.Operation == BridgeTranscriptOperation.Begin &&
              transcript.Entries[1].Outcome.Operation == BridgeTranscriptOperation.SubmitPlanFrame &&
              transcript.Entries[1].Outcome.StateAfter == DuoBridgeSessionState.Active && transcript.Entries[5].Outcome.Accepted == false &&
              transcript.Entries[8].Outcome.Operation == BridgeTranscriptOperation.SweepExpired && transcript.Entries[8].Outcome.StateAfter == DuoBridgeSessionState.Faulted &&
              transcript.Entries[9].Outcome.AckSessionEpoch == 2,
              "P1 转录逐次保留操作种类、时间戳、回执及会话快照，成功和拒绝尝试都在记录中");

        var replay = BridgeTranscriptReplayer.Replay(transcript);
        check(replay.Matched && replay.TotalEntries == 15 && replay.ReplayedEntries == 15 && replay.MismatchOrdinal == null && replay.Detail == null,
              "P1 同一转录在全新内核上按记录时钟完整重放，15 次回执与调用后状态逐字段一致");
        check(BridgeTranscriptReplayer.Replay(rec.Snapshot()).Matched, "P1 同一记录器可重复导出并重复回放，不消耗或修改转录");

        var targetList = new List<ulong> { 7001, 7002 };
        var eventList = new List<DuoBridgeEventV1> { new(0, 25, 4001, 9, 777, targetList) };
        var mutable = new RecordingBridgeSession(Caps(), () => 500);
        mutable.Begin(BeginReq());
        var mutableAck = mutable.SubmitPlanFrame(new DuoBridgePlanFrameV1(OwnerA, 1, 0, 1, eventList));
        var mutableTranscript = mutable.Snapshot();
        targetList.Add(9999);
        targetList[0] = 8888;
        eventList[0] = new DuoBridgeEventV1(99, 999, 999, 9, 9, new ulong[] { 9 });
        eventList.Add(Ev(1, 999, 1234));
        var savedFrame = mutableTranscript.Entries[1].PlanFrame!;
        var savedEvent = savedFrame.Events![0];
        check(mutableAck.Accepted && savedFrame.Events!.Count == 1 && savedEvent.Sequence == 0 && savedEvent.AtMsFromStart == 25 && savedEvent.SourceGameObjectId == 4001 &&
              savedEvent.TargetGameObjectIds.Count == 2 && savedEvent.TargetGameObjectIds[0] == 7001 && savedEvent.TargetGameObjectIds[1] == 7002 &&
              BridgeTranscriptReplayer.Replay(mutableTranscript).Matched,
              "P1 受理帧的事件与目标列表被深拷贝，调用方事后修改原列表不会改写转录或破坏回放");

        var badEntries = transcript.Entries.ToList();
        badEntries[8] = badEntries[8] with { Outcome = badEntries[8].Outcome with { AckPlanId = 999 } };
        var tampered = new BridgeTranscript(transcript.AdvertisedCapabilities, badEntries);
        var tamperReport = BridgeTranscriptReplayer.Replay(tampered);
        check(!tamperReport.Matched && tamperReport.MismatchOrdinal == 8 && tamperReport.Detail == "OutcomeMismatch" && tamperReport.Expected?.AckPlanId == 999 &&
              tamperReport.Actual?.AckPlanId == 2 && tamperReport.ReplayedEntries == 8, "P1 篡改任一已记录回执会定位到首次不一致位置并给出期望/实际结果");

        var changedCapability = new BridgeTranscript(transcript.AdvertisedCapabilities! with { BuildIdentity = "OtherReplayBuild" }, transcript.Entries);
        var changedReport = BridgeTranscriptReplayer.Replay(changedCapability);
        check(!changedReport.Matched && changedReport.MismatchOrdinal == 0 && changedReport.Detail == "OutcomeMismatch" && changedReport.Expected?.Code == "Started" &&
              changedReport.Actual?.Code == "IdentityMismatch" && !changedReport.Actual!.Accepted, "P1 用不同构建身份回放会在首个开始回执发现差异，不默默适配");

        var incomplete = new BridgeTranscript(transcript.AdvertisedCapabilities, transcript.Entries, false);
        var incompleteReport = BridgeTranscriptReplayer.Replay(incomplete);
        check(!incompleteReport.Matched && incompleteReport.Detail == "TranscriptIncomplete" && incompleteReport.TotalEntries == 15 && incompleteReport.ReplayedEntries == 0 &&
              incompleteReport.MismatchOrdinal == null, "P1 标记不完整的截断转录拒绝回放，不把部分记录当作完整历史");
        var missingReport = BridgeTranscriptReplayer.Replay(null);
        check(!missingReport.Matched && missingReport.Detail == "MissingTranscript" && missingReport.TotalEntries == 0, "P1 缺失转录回放失败关闭");
        var malformed = new BridgeTranscript(transcript.AdvertisedCapabilities, new BridgeTranscriptEntry[] { null! });
        var malformedReport = BridgeTranscriptReplayer.Replay(malformed);
        check(!malformedReport.Matched && malformedReport.Detail == "MalformedEntry" && malformedReport.MismatchOrdinal == 0, "P1 空记录项报告畸形而不是抛异常或跳过");

        var nullClock = 42;
        var invalidRec = new RecordingBridgeSession(Caps() with { RuntimeInstanceId = 0 }, () => nullClock);
        var badBegin = invalidRec.Begin(BeginReq());
        var badPlan = invalidRec.SubmitPlanFrame(null);
        var badChoose = invalidRec.ChooseAction(null);
        var badCancel = invalidRec.Cancel(null);
        var badSweep = invalidRec.SweepExpired();
        var rejectedTranscript = invalidRec.Snapshot();
        var rejectedReplay = BridgeTranscriptReplayer.Replay(rejectedTranscript);
        check(!badBegin.Accepted && badBegin.Code == "InvalidAdvertisement" && !badPlan.Accepted && !badChoose.Accepted && !badCancel.Cleaned && !badSweep &&
              rejectedTranscript.Count == 5 && rejectedTranscript.Entries[0].BeginRequest != null && rejectedTranscript.Entries[1].PlanFrame == null &&
              rejectedReplay.Matched && rejectedReplay.ReplayedEntries == 5, "P1 非法能力声明和空请求全部拒绝的路径也可记录并逐条重放出相同结果");

        var rawClock = new RecordingBridgeSession(Caps());
        var rawSnapshot = rawClock.Snapshot();
        check(rawSnapshot.Entries.Count == 0 && rawSnapshot.AdvertisedCapabilities == Caps(), "P1 记录器可缺省使用系统单调时钟，空转录快照仍携带原始能力声明");
        check(transcript.Entries[0].Outcome.ClockMs == 1000 && transcript.Entries[1].Outcome.ClockMs == 1400 && transcript.Entries[1].Outcome.AckValidUntilMs == 1900 &&
              transcript.Entries[0].Outcome.AckValidUntilMs == 1500, "P1 每条记录保存调用时虚拟时钟与实际回执到期时刻，供回放重建租约时序");
    }
}
