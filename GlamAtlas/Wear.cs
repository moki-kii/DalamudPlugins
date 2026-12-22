using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;

namespace GlamAtlas;

public sealed partial class Plugin
{
    readonly List<WearChange> worn=[];
    nint wornDraw;
    ulong wornPlayer;
    uint wornTerritory;
    byte wornJob;
    string wornTitle="";
    string wearNotice="";
    long verifyWear;

    void AtlasCommand(string command,string args)
    {
        if(args.Trim().Equals("off",StringComparison.OrdinalIgnoreCase))StopWear();
        else open=!open;
    }
    static bool WearButton()
    {
        var clicked=ImGui.SmallButton("上身试穿");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("预览自身主副手、防具和饰品，可关窗走动。外观同步工具可能转发变化。");
        return clicked;
    }
    void WearBar()
    {
        if(Wearing)
        {
            if(ImGui.Button("恢复原貌"))StopWear();
            else
            {
                ImGui.SameLine();
                ImGui.TextWrapped(("上身试穿中 · "+wornTitle+"  /glamatlas off").Replace("%","%%"));
            }
        }
        if(wearNotice.Length>0)
        {
            if(ImGui.SmallButton("知道了"))wearNotice="";
            ImGui.SameLine();
            ImGui.TextWrapped(wearNotice.Replace("%","%%"));
        }
    }

    unsafe Character* LocalModel()
    {
        if(!client.IsLoggedIn||!player.IsLoaded||character==0||player.ContentId!=character||
           objects.LocalPlayer is not {} local||local.ObjectIndex!=0)return null;
        var c=(Character*)local.Address;
        if(c==null||c->DrawObject==null||c->TransformationId!=0||
           ((CharacterBase*)c->DrawObject)->GetModelType()!=CharacterBase.ModelType.Human)return null;
        return c;
    }
    static WearModel ReadModel(EquipmentModelId id)=>new(id.Id,id.Variant,id.Stain0,id.Stain1);
    static unsafe bool Display(Human* model,int slot,WearModel value)
    {
        var id=new EquipmentModelId{Id=value.Id,Variant=value.Variant,Stain0=value.First,Stain1=value.Second};
        // Set the rendered slot only. Leave the character's actual DrawData untouched.
        return model->SetEquipmentSlotModel((uint)slot,&id);
    }
    static bool CanDisplay(EquipRaceCategory rules,byte race,byte sex)
    {
        if(!(sex==0?rules.Male:rules.Female))return false;
        return race switch
        {
            1=>rules.Hyur,2=>rules.Elezen,3=>rules.Lalafell,4=>rules.Miqote,
            5=>rules.Roegadyn,6=>rules.AuRa,7=>rules.Hrothgar,8=>rules.Viera,_=>false
        };
    }
    unsafe string StartWear(OutfitTemplate t)
    {
        Describe(t);
        if(!framework.IsInFrameworkUpdateThread)return "请在游戏主线程试穿。";
        var c=LocalModel();
        if(c==null||client.IsGPosing||!c->DrawObject->IsVisible)
            return "请在角色加载完成后，退出集体动作再试。";
        // A click may arrive before the first framework update for the new job.
        if(Wearing && c->ClassJob!=wornJob)StopWear();
        var model=(Human*)c->DrawObject;
        var custom=c->DrawData.CustomizeData;
        List<(int Slot,WearModel Model)> plan=[];
        HandModel?[] hands=new HandModel?[2];
        List<string> skipped=[];
        foreach(var piece in t.Pieces.OrderBy(p=>p.Slot))
        {
            var item=data.GetExcelSheet<Item>().GetRow(piece.ItemId);
            if(!CanDisplay(item.EquipRestriction.Value,custom.Race,custom.Sex))
            {
                skipped.Add(OutfitTemplate.Labels[piece.Slot]+"（种族或性别不符）");
                continue;
            }
            if(piece.Slot<2)
            {
                if(piece.Slot==1 && hands[1]!=null){skipped.Add("副手（双手武器占用）");continue;}
                PlanHand(piece,item,c->ClassJob,hands,skipped);
                // Some fist weapons supply hand armor in addition to the paired fists.
                if(piece.Slot==0 && hands[0] is {Id:>1600 and <=1650} &&
                   !t.Pieces.Any(p=>p.Slot==4) &&
                   WearModel.FromItem(item.ModelSub,piece.Stain,piece.Stain2) is {} gloves)
                    plan.Add((2,gloves));
                continue;
            }
            var value=WearModel.FromItem(item.ModelMain,piece.Stain,piece.Stain2);
            if(value==null)
            {
                skipped.Add(OutfitTemplate.Labels[piece.Slot]);
                continue;
            }
            plan.Add((piece.Slot-2,value.Value));
        }
        if(plan.Count==0 && hands[0]==null && hands[1]==null)return "未能试穿 "+string.Join("、",skipped)+"，请用试穿窗口。";
        StopWear();
        if(Wearing)return "请先恢复上一次试穿。";
        wornPlayer=character;
        wornDraw=(nint)model;
        wornTerritory=client.TerritoryType;
        wornJob=c->ClassJob;
        wornTitle=t.Name;
        verifyWear=Environment.TickCount64+1500;
        wearNotice="";
        WearHands(c,hands);
        foreach(var (slot,value) in plan)
        {
            var before=ReadModel(model->EquipmentModels[slot]);
            if(before==value)continue;
            var equipped=ReadModel(c->DrawData.EquipmentModelIds[slot]);
            worn.Add(new(slot,before,value,equipped));
            if(!Display(model,slot,value)&&ReadModel(model->EquipmentModels[slot])!=value)
                skipped.Add(OutfitTemplate.Labels[slot+2]);
        }
        return skipped.Count>0?"未确认显示 "+string.Join("、",skipped)+"，可用试穿窗口核对。":
            !Wearing?"当前外观已经匹配。":"";
    }

    unsafe void CheckWear(IFramework _)
    {
        if(!Wearing)return;
        var c=LocalModel();
        if(c==null||character!=wornPlayer||(nint)c->DrawObject!=wornDraw)
        {
            wearNotice="";
            wornHands.Clear();
            worn.Clear();
            return;
        }
        if(c->ClassJob!=wornJob||client.TerritoryType!=wornTerritory||client.IsGPosing)
        {
            StopWear();
            return;
        }
        foreach(var hand in wornHands)
            if(EquippedHand(c,hand.Slot)!=hand.Equipped)
            {
                StopWear();
                return;
            }
        foreach(var change in worn)
            if(ReadModel(c->DrawData.EquipmentModelIds[change.Slot])!=change.Equipped)
            {
                StopWear();
                return;
            }
        if(verifyWear==0||Environment.TickCount64<verifyWear)return;
        verifyWear=0;
        var model=(Human*)c->DrawObject;
        List<string> missed=[];
        foreach(var hand in wornHands)
            if((VisibleHand(c,hand.Slot)??default)!=hand.Preview)
                missed.Add(OutfitTemplate.Labels[hand.Slot]);
        foreach(var change in worn)
            if(ReadModel(model->EquipmentModels[change.Slot])!=change.Preview)
                missed.Add(OutfitTemplate.Labels[change.Slot+2]);
        if(missed.Count!=0)wearNotice="以下部位的模型未匹配，请检查显示设置或用试穿窗口查看。"+string.Join("、",missed);
    }
    unsafe void StopWear()
    {
        wearNotice="";
        verifyWear=0;
        if(!Wearing)return;
        var c=LocalModel();
        if(c==null||character!=wornPlayer||(nint)c->DrawObject!=wornDraw)
        {
            wearNotice="";
            wornHands.Clear();
            worn.Clear();
            return;
        }
        var model=(Human*)c->DrawObject;
        bool jobChanged=c->ClassJob!=wornJob;
        RestoreHands(c,jobChanged);
        for(int i=worn.Count-1;i>=0;i--)
        {
            var change=worn[i];
            int slot=change.Slot;
            var target=change.Restore(ReadModel(model->EquipmentModels[slot]),ReadModel(c->DrawData.EquipmentModelIds[slot]),jobChanged);
            if(target is {} value)
            {
                Display(model,slot,value);
                // A redraw during a job swap can be asynchronous. Retire the old
                // session unconditionally instead of retrying it on the new job.
                if(!jobChanged && ReadModel(model->EquipmentModels[slot])==change.Preview)
                {
                    wearNotice="部分部位尚未恢复，请稍后再点恢复原貌。";
                    continue;
                }
            }
            worn.RemoveAt(i);
        }
    }
}
