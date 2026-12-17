using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;

namespace ScoutBA;

public sealed partial class Plugin
{
    readonly ChestTracker chests=new();
    long nextChestScan,lastChestScan;
    const string Waiting="接近一查区域后自动扫描";
    string chestStatus=Waiting;

    void ClearChests(){
        chests.Records.Clear();
        chestStatus=Waiting;
        nextChestScan=lastChestScan=0;
    }

    void ScanChests(Vector3 player,long now){
        if(!ChestTracker.InArea(player)){
            if(chestStatus!=Waiting)ClearChests();
            return;
        }
        if(now>=nextChestScan){
            nextChestScan=now+300;
            lastChestScan=now;
            chests.Expire(now);
            foreach(var obj in objects){
                var kind=obj.ObjectKind;
                if(kind is not (ObjectKind.Treasure or ObjectKind.EventObj or ObjectKind.EventNpc))continue;
                var pos=obj.Position;
                if(!ChestTracker.InArea(pos))continue;
                if(kind!=ObjectKind.Treasure && !ChestTracker.ChestName(obj.Name.TextValue))continue;
                chests.Observe(pos,obj.IsTargetable,now);
            }
            chestStatus=chests.Records.Count==0?"一查宝箱 · 暂未发现，请沿走廊继续靠近各房间":
                string.Join("\n",chests.Records.Values.OrderByDescending(c=>c.SeenAt).Select(c=>{
                    var state=c.SeenAt!=now?"上次看到":c.Targetable?"可选中":"暂不可选";
                    return $"一查宝箱 · {c.Room}房 · {Survey.Distance(player,c.Position):F0} 米 · {state}";
                }));
        }
        const uint gold=0xff65dfff;
        foreach(var chest in chests.Records.Values){
            if(chest.SeenAt!=lastChestScan)continue;
            var pos=chest.Position;
            Arc(pos,1.25f,0,MathF.Tau,gold,false,48);
            if(!gui.WorldToScreen(pos+Vector3.UnitY*1.6f,out var screen))continue;
            var dl=ImGui.GetBackgroundDrawList();
            var text=$"{chest.Room}房 · 宝箱";
            dl.AddText(screen+Vector2.One,0xff000000,text);
            dl.AddText(screen,gold,text);
        }
        if(chests.Records.Count==0)return;
        var ui=ImGui.GetForegroundDrawList();
        var at=ImGui.GetMainViewport().Pos+new Vector2(24,166);
        ui.AddText(at+Vector2.One,0xff000000,chestStatus);
        ui.AddText(at,gold,chestStatus);
    }
}
