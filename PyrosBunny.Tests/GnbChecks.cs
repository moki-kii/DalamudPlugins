using PyrosBunny.Core;

internal static class GnbChecks
{
    public static void Run(Action<bool,string> check)
    {
        static GnbState St(int level=70,bool area=false,uint combo=0,int cartridges=0,int step=0,
            float mercy=0f,bool mercyReady=false,bool sonic=false,bool gnashing=false,bool cont=false,
            bool bow=false,bool dz=false) =>
            new(area,level,combo,cartridges,step,mercy,mercyReady,sonic,gnashing,cont,bow,dz);
        static uint Gcd(GnbState s)=>GnbRotation.Weaponskill(s);
        static uint[] Ogcds(GnbState s)=>GnbRotation.OffGlobals(s).ToArray();

        check(GnbRotation.MaxLevel==70 && GnbRotation.MaxCartridges==2,
            "GNB level-70 bunny cap keeps the two-cartridge gauge");
        check(Gcd(St(level:0))==0,"GNB has no weaponskill before level 1");

        check(Gcd(St(level:1))==GnbRotation.KeenEdge &&
            Gcd(St(level:3,combo:GnbRotation.KeenEdge))==GnbRotation.KeenEdge &&
            Gcd(St(level:4,combo:GnbRotation.KeenEdge))==GnbRotation.BrutalShell &&
            Gcd(St(level:25,combo:GnbRotation.BrutalShell))==GnbRotation.KeenEdge &&
            Gcd(St(level:26,combo:GnbRotation.BrutalShell))==GnbRotation.SolidBarrel &&
            Gcd(St(level:70,combo:GnbRotation.SolidBarrel))==GnbRotation.KeenEdge &&
            Gcd(St(level:70,combo:GnbRotation.KeenEdge))==GnbRotation.BrutalShell,
            "GNB single-target combo unlocks Brutal Shell at 4 and Solid Barrel at 26");

        check(Gcd(St(level:53,sonic:true))==GnbRotation.KeenEdge &&
            Gcd(St(level:54,sonic:true))==GnbRotation.SonicBreak &&
            Gcd(St(level:70,sonic:true))==GnbRotation.SonicBreak &&
            Gcd(St(level:70,sonic:true,combo:GnbRotation.KeenEdge))==GnbRotation.SonicBreak &&
            Gcd(St(level:70,mercy:10f))==GnbRotation.KeenEdge,
            "GNB Sonic Break starts at level 54 and is preferred while Ready to Break is active");
        check(Gcd(St(level:59,step:1))==GnbRotation.KeenEdge &&
            Gcd(St(level:60,step:1,cartridges:0,gnashing:false))==GnbRotation.GnashingFang &&
            Gcd(St(level:70,step:1,cartridges:0,gnashing:false,sonic:true))==GnbRotation.GnashingFang &&
            Gcd(St(level:100,step:1,cartridges:0,gnashing:false))==GnbRotation.GnashingFang,
            "GNB level-70 Gnashing Fang chain always finishes before Sonic Break or another GCD");

        check(Gcd(St(level:59,mercy:10f,cartridges:2,gnashing:true))==GnbRotation.BurstStrike &&
            Gcd(St(level:60,mercy:10f,cartridges:2,gnashing:true))==GnbRotation.GnashingFang &&
            Gcd(St(level:70,mercy:10f,cartridges:1,gnashing:true))==GnbRotation.GnashingFang &&
            Gcd(St(level:70,mercy:10f,cartridges:1,gnashing:false))==GnbRotation.BurstStrike &&
            Gcd(St(level:70,mercy:10f,cartridges:0,gnashing:true))==GnbRotation.KeenEdge &&
            Gcd(St(level:29,mercy:10f,cartridges:1))==GnbRotation.KeenEdge &&
            Gcd(St(level:30,mercy:10f,cartridges:1))==GnbRotation.BurstStrike,
            "GNB No Mercy spends Gnashing Fang first, then Burst Strike, respecting unlock levels");

        check(Gcd(St(level:70,cartridges:2,gnashing:true))==GnbRotation.BurstStrike &&
            Gcd(St(level:70,cartridges:1,gnashing:true))==GnbRotation.KeenEdge &&
            Gcd(St(level:70,cartridges:2,gnashing:true,mercyReady:true))==GnbRotation.KeenEdge &&
            Gcd(St(level:70,cartridges:2,gnashing:true,combo:GnbRotation.KeenEdge))==GnbRotation.BrutalShell &&
            Gcd(St(level:70,cartridges:2,gnashing:true,combo:GnbRotation.BrutalShell))==GnbRotation.SolidBarrel &&
            Gcd(St(level:70,cartridges:2,gnashing:true,mercy:0.01f))==GnbRotation.GnashingFang,
            "GNB outside No Mercy holds Gnashing charges, finishes combos and dumps only an overcap cartridge");
        check(Gcd(St(level:70,cartridges:2,gnashing:true,mercyReady:true,combo:GnbRotation.KeenEdge))==GnbRotation.BrutalShell &&
            Gcd(St(level:70,cartridges:2,gnashing:true,mercyReady:true,combo:GnbRotation.BrutalShell))==GnbRotation.SolidBarrel,
            "GNB finishes an in-progress combo even while No Mercy is waiting");

        check(Gcd(St(level:9,area:true))==GnbRotation.KeenEdge &&
            Gcd(St(level:10,area:true))==GnbRotation.DemonSlice &&
            Gcd(St(level:39,area:true,combo:GnbRotation.DemonSlice))==GnbRotation.DemonSlice &&
            Gcd(St(level:40,area:true,combo:GnbRotation.DemonSlice))==GnbRotation.DemonSlaughter &&
            Gcd(St(level:70,area:true,combo:GnbRotation.DemonSlice))==GnbRotation.DemonSlaughter &&
            Gcd(St(level:70,area:true,combo:GnbRotation.DemonSlaughter))==GnbRotation.DemonSlice,
            "GNB area Demon Slice starts at 10 and its finisher Demon Slaughter at 40");
        check(Gcd(St(area:true,step:1,cartridges:0))==GnbRotation.GnashingFang &&
            Gcd(St(area:true,sonic:true,combo:GnbRotation.DemonSlice))==GnbRotation.SonicBreak &&
            Gcd(St(area:true,combo:GnbRotation.DemonSlice,mercy:10f,cartridges:2,gnashing:true))==GnbRotation.DemonSlaughter &&
            Gcd(St(area:true,mercy:10f,cartridges:1,gnashing:true))==GnbRotation.GnashingFang &&
            Gcd(St(area:true,mercy:10f,cartridges:1,gnashing:false))==GnbRotation.BurstStrike &&
            Gcd(St(area:true,cartridges:2,gnashing:true))==GnbRotation.BurstStrike &&
            Gcd(St(area:true,cartridges:2,gnashing:true,mercyReady:true))==GnbRotation.DemonSlice,
            "GNB area keeps the demon combo, but uses level-70 burst/overcap spenders on the primary target");

        check(Ogcds(St(level:1)).Length==0 &&
            Ogcds(St(level:17,bow:true,dz:true,cont:true)).Length==0 &&
            Ogcds(St(level:18,dz:true)).SequenceEqual(new uint[]{GnbRotation.DangerZone}) &&
            Ogcds(St(level:2,mercyReady:true)).SequenceEqual(new uint[]{GnbRotation.NoMercy}) &&
            Ogcds(St(level:61,bow:true,dz:true)).SequenceEqual(new uint[]{GnbRotation.DangerZone}) &&
            Ogcds(St(level:62,bow:true,dz:true)).SequenceEqual(new uint[]{GnbRotation.BowShock,GnbRotation.DangerZone}),
            "GNB oGCD unlock levels: No Mercy 2, Danger Zone 18, Bow Shock 62");
        check(Ogcds(St(level:69,cont:true,mercyReady:true,bow:true,dz:true)).SequenceEqual(new uint[]{
                GnbRotation.NoMercy,GnbRotation.BowShock,GnbRotation.DangerZone}) &&
            Ogcds(St(level:70,cont:true,mercyReady:true,bow:true,dz:true)).SequenceEqual(new uint[]{
                GnbRotation.Continuation,GnbRotation.NoMercy,GnbRotation.BowShock,GnbRotation.DangerZone}) &&
            Ogcds(St(level:70,cont:true,mercy:10f,bow:false,dz:false)).SequenceEqual(new uint[]{GnbRotation.Continuation}) &&
            Ogcds(St(level:70,mercy:10f,mercyReady:true,bow:true,dz:true)).SequenceEqual(new uint[]{
                GnbRotation.BowShock,GnbRotation.DangerZone}) &&
            Ogcds(St(level:100,cont:true,mercyReady:true,bow:true,dz:true)).SequenceEqual(new uint[]{
                GnbRotation.Continuation,GnbRotation.NoMercy,GnbRotation.BowShock,GnbRotation.DangerZone}),
            "GNB Continuation is level-70 only, has first weave priority, and No Mercy never overlaps itself");

        var allowed=new HashSet<uint>{
            GnbRotation.KeenEdge,GnbRotation.BrutalShell,GnbRotation.SolidBarrel,
            GnbRotation.DemonSlice,GnbRotation.DemonSlaughter,GnbRotation.GnashingFang,
            GnbRotation.SavageClaw,GnbRotation.WickedTalon,GnbRotation.BurstStrike,GnbRotation.SonicBreak,
            GnbRotation.NoMercy,GnbRotation.BowShock,GnbRotation.DangerZone,GnbRotation.Continuation,
            GnbRotation.JugularRip,GnbRotation.AbdomenTear,GnbRotation.EyeGouge};
        check(allowed.Count==17 &&
            allowed.Contains(GnbRotation.SavageClaw) && allowed.Contains(GnbRotation.WickedTalon) &&
            !allowed.Contains(16151) && !allowed.Contains(16140) && !allowed.Contains(16163) &&
            !allowed.Contains(16164) && !allowed.Contains(16165) && !allowed.Contains(16166) &&
            !allowed.Contains(16167) && !allowed.Contains(25759),
            "GNB whitelist has only the level-70 damage kit, not Aurora, Camouflage or late skills");

        var outputs=new uint[]{
            GnbRotation.NoMercy,GnbRotation.BowShock,GnbRotation.DangerZone,GnbRotation.Continuation,
            GnbRotation.JugularRip,GnbRotation.AbdomenTear,GnbRotation.EyeGouge};
        check(outputs.All(GnbRotation.IsOffGlobal) &&
            !GnbRotation.IsOffGlobal(GnbRotation.KeenEdge) &&
            !GnbRotation.IsOffGlobal(GnbRotation.SolidBarrel) &&
            !GnbRotation.IsOffGlobal(GnbRotation.GnashingFang) &&
            !GnbRotation.IsOffGlobal(GnbRotation.SonicBreak) &&
            !GnbRotation.IsOffGlobal(GnbRotation.BurstStrike) &&
            GnbRotation.CanWeave(GnbRotation.DangerZone,0.7f,0) &&
            !GnbRotation.CanWeave(GnbRotation.DangerZone,0.69f,0) &&
            GnbRotation.CanWeave(GnbRotation.EyeGouge,1.3f,1) &&
            !GnbRotation.CanWeave(GnbRotation.EyeGouge,1.29f,1) &&
            !GnbRotation.CanWeave(GnbRotation.NoMercy,2f,2) &&
            !GnbRotation.CanWeave(GnbRotation.NoMercy,0f,0) &&
            !GnbRotation.CanWeave(GnbRotation.GnashingFang,2f,0) &&
            GnbRotation.CanUseWeaponskill(false,0) &&
            GnbRotation.CanUseWeaponskill(true,0.05f) &&
            !GnbRotation.CanUseWeaponskill(true,0.06f),
            "GNB timed-weave gates accept every Continuation upgrade but never a weaponskill as an oGCD");

        GnbState[] boundaryStates={
            St(combo:GnbRotation.KeenEdge),St(combo:GnbRotation.BrutalShell),
            St(level:53,sonic:true),St(level:54,sonic:true),
            St(step:1,cartridges:2,gnashing:true),St(step:2,cartridges:0),
            St(mercy:10f,cartridges:2,gnashing:true),St(mercy:10f,cartridges:1,gnashing:false),
            St(cartridges:2,gnashing:true),St(cartridges:2,gnashing:true,mercyReady:true),
            St(area:true,level:9),St(area:true,combo:GnbRotation.DemonSlice),
            St(area:true,sonic:true),St(area:true,mercy:10f,cartridges:1,gnashing:true),
            St(area:true,cartridges:2,gnashing:true),
            St(cont:true,mercyReady:true,bow:true,dz:true)
        };
        check(boundaryStates.All(s =>
                Gcd(s with {Level=100})==Gcd(s with {Level=70}) &&
                Ogcds(s with {Level=100}).SequenceEqual(Ogcds(s with {Level=70}))),
            "GNB clamps native post-70 levels to identical level-70 decisions");

        RunSimulator(false,check,allowed);
        RunSimulator(true,check,allowed);
    }

    private static void RunSimulator(bool area,Action<bool,string> check,HashSet<uint> allowed)
    {
        var sim=new Sim(area);
        var output=new List<uint>();
        int gcdCount=0,operations=0;
        const int targetGcds=96;
        while(gcdCount<targetGcds && operations<3000)
        {
            operations++;
            if(sim.GcdRemaining<=0)
            {
                var state=sim.State();
                var action=GnbRotation.Weaponskill(state);
                check(action!=0,$"GNB {(area?"area":"single")} rotation must never stall");
                if(action==0) return;
                check(GnbRotation.CanUseWeaponskill(false,0),
                    "GNB GCD gate accepts the simulator's ready weaponskill");
                output.Add(sim.ApplyGcd(action));
                sim.GcdRemaining=2.5f;
                sim.Weaves=0;
                sim.Tick(0.5f);
                gcdCount++;
                check(sim.Ammo is >=0 and <=GnbRotation.MaxCartridges && sim.Step is >=0 and <=2,
                    "GNB simulation resources stay inside level-70 gauge limits");
                continue;
            }

            uint next=0;
            foreach(var candidate in GnbRotation.OffGlobals(sim.State()))
                if(GnbRotation.CanWeave(candidate,sim.GcdRemaining,sim.Weaves))
                {
                    next=candidate;
                    break;
                }
            if(next!=0)
            {
                output.Add(sim.ApplyOff(next));
                sim.Weaves++;
                sim.Tick(0.5f);
            }
            else
            {
                var wait=sim.GcdRemaining;
                sim.Tick(wait);
                sim.GcdRemaining=0;
                sim.Weaves=0;
            }
        }
        var mode=area?"area":"single";
        check(gcdCount==targetGcds && operations<3000,$"GNB {mode} simulation reaches its sustained horizon");
        check(output.All(a=>allowed.Contains(a)),$"GNB {mode} simulation stays inside the level-70 whitelist");
        check(sim.Ammo is >=0 and <=2 && sim.Step is >=0 and <=2,
            $"GNB {mode} simulation ends with valid resources");
        check(sim.NoMercies>=4 && sim.BowShocks>=4 && sim.DangerZones>=7 && sim.Continuations>0,
            $"GNB {mode} simulation keeps No Mercy, Bow Shock, Danger Zone and Continuation active");
        check(sim.SonicBreaks>=sim.NoMercies-1 && sim.UnbuffedSonic==0 && sim.Continuations==sim.GnashingSteps,
            $"GNB {mode} simulation uses Sonic Break under No Mercy and never drops a Continuation proc");
        check(output.Contains(GnbRotation.NoMercy) && output.Contains(GnbRotation.BowShock) &&
            output.Contains(GnbRotation.DangerZone) && output.Contains(GnbRotation.SonicBreak) &&
            output.Contains(GnbRotation.GnashingFang) && output.Contains(GnbRotation.SavageClaw) &&
            output.Contains(GnbRotation.WickedTalon) && output.Contains(GnbRotation.BurstStrike),
            $"GNB {mode} simulation demonstrates the full level-70 burst kit");
        if(!area)
        {
            check(output.Contains(GnbRotation.KeenEdge) && output.Contains(GnbRotation.BrutalShell) &&
                output.Contains(GnbRotation.SolidBarrel) && output.Contains(GnbRotation.JugularRip) &&
                output.Contains(GnbRotation.AbdomenTear) && output.Contains(GnbRotation.EyeGouge),
                "GNB single-target simulation uses the basic combo and all three named Continuation hits");
            check(!output.Contains(GnbRotation.DemonSlice) && !output.Contains(GnbRotation.DemonSlaughter),
                "GNB single-target simulation never uses area weaponskills");
        }
        else
        {
            check(output.Contains(GnbRotation.DemonSlice) && output.Contains(GnbRotation.DemonSlaughter),
                "GNB area simulation uses both steps of the Demon Slice combo");
        }
    }

    private sealed class Sim
    {
        private readonly bool _area;
        private uint _combo;
        private int _ammo;
        private int _step;
        private uint _cont;
        private float _noMercyCd;
        private float _noMercyRemaining;
        private float _readyBreak;
        private float _bowCd;
        private float _dzCd;
        private int _gnashingCharges=2;
        private float _gnashingRecharge;
        public float GcdRemaining;
        public int Weaves;
        public int NoMercies;
        public int BowShocks;
        public int DangerZones;
        public int Continuations;
        public int SonicBreaks;
        public int UnbuffedSonic;
        public int GnashingSteps;
        public int Ammo=>_ammo;
        public int Step=>_step;

        public Sim(bool area)
        {
            _area=area;
        }

        public GnbState State()=>new(_area,70,_combo,_ammo,_step,_noMercyRemaining,
            _noMercyCd<=0f,_readyBreak>0f,_gnashingCharges>0,_cont!=0f,_bowCd<=0f,_dzCd<=0f);

        public uint ApplyGcd(uint returned)
        {
            uint action=returned;
            if(returned==GnbRotation.GnashingFang && _step>0)
                action=_step==1?GnbRotation.SavageClaw:GnbRotation.WickedTalon;
            switch(action)
            {
                case GnbRotation.KeenEdge:
                    Expect(_cont==0 && _combo!=GnbRotation.KeenEdge && _combo!=GnbRotation.BrutalShell,
                        "Keen Edge would discard a combo or Continuation");
                    _combo=GnbRotation.KeenEdge;break;
                case GnbRotation.BrutalShell:
                    Expect(_combo==GnbRotation.KeenEdge && _cont==0,"Brutal Shell requires Keen Edge combo");
                    _combo=GnbRotation.BrutalShell;break;
                case GnbRotation.SolidBarrel:
                    Expect(_combo==GnbRotation.BrutalShell && _cont==0,"Solid Barrel requires Brutal Shell combo");
                    _combo=0;GainAmmo();break;
                case GnbRotation.GnashingFang:
                    Expect(_step==0 && _ammo>0 && _gnashingCharges>0 && _cont==0,
                        "Gnashing Fang requires a fresh chain, cartridge, charge and no pending Continuation");
                    _ammo--;_combo=0;UseGnashingCharge();_step=1;_cont=GnbRotation.JugularRip;
                    GnashingSteps++;break;
                case GnbRotation.SavageClaw:
                    Expect(_step==1 && _cont==0,"Savage Claw requires Gnashing Fang step and no pending Continuation");
                    _step=2;_cont=GnbRotation.AbdomenTear;GnashingSteps++;break;
                case GnbRotation.WickedTalon:
                    Expect(_step==2 && _cont==0,"Wicked Talon requires Savage Claw step and no pending Continuation");
                    _step=0;_cont=GnbRotation.EyeGouge;GnashingSteps++;break;
                case GnbRotation.BurstStrike:
                    Expect(_ammo>0 && _cont==0,"Burst Strike requires a cartridge and no pending Continuation");
                    _ammo--;_combo=0;break;
                case GnbRotation.SonicBreak:
                    Expect(_readyBreak>0f && _cont==0,"Sonic Break requires Ready to Break and no pending Continuation");
                    _readyBreak=0f;_combo=0;SonicBreaks++;
                    if(_noMercyRemaining<=0f) UnbuffedSonic++;
                    break;
                case GnbRotation.DemonSlice:
                    Expect(_cont==0,"Demon Slice cannot be used as an oGCD");
                    _combo=GnbRotation.DemonSlice;break;
                case GnbRotation.DemonSlaughter:
                    Expect(_combo==GnbRotation.DemonSlice && _cont==0,
                        "Demon Slaughter requires Demon Slice combo and no pending Continuation");
                    _combo=0;GainAmmo();break;
                default:
                    throw new InvalidOperationException($"Unexpected GNB simulator GCD {action}");
            }
            return action;
        }

        public uint ApplyOff(uint action)
        {
            if(action==GnbRotation.Continuation)
            {
                Expect(_cont!=0,"Continuation without a Ready to Rip/Tear/Gouge proc");
                action=_cont;_cont=0;Continuations++;
            }
            switch(action)
            {
                case GnbRotation.NoMercy:
                    Expect(_noMercyCd<=0f && _noMercyRemaining<=0f,"No Mercy is already cooling down or active");
                    _noMercyCd=60f;_noMercyRemaining=20f;_readyBreak=30f;NoMercies++;break;
                case GnbRotation.BowShock:
                    Expect(_bowCd<=0f,"Bow Shock used before its cooldown");
                    _bowCd=60f;BowShocks++;break;
                case GnbRotation.DangerZone:
                    Expect(_dzCd<=0f,"Danger Zone used before its cooldown");
                    _dzCd=30f;DangerZones++;break;
                case GnbRotation.JugularRip:
                case GnbRotation.AbdomenTear:
                case GnbRotation.EyeGouge:
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected GNB simulator oGCD {action}");
            }
            return action;
        }

        private void GainAmmo()
        {
            Expect(_ammo<GnbRotation.MaxCartridges,"level-70 cartridge overcap");
            _ammo++;
        }

        private void UseGnashingCharge()
        {
            Expect(_gnashingCharges>0,"Gnashing Fang used without a charge");
            _gnashingCharges--;
            if(_gnashingRecharge<=0f) _gnashingRecharge=30f;
        }

        public void Tick(float dt)
        {
            GcdRemaining=MathF.Max(0,GcdRemaining-dt);
            _noMercyCd=MathF.Max(0,_noMercyCd-dt);
            _noMercyRemaining=MathF.Max(0,_noMercyRemaining-dt);
            _readyBreak=MathF.Max(0,_readyBreak-dt);
            _bowCd=MathF.Max(0,_bowCd-dt);
            _dzCd=MathF.Max(0,_dzCd-dt);
            if(_gnashingCharges<2)
            {
                _gnashingRecharge-=dt;
                while(_gnashingCharges<2 && _gnashingRecharge<=0f)
                {
                    _gnashingCharges++;
                    if(_gnashingCharges<2) _gnashingRecharge+=30f;
                    else _gnashingRecharge=0f;
                }
            }
        }

        private static void Expect(bool pass,string context)
        {
            if(!pass) throw new InvalidOperationException("GNB simulator: "+context);
        }
    }
}
