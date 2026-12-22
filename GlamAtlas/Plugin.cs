using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Game.Inventory;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace GlamAtlas;

public sealed partial class Plugin : IDalamudPlugin
{
    readonly IDalamudPluginInterface pi;
    readonly ICommandManager commands;
    readonly IGameInventory inventory;
    readonly IClientState client;
    readonly ITextureProvider icons;
    readonly IObjectTable objects;
    readonly Reader reader;
    readonly Task<Catalog> index=Task.Run(()=>new Catalog());
    readonly List<Look> looks=[];
    List<Look> matches=[];
    (int,int,int,string)? filter;
    readonly string path;
    readonly HashSet<uint> bag=[];
    static readonly GameInventoryType[] Containers=Enum.GetValues<GameInventoryType>().Where(t=>
        t is GameInventoryType.Inventory1 or GameInventoryType.Inventory2 or GameInventoryType.Inventory3
        or GameInventoryType.Inventory4 or GameInventoryType.EquippedItems || t.ToString().StartsWith("Armory")).ToArray();
    long refresh;
    Task<(List<Look>,string)>? pending;
    Task<IDalamudTextureWrap>? picture;
    Look? selected;
    bool open;
    int site,race,sex,page;
    string query="",status="点击站名后使用网站筛选。打开作品后可直接保存。";
    static readonly Vector4 Mint=new(.47f,.88f,.81f,1);
    public Plugin(IDalamudPluginInterface pi,ICommandManager commands,IGameInventory inventory,IClientState client,ITextureProvider textures,
        IPlayerState player,IFramework framework,IDataManager data,IPluginLog log,IGameGui gui,IObjectTable objects)
    {
        this.pi=pi;
        this.commands=commands;
        this.inventory=inventory;
        this.client=client;
        this.textures=textures;
        this.player=player;
        this.framework=framework;
        this.data=data;
        this.log=log;
        this.gui=gui;
        icons=textures;
        this.objects=objects;
        reader=new(textures);
        path=Path.Combine(pi.GetPluginConfigDirectory(),"looks.json");
        commands.AddHandler("/glamatlas",new CommandInfo(AtlasCommand){ HelpMessage="打开幻化图鉴，/glamatlas off 恢复试穿前外观" });
        framework.Update+=Sync;
        framework.Update+=CheckWear;
        pi.UiBuilder.Draw+=Draw;
        pi.UiBuilder.OpenMainUi+=Open;
    }
    void Open()=>open=true;
    public void Dispose()
    {
        framework.Update-=CheckWear;
        StopWear();
        framework.Update-=Sync;
        pi.UiBuilder.Draw-=Draw;
        pi.UiBuilder.OpenMainUi-=Open;
        commands.RemoveHandler("/glamatlas");
        Release();
        ClearCovers();
        StopBrowser();
        reader.Dispose();
    }
    void Release()
    {
        if(picture!=null) _=Free(picture);
        picture=null;
    }
    static async Task Free(Task<IDalamudTextureWrap> task)
    {
        try { (await task.ConfigureAwait(false)).Dispose(); } catch { }
    }
    void Select(Look? look,int n=0)
    {
        Release();
        selected=look;
        page=n;
        if(look!=null && look.Images.Length>n) picture=reader.Picture(look.Images[n]);
    }
    bool loaded;
    void Save()
    {
        filter=null;
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(looks));
        File.Move(path+".tmp",path,true);
    }
    void Launch(string url)
    {
        if(Web.Site(url) is 1 or 2 or 3 || url.StartsWith("https://ff14.huijiwiki.com/wiki/"))
            Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    }
    void Import(string s)
    {
        s=s.Trim();
        if(s.Length==0 || s.Length>500000) throw new Exception("剪贴板为空或内容太长");
        if(Web.Site(s) is 1 or 2 && !s.Contains('\n'))
        {
            pending=reader.Fetch(index.Result,s,false);
            return;
        }
        var p=s.StartsWith('{')?JsonSerializer.Deserialize<Page>(s)!:new Page("导入 "+DateTime.Now.ToString("MM-dd HH:mm:ss"),"",s);
        pending=Task.Run(()=>(new List<Look>{index.Result.Parse(p)},"已导入，未匹配的名称会略过，请与原帖核对。"));
    }
    void Finish()
    {
        if(pending is not {IsCompleted:true} done) return;
        pending=null;
        var (items,message)=done.GetAwaiter().GetResult();
        status=message;
        if(items.Count==0) return;
        for(int i=0;i<items.Count;i++)
        {
            var item=items[i];
            if(item.Url=="" || looks.Find(x=>x.Url==item.Url) is not {} old)continue;
            items[i]=item with {
                Images=!item.Images.Any(Web.Local)&&old.Images.Any(Web.Local)?old.Images:item.Images,
                Race=item.Race==0?old.Race:item.Race,Sex=item.Sex==0?old.Sex:item.Sex,
                Items=item.Items.Select(g=>g.Dyes!=null?g:g with{Dyes=old.Items.FirstOrDefault(t=>t.Name==g.Name)?.Dyes}).ToArray()
            };
            looks.Remove(old);
        }
        looks.InsertRange(0,items);
        site=race=sex=0;
        query="";
        resetScroll=true;
        showDetail=true;
        libraryOpen=false;
        Select(items[0]);
        Save();
    }
    static bool Combo(string id,ref int v,string[] labels,float width)
    {
        ImGui.SetNextItemWidth(width);
        return ImGui.Combo(id,ref v,labels,labels.Length);
    }
    bool showDetail;
    static void SameLineIfFits(float width)
    {
        var right=ImGui.GetCursorScreenPos().X+ImGui.GetContentRegionAvail().X;
        if(right-ImGui.GetItemRectMax().X>=width+ImGui.GetStyle().ItemSpacing.X) ImGui.SameLine();
    }
    void Draw()
    {
        if(!incoming.IsEmpty) open=true;
        if(!open) { ReturnToWeb(); if(picture!=null) Release(); if(remote.Count!=0)ClearCovers(); return; }
        float u=ImGui.GetFontSize();
        ImGui.SetNextWindowSize(new(68*u,40*u),ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new(24*u,15*u),new(float.MaxValue));
        var visible=ImGui.Begin("幻化图鉴###GlamAtlas",ref open);
        try
        {
            if(visible&&open)TrackAtlas(); else ReturnToWeb();
            if(!visible && incoming.IsEmpty && pending==null) return;
            if(!index.IsCompleted){ImGui.TextUnformatted("正在索引三语装备…");return;}
            if(!loaded)
            {
                var db=index.GetAwaiter().GetResult();
                looks.AddRange(File.Exists(path)?JsonSerializer.Deserialize<Look[]>(File.ReadAllText(path))!:Catalog.Examples().Select(db.Parse));
                loaded=true;
            }
            Finish();
            if(pending==null && incoming.TryDequeue(out var line))
            {
                if(line.StartsWith('{')) Import(line);
                else status=line;
            }
            if(!visible)return;
            if(ImGui.SmallButton(libraryOpen?"返回幻化收藏":"投影模板库"))libraryOpen=!libraryOpen;
            ImGui.SameLine();
            ImGui.TextColored(Mint,libraryOpen?"本地模板 · 备份与试穿":"幻化收藏");
            WearBar();
            if(libraryOpen){DrawLibrary(u);return;}
            float width=ImGui.GetContentRegionAvail().X;
            bool narrow=width<42*u;
            bool detailOnly=narrow && showDetail && selected!=null;
            if(!detailOnly)
            {
                BrowserBar(narrow);
                ImGui.TextUnformatted(status);
                if(ImGui.IsItemHovered()) ImGui.SetTooltip(status.Replace("%","%%"));
                float unit=Math.Min(u,(width-2*ImGui.GetStyle().ItemSpacing.X)/24);
                Combo("##site",ref site,Web.Sites,8*unit); ImGui.SameLine();
                Combo("##race",ref race,Catalog.Races,9*unit); ImGui.SameLine();
                Combo("##sex",ref sex,Catalog.Sexes,7*unit); SameLineIfFits(9*u);
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##q","装备名 / 染色 / 物品 ID，空格组合",ref query,128);
                ImGui.Separator();
            }
            if(filter!=(site,race,sex,query))
            {
                matches=looks.Where(x=>x.Matches(site,race,sex,query)).ToList();
                filter=(site,race,sex,query);
                if(selected==null || !matches.Contains(selected)) Select(matches.FirstOrDefault());
            }
            if(!detailOnly || selected==null)
            {
                ImGui.BeginChild("list",new(narrow?0:18*u,0));
                try
                {
                    ImGui.TextColored(Mint,$"本地作品   {matches.Count} / {looks.Count}");
                    for(int i=0;i<matches.Count;i++)
                    {
                        Row(matches[i],i,u);
                        ImGui.Separator();
                    }
                }
                finally {ImGui.EndChild();}
                if(narrow)return;
            }
            else if(ImGui.Button("返回列表")) showDetail=false;
            ImGui.SameLine();
            ImGui.BeginGroup();
            try
            {
                if(selected is {} active && RemoveBar(active,u))return;
                ImGui.BeginChild("detail",Vector2.Zero);
                try
                {
                    if(resetScroll){ImGui.SetScrollY(0);resetScroll=false;}
                    if(selected is {} x) Details(x,u); else ImGui.TextUnformatted("没有匹配作品。可放宽筛选或导入新搭配。");
                }
                finally { ImGui.EndChild(); }
            }
            finally { ImGui.EndGroup(); }
        }
        catch(Exception e){status=e.Message;}
        finally {ImGui.End();}
    }
    void Details(Look x,float u)
    {

        TemplateActions(x);
        PlateButton(x,u);
        if(x.Url!=""){if(ImGui.SmallButton("原帖 / 补存")) { if(Web.Detail(x.Url)) Browse(x.Site,x.Url); else Launch(x.Url); } ImGui.SameLine();}
        if(ImGui.SmallButton("复制清单")) ImGui.SetClipboardText(string.Join("\n",x.Items.Select(g=>g.ListLine)));
        SameLineIfFits(15*u);
        int r=x.Race,s=x.Sex;
        var changed=Combo("##r",ref r,["未知种族",..Catalog.Races.Skip(1)],8*u);
        ImGui.SameLine();
        changed|=Combo("##s",ref s,["未标注","男","女"],6*u);
        if(x.Site==2 && s==0)
        {
            SameLineIfFits(16*u);
            ImGui.TextDisabled("未识别性别，手动选择后自动保存");
        }
        if(changed) { looks[looks.IndexOf(x)]=selected=x with{Race=r,Sex=s}; Save(); }
        if(x.Images.Length>0)
        {
            if(picture==null) Select(x,page);
            if(picture!.IsCompletedSuccessfully)
            {
                var img=picture.Result;
                float scale=Math.Min(ImGui.GetContentRegionAvail().X/img.Width,Math.Clamp(ImGui.GetWindowHeight()*.42f,5*u,13*u)/img.Height);

                ImGui.Image(img.Handle,img.Size*scale);
                if(ImGui.IsItemClicked()) ImGui.OpenPopup("大图");
                if(ImGui.BeginPopup("大图"))
                {
                    var screen=ImGui.GetIO().DisplaySize;
                    ImGui.Image(img.Handle,img.Size*Math.Min(screen.X/img.Width,screen.Y/img.Height)*.8f);
                    ImGui.EndPopup();
                }
            }
            else ImGui.TextUnformatted(picture.IsCompleted?"预览不可用，请点击原帖补存":"正在加载预览…");
            if(ImGui.SmallButton("上一张")) Select(x,(page+x.Images.Length-1)%x.Images.Length);
            ImGui.SameLine(); ImGui.TextUnformatted($"{page+1} / {x.Images.Length}"); ImGui.SameLine();
            if(ImGui.SmallButton("下一张")) Select(x,(page+1)%x.Images.Length);
            if(x.Site==1)
            {
                ImGui.SameLine();
                if(ImGui.SmallButton("移除此图")) ImGui.OpenPopup("移除预览图");
                if(ImGui.BeginPopup("移除预览图"))
                {
                    ImGui.TextUnformatted($"从此套装移除第 {page+1} 张图？缓存文件会保留。");
                    if(ImGui.Button("移除"))
                    {
                        var updated=selected! with { Images=x.Images.Where((_,i)=>i!=page).ToArray() };
                        looks[looks.IndexOf(selected!)]=updated;
                        Select(updated,Math.Clamp(page,0,Math.Max(0,updated.Images.Length-1)));
                        Save();
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    if(ImGui.Button("取消"))ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                }
            }
        }
        else ImGui.TextDisabled("暂无预览图，点「原帖 / 补存」打开并重新保存。");
        Scan();
        ImGui.Separator();
        StorageInfo();
        foreach(var g in x.Items)
        {
            ImGui.PushID(g.Name);
            try
            {
                if(g.Id==0)
                {
                    ImGui.TextColored(Mint,g.Source);
                    ImGui.SameLine();
                    if(ImGui.SmallButton(g.Label)) ImGui.SetClipboardText(g.Label);
                    ImGui.Separator();
                    continue;
                }
                if(ImGui.SmallButton(g.Label)) ImGui.SetClipboardText(g.Label);
                if(ImGui.IsItemHovered()) ImGui.SetTooltip($"{g.Id}\n{g.English}\n{g.Japanese}");
                if(g.Dyes is {Length:>0})
                {
                    var dyes=string.Join("   ",g.Dyes.Select((d,i)=>$"{i+1} · {d}"));
                    SameLineIfFits(ImGui.CalcTextSize(dyes).X);
                    ImGui.TextColored(Mint,dyes);
                }
                Owned(g.Id,u);
                ImGui.SameLine();
                if(ImGui.SmallButton("查找") && client.IsLoggedIn) Find(g.Id);
                ImGui.SameLine();
                if(ImGui.SmallButton("百科")) Launch("https://ff14.huijiwiki.com/wiki/"+Uri.EscapeDataString("物品:"+(g.Name==""?g.English:g.Name)));
                ImGui.TextWrapped(g.Source==""?"获取方式未收录，点百科查询。":g.Source.Replace("%","%%"));
                ImGui.Separator();
            }
            finally { ImGui.PopID(); }
        }

    }
    static unsafe void Find(uint id)
    {
        var finder=ItemFinderModule.Instance();
        if(finder!=null) finder->SearchForItem(id,true);
    }
    void Scan()
    {
        if(!client.IsLoggedIn || Environment.TickCount64<refresh) return;
        bag.Clear();
        foreach(var type in Containers)
            foreach(var slot in inventory.GetInventoryItems(type))
                if(slot.ItemId!=0)bag.Add(Wardrobe.BaseId(slot.ItemId));
        refresh=Environment.TickCount64+1000;
    }
}

