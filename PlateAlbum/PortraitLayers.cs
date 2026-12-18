using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using Lumina.Excel.Sheets;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    // Only a unique image id in the relevant sheet identifies an editor option.
    internal static ushort? Unique(IEnumerable<(uint Row,int Image)> rows, uint icon)
    {
        if (icon == 0) return null;
        ushort? match = null;
        foreach (var (row,image) in rows)
        {
            if (image != icon) continue;
            if (match != null || row is 0 or > ushort.MaxValue) return null;
            match = (ushort)row;
        }
        return match;
    }

    private static AtkTexture* TextureOf(AtkImageNode* node)
    {
        if (node == null || node->PartsList == null ||
            node->PartsList->Parts == null || node->PartId >= node->PartsList->PartCount) return null;
        var asset = node->PartsList->Parts[node->PartId].UldAsset;
        return asset == null ? null : &asset->AtkTexture;
    }

    private static ushort? ReadLayer(AtkImageNode* image, IEnumerable<(uint Row,int Image)> rows)
    {
        if (image == null) return null;
        // Only inspect layers on a uniquely matched, visible portrait.
        // Both CN editor lists use row 1 for 无. A visible but unloaded texture is unknown.
        if ((image->AtkResNode.NodeFlags & NodeFlags.Visible) == 0) return 1;
        var t = TextureOf(image);
        return t != null && t->TextureType == TextureType.Resource && t->Resource != null
            ? Unique(rows,t->Resource->IconId) : null;
    }

    private static void FindPortrait(AtkUldManager* manager, Texture* target, int depth,
        ref int budget, ref nint match)
    {
        if (manager->NodeList == null || manager->NodeListCount > 4096 || depth > 6) return;
        for (var i=0; i<manager->NodeListCount; i++)
        {
            if (--budget < 0 || match == -1) return;
            var node = manager->NodeList[i];
            if (node == null || (int)node->Type < 1000 || !node->IsVisible()) continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null) continue;
            if (component->GetComponentType() != ComponentType.Portrait)
            {
                FindPortrait(&component->UldManager,target,depth+1,ref budget,ref match);
                continue;
            }
            var portrait = (AtkComponentPortrait*)component;
            if (portrait->CharacterImageNode == null || !portrait->CharacterImageNode->IsVisible()) continue;
            var t = TextureOf(portrait->CharacterImageNode);
            if (t == null || t->TextureType != TextureType.KernelTexture || t->KernelTexture != target) continue;
            match = match == 0 || match == (nint)portrait ? (nint)portrait : -1;
        }
    }

    private (ushort? Frame,ushort? Accent) ReadLayers(uint addonId, Texture* target)
    {
        if (target == null || addonId is 0 or > ushort.MaxValue) return default;
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return default;
        var addon = stage->RaptureAtkUnitManager->GetAddonById((ushort)addonId);
        if (addon == null || !addon->IsVisible) return default;
        int budget = 8192;
        nint found = 0;
        FindPortrait(&addon->UldManager,target,0,ref budget,ref found);
        if (found is 0 or -1 || budget < 0) return default;
        var portrait = (AtkComponentPortrait*)found;
        return (ReadLayer(portrait->FrameImageNode,data.GetSheet<BannerFrame>().Select(x=>(x.RowId,x.Image))),
                ReadLayer(portrait->AccentImageNode,data.GetSheet<BannerDecoration>().Select(x=>(x.RowId,x.Image))));
    }
}
