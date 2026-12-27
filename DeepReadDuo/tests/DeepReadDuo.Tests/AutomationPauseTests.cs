using DeepReadDuo.Core;

internal static class AutomationPauseTests
{
    public static void Run(Action<bool,string> check)
    {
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
