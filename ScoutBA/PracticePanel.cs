using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace ScoutBA;

public sealed partial class Plugin
{
    readonly PracticeField field=new();
    bool practicing,requestPractice,placing,blind,emptyPoint;
    bool previewSigils=true;
    Kind practiceKind=Kind.BigBomb;
    string feedback="先选类型，再在地面放点。";
    long pulseUntil;
    Vector3 scanOrigin;

    void StopPractice()
    {
        practicing=placing=blind=emptyPoint=false;
        field.Items.Clear();
        pulseUntil=0;
        feedback="先选类型，再在地面放点。";
    }

    void PlayerRings(Vector3 p)
    {
        if(cfg.Outer)Arc(p,Survey.Detect,0,MathF.Tau,0xf0ff9fce,false,192,true);
        if(cfg.Range)Arc(p,Survey.Reveal,0,MathF.Tau,0xf0efdf51,false,128);
    }

    void PlaceAt(Vector3 p)
    {
        bool ok=field.Place(p,practiceKind,emptyPoint);
        feedback=ok?$"已放置 #{field.Items.Count}   X {p.X:F1}  Z {p.Z:F1}":
            field.Items.Count>=PracticeField.Limit?"本轮最多放置 48 个点":"与已有点重叠，请换个位置";
        placing=false;
    }

    void PracticePanel(Vector3 player)
    {
        if(ImGui.Button(practicing?"结束练习并清空":"开启塔外练习")){
            if(practicing)StopPractice();else practicing=true;
        }
        if(!practicing)return;
        if(!cfg.Enabled){placing=false;ImGui.TextUnformatted("请先勾选下方的启用绘制");return;}
        ImGui.SameLine();
        ImGui.Checkbox("隐藏未探点",ref blind);
        ImGui.SameLine();
        ImGui.BeginDisabled(blind);
        ImGui.Checkbox("预览雷纹",ref previewSigils);
        ImGui.EndDisabled();
        if(ImGui.RadioButton("即死雷 5m",practiceKind==Kind.BigBomb))practiceKind=Kind.BigBomb;
        ImGui.SameLine();
        if(ImGui.RadioButton("易伤雷 3m",practiceKind==Kind.SmallBomb))practiceKind=Kind.SmallBomb;
        ImGui.SameLine();
        ImGui.Checkbox("空候选",ref emptyPoint);
        if(ImGui.Button(placing?"取消选点":"鼠标点地放置"))placing=!placing;
        ImGui.SameLine();
        if(ImGui.Button("放在脚下"))PlaceAt(player);
        ImGui.SameLine();
        ImGui.BeginDisabled(field.Items.Count==0);
        if(ImGui.Button("撤回末点")){
            field.Items.RemoveAt(field.Items.Count-1);
            placing=false;feedback="已撤回最后一个点";
        }
        ImGui.EndDisabled();
        if(placing)ImGui.TextUnformatted("移到地面，左键放置，右键取消");
        if(ImGui.Button("虚拟探景",new Vector2(150,36))){
            placing=false;
            scanOrigin=player;
            pulseUntil=Environment.TickCount64+750;
            feedback=field.Scan(player) switch {
                Result.Found=>"发现了隐藏的陷阱！",
                Result.Nearby=>"附近感觉到有隐藏的陷阱！",
                _=>"附近没感觉到隐藏的陷阱！"
            };
        }
        ImGui.SameLine();
        if(ImGui.Button("原位重练")){
            field.Restart();placing=false;pulseUntil=0;feedback="已恢复全部练习点";
        }
        ImGui.SameLine();
        if(ImGui.Button("清空点位")){
            field.Items.Clear();placing=false;pulseUntil=0;feedback="已清空练习点";
        }
        ImGui.TextUnformatted($"共 {field.Items.Count} 点 · 已探出 {field.Found} 颗雷");
        ImGui.TextUnformatted(feedback);
        if(blind)ImGui.TextUnformatted("盲练中 · 未探出的点已隐藏");
        else if(field.Nearest(player) is {} nearest){
            float d=Survey.Distance(player,nearest.Site.Position);
            ImGui.TextUnformatted($"最近未探点 #{nearest.Site.Id}  {d:F1} m · {PracticeField.Reach(d)}");
        }
        ImGui.TextUnformatted("切换区域后清空。虚拟探景不消耗游戏技能。");
    }

    void DrawPractice(Vector3 player)
    {
        PlayerRings(player);
        if(placing){
            if(ImGui.IsMouseClicked(ImGuiMouseButton.Right))placing=false;
            else if(!ImGui.GetIO().WantCaptureMouse){
                var mouse=ImGui.GetMousePos();
                if(gui.ScreenToWorld(mouse,out var at,100f) && float.IsFinite(at.LengthSquared()) &&
                   Math.Abs(at.Y-player.Y)<=5 && Survey.Distance(at,player)<=80){
                    Arc(at,practiceKind==Kind.BigBomb?5:3,0,MathF.Tau,0xff60ff90,false,60,true);
                    if(ImGui.IsMouseClicked(ImGuiMouseButton.Left))PlaceAt(at);
                }else ImGui.GetForegroundDrawList().AddText(mouse+new Vector2(16,16),0xffffffff,"请选择附近同层地面");
            }
        }
        foreach(var m in field.Items){
            var a=m.Site;
            if((m.Scanned?m.Empty:blind) || Math.Abs(a.Position.Y-player.Y)>5 || Survey.Distance(a.Position,player)>90)continue;
            uint tint=m.Scanned?0xff76eaffu:a.Kind==Kind.BigBomb?0xff4974ffu:0xff42c2ffu;
            Arc(a.Position,a.Radius,0,MathF.Tau,tint,true,72,false,3f);
            if(m.Scanned || previewSigils && !m.Empty)PracticeSigil(a,m.Scanned?tint:0xffc5efffu);
            if(m.Scanned)Arc(a.Position,a.Blast,0,MathF.Tau,0xff4343ff,false,72,true);
            if(gui.WorldToScreen(a.Position+Vector3.UnitY*.1f,out var point)){
                var dl=ImGui.GetBackgroundDrawList();
                float d=Survey.Distance(player,a.Position);
                string name=m.Scanned?"已探出":!previewSigils?"候选":m.Empty?"空候选":a.Kind==Kind.BigBomb?"即死雷":"易伤雷";
                string text=$"#{a.Id} {name}  {d:F1} m";
                var size=ImGui.CalcTextSize(text);
                var pos=point-new Vector2(size.X/2,size.Y+32);
                dl.AddLine(point,point-new Vector2(0,32),0xff101010,5);
                dl.AddLine(point,point-new Vector2(0,32),tint,2.5f);
                dl.AddCircleFilled(point,7,0xff101010);
                dl.AddCircleFilled(point,5,tint);
                dl.AddRectFilled(pos-new Vector2(6,4),pos+size+new Vector2(6,4),0xe8101010,4);
                dl.AddText(pos,0xffffffff,text);
            }
        }
        long remaining=pulseUntil-Environment.TickCount64;
        if(remaining>0)Arc(scanOrigin,Survey.Reveal*(1-remaining/750f),0,MathF.Tau,0xff65ddff,false,96);
    }

    void PracticeSigil(Site site,uint color)
    {
        var dl=ImGui.GetBackgroundDrawList();
        var pos=site.Position+Vector3.UnitY*.1f;
        if(!gui.WorldToScreen(pos,out var center))return;
        for(int i=0;i<8;i++){
            float angle=MathF.Tau*i/8;
            var dir=new Vector3(MathF.Sin(angle),0,MathF.Cos(angle));
            var mid=pos+dir*(site.Radius*.44f);
            var side=new Vector3(dir.Z,0,-dir.X)*(site.Radius*.13f);
            if(gui.WorldToScreen(mid+side,out var a) && gui.WorldToScreen(mid-side,out var b) &&
               gui.WorldToScreen(pos+dir*(site.Radius*.91f),out var tip)){
                dl.AddTriangleFilled(center,a,b,color);
                dl.AddTriangleFilled(tip,b,a,color);
            }
        }
    }
}
