using PyrosBunny.Core;

internal static class DrkChecks
{
    public static void Run(Action<bool,string> check)
    {
        static DrkState St(int level=70,bool area=false,uint combo=0,int blood=0,int mp=4000,
            float darkside=0f,bool darkArts=false,int delirium=0,bool bloodWeapon=false,
            bool buffReady=false,bool saltedReady=false,bool sharedReady=false) =>
            new(area,level,combo,blood,mp,darkside,darkArts,delirium,bloodWeapon,buffReady,saltedReady,sharedReady);
        static uint Gcd(DrkState s)=>DrkRotation.Weaponskill(s);
        static uint[] Og(DrkState s)=>DrkRotation.OffGlobals(s).ToArray();

        check(DrkRotation.MaxLevel==70 && DrkRotation.ManaCost==3000 &&
            DrkRotation.ManaDumpThreshold==8000 && DrkRotation.DarksideRefresh==30f &&
            DrkRotation.DeliriumStatus!=DrkRotation.HighDeliriumStatus,
            "DRK level-70 cap and resource thresholds are explicit");

        check(Gcd(St(level:0))==0 &&
            Gcd(St(level:1))==DrkRotation.HardSlash &&
            Gcd(St(level:70,combo:DrkRotation.HardSlash))==DrkRotation.SyphonStrike &&
            Gcd(St(level:70,combo:DrkRotation.SyphonStrike))==DrkRotation.Souleater &&
            Gcd(St(level:70,combo:DrkRotation.Souleater))==DrkRotation.HardSlash &&
            Gcd(St(level:70,combo:DrkRotation.Unleash))==DrkRotation.HardSlash,
            "DRK single-target 1-2-3 loops and ignores an area combo when switching back");
        check(Gcd(St(level:1,combo:DrkRotation.HardSlash))==DrkRotation.HardSlash &&
            Gcd(St(level:2,combo:DrkRotation.HardSlash))==DrkRotation.SyphonStrike &&
            Gcd(St(level:2,combo:DrkRotation.SyphonStrike))==DrkRotation.HardSlash &&
            Gcd(St(level:25,combo:DrkRotation.SyphonStrike))==DrkRotation.HardSlash &&
            Gcd(St(level:26,combo:DrkRotation.SyphonStrike))==DrkRotation.Souleater,
            "DRK low-level combo stops before Syphon Strike at level 2 and Souleater at level 26");

        check(Gcd(St(level:61,blood:100))==DrkRotation.HardSlash &&
            Gcd(St(level:62,blood:49))==DrkRotation.HardSlash &&
            Gcd(St(level:62,blood:100))==DrkRotation.Bloodspiller &&
            Gcd(St(level:62,blood:50))==DrkRotation.Bloodspiller &&
            Gcd(St(level:70,combo:DrkRotation.HardSlash,blood:50))==DrkRotation.Bloodspiller &&
            Gcd(St(level:70,blood:0,delirium:1))==DrkRotation.Bloodspiller &&
            Gcd(St(level:70,blood:40,delirium:3))==DrkRotation.Bloodspiller,
            "DRK Bloodspiller starts at level 62, respects 50 Blood, and is free while Delirium stacks remain");

        check(Gcd(St(level:5,area:true))==DrkRotation.HardSlash &&
            Gcd(St(level:6,area:true))==DrkRotation.Unleash &&
            Gcd(St(level:39,area:true,combo:DrkRotation.Unleash))==DrkRotation.Unleash &&
            Gcd(St(level:40,area:true,combo:DrkRotation.Unleash))==DrkRotation.StalwartSoul &&
            Gcd(St(level:70,area:true,combo:DrkRotation.StalwartSoul))==DrkRotation.Unleash,
            "DRK Unleash starts at level 6 and Stalwart Soul follows it at level 40");
        check(Gcd(St(level:70,area:true,blood:50))==DrkRotation.Quietus &&
            Gcd(St(level:69,area:true,blood:50))==DrkRotation.Quietus &&
            Gcd(St(level:68,area:true,blood:0,delirium:1))==DrkRotation.Quietus &&
            Gcd(St(level:64,area:true,blood:50))==DrkRotation.Quietus &&
            Gcd(St(level:63,area:true,blood:100))==DrkRotation.Unleash &&
            !DrkRotation.IsOffGlobal(DrkRotation.Quietus) &&
            DrkRotation.IsOffGlobal(DrkRotation.Bloodspiller)==false,
            "DRK area spends Blood with Quietus at 64+ and in Delirium, never with single-target Bloodspiller");
        check(Gcd(St(level:70,area:true,combo:DrkRotation.HardSlash))==DrkRotation.Unleash &&
            Gcd(St(level:70,area:false,combo:DrkRotation.Unleash))==DrkRotation.HardSlash,
            "DRK combo state from one geometry does not leak into the other");

        check(Og(St(level:0,mp:10000,darkArts:true,buffReady:true,saltedReady:true,sharedReady:true)).Length==0,
            "DRK offers no action below level 1");
        check(Og(St(level:70,buffReady:true,saltedReady:true,sharedReady:true))
                .SequenceEqual(new uint[]{DrkRotation.Delirium,DrkRotation.SaltedEarth,
                    DrkRotation.EdgeOfDarkness,DrkRotation.CarveAndSpit}),
            "DRK single-target oGCD priority is Delirium, Salted Earth, Edge, Carve and Spit");
        check(Og(St(level:70,area:true,buffReady:true,saltedReady:true,sharedReady:true))
                .SequenceEqual(new uint[]{DrkRotation.Delirium,DrkRotation.SaltedEarth,
                    DrkRotation.FloodOfDarkness,DrkRotation.AbyssalDrain}),
            "DRK area oGCD priority uses Flood and Abyssal Drain");
        check(Og(St(level:67,buffReady:true,saltedReady:true,sharedReady:true))
                .SequenceEqual(new uint[]{DrkRotation.BloodWeapon,DrkRotation.SaltedEarth,
                    DrkRotation.EdgeOfDarkness,DrkRotation.CarveAndSpit}),
            "DRK below 68 uses Blood Weapon instead of Delirium");

        static uint[] BuffOg(int level,int delirium,bool bloodWeapon,bool ready)=>
            Og(St(level:level,mp:0,darkside:60,delirium:delirium,bloodWeapon:bloodWeapon,buffReady:ready));
        check(BuffOg(34,0,false,true).Length==0 &&
            BuffOg(35,0,false,true).SequenceEqual(new uint[]{DrkRotation.BloodWeapon}) &&
            BuffOg(35,0,true,true).Length==0 &&
            BuffOg(67,0,false,true).SequenceEqual(new uint[]{DrkRotation.BloodWeapon}) &&
            BuffOg(68,0,false,true).SequenceEqual(new uint[]{DrkRotation.Delirium}) &&
            BuffOg(70,1,false,true).Length==0 &&
            BuffOg(70,0,true,true).Length==0 &&
            BuffOg(70,0,false,false).Length==0 &&
            BuffOg(100,0,false,true).SequenceEqual(new uint[]{DrkRotation.Delirium}),
            "DRK grants Blood Weapon at 35, upgrades to Delirium at 68, and never overwrites an active buff");

        static uint[] SaltOg(int level,bool ready)=>Og(St(level:level,mp:0,darkside:60,saltedReady:ready));
        check(SaltOg(51,true).Length==0 &&
            SaltOg(52,true).SequenceEqual(new uint[]{DrkRotation.SaltedEarth}) &&
            SaltOg(52,false).Length==0 &&
            SaltOg(100,true).SequenceEqual(new uint[]{DrkRotation.SaltedEarth}),
            "DRK Salted Earth is offered from level 52 and only while its cooldown is ready");

        static uint[] SharedOg(int level,bool area,bool ready)=>
            Og(St(level:level,area:area,mp:0,darkside:60,sharedReady:ready));
        check(SharedOg(55,false,true).Length==0 &&
            SharedOg(56,false,true).SequenceEqual(new uint[]{DrkRotation.AbyssalDrain}) &&
            SharedOg(56,true,true).SequenceEqual(new uint[]{DrkRotation.AbyssalDrain}) &&
            SharedOg(59,false,true).SequenceEqual(new uint[]{DrkRotation.AbyssalDrain}) &&
            SharedOg(60,false,true).SequenceEqual(new uint[]{DrkRotation.CarveAndSpit}) &&
            SharedOg(60,false,false).Length==0 &&
            SharedOg(60,true,true).SequenceEqual(new uint[]{DrkRotation.AbyssalDrain}) &&
            SharedOg(70,true,true).SequenceEqual(new uint[]{DrkRotation.AbyssalDrain}) &&
            SharedOg(100,false,true).SequenceEqual(new uint[]{DrkRotation.CarveAndSpit}) &&
            SharedOg(100,true,true).SequenceEqual(new uint[]{DrkRotation.AbyssalDrain}),
            "DRK shared 60-second ability is Abyssal Drain at 56-59 and in area, Carve and Spit on single at 60+");

        static uint[] ManaOg(int level,bool area,int mp,float darkside,bool darkArts=false)=>
            Og(St(level:level,area:area,mp:mp,darkside:darkside,darkArts:darkArts));
        check(ManaOg(29,false,10000,0,true).Length==0 &&
            ManaOg(29,true,10000,0,true).Length==0 &&
            ManaOg(30,false,3000,0).SequenceEqual(new uint[]{DrkRotation.FloodOfDarkness}) &&
            ManaOg(30,true,3000,0).SequenceEqual(new uint[]{DrkRotation.FloodOfDarkness}) &&
            ManaOg(39,false,8000,60).SequenceEqual(new uint[]{DrkRotation.FloodOfDarkness}) &&
            ManaOg(40,false,8000,60).SequenceEqual(new uint[]{DrkRotation.EdgeOfDarkness}) &&
            ManaOg(40,true,8000,60).SequenceEqual(new uint[]{DrkRotation.FloodOfDarkness}) &&
            ManaOg(70,false,3000,30).SequenceEqual(new uint[]{DrkRotation.EdgeOfDarkness}) &&
            ManaOg(70,false,2999,0).Length==0 &&
            ManaOg(70,false,7999,30.01f).Length==0 &&
            ManaOg(70,false,8000,60).SequenceEqual(new uint[]{DrkRotation.EdgeOfDarkness}) &&
            ManaOg(70,false,0,60,true).SequenceEqual(new uint[]{DrkRotation.EdgeOfDarkness}) &&
            ManaOg(100,false,8000,60).SequenceEqual(new uint[]{DrkRotation.EdgeOfDarkness}) &&
            ManaOg(100,true,8000,60).SequenceEqual(new uint[]{DrkRotation.FloodOfDarkness}),
            "DRK edge/flood gates cover level 30/40, single/area, Dark Arts proc, 30-second refresh and 8000 MP dump");

        var allowed=new HashSet<uint>{
            DrkRotation.HardSlash,DrkRotation.SyphonStrike,DrkRotation.Souleater,
            DrkRotation.Unleash,DrkRotation.StalwartSoul,DrkRotation.Bloodspiller,DrkRotation.Quietus,
            DrkRotation.BloodWeapon,DrkRotation.Delirium,DrkRotation.SaltedEarth,
            DrkRotation.AbyssalDrain,DrkRotation.CarveAndSpit,DrkRotation.FloodOfDarkness,DrkRotation.EdgeOfDarkness};
        check(allowed.Count==14 &&
            !allowed.Contains(7393) && !allowed.Contains(36928) && !allowed.Contains(36931) &&
            !allowed.Contains(16470) && !allowed.Contains(16471) && !allowed.Contains(8777),
            "DRK whitelist contains only the level-70 offensive GCDs and oGCDs, no TBN/Plunge/Scarlet/Impalement/higher upgrades");
        uint[] offActions={
            DrkRotation.BloodWeapon,DrkRotation.Delirium,DrkRotation.SaltedEarth,
            DrkRotation.AbyssalDrain,DrkRotation.CarveAndSpit,DrkRotation.FloodOfDarkness,DrkRotation.EdgeOfDarkness};
        check(offActions.All(DrkRotation.IsOffGlobal) &&
            new uint[]{DrkRotation.HardSlash,DrkRotation.SyphonStrike,DrkRotation.Souleater,
                DrkRotation.Unleash,DrkRotation.StalwartSoul,DrkRotation.Bloodspiller,DrkRotation.Quietus}
                .All(a=>!DrkRotation.IsOffGlobal(a)) &&
            DrkRotation.CanWeave(DrkRotation.Delirium,0.7f,0) &&
            !DrkRotation.CanWeave(DrkRotation.Delirium,0.69f,0) &&
            DrkRotation.CanWeave(DrkRotation.EdgeOfDarkness,1.3f,1) &&
            !DrkRotation.CanWeave(DrkRotation.EdgeOfDarkness,1.29f,1) &&
            !DrkRotation.CanWeave(DrkRotation.EdgeOfDarkness,2f,2) &&
            !DrkRotation.CanWeave(DrkRotation.Delirium,0f,0) &&
            !DrkRotation.CanWeave(DrkRotation.Bloodspiller,2f,0) &&
            DrkRotation.CanUseWeaponskill(false,0) &&
            DrkRotation.CanUseWeaponskill(true,0.05f) &&
            !DrkRotation.CanUseWeaponskill(true,0.06f),
            "DRK timed-weave gates accept only its oGCDs and enforce 0.7/1.3 remaining GCD with at most two inserts");

        DrkState[] boundaries={
            St(level:70),St(level:70,combo:DrkRotation.HardSlash,blood:49),
            St(level:70,area:true,blood:50),St(level:70,blood:0,delirium:3),
            St(level:70,area:true,buffReady:true,saltedReady:true,sharedReady:true,mp:8000,darkside:60),
            St(level:60,combo:DrkRotation.SyphonStrike),
        };
        check(boundaries.All(s=>
                Gcd(s with {Level=100})==Gcd(s with {Level=70}) &&
                Og(s with {Level=100}).SequenceEqual(Og(s with {Level=70}))),
            "DRK clamps native post-70 levels to identical level-70 GCD and oGCD choices");

        RunSimulator(false,check);
        RunSimulator(true,check);
    }

    private static void RunSimulator(bool area,Action<bool,string> check)
    {
        var sim=new Sim(area);
        var output=new List<uint>();
        var allowed=new HashSet<uint>{
            DrkRotation.HardSlash,DrkRotation.SyphonStrike,DrkRotation.Souleater,
            DrkRotation.Unleash,DrkRotation.StalwartSoul,DrkRotation.Bloodspiller,DrkRotation.Quietus,
            DrkRotation.BloodWeapon,DrkRotation.Delirium,DrkRotation.SaltedEarth,
            DrkRotation.AbyssalDrain,DrkRotation.CarveAndSpit,DrkRotation.FloodOfDarkness,DrkRotation.EdgeOfDarkness};
        int gcdCount=0,operations=0;
        const int targetGcds=96;
        while(gcdCount<targetGcds && operations<3000)
        {
            operations++;
            if(sim.GcdRemaining<=0)
            {
                var state=sim.State();
                var action=DrkRotation.Weaponskill(state);
                check(action!=0,$"DRK {(area?"area":"single")} rotation must never stall");
                if(action==0) return;
                check(DrkRotation.CanUseWeaponskill(false,0),"DRK GCD gate accepts the simulator's ready weaponskill");
                output.Add(action);
                sim.ApplyGcd(action);
                sim.GcdRemaining=2.5f;
                sim.Weaves=0;
                sim.Tick(0.5f);
                gcdCount++;
                check(sim.Invariant(),"DRK simulation resources stay inside gauge limits");
                continue;
            }

            uint next=0;
            foreach(var candidate in DrkRotation.OffGlobals(sim.State()))
                if(DrkRotation.CanWeave(candidate,sim.GcdRemaining,sim.Weaves) && sim.CooldownReady(candidate))
                {
                    next=candidate;
                    break;
                }
            if(next!=0)
            {
                output.Add(next);
                sim.ApplyOff(next);
                check(sim.Invariant(),"DRK simulation resources stay valid after an oGCD");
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
        check(gcdCount==targetGcds && operations<3000,"DRK simulation reaches its sustained rotation horizon");
        check(output.All(a=>allowed.Contains(a)),"DRK simulation stays inside the level-70 offensive whitelist");
        check(sim.DeliriumUses>=3 && sim.SaltedUses>=2 && sim.SharedUses>=2,
            "DRK sustained rotation reuses Delirium, Salted Earth and the shared 60-second ability");
        check(sim.ManaUses>=3 && sim.DarksideApplications>=3,
            "DRK sustained rotation repeatedly spends mana and re-applies Darkside");
        check(!sim.DarksideDropped,
            $"DRK {(area?"area":"single")} sustained rotation never lets Darkside expire after the first application (at {gcdCount} GCDs, mana uses {sim.ManaUses}, shared {sim.SharedUses})");
        if(!area)
        {
            check(output.Contains(DrkRotation.HardSlash) && output.Contains(DrkRotation.SyphonStrike) &&
                output.Contains(DrkRotation.Souleater) && output.Contains(DrkRotation.Bloodspiller),
                "DRK single rotation uses the full combo and Bloodspiller");
            check(output.Contains(DrkRotation.EdgeOfDarkness) && output.Contains(DrkRotation.CarveAndSpit) &&
                !output.Contains(DrkRotation.FloodOfDarkness) && !output.Contains(DrkRotation.AbyssalDrain),
                "DRK single rotation uses Edge and Carve and Spit, never area spenders");
            check(sim.BloodspillerUses>=8,"DRK single rotation repeatedly consumes Blood with Bloodspiller");
            check(output.All(a=>a is not DrkRotation.Unleash and not DrkRotation.StalwartSoul and not DrkRotation.Quietus),
                "DRK single simulation never falls back to area weaponskills");
        }
        else
        {
            check(output.Contains(DrkRotation.Unleash) && output.Contains(DrkRotation.StalwartSoul) &&
                output.Contains(DrkRotation.Quietus),
                "DRK area rotation uses Unleash, Stalwart Soul and Quietus");
            check(output.Contains(DrkRotation.FloodOfDarkness) && output.Contains(DrkRotation.AbyssalDrain) &&
                !output.Contains(DrkRotation.EdgeOfDarkness) && !output.Contains(DrkRotation.CarveAndSpit),
                "DRK area rotation uses Flood and Abyssal Drain, never single-target spenders");
            check(sim.QuietusUses>=8,"DRK area rotation repeatedly consumes Blood with Quietus");
            check(output.All(a=>a is not DrkRotation.HardSlash and not DrkRotation.SyphonStrike and
                not DrkRotation.Souleater and not DrkRotation.Bloodspiller),
                "DRK area simulation never falls back to single-target weaponskills");
        }
    }

    private sealed class Sim
    {
        private readonly bool _area;
        private uint _combo;
        private int _blood;
        private int _mp;
        private float _darkside;
        private int _deliriumStacks;
        private int _bwStacks;
        private float _buffTimer;
        private float _buffCooldown;
        private float _saltedCooldown;
        private float _sharedCooldown;
        private float _edgeRecast;
        private bool _everDarkside;
        public float GcdRemaining;
        public int Weaves;
        public int DeliriumUses;
        public int SaltedUses;
        public int ManaUses;
        public int SharedUses;
        public int BloodspillerUses;
        public int QuietusUses;
        public int DarksideApplications;
        public bool DarksideDropped;

        public Sim(bool area)
        {
            _area=area;
            _mp=10000;
        }

        public DrkState State()=>new(_area,100,_combo,_blood,_mp,_darkside,false,_deliriumStacks,
            _bwStacks>0,_buffCooldown<=0f,_saltedCooldown<=0f,_sharedCooldown<=0f);

        public bool Invariant()=>_blood is >=0 and <=100 && _mp is >=0 and <=10000 &&
            _darkside is >=0f and <=60f && _deliriumStacks is >=0 and <=3 &&
            _bwStacks is >=0 and <=3;

        public bool CooldownReady(uint action)=>action switch
        {
            DrkRotation.Delirium or DrkRotation.BloodWeapon=>_buffCooldown<=0f,
            DrkRotation.SaltedEarth=>_saltedCooldown<=0f,
            DrkRotation.AbyssalDrain or DrkRotation.CarveAndSpit=>_sharedCooldown<=0f,
            DrkRotation.EdgeOfDarkness or DrkRotation.FloodOfDarkness=>_edgeRecast<=0f,
            _=>false
        };

        private void GainBlood(int amount)=>_blood=Math.Min(100,_blood+amount);
        private void GainMana(int amount)=>_mp=Math.Min(10000,_mp+amount);

        public void Tick(float dt)
        {
            GcdRemaining=Math.Max(0,GcdRemaining-dt);
            _buffCooldown=Math.Max(0,_buffCooldown-dt);
            _saltedCooldown=Math.Max(0,_saltedCooldown-dt);
            _sharedCooldown=Math.Max(0,_sharedCooldown-dt);
            _edgeRecast=Math.Max(0,_edgeRecast-dt);
            if(_buffTimer>0f)
            {
                _buffTimer-=dt;
                if(_buffTimer<=0f)
                {
                    _buffTimer=0f;
                    _bwStacks=0;
                    _deliriumStacks=0;
                }
            }
            if(_darkside>0f)
            {
                _darkside=Math.Max(0,_darkside-dt);
                if(_darkside<=0f && _everDarkside) DarksideDropped=true;
            }
        }

        public void ApplyGcd(uint action)
        {
            bool free=false;
            switch(action)
            {
                case DrkRotation.HardSlash: _combo=DrkRotation.HardSlash; GainBlood(10); break;
                case DrkRotation.SyphonStrike: _combo=DrkRotation.SyphonStrike; GainBlood(10); GainMana(1000); break;
                case DrkRotation.Souleater: _combo=0; GainBlood(20); break;
                case DrkRotation.Unleash: _combo=DrkRotation.Unleash; GainBlood(10); break;
                case DrkRotation.StalwartSoul: _combo=0; GainBlood(20); GainMana(1000); break;
                case DrkRotation.Bloodspiller:
                case DrkRotation.Quietus:
                    if(_deliriumStacks>0)
                    {
                        _deliriumStacks--;
                        free=true;
                        GainMana(400);
                    }
                    else _blood-=50;
                    _combo=0;
                    if(action==DrkRotation.Bloodspiller) BloodspillerUses++;
                    else QuietusUses++;
                    break;
                default: throw new InvalidOperationException($"Unexpected DRK simulator GCD {action}");
            }
            if(_bwStacks>0)
            {
                _bwStacks--;
                GainBlood(10);
                GainMana(free?400:400);
            }
        }

        public void ApplyOff(uint action)
        {
            switch(action)
            {
                case DrkRotation.Delirium:
                    _deliriumStacks=3;
                    _bwStacks=3;
                    _buffTimer=15f;
                    _buffCooldown=60f;
                    DeliriumUses++;
                    break;
                case DrkRotation.BloodWeapon:
                    _bwStacks=3;
                    _buffTimer=15f;
                    _buffCooldown=60f;
                    break;
                case DrkRotation.SaltedEarth:
                    _saltedCooldown=90f;
                    SaltedUses++;
                    break;
                case DrkRotation.EdgeOfDarkness:
                case DrkRotation.FloodOfDarkness:
                    _mp-=3000;
                    _darkside=Math.Min(60f,_darkside+30f);
                    _everDarkside=true;
                    _edgeRecast=1f;
                    ManaUses++;
                    DarksideApplications++;
                    break;
                case DrkRotation.CarveAndSpit:
                case DrkRotation.AbyssalDrain:
                    _sharedCooldown=60f;
                    GainMana(600);
                    SharedUses++;
                    break;
                default: throw new InvalidOperationException($"Unexpected DRK simulator oGCD {action}");
            }
        }
    }
}
