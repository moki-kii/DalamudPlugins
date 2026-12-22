using System.Text.Json;
using GlamAtlas;
using Microsoft.Web.WebView2.WinForms;
class Smoke
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var b=new Browser();
        b.RunTests();
        Application.Run(b);
    }
}
sealed partial class Browser
{
    public void RunTests()
    {
        Shown-=Start;
        Opacity=0;
        ShowInTaskbar=false;
        Shown+=async (_,_)=>{
            try
            {
                if(!ShouldPin(true,false,22,22,33)||!ShouldPin(true,false,33,22,33)
                    ||ShouldPin(false,false,22,22,33)||ShouldPin(true,false,44,22,33)
                    ||ShouldPin(true,true,22,22,33)||ShouldPin(true,false,0,0,33))
                    throw new Exception("game-only pin policy");
                if(Owner!=null||!pin.Checked)throw new Exception("Independent window");
                TopMost=true;
                sizing=true;
                pin.Checked=false;
                if(!TopMost)throw new Exception("resize interfered with z-order");
                sizing=false;
                UpdatePin();
                if(TopMost)throw new Exception("unpin after resize");
                Console.WriteLine("PASS independent window, game-only pin policy and stable resize");
                if(Overlap(new Rectangle(921,62,1268,1300),new Rectangle(10,10,1392,936))!=new Rectangle(0,0,481,884))
                    throw new Exception("screenshot overlap");
                if(Overlap(new Rectangle(-1200,60,960,600),new Rectangle(-900,0,1000,200))!=new Rectangle(300,0,660,140))
                    throw new Exception("negative monitor coordinates");
                if(!Overlap(new Rectangle(50,50,100,100),new Rectangle(150,50,100,100)).IsEmpty)
                    throw new Exception("edge contact");
                pin.Checked=true;
                PanelCommand($"@front {Left} {Top} 150 170");
                ApplyOverlap(true);
                if(Region==null||Region.IsVisible(50,50)||!Region.IsVisible(190,200))throw new Exception("partial overlap");
                PanelCommand($"@move {Left+100} {Top+100} 200 200");
                ApplyOverlap(true);
                if(Region==null||!Region.IsVisible(50,50)||Region.IsVisible(190,200))throw new Exception("move overlap");
                PanelCommand($"@move {Left} {Top} {Width} {Height}");
                ApplyOverlap(true);
                if(Region==null||Region.IsVisible(190,200))throw new Exception("full overlap");
                PanelCommand("@clear");
                PanelCommand("@move 100 100 100 100");
                if(Region!=null||atlas!=null)throw new Exception("region not reset");
                Console.WriteLine("PASS partial, full, move, negative desktop, restore and stale move");
                var audit=Environment.GetEnvironmentVariable("GLAM_MENU");
                view.CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=audit=="1"?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlamAtlas","WebView2"):Path.Combine(Path.GetTempPath(),"GlamAtlas.Test."+Guid.NewGuid())};
                await view.EnsureCoreWebView2Async();
                if(audit is "1" or "2")
                {
                    var site=int.Parse(audit);
                    var seen=new HashSet<string>();
                    foreach(var link in site==1?new[]{Web.Home[1],"https://ffxiv.eorzeacollection.com/gearsets","https://ffxiv.eorzeacollection.com/glamour/362254/rudolph-if-he-slayed"}:new[]{Web.Home[2],"https://mirapri.com/95718"}){
                    var nav=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    view.NavigationCompleted+=(_,_)=>nav.TrySetResult();
                    view.CoreWebView2.Navigate(link);
                    await nav.Task.WaitAsync(TimeSpan.FromSeconds(35));
                    await Task.Delay(2600);
                    Console.WriteLine(view.CoreWebView2.DocumentTitle);
                    if(view.Source.Host!=new Uri(Web.Home[site]).Host)return;
                    await view.ExecuteScriptAsync(Script("translate.js")+"("+Dictionary(site)+")");
                    if(site==2 && Web.Detail(link)){
                        var page=JsonSerializer.Deserialize<Page>(await view.ExecuteScriptAsync(Script("save.js")))!;
                        var actual=db.Parse(page with{Url=link});
                        Console.WriteLine($"MIRAPRI {link} race={actual.Race} sex={actual.Sex} gear={actual.Items.Length}");
                        if(actual.Race!=3 || actual.Items.Length==0)throw new Exception("MIRAPRI detail parse");
                    }
                    var result=await view.ExecuteScriptAsync("""
                    (()=>{
                      const words=new Set();
                      for(const e of document.querySelectorAll('header *,footer *,nav *,[role=menu] *,[class*="menu"] *,[class*="dropdown"] *,form *,button,option,[class*="filter"] *,h3,h4,label,small,[title],a,th')){
                        if(e.closest('script,style,textarea,[contenteditable],a[href*="/glamour/"],a[href*="/creator/"],[class*="card"]'))continue;
                        if(e.placeholder)words.add(e.placeholder);
                        for(const n of e.childNodes)if(n.nodeType===3&&n.textContent.trim().length<80&&/[a-zA-Zぁ-ヿ]/.test(n.textContent))words.add(n.textContent.trim());
                      }
                      return [...words].slice(0,400);
                    })()
                    """);
                    Console.WriteLine(string.Join(" | ",JsonSerializer.Deserialize<string[]>(result)!.Where(x=>seen.Add(x))));
                    if(site==1&&link.Contains("/glamour/")){
                        Console.WriteLine(await view.ExecuteScriptAsync("Array.from(document.querySelectorAll('img')).filter(e=>e.naturalWidth>=240).slice(0,6).map(e=>[e.alt,new URL(e.src).pathname,e.className,e.parentElement.className])"));
                        var page=JsonSerializer.Deserialize<Page>(await view.ExecuteScriptAsync(Script("save.js")))!;
                        var actual=db.Parse(page with{Url=link});
                        if(actual.Race!=4||actual.Sex!=2||actual.Images.Length>3||page.Images?.Length!=3||actual.Items.Length<6)throw new Exception("EC detail parse");
                        Console.WriteLine("PASS EC gallery + translated metadata + gear");
                    }
                    }
                    return;
                }
                async Task Load(string html)
                {
                    var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    view.NavigationCompleted+=(_,_)=>ready.TrySetResult();
                    view.NavigateToString("<!doctype html><meta charset=utf-8>"+html);
                    await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
                }
                async Task Check(string expr)
                {
                    var v=await view.ExecuteScriptAsync(expr);
                    if(v!="true")throw new Exception(expr+" => "+v);
                    Console.WriteLine("PASS "+expr);
                }
                await Load("""
                    <select id=filter_gender><option>All</option><option>Female</option><option value="male">Male</option></select>
                    <img alt=MIQOTE onclick="window.race=true" style="width:20px;height:20px">
                    <input placeholder="Any head"><span>Fashion Accessory</span><i>Sky Blue Parasol</i><li role=option onclick="window.item=true">Frontier Ribbon</li>
                    <button id=filter_save onclick="window.applied=true">Apply</button>
                    <main><b>Frontier Ribbon</b><p>⬤ Soot Black</p></main>
                    """);
                await view.ExecuteScriptAsync(Script("translate.js")+"("+await Task.Run(()=>Dictionary(1))+")");
                await Check("document.querySelector('b').innerText==='前沿缎带' && document.querySelector('p').innerText.includes('煤烟黑')");
                await Check("document.querySelector('option:nth-child(2)').text==='女性' && document.querySelector('option:nth-child(2)').value==='Female' && document.querySelector('option:nth-child(3)').value==='male'");
                await Check("document.querySelector('input').placeholder.includes('头部') && document.querySelector('span').innerText==='时尚配饰' && !document.querySelector('i').innerText.includes('Parasol')");
                await view.ExecuteScriptAsync("""document.body.insertAdjacentHTML('beforeend','<nav><details><summary>Gearsets</summary><div role="menu">By Content<ul><li>Seasonal Event Gear</li></ul></div></details></nav>')""");
                await Check("document.querySelector('summary').textContent==='套装' && document.querySelector('nav li').textContent==='季节活动装备'");
                await view.ExecuteScriptAsync("""document.querySelector('nav li').setAttribute('data-tooltip','Search by player')""");
                await Check("document.querySelector('nav li').dataset.tooltip==='按玩家搜索'");
                var saved=JsonSerializer.Deserialize<Page>(await view.ExecuteScriptAsync(Script("save.js")))!;
                if(db.Parse(saved with{Url="https://ffxiv.eorzeacollection.com/glamour/1/test"}).Items.Single().Id!=33659)throw new Exception("Save");
                Console.WriteLine("PASS browser capture");
                async Task EcImages(string html,params string[] expected)
                {
                    const string site="https://ffxiv.eorzeacollection.com";
                    await Load("<base href='"+site+"/'><main>"+html+"</main>");
                    var script=Script("save.js").Replace("location.href","'"+site+"/glamour/123/example'");
                    var p=JsonSerializer.Deserialize<Page>(await view.ExecuteScriptAsync(script))!;
                    if(!p.Images!.SequenceEqual(expected.Select(x=>site+x)))
                        throw new Exception("EC wrong gallery: "+string.Join(", ",p.Images!));
                    Console.WriteLine("PASS EC gallery: "+expected.Length+" images");
                }
                await EcImages("""
                    <section class="gallery">
                     <img alt="Glamour image" data-src="/glamours/123/cover.jpg">
                     <img alt="Glamour image" data-src="/glamours/123/second.jpg">
                     <img alt="Glamour image" data-src="/glamours/123/third.jpg">
                     <img alt="Cover image" data-src="/glamours/123/cover-thumb.jpg">
                     <a href="/creator/someone"><img data-src="/people/me.png"></a>
                     <img class="profile" data-src="/glamours/123/face.jpg">
                     <img alt="Glamour image" data-src="/glamours/1234/similar.jpg">
                    </section>
                    <a href="/glamour/444/foo"><img alt="Glamour image" data-src="/random.jpg"></a>
                    <h3><b>装备</b></h3>
                    <img alt="Glamour image" data-src="/other.jpg">
                    ""","/glamours/123/cover.jpg","/glamours/123/second.jpg","/glamours/123/third.jpg");
                await EcImages("""
                    <div class="gallery"><img alt="Glamour image" data-src="/one.jpg">
                    <div style="background-image:url('/two.jpg')"></div><img data-src="/avatars/face.jpg"></div>
                    <p>Submitted on:</p><div class="gallery"><img data-src="/wrong.jpg"></div>
                    ""","/one.jpg","/two.jpg");
                await EcImages("""
                    <img data-src="/avatars/a.png"><img data-src="/glamours/321/wrong.jpg">
                    <a href="/glamour/999/other"><img data-src="/another.jpg"></a>
                    """);
                await Load("<nav><div>投稿する</div><a>週間</a></nav><main>スートブラック</main>");
                await view.ExecuteScriptAsync(Script("translate.js")+"("+Dictionary(2)+")");
                await view.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend','<b>ホロス・ボトム</b>')");
                await Check("document.body.innerText.includes('跃舞打底裤') && document.body.innerText.includes('煤烟黑')");
                await Check("document.querySelector('nav a').textContent==='本周' && document.querySelector('nav div').textContent==='投稿'");
                await Check("getComputedStyle(document.querySelector('b')).fontFamily.includes('Microsoft YaHei')");
                if(Environment.GetEnvironmentVariable("GLAM_LIVE")=="1")
                {
                    TrackImages();
                    var nav=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    view.NavigationCompleted+=(_,_)=>nav.TrySetResult();
                    view.CoreWebView2.Navigate("https://mirapri.com/95718");
                    await nav.Task.WaitAsync(TimeSpan.FromSeconds(25));
                    await Task.Delay(1500);
                    Console.WriteLine("Public page: "+view.CoreWebView2.DocumentTitle);
                    if(view.CoreWebView2.DocumentTitle.Contains("MIRAPRI")){
                        await view.ExecuteScriptAsync(Script("translate.js")+"("+Dictionary(2)+")");
                        await Check("document.body.innerText.includes('跃舞打底裤') && document.body.innerText.includes('煤烟黑')");
                        Console.WriteLine("Tracked: "+images.Count);
                        Save();
                        while(saving)await Task.Delay(200);
                        Console.WriteLine(note.Text);
                        if(!note.Text.Contains("本地图片 4 张")||!note.Text.Contains("8 条染色"))throw new Exception("real capture failed");
                        view.CoreWebView2.Navigate(Web.Home[2]);
                        await Task.Delay(4500);
                        await view.ExecuteScriptAsync(Script("translate.js")+"("+Dictionary(2)+")");
                        await Check("Array.from(document.querySelectorAll('.menu-button-race')).some(o=>o.dataset.value==='3' && o.textContent.trim()==='猫魅族')");
                        Console.WriteLine(await view.ExecuteScriptAsync("Array.from(document.forms[0].querySelectorAll('option')).map(o=>o.text)"));
                    }
                }
            }
            catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
            finally{Close();}
        };
    }
}
