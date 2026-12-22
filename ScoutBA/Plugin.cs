using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;

namespace ScoutBA;

[Serializable]
public class Settings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled = true, Mobs = true, Markers = true, Range = true, Outer = true, Auto = true;
    public bool RouteTags=true;
    public bool ChestScan=true;
    public bool HideRevealedMines=false;
    public bool Profiles=true, Borders=true, Guides=true, RoomBorders=false;
    public float Distance = 15, Angle = 90, Other = 15;
}

public sealed partial class Plugin : IDalamudPlugin
{
    readonly IDalamudPluginInterface api;
    readonly IChatGui chat;
    readonly IToastGui toasts;
    readonly SurveyEvents events=new();
    readonly TowerRun run=new();
    readonly IClientState client;
    readonly IObjectTable objects;
    readonly IGameGui gui;
    readonly ICommandManager commands;
    readonly Settings cfg;
    readonly Survey survey = new(independentQuadrants:true);
    readonly GuidePlan guidePlan=new();
    readonly RevealDisplay reveals=new();
    readonly Dictionary<Site,Vector3> observed=[];
    readonly Dictionary<string,Vector3> extraSingles=[];
    readonly Queue<(long Time, Vector3 Pos)> trail = new();
    const string Cmd = "/scoutba";
    bool open, active;
    string status = "等待文理探景";
    long notice;
    uint territory;
    readonly bool registered;

    public Plugin(IDalamudPluginInterface api, IChatGui chat, IClientState client,
        IObjectTable objects, IGameGui gui, ICommandManager commands, IToastGui toasts)
    {
        this.api = api;
        this.chat = chat;
        this.toasts = toasts;
        this.client = client;
        this.objects = objects;
        this.gui = gui;
        this.commands = commands;
        cfg = api.GetPluginConfig() as Settings ?? new();
        registered = commands.AddHandler(Cmd, new CommandInfo(Command)
        { HelpMessage = "工兵助手设置。practice 塔外练习，scan 补记，undo 撤销，reset 重置。" });
        api.UiBuilder.Draw += Draw;
        api.UiBuilder.OpenConfigUi += Open;
        chat.ChatMessage += Message;
        chat.LogMessage += Log;
        toasts.Toast += Toast;
        toasts.QuestToast += Quest;
        toasts.ErrorToast += ErrorToast;
    }

    public void Dispose()
    {
        chat.ChatMessage -= Message;
        chat.LogMessage -= Log;
        toasts.Toast -= Toast;
        toasts.QuestToast -= Quest;
        toasts.ErrorToast -= ErrorToast;
        api.UiBuilder.Draw -= Draw;
        api.UiBuilder.OpenConfigUi -= Open;
        if (registered) commands.RemoveHandler(Cmd);
    }

    void Open() => open = true;
    void Command(string _, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "practice":
                open=true;
                requestPractice=true;
                break;
            case "scan": Record(Result.Manual); break;
            case "undo": if (survey.Steps > 0) { survey.Undo(); Notify("已恢复上一次消除的标记"); } break;
            case "reset": run.Reset(); Reset(); break;
            default: open = !open; break;
        }
    }

    void Reset()
    {
        ClearChests();
        observed.Clear(); extraSingles.Clear();
        reveals.Reset();
        survey.Reset();
        events.Reset();
        trail.Clear();
        Notify("探景记录已重置");
    }

    void Notify(string text)
    {
        status = text;
        notice = Environment.TickCount64 + 3500;
    }

    void Message(IHandleableChatMessage msg)
    {
        if (!active || !cfg.Enabled || !cfg.Auto || msg.OriginalSender.ExtractText().Length != 0) return;
        var result = Survey.Parse(msg.OriginalMessage.ExtractText());
        AutoRecord(result);
    }

    void Log(ILogMessage message)=>AutoRecord(SurveyEvents.FromLog(message.LogMessageId));
    void Toast(ref SeString text,ref ToastOptions options,ref bool handled)=>Screen(text);
    void Quest(ref SeString text,ref QuestToastOptions options,ref bool handled)=>Screen(text);
    void ErrorToast(ref SeString text,ref bool handled)=>Screen(text);
    void Screen(SeString text)
    {
        if(active && cfg.Auto && cfg.Enabled)AutoRecord(Survey.Parse(text.TextValue));
    }
    void AutoRecord(Result result)
    {
        if(result!=Result.Unknown && active && cfg.Auto && cfg.Enabled)Record(result);
    }

    void Record(Result result)
    {
        if (run.Finished || !active || client.TerritoryType != 827 || objects.LocalPlayer is not { } me) return;
        long now = Environment.TickCount64;
        if(result!=Result.Manual && !events.Accept(result,now))return;
        var count = survey.Scan(result, me.Position, result == Result.Manual ? [] :
            trail.Where(x => now - x.Time <= 450).Select(x => x.Pos));
        var label = result switch
        {
            Result.Found => "已发现！避开游戏内陷阱",
            Result.Nearby => "附近有感应",
            Result.Empty => "附近无感应",
            _ => "已按当前位置补记"
        };
        Notify(label + (count == 0 ? " · 无新增覆盖" : $" · 排除 {count} 个候选"));
    }

    unsafe void CheckEnemyList()
    {
        var list=EnemyListNumberArray.Instance();
        if(list==null)return;
        var enemies=list->Enemies;
        int count=Math.Min((int)list->EnemyCount,enemies.Length);
        for(int i=0;i<count;i++)
        {
            uint id=unchecked((uint)enemies[i].EntityId);
            if(id is 0 or 0xE0000000 || objects.SearchByEntityId(id) is not IBattleNpc npc)continue;
            if(!run.ObserveEnemy(npc.NameId))continue;
            ClearChests();
            trail.Clear();
            StopPractice();
            open=requestPractice=false;
            notice=0;
            return;
        }
    }

    void Draw()
    {
        var player = objects.LocalPlayer;
        if (territory != client.TerritoryType || (active && player == null))
        {
            StopPractice();
            if(territory!=client.TerritoryType)run.Reset();
            territory = client.TerritoryType;
            Reset();
        }
        active = player != null && territory == 827 && (client.MapId is 520 or 521 or 524 or 525 or 526 or 527 ||
            player.Position is { X: > -380 and < 190, Y: > -80 and < 160, Z: > 180 and < 950 });
        if(territory==827 && player!=null && !run.Finished)CheckEnemyList();
        if(run.Finished){
            requestPractice=false;
            if(open)Panel();
            return;
        }
        if(active || player==null){
            if(practicing)StopPractice();
        }else if(requestPractice)practicing=true;
        requestPractice=false;
        if (open) Panel();
        if(!active || !cfg.Enabled || !cfg.ChestScan)ClearChests();
        if(!open) placing=false;
        if(!active && practicing && player!=null && cfg.Enabled)DrawPractice(player.Position);
        if (!active || !cfg.Enabled || player == null) return;
        long now = Environment.TickCount64;
        var p = player.Position;
        if(cfg.ChestScan)ScanChests(p,now);
        while (trail.TryPeek(out var item) && now-item.Time > 450) trail.Dequeue();
        trail.Enqueue((now,p));
        PlayerRings(p);
        // Portal notifications remain active even with ground overlays disabled.
        {
            foreach(var obj in objects)
            {
                if(obj.BaseId is not (2009728 or 2009729 or 2009730) && obj is not IBattleNpc {NameId:7958}) continue;
                var pos=obj.Position;
                var site=survey.Match(pos);
                bool live=obj is not IBattleNpc {IsDead:true};
                if(site!=null){
                    observed[site]=pos;
                    if(live)reveals.See(site,now);
                }
                else if(obj.BaseId==2009730 && Math.Abs(pos.Y-p.Y)<6 && Survey.Distance(pos,p)<55){
                    var zone=Points.Zones.FirstOrDefault(z=>z.Contains(pos));
                    if(zone?.Key is "OctagonRoomFromRaiden" or "OctagonRoomToRoomGroup2" or "CircularPlatform"){
                        if(zone.Key!="CircularPlatform"){
                            extraSingles[zone.Key]=pos;
                            if(live)reveals.SeeExtra(zone.Key,now);
                            continue;
                        }
                        if(!live || !cfg.Markers || cfg.HideRevealedMines)continue;
                        Arc(pos,3,0,MathF.Tau,0xffffffff,true);
                        Arc(pos,8,0,MathF.Tau,0xff4343ff,false,72,true);
                    }
                }
            }
            guidePlan.Refresh(survey,observed,extraSingles);
        }
        if(cfg.Markers)
        {
            foreach(var (key,pos) in extraSingles)
                if(reveals.ShowExtra(key,now,cfg.HideRevealedMines) && Math.Abs(pos.Y-p.Y)<6 && Survey.Distance(pos,p)<55){
                    Arc(pos,3,0,MathF.Tau,0xffffffff,true);
                    Arc(pos,8,0,MathF.Tau,0xff4343ff,false,72,true);
                }
            for (int i=0; i<survey.Sites.Length; i++)
            {
                var site = survey.Sites[i];
                if (Math.Abs(site.Position.Y-p.Y)>12 ||
                    Vector3.DistanceSquared(site.Position,p)>55*55) continue;
                if(observed.TryGetValue(site,out var actual))
                {
                    if(!reveals.Show(site,now,cfg.HideRevealedMines))continue;
                    Arc(actual,site.Radius,0,MathF.Tau,0xffffffff,true);
                    if(site.Blast>0) Arc(actual,site.Blast,0,MathF.Tau,0xff4343ff,false,72,true);
                    continue;
                }
                if(!guidePlan.Candidate(i))continue;
                var color=site.Kind switch { Kind.Portal=>0xffffa178u,Kind.BigBomb=>0xff4974ffu,_=>0xff42c2ffu };
                Arc(site.MarkerAt(p),site.Radius,0,MathF.Tau,color,true,36,site.Estimated);
                if(cfg.RouteTags && site.Code.Length!=0 && gui.WorldToScreen(site.Position+Vector3.UnitY*.18f,out var tag)){
                    var dl=ImGui.GetBackgroundDrawList();
                    dl.AddText(tag+Vector2.One,0xff000000,site.Code);
                    dl.AddText(tag,color,site.Code);
                }
            }
        }
        if(cfg.Borders)
            foreach(var z in Points.Zones)
            {
                if(!cfg.RoomBorders && z.IsElementRoom)continue;
                var a=z.Min+Vector3.UnitY*.08f;
                if(Math.Abs(p.Y-a.Y)>6 || Survey.Distance(p,z.Center)>60+Math.Max(z.Width,z.Depth)) continue;
                var x=Vector3.UnitX*z.Width;
                var d=Vector3.UnitZ*z.Depth;
                Edge(a,x); Edge(a,d); Edge(a+x,d); Edge(a+d,x);
            }
        if(cfg.Guides)
            foreach(var spot in Points.Spots)
            {
                if(Math.Abs(spot.Position.Y-p.Y)>6 || Survey.Distance(p,spot.Position)>48) continue;
                bool ready=spot.Ready(p);
                var tip=guidePlan.Tip(spot,survey);
                if(tip==null)continue;
                if(spot.SenseDoor is {} door && Survey.Distance(p,spot.Position)<10){
                    float distance=Survey.Distance(p,door.Position);
                    bool covered=distance<=Survey.Detect;
                    ready &= covered;
                    tip=$"门心 {distance:F1}m · {(covered?"范围内":"范围外")}";
                }
                uint c=ready?0xff63ff78u:0xfff2ea49u;
                Arc(spot.Position,spot.Radius,0,MathF.Tau,c,true,32);
                if(gui.WorldToScreen(spot.Position+Vector3.UnitY*.25f,out var at))
                {
                    var t=(ready?"到位 · ":"")+tip;
                    var dl=ImGui.GetBackgroundDrawList();
                    dl.AddText(at+Vector2.One,0xff000000,t);
                    dl.AddText(at,c,t);
                }
            }
        if (cfg.Mobs)
        {
            foreach (var obj in objects)
            {
                if (obj is not IBattleNpc mob || mob.NameId is <7984 or >8004 ||
                    mob.IsDead || mob.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) || !mob.IsTargetable || Math.Abs(mob.Position.Y-p.Y)>10 ||
                    Vector3.DistanceSquared(p,mob.Position)>50*50) continue;
                Points.Profiles.TryGetValue(mob.NameId,out var profile);
                if(cfg.Profiles && profile==null) continue;
                var sense=profile?.Sense??Sense.Sight;
                if (sense == Sense.Sight)
                    Arc(mob.Position,cfg.Profiles?profile!.Range:cfg.Distance,mob.Rotation,(cfg.Profiles?90:cfg.Angle)*MathF.PI/180,0xeb488cff,true,24);
                else
                {
                    var (color,label) = sense switch
                    {
                        Sense.Sound => (0xfffee27au,"听觉 · 静步"),
                        Sense.Magic => (0xfffd94d6u,"魔法感知"),
                        _ => (0xff5656ffu,"低血感知")
                    };
                    if(!cfg.Profiles || sense==Sense.Sound)
                        Arc(mob.Position,cfg.Profiles?profile!.Range:cfg.Other,0,MathF.Tau,color,false);
                    if(cfg.Profiles) Arc(mob.Position,mob.HitboxRadius,0,MathF.Tau,color,true);
                    if (gui.WorldToScreen(mob.Position+Vector3.UnitY,out var at))
                        ImGui.GetBackgroundDrawList().AddText(at,color,label);
                }
            }
        }
        if(reveals.ShowPortal(now))
        {
            var viewport=ImGui.GetMainViewport();
            var size=ImGui.CalcTextSize(reveals.PortalText);
            var at=viewport.Pos+new Vector2((viewport.Size.X-size.X)/2,viewport.Size.Y*.18f);
            var dl=ImGui.GetForegroundDrawList();
            var pad=new Vector2(16,8);
            dl.AddRectFilled(at-pad,at+size+pad,0xe6342112,6f);
            dl.AddText(at,0xffffed88,reveals.PortalText);
        }
        if (!open && now < notice)
        {
            var at = ImGui.GetMainViewport().Pos + new Vector2(24,130);
            var dl = ImGui.GetForegroundDrawList();
            dl.AddText(at+Vector2.One,0xff000000,status);
            dl.AddText(at,0xffffffff,status);
        }
    }

    void Edge(Vector3 start,Vector3 delta)
    {
        int count=(int)Math.Ceiling(delta.Length()/2);
        var dl=ImGui.GetBackgroundDrawList();
        bool last=false;
        Vector2 prev=default;
        for(int i=0;i<=count;i++)
        {
            bool visible=gui.WorldToScreen(start+delta*(i/(float)count),out var pt,out _);
            if(visible && last && Vector2.DistanceSquared(pt,prev)<16000000) dl.AddLine(prev,pt,0xd0ffd28f,2);
            last=visible; prev=pt;
        }
    }

    void Arc(Vector3 p,float radius,float facing,float angle,uint color,bool fill,int steps=64,bool dashed=false,float width=1.6f)
    {
        p.Y += 0.08f;
        var dl = ImGui.GetBackgroundDrawList();
        bool center = gui.WorldToScreen(p,out var origin,out _);
        Vector2 prev = default;
        bool last = false;
        for (int i=0;i<=steps;i++)
        {
            var (sin,cos) = MathF.SinCos(facing+angle*(i/(float)steps-0.5f));
            bool front = gui.WorldToScreen(p+new Vector3(sin*radius,0,cos*radius),out var pt,out _);
            if ((!dashed || i%3!=0) && front && last && Vector2.DistanceSquared(prev,pt)<16000000)
            {
                if (fill && center && Vector2.DistanceSquared(origin,pt)<16000000) dl.AddTriangleFilled(origin,prev,pt,(color&0xffffffu)|0x29000000u);
                dl.AddLine(prev,pt,color,width);
            }
            if (front && center && Vector2.DistanceSquared(origin,pt)<16000000 && angle<MathF.Tau && (i==0 || i==steps))
                dl.AddLine(origin,pt,color,1.6f);
            last=front;
            prev=pt;
        }
    }

    void Panel()
    {
        if (ImGui.Begin("兵武塔工兵助手###ScoutBA",ref open,ImGuiWindowFlags.AlwaysAutoResize))
        {
            if(run.Finished){
                ImGui.TextUnformatted("已遇到绝对的美德，本轮绘制已停止。");
                if(ImGui.Button("重置并恢复绘制"))Command("","reset");
                ImGui.End();
                return;
            }
            ImGui.TextUnformatted(active ? status : practicing ? "塔外练习 · 仅本机可见" : "等待进入兵武塔");
            if(!active && objects.LocalPlayer is {} player){
                PracticePanel(player.Position);
                ImGui.Separator();
            }
            bool save = ImGui.Checkbox("启用绘制",ref cfg.Enabled);
            ImGui.SameLine();
            save |= ImGui.Checkbox("自动记录探景",ref cfg.Auto);
            save |= ImGui.Checkbox("自动扫描一查宝箱",ref cfg.ChestScan);
            if(active && cfg.Enabled && cfg.ChestScan){
                ImGui.SameLine();
                if(ImGui.Button("清除宝箱记录"))ClearChests();
                ImGui.TextUnformatted(chestStatus);
            }
            save |= ImGui.Checkbox("候选点 · 红即死 / 黄易伤 / 蓝传送门",ref cfg.Markers);
            save |= ImGui.Checkbox("隐藏已探出的雷和爆炸范围",ref cfg.HideRevealedMines);
            save |= ImGui.Checkbox("走廊、平台和宝箱点位编号",ref cfg.RouteTags);
            ImGui.TextUnformatted("触发圈 · 即死 5 m / 易伤 3 m    虚线 · 波及估计");
            save |= ImGui.Checkbox("青色内环 · 揭示 15 米",ref cfg.Range);
            save |= ImGui.Checkbox("紫色虚线外环 · 感应 36 米",ref cfg.Outer);
            save |= ImGui.Checkbox("小怪感知范围（估算）",ref cfg.Mobs);
            save |= ImGui.Checkbox("区域边界 · 走廊和平台",ref cfg.Borders);
            if(cfg.Borders)save |= ImGui.Checkbox("同时显示一查、二查房间蓝框",ref cfg.RoomBorders);
            save |= ImGui.Checkbox("推荐探景站位 · 绿色到位",ref cfg.Guides);
            save |= ImGui.Checkbox("BAHelper 分怪参数 · 视觉 90°",ref cfg.Profiles);
            if (cfg.Mobs && !cfg.Profiles)
            {
                ImGui.PushItemWidth(170);
                save |= ImGui.SliderFloat("视距",ref cfg.Distance,5,35,"%.1f m");
                save |= ImGui.SliderFloat("视角",ref cfg.Angle,45,240,"%.0f°");
                save |= ImGui.SliderFloat("其他感知半径",ref cfg.Other,5,35,"%.1f m");
                ImGui.PopItemWidth();
            }
            if (save) api.SavePluginConfig(cfg);
            ImGui.Separator();
            ImGui.BeginDisabled(!active);
            if (ImGui.Button("补记脚下探景")) Record(Result.Manual);
            ImGui.SameLine();
            ImGui.BeginDisabled(survey.Steps==0);
            if (ImGui.Button("撤销")) Command("","undo");
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("重置")) Reset();
            ImGui.EndDisabled();
            ImGui.TextUnformatted("候选消除不代表安全。请绕开显形的雷。");
        }
        ImGui.End();
    }
}



