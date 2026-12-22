using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;
using Dalamud.Bindings.ImGui;

namespace GlamAtlas;
public sealed partial class Plugin
{
    Process? browser;
    readonly ConcurrentQueue<string> incoming=new();
    void Browse(int target,string? url=null)
    {
        frontBounds=null;
        var request=new Search(target,url);
        if(browser==null || browser.HasExited)
        {
            browser?.Dispose();
            var file=Path.Combine(pi.AssemblyLocation.DirectoryName!,"Browser","GlamAtlas.Browser.exe");
            if(!File.Exists(file)) throw new Exception("找不到 Browser 目录，请完整解压插件包。");
            var info=new ProcessStartInfo(file)
            {
                UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,
                Arguments="--game-pid="+Environment.ProcessId
            };
            browser=Process.Start(info)!;
            browser.OutputDataReceived+=Receive;
            browser.BeginOutputReadLine();
            browser.StandardInput.AutoFlush=true;
        }
        var pipe=browser.StandardInput;
        _=Send(pipe,JsonSerializer.Serialize(request));
        status=$"{Web.Sites[target]}  ·  在浏览器中打开作品后点「保存到图鉴」";
    }
    readonly SemaphoreSlim writing=new(1);
    async Task Send(StreamWriter pipe,string request)
    {
        await writing.WaitAsync().ConfigureAwait(false);
        try {await pipe.WriteLineAsync(request).ConfigureAwait(false);}
        catch(Exception){incoming.Enqueue("浏览器已关闭，请重新点击站名。");}
        finally {writing.Release();}
    }
    void Receive(object sender,DataReceivedEventArgs e)
    {
        if(e.Data is {Length:>0 and <1000000} line) incoming.Enqueue(line);
    }
    void StopBrowser()
    {
        if(browser==null) return;
        browser.OutputDataReceived-=Receive;
        if(!browser.HasExited) browser.StandardInput.Close();
        browser.Dispose();
    }
    void BrowserBar(bool narrow)
    {
        if(!narrow)ImGui.TextColored(Mint,"实时搜索");
        for(int i=1;i<=3;i++)
        {
            if(!narrow || i>1)ImGui.SameLine();
            if(ImGui.Button(Web.Sites[i])) Browse(i);
        }
        ImGui.SameLine();
        if(ImGui.Button("清空条件")){query="";site=race=sex=0;}
        ImGui.SameLine();
        if(ImGui.SmallButton("备用导入") && pending==null) Import(ImGui.GetClipboardText());
        if(browser is {HasExited:false})
        {
            SameLineIfFits(5*ImGui.GetFontSize());
            if(ImGui.Button("切回网页"))ReturnToWeb(true);
        }
        const string network="网站访问受本机网络和站点限制影响。";
        ImGui.TextDisabled(!narrow ? network+" 下方只筛选本地收藏。" : network);
    }
}
