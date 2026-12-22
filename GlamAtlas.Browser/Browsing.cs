using Microsoft.Web.WebView2.Core;

sealed partial class Browser
{
    static readonly string[] AdHosts=["doubleclick.net","googlesyndication.com","amazon-adsystem.com",
        "adnxs.com","primis.tech","primisplayer.com","aniview.com","playwire.com","intergient.com",
        "freestar.com","pubmatic.com","adsrvr.org","rubiconproject.com","casalemedia.com","adsafeprotected.com",
        "adform.net","teads.tv","outbrain.com","taboola.com","sascdn.com","ad.plus","ads.pubmatic.com"];
    static bool BlockAd(string? site,string host)=>site is "ffxiv.eorzeacollection.com" or "mirapri.com" or "www.mirapri.com"
        && AdHosts.Any(domain=>host==domain||host.EndsWith("."+domain,StringComparison.OrdinalIgnoreCase));
    async Task SetupBrowsing()
    {
        var core=view.CoreWebView2;
        await core.AddScriptToExecuteOnDocumentCreatedAsync(Script("browse.js"));
        foreach(var host in AdHosts)
        {
            core.AddWebResourceRequestedFilter("https://"+host+"/*",CoreWebView2WebResourceContext.All);
            core.AddWebResourceRequestedFilter("https://*."+host+"/*",CoreWebView2WebResourceContext.All);
        }
        core.WebResourceRequested+=(_,e)=>{
            if(Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u)&&BlockAd(view.Source?.Host,u.Host))
                e.Response=core.Environment.CreateWebResourceResponse(null,204,"No Content","Cache-Control: no-store");
        };
    }
}
