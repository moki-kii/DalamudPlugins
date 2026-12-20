using DeepDungeon.Fsd.Core;

internal static class TimeoutChecks
{
    internal static void Run()
    {
        static void Check(bool valid, string reason)
        {
            if (!valid) throw new Exception(reason);
        }
        var timer = new DutyTimeoutEvidence();
        timer.Observe(0, 0);
        Check(!timer.ExpiredAtExit(15000), "uninitialized countdown");
        timer.Observe(0, 15);
        timer.Observe(9000, 0);
        Check(!timer.ExpiredAtExit(18000), "director teardown");
        timer.Observe(14500, .5f);
        timer.BeginExit(14600);
        Check(!timer.ExpiredAtExit(21000), "early exit followed by loading");
        timer.Observe(14900, .1f);
        timer.Observe(15010, 0);
        timer.BeginExit(15100);
        Check(timer.ExpiredAtExit(21000), "timeout followed by zoning");
        Check(!timer.ExpiredAtExit(180000), "stale evidence");
        timer.Observe(16000, 300);
        Check(!timer.ExpiredAtExit(21000), "extended timer");
        timer.Observe(20000, 15);
        timer.Observe(21000, .1f);
        Check(!timer.ExpiredAtExit(40000), "abrupt countdown jump");

        var plan = new FarmingPlan(FarmingMode.Hoard, SaveUse.Create, 21, 1, true,
            true, true, true, true) { ContinueOnFailure = true };
        var failed = new FarmingAttemptResult(21, false, true, false, false);
        var retry = FarmingSessionPolicy.Decide(plan, failed);
        Check(retry is { RecoverFailure: true, DeleteOwnedSave: true, CountCycle: false, NextFloor: 21 }, "timeout retry");
        foreach (var other in new[] { plan with { ContinueOnFailure = false }, plan with { SaveUse = SaveUse.Existing },
                     plan with { SaveUse = SaveUse.Attached }, plan with { SaveUse = SaveUse.Prepared } })
            Check(!FarmingSessionPolicy.Decide(other, failed).DeleteOwnedSave, "protected save");
        var unknown = failed with { DutyFailed = false };
        Check(!FarmingSessionPolicy.Decide(plan, unknown).DeleteOwnedSave, "unknown exit");
        Check(FarmingSessionPolicy.Decide(plan, unknown with { DutyCompleted = true }).CountCycle, "normal clear");
        Check(OwnedSavePolicy.ValidateForDeletion([new(1, false, 21, "21")], 0, 21, null) != null, "wrong slot");
        Console.WriteLine("OK duty timeout, loading, retry, loop and ownership checks");
    }
}
