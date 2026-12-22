sealed partial class Browser
{
    Rectangle? atlas;
    Rectangle clipped;

    internal static Rectangle Overlap(Rectangle browser,Rectangle panel)
    {
        var r=Rectangle.Intersect(browser,panel);
        if(r.Width<=0||r.Height<=0)return Rectangle.Empty;
        r.Offset(-browser.Left,-browser.Top);
        return r;
    }

    // The atlas is drawn in the game's backbuffer. Expose just that part of the
    // independent browser, so the rest of the page stays visible and clickable.
    void ApplyOverlap(bool gameActive)
    {
        if(sizing || IsDisposed)return;
        var cut=gameActive&&pin.Checked&&atlas is {} panel?Overlap(Bounds,panel):Rectangle.Empty;
        if(clipped==cut)return;
        clipped=cut;
        if(cut.IsEmpty){Region=null;return;}
        var region=new Region(new Rectangle(Point.Empty,Size));
        region.Exclude(cut);
        Region=region;
    }
    void ResetOverlap()
    {
        atlas=null;
        ApplyOverlap(false);
    }
    void PanelCommand(string line)
    {
        if(line is "@clear" or "@show")
        {
            ResetOverlap();
            if(line=="@show")
            {
                if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
                Activate();
                UpdatePin();
            }
            return;
        }
        var parts=line.Split(' ');
        if(parts.Length!=5 || parts[0] is not ("@front" or "@move") || !pin.Checked)return;
        if(parts[0]=="@move"&&atlas==null)return;
        if(!int.TryParse(parts[1],out int x)||!int.TryParse(parts[2],out int y)||
           !int.TryParse(parts[3],out int w)||!int.TryParse(parts[4],out int h)||w<=0||h<=0)return;
        atlas=new Rectangle(x,y,w,h);
        UpdatePin();
    }
}
