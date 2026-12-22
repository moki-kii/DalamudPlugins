using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using static FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMiragePrismMiragePlateData;

namespace GlamAtlas;

public sealed partial class Plugin
{
    Look? plateLook;
    string plateResult="";
    Dictionary<string,byte>? stainNames;

    void PlateButton(Look look,float u,OutfitTemplate? template=null)
    {
        if(ImGui.Button("填入投影模板"))
        {
            plateLook=look;
            try { plateResult=FillPlate(look,template); }
            catch(Exception ex)
            {
                log.Warning(ex,"Failed to fill glamour plate");
                plateResult="填入中断，请核对当前模板。未自动保存。";
            }
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("请先在投影台打开编辑投影模板。仅替换能找到的部位，保存时可能消耗染剂。");
        SameLineIfFits(10*u);
        ImGui.TextColored(Mint,"填入后请手动保存");
        if(plateLook!=look)plateLook=null;
        if(plateLook==look && plateResult!="")ImGui.TextWrapped(plateResult.Replace("%","%%"));
    }

    static unsafe void ReadDyeStacks(List<(uint Id,int Count)> stacks,List<nint> items)
    {
        var inv=InventoryManager.Instance();
        if(inv==null)return;
        foreach(var page in new[]{InventoryType.Inventory1,InventoryType.Inventory2,InventoryType.Inventory3,InventoryType.Inventory4})
        {
            var c=inv->GetInventoryContainer(page);
            if(c==null||!c->IsLoaded||c->Type!=page||c->Items==null||c->Size is <=0 or >200)continue;
            for(int i=0;i<c->Size;i++)
            {
                var item=c->Items+i;
                if(item->IsSymbolic||item->ItemId==0||item->Quantity<=0)continue;
                stacks.Add((item->ItemId,item->Quantity));
                items.Add((nint)item);
            }
        }
    }

    unsafe string FillPlate(Look look,OutfitTemplate? template)
    {
        const string openEditor="请在投影台打开「编辑投影模板」，选好模板后再点填入。";
        if(!framework.IsInFrameworkUpdateThread||!client.IsLoggedIn||!player.IsLoaded||
           character==0||character!=player.ContentId)return "请在角色登录完成后再试。";
        var agent=AgentMiragePrismMiragePlate.Instance();
        var box=AgentMiragePrismPrismBox.Instance();
        if(agent==null||!agent->IsAddonReady()||!agent->IsAddonShown()||!agent->CharaViewInitialized||
           box==null||!box->IsAddonReady()||box->Data==null)return openEditor;
        if(!box->IsDataLoaded)return "投影台数据尚未就绪，请等待加载后重试。";
        var editor=agent->Data;
        if(editor==null||editor->OpenMode!=0||editor->SelectedMiragePlateIndex>=editor->GlamourPlates.Length)
            return openEditor;
        if(agent->DialogAddonId!=0||Visible("SelectYesno")||Visible("ColorantColoring"))
            return "请关闭染色或确认窗口后重试。";
        var plate=editor->SelectedMiragePlateIndex;
        for(int i=0;i<editor->CurrentItems.Length;i++)
        {
            ref var current=ref editor->CurrentItems[i];
            for(int k=0;k<2;k++)
                if(current.IsPendingStainFromInventoryItem[k]||current.IsPendingStainFromItemId[k])
                    return "当前模板已有待保存的染色，请先保存或取消之前的修改。";
        }

        Dictionary<uint,List<PlateSource>> sources=[];
        void Collect(uint id,PlateSource src)
        {
            if(!sources.TryGetValue(id,out var list))sources[id]=list=[];
            list.Add(src);
        }
        if(ReadDresser(Collect)==null)return "投影台尚未加载，请稍后重试。";
        List<string> notes=[];
        if(ReadCabinet(Collect)==null)notes.Add("收藏柜未加载，仅使用投影台");
        var stains=data.GetExcelSheet<Stain>();
        uint[] Materials(byte id)=>stains.TryGetRow(id,out var row)
            ?row.Item.Select(i=>i.RowId).ToArray():[];
        EnsureColors();
        List<(uint Id,int Count)> stacks=[];
        List<nint> pointers=[];
        ReadDyeStacks(stacks,pointers);
        var sheet=data.GetExcelSheet<Item>();
        HashSet<int> used=[];
        var original=editor->SelectedItemIndex;
        var menu=editor->ContextMenuItemIndex;
        int count=0,dyed=0,matched=0;
        try
        {
            for(int i=0;i<look.Items.Length;i++)
            {
                var gear=look.Items[i];
                var saved=template?.Pieces[i];
                if(gear.Id==0||!sheet.TryGetRow(gear.Id,out var item)||item.EquipSlotCategory.RowId==0)
                { notes.Add(gear.Label+" · 不支持此部位");continue; }
                int slot=saved?.Slot??PlatePlan.Slot(AllowedSlots(item),used);
                if(slot<0){notes.Add(gear.Label+" · 部位冲突");continue;}
                if(!sources.TryGetValue(gear.Id,out var options))
                {notes.Add(gear.Label+" · 投影台和收藏柜未找到");continue;}
                byte?[] colors=saved==null?new byte?[2]:[saved.Stain,saved.Stain2];
                if(saved==null)for(int k=0;k<Math.Min(2,gear.Dyes?.Length??0);k++)
                {
                    string name=gear.Dyes![k];
                    if(name=="不可染色")continue;
                    if(k<item.DyeCount && stainNames!.TryGetValue(PlatePlan.Normalize(name),out var color))colors[k]=color;
                    else if(PlatePlan.Normalize(name)!="未染色")notes.Add($"{gear.Label} · 请核对染色 {k+1} {name}");
                }
                var src=options.MinBy(o=>o.Changes(colors));
                used.Add(slot);
                ref var existing=ref editor->CurrentItems[slot];
                if(Wardrobe.BaseId(existing.ItemId)==gear.Id &&
                    (colors[0]==null||colors[0]==existing.StainIds[0]) &&
                    (colors[1]==null||colors[1]==existing.StainIds[1]))
                {
                    matched++;
                    continue;
                }
                editor->SelectedItemIndex=editor->ContextMenuItemIndex=(uint)slot;
                agent->SetSelectedItemData(src.Cabinet?ItemSource.Cabinet:ItemSource.PrismBox,src.Index,gear.Id,src.First,src.Second);
                if(agent->Data!=editor||editor->SelectedMiragePlateIndex!=plate)return "编辑状态已改变，已停止填入。";
                ref var entry=ref editor->CurrentItems[slot];
                if(Wardrobe.BaseId(entry.ItemId)!=gear.Id || entry.SourceId!=src.Index ||
                   entry.Source!=(src.Cabinet?ItemSource.Cabinet:ItemSource.PrismBox))
                {notes.Add(gear.Label+" · 游戏未接受，请手动确认");continue;}
                editor->HasChanges=true;
                count++;
                if(src.Changes(colors)==0 && entry.StainIds[0]==src.First && entry.StainIds[1]==src.Second)continue;
                if((entry.Flags & (ItemFlag.IsStainLocked|ItemFlag.CanNotGlamour))!=0)
                {notes.Add(gear.Label+" · 无法染色，请手动核对");continue;}
                var pair=PlatePlan.Pair(entry.StainIds[0],entry.StainIds[1],colors,item.DyeCount,stacks,Materials);
                string Label(int k)=>$"{gear.Label} · 染色 {k+1} {gear.Dyes![k]}";
                for(int k=0;k<2;k++)
                    if(pair[k].Missing)notes.Add(Label(k)+" 缺少随身染剂");
                if(!pair[0].Apply&&!pair[1].Apply)continue;
                InventoryItem* Pointer(PlateDye dye)=>dye.Apply?(InventoryItem*)pointers[dye.Stack]:null;
                var first=Pointer(pair[0]);
                var second=Pointer(pair[1]);
                if((first!=null&&(first->ItemId!=pair[0].ItemId||first->Quantity<=0))||
                   (second!=null&&(second->ItemId!=pair[1].ItemId||second->Quantity<=0)))
                    return "背包已变化，已停止填入，请检查模板。";
                // The editor can populate channel flags after the item is selected.
                // Only supply flags for channels confirmed by the game item sheet.
                if(item.DyeCount>=1 && pair[0].Apply)entry.Flags|=ItemFlag.HasStain0;
                if(item.DyeCount>=2 && pair[1].Apply)entry.Flags|=ItemFlag.HasStain1;
                editor->SelectedItemIndex=editor->ContextMenuItemIndex=(uint)slot;
                agent->SetSelectedItemStains(first,pair[0].Color,pair[0].ItemId,
                    second,pair[1].Color,pair[1].ItemId);
                if(agent->Data!=editor||editor->SelectedMiragePlateIndex!=plate)return "编辑状态已改变，已停止染色。";
                for(int k=0;k<2;k++)
                {
                    if(!pair[k].Apply)continue;
                    if(entry.PendingStainIds[k]==pair[k].Color &&
                       (entry.IsPendingStainFromInventoryItem[k]||entry.IsPendingStainFromItemId[k]))dyed++;
                    else notes.Add(Label(k)+" · 未确认生效，请检查预览");
                }
            }
        }
        finally
        {
            if(agent->Data==editor)
            {
                editor->SelectedItemIndex=original;
                editor->ContextMenuItemIndex=menu;
            }
        }
        return $"填入 {count} 件，已有 {matched} 件匹配，待染色 {dyed} 处。未填部位保留原样。"+
            (notes.Count>0?"\n"+string.Join("\n",notes):"");
    }
}
