using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;

namespace PlateAlbum;

public sealed partial class Plugin
{
    private float zoom = 1;
    private bool showStyle = true;

    private static (int X,int AccentX) Positions(bool flip, bool swap) =>
        flip ^ swap ? (270,879) : (754,145);

    private static Mode DisplayMode(bool withPlate, Mode chosen) =>
        !withPlate && chosen == Mode.PlateOnly ? Mode.Original : chosen;

    private void Controls(Entry e,bool withPlate)
    {
        if (ImGui.RadioButton("原人物",DisplayMode(withPlate,mode) == Mode.Original)) mode = Mode.Original;
        ImGui.SameLine();
        if (ImGui.RadioButton("我的角色 · 对方动作",mode == Mode.Self)) mode = Mode.Self;
        if (withPlate)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton("只看铭牌",mode == Mode.PlateOnly)) mode = Mode.PlateOnly;
        }
        if (mode != Mode.Self) return;
        if (activeSnapshot != null)
            ImGui.TextWrapped("已载入上次试演。换装后如需更新，请打开编辑器重新生成，会替换未保存的调整。");
        else
            ImGui.TextWrapped("首次生成需打开自己的肖像编辑器，会替换未保存的构图和动作。回看已缓存的试演无需打开编辑器。");
        if (trial != null) ImGui.TextDisabled("正在生成，请保持编辑器打开…");
        else if (ImGui.Button(selfPicture == null ? "套用到编辑器并生成" : "重新套用并生成")) StartSelf(e);
        if (activeSnapshot != null)
        {
            ImGui.SameLine();
            if (ImGui.Button("删除试演图")) Forget(e);
        }
        if (selfMessage != "") ImGui.TextWrapped(selfMessage);
        if (selfPicture?.Failed == true) ImGui.TextWrapped("试演图未取得 · " + selfPicture.Problem.Replace("%","%%"));
    }

    private void PreviewWindow(float u)
    {
        if (preview is not { } e) return;
        bool showing = true;
        ImGui.SetNextWindowSize(new(41*u,34*u),ImGuiCond.FirstUseEver);
        var draw = ImGui.Begin("拾影预览###PlateAlbumPreview",ref showing,ImGuiWindowFlags.HorizontalScrollbar);
        try
        {
            if (!draw) return;
            ImGui.TextUnformatted(e.Name);
            var style = e.Design == null ? null : Design(e.Design);
            if (style != null)
            {
                ImGui.Checkbox("显示铭牌",ref showStyle);
                if (showStyle)
                {
                    ImGui.SameLine();
                    ImGui.Checkbox("左右互换（仅预览）",ref swapSides);
                }
            }
            ImGui.SetNextItemWidth(12*u);
            ImGui.SliderFloat("缩放",ref zoom,0.5f,2f);
            var withPlate = style != null && showStyle;
            Controls(e,withPlate);
            var display = DisplayMode(withPlate,mode);
            var scale = (withPlate ? 36 : 17)*u*zoom/(withPlate ? 1280 : 256);
            var origin = ImGui.GetCursorScreenPos();
            var list = ImGui.GetWindowDrawList();
            bool missing = false;
            void Layer(int icon,float x,float y,float w,float h)
            {
                if (icon <= 0) return;
                if (textures.TryGetFromGameIcon(new GameIconLookup((uint)icon),out var shared)
                    && shared.TryGetWrap(out var image,out _))
                    list.AddImage(image.Handle,origin+new Vector2(x,y)*scale,origin+new Vector2(x+w,y+h)*scale);
                else missing = true;
            }
            void PartImage(string title,float x,float y,float w,float h) =>
                Layer(style?.Parts.FirstOrDefault(p=>p.Title==title)?.Image ?? 0,x,y,w,h);
            var layout = Positions(e.Design?.Flip ?? false,swapSides);
            var x = withPlate ? layout.X : 0;
            var y = withPlate ? 150 : 0;
            if (withPlate)
            {
                PartImage("铭牌背衬",0,0,1280,720);
                PartImage("铭牌底色",270,150,740,420);
                PartImage("铭牌花纹",270,150,740,420);
                PartImage("铭牌顶部装饰",160,100,960,128);
                PartImage("铭牌底部装饰",160,492,960,128);
            }
            var picture = display == Mode.Self ? selfPicture?.Image : e.Picture.Image;
            if (display != Mode.PlateOnly)
            {
                if (picture != null)
                    list.AddImage(picture.Handle,origin+new Vector2(x,y)*scale,origin+new Vector2(x+256,y+420)*scale);
                else Layer(data.GetSheet<BannerBg>().GetRowOrDefault(e.Pose.BannerBg)?.Image ?? 0,x,y,256,420);
                if (e.Frame is ushort frame) Layer(data.GetSheet<BannerFrame>().GetRowOrDefault(frame)?.Image ?? 0,x,y,256,420);
                if (e.Accent is ushort accent) Layer(data.GetSheet<BannerDecoration>().GetRowOrDefault(accent)?.Image ?? 0,x,y,256,420);
                if (withPlate) PartImage("肖像外框",x-92,0,440,720);
            }
            if (withPlate)
            {
                PartImage("铭牌外框",160,100,960,520);
                PartImage("铭牌装饰物",layout.AccentX,415,256,256);
            }
            ImGui.Dummy((withPlate ? new Vector2(1280,720) : new Vector2(256,420))*scale);
            if (display == Mode.Original && picture == null) ImGui.TextWrapped("原人物图像 · " + e.Picture.Problem.Replace("%","%%"));
            if (display == Mode.Self && picture == null) ImGui.TextDisabled("当前仅显示素材，尚无自己的角色画面。");
            if (missing) ImGui.TextDisabled("部分素材正在加载或不可用");
            if (withPlate) ImGui.TextWrapped("样式示意不含个人资料文字，图层位置与游戏可能有差异。");
            if (style != null) { ApplyControl(e); Compare(style); }
        }
        finally
        {
            ImGui.End();
            if (!showing) preview = null;
        }
    }
}
