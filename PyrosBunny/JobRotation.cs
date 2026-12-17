using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using PyrosBunny.Core;

namespace PyrosBunny;

internal sealed class JobRotation(IJobGauges gauges)
{
    // Called only by the built-in mode. Resource checks prevent waste even when the
    // client would allow the action (e.g. refresh a full stack of Aetherflow).
    public IEnumerable<uint> Priority(IBattleChara me,bool area,uint combo)
    {
        bool Has(uint id)=>me.StatusList.Any(s=>s.StatusId==id);
        switch (me.ClassJob.RowId)
        {
            case 31:
                var mch=gauges.Get<MCHGauge>();
                return CombatPriority.Machinist(area,mch.Heat,mch.Battery,mch.IsOverheated,Has(3864),mch.IsRobotActive);
            case 27:
                var smn=gauges.Get<SMNGauge>();
                return CombatPriority.Summoner(area,smn.AetherflowStacks,smn.SummonTimerRemaining>0,
                    smn.AttunementCount,smn.IsIfritReady,smn.IsTitanReady,smn.IsGarudaReady,Has(2701));
            case 34:
                var sam=gauges.Get<SAMGauge>();
                return CombatPriority.Samurai(area,combo,sam.Kenki,sam.HasGetsu,sam.HasKa,sam.HasSetsu);
            case 21:
                return CombatPriority.Warrior(area,gauges.Get<WARGauge>().BeastGauge,Has(1177));
            case 39:
                return CombatPriority.Reaper(area,gauges.Get<RPRGauge>().Soul,Has(2587),Has(2588));
            case 25:
                var blm=gauges.Get<BLMGauge>();
                return CombatPriority.BlackMage(area,me.CurrentMp,blm.InAstralFire,blm.InUmbralIce,
                    blm.UmbralHearts,blm.PolyglotStacks);
            case 19:
                if (area) return [20,23];
                return Has(2673) || Has(1368) ? [7384,29] : [20,7383,29];
            case 32:
                var drk=gauges.Get<DRKGauge>();
                return [drk.Blood>=50 || Has(1972) || Has(3836) ? area ? 7391u : 7392u : 0u,
                    7390, drk.HasDarkArts || me.CurrentMp>=3000 ? area ? 16466u : 16467u : 0u,
                    area ? 3641u : 3643u];
            case 37:
                var gnb=gauges.Get<GNBGauge>();
                if (area) return [16138,16159];
                if (gnb.AmmoComboStep>0) return [16155,16146,16144];
                return gnb.Ammo>0 ? [16155,16146,16153,16162,16138,16144] : [16155,16153,16138,16144];
            case 20:
                var mnk=gauges.Get<MNKGauge>();
                if (area) return [mnk.Chakra>=5 ? 25763u : 0u,7395,70,16473];
                return [mnk.Chakra>=5 ? 3547u : 0u,7395,mnk.CoeurlFury==0 ? 66u : 56u,
                    mnk.RaptorFury==0 ? 61u : 54u,mnk.OpoOpoFury==0 ? 74u : 53u];
            case 2:
                return area ? [70,16473] : [56,54];
            case 22:
                if (area) return [7400,3555];
                return [combo==84 ? 3554u : combo==88 ? 3556u : 0u,7399,92,85];
            case 30:
                var ninki=gauges.Get<NINGauge>().Ninki;
                if (area) return [ninki>=50 ? 7401u : 0u,ninki<=60 ? 2248u : 0u];
                return [ninki>=50 ? 7402u : 0u, ninki<=60 ? 2248u : 0u,3566,2246];
            case 41:
                if (area) return [35920,34624,34625,34623,Has(3672) ? 34614u : 34615u];
                return [35920,34621,34622,34620,Has(3672) ? 34606u : 34607u];
            case 5:
                return area ? [] : [98];
            case 23:
                var brd=gauges.Get<BRDGauge>();
                return [area ? 36974u : 98u,brd.SongTimer==0 ? 3559u : 0u,
                    brd.Repertoire>=3 ? 7404u : 0u,117,area ? 0u : 110u];
            case 38:
                var feathers=gauges.Get<DNCGauge>().Feathers;
                if (area) return [15996,15995,16009,feathers>0 ? 16008u : 0u];
                return [15992,15991,16009,feathers>0 ? 16007u : 0u];
            case 7:
                return me.CurrentMp<2500 ? [area ? 25793u : 142u] : [];
            case 35:
                var rdm=gauges.Get<RDMGauge>();
                var black=rdm.BlackMana<=rdm.WhiteMana;
                if (rdm.ManaStacks>=3) return [black ? 7525u : 7526u];
                if (Has(1249)) return [area ? 7509u : black ? 7505u : 7507u];
                if (area) return [7519,black ? 16524u : 16525u];
                if (combo is 7527 or 7504) return [7512];
                if (combo is 7528 or 7512) return [7516];
                return [rdm.WhiteMana>=50 && rdm.BlackMana>=50 ? 7504u : 0u,
                    black ? 7510u : 7511u,black ? 7511u : 7510u,7517];
            case 42:
                var pct=gauges.Get<PCTGauge>();
                return [34678,pct.PalleteGauge>=50 && !Has(3674) ? 34683u : 0u,
                    Has(3674) ? area ? 34659u : 34653u : 0u];
            case 24:
                return [3571,136];
            case 28:
                return gauges.Get<SCHGauge>().Aetherflow==0 ? [166] : area ? [] : [167];
            case 33:
                return [7444,16552];
            case 40:
                return gauges.Get<SGEGauge>().Addersting>0 ? [24289,24304] : [24289];
            default:
                return [];
        }
    }
}
