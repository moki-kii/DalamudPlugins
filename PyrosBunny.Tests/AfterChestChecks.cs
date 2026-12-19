using System.Numerics;
using PyrosBunny.Core;

internal static class AfterChestChecks
{
    sealed class Fake(int percent, string test) : INavmesh,ICoffers,IRepair
    {
        public List<Vector3> Path=[];
        public List<Vector3> Legs=[];
        public List<Coffer> Found=[];
        public bool Mounted {get;set;}
        public bool Occupied=>false;
        public bool Available=>true;
        public bool MovementAllowed=>true;
        public bool Ready=>true;
        public bool Busy=>Path.Count>0;
        public uint? Gil=>2000;
        public Shards? ReadShards()=>new(8+Count*2,3+Count);
        public int? LowestPercent {get;set;}=percent;
        public int Count,Repairs,Calls,Mounts;
        public bool OpenShop()
        {
            if (Mounted || Count!=1) throw new InvalidOperationException();
            Calls++;
            return test!="missing";
        }
        public RepairState Repair()
        {
            Repairs++;
            if (test=="fail") return RepairState.Failed;
            if (Repairs==1) return RepairState.Waiting;
            LowestPercent=100;
            return RepairState.Done;
        }
        public void Reset() {}
        public void Dismount()=>Mounted=false;
        public UseResult Mount()
        {
            Mounts++;
            Mounted=true;
            return UseResult.Sent;
        }
        public bool Interact(Coffer c)
        {
            if (Mounted) throw new InvalidOperationException();
            Found.Clear(); Count++;
            return true;
        }
        public IReadOnlyList<Coffer> Nearby()=>Found;
        public Vector3? Project(Vector3 p)=>test=="badHome" && Vector3.Distance(p,Hunt.ReturnCenter)<30 ? p+Vector3.UnitY*50 : p;
        public void Move(List<Vector3> path) {Path=path; Legs.AddRange(path);}
        public void Stop()=>Path=[];
        public List<Vector3> Waypoints()=>Path;
        public int Queries;
        public CancellationToken PreviewToken;
        public Task<List<Vector3>> Find(Vector3 from,Vector3 to,CancellationToken token)
        {
            Queries++;
            if (test=="timeout" && Queries==1)
            {
                PreviewToken=token;
                return new TaskCompletionSource<List<Vector3>>().Task;
            }
            if (test=="detour") return Task.FromResult<List<Vector3>>([from+Vector3.UnitZ*100,to+Vector3.UnitZ*100,to]);
            return Task.FromResult<List<Vector3>>([to]);
        }
    }

    private sealed class Leads(params int[] values) : Random
    {
        public int Draws { get; private set; }
        public override int Next(int minValue,int maxValue)
        {
            if (minValue!=30 || maxValue!=181 || Draws>=values.Length)
                throw new InvalidOperationException("Expected one inclusive 30-180 draw per round");
            return values[Draws++];
        }
    }

    private sealed class Bounds : Random
    {
        public int Calls {get;private set;}
        public override int Next(int minValue,int maxValue)
        {
            if (minValue!=17 || maxValue!=242) throw new InvalidOperationException("Custom inclusive endpoints");
            return Calls++==0 ? minValue : maxValue-1;
        }
    }

    private static void CustomRange(Action<bool,string> check)
    {
        var range=new ReturnLeadRange(241,17);
        check(range.Min==17 && range.Max==241,"Sort reversed endpoints");
        check(new ReturnLeadRange(int.MaxValue,int.MinValue)==new ReturnLeadRange(0,600),"Clamp before adding one");
        var rng=new Bounds();
        var clock=new SouthTiming(rng,()=>range);
        var from=Hunt.ReturnCenter+100*Vector3.UnitX;
        foreach (var (round,lead) in new[]{(0,17),(1,241),(2,75),(3,0),(4,600)})
        {
            var start=round*638000L;
            clock.Observe(start,2000+round*638,2000+round*638,900,900);
            clock.GotBunny(start+60000);
            if (round>=2) range=new ReturnLeadRange(lead,lead);
            var map=new Fake(100,"clock");
            var plan=new ReturnPlan(map,clock,from,Hunt.ReturnCenter,start+638000,start+80000);
            check(plan.LeadSeconds==lead,"Custom lead chosen before preview");
            if (round==1) range=new ReturnLeadRange(75,75);
            check(clock.LeadSeconds==lead,"Changing a setting cannot move a scheduled departure");
            var waiting=plan.Wait(from,start+81000);
            if (lead==600) check(!waiting && map.Queries==0,"Immediate departure if target already passed");
            else check(waiting && plan.Depart==start+638000-(lead+15)*1000L,"Custom lead applied to departure");
            plan.Cancel();
        }
        check(rng.Calls==2,"Equal endpoints need no random draw");
    }

    private static void Schedule(Action<bool,string> check)
    {
        CustomRange(check);
        var sequence=new Leads(30,180,93);
        var clock=new SouthTiming(sequence);
        clock.Observe(120000,2120,2000,900,780);
        clock.GotBunny(160000);
        check(clock.Due==638000,"Join two minutes late, still schedule from FATE start");
        check(clock.LeadSeconds==30,"Earliest draw includes 30");
        clock.Observe(120500,2120,2000,900,780);
        clock.GotBunny(161000);
        check(clock.LeadSeconds==30 && sequence.Draws==1,"Same FATE never redraws");
        var preview=new Fake(100,"clock");
        var from=Hunt.ReturnCenter+Vector3.UnitX*100;
        foreach (var t in new[]{588000,588500})
        {
            var plan=new ReturnPlan(preview,clock,from,Hunt.ReturnCenter,638000,t);
            check(plan.Wait(from,t) && plan.Depart==593000 && plan.Wait(from,592999) && !plan.Wait(from,593000)
                && plan.LeadSeconds==30 && sequence.Draws==1,"Wait inside the old 45-second cutoff and keep the same target");
            plan.Cancel();
        }
        check(clock.Due==638000,"Ignore clock rounding");
        clock.Observe(585000,2585,2585,900,900);
        check(clock.Due==null,"Early new FATE cannot postpone return");
        clock.GotBunny(586000);
        check(clock.LeadSeconds==180 && sequence.Draws==2,"New FATE includes 180");
        clock.Reset();
        clock.GotBunny(100000);
        check(clock.Due==null,"No carryover after zoning");
        clock.Observe(120000,2120,0,900,780);
        clock.GotBunny(180000);
        check(clock.Due==638000,"Use FATE elapsed time when epoch missing");
        check(clock.LeadSeconds==93 && sequence.Draws==3,"Fresh draw after zoning");
        foreach (var lead in new[]{30,93,180})
        foreach (var speed in new[]{9f,12f})
        foreach (var point in Location.Load())
        {
            var p=point.World;
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var f=new Fake(100,"clock");
            var nav=new Navigation(h,f);
            var draws=new Leads(lead);
            clock=new SouthTiming(draws);
            clock.Observe(0,2000,2000,900,900);
            clock.GotBunny(140000);
            for (int i=1;i<30;i++) clock.Sample(140000+i*500,p+Vector3.UnitX*(i*speed/2),true);
            check(Math.Abs(clock.RideSpeed-speed)<0.01,"Use sampled travel speed");
            var loot=new LootRun(h,nav,f,f,pause:()=>true,timing:clock);
            loot.Snapshot(p);
            loot.Begin(true,180000);
            f.Found.Add(new(1,2009530,p,true));
            int now=180000;
            bool planned=false;
            for (;now<648000 && loot.Active;now+=100)
            {
                nav.Tick(p,false,now);
                loot.Tick(p,false,now);
                if (!planned && loot.Plan is { Depart:long when } plan)
                {
                    check(when==638000-(plan.TravelSeconds+lead)*1000L && plan.LeadSeconds==lead &&
                        loot.Status.Contains($"提前 {lead} 秒"),"Deadline and displayed target agree");
                    planned=true;
                }
                if (!f.Busy) continue;
                var delta=f.Path[0]-p;
                if (delta.Length()<=speed/10) {p=f.Path[0]; f.Path.RemoveAt(0);}
                else p+=Vector3.Normalize(delta)*(speed/10);
            }
            check(planned && draws.Draws==1 && loot.Returned && Math.Abs(now-(638000-lead*1000))<=13000,
                $"Arrival near selected lead {lead}s before next FATE #{point.Number} at {speed}, t={now}, {loot.Status}");
        }
        foreach (var test in new[]{"unknown","late","renewSoon","combat","off","stop","timeout","reset","detour","repair"})
        {
            var p=Hunt.ReturnCenter+Vector3.UnitX*120;
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var f=new Fake(test=="repair"?10:100,test);
            var nav=new Navigation(h,f);
            var draws=new Leads(test=="repair" ? 180 : 80);
            var timer=new SouthTiming(draws);
            if (test!="unknown") timer.Observe(0,2000,test=="late"?1440:2000,900,900);
            timer.GotBunny(10000);
            bool enabled=true;
            var loot=new LootRun(h,nav,f,f,new RepairTrip(f,f),pause:()=>enabled,timing:timer,
                islandLeft:()=>test=="renewSoon"?200:1500);
            loot.Snapshot(p);
            loot.Begin(true,20000);
            f.Found.Add(new(1,2009530,p,true));
            long start=0;
            for (int t=20000;t<638000 && loot.Active;t+=100)
            {
                if (t==30000)
                {
                    if (test=="off") enabled=false;
                    if (test=="stop") loot.Stop("stop");
                    if (test=="reset") timer.Reset();
                }
                nav.Tick(p,false,t);
                loot.Tick(p,false,t,test=="combat" && t>=30000);
                if (!f.Busy) continue;
                if (f.Path[^1]==nav.Home) start=t;
                p=f.Path[^1];
                f.Stop();
            }
            if (test=="stop") check(start==0 && !nav.Active && loot.Plan==null,"Cancel pending wait");
            else if (test=="repair") check(f.Repairs==2 && draws.Draws==1 && start is >388000 and <458000 && loot.Returned,"Repair first then recalculate");
            else if (test=="detour") check(start is >=521000 and <523000,"Use full navmesh path, not straight-line distance");
            else check(loot.Returned && start is >0 and <32000,"Skip wait "+test);
            if (test=="timeout") check(f.PreviewToken.IsCancellationRequested,"Cancel timed-out preview");
        }
        Console.WriteLine("Return timing: 30 locations x 2 speeds x 3 lead times, late join, reroute, repair, early FATE and fallback passed.");
    }

    public static void Run(Action<bool,string> check)
    {
        Schedule(check);
        foreach(var number in new[]{9,18})
        foreach(var scenario in new[]{"normal","repair","combatRepair","threshold","fail","missing","off","pause","badHome","stop","stuck"})
        {
            var h=new Hunt();
            var p=Location.Load()[number-1].World;
            h.Update(Hunt.Pyros,false,p);
            var f=new Fake(scenario=="threshold"?20:scenario is "normal" or "pause" or "badHome"?100:19,scenario);
            var n=new Navigation(h,f);
            int rolls=0;
            var timing=new SouthTiming(new Leads(30));
            timing.Observe(0,1000,502,900,402);
            timing.GotBunny(100);
            var loot=new LootRun(h,n,f,f,new RepairTrip(f,f),()=>scenario=="pause",()=>true,()=>scenario!="off",
                dismountAtHome:()=>{ rolls++; return number==9; },timing:timing);
            loot.Snapshot(p);
            loot.Begin(true,0);
            f.Found.Add(new(1,2009530,p,true));
            long firstMove=0;
            for(int t=100;t<100000 && loot.Active;t+=100)
            {
                n.Tick(p,false,t);
                bool combat=scenario=="combatRepair" && (n.Active || f.Calls==1 && t<40000);
                loot.Tick(p,false,t,combat);
                if (scenario=="combatRepair" && t==35000)
                    check(f.Calls==1 && f.Repairs==0 && loot.Active,"Preserve repair during combat");
                if(!f.Busy)continue;
                if(firstMove==0)firstMove=t;
                if(scenario=="stop"){loot.Stop("cancel");break;}
                if(scenario=="stuck")continue;
                p=f.Path[0];f.Path.RemoveAt(0);
            }
            var label=$"#{number} {scenario}";
            check(!f.Busy && !loot.Active && f.Count==1,label+" no remaining route");
            check(rolls==(loot.Returned?1:0) && (!loot.Returned || f.Mounted==(number==18)),
                label+" decide only on successful return, never at repair or interruption");
            check(f.Legs.Contains(number==9?Navigation.Exit9:Navigation.Step18),label+" controlled descent");
            if(scenario is "stop" or "stuck")
            {
                check(!loot.Returned && f.Calls==0 && f.Legs.Count<=2,label+" safe stop");continue;
            }
            if(scenario is "missing" or "fail")
            {
                check(!loot.Returned && f.Calls>=1 && p==RepairTrip.Shop,label+" no false confirmation");continue;
            }
            check(loot.Returned && p==n.Home && Vector3.Distance(p,Hunt.ReturnCenter)<=20,label+" returned inside FATE");
            check(scenario=="badHome" ? p==Hunt.ReturnCenter : p!=Hunt.ReturnCenter,label+" projected destination");
            if(scenario is "repair" or "combatRepair")
                check(f.Mounts==2 && f.Calls==1 && f.Repairs==2 && f.LowestPercent==100 &&
                    f.Legs.IndexOf(RepairTrip.Shop)<f.Legs.IndexOf(n.Home),label+" repair between legs");
            else check(f.Calls==0 && f.Mounts==1,label+" no unnecessary repairs");
            if(scenario=="pause")
            {
                var distance=Vector3.Distance(Navigation.ReturnStart(Location.Load()[number-1].World),n.Home);
                check(Math.Abs(firstMove-(140000-30000-9000-distance*100))<3000,label+" scheduled platform return");
            }
        }
        {
            var h=new Hunt();
            var p=Hunt.ReturnCenter+100*Vector3.UnitX;
            h.Update(Hunt.Pyros,false,p);
            var f=new Fake(10,"lost");
            var nav=new Navigation(h,f);
            int renewals=0;
            var loot=new LootRun(h,nav,f,f,new RepairTrip(f,f),()=>true,()=>false,()=>true,
                (_,_)=>{ renewals++; return true; });
            loot.LostBunny(0);
            for(int t=100;t<5000 && loot.Active;t+=100)
            {
                nav.Tick(p,false,t);
                loot.Tick(p,false,t,true);
                if (f.Busy) { p=f.Path[^1]; f.Stop(); }
            }
            check(loot.Returned && p==Hunt.ReturnCenter && renewals==0 && f.Calls==0 && f.Mounts==0 &&
                f.Legs.SequenceEqual([Hunt.ReturnCenter]),"Loss skips post-chest pause, repair and renewal");
        }
        foreach(var needed in new[]{true,false})
        {
            var h=new Hunt();
            var p=Location.Load()[8].World;
            h.Update(Hunt.Pyros,false,p);
            var f=new Fake(needed?19:50,"renew");
            var nav=new Navigation(h,f);
            int requests=0;
            var totals=new LootStats();
            var loot=new LootRun(h,nav,f,f,new RepairTrip(f,f),()=>true,()=>false,()=>true,(repair,now)=>
            {
                check(totals.Gold==1 && totals.Healing==2 && totals.Protective==1,"Account once before renewal");
                check(f.Count==1 && repair==needed,"Only after verified interaction, preserve repair");
                requests++;
                return true;
            },opened:(box,gain)=>totals.Record(box,gain));
            loot.Snapshot(p);
            loot.Begin(true,0);
            f.Found.Add(new(1,2009530,p,true));
            for(int t=100;t<5000 && loot.Active;t+=100) loot.Tick(p,false,t);
            check(requests==1 && !loot.Active && f.Mounts==0 && f.Calls==0 && !nav.Active,"Renew skips pause and return in old instance");
            p=RepairTrip.Shop+new Vector3(12,0,0);
            loot.ResumeRepair(p,6000);
            for(int t=6100;t<25000 && loot.Active;t+=100)
            {
                nav.Tick(p,false,t);
                loot.Tick(p,false,t);
                if(f.Busy){p=f.Path[^1]; f.Stop();}
            }
            check(needed ? loot.Returned && f.Calls==1 && p==Hunt.ReturnCenter :
                !loot.Active && f.Calls==0 && f.Mounts==0,"Repair only once after re-entry");
        }
        Console.WriteLine("Platforms #09/#18: 22 post-chest scenarios passed including 19/20%, repair and remount, pause and scatter.");
    }
}
