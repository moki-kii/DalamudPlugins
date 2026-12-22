using System.Net;
using System.Text;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace GlamAtlas;

sealed class Reader(ITextureProvider textures) : IDisposable
{
    readonly HttpClient http=new(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All})
        {Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=12*1024*1024};
    public void Dispose()=>http.Dispose();
    async Task<string> Html(string url)
    {
        if(Web.Site(url) is not (1 or 2)) throw new Exception("请用浏览器导入石之家作品。");
        using var response=await http.GetAsync(url);
        if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new Exception("网站限制了访问，请打开原站，用浏览器导入。");
        response.EnsureSuccessStatusCode();
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
    }
    public async Task<(List<Look>,string)> Fetch(Catalog db,string url,bool list)
    {
        var html=await Html(url);
        if(!list) return ([db.Parse(Web.Extract(html,url))],"已读取作品");
        var links=Web.Posts(html,url);
        if(links.Length==0) throw new Exception("没有找到作品链接，请用浏览器导入。");
        List<Look> result=[];
        string error="";
        foreach(var link in links)
        {
            await Task.Delay(900);
            try { result.Add(db.Parse(Web.Extract(await Html(link),link))); }
            catch(Exception e) { error=e.Message; if(e is HttpRequestException or OperationCanceledException || error.Contains("限制")) break; }
        }
        return (result,$"成功 {result.Count}/{links.Length}   {error}");
    }
    public async Task<IDalamudTextureWrap> Picture(string url)
    {
        if(Web.Local(url))
            return await textures.CreateFromImageAsync(await File.ReadAllBytesAsync(Path.Combine(Web.Cache,url)));
        if(!Web.Image(url)) throw new Exception();
        using var r=await http.GetAsync(url);
        r.EnsureSuccessStatusCode();
        if(r.Content.Headers.ContentType?.MediaType is not ("image/png" or "image/jpeg" or "image/webp")) throw new Exception();
        return await textures.CreateFromImageAsync(await r.Content.ReadAsByteArrayAsync());
    }
}
