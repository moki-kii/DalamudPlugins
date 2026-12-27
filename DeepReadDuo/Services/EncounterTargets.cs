using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace DeepReadDuo.Services;

internal sealed unsafe class EncounterTargets(IGameInteropProvider interop,EncounterControl control) : IDisposable
{
    private Hook<TargetSystem.Delegates.SetHardTarget>? hard;
    private Hook<TargetSystem.Delegates.SetSoftTarget>? soft;
    private long rejected;
    private bool failed;
    public string Status=>failed ? "切目标拦截不可用" : $"拦截切目标 {Interlocked.Read(ref rejected)} 次";

    public void Start()
    {
        if (hard!=null || failed) return;
        try
        {
            hard=interop.HookFromAddress<TargetSystem.Delegates.SetHardTarget>(
                (nint)TargetSystem.MemberFunctionPointers.SetHardTarget,Hard);
            soft=interop.HookFromAddress<TargetSystem.Delegates.SetSoftTarget>(
                (nint)TargetSystem.MemberFunctionPointers.SetSoftTarget,Soft);
            hard.Enable();
            soft.Enable();
        }
        catch
        {
            failed=true;
            Dispose();
        }
    }

    private bool Allow(NativeObject* obj)
    {
        if (control.Allows((nint)obj,Environment.TickCount64)) return true;
        Interlocked.Increment(ref rejected);
        return false;
    }

    private bool Hard(TargetSystem* self,NativeObject* obj,bool a,bool b,int c)
        =>Allow(obj) && hard!.Original(self,obj,a,b,c);
    private bool Soft(TargetSystem* self,NativeObject* obj)
        =>Allow(obj) && soft!.Original(self,obj);

    public void Reset() { failed=false; Interlocked.Exchange(ref rejected,0); }
    public void Dispose()
    {
        try { soft?.Dispose(); }
        finally { hard?.Dispose(); soft=null; hard=null; }
    }
}
