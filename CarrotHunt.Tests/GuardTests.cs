using System.Globalization;
using System.Numerics;
using CarrotHunt;

internal static class GuardTests
{
    public static void Run(Action<bool, string> check, string[] args)
    {
        var guard = new OscillationGuard();
        bool Trips(Func<int, Vector3> sample, int frames = 200)
        {
            guard.Reset();
            for (var i = 0; i < frames; i++)
                if (guard.Check(i * 20, sample(i)) != null) return true;
            return false;
        }
        check(Trips(i => new(1, i % 2 * .2f, 2)), "反复震荡触发停机");
        check(!Trips(i => new(1, i % 2 * .2f, 2), 60), "短时间抖动不误停");
        check(!Trips(i => Vector3.One), "正常静止不误停");
        check(!Trips(i => new(1, i * .1f, 2)), "单向高度变化不误停");
        check(!Trips(i => new(i * .1f, i % 2 * .2f, 1)), "水平持续前进不误停");
        check(!Trips(i => new(1, i % 2 * .005f, 2)), "浮点噪声不误停");
        check(guard.Check(5000, new(float.NaN, 0, 0)) != null, "无效坐标停止");
        if (args.Length == 0) return;
        guard.Reset();
        var hits = new List<long>();
        foreach (var row in File.ReadLines(args[0]).Skip(1))
        {
            var data = row.Split(',');
            if (data[1] != "P") continue;
            float Axis(int column) => float.Parse(data[column], CultureInfo.InvariantCulture);
            var ms = long.Parse(data[0], CultureInfo.InvariantCulture);
            var reason = guard.Check(ms, new(Axis(2), Axis(3), Axis(4)));
            if (reason == null) continue;
            if (hits.Count == 0 || ms - hits[^1] > 15000)
                Console.WriteLine($"回放 {ms}ms {reason}");
            hits.Add(ms);
        }
        check(hits.Any(x => x is >= 69907 and <= 79297) && hits.Any(x => x is >= 138485 and <= 150032)
            && hits.All(x => x is >= 69907 and <= 79297 or >= 138485 and <= 150032),
            "原始记录两次停滞均触发，无其他时段报警");
    }
}
