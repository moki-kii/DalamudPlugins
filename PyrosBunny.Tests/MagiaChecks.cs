using System.Numerics;
using PyrosBunny.Core;

internal static class MagiaChecks
{
    private sealed class Gate : IWestGate
    {
        public string Issue=>"";
        public bool Open(PyrosShard shard)=>shard==PyrosShard.Central;
        public bool Select(PyrosShard destination)=>destination==PyrosShard.Camp;
        public bool Confirm(PyrosShard destination)=>destination==PyrosShard.Camp;
    }
    private sealed class Board : IMagia
    {
        public MagiaState State=new(5,0,0,0,0,0,2);
        public bool Match;
        public int Attacks,Spins,Opens,Closes;
        public MagiaState? Read()=>State;
        public bool Attack(bool north){ if (Match) Attacks++; return Match; }
        public bool Left;
        public void Spin(bool left){ Left=left; Spins++; }
        public bool Open(){Opens++; return true;}
        public void Close()=>Closes++;
        public void Report(string message){}
    }
    public static void Run(Action<bool,string> check)
    {
        foreach(var north in new[]{false,true})
        {
            var h=new Hunt();h.Select(north);h.Update(795,false,h.Home);
            var g=new FateChecks.World();
            var board=new Board{Match=true};
            var trip=new MagiaTrip(board,new Navigation(h,g),g,()=>true);
            void Read(long now)=>trip.Tick(h.Home,north,now,false,true,null,null,false);
            for(int i=0;i<5000;i+=200) Read(i);
            check(board.Attacks==1 && board.Spins==0,"Slow attack acknowledgement");
            board.State=new(0,0,0,0,north?0:5,north?5:0,1);
            Read(5000); Read(6000);
            check(board.Spins==0,"Confirmed without overspin");
            board.State=new(5,0,0,0,0,0,2);
            for(int i=7000;i<31000;i+=200) Read(i);
            check(board.Attacks==2 && board.Spins==1,"Bounded retry on unchanged board");
        }
        foreach(var north in new[]{false,true})
        {
            var h=new Hunt(); h.Select(north); h.Update(795,false,h.Home);
            var g=new FateChecks.World();
            var n=new Navigation(h,g);
            var b=new Board{Match=true};
            bool enabled=true;
            var trip=new MagiaTrip(b,n,g,()=>enabled);
            bool Tick(long now,bool combat=false,bool live=false)=>trip.Tick(h.Home,north,now,combat,live,null,null,false);
            check(!Tick(100) && b.Attacks==1 && b.Spins==0,"Magia attack first");
            Tick(200);
            check(b.Attacks==1 && b.Spins==0,"Wait for board");
            b.State=new(0,0,0,0,north?0:5,north?5:0,1);
            Tick(600);
            check(b.Spins==0 && b.Attacks==1,"Aligned");
            b.Match=false;
            b.State=new(0,0,0,0,north?5:0,north?0:5,1);
            Tick(900);
            check(b.Spins==1 && b.Left!=north,"Other region rotates");
            Tick(1500);
            check(b.Spins==2 && b.Left!=north,"Complete two steps");
            Tick(1700);
            check(b.Spins==2,"Wait for server before another command");
            b.State=b.State with {Charge=0};
            check(!Tick(1800,true) && !Tick(1900,false,true) && !n.Active,"Never leave live fight");
            enabled=false;
            check(!Tick(2000) && !n.Active,"Opt out");
            enabled=true;
            check(Tick(3000) && n.ToMelderActive,"Travel to melder");
            b.State=b.State with {Charge=1};
            check(!Tick(3500) && !n.Active && !trip.Active,"Natural recovery");
            b.State=b.State with {Charge=0};
            var loop=new FateLoop(h,n,g,g){Magia=trip};
            var p=MagiaTrip.Approach;
            loop.Start(p);
            loop.Tick(p,false,false,false,16000);
            check(!g.Mounted,"Dismount before melder");
            loop.Tick(p,false,false,false,17100);
            check(b.Opens==1 && trip.Active,"Open only once");
            b.State=b.State with {Charge=5};
            loop.Tick(p,false,false,false,18500);
            check(!trip.Active && b.Closes==1 && loop.Enabled,"Close editor and resume");
            g.Mounted=true;
            loop.Tick(p,false,false,false,19000);
            check(n.Target?.World==h.Home,"Resume original region");
            loop.Stop();
            b.State=b.State with {Charge=0};
            g.Mounted=false;
            trip.Tick(p,north,30000,false,false,null,null,false);
            check(!trip.Tick(p,north,37000,false,false,null,null,false) && !trip.Active && b.Closes==2,"Melder timeout");
            check(!Tick(38000),"Backoff failed refill");
            if(north)
            {
                var transfer=new MagiaTrip(b,n,g,()=>true);
                var gate=new Gate();
                bool Travel(Vector3 pos,long now)=>transfer.Tick(pos,true,now,false,false,gate,g,true);
                g.Mounted=true;
                check(Travel(h.Home,40000) && n.HeadingToShard,"Use central shard for empty board");
                b.State=b.State with {Charge=1};
                check(!Travel(h.Home,40400) && !n.Active,"Regen before warp cancels approach");
                b.State=b.State with {Charge=0};
                var central=NorthRoutePlan.Central;
                foreach(var now in new long[]{51000,51200,52600,53400})
                    check(Travel(central,now),"Refill transfer step");
                check(transfer.Warping(53500),"Wait through loading");
                check(Travel(NorthRoutePlan.Camp,56100) && n.ToMelderActive,"Landing resumes melder approach");
                transfer.Cancel();
                check(!n.Active && !transfer.Active,"Stop cancels melder navigation");
            }
            for(int i=0;i<16;i++)
            {
                var angle=i*MathF.PI/8;
                var camp=NorthRoutePlan.Camp;
                p=camp+3*new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));
                var world=new FateChecks.World();
                var nav=new Navigation(h,world);
                nav.ReturnHome(p,0);
                int legs=0;
                for(long now=100;now<2500 && nav.Active;now+=100)
                {
                    nav.Tick(p,false,now);
                    if(world.Path.Count==0) continue;
                    var end=world.Path[^1];
                    if (end==h.Home) break;
                    check(Locator.Horizontal(end-camp)>=7,"Clear crystal rim");
                    for(int j=1;j<=10;j++)
                        check(Locator.Horizontal(Vector3.Lerp(p,end,j/10f)-camp)>2.8f,"Avoid crystal base");
                    p=end; legs++;
                }
                check(legs is >=1 and <=3 && world.Path.LastOrDefault()==h.Home,"Resume beyond A8 "+i);
            }
        }
        Console.WriteLine("Magia: south/north, attack, spin fallback, live FATE, refill, resume, timeout and 16 camp bearings per region passed.");
    }
}
