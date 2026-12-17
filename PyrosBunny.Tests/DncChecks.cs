using PyrosBunny.Core;

internal static class DncChecks
{
    public static void Run(Action<bool,string> check)
    {
        static DncState St(bool area=false,int level=70,uint combo=0,bool dancing=false,
            bool techDance=false,int completed=0,uint next=0,bool stepReady=false,
            bool finishReady=false,int feathers=0,bool symmetry=false,bool flow=false,
            bool threefold=false,bool stdReady=false,bool techReady=false,
            bool devilReady=false,bool fd3Ready=false,bool fdReady=false,
            bool techActive=false) =>
            new(area,level,combo,dancing,techDance,completed,next,stepReady,finishReady,
                feathers,symmetry,flow,threefold,stdReady,techReady,devilReady,
                fd3Ready,fdReady,techActive);
        static uint Gcd(DncState s)=>DncRotation.Weaponskill(s);
        static uint[] Off(DncState s)=>DncRotation.OffGlobals(s).ToArray();

        check(DncRotation.MaxLevel==70 &&
            DncRotation.Cascade==15989 && DncRotation.Fountain==15990 &&
            DncRotation.ReverseCascade==15991 && DncRotation.Fountainfall==15992 &&
            DncRotation.Windmill==15993 && DncRotation.Bladeshower==15994 &&
            DncRotation.RisingWindmill==15995 && DncRotation.Bloodshower==15996 &&
            DncRotation.StandardStep==15997 && DncRotation.TechnicalStep==15998 &&
            DncRotation.Emboite==15999 && DncRotation.Entrechat==16000 &&
            DncRotation.Jete==16001 && DncRotation.Pirouette==16002 &&
            DncRotation.StandardFinish==16003 && DncRotation.TechnicalFinish==16004 &&
            DncRotation.FanDance==16007 && DncRotation.FanDanceII==16008 &&
            DncRotation.FanDanceIII==16009 && DncRotation.Devilment==16011 &&
            DncRotation.SilkenSymmetryStatus==2693 &&
            DncRotation.SilkenFlowStatus==2694 &&
            DncRotation.ThreefoldFanDanceStatus==1820 &&
            DncRotation.TechnicalFinishStatus==1822,
            "DNC level-70 actions, dance steps, finishes, statuses and cap");
        check(!DncRotation.IsGcdAction(16005) && !DncRotation.IsGcdAction(16013) &&
            !DncRotation.IsGcdAction(DncRotation.FanDanceIII) &&
            !DncRotation.IsOffGlobal(DncRotation.StandardStep) &&
            !DncRotation.IsOffGlobal(16010),
            "DNC excludes Saber Dance, Flourish, En Avant and misclassified actions");

        check(Gcd(St(level:0,techReady:true,stdReady:true))==0 &&
            Gcd(St(level:-1,area:true,flow:true,symmetry:true))==0,
            "DNC requests nothing below level one");
        check(Gcd(St(level:1))==DncRotation.Cascade &&
            Gcd(St(level:1,combo:DncRotation.Cascade))==DncRotation.Cascade,
            "DNC starts with Cascade and Fountain is unavailable below level two");
        check(Gcd(St(level:2,combo:DncRotation.Cascade))==DncRotation.Fountain &&
            Gcd(St(level:2))==DncRotation.Cascade &&
            Gcd(St(level:2,area:true))==DncRotation.Cascade,
            "DNC alternates Cascade and Fountain before area weaponskills unlock");
        check(Gcd(St(level:19,symmetry:true))==DncRotation.Cascade &&
            Gcd(St(level:20,symmetry:true))==DncRotation.ReverseCascade &&
            Gcd(St(level:39,flow:true))==DncRotation.Cascade &&
            Gcd(St(level:40,flow:true))==DncRotation.Fountainfall &&
            Gcd(St(level:40,flow:true,symmetry:true))==DncRotation.Fountainfall,
            "DNC single-target procs unlock at 20/40 and spend the stronger Flow first");
        check(Gcd(St(level:70,symmetry:true,flow:true))==DncRotation.Fountainfall &&
            Gcd(St(level:70,combo:DncRotation.Fountain,flow:true))==DncRotation.Fountainfall &&
            Gcd(St(level:100,combo:DncRotation.Cascade))==DncRotation.Fountain,
            "DNC procs override the combo and native levels above 70 use the same kit");

        check(Gcd(St(area:true,level:14))==DncRotation.Cascade &&
            Gcd(St(area:true,level:15))==DncRotation.Windmill &&
            Gcd(St(area:true,level:25))==DncRotation.Windmill &&
            Gcd(St(area:true,level:25,combo:DncRotation.Windmill))==DncRotation.Bladeshower &&
            Gcd(St(area:true,level:24,combo:DncRotation.Windmill))==DncRotation.Windmill,
            "DNC Windmill unlocks at 15 and its Bladeshower follow-up at 25");
        check(Gcd(St(area:true,level:34,symmetry:true))==DncRotation.Windmill &&
            Gcd(St(area:true,level:35,symmetry:true))==DncRotation.RisingWindmill &&
            Gcd(St(area:true,level:44,flow:true))==DncRotation.Windmill &&
            Gcd(St(area:true,level:45,flow:true))==DncRotation.Bloodshower &&
            Gcd(St(area:true,level:70,symmetry:true,flow:true))==DncRotation.Bloodshower &&
            Gcd(St(area:true,level:35,symmetry:true,combo:DncRotation.Windmill))==DncRotation.RisingWindmill,
            "DNC area procs unlock at 35/45, prefer Bloodshower, and override the melee combo");

        check(Gcd(St(techReady:true,stdReady:true))==DncRotation.TechnicalStep &&
            Gcd(St(stdReady:true))==DncRotation.StandardStep &&
            Gcd(St(level:69,techReady:true))==DncRotation.Cascade &&
            Gcd(St(level:69,stdReady:true))==DncRotation.StandardStep &&
            Gcd(St(level:14,stdReady:true))==DncRotation.Cascade,
            "DNC Technical Step at 70 precedes Standard Step; level gates are respected");
        check(Gcd(St(techReady:true,symmetry:true,flow:true))==DncRotation.TechnicalStep &&
            Gcd(St(stdReady:true,symmetry:true,flow:true))==DncRotation.StandardStep &&
            Gcd(St(level:100,techReady:true,stdReady:true))==DncRotation.TechnicalStep,
            "DNC starts a ready dance before spending procs and clamps native level 100");

        check(Gcd(St(level:15,dancing:true,techDance:false,completed:0,next:DncRotation.Emboite,stepReady:true))==DncRotation.Emboite &&
            Gcd(St(level:15,dancing:true,techDance:false,completed:1,next:DncRotation.Jete,stepReady:true))==DncRotation.Jete &&
            Gcd(St(level:15,dancing:true,techDance:false,completed:2,finishReady:true))==DncRotation.StandardFinish,
            "DNC Standard Step advances through requested steps then Standard Finish");
        check(Gcd(St(dancing:true,techDance:false,completed:0,stepReady:false))==0 &&
            Gcd(St(dancing:true,techDance:false,completed:0,next:DncRotation.Emboite,stepReady:false))==0 &&
            Gcd(St(dancing:true,techDance:false,completed:2,finishReady:false))==0 &&
            Gcd(St(dancing:true,completed:2,finishReady:true,next:DncRotation.Emboite,stepReady:true))==DncRotation.StandardFinish,
            "DNC waits for the next step or finish instead of substituting a normal weaponskill");
        check(Gcd(St(dancing:true,techDance:true,completed:0,next:DncRotation.Entrechat,stepReady:true))==DncRotation.Entrechat &&
            Gcd(St(dancing:true,techDance:true,completed:2,next:DncRotation.Pirouette,stepReady:true))==DncRotation.Pirouette &&
            Gcd(St(dancing:true,techDance:true,completed:3,next:DncRotation.Emboite,stepReady:true))==DncRotation.Emboite &&
            Gcd(St(dancing:true,techDance:true,completed:4,finishReady:true))==DncRotation.TechnicalFinish,
            "DNC Technical Step requires all four requested steps before Technical Finish");
        check(Gcd(St(dancing:true,techDance:true,completed:2,next:DncRotation.Jete,stepReady:true,finishReady:true))==DncRotation.Jete &&
            Gcd(St(dancing:true,techDance:true,completed:4,finishReady:true,next:DncRotation.Jete,stepReady:true))==DncRotation.TechnicalFinish &&
            Gcd(St(dancing:true,techDance:false,completed:1,next:DncRotation.Jete,stepReady:true,techReady:true))==DncRotation.Jete,
            "DNC never closes Technical early and keeps dancing even when other cooldowns are ready");
        foreach(var step in new[]{DncRotation.Emboite,DncRotation.Entrechat,DncRotation.Jete,DncRotation.Pirouette})
            check(DncRotation.IsDanceStep(step) && DncRotation.IsRawDanceAction(step) &&
                Gcd(St(dancing:true,techDance:true,completed:1,next:step,stepReady:true))==step,
                $"DNC accepts requested dance step {step}");
        check(Gcd(St(dancing:true,completed:0,next:DncRotation.Cascade,stepReady:true))==0 &&
            Gcd(St(level:0,dancing:true,completed:0,next:DncRotation.Emboite,stepReady:true))==0,
            "DNC rejects non-step rows as dance steps and guards level zero");
        check(Off(St(dancing:true,feathers:4,threefold:true,fd3Ready:true,fdReady:true,
                devilReady:true,techActive:true,symmetry:true,flow:true)).Length==0,
            "DNC never weaves any offensive oGCD during a dance");

        check(Off(St(devilReady:true)).SequenceEqual(new[]{DncRotation.Devilment}) &&
            Off(St(techActive:false,techReady:true,devilReady:true)).Length==0 &&
            Off(St(level:69,devilReady:true)).SequenceEqual(new[]{DncRotation.Devilment}) &&
            Off(St(level:61,devilReady:true)).Length==0,
            "DNC holds Devilment for the level-70 Technical window and uses it earlier when Technical is unavailable");
        check(Off(St(techActive:true,devilReady:true)).SequenceEqual(new[]{DncRotation.Devilment}) &&
            Off(St(techReady:false,devilReady:true)).SequenceEqual(new[]{DncRotation.Devilment}) &&
            Off(St(techReady:false,techActive:true,devilReady:true)).SequenceEqual(new[]{DncRotation.Devilment}),
            "DNC Devilment fires inside Technical Finish or when Technical Step is on cooldown");
        check(Off(St(feathers:1,fdReady:true)).SequenceEqual(new[]{DncRotation.FanDance}) &&
            Off(St(area:true,feathers:1,fdReady:true)).SequenceEqual(new[]{DncRotation.FanDanceII}) &&
            Off(St(area:true,level:49,feathers:1,fdReady:true)).SequenceEqual(new[]{DncRotation.FanDance}) &&
            Off(St(level:29,feathers:1,fdReady:true)).Length==0 &&
            Off(St(feathers:0,fdReady:true)).Length==0 &&
            Off(St(feathers:2,fdReady:false)).Length==0,
            "DNC spends available feathers on Fan Dance, using its level-50 area upgrade only in packs");
        check(Off(St(level:65,threefold:true,fd3Ready:true,feathers:0)).Length==0 &&
            Off(St(level:66,threefold:true,fd3Ready:true,feathers:0)).SequenceEqual(new[]{DncRotation.FanDanceIII}) &&
            Off(St(level:70,threefold:false,fd3Ready:true,feathers:0)).Length==0 &&
            Off(St(level:70,threefold:true,fd3Ready:false,feathers:0)).Length==0 &&
            Off(St(area:true,threefold:true,fd3Ready:true,feathers:0)).SequenceEqual(new[]{DncRotation.FanDanceIII}),
            "DNC Fan Dance III needs level 66, Threefold Fan Dance and a ready action in both geometries");
        check(Off(St(techActive:true,devilReady:true,threefold:true,fd3Ready:true,feathers:1,fdReady:true))
                .SequenceEqual(new[]{DncRotation.Devilment,DncRotation.FanDanceIII,DncRotation.FanDance}) &&
            Off(St(area:true,techActive:true,devilReady:true,threefold:true,fd3Ready:true,feathers:1,fdReady:true))
                .SequenceEqual(new[]{DncRotation.Devilment,DncRotation.FanDanceIII,DncRotation.FanDanceII}),
            "DNC orders burst Devilment, free Fan Dance III, then feather Fan Dance in ST and AoE");

        check(DncRotation.IsOffGlobal(DncRotation.Devilment) &&
            DncRotation.IsOffGlobal(DncRotation.FanDance) &&
            DncRotation.IsOffGlobal(DncRotation.FanDanceII) &&
            DncRotation.IsOffGlobal(DncRotation.FanDanceIII) &&
            !DncRotation.IsOffGlobal(25791) &&
            DncRotation.CanUseOnSingleTarget(DncRotation.StandardFinish) &&
            DncRotation.CanUseOnSingleTarget(DncRotation.TechnicalFinish) &&
            DncRotation.CanUseOnSingleTarget(DncRotation.FanDanceIII) &&
            !DncRotation.CanUseOnSingleTarget(DncRotation.FanDanceII) &&
            !DncRotation.CanUseOnSingleTarget(DncRotation.FanDance),
            "DNC oGCD and single-target splash whitelists contain only the intended abilities");

        foreach(var action in new[]{DncRotation.Devilment,DncRotation.FanDance,
                    DncRotation.FanDanceII,DncRotation.FanDanceIII})
        {
            check(DncRotation.CanWeave(action,0f,0)==false &&
                DncRotation.CanWeave(action,0.799f,0)==false &&
                DncRotation.CanWeave(action,0.8f,0) &&
                DncRotation.CanWeave(action,1.299f,1)==false &&
                DncRotation.CanWeave(action,1.3f,1) &&
                DncRotation.CanWeave(action,2.0f,2)==false &&
                DncRotation.CanWeave(action,2.0f,-1)==false,
                $"DNC weave budget and remaining-GCD thresholds for {action}");
        }
        check(!DncRotation.CanWeave(DncRotation.Cascade,2f,0) &&
            !DncRotation.CanWeave(DncRotation.StandardStep,2f,0) &&
            !DncRotation.CanWeave(DncRotation.Emboite,2f,0),
            "DNC weave whitelist rejects weaponskills, dances and steps");
        check(DncRotation.CanUseWeaponskill(false,0f) &&
            DncRotation.CanUseWeaponskill(true,0.05f) &&
            !DncRotation.CanUseWeaponskill(true,0.051f),
            "DNC weaponskill/GCD readiness boundary");

        var gcdAllowed=new HashSet<uint>
        {
            DncRotation.Cascade,DncRotation.Fountain,DncRotation.ReverseCascade,
            DncRotation.Fountainfall,DncRotation.Windmill,DncRotation.Bladeshower,
            DncRotation.RisingWindmill,DncRotation.Bloodshower,DncRotation.StandardStep,
            DncRotation.TechnicalStep,DncRotation.Emboite,DncRotation.Entrechat,
            DncRotation.Jete,DncRotation.Pirouette,DncRotation.StandardFinish,
            DncRotation.TechnicalFinish
        };
        var forbidden=new HashSet<uint>
        {
            16005,16013,25791,25792,36983,
            // Party utility, movement and defensive oGCDs stay outside this DPS layer.
            16006,16010,16012,16014,16015
        };
        int[] levels={1,2,5,14,15,19,20,24,25,29,30,34,35,39,40,44,45,49,50,61,62,65,66,69,70,100};
        uint[] combos={0,DncRotation.Cascade,DncRotation.Fountain,DncRotation.Windmill};
        var tested=0;
        foreach(var level in levels)
        foreach(var area in new[]{false,true})
        foreach(var combo in combos)
        foreach(var symmetry in new[]{false,true})
        foreach(var flow in new[]{false,true})
        foreach(var stdReady in new[]{false,true})
        foreach(var techReady in new[]{false,true})
        {
            var s=St(area:area,level:level,combo:combo,symmetry:symmetry,flow:flow,
                stdReady:stdReady,techReady:techReady);
            var action=Gcd(s);
            var effective=Math.Min(level,DncRotation.MaxLevel);
            tested++;
            check(gcdAllowed.Contains(action) && !forbidden.Contains(action) &&
                !DncRotation.IsOffGlobal(action) && DncRotation.IsGcdAction(action),
                $"DNC normal GCD is an unlocked level-70 weaponskill (level={level}, area={area}, combo={combo})");
            if(action==DncRotation.TechnicalStep)
                check(effective>=70 && techReady,
                    $"DNC only chooses Technical Step at effective level 70 when ready (level={level})");
            if(action==DncRotation.StandardStep)
                check(effective>=15 && stdReady && !(effective>=70 && techReady),
                    $"DNC Standard Step respects its level gate and Technical Step priority (level={level})");
            if(action==DncRotation.Bloodshower)
                check(area && effective>=45 && flow,
                    $"DNC Bloodshower requires area, level 45 and Silken Flow (level={level})");
            if(action==DncRotation.RisingWindmill)
                check(area && effective>=35 && symmetry && !(effective>=45 && flow),
                    $"DNC Rising Windmill requires area, level 35 and Symmetry, after Flow priority (level={level})");
            if(action==DncRotation.FanDance ||
                action==DncRotation.FanDanceII || action==DncRotation.FanDanceIII ||
                action==DncRotation.Devilment)
                check(false,$"DNC normal GCD never returns oGCD {action}");
        }
        check(tested==26*2*4*2*2*2*2,
            "DNC exhaustive normal-state matrix covered every level, geometry, combo and proc combination");

        var danceTested=0;
        uint[] possibleSteps={DncRotation.Emboite,DncRotation.Entrechat,DncRotation.Jete,DncRotation.Pirouette,DncRotation.Cascade,0};
        foreach(var level in new[]{1,15,69,70,100})
        foreach(var techDance in new[]{false,true})
        foreach(var completed in Enumerable.Range(0,5))
        foreach(var next in possibleSteps)
        foreach(var stepReady in new[]{false,true})
        foreach(var finishReady in new[]{false,true})
        {
            var s=St(level:level,dancing:true,techDance:techDance,completed:completed,
                next:next,stepReady:stepReady,finishReady:finishReady,
                techReady:true,stdReady:true,devilReady:true,feathers:4,fdReady:true);
            var action=Gcd(s);
            var required=techDance ? 4 : 2;
            danceTested++;
            if(level<15) check(action==0,"DNC dance actions stay locked below Standard Step level 15");
            else if(completed<required)
                check((stepReady && DncRotation.IsDanceStep(next)) ? action==next : action==0,
                    $"DNC dancing advances exactly a valid ready requested step (td={techDance}, done={completed})");
            else if(techDance)
                check(action==(finishReady ? DncRotation.TechnicalFinish : 0u),
                    $"DNC completed Technical Step only finishes with a ready Technical Finish (done={completed})");
            else
                check(action==(finishReady ? DncRotation.StandardFinish : 0u),
                    $"DNC completed Standard Step only finishes with a ready Standard Finish (done={completed})");
            check(action==0 || DncRotation.IsDanceStep(action) ||
                action is DncRotation.StandardFinish or DncRotation.TechnicalFinish,
                "DNC dancing never emits a normal weaponskill");
        }
        check(danceTested==5*2*5*6*2*2,
            "DNC exhaustive dancing matrix covered both dances, every step boundary and native level cap");

        var rng=new Random(3800);
        for(var i=0;i<3000;i++)
        {
            var area=rng.Next(2)==0;
            var level=rng.Next(0,101);
            bool Bit()=>rng.Next(2)==0;
            var s=St(area:area,level:level,combo:Bit()?(Bit()?DncRotation.Cascade:DncRotation.Windmill):0u,
                symmetry:Bit(),flow:Bit(),stdReady:Bit(),techReady:Bit(),
                threefold:Bit(),feathers:rng.Next(0,5),devilReady:Bit(),fd3Ready:Bit(),
                fdReady:Bit(),techActive:Bit());
            var action=Gcd(s);
            check(((level<1 && action==0) || gcdAllowed.Contains(action)) && !forbidden.Contains(action),
                "DNC randomized weaponskill stays within the allowed level-70 kit");
            var off=Off(s).ToArray();
            check(off.All(DncRotation.IsOffGlobal) &&
                off.All(a=>a is DncRotation.Devilment or DncRotation.FanDance or DncRotation.FanDanceII or DncRotation.FanDanceIII) &&
                off.Distinct().Count()==off.Length,
                "DNC randomized oGCD list only contains distinct offensive abilities");
            if(off.Contains(DncRotation.FanDanceIII))
                check(level>=66 && s.ThreefoldFanDance && s.FanDanceThreeReady,
                    "DNC randomized Fan Dance III obeys proc and level gates");
            if(off.Contains(DncRotation.FanDanceII))
                check(area && level>=50 && s.Feathers>0 && s.FanDanceReady,
                    "DNC randomized Fan Dance II obeys area, level and feather gates");
            if(off.Contains(DncRotation.FanDance))
                check(!area || level<50 && level>=30 && s.Feathers>0 && s.FanDanceReady,
                    "DNC randomized Fan Dance I obeys geometry, level and feather gates");
        }
    }
}
