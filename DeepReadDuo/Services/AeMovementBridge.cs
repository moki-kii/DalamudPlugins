using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

// AEAssist4 1.6.0.0 exposes these services through App.Services, not its IPC channels.
// Subscribe on AE's own framework after App.OnFrameworkUpdate, regardless of plugin load order.
internal sealed class AeMovementBridge(IDalamudPluginInterface pi) : IDisposable
{
    private IFramework? source;
    private AeControl? control;
    private Func<bool>? current;
    private long retry, until;
    private bool movement, combat, repairTargets, confirmed;
    private string message="";
    public string Status
    {
        get
        {
            if (control is not {} c) return message;
            if (!movement && !combat) return c.Owned ? "AE 控制待恢复" : "";
            if (!confirmed) return "AE 部分控制未确认，保留通用拦截";
            return "AEAssist4"+(movement?$" · 移动接管中，已停止 {c.Stops} 次":"")+
                (c.RotationPaused?" · 循环暂停":"")+(c.TargetPaused?" · 自动选敌暂停":"");
        }
    }

    public void Sync(bool walk,bool skills,bool repair=false)
    {
        var now=Environment.TickCount64;
        repairTargets=repair;
        movement=walk;
        combat=skills;
        if (!walk && !skills) { Release(); return; }
        until=now+800;
        if (control==null && now>=retry)
        {
            retry=now+2000;
            try { Connect(); }
            catch { Disconnect(); message="AE 移动接口不可用，保留通用拦截"; }
        }
        Apply();
    }

    private void Connect()
    {
        message="";
        var plugin=pi.InstalledPlugins.FirstOrDefault(p=>p.InternalName=="AEAssist4" && p.IsLoaded);
        if (plugin==null) return;
        var version=new Version(1,6,0,0);
        if (plugin.Version!=version) { message="AE 版本未适配，保留通用拦截"; return; }
        var asm=AppDomain.CurrentDomain.GetAssemblies().Single(a=>
            a.GetName().Name=="AEAssist4" && a.GetName().Version==version);
        Type Find(string name)=>asm.GetType("AEAssist4."+name,true)!;
        var services=Find("App").GetProperty("Services",BindingFlags.Static|BindingFlags.Public)!
            .GetMethod!.CreateDelegate<Func<IServiceProvider>>();
        var provider=services();
        var frame=(IFramework)provider.GetService(typeof(IFramework))!;
        var move=Find("Framework.MemApi.IMemApiMovement");
        var routine=Find("CombatRoutine.ICombatRoutineService");
        var selector=Find("Framework.Modules.ICombatFrameTargetSelector");
        object Get(Type t)=>provider.GetService(t) ?? throw new InvalidOperationException();
        var m=Get(move);
        var r=Get(routine);
        var s=Get(selector);
        Func<bool> Read(Type t,object service,string name)=>
            t.GetProperty(name)!.GetMethod!.CreateDelegate<Func<bool>>(service);
        var enabled=Read(routine,r,"IsEnabled");
        var stopped=Read(routine,r,"IsStopped");
        control=new(Read(move,m,"IsOverrideActive"),move.GetMethod("Stop",Type.EmptyTypes)!.CreateDelegate<Action>(m),
            ()=>enabled() && !stopped(),Read(routine,r,"IsPaused"),
            routine.GetProperty("IsPaused")!.SetMethod!.CreateDelegate<Action<bool>>(r),
            Read(selector,s,"IsExternalAutoTargetSuspended"),
            selector.GetMethod("SetExternalSuspendAutoTarget",[typeof(bool)])!.CreateDelegate<Action<bool>>(s));
        current=()=>ReferenceEquals(provider,services());
        source=frame;
        frame.Update+=AfterAe;
    }

    private void AfterAe(IFramework frame)
    {
        if (frame!=source) return;
        if (Environment.TickCount64>=until) { Release(); return; }
        Apply();
    }

    private void Apply()
    {
        if (control==null) return;
        try
        {
            if (current?.Invoke()==true)
            {
                confirmed=control.Apply(movement,combat,repairTargets);
                return;
            }
        }
        catch { }
        // The service provider has shut down. Never replay its saved state on a new instance.
        Disconnect();
        message="AE 服务已切换，等待重新连接";
    }

    public void Release()
    {
        movement=combat=repairTargets=false;
        until=retry=0;
        message="";
        if (control==null) return;
        Apply();
        if (control?.Owned!=true) Disconnect();
    }

    private void Disconnect()
    {
        var old=source;
        source=null;
        control=null;
        current=null;
        if (old!=null) try { old.Update-=AfterAe; } catch { }
    }

    public void Dispose() { Release(); Disconnect(); }
}
