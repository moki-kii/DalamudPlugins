using PyrosBunny.Core;

internal static class SmnChecks
{
    public static void Run(Action<bool,string> check)
    {
        static SmnState St(bool area=false,int level=70,bool inBahamut=false,int attunement=0,
            bool ifritAttuned=false,bool titanAttuned=false,bool garudaAttuned=false,
            bool ifritReady=false,bool titanReady=false,bool garudaReady=false,
            int aetherflow=0,bool furtherRuin=false,bool bahamutReady=false,bool enkindleReady=false,
            bool searingReady=false,bool energyDrainReady=false,bool festerReady=false,
            bool painflareReady=false) =>
            new(area,level,inBahamut,attunement,ifritAttuned,titanAttuned,garudaAttuned,
                ifritReady,titanReady,garudaReady,aetherflow,furtherRuin,bahamutReady,
                enkindleReady,searingReady,energyDrainReady,festerReady,painflareReady);
        static uint Gcd(SmnState s)=>SmnRotation.Weaponskill(s);
        static uint[] Off(SmnState s)=>SmnRotation.OffGlobals(s).ToArray();

        check(SmnRotation.MaxLevel==70 &&
            SmnRotation.Ruin==163 && SmnRotation.RuinII==172 && SmnRotation.Fester==181 &&
            SmnRotation.EnergyDrain==16508 && SmnRotation.EnergySiphon==16510 &&
            SmnRotation.Painflare==3578 && SmnRotation.RuinIII==3579 &&
            SmnRotation.Outburst==16511 && SmnRotation.RuinIV==7426 &&
            SmnRotation.SummonIfrit==25805 && SmnRotation.SummonTitan==25806 &&
            SmnRotation.SummonGaruda==25807 && SmnRotation.SummonBahamut==7427 &&
            SmnRotation.EnkindleBahamut==7429 && SmnRotation.SearingLight==25801 &&
            SmnRotation.Deathflare==3582 && SmnRotation.AstralImpulse==25820 &&
            SmnRotation.AstralFlare==25821,
            "SMN level-70 action IDs and cap");
        check(SmnRotation.RubyRuin==25808 && SmnRotation.TopazRuin==25809 &&
            SmnRotation.EmeraldRuin==25810 && SmnRotation.RubyRuinII==25811 &&
            SmnRotation.TopazRuinII==25812 && SmnRotation.EmeraldRuinII==25813 &&
            SmnRotation.RubyOutburst==25814 && SmnRotation.TopazOutburst==25815 &&
            SmnRotation.EmeraldOutburst==25816 && SmnRotation.RubyRuinIII==25817 &&
            SmnRotation.TopazRuinIII==25818 && SmnRotation.EmeraldRuinIII==25819,
            "SMN concrete adjusted Gemshine and Precious Brilliance IDs");
        check(!SmnRotation.IsGcdAction(25823) && !SmnRotation.IsGcdAction(25824) &&
            !SmnRotation.IsGcdAction(25825) && !SmnRotation.IsGcdAction(25832) &&
            !SmnRotation.IsOffGlobal(36990) && !SmnRotation.IsGcdAction(25883) &&
            SmnRotation.IsGcdAction(SmnRotation.RubyRuinIII) &&
            SmnRotation.IsGcdAction(SmnRotation.AstralImpulse) &&
            SmnRotation.IsGcdAction(SmnRotation.RuinIV) &&
            SmnRotation.IsGcdAction(SmnRotation.SummonTitan),
            "SMN excludes base forms and level-71+ upgrades from its GCD kit");
        check(SmnRotation.IsGcdAction(SmnRotation.SummonBahamut) && !SmnRotation.IsOffGlobal(SmnRotation.SummonBahamut) &&
            SmnRotation.IsOffGlobal(SmnRotation.EnkindleBahamut) &&
            SmnRotation.IsOffGlobal(SmnRotation.SearingLight) &&
            SmnRotation.IsOffGlobal(SmnRotation.Deathflare) &&
            SmnRotation.IsOffGlobal(SmnRotation.EnergyDrain) &&
            SmnRotation.IsOffGlobal(SmnRotation.EnergySiphon) &&
            SmnRotation.IsOffGlobal(SmnRotation.Fester) &&
            SmnRotation.IsOffGlobal(SmnRotation.Painflare) &&
            !SmnRotation.IsOffGlobal(SmnRotation.AstralImpulse) &&
            !SmnRotation.IsOffGlobal(SmnRotation.RubyRuinIII) &&
            SmnRotation.IsSummonAction(SmnRotation.SummonIfrit) &&
            SmnRotation.IsSummonAction(SmnRotation.SummonTitan) &&
            SmnRotation.IsSummonAction(SmnRotation.SummonGaruda) &&
            !SmnRotation.IsSummonAction(SmnRotation.SummonBahamut),
            "SMN separates summoned GCDs, weaponskills and oGCD tools");
        check(Gcd(St(level:0))==0 && Gcd(St(area:true,level:-1))==0 &&
            Off(St(level:0,bahamutReady:true,energyDrainReady:true)).Length==0,
            "SMN requests nothing below level one");

        check(!SmnRotation.CanUseOnSingleTarget(SmnRotation.AstralFlare) &&
            !SmnRotation.CanUseOnSingleTarget(SmnRotation.RubyOutburst) &&
            !SmnRotation.CanUseOnSingleTarget(SmnRotation.RubyRuinIII) &&
            SmnRotation.CanUseOnSingleTarget(SmnRotation.SummonTitan) &&
            SmnRotation.CanUseOnSingleTarget(SmnRotation.EnkindleBahamut) &&
            SmnRotation.CanUseOnSingleTarget(SmnRotation.Deathflare) &&
            SmnRotation.CanUseOnSingleTarget(SmnRotation.RuinIV),
            "SMN keeps splash weaponskills pack-only but allows full-primary Deathflare and Ruin IV");
        check(SmnRotation.CanWeave(SmnRotation.EnergyDrain,0.4f,0) &&
            !SmnRotation.CanWeave(SmnRotation.EnergyDrain,0.39f,0) &&
            SmnRotation.CanWeave(SmnRotation.Fester,1.25f,1) &&
            !SmnRotation.CanWeave(SmnRotation.Fester,1.24f,1) &&
            !SmnRotation.CanWeave(SmnRotation.Fester,2.4f,2) &&
            !SmnRotation.CanWeave(SmnRotation.Fester,0f,0) &&
            !SmnRotation.CanWeave(SmnRotation.AstralImpulse,2.4f,0) &&
            SmnRotation.CanUseWeaponskill(false,0f) &&
            SmnRotation.CanUseWeaponskill(true,0.05f) &&
            !SmnRotation.CanUseWeaponskill(true,0.051f),
            "SMN weave windows and GCD clipping guards");

        var clamped = new[]
        {
            St(inBahamut:true,furtherRuin:true,searingReady:true,enkindleReady:true,energyDrainReady:true),
            St(attunement:4,titanAttuned:true,ifritReady:true),
            St(attunement:2,ifritAttuned:true,energyDrainReady:true,festerReady:true,aetherflow:1),
            St(furtherRuin:true,bahamutReady:true,energyDrainReady:true),
        };
        check(clamped.All(s=>Gcd(s)==Gcd(s with { Level=100 }) &&
                Off(s).SequenceEqual(Off(s with { Level=120 }))),
            "SMN clamps native levels above 70 to identical level-70 decisions");

        check(Gcd(St(inBahamut:true))==SmnRotation.AstralImpulse &&
            Gcd(St(inBahamut:true,furtherRuin:true))==SmnRotation.AstralImpulse &&
            Gcd(St(area:true,inBahamut:true))==SmnRotation.AstralFlare &&
            Gcd(St(area:true,inBahamut:true,furtherRuin:true))==SmnRotation.AstralFlare,
            "SMN spends Bahamut on Astral Impulse/Flare and holds Further Ruin during the trance");
        check(Gcd(St(attunement:2,ifritAttuned:true))==SmnRotation.RubyRuinIII &&
            Gcd(St(attunement:2,titanAttuned:true))==SmnRotation.TopazRuinIII &&
            Gcd(St(attunement:2,garudaAttuned:true))==SmnRotation.EmeraldRuinIII &&
            Gcd(St(area:true,attunement:2,ifritAttuned:true))==SmnRotation.RubyOutburst &&
            Gcd(St(area:true,attunement:2,titanAttuned:true))==SmnRotation.TopazOutburst &&
            Gcd(St(area:true,attunement:2,garudaAttuned:true))==SmnRotation.EmeraldOutburst,
            "SMN uses the concrete element attuned on Gemshine/Precious Brilliance");
        check(Gcd(St(attunement:1))==0 && Gcd(St(attunement:1,ifritAttuned:true,level:5))==0 &&
            Gcd(St(attunement:2,ifritAttuned:true,level:70,furtherRuin:true,titanReady:true))==SmnRotation.RubyRuinIII,
            "SMN never guesses an element or wastes Ruin IV while attunement remains");
        check(Gcd(St(attunement:1,ifritAttuned:true,level:54))==SmnRotation.RubyRuinIII &&
            Gcd(St(attunement:1,ifritAttuned:true,level:53))==SmnRotation.RubyRuinII &&
            Gcd(St(attunement:1,titanAttuned:true,level:30))==SmnRotation.TopazRuinII &&
            Gcd(St(attunement:1,garudaAttuned:true,level:29))==SmnRotation.EmeraldRuin &&
            Gcd(St(area:true,attunement:1,ifritAttuned:true,level:26))==SmnRotation.RubyOutburst &&
            Gcd(St(area:true,attunement:1,ifritAttuned:true,level:25))==SmnRotation.RubyRuin,
            "SMN selects the correct adjusted tier at lower levels and before lvl26 AoE");

        // Complete minute loop: Bahamut, then Titan -> Ifrit -> Garuda, then Ruin IV / filler.
        var opener=St(bahamutReady:true,searingReady:true,enkindleReady:true,energyDrainReady:true);
        check(!Off(opener).Contains(SmnRotation.SummonBahamut) &&
            !Off(opener).Any(SmnRotation.IsGcdAction) &&
            Gcd(opener)==SmnRotation.SummonBahamut,
            "SMN starts the minute loop with Summon Bahamut on the GCD before normal filler");
        var trance=St(inBahamut:true,searingReady:true,enkindleReady:true,energyDrainReady:true,ifritReady:true,titanReady:true,garudaReady:true);
        var tranceOff=Off(trance);
        check(tranceOff.Length==4 && tranceOff[0]==SmnRotation.SearingLight &&
            tranceOff[1]==SmnRotation.EnkindleBahamut && tranceOff[2]==SmnRotation.Deathflare &&
            tranceOff[3]==SmnRotation.EnergyDrain && Gcd(trance)==SmnRotation.AstralImpulse,
            "SMN trance uses Searing Light, Enkindle, Deathflare and Energy Drain without summoning early");
        check(Off(trance with { Area=true,EnergyDrainReady=true }).Contains(SmnRotation.EnergySiphon) &&
            !Off(trance with { Area=true,EnergyDrainReady=true }).Contains(SmnRotation.EnergyDrain),
            "SMN uses Energy Siphon only in packs and Energy Drain solo");

        var ready=St(ifritReady:true,titanReady:true,garudaReady:true);
        check(Gcd(ready)==SmnRotation.SummonTitan &&
            Gcd(ready with { Attunement=4,TitanAttuned=true })==SmnRotation.TopazRuinIII &&
            Gcd(ready with { Attunement=4,TitanAttuned=true,Area=true })==SmnRotation.TopazOutburst &&
            !Off(ready).Contains(SmnRotation.SummonBahamut),
            "SMN summons Titan first and spends Earth Attunement before another summon");
        var afterTitan=ready with { Attunement=0,TitanReady=false };
        check(Gcd(afterTitan)==SmnRotation.SummonIfrit &&
            Gcd(afterTitan with { Attunement=2,IfritAttuned=true })==SmnRotation.RubyRuinIII &&
            Gcd(afterTitan with { Attunement=2,IfritAttuned=true,FurtherRuin=true })==SmnRotation.RubyRuinIII,
            "SMN spends both Fire Attunement stacks after Titan");
        var afterIfrit=afterTitan with { IfritReady=false,Attunement=0 };
        check(Gcd(afterIfrit)==SmnRotation.SummonGaruda &&
            Gcd(afterIfrit with { Attunement=4,GarudaAttuned=true })==SmnRotation.EmeraldRuinIII &&
            Gcd(afterIfrit with { Attunement=4,GarudaAttuned=true,FurtherRuin=true })==SmnRotation.EmeraldRuinIII,
            "SMN spends Wind Attunement last in the Arcanum sequence");
        var spent=afterIfrit with { GarudaReady=false,FurtherRuin=false };
        check(Gcd(spent with { FurtherRuin=true })==SmnRotation.RuinIV &&
            Gcd(spent)==SmnRotation.RuinIII,
            "SMN uses held Ruin IV after all primals, then Ruin III while waiting");

        // No early Bahamut while an Arcanum or attunement is still outstanding.
        check(Gcd(spent with { BahamutReady=false })!=SmnRotation.SummonBahamut &&
            Gcd(ready with { BahamutReady=true })!=SmnRotation.SummonBahamut &&
            Gcd(ready with { BahamutReady=true,Attunement=1,TitanAttuned=true })!=SmnRotation.SummonBahamut &&
            Gcd(spent with { BahamutReady=true })==SmnRotation.SummonBahamut,
            "SMN waits for all primals to be spent before summoning Bahamut again");

        check(Gcd(St(furtherRuin:true))==SmnRotation.RuinIV &&
            Gcd(St(furtherRuin:true,area:true))==SmnRotation.RuinIV &&
            Gcd(St(furtherRuin:true,level:61))==SmnRotation.RuinIII &&
            Gcd(St(level:70))==SmnRotation.RuinIII &&
            Gcd(St(area:true,level:70))==SmnRotation.Outburst &&
            Gcd(St(level:53))==SmnRotation.RuinII &&
            Gcd(St(level:30))==SmnRotation.RuinII && Gcd(St(level:29))==SmnRotation.Ruin &&
            Gcd(St(level:1))==SmnRotation.Ruin,
            "SMN filler follows Ruin IV/Ruin III/Outburst/Ruin II/Ruin level gates");

        var full=trance with { Aetherflow=2,EnergyDrainReady=true };
        check(!Off(full).Contains(SmnRotation.EnergyDrain) &&
            !Off(full).Contains(SmnRotation.EnergySiphon) &&
            !Off(full with { FesterReady=false }).Contains(SmnRotation.Fester) &&
            Off(full with { FesterReady=true }).Contains(SmnRotation.Fester),
            "SMN never overwrites two Aetherflow stacks and only Festers when ready with a stack");
        var pack=St(area:true,aetherflow:2,painflareReady:true,festerReady:true);
        check(Off(pack).SequenceEqual(new[]{SmnRotation.Painflare}) &&
            Off(pack with { PainflareReady=false,FesterReady=false }).Length==0 &&
            Off(St(aetherflow:1,energyDrainReady:true,festerReady:true)).Take(2).SequenceEqual(new[]{SmnRotation.EnergyDrain,SmnRotation.Fester}),
            "SMN spends Aetherflow with Painflare in packs and Fester on one target before refilling");
        check(!Off(trance with { SearingLightReady=false }).Contains(SmnRotation.SearingLight) &&
            !Off(trance with { Level=65 }).Contains(SmnRotation.SearingLight) &&
            !Off(trance with { EnkindleReady=false }).Contains(SmnRotation.EnkindleBahamut) &&
            Off(St(level:70,searingReady:true)).All(a=>a!=SmnRotation.SearingLight),
            "SMN keeps Searing Light in Bahamut and respects action readiness");

        check(SmnExecution.SelfTarget(SmnExecution.Carbuncle) && SmnExecution.SelfTarget(SmnRotation.SearingLight) &&
            !SmnExecution.SelfTarget(SmnRotation.SummonBahamut) && !SmnExecution.SelfTarget(SmnRotation.EnkindleBahamut) &&
            !SmnExecution.SelfTarget(SmnRotation.SummonTitan),"SMN uses the proper status and cast target");
        check(SmnExecution.DemiActive(25820,0,0) && SmnExecution.DemiActive(3579,3582,16511) &&
            SmnExecution.DemiActive(3579,25822,25821) && !SmnExecution.DemiActive(3579,25822,16511),
            "Recognize a manual Bahamut without treating a primal animation as a demi");
        foreach (var area in new[]{false,true})
        {
            var flow=new SmnExecution();
            var attempts=new List<uint>();
            uint Act(SmnState state,long time,float remaining,bool pet,params uint[] accept)
            {
                attempts.Clear();
                return flow.Execute(state with {Area=area},pet,false,remaining,time,
                    id=>{attempts.Add(id);return accept.Contains(id);});
            }
            check(Act(opener,0,0,false,25798)==25798,"Summon missing Carbuncle before attacking");
            check(!flow.TryPet(false,false,200,_=>true) && !flow.TryPet(false,true,6000,_=>true),
                "Do not spam a pet while casting or during transitions");
            check(Act(opener,2800,0,true,7427)==7427,"Summon Bahamut on target");
            check(Act(trance,3500,1.8f,false,25801)==25801 &&
                Act(trance,4300,1.0f,false,7429)==0,"No late second weave");
            uint astral=area?25821u:25820u;
            check(Act(trance,5400,0,false,astral)==astral && !attempts.Contains(25798u),"Keep active Bahamut");
            check(Act(trance,6200,1.7f,false,7429)==7429 &&
                Act(trance,6900,0.9f,false,3582)==0,"Rejecting a buff does not block Enkindle");
            check(Act(trance,8000,0,false,astral)==astral && Act(trance,8700,1.8f,false,3582)==3582,
                "Deathflare after manual trance");
            check(Act(ready,18500,0,false,25806)==25806 && !attempts.Contains(25798u),
                "Returning Carbuncle does not preempt Titan");
            uint topaz=area?25815u:25818u;
            check(Act(ready with {Attunement=2,TitanAttuned=true},21000,0,false,topaz)==topaz,
                "Spend Titan attunement");
            check(Act(pack,21800,0,true,area?3578u:181u)==(area?3578u:181u),
                "Last successful spell protects a weave when the timer is missing");
            check(Act(ready,24000,0,true,25805)==25805 && attempts.Take(2).SequenceEqual(new uint[]{25806,25805}),
                "Continue past rejected Titan to Ifrit");
            check(Act(ready,27000,0,true,25807)==25807,"Continue to Garuda");
            uint filler=area?16511u:3579u;
            check(Act(ready,30000,0,true,filler)==filler,"All pet orders rejected: cast filler immediately");
            check(Act(ready with {Attunement=1},33000,0,true,filler)==filler,"Unknown element never stalls GCD");
            check(Act(opener,36000,0,true,filler)==filler,"Rejected Bahamut falls through");
            check(Act(trance,40000,0,false,7429)==7429 &&
                Act(trance,40800,0,false,7429,astral)==astral,"Manual burst recovers without a measured window");
            check(Act(pack,41600,1.7f,true,area?3578u:181u)==(area?3578u:181u),"Spend Aetherflow");
        }
    }
}
