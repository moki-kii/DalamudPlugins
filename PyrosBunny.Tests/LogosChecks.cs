using System.Numerics;
using PyrosBunny.Core;

internal static class LogosChecks
{
    private sealed class Sim : ILogosUi, ICoffers, INavmesh, IIslandDoor
    {
        public LogosSetup Setup {get;set;}=null!;
        public uint Job {get;set;}=31;
        public Vector3 Position {get;set;}=LogosRun.Mixer+Vector3.UnitX*15;
        public bool Active {get;set;}
        public bool Equipped {get;set;}
        public bool OtherDuty {get;set;}
        public string? SkipReason;
        public string Problem=>SkipReason ?? "配方不符";
        public List<LogosStep> Sent=[];
        public LogosStep? Error,Waiting;
        public void Reset() { }
        public LogosReply Execute(LogosStep step)
        {
            if (Error==step) return LogosReply.Error;
            if (Waiting==step) return LogosReply.Wait;
            Sent.Add(step);
            if (step==LogosStep.Fuse && SkipReason!=null) return LogosReply.Skip;
            if (step==LogosStep.Inherit)
            {
                Equipped=true;
                Active=!Setup.NeedsCast;
            }
            return LogosReply.Done;
        }
        public bool Mounted {get;set;}=true;
        public bool Occupied {get;set;}
        public void Dismount()=>Mounted=false;
        public UseResult Mount()=>UseResult.Wait;
        public uint? Gil=>null;
        public IReadOnlyList<Coffer> Nearby()=>[];
        public bool Interact(Coffer c)=>throw new InvalidOperationException();
        public bool Available=>true;
        public bool Ready=>true;
        public bool Busy=>Path.Count>0;
        public bool MovementAllowed=>true;
        public Vector3? Project(Vector3 p)=>p;
        public List<Vector3> Path=[];
        public int Plans;
        public void Move(List<Vector3> path)=>Path=path;
        public void Stop()=>Path.Clear();
        public List<Vector3> Waypoints()=>Path;
        public Task<List<Vector3>> Find(Vector3 from,Vector3 to,CancellationToken token)
        {
            if (to!=LogosRun.Mixer) throw new Exception("Unexpected destination");
            Plans++;
            return Task.FromResult<List<Vector3>>([to]);
        }
        public float? RemainingSeconds {get;set;}=4000;
        public int Leaves;
        public bool Forced;
        public DoorResult Leave(bool requested,int minutes) { Leaves++; Forced=requested; return DoorResult.Sent; }
        public DoorResult Greet()=>DoorResult.Sent;
        public DoorResult Choose()=>DoorResult.Sent;
        public DoorResult Confirm()=>DoorResult.Sent;
        public DoorResult Commence()=>DoorResult.Sent;
    }

    private static void CheckChoices(Action<bool,string> check)
    {
        var all=LogosRecipe.All;
        check(all.Length==56 && all.DistinctBy(x=>x.Action).Count()==56 && all.DistinctBy(x=>x.Icon).Count()==56,"Unique CN actions");
        check(all.Count(x=>x.Shards.Length==1)==28 && all.Count(x=>x.Buff!=0)==15,"All single shards and persistent effects");
        foreach (var recipe in all)
        {
            var job=Enumerable.Range(19,24).Select(x=>(uint)x).First(recipe.Allows);
            var setup=LogosSetup.From(recipe.Action);
            check(setup.Valid && setup.First==recipe && setup.Choice.Astral==recipe.OriginalKey,"Migrate saved material choice "+recipe.Name);
            check(setup.MatchesIcons(recipe.Icon,0) && setup.MatchesIcons(0,recipe.Icon) &&
                !setup.MatchesIcons(recipe.Icon,recipe.Icon),"Check either slot without inheriting paired actions");
            var sim=new Sim {Job=job,Position=LogosRun.Mixer,Mounted=false};
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,sim.Position);
            var prep=new LogosRun(new Navigation(h,sim),sim,sim,()=>setup);
            for (int t=100;t<20000 && !prep.Confirmed;t+=500)
            {
                prep.Tick(t);
                if (sim.Sent.Contains(LogosStep.Cast)) sim.Active=true;
            }
            check(prep.Confirmed && sim.Setup==setup && sim.Sent.Contains(LogosStep.Inherit) &&
                sim.Sent.Contains(LogosStep.Cast)==(recipe.Buff!=0),"Select, inherit and verify "+recipe.Name);
        }
        foreach (uint choice in new uint[]{0,12959,14478,14479,99999})
        {
            var sim=new Sim {Job=31};
            var run=new LogosRun(new Navigation(new Hunt(),sim),sim,sim,()=>LogosSetup.From(choice));
            var result=run.Tick(0);
            check(choice switch
            {
                14479=>result==PreparationResult.Waiting && sim.Setup.First.Shards.SequenceEqual([28,19,18]),
                99999=>result==PreparationResult.Failed,
                _=>result==PreparationResult.Ready && run.Confirmed && sim.Sent.Count==0
            },"Machinist eligibility, disable and unknown choice "+choice);
        }
        Console.WriteLine("Logos choices: all 56 legacy selections, equipment, roles and skip passed.");
    }

    public static void Run(Action<bool,string> check)
    {
        CheckChoices(check);
        var heavy=LogosSetup.Default;
        check(heavy.MatchesIcons(64603,0) && heavy.MatchesIcons(0,64603),"Single heavy in either slot");
        check(!heavy.MatchesIcons(64603,64603) && !heavy.MatchesIcons(64603,64604) &&
            !heavy.MatchesIcons(64602,0) && !heavy.MatchesIcons(0,0),"Reject paired, unrelated and empty rows");
        for(int mask=0;mask<64;mask++)
        {
            check(LogosRun.NewSlot(mask,mask)==-1,"Never select an existing row");
            for(int i=0;i<6;i++)
                check(LogosRun.NewSlot(mask | (1<<i),mask)==((mask & (1<<i))==0 ? i : -1),"Exactly one new row");
        }
        check(LogosRun.NewSlot(7,1)==-1 && LogosRun.NewSlot(64,0)==-1,"Ambiguous and out-of-range rows");
        foreach (var test in new[]{"manual","request","auto","pair","reversePair","active","equipped","tank","other","missing","failed","blockedClose","badResult","full",
            "cancel","noBuff","selectTimeout","switch","lostBuff","stopAfterInsert","repeat","unknown"})
        {
            var s=new Sim();
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,s.Position);
            var n=new Navigation(h,s);
            var setup=test switch
            {
                "pair"=>LogosSetup.From(14479,12988,0),
                "reversePair"=>LogosSetup.From(12988,14479,0),
                _=>LogosSetup.Default
            };
            var prep=new LogosRun(n,s,s,()=>setup);
            var cycle=new IslandCycle(s,prep);
            check(!cycle.Tick(795,11,false,true,0) && s.Plans==0 && s.Sent.Count==0,"Manual entry remains idle");
            if (test=="manual") continue;
            bool automatic=test is "auto" or "missing";
            if (automatic)
            {
                s.RemainingSeconds=840;
                check(cycle.AfterChest(true,true,11,0),"Normal re-entry with repair");
            }
            else check(cycle.Request(11,0) && !cycle.Request(11,0),"Explicit one-shot even with >15 minutes left");
            cycle.Tick(795,11,false,true,1000);
            check(s.Leaves==1 && s.Forced!=automatic,"Clock override scoped to explicit request");
            foreach(var t in new[]{2000,3000,4000,5000,6000}) cycle.Tick(628,11,false,false,t);
            cycle.Tick(795,11,false,false,7000);
            cycle.Tick(795,11,false,true,8000);
            cycle.Tick(795,11,true,false,8200);
            cycle.Tick(795,11,false,true,10000);
            check(!cycle.Tick(795,11,false,true,12900) && !cycle.Preparing && s.Plans==0,"No early start during load");
            if (test=="tank") s.Job=21;
            if (test=="unknown") s.Job=8;
            if (test=="active") s.Active=true;
            if (test=="equipped") s.Equipped=true;
            if (test=="other") s.OtherDuty=true;
            if (test=="missing") s.SkipReason="碎晶不足。";
            if (test is "failed" or "blockedClose") s.SkipReason="达到上限，提取失败。";
            if (test=="blockedClose") s.Waiting=LogosStep.Close;
            if (test=="badResult") s.Error=LogosStep.Fuse;
            if (test=="full") s.Error=LogosStep.Close;
            if (test=="selectTimeout") s.Waiting=LogosStep.Inherit;
            int resumes=0;
            int afterCast=0;
            for (var now=13000; now<100000 && cycle.Active;now+=400)
            {
                n.Tick(s.Position,false,now);
                if (s.Busy)
                {
                    if (test=="cancel") {cycle.Cancel();break;}
                    s.Position=s.Path[^1];
                    s.Stop();
                }
                if (s.Sent.Contains(LogosStep.Fuse))
                {
                    if (test=="switch") s.Job=27;
                    if (test=="stopAfterInsert") {cycle.Cancel();break;}
                }
                if (s.Sent.Contains(LogosStep.Cast) && ++afterCast>=4 && test!="noBuff") s.Active=true;
                if (test=="lostBuff" && cycle.BackInPyros && !cycle.Preparing) s.Active=false;
                var resume=cycle.Tick(795,11,false,n.CanAutoStart,now);
                if (s.SkipReason!=null && !s.Sent.Contains(LogosStep.Close))
                    check(!prep.Confirmed && !resume,"Do not resume with an open mixer");
                if (resume)
                {
                    check(s.Active || test is "tank" or "missing" or "failed","Never start before confirmed status");
                    if (test is "request" or "missing" or "failed")
                    {
                        var world=new FateChecks.World();
                        var nav=new Navigation(h,world);
                        var loop=new FateLoop(h,nav,world,world);
                        loop.Start(s.Position);
                        loop.Tick(s.Position,false,false,false,now+200);
                        nav.Tick(s.Position,false,now+400);
                        check(loop.Enabled && world.Busy && world.Path[^1]==Hunt.ReturnCenter,
                            "Loop remains checked and starts navigation to south FATE after preparation");
                        loop.Stop();
                    }
                    resumes++;
                }
            }
            check(!n.Active && !s.Busy && !cycle.Active && s.Sent.Distinct().Count()==s.Sent.Count,"Bounded one-shot actions "+test);
            if (test is "request" or "auto" or "pair" or "reversePair" or "repeat")
            {
                check(s.Setup==setup && resumes==1 && s.Plans==1 && s.Sent.SequenceEqual([LogosStep.Open,LogosStep.Fuse,LogosStep.Close,LogosStep.Inherit,LogosStep.Cast]) &&
                    cycle.RepairPending==(test=="auto") && !cycle.Tick(795,11,false,true,120000),"Full preparation before one resume "+test);
                if (test=="repeat")
                {
                    cycle.Cancel();
                    s.Sent.Clear();s.Active=s.Equipped=false;
                    s.Position+=Vector3.UnitX*14;
                    check(cycle.Request(11,120000),"Rearm next renewal");
                    for (int t=121000;t<155000 && cycle.Active;t+=1000)
                    {
                        n.Tick(s.Position,false,t);
                        if(s.Busy){s.Position=s.Path[^1];s.Stop();}
                        if(s.Sent.Contains(LogosStep.Cast)) s.Active=true;
                        if(cycle.Tick(t is >=122000 and <=126000?628u:795u,11,false,n.CanAutoStart,t)) resumes++;
                    }
                    check(resumes==2 && s.Plans==2 && s.Sent.Count(x=>x==LogosStep.Fuse)==1,"Every re-entry, once per trip");
                }
            }
            else if (test is "missing" or "failed")
            {
                check(resumes==1 && prep.Confirmed && !s.Active && !s.Equipped &&
                    s.Sent.SequenceEqual([LogosStep.Open,LogosStep.Fuse,LogosStep.Close]) &&
                    prep.Status.Contains(s.SkipReason!) && cycle.RepairPending==automatic,
                    "Close, skip without inheritance or cast and resume once "+test);
                prep.Reset();
                check(!prep.Confirmed,"Skip lasts only for this entry");
            }
            else if (test is "tank" or "active") check(resumes==1 && s.Plans==0 && s.Sent.Count==0,"No material use "+test);
            else if (test=="equipped") check(resumes==1 && s.Plans==0 && s.Sent.SequenceEqual([LogosStep.Cast]),"Already equipped");
            else check(resumes==0 && (test=="noBuff" || test=="lostBuff" || !s.Sent.Contains(LogosStep.Cast)),"No premature restart "+test);
        }
        Console.WriteLine("Logos: real-renew command path, automatic-only, stable loading, inventory, synthesis, use, buff, rearm and aborts passed.");
    }
}
