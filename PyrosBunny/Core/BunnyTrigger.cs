using System.Numerics;

namespace PyrosBunny.Core;

// A genuine new selected-region buff arms one start. Repeated frames, a plugin reload
// with an existing buff, and short status-list gaps do not retrigger a run.
internal sealed class BunnyTrigger(bool enabled,BunnyDefense? defense=null,Hunt? hunt=null)
{
    private HuntState Region=>hunt?.Region ?? HuntState.South;
    private HuntState last = HuntState.Outside;
    private long waitingSince, pendingSince;
    private long? readySince;
    public bool Enabled { get; private set; } = enabled;
    public bool Pending { get; private set; }
    public string Status { get; private set; } = "";

    public void Cancel()
    {
        defense?.Stop();
        Pending = false;
        readySince = null;
        Status = "";
    }

    public void SetEnabled(bool value, long now)
    {
        if (Enabled == value) return;
        Enabled = value;
        Cancel();
        // Explicit opt-in with a bunny already present also covers this round.
        if (value && last == Region) Arm(now);
    }

    private void Arm(long now)
    {
        Pending = true;
        pendingSince = now;
        Status = "已获得南兔，准备自动寻宝。";
    }

    public void StartCurrent(long now)
    {
        if (last==Region) Arm(now);
    }

    public void Observe(HuntState state, long now, bool loop=false)
    {
        if (state == last) return;
        Cancel();
        if (state == HuntState.Waiting) waitingSince = now;
        if ((Enabled || loop) && state == Region && last == HuntState.Waiting &&
            now - waitingSince >= 800) Arm(now);
        last = state;
    }

    public bool Tick(long now, bool occupied, bool ready, bool manualOrRunning,
        bool inCombat=false, Vector3 player=default)
    {
        if (!Pending) return false;
        if (manualOrRunning) { Cancel(); return false; }
        if (now-pendingSince >= 90000)
        {
            Cancel();
            Status = "等待超时，本轮请手动开始。";
            return false;
        }
        if (inCombat)
        {
            readySince=null;
            Status=defense?.Tick(player,now,occupied) ?? "已获得南兔，等待脱战。";
            return false;
        }
        defense?.Stop();
        if (occupied || !ready)
        {
            readySince = null;
            Status = occupied ? "已获得南兔，等待脱战或角色空闲。" : "已获得南兔，等待 vnavmesh 空闲并就绪。";
            return false;
        }
        readySince ??= now;
        Status = "即将开始本轮自动寻宝。";
        if (now-readySince.Value < 1200) return false;
        Cancel();
        return true;
    }
}
