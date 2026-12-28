using DeepReadDuo.Core;

internal static class AutomationPauseTests
{
    public static void Run(Action<bool,string> check)
    {
        var full=PauseScope.For(true,true,true,true,false);
        check(AeControl.Requested(full,true,false,true,false),"全自动进本后不等双人就绪就接管 AE");
        check(!AeControl.Requested(full,false,false,true,false) && AeControl.Requested(full,false,true,true,false),
            "辅助模式只在战斗中接管 AE");
        check(!AeControl.Requested(full,true,true,false,false) && !AeControl.Requested(full,true,true,true,true)
            && !AeControl.Requested(default,true,true,true,false)
            && !AeControl.Requested(new(true,false),true,false,true,false),"过图倒地、本外和修理不接管 AE");
        bool moving=true,run=true,pause=false,suspend=false,failStop=false;
        var control=new AeControl(()=>moving,()=>{ if (failStop) throw new Exception(); moving=false; },
            ()=>run,()=>pause,v=>pause=v,()=>suspend,v=>suspend=v);
        check(control.Apply(true,true) && !moving && pause && suspend && control.Owned,"接管同时停止 AE 步行、循环和选敌");
        check(control.Apply(true,true) && control.Stops==1,"AE 站定不重复停止");
        moving=true;
        check(control.Apply(true,true) && !moving && control.Stops==2,"AE 帧内再次移动仍会停止");
        moving=true;
        check(control.Apply(false,false) && moving && !pause && !suspend && !control.Owned,"转交后不干预新指令并恢复");
        check(control.Apply(true,false,true) && !moving && !pause && suspend,"修理仅停 AE 移动和选敌");
        check(control.Apply(false,false) && !pause && !suspend,"修理结束恢复 AE 选敌");
        pause=suspend=true;
        check(control.Apply(true,true) && control.Apply(false,false) && pause && suspend && !control.Owned,
            "AE 原本暂停时不代为启动");
        pause=suspend=false; run=false; moving=true;
        check(control.Apply(true,false) && !moving && !suspend && !pause,"步行单独接管");
        moving=true;
        check(control.Apply(false,true) && moving && suspend && !pause,"循环未开时不改变运行状态");
        run=true; failStop=true;
        check(!control.Apply(true,true) && suspend && pause,"移动接口失败不影响暂停选敌和循环");
        run=false;
        check(control.Apply(false,false) && !pause && !suspend && !run,"用户停止 AE 后释放不启动循环");
        bool? active=null;
        int queries=0,requests=0;
        float duration=0;
        bool available=true;
        var ae=new AeAssistPause(()=>{ queries++; return active; },seconds=>
        {
            if (!available) return false;
            requests++; duration=seconds; return true;
        });
        ae.Sync(false,0);
        check(queries==0,"未接管不访问 AE");
        ae.Sync(true,1);
        check(requests==0 && ae.Status=="","未安装 AE 不请求");
        active=false;
        ae.Sync(true,251);
        check(requests==0 && ae.Status.Contains("未运行"),"不改变关闭的 AE");
        active=true;
        ae.Sync(true,501);
        ae.Sync(true,750);
        check(requests==1 && duration==0.6f && queries==3,"AE 短时请求及节流");
        ae.Sync(true,751);
        check(requests==2,"AE 续发禁读条");
        ae.Sync(false,752);
        check(requests==2 && ae.Status=="","解除时只停续发");
        available=false;
        ae.Sync(true,753);
        check(requests==2 && ae.Status.Contains("不可用"),"缺少写接口不报告成功");
        available=true;
        ae.Sync(true,1003);
        check(requests==3 && ae.Status.Contains("已请求"),"AE 热加载后恢复");
        active=false;
        ae.Sync(true,1253);
        check(requests==3,"AE 关闭后停止续发");
        int attempts=0;
        var flaky=new AeAssistPause(()=>true,_=>{ if (++attempts==1) throw new Exception(); return true; });
        flaky.Sync(true,10);
        flaky.Sync(true,500);
        check(attempts==1 && flaky.Status.Contains("失败"),"AE 异常隔离并退避");
        flaky.Sync(true,1010);
        check(attempts==2 && flaky.Status.Contains("已请求"),"AE 接口失败后重试");
        var gate=new ActionExclusivity();
        var permit=new SkillPermit(21,42,123);
        check(new DuoConfig().ExclusiveSkills && gate.Allows(1,21,123,default,false),"默认选中，未接管时手动放行");
        gate.Refresh(10);
        check(!gate.Allows(11,21,123,default,false) && gate.Allows(11,8,123,default,false),"拦截外部技能，放行自动攻击");
        check(gate.Allows(11,21,123,permit,false) && gate.Allows(11,42,123,permit,false) &&
              !gate.Allows(11,21,124,permit,false) && !gate.Allows(11,43,123,permit,false),"只放行内置技能及其调整版本和指定目标");
        gate.Remember(permit,20);
        check(gate.Allows(30,42,123,default,true) && !gate.Allows(30,42,123,default,false) &&
              !gate.Allows(30,42,124,default,true),"队列不放行手动同技能或其他目标");
        gate.Refresh(700);
        check(!gate.Allows(1020,21,123,default,true) && gate.Allows(1500,99,123,default,false),"队列过期与帧超时解除");
        gate.Refresh(1600);
        gate.Remember(permit,1600);
        gate.Release();
        check(gate.Allows(1601,99,123,default,false),"停止立即恢复");
        gate.Refresh(1602);
        check(!gate.Allows(1603,21,123,default,true),"重启不沿用队列");
        check(new DuoConfig().PauseExternalAutomation,"接管默认启用");
        check(PauseScope.For(true,true,true,true,false)==new PauseScope(true,true),"本内自动战斗同时接管");
        check(PauseScope.For(true,true,true,false,false)==new PauseScope(true,false),"水线只暂停移动");
        check(PauseScope.For(true,false,true,true,true)==new PauseScope(true,false),"修理只暂停移动");
        check(PauseScope.For(true,false,true,true,false)==default && PauseScope.For(true,true,false,false,false)==default &&
              PauseScope.For(false,true,true,true,false)==default,"本外、观察及关闭选项均不接管");
        bool? paused=false;
        int writes=0;
        var lease=new AutomationPause(()=>paused,v=>{ writes++; paused=v; });
        check(lease.Sync(true) && lease.Sync(true) && writes==1 && lease.Owned,"接管保持时只写一次");
        check(lease.Sync(false) && paused==false && writes==2 && !lease.Owned,"停止后恢复");
        paused=true;
        check(lease.Sync(true) && lease.Sync(false) && writes==2 && paused==true,"不启动原本暂停的插件");
        paused=null;
        check(lease.Sync(true) && !lease.Owned && writes==2,"缺少提供方不写");
        paused=false; lease.Sync(true); paused=null;
        check(!lease.Sync(false) && lease.Owned,"失联等待恢复");
        paused=true;
        check(lease.Sync(false) && paused==false,"恢复重试");
        var failed=new AutomationPause(()=>false,_=>{});
        check(!failed.Sync(true) && !failed.Owned,"无效写入不声称成功");
        var throws=new AutomationPause(()=>paused,v=>{paused=v; if(v) throw new Exception();});
        check(!throws.Sync(true) && throws.Sync(false) && paused==false,"接口写后抛异常仍可恢复");
        string? preset="A";
        var p=new PresetPause(()=>preset,v=>preset=v);
        check(p.Sync(true) && preset=="" && p.Sync(false) && preset=="A","暂停和恢复原预设");
        p.Sync(true); preset="B";
        check(p.Sync(false) && preset=="B" && !p.Owned,"停止不覆盖新预设");
        preset="";
        check(p.Sync(true) && !p.Owned && p.Sync(false) && preset=="","未启用预设不自动启用");
    }
}
