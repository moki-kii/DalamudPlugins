using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Bounds = FFXIVClientStructs.FFXIV.Common.Math.Bounds;

namespace BagBatch;

public sealed unsafe partial class Plugin
{
    private static readonly string[] Small = ["InventoryGrid"];
    private static readonly string[] Large = ["InventoryGrid0","InventoryGrid1"];
    private static readonly string[] Expanded = ["InventoryGrid0E","InventoryGrid1E","InventoryGrid2E","InventoryGrid3E"];
    private readonly List<Cell> cells = new(140);
    private readonly List<(Vector2 Min, Vector2 Max)> areas = new(4);
    private sealed record Drag(Vector2 From,bool Remove,bool Add,Cell[] Layout,StackItem?[] Items);
    private Drag? drag;
    private ushort inventoryId;

    private AtkUnitBase* Inventory(out string[] names,out int first)
    {
        var bag=Window("InventoryExpansion");
        if(bag!=null)
        {
            names=Expanded;
            first=Grid.FirstPage(4,((AddonInventoryExpansion*)bag)->TabIndex);
            return bag;
        }
        bag=Window("InventoryLarge");
        if(bag!=null)
        {
            names=Large;
            first=Grid.FirstPage(2,((AddonInventoryLarge*)bag)->TabIndex);
            return bag;
        }
        bag=Window("Inventory");
        names=Small;
        first=bag==null ? -1 : Grid.FirstPage(1,((AddonInventory*)bag)->TabIndex);
        return bag;
    }

    // The displayed index changes when the player sorts the inventory.
    // Resolve it through the game's order table before retaining a physical slot.
    private bool Layout(string[] names,int first)
    {
        cells.Clear();
        areas.Clear();
        var module=ItemOrderModule.Instance();
        if(module==null || module->InventorySorter==null) return false;
        var sorter=module->InventorySorter;
        if(sorter->Items.Count!=140 || sorter->ItemsPerPage!=35) return false;
        Span<bool> used=stackalloc bool[140];
        used.Clear();
        var offset=ImGui.GetMainViewport().Pos;
        for(int page=0;page<names.Length;page++)
        {
            var grid=(AddonInventoryGrid*)Window(names[page]);
            if(grid==null || grid->Slots.Length!=35) return false;
            var min=new Vector2(float.MaxValue);
            var max=new Vector2(float.MinValue);
            for(int i=0;i<35;i++)
            {
                var component=grid->Slots[i].Value;
                var entry=sorter->Items[(first+page)*35+i].Value;
                if(component==null || component->OwnerNode==null || entry==null) return false;
                var index=Grid.Physical(entry->Page,entry->Slot);
                if(index<0 || used[index]) return false;
                used[index]=true;
                var node=&component->OwnerNode->AtkResNode;
                Bounds bounds=default;
                node->GetBounds(&bounds);
                if(bounds.Width is <8 or >256 || bounds.Height is <8 or >256) return false;
                var a=offset+new Vector2(bounds.Pos1.X,bounds.Pos1.Y);
                var b=a+new Vector2(bounds.Width,bounds.Height);
                min=Vector2.Min(min,a);
                max=Vector2.Max(max,b);
                if(slots[index] is not {} item) continue;
                var icon=component->AtkComponentIcon;
                if(icon==null || !Grid.Matches(item,icon->IconId)) return false;
                cells.Add(new(index,a,b));
            }
            areas.Add((min,max));
        }
        return true;
    }

    private const ImGuiWindowFlags Fixed=ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
        ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;

    private void Overlay()
    {
        var mouse=ImGui.GetMousePos();
        bool over=false;
        // Capture clicks only over the native item grids and only in selection mode.
        for(int i=0;i<areas.Count;i++)
        {
            var area=areas[i];
            ImGui.SetNextWindowPos(area.Min);
            ImGui.SetNextWindowSize(area.Max-area.Min);
            ImGui.Begin($"###BagBatchGrid{i}",Fixed|ImGuiWindowFlags.NoBackground);
            try
            {
                ImGui.SetCursorScreenPos(area.Min);
                ImGui.InvisibleButton("##pick",area.Max-area.Min,
                    ImGuiButtonFlags.MouseButtonLeft|ImGuiButtonFlags.MouseButtonRight);
                over |= ImGui.IsItemHovered();
            }
            finally { ImGui.End(); }
        }
        if(drag is {} old && (!cells.SequenceEqual(old.Layout) || !slots.SequenceEqual(old.Items)))
        {
            drag=null;
            batch.Message="背包有变化，请重新拖选。";
        }
        bool right=ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        if(drag==null && over && (right || ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
        {
            drag=new(mouse,right,ImGui.GetIO().KeyCtrl,cells.ToArray(),slots.ToArray());
            batch.Message="";
        }
        var draw=ImGui.GetForegroundDrawList();
        if(drag is {} d)
        {
            var a=Vector2.Min(d.From,mouse);
            var b=Vector2.Max(d.From,mouse);
            draw.AddRectFilled(a,b,d.Remove?0x554444ffu:0x55ffcc55u);
            draw.AddRect(a,b,0xffffffff);
            if(ImGui.IsMouseReleased(d.Remove?ImGuiMouseButton.Right:ImGuiMouseButton.Left))
            {
                if(!d.Remove && !d.Add) selected.Clear();
                int skipped=0;
                foreach(var c in cells)
                {
                    if(!c.Intersects(d.From,mouse)) continue;
                    if(d.Remove) selected.Remove(c.Index);
                    else if(slots[c.Index] is {} s)
                    {
                        if(s.Allowed(unlock,discardOnly)) selected[c.Index]=s;
                        else if(!discardOnly && !s.HasSalePrice) skipped++;
                    }
                }
                if(skipped>0) batch.Message=$"已跳过 {skipped} 组无法出售的物品";
                drag=null;
            }
            else if(!ImGui.IsMouseDown(d.Remove?ImGuiMouseButton.Right:ImGuiMouseButton.Left)) drag=null;
        }
        foreach(var c in cells)
        {
            var item=slots[c.Index]!;
            if(!item.Allowed(unlock,discardOnly)) draw.AddRectFilled(c.Min,c.Max,0x88000000);
            else if(selected.ContainsKey(c.Index))
            {
                draw.AddRectFilled(c.Min,c.Max,0x5058e7a9);
                draw.AddRect(c.Min,c.Max,0xff99ff66,3,ImDrawFlags.None,2);
            }
            if(over && drag==null && c.Hit(mouse))
                ImGui.SetTooltip(item.Label+(item.Info.Locked?"  禁止处理":item.Protected?"  受保护":"")+
                    (!item.HasSalePrice?"  无法出售":""));
        }
    }
}
