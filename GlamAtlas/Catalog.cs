using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlamAtlas;

record Gear(uint Id, string Name, string English, string Japanese, string Source,int Slot=0,string[]? Dyes=null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string ListLine => Label+(Dyes is {Length:>0}?"  ·  "+string.Join(" / ",Dyes):"");
    public string Label => Name.Length > 0 ? Name : English + "（暂无国服名）";
}

record Page(string Title, string Url, string Text, string[]? Images = null);
record Look(string Title, string Url, int Race, int Sex, Gear[] Items, string[] Images)
{
    public int Site => Web.Site(Url);
    public bool Matches(int site, int race, int sex, string query) =>
        (site == 0 || Site == site) && (race == 0 || Race == race) && (sex == 0 || Sex == sex)
        && query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(q =>
            Items.Any(g => g.Id.ToString() == q || (g.Dyes?.Any(d=>d.Contains(q))??false) || new[]{g.Name,g.English,g.Japanese}
                .Any(s => Catalog.Key(s).Contains(Catalog.Key(q)))));
}

partial class Catalog
{
    public static readonly string[] Races = ["全部种族","人族","精灵族","猫魅族","拉拉菲尔族","鲁加族","敖龙族","硌狮族","维埃拉族"];
    public static readonly string[] Sexes = ["全部性别","男","女"];
    static readonly string[] Aliases = ["","Highlander|Hyur|ヒューラン|人族","Elezen|エレゼン|精灵族","Miqo'te|ミコッテ|猫魅族",
        "Lalafell|ララフェル|拉拉菲尔族","Roegadyn|ルガディン|鲁加族","Au Ra|アウラ|敖龙族","Hrothgar|ロスガル|硌狮族","Viera|ヴィエラ|维埃拉族"];
    readonly Dictionary<string, Gear?> byName = [];
    public static string Key(string s) => s.Normalize(NormalizationForm.FormKC).Replace('’','\'').Replace(" ","").Replace("\u00ad","").ToUpperInvariant();
    static Stream Resource(string file) => typeof(Catalog).Assembly.GetManifestResourceStream("GlamAtlas."+file)!;
    public static Page[] Examples()
    {
        using var stream = Resource("starter.json");
        return JsonSerializer.Deserialize<Page[]>(stream)!;
    }
    public readonly Dictionary<string,string> Dyes=[];
    public Catalog()
    {
        using var colors=Resource("dyes.json");
        foreach(var (raw,cn) in JsonSerializer.Deserialize<Dictionary<string,string>>(colors)!)
        {
            Dyes[Key(raw)]=cn;
            Dyes[Key(cn)]=cn;
        }
        using var accessories=Resource("accessories.json");
        foreach(var a in JsonSerializer.Deserialize<string[][]>(accessories)!)
        {
            var accessory=new Gear(0,a[0],a[1],a[2],a[3]=="Ornament"?"时尚配饰":"面部配饰",a[3]=="Ornament"?100:101);
            foreach(var name in a[..3].Where(n=>n.Length>0))byName[Key(name)]=accessory;
        }
        using var reader = new StreamReader(new GZipStream(Resource("gear.gz"),CompressionMode.Decompress));
        while (reader.ReadLine() is { } line)
        {
            var r=line.Split('\t');
            var gear=new Gear(uint.Parse(r[0]),r[1],r[2],r[3],r[4],int.Parse(r[5]));
            foreach(var name in r[1..4].Where(n=>n.Length>0))
            {
                var key=Key(name);
                if(byName.TryGetValue(key,out var old) && old?.Id!=0 && old != gear) byName[key]=null;
                else byName[key]=gear;
            }
        }
    }
    public Look Parse(Page p)
    {
        if (p.Text is null || p.Text.Length>500000 || p.Title is null) throw new Exception("页面内容无效");
        var body=p.Text.Split(["相关推荐","OTHER POSTS","Similar Glamours","More from this creator"],StringSplitOptions.None)[0];
        var start=Math.Max(body.LastIndexOf("Photo by",StringComparison.OrdinalIgnoreCase),body.LastIndexOf("摄影者",StringComparison.Ordinal));
        if(start>=0) body=body[start..];
        var model=Regex.Match(body,@"(?i)(?:\bModel\b|模特)([\s\S]{0,85}?)(?:Intended for|适用职业|适用性别|Fits|Level to Equip|$)");
        var tags=Key(model.Success ? model.Groups[1].Value : body);
        var race=Enumerable.Range(1,8).Where(i=>Aliases[i].Split('|').Any(a=>tags.Contains(Key(a)))).ToArray();
        var rawTags=model.Success ? model.Groups[1].Value : body;
        bool female=Regex.IsMatch(rawTags,@"(?i)\bFemale\b|女性|♀|(?:^|\s|族|：)女(?:$|\s)");
        bool male=Regex.IsMatch(rawTags,@"(?i)\bMale\b|男性|♂|(?:^|\s|族|：)男(?:$|\s)");
        var gear=new List<Gear>();
        int current=-1;
        foreach(var line in body.Replace("  ·  ","\n").Split(['\n','\r','\t','|','⬤','◯','●','○'],StringSplitOptions.RemoveEmptyEntries))
        {
            var s=line.Trim();
            if(s.Length>160 || s.Length==0) continue;
            var name=Regex.Replace(s,@"^(頭防具|胴防具|手防具|脚防具|足防具|头部|身体|手部|腿部|脚部|HEAD|BODY|HANDS|LEGS|FEET)[\s:：]+","");
            if((byName.GetValueOrDefault(Key(s)) ?? byName.GetValueOrDefault(Key(name))) is Gear g)
            {
                current=gear.FindIndex(x=>x.Id==g.Id && x.Name==g.Name);
                if(current<0){current=gear.Count;gear.Add(g);}
                continue;
            }
            if(Regex.IsMatch(s,@"^(头部|上衣|身体|手部|腿部|脚部|主手|副手|耳坠|项链|手镯|戒指|头防具|頭防具|胴防具|手防具|脚防具|足防具|HEAD|BODY|HANDS|LEGS|FEET|WEAPON)$"))current=-1;
            if(current<0)continue;
            var parts=Regex.Split(s,@"[ /　]+");
            if(Dyes.ContainsKey(Key(s)))parts=[s];
            foreach(var part in parts)
            {
                if(!Dyes.TryGetValue(Key(part),out var dye))continue;
                var item=gear[current];
                if(item.Dyes is not {Length:>=2}) gear[current]=item with {Dyes=[..item.Dyes??[],dye]};
            }
        }
        if(gear.Count==0) throw new Exception("未识别到装备，请复制作品详情中的装备名，每行一件。");
        var images=(p.Images??[]).Where(x=>Web.Image(x)||Web.Local(x)).Distinct().Take(12).ToArray();
        var title=p.Title.Replace("##","＃＃").Replace('\n',' ').Replace('\r',' ').Trim();
        if(title.Length==0) title=gear[0].Label;
        return new(title[..Math.Min(100,title.Length)],Web.Site(p.Url) is 1 or 2 or 3?p.Url:"",
            race.Length==1?race[0]:0,male==female?0:female?2:1,gear.Take(20).ToArray(),images);
    }
}

static class Web
{
    public static readonly string[] Sites=["全部来源","EC","MIRAPRI","石之家","文本"];
    public static readonly string[] Home=["","https://ffxiv.eorzeacollection.com/glamours","https://mirapri.com/","https://ff14risingstones.web.sdo.com/pc/index.html#/glamour"];
    static string Host(string s) => Uri.TryCreate(s,UriKind.Absolute,out var u) && u.Scheme=="https" && u.IsDefaultPort && u.UserInfo=="" ? u.IdnHost : "";
    public static int Site(string s) => Host(s) switch {
        "ffxiv.eorzeacollection.com"=>1, "mirapri.com" or "www.mirapri.com"=>2,
        "ff14risingstones.web.sdo.com" or "www.ffxivsc.cn" or "ffxivsc.cn"=>3, _=>string.IsNullOrEmpty(s)?4:0};
    public static bool Detail(string url)=>Regex.IsMatch(url,@"\Ahttps://(mirapri\.com/\d+/?|ffxiv\.eorzeacollection\.com/glamour/\d+(/[^?#]*)?|ff14risingstones\.web\.sdo\.com/pc/index\.html#/glamour/detail/\d+/?)\z");
    public static string Cache=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlamAtlas","Previews");
    public static bool Local(string s)=>s!=null && Regex.IsMatch(s,@"\A[a-f0-9]{64}\.jpg\z");
    public static bool Image(string s) => Host(s) is "ffxiv.eorzeacollection.com" or "mirapri.com" or "assets.mirapri.com"
        or "cdn.eorzeacollection.com" or "ff14risingstones.web.sdo.com" or "risingstones.web.sdo.com" or "ff14risingstones.oss-cn-shanghai.aliyuncs.com";
    static IEnumerable<string> Links(string html,string url,string pattern)
    {
        foreach(Match m in Regex.Matches(html,pattern,RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)))
            if(Uri.TryCreate(new Uri(url),WebUtility.HtmlDecode(m.Groups[1].Value),out var u)) yield return u.AbsoluteUri;
    }
    public static string[] Posts(string html,string url) =>
        Links(html,url,"""(?:href|data-url|data-href)\s*=\s*["']([^"'<>]+)""")
        .Where(x=>Site(x)==Site(url) && Regex.IsMatch(new Uri(x).AbsolutePath,Site(url)==1?@"^/glamour/\d+":@"^/\d+/?$"))
        .Distinct().Take(10).ToArray();
    public static Page Extract(string html,string url)
    {
        html=Regex.Replace(html,@"(?is)<(script|style|form|nav)\b[^>]*>.*?</\1>","",RegexOptions.None,TimeSpan.FromSeconds(2));
        var title=Regex.Match(html,@"(?is)<title[^>]*>([^<]+)").Groups[1].Value;
        var images=Links(html,url,"""(?:src|href|content|data-src)\s*=\s*["']([^"'<>]+)""")
            .Where(x=>Image(x) && Regex.IsMatch(x,@"(?i)/glamours?/|/uploads/photo/|/glamour-images/"))
            .Where(x=>Regex.IsMatch(x,@"(?i)\.(png|jpe?g|webp)(\?|$)"));
        if(Site(url)==1)
        {
            // Raw HTML has no rendered gallery context. Require a matching post ID.
            var id=Regex.Match(new Uri(url).AbsolutePath,@"^/glamour/(\d+)(?:/|$)").Groups[1].Value;
            images=images.Where(x=>id.Length>0 &&
                Regex.IsMatch(new Uri(x).AbsolutePath,@"/(?:glamours?|glamour-images)/"+id+@"(?=[/_.-]|$)",RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(x,"avatar|portrait|profile|thumb|creator|author",RegexOptions.IgnoreCase));
        }
        return new(WebUtility.HtmlDecode(title),url,WebUtility.HtmlDecode(Regex.Replace(html,"<[^<>]*>","\n")),images.Distinct().Take(12).ToArray());
    }
}


