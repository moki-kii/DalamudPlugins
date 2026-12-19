using System.Numerics;
using PyrosBunny.Core;

internal static partial class DualChecks
{
    private sealed class PlateauMesh(Func<Vector3,Vector3,List<Vector3>> find) : INavmesh
    {
        public bool Available=>true;
        public bool Ready=>true;
        public bool Busy=>Path.Count!=0;
        public bool MovementAllowed=>true;
        public List<Vector3> Path=[];
        public Vector3? Project(Vector3 p)=>p;
        public void Stop()=>Path.Clear();
        public void Move(List<Vector3> path)=>Path=path;
        public List<Vector3> Waypoints()=>Path;
        public Task<List<Vector3>> Find(Vector3 a,Vector3 b,CancellationToken token)=>Task.FromResult(find(a,b));
    }

    internal static void CheckPlateau(Action<bool,string> check,Func<Vector3,Vector3,List<Vector3>>? cached=null)
    {
        foreach(var scenario in new[]{"drop","observatory","combat","lateCombat","partial","cancel","stalled"})
        {
            var p=scenario=="observatory" ? new Vector3(-38.89164f,769.8203f,504.8099f) : new Vector3(-105,767.2157f,495);
            var h=new Hunt();h.Select(true);h.Update(795,false,p);
            var world=new FateChecks.World{Mounted=true};
            var gate=new MockGate();
            var mesh=new PlateauMesh((a,b)=>{
                if (scenario=="partial" && a==ShardWarper.Foot) return [a];
                if (cached!=null) return cached(a,b);
                if (b==NorthRoutePlan.Observatory && scenario!="observatory") return [new(-65,765,685),b];
                return [b];
            });
            int jumps=0;
            var nav=new Navigation(h,mesh,()=>{jumps++;return true;});
            var loop=new FateLoop(h,nav,world,world){Gate=gate,UseWarp=()=>true,WarpMesh=mesh};
            var rim=false;var dropped=false;var held=false;
            loop.Start(p);
            for (long t=100;t<24000 && loop.Enabled;t+=100)
            {
                bool combat=rim && scenario=="combat" && !held || dropped && scenario=="lateCombat" && !held;
                nav.Tick(p,false,t,combat);
                loop.Tick(p,false,combat,false,t);
                if (combat) held=true;
                if (gate.Log.Any(x=>x.Action=="select")) break;
                if (!mesh.Busy) continue;
                var end=mesh.Path[^1];
                if (Navigation.Arrived(end,ShardWarper.Rim))
                {
                    rim=true;
                    if (scenario=="cancel") {loop.Stop();break;}
                }
                if (Navigation.Arrived(end,ShardWarper.Foot))
                {
                    check(rim && scenario is "drop" or "stalled" or "lateCombat","Drop limited to checked rim");
                    dropped=true;
                    if (scenario=="stalled" || jumps==0) continue;
                }
                p=end;mesh.Stop();
            }
            if (scenario=="cancel")
                check(rim && !loop.Enabled && !nav.Active && !mesh.Busy && jumps==0,"Cancel rim approach");
            else
            {
                var camp=scenario=="drop";
                check(gate.Log.Contains(("open",camp ? PyrosShard.Camp : PyrosShard.Observatory)) &&
                    gate.Log.Contains(("select",PyrosShard.Central)) && dropped==(camp || scenario is "stalled" or "lateCombat") &&
                    jumps==(dropped && scenario!="lateCombat" ? 1 : 0),$"Plateau {scenario} rim={rim} jump={jumps} pos={p} {loop.Status}");
            }
        }
        Console.WriteLine($"Plateau ({(cached==null?"mock":"z3fc")}): X19.4 Y31.4 via X19.3 Y28.6, S10 observatory, combat before/at takeoff, partial, cancel, stall passed.");
    }
}
