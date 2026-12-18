using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace PlateAlbum;

public sealed partial class Plugin
{
    private static string Label(uint id, Func<string> name)
    {
        try
        {
            var text = name();
            if (!string.IsNullOrWhiteSpace(text)) return $"{text}  #{id}";
        }
        catch (Exception) { /* Keep the numeric id when the local sheet lacks a row. */ }
        return $"未解析 #{id}";
    }

    private string ExpressionName(byte id)
    {
        if (id == 0) return "未单独指定  #0";
        return Label(id, () => data.GetSheet<BannerFacial>().GetRow(id).Emote.Value.Name.ExtractText());
    }

    private string Motion(uint id)
    {
        var row = data.GetSheet<BannerTimeline>().GetRow(id);
        var text = row.Name.ExtractText();
        if (text.Length > 0) return text;
        var other = row.AdditionalData.RowId;
        if (row.AdditionalData.RowType == typeof(Emote))
            return data.GetSheet<Emote>().GetRow(other).Name.ExtractText();
        if (row.AdditionalData.RowType == typeof(Lumina.Excel.Sheets.Action))
            return data.GetSheet<Lumina.Excel.Sheets.Action>().GetRow(other).Name.ExtractText();
        if (row.Type == 10 && row.Icon > 0 && data.GetSheet<Emote>().GetRowOrDefault(other) is { } emote && emote.Icon == row.Icon)
            return emote.Name.ExtractText();
        return "";
    }

    private string Dye(byte id) => id == 0 ? "未染色" :
        Label(id, () => data.GetSheet<Stain>().GetRow(id).Name.ExtractText());

    private Entry Describe(string name, uint world, string source, CharaViewCharacterData gear,
        ExportedPortraitData p, ushort? frame, ushort? accent, Plate? plate)
    {
        var lines = new List<string>();
        var marks = new Dictionary<int,(string Name,uint? Id)>();
        var items = new List<(uint,string)>();
        if (world > 0) name += " · " + Label(world, () => data.GetSheet<World>().GetRow(world).Name.ExtractText());
        if (plate is { } d)
        {
            var style = Design(d);
            if (style.Preset != null) lines.Add($"匹配预设　{style.Preset}（布局另选）");
            foreach (var part in style.Parts)
            {
                if (part.Title != "布局")
                    marks[lines.Count] = (part.Title, part.Name == "未确认" ? null : part.Id);
                lines.Add($"{part.Title}　{part.Name}");
            }
            lines.Add("");
        }
        marks[lines.Count] = ("动作",p.BannerTimeline);
        lines.Add("动作　" + Label(p.BannerTimeline, () => Motion(p.BannerTimeline)));
        marks[lines.Count] = ("表情",p.Expression);
        lines.Add("表情　" + ExpressionName(p.Expression));
        marks[lines.Count] = ("背景",p.BannerBg);
        lines.Add("背景　" + Label(p.BannerBg, () => data.GetSheet<BannerBg>().GetRow(p.BannerBg).Name.ExtractText()));
        marks[lines.Count] = ("相框",frame);
        lines.Add("相框　" + (frame is ushort f ? Label(f, () => data.GetSheet<BannerFrame>().GetRow(f).Name.ExtractText()) : "未读取"));
        marks[lines.Count] = ("贴饰",accent);
        lines.Add("贴饰　" + (accent is ushort a ? Label(a, () => data.GetSheet<BannerDecoration>().GetRow(a).Name.ExtractText()) : "未读取"));
        lines.Add($"动作进度 {p.AnimationProgress:0.000}    缩放 {p.CameraZoom}    旋转 {p.ImageRotation}");
        lines.Add($"相机  {p.CameraPosition.X}, {p.CameraPosition.Y}, {p.CameraPosition.Z}");
        lines.Add($"目标  {p.CameraTarget.X}, {p.CameraTarget.Y}, {p.CameraTarget.Z}");
        lines.Add($"头部  {p.HeadDirection.X}, {p.HeadDirection.Y}    视线  {p.EyeDirection.X}, {p.EyeDirection.Y}");
        lines.Add($"环境光  RGB {p.AmbientLightingColorRed}/{p.AmbientLightingColorGreen}/{p.AmbientLightingColorBlue}    亮度 {p.AmbientLightingBrightness}");
        lines.Add($"方向光  RGB {p.DirectionalLightingColorRed}/{p.DirectionalLightingColorGreen}/{p.DirectionalLightingColorBlue}    亮度 {p.DirectionalLightingBrightness}");
        lines.Add($"水平 {p.DirectionalLightingHorizontalAngle}    垂直 {p.DirectionalLightingVerticalAngle}");
        lines.Add("");
        lines.Add("装备外观 · " + Label(gear.ClassJobId, () => data.GetSheet<ClassJob>().GetRow(gear.ClassJobId).Name.ExtractText()));
        lines.Add($"头部{(gear.HeadgearHidden ? "隐藏" : "显示")}    武器{(gear.WeaponHidden ? "隐藏" : "显示")}    面罩{(gear.VisorClosed ? "关闭" : "打开")}");
        for (int i=0; i<gear.ItemIds.Length; i++)
        {
            var id = gear.ItemIds[i];
            if (id == 0) continue;
            var item = Label(id, () => data.GetSheet<Item>().GetRow(id).Name.ExtractText());
            items.Add((id,item.Split("  #")[0]));
            var first = gear.ItemStain0Ids[i];
            var second = gear.ItemStain1Ids[i];
            lines.Add(item + (first != 0 || second != 0 ? $"    {Dye(first)} / {Dye(second)}" : ""));
        }
        if (items.Count == 0) lines.Add("未读取到装备");
        foreach (var id in gear.GlassesIds)
            if (id != 0) lines.Add("面部配饰　" + Label(id, () => data.GetSheet<Glasses>().GetRow(id).Name.ExtractText()));
        return new(name, source, p, frame, accent, plate, string.Join("\n",lines), items.ToArray())
        {
            Rows = lines.Select((text,i)=> marks.TryGetValue(i,out var mark)
                ? (text,(string?)mark.Name,mark.Id) : (text,null,(uint?)null)).ToArray()
        };
    }
}
