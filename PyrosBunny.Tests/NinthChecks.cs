using PyrosBunny.Core;
using System.Numerics;

internal static class NinthChecks
{
    sealed class Fake(string scenario) : INavmesh
    {
        public bool Available=>true;
        public bool Ready=>true;
        public bool Busy=>Path.Count>0;
        public bool MovementAllowed=>true;
        public List<Vector3> Path=[];
        public int Requests, LandingChecks;
        public List<Vector3> Destinations=[];
        public void Stop()=>Path.Clear();
        public void Move(List<Vector3> p)=>Path=p;
        public List<Vector3> Waypoints()=>Path;
        public Vector3? Project(Vector3 p)
        {
            if (p==Navigation.Landing) return Navigation.Takeoff;
            return scenario=="badMesh" ? p+new Vector3(0,9,0) : p;
        }
        public Vector3? ProjectLanding(Vector3 p)
        {
            LandingChecks++;
            if (p!=Navigation.Landing) throw new Exception("Only #09 permits disconnected landing");
            return scenario switch
            {
                "missingLanding"=>null, "wrongFloor"=>p-Vector3.UnitY*3,
                "invalidLanding"=>new(float.NaN,0,0), _=>p
            };
        }
        public Task<List<Vector3>> Find(Vector3 from,Vector3 to,CancellationToken token)
        {
            Requests++;
            Destinations.Add(to);
            if (Requests==1 && scenario=="empty") return Task.FromResult(new List<Vector3>());
            if (scenario=="eight" && Requests==1)
                return Task.FromResult(new List<Vector3>{new(-150.25f,760.75f,455.75f)});
            if (Requests==1 && scenario=="partial")
                return Task.FromResult(new List<Vector3>{new(-106.5f,759.75f,681.25f)});
            return Task.FromResult(new List<Vector3>{to});
        }
    }

    public static void Run(Action<bool,string> check)
    {
        foreach (var scenario in new[]{"direct","partial","empty","combat","cancel","badMesh","miss","coffer","discovery","takeover","eight","18jump","18miss","18stop","onTop","under","drift","repeatDrift","shortStop","missingLanding","wrongFloor","invalidLanding"})
        {
            var p=new Vector3(144.442f,719.023f,444.717f);
            var target=Location.Load()[scenario=="eight"?7:scenario.StartsWith("18")?17:8];
            if(scenario=="under") p=Navigation.Takeoff;
            if(scenario=="onTop") p=Navigation.Landing+Vector3.UnitX;
            var h=new Hunt();
            h.Update(795,true,p);
            h.Observe(new(target.World+new Vector3(0,0,30),new(Bearing.N,RangeBand.Near),0));
            var mesh=new Fake(scenario);
            int jumps=0;
            var nav=new Navigation(h,mesh,()=>{ jumps++; return true; });
            if (scenario=="coffer")
            {
                h.Update(795,false,p);
                p=Navigation.Lip;
                nav.ApproachChest(target.World,p,0);
            }
            else nav.Start(target,p,0);
            int checks=0;
            bool crossing=false;
            int takeoffs=0;
            for(int t=100;t<20000 && nav.Active;t+=100)
            {
                if (crossing && scenario is "cancel" or "18stop") {nav.Stop();break;}
                if (crossing && scenario=="takeover") mesh.Path=[Hunt.SouthSpawn];
                nav.Tick(p,crossing && scenario=="combat",t);
                if (nav.CheckAtLip)
                {
                    checks++;
                    if(scenario=="discovery") {nav.Stop();break;}
                }
                if(!mesh.Busy || !nav.Active) continue;
                var end=mesh.Path[^1];
                if(end==Navigation.Landing || end==Navigation.Top18)
                {
                    crossing=true;
                    if(jumps==0 || scenario is "miss" or "18miss") continue;
                }
                p=end;
                if(end==Navigation.Takeoff)
                {
                    takeoffs++;
                    if(scenario=="shortStop") p+=new Vector3(1,0,1);
                    if(scenario=="drift" && takeoffs==1 || scenario=="repeatDrift") p+=Vector3.UnitX*2;
                }
                mesh.Stop();
            }
            check(!nav.Active,"Bounded #09 route "+scenario);
            if(scenario.StartsWith("18")) check(mesh.LandingChecks==0,"#18 does not use #09 projection");
            if(scenario=="takeover") check(mesh.Busy && mesh.Path[^1]==Hunt.SouthSpawn,"Respect route takeover");
            else check(!mesh.Busy,"No leftover movement "+scenario);
            if(scenario is "partial" or "coffer" or "shortStop")
                check(jumps==1 && Navigation.Arrived(p,target.World) && (scenario=="coffer" || checks is >0 and <=5),"Reach #09 "+scenario);
            else if(scenario=="eight") check(jumps==0 && Navigation.AtEightBase(p,target.World),"#08 ground approach");
            else if(scenario=="direct") check(jumps==1 && mesh.LandingChecks==1 &&
                mesh.Destinations.Take(2).SequenceEqual([Navigation.Lip,Navigation.Takeoff]) &&
                Navigation.Arrived(p,target.World),"Ignore apparent shortcut from below #09");
            else if(scenario=="under") check(jumps==1 && mesh.LandingChecks==1 && Navigation.Arrived(p,target.World),
                "Resume directly from east takeoff with disconnected upper floor");
            else if(scenario=="onTop") check(jumps==0 && mesh.Destinations.SequenceEqual([target.World]) &&
                Navigation.Arrived(p,target.World),"Do not route back down when already on shelf");
            else if(scenario=="drift") check(takeoffs==2 && jumps==1 && Navigation.Arrived(p,target.World),"Realign once before jumping");
            else if(scenario=="repeatDrift") check(takeoffs==2 && jumps==0 && nav.Status.Contains("偏离"),"No endless realignment");
            else if(scenario is "missingLanding" or "wrongFloor" or "invalidLanding")
                check(jumps==0 && mesh.LandingChecks==1 && nav.Status.Contains("台面落点"),"Reject invalid #09 upper mesh: "+scenario);
            else if(scenario=="18jump") check(jumps==1 && Navigation.Arrived(p,target.World),"#18 jump despite apparent direct path");
            else if(scenario is "miss" or "18miss") check(jumps==1 && nav.Status.Contains("手动"),"No jump loop");
            else check(jumps==0,"Do not jump "+scenario);
        }
    }
}
