using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using CabinetRow=Lumina.Excel.Sheets.Cabinet;

namespace GlamAtlas;
public sealed partial class Plugin
{
    readonly IPlayerState player;
    readonly IFramework framework;
    readonly IDataManager data;
    readonly IPluginLog log;
    Wardrobe wardrobe=new();
    ulong character;
    bool dresserLive,cabinetLive,dirty;
    long nextSync,nextWardrobe;
    (uint Row,uint Item)[]? cabinetRows;
    Dictionary<uint,uint[]>? outfits;
    string storageError="";

    void Sync(IFramework _)
    {
        var cid=client.IsLoggedIn&&player.IsLoaded?player.ContentId:0;
        var now=Environment.TickCount64;
        if(cid==character && (cid==0||now<nextSync))return;
        nextSync=now+300;
        try
        {
            if(cid!=character)
            {
                character=cid;
                dresserLive=cabinetLive=dirty=false;
                wardrobe=new();
                nextWardrobe=0;
                activeId=syncedId=0;
                saddleLive=premiumLive=false;
                bag.Clear();
                refresh=0;
                storageError="";
                if(cid==0)return;
                wardrobe=Wardrobe.Load(Wardrobe.FileFor(Path.GetDirectoryName(path)!,cid));
            }
            if(now>=nextWardrobe)
            {
                nextWardrobe=now+1500;
                var dresser=ReadDresser();
                var cabinet=ReadCabinet();
                dirty|=wardrobe.Update(dresser,cabinet,!dresserLive,!cabinetLive);
                dresserLive=dresser!=null;
                cabinetLive=cabinet!=null;
            }
            ReadExtraStorage();
            if(player.ContentId!=cid||!client.IsLoggedIn)return;
            if(dirty)
            {
                wardrobe.Save(Wardrobe.FileFor(Path.GetDirectoryName(path)!,cid));
                dirty=false;
            }
            storageError="";
        }
        catch(Exception e)
        {
            storageError="库存同步失败，请查看卫月日志";
            log.Warning(e,"Wardrobe sync failed");
            nextSync=now+30000;
        }
    }
    unsafe HashSet<uint>? ReadDresser(Action<uint,PlateSource>? collect=null)
    {
        var manager=MirageManager.Instance();
        if(manager==null||!manager->PrismBoxLoaded)return null;
        outfits??=data.Excel.GetSheet<MirageStoreSetItem>().Where(r=>r.RowId!=0)
            .ToDictionary(r=>r.RowId,r=>new uint[]{r.MainHand.RowId,r.OffHand.RowId,r.Head.RowId,r.Body.RowId,r.Hands.RowId,
                r.Legs.RowId,r.Feet.RowId,r.Earrings.RowId,r.Necklace.RowId,r.Bracelets.RowId,r.Ring.RowId});
        HashSet<uint> result=[];
        var ids=manager->PrismBoxItemIds;
        for(int i=0;i<ids.Length;i++)
        {
            var id=Wardrobe.BaseId(ids[i]);
            if(id==0)continue;
            result.Add(id);
            if(!outfits.TryGetValue(id,out var set))
            {
                collect?.Invoke(id,new(false,(uint)i,manager->PrismBoxStain0Ids[i],manager->PrismBoxStain1Ids[i]));
                continue;
            }
            for(int j=0;j<set.Length;j++)
                if(set[j]!=0 && manager->IsSetSlotUnlocked((uint)i,j))
                {
                    result.Add(set[j]);
                    collect?.Invoke(set[j],new(false,(uint)i,0,0));
                }
        }
        return result;
    }
    unsafe HashSet<uint>? ReadCabinet(Action<uint,PlateSource>? collect=null)
    {
        var state=UIState.Instance();
        if(state==null||!state->Cabinet.IsCabinetLoaded())return null;
        cabinetRows??=data.Excel.GetSheet<CabinetRow>().Where(r=>r.Item.RowId!=0)
            .Select(r=>(r.RowId,r.Item.RowId)).ToArray();
        HashSet<uint> result=[];
        foreach(var (row,item) in cabinetRows)
            if(state->Cabinet.IsItemInCabinet(row))
            {
                result.Add(item);
                collect?.Invoke(item,new(true,row,0,0));
            }
        return result;
    }
}
