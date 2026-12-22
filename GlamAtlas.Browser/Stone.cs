using Microsoft.Web.WebView2.WinForms;

sealed partial class Browser
{
    // Keep the site's live feed, its filters and its loaded pages while viewing a post.
    WebView2? stoneList;
    static bool IsStoneList(Uri? u)=>u?.Host=="ff14risingstones.web.sdo.com" &&
        u.Fragment.Split('?')[0].TrimEnd('/')=="#/glamour";
    bool IsStoneLink(Uri? from,Uri to)=>stoneList==null&&IsStoneList(from)&&
        to.Host==from!.Host&&Detail(to);

    async void OpenStone(Uri url)
    {
        var list=view;
        var page=new WebView2{Dock=DockStyle.Fill};
        stoneList=list;
        view=page;
        try
        {
            Controls.Add(page);
            page.BringToFront();
            list.Visible=false;
            await page.EnsureCoreWebView2Async(list.CoreWebView2.Environment);
            if(view!=page)return;
            page.ZoomFactor=list.ZoomFactor;
            await ConfigureView();
            if(view!=page)return;
            page.CoreWebView2.WindowCloseRequested+=(_,_)=>BeginInvoke((Action)(()=>{if(view==page)ReturnToStone();}));
            page.CoreWebView2.Navigate(url.AbsoluteUri);
        }
        catch(Exception ex)
        {
            if(IsDisposed||view!=page)return;
            ReturnToStone();
            note.Text="详情页打开失败，已保留原列表。"+ex.Message;
        }
    }
    void Back()
    {
        if(stoneList!=null && (view.CoreWebView2==null||!view.CanGoBack)){ReturnToStone();return;}
        view.GoBack();
    }
    bool ReturnToStone()
    {
        if(stoneList==null)return false;
        var page=view;
        view=stoneList;
        stoneList=null;
        generation++;
        images.Clear();
        view.Visible=true;
        Controls.Remove(page);
        page.Dispose();
        view.Focus();
        Text="幻化图鉴  ·  "+view.Source?.Host;
        note.Text="已回到之前浏览的位置。";
        return true;
    }
}
