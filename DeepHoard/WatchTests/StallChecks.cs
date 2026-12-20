using DeepDungeon.Fsd.Core;
using System.Numerics;

internal static class StallChecks
{
    public static void Run()
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new Exception(why);
        }
        var watch = new FloorStallWatch();
        for (int i = 0; i <= 121; i++)
        {
            var expected = i switch
            {
                15 => StallAction.Refresh, 30 => StallAction.Repath, 45 => StallAction.Patrol,
                60 or 120 => StallAction.Rebuild, _ => StallAction.None
            };
            Check(watch.Sample(i * 1000, new Vector2(i % 2 * .2f, 0), true) == expected, $"stall stage {i}");
        }
        foreach (var gate in new[] { (10f, false, false, false), (0f, false, false, false),
            (float.NaN, false, false, false), (120f, true, false, false),
            (120f, false, true, false), (120f, false, false, true) })
        {
            watch = new();
            for (int i = 0; i < 15; ++i) watch.Sample(i * 1000, default, true);
            bool eligible = FloorStallWatch.CanRun(gate.Item1, gate.Item2, gate.Item3, gate.Item4);
            Check(!eligible && watch.Sample(15000, default, eligible) == StallAction.None &&
                watch.Sample(16000, default, true) == StallAction.None, "exit, combat or interaction");
        }
        watch = new();
        for (int i = 0; i < 60; i++)
            Check(watch.Sample(i * 1000, new(i / 10, 0), true) == StallAction.None, "movement");
        Check(watch.Sample(100000, new(5, 0), true) == StallAction.None, "frame gap");
        var timer = new DutyTimeoutEvidence();
        watch = new();
        for (int i = 0; i <= 24; i++)
        {
            timer.Observe(i * 1000, 24 - i);
            var allowed = FloorStallWatch.CanRun(24 - i, false, false, false);
            Check(watch.Sample(i * 1000, default, allowed) == StallAction.None, "timeout priority");
        }
        timer.BeginExit(24000);
        Check(timer.ExpiredAtExit(27000), "exit still detected");
        Console.WriteLine("OK stall escalation, movement, retry spacing, protections and timeout priority");
    }
}
