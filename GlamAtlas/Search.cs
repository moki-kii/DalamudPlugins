namespace GlamAtlas;

record Search(int Site,string? DetailUrl=null)
{
    public string Url()=>DetailUrl!=null && Web.Detail(DetailUrl) && Web.Site(DetailUrl)==Site ? DetailUrl : Web.Home[Site];
}
partial class Catalog
{
    public Dictionary<string,string> Translations(int site)
    {
        var map=new Dictionary<string,string>();
        foreach(var (key,g) in byName)
            if(g!=null && g.Name!="" && key==Key(site==1?g.English:g.Japanese)) map[key]=g.Name;
        return map;
    }
}

