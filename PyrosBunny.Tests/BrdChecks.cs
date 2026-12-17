using PyrosBunny.Core;

internal static class BrdChecks
{
    public static void Run(Action<bool,string> check)
    {
        static BrdState St(bool area=false,int level=70,float caustic=30f,float storm=30f,
            int rep=0,uint timer=30000,bool inWm=false,bool proc=false,bool wide=false,
            bool pitch=false,bool raging=false,bool voice=false,bool barrage=false,
            bool empyreal=false,bool sidewinder=false,bool bloodletter=false,
            bool wmReady=false,bool mbReady=false,bool apReady=false) =>
            new(area,level,caustic,storm,rep,timer,inWm,proc,wide,pitch,raging,voice,
                barrage,empyreal,sidewinder,bloodletter,wmReady,mbReady,apReady);
        static uint Gcd(BrdState s)=>BrdRotation.Weaponskill(s);
        static uint[] Off(BrdState s)=>BrdRotation.OffGlobals(s).ToArray();

        check(BrdRotation.MaxLevel==70 && BrdRotation.RefreshAt==4.0f &&
            BrdRotation.PitchPerfectTailMs==3000 &&
            BrdRotation.CausticBiteStatus==1200 && BrdRotation.StormbiteStatus==1201 &&
            BrdRotation.AlternateCausticBiteStatus==1321 &&
            BrdRotation.AlternateStormbiteStatus==1322 &&
            BrdRotation.VenomousBiteStatus==124 && BrdRotation.WindbiteStatus==129,
            "BRD level-70 constants and target DoT status IDs");
        check(BrdRotation.HeavyShot==97 && BrdRotation.StraightShot==98 &&
            BrdRotation.VenomousBite==100 && BrdRotation.Windbite==113 &&
            BrdRotation.RagingStrikes==101 && BrdRotation.QuickNock==106 &&
            BrdRotation.Barrage==107 && BrdRotation.Bloodletter==110 &&
            BrdRotation.MagesBallad==114 && BrdRotation.ArmysPaeon==116 &&
            BrdRotation.RainOfDeath==117 && BrdRotation.BattleVoice==118 &&
            BrdRotation.EmpyrealArrow==3558 && BrdRotation.WanderersMinuet==3559 &&
            BrdRotation.IronJaws==3560 && BrdRotation.Sidewinder==3562 &&
            BrdRotation.PitchPerfect==7404 && BrdRotation.CausticBite==7406 &&
            BrdRotation.Stormbite==7407 && BrdRotation.RefulgentArrow==7409 &&
            BrdRotation.WideVolley==36974,
            "BRD damage action IDs are the level-70 kit");

        check(Gcd(St(level:0))==0 && Gcd(St(level:-1,proc:true,wide:true))==0,
            "BRD requests no action below level one");
        check(Gcd(St(level:1,caustic:0,storm:0))==BrdRotation.HeavyShot,
            "BRD level one filler is Heavy Shot");
        check(Gcd(St(level:70))==BrdRotation.HeavyShot &&
            Gcd(St(level:70,proc:true))==BrdRotation.RefulgentArrow &&
            Gcd(St(level:70,proc:true,wide:true))==BrdRotation.RefulgentArrow,
            "BRD single-target filler spends the proc on Refulgent Arrow, not Wide Volley");
        check(Gcd(St(level:69,proc:true))==BrdRotation.StraightShot &&
            Gcd(St(level:69,proc:false))==BrdRotation.HeavyShot &&
            Gcd(St(level:1,proc:true))==BrdRotation.HeavyShot,
            "BRD Straight Shot proc is level-gated before Refulgent Arrow is learned");
        check(Gcd(St(level:100))==BrdRotation.HeavyShot &&
            Gcd(St(level:100,proc:true))==BrdRotation.RefulgentArrow &&
            Gcd(St(level:100,area:true,wide:true))==BrdRotation.WideVolley,
            "BRD clamps native level above 70 to the same level-70 decisions");

        check(Gcd(St(storm:0))==BrdRotation.Stormbite &&
            Gcd(St(caustic:0))==BrdRotation.CausticBite &&
            Gcd(St(storm:0,caustic:0))==BrdRotation.Stormbite,
            "BRD applies Stormbite first, then Caustic Bite, even when both are missing");
        check(Gcd(St(storm:4.01f,caustic:30f))==BrdRotation.HeavyShot &&
            Gcd(St(storm:30f,caustic:4.01f))==BrdRotation.HeavyShot &&
            Gcd(St(storm:4.0f,caustic:30f))==BrdRotation.IronJaws &&
            Gcd(St(storm:30f,caustic:4.0f))==BrdRotation.IronJaws &&
            Gcd(St(storm:4.0f,caustic:4.0f))==BrdRotation.IronJaws,
            "BRD refreshes both DoTs with Iron Jaws at four seconds or less");
        check(Gcd(St(storm:0,caustic:4.0f))==BrdRotation.Stormbite &&
            Gcd(St(storm:4.0f,caustic:0))==BrdRotation.CausticBite &&
            Gcd(St(storm:0,caustic:30f))==BrdRotation.Stormbite &&
            Gcd(St(storm:30f,caustic:0))==BrdRotation.CausticBite,
            "BRD never wastes Iron Jaws when a DoT is missing; it applies the missing DoT directly");
        check(Gcd(St(level:56,storm:4.0f,caustic:30f))==BrdRotation.IronJaws &&
            Gcd(St(level:55,storm:4.0f,caustic:30f))==BrdRotation.Windbite &&
            Gcd(St(level:55,storm:30f,caustic:4.0f))==BrdRotation.VenomousBite,
            "BRD Iron Jaws is used from level 56; lower levels refresh DoTs individually");

        check(Gcd(St(level:64,storm:0,caustic:30f))==BrdRotation.Stormbite &&
            Gcd(St(level:64,storm:30f,caustic:0))==BrdRotation.CausticBite &&
            Gcd(St(level:63,storm:0,caustic:30f))==BrdRotation.Windbite &&
            Gcd(St(level:63,storm:30f,caustic:0))==BrdRotation.VenomousBite &&
            Gcd(St(level:29,storm:0,caustic:0))==BrdRotation.VenomousBite &&
            Gcd(St(level:30,storm:0,caustic:0))==BrdRotation.Windbite,
            "BRD upgrades Windbite/Venomous Bite to Stormbite/Caustic Bite at level 64");
        check(Gcd(St(level:6,storm:0,caustic:0))==BrdRotation.VenomousBite &&
            Gcd(St(level:5,storm:0,caustic:0))==BrdRotation.HeavyShot &&
            Gcd(St(level:30,storm:30f,caustic:30f,proc:true))==BrdRotation.StraightShot,
            "BRD low-level DoTs and Straight Shot respect their unlock levels");

        check(Gcd(St(area:true,level:18,storm:0,caustic:0))==BrdRotation.QuickNock &&
            Gcd(St(area:true,level:24,wide:true,proc:true))==BrdRotation.QuickNock &&
            Gcd(St(area:true,level:25,wide:false))==BrdRotation.QuickNock &&
            Gcd(St(area:true,level:25,wide:true))==BrdRotation.WideVolley &&
            Gcd(St(area:true,level:70,wide:false,pitch:true))==BrdRotation.QuickNock &&
            Gcd(St(area:true,level:70,wide:true))==BrdRotation.WideVolley,
            "BRD packs start Quick Nock at 18, spend Hawk/Barrage on Wide Volley from 25, and skip DoTs");
        check(Gcd(St(area:true,level:17,storm:0,caustic:0))==BrdRotation.VenomousBite &&
            Gcd(St(area:true,level:17,storm:30f,caustic:30f,proc:true))==BrdRotation.StraightShot,
            "BRD below Quick Nock's level keeps the single-target rotation even with area context");

        check(Off(St(level:70)).Length==0 &&
            Off(St(level:0,wmReady:true,mbReady:true,apReady:true,raging:true)).Length==0,
            "BRD emits no oGCD when nothing is unlocked or ready");
        check(Off(St(timer:0,wmReady:true)).SequenceEqual(new[]{BrdRotation.WanderersMinuet}) &&
            Off(St(timer:0,wmReady:true,mbReady:true,apReady:true,raging:true))
                .SequenceEqual(new[]{BrdRotation.WanderersMinuet,BrdRotation.RagingStrikes}) &&
            Off(St(timer:0,mbReady:true,apReady:true)).SequenceEqual(new[]{BrdRotation.MagesBallad}) &&
            Off(St(timer:0,apReady:true)).SequenceEqual(new[]{BrdRotation.ArmysPaeon}) &&
            Off(St(timer:30000,wmReady:true,mbReady:true,apReady:true)).Length==0,
            "BRD picks at most one missing song in WM, Ballad, Paeon order and never overwrites an active song");
        check(Off(St(level:29,timer:0,wmReady:true,mbReady:true,apReady:true)).Length==0 &&
            Off(St(level:30,timer:0,wmReady:true,mbReady:true)).SequenceEqual(new[]{BrdRotation.MagesBallad}) &&
            Off(St(level:39,timer:0,apReady:true)).Length==0 &&
            Off(St(level:40,timer:0,apReady:true)).SequenceEqual(new[]{BrdRotation.ArmysPaeon}) &&
            Off(St(level:51,timer:0,wmReady:true)).Length==0 &&
            Off(St(level:52,timer:0,wmReady:true)).SequenceEqual(new[]{BrdRotation.WanderersMinuet}),
            "BRD song unlock levels are enforced before readiness");

        check(Off(St(timer:10000,raging:true,voice:true,barrage:true,empyreal:true,
                sidewinder:true,bloodletter:true))
                .SequenceEqual(new[]{BrdRotation.RagingStrikes,BrdRotation.BattleVoice,BrdRotation.Barrage,
                    BrdRotation.EmpyrealArrow,BrdRotation.Sidewinder,BrdRotation.Bloodletter}) &&
            Off(St(area:true,timer:10000,bloodletter:true)).SequenceEqual(new[]{BrdRotation.RainOfDeath}),
            "BRD order puts burst buffs before damage oGCDs and swaps Bloodletter for Rain of Death in packs");
        check(Off(St(level:44,area:true,timer:10000,bloodletter:true)).SequenceEqual(new[]{BrdRotation.Bloodletter}) &&
            Off(St(level:45,area:true,timer:10000,bloodletter:true)).SequenceEqual(new[]{BrdRotation.RainOfDeath}) &&
            Off(St(level:45,area:false,timer:10000,bloodletter:true)).SequenceEqual(new[]{BrdRotation.Bloodletter}),
            "BRD Rain of Death is the level-45 area replacement for Bloodletter, never a single-target pick");
        check(!Off(St(level:3,timer:10000,raging:true)).Contains(BrdRotation.RagingStrikes) &&
            Off(St(level:4,timer:10000,raging:true)).Contains(BrdRotation.RagingStrikes) &&
            !Off(St(level:37,timer:10000,barrage:true)).Contains(BrdRotation.Barrage) &&
            Off(St(level:38,timer:10000,barrage:true)).Contains(BrdRotation.Barrage) &&
            !Off(St(level:49,timer:10000,voice:true)).Contains(BrdRotation.BattleVoice) &&
            Off(St(level:50,timer:10000,voice:true)).Contains(BrdRotation.BattleVoice),
            "BRD Raging Strikes, Barrage and Battle Voice respect level 4, 38 and 50");
        check(!Off(St(level:53,timer:10000,empyreal:true)).Contains(BrdRotation.EmpyrealArrow) &&
            Off(St(level:54,empyreal:true,proc:true)).Contains(BrdRotation.EmpyrealArrow) &&
            !Off(St(level:59,timer:10000,sidewinder:true)).Contains(BrdRotation.Sidewinder) &&
            Off(St(level:60,timer:10000,sidewinder:true)).Contains(BrdRotation.Sidewinder) &&
            !Off(St(level:11,timer:10000,bloodletter:true)).Contains(BrdRotation.Bloodletter) &&
            Off(St(level:12,timer:10000,bloodletter:true)).Contains(BrdRotation.Bloodletter),
            "BRD Empyreal Arrow, Sidewinder and Bloodletter respect level 54, 60 and 12");

        check(Off(St(rep:3,timer:10000,inWm:true,pitch:true)).SequenceEqual(new[]{BrdRotation.PitchPerfect}) &&
            Off(St(rep:3,timer:10000,inWm:true,pitch:false)).Length==0 &&
            Off(St(rep:3,timer:10000,inWm:false,pitch:true)).Length==0 &&
            Off(St(rep:0,timer:1000,inWm:true,pitch:true)).Length==0 &&
            Off(St(rep:2,timer:30001,inWm:true,pitch:true)).Length==0,
            "BRD Pitch Perfect needs Minuet, a ready action and Repertoire; two early stacks wait");
        check(Off(St(rep:2,timer:3001,inWm:true,pitch:true)).Length==0 &&
            Off(St(rep:1,timer:3000,inWm:true,pitch:true)).SequenceEqual(new[]{BrdRotation.PitchPerfect}) &&
            Off(St(rep:1,timer:3001,inWm:true,pitch:true)).Length==0 &&
            Off(St(rep:3,timer:0,inWm:true,pitch:true)).Length==0,
            "BRD Pitch Perfect holds two stacks outside the tail, burns remaining stacks in the last three seconds of Minuet, but not after it ends");
        check(!Off(St(level:51,rep:3,timer:10000,inWm:true,pitch:true)).Contains(BrdRotation.PitchPerfect) &&
            Off(St(level:52,rep:3,timer:10000,inWm:true,pitch:true)).Contains(BrdRotation.PitchPerfect),
            "BRD Pitch Perfect is level-gated");

        var allowedGcd=new HashSet<uint>
        {
            BrdRotation.HeavyShot,BrdRotation.StraightShot,BrdRotation.VenomousBite,
            BrdRotation.Windbite,BrdRotation.QuickNock,BrdRotation.IronJaws,
            BrdRotation.CausticBite,BrdRotation.Stormbite,BrdRotation.RefulgentArrow,
            BrdRotation.WideVolley
        };
        var forbidden=new HashSet<uint>
        {
            16494,16495,16496,25783,25785,36975,36976,36977,
            // Utility and support skills stay in the plugin's safety layer.
            112,3561,7405,7408,
            // Healing or unrelated jobs' IDs must never leak into BRD decisions.
            120,190,3594,24284
        };
        int[] levels = [1,2,3,5,6,12,17,18,24,25,29,30,37,38,39,40,44,45,49,50,51,52,53,54,55,56,59,60,63,64,69,70,71,80,90,100];
        foreach(bool area in new[]{false,true})
        foreach(int level in levels)
        foreach(float storm in new[]{0f,4f,4.01f,30f})
        foreach(float caustic in new[]{0f,4f,4.01f,30f})
        foreach(bool proc in new[]{false,true})
        foreach(bool wide in new[]{false,true})
        {
            var state=St(area:area,level:level,storm:storm,caustic:caustic,proc:proc,wide:wide,
                pitch:true,raging:true,voice:true,barrage:true,empyreal:true,sidewinder:true,
                bloodletter:true,wmReady:true,mbReady:true,apReady:true);
            var action=Gcd(state);
            check(allowedGcd.Contains(action) && !forbidden.Contains(action),
                $"BRD GCD requests only the level-70 damage kit (area={area}, level={level})");
            if(level>=70)
                check(action==Gcd(state with {Level=70}),
                    $"BRD GCD clamps native post-70 levels to identical decisions (level={level})");
            if(area && level>=18)
                check(action==(level>=25 && wide ? BrdRotation.WideVolley : BrdRotation.QuickNock),
                    $"BRD area GCD is Quick Nock or its ready Wide Volley upgrade (level={level})");
            if(action==BrdRotation.IronJaws)
                check(level>=56 && storm>0f && caustic>0f && MathF.Min(storm,caustic)<=4f,
                    $"BRD only requests Iron Jaws with both DoTs active and one due (level={level})");
            if(action==BrdRotation.Stormbite)
                check(level>=64 && storm<=0f && !(area&&level>=18),
                    $"BRD Stormbite is applied first when missing at level 64+ (level={level})");
            if(action==BrdRotation.CausticBite)
                check(level>=64 && storm>0f && caustic<=4f &&
                    !(storm<=4f && caustic>0f) && !(area&&level>=18),
                    $"BRD Caustic Bite applies a missing DoT or refreshes after an active Stormbite (level={level})");
            if(action==BrdRotation.RefulgentArrow)
                check(level>=70 && proc && !(area&&level>=18),
                    $"BRD only spends a real proc on Refulgent Arrow (level={level})");
            if(action==BrdRotation.StraightShot)
                check(level>=2 && level<70 && proc,
                    $"BRD only spends a pre-70 proc on Straight Shot (level={level})");
            if(action==BrdRotation.WideVolley)
                check(area && level>=25 && wide,
                    $"BRD only requests Wide Volley in an area with Hawk's Eye or Barrage (level={level})");
        }

        var allowedOff=new HashSet<uint>
        {
            BrdRotation.RagingStrikes,BrdRotation.Barrage,BrdRotation.Bloodletter,
            BrdRotation.MagesBallad,BrdRotation.ArmysPaeon,BrdRotation.RainOfDeath,
            BrdRotation.BattleVoice,BrdRotation.EmpyrealArrow,BrdRotation.WanderersMinuet,
            BrdRotation.Sidewinder,BrdRotation.PitchPerfect
        };
        foreach(bool area in new[]{false,true})
        foreach(int level in levels)
        foreach(uint timer in new[]{0u,2999u,3000u,3001u,10000u})
        foreach(int rep in new[]{0,1,2,3})
        foreach(bool inWm in new[]{false,true})
        {
            var state=St(area:area,level:level,timer:timer,inWm:inWm,rep:rep,pitch:true,
                raging:true,voice:true,barrage:true,empyreal:true,sidewinder:true,
                bloodletter:true,wmReady:true,mbReady:true,apReady:true);
            var actions=Off(state);
            check(actions.All(allowedOff.Contains) &&
                actions.Distinct().Count()==actions.Length &&
                actions.All(a=>!forbidden.Contains(a)),
                $"BRD oGCD list contains only unique offensive level-70 actions (level={level}, timer={timer})");
            check(actions.Count(a=>a is BrdRotation.WanderersMinuet or BrdRotation.MagesBallad or BrdRotation.ArmysPaeon)<=1,
                $"BRD never plans more than one song in one decision (level={level}, timer={timer})");
            var effectiveLevel=Math.Min(level,BrdRotation.MaxLevel);
            uint expectedSong=effectiveLevel>=52?BrdRotation.WanderersMinuet:
                effectiveLevel>=30?BrdRotation.MagesBallad:
                effectiveLevel>=40?BrdRotation.ArmysPaeon:0u;
            check(timer==0
                ? actions.Count(a=>a is BrdRotation.WanderersMinuet or BrdRotation.MagesBallad or BrdRotation.ArmysPaeon)==(expectedSong==0?0:1) &&
                  (expectedSong==0 || actions.Contains(expectedSong))
                : !actions.Any(a=>a is BrdRotation.WanderersMinuet or BrdRotation.MagesBallad or BrdRotation.ArmysPaeon),
                $"BRD song selection follows its unlock levels and active timer (level={level}, timer={timer})");
            var wantsPitch=effectiveLevel>=52 && inWm && timer>0 && rep>0 && (rep>=3 || timer<=BrdRotation.PitchPerfectTailMs);
            check(actions.Contains(BrdRotation.PitchPerfect)==wantsPitch,
                $"BRD Pitch Perfect appears exactly at three stacks or inside the Minuet tail (level={level}, timer={timer}, rep={rep})");
            var wantsRain=area && effectiveLevel>=45;
            var chargedShotUnlocked=effectiveLevel>=12;
            check(actions.Contains(BrdRotation.RainOfDeath)==(wantsRain && chargedShotUnlocked) &&
                actions.Contains(BrdRotation.Bloodletter)==(chargedShotUnlocked && !wantsRain),
                $"BRD chooses exactly one charged shot: Rain in packs from 45, otherwise Bloodletter (level={level})");
            if(level>=70)
                check(actions.SequenceEqual(Off(state with {Level=70})),
                    $"BRD oGCD decisions clamp native post-70 levels to level 70 (level={level})");
            check(actions.All(a=>a switch
            {
                BrdRotation.RagingStrikes=>effectiveLevel>=4,
                BrdRotation.Barrage=>effectiveLevel>=38,
                BrdRotation.BattleVoice=>effectiveLevel>=50,
                BrdRotation.EmpyrealArrow=>effectiveLevel>=54,
                BrdRotation.Sidewinder=>effectiveLevel>=60,
                BrdRotation.Bloodletter=>effectiveLevel>=12,
                BrdRotation.RainOfDeath=>effectiveLevel>=45,
                BrdRotation.WanderersMinuet=>effectiveLevel>=52,
                BrdRotation.MagesBallad=>effectiveLevel>=30,
                BrdRotation.ArmysPaeon=>effectiveLevel>=40,
                BrdRotation.PitchPerfect=>effectiveLevel>=52,
                _=>false
            }),"BRD never emits an oGCD before its unlock level");
            if(effectiveLevel>=60 && timer>0 && inWm && rep==3)
            {
                var expected=new List<uint>
                {
                    BrdRotation.RagingStrikes,BrdRotation.BattleVoice,BrdRotation.Barrage,
                    BrdRotation.PitchPerfect,BrdRotation.EmpyrealArrow,BrdRotation.Sidewinder,
                    area?BrdRotation.RainOfDeath:BrdRotation.Bloodletter
                };
                check(actions.SequenceEqual(expected),
                    $"BRD full priority is buffs, capped Pitch Perfect, Empyreal, Sidewinder, charged shot (level={level})");
            }
        }

        check(BrdRotation.IsOffGlobal(BrdRotation.RagingStrikes) &&
            BrdRotation.IsOffGlobal(BrdRotation.PitchPerfect) &&
            BrdRotation.IsOffGlobal(BrdRotation.RainOfDeath) &&
            !BrdRotation.IsOffGlobal(BrdRotation.RefulgentArrow) &&
            !BrdRotation.IsOffGlobal(BrdRotation.QuickNock) &&
            !BrdRotation.IsOffGlobal(0) &&
            allowedOff.All(BrdRotation.IsOffGlobal),
            "BRD weave whitelist covers every offensive ability and no weaponskill");
        check(!BrdRotation.CanWeave(0,2.4f,0) &&
            !BrdRotation.CanWeave(BrdRotation.RagingStrikes,0f,0) &&
            !BrdRotation.CanWeave(BrdRotation.RagingStrikes,-0.1f,0) &&
            !BrdRotation.CanWeave(BrdRotation.RagingStrikes,0.79f,0) &&
            BrdRotation.CanWeave(BrdRotation.RagingStrikes,0.8f,0) &&
            !BrdRotation.CanWeave(BrdRotation.PitchPerfect,1.29f,1) &&
            BrdRotation.CanWeave(BrdRotation.PitchPerfect,1.3f,1) &&
            !BrdRotation.CanWeave(BrdRotation.PitchPerfect,2.4f,2) &&
            !BrdRotation.CanWeave(BrdRotation.PitchPerfect,2.4f,-1) &&
            !BrdRotation.CanWeave(BrdRotation.RefulgentArrow,2.4f,0) &&
            !BrdRotation.CanWeave(BrdRotation.QuickNock,2.4f,0),
            "BRD two-weave timing allows 0.8s for the first and 1.3s for the second oGCD only");
        check(BrdRotation.CanUseWeaponskill(false,0f) &&
            BrdRotation.CanUseWeaponskill(true,0.05f) &&
            !BrdRotation.CanUseWeaponskill(true,0.051f) &&
            !BrdRotation.CanUseWeaponskill(true,1.0f),
            "BRD GCD is usable when idle or at the 0.05s recast boundary");
        check(BrdRotation.CanUseOnSingleTarget(BrdRotation.PitchPerfect) &&
            !BrdRotation.CanUseOnSingleTarget(BrdRotation.RainOfDeath) &&
            !BrdRotation.CanUseOnSingleTarget(BrdRotation.WideVolley) &&
            !BrdRotation.CanUseOnSingleTarget(BrdRotation.QuickNock) &&
            !BrdRotation.CanUseOnSingleTarget(0),
            "BRD single-target area-shape exception is only Pitch Perfect");

        var rng=new Random(79523);
        for(int i=0;i<3000;i++)
        {
            int level=rng.Next(0,101);
            bool area=rng.Next(2)==0;
            bool inWm=rng.Next(2)==0;
            var state=new BrdState(area,level,new[]{0f,4f,4.01f,30f}[rng.Next(4)],
                new[]{0f,4f,4.01f,30f}[rng.Next(4)],rng.Next(0,4),
                (uint)new[]{0,3000,3001,30000}[rng.Next(4)],inWm,
                rng.Next(2)==0,rng.Next(2)==0,rng.Next(2)==0,rng.Next(2)==0,rng.Next(2)==0,
                rng.Next(2)==0,rng.Next(2)==0,rng.Next(2)==0,rng.Next(2)==0,
                rng.Next(2)==0,rng.Next(2)==0,rng.Next(2)==0);
            var gcd=Gcd(state);
            check(gcd==0 ? level<1 : allowedGcd.Contains(gcd),
                "BRD randomized GCD stays inside the level-70 damage kit");
            check(Off(state).All(allowedOff.Contains),
                "BRD randomized oGCD list stays inside the offensive level-70 kit");
        }
    }
}
