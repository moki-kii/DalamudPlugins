using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using System.Numerics;
using Dalamud.Game.Network.Structures;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MarketOwner;

public sealed unsafe class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface plugin;
    private readonly IMarketBoard market;
    private readonly IGameGui gui;
    private readonly IObjectTable objects;
    private readonly IPlayerState state;
    private readonly ICommandManager commands;
    private readonly IPluginLog log;
    private bool pinned, hidden, failed;
    private int matches, batches;
    private readonly record struct Offer(ListingKey Key, string Name, ulong Owner, bool HasField);
    private readonly ListingKey[] native = new ListingKey[100];
    private readonly ListingKey[] keys = new ListingKey[100];
    private readonly int[] pairs = new int[100];
    private Offer[] rows = [];
    private int nativeCount, paired, nativeIds;
    private bool waiting, readable;
    private readonly List<Offer> latest = new();
    private object? request;
    private readonly Dictionary<string, string> originals = new();
    private readonly Dictionary<ulong, long> attempts = new();
    private ulong hover;
    private long since, nextRequest;

    public Plugin(IDalamudPluginInterface plugin, IMarketBoard market, IGameGui gui, IObjectTable objects,
        ICommandManager commands, IPluginLog log, IPlayerState state)
    {
        this.plugin = plugin;
        this.market = market;
        this.gui = gui;
        this.objects = objects;
        this.commands = commands;
        this.log = log;
        this.state = state;
        commands.AddHandler("/mowner", new CommandInfo((_, _) =>
        {
            pinned = !pinned;
            hidden = !pinned;
        }) { HelpMessage = "打开或关闭市场雇员署名状态窗口" });
        market.OfferingsReceived += Receive;
        plugin.UiBuilder.Draw += Draw;
    }

    private void Receive(IMarketBoardCurrentOfferings batch)
    {
        lock (latest)
        {
            batches++;
            if (!Equals(request, batch.RequestId) || latest.Count >= 100)
                latest.Clear();
            request = batch.RequestId;

            foreach (var item in batch.ItemListings)
            {
                var owner = item is MarketBoardCurrentOfferings.MarketBoardItemListing listing ? listing.RetainerOwnerId : 0;
                latest.Add(new(new(item.ListingId, item.RetainerId, item.ItemId, item.PricePerUnit,
                    item.ItemQuantity, item.IsHq), item.RetainerName, owner,
                    item is MarketBoardCurrentOfferings.MarketBoardItemListing));
            }
            latest.RemoveRange(0, Math.Max(0, latest.Count - 100));
            snapshot = latest.ToArray();
        }
    }

    private Offer[] snapshot = [];

    private void PairListings(InfoProxyItemSearch* search)
    {
        lock (latest) rows = snapshot;
        Array.Fill(pairs, -1);
        paired = nativeCount = nativeIds = 0;
        readable = search != null;
        waiting = readable && search->WaitingForListings;
        if (!readable || waiting) return;
        // Count the game's IDs even when no quote or UI label can be matched.
        var entries = search->Listings;
        while (nativeCount < search->ListingCount && nativeCount < entries.Length && nativeCount < native.Length)
        {
            ref var e = ref entries[nativeCount];
            if (ListingKey.Usable(e.ContentId)) nativeIds++;
            native[nativeCount++] = new(e.ListingId, e.RetainerId, e.ItemId, e.UnitPrice, e.Quantity, e.IsHqItem);
        }
        for (int r = 0; r < rows.Length; r++) keys[r] = rows[r].Key;
        for (int r = 0; r < rows.Length; r++)
        {
            int n = keys[r].FindUnique(native.AsSpan(0, nativeCount));
            if (n < 0 || native[n].FindUnique(keys.AsSpan(0, rows.Length)) != r) continue;
            pairs[r] = n;
            paired++;
        }
    }

    private void Draw()
    {
        var window = gui.GetAddonByName<AtkUnitBase>("ItemSearchResult", 1);
        var open = window != null && window->IsVisible;
        if (!open) hidden = false;
        matches = 0;
        var search = objects.LocalPlayer != null && !failed && (open || pinned) ? InfoProxyItemSearch.Instance() : null;
        PairListings(search);
        if (!failed)
        {
            try { Update(false); }
            catch (Exception ex)
            {
                failed = true;
                log.Error(ex, "市场原生列表读取失败");
            }
        }
        if (!pinned && (!open || hidden)) return;
        var vp = ImGui.GetMainViewport();
        var em = ImGui.GetFontSize();
        ImGui.SetNextWindowPos(vp.WorkPos + new Vector2(vp.WorkSize.X - em, 5 * em),
            ImGuiCond.FirstUseEver, new Vector2(1, 0));
        ImGui.SetNextWindowSize(new Vector2(24 * em, 16 * em), ImGuiCond.FirstUseEver);
        var show = true;
        var expanded = ImGui.Begin("市场雇员署名 0.5###MarketOwner", ref show);
        try
        {
            if (!show) { pinned = false; hidden = true; return; }
            if (!expanded) return;
            if (failed) ImGui.TextUnformatted("原生列表读取失败，请查看卫月日志。");
            if (!open) ImGui.TextWrapped($"插件已启用，已收到 {batches} 批报价。未检测到商品报价窗口。");
            var player = objects.LocalPlayer;
            var cache = player == null || failed ? null : NameCache.Instance();
            var world = open ? player?.CurrentWorld.Value.Name.ExtractText() ?? "" : "";
            var nonzero = rows.Count(r => ListingKey.Usable(r.Owner));
            var counts = !readable ? "未读取" : waiting ? "刷新中" : $"{nativeIds}/{nativeCount}";
            ImGui.TextWrapped($"可用 ID 数量   报价雇主 {nonzero}/{rows.Length}   游戏角色 {counts}");
            ImGui.TextWrapped($"挂单配对 {paired} · 界面匹配 {matches} · 姓名缓存{(cache == null ? "不可用" : "可用")}");
            if (nativeCount > 0 && rows.Length > 0 && nativeIds == 0 && nonzero == 0)
                ImGui.TextWrapped("两处都没有可用的角色 ID，无法查询角色名。");
            else if (nativeIds > 0 && paired == 0)
                ImGui.TextWrapped("游戏列表有角色 ID，但未能唯一对应报价。");
            if (rows.Length == 0)
            {
                ImGui.TextWrapped("尚未收到挂单。请重新搜索有在售商品的物品。");
                return;
            }
            if (state.IsLoaded && ListingKey.Usable(state.ContentId))
            {
                var mine = rows.Count(r => ListingKey.IsSelf(r.Owner, state.ContentId));
                ImGui.TextWrapped($"报价中与当前角色 ID 相同 {mine} 条 · 其他非零 ID {nonzero - mine} 条");
            }
            ImGui.Separator();
            ulong selected = 0;
            for (int r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                var matched = pairs[r] >= 0;
                var nativeId = matched ? search->Listings[pairs[r]].ContentId : 0;
                var conflict = ListingKey.Usable(row.Owner) && ListingKey.Usable(nativeId) && row.Owner != nativeId;
                var id = conflict ? 0 : ListingKey.Usable(row.Owner) ? row.Owner : nativeId;
                var valid = id != 0 && id != ulong.MaxValue && cache != null;
                var name = OwnerLabel(cache, id, world, out var self);
                var status = conflict ? "两处 ID 不一致" :
                    id == ulong.MaxValue ? "ID 无效" :
                    id == 0 && matched ? "游戏列表雇主 ID 为 0" :
                    id == 0 ? (row.HasField ? "报价雇主 ID 为 0" : "报价未提供雇主字段") :
                    self ? $"本人 · {name}" :
                    name != null ? name :
                    cache == null ? "姓名缓存不可用" :
                    attempts.GetValueOrDefault(id) > Environment.TickCount64 ? "暂未返回角色名" : "悬停查询";
                var detail = id == 0 || id == ulong.MaxValue ? "" : $"\n  {(!ListingKey.Usable(row.Owner) ? "列表" : "报价")}雇主 ID  {id}";
                ImGui.TextUnformatted($"{row.Key.Price:N0}  {row.Name}（{status}）{detail}");
                if (valid && name == null && ImGui.IsItemHovered())
                {
                    selected = id;
                    Request(cache, id, ref panelHover, ref panelSince);
                }
            }
            panelHover = selected;
        }
        finally { ImGui.End(); }
    }

    private ulong panelHover;
    private long panelSince;

    private string? OwnerLabel(NameCache* cache, ulong id, string world, out bool self)
    {
        self = state.IsLoaded && ListingKey.IsSelf(id, state.ContentId);
        if (self)
        {
            var home = state.HomeWorld.Value.Name.ExtractText();
            var character = state.CharacterName.ToString();
            return home.Length > 0 ? $"{character}@{home}" : character;
        }
        if (!ListingKey.Usable(id) || cache == null) return null;
        foreach (ref var c in cache->ContentIdCache)
            if (c.ContentId == id)
            {
                var name = c.NameString;
                if (!string.IsNullOrWhiteSpace(name) && !name.Contains('?'))
                    return world.Length > 0 ? $"{name}@{world}" : name;
            }
        return null;
    }

    private void Update(bool restore)
    {
        var addon = gui.GetAddonByName<AddonItemSearchResult>("ItemSearchResult", 1);
        if (addon == null || !addon->IsReady || addon->Results == null || (!restore && !addon->IsVisible))
        {
            hover = 0;
            if (!pinned && (addon == null || !addon->IsVisible)) { attempts.Clear(); panelHover = 0; }
            return;
        }
        var list = addon->Results;
        var search = restore ? null : InfoProxyItemSearch.Instance();
        var cache = restore ? null : NameCache.Instance();
        var world = restore ? "" : objects.LocalPlayer?.CurrentWorld.Value.Name.ExtractText() ?? "";
        var active = search != null && !search->WaitingForListings && world.Length > 0;
        ulong hovered = 0;
        // Renderers can be recycled during scrolling. Check the listing, retainer and
        // rendered name before changing text. Never retain a node pointer across frames.
        var end = Math.Min(list->ListLength, 100);
        for (int i = 0; i < end; ++i)
        {
            var row = list->GetItemRenderer(i);
            if (row == null || row->ListItemIndex != i) continue;
            ulong owner = 0;
            string? retainer = null;
            if (active && i < search->ListingCount && i < search->Listings.Length)
            {
                ref var entry = ref search->Listings[i];
                int r = Array.IndexOf(pairs, i, 0, rows.Length);
                if (r >= 0)
                {
                    var offer = rows[r];
                    retainer = offer.Name;
                    if (!ListingKey.Usable(offer.Owner)) owner = entry.ContentId;
                    else if (!ListingKey.Usable(entry.ContentId) || entry.ContentId == offer.Owner) owner = offer.Owner;
                }
            }
            var uld = &row->UldManager;
            if (uld->NodeList == null) continue;
            for (int j = 0; j < uld->NodeListCount; ++j)
            {
                var node = uld->NodeList[j];
                if (node == null || node->Type != NodeType.Text) continue;
                var label = (AtkTextNode*)node;
                var text = label->NodeText.ToString();
                var plain = originals.GetValueOrDefault(text, text);
                var desired = plain;
                if (plain == retainer && plain.Length > 0) matches++;
                if (plain == retainer && plain.Length > 0 && owner == 0 && list->HoveredItemIndex == i)
                    ImGui.SetTooltip("此挂单没有可核对的雇主 ID");
                if (plain == retainer && plain.Length > 0 && owner != 0 && owner != ulong.MaxValue)
                {
                    var name = OwnerLabel(cache, owner, world, out _);
                    if (name != null)
                    {
                        desired = $"{plain}（{name}）";
                        originals[desired] = plain;
                    }
                    if (list->HoveredItemIndex == i)
                    {
                        hovered = owner;
                        if (desired == plain && cache != null)
                        {
                            Request(cache, owner, ref hover, ref since);
                            ImGui.SetTooltip(attempts.ContainsKey(owner) ? "暂未取得角色名" : "停留片刻查询角色名");
                        }
                        else ImGui.SetTooltip(desired);
                    }
                }
                if (desired != text) label->SetText(desired);
            }
        }
        hover = hovered;
    }

    private void Request(NameCache* cache, ulong id, ref ulong previous, ref long started)
    {
        var now = Environment.TickCount64;
        if (id != previous) { started = now; return; }
        if (now - started < 500 || now < nextRequest || cache->IsRequestingName ||
            attempts.GetValueOrDefault(id) > now) return;
        attempts[id] = now + 30000;
        nextRequest = now + 2000;
        cache->GetNameByContentId(id);
    }

    public void Dispose()
    {
        commands.RemoveHandler("/mowner");
        market.OfferingsReceived -= Receive;
        plugin.UiBuilder.Draw -= Draw;
        if (!failed) Update(true);
    }
}
