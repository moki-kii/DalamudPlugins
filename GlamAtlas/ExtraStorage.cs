using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GlamAtlas;

public sealed partial class Plugin
{
    readonly IGameGui gui;
    bool saddleLive,premiumLive;
    ulong activeId,syncedId;
    static readonly InventoryType[] NormalPages=[InventoryType.SaddleBag1,InventoryType.SaddleBag2];
    static readonly InventoryType[] ExtraPages=[InventoryType.PremiumSaddleBag1,InventoryType.PremiumSaddleBag2];
    static readonly InventoryType[] HirePages=[InventoryType.RetainerPage1,InventoryType.RetainerPage2,
        InventoryType.RetainerPage3,InventoryType.RetainerPage4,InventoryType.RetainerPage5,
        InventoryType.RetainerPage6,InventoryType.RetainerPage7];
    static readonly InventoryType[] Worn=[InventoryType.RetainerEquippedItems];

    unsafe bool Visible(string addon)
    {
        var window=gui.GetAddonByName<AtkUnitBase>(addon,1);
        return window!=null && window->IsReady && window->IsVisible;
    }
    static unsafe HashSet<uint>? ReadPages(InventoryManager* manager,InventoryType[] pages,int slots)
    {
        HashSet<uint> result=[];
        int total=0;
        foreach(var page in pages)
        {
            var container=manager->GetInventoryContainer(page);
            if(container==null||!container->IsLoaded||container->Type!=page||
               container->Items==null||container->Size is <=0 or >200)return null;
            for(int i=0;i<container->Size;i++)
            {
                var item=container->Items+i;
                if(item->IsSymbolic||item->ItemId==0||item->Quantity<=0)continue;
                result.Add(Wardrobe.BaseId(item->ItemId));
            }
            total+=container->Size;
            if(total>=slots)return result;
        }
        return null;
    }
    unsafe void ReadExtraStorage()
    {
        var inv=InventoryManager.Instance();
        if(inv==null)return;
        if(Visible("InventoryBuddy"))
        {
            var normal=ReadPages(inv,NormalPages,70);
            var extra=ReadPages(inv,ExtraPages,70);
            dirty|=wardrobe.UpdateBags(normal,extra,!saddleLive,!premiumLive);
            saddleLive=normal!=null;
            premiumLive=extra!=null;
        }
        else saddleLive=premiumLive=false;

        if(!Visible("InventoryRetainer")&&!Visible("InventoryRetainerLarge"))
        {
            activeId=syncedId=0;
            return;
        }
        var manager=RetainerManager.Instance();
        var active=manager!=null&&manager->IsReady?manager->GetActiveRetainer():null;
        var id=active==null?0:active->RetainerId;
        // The client reuses the same pages when changing retainers.
        if(id==0||id!=activeId)
        {
            activeId=id;
            syncedId=0;
            return;
        }
        var inventory=ReadPages(inv,HirePages,175);
        if(inventory==null)return;
        var equipped=ReadPages(inv,Worn,1);
        var current=manager->GetActiveRetainer();
        if(current==null||current->RetainerId!=id)return;
        var name=current->NameString;
        if(name.Length==0)return;
        dirty|=wardrobe.UpdateRetainer(id,name,inventory,equipped,syncedId!=id);
        syncedId=id;
    }
}
