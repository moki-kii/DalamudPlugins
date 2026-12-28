namespace DeepReadDuo.Core;

// Runtime only. Never change AE's persisted proactive attack or movement settings.
internal sealed class AeControl(Func<bool> moving, Action stop, Func<bool> running,
    Func<bool> paused, Action<bool> setPaused, Func<bool> suspended, Action<bool> setSuspended)
{
    public static bool Requested(PauseScope scope,bool full,bool fighting,bool alive,bool loading)
        =>scope.Combat && (full || fighting) && alive && !loading;

    private readonly AutomationPause rotation=new(()=>paused(),setPaused);
    private readonly AutomationPause targeting=new(()=>suspended(),setSuspended);
    public bool Owned=>rotation.Owned || targeting.Owned;
    public bool RotationPaused=>rotation.Current==true;
    public bool TargetPaused=>targeting.Current==true;
    public int Stops { get; private set; }

    public bool Apply(bool walk,bool skills,bool repairTargets=false)
    {
        bool ok=true;
        try
        {
            if (walk && moving())
            {
                stop();
                Stops++;
                if (moving()) ok=false;
            }
        }
        catch { ok=false; }
        try
        {
            // If the user turns the rotation off, relinquish only our own pause.
            if (!rotation.Sync(skills && running())) ok=false;
        }
        catch { ok=false; }
        if (!targeting.Sync(skills || repairTargets)) ok=false;
        return ok;
    }
}
