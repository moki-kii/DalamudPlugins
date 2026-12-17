using PyrosBunny.Core;

internal static class MchChecks
{
    public static void Run(Action<bool,string> check)
    {
        static MchState St(bool area=false,int level=70,uint combo=0,int heat=0,int battery=0,
            bool overheat=false,bool hypercharged=false,bool drill=false,bool hot=false,
            bool barrel=false,bool charge=false,bool wildfire=false,bool rook=false,
            bool rookActive=false,bool gauss=false,bool rico=false,bool preferGauss=true) =>
            new(area,level,combo,heat,battery,overheat,hypercharged,drill,hot,barrel,charge,
                wildfire,rook,rookActive,gauss,rico,preferGauss);
        static uint Gcd(MchState s)=>MchRotation.Weaponskill(s);
        static uint[] Og(MchState s)=>MchRotation.OffGlobals(s).ToArray();

        check(MchRotation.MaxLevel==70 && MchRotation.MaxHeat==100 && MchRotation.MaxBattery==100 &&
            MchRotation.RookBatteryCost==50 && MchRotation.HeatBlastCost==50 &&
            MchRotation.ReassembledStatus==851 && MchRotation.HyperchargedStatus==3864,
            "MCH level-70 caps, resource costs and status constants");
        check(MchRotation.SplitShot==2866 && MchRotation.HeatedSplitShot==7411 &&
            MchRotation.SlugShot==2868 && MchRotation.HeatedSlugShot==7412 &&
            MchRotation.CleanShot==2873 && MchRotation.HeatedCleanShot==7413 &&
            MchRotation.SpreadShot==2870 && MchRotation.HotShot==2872 &&
            MchRotation.Drill==16498 && MchRotation.HeatBlast==7410 &&
            MchRotation.BlazingShot==36978 && MchRotation.AutoCrossbow==16497 &&
            MchRotation.GaussRound==2874 && MchRotation.Ricochet==2890 &&
            MchRotation.RookAutoturret==2864 && MchRotation.Reassemble==2876 &&
            MchRotation.Wildfire==2878 && MchRotation.BarrelStabilizer==7414 &&
            MchRotation.Hypercharge==17209,
            "MCH level-70 action IDs");

        check(Gcd(St(level:0))==0 && Gcd(St(level:-1,drill:true,hot:true))==0,
            "MCH no action is requested below level one");
        check(Gcd(St(level:1,drill:true,hot:true))==MchRotation.SplitShot &&
            Gcd(St(level:1,area:true))==MchRotation.SplitShot &&
            Gcd(St(level:1,overheat:true))==MchRotation.SplitShot,
            "MCH level one fallback is Split Shot and ignores future resources");

        check(Gcd(St(level:2,combo:MchRotation.SplitShot))==MchRotation.SlugShot &&
            Gcd(St(level:25,combo:MchRotation.SlugShot))==MchRotation.SplitShot &&
            Gcd(St(level:26,combo:MchRotation.SlugShot))==MchRotation.CleanShot &&
            Gcd(St(level:26,combo:MchRotation.CleanShot))==MchRotation.SplitShot,
            "MCH basic combo unlocks Clean Shot at level 26 and resets after it");
        check(Gcd(St(level:53))==MchRotation.SplitShot &&
            Gcd(St(level:54))==MchRotation.HeatedSplitShot &&
            Gcd(St(level:59,combo:MchRotation.HeatedSplitShot))==MchRotation.SlugShot &&
            Gcd(St(level:60,combo:MchRotation.HeatedSplitShot))==MchRotation.HeatedSlugShot &&
            Gcd(St(level:63,combo:MchRotation.HeatedSlugShot))==MchRotation.CleanShot &&
            Gcd(St(level:64,combo:MchRotation.HeatedSlugShot))==MchRotation.HeatedCleanShot,
            "MCH Heated combo upgrades unlock at levels 54, 60 and 64");
        check(Gcd(St(combo:MchRotation.SplitShot))==MchRotation.HeatedSlugShot &&
            Gcd(St(combo:MchRotation.SlugShot))==MchRotation.HeatedCleanShot &&
            Gcd(St(combo:MchRotation.HeatedSplitShot))==MchRotation.HeatedSlugShot &&
            Gcd(St(combo:MchRotation.HeatedSlugShot))==MchRotation.HeatedCleanShot &&
            Gcd(St(combo:MchRotation.HeatedCleanShot))==MchRotation.HeatedSplitShot &&
            Gcd(St(combo:0))==MchRotation.HeatedSplitShot,
            "MCH combo state accepts both base and adjusted action IDs and restarts cleanly");

        check(Gcd(St(level:3,hot:true))==MchRotation.SplitShot &&
            Gcd(St(level:4,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:57,drill:true,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:58,drill:true,hot:true))==MchRotation.Drill &&
            Gcd(St(level:70,drill:true,hot:true))==MchRotation.Drill &&
            Gcd(St(level:70,drill:false,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:70,drill:true,hot:false))==MchRotation.Drill,
            "MCH Drill unlocks at 58 and outranks Hot Shot, which outranks filler");
        check(Gcd(St(level:70,drill:true,hot:true,overheat:true))==MchRotation.BlazingShot &&
            Gcd(St(level:70,area:true,drill:true,hot:true,overheat:true))==MchRotation.AutoCrossbow,
            "MCH overheat never spends its fast GCD window on Drill, Hot Shot or combo");

        check(Gcd(St(level:17,area:true,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:17,area:true,hot:false))==MchRotation.SplitShot &&
            Gcd(St(level:18,area:true))==MchRotation.SpreadShot &&
            Gcd(St(level:70,area:true))==MchRotation.SpreadShot,
            "MCH Spread Shot unlocks at 18 and replaces only the basic combo");
        check(Gcd(St(level:70,area:true,drill:true))==MchRotation.Drill &&
            Gcd(St(level:70,area:true,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:70,area:true,drill:true,hot:true))==MchRotation.Drill &&
            Gcd(St(level:70,area:true,gauss:true,rico:true))==MchRotation.SpreadShot,
            "MCH level-70 packs still use Drill and Hot Shot before Spread Shot");

        check(Gcd(St(level:34,overheat:true,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:34,overheat:true,hot:false))==MchRotation.SplitShot &&
            Gcd(St(level:35,overheat:true,hot:true))==MchRotation.HeatBlast &&
            Gcd(St(level:67,overheat:true))==MchRotation.HeatBlast &&
            Gcd(St(level:68,overheat:true))==MchRotation.BlazingShot &&
            Gcd(St(level:70,overheat:true))==MchRotation.BlazingShot &&
            Gcd(St(level:100,overheat:true))==MchRotation.BlazingShot,
            "MCH Heat Blast unlocks at 35 and Blazing Shot replaces it at 68");
        check(Gcd(St(level:51,area:true,overheat:true))==MchRotation.SpreadShot &&
            Gcd(St(level:51,area:true,overheat:true,hot:true))==MchRotation.HotShot &&
            Gcd(St(level:52,area:true,overheat:true))==MchRotation.AutoCrossbow &&
            Gcd(St(level:70,area:true,overheat:true))==MchRotation.AutoCrossbow &&
            Gcd(St(level:100,area:true,overheat:true))==MchRotation.AutoCrossbow,
            "MCH Auto Crossbow unlocks at 52 and covers only multi-target overheat");

        check(Og(St()).Length==0 && Og(St(level:0,wildfire:true,rook:true,barrel:true)).Length==0,
            "MCH no oGCD is emitted without readiness and below level one");
        check(Og(St(wildfire:true)).SequenceEqual([MchRotation.Wildfire]) &&
            Og(St(level:44,wildfire:true)).Length==0 &&
            Og(St(wildfire:true,overheat:true)).SequenceEqual([MchRotation.Wildfire]),
            "MCH Wildfire unlocks at 45, is never emitted when unavailable and may open during overheat");

        check(Og(St(level:65,barrel:true)).Length==0 &&
            Og(St(level:66,barrel:true)).SequenceEqual([MchRotation.BarrelStabilizer]) &&
            Og(St(level:70,barrel:true,hypercharged:true)).Length==0,
            "MCH Barrel Stabilizer unlocks at 66 and never overwrites an unused Hypercharged grant");
        check(Og(St(level:29,heat:100,charge:true)).Length==0 &&
            Og(St(level:30,heat:49,charge:true)).Length==0 &&
            Og(St(level:30,heat:50,charge:true)).SequenceEqual([MchRotation.Hypercharge]) &&
            Og(St(level:30,heat:0,hypercharged:true,charge:true)).SequenceEqual([MchRotation.Hypercharge]) &&
            Og(St(level:70,heat:100,hypercharged:true,charge:true)).SequenceEqual([MchRotation.Hypercharge]) &&
            Og(St(level:70,heat:100,charge:false)).Length==0 &&
            Og(St(level:70,heat:100,overheat:true,charge:true)).Length==0,
            "MCH Hypercharge needs level 30, readiness, no active window and either 50 Heat or Hypercharged");

        check(Og(St(barrel:true,charge:true,heat:0)).SequenceEqual([MchRotation.BarrelStabilizer]) &&
            Og(St(barrel:false,charge:true,heat:0,hypercharged:true)).SequenceEqual([MchRotation.Hypercharge]),
            "MCH level-70 Barrel grants the free Hypercharge path without adding Heat");
        check(Og(St(wildfire:true,barrel:true,charge:true,heat:70,rook:true,battery:50,
                gauss:true,rico:true,preferGauss:true))
                .SequenceEqual([MchRotation.Wildfire,MchRotation.BarrelStabilizer,MchRotation.Hypercharge,
                    MchRotation.RookAutoturret,MchRotation.GaussRound,MchRotation.Ricochet]) &&
            Og(St(wildfire:false,barrel:false,charge:false,rook:true,battery:50,
                gauss:true,rico:true,preferGauss:false))
                .SequenceEqual([MchRotation.RookAutoturret,MchRotation.Ricochet,MchRotation.GaussRound]),
            "MCH oGCD order opens with Wildfire, Barrel and Hypercharge before pet and charges");

        check(Og(St(level:39,battery:100,rook:true)).Length==0 &&
            Og(St(battery:49,rook:true)).Length==0 &&
            Og(St(battery:50,rook:true)).SequenceEqual([MchRotation.RookAutoturret]) &&
            Og(St(battery:100,rook:true)).SequenceEqual([MchRotation.RookAutoturret]) &&
            Og(St(battery:100,rook:true,rookActive:true)).Length==0 &&
            Og(St(battery:100,rook:false)).Length==0,
            "MCH Rook unlocks at 40, requires 50-100 Battery, readiness and no active pet");

        check(Og(St(level:14,gauss:true)).Length==0 &&
            Og(St(level:15,gauss:true)).SequenceEqual([MchRotation.GaussRound]) &&
            Og(St(level:49,rico:true)).Length==0 &&
            Og(St(level:50,rico:true)).SequenceEqual([MchRotation.Ricochet]) &&
            Og(St(gauss:true)).SequenceEqual([MchRotation.GaussRound]) &&
            Og(St(rico:true,preferGauss:true)).SequenceEqual([MchRotation.Ricochet]),
            "MCH Gauss Round unlocks at 15 and Ricochet at 50 and both respect readiness");
        check(Og(St(gauss:true,rico:true,preferGauss:true))
                .SequenceEqual([MchRotation.GaussRound,MchRotation.Ricochet]) &&
            Og(St(gauss:true,rico:true,preferGauss:false))
                .SequenceEqual([MchRotation.Ricochet,MchRotation.GaussRound]) &&
            Og(St(overheat:true,gauss:true,rico:true,preferGauss:true))
                .SequenceEqual([MchRotation.GaussRound,MchRotation.Ricochet]),
            "MCH charge preference balances Gauss Round and Ricochet instead of capping one");

        var allowed=new HashSet<uint>
        {
            MchRotation.SplitShot,MchRotation.HeatedSplitShot,MchRotation.SlugShot,
            MchRotation.HeatedSlugShot,MchRotation.CleanShot,MchRotation.HeatedCleanShot,
            MchRotation.SpreadShot,MchRotation.HotShot,MchRotation.Drill,MchRotation.HeatBlast,
            MchRotation.BlazingShot,MchRotation.AutoCrossbow,MchRotation.GaussRound,
            MchRotation.Ricochet,MchRotation.RookAutoturret,MchRotation.Wildfire,
            MchRotation.BarrelStabilizer,MchRotation.Hypercharge
        };
        var minimum=new Dictionary<uint,int>
        {
            [MchRotation.SplitShot]=1,[MchRotation.SlugShot]=2,[MchRotation.HotShot]=4,
            [MchRotation.SpreadShot]=18,[MchRotation.CleanShot]=26,[MchRotation.HeatBlast]=35,
            [MchRotation.Drill]=58,[MchRotation.HeatedSplitShot]=54,[MchRotation.HeatedSlugShot]=60,
            [MchRotation.HeatedCleanShot]=64,[MchRotation.BlazingShot]=68,[MchRotation.AutoCrossbow]=52,
            [MchRotation.GaussRound]=15,[MchRotation.Ricochet]=50,[MchRotation.RookAutoturret]=40,
            [MchRotation.Wildfire]=45,[MchRotation.BarrelStabilizer]=66,[MchRotation.Hypercharge]=30
        };
        var forbidden=new HashSet<uint>
        {
            MchRotation.Reassemble,7415,7418,16499,16500,16492,16493,16494,16495,16496,
            16153,16154,16889,17788,25886,25887,36974,36975,36976,36977,
            36979,36980,36981,36982,36983,36984,36985,36986,36987,36988,36989,36990,
            39110,39111,39112,39113,39114,39115,39116,39117,39118,39119,39120
        };
        check(allowed.Count==18 &&
            allowed.All(a=>MchRotation.IsGcdAction(a)||MchRotation.IsOffGlobal(a)) &&
            allowed.All(a=>minimum[a]<=70),
            "MCH allowed level-70 kit is exactly the learned damage GCDs and oGCDs");
        check(MchRotation.IsGcdAction(MchRotation.HotShot) && MchRotation.IsGcdAction(MchRotation.Drill) &&
            !MchRotation.IsOffGlobal(MchRotation.HotShot) && !MchRotation.IsOffGlobal(MchRotation.Drill) &&
            MchRotation.IsOffGlobal(MchRotation.Wildfire) && MchRotation.IsOffGlobal(MchRotation.RookAutoturret) &&
            !MchRotation.IsGcdAction(MchRotation.GaussRound) && !MchRotation.IsGcdAction(MchRotation.Reassemble) &&
            !MchRotation.IsGcdAction(7415) && !MchRotation.IsGcdAction(7418),
            "MCH timing classifies Hot Shot and Drill as GCDs, not oGCD weaves");

        int[] levels=[0,1,2,4,14,17,18,25,26,29,30,34,35,39,40,44,45,49,50,51,52,53,54,57,58,59,60,63,64,65,66,67,68,69,70,71,80,90,100];
        uint[] combos=[0,MchRotation.SplitShot,MchRotation.HeatedSplitShot,MchRotation.SlugShot,MchRotation.HeatedSlugShot,MchRotation.HeatedCleanShot];
        foreach(int level in levels)
        foreach(bool area in new[]{false,true})
        foreach(bool overheat in new[]{false,true})
        foreach(uint combo in combos)
        {
            var variants=new[]
            {
                St(area:area,level:level,combo:combo,overheat:overheat),
                St(area:area,level:level,combo:combo,overheat:overheat,drill:true,hot:true),
                St(area:area,level:level,combo:combo,overheat:overheat,drill:false,hot:true),
                St(area:area,level:level,combo:combo,overheat:overheat,drill:true,hot:false)
            };
            foreach(var state in variants)
            {
                var action=Gcd(state);
                check((level<1 ? action==0 : allowed.Contains(action)) && !forbidden.Contains(action),
                    $"MCH requests only the damage kit below and above 70 (level={level}, area={area}, overheat={overheat})");
                check(level<1 ? action==0 : action!=0 && minimum[action]<=Math.Min(level,70),
                    $"MCH never requests an action above its level gate (level={level}, action={action})");
                if(level>=70)
                    check(action==Gcd(state with {Level=70}),
                        $"MCH clamps native post-70 levels to identical level-70 GCD decisions (level={level})");
            }

            bool[] flags=[false,true];
            foreach(bool hyper in flags)
            foreach(bool drill in flags)
            foreach(bool hot in flags)
            foreach(bool barrel in flags)
            foreach(bool charge in flags)
            foreach(bool wildfire in flags)
            foreach(bool rook in flags)
            foreach(bool gauss in flags)
            foreach(bool rico in flags)
            {
                var state=St(area:area,level:level,combo:combo,heat:hyper?0:100,
                    battery:rook?50:0,overheat:overheat,hypercharged:hyper,drill:drill,hot:hot,
                    barrel:barrel,charge:charge,wildfire:wildfire,rook:rook,gauss:gauss,rico:rico);
                var og=Og(state);
                check(og.All(a=>MchRotation.IsOffGlobal(a)&&allowed.Contains(a)&&!forbidden.Contains(a)&&
                        minimum[a]<=Math.Min(level,70)),
                    $"MCH oGCD candidates respect unlock gates and exclude utility/post-70 actions (level={level})");
                check(!og.Contains(MchRotation.Reassemble) && !og.Contains(7415u) && !og.Contains(7418u),
                    "MCH never emits Reassemble, Rook Overdrive or Flamethrower as an automatic oGCD");
                check(og.Distinct().Count()==og.Length,"MCH oGCD candidates are not duplicated");
                if(level>=70)
                    check(og.SequenceEqual(Og(state with {Level=70})),
                        $"MCH clamps native post-70 levels to identical level-70 oGCD decisions (level={level})");
            }
        }

        check(MchRotation.IsOffGlobal(MchRotation.Wildfire) &&
            MchRotation.IsOffGlobal(MchRotation.BarrelStabilizer) &&
            MchRotation.IsOffGlobal(MchRotation.Hypercharge) &&
            MchRotation.IsOffGlobal(MchRotation.RookAutoturret) &&
            MchRotation.IsOffGlobal(MchRotation.GaussRound) &&
            MchRotation.IsOffGlobal(MchRotation.Ricochet) &&
            !MchRotation.IsOffGlobal(MchRotation.Reassemble) &&
            !MchRotation.IsOffGlobal(7415) && !MchRotation.IsOffGlobal(MchRotation.Drill) &&
            !MchRotation.IsOffGlobal(MchRotation.BlazingShot),
            "MCH weave whitelist is limited to the six offensive oGCDs");
        check(!MchRotation.CanWeave(MchRotation.Drill,2f,0,false) &&
            !MchRotation.CanWeave(MchRotation.Wildfire,0f,0,false) &&
            !MchRotation.CanWeave(MchRotation.Wildfire,2f,-1,false),
            "MCH weave timing rejects GCDs, expired windows and impossible weave counts");
        check(MchRotation.CanWeave(MchRotation.Wildfire,0.7f,0,false) &&
            !MchRotation.CanWeave(MchRotation.Wildfire,0.69f,0,false) &&
            MchRotation.CanWeave(MchRotation.GaussRound,1.8f,1,false) &&
            !MchRotation.CanWeave(MchRotation.GaussRound,1.55f,1,false) &&
            !MchRotation.CanWeave(MchRotation.GaussRound,2f,2,false),
            "MCH ordinary 2.5-second GCDs allow the standard 0.7/1.3 second double weave");
        check(MchRotation.CanWeave(MchRotation.GaussRound,0.7f,0,true) &&
            MchRotation.CanWeave(MchRotation.Ricochet,1.5f,0,true) &&
            !MchRotation.CanWeave(MchRotation.Ricochet,1.5f,1,true) &&
            !MchRotation.CanWeave(MchRotation.Ricochet,2f,1,true) &&
            !MchRotation.CanWeave(MchRotation.GaussRound,1.5f,1,false) &&
            MchRotation.CanWeave(MchRotation.GaussRound,1.6f,1,false),
            "MCH allows one weave in the 1.5-second overheat window and never double weaves its tail");
        check(MchRotation.CanUseWeaponskill(false,2.5f) &&
            MchRotation.CanUseWeaponskill(true,0f) &&
            MchRotation.CanUseWeaponskill(true,0.05f) &&
            !MchRotation.CanUseWeaponskill(true,0.051f),
            "MCH weaponskill readiness accepts only an expired GCD");

        Console.WriteLine("Machinist level-70 combo, overheat, Wildfire, Hypercharge, Rook and weave timing passed.");
    }
}
