using GlamAtlas;
using Microsoft.Web.WebView2.WinForms;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;

sealed partial class Browser : Form
{
    WebView2 view=new(){Dock=DockStyle.Fill};
    readonly Label note=new(){Dock=DockStyle.Bottom,Height=32,TextAlign=ContentAlignment.MiddleLeft};
    readonly FlowLayoutPanel bar=new(){Dock=DockStyle.Top,Height=44};
    readonly Catalog db=new();
    readonly StreamWriter output=new(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
    readonly System.Collections.Concurrent.ConcurrentDictionary<int,string> maps=new();
    Search? request;
    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window,out uint processId);
    readonly CheckBox pin=new(){Text="游戏内置顶",AutoSize=true,Checked=true,Padding=new Padding(4,5,4,2)};
    readonly System.Windows.Forms.Timer focusTimer=new(){Interval=180};
    uint gamePid;
    bool sizing;

    internal static bool ShouldPin(bool enabled,bool minimized,uint foreground,uint game,uint self)
        =>enabled&&!minimized&&foreground!=0&&(foreground==self||foreground==game);
    void UpdatePin()
    {
        if(sizing||!IsHandleCreated||IsDisposed)return;
        var foreground=GetForegroundWindow();
        if(foreground==0 && pin.Checked)return;
        GetWindowThreadProcessId(foreground,out var pid);
        var wanted=ShouldPin(pin.Checked,WindowState==FormWindowState.Minimized,pid,gamePid,(uint)Environment.ProcessId);
        if(TopMost!=wanted)TopMost=wanted;
        ApplyOverlap(wanted && pid==gamePid);
    }
    bool saving;
    int generation;
    static string Script(string name)
    {
        using var reader=new StreamReader(typeof(Browser).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
    string Dictionary(int site)
    {
        if(maps.TryGetValue(site,out var json))return json;
        var map=db.Translations(site);
        foreach(var (name,value) in db.Dyes)map[name]=value;
        foreach(var line in Script("interface.txt").Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var labels=line.Trim().Split('|');
            foreach(var key in labels.Skip(1))map[Catalog.Key(key)]=labels[0];
        }
        return maps[site]=JsonSerializer.Serialize(map,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    }
    void Button(string text,Action action)
    {
        var button=new Button{Text=text,AutoSize=true,FlatStyle=FlatStyle.Flat,Padding=new Padding(5,2,5,2)};
        button.Click+=(_,_)=>{try{action();}catch(Exception ex){note.Text=ex.Message;}};
        bar.Controls.Add(button);
    }
    public Browser()
    {
        Text="幻化图鉴 · 网页";
        Size=new(1200,800);
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(29,40,49);
        ForeColor=Color.FromArgb(171,239,221);
        Font=new Font("Microsoft YaHei UI",10);
        Controls.Add(view);
        Controls.Add(note);
        Controls.Add(bar);
        Button("后退",Back);
        Button("前进",()=>view.GoForward());
        Button("刷新",()=>view.Reload());
        Button("回到列表",()=>{if(!ReturnToStone() && request!=null) Navigate(new Search(request.Site));});
        Button("保存到图鉴",Save);
        bar.Controls.Add(pin);
        pin.CheckedChanged+=(_,_)=>{
            ResetOverlap();
            UpdatePin();
            note.Text=pin.Checked?"游戏内置顶已开启，切换到其他应用时自动解除。":"已关闭置顶，使用 Alt+Tab 可切回浏览器。";
        };
        ResizeBegin+=(_,_)=>sizing=true;
        ResizeEnd+=(_,_)=>{sizing=false;UpdatePin();};
        Activated+=(_,_)=>{ResetOverlap();UpdatePin();};
        focusTimer.Tick+=(_,_)=>UpdatePin();
        FormClosed+=(_,_)=>focusTimer.Dispose();
        Button("缩小",()=>view.ZoomFactor=Math.Max(.5,view.ZoomFactor-.1));
        Button("放大",()=>view.ZoomFactor=Math.Min(2,view.ZoomFactor+.1));
        Shown+=Start;
    }
    async void Start(object? sender,EventArgs args)
    {
        try
        {
            focusTimer.Start();
            UpdatePin();
            var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlamAtlas","WebView2");
            view.CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile};
            await view.EnsureCoreWebView2Async();
            await ConfigureView();
            using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            while(await Task.Run(input.ReadLine) is {} line)
            {
                if(IsDisposed)return;
                if(line.StartsWith('@')){PanelCommand(line);continue;}
                if(JsonSerializer.Deserialize<Search>(line) is {Site:>=1 and <=3} q) Navigate(q);
            }
            Close();
        }
        catch(Exception ex){if(!IsDisposed) {note.Text=ex.Message;output.WriteLine("浏览器启动失败，请检查 WebView2 和 .NET 10 桌面运行时。");}}
    }
    async Task ConfigureView()
    {
        var current=view;
        var core=current.CoreWebView2;
        await SetupBrowsing();
        if(current!=view||current.IsDisposed)return;
        TrackImages();
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if(view!=current||!e.IsUserInitiated||!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u)||u.Scheme!="https")return;
            if(IsStoneLink(current.Source,u))BeginInvoke((Action)(()=>{if(view==current&&IsStoneList(current.Source))OpenStone(u);}));
            else core.Navigate(e.Uri);
        };
        core.NavigationStarting+=(_,e)=>{
            if(view!=current){e.Cancel=true;return;}
            if(stoneList!=null && Uri.TryCreate(e.Uri,UriKind.Absolute,out var destination) && IsStoneList(destination))
            {
                e.Cancel=true;
                BeginInvoke((Action)(()=>{if(view==current)ReturnToStone();}));
                return;
            }
            generation++;
            if(!e.IsRedirected)images.Clear();
            if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u)||u.Scheme!="https")e.Cancel=true;
            note.Text="正在加载…";
        };
        core.SourceChanged+=(_,_)=>{
            if(view!=current)return;
            Text="幻化图鉴  ·  "+current.Source?.Host;
            if(stoneList!=null&&IsStoneList(current.Source))BeginInvoke((Action)(()=>{if(view==current)ReturnToStone();}));
        };
        core.NavigationCompleted+=(_,e)=>{if(view!=current)return;if(e.IsSuccess) Ready();else note.Text=$"加载失败（{e.WebErrorStatus}），请检查本机网络和网站访问限制。";};
    }
    void Navigate(Search q)
    {
        ReturnToStone();
        ResetOverlap();
        request=q;
        output.WriteLine($"已打开 {Web.Sites[q.Site]}  ·  请使用网页筛选");

        WindowState=FormWindowState.Normal;
        Activate();
        view.CoreWebView2.Navigate(q.Url());
    }
    async void Ready()
    {
        var epoch=++generation;
        try
        {
            var url=view.Source;
            int site=Web.Site(url.AbsoluteUri);
            if(site is not (1 or 2 or 3) || url.Host!=new Uri(Web.Home[site]).Host)
            {note.Text="请在站点内完成登录，返回幻化页后可回到列表。";return;}
            var guard="location.origin==="+JsonSerializer.Serialize(url.GetLeftPart(UriPartial.Authority))+"&&";
            if(site is 1 or 2)
            {
                var map=await Task.Run(()=>Dictionary(site));
                if(epoch!=generation)return;
                await view.ExecuteScriptAsync(guard+Script("translate.js")+"("+map+")");
            }
            if(epoch!=generation)return;
            if(site==1 && url.AbsolutePath.TrimEnd('/')=="/glamours"){note.Text="可连续选择多个条件，选好后点「应用筛选」。";return;}
            note.Text="打开搭配详情后点「保存到图鉴」。英日装备和染剂自动显示中文。";
        }
        catch(Exception ex){if(!IsDisposed&&epoch==generation)note.Text=ex.Message;}
    }
    static bool Detail(Uri uri)=>Web.Detail(uri.GetLeftPart(UriPartial.Path)+uri.Fragment.Split('?')[0]);
    async void Save()
    {
        if(saving)return;
        saving=true;
        try
        {
            var uri=view.Source;
            if(!Detail(uri)){note.Text="请先打开一套作品的详情页";return;}
            var url=uri.GetLeftPart(UriPartial.Path)+uri.Fragment.Split('?')[0];
            var json=await view.ExecuteScriptAsync(Script("save.js"));
            if(view.Source!=uri)return;
            var page=JsonSerializer.Deserialize<Page>(json)! with {Url=url};
            var look=db.Parse(page);
            note.Text="正在保存装备、染色与预览图…";
            var local=await StorePictures(page.Images??[]);
            var lines=string.Join("\n",look.Items.Select(i=>string.Join("\n",new[]{i.Label}.Concat(i.Dyes??[]))));
            var tags=(look.Race==0?"":Catalog.Races[look.Race])+" "+(look.Sex==0?"":Catalog.Sexes[look.Sex]+"性");
            output.WriteLine(JsonSerializer.Serialize(new Page(look.Title,url,tags+"\n"+lines,local.Length>0?local:look.Images)));
            note.Text=$"已发送 {look.Items.Length} 件 · {look.Items.Sum(g=>g.Dyes?.Length??0)} 条染色 · 本地图片 {local.Length} 张"
                +(local.Length==0?"，请等大图加载后再试":"");
        }
        catch(Exception e){if(!IsDisposed)note.Text="保存失败 · "+e.Message;}
        finally {saving=false;}
    }
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var window=new Browser();
        const string key="--game-pid=";
        if(args.Length>0 && args[0].StartsWith(key,StringComparison.Ordinal))
            if(uint.TryParse(args[0][key.Length..],out var pid))window.gamePid=pid;
        Application.Run(window);
    }
}


