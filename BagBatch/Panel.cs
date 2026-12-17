using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace BagBatch;

public sealed unsafe partial class Plugin
{
    private static readonly Vector4 Gold=new(1,.77f,.37f,1);
    private static readonly Vector4 Mint=new(.42f,.94f,.78f,1);

    private void Draw()
    {
        try
        {
            if(!client.IsLoggedIn || player.ContentId==0) { CloseBag(); return; }
            var bag=Inventory(out var names,out var first);
            if(bag==null || first<0) { CloseBag(); return; }
            var now=Environment.TickCount64;
            if(character!=player.ContentId || inventoryId!=bag->Id || now-lastFrame>1800)
            {
                Reset("");
                character=player.ContentId;
                inventoryId=bag->Id;
            }
            lastFrame=now;
            if(selecting)
            {
                if(!ReadBags()) Reset("背包未就绪，已停止。");
                else if(!batch.Running && selected.Values.Any(s=>slots[s.Index]!=s))
                    Reset("已选物品变化，请重新选择。");
                else if(batch.State==Phase.Idle)
                {
                    if(Layout(names,first)) Overlay();
                    else { drag=null; cells.Clear(); areas.Clear(); }
                }
            }
            Toolbar(bag,now);
        }
        catch(Exception ex)
        {
            if(selecting || batch.Message.Length==0) log.Error(ex,"BagBatch stopped");
            Reset("操作异常，已停止。");
        }
    }

    private void CloseBag()
    {
        if(inventoryId!=0 || selecting) Reset("");
        inventoryId=0;
    }

    private void Toolbar(AtkUnitBase* bag,long now)
    {
        var viewport=ImGui.GetMainViewport();
        var font=ImGui.GetFontSize();
        var origin=viewport.Pos+new Vector2(bag->X,bag->Y);
        var extent=new Vector2(bag->GetScaledWidth(true),bag->GetScaledHeight(true));
        var size=font*(batch.State==Phase.Review ? new Vector2(30,23) :
            batch.Running ? new Vector2(28,12) : selecting ? new Vector2(32,8) :
            batch.Message.Length>0 ? new Vector2(29,4) : new Vector2(5,3.2f));
        size=Vector2.Min(viewport.Size,size);
        var pos=origin+new Vector2(0,extent.Y+2);
        if(pos.Y+size.Y>viewport.Pos.Y+viewport.Size.Y)
        {
            pos=origin-new Vector2(0,size.Y+2);
            if(pos.Y<viewport.Pos.Y)
                pos=origin+new Vector2(origin.X+extent.X+size.X<viewport.Pos.X+viewport.Size.X ? extent.X+2 : -size.X-2,0);
        }
        ImGui.SetNextWindowPos(Vector2.Clamp(pos,viewport.Pos,viewport.Pos+viewport.Size-size));
        ImGui.SetNextWindowSize(size);
        ImGui.Begin("###BagBatchActions",Fixed & ~ImGuiWindowFlags.NoScrollbar);
        try
        {
            if(!selecting)
            {
                if(ImGui.Button("框选")) { selecting=true; batch.Message=""; }
                if(batch.Message.Length>0) { ImGui.SameLine(); ImGui.TextWrapped(batch.Message); }
                return;
            }
            if(batch.Running)
            {
                ImGui.TextColored(Mint,$"{batch.Label}中   {batch.Done} / {batch.Plan.Length} 组");
                ImGui.TextUnformatted(batch.Current.Label);
                ImGui.TextColored(Gold,batch.Status);
                ImGui.TextWrapped("如有弹窗请手动核对。停止后已提交的操作仍可能生效。");
                if(ImGui.Button("停止后续操作")) Reset("已停止。");
                else
                {
                    Process(now);
                    if(!batch.Running) Reset(batch.Message);
                }
                return;
            }
            if(batch.State==Phase.Review) { Review(now); return; }
            ImGui.TextColored(Mint,$"已选 {selected.Count} 组");
            ImGui.SameLine();
            if(ImGui.Button("清空")) { selected.Clear(); drag=null; batch.Message=""; }
            ImGui.SameLine();
            if(ImGui.Button("退出")) { Reset(""); return; }
            ImGui.SameLine();
            if(ImGui.Checkbox("解除保护",ref unlock)) { selected.Clear(); drag=null; batch.Message=""; }
            ImGui.SameLine();
            if(ImGui.Checkbox("仅丢弃",ref discardOnly)) { selected.Clear(); drag=null; batch.Message=""; }
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("允许选中无售价物品，同时禁用两种出售操作。");
            ImGui.BeginDisabled(selected.Count==0 || drag!=null || areas.Count==0);
            ImGui.BeginDisabled(discardOnly);
            if(ImGui.Button("出售给 NPC…"))
            {
                if(Shop(true)) batch.Review(selected.Values,Operation.Npc,unlock);
                else batch.Message="请先打开普通 NPC 商店。";
            }
            ImGui.SameLine();
            if(ImGui.Button("委托雇员出售…"))
            {
                if(Retainer(true)) batch.Review(selected.Values,Operation.Retainer,unlock);
                else batch.Message="请先召唤雇员，打开「道具管理」。";
            }
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("委托当前雇员直接卖出，不上架市场。");
            ImGui.EndDisabled();
            ImGui.SameLine();
            if(ImGui.Button("整组丢弃…")) batch.Review(selected.Values,Operation.Discard,unlock);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextUnformatted($"共 {selected.Values.Sum(s=>s.Count)} 件");
            if(areas.Count==0) ImGui.TextColored(Gold,"等待原生格子与物品顺序同步…");
            else if(batch.Message.Length>0) ImGui.TextWrapped(batch.Message);
            else ImGui.TextDisabled("左键框选 · Ctrl 追加 · 右键移除");
        }
        finally { ImGui.End(); }
    }
    private void Review(long now)
    {
        var action=batch.Label;
        if(batch.Mode==Operation.Retainer)
        {
            if(!Retainer()) { accepted=false; batch.Stop("雇员或窗口已变化，请重新选择。"); return; }
            ImGui.TextColored(Gold,$"当前雇员 {retainerName} · 直接卖出，不上架市场");
        }
        ImGui.TextColored(Gold,$"确认{action}   {batch.Plan.Length} 组 · {batch.Plan.Sum(s=>s.Count)} 件");
        ImGui.TextWrapped("请逐项核对。每格整组处理，已执行的操作无法通过插件撤销。");
        ImGui.BeginChild("清单",new Vector2(0,Math.Max(80,ImGui.GetContentRegionAvail().Y-6*ImGui.GetFontSize())));
        try
        {
            foreach(var s in batch.Plan)
                if(s.Protected) ImGui.TextColored(Gold,"[受保护] "+s.Label);
                else ImGui.TextUnformatted(s.Label);
        }
        finally { ImGui.EndChild(); }
        ImGui.Checkbox($"我已核对全部物品，同意整组{action}",ref accepted);
        if(ImGui.Button("返回修改")) { batch.Stop(""); accepted=false; }
        ImGui.SameLine();
        ImGui.BeginDisabled(!accepted);
        if(ImGui.Button("确认"+action) && accepted)
        {
            accepted=false;
            batch.Confirm(now);
        }
        ImGui.EndDisabled();
    }


}
