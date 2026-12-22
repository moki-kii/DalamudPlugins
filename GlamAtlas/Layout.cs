using System.Numerics;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace GlamAtlas;
public sealed partial class Plugin
{
    readonly ITextureProvider textures;
    static readonly Vector4 Danger=new(.72f,.19f,.22f,1);
    Look? removing;
    bool resetScroll;
    readonly Dictionary<string,(Task<IDalamudTextureWrap> Image,long Used)> remote=new();
    IDalamudTextureWrap? Cover(string? file)
    {
        if(file==null)return null;
        if(Web.Local(file))
        {
            var texture=textures.GetFromFileAbsolute(Path.Combine(Web.Cache,file));
            return texture.TryGetWrap(out var image,out _)?image:null;
        }
        if(!Web.Image(file))return null;
        if(!remote.TryGetValue(file,out var entry))
        {
            if(remote.Values.Count(v=>!v.Image.IsCompleted)>=2)return null;
            if(remote.Count>=16)
            {
                var stale=remote.MinBy(v=>v.Value.Used);
                remote.Remove(stale.Key);
                _=Free(stale.Value.Image);
            }
            entry=(reader.Picture(file),0);
        }
        remote[file]=(entry.Image,Environment.TickCount64);
        return entry.Image.IsCompletedSuccessfully?entry.Image.Result:null;
    }
    void ClearCovers()
    {
        foreach(var entry in remote.Values)_=Free(entry.Image);
        remote.Clear();
    }
    void Row(Look look,int i,float u)
    {
        float h=u*4.6f,w=u*3.55f;
        var origin=ImGui.GetCursorScreenPos();
        if(ImGui.Selectable($"##row{i}",selected==look,0,new(0,h)))
        {
            if(selected!=look)Select(look);
            showDetail=true;
            resetScroll=true;
        }
        if(!ImGui.IsItemVisible())return;
        if(ImGui.IsItemHovered()) ImGui.SetTooltip(look.Title.Replace("%","%%"));
        var draw=ImGui.GetWindowDrawList();
        var size=new Vector2(w,h);
        draw.AddRectFilled(origin,origin+size,0xff312922,4);
        var file=look.Images.FirstOrDefault();
        if(Cover(file) is {} wrap)
        {
            var scale=Math.Max(w/wrap.Width,h/wrap.Height);
            var uv=(Vector2.One-size/(wrap.Size*scale))*.5f;
            draw.AddImage(wrap.Handle,origin,origin+size,uv,Vector2.One-uv);
        }
        else if(selected==look && picture?.IsCompletedSuccessfully==true)
        {
            var pic=picture.Result;
            var scale=Math.Min(w/pic.Width,h/pic.Height);
            var corner=origin+(size-pic.Size*scale)*.5f;
            draw.AddImage(pic.Handle,corner,corner+pic.Size*scale);
        }
        else draw.AddText(origin+new Vector2(.25f,1.75f)*u,0xffbbaaa0,file==null?"暂无图":"预览");
        float left=w+.65f*u;
        var label=origin+new Vector2(left,.4f*u);
        draw.PushClipRect(origin,origin+new Vector2(ImGui.GetContentRegionAvail().X,h),true);
        draw.AddText(label,selected==look?0xffcde58a:0xfffafafa,look.Title);
        draw.AddText(label+new Vector2(0,1.36f*u),0xffc9bdb5,$"{Web.Sites[look.Site]}  ·  {look.Items.Length} 件");
        draw.AddText(label+new Vector2(0,2.67f*u),0xffc9bdb5,$"{(look.Race==0?"未知种族":Catalog.Races[look.Race])}  ·  {(look.Sex==0?"未标注":Catalog.Sexes[look.Sex])}");
        draw.PopClipRect();
    }
    bool RemoveBar(Look x,float u)
    {
        ImGui.PushStyleColor(ImGuiCol.Button,Danger);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered,new Vector4(.91f,.28f,.27f,1));
        var click=ImGui.Button("移除套装",new(6.4f*u,0));
        ImGui.PopStyleColor(2);
        if(click){removing=x;ImGui.OpenPopup("确认移除套装");}
        bool removed=false;
        if(ImGui.BeginPopup("确认移除套装"))
        {
            try
            {
                ImGui.TextUnformatted("从本地收藏移除这套搭配？");
                ImGui.TextUnformatted(removing?.Title??"");
                if(ImGui.Button("确认移除")&&removing!=null)
                {
                    looks.Remove(removing);
                    if(selected==removing){Select(null);showDetail=false;}
                    removing=null;
                    removed=true;
                    ImGui.CloseCurrentPopup();
                    Save();
                }
                ImGui.SameLine();
                if(ImGui.Button("取消"))ImGui.CloseCurrentPopup();
            }
            finally{ImGui.EndPopup();}
        }
        ImGui.SameLine();
        ImGui.TextColored(Mint,x.Title.Replace("%","%%"));
        if(ImGui.IsItemHovered())ImGui.SetTooltip(x.Title.Replace("%","%%"));
        return removed;
    }
    void Owned(uint id,float u)
    {
        var found=wardrobe.Location(id,bag);
        var pos=ImGui.GetCursorScreenPos()+new Vector2(0,(ImGui.GetFrameHeight()-u)*.5f);
        var draw=ImGui.GetWindowDrawList();
        var width=Math.Max(1.6f,u*.13f);
        if(!client.IsLoggedIn||character==0||character!=player.ContentId)draw.AddText(pos,0xffbbbbbb,"?");
        else if(found!=null)
        {
            draw.AddLine(pos+new Vector2(.10f,.52f)*u,pos+new Vector2(.39f,.80f)*u,0xff70de68,width);
            draw.AddLine(pos+new Vector2(.39f,.80f)*u,pos+new Vector2(.91f,.18f)*u,0xff70de68,width);
        }
        else
        {
            draw.AddLine(pos+new Vector2(.2f,.2f)*u,pos+new Vector2(.8f,.8f)*u,0xff6464ff,width);
            draw.AddLine(pos+new Vector2(.8f,.2f)*u,pos+new Vector2(.2f,.8f)*u,0xff6464ff,width);
        }
        ImGui.Dummy(new(u,ImGui.GetFrameHeight()));
        if(ImGui.IsItemHovered())ImGui.SetTooltip(!client.IsLoggedIn?"未登录":found?.Replace("%","%%")??"随身和已记录的库存中未查到。未同步的雇员和鞍囊仍可能持有。");
    }
    void StorageInfo()
    {
        static string State(DateTimeOffset? time,bool live)=>live?"已同步":time?.ToLocalTime().ToString("MM/dd HH:mm")??"未同步";
        ImGui.TextDisabled(!client.IsLoggedIn?"登录后可核对持有情况":storageError!=""?storageError:
            $"投影台 {State(wardrobe.DresserTime,dresserLive)}    收藏柜 {State(wardrobe.CabinetTime,cabinetLive)}");
        if(!client.IsLoggedIn)return;
        if(ImGui.IsItemHovered())ImGui.SetTooltip("分别打开投影台和收藏柜并等待加载，时间为上次记录。");
        static void Hint(string text)
        {
            var right=ImGui.GetCursorScreenPos().X+ImGui.GetContentRegionAvail().X;
            if(right-ImGui.GetItemRectMax().X>ImGui.CalcTextSize(text).X+ImGui.GetFontSize())
                ImGui.SameLine();
            ImGui.TextColored(Mint,text);
        }
        Hint("各处打开一次即可同步");
        ImGui.TextDisabled($"鞍囊 {State(wardrobe.Saddle?.Time,saddleLive)}    扩容 {State(wardrobe.Premium?.Time,premiumLive)}");
        SameLineIfFits(7*ImGui.GetFontSize());
        if(ImGui.SmallButton($"雇员记录 · {wardrobe.Retainers.Count}"))ImGui.OpenPopup("雇员库存记录");
        Hint("雇员需逐个打开物品栏");
        if(ImGui.BeginPopup("雇员库存记录"))
        {
            try
            {
                ImGui.TextUnformatted("逐位打开雇员物品栏，等待下方出现记录。");
                ImGui.TextDisabled("未打开过的雇员和市场出售中的物品不参与判断。");
                ImGui.Separator();
                foreach(var (id,entry) in wardrobe.Retainers.OrderBy(e=>e.Value.Name))
                {
                    ImGui.TextUnformatted($"{entry.Name}    {State(entry.Inventory?.Time,id==syncedId)}");
                    if(entry.Equipment!=null)
                        ImGui.TextDisabled($"  穿戴记录 {State(entry.Equipment.Time,false)}");
                }
            }
            finally{ImGui.EndPopup();}
        }
    }
}
