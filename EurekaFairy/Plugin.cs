using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using System.Numerics;

namespace EurekaFairy;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public int Channel { get; set; }
    public List<Spot> History { get; set; } = [];
}

public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IGameGui gui;
    private readonly IChatGui chat;
    private readonly Configuration config;
    private readonly Radar radar;
    private bool open, dirty;
    private long nextScan, nextSave;
    private const string Command = "/yl";

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IClientState client, IObjectTable objects, IGameGui gui, IChatGui chat)
    {
        this.plugin = plugin;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.objects = objects;
        this.gui = gui;
        this.chat = chat;
        config = plugin.GetPluginConfig() as Configuration ?? new();
        config.History = (config.History ?? []).Where(p => p is { Valid: true })
            .OrderByDescending(p => p.Seen).Take(256).ToList();
        if ((uint)config.Channel >= Radar.Channels.Length) config.Channel = 0;
        radar = new(config.History);
        if (!commands.AddHandler(Command, new CommandInfo(Handle) { HelpMessage = "打开元灵雷达，/yl send 逐条发送本次全部点位" }))
            throw new InvalidOperationException("/yl 已被占用");
        framework.Update += Update;
        client.TerritoryChanged += Reset;
        plugin.UiBuilder.Draw += Draw;
        plugin.UiBuilder.OpenMainUi += Open;
        plugin.UiBuilder.OpenConfigUi += Open;
    }

    private void Open() => open = true;
    private void Handle(string command, string args)
    {
        if (args.Trim().Equals("send", StringComparison.OrdinalIgnoreCase))
            StartSending();
        else open = !open;
    }

    private void Save()
    {
        plugin.SavePluginConfig(config);
        dirty = false;
        nextSave = Environment.TickCount64 + 30000;
    }

    private void Reset(uint territory)
    {
        radar.NewVisit();
        nextScan = 0;
        if (dirty) Save();
    }

    private bool Ready(Island island) => client.IsLoggedIn && objects.LocalPlayer != null && client.MapId == island.Map;

    private void Update(IFramework _)
    {
        var ticks = Environment.TickCount64;
        var zone = client.TerritoryType;
        if (Island.Find(zone) is not { } island || !Ready(island))
        {
            radar.Cancel();
            return;
        }
        if (ticks >= nextScan)
        {
            nextScan = ticks + 500;
            radar.BeginScan();
            var now = DateTimeOffset.UtcNow;
            var found = false;
            foreach (var obj in objects)
            {
                if (obj is not IBattleNpc npc || npc.NameId != island.NameId || npc.IsDead) continue;
                found |= radar.Observe(zone, npc.Position, now);
            }
            radar.EndScan();
            dirty |= radar.HasVisible;
            if (found || (dirty && ticks >= nextSave)) Save();
        }
        if (radar.Take(zone, Environment.TickCount64) is { } item && !Dispatch(item, island))
        {
            radar.Cancel();
            chat.PrintError("[元灵] 无法确认旗标位置或聊天不可用，已停止发送。");
        }
    }

    private void StartSending(Spot? single = null)
    {
        var zone = client.TerritoryType;
        if (radar.Pending > 0)
            chat.PrintError("[元灵] 正在逐条发送，请勿重复操作。");
        else if (Island.Find(zone) is not { } island || !Ready(island) || !radar.Start(zone, config.Channel, single))
            chat.PrintError("[元灵] 当前地图没有可发送的本次记录。");
    }

    private static unsafe bool Dispatch(Outgoing item, Island island)
    {
        var ui = UIModule.Instance();
        var map = AgentMap.Instance();
        if (ui == null || map == null) return false;
        var message = Utf8String.FromString(item.Line);
        if (message == null) return false;
        try
        {
            var point = item.Point;
            map->SetFlagMapMarker(point.Zone, island.Map, point.Position);
            if (map->FlagMarkerCount != 1) return false;
            var flag = map->FlagMapMarkers[0];
            if (flag.TerritoryId != point.Zone || flag.MapId != island.Map ||
                !Radar.Matches(point, flag.XFloat, flag.YFloat)) return false;
            ui->ProcessChatBoxEntry(message, 0, false);
            return true;
        }
        finally { message->Dtor(true); }
    }

    private void Draw()
    {
        if (!open) return;
        ImGui.SetNextWindowSize(new Vector2(540, 360), ImGuiCond.FirstUseEver);
        var show = ImGui.Begin("优雷卡元灵雷达###EurekaFairy", ref open);
        try
        {
            if (!show) return;
            var zone = client.TerritoryType;
            var island = Island.Find(zone);
            ImGui.TextUnformatted(island != null && Ready(island) ? $"{island.Name} · 正在扫描附近" : "等待进入优雷卡四岛");
            ImGui.SetNextItemWidth(175);
            var selected = Radar.Channels[config.Channel];
            var channel = $"{selected.Name}  {selected.Command}";
            if (ImGui.BeginCombo("##channel", channel))
            {
                for (int i = 0; i < Radar.Channels.Length; i++)
                    if (ImGui.Selectable(Radar.Channels[i].Name, config.Channel == i))
                    {
                        config.Channel = i;
                        Save();
                    }
                ImGui.EndCombo();
            }
            var points = radar.Points(zone).ToArray();
            ImGui.SameLine();
            ImGui.BeginDisabled(points.Length == 0 || radar.Pending > 0);
            if (ImGui.Button($"发送全部 ({points.Length})  /yl send")) StartSending();
            ImGui.EndDisabled();
            if (radar.Pending > 0 && ImGui.Button($"停止发送（剩余 {radar.Pending} 条）###cancel")) radar.Cancel();
            ImGui.TextWrapped("新点自动 /e 提醒。发送会替换旗标，全部发送包含曾见点，请删除失效点。");
            ImGui.Separator();
            if (points.Length == 0) ImGui.TextUnformatted("本次尚未发现元灵");

            foreach (var point in points) Row(point, true);
            if (ImGui.CollapsingHeader("以前的记录（仅供查图）"))
                foreach (var point in config.History.Where(p => !radar.Current(p, zone)).OrderByDescending(p => p.Seen).ToArray())
                    Row(point, false);
        }
        finally { ImGui.End(); }
    }

    private void Row(Spot point, bool current)
    {
        var island = Island.Find(point.Zone)!;
        var xy = MapUtil.WorldToMap(new Vector2(point.X, point.Z), 0, island.OffsetY, 100);
        ImGui.PushID(point.Id.GetHashCode());
        if (current)
        {
            if (ImGui.SmallButton("发送")) StartSending(point);
            ImGui.SameLine();
        }
        if (ImGui.SmallButton("删除") && radar.Delete(point)) Save();
        ImGui.SameLine();
        if (ImGui.SmallButton("地图")) gui.OpenMapWithMapLink(point.Zone, island.Map, point.Position);
        ImGui.SameLine();
        var label = current ? radar.Visible(point) ? "可见" : "曾见" : island.Name;
        ImGui.TextUnformatted($"{label}   X {xy.X:F1}  Y {xy.Y:F1}   {point.Seen.LocalDateTime:MM/dd HH:mm:ss}");
        ImGui.PopID();
    }

    public void Dispose()
    {
        commands.RemoveHandler(Command);
        framework.Update -= Update;
        client.TerritoryChanged -= Reset;
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenMainUi -= Open;
        plugin.UiBuilder.OpenConfigUi -= Open;
        if (dirty) Save();
    }
}
