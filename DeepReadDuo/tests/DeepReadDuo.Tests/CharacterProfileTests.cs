using DeepReadDuo.Core;
using DeepReadDuo.Services;
using System.Diagnostics;

internal static class CharacterProfileTests
{
    const ulong A=12345678901234,B=A+1;
    static ObservationLogSession Row(string who)=>new("observation-session",3,"start",who,"test","test",1,0,"test","test");

    public static int Worker(string root,string who)
    {
        bool a=who=="left";
        ulong id=a?A:B;
        var p=new CharacterProfiles<DuoConfig>(root,new());
        p.Switch(id,()=>throw new Exception());
        if(!p.Matches(id)) return 2;
        p.Settings.PreferredSlot=a?DuoSlot.One:DuoSlot.Two;
        p.Settings.FirstReward=a?RewardChoice.Pass:RewardChoice.Need;
        p.Settings.SecondReward=a?RewardChoice.Greed:RewardChoice.Pass;
        p.Settings.DrawLocalArena=a;
        p.RepairDiagnostics!.Write(who);
        File.WriteAllText(Path.Combine(root,who),"ready");
        if(!SpinWait.SpinUntil(()=>File.Exists(Path.Combine(root,a?"right":"left")),15000)) return 3;
        for(int i=0;i<64;i++)
            if(!p.Save(id) || !p.Log!.AppendSession(Row(who))) return 4;
        return 0;
    }

    public static void Run(Action<bool,string> check)
    {
        var root=Directory.CreateTempSubdirectory("duo-profile-").FullName;
        try
        {
            var old=Path.Combine(root,"observations.jsonl");
            File.WriteAllText(old,"original");
            var p=new CharacterProfiles<DuoConfig>(root,new(){PreferredSlot=DuoSlot.Two,FirstReward=RewardChoice.Pass,SecondReward=RewardChoice.Pass});
            check(!p.Save(0) && p.Log==null,"未登录不保存");
            p.Switch(777,()=>throw new Exception());
            check(p.Settings.PreferredSlot==DuoSlot.Unassigned && p.Settings.FirstReward==RewardChoice.Manual &&
                p.Settings.SecondReward==RewardChoice.Manual,"不继承共享投点或槽位");
            Process Start(string who)
            {
                var exe=Environment.ProcessPath!;
                var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
                if(Path.GetFileNameWithoutExtension(exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                    info.ArgumentList.Add(typeof(CharacterProfileTests).Assembly.Location);
                info.ArgumentList.Add("--profile-worker");info.ArgumentList.Add(root);info.ArgumentList.Add(who);
                return Process.Start(info)!;
            }
            check(!p.Settings.RepairLogEnabled,"修理日志默认关闭");
            var repairPath=Path.Combine(root,"characters",CharacterProfiles<DuoConfig>.Key(777),"repair.log");
            File.WriteAllText(repairPath,new string('x',128*1024));
            p.RepairDiagnostics!.Write("test");
            check(File.Exists(repairPath+".1") && File.ReadAllText(repairPath).Contains("test"),"独立修理日志到限轮换");
            using var left=Start("left");
            using var right=Start("right");
            left.WaitForExit();right.WaitForExit();
            string RepairText(ulong id)=>File.ReadAllText(Path.Combine(root,"characters",CharacterProfiles<DuoConfig>.Key(id),"repair.log"));
            check(RepairText(A).Contains("left") && !RepairText(A).Contains("right") &&
                  RepairText(B).Contains("right") && !RepairText(B).Contains("left"),"双开修理日志按角色分离");
            check(left.ExitCode==0 && right.ExitCode==0,"两个独立进程同时写配置与日志");
            p.Switch(A,()=>{});
            check(p.Matches(A) && p.Settings.PreferredSlot==DuoSlot.One && p.Settings.FirstReward==RewardChoice.Pass &&
                p.Settings.SecondReward==RewardChoice.Greed && p.Settings.DrawLocalArena,"重载一号");
            var one=p.Log!.CurrentPath;
            check(File.ReadAllLines(one).Length==64 && File.ReadAllLines(one).All(l=>l.Contains("left")),"一号日志隔离");
            bool closed=false;
            p.Switch(A,()=>throw new Exception());
            p.Switch(B,()=>closed=p.Matches(A) && p.Log!.AppendSession(Row("closed")));
            check(closed && File.ReadLines(one).Last().Contains("closed"),"先在原角色结束记录");
            check(p.Matches(B) && p.Settings.PreferredSlot==DuoSlot.Two && p.Settings.FirstReward==RewardChoice.Need &&
                p.Settings.SecondReward==RewardChoice.Pass && !p.Settings.DrawLocalArena,"切换二号");
            var two=p.Log!.CurrentPath;
            check(one!=two && File.ReadAllLines(two).Length==64 && File.ReadAllLines(two).All(l=>l.Contains("right")),"二号日志隔离");
            check(!p.Save(A) && !p.Save(0),"拒绝过期身份保存");
            var rotate=new LocalObservationLog(Path.GetDirectoryName(one)!,64,1);
            for(int i=0;i<4;i++) rotate.AppendSession(Row("rotate"));
            check(Directory.GetFiles(Path.GetDirectoryName(one)!,"observations.*.jsonl").Length==1 &&
                File.ReadAllLines(two).Length==64 && File.ReadAllText(old)=="original","轮转仅影响本角色");
            p.Switch(0,()=>{});
            check(p.Log==null && !p.Matches(B) && p.Settings.FirstReward==RewardChoice.Manual,"退出解绑");
            var file=Path.Combine(Path.GetDirectoryName(one)!,"settings.json");
            check(!one.Contains(A.ToString()) && !File.ReadAllText(file).Contains(A.ToString()),"不写明文角色编号");
            File.WriteAllText(file,"bad");
            p.Switch(A,()=>{});
            check(!p.Matches(A) && !p.Save(A) && File.ReadAllText(file)=="bad","损坏配置不覆盖");
            check(!Directory.EnumerateFiles(root,"*.tmp",SearchOption.AllDirectories).Any(),"保存无临时残留");
            Console.WriteLine($"REPLAY dualProcess={left.ExitCode}/{right.ExitCode} writesPerCharacter=64");
        }
        finally { Directory.Delete(root,true); }
    }
}