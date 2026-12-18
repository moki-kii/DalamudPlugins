using Dalamud.Bindings.ImGui;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;

namespace PlateAlbum;

public sealed partial class Plugin
{
    private readonly IGameInventory inventory;
    private static readonly GameInventoryType[] Containers = Enum.GetValues<GameInventoryType>()
        .Where(t => t is GameInventoryType.Inventory1 or GameInventoryType.Inventory2
            or GameInventoryType.Inventory3 or GameInventoryType.Inventory4 or GameInventoryType.EquippedItems
            || (t.ToString().StartsWith("Armory", StringComparison.Ordinal)
                && t is not GameInventoryType.ArmoryWaist and not GameInventoryType.ArmorySoulCrystal)).ToArray();
    private readonly HashSet<uint> carried = [];
    private readonly HashSet<uint> glamour = [];
    private long refreshAt;

    private void CheckGear(Entry e)
    {
        ImGui.Separator();
        ImGui.TextUnformatted("随身核对  ·  点击装备名复制");
        ImGui.TextWrapped("只查背包、兵装库和穿戴装备。未查到仍可能存放在投影台、雇员或其他仓库。");
        if (!client.IsLoggedIn) return;
        if (Environment.TickCount64 >= refreshAt)
        {
            carried.Clear();
            glamour.Clear();
            foreach (var type in Containers)
            {
                foreach (var slot in inventory.GetInventoryItems(type))
                {
                    if (slot.ItemId == 0) continue;
                    carried.Add(slot.ItemId);
                    if (slot.GlamourId != 0) glamour.Add(slot.GlamourId);
                }
            }
            refreshAt = Environment.TickCount64 + 1000;
        }
        for (int i=0; i<e.Items.Length; i++)
        {
            var (id,name) = e.Items[i];
            ImGui.TextUnformatted(carried.Contains(id) ? "随身持有" : glamour.Contains(id) ? "已有投影" : "未查到　");
            ImGui.SameLine();
            var icon = data.GetSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(id)?.Icon ?? 0;
            if (icon > 0 && textures.TryGetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon),out var shared)
                && shared.TryGetWrap(out var picture, out _))
            {
                ImGui.Image(picture.Handle,new(ImGui.GetFrameHeight()));
                ImGui.SameLine();
            }
            if (ImGui.SmallButton($"{name}##{i}")) ImGui.SetClipboardText(name);
        }
    }
}
