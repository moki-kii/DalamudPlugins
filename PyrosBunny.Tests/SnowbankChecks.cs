using System.Numerics;
using PyrosBunny.Core;

internal static class SnowbankChecks
{
    private sealed class Mesh : INavmesh
    {
        public bool Available=>true;
        public bool Ready=>true;
        public bool MovementAllowed=>true;
        public List<Vector3> Path=[];
        public List<Vector3> Moves=[];
        public bool Busy=>Path.Count>0;
        public bool Short, CutCorner;
        public int Stops;
        public List<Vector3> Waypoints()=>Path;
        public void Stop(){ Stops++; Path.Clear(); }
        public void Move(List<Vector3> path){ Moves.Add(path[^1]); Path=path; }
        public Vector3? Project(Vector3 p)=>p;
        public Task<List<Vector3>> Find(Vector3 from,Vector3 to,CancellationToken token)
        {
            if(Short && to==Navigation.SnowWest) return Task.FromResult(new List<Vector3>{from});
            if(CutCorner && to==Hunt.ReturnCenter && from.Z>300)
                return Task.FromResult(new List<Vector3>{new(-22,683,301),new(-24,683,253),to});
            return Task.FromResult(new List<Vector3>{to});
        }
    }

    public static void Run(Action<bool,string> check)
    {
        var rock=new Vector3(-25,682.7f,275);
        check(Navigation.CrossesSnow(new(-22,683,300),[new(-22,683,250)]),"Long segment crosses lip");
        check(!Navigation.CrossesSnow(new(-22,720,300),[new(-22,720,250)]),"Different elevation");
        check(!Navigation.CrossesSnow(Navigation.SnowWest,[Navigation.SnowNorth,Hunt.ReturnCenter]),"Bypass stays clear");
        foreach(var scenario in new[]{"cut","stuck","drift","short","takeover","cancel","combat","clear","shop"})
        {
            var h=new Hunt();
            var p=scenario is "stuck" or "shop" ? rock : Location.Load()[10].World;
            h.Update(Hunt.Pyros,false,p);
            var mesh=new Mesh { Short=scenario=="short", CutCorner=scenario is not ("drift" or "clear") };
            var nav=new Navigation(h,mesh);
            var home=nav.Home;
            if(scenario=="shop")nav.ToRepair(p,0);
            else nav.ReturnHome(p,0);
            for(int t=100;t<15000 && nav.Active;t+=100)
            {
                if(scenario=="cancel" && mesh.Busy) {nav.Stop();break;}
                if(scenario=="takeover" && mesh.Busy) mesh.Path=[RepairTrip.Shop];
                nav.Tick(p,scenario=="combat" && mesh.Busy,t);
                if(!mesh.Busy || !nav.Active)continue;
                if(scenario=="drift" && mesh.Moves.Count==1){p=rock;continue;}
                if(scenario is "combat" or "cancel" or "takeover") continue;
                p=mesh.Path[^1];
                mesh.Path.Clear();
            }
            check(!nav.Active,"Stop or arrive "+scenario);
            switch(scenario)
            {
                case "takeover":
                    check(mesh.Stops==0 && mesh.Path.SequenceEqual([RepairTrip.Shop]),"Leave foreign movement alone");
                    break;
                case "cancel":case "combat":
                    check(!mesh.Busy && mesh.Moves.Count==1 && mesh.Stops==1,"Interrupt on west leg "+scenario);
                    break;
                case "short":
                    check(!mesh.Busy && mesh.Moves.Count==0,"Do not accept partial bypass");
                    break;
                case "clear":case "shop":
                    check(mesh.Moves.Count==1 && p==(scenario=="shop"?RepairTrip.Shop:home),"Other routes unchanged "+scenario);
                    break;
                default:
                    check(!mesh.Busy && p==home && mesh.Moves.TakeLast(3).SequenceEqual(
                        [Navigation.SnowWest,Navigation.SnowNorth,home]),"Bypass and restore original destination "+scenario);
                    break;
            }
        }
        Console.WriteLine("Snowbank X21.0 Y27.0: route interception, local recovery and stop checks passed.");
    }
}
