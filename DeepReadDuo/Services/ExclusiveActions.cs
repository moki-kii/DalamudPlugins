using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace DeepReadDuo.Services;

internal sealed unsafe class ExclusiveActions(IGameInteropProvider interop) : IDisposable
{
    private Hook<ActionManager.Delegates.UseAction>? use;
    private Hook<ActionManager.Delegates.UseActionLocation>? location;
    private readonly ActionExclusivity gate=new();
    [ThreadStatic] private static SkillPermit submitting;
    private long blocked;
    private bool failed;
    public bool Failed=>failed;
    public bool Active=>gate.Active(Environment.TickCount64);
    public string Status=>failed?"独占出招启用失败，仅使用插件暂停接口":
        Active?$"独占出招中 · 已拦截 {Interlocked.Read(ref blocked)} 次请求 · /duodr stop 解除":"";

    public void Sync(bool requested)
    {
        if (!requested) { Release(); return; }
        if (failed) return;
        if (use==null)
        {
            try
            {
                use=interop.HookFromAddress<ActionManager.Delegates.UseAction>(
                    (nint)ActionManager.MemberFunctionPointers.UseAction, Use);
                location=interop.HookFromAddress<ActionManager.Delegates.UseActionLocation>(
                    (nint)ActionManager.MemberFunctionPointers.UseActionLocation, UseLocation);
                use.Enable();
                location.Enable();
            }
            catch
            {
                failed=true;
                DisposeHooks();
                return;
            }
        }
        long now=Environment.TickCount64;
        if (!gate.Active(now)) Interlocked.Exchange(ref blocked,0);
        gate.Refresh(now);
    }

    public void Release() { gate.Release(); failed=false; }

    public bool Submit(ActionManager* mgr,uint id,ulong target)
    {
        if (!Active) return mgr->UseAction(ActionType.Action,id,target);
        var previous=submitting;
        try
        {
            submitting=new(id,mgr->GetAdjustedActionId(id),target);
            var ok=mgr->UseAction(ActionType.Action,id,target);
            gate.Remember(ok && mgr->ActionQueued && submitting.Matches(mgr->QueuedActionId,mgr->QueuedTargetId.Id)
                ? submitting : default,Environment.TickCount64);
            return ok;
        }
        finally { submitting=previous; }
    }

    private bool Use(ActionManager* self,ActionType type,uint id,ulong target,uint extra,
        ActionManager.UseActionMode mode,uint route,bool* area)
    {
        bool replay=mode is not (ActionManager.UseActionMode.None or ActionManager.UseActionMode.Macro);
        if (type==ActionType.Action && !gate.Allows(Environment.TickCount64,id,target,submitting,replay))
        {
            Interlocked.Increment(ref blocked);
            return false;
        }
        var previous=submitting;
        try
        {
            // The client can execute an accepted queued action via a nested location call.
            if (replay && type==ActionType.Action && id>8 && Active)
                submitting=new(id,self->GetAdjustedActionId(id),target);
            return use!.Original(self,type,id,target,extra,mode,route,area);
        }
        finally { submitting=previous; }
    }

    private bool UseLocation(ActionManager* self,ActionType type,uint id,ulong target,
        Vector3* point,uint extra,byte a7)
    {
        if (type==ActionType.Action && !gate.Allows(Environment.TickCount64,id,target,submitting,false))
        {
            Interlocked.Increment(ref blocked);
            return false;
        }
        return location!.Original(self,type,id,target,point,extra,a7);
    }

    private void DisposeHooks()
    {
        try { location?.Dispose(); }
        finally { use?.Dispose(); location=null; use=null; }
    }
    public void Dispose() { Release(); DisposeHooks(); }
}
