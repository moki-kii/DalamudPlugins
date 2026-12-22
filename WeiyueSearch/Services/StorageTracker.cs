using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using WeiyueSearch.Core;
using CabinetRow = Lumina.Excel.Sheets.Cabinet;

namespace WeiyueSearch.Services;

internal sealed class StorageTracker(PluginServices services) : IDisposable
{
    private static readonly InventoryType[] Backpack = [InventoryType.Inventory1, InventoryType.Inventory2,
        InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly InventoryType[] Armoury = [InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand,
        InventoryType.ArmoryHead, InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs,
        InventoryType.ArmoryFeets, InventoryType.ArmoryEar, InventoryType.ArmoryNeck, InventoryType.ArmoryWrist,
        InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal];
    private static readonly InventoryType[] Equipped = [InventoryType.EquippedItems];
    private static readonly InventoryType[] Crystals = [InventoryType.Crystals];
    public List<StorageSnapshot> Live { get; } = new(4);

    private static readonly InventoryType[] SaddlePages = [InventoryType.SaddleBag1, InventoryType.SaddleBag2];
    private static readonly InventoryType[] PremiumPages = [InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];
    private static readonly InventoryType[] RetainerPages = [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3,
        InventoryType.RetainerPage4, InventoryType.RetainerPage5, InventoryType.RetainerPage6,
        InventoryType.RetainerPage7];
    private (uint Row, uint Item)[]? cabinetRows;
    private Dictionary<uint, uint[]>? outfits;
    private ulong character, active;
    private long nextPoll, nextSave, nextDresser, nextCabinet;
    private bool dirty;
    private Task? writer;
    private string? file;
    public StorageCache Cache { get; private set; } = new();
    public string? Error { get; private set; }
    private ulong Current => services.ClientState.IsLoggedIn && services.PlayerState.IsLoaded
        ? services.PlayerState.ContentId : 0;
    public bool Ready => character != 0 && character == Current && file != null;

    public void Tick()
    {
        var now = Environment.TickCount64;
        if (now < nextPoll) return;
        nextPoll = now + 300;
        try
        {
            var id = Current;
            if (id != character)
            {
                Flush();
                Live.Clear();
                Cache = new();
                active = character = 0;
                file = null;
                dirty = false;
                nextSave = nextDresser = nextCabinet = 0;
                Error = null;
                if (id == 0) return;
                var path = StorageCache.FileFor(services.PluginInterface.GetPluginConfigDirectory(), id);
                try { Cache = StorageCache.Load(path); }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
                {
                    File.Move(path, path + "." + Guid.NewGuid().ToString("N") + ".bad");
                    services.Log.Warning(ex, "Invalid storage cache archived.");
                }
                file = path;
                character = id;
            }
            if (id == 0) return;
            if (writer is { IsCompleted: true }) FinishWrite();
            var seen = DateTimeOffset.UtcNow;
            ReadBags(seen);
            ReadWardrobe(seen, now);
            if (dirty && writer == null && now >= nextSave && Current == character)
            {
                var copy = Cache.Copy();
                var destination = file!;
                writer = Task.Run(() => copy.Save(destination));
                dirty = false;
                nextSave = now + 1200;
            }
            if (writer == null && !dirty) Error = null;
        }
        catch (Exception ex)
        {
            Error = "本地库存同步失败，稍后重试";
            services.Log.Warning(ex, "Storage sync failed.");
            nextPoll = now + 5000;
        }
    }

    private void FinishWrite()
    {
        var task = writer;
        writer = null;
        try { task?.GetAwaiter().GetResult(); }
        catch { dirty = true; throw; }
    }

    private void Flush()
    {
        try { FinishWrite(); }
        catch (Exception ex) { services.Log.Warning(ex, "Retrying storage save."); }
        if (dirty && file != null) Cache.Save(file);
    }

    public void Dispose()
    {
        try { Flush(); }
        catch (Exception ex) { services.Log.Warning(ex, "Could not save storage cache."); }
    }

    private unsafe bool Visible(string name)
    {
        var addon = services.GameGui.GetAddonByName<AtkUnitBase>(name, 1);
        return addon != null && addon->IsReady && addon->IsVisible;
    }

    private static unsafe Dictionary<uint, int>? Pages(InventoryManager* inventory, InventoryType[] types, int slots = 0)
    {
        Dictionary<uint, int> result = new();
        foreach (var type in types)
        {
            var page = inventory->GetInventoryContainer(type);
            if (page == null || !page->IsLoaded || page->Type != type || page->Items == null ||
                page->Size <= 0 || page->Size > 200 || (slots > 0 && page->Size > slots)) return null;
            for (var i = 0; i < page->Size; i++)
            {
                var item = page->Items + i;
                if (item->IsSymbolic)
                {
                    if (slots > 0) return null;
                    continue;
                }
                if (item->ItemId == 0 || item->Quantity <= 0) continue;
                StorageCache.Add(result, item->ItemId, item->Quantity, item->IsHighQuality(), item->IsCollectable());
            }
            if (slots == 0) continue;
            slots -= (int)page->Size;
            if (slots == 0) return result;
        }
        return slots == 0 ? result : null;
    }

    private void AddLive(string label, Dictionary<uint, int>? items, DateTimeOffset seen)
    {
        if (items != null) Live.Add(new(label, seen, items, QualityKnown: true));
    }

    private unsafe void ReadBags(DateTimeOffset seen)
    {
        var inventory = InventoryManager.Instance();
        Live.Clear();
        if (inventory != null)
        {
            AddLive("随身背包", Pages(inventory, Backpack, 140), seen);
            AddLive("身上装备", Pages(inventory, Equipped), seen);
            AddLive("兵装库", Pages(inventory, Armoury), seen);
            AddLive("水晶栏", Pages(inventory, Crystals), seen);
        }
        var saddle = inventory != null && Visible("InventoryBuddy");
        dirty |= Cache.Observe(StorageCache.Saddle, StorageCache.Saddle,
            saddle ? Pages(inventory, SaddlePages, 70) : null, seen);
        dirty |= Cache.Observe(StorageCache.Premium, StorageCache.Premium,
            saddle ? Pages(inventory, PremiumPages, 70) : null, seen);

        var open = inventory != null && (Visible("InventoryRetainer") || Visible("InventoryRetainerLarge"));
        var manager = open ? RetainerManager.Instance() : null;
        var retainer = manager != null && manager->IsReady ? manager->GetActiveRetainer() : null;
        var id = retainer == null ? 0UL : retainer->RetainerId;
        if (active != id)
        {
            if (active != 0) Cache.Close(StorageCache.Retainer(active));
            active = id;
            return;
        }
        if (id == 0) return;
        var key = StorageCache.Retainer(id);
        var items = Pages(inventory, RetainerPages, 175);
        var current = manager->GetActiveRetainer();
        if (current == null || current->RetainerId != id || string.IsNullOrWhiteSpace(current->NameString))
        {
            Cache.Close(key);
            return;
        }
        dirty |= Cache.Observe(key, "雇员 · " + current->NameString, items, seen);
    }

    private unsafe void ReadWardrobe(DateTimeOffset seen, long now)
    {
        var manager = MirageManager.Instance();
        if (manager == null || !manager->PrismBoxLoaded)
        {
            Cache.Close(StorageCache.Dresser);
            nextDresser = 0;
        }
        else if (now >= nextDresser || Visible("MiragePrismPrismBox"))
        {
            outfits ??= services.Data.GetExcelSheet<MirageStoreSetItem>().Where(r => r.RowId != 0)
                .ToDictionary(r => r.RowId, r => new uint[] { r.MainHand.RowId, r.OffHand.RowId,
                    r.Head.RowId, r.Body.RowId, r.Hands.RowId, r.Legs.RowId, r.Feet.RowId,
                    r.Earrings.RowId, r.Necklace.RowId, r.Bracelets.RowId, r.Ring.RowId });
            Dictionary<uint, int> dresser = new();
            var ids = manager->PrismBoxItemIds;
            for (var i = 0; i < ids.Length; i++)
            {
                var id = ids[i] % 1_000_000;
                if (id == 0) continue;
                StorageCache.Add(dresser, id, 1);
                if (!outfits.TryGetValue(id, out var set)) continue;
                for (var slot = 0; slot < set.Length; slot++)
                    if (set[slot] != 0 && manager->IsSetSlotUnlocked((uint)i, slot))
                        dresser.TryAdd(set[slot], 1);
            }
            dirty |= Cache.Observe(StorageCache.Dresser, StorageCache.Dresser, dresser, seen);
            nextDresser = Cache.NeedsConfirmation(StorageCache.Dresser) ? 0 : now + 3000;
        }

        var state = UIState.Instance();
        if (state == null || !state->Cabinet.IsCabinetLoaded())
        {
            Cache.Close(StorageCache.Cabinet);
            nextCabinet = 0;
        }
        else if (now >= nextCabinet || Visible("Cabinet") || Visible("CabinetWithdraw"))
        {
            cabinetRows ??= services.Data.GetExcelSheet<CabinetRow>().Where(r => r.Item.RowId != 0)
                .Select(r => (r.RowId, r.Item.RowId)).ToArray();
            Dictionary<uint, int> cabinet = new();
            foreach (var (row, item) in cabinetRows)
                if (state->Cabinet.IsItemInCabinet(row)) cabinet.TryAdd(item, 1);
            dirty |= Cache.Observe(StorageCache.Cabinet, StorageCache.Cabinet, cabinet, seen);
            nextCabinet = Cache.NeedsConfirmation(StorageCache.Cabinet) ? 0 : now + 3000;
        }
    }
}
