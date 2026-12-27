namespace DeepReadDuo.Core;

public readonly record struct PauseScope(bool Movement, bool Combat)
{
    public static PauseScope For(bool enabled, bool inDuty, bool walking, bool battle, bool repairing)
        => new(enabled && (repairing || inDuty && walking), enabled && inDuty && walking && battle && !repairing);
}

// One switch per IPC endpoint. An absent provider is never assumed to be running.
public sealed class AutomationPause(Func<bool?> paused, Action<bool> set)
{
    public bool Owned { get; private set; }
    public bool? Current { get; private set; }
    public bool Sync(bool requested)
    {
        if (!requested && !Owned) { Current=null; return true; }
        try
        {
            Current=paused();
            if (!Current.HasValue) return !Owned;
            if (Current.Value==requested)
            {
                if (!requested) Owned=false;
                return true;
            }
            // A setter may throw after the provider has already accepted the change.
            if (requested) Owned=true;
            set(requested);
            Current=paused();
            if (Current==false) Owned=false;
            return Current==requested;
        }
        catch { Current=null; return false; }
    }
}

// Pause the active preset without deleting it. Restore only into an empty slot.
public sealed class PresetPause(Func<string?> read, Action<string> select)
{
    private string? saved;
    public bool Owned => saved!=null;
    public bool Sync(bool requested)
    {
        if (!requested && !Owned) return true;
        try
        {
            var active=read();
            if (active==null) return !Owned;
            if (requested)
            {
                if (active.Length==0) return true;
                saved=active;
                select("");
                return read()=="";
            }
            if (active.Length==0)
            {
                select(saved!);
                if (read()!=saved) return false;
            }
            saved=null;
            return true;
        }
        catch { return false; }
    }
}
