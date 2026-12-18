// NewFolder3 CN 2026-12-18, GPL-3.0
namespace NewFolder3;

internal enum WatchStep { None, Suspect, Refocus, Restart, Unresolved, OutputSeen }
internal sealed class WatchPolicy
{
    private long start, last, lastHit, nextRetry, refocused;
    private ulong enemy;
    private int stage;
    public int Seconds { get; private set; }
    public void Clear()
    {
        enemy = 0;
        stage = Seconds = 0;
    }

    // Never count a long framework suspension or time spent on another target.
    public WatchStep Sample(long now, ulong id, long hit, bool canAct)
    {
        if (id == 0 || enemy != id || now - last > 2000 || hit != lastHit)
        {
            bool resumed = enemy != 0 && id == enemy && hit > lastHit && stage > 0;
            Clear();
            enemy = id;
            start = last = now;
            lastHit = hit;
            return resumed ? WatchStep.OutputSeen : WatchStep.None;
        }
        last = now;
        Seconds = (int)((now - start) / 1000);
        if (Seconds >= 10 && stage == 0) { stage = 1; return WatchStep.Suspect; }
        if (Seconds >= 15 && stage == 1 && canAct && now >= nextRetry)
        {
            refocused = now;
            stage = 2;
            return WatchStep.Refocus;
        }
        if (Seconds >= 25 && now - refocused >= 5000 && stage == 2 && canAct && now >= nextRetry)
        {
            stage = 3;
            nextRetry = now + 90000;
            return WatchStep.Restart;
        }
        if (Seconds >= 60 && stage < 4) { stage = 4; return WatchStep.Unresolved; }
        return WatchStep.None;
    }
}
