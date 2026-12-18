using PyrosBunny.Core;

internal static class RdmChecks
{
    public static void Run(Action<bool,string> check)
    {
        static RdmState St(bool area=false,int level=70,uint combo=0,int black=0,int white=0,
            int stacks=0,bool dual=false,bool accelActive=false,bool accelReady=false,
            bool vfire=false,bool vstone=false,bool sword=false,bool melee=false,
            bool embolden=false,bool mana=false,bool fleche=false,bool c6=false,
            bool eng=false,bool corps=false) =>
            new(area,level,combo,black,white,stacks,dual,accelActive,accelReady,vfire,vstone,
                sword,melee,embolden,mana,fleche,c6,eng,corps);
        static uint Gcd(RdmState s)=>RdmRotation.Weaponskill(s);
        static uint[] Off(RdmState s)=>RdmRotation.OffGlobals(s).ToArray();

        check(Gcd(St(sword:true))==RdmRotation.JoltII &&
            Gcd(St(sword:true,combo:RdmRotation.EnchantedRiposte))==RdmRotation.JoltII &&
            Gcd(St(area:true,sword:true))==RdmRotation.VerthunderII,"RDM casts at range during Swordplay");
        check(Gcd(St(area:true,sword:true) with {InMoulinetRange=true})==RdmRotation.EnchantedMoulinet &&
            Gcd(St(sword:true,combo:RdmRotation.EnchantedMoulinet) with {InMoulinetRange=true})==RdmRotation.EnchantedMoulinetDeux &&
            Gcd(St(sword:true,combo:RdmRotation.EnchantedRiposte) with {InMoulinetRange=true})==RdmRotation.JoltII,
            "RDM 8y Moulinet range differs from 3y Riposte range after target count changes");
        check(RdmRotation.MaxLevel==70 && RdmRotation.Jolt==7503 && RdmRotation.JoltII==7524 &&
            RdmRotation.Verthunder==7505 && RdmRotation.Veraero==7507 &&
            RdmRotation.Verfire==7510 && RdmRotation.Verstone==7511 &&
            RdmRotation.VerthunderII==16524 && RdmRotation.VeraeroII==16525 &&
            RdmRotation.Scatter==7509 && RdmRotation.Impact==16526 &&
            RdmRotation.EnchantedRiposte==7527 && RdmRotation.EnchantedZwerchhau==7528 &&
            RdmRotation.EnchantedRedoublement==7529 && RdmRotation.EnchantedMoulinet==7530 &&
            RdmRotation.EnchantedMoulinetDeux==37002 && RdmRotation.EnchantedMoulinetTrois==37003 &&
            RdmRotation.Verflare==7525 && RdmRotation.Verholy==7526 &&
            RdmRotation.CorpsACorps==7506 && RdmRotation.Fleche==7517 &&
            RdmRotation.Acceleration==7518 && RdmRotation.ContreSixte==7519 &&
            RdmRotation.Embolden==7520 && RdmRotation.Manafication==7521 &&
            RdmRotation.Engagement==16527 && RdmRotation.DualcastStatus==1249 &&
            RdmRotation.AccelerationStatus==1238 && RdmRotation.VerfireReadyStatus==1234 &&
            RdmRotation.VerstoneReadyStatus==1235 && RdmRotation.MagickedSwordplayStatus==3875,
            "RDM level-70 action IDs, statuses and cap");

        uint[] gcdKit =
        [
            RdmRotation.Jolt,RdmRotation.JoltII,RdmRotation.Verthunder,RdmRotation.Veraero,
            RdmRotation.Verfire,RdmRotation.Verstone,RdmRotation.VerthunderII,RdmRotation.VeraeroII,
            RdmRotation.Scatter,RdmRotation.Impact,RdmRotation.EnchantedRiposte,
            RdmRotation.EnchantedZwerchhau,RdmRotation.EnchantedRedoublement,
            RdmRotation.EnchantedMoulinet,RdmRotation.EnchantedMoulinetDeux,
            RdmRotation.EnchantedMoulinetTrois,RdmRotation.Verflare,RdmRotation.Verholy
        ];
        uint[] ogcdKit =
        [
            RdmRotation.Embolden,RdmRotation.Manafication,RdmRotation.Acceleration,
            RdmRotation.Fleche,RdmRotation.ContreSixte,RdmRotation.Engagement,RdmRotation.CorpsACorps
        ];
        uint[] forbidden =
        [
            0,RdmRotation.Vercure,RdmRotation.Verraise,RdmRotation.Displacement,RdmRotation.Swiftcast,
            16530,25858,25855,25856,7515,7561
        ];
        check(gcdKit.All(RdmRotation.IsGcdAction) && ogcdKit.All(RdmRotation.IsOffGlobal) &&
            gcdKit.All(a=>!RdmRotation.IsOffGlobal(a)) && ogcdKit.All(a=>!RdmRotation.IsGcdAction(a)) &&
            forbidden.All(a=>!gcdKit.Contains(a) && !ogcdKit.Contains(a)),
            "RDM separates GCDs from oGCDs and excludes utility and post-70 actions");
        check(RdmRotation.CanUseOnSingleTarget(RdmRotation.Verflare) &&
            RdmRotation.CanUseOnSingleTarget(RdmRotation.Verholy) &&
            RdmRotation.CanUseOnSingleTarget(RdmRotation.ContreSixte) &&
            !RdmRotation.CanUseOnSingleTarget(RdmRotation.Impact) &&
            !RdmRotation.CanUseOnSingleTarget(16530) &&
            !RdmRotation.CanUseOnSingleTarget(25858) &&
            !RdmRotation.CanUseOnSingleTarget(RdmRotation.EnchantedRedoublement),
            "RDM allows full-primary splash actions on one target only");

        check(Gcd(St(level:0))==0 && Gcd(St(level:-1))==0 && Gcd(St(level:1))==0 &&
            Off(St(level:0,fleche:true,embolden:true,corps:true)).Length==0,
            "RDM requests nothing below level two or with an invalid level");

        // Short/long spell alternation, procs and Acceleration.
        check(Gcd(St())==RdmRotation.JoltII &&
            Gcd(St(level:61))==RdmRotation.Jolt &&
            Gcd(St(level:62))==RdmRotation.JoltII &&
            Gcd(St(level:25,vfire:true))==RdmRotation.Jolt &&
            Gcd(St(level:26,vfire:true))==RdmRotation.Verfire &&
            Gcd(St(level:29,vstone:true))==RdmRotation.Jolt &&
            Gcd(St(level:30,vstone:true))==RdmRotation.Verstone &&
            Gcd(St(level:2,dual:true))==RdmRotation.Jolt,
            "RDM respects Jolt II and proc level gates");
        check(Gcd(St(black:10,white:14,dual:true))==RdmRotation.Verthunder &&
            Gcd(St(black:14,white:10,dual:true))==RdmRotation.Veraero &&
            Gcd(St(black:10,white:14,dual:true,area:true))==RdmRotation.Impact &&
            Gcd(St(black:10,white:14,accelActive:true))==RdmRotation.Verthunder &&
            Gcd(St(black:10,white:14,accelActive:true,dual:true))==RdmRotation.JoltII,
            "RDM Dualcast and Acceleration choose balanced long spells and avoid double-spending");
        check(Gcd(St(level:4,dual:true,black:90,white:90))==RdmRotation.Verthunder &&
            Gcd(St(level:9,dual:true,black:90,white:90))==RdmRotation.Verthunder &&
            Gcd(St(level:10,dual:true,black:90,white:10))==RdmRotation.Veraero &&
            Gcd(St(level:3,dual:true))==RdmRotation.Jolt,
            "RDM long-spell families respect their unlock levels");
        check(Gcd(St(black:10,white:10,vfire:true,vstone:true))==RdmRotation.Verfire &&
            Gcd(St(black:11,white:10,vfire:true,vstone:true))==RdmRotation.Verstone &&
            Gcd(St(black:10,white:10,accelActive:true,dual:true,vfire:true))==RdmRotation.Verfire &&
            Gcd(St(black:30,white:10,vfire:true))==RdmRotation.JoltII &&
            Gcd(St(black:10,white:30,vstone:true))==RdmRotation.JoltII &&
            Gcd(St(black:19,white:10,vfire:true))==RdmRotation.Verfire &&
            Gcd(St(black:10,white:19,vstone:true))==RdmRotation.Verstone,
            "RDM spends the lower-mana proc without widening a large imbalance");

        // Level-70 single-target enchanted combo and finisher.
        check(Gcd(St(black:49,white:49,melee:true))==RdmRotation.JoltII &&
            Gcd(St(black:50,white:50,melee:true))==RdmRotation.EnchantedRiposte &&
            Gcd(St(black:50,white:50,sword:true,melee:true))==RdmRotation.EnchantedRiposte &&
            Gcd(St(black:50,white:50))==RdmRotation.JoltII,
            "RDM starts a paid combo or free combo only in melee range");
        check(Gcd(St(combo:RdmRotation.EnchantedRiposte,black:15,white:15,melee:true))==RdmRotation.EnchantedZwerchhau &&
            Gcd(St(combo:RdmRotation.BaseRiposte,black:15,white:15,melee:true))==RdmRotation.EnchantedZwerchhau &&
            Gcd(St(combo:RdmRotation.EnchantedRiposte,black:14,white:15))==RdmRotation.JoltII &&
            Gcd(St(combo:RdmRotation.EnchantedZwerchhau,black:15,white:15,melee:true))==RdmRotation.EnchantedRedoublement &&
            Gcd(St(combo:RdmRotation.BaseZwerchhau,black:15,white:15,melee:true))==RdmRotation.EnchantedRedoublement &&
            Gcd(St(combo:RdmRotation.EnchantedZwerchhau,black:15,white:14))==RdmRotation.JoltII &&
            Gcd(St(combo:RdmRotation.EnchantedZwerchhau,black:0,white:0,sword:true,melee:true))==RdmRotation.EnchantedRedoublement,
            "RDM continues the enchanted combo only while its next step is affordable");
        check(Gcd(St(stacks:3,black:10,white:12))==RdmRotation.Verflare &&
            Gcd(St(stacks:3,black:12,white:10))==RdmRotation.Verholy &&
            Gcd(St(stacks:3,black:10,white:10))==RdmRotation.Verflare &&
            Gcd(St(level:68,stacks:3,black:12,white:10))==RdmRotation.Verflare &&
            Gcd(St(level:69,stacks:3,black:12,white:10))==RdmRotation.Verflare &&
            Gcd(St(stacks:3,black:12,white:10,combo:RdmRotation.EnchantedRedoublement))==RdmRotation.Verholy &&
            Gcd(St(stacks:2,black:50,white:50,melee:true))==RdmRotation.EnchantedRiposte,
            "RDM chooses the lower-mana finisher, honours Verholy's level gate and spends three stacks first");

        // AoE combo, finishers and Impact gates.
        check(Gcd(St(area:true,black:50,white:50,melee:true))==RdmRotation.EnchantedMoulinet &&
            Gcd(St(area:true,black:50,white:50,sword:true,melee:true))==RdmRotation.EnchantedMoulinet &&
            Gcd(St(area:true,black:49,white:49,melee:true))==RdmRotation.VerthunderII &&
            Gcd(St(area:true,black:50,white:50,melee:true,level:51))==RdmRotation.EnchantedRiposte,
            "RDM opens the enchanted Moulinet chain at 52+ in packs and respects its 50-mana cost");
        check(Gcd(St(area:true,combo:RdmRotation.EnchantedMoulinet,black:15,white:15,melee:true))==RdmRotation.EnchantedMoulinetDeux &&
            Gcd(St(area:true,combo:RdmRotation.BaseMoulinet,black:15,white:15,melee:true))==RdmRotation.EnchantedMoulinetDeux &&
            Gcd(St(area:true,combo:RdmRotation.EnchantedMoulinetDeux,black:15,white:15,melee:true))==RdmRotation.EnchantedMoulinetTrois &&
            Gcd(St(area:true,combo:RdmRotation.EnchantedMoulinetDeux,black:14,white:15,melee:true))==RdmRotation.VerthunderII &&
            Gcd(St(area:true,combo:RdmRotation.EnchantedMoulinetDeux,black:0,white:0,sword:true,melee:true))==RdmRotation.EnchantedMoulinetTrois,
            "RDM advances Moulinet to Deux and Trois with proper resource and level gates");
        check(Gcd(St(area:true,black:10,white:20))==RdmRotation.VerthunderII &&
            Gcd(St(area:true,black:20,white:10))==RdmRotation.VeraeroII &&
            Gcd(St(area:true,black:10,white:20,dual:true))==RdmRotation.Impact &&
            Gcd(St(area:true,black:10,white:20,accelActive:true))==RdmRotation.Impact &&
            Gcd(St(area:true,black:10,white:20,accelActive:true,dual:true))==RdmRotation.Impact &&
            Gcd(St(area:true,black:10,white:20,level:65,dual:true))==RdmRotation.Scatter &&
            Gcd(St(area:true,black:10,white:20,level:65))==RdmRotation.VerthunderII &&
            Gcd(St(area:true,black:20,white:10,level:65))==RdmRotation.VeraeroII &&
            Gcd(St(area:true,black:10,white:20,level:66))==RdmRotation.VerthunderII &&
            Gcd(St(area:true,level:15))==RdmRotation.Scatter &&
            Gcd(St(area:true,level:14))==RdmRotation.Jolt &&
            Gcd(St(area:true,black:20,white:10,level:21))==RdmRotation.VerthunderII &&
            Gcd(St(area:true,black:20,white:10,level:22))==RdmRotation.VeraeroII,
            "RDM area filler alternates mana spells with Impact/Scatter under Dualcast or Acceleration");

        // Manafication and oGCD weaving.
        check(Off(St(embolden:true,accelReady:true,fleche:true,c6:true,eng:true,corps:true))
                .SequenceEqual(new[]{RdmRotation.Embolden,RdmRotation.Acceleration,RdmRotation.Fleche,
                    RdmRotation.ContreSixte,RdmRotation.Engagement,RdmRotation.CorpsACorps}) &&
            Off(St(embolden:true,fleche:true,level:57)).SequenceEqual(new[]{RdmRotation.Fleche}) &&
            Off(St(embolden:true,fleche:true,level:58)).SequenceEqual(new[]{RdmRotation.Embolden,RdmRotation.Fleche}),
            "RDM uses buffs and damaging oGCDs in priority order with level gates");
        check(Off(St(mana:true,embolden:true)).SequenceEqual(new[]{RdmRotation.Embolden,RdmRotation.Manafication}) &&
            Off(St(mana:true,level:59)).Length==0 &&
            Off(St(mana:true,level:60,combo:RdmRotation.EnchantedRiposte)).Length==0 &&
            Off(St(mana:true,level:60,combo:RdmRotation.EnchantedMoulinetDeux)).Length==0 &&
            Off(St(mana:true,level:60,sword:true)).Length==0 &&
            Off(St(mana:true,level:60,stacks:3)).Length==0 &&
            Off(St(mana:true,level:60,stacks:2)).Contains(RdmRotation.Manafication),
            "RDM uses Manafication only out of a combo, without existing Swordplay or a finisher waiting");
        check(Off(St(accelReady:true,dual:true)).Length==0 &&
            Off(St(accelReady:true,accelActive:true)).Length==0 &&
            Off(St(accelReady:true)).SequenceEqual(new[]{RdmRotation.Acceleration}) &&
            Off(St(accelReady:true,level:49)).Length==0 &&
            Off(St(eng:true,level:39)).Length==0 &&
            Off(St(eng:true,level:40)).SequenceEqual(new[]{RdmRotation.Engagement}) &&
            Off(St(c6:true,level:55)).Length==0 &&
            Off(St(c6:true,level:56)).SequenceEqual(new[]{RdmRotation.ContreSixte}) &&
            Off(St(corps:true,level:5)).Length==0 &&
            Off(St(corps:true,level:6)).SequenceEqual(new[]{RdmRotation.CorpsACorps}),
            "RDM never wastes Acceleration and respects oGCD unlock levels");
        check(!Off(St(eng:true)).Contains(RdmRotation.Displacement) &&
            !Off(St(embolden:true)).Contains(RdmRotation.Vercure) &&
            !Off(St(embolden:true)).Contains(RdmRotation.Verraise) &&
            !Off(St(embolden:true)).Contains(RdmRotation.Swiftcast),
            "RDM damage rotation never requests backstep, healing, raise or Swiftcast");

        var variants = new[]
        {
            St(black:10,white:20,dual:true),
            St(black:50,white:50,melee:true),
            St(area:true,black:10,white:20,dual:true),
            St(area:true,black:50,white:50,melee:true),
            St(stacks:3,black:12,white:10),
            St(embolden:true,mana:true,accelReady:true,fleche:true,c6:true,eng:true,corps:true),
            St(combo:RdmRotation.EnchantedZwerchhau,black:15,white:15),
        };
        check(variants.All(s=>Gcd(s)==Gcd(s with { Level=100 }) &&
                Off(s).SequenceEqual(Off(s with { Level=120 })) &&
                !forbidden.Contains(Gcd(s)) && Off(s).All(a=>!forbidden.Contains(a))),
            "RDM clamps native levels above 70 and never emits forbidden actions");

        // Drive full GCD cycles by hand and verify the intended loop.
        var neutral=St();
        check(Gcd(neutral)==RdmRotation.JoltII,
            "RDM opens a neutral single-target cycle with the short hardcast");
        check(Gcd(neutral with { Dualcast=true })==RdmRotation.Verthunder &&
            Gcd(neutral with { Dualcast=true,BlackMana=6,WhiteMana=0,VerfireReady=true })==RdmRotation.Veraero &&
            Gcd(neutral with { Dualcast=true,BlackMana=12,WhiteMana=0 })==RdmRotation.Veraero &&
            Gcd(neutral with { Dualcast=true,BlackMana=0,WhiteMana=12 })==RdmRotation.Verthunder,
            "RDM alternates instant Verthunder and Veraero to pull both mana toward 50");
        check(Gcd(St(combo:RdmRotation.EnchantedRedoublement,stacks:3,black:55,white:55))==RdmRotation.Verflare &&
            Gcd(St(combo:RdmRotation.EnchantedMoulinetTrois,area:true,stacks:3,black:60,white:55))==RdmRotation.Verholy &&
            Gcd(St(combo:RdmRotation.EnchantedMoulinetTrois,area:true,stacks:3,black:55,white:60))==RdmRotation.Verflare,
            "RDM immediately follows each completed three-step combo with a finisher");

        check(RdmRotation.CanWeave(RdmRotation.Fleche,0.4f,0) &&
            !RdmRotation.CanWeave(RdmRotation.Fleche,0.39f,0) &&
            RdmRotation.CanWeave(RdmRotation.Fleche,1.25f,1) &&
            !RdmRotation.CanWeave(RdmRotation.Fleche,1.24f,1) &&
            !RdmRotation.CanWeave(RdmRotation.Fleche,2.4f,2) &&
            !RdmRotation.CanWeave(RdmRotation.Fleche,0f,0) &&
            !RdmRotation.CanWeave(RdmRotation.Fleche,-1f,0) &&
            !RdmRotation.CanWeave(RdmRotation.Fleche,2.4f,-1) &&
            !RdmRotation.CanWeave(RdmRotation.JoltII,2.4f,0) &&
            !RdmRotation.CanWeave(RdmRotation.Vercure,2.4f,0) &&
            RdmRotation.CanUseWeaponskill(false,0f) &&
            !RdmRotation.CanUseWeaponskill(false,-1f) &&
            RdmRotation.CanUseWeaponskill(true,0.05f) &&
            !RdmRotation.CanUseWeaponskill(true,0.051f),
            "RDM weave windows, GCD lock and invalid inputs are bounded");
    }
}
