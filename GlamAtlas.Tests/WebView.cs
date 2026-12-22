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
                view.CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=audit is "1" or "filters"?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlamAtlas","WebView2"):Path.Combine(Path.GetTempPath(),"GlamAtlas.Test."+Guid.NewGuid())};
                await view.EnsureCoreWebView2Async();
                await SetupBrowsing();
                if(audit=="filters")
                {
                    view.CoreWebView2.Navigate(Web.Home[1]);
                    await Task.Delay(6800);
                    await view.ExecuteScriptAsync(Script("translate.js")+"("+Dictionary(1)+")");
                    await Check("!!document.querySelector('#filter_form .s-filter-glamours-top-box #atlas-apply') && document.getElementById('atlas-apply').offsetWidth>0");
                    await view.ExecuteScriptAsync("""
                    window.probe=1;filter_gender.selectedIndex=1;filter_gender.dispatchEvent(new Event('change',{bubbles:true}));filter_race_0.click();
                    """);
                    await Task.Delay(1200);
                    await Check("window.probe===1 && filter_race_0.checked && !document.getElementById('atlas-apply').hidden");
                    await Check("[...document.querySelectorAll('.c-publicity')].every(el=>getComputedStyle(el).display==='none')");
                    await view.ExecuteScriptAsync("document.getElementById('atlas-apply').click()");
                    await Task.Delay(5500);
                    await Check("!window.probe && location.search.includes('gender') && location.search.includes('race')");
                    return;
                }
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
                if(!BlockAd("mirapri.com","pagead2.googlesyndication.com")||
                   !BlockAd("ffxiv.eorzeacollection.com","securepubads.g.doubleclick.net")||
                   BlockAd("ffxiv.eorzeacollection.com","cdn.eorzeacollection.com")||
                   BlockAd("mirapri.com","notdoubleclick.net")||BlockAd("ff14risingstones.web.sdo.com","doubleclick.net"))
                    throw new Exception("ad scope");
                await Load("""
                    <form id=filter_form><div class=s-filter-glamours-top-box><select id=filter_gender><option>A</option><option>B</option></select></div>
                    <input id=filter_race_0 type=checkbox><input id=filter_glamour_page value=5>
                    <button type=submit id=filter_save>Apply</button></form>
                    <div class=adBanner>ad</div><img id=gallery>
                    <script>
                    window.sent=0;filter_form.submit=()=>sent++;
                    window.ec={goToPage:n=>{filter_glamour_page.value=n;filter_form.submit()}};
                    filter_form.onchange=()=>filter_form.submit();
                    filter_form.onsubmit=e=>{e.preventDefault();sent++};
                    </script>
                    """);
                await view.ExecuteScriptAsync(Script("browse.js").Replace("location.hostname","'ffxiv.eorzeacollection.com'").Replace("location.pathname","'/glamours'"));
                await view.ExecuteScriptAsync("filter_gender.selectedIndex=1;filter_gender.dispatchEvent(new Event('change',{bubbles:true}));filter_race_0.click()");
                await Check("!!document.querySelector('.s-filter-glamours-top-box #atlas-apply') && getComputedStyle(document.getElementById('atlas-apply')).position!=='fixed'");
                await Check("sent===0 && !document.getElementById('atlas-apply').hidden && filter_race_0.checked && filter_gender.selectedIndex===1");
                await Check("getComputedStyle(document.querySelector('.adBanner')).display==='none' && getComputedStyle(gallery).display!=='none'");
                await view.ExecuteScriptAsync("document.getElementById('atlas-apply').click()");
                await Check("sent===1 && filter_glamour_page.value==='1'");
                await view.ExecuteScriptAsync("ec.goToPage(4)");
                await Check("sent===2 && filter_glamour_page.value==='4'");
                await view.ExecuteScriptAsync("""document.body.insertAdjacentHTML('beforeend','<div id="floatAd" style="position:fixed;right:0;bottom:0;width:280px;height:180px"><video></video></div>')""");
                await Check("getComputedStyle(floatAd).display==='none'");
                await Load("""<div style="height:2000px"></div><button id="card">详情</button><div style="height:2000px"></div>""");
                await view.ExecuteScriptAsync("location.hash='/glamour';scrollTo(0,1400)");
                await view.ExecuteScriptAsync(Script("browse.js").Replace("location.hostname","'ff14risingstones.web.sdo.com'"));
                await view.ExecuteScriptAsync("card.click();location.hash='/glamour/detail/123';scrollTo(0,0)");
                await Task.Delay(150);
                await view.ExecuteScriptAsync("location.hash='/glamour'");
                await Task.Delay(600);
                await Check("scrollY===1400");
                await Load("""
                    <main id=main></main>
                    <script>
                    let busy=false;
                    window.appendCards=()=>{for(let i=0;i<8;i++)main.insertAdjacentHTML('beforeend','<div class="glamour__item___banner" style="height:300px">post</div>')};
                    for(let i=0;i<5;i++)appendCards();
                    addEventListener('scroll',()=>{
                      if(window.loading&&!busy&&innerHeight+scrollY>=document.scrollingElement.scrollHeight-30){
                        busy=true;setTimeout(()=>{appendCards();busy=false},240);
                      }
                    });
                    </script>
                    """);
                await view.ExecuteScriptAsync("location.hash='/glamour';scrollTo(0,10200)");
                await view.ExecuteScriptAsync(Script("browse.js").Replace("location.hostname","'ff14risingstones.web.sdo.com'"));
                await view.ExecuteScriptAsync("main.children[34].click();location.hash='/glamour/detail/999';scrollTo(0,0);main.replaceChildren();appendCards()");
                await Task.Delay(200);
                await view.ExecuteScriptAsync("window.loading=true;location.hash='/glamour'");
                for(int n=0;n<100;n++){
                    await Task.Delay(140);
                    if(await view.ExecuteScriptAsync("main.children.length>=40 && Math.abs(scrollY-10200)<3")=="true")break;
                }
                await Check("main.children.length===40 && Math.abs(scrollY-10200)<3");
                await view.ExecuteScriptAsync("main.children[34].click();location.hash='/glamour/detail/999';scrollTo(0,0);main.replaceChildren();appendCards()");
                await Task.Delay(200);
                await view.ExecuteScriptAsync("location.hash='/glamour'");
                await Task.Delay(250);
                await view.ExecuteScriptAsync("dispatchEvent(new WheelEvent('wheel'));scrollTo(0,65)");
                await Task.Delay(700);
                await Check("Math.abs(scrollY-65)<1");
                if(!IsStoneLink(new Uri(Web.Home[3]),new Uri(Web.Home[3]+"/detail/123")))throw new Exception("stone route");
                var originalView=view;
                OpenStone(new Uri("about:blank"));
                for(int n=0;n<50 && view.CoreWebView2==null;n++)await Task.Delay(100);
                await Task.Delay(200);
                if(view==originalView||view.CoreWebView2==null)throw new Exception("missing post view");
                Back();
                if(view!=originalView)throw new Exception("original view lost");
                await Check("Math.abs(scrollY-65)<1 && main.children.length===8");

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
