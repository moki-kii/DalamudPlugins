using PyrosBunny.Core;

internal static class RprChecks
{
    public static void Run(Action<bool,string> check)
    {
        static RprState St(int level=70,bool area=false,uint combo=0,int soul=0,int reaver=0,
            bool eGib=false,bool eGal=false,float dot=30f,bool soulReady=false,bool avatarReady=false) =>
            new(area,level,combo,soul,reaver,eGib,eGal,dot,soulReady,avatarReady);
        static uint Gcd(RprState s)=>RprRotation.Weaponskill(s);
        static uint[] Ogcds(RprState s)=>RprRotation.OffGlobals(s).ToArray();

        check(RprRotation.MaxLevel==70,"RPR level-70 bunny cap is 70");
        check(Gcd(St())==RprRotation.Slice &&
            Gcd(St(combo:RprRotation.Slice))==RprRotation.WaxingSlice &&
            Gcd(St(combo:RprRotation.WaxingSlice))==RprRotation.InfernalSlice &&
            Gcd(St(combo:RprRotation.InfernalSlice))==RprRotation.Slice,
            "RPR single-target 1-2-3 finishes and starts a fresh combo");
        check(Gcd(St(level:1))==RprRotation.Slice &&
            Gcd(St(level:1,combo:RprRotation.Slice))==RprRotation.Slice &&
            Gcd(St(level:4,combo:RprRotation.Slice))==RprRotation.Slice &&
            Gcd(St(level:5,combo:RprRotation.Slice))==RprRotation.WaxingSlice &&
            Gcd(St(level:5,combo:RprRotation.WaxingSlice))==RprRotation.Slice &&
            Gcd(St(level:29,combo:RprRotation.WaxingSlice))==RprRotation.Slice &&
            Gcd(St(level:30,combo:RprRotation.Slice))==RprRotation.WaxingSlice &&
            Gcd(St(level:30,combo:RprRotation.WaxingSlice))==RprRotation.InfernalSlice,
            "RPR low-level combo respects Waxing Slice 5 and Infernal Slice 30");

        check(Gcd(St(level:9,dot:0))==RprRotation.Slice &&
            Gcd(St(level:10,dot:0))==RprRotation.ShadowOfDeath &&
            Gcd(St(dot:0))==RprRotation.ShadowOfDeath &&
            Gcd(St(dot:12f))==RprRotation.ShadowOfDeath &&
            Gcd(St(dot:12.01f))==RprRotation.Slice,
            "RPR Shadow of Death starts at level 10 and refreshes at 12 seconds or less");
        check(Gcd(St(combo:RprRotation.Slice,dot:5.1f))==RprRotation.ShadowOfDeath &&
            Gcd(St(combo:RprRotation.Slice,dot:5.3f))==RprRotation.WaxingSlice &&
            Gcd(St(combo:RprRotation.WaxingSlice,dot:2.6f))==RprRotation.ShadowOfDeath &&
            Gcd(St(combo:RprRotation.WaxingSlice,dot:2.8f))==RprRotation.InfernalSlice &&
            Gcd(St(combo:RprRotation.Slice,dot:12f))==RprRotation.WaxingSlice,
            "RPR finishes a safe combo first, even inside the refresh window, but clips it when the DoT would drop");

        check(Gcd(St(reaver:2,dot:30f))==RprRotation.Gibbet &&
            Gcd(St(reaver:2,eGib:true,dot:30f))==RprRotation.Gibbet &&
            Gcd(St(reaver:2,eGal:true,dot:30f))==RprRotation.Gallows &&
            Gcd(St(reaver:1,eGal:true,dot:30f))==RprRotation.Gallows &&
            Gcd(St(reaver:2,eGib:true,eGal:true,dot:30f))==RprRotation.Gibbet &&
            Gcd(St(level:69,reaver:2,dot:30f))==RprRotation.Slice &&
            Gcd(St(level:69,eGal:true,reaver:2,dot:30f))==RprRotation.Slice,
            "RPR Soul Reaver spends Gibbet/Gallows only at level 70 and follows Enhanced procs");
        check(Gcd(St(combo:RprRotation.Slice,reaver:2,dot:30f))==RprRotation.WaxingSlice &&
            Gcd(St(combo:RprRotation.WaxingSlice,reaver:2,dot:30f))==RprRotation.InfernalSlice &&
            Gcd(St(combo:0,reaver:2,dot:30f))==RprRotation.Gibbet,
            "RPR does not interrupt a Slice combo with Soul Reaver weaponskills");

        check(Gcd(St(level:24,area:true))==RprRotation.Slice &&
            Gcd(St(level:25,area:true))==RprRotation.SpinningScythe &&
            Gcd(St(level:44,area:true,combo:RprRotation.SpinningScythe))==RprRotation.SpinningScythe &&
            Gcd(St(level:45,area:true,combo:RprRotation.SpinningScythe))==RprRotation.NightmareScythe &&
            Gcd(St(level:70,area:true,combo:RprRotation.NightmareScythe))==RprRotation.SpinningScythe,
            "RPR area combo starts at 25 and Nightmare Scythe replaces the repeat at 45");
        check(Gcd(St(level:34,area:true,dot:0))==RprRotation.SpinningScythe &&
            Gcd(St(level:35,area:true,dot:0))==RprRotation.WhorlOfDeath &&
            Gcd(St(level:70,area:true,dot:12f))==RprRotation.WhorlOfDeath &&
            Gcd(St(level:70,area:true,dot:12.01f))==RprRotation.SpinningScythe &&
            Gcd(St(level:70,area:true,combo:RprRotation.SpinningScythe,dot:1f))==RprRotation.WhorlOfDeath &&
            Gcd(St(level:70,area:true,combo:RprRotation.SpinningScythe,dot:5f))==RprRotation.NightmareScythe,
            "RPR Whorl of Death starts at 35 and respects the same safe-combo refresh rule");
        check(Gcd(St(area:true,reaver:2,dot:30f))==RprRotation.Guillotine &&
            Gcd(St(level:69,area:true,reaver:2,dot:30f))==RprRotation.SpinningScythe &&
            Gcd(St(level:70,area:true,combo:RprRotation.SpinningScythe,reaver:2,dot:30f))==RprRotation.NightmareScythe &&
            Gcd(St(level:70,area:true,combo:RprRotation.SpinningScythe,reaver:2,dot:1f))==RprRotation.WhorlOfDeath,
            "RPR Guillotine is level-70 only and comes after the current area combo");

        check(Ogcds(St(level:49,soul:100,soulReady:true,avatarReady:true)).Length==0 &&
            Ogcds(St(level:50,soul:49,avatarReady:true)).SequenceEqual(Array.Empty<uint>()) &&
            Ogcds(St(level:50,soul:50)).SequenceEqual(Array.Empty<uint>()) &&
            Ogcds(St(level:50,soul:50,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.BloodStalk}) &&
            Ogcds(St(level:50,area:true,soul:50,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.BloodStalk}) &&
            Ogcds(St(level:54,area:true,soul:50,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.BloodStalk}) &&
            Ogcds(St(level:55,area:true,soul:50,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.GrimSwathe}),
            "RPR avatar spend starts at 50; Grim Swathe replaces Blood Stalk in area at 55");
        check(Ogcds(St(soul:50,eGib:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.UnveiledGibbet}) &&
            Ogcds(St(soul:50,eGal:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.UnveiledGallows}) &&
            Ogcds(St(soul:50,eGib:true,eGal:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.UnveiledGibbet}) &&
            Ogcds(St(level:69,soul:50,eGib:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.BloodStalk}) &&
            Ogcds(St(area:true,soul:50,eGib:true,eGal:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.GrimSwathe}),
            "RPR uses matching Unveiled strike at 70, never below 70 and never over area Grim Swathe");
        check(Ogcds(St(level:70,reaver:1,soul:100,avatarReady:true)).Length==0 &&
            Ogcds(St(level:70,reaver:2,soul:50,soulReady:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}) &&
            Ogcds(St(level:69,reaver:2,soul:50,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.BloodStalk}),
            "RPR holds avatar spend while a level-70 Reaver stack still needs consuming");

        check(Ogcds(St(level:59,soulReady:true)).Length==0 &&
            Ogcds(St(level:60,soulReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}) &&
            Ogcds(St(level:60,soul:50,soulReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}) &&
            Ogcds(St(level:60,soul:51,soulReady:true)).Length==0 &&
            Ogcds(St(level:60,soulReady:false)).Length==0 &&
            Ogcds(St(level:64,area:true,soulReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}) &&
            Ogcds(St(level:65,area:true,soulReady:true)).SequenceEqual(new uint[]{RprRotation.SoulScythe}) &&
            Ogcds(St(level:65,area:false,soulReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}),
            "RPR Soul builder starts at 60, never overcaps above 50, and uses Soul Scythe only in area at 65+");
        check(Ogcds(St(soul:50,soulReady:true,avatarReady:true)).SequenceEqual(new uint[]{
                RprRotation.BloodStalk,RprRotation.SoulSlice}),
            "RPR at 50 Soul offers avatar spend before the second-charge Soul builder");
        check(Ogcds(St(soul:40,soulReady:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}),
            "RPR at 40 Soul only tops up with the builder because the avatar still needs 50");
        check(Ogcds(St(soul:0,soulReady:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.SoulSlice}) &&
            Ogcds(St(soul:90,soulReady:true,avatarReady:true)).SequenceEqual(new uint[]{RprRotation.BloodStalk}) &&
            Ogcds(St(soul:90,soulReady:true,avatarReady:false)).Length==0 &&
            Ogcds(St(area:true,soul:50,soulReady:true,avatarReady:true)).SequenceEqual(new uint[]{
                RprRotation.GrimSwathe,RprRotation.SoulScythe}),
            "RPR holds the Soul builder above 50 and uses area avatar/Soul Scythe in area mode");

        var allowed=new HashSet<uint>{RprRotation.Slice,RprRotation.WaxingSlice,RprRotation.InfernalSlice,
            RprRotation.SpinningScythe,RprRotation.NightmareScythe,RprRotation.ShadowOfDeath,RprRotation.WhorlOfDeath,
            RprRotation.SoulSlice,RprRotation.SoulScythe,RprRotation.Gibbet,RprRotation.Gallows,RprRotation.Guillotine,
            RprRotation.BloodStalk,RprRotation.UnveiledGibbet,RprRotation.UnveiledGallows,RprRotation.GrimSwathe};
        check(allowed.Count==16 &&
            !allowed.Contains(24378+8) && !allowed.Contains(24394) && !allowed.Contains(24401) &&
            !allowed.Contains(24402) && !allowed.Contains(24404) && !allowed.Contains(24405),
            "RPR whitelist has exactly the level-70 damage kit, no Shadowstep/Ingress/Crest or late skills");

        check(RprRotation.IsOffGlobal(RprRotation.SoulSlice) &&
            RprRotation.IsOffGlobal(RprRotation.SoulScythe) &&
            RprRotation.IsOffGlobal(RprRotation.BloodStalk) &&
            RprRotation.IsOffGlobal(RprRotation.UnveiledGibbet) &&
            RprRotation.IsOffGlobal(RprRotation.UnveiledGallows) &&
            RprRotation.IsOffGlobal(RprRotation.GrimSwathe) &&
            !RprRotation.IsOffGlobal(RprRotation.Slice) &&
            !RprRotation.IsOffGlobal(RprRotation.Gibbet) &&
            !RprRotation.IsOffGlobal(RprRotation.Guillotine) &&
            RprRotation.CanWeave(RprRotation.SoulSlice,0.7f,0) &&
            !RprRotation.CanWeave(RprRotation.SoulSlice,0.69f,0) &&
            RprRotation.CanWeave(RprRotation.BloodStalk,1.3f,1) &&
            !RprRotation.CanWeave(RprRotation.BloodStalk,1.29f,1) &&
            !RprRotation.CanWeave(RprRotation.BloodStalk,2f,2) &&
            !RprRotation.CanWeave(RprRotation.BloodStalk,0f,0) &&
            !RprRotation.CanWeave(RprRotation.Gibbet,2f,0) &&
            RprRotation.CanUseWeaponskill(false,0) &&
            RprRotation.CanUseWeaponskill(true,0.05f) &&
            !RprRotation.CanUseWeaponskill(true,0.06f),
            "RPR timed-weave, resource and GCD gates match the level-70 kit");

        RprState[] boundaryStates={
            St(),St(combo:RprRotation.WaxingSlice,dot:5f),
            St(reaver:2,eGal:true,dot:30f),
            St(area:true,reaver:2,dot:1f),
            St(soul:50,soulReady:true,avatarReady:true,eGib:true),
            St(area:true,soul:50,soulReady:true,avatarReady:true)
        };
        check(boundaryStates.All(s =>
                Gcd(s with {Level=100})==Gcd(s with {Level=70}) &&
                Ogcds(s with {Level=100}).SequenceEqual(Ogcds(s with {Level=70}))),
            "RPR clamps native post-70 levels to the same level-70 decisions");

        RunSimulator(false,check);
        RunSimulator(true,check);
    }

    private static void RunSimulator(bool area,Action<bool,string> check)
    {
        var sim=new Sim(area);
        var allowed=new HashSet<uint>{RprRotation.Slice,RprRotation.WaxingSlice,RprRotation.InfernalSlice,
            RprRotation.SpinningScythe,RprRotation.NightmareScythe,RprRotation.ShadowOfDeath,RprRotation.WhorlOfDeath,
            RprRotation.SoulSlice,RprRotation.SoulScythe,RprRotation.Gibbet,RprRotation.Gallows,RprRotation.Guillotine,
            RprRotation.BloodStalk,RprRotation.UnveiledGibbet,RprRotation.UnveiledGallows,RprRotation.GrimSwathe};
        var output=new List<uint>();
        int gcdCount=0, operations=0;
        const int targetGcds=96;
        bool dotHeld=true;
        while(gcdCount<targetGcds && operations<2000)
        {
            operations++;
            if(sim.GcdRemaining<=0)
            {
                var state=sim.State();
                var action=RprRotation.Weaponskill(state);
                check(action!=0,$"RPR {(area?"area":"single")} rotation must never stall");
                if(action==0) return;
                check(RprRotation.CanUseWeaponskill(false,0),"RPR GCD gate accepts the simulator's ready weaponskill");
                output.Add(action);
                sim.ApplyGcd(action);
                sim.GcdRemaining=2.5f;
                sim.Weaves=0;
                sim.Tick(0.5f);
                gcdCount++;
                if(sim.Dot<=0) dotHeld=false;
                check(sim.Soul is >=0 and <=100 && sim.ReaverStacks is >=0 and <=2,
                    "RPR simulation resources stay inside gauge limits");
                continue;
            }

            uint next=0;
            foreach(var candidate in RprRotation.OffGlobals(sim.State()))
                if(RprRotation.CanWeave(candidate,sim.GcdRemaining,sim.Weaves))
                {
                    next=candidate;
                    break;
                }
            if(next!=0)
            {
                output.Add(next);
                sim.ApplyOff(next);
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
            if(sim.Dot<=0) dotHeld=false;
        }
        check(gcdCount==targetGcds && operations<2000,"RPR simulation reaches its sustained rotation horizon");
        check(dotHeld,"RPR simulation keeps Death's Design alive after every tick");
        check(output.All(a=>allowed.Contains(a)),"RPR simulation stays inside the level-70 whitelist");
        check(sim.DotApplications>=6,"RPR simulation refreshes Death's Design repeatedly");
        check(sim.AvatarUses>=6 && sim.SoulBuilderUses>=6,
            "RPR simulation repeatedly spends Soul through both avatar and Soul builder");
        if(!area)
        {
            check(output.Contains(RprRotation.ShadowOfDeath) && output.Contains(RprRotation.Gibbet) &&
                output.Contains(RprRotation.Gallows) && output.Contains(RprRotation.InfernalSlice) &&
                output.Contains(RprRotation.WaxingSlice),
                "RPR single-target rotation uses the DoT, full combo and both Reaver finishers");
            check(output.Contains(RprRotation.UnveiledGibbet) || output.Contains(RprRotation.UnveiledGallows),
                "RPR sustained single-target rotation turns an Enhanced proc into an empowered avatar strike");
        }
        else
        {
            check(output.Contains(RprRotation.WhorlOfDeath) && output.Contains(RprRotation.NightmareScythe) &&
                output.Contains(RprRotation.Guillotine) && output.Contains(RprRotation.GrimSwathe) &&
                output.Contains(RprRotation.SoulScythe),
                "RPR area rotation uses Whorl, Nightmare, Guillotine, Grim Swathe and Soul Scythe");
            check(output.All(a=>a is RprRotation.WhorlOfDeath or RprRotation.SpinningScythe or
                RprRotation.NightmareScythe or RprRotation.Guillotine or RprRotation.GrimSwathe or RprRotation.SoulScythe),
                "RPR area simulation never falls back to single-target weaponskills or Soul Slice");
        }
    }

    private sealed class Sim
    {
        private readonly bool _area;
        private uint _combo;
        private int _soul;
        private int _reaver;
        private bool _eGib,_eGal;
        private int _soulCharges=2;
        private float _soulRecharge;
        private float _avatarCooldown;
        public float GcdRemaining;
        public float Dot;
        public int Weaves;
        public int DotApplications;
        public int AvatarUses;
        public int SoulBuilderUses;
        public int Soul=>_soul;
        public int ReaverStacks=>_reaver;
        public Sim(bool area)
        {
            _area=area;
        }

        public RprState State()=>new(_area,70,_combo,_soul,_reaver,_eGib,_eGal,Dot,
            _soulCharges>0,_avatarCooldown<=0f);

        public void ApplyGcd(uint action)
        {
            switch(action)
            {
                case RprRotation.Slice: _combo=RprRotation.Slice; GainSoul(10); break;
                case RprRotation.WaxingSlice: _combo=RprRotation.WaxingSlice; GainSoul(10); break;
                case RprRotation.InfernalSlice: _combo=0; GainSoul(10); break;
                case RprRotation.SpinningScythe: _combo=RprRotation.SpinningScythe; GainSoul(10); break;
                case RprRotation.NightmareScythe: _combo=0; GainSoul(10); break;
                case RprRotation.ShadowOfDeath:
                case RprRotation.WhorlOfDeath:
                    _combo=0; Dot=Math.Min(60f,Dot+30f); DotApplications++; break;
                case RprRotation.Gibbet:
                    _combo=0; _reaver=Math.Max(0,_reaver-1); _eGib=false; _eGal=true; break;
                case RprRotation.Gallows:
                    _combo=0; _reaver=Math.Max(0,_reaver-1); _eGal=false; _eGib=true; break;
                case RprRotation.Guillotine:
                    _combo=0; _reaver=Math.Max(0,_reaver-1); break;
                default: throw new InvalidOperationException($"Unexpected RPR simulator GCD {action}");
            }
        }

        public void ApplyOff(uint action)
        {
            switch(action)
            {
                case RprRotation.SoulSlice:
                case RprRotation.SoulScythe:
                    UseCharge(); GainSoul(50); SoulBuilderUses++; break;
                case RprRotation.BloodStalk:
                case RprRotation.UnveiledGibbet:
                case RprRotation.UnveiledGallows:
                case RprRotation.GrimSwathe:
                    if(_reaver>0) _reaver=1; else _reaver=2;
                    if(action==RprRotation.UnveiledGibbet) _eGib=false;
                    if(action==RprRotation.UnveiledGallows) _eGal=false;
                    _soul-=50; _avatarCooldown=10f; AvatarUses++; break;
                default: throw new InvalidOperationException($"Unexpected RPR simulator oGCD {action}");
            }
        }

        private void GainSoul(int value)=>_soul=Math.Min(100,_soul+value);

        private void UseCharge()
        {
            if(_soulCharges<=0) throw new InvalidOperationException("RPR simulator used missing Soul charge");
            _soulCharges--;
            if(_soulRecharge<=0f) _soulRecharge=30f;
        }

        public void Tick(float dt)
        {
            GcdRemaining=MathF.Max(0,GcdRemaining-dt);
            Dot=MathF.Max(0,Dot-dt);
            _avatarCooldown=MathF.Max(0,_avatarCooldown-dt);
            if(_soulCharges<2)
            {
                _soulRecharge-=dt;
                while(_soulCharges<2 && _soulRecharge<=0f)
                {
                    _soulCharges++;
                    if(_soulCharges<2) _soulRecharge+=30f;
                    else _soulRecharge=0f;
                }
            }
        }
    }
}
