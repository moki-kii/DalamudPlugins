using PyrosBunny.Core;
using System.Numerics;

internal static class FateChecks
{
    internal sealed class World : IFateBattle, ICoffers, INavmesh
    {
        public bool Running { get; set; }
        public SyncState Sync { get; set; }=SyncState.Ready;
        public int SyncCalls;
        public void RequestSync()=>SyncCalls++;
        public uint Job {get;set;}=19;
        public bool Delegated {get;set;}
        public bool HoldingTenChiJin {get;set;}
        public AreaShape BasicArea=>Job switch {27=>new(2,25,5),31=>new(3,12,12),_=>new(2,0,5)};
        public bool AcceptDash,RequireCast;
        public int DashCalls,MovingCalls;
        public bool TryDash(FateUnit foe,IReadOnlyList<FateUnit> units,Vector3 destination,Func<Vector3,Vector3?> ground)
        {
            DashCalls++;
            return AcceptDash;
        }
        public bool AttackMoving(CombatAim aim,IReadOnlyList<FateUnit> units)
        {
            MovingCalls++;
            return !RequireCast && Attack(aim,units);
        }
        public int Sprints;
        public bool TrySprint() { Sprints++; return true; }
        public List<FateUnit> Mobs=[];
        IEnumerable<FateUnit> IFateBattle.Nearby()=>Mobs;
        public const ulong Self=99;
        public IEnumerable<FateUnit> Attackers()=>Mobs.Where(m=>m.Threatens(Self));
        public bool Defend(FateUnit attacker)
        {
            if (!Attackers().Contains(attacker) || Mounted || Occupied) throw new Exception("Invalid defense");
            Hits.Add(attacker.Id);
            if (!Delegated) Actions.Add(BasicActions.For(Job).First);
            return true;
        }
        public List<ulong> Hits=[];
        public List<uint> Actions=[];
        public bool Attack(CombatAim aim,IReadOnlyList<FateUnit> units)
        {
            var foe=aim.Target;
            if (!foe.Enemy || Sync!=SyncState.Ready || Mounted) throw new Exception("Invalid target or not synced");
            Hits.Add(foe.Id);
            Actions.Add((aim.Area ? BasicActions.Area(Job) : BasicActions.For(Job)).First);
            return true;
        }
        public int Releases;
        public void Release()=>Releases++;
        public bool Mounted {get;set;}=true;
        public bool Occupied {get;set;}
        public void Dismount()=>Mounted=false;
        public UseResult Mount()=>UseResult.Wait;
        public uint? Gil=>null;
        public IReadOnlyList<Coffer> Nearby()=>[];
        public bool Interact(Coffer c)=>false;
        public List<Vector3> Path=[];
        public bool Available=>true;
        public bool Ready=>true;
        public bool MovementAllowed=>true;
        public bool Busy=>Path.Count>0;
        public int Projections;
        public float MinGroundX=float.NegativeInfinity;
        public Vector3? Project(Vector3 p) { Projections++; return p.X<MinGroundX ? null : p; }
        public void Move(List<Vector3> path)=>Path=path;
        public void Stop()=>Path.Clear();
        public List<Vector3> Waypoints()=>Path;
        public Vector3? Detour;
        public Task<List<Vector3>> Find(Vector3 from,Vector3 to,CancellationToken token)=>
            Task.FromResult<List<Vector3>>(Detour is { } d ? [d,to] : [to]);
    }

    public static void Run(Action<bool,string> check)
    {
        {
            var origin=Hunt.ReturnCenter;
            var hunt=new Hunt();
            hunt.Update(Hunt.Pyros,false,origin);
            var nin=new World {Job=30,Mounted=false,Running=true,HoldingTenChiJin=true};
            var nav=new Navigation(hunt,nin);
            var fight=new FateLoop(hunt,nav,nin,nin);
            fight.Start(origin);
            var mob=new FateUnit(90,Hunt.SouthFate,7765,origin+Vector3.UnitX*12,1);
            nin.Mobs=[mob];
            fight.Tick(origin,false,true,false,100);
            nin.Mobs=[mob with {Id=91}];
            fight.Tick(origin,false,true,false,500);
            check(nin.Hits.SequenceEqual(new ulong[]{90,91}) && !nav.Active,"TCJ retargets in place beyond melee");
            nin.Mobs=[mob with {Position=origin+Vector3.UnitX*30}];
            fight.Tick(origin,false,true,false,900);
            check(!nav.Active && nin.Hits.Count==2,"Do not run after distant enemies during TCJ");
            nin.HoldingTenChiJin=false;
            fight.Tick(origin,false,true,false,1300);
            check(nav.Fighting,"Resume normal pursuit after TCJ");
        }
        var h=new Hunt();
        var w=new World();
        var n=new Navigation(h,w);
        var loop=new FateLoop(h,n,w,w);
        var home=Hunt.ReturnCenter;
        var p=home;
        var gate=new BunnyTrigger(false);
        void Tick(long t,bool combat=false,bool busy=false,bool locked=false)
        {
            gate.Observe(h.State,t,loop.Enabled);
            n.Tick(p,locked,t);
            loop.Tick(p,locked,combat,busy,t);
        }
        var enemy=new FateUnit(1,1407,7765,p+new Vector3(12,0,0),1);
        w.Mobs=[new(2,1408,7765,p,1),new(3,0,7799,p,1),enemy with {Position=p+new Vector3(100,0,0)}];
        loop.Start(p);
        check(!loop.Enabled,"Outside Pyros");
        h.Update(795,false,p);
        p+=new Vector3(200,0,0);
        loop.Start(p);
        Tick(-300,true);
        Tick(-200,true);
        check(loop.Enabled && w.Busy && w.Path[^1]==home,"Start outside event area and route to FATE");
        p=home;
        Tick(-100);
        check(loop.Enabled && !n.Active,"Arrive at the event");
        loop.Stop();
        loop.Start(p);
        Tick(0);
        w.Running=true;
        w.Mounted=false;
        Tick(100);
        check(!n.Active && w.Hits.Count==0,"Ignore other FATE and nearby mobs");
        w.Mounted=true;
        w.Mobs.Add(enemy);
        w.Occupied=true;
        Tick(200);
        check(w.Mounted,"Respect cast");
        w.Occupied=false;
        Tick(300);
        check(!w.Mounted,"Dismount");
        Tick(2000,true);
        Tick(2100,true);
        check(w.Busy && n.Fighting && w.Path[^1]==enemy.Position,"Follow live target in combat");
        p=enemy.Position;
        Tick(2300,true);
        check(!w.Busy && w.Hits.SequenceEqual([1UL]),"In range attack");
        w.Mobs.Clear();
        w.Mobs.Add(new(4,0,7767,p,1));
        Tick(2700,true);
        check(w.Hits.SequenceEqual([1UL,4UL]),"Lobster with missing FATE field");
        w.Running=false;
        Tick(3000);
        Tick(6900);
        check(!n.Active && w.Releases==2,"Wait for reward");
        Tick(8400,true);
        Tick(8500,true);
        check(loop.Enabled && !n.Active && !w.Busy,"No buff, wait at the last combat position");
        p=home;
        Tick(9300);
        w.Running=true;
        w.Job=27;
        Tick(11000,true);
        check(w.Hits.Count==3,"Second event");
        h.Update(795,true,p);
        Tick(12000,true);
        check(gate.Pending && !gate.Enabled && !n.Active && w.Hits.Count==3,"Loop-only trigger");
        check(!gate.Tick(12200,true,true,false) && !gate.Tick(13700,false,true,false) &&
            gate.Tick(15000,false,true,false),"Wait for combat to end before treasure");
        h.Update(795,false,p);
        Tick(16000,false,true);
        check(w.Hits.Count==3,"No overlap during chest and return");
        Tick(17500);
        check(w.Hits.Count==4,"Re-arm after successful return");
        Tick(17800,false,false,true);
        check(!loop.Enabled && w.Hits.Count==4,"Stop on death");
        w.Job=19;
        loop.Start(p);
        Tick(18000);
        Tick(18200);
        loop.Stop();
        check(!n.Active && !w.Busy,"Cancel pursuit");
        p=home;
        var rabbit=new FateUnit(10,1407,7248,p+Vector3.UnitX,1,UnitKind.Rabbit);
        var ally=new FateUnit(11,0,0,p+Vector3.UnitZ*2,1,UnitKind.Player);
        var boss=new FateUnit(12,1407,7767,p+Vector3.UnitZ*15,2);
        var decoy=new FateUnit(13,1407,7248,p,1);
        w.Job=27;
        w.Mobs=[decoy,enemy,rabbit,ally,boss with {Name=7766}];
        w.Hits.Clear();
        w.Actions.Clear();
        loop.Start(p);
        w.Sync=SyncState.Outside;
        Tick(19000);
        check(w.SyncCalls==0 && w.Hits.Count==0,"Never sync outside south circle");
        w.Sync=SyncState.Required;
        w.Mounted=true;
        Tick(19050);
        check(!w.Mounted && w.SyncCalls==0,"Dismount before sync or attack checks");
        Tick(19100);
        Tick(19200);
        check(w.SyncCalls==1 && w.Hits.Count==0 && !n.Active,"Wait for sync acknowledgement");
        Tick(21600);
        Tick(24200);
        Tick(27000);
        check(w.SyncCalls==3 && w.Hits.Count==0 && loop.Enabled,"Bound retry, allow manual sync");
        w.Sync=SyncState.Ready;
        Tick(27500);
        check(w.Hits.SequenceEqual([1UL]) && w.Actions[0]==163,"Two spread enemies use single target Ruin" );
        w.Mobs=[rabbit,ally,decoy];
        Tick(28000);
        check(!n.Active && w.Hits.Count==1,"Never attack rabbit during wave gap");
        rabbit=rabbit with {Position=p+Vector3.UnitX*8};
        w.Mobs=[rabbit,ally];
        Tick(28400);
        Tick(28600);
        check(w.Busy && FateMotion.BehindGuide(p,rabbit,w.Path[^1]) && w.Path[^1]!=rabbit.Position && w.Hits.Count==1,"Follow moving rabbit while waiting");
        check(w.Sprints==1,"Sprint at eight yalms without waiting for 18");
        w.Mobs=[rabbit,ally with {TargetId=boss.Id},boss,enemy];
        Tick(29000);
        check(n.Active && w.Hits.Last()==1 && w.Actions.Last()==163,"Keep moving while requesting the nearest reachable enemy");
        var assist=FateTarget.Choose(w.Mobs,p,3);
        check(assist.Enemy==boss && assist.Guide.Id==ally.Id,"Still assist when no enemy is reachable");
        w.Mobs=[rabbit with {TargetId=enemy.Id},boss,enemy,enemy with { Id=21,Position=enemy.Position+Vector3.UnitZ },
            enemy with { Id=22,Position=enemy.Position-Vector3.UnitZ }];
        Tick(29500);
        check(w.Hits.Last()==1 && w.Actions.Last()==16511,"Assist rabbit, swap back to area skill");
        w.Mobs=[rabbit with {TargetId=10},ally with {TargetId=10},decoy,boss with {Fate=1408}];
        Tick(30000);
        check(w.Hits.Count==3,"Reject allied, unknown and other FATE targets");
        w.Sync=SyncState.Required;
        Tick(31000);
        check(w.SyncCalls==4 && !n.Active,"Re-sync after leaving and re-entering");
        loop.Stop();
        Tick(34000);
        check(w.SyncCalls==4 && !w.Busy,"Stop cancels sync retries and following");
        w.Sync=SyncState.Ready;
        w.Job=31;
        loop=new FateLoop(h,n,w,w);
        w.Sprints=0;
        w.Mobs=[rabbit with {Position=p+Vector3.UnitX*3.99f}];
        loop.Start(p);
        Tick(35000);
        Tick(35100);
        check(!n.Active && !w.Busy && w.Sprints==0,"No pursuit or sprint below four yalms");
        w.Mobs=[rabbit with {Position=p+Vector3.UnitX*25}];
        w.Delegated=true;
        Tick(36500);
        Tick(36700);
        check(w.Sprints==1 && w.Busy,"BossMod and external rotations sprint on rabbit pursuit");
        Tick(36800);
        check(w.Sprints==1,"Delegated pursuit respects Sprint cooldown");
        loop.Stop();
        loop=new FateLoop(h,n,w,w);
        loop.Start(p);
        w.Sprints=0;
        w.Delegated=false;
        w.Occupied=true;
        Tick(36900);
        check(w.Sprints==0,"No sprint while casting");
        loop.Stop();
        w.Mobs=[rabbit with {Position=p+Vector3.UnitX*4}];
        loop.Start(p);
        w.Occupied=false;
        Tick(37000);
        Tick(37300);
        check(w.Sprints==1 && w.Busy,"Start pursuit and sprint at exactly four yalms");
        Tick(39000);
        check(w.Sprints==1,"Respect Sprint cooldown while following");
        w.Mobs=[rabbit with {Position=p+Vector3.UnitX*3.9f}];
        Tick(39500);
        check(!w.Busy && !n.Active,"Stop following when the gap closes below four yalms");
        loop.Stop();
        loop.Start(p);
        w.Mobs=[ally with {Position=p+Vector3.UnitX*24}];
        Tick(101000);
        Tick(101100);
        check(w.Sprints==1,"A distant player alone never triggers Sprint");
        var first=enemy with {Position=p+Vector3.UnitX*8,Name=7767};
        var second=first with {Id=32,Name=7765,Position=first.Position+Vector3.UnitZ*3};
        var third=first with {Id=33,Name=7766,Position=first.Position-Vector3.UnitZ*3};
        w.Mobs=[first,second,third,third,decoy];
        Tick(102000);
        check(w.Actions.Last()==2870 && loop.Status.Contains("3 只"),"Three unique hits use Spread Shot even with lobster");
        w.Mobs=[first,second,second,decoy];
        Tick(102500);
        check(w.Actions.Last()==2866,"Third disappeared, duplicate does not count");
        w.Mobs=[first,second,third with {Position=p-Vector3.UnitX*3}];
        Tick(103000);
        check(w.Actions.Last()==2866,"Three enemies out of shape still use single target");
        loop.Stop();
        var close=enemy with {Position=p+Vector3.UnitX};
        var plan=FateTarget.Choose([close,ally with {TargetId=12},boss],p);
        check(plan.Enemy==close && plan.Guide.Id==0,"Nearest direct enemy wins");
        plan=FateTarget.Choose([rabbit with {TargetId=1},enemy],p);
        check(plan.Approach(p)==FateMotion.Behind(p,rabbit) && plan.Approach(rabbit.Position)==enemy.Position,"Follow ally then close range");
        check(!decoy.Enemy && !(decoy with {Name=99999}).Enemy && !(boss with {Fate=1408}).Enemy,"Fate ID alone never authorizes attack");
        check((boss with {Name=7817}).Lobster && !(boss with {Name=7817,Fate=0}).Enemy,"Same-name non-event lobster excluded");
        check(BasicActions.Centered(7381) && !BasicActions.Centered(16511) && BasicActions.Range(24,false)==8,"Self-centered area targeting");
        foreach(uint job in new uint[]{19,20,21,22,23,24,25,27,28,30,31,32,33,34,35,36,37,38,39,40,41,42})
            check(BasicActions.Area(job).First!=0 && BasicActions.Area(job).First!=BasicActions.For(job).First,"Distinct area skill "+job);
        var mch=BasicActions.For(31);
        check(mch.Next(7411,7411,7412)==2868 && mch.Next(7412,7411,7412)==2873 &&
            mch.Next(0,7411,7412)==2866,"Upgraded combos");
        check(BasicActions.For(16).First==0,"Noncombat class");
        MovingMachinist(check);
        FinishMachinistRoute(check);
        Retarget(check);
        Boundary(check);
        MobileChecks.Run(check);
        Arrivals(check);
        FreeRoam(check);
        Console.WriteLine("FATE: sync, ally assist, rabbit exclusion, area/single switch, direct retarget, pursuit, arrival mount choice, free movement while waiting and repeat passed.");
    }

    private static void MovingMachinist(Action<bool,string> check)
    {
        foreach (var follow in new[]{false,true})
        foreach (var spread in new[]{false,true})
        {
            var h=new Hunt();
            var start=Hunt.SouthSpawn;
            h.Update(Hunt.Pyros,false,start);
            var enemy=new FateUnit(1,1407,7765,start+Vector3.UnitX*32,1);
            var rabbit=new FateUnit(2,1407,7248,start+Vector3.UnitX*30,1,UnitKind.Rabbit);
            var w=new World {Job=31,Running=true,Mounted=false,MinGroundX=start.X+28};
            var n=new Navigation(h,w);
            var loop=new FateLoop(h,n,w,w,spread:()=>spread);
            void Tick(long now,float x)
            {
                var p=start+Vector3.UnitX*x;
                n.Tick(p,false,now);
                loop.Tick(p,false,true,false,now);
            }
            w.Mobs=follow ? [rabbit] : [enemy];
            loop.Start(start);
            Tick(100,0);
            Tick(200,0);
            var route=w.Path;
            check(n.IsMoving && w.Busy && w.Hits.Count==0,"Start pursuit before shooting");
            if (follow) w.Mobs.Add(enemy);
            else Tick(400,5.9f);
            check(w.Hits.Count==0,"No shot beyond the hitbox boundary");
            Tick(600,6);
            check(n.IsMoving && w.Busy && w.Hits.SequenceEqual([1UL]) && w.Actions[0]==2866,
                "Shoot at 25 plus radius without waiting for the destination");
            Tick(700,7);
            check(w.Hits.Count==1 && n.IsMoving,"Moving shots respect the action throttle");
            var second=enemy with {Id=3, Position=enemy.Position+Vector3.UnitZ};
            var third=enemy with {Id=4, Position=enemy.Position-Vector3.UnitZ};
            w.Mobs.AddRange([second,third]);
            Tick(1000,12);
            check(w.Actions.Last()==2866 && w.Hits.Count==2,"Distant group outside the cone");
            Tick(1400,21);
            check(w.Actions.Last()==2870 && w.Hits.Count==3 && n.IsMoving,"Recount cone from current position");
            w.Mobs.Remove(third);
            Tick(1700,22);
            check(w.Actions.Last()==2866 && w.Hits.Count==4 && w.Busy && w.Path==route,
                "Single target again without cancelling or replacing the path");
            w.Occupied=true;
            Tick(2000,23);
            check(w.Hits.Count==4,"Do not attack when occupied");
            w.Occupied=false;
            w.Mobs.Remove(enemy);
            Tick(2300,24);
            check(w.Hits.Count==5 && w.Hits.Last()==second.Id && n.IsMoving && w.Path==route,
                "Retarget immediately while finishing the original route");
            w.Sync=SyncState.Required;
            Tick(2600,25);
            check(w.Hits.Count==5 && !n.Active && w.SyncCalls==1,"No firing while unsynced");
            loop.Stop();
        }

        foreach (var (job,delegated) in new[]{(27u,false),(31u,true),(31u,false)})
        {
            var h=new Hunt();
            var p=Hunt.SouthSpawn;
            h.Update(Hunt.Pyros,false,p);
            var w=new World {Job=job,Running=true,Mounted=false,Delegated=delegated};
            w.Mobs=[new(1,1407,7765,p+Vector3.UnitX*32,1)];
            var n=new Navigation(h,w);
            var loop=new FateLoop(h,n,w,w,spread:()=>true);
            loop.Start(p);
            loop.Tick(p,false,false,false,100);
            n.Tick(p,false,200);
            var destination=w.Path[^1];
            // Stay inside weapon range but clear of any randomly chosen firing position.
            p+=Vector3.UnitX*12+Vector3.UnitZ*(destination.Z>=p.Z ? -10 : 10);
            n.Tick(p,false,800);
            loop.Tick(p,false,true,false,800);
            check(n.IsMoving && w.Hits.Count==(!delegated ? 1 : 0),
                $"Built-in jobs fire en route {job}/{delegated}");
            p=destination;
            n.Tick(p,false,900);
            loop.Tick(p,false,true,false,900);
            check(!n.Active && w.Hits.Count==1,"Arrival shares the same cooldown as movement");
            loop.Stop();
        }
        Console.WriteLine("Machinist: moving shots, pursuit, AoE, range, retargeting and mode isolation passed.");
    }

    private static void FinishMachinistRoute(Action<bool,string> check)
    {
        foreach (bool following in new[]{false,true})
        {
            var start=Hunt.SouthSpawn;
            var p=start;
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var enemy=new FateUnit(1,1407,7765,start+Vector3.UnitX*32,1);
            var rabbit=new FateUnit(2,1407,7248,start+Vector3.UnitX*34,1,UnitKind.Rabbit);
            var w=new World {Job=31,Running=true,Mounted=false};
            var n=new Navigation(h,w);
            var loop=new FateLoop(h,n,w,w);
            w.Mobs=following ? [rabbit] : [enemy];
            loop.Start(p);
            loop.Tick(p,false,false,false,0);
            var destination=n.Target!.Value.World;
            n.Tick(p,false,100);
            var original=w.Path;
            var firstShot=-1;
            for (int step=1;step<=40;step++)
            {
                if (!w.Busy) break;
                // Only simulate a step if the original path is still being followed.
                p+=Vector3.Normalize(w.Path[^1]-p);
                if (step==4 && following) w.Mobs.Add(enemy);
                if (step==10) w.Mobs.Clear();
                if (step==13) w.Mobs.Add(enemy with { Id=3, Position=start+Vector3.UnitX*49 });
                if (step==17) w.Mobs.Add(enemy with { Id=4, Position=start+Vector3.UnitX*25 });
                var before=w.Hits.Count;
                n.Tick(p,false,100+step*200);
                loop.Tick(p,false,true,false,100+step*200);
                if (w.Hits.Count!=before && firstShot<0) firstShot=step;
                if (step>=10 && step<17) check(before==w.Hits.Count,"Hold fire through missing or unreachable targets");
                if (step==17) check(w.Hits.Last()==4,"Shoot a different reachable target without stopping");
                if (Navigation.Arrived(p,destination)) break;
                check(n.IsMoving && w.Busy && w.Path==original && n.Target?.World==destination,
                    $"Keep original route: following={following}, step={step}, nav={n.Status}, loop={loop.Status}");
            }
            check(firstShot==6 && w.Hits.Count>5 && Navigation.Arrived(p,destination) && !n.Active && !w.Busy,
                "Begin firing at 25 plus hitbox, walk the entire leg and stop at the intended destination");
            loop.Stop();
        }

        var origin=Hunt.SouthSpawn;
        var hunt=new Hunt();
        hunt.Update(Hunt.Pyros,false,origin);
        var world=new World {Job=31,Running=true,Mounted=false};
        var nav=new Navigation(hunt,world);
        var cycle=new FateLoop(hunt,nav,world,world);
        var distant=new FateUnit(5,1407,7765,origin+Vector3.UnitX*35,1);
        world.Mobs=[distant];
        cycle.Start(origin);
        cycle.Tick(origin,false,true,false,0);
        world.Mobs=[distant with {Id=6,Position=origin+Vector3.UnitX*15}];
        cycle.Tick(origin,false,true,false,80);
        nav.Tick(origin,false,160);
        check(world.Hits.SequenceEqual([6UL]) && nav.IsMoving && world.Path[^1]==distant.Position,
            "Retarget while planning without cancelling the route");
        world.Running=false;
        cycle.Tick(origin,false,false,false,240);
        check(!nav.Active && !world.Busy && cycle.Enabled,"FATE end still cancels a committed route");
        cycle.Stop();
    }

    private static void Boundary(Action<bool,string> check)
    {
        static Vector3 P(float r)=>Hunt.SouthSpawn+Vector3.UnitX*r;
        var crab=new FateUnit(2,1407,7765,P(79.9f),1);
        var rabbit=new FateUnit(3,1407,7248,P(79.9f),1,UnitKind.Rabbit);
        foreach (var spread in new[]{true,false})
        {
            var hunt=new Hunt();
            hunt.Update(Hunt.Pyros,false,P(60));
            var w=new World {Running=true,Mounted=false,Mobs=[crab],MinGroundX=float.PositiveInfinity};
            var nav=new Navigation(hunt,w);
            var loop=new FateLoop(hunt,nav,w,w,spread:()=>spread);
            loop.Start(P(60));
            loop.Tick(P(60),false,true,false,0);
            nav.Tick(P(60),false,100);
            var end=w.Path.Last();
            check(FateBoundary.Radius(end)<78 && Vector3.Distance(end,crab.Position)<=4,
                "Melee approaches edge from inside even if projection fails");
            nav.Tick(end,false,400);
            loop.Tick(end,false,true,false,410);
            check(w.Hits.Count==1,"Melee attacks from inner edge");
            w.Mobs=[rabbit];
            loop.Tick(P(60),false,true,false,2000);
            nav.Tick(P(60),false,2100);
            check(w.Busy && FateBoundary.Radius(w.Path.Last())<=75,"Follow stays inside normal radius");
            loop.Tick(P(78.4f),false,true,false,2200);
            check(nav.Fighting && nav.Target?.World==Hunt.SouthSpawn && !w.Busy,"Warning cancels old route");
            w.Sync=SyncState.Outside;
            nav.Tick(P(81),false,2300);
            loop.Tick(P(81),false,true,false,2400);
            check(loop.Enabled && w.Busy && w.SyncCalls==0,"No sync until inside");
            w.Sync=SyncState.Required;
            w.Mobs=[crab];
            loop.Tick(P(74),false,true,false,2700);
            check(!nav.Active && !w.Busy && w.SyncCalls==1,"Return cancels recovery and requests sync");
            w.Sync=SyncState.Ready;
            w.Job=31;
            loop.Tick(P(74),false,true,false,3000);
            check(w.Hits.Count==2 && loop.Enabled,"MCH fires after resync");
            loop.Tick(P(81),false,true,false,3300);
            check(nav.Fighting && loop.Enabled,"Unexpected excursion recovers without an active chase");
            loop.Stop();
            check(!nav.Active && !loop.Enabled,"Manual stop cancels recovery");
            w.Detour=P(79);
            nav.Engage(P(70),P(60),4000);
            nav.Tick(P(60),false,4100);
            check(!w.Busy && !nav.Active && nav.BoundaryBlocked,"Reject unsafe intermediate waypoint");
            w.Job=19;
            loop.Start(P(60));
            for (long t=5000;t<=20000;t+=1500)
            {
                loop.Tick(P(60),false,true,false,t);
                nav.Tick(P(60),false,t+100);
            }
            check(loop.Enabled && !w.Busy,"Blocked routes never drive out or disable combat");
            w.Detour=null;
            loop.Tick(P(60),false,true,false,24000);
            nav.Tick(P(60),false,24100);
            check(w.Busy && FateBoundary.Inside(w.Path.Last(),78),"Safe path resumes after blocked detour");
            loop.Stop();
        }
        check(FateBoundary.SafePath(P(82),[P(82),P(79),P(72)]) &&
            !FateBoundary.SafePath(P(82),[P(83),P(72)]),"Outside route must head inward");
    }

    private static void Retarget(Action<bool,string> check)
    {
        // A second-wave crab was inside the event cylinder but beyond the old 65y filter.
        {
            var player=new Vector3(163,710,207);
            var crab=new FateUnit(0x400012EF,1407,7765,new(176.86f,713.92f,197.06f),2);
            var first=crab with {Id=50,Position=player+Vector3.UnitX};
            var rabbit=new FateUnit(53,1407,7248,player,1,UnitKind.Rabbit,crab.Id);
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,player);
            var w=new World {Job=31,Running=true,Mounted=false,Mobs=[first]};
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w,spread:()=>true);
            loop.Start(player);
            loop.Tick(player,false,true,false,100);
            w.Mobs=[rabbit,crab];
            loop.Tick(player,false,true,false,400);
            check(w.Hits.SequenceEqual([first.Id,crab.Id]) && !nav.Active,
                "MCH switches to in-range second-wave crab beyond 65y after kill");
            check((crab with {Position=Hunt.SouthSpawn+new Vector3(80,6,0)}).Enemy &&
                !(crab with {Position=Hunt.SouthSpawn+new Vector3(80.1f,0,0)}).Enemy &&
                !(crab with {Position=Hunt.SouthSpawn+new Vector3(0,31,0)}).Enemy &&
                !(crab with {Fate=1408}).Enemy && !(crab with {Name=7799}).Enemy,
                "Event boundary honors height, FATE and enemy whitelist");
        }
        var p=Hunt.ReturnCenter;
        foreach (var job in new uint[]{19,31,27})
        foreach (var delegated in new[]{false,true})
        {
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var w=new World {Job=job,Delegated=delegated,Running=true,Mounted=false};
            var n=new Navigation(h,w);
            var loop=new FateLoop(h,n,w,w,spread:()=>true);
            var first=new FateUnit(50,1407,7765,p+Vector3.UnitX,1);
            var reach=BasicActions.Range(job,true);
            var last=first with { Id=51, Position=p+Vector3.UnitZ*(reach+1) };
            var farther=first with { Id=52, Position=p+Vector3.UnitX*32 };
            var rabbit=new FateUnit(53,1407,7248,p,1,UnitKind.Rabbit,farther.Id);
            w.Mobs=[first,last];
            loop.Start(p);
            loop.Tick(p,false,true,false,100);
            w.Mobs=[rabbit,farther,last,first with {Id=54,Fate=1408}];
            loop.Tick(p,false,true,false,400);
            w.Mobs=[rabbit,last];
            loop.Tick(p,false,true,false,700);
            check(w.Hits.SequenceEqual([50UL,51UL,51UL]) && !n.Active && w.Projections==0,
                $"Kill then shoot at hitbox boundary without sampling a new position {job}/{delegated}");
            w.Mobs=[farther];
            loop.Tick(p,false,true,false,1000);
            n.Tick(p,false,1100);
            check(n.Fighting && w.Busy && w.Projections>0,"Still approach unreachable enemies");
            w.Mobs=[last];
            loop.Tick(p,false,true,false,1400);
            bool keepRoute=!delegated;
            check(n.Active==keepRoute && w.Busy==keepRoute && w.Hits.Count==4 && w.Hits[^1]==last.Id,
                "All modes retarget, only built-in jobs keep the firing position");
            loop.Stop();
            check(!n.Active && !w.Busy,"Stop overrides the planned firing position");
        }
    }

    private static void FreeRoam(Action<bool,string> check)
    {
        foreach (var scatter in new[] {false,true})
        {
            var h=new Hunt();
            var p=Hunt.SouthSpawn-Vector3.UnitX*75;
            h.Update(Hunt.Pyros,false,p);
            var w=new World {Mounted=false};
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w,scatter:()=>scatter);
            loop.Start(p);
            void Tick(long now)
            {
                nav.Tick(p,false,now);
                loop.Tick(p,false,false,false,now);
            }
            Tick(100);
            check(loop.Enabled && !nav.Active && w.Projections==0,"Start inside FATE away from home");
            for (int i=0;i<360;i++)
            {
                float a=i*MathF.PI/180;
                p=Hunt.SouthSpawn+new Vector3(MathF.Cos(a)*79.95f,6,MathF.Sin(a)*79.95f);
                Tick(200+i*200);
                check(loop.Enabled && !nav.Active && !w.Busy,"Free movement around sloping FATE boundary");
            }
            p=Hunt.SouthSpawn+new Vector3(0,5,-80);
            Tick(73000);
            check(loop.Enabled && !nav.Active && w.Projections==0,"Boundary is included, no idle scatter");
            w.Running=true;
            w.Mobs=[new(1,1407,7765,Hunt.SouthSpawn,1)];
            Tick(74000);
            check(nav.Fighting,"Next FATE engages from a freely chosen position");
            w.Running=false;
            Tick(74500);
            Tick(81000);
            check(loop.Enabled && !nav.Active && !w.Busy,"End pursuit without re-centering after no reward");
            p=Hunt.SouthSpawn+Vector3.UnitX*80.1f;
            Tick(82000);
            check(!loop.Enabled && !nav.Active,"Leaving the waiting area still stops the loop");
        }
    }

    private static void Arrivals(Action<bool,string> check)
    {
        foreach (bool dismount in new[]{false,true})
        {
            int rolls=0;
            var h=new Hunt();
            var p=Hunt.ReturnCenter+Vector3.UnitX*150;
            h.Update(Hunt.Pyros,false,p);
            var w=new World();
            var n=new Navigation(h,w);
            var loop=new FateLoop(h,n,w,w,dismountAtHome:()=>{rolls++; return dismount;});
            loop.Start(p);
            loop.Tick(p,false,false,false,100);
            n.Tick(p,false,200);
            check(w.Busy && rolls==0 && w.Mounted,"Do not roll before arrival");
            p=n.Home;
            n.Tick(p,false,300);
            for (int t=300;t<5000;t+=200) loop.Tick(p,false,false,false,t);
            check(rolls==1 && w.Mounted!=dismount,"One decision for the entire wait");
            p=Hunt.SouthSpawn-Vector3.UnitX*48;
            loop.Tick(p,false,false,false,5000);
            check(!n.Active && loop.Enabled && rolls==1,"Manual movement after arrival does not restart return");
            w.Running=true;
            loop.Tick(p,false,false,false,5100);
            check(!w.Mounted && rolls==1,"FATE always dismounts even after choosing to remain mounted");
            loop.Stop();
        }
    }
}
