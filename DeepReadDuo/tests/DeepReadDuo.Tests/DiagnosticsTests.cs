using System.Text.Json;
using DeepReadDuo.Core;
using DeepReadDuo.Services;

internal static class DiagnosticsTests
{
    public static void Run(Action<bool,string> check)
    {
        var d=new RunDiagnostics();
        d.Add(new("ignored","disabled"));
        check(d.Take().Length==0,"日志关闭无事件");
        d.Reset(true);
        var e=new RunEntry("reject","status",24,"L","B",600);
        d.Change("skill",e,100,1500); d.Change("skill",e,1599,1500);
        d.Change("skill",e,1600,1500); d.Change("skill",e with {Value=601},1601,1500);
        check(d.Take().Length==3,"重复原因限频，拦截码改变即时记录");
        check(RunDiagnostics.Amount(1,2,64)==131073 && RunDiagnostics.Amount(1,2,0)==1,"高位伤害与治疗量");
        ulong local=123456789,other=123456790,boss=123456791,source=123456792;
        var p=BossCatalog.Darya;
        var me=new ObservedPlayer(local,local,local,true,true,true,new(375,530),50000,50000,0,false,[]);
        var ally=me with {ContentId=other,GameObjectId=other,EntityId=other,IsLocal=false};
        var snap=new ObservationSnapshot(1,1,100,true,p.ModuleType,"",
            new(boss,boss,p.Oid,p.Oid,true,true,me.Position,0,false,100,100),"",new(true,p,""),
            new(true,true,DuoSlot.One,DuoSlot.Two,new(other,other,false,true,true),""),[me,ally],"");
        var frame=new ArenaFrame([new(source,(uint)source,0x233C,me.Position,1.25f,45835,ally.Position,other,1.5f)],
            [new(34,471,local,me.Position)]);
        d.Update(snap,frame);
        d.Update(snap with {CollectedAtMs=350,Players=[me with {CurrentHp=0,IsAlive=false},ally]},frame);
        var events=d.Take();
        check(events.Any(x=>x.Kind=="gap") && events.Any(x=>x.Detail=="dead" && x.Value==-50000),"掉帧和死亡前血量差");
        check(d.Objects(frame)![0].Target=="P" && d.Signals(frame)![0].Source=="L" && d.Role(boss)=="B","匿名对象、目标、点名");
        var detail=new FrameDetail("full",1084,true,false,true,"B","危险",false,
            new(new(380,530),1,0,1,1.2f),"战斗中",new(24,0,24,"None","PLD","等待",0,1.6f,true,0,.5f,1),
            d.Objects(frame),d.Signals(frame));
        var rec=new ObservationLogRecord("local-observation","test",1,2,10,p.ModuleType,true,"","Darya","ok",
            true,true,"One","Two","",[],"",Detail:detail,AtUtcMs:1000);
        var json=JsonSerializer.Serialize(rec);
        check(!new[]{local,other,boss,source}.Any(i=>json.Contains(i.ToString())),"场景不写原始身份");
        check(JsonSerializer.Deserialize<ObservationLogRecord>(json)?.Detail?.Rotation is {Corrected:true,NativeGcd:0},"可读取冷却修正与候选");
        check(ObservationLogPolicy.FullKey(rec)==ObservationLogPolicy.FullKey(rec with {AtUtcMs=1020}),"对时不触发快照");
        var c=new LogWriteCadence();var key=ObservationLogPolicy.EventKey(rec);
        c.Decide("a",key,100);
        check(!c.CanSample(key,110) && c.CanSample(key,200) && c.CanSample(ObservationLogPolicy.EventKey(rec with {Detail=detail with {Loading=true}}),110),"连续帧节流与场景切换");
        var root=Directory.CreateTempSubdirectory("duo-trace-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root,"test_PLD100_Private_2026.log"),"never-read");
            File.WriteAllText(Path.Combine(root,"test_MCH100_Other_2026.log"),"never-read");
            var index=ReplayIndex.Find(root,DateTime.UtcNow.AddMinutes(-1),"Private");
            check(index.Length==2 && index.Count(x=>x.Code==1)==1 && !JsonSerializer.Serialize(index).Contains("Private"),"双开回放仅提示候选，不写姓名");
            var log=new LocalObservationLog(root);
            var b=new RunBatch("local-events",4,"test",2,10,1000,"One","Darya",events);
            Parallel.For(0,40,i=> {if(i%2==0)log.AppendBatch(b);else log.Append(rec);});
            check(log.WrittenLines==40 && log.WriteErrors==0 && File.ReadLines(log.CurrentPath).All(l=>JsonDocument.Parse(l).RootElement.TryGetProperty("Marker",out _)),"计时器和快照并发记录完整");
        }
        finally {Directory.Delete(root,true);}
        for(int i=0;i<300;i++)d.Add(e);
        check(d.Dropped==44 && d.Take().Length==256,"溢出计数");
        d.Reset(false);
        check(d.Role(local)=="?" && d.Total==0 && d.Dropped==0,"切号清空诊断");
    }
}