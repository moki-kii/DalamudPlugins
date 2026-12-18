using Lumina.Excel.Sheets;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private sealed record Part(string Title, uint Id, string Name, int Image);
    private sealed record Style(Part[] Parts, string? Preset, bool Complete)
    {
        public string Guide => (Preset == null ? "" : $"匹配预设　{Preset}（布局另选）\n") +
            string.Join("\n",Parts.Select(p=>$"{p.Title}　{p.Name}"));
    }

    private Style Design(Plate d)
    {
        var parts = new List<Part>();
        var deco = new uint[6];
        bool complete = true;
        foreach (var id in d.Decorations.Where(x=>x!=0))
        {
            var kind = data.GetSheet<CharaCardDecoration>().GetRowOrDefault(id)?.Component ?? 0;
            if (kind is < 1 or > 5 || deco[kind] != 0)
            {
                complete = false;
                parts.Add(new("未分类装饰",id,Label(id,()=>data.GetSheet<CharaCardDecoration>().GetRow(id).Name.ExtractText()),0));
            }
            else deco[kind] = id;
        }
        void Decoration(string name,int kind)
        {
            var id = deco[kind];
            parts.Add(new(name,id,!complete && id == 0 ? "未确认" :
                Label(id,()=>data.GetSheet<CharaCardDecoration>().GetRow(id).Name.ExtractText()),
                data.GetSheet<CharaCardDecoration>().GetRowOrDefault(id)?.Image ?? 0));
        }
        var bases = data.GetSheet<CharaCardBase>();
        var borders = data.GetSheet<CharaCardHeader>();
        parts.Add(new("铭牌底色",d.Base,Label(d.Base,()=>bases.GetRow(d.Base).Name.ExtractText()),bases.GetRowOrDefault(d.Base)?.Image ?? 0));
        Decoration("铭牌花纹",2);
        Decoration("铭牌背衬",1);
        parts.Add(new("铭牌顶部装饰",d.Top,Label(d.Top,()=>borders.GetRow(d.Top).Name.ExtractText()),borders.GetRowOrDefault(d.Top)?.TopImage ?? 0));
        parts.Add(new("铭牌底部装饰",d.Bottom,Label(d.Bottom,()=>borders.GetRow(d.Bottom).Name.ExtractText()),borders.GetRowOrDefault(d.Bottom)?.BottomImage ?? 0));
        Decoration("肖像外框",3);
        Decoration("铭牌外框",4);
        Decoration("铭牌装饰物",5);
        parts.Add(new("布局",d.Flip ? 1u : 0u,d.Flip ? "反转" : "标准",0));
        string? preset = null;
        if (complete)
        {
            foreach (var r in data.GetSheet<CharaCardDesignPreset>())
            {
                if (r.RowId == 0 || r.BasePlate.RowId != d.Base || r.TopBorder.RowId != d.Top ||
                    r.BottomBorder.RowId != d.Bottom || r.Backing.RowId != deco[1] ||
                    r.PatternOverlay.RowId != deco[2] || r.PortraitFrame.RowId != deco[3] ||
                    r.PlateFrame.RowId != deco[4] || r.Accent.RowId != deco[5]) continue;
                var text = r.Name.ExtractText();
                if (text.Length > 0) { preset = text; break; }
            }
        }
        return new(parts.ToArray(),preset,complete);
    }

    private Style? CurrentDesign()
    {
        if (!client.IsLoggedIn || !framework.IsInFrameworkUpdateThread) return null;
        var agent = AgentCharaCard.Instance();
        var c = agent != null && agent->IsAgentActive() ? agent->Data : null;
        if (c == null || !c->CanEdit || c->IsNotCreated) return null;
        var d = c->PlateDesign;
        if (d.NumDecorations > d.Decorations.Length) return null;
        var style = Design(new(d.BasePlate,d.TopBorder,d.BottomBorder,
            d.Decorations[..d.NumDecorations].ToArray(),c->InvertPortraitPlacement));
        return style.Complete ? style : null;
    }

    private void Compare(Style target)
    {
        if (ImGui.Button("复制铭牌样式清单")) ImGui.SetClipboardText(target.Guide);
        ImGui.TextWrapped("在“编辑铭牌样式”中核对以下各项，未套用的项目可手动选择。");
        if (target.Preset != null) ImGui.TextUnformatted($"可先选预设「{target.Preset}」，再核对布局。");
        var own = CurrentDesign();
        if (own == null) ImGui.TextDisabled("打开自己的可编辑铭牌后可核对差异");
        foreach (var part in target.Parts)
        {
            var current = own?.Parts.FirstOrDefault(x=>x.Title == part.Title);
            var prefix = current == null || part.Name == "未确认" ? "" : current.Id == part.Id ? "已相同  " : "需调整  ";
            if (part.Title != "布局") Mark(part.Title,part.Name == "未确认" ? null : part.Id);
            ImGui.TextUnformatted($"{prefix}{part.Title}　{part.Name}");
            if (current != null && ImGui.IsItemHovered()) ImGui.SetTooltip($"当前　{current.Name}");
        }
    }
}
