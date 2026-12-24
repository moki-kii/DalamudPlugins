using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Group;

namespace EventRoster;

public sealed partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IPartyList party;
    private readonly PartyEffects partyEffects;
    private Roster roster = new();
    private Player[] players = [];
    private Entry[] entries = [];
    private long sampleTime;
    private (uint Zone, uint Self) session;
    private bool open, confirmClear, loadFailed;
    private string persistenceError = "";
    private readonly string savePath;

    private const string Command = "/carlist";

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IClientState client,
        IObjectTable objects, IPartyList party, IGameInteropProvider provider, IPluginLog log, IFramework framework)
    {
        this.plugin = plugin;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.objects = objects;
        this.party = party;
        savePath = Path.Combine(plugin.ConfigDirectory.FullName, "activity.json");
        try
        {
            roster = Roster.Load(savePath);
            entries = roster.Resolve([], Environment.TickCount64);
        }
        catch (Exception ex)
        {
            loadFailed = true;
            persistenceError = $"读取名单失败，已暂停以保护原文件。{ex.Message}";
        }
        if (!commands.AddHandler(Command, new CommandInfo((_,_) => Open()) { HelpMessage = "打开活动车点名册" }))
            throw new InvalidOperationException(Command);
        partyEffects = new(provider, log);
        framework.Update += Update;
        plugin.UiBuilder.OpenMainUi += Open;
        plugin.UiBuilder.OpenConfigUi += Open;
        plugin.UiBuilder.Draw += Draw;
    }

    private void Open() => open = true;

    private void SetCollecting(bool enabled)
    {
        if (loadFailed || roster.Collecting == enabled) return;
        if (!enabled)
        {
            // Consume effects since the last tick before freezing the snapshot.
            Scan(Environment.TickCount64);
            partyEffects.Pause();
        }
        roster.SetCollecting(enabled);
        SaveActivity();
        if (enabled) Update(framework);
    }

    private unsafe Dictionary<uint,string> DirectTeams(uint self)
    {
        var teams = new Dictionary<uint,string>();
        if (party.Length > 0)
        {
            teams[self] = "本队";
            foreach (var member in party) teams[member.EntityId] = "本队";
        }
        var manager = GroupManager.Instance();
        if (party.IsAlliance && manager != null && manager->MainGroup.IsAlliance)
        {
            ref var group = ref manager->MainGroup;
            int size = group.IsSmallGroupAlliance ? 4 : 8;
            var members = group.AllianceMembers;
            for (int i = 0; i < (group.AllianceGroupIndexCount - 1) * size && i < members.Length; i++)
                if (members[i].EntityId is not (0 or 0xE0000000))
                    teams.TryAdd(members[i].EntityId, $"友队 {1 + i / size}");
        }
        return teams;
    }

    private void Update(IFramework _)
    {
        var now = Environment.TickCount64;
        if (!loadFailed && roster.TryBeginScan(now)) Scan(now);
    }

    private void Scan(long now)
    {
        if (objects.LocalPlayer is not { } me || client.IsPvP)
        {
            partyEffects.Pause();
            entries = roster.Resolve([], now);
            players = [];
            session = default;
            return;
        }
        var current = (client.TerritoryType, me.EntityId);
        if (session != current)
        {
            session = current;
            partyEffects.Pause();
            // Keep the activity across maps and character changes.
            team = "";
        }
        var direct = DirectTeams(me.EntityId);
        var nearby = new List<Player>();
        var names = new Dictionary<uint,string>();
        foreach (var p in objects.OfType<IPlayerCharacter>())
        {
            if (p.EntityId is 0 or 0xE0000000 || p.HomeWorld.RowId == 0 || p.Name.TextValue == "") continue;
            float distance = Vector3.Distance(me.Position, p.Position);
            var world = p.HomeWorld.Value.Name.ToString();
            var key = $"{p.Name.TextValue}@{(world.Length == 0 ? p.HomeWorld.RowId.ToString() : world)}";

            if (p.EntityId == me.EntityId) roster.Self = key;
            if (distance > roster.Radius || (!roster.IncludeSelf && p.EntityId == me.EntityId)) continue;
            names[p.EntityId] = key;
            bool trackParty = !direct.ContainsKey(p.EntityId);
            foreach (var status in p.StatusList)
            {
                if (status.StatusId == Roster.SprintStatus)
                    roster.TrackSprintStatus(p.EntityId);
                if (trackParty)
                    roster.TrackStatus(status.SourceId, p.EntityId, status.StatusId);
            }

            int r = (byte)p.CustomizeData.Race;
            int t = (byte)p.CustomizeData.Tribe;
            int s = (byte)p.CustomizeData.Sex;
            nearby.Add(new(p.EntityId, key, r is >= 1 and <= 8 ? r : 0, r > 0 && s < 2 ? s : 2,
                distance, direct.GetValueOrDefault(p.EntityId, ""), r > 0 && t is >= 1 and <= 16 ? t : 0));
        }
        partyEffects.Collect(roster, names);
        roster.CollectStatuses(names, now);
        players = nearby.ToArray();
        sampleTime = now;
        Refresh(false);
    }

    private void Refresh(bool edit = true)
    {
        entries = roster.Resolve(players, sampleTime);
        if (edit || roster.Dirty || persistenceError != "") SaveActivity();
    }

    private void SaveActivity()
    {
        if (loadFailed) return;
        try
        {
            roster.Save(savePath);
            persistenceError = "";
        }
        catch (Exception ex) { persistenceError = $"名单暂未保存到本地。{ex.Message}"; }
    }

    private void ClearActivity()
    {
        // Commit the empty snapshot first. If writing fails the live roster stays intact.
        try
        {
            new Roster { Radius = roster.Radius, IncludeSelf = roster.IncludeSelf }.Save(savePath);
        }
        catch (Exception ex)
        {
            persistenceError = $"清空失败，原名单已保留。{ex.Message}";
            confirmClear = false;
            return;
        }
        partyEffects.Pause();
        roster.Clear();
        players = [];
        entries = [];
        team = search = exportStatus = "";
        race = tribe = sex = -1;
        confirmClear = false;
        loadFailed = false;
        persistenceError = "";
        open = false;
    }

    public void Dispose()
    {
        framework.Update -= Update;
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenMainUi -= Open;
        plugin.UiBuilder.OpenConfigUi -= Open;
        commands.RemoveHandler(Command);
        partyEffects.Dispose();
        SaveActivity();
    }
}


