using PyrosBunny.Core;

internal static class BlmChecks
{
    public static void Run(Action<bool,string> check)
    {
        static BlmState St(bool area=false,int level=70,uint mp=10000,bool fire=false,bool ice=false,
            int hearts=0,int poly=0,bool firestarter=false,bool thunderhead=false,float thunder=0,
            int flares=0,bool riddle=false,bool leylines=false,bool manafont=false,bool transpose=false) =>
            new(area,level,mp,fire,ice,hearts,poly,firestarter,thunderhead,thunder,flares,
                riddle,leylines,manafont,transpose);
        static uint Gcd(BlmState s)=>BlmRotation.Weaponskill(s);
        static uint[] Off(BlmState s)=>BlmRotation.OffGlobals(s).ToArray();

        check(BlmRotation.MaxLevel==70 &&
            BlmRotation.ThunderRefreshAt==3.0f &&
            BlmRotation.Fire==141 && BlmRotation.Blizzard==142 && BlmRotation.Thunder==144 &&
            BlmRotation.FireII==147 && BlmRotation.Transpose==149 && BlmRotation.FireIII==152 &&
            BlmRotation.ThunderIII==153 && BlmRotation.BlizzardIII==154 &&
            BlmRotation.Manafont==158 && BlmRotation.Freeze==159 && BlmRotation.Flare==162 &&
            BlmRotation.ThunderII==7447 && BlmRotation.LeyLines==3573 &&
            BlmRotation.BlizzardIV==3576 && BlmRotation.FireIV==3577 &&
            BlmRotation.RiddleOfFire==7395 && BlmRotation.ThunderIV==7420 &&
            BlmRotation.Foul==7422 && BlmRotation.BlizzardII==25793,
            "BLM level-70 action IDs and cap");
        check(BlmRotation.FirestarterStatus==165 && BlmRotation.LeyLinesStatus==737 &&
            BlmRotation.ThunderheadStatus==3870 && BlmRotation.ThunderStatus==161 &&
            BlmRotation.ThunderIIStatus==162 && BlmRotation.ThunderIIIStatus==163 &&
            BlmRotation.ThunderIVStatus==1210,
            "BLM status IDs for Firestarter, Thunderhead, Thunder variants and Ley Lines");
        check(BlmRotation.FlaresPerCycle(49)==0 && BlmRotation.FlaresPerCycle(50)==1 &&
            BlmRotation.FlaresPerCycle(57)==1 && BlmRotation.FlaresPerCycle(58)==2 &&
            BlmRotation.FlaresPerCycle(70)==2 && BlmRotation.FireCost(0)==1600 &&
            BlmRotation.FireCost(1)==800 && BlmRotation.FlareCost(0)==1600 &&
            BlmRotation.FlareCost(3)==800 && BlmRotation.FireIICost(0)==3000 &&
            BlmRotation.FireIICost(3)==1500,
            "BLM flare counts, MP costs and Heart discounts");
        check(!BlmRotation.IsGcdAction(BlmRotation.Transpose) && !BlmRotation.IsGcdAction(BlmRotation.Manafont) &&
            !BlmRotation.IsGcdAction(BlmRotation.RiddleOfFire) && !BlmRotation.IsGcdAction(BlmRotation.LeyLines) &&
            BlmRotation.IsOffGlobal(BlmRotation.Transpose) && BlmRotation.IsOffGlobal(BlmRotation.Manafont) &&
            BlmRotation.IsOffGlobal(BlmRotation.RiddleOfFire) && BlmRotation.IsOffGlobal(BlmRotation.LeyLines) &&
            !BlmRotation.IsOffGlobal(BlmRotation.FireIV) && !BlmRotation.IsOffGlobal(BlmRotation.Flare),
            "BLM classifies GCD spells and oGCD tools");
        check(Gcd(St(level:0))==0 && Gcd(St(area:true,level:-1))==0 && Off(St(level:0,riddle:true,manafont:true)).Length==0,
            "BLM requests nothing below level one");
        check(Gcd(St(ice:true,hearts:3,mp:10000,level:70))==Gcd(St(ice:true,hearts:3,mp:10000,level:100)) &&
            Gcd(St(area:true,fire:true,hearts:3,flares:0,mp:10000,level:70))==Gcd(St(area:true,fire:true,hearts:3,flares:0,mp:10000,level:100)) &&
            Off(St(ice:true,hearts:3,mp:10000,riddle:true,leylines:true,transpose:true,level:70)).SequenceEqual(
                Off(St(ice:true,hearts:3,mp:10000,riddle:true,leylines:true,transpose:true,level:120))) &&
            Off(St(level:70,fire:true,mp:200,manafont:true)).SequenceEqual(
                Off(St(level:100,fire:true,mp:200,manafont:true))),
            "BLM clamps native levels above 70 to the exact level-70 kit");

        // Single target: Blizzard III -> Blizzard IV -> Fire III -> Fire IV x7.
        check(Gcd(St(ice:false,fire:false,mp:10000))==BlmRotation.BlizzardIII &&
            Gcd(St(ice:true,hearts:0,mp:2500))==BlmRotation.BlizzardIV &&
            Gcd(St(ice:true,hearts:2,mp:10000))==BlmRotation.BlizzardIV &&
            Gcd(St(ice:true,hearts:3,mp:7999))==BlmRotation.BlizzardIV &&
            Gcd(St(ice:true,hearts:3,mp:8000,transpose:true))==BlmRotation.FireIII &&
            Gcd(St(ice:true,hearts:3,mp:10000))==BlmRotation.FireIII,
            "BLM single-target ice phase builds three Hearts and starts Fire III");

        var fire=St(fire:true,hearts:3,mp:9000);
        var seven=new List<uint>();
        for(int i=0;i<7;i++)
        {
            var action=Gcd(fire);
            seven.Add(action);
            if(action!=BlmRotation.FireIV) break;
            var cost=BlmRotation.FireCost(fire.UmbralHearts);
            fire=fire with { Mp=fire.Mp>=cost?fire.Mp-cost:0, UmbralHearts=Math.Max(0,fire.UmbralHearts-1), FlareCasts=0 };
        }
        check(seven.Count==7 && seven.All(a=>a==BlmRotation.FireIV) && fire.Mp==200,
            "BLM casts seven Fire IV from a full MP bar with Hearts (3x800 + 4x1600)");
        check(Gcd(St(fire:true,hearts:0,mp:1599))==BlmRotation.BlizzardIII &&
            Gcd(St(fire:true,hearts:1,mp:800))==BlmRotation.FireIV &&
            Gcd(St(fire:true,hearts:1,mp:799))==BlmRotation.BlizzardIII &&
            Gcd(St(fire:true,hearts:0,mp:1600))==BlmRotation.FireIV &&
            Gcd(St(fire:true,hearts:0,mp:1599))==BlmRotation.BlizzardIII,
            "BLM Fire IV respects Heart-discounted MP boundaries and exits with Blizzard III");
        check(Gcd(St(fire:true,hearts:3,mp:9000,firestarter:true))==BlmRotation.FireIII &&
            Gcd(St(ice:true,hearts:3,mp:9000,firestarter:true))==BlmRotation.FireIII,
            "BLM spends Firestarter with the Fire III action in either stance");
        check(Gcd(St(fire:true,hearts:0,mp:10000,poly:1,level:70))==BlmRotation.Foul &&
            Gcd(St(ice:true,hearts:3,mp:10000,poly:1,level:70))==BlmRotation.Foul &&
            Gcd(St(fire:true,hearts:0,mp:10000,poly:1,level:69))==BlmRotation.FireIV &&
            Gcd(St(fire:true,hearts:0,mp:10000,poly:0,level:70))==BlmRotation.FireIV,
            "BLM casts Foul immediately at level 70 when a Polyglot is available");
        check(BlmRotation.SingleThunder(70,true,3.0f)==BlmRotation.ThunderIII &&
            BlmRotation.SingleThunder(70,true,3.01f)==0 &&
            BlmRotation.SingleThunder(70,false,0f)==0 &&
            BlmRotation.SingleThunder(45,true,1f)==BlmRotation.ThunderIII &&
            BlmRotation.SingleThunder(44,true,1f)==BlmRotation.Thunder &&
            BlmRotation.SingleThunder(6,true,1f)==BlmRotation.Thunder &&
            BlmRotation.SingleThunder(5,true,1f)==0 &&
            Gcd(St(ice:true,hearts:3,mp:9000,thunderhead:true,thunder:2.9f))==BlmRotation.ThunderIII &&
            Gcd(St(fire:true,hearts:0,mp:9000,thunderhead:true,thunder:2.9f))==BlmRotation.ThunderIII &&
            Gcd(St(ice:true,hearts:3,mp:9000,thunderhead:true,thunder:4f))==BlmRotation.FireIII,
            "BLM refreshes single Thunder only with Thunderhead inside the 3-second window");

        // AoE: Freeze setup -> Flare pair -> Transpose / Manafont tails.
        check(Gcd(St(area:true,ice:true,hearts:0,mp:2500,level:70))==BlmRotation.Freeze &&
            Gcd(St(area:true,ice:true,hearts:3,mp:7999,level:70))==BlmRotation.Freeze &&
            Gcd(St(area:true,ice:true,hearts:3,mp:8000,level:70))==BlmRotation.Freeze &&
            Gcd(St(area:true,fire:false,ice:false,mp:10000,level:70))==BlmRotation.BlizzardIII,
            "BLM area rotation establishes UI III and Freeze before the Flare cycle");
        var uiReady=St(area:true,ice:true,hearts:3,mp:8000,transpose:true);
        check(Gcd(uiReady)==0 && Off(uiReady).Contains(BlmRotation.Transpose) &&
            Gcd(uiReady with { TransposeReady=false })==BlmRotation.Freeze &&
            Off(uiReady with { UmbralHearts=2 })!.All(a=>a!=BlmRotation.Transpose) &&
            Off(uiReady with { Mp=7999 })!.All(a=>a!=BlmRotation.Transpose),
            "BLM waits for Transpose only after Freeze supplied three Hearts and enough MP");
        check(Gcd(uiReady with { Polyglot=1, TransposeReady=false })==BlmRotation.Foul &&
            Gcd(uiReady with { Thunderhead=true, ThunderRemaining=2.9f, TransposeReady=false })==BlmRotation.ThunderIV &&
            Gcd(uiReady with { Thunderhead=true, ThunderRemaining=3.01f, Polyglot=1, TransposeReady=false })==BlmRotation.Foul,
            "BLM uses Thunder IV / Foul as instant or damage fillers while Transpose is cooling down");
        check(Gcd(St(area:true,fire:true,hearts:3,mp:8000,flares:0,level:70))==BlmRotation.Flare &&
            Gcd(St(area:true,fire:true,hearts:0,mp:1600,flares:1,level:70))==BlmRotation.Flare &&
            Gcd(St(area:true,fire:true,hearts:0,mp:1599,flares:1,level:70))!=BlmRotation.Flare,
            "BLM casts two Flares in the level-70 fire phase while MP lasts");
        var tail=St(area:true,fire:true,hearts:0,mp:4000,flares:2,transpose:true,manafont:true);
        var tailOff=Off(tail);
        check(tailOff.Length>=2 && tailOff[0]==BlmRotation.Manafont && tailOff[1]==BlmRotation.Transpose,
            "BLM offers Manafont before Transpose at the Flare tail to extend the fire phase");
        check(Off(tail with { ManafontReady=false }).Contains(BlmRotation.Transpose) &&
            !Off(tail with { FlareCasts=1, ManafontReady=false }).Contains(BlmRotation.Transpose) &&
            Off(tail with { FlareCasts=2, ManafontReady=true, Mp=8000 })[0]==BlmRotation.Manafont,
            "BLM waits for the second Flare and uses Manafont for another fire phase");
        var plainTail=tail with { ManafontReady=false, TransposeReady=false, Polyglot=1 };
        check(Gcd(plainTail)==BlmRotation.Foul && Gcd(plainTail with { Polyglot=0 })!=0 &&
            BlmRotation.FlaresPerCycle(57)==1 &&
            Off(St(area:true,fire:true,flares:1,mp:7000,transpose:true,manafont:false,level:57))[0]==BlmRotation.Transpose &&
            Off(St(area:true,fire:true,flares:0,mp:7000,transpose:true,manafont:false,level:57))!.All(a=>a!=BlmRotation.Transpose),
            "BLM tail fillers stay valid and level 50-57 uses one Flare per cycle");

        check(BlmRotation.AreaThunder(70,true,2.9f)==BlmRotation.ThunderIV &&
            BlmRotation.AreaThunder(63,true,2.9f)==BlmRotation.ThunderII &&
            BlmRotation.AreaThunder(64,true,3.01f)==0 && BlmRotation.AreaThunder(70,false,0)==0 &&
            BlmRotation.AreaThunder(25,true,0)==0 &&
            Gcd(St(area:true,ice:true,hearts:3,mp:8000,level:63,thunderhead:true,thunder:2f,transpose:false))==BlmRotation.ThunderII &&
            Gcd(St(area:true,ice:true,hearts:3,mp:8000,level:64,thunderhead:true,thunder:2f,transpose:false))==BlmRotation.ThunderIV,
            "BLM area Thunder upgrades from Thunder II at 26/63 to Thunder IV at 64");
        check(BlmRotation.CanUseOnSingleTarget(BlmRotation.Foul) &&
            !BlmRotation.CanUseOnSingleTarget(BlmRotation.Flare) &&
            !BlmRotation.CanUseOnSingleTarget(BlmRotation.Freeze) &&
            !BlmRotation.CanUseOnSingleTarget(BlmRotation.FireIV),
            "BLM only allows Foul as a single-target area-geometry exception");

        // Cooldowns, weaves and phase-transition timings.
        check(Off(St(riddle:true,leylines:true,level:70)).Take(2).SequenceEqual(new[]{BlmRotation.RiddleOfFire,BlmRotation.LeyLines}) &&
            Off(St(riddle:true,leylines:true,level:67)).All(a=>a!=BlmRotation.RiddleOfFire) &&
            Off(St(riddle:true,leylines:true,level:67)).Contains(BlmRotation.LeyLines) &&
            Off(St(riddle:true,leylines:true,level:51)).All(a=>a!=BlmRotation.RiddleOfFire&&a!=BlmRotation.LeyLines) &&
            Off(St(leylines:true,level:52)).Contains(BlmRotation.LeyLines) &&
            Off(St(leylines:true,level:51)).All(a=>a!=BlmRotation.LeyLines) &&
            Off(St(riddle:false,leylines:false,level:70)).Length==0,
            "BLM gates Riddle of Fire at 68, Ley Lines at 52 and respects readiness");
        check(Off(St(fire:true,hearts:0,mp:1599,manafont:true)).Contains(BlmRotation.Manafont) &&
            Off(St(fire:true,hearts:0,mp:1600,manafont:true)).All(a=>a!=BlmRotation.Manafont) &&
            Off(St(ice:true,hearts:0,mp:0,manafont:true)).All(a=>a!=BlmRotation.Manafont) &&
            Off(St(level:29,fire:true,mp:0,manafont:true)).All(a=>a!=BlmRotation.Manafont) &&
            Off(St(level:30,fire:true,mp:0,manafont:true)).Contains(BlmRotation.Manafont),
            "BLM uses Manafont only in Astral Fire at low MP from level 30");
        check(Off(St(level:30,fire:true,mp:0,transpose:true)).Contains(BlmRotation.Transpose) &&
            Off(St(level:30,fire:true,mp:1600,transpose:true))!.All(a=>a!=BlmRotation.Transpose) &&
            Off(St(level:30,ice:true,mp:7999,transpose:true))!.All(a=>a!=BlmRotation.Transpose) &&
            Off(St(level:30,ice:true,mp:8000,transpose:true)).Contains(BlmRotation.Transpose) &&
            Off(St(level:35,ice:true,hearts:3,mp:10000,transpose:true))!.All(a=>a!=BlmRotation.Transpose) &&
            Off(St(level:3,ice:true,mp:10000,transpose:true))!.All(a=>a!=BlmRotation.Transpose),
            "BLM Transpose is gated for low-level refill/depletion and not used by level-35+ single-target loops");
        check(Off(St(area:true,level:30,fire:true,mp:0,transpose:true)).Contains(BlmRotation.Transpose) &&
            Off(St(area:true,level:30,ice:true,mp:8000,transpose:true)).Contains(BlmRotation.Transpose) &&
            Off(St(area:true,level:45,ice:true,mp:10000,hearts:0,transpose:true))!.All(a=>a!=BlmRotation.Transpose) &&
            Off(St(area:true,level:45,ice:true,hearts:3,mp:10000,transpose:true))!.All(a=>a!=BlmRotation.Transpose),
            "BLM low-level area cycle uses Transpose below 40; level 40-49 stays in Freeze stance");

        check(BlmRotation.CanWeave(BlmRotation.RiddleOfFire,0.4f,0) &&
            !BlmRotation.CanWeave(BlmRotation.RiddleOfFire,0.39f,0) &&
            BlmRotation.CanWeave(BlmRotation.LeyLines,1.25f,1) &&
            !BlmRotation.CanWeave(BlmRotation.LeyLines,1.24f,1) &&
            !BlmRotation.CanWeave(BlmRotation.LeyLines,2f,2) &&
            !BlmRotation.CanWeave(BlmRotation.LeyLines,0f,0) &&
            !BlmRotation.CanWeave(BlmRotation.LeyLines,2f,-1) &&
            !BlmRotation.CanWeave(BlmRotation.FireIV,2f,0) &&
            BlmRotation.CanUseWeaponskill(false,0f) &&
            BlmRotation.CanUseWeaponskill(true,0.05f) &&
            !BlmRotation.CanUseWeaponskill(true,0.051f) &&
            !BlmRotation.CanUseWeaponskill(true,0.5f),
            "BLM weave windows allow a clipped hardcast weave and one follow-up instant weave");

        // Level gates, forbidden skills, and exhaustive small-state sanity.
        var actions=new uint[]{
            BlmRotation.Fire,BlmRotation.Blizzard,BlmRotation.Thunder,BlmRotation.FireII,
            BlmRotation.Transpose,BlmRotation.FireIII,BlmRotation.ThunderIII,BlmRotation.BlizzardIII,
            BlmRotation.Manafont,BlmRotation.Freeze,BlmRotation.Flare,BlmRotation.ThunderII,
            BlmRotation.LeyLines,BlmRotation.BlizzardIV,BlmRotation.FireIV,BlmRotation.RiddleOfFire,
            BlmRotation.ThunderIV,BlmRotation.Foul,BlmRotation.BlizzardII};
        var allowed=actions.ToHashSet();
        var minLevel=new Dictionary<uint,int>{
            [BlmRotation.Blizzard]=1,[BlmRotation.Fire]=2,[BlmRotation.Transpose]=4,[BlmRotation.Thunder]=6,
            [BlmRotation.BlizzardII]=12,[BlmRotation.FireII]=18,[BlmRotation.ThunderII]=26,[BlmRotation.Manafont]=30,
            [BlmRotation.FireIII]=35,[BlmRotation.BlizzardIII]=35,[BlmRotation.Freeze]=40,[BlmRotation.ThunderIII]=45,
            [BlmRotation.Flare]=50,[BlmRotation.LeyLines]=52,[BlmRotation.BlizzardIV]=58,[BlmRotation.FireIV]=60,
            [BlmRotation.ThunderIV]=64,[BlmRotation.RiddleOfFire]=68,[BlmRotation.Foul]=70};
        uint[] forbidden={7419,7421,3574,16505,16507,16508,16509,16510,16511,16512,16513,16514,16515,16516,16517,16518,16519,16520,16521,16522,16523,16524,16525,16526,16527,16528,16529,16530,16531,16532,16533,16534,16535,16536,16537,16538,16539,16540,16541,36989,25865,25866,25867,25868,25869,25870,25871,25872,25873,25874,25875};
        check(forbidden.All(id=>!allowed.Contains(id)) &&
            !BlmRotation.IsGcdAction(7419) && !BlmRotation.IsGcdAction(7421) && !BlmRotation.IsGcdAction(3574) &&
            !BlmRotation.IsOffGlobal(7419) && !BlmRotation.IsOffGlobal(7421),
            "BLM excludes Triplecast, Between the Lines, Sharpcast, post-70 upgrades and other jobs' actions");

        int[] levels={-1,0,1,2,3,4,5,6,11,12,17,18,25,26,29,30,34,35,39,40,44,45,49,50,51,52,57,58,59,60,63,64,67,68,69,70,71,90,100};
        uint[] manas={0,799,800,1599,1600,7999,8000,10000};
        bool sweepOk=true; string sweepWhy="";
        foreach(var level in levels)
        foreach(var area in new[]{false,true})
        foreach(var stance in new[]{0,1,2})
        foreach(var mp in manas)
        foreach(var hearts in new[]{0,3})
        foreach(var poly in new[]{0,1})
        foreach(var head in new[]{false,true})
        foreach(var dot in new[]{0f,2.5f,4f})
        foreach(var flares in new[]{0,1,2})
        {
            var s=new BlmState(area,level,mp,stance==1,stance==2,hearts,poly,false,head,dot,flares,true,true,true,true);
            var g=BlmRotation.Weaponskill(s);
            if(g==0 && level>=1)
            {
                if(!BlmRotation.OffGlobals(s).Contains(BlmRotation.Transpose))
                { sweepOk=false; sweepWhy=$"empty GCD lvl{level} area{area} stance{stance} hearts{hearts} mp{mp} flare{flares}"; break; }
            }
            else if(level>=1 && (!allowed.Contains(g) || !BlmRotation.IsGcdAction(g) || Math.Min(level,70)<minLevel.GetValueOrDefault(g,1)))
            { sweepOk=false; sweepWhy=$"bad GCD {g} lvl{level} area{area} stance{stance} hearts{hearts} flares{flares}"; break; }
            foreach(var o in BlmRotation.OffGlobals(s))
            {
                if(!allowed.Contains(o) || !BlmRotation.IsOffGlobal(o) || Math.Min(level,70)<minLevel[o])
                { sweepOk=false; sweepWhy=$"bad oGCD {o} lvl{level} area{area} stance{stance}"; break; }
            }
            if(!sweepOk) break;
        }
        check(sweepOk,$"BLM exhaustive small-state safety sweep ({sweepWhy})");
    }
}
