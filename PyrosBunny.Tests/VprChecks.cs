using PyrosBunny.Core;

internal static class VprChecks
{
    public static void Run(Action<bool,string> check)
    {
        static VprState St(bool area=false,int level=70,uint combo=0,
            float hunter=0,float swift=0,bool honedSteel=false,bool honedReavers=false,
            bool flankstung=false,bool flanksbane=false,bool hindstung=false,bool hindsbane=false,
            bool grimhunter=false,bool grimskin=false,int dread=0,int serpent=0,bool twin=false) =>
            new(area,level,combo,hunter,swift,honedSteel,honedReavers,flankstung,flanksbane,
                hindstung,hindsbane,grimhunter,grimskin,dread,serpent,twin);

        static uint Gcd(VprState s)=>VprRotation.Weaponskill(s);
        static uint[] Off(VprState s)=>VprRotation.OffGlobals(s).ToArray();

        check(VprRotation.MaxLevel==70 && VprRotation.SteelFangs==34606 &&
            VprRotation.ReavingFangs==34607 && VprRotation.HuntersSting==34608 &&
            VprRotation.SwiftskinsSting==34609 && VprRotation.FlankstingStrike==34610 &&
            VprRotation.FlanksbaneFang==34611 && VprRotation.HindstingStrike==34612 &&
            VprRotation.HindsbaneFang==34613 && VprRotation.SteelMaw==34614 &&
            VprRotation.ReavingMaw==34615 && VprRotation.HuntersBite==34616 &&
            VprRotation.SwiftskinsBite==34617 && VprRotation.JaggedMaw==34618 &&
            VprRotation.BloodiedMaw==34619 && VprRotation.Vicewinder==34620 &&
            VprRotation.HuntersCoil==34621 && VprRotation.SwiftskinsCoil==34622 &&
            VprRotation.Vicepit==34623 && VprRotation.HuntersDen==34624 &&
            VprRotation.SwiftskinsDen==34625 && VprRotation.WrithingSnap==34632 &&
            VprRotation.DeathRattle==34634 && VprRotation.LastLash==34635 &&
            VprRotation.SerpentsTailPlaceholder==35920 &&
            VprRotation.HuntersInstinctStatus==3668 && VprRotation.SwiftscaledStatus==3669 &&
            VprRotation.HonedSteelStatus==3672 && VprRotation.HonedReaversStatus==3772 &&
            VprRotation.FlankstungStatus==3645 && VprRotation.FlanksbaneStatus==3646 &&
            VprRotation.HindstungStatus==3647 && VprRotation.HindsbaneStatus==3648 &&
            VprRotation.GrimhunterStatus==3649 && VprRotation.GrimskinStatus==3650,
            "VPR level-70 action IDs, statuses and cap");

        uint[] gcdKit =
        [
            VprRotation.SteelFangs,VprRotation.ReavingFangs,VprRotation.HuntersSting,
            VprRotation.SwiftskinsSting,VprRotation.FlankstingStrike,VprRotation.FlanksbaneFang,
            VprRotation.HindstingStrike,VprRotation.HindsbaneFang,VprRotation.SteelMaw,
            VprRotation.ReavingMaw,VprRotation.HuntersBite,VprRotation.SwiftskinsBite,
            VprRotation.JaggedMaw,VprRotation.BloodiedMaw,VprRotation.Vicewinder,
            VprRotation.HuntersCoil,VprRotation.SwiftskinsCoil,VprRotation.Vicepit,
            VprRotation.HuntersDen,VprRotation.SwiftskinsDen,VprRotation.WrithingSnap
        ];
        uint[] ogcdKit=[VprRotation.DeathRattle,VprRotation.LastLash];
        check(gcdKit.All(VprRotation.IsGcdAction) && ogcdKit.All(VprRotation.IsOffGlobal) &&
            gcdKit.All(a=>!VprRotation.IsOffGlobal(a)) &&
            ogcdKit.All(a=>!VprRotation.IsGcdAction(a)) &&
            !VprRotation.IsGcdAction(VprRotation.SerpentsTailPlaceholder) &&
            !VprRotation.IsOffGlobal(VprRotation.SerpentsTailPlaceholder),
            "VPR separates GCD weaponskills from Serpent's Tail abilities and rejects the placeholder");
        check(!VprRotation.IsGcdAction(0) && !VprRotation.IsGcdAction(35920) &&
            !VprRotation.IsGcdAction(34634) && !VprRotation.IsGcdAction(34635) &&
            !VprRotation.IsOffGlobal(0) && !VprRotation.IsOffGlobal(35920),
            "VPR rejects zero, placeholder, and mismatched action categories");

        // Level-by-level unlocks for the single-target dual-wield chain.
        check(Gcd(St(level:0))==0 && Gcd(St(level:-1))==0 &&
            Gcd(St(level:1))==VprRotation.SteelFangs &&
            Gcd(St(level:4,combo:VprRotation.SteelFangs))==VprRotation.SteelFangs &&
            Gcd(St(level:5,combo:VprRotation.SteelFangs))==VprRotation.HuntersSting,
            "VPR starts at level one with Steel Fangs and learns Hunter's Sting at five");
        check(Gcd(St(level:5,combo:VprRotation.HuntersSting))==VprRotation.SteelFangs &&
            Gcd(St(level:29,combo:VprRotation.SwiftskinsSting))==VprRotation.SteelFangs &&
            Gcd(St(level:9,honedReavers:true))==VprRotation.SteelFangs &&
            Gcd(St(level:10,honedReavers:true))==VprRotation.ReavingFangs &&
            Gcd(St(level:10,honedSteel:true))==VprRotation.SteelFangs,
            "VPR respects Reaving Fangs and finisher level gates");
        check(Gcd(St(level:9,honedReavers:true,combo:VprRotation.ReavingFangs))==VprRotation.HuntersSting &&
            Gcd(St(level:19,combo:VprRotation.SteelFangs))==VprRotation.HuntersSting,
            "VPR never requests a starter or middle above its level");

        // Buff-refresh choice for the middle step.
        check(Gcd(St(level:20,combo:VprRotation.SteelFangs,hunter:5,swift:20))==VprRotation.HuntersSting &&
            Gcd(St(level:20,combo:VprRotation.SteelFangs,hunter:20,swift:5))==VprRotation.SwiftskinsSting &&
            Gcd(St(level:20,combo:VprRotation.SteelFangs,hunter:0,swift:20))==VprRotation.HuntersSting &&
            Gcd(St(level:20,combo:VprRotation.SteelFangs,hunter:20,swift:0))==VprRotation.SwiftskinsSting &&
            Gcd(St(area:true,level:44,combo:VprRotation.SteelMaw,hunter:1,swift:39))==VprRotation.HuntersBite,
            "VPR refreshes the missing or earlier-ending damage buff on the middle hit");

        // Single-target finishers are gated by both the preceding middle and its venom.
        check(Gcd(St(level:30,combo:VprRotation.HuntersSting))==VprRotation.FlankstingStrike &&
            Gcd(St(level:30,combo:VprRotation.SwiftskinsSting))==VprRotation.HindstingStrike &&
            Gcd(St(level:30,combo:VprRotation.HuntersSting,flankstung:true))==VprRotation.FlankstingStrike &&
            Gcd(St(level:30,combo:VprRotation.HuntersSting,flanksbane:true))==VprRotation.FlanksbaneFang &&
            Gcd(St(level:30,combo:VprRotation.SwiftskinsSting,hindstung:true))==VprRotation.HindstingStrike &&
            Gcd(St(level:30,combo:VprRotation.SwiftskinsSting,hindsbane:true))==VprRotation.HindsbaneFang,
            "VPR consumes each single-target venom with its matching finisher");
        check(Gcd(St(level:30,combo:VprRotation.SwiftskinsSting,flankstung:true,flanksbane:true))==
                VprRotation.HindstingStrike &&
            Gcd(St(level:30,combo:VprRotation.HuntersSting,hindstung:true,hindsbane:true))==
                VprRotation.FlankstingStrike,
            "VPR never uses a Hunter/Swift-only finisher from the wrong middle");
        check(Gcd(St(level:30,combo:VprRotation.SteelFangs,hindstung:true,flanksbane:true))==
                VprRotation.SwiftskinsSting &&
            Gcd(St(level:30,combo:VprRotation.SteelFangs,flankstung:true,flanksbane:true))==
                VprRotation.HuntersSting,
            "VPR uses Hunter's/Swift's Sting to unlock a pending single-target venom");
        check(Gcd(St(level:30,combo:VprRotation.SteelFangs,hindstung:true,hunter:30,swift:1))==
                VprRotation.SwiftskinsSting &&
            Gcd(St(level:30,combo:VprRotation.SteelFangs,hindsbane:true,hunter:30,swift:1))==
                VprRotation.SwiftskinsSting,
            "VPR chooses the middle for a pending Hind venom before merely refreshing a buff");
        check(Gcd(St(level:29,combo:VprRotation.HuntersSting,hindsbane:true))==VprRotation.SteelFangs &&
            Gcd(St(level:29,combo:VprRotation.SwiftskinsSting,flankstung:true))==VprRotation.SteelFangs,
            "VPR does not request a single-target finisher below level thirty");

        // Level-by-level unlocks for the AoE dual-wield chain.
        check(Gcd(St(area:true,level:24,combo:VprRotation.SteelFangs))==VprRotation.HuntersSting &&
            Gcd(St(area:true,level:25))==VprRotation.SteelMaw &&
            Gcd(St(area:true,level:25,combo:VprRotation.SteelMaw,honedReavers:true))==VprRotation.SteelMaw &&
            Gcd(St(area:true,level:34,honedReavers:true))==VprRotation.SteelMaw &&
            Gcd(St(area:true,level:35,honedReavers:true))==VprRotation.ReavingMaw &&
            Gcd(St(area:true,level:35,honedSteel:true))==VprRotation.SteelMaw,
            "VPR uses single-target attacks before Steel Maw and respects Reaving Maw's level");
        check(Gcd(St(area:true,level:34,combo:VprRotation.SteelMaw,honedReavers:true))==VprRotation.SteelMaw &&
            Gcd(St(area:true,level:39,combo:VprRotation.SteelMaw,honedReavers:true))==VprRotation.ReavingMaw &&
            Gcd(St(area:true,level:39,combo:VprRotation.ReavingMaw,honedSteel:true))==VprRotation.SteelMaw,
            "VPR alternates Steel and Reaving Maw after both are learned");
        check(Gcd(St(area:true,level:40,combo:VprRotation.SteelMaw))==VprRotation.HuntersBite &&
            Gcd(St(area:true,level:44,combo:VprRotation.SteelMaw,hunter:30,swift:1))==VprRotation.HuntersBite &&
            Gcd(St(area:true,level:45,combo:VprRotation.SteelMaw,hunter:30,swift:1))==VprRotation.SwiftskinsBite &&
            Gcd(St(area:true,level:45,combo:VprRotation.SteelMaw,hunter:1,swift:30))==VprRotation.HuntersBite &&
            Gcd(St(area:true,level:45,combo:VprRotation.SteelMaw,hunter:0,swift:30))==VprRotation.HuntersBite &&
            Gcd(St(area:true,level:45,combo:VprRotation.SteelMaw,hunter:30,swift:0))==VprRotation.SwiftskinsBite,
            "VPR respects Hunter's/Swiftskin's Bite levels and refreshes missing or earlier buffs");
        check(Gcd(St(area:true,level:49,combo:VprRotation.HuntersBite,honedReavers:true,grimhunter:true))==
                VprRotation.ReavingMaw,
            "VPR restarts a Maw chain below level fifty instead of requesting a finisher");
        check(new[] { VprRotation.HuntersBite,VprRotation.SwiftskinsBite }.All(mid =>
                Gcd(St(area:true,level:50,combo:mid))==VprRotation.JaggedMaw &&
                Gcd(St(area:true,level:50,combo:mid,grimhunter:true))==VprRotation.JaggedMaw &&
                Gcd(St(area:true,level:50,combo:mid,grimskin:true))==VprRotation.BloodiedMaw &&
                Gcd(St(area:true,level:70,combo:mid,grimhunter:true,grimskin:true))==VprRotation.JaggedMaw),
            "VPR spends AoE venom with Jagged/Bloodied Maw from either bite");
        check(Gcd(St(area:true,level:50,combo:VprRotation.HuntersBite,grimhunter:true))==VprRotation.JaggedMaw &&
            Gcd(St(area:true,level:50,combo:VprRotation.HuntersBite,grimskin:true))==VprRotation.BloodiedMaw,
            "VPR maps Grimhunter to Jagged Maw and Grimskin to Bloodied Maw");

        // Full single-target dual-wield cycle at the cap.
        var s=St();
        uint[] singleCycle=
        [
            VprRotation.SteelFangs,VprRotation.HuntersSting,VprRotation.FlankstingStrike,
            VprRotation.ReavingFangs,VprRotation.SwiftskinsSting,VprRotation.HindstingStrike,
            VprRotation.SteelFangs,VprRotation.HuntersSting,VprRotation.FlanksbaneFang,
            VprRotation.ReavingFangs,VprRotation.SwiftskinsSting,VprRotation.HindsbaneFang,
            VprRotation.SteelFangs,VprRotation.HuntersSting,VprRotation.FlankstingStrike
        ];
        foreach (var expected in singleCycle)
        {
            check(Gcd(s)==expected,$"VPR single-target cycle expected {expected}, got {Gcd(s)}");
            s=s with {ComboAction=expected};
            if (expected==VprRotation.SteelFangs) s=s with {HonedSteel=false,HonedReavers=true};
            else if (expected==VprRotation.ReavingFangs) s=s with {HonedSteel=true,HonedReavers=false};
            else if (expected==VprRotation.HuntersSting)
                s=s with {HuntersInstinctRemaining=40,SwiftscaledRemaining=Math.Max(0,s.SwiftscaledRemaining-3)};
            else if (expected==VprRotation.SwiftskinsSting)
                s=s with {SwiftscaledRemaining=40,HuntersInstinctRemaining=Math.Max(0,s.HuntersInstinctRemaining-3)};
            else if (expected==VprRotation.FlankstingStrike) s=s with {Flankstung=false,Hindstung=true};
            else if (expected==VprRotation.HindstingStrike) s=s with {Hindstung=false,Flanksbane=true};
            else if (expected==VprRotation.FlanksbaneFang) s=s with {Flanksbane=false,Hindsbane=true};
            else if (expected==VprRotation.HindsbaneFang) s=s with {Hindsbane=false,Flankstung=true};
        }

        // Full AoE dual-wield cycle at the cap, including buff refresh and venom alternation.
        s=St(area:true);
        uint[] areaCycle=
        [
            VprRotation.SteelMaw,VprRotation.HuntersBite,VprRotation.JaggedMaw,
            VprRotation.ReavingMaw,VprRotation.SwiftskinsBite,VprRotation.BloodiedMaw,
            VprRotation.SteelMaw,VprRotation.HuntersBite,VprRotation.JaggedMaw,
            VprRotation.ReavingMaw,VprRotation.SwiftskinsBite,VprRotation.BloodiedMaw
        ];
        foreach (var expected in areaCycle)
        {
            check(Gcd(s)==expected,$"VPR AoE cycle expected {expected}, got {Gcd(s)}");
            s=s with {ComboAction=expected};
            if (expected==VprRotation.SteelMaw) s=s with {HonedSteel=false,HonedReavers=true};
            else if (expected==VprRotation.ReavingMaw) s=s with {HonedSteel=true,HonedReavers=false};
            else if (expected==VprRotation.HuntersBite)
                s=s with {HuntersInstinctRemaining=40,SwiftscaledRemaining=Math.Max(0,s.SwiftscaledRemaining-3)};
            else if (expected==VprRotation.SwiftskinsBite)
                s=s with {SwiftscaledRemaining=40,HuntersInstinctRemaining=Math.Max(0,s.HuntersInstinctRemaining-3)};
            else if (expected==VprRotation.JaggedMaw) s=s with {Grimhunter=false,Grimskin=true};
            else if (expected==VprRotation.BloodiedMaw) s=s with {Grimskin=false,Grimhunter=true};
        }
        check(areaCycle.All(VprRotation.IsGcdAction),"VPR AoE cycle stays inside the level-70 kit");

        // Twinblade charges, single-target coils, and level-70 pack Dens.
        check(Gcd(St(level:64,twin:true))==VprRotation.SteelFangs &&
            Gcd(St(level:65,twin:true,combo:VprRotation.SteelFangs))==VprRotation.HuntersSting &&
            Gcd(St(level:65,area:true,twin:true))==VprRotation.Vicewinder &&
            Gcd(St(level:69,area:true,twin:true))==VprRotation.Vicewinder &&
            Gcd(St(level:70,twin:true))==VprRotation.Vicewinder &&
            Gcd(St(level:70,area:true,twin:true))==VprRotation.Vicepit &&
            Gcd(St(level:70,area:true,twin:false))==VprRotation.SteelMaw,
            "VPR opens Vicewinder/Vicepit only at the right level and outside an active dual combo");
        check(Gcd(St(twin:false,dread:1,hunter:5,swift:20))==VprRotation.HuntersCoil &&
            Gcd(St(twin:false,dread:1,hunter:20,swift:5))==VprRotation.SwiftskinsCoil &&
            Gcd(St(twin:false,dread:1,hunter:0,swift:20))==VprRotation.HuntersCoil &&
            Gcd(St(twin:false,dread:1,hunter:20,swift:0))==VprRotation.SwiftskinsCoil &&
            Gcd(St(twin:false,dread:2))==VprRotation.SwiftskinsCoil &&
            Gcd(St(twin:false,dread:3))==VprRotation.HuntersCoil,
            "VPR chooses the needed Coil and always completes a pending single-target chain");
        check(Gcd(St(area:true,twin:false,dread:4,hunter:5,swift:20))==VprRotation.HuntersDen &&
            Gcd(St(area:true,twin:false,dread:4,hunter:20,swift:5))==VprRotation.SwiftskinsDen &&
            Gcd(St(area:true,twin:false,dread:5))==VprRotation.SwiftskinsDen &&
            Gcd(St(area:true,twin:false,dread:6))==VprRotation.HuntersDen,
            "VPR chooses the needed Den and always completes a pending pack chain");
        check(Gcd(St(level:69,area:true,twin:false,dread:4))!=VprRotation.HuntersDen &&
            Gcd(St(level:69,area:true,twin:false,dread:4))!=VprRotation.SwiftskinsDen &&
            Gcd(St(level:64,twin:false,dread:1))!=VprRotation.HuntersCoil &&
            Gcd(St(level:64,twin:false,dread:1))!=VprRotation.SwiftskinsCoil,
            "VPR never requests a Coil or Den above the learned level");
        check(Gcd(St(area:true,twin:true))==VprRotation.Vicepit &&
            Gcd(St(area:true,twin:false,dread:4,hunter:0,swift:0,combo:VprRotation.Vicepit))==VprRotation.HuntersDen &&
            Gcd(St(area:true,twin:false,dread:5,combo:VprRotation.HuntersDen))==VprRotation.SwiftskinsDen &&
            Gcd(St(area:true,twin:false,dread:0,combo:VprRotation.SwiftskinsDen))==VprRotation.SteelMaw,
            "VPR runs Vicepit into both Dens and returns to the AoE loop");
        check(Gcd(St(twin:true))==VprRotation.Vicewinder &&
            Gcd(St(twin:false,dread:1,combo:VprRotation.Vicewinder))==VprRotation.HuntersCoil &&
            Gcd(St(twin:false,dread:2,combo:VprRotation.HuntersCoil))==VprRotation.SwiftskinsCoil &&
            Gcd(St(twin:false,dread:0,combo:VprRotation.SwiftskinsCoil))==VprRotation.SteelFangs,
            "VPR runs Vicewinder into both single-target Coils and returns to the dual loop");
        check(Gcd(St(area:true,combo:VprRotation.HuntersBite,hindstung:true,flankstung:true,flanksbane:true,
                hindsbane:true))==VprRotation.JaggedMaw &&
            Gcd(St(area:true,combo:VprRotation.SwiftskinsBite,hindstung:true,flankstung:true,flanksbane:true,
                hindsbane:true))==VprRotation.JaggedMaw,
            "VPR's AoE finisher choice uses AoE venom, not the single-target one");

        // Serpent's Tail: exclusive hidden abilities, no placeholder, no post-70 combo.
        check(Off(St(level:0,serpent:1)).Length==0 &&
            Off(St(level:54,serpent:1)).Length==0 &&
            Off(St(level:55,serpent:1)).SequenceEqual(new[]{VprRotation.DeathRattle}) &&
            Off(St(level:59,serpent:2)).Length==0 &&
            Off(St(level:60,serpent:2)).SequenceEqual(new[]{VprRotation.LastLash}) &&
            Off(St(level:70,serpent:2)).SequenceEqual(new[]{VprRotation.LastLash}) &&
            Off(St(level:70,serpent:0)).Length==0 &&
            Off(St(level:70,serpent:3)).Length==0 &&
            Off(St(level:70,serpent:7)).Length==0,
            "VPR yields only the matching Death Rattle or Last Lash at the learned level");
        check(Off(St(level:70,serpent:1)).Concat(Off(St(level:70,serpent:2)))
                .All(a=>a is VprRotation.DeathRattle or VprRotation.LastLash) &&
            Off(St(level:100,serpent:1)).SequenceEqual(new[]{VprRotation.DeathRattle}) &&
            Off(St(level:100,serpent:2)).SequenceEqual(new[]{VprRotation.LastLash}) &&
            Off(St(level:100,serpent:3)).Length==0,
            "VPR never requests Reawaken-era Serpent's Tail states or the level-78+ skills");
        check(Off(St(area:true,level:70,serpent:1)).SequenceEqual(new[]{VprRotation.DeathRattle}) &&
            Off(St(area:true,level:70,serpent:2)).SequenceEqual(new[]{VprRotation.LastLash}),
            "VPR lets the game decide whether the warranted Serpent's Tail ability is valid in the area");

        // Weave and recast gates.
        check(VprRotation.CanWeave(VprRotation.DeathRattle,0.39f,0)==false &&
            VprRotation.CanWeave(VprRotation.DeathRattle,0.4f,0) &&
            VprRotation.CanWeave(VprRotation.LastLash,1.24f,1)==false &&
            VprRotation.CanWeave(VprRotation.LastLash,1.25f,1) &&
            VprRotation.CanWeave(VprRotation.DeathRattle,1.3f,0) &&
            VprRotation.CanWeave(VprRotation.DeathRattle,1.4f,1) &&
            VprRotation.CanWeave(VprRotation.DeathRattle,1.4f,2)==false &&
            VprRotation.CanWeave(VprRotation.DeathRattle,1.4f,-1)==false &&
            VprRotation.CanWeave(VprRotation.SteelFangs,1.4f,0)==false &&
            VprRotation.CanWeave(VprRotation.SerpentsTailPlaceholder,1.4f,0)==false,
            "VPR gates only its two damaging oGCDs with one/two-weave windows");
        check(VprRotation.CanUseWeaponskill(false,0) &&
            VprRotation.CanUseWeaponskill(false,-1)==false &&
            VprRotation.CanUseWeaponskill(true,0.05f) &&
            VprRotation.CanUseWeaponskill(true,0.051f)==false &&
            VprRotation.CanUseWeaponskill(true,1.0f)==false,
            "VPR respects GCD recast readiness at the boundary");

        // Native levels above the cap are clamped to the level-70 kit.
        check(Gcd(St(area:true,level:100,twin:true))==VprRotation.Vicepit &&
            Gcd(St(level:100,twin:true))==VprRotation.Vicewinder &&
            Gcd(St(area:true,level:100,honedReavers:true))==VprRotation.ReavingMaw &&
            Gcd(St(level:100,combo:VprRotation.HuntersSting,hindstung:true,hindsbane:true))==
                VprRotation.FlankstingStrike,
            "VPR treats native 71+ jobs as level 70 and never returns over-cap actions");
        uint[] allowed=gcdKit.Concat(ogcdKit).ToArray();
        uint[] clampedActions=
        [
            Gcd(St(level:100,twin:true)),
            Gcd(St(area:true,level:100,twin:true)),
            Off(St(level:100,serpent:1))[0],
            Off(St(level:100,serpent:2))[0]
        ];
        check(clampedActions.All(allowed.Contains) &&
            !clampedActions.Contains(VprRotation.SerpentsTailPlaceholder) &&
            !allowed.Contains(VprRotation.SerpentsTailPlaceholder),
            "VPR's clamped outputs stay inside the level-70 whitelist and never return the placeholder");
    }
}
