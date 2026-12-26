using DeepReadDuo.Core;

internal static class ArchitectureTests
{
    private sealed class FakeDisposable : IDisposable
    {
        private readonly List<string> _log;
        public int Calls { get; private set; }
        public FakeDisposable(List<string> log) => _log = log;
        public void Dispose() { Calls++; _log.Add("tracked-dispose"); }
    }

    private sealed class FakeBus : IBossModControlBus
    {
        public bool HasPauseMovement { get; set; } = true;
        public bool HasConfiguration { get; set; } = true;
        public Dictionary<string, bool> Flags { get; } = new(StringComparer.Ordinal);
        private bool _paused;
        /// <summary>模拟 BossMod 的同一份原生状态：PauseMovement 端点与 AIConfig.ForbidMovement 应保持同步。</summary>
        public bool Paused
        {
            get => _paused;
            set { _paused = value; if (Flags.ContainsKey("ForbidMovement")) Flags["ForbidMovement"] = value; }
        }
        public bool ThrowOnRead { get; set; }
        public bool ThrowOnSet { get; set; }
        public bool ThrowOnWrite { get; set; }
        public bool IgnorePauseWrites { get; set; }
        public bool IgnoreFlagWrites { get; set; }
        public bool FailNextReadAfterSet { get; set; }
        public int SetCalls { get; private set; }
        public int FlagWriteCalls { get; private set; }
        public int ReadCalls { get; private set; }
        private int _failedReadsLeft;

        public bool TryReadFlag(string fieldName, out bool value)
        {
            ReadCalls++;
            if (ThrowOnRead) throw new InvalidOperationException("synthetic read failure");
            if (_failedReadsLeft > 0) { _failedReadsLeft--; value = false; return false; }
            if (fieldName == "ForbidMovement") { value = _paused; return true; }
            return Flags.TryGetValue(fieldName, out value);
        }

        public bool TryWriteFlag(string fieldName, bool value)
        {
            FlagWriteCalls++;
            if (ThrowOnWrite) throw new InvalidOperationException("synthetic flag write failure");
            if (IgnoreFlagWrites) return true;
            if (!Flags.ContainsKey(fieldName)) return false;
            Flags[fieldName] = value;
            if (fieldName == "ForbidMovement") _paused = value;
            return true;
        }

        public bool TrySetMovementPaused(bool paused)
        {
            SetCalls++;
            if (ThrowOnSet) throw new InvalidOperationException("synthetic pause failure");
            if (!IgnorePauseWrites) { _paused = paused; if (Flags.ContainsKey("ForbidMovement")) Flags["ForbidMovement"] = paused; }
            if (FailNextReadAfterSet) { FailNextReadAfterSet = false; _failedReadsLeft = 1; }
            return true;
        }
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== 插件内自持架构：生命周期作用域、帧预算调度、BossMod 官方 IPC 控制租约 ==");
        LifetimeTests(check);
        SchedulerTests(check);
        ControlLeaseTests(check);
    }

    private static void LifetimeTests(Action<bool, string> check)
    {
        var order = new List<string>();
        var lifetime = new FeatureLifetime();
        lifetime.Add(() => order.Add("first-registered"));
        lifetime.OnStopping(() => order.Add("second-registered"));
        var resource = new FakeDisposable(order);
        var returned = lifetime.Track(resource);
        var countBefore = lifetime.CleanupCount;
        lifetime.Dispose();
        check(ReferenceEquals(returned, resource) && countBefore == 3 && order.SequenceEqual(new[] { "tracked-dispose", "second-registered", "first-registered" }) && resource.Calls == 1,
            "生命周期：Track 登记的可释放资源与清理动作按登记逆序各执行一次");
        check(!lifetime.IsActive && lifetime.IsStopping && lifetime.CleanupCount == 0, "生命周期：停止后状态为 Stopping/非 Active，登记表已清空");
        lifetime.Dispose();
        check(resource.Calls == 1 && order.Count == 3, "生命周期：重复 Dispose 幂等，不重复释放资源");
        lifetime.Add(() => order.Add("late-add-runs-now"));
        check(order[^1] == "late-add-runs-now", "生命周期：停止后追加的清理立即执行，不留悬空资源");
        var threw = false;
        try { lifetime.ThrowIfStopping(); } catch (ObjectDisposedException) { threw = true; }
        check(threw, "生命周期：停止流程中 ThrowIfStopping 拒绝新建长期资源");

        var reentrantEvents = new List<string>();
        var reentrant = new FeatureLifetime();
        reentrant.Add(() => reentrantEvents.Add("outer"));
        reentrant.Add(() =>
        {
            reentrantEvents.Add("cleanup-start");
            reentrant.Add(() => reentrantEvents.Add("late-in-cleanup"));
            reentrantEvents.Add("cleanup-end");
        });
        reentrant.Dispose();
        check(reentrantEvents.SequenceEqual(new[] { "cleanup-start", "late-in-cleanup", "cleanup-end", "outer" }),
            "生命周期：清理期间追加的动作同步立即执行，其余已登记清理继续逆序完成");

        var faultEvents = new List<string>();
        var faulty = new FeatureLifetime();
        faulty.Add(() => faultEvents.Add("earlier"));
        faulty.Add(() => throw new InvalidOperationException("synthetic cleanup failure"));
        faulty.Add(() => faultEvents.Add("later"));
        AggregateException? aggregate = null;
        try { faulty.Dispose(); } catch (AggregateException ex) { aggregate = ex; }
        check(aggregate is { InnerExceptions.Count: 1 } && aggregate.InnerExceptions[0] is InvalidOperationException &&
              aggregate.InnerExceptions[0].Message == "synthetic cleanup failure" && faultEvents.SequenceEqual(new[] { "later", "earlier" }) && !faulty.IsActive,
            "生命周期：单个清理异常不阻断其余逆序清理，全部尝试后以 AggregateException 汇报");
        var secondThrew = false;
        try { faulty.Dispose(); } catch { secondThrew = true; }
        check(!secondThrew && faultEvents.Count == 2, "生命周期：清理抛异常后仍标记为已结束，重复 Dispose 不重跑失败清理");

        var registrations = new List<string>();
        var spawner = new FeatureLifetime();
        spawner.Add(() =>
        {
            registrations.Add("checking");
            var rejected = false;
            try { spawner.ThrowIfStopping(); } catch (ObjectDisposedException) { rejected = true; }
            registrations.Add(rejected ? "rejected-new-resource" : "BUG-allowed");
        });
        spawner.Dispose();
        check(registrations.SequenceEqual(new[] { "checking", "rejected-new-resource" }),
            "生命周期：清理回调内新增资源会被 ThrowIfStopping 拒绝");
    }

    private static void SchedulerTests(Action<bool, string> check)
    {
        var zeroRejected = false;
        try { _ = new FrameWorkScheduler(TimeSpan.Zero); } catch (ArgumentOutOfRangeException) { zeroRejected = true; }
        check(zeroRejected, "调度器：拒绝非正帧预算");

        var a = 0;
        var b = 0;
        var scheduler = new FrameWorkScheduler(TimeSpan.FromSeconds(5));
        var registrationA = scheduler.Register("a", () => a++);
        using var registrationB = scheduler.Register("b", () => b++);
        var report = scheduler.RunFrame();
        check(scheduler.RegisteredCount == 2 && scheduler.FrameBudget == TimeSpan.FromSeconds(5) &&
              report is { Ran: 2, Faulted: 0, Deferred: 0 } && a == 1 && b == 1 && scheduler.Frames == 1,
            $"调度器：预算内按注册顺序执行全部周期任务并回报计数（实际 ran={report.Ran} faulted={report.Faulted} deferred={report.Deferred} a={a} b={b}）");
        registrationA.Dispose();
        registrationA.Dispose();
        report = scheduler.RunFrame();
        check(scheduler.RegisteredCount == 1 && a == 1 && b == 2 && report.Ran == 1,
            "调度器：注销令牌幂等，注销后任务不再执行而其他任务继续");
        scheduler.Dispose();
        scheduler.Dispose();
        report = scheduler.RunFrame();
        check(report == default && a == 1 && b == 2 && scheduler.RegisteredCount == 0,
            "调度器：释放后清空登记且不再执行任务，重复释放幂等");
        var registerAfterDispose = false;
        try { scheduler.Register("late", () => { }); } catch (ObjectDisposedException) { registerAfterDispose = true; }
        check(registerAfterDispose, "调度器：释放后拒绝新登记");
        registrationB.Dispose();

        var errors = new List<Exception>();
        var healthyRuns = 0;
        var faultyScheduler = new FrameWorkScheduler(TimeSpan.FromSeconds(5), ex =>
        {
            errors.Add(ex);
            throw new Exception("synthetic onError failure");
        });
        using var badTask = faultyScheduler.Register("throws", () => throw new InvalidOperationException("synthetic task failure"));
        using var goodTask = faultyScheduler.Register("healthy", () => healthyRuns++);
        report = faultyScheduler.RunFrame();
        check(report is { Ran: 1, Faulted: 1, Deferred: 0 } && healthyRuns == 1 && errors.Count == 1 &&
              errors[0] is InvalidOperationException && errors[0].Message == "synthetic task failure" &&
              faultyScheduler.TotalFaults == 1 && faultyScheduler.LastFault.Contains("throws", StringComparison.Ordinal) &&
              faultyScheduler.LastFault.Contains("synthetic task failure", StringComparison.Ordinal),
            "调度器：单任务异常只记账并通知宿主，上报回调自身异常也被隔离，后续任务照常执行");
        report = faultyScheduler.RunFrame();
        check(report.Faulted == 1 && healthyRuns == 2 && faultyScheduler.TotalFaults == 2 && faultyScheduler.Frames == 2,
            "调度器：失败任务不会拖垮健康任务，下一帧继续独立执行");
        faultyScheduler.Dispose();

        var slow = 0;
        var fastOne = 0;
        var fastTwo = 0;
        var fair = new FrameWorkScheduler(TimeSpan.FromMilliseconds(1));
        using var slowTask = fair.Register("slow", () => { slow++; Thread.Sleep(8); });
        using var fastOneTask = fair.Register("fast-one", () => fastOne++);
        using var fastTwoTask = fair.Register("fast-two", () => fastTwo++);
        var firstFrame = fair.RunFrame();
        check(firstFrame is { Ran: 1, Faulted: 0, Deferred: 2 } && slow == 1 && fastOne == 0 && fastTwo == 0 && fair.LastDeferred == 2,
            $"调度器：慢任务耗尽帧预算后，本帧剩余任务被延后而不在同一帧继续堆积（实际 ran={firstFrame.Ran} faulted={firstFrame.Faulted} deferred={firstFrame.Deferred} slow={slow} fastOne={fastOne} fastTwo={fastTwo}）");
        for (var i = 0; i < 20 && (fastOne == 0 || fastTwo == 0); i++) fair.RunFrame();
        check(fastOne >= 1 && fastTwo >= 1 && fair.Frames <= 21,
            $"调度器：后续帧从上次停止处轮转起点，被延后的快速任务在有限帧内全部得到执行（实际 frames={fair.Frames} slow={slow} fastOne={fastOne} fastTwo={fastTwo}）");
        fair.Dispose();
    }

    private static void ControlLeaseTests(Action<bool, string> check)
    {
        var bus = new FakeBus();
        var lease = new BossModControlLease(bus);
        bus.Flags["AllowActions"] = true;
        bus.Flags["ForbidMovement"] = false;
        bus.Paused = false;
        var diag = lease.InspectReadOnly();
        check(diag is { MovementEndpointsAvailable: true, ConfigurationAvailable: true, MovementPaused: false, ActionsForbidden: false, MovementCaptured: false, MovementOwned: null } &&
              bus.SetCalls == 0 && bus.FlagWriteCalls == 0 && !lease.IsMovementCaptured,
            "控制租约：只读诊断读取新版 AllowActions 与移动暂停，不捕获、不写字段、不调用暂停端点");

        check(lease.TryCaptureMovement() && lease.IsMovementCaptured && !lease.PreviousMovementPaused && !lease.AppliedMovementPaused && bus.SetCalls == 0,
            "控制租约：仅捕获保存当前暂停值，不写入原生状态");
        check(lease.TrySetMovementPaused(true, validateOwnership: true) && bus.Paused && lease.AppliedMovementPaused && bus.SetCalls == 1 && lease.ValidateMovementOwnership(),
            "控制租约：复核所有权后暂停移动，回读等于目标值才确认 AppliedMovementPaused");
        check(lease.RestoreMovement() && !bus.Paused && !lease.IsMovementCaptured && bus.SetCalls == 2 && !lease.PreviousMovementPaused,
            "控制租约：仍归自己所有时恢复捕获前原值，回读确认后清除捕获");
        var restoreWithoutCapture = lease.RestoreMovement();
        check(!restoreWithoutCapture && bus.SetCalls == 2, "控制租约：未捕获时恢复为空操作，不写端点");

        bus.Paused = false;
        var lost = new BossModControlLease(bus);
        check(lost.TryCaptureMovement() && lost.TrySetMovementPaused(true) && bus.Paused, "控制租约：首次写入前自动保存原值并确认写入");
        bus.Paused = false; // 模拟用户或其他插件在外部改回
        check(!lost.ValidateMovementOwnership(), "控制租约：外部改写后所有权校验立即失败");
        var callsBeforeBlockedWrite = bus.SetCalls;
        check(!lost.TrySetMovementPaused(true, validateOwnership: true) && !lost.IsMovementCaptured && bus.SetCalls == callsBeforeBlockedWrite && !bus.Paused,
            "控制租约：所有权已被外部改写时拒绝再次写入并放弃捕获");
        var lostAgain = new BossModControlLease(bus);
        lostAgain.TryCaptureMovement();
        lostAgain.TrySetMovementPaused(true);
        bus.Paused = false;
        var callsBeforeRestore = bus.SetCalls;
        check(!lostAgain.RestoreMovement(onlyIfOwned: true) && !lostAgain.IsMovementCaptured && bus.SetCalls == callsBeforeRestore && !bus.Paused,
            "控制租约：恢复前发现当前值不再属于自己时只放弃捕获，不回写覆盖外部状态");

        bus.Paused = false;
        var changeOnly = new BossModControlLease(bus);
        check(changeOnly.TrySetMovementPaused(false, captureOnlyOnChange: true) && !changeOnly.IsMovementCaptured && bus.SetCalls == callsBeforeRestore,
            "控制租约：captureOnlyOnChange 且目标值等于当前值时，只回读确认、不捕获也不调用写入");
        check(changeOnly.TrySetMovementPaused(true, captureOnlyOnChange: true) && changeOnly.IsMovementCaptured && bus.Paused && changeOnly.PreviousMovementPaused == false,
            "控制租约：captureOnlyOnChange 下确需改变时才保存原值并写入");
        changeOnly.RestoreMovement();

        bus.Paused = false;
        var uncertain = new BossModControlLease(bus);
        uncertain.TryCaptureMovement();
        bus.FailNextReadAfterSet = true;
        var uncertainResult = uncertain.TrySetMovementPaused(true);
        check(!uncertainResult && bus.Paused && uncertain.IsMovementCaptured && uncertain.AppliedMovementPaused,
            "控制租约：写入后回读失败不假称确认成功，保留捕获并把此次写入标记为待回读验证");
        check(uncertain.ValidateMovementOwnership() && uncertain.IsMovementCaptured,
            "控制租约：稍后成功回读仍等于自己写入值时可恢复所有权确认");
        check(uncertain.RestoreMovement() && !bus.Paused && !uncertain.IsMovementCaptured,
            "控制租约：回读恢复确认后仍可安全还原原值");

        bus.Paused = false;
        var ignored = new BossModControlLease(bus);
        var callsBeforeIgnored = bus.SetCalls;
        bus.IgnorePauseWrites = true;
        check(!ignored.TrySetMovementPaused(true) && !bus.Paused && !ignored.IsMovementCaptured && bus.SetCalls == callsBeforeIgnored + 1,
            "控制租约：端点接受调用但原生值未改变时回读失败，不留下虚假的捕获所有权");
        bus.IgnorePauseWrites = false;

        bus.Paused = false;
        var throwingBus = new ThrowAfterEffectBus(bus);
        var afterEffect = new BossModControlLease(throwingBus);
        afterEffect.TryCaptureMovement();
        var effectResult = afterEffect.TrySetMovementPaused(true);
        check(!effectResult && bus.Paused && afterEffect.IsMovementCaptured && afterEffect.AppliedMovementPaused && afterEffect.ValidateMovementOwnership(),
            "控制租约：写入调用抛异常但回读显示目标值已生效时，不谎报调用成功，同时接管该副作用以便之后恢复");
        check(afterEffect.RestoreMovement() && !bus.Paused && !afterEffect.IsMovementCaptured,
            "控制租约：调用异常但已生效的副作用仍能按保存的原值恢复并回读确认");

        bus.Paused = false;
        var retryRestore = new BossModControlLease(bus);
        retryRestore.TryCaptureMovement();
        retryRestore.TrySetMovementPaused(true);
        bus.ThrowOnSet = true;
        check(!retryRestore.RestoreMovement() && retryRestore.IsMovementCaptured && bus.Paused,
            "控制租约：恢复写入或回读未确认时保留捕获，绝不在未确认时假装恢复成功");
        bus.ThrowOnSet = false;
        check(retryRestore.RestoreMovement() && !bus.Paused && !retryRestore.IsMovementCaptured,
            "控制租约：后续恢复尝试成功后才清除捕获，原生状态回到原值");

        bus.Paused = false;
        bus.ThrowOnRead = true;
        var unavailableRead = new BossModControlLease(bus);
        check(!unavailableRead.TryCaptureMovement() && !unavailableRead.IsMovementCaptured &&
              !unavailableRead.TrySetMovementPaused(true) && !unavailableRead.IsMovementCaptured && !unavailableRead.TryReadMovementPaused(out _),
            "控制租约：读取端点抛异常时不捕获、不写入、不沿用旧值");
        bus.ThrowOnRead = false;

        bus.Flags.Clear();
        bus.Flags["AllowActions"] = true;
        bus.Flags["ForbidActions"] = false;
        check(lease.TryReadActionsForbidden(out var forbiddenNew) && !forbiddenNew, "控制租约：新旧字段并存时优先读新版 AllowActions（语义取反）");
        check(lease.TryWriteActionsForbidden(true) && bus.Flags["AllowActions"] == false && bus.Flags["ForbidActions"] == false && lease.TryReadActionsForbidden(out var nowForbidden) && nowForbidden,
            "控制租约：新版只写 AllowActions=false 并回读确认为禁止，不改旧字段");
        check(lease.TryWriteActionsForbidden(false) && bus.Flags["AllowActions"] == true && lease.TryReadActionsForbidden(out var nowAllowed) && !nowAllowed,
            "控制租约：新版恢复允许只写 AllowActions=true 并回读确认");

        bus.Flags.Clear();
        bus.Flags["ForbidActions"] = false;
        check(lease.TryReadActionsForbidden(out var forbiddenLegacy) && !forbiddenLegacy && !bus.Flags.ContainsKey("AllowActions"),
            "控制租约：仅有旧版字段时读取 ForbidActions");
        check(lease.TryWriteActionsForbidden(true) && bus.Flags["ForbidActions"] == true && !bus.Flags.ContainsKey("AllowActions") && lease.TryReadActionsForbidden(out var oldNowForbidden) && oldNowForbidden,
            "控制租约：旧版只写 ForbidActions=true 并回读确认，不伪造新版字段");
        check(lease.TryWriteActionsForbidden(false) && bus.Flags["ForbidActions"] == false,
            "控制租约：旧版恢复允许只写 ForbidActions=false 并回读确认");

        bus.Flags.Clear();
        var writesBeforeNoSchema = bus.FlagWriteCalls;
        check(!lease.TryReadActionsForbidden(out _) && !lease.TryWriteActionsForbidden(true) && bus.FlagWriteCalls == writesBeforeNoSchema && bus.Flags.Count == 0,
            "控制租约：新旧字段都读不到时拒绝写入，不猜测 BossMod 版本语义");
        bus.Flags["ForbidActions"] = false;
        bus.IgnoreFlagWrites = true;
        check(!lease.TryWriteActionsForbidden(true) && bus.Flags["ForbidActions"] == false,
            "控制租约：停手字段写入后回读不一致时报告失败");
        bus.IgnoreFlagWrites = false;
        bus.ThrowOnWrite = true;
        check(!lease.TryWriteActionsForbidden(true) && bus.Flags["ForbidActions"] == false,
            "控制租约：停手字段写入抛异常时报告失败且不声称已确认");
        bus.ThrowOnWrite = false;

        var missing = new FakeBus { HasPauseMovement = false, HasConfiguration = false };
        var missingLease = new BossModControlLease(missing);
        var missingDiag = missingLease.InspectReadOnly();
        check(!missingLease.IsMovementControlAvailable && !missingLease.TryCaptureMovement() && !missingLease.TrySetMovementPaused(true) &&
              missingDiag is { MovementEndpointsAvailable: false, ConfigurationAvailable: false, MovementPaused: null, ActionsForbidden: null } &&
              missing.SetCalls == 0 && missing.FlagWriteCalls == 0 && missing.ReadCalls == 0,
            "控制租约：BossMod 端点不可用时全部返回失败/未读到，不调用任何端点");
    }

    /// <summary>模拟写入已生效但 IPC 在返回阶段抛异常，用来验证回读接管副作用的保守路径。</summary>
    private sealed class ThrowAfterEffectBus : IBossModControlBus
    {
        private readonly FakeBus _inner;
        private bool _thrown;
        public ThrowAfterEffectBus(FakeBus inner) => _inner = inner;
        public bool HasPauseMovement => _inner.HasPauseMovement;
        public bool HasConfiguration => _inner.HasConfiguration;
        public bool TryReadFlag(string fieldName, out bool value) => _inner.TryReadFlag(fieldName, out value);
        public bool TryWriteFlag(string fieldName, bool value) => _inner.TryWriteFlag(fieldName, value);
        public bool TrySetMovementPaused(bool paused)
        {
            var result = _inner.TrySetMovementPaused(paused);
            if (!_thrown) { _thrown = true; throw new InvalidOperationException("synthetic post-effect failure"); }
            return result;
        }
    }
}
