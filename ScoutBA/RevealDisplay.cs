namespace ScoutBA;

// Keep the deduction history separate from the lifetime of a visible marker.
internal sealed class RevealDisplay
{
    readonly Dictionary<int,long> lastSeen=[];
    readonly Dictionary<string,long> extraSeen=[];
    public string PortalText {get;private set;}="";
    long until;

    public void Reset()
    {
        lastSeen.Clear();
        extraSeen.Clear();
        PortalText="";
        until=0;
    }

    public void See(Site site,long now)
    {
        if(site.Kind==Kind.Portal && !lastSeen.ContainsKey(site.Id))
        {
            var zone=Array.Find(Points.Zones,z=>z.Key==site.Key);
            PortalText=$"发现传送门 · 一查{zone?.Name}房";
            until=now+10000;
        }
        lastSeen[site.Id]=now;
    }

    public bool ShowPortal(long now)=>now<until;
    public void SeeExtra(string key,long now)=>extraSeen[key]=now;
    public bool ShowExtra(string key,long now,bool hide)=>!hide && extraSeen.TryGetValue(key,out var t) && now-t<600;
    public bool Show(Site site,long now,bool hide)=>lastSeen.TryGetValue(site.Id,out var t) &&
        (site.Kind==Kind.Portal || (!hide && now-t<600));
}
