using PyrosBunny.Core;

internal static class NinChecks
{
    public static void Run(Action<bool,string> check)
    {
        static NinState St(bool area=false,int level=70,uint combo=0,byte ninki=0,byte kazi=0,
            float trick=30,bool shadow=false,bool kassatsu=false,bool tcj=false,bool mudra=false,
            NinjutsuKind plan=NinjutsuKind.None,int step=0,bool mug=false,bool dream=false,
            bool assassinate=false,bool kassatsuReady=false,bool tcjReady=false,bool ninkiReady=false) =>
            new(area,level,combo,ninki,kazi,trick,shadow,kassatsu,tcj,mudra,plan,step,mug,dream,
                assassinate,kassatsuReady,tcjReady,ninkiReady);
        static uint Gcd(NinState s)=>NinRotation.Weaponskill(s);
        static uint[] Ogcds(NinState s)=>NinRotation.OffGlobals(s).ToArray();

        check(NinRotation.NextMudra(St(),false)==0 && Gcd(St())==NinRotation.SpinningEdge &&
            NinRotation.NextMudra(St(mudra:true,plan:NinjutsuKind.Raiton,step:1),false)==NinRotation.Chi,
            "Empty charges permit a combo but do not interrupt an active seal");
        check(NinRotation.MaxLevel==70,"NIN level-70 bunny cap is 70");
        check(NinRotation.ChoosePlan(St())==NinjutsuKind.Raiton &&
            NinRotation.ChoosePlan(St(level:35))==NinjutsuKind.Raiton &&
            NinRotation.ChoosePlan(St(level:34))==NinjutsuKind.Fuma &&
            NinRotation.ChoosePlan(St(level:30))==NinjutsuKind.Fuma &&
            NinRotation.ChoosePlan(St(level:29))==NinjutsuKind.None,
            "NIN single-target ninjutsu level progression");
        check(NinRotation.ChoosePlan(St(level:100))==NinjutsuKind.Raiton,
            "NIN native level above 70 remains a level-70 Raiton kit");
        check(NinRotation.ChoosePlan(St(trick:2.5f))==NinjutsuKind.Suiton &&
            NinRotation.ChoosePlan(St(trick:2.51f))==NinjutsuKind.Raiton &&
            NinRotation.ChoosePlan(St(trick:0,shadow:true))==NinjutsuKind.Raiton &&
            NinRotation.ChoosePlan(St(level:44,trick:0))==NinjutsuKind.Raiton &&
            NinRotation.ChoosePlan(St(level:45,trick:0))==NinjutsuKind.Suiton,
            "NIN prepares Suiton only for an imminent Trick Attack without Shadow Walker");
        check(NinRotation.ChoosePlan(St(area:true,level:35))==NinjutsuKind.Katon &&
            NinRotation.ChoosePlan(St(area:true,level:34))==NinjutsuKind.Fuma &&
            NinRotation.ChoosePlan(St(area:true,level:100))==NinjutsuKind.Katon,
            "NIN area plan uses Katon from level 35 and Fuma below it");
        check(NinRotation.ChoosePlan(St(area:true,plan:NinjutsuKind.Raiton))==NinjutsuKind.Raiton,
            "NIN preserves an already-started gesture plan");

        check(NinRotation.NextMudra(St())==NinRotation.Ten &&
            NinRotation.NextMudra(St(plan:NinjutsuKind.Raiton,step:0))==NinRotation.Ten &&
            NinRotation.NextMudra(St(plan:NinjutsuKind.Raiton,step:1,mudra:true))==NinRotation.Chi &&
            NinRotation.NextMudra(St(plan:NinjutsuKind.Raiton,step:2,mudra:true))==0,
            "NIN Raiton mudra order is Ten then Chi");
        check(NinRotation.NextMudra(St(plan:NinjutsuKind.Fuma,step:0,mudra:true))==NinRotation.Ten &&
            NinRotation.NextMudra(St(area:true,plan:NinjutsuKind.Katon,step:0,mudra:true))==NinRotation.Chi &&
            NinRotation.NextMudra(St(area:true,plan:NinjutsuKind.Katon,step:1,mudra:true))==NinRotation.Ten &&
            NinRotation.NextMudra(St(plan:NinjutsuKind.Suiton,step:0,mudra:true))==NinRotation.Ten &&
            NinRotation.NextMudra(St(plan:NinjutsuKind.Suiton,step:1,mudra:true))==NinRotation.Chi &&
            NinRotation.NextMudra(St(plan:NinjutsuKind.Suiton,step:2,mudra:true))==NinRotation.Jin,
            "NIN Fuma, Katon and Suiton mudra order");
        check(NinRotation.NextMudra(St(mudra:true))==0 &&
            NinRotation.NextMudra(St(tcj:true))==0 &&
            NinRotation.NextMudra(St(level:29))==0,
            "NIN does not mix gestures into Ten Chi Jin or an unknown manual Mudra sequence");

        check(NinRotation.NinjutsuReady(St(plan:NinjutsuKind.Raiton,step:1))==0 &&
            NinRotation.NinjutsuReady(St(plan:NinjutsuKind.Raiton,step:2))==NinRotation.Ninjutsu &&
            NinRotation.NinjutsuReady(St(plan:NinjutsuKind.Suiton,step:2))==0 &&
            NinRotation.NinjutsuReady(St(plan:NinjutsuKind.Suiton,step:3))==NinRotation.Ninjutsu &&
            NinRotation.NinjutsuReady(St(plan:NinjutsuKind.Raiton,step:2,tcj:true))==0,
            "NIN finishing Ninjutsu waits for a complete plan and is disabled during Ten Chi Jin");
        check(NinRotation.TenChiJinMudra(0)==NinRotation.Ten &&
            NinRotation.TenChiJinMudra(1)==NinRotation.Chi &&
            NinRotation.TenChiJinMudra(2)==NinRotation.Jin &&
            NinRotation.TenChiJinMudra(3)==0,
            "NIN Ten Chi Jin fixed order maps Ten to Fuma, Chi to Raiton and Jin to Suiton");

        check(NinRotation.WantsKassatsu(St(kassatsuReady:true)) &&
            NinRotation.WantsKassatsu(St(area:true,kassatsuReady:true)) &&
            !NinRotation.WantsKassatsu(St(kassatsuReady:true,trick:0)) &&
            !NinRotation.WantsKassatsu(St(kassatsuReady:false)) &&
            !NinRotation.WantsKassatsu(St(kassatsuReady:true,kassatsu:true)) &&
            !NinRotation.WantsKassatsu(St(level:49,kassatsuReady:true)) &&
            !NinRotation.WantsKassatsu(St(area:true,level:34,kassatsuReady:true)),
            "NIN reserves Kassatsu for ready Raiton or Katon at level 50 and above");

        check(Gcd(St())==NinRotation.SpinningEdge &&
            Gcd(St(combo:NinRotation.SpinningEdge))==NinRotation.GustSlash &&
            Gcd(St(combo:NinRotation.GustSlash,kazi:0))==NinRotation.ArmorCrush &&
            Gcd(St(combo:NinRotation.GustSlash,kazi:3))==NinRotation.AeolianEdge,
            "NIN level-70 single-target combo spends Armor Crush at zero Kazematoi and Aeolian at three");
        check(Gcd(St(level:53,combo:NinRotation.GustSlash,kazi:0))==NinRotation.AeolianEdge &&
            Gcd(St(level:25,combo:NinRotation.GustSlash))==NinRotation.SpinningEdge &&
            Gcd(St(level:3,combo:NinRotation.SpinningEdge))==NinRotation.SpinningEdge &&
            Gcd(St(level:100,combo:NinRotation.GustSlash,kazi:0))==NinRotation.ArmorCrush,
            "NIN single-target weaponskill level gates and level-100 clamp");
        check(Gcd(St(area:true))==NinRotation.DeathBlossom &&
            Gcd(St(area:true,combo:NinRotation.DeathBlossom))==NinRotation.HakkeMujinsatsu &&
            Gcd(St(area:true,combo:NinRotation.HakkeMujinsatsu))==NinRotation.DeathBlossom &&
            Gcd(St(area:true,level:51,combo:NinRotation.DeathBlossom))==NinRotation.DeathBlossom &&
            Gcd(St(area:true,level:37))==NinRotation.SpinningEdge,
            "NIN area weaponskills use Death Blossom then Hakke only from its level");
        check(Gcd(St(mudra:true))==0 && Gcd(St(plan:NinjutsuKind.Raiton))==0 &&
            Gcd(St(tcj:true))==0 && Gcd(St(level:0))==0,
            "NIN weaponskills pause during an active ninjutsu plan, Mudra and Ten Chi Jin");

        check(Ogcds(St()).Length==0,"NIN no oGCD is offered while every cooldown is unavailable");
        check(Ogcds(St(shadow:true,trick:0)).First()==NinRotation.TrickAttack &&
            Ogcds(St(shadow:true,trick:1)).All(a=>a!=NinRotation.TrickAttack) &&
            Ogcds(St(shadow:false,trick:0)).All(a=>a!=NinRotation.TrickAttack) &&
            Ogcds(St(level:17,shadow:true,trick:0)).All(a=>a!=NinRotation.TrickAttack),
            "NIN Trick Attack requires Shadow Walker, readiness and level 18");
        check(Ogcds(St(kassatsuReady:true)).First()==NinRotation.Kassatsu &&
            Ogcds(St(kassatsuReady:true,kassatsu:true)).All(a=>a!=NinRotation.Kassatsu) &&
            Ogcds(St(area:true,kassatsuReady:true)).First()==NinRotation.Kassatsu,
            "NIN Kassatsu precedes the next empowered ninjutsu and is not repeated while active");
        check(Ogcds(St(mug:true,ninki:60)).Contains(NinRotation.Mug) &&
            Ogcds(St(mug:true,ninki:61)).All(a=>a!=NinRotation.Mug) &&
            Ogcds(St(mug:false,ninki:0)).All(a=>a!=NinRotation.Mug) &&
            Ogcds(St(level:14,mug:true,ninki:0)).All(a=>a!=NinRotation.Mug),
            "NIN weave Mug below the Ninki cap and only when ready at level 15");
        check(Ogcds(St(tcjReady:true)).Contains(NinRotation.TenChiJin) &&
            Ogcds(St(area:true,tcjReady:true)).First()==NinRotation.TenChiJin &&
            Ogcds(St(tcjReady:true,kassatsuReady:true)).First()==NinRotation.TenChiJin &&
            Ogcds(St(tcjReady:true,kassatsu:true)).All(a=>a!=NinRotation.TenChiJin) &&
            Ogcds(St(tcjReady:true,trick:0)).All(a=>a!=NinRotation.TenChiJin) &&
            Ogcds(St(level:69,tcjReady:true)).All(a=>a!=NinRotation.TenChiJin),
            "NIN permits TCJ in packs, respects active Kassatsu and single-target Suiton");
        check(Ogcds(St(dream:true,assassinate:true)).SequenceEqual(new uint[]
            { NinRotation.DreamWithinADream, NinRotation.Assassinate }) &&
            Ogcds(St(level:55,dream:true,assassinate:true)).SequenceEqual(new uint[]{NinRotation.Assassinate}) &&
            Ogcds(St(level:39,dream:true)).Length==0,
            "NIN Dream Within a Dream and Assassinate readiness gates");
        check(Ogcds(St(ninki:49,ninkiReady:true)).All(a=>a is not (NinRotation.HellfrogMedium or NinRotation.Bhavacakra)) &&
            Ogcds(St(ninki:50,ninkiReady:true)).SequenceEqual(new uint[]{NinRotation.Bhavacakra}) &&
            Ogcds(St(area:true,ninki:50,ninkiReady:true)).SequenceEqual(new uint[]{NinRotation.HellfrogMedium}) &&
            Ogcds(St(level:67,ninki:50,ninkiReady:true)).SequenceEqual(new uint[]{NinRotation.HellfrogMedium}) &&
            Ogcds(St(ninki:50,ninkiReady:false)).Length==0 &&
            Ogcds(St(level:61,ninki:50,ninkiReady:true)).Length==0,
            "NIN spends fifty Ninki on Bhavacakra single-target or Hellfrog in area, subject to level");
        var allowed=new HashSet<uint>
        {
            NinRotation.TrickAttack,NinRotation.Mug,NinRotation.Kassatsu,NinRotation.TenChiJin,
            NinRotation.DreamWithinADream,NinRotation.Assassinate,NinRotation.HellfrogMedium,
            NinRotation.Bhavacakra
        };
        foreach(int level in new[]{1,15,18,29,30,35,40,50,56,62,67,68,70,71,80,100})
        foreach(bool area in new[]{false,true})
            check(Ogcds(St(area:area,level:level,trick:0,shadow:true,mug:true,dream:true,
                    assassinate:true,kassatsuReady:true,tcjReady:true,ninki:100,ninkiReady:true))
                .All(allowed.Contains),
                $"NIN offline rotation excludes post-70 and defensive actions (area={area}, level={level})");

        check(NinRotation.IsOffGlobal(NinRotation.Mug) && NinRotation.IsOffGlobal(36957) &&
            NinRotation.IsOffGlobal(NinRotation.TrickAttack) && NinRotation.IsOffGlobal(NinRotation.TenChiJin) &&
            !NinRotation.IsOffGlobal(NinRotation.Ten) && !NinRotation.IsOffGlobal(NinRotation.Ninjutsu) &&
            !NinRotation.IsOffGlobal(NinRotation.AeolianEdge) && !NinRotation.IsOffGlobal(25777) &&
            !NinRotation.IsOffGlobal(16493) && !NinRotation.IsOffGlobal(35722),
            "NIN weave gate accepts its own oGCDs including transformed Dokumori but not weaponskills or post-70 skills");
        check(NinRotation.CanWeave(NinRotation.TrickAttack,0.7f,0) &&
            !NinRotation.CanWeave(NinRotation.TrickAttack,0.69f,0) &&
            !NinRotation.CanWeave(NinRotation.TrickAttack,2.0f,2) &&
            !NinRotation.CanWeave(NinRotation.TrickAttack,0,0),
            "NIN first weave window and two-weave budget");
        check(NinRotation.CanWeave(36957,1.3f,1) &&
            !NinRotation.CanWeave(36957,1.29f,1) &&
            NinRotation.CanUseWeaponskill(false,0) &&
            !NinRotation.CanUseWeaponskill(true,2.0f) &&
            NinRotation.CanUseWeaponskill(true,0.04f) &&
            !NinRotation.CanUseWeaponskill(true,0.06f),
            "NIN second weave and weaponskill readiness boundaries");

        check(CombatGate.AllowSingleInPack(30,2258) && !CombatGate.AllowSingleInPack(30,2240),
            "Pack change preserves Trick but not filler");
        check(NinRotation.CanStartTenChiJin(St(tcjReady:true,trick:0),false) &&
            !NinRotation.CanStartTenChiJin(St(tcjReady:true,mudra:true),false),"TCJ may supply Suiton without charges");
        var seq=new NinSequence();
        seq.Waiting(1,0,false,false);
        seq.Seal(NinjutsuKind.Suiton,100);
        check(seq.Waiting(1,350,false,false) && seq.Step==1,"Keep step across delayed seal acknowledgement");
        check(!seq.Waiting(1,800,true,false) && seq.Step==1,"Resume on confirmation");
        seq.Seal(NinjutsuKind.Suiton,900);
        check(!seq.Waiting(1,1250,true,false) && seq.Step==2,"Retarget preserves second seal");
        seq.Seal(NinjutsuKind.Suiton,1400);
        seq.Finish(1900);
        check(seq.AwaitShadow(2150,false) && !seq.AwaitShadow(2300,true),"Allow for post-Suiton status delay");
        check(seq.ReserveTrick(2300,true) && !seq.ReserveTrick(3600,true),"Do not lock the next seals on an unavailable Trick");
        seq.StartTenChiJin(4000);
        check(seq.Waiting(1,4350,false,false) && seq.HoldingTenChiJin(4350),"TCJ activation latency");
        seq.Waiting(1,4600,false,true);
        seq.AdvanceTenChiJin(4700);
        check(!seq.Waiting(1,5800,false,true) && seq.TenChiJinStep==1,"TCJ target switch");
        seq.Waiting(1,6400,false,false);
        check(seq.TenChiJinStep==0,"TCJ expiration");
        seq.Seal(NinjutsuKind.Raiton,7000);
        check(!seq.Waiting(1,8000,false,false) && seq.Step==0,"Recover missing seal");
        Console.WriteLine("Ninja level-70 mudra plans, combo, Kazematoi, Trick/Suiton, Kassatsu, Ten Chi Jin, Ninki and weave timing passed.");
    }
}
