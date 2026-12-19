using System.Numerics;

namespace PyrosBunny.Core;

// Coordinates continuous South + North bunny farming with South priority.
internal sealed class DualScheduler(Func<ReturnLeadRange>? returnRange = null, Func<bool>? useWestTransit = null)
{
    public const long NorthLeadAdvantageMs = 45_000;
    public const long SouthCooldownSwitchMs = 180_000;
    private const long SwitchCooldownMs = 5_000;

    public SouthTiming South { get; } = new(returnRange: returnRange, useWestTransit: useWestTransit);
    public SouthTiming North { get; } = new(returnRange: returnRange, useWestTransit: useWestTransit, north:true);
    public bool SouthRunning { get; private set; }
    public bool NorthRunning { get; private set; }
    // A single missing FATE sample can occur during a table refresh.
    private int southMisses,northMisses;
    public bool ConfirmingNorthEnd => northMisses==1 && !SouthRunning;
    public bool RedirectSouth(long now) => SouthRunning || northMisses>=2 && !ChooseNext(now);
    public bool ConfirmingSouthEnd => southMisses==1;
    public bool RedirectNorth(long now) => southMisses>=2 && ChooseNext(now);
    private long lastSwitchAt = -SwitchCooldownMs;

    public SouthTiming Clock(bool north) => north ? North : South;

    public void Reset()
    {
        South.Reset();
        North.Reset();
        SouthRunning = NorthRunning = false;
        northMisses=southMisses=0;
        lastSwitchAt = -SwitchCooldownMs;
    }

    public void ObserveFate(bool north, bool running, long now, long serverUnix, long startEpoch, int duration, long remaining)
    {
        if (north)
        {
            // An anticipated spawn that has never appeared is not a defeated FATE.
            if (running) northMisses=0;
            else if (NorthRunning || northMisses>0) northMisses=Math.Min(2,northMisses+1);
            NorthRunning=running;
        }
        else
        {
            SouthRunning = running;
            southMisses=running ? 0 : Math.Min(2,southMisses+1);
        }
        if (running) Clock(north).Observe(now, serverUnix, startEpoch, duration, remaining);
    }

    public void GotBunny(bool north, long now) => Clock(north).GotBunny(now);

    public void Sample(bool north, long now, Vector3 player, bool riding) =>
        Clock(north).Sample(now, player, riding);

    public void MarkSwitched(long now) => lastSwitchAt = now;

    // South priority:
    // 1. Live South FATE always wins; live North FATE wins if South is idle.
    // 2. When both timers are known, go North only if North spawns >= 45s earlier than South.
    // 3. When only South timer is known (just finished South), head North if South is > 3 min away.
    // 4. Otherwise default to South (simpler & safer for identical rewards).
    public bool ChooseNext(long now)
    {
        if (SouthRunning) return false;
        if (NorthRunning) return true;

        var sDue = South.PredictedNext;
        var nDue = North.PredictedNext;
        if (sDue is long s && nDue is long n)
        {
            var sWait = Math.Max(0, s - now);
            var nWait = Math.Max(0, n - now);
            return nWait + NorthLeadAdvantageMs <= sWait;
        }
        if (sDue is long onlySouth)
            return onlySouth - now > SouthCooldownSwitchMs;
        return false;
    }

    public bool ShouldSwitchIdle(bool currentNorth, long now) =>
        !(currentNorth && ConfirmingNorthEnd) &&
        now - lastSwitchAt >= SwitchCooldownMs && ChooseNext(now) != currentNorth;

    public string Summary(long now)
    {
        static string Part(string name, bool running, SouthTiming clock, long now)
        {
            if (running) return $"{name}：进行中";
            if (clock.PredictedNext is not long due) return $"{name}：未知";
            var sec = Math.Max(0, (int)((due - now) / 1000L));
            return $"{name}：约 {sec / 60}分{sec % 60:00}秒";
        }
        return $"{Part("南兔", SouthRunning, South, now)}  |  {Part("北兔", NorthRunning, North, now)}";
    }
}
