using System.Security.Cryptography;
using GlamAtlas;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

sealed partial class Browser
{
    // Response bodies are available during the event. Only keep a bounded in-memory set for this detail page.
    readonly Dictionary<string,Task<byte[]?>> images=new();
    WebView2? decoder;
    void TrackImages()
    {
        var sourceView=view;
        sourceView.CoreWebView2.WebResourceResponseReceived+=(_,e)=>{
            if(view!=sourceView)return;
            try
            {
                if(view.Source==null || (!Detail(view.Source) && !(view.Source.Host=="ff14risingstones.web.sdo.com" && view.Source.Fragment.StartsWith("#/glamour"))) || e.Response.StatusCode!=200)return;
                var type=e.Response.Headers.GetHeader("Content-Type");
                if(!type.StartsWith("image/",StringComparison.OrdinalIgnoreCase) || type.Contains("svg"))return;
                if(images.Count>=150)images.Remove(images.Keys.First());
                while(images.Count>0 && images.Values.Sum(t=>t.IsCompletedSuccessfully?t.Result?.LongLength??0:0)>64000000)
                    images.Remove(images.Keys.First());
                images[e.Request.Uri]=ReadImage(e.Response);
            }
            catch(ArgumentException){} // no Content-Type
            catch(System.Runtime.InteropServices.COMException){}
        };
    }
    static async Task<byte[]?> ReadImage(CoreWebView2WebResourceResponseView response)
    {
        try
        {
                using var stream=await response.GetContentAsync().WaitAsync(TimeSpan.FromSeconds(6));
                if(stream==null){return null;}
                using var bytes=new MemoryStream();
                var buffer=new byte[65536];
                while(bytes.Length<=16000000)
                {
                    int n=stream.Read(buffer,0,buffer.Length);
                    if(n==0)break;
                    bytes.Write(buffer,0,n);
                }
                if(bytes.Length>16000000)return null;
                return bytes.ToArray();
        }
        catch(Exception e){System.Diagnostics.Debug.WriteLine(e);return null;}
    }
    async Task<byte[]?> Jpeg(byte[] raw)
    {
        // Decode WebP/AVIF using a separate, network-free document, never in the source page.
        if(decoder==null)
        {
            decoder=new WebView2{Size=new Size(1,1),Visible=false};
            Controls.Add(decoder);
            await decoder.EnsureCoreWebView2Async(view.CoreWebView2.Environment);
            var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            decoder.NavigationCompleted+=(_,_)=>ready.TrySetResult();
            decoder.NavigateToString("""
                <!doctype html><meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; script-src 'unsafe-inline'">
                <script>
                function convert(data){
                  const img=new Image();
                  const done=x=>chrome.webview.postMessage(x);
                  img.onerror=()=>done('');
                  img.onload=()=>{
                    if(Math.min(img.width,img.height)<220 || img.width*img.height>60000000)return done('');
                    const c=document.createElement('canvas'), k=Math.min(1,2400/Math.max(img.width,img.height));
                    c.width=Math.round(img.width*k);c.height=Math.round(img.height*k);
                    c.getContext('2d').drawImage(img,0,0,c.width,c.height);
                    done(c.toDataURL('image/jpeg',.93).split(',')[1]||'');
                  };
                  img.src='data:image/jpeg;base64,'+data;
                }
                </script>
                """);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
        var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(object? _,CoreWebView2WebMessageReceivedEventArgs args)=>result.TrySetResult(args.TryGetWebMessageAsString());
        decoder.CoreWebView2.WebMessageReceived+=Done;
        try
        {
            await decoder.ExecuteScriptAsync("convert('"+Convert.ToBase64String(raw)+"')");
            var data=await result.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return data==""?null:Convert.FromBase64String(data);
        }
        finally {decoder.CoreWebView2.WebMessageReceived-=Done;}
    }
    async Task<string[]> StorePictures(string[] urls)
    {
        Directory.CreateDirectory(Web.Cache);
        List<string> saved=[];
        foreach(var url in urls.Distinct().Take(12))
        {
            try
            {
                if(!images.TryGetValue(url,out var response))continue;
                var raw=await response;
                if(raw==null)continue;
                var data=await Jpeg(raw);
                if(data==null)continue;
                var name=Convert.ToHexStringLower(SHA256.HashData(data))+".jpg";
                var file=Path.Combine(Web.Cache,name);
                if(!File.Exists(file))
                {
                    await File.WriteAllBytesAsync(file+".part",data);
                    File.Move(file+".part",file,true);
                }
                if(!saved.Contains(name))saved.Add(name);
            }
            catch(Exception e){System.Diagnostics.Debug.WriteLine(e);}
        }
        return saved.ToArray();
    }
}


