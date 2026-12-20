using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using PyrosBunny.Core;

namespace PyrosBunny;

// Read-only scan of other players, adapted from SpeedUp's nearby-player check.
// A failed or unavailable scan is treated as "someone is nearby" so the Y
// offset always falls back to the real surface conservatively.
internal sealed class YAxisNearbyWatcher
{
    private readonly IObjectTable objects;
    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly List<NearbyPlayerSnapshot> nearby = [];
    private bool warned;

    public IReadOnlyList<NearbyPlayerSnapshot> Nearby => nearby;
    public bool Available { get; private set; }
    public bool Faulted { get; private set; }
    public bool Detected { get; private set; } = true;
    public float NearestDistance { get; private set; } = -1f;

    public YAxisNearbyWatcher(IObjectTable objects, Configuration config, IPluginLog log)
    {
        this.objects = objects;
        this.config = config;
        this.log = log;
        config.YAxisNearbyWhitelist ??= new();
        config.YAxisNearbyWhitelist.RemoveAll(entry => entry == null);
        config.YAxisNearbyRadius = YAxisNearbyRules.NormalizeRadius(config.YAxisNearbyRadius);
    }

    public void Refresh(IPlayerCharacter? localPlayer)
    {
        nearby.Clear();
        NearestDistance = -1f;
        if (localPlayer == null)
        {
            Available = false;
            Faulted = false;
            Detected = true;
            return;
        }
        try
        {
            var origin = localPlayer.Position;
            var radius = YAxisNearbyRules.NormalizeRadius(config.YAxisNearbyRadius);
            var radiusSq = radius * radius;
            var localId = localPlayer.GameObjectId;
            var localEntityId = localPlayer.EntityId;
            var found = false;
            var uncertain = false;
            var minSq = float.MaxValue;
            foreach (var player in objects.PlayerObjects)
            {
                if (player is not IPlayerCharacter character) continue;
                try
                {
                    if (character.GameObjectId == localId || character.EntityId == localEntityId) continue;
                    var contentId = ReadContentId(character);
                    var name = character.Name?.TextValue ?? string.Empty;
                    ReadHomeWorld(character, out var homeWorldId, out var homeWorldName);
                    var whitelisted = YAxisNearbyRules.IsWhitelisted(config.YAxisNearbyWhitelist,
                        contentId, name, homeWorldId);
                    var distSq = Vector3.DistanceSquared(character.Position, origin);
                    if (distSq <= radiusSq)
                    {
                        nearby.Add(new NearbyPlayerSnapshot
                        {
                            Name = name, HomeWorldId = homeWorldId, HomeWorldName = homeWorldName,
                            ContentId = contentId, Distance = MathF.Sqrt(distSq),
                        });
                    }
                    if (whitelisted) continue;
                    if (distSq < minSq) minSq = distSq;
                    if (distSq <= radiusSq) found = true;
                }
                catch
                {
                    // The object table can invalidate a player while it is being read.
                    // We no longer know whether that was an unwhitelisted player, so
                    // fail closed and stay on the real surface until a clean scan.
                    uncertain = true;
                }
            }
            nearby.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
            Available = true;
            Faulted = false;
            Detected = found || uncertain;
            NearestDistance = uncertain ? -1f : minSq < float.MaxValue ? MathF.Sqrt(minSq) : -1f;
        }
        catch (Exception ex)
        {
            nearby.Clear();
            Available = false;
            Faulted = true;
            Detected = true;
            NearestDistance = -1f;
            if (!warned)
            {
                warned = true;
                log.Warning(ex, "扫描北兔 Y 轴偏移附近的玩家失败，将保守地保持地面 0 米。");
            }
        }
    }

    private static unsafe ulong ReadContentId(IPlayerCharacter player)
    {
        try
        {
            var address = player.Address;
            return address == IntPtr.Zero ? 0 : ((Character*)address)->ContentId;
        }
        catch
        {
            return 0;
        }
    }

    private static void ReadHomeWorld(IPlayerCharacter player, out uint homeWorldId, out string homeWorldName)
    {
        homeWorldId = 0;
        homeWorldName = string.Empty;
        try
        {
            var homeWorld = player.HomeWorld;
            if (!homeWorld.IsValid) return;
            homeWorldId = homeWorld.RowId;
            homeWorldName = homeWorld.Value.Name.ToString() ?? string.Empty;
        }
        catch
        {
            // Excel data or the character can be unavailable during transitions.
        }
    }

    public bool IsWhitelisted(NearbyPlayerSnapshot player) =>
        YAxisNearbyRules.IsWhitelisted(config.YAxisNearbyWhitelist, player.ContentId, player.Name, player.HomeWorldId);

    public bool AddToWhitelist(NearbyPlayerSnapshot player)
    {
        if (string.IsNullOrEmpty(player.Name)) return false;
        var list = config.YAxisNearbyWhitelist ??= new();
        foreach (var existing in list)
        {
            if (existing == null || !existing.Matches(player.ContentId, player.Name, player.HomeWorldId)) continue;
            if (existing.ContentId == 0 && player.ContentId != 0) existing.ContentId = player.ContentId;
            return false;
        }
        list.Add(new NearbyWhitelistEntry
        {
            ContentId = player.ContentId,
            Name = player.Name,
            HomeWorldId = player.HomeWorldId,
            HomeWorldName = player.HomeWorldName,
        });
        RecalculateFromSnapshot();
        return true;
    }

    public bool RemoveFromWhitelist(NearbyPlayerSnapshot player)
    {
        var list = config.YAxisNearbyWhitelist;
        if (list == null) return false;
        var entry = list.FirstOrDefault(e => e != null && e.Matches(player.ContentId, player.Name, player.HomeWorldId));
        return entry != null && RemoveWhitelistEntry(entry);
    }

    public bool RemoveWhitelistEntry(NearbyWhitelistEntry entry)
    {
        var removed = config.YAxisNearbyWhitelist?.Remove(entry) == true;
        if (removed) RecalculateFromSnapshot();
        return removed;
    }

    public void ClearWhitelist()
    {
        if (config.YAxisNearbyWhitelist is not { Count: > 0 } list) return;
        list.Clear();
        RecalculateFromSnapshot();
    }

    private void RecalculateFromSnapshot()
    {
        if (!Available) return;
        var others = nearby.Where(player => !IsWhitelisted(player)).ToArray();
        Detected = others.Length > 0;
        NearestDistance = others.Length > 0 ? others.Min(player => player.Distance) : -1f;
    }
}
