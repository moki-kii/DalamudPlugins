using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace GlamAtlas;

public sealed partial class Plugin
{
    bool libraryOpen;
    TemplateStore? library;
    OutfitTemplate? currentTemplate;
    Look? templateLook;
    string templateName="",templateSearch="",templateNote="";
    Look? actionLook;
    string actionResult="";

    TemplateStore Library()
    {
        if(library!=null)return library;
        var store=new TemplateStore(Path.Combine(Path.GetDirectoryName(path)!,"templates.json"));
        store.Load();
        return library=store;
    }
    static sbyte[] AllowedSlots(Item item)
    {
        var e=item.EquipSlotCategory.Value;
        return [e.MainHand,e.OffHand,e.Head,e.Body,e.Gloves,e.Legs,e.Feet,e.Ears,e.Neck,e.Wrists,e.FingerR,e.FingerL];
    }
    void EnsureColors()
    {
        if(stainNames!=null)return;
        stainNames=data.GetExcelSheet<Stain>().Where(s=>s.RowId is >0 and <=255)
            .Select(s=>(Name:PlatePlan.Normalize(s.Name.ExtractText()),Id:(byte)s.RowId))
            .Where(s=>s.Name.Length>0).GroupBy(s=>s.Name).Where(g=>g.Count()==1)
            .ToDictionary(g=>g.Key,g=>g.First().Id);
        stainNames["未染色"]=0;
    }
    OutfitTemplate FromLook(Look look)
    {
        EnsureColors();
        HashSet<int> taken=[];
        List<TemplatePiece> pieces=[];
        foreach(var g in look.Items)
        {
            if(g.Id==0)continue;
            var item=data.GetExcelSheet<Item>().GetRow(g.Id);
            var slot=PlatePlan.Slot(AllowedSlots(item),taken);
            if(slot<0)continue;
            taken.Add(slot);
            byte Color(int k)
            {
                if(k>=item.DyeCount || k>=(g.Dyes?.Length??0)||g.Dyes![k]=="不可染色")return 0;
                if(stainNames!.TryGetValue(PlatePlan.Normalize(g.Dyes[k]),out var id))return id;
                throw new InvalidDataException("未识别染色 "+g.Dyes[k]);
            }
            pieces.Add(new(slot,g.Id,Color(0),Color(1)));
        }
        return new(OutfitTemplate.Clean(look.Title),pieces.OrderBy(p=>p.Slot).ToArray());
    }

    Look Describe(OutfitTemplate t)
    {
        t.Check();
        var items=data.GetExcelSheet<Item>();
        var stains=data.GetExcelSheet<Stain>();
        Gear Resolve(TemplatePiece p)
        {
            if(!items.TryGetRow(p.ItemId,out var item)||item.EquipSlotCategory.RowId==0||
               AllowedSlots(item)[p.Slot]<=0||item.Name.IsEmpty)
                throw new InvalidDataException($"物品 {p.ItemId} 与{OutfitTemplate.Labels[p.Slot]}不匹配。");
            string Dye(byte id,int k)
            {
                if(id==0)return "未染色";
                if(k>=item.DyeCount||!stains.TryGetRow(id,out var row)||row.Name.IsEmpty)
                    throw new InvalidDataException($"物品 {p.ItemId} 的染色 {k+1} 无效。");
                return row.Name.ExtractText();
            }
            string[] colors=[Dye(p.Stain,0),Dye(p.Stain2,1)];
            return new Gear(p.ItemId,item.Name.ExtractText(),"","","",Dyes:colors.Take(item.DyeCount).ToArray());
        }
        return new Look(t.Name,"",0,0,t.Pieces.Select(Resolve).ToArray(),[]);
    }

    unsafe OutfitTemplate[] Capture(bool all)
    {
        if(!client.IsLoggedIn||!player.IsLoaded||!framework.IsInFrameworkUpdateThread||
           character==0||character!=player.ContentId)throw new InvalidDataException("请先登录角色。");
        var manager=MirageManager.Instance();
        if(manager==null||!manager->GlamourPlatesLoaded||manager->IsApplyingGlamourPlate)
            throw new InvalidDataException("请打开游戏的投影模板窗口，等待模板加载。");
        List<OutfitTemplate> result=[];
        if(all)
        {
            for(int i=0;i<manager->GlamourPlates.Length;i++)
            {
                ref var page=ref manager->GlamourPlates[i];
                List<TemplatePiece> pieces=[];
                for(int j=0;j<12;j++)
                    if(page.ItemIds[j]!=0)pieces.Add(new(j,Wardrobe.BaseId(page.ItemIds[j]),page.Stain0Ids[j],page.Stain1Ids[j]));
                if(pieces.Count>0)result.Add(new($"投影模板 {i+1:00}",pieces.ToArray()));
            }
        }
        else
        {
            var a=AgentMiragePrismMiragePlate.Instance();
            if(a==null||!a->IsAddonReady()||!a->IsAddonShown()||a->Data==null||
               a->Data->SelectedMiragePlateIndex>=a->Data->GlamourPlates.Length||a->DialogAddonId!=0)
                throw new InvalidDataException("请先打开投影模板并选中要收藏的页面。");
            List<TemplatePiece> pieces=[];
            for(int j=0;j<12;j++)
            {
                ref var g=ref a->Data->CurrentItems[j];
                if(g.ItemId==0)continue;
                byte first=g.IsPendingStainFromInventoryItem[0]||g.IsPendingStainFromItemId[0]?g.PendingStainIds[0]:g.StainIds[0];
                byte second=g.IsPendingStainFromInventoryItem[1]||g.IsPendingStainFromItemId[1]?g.PendingStainIds[1]:g.StainIds[1];
                pieces.Add(new(j,Wardrobe.BaseId(g.ItemId),first,second));
            }
            if(pieces.Count>0)result.Add(new($"投影模板 {a->Data->SelectedMiragePlateIndex+1:00}",pieces.ToArray()));
        }
        if(result.Count==0)throw new InvalidDataException("未找到非空模板。");
        return result.ToArray();
    }

    unsafe string Preview(OutfitTemplate t)
    {
        Describe(t);
        if(!framework.IsInFrameworkUpdateThread||!client.IsLoggedIn||!player.IsLoaded)
            return "请登录后再试穿。";
        var agent=AgentTryon.Instance();
        if(agent==null)return "游戏试穿窗口暂不可用。";
        bool previous=agent->SaveDeleteOutfit;
        List<string> failed=[];
        int applied=0;
        try
        {
            foreach(var p in t.Pieces)
            {
                agent->SaveDeleteOutfit=applied>0;
                if(AgentTryon.TryOn(0,p.ItemId,p.Stain,p.Stain2))applied++;
                else failed.Add(OutfitTemplate.Labels[p.Slot]);
            }
        }
        finally {agent->SaveDeleteOutfit=previous;}
        return $"已请求试穿 {applied} 件。"+(failed.Count==0?"":"未接受 "+string.Join("、",failed));
    }
}
