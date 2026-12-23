using Dalamud.Game.Command;

using Dalamud.Memory;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace BagBatch;

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IGameGui gui;
    private readonly IPlayerState player;
    private readonly IClientState client;
    private readonly IDataManager data;

    private readonly IPluginLog log;
    private readonly Batch batch = new();
    private readonly StackItem?[] slots = new StackItem?[140];
    private readonly Dictionary<uint,Info> cache = [];
    private readonly Dictionary<int,StackItem> selected = [];
    private bool selecting, unlock, accepted, discardOnly;
    private ulong character;
    private uint shopId;
    private nint receiver;
    private long lastFrame;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IGameGui gui,
        IPlayerState player, IClientState client, IDataManager data, IPluginLog log)
    {
        this.pi=pi; this.commands=commands; this.gui=gui; this.player=player;
        this.client=client; this.data=data; this.log=log;
        commands.AddHandler("/bagbatch", new CommandInfo(Command){HelpMessage="开关原生背包框选模式，/bagbatch stop 停止。"});
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenMainUi += Open;
        pi.UiBuilder.OpenConfigUi += Open;
    }

    private void Open() => selecting=true;
    private void Reset(string reason)
    {
        batch.Stop(reason);
        selected.Clear();
        drag=null;
        selecting=unlock=accepted=discardOnly=false;
    }
    private void Command(string command,string args)
    {
        if (args.Trim().Equals("stop",StringComparison.OrdinalIgnoreCase)) Reset("已停止。");
        else if (selecting) Reset("");
        else Open();
    }
    public void Dispose()
    {
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenMainUi -= Open;
        pi.UiBuilder.OpenConfigUi -= Open;
        commands.RemoveHandler("/bagbatch");
    }

    private static InventoryType Bag(int index) => (InventoryType)((int)InventoryType.Inventory1+index/35);
    private bool ReadBags()
    {
        var manager=InventoryManager.Instance();
        if (manager==null) return false;
        for(int page=0;page<4;page++)
        {
            var container=manager->GetInventoryContainer(Bag(page*35));
            if(container==null || !container->IsLoaded || container->Size!=35) return false;
            for(int n=0;n<35;n++)
            {
                int i=page*35+n;
                var s=container->GetInventorySlot(n);
                if(s==null || s->IsSymbolic) return false;
                if(s->ItemId==0) { slots[i]=null; continue; }
                if(s->Quantity<=0 || s->Slot!=n || s->Container!=Bag(i)) return false;
                if(!cache.TryGetValue(s->ItemId,out var info))
                {
                    var row=data.GetExcelSheet<Item>().GetRowOrDefault(s->ItemId);
                    if(row is not { } r) return false;
                    cache[s->ItemId]=info=new(r.Name.ExtractText(),r.Icon,r.PriceLow,r.IsIndisposable,
                        r.IsUnique || r.IsUntradable || r.Rarity>1 || r.EquipSlotCategory.RowId!=0);
                }
                ulong materia=0,grades=0;
                for(int j=0;j<5;j++)
                {
                    materia|=(ulong)(s->Materia[j]&4095)<<(12*j);
                    grades|=(ulong)s->MateriaGrades[j]<<(8*j);
                }
                slots[i]=new(i,s->ItemId,s->Quantity,info,s->IsHighQuality(),s->IsCollectable(),
                    s->CrafterContentId,s->Condition,s->SpiritbondOrCollectability,s->GlamourId,
                    (ushort)(s->Stains[0]+256*s->Stains[1]),materia,grades);
            }
        }
        return true;
    }

    private AtkUnitBase* Window(string name)
    {
        var a=gui.GetAddonByName<AtkUnitBase>(name,1);
        return a!=null && a->IsVisible && a->IsReady ? a : null;
    }
    private bool Shop(bool capture=false)
    {
        var w=Window("Shop");
        var a=AgentShop.Instance();
        var bag=AgentInventory.Instance();
        if(w==null || a==null || !a->IsAgentActive() || a->EventReceiver==null ||
            bag==null || !bag->IsAgentActive() || bag->GetAddonId()==0) return false;
        if(capture) { shopId=w->Id; receiver=(nint)a->EventReceiver; }
        return shopId==w->Id && receiver==(nint)a->EventReceiver;
    }

    private RetainerSession retainerSession;
    private string retainerName="";

    private bool Retainer(bool capture=false)
    {
        var window=Window("InventoryRetainer");
        if(window==null) window=Window("InventoryRetainerLarge");
        if(window==null) window=Window("RetainerSellList");
        if(window==null || Window("Shop")!=null || Window("RetainerSell")!=null) return false;
        var bag=AgentInventory.Instance();
        var manager=RetainerManager.Instance();
        if(bag==null || !bag->IsAgentActive() || bag->GetAddonId()==0 || manager==null) return false;
        var active=manager->GetActiveRetainer();
        if(active==null || active->RetainerId==0) return false;
        var current=new RetainerSession(active->RetainerId,window->Id);
        if(capture)
        {
            retainerSession=current;
            retainerName=active->NameString;
        }
        return retainerSession.Matches(current);
    }

    private static bool SalePending()
    {
        var manager=InventoryManager.Instance();
        if(manager==null) return true;
        foreach(ref readonly var op in manager->PendingOperations)
        {
            if(op.IsEmpty) continue;
            if(op.SourceInventoryType is >= InventoryType.Inventory1 and <= InventoryType.Inventory4 ||
               op.DestinationInventoryType is >= InventoryType.Inventory1 and <= InventoryType.Inventory4)
                return true;
        }
        return false;
    }

    private void Process(long now)
    {
        var phase=batch.State;
        int done=batch.Done;
        var status=batch.Status;
        Advance(now);
        if(!batch.Running)
            log.Information($"[BagBatch] {batch.Mode} {phase} {batch.Message}");
        else if(phase!=batch.State || done!=batch.Done || status!=batch.Status)
            log.Debug($"[BagBatch] {batch.Mode} {batch.Done}/{batch.Plan.Length} {batch.State} {batch.Status}");
    }

    private void Advance(long now)
    {
        if(batch.Mode==Operation.Retainer && !Retainer()) { batch.Stop("雇员或窗口已变化，已停止。"); return; }
        if(batch.Mode==Operation.Npc && !Shop()) { batch.Stop("商店或背包已关闭或更换。"); return; }
        var menu=Window("ContextMenu");
        var blocked=(menu!=null && batch.State!=Phase.Menu) ||
            Window("SelectYesno")!=null || Window("InputNumeric")!=null || Window("SelectOk")!=null;
        if(!batch.Tick(slots,now,blocked,batch.Mode!=Operation.Discard && SalePending())) return;
        var item=batch.Current;
        var type=Bag(item.Index);
        int slot=item.Index%35;
        if(batch.Mode==Operation.Discard)
        {
            batch.Sent(now);
            InventoryManager.Instance()->DiscardItem(type,(ushort)slot);
            return;
        }
        var ctx=AgentInventoryContext.Instance();
        if(ctx==null) { batch.Stop("无法打开物品菜单。"); return; }
        if(batch.State==Phase.Ready)
        {
            batch.Sent(now);
            ctx->OpenForItemSlot(type,slot,0,AgentInventory.Instance()->GetAddonId());
            return; // Let the client finish building the menu before selecting a row.
        }
        if(menu==null) return;
        if(ctx->TargetInventoryId!=type || ctx->TargetInventorySlotId!=slot ||
            ctx->TargetInventorySlot!=InventoryManager.Instance()->GetInventorySlot(type,slot) ||
            menu->AtkValuesCount<9 || menu->AtkValues==null)
        { batch.Stop("菜单目标不匹配。"); return; }
        var count=menu->AtkValues[0].UInt;
        if(count is >0 and <=32 && count+8<=menu->AtkValuesCount)
        {
            for(int i=0;i<count;i++)
            {
                var v=menu->AtkValues[8+i];
                if(v.Type is not (AtkValueType.String or AtkValueType.ManagedString) || v.String.Value==null ||
                    MemoryHelper.ReadSeStringNullTerminated((nint)v.String.Value).TextValue!=batch.MenuText ||
                    ctx->IsContextItemDisabled(i)) continue;
                AtkValue* args=stackalloc AtkValue[3];
                args[0]=new(){Type=AtkValueType.Int,Int=0};
                args[1]=new(){Type=AtkValueType.Int,Int=i};
                args[2]=new(){Type=AtkValueType.UInt,UInt=0};
                batch.Sent(now);
                menu->FireCallback(3,args,true);
                return;
            }
        }
        if(batch.UnavailableMenu(now))
        {
            log.Information($"[BagBatch] {batch.Status} slot={item.Index}");
            menu->Close(true);
        }
    }
}
