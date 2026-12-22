using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;

namespace GlamAtlas;

public sealed partial class Plugin
{
    readonly List<HandChange> wornHands=[];
    bool Wearing=>worn.Count>0||wornHands.Count>0;

    static bool JobAllowed(ClassJobCategory jobs,byte job)=>job switch
    {
        1=>jobs.GLA,2=>jobs.PGL,3=>jobs.MRD,4=>jobs.LNC,5=>jobs.ARC,6=>jobs.CNJ,7=>jobs.THM,
        8=>jobs.CRP,9=>jobs.BSM,10=>jobs.ARM,11=>jobs.GSM,12=>jobs.LTW,13=>jobs.WVR,14=>jobs.ALC,
        15=>jobs.CUL,16=>jobs.MIN,17=>jobs.BTN,18=>jobs.FSH,19=>jobs.PLD,20=>jobs.MNK,21=>jobs.WAR,
        22=>jobs.DRG,23=>jobs.BRD,24=>jobs.WHM,25=>jobs.BLM,26=>jobs.ACN,27=>jobs.SMN,28=>jobs.SCH,
        29=>jobs.ROG,30=>jobs.NIN,31=>jobs.MCH,32=>jobs.DRK,33=>jobs.AST,34=>jobs.SAM,35=>jobs.RDM,
        36=>jobs.BLU,37=>jobs.GNB,38=>jobs.DNC,39=>jobs.RPR,40=>jobs.SGE,41=>jobs.VPR,42=>jobs.PCT,
        _=>false
    };

    static void PlanHand(TemplatePiece piece,Item item,byte job,HandModel?[] hands,List<string> skipped)
    {
        if(!JobAllowed(item.ClassJobCategory.Value,job))
        {
            skipped.Add(OutfitTemplate.Labels[piece.Slot]+"（切换到适用职业后可直接重试）");
            return;
        }
        var main=HandModel.FromItem(item.ModelMain,piece.Stain,piece.Stain2);
        if(main.Id==0)
        {
            skipped.Add(OutfitTemplate.Labels[piece.Slot]+"（无模型）");
            return;
        }
        hands[piece.Slot]=main;
        if(piece.Slot==0 && (item.EquipSlotCategory.RowId==13 || item.EquipSlotCategory.Value.OffHand<0))
            hands[1]=main.Companion(item.ModelSub);
    }

    static unsafe HandModel EquippedHand(Character* c,int slot)
    {
        var id=c->DrawData.WeaponData[slot].ModelId;
        return new(id.Id,id.Type,id.Variant,id.Stain0,id.Stain1);
    }
    static unsafe HandModel? VisibleHand(Character* c,int slot)
    {
        var weapon=c->DrawData.WeaponData[slot].Weapon;
        if(weapon==null||((CharacterBase*)weapon)->GetModelType()!=CharacterBase.ModelType.Weapon)return null;
        return new HandModel(weapon->ModelSetId,weapon->SecondaryId,weapon->Variant,weapon->Stain0,weapon->Stain1);
    }
    static unsafe void ShowHand(Character* c,int slot,HandModel model)
    {
        var id=new WeaponModelId{Id=model.Id,Type=model.Type,Variant=model.Variant,Stain0=model.First,Stain1=model.Second};
        c->DrawData.LoadWeapon((DrawDataContainer.WeaponSlot)slot,id,redrawOnEquality:1,a5:0,skipGameObject:1,a7:0,a8:false);
    }
    unsafe void WearHands(Character* c,HandModel?[] hands)
    {
        // Snapshot both sides before loading either half of a paired weapon.
        for(int i=0;i<2;i++)
        {
            if(hands[i] is not {} value)continue;
            var equipped=EquippedHand(c,i);
            var original=VisibleHand(c,i) is {Id:>0} shown?shown:equipped;
            if(original!=value)wornHands.Add(new(i,original,value,equipped));
        }
        foreach(var hand in wornHands)ShowHand(c,hand.Slot,hand.Preview);
    }
    unsafe void RestoreHands(Character* c,bool jobChanged)
    {
        foreach(var hand in wornHands)
        {
            var equipped=EquippedHand(c,hand.Slot);
            var target=hand.Restore(VisibleHand(c,hand.Slot),equipped,jobChanged);
            if(target is {} value)ShowHand(c,hand.Slot,value);
        }
        wornHands.Clear();
    }
}
