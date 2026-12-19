// DeepHoard CN 2026-12-18, GPL-3.0
namespace DeepHoard;

public enum CombatMode { BuiltIn, External, Off }

internal static class CombatPermit
{
    public static bool Allows(CombatMode mode, bool running, bool solo, bool conflict,
        bool ready, ulong authorized, ulong selected) =>
        mode == CombatMode.BuiltIn && running && solo && !conflict && ready &&
        authorized != 0 && authorized == selected;

    public static bool CanDispatch(ulong selected, ulong expected, ulong requested, ulong self) =>
        selected != 0 && selected == expected && requested != 0 &&
        (requested == expected || requested == self);
}

internal enum WatchStep { None, Suspect, Refocus, Restart, Unresolved, OutputSeen }
internal sealed class WatchPolicy
{
    // Action.CooldownGroup is one-based, ActionManager.GetRecastGroupDetail is zero-based.
    public const int GcdRecastIndex = 58 - 1;
    // ClassJob.Role: tank, melee, ranged, healer, caster. Do not act on non-combat jobs.
    public static int AttackRange(int role) => role switch
    {
        1 or 2 => 3,
        3 or 4 or 5 => 25,
        _ => 0
    };

    public static string RestartMode(bool auto) => auto ? "Auto" : "Manual";

    public static bool MayRecover(int role, float range, bool enabled, bool? active, bool casting, bool sameTarget)
        => enabled && active == true && !casting && sameTarget && AttackRange(role) > 0 &&
            float.IsFinite(range) && range <= AttackRange(role);

    private long start, last, lastHit, nextRetry, refocused;
    private ulong enemy;
    private long? mismatchSince;
    public bool PersistentMismatch { get; private set; }
    private int stage;
    public int Seconds { get; private set; }
    public void NewEpisode()
    {
        Clear();
        nextRetry = 0;
    }

    public void Clear()
    {
        enemy = 0;
        mismatchSince = null;
        PersistentMismatch = false;
        stage = Seconds = 0;
    }

    // Never count a long framework suspension or time spent on another target.
    public WatchStep Sample(long now, ulong id, long hit, bool canAct, bool mismatch = false)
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
        if (canAct && mismatch) mismatchSince ??= now;
        else mismatchSince = null;
        PersistentMismatch = mismatchSince is long since && now - since >= 3000;
        Seconds = (int)((now - start) / 1000);
        if (Seconds >= 10 && stage == 0) { stage = 1; return WatchStep.Suspect; }
        if (Seconds >= (PersistentMismatch ? 10 : 15) && stage == 1 && canAct && now >= nextRetry)
        {
            refocused = now;
            stage = 2;
            return WatchStep.Refocus;
        }
        if (Seconds >= (PersistentMismatch ? 15 : 25) && now - refocused >= 5000 && stage == 2 && canAct && now >= nextRetry)
        {
            stage = 3;
            nextRetry = now + 90000;
            return WatchStep.Restart;
        }
        if (Seconds >= 60 && stage < 4) { stage = 4; return WatchStep.Unresolved; }
        return WatchStep.None;
    }
}

// Base action followed by permitted single-target upgrades. Never use an arbitrary transformation.
internal static class BasicGcd
{
    public static ReadOnlySpan<uint> Actions(uint job) => job switch
    {
        1 or 19 => [9],                 // GLA PLD
        3 or 21 => [31],                // MRD WAR
        32 => [3617],                   // DRK
        37 => [16137],                  // GNB
        2 or 20 => [53, 36945],         // PGL MNK
        4 or 22 => [75, 16479],         // LNC DRG
        29 or 30 => [2240],             // ROG NIN
        34 => [7477, 36963],            // SAM
        39 => [24373],                  // RPR
        41 => [34606, 34608, 34610, 34612], // VPR
        5 or 23 => [97, 16495],         // ARC BRD
        31 => [2866, 7411],             // MCH
        38 => [15989],                  // DNC
        6 or 24 => [119, 127, 3568, 7431, 16533, 25859], // CNJ WHM
        28 => [17869, 3584, 7435, 16541, 25865], // SCH
        33 => [3596, 3598, 7442, 16555, 25871], // AST
        40 => [24283, 24306, 24312],    // SGE
        7 or 25 => [142],               // THM BLM
        26 or 27 => [163, 172, 3579],   // ACN SMN
        35 => [7503, 7524, 37004],      // RDM
        36 => [11385],                  // BLU, only when available
        42 => [34650, 34651, 34652],    // PCT
        _ => []
    };
}

internal enum ProbeState { Idle, AwaitFirst, AwaitNext, Stuck, Unconfirmed }

internal sealed class GcdProbe
{
    private float? previousElapsed;
    private long lastSample, armedAt, deadline;
    private ulong armedTarget, sentTarget;
    public long LastStart { get; private set; }
    public bool SawCooldown { get; private set; }
    public ProbeState State { get; private set; }
    public bool Pending => State != ProbeState.Idle;

    public void Clear()
    {
        armedTarget = sentTarget = 0;
        previousElapsed = null;
        State = ProbeState.Idle;
        SawCooldown = false;
        LastStart = 0;
    }

    public void Arm(long now, ulong target)
    {
        if (Pending || target == 0) return;
        armedTarget = target;
        armedAt = now;
    }

    public string Observe(long now, ulong target, float? elapsed, bool allow, bool active = true)
    {
        bool gap = now - lastSample > 2000;
        lastSample = now;
        if (!allow || target != armedTarget || gap) armedTarget = 0;
        bool started = elapsed.HasValue && (!previousElapsed.HasValue ||
            elapsed.Value + 0.1f < previousElapsed.Value);
        previousElapsed = elapsed;
        if (started)
        {
            LastStart = now;
            SawCooldown = true;
            armedTarget = 0;
        }
        if (!Pending) return "";
        if (State is ProbeState.AwaitFirst or ProbeState.AwaitNext &&
            (target != sentTarget || !active || gap))
        {
            State = ProbeState.Unconfirmed;
            return "补技观察条件中断，暂停恢复";
        }
        if (State == ProbeState.AwaitFirst)
        {
            if (started)
            {
                deadline = now + 15000;
                State = ProbeState.AwaitNext;
                return "补技后观察到首次 GCD，等待后续 GCD";
            }
            if (now < deadline) return "";
            State = ProbeState.Unconfirmed;
            return "未确认补技启动 GCD，暂停恢复";
        }
        if (started && !gap && target != 0 && active)
        {
            bool late = State == ProbeState.AwaitNext && now > deadline;
            State = ProbeState.Idle;
            return late ? "完全卡死超过 15 秒后观察到后续 GCD，重新监测" : "观察到后续 GCD，重新监测";
        }
        if (State != ProbeState.AwaitNext || now < deadline) return "";
        State = ProbeState.Stuck;
        return "完全卡死：补技后 15 秒无后续 GCD，暂停恢复";
    }

    public bool ShouldTry(long now, ulong target, bool persistentMismatch = false) =>
        !Pending && SawCooldown && armedTarget != 0 && armedTarget == target &&
        now - armedAt is >= 5000 and <= 15000 && now - LastStart >= (persistentMismatch ? 20000 : 30000) &&
        previousElapsed == null && lastSample == now;

    public void MarkAttempt(long now)
    {
        sentTarget = armedTarget;
        armedTarget = 0;
        deadline = now + 15000;
        State = ProbeState.AwaitFirst;
    }

    public void Reject() => State = ProbeState.Unconfirmed;
}
