using System.Text.Json;

namespace GlamAtlas;

sealed record TemplatePiece(int Slot,uint ItemId,byte Stain,byte Stain2);
sealed record OutfitTemplate(string Name,TemplatePiece[] Pieces)
{
    public DateTimeOffset SavedAt { get; init; }=DateTimeOffset.Now;
    public static readonly string[] Slots=["MainHand","OffHand","Head","Body","Hands","Legs","Feet","Ears","Neck","Wrists","RFinger","LFinger"];
    public static readonly string[] Labels=["主手","副手","头部","身体","手部","腿部","脚部","耳部","颈部","腕部","右戒","左戒"];
    public static string Clean(string? name)
    {
        var value=(name??"").Replace("##","＃＃").Trim();
        if(value.Length is 0 or >100 || value.Any(char.IsControl))throw new InvalidDataException("请填写 1 至 100 字的模板名。");
        return value;
    }
    public void Check()
    {
        Clean(Name);
        if(Pieces is not {Length:>=1 and <=12} || Pieces.Any(p=>p==null||p.Slot is <0 or >=12||p.ItemId is 0 or >=1000000)
            || Pieces.DistinctBy(p=>p.Slot).Count()!=Pieces.Length)throw new InvalidDataException("模板为空、部位重复或物品编号无效。");
    }
    // Glamourer DesignBase accepts Base64-encoded UTF-8 JSON starting with '{'.
    public string Share()
    {
        Check();
        var equipment=Pieces.ToDictionary(p=>Slots[p.Slot],p=>new{p.ItemId,p.Stain,p.Stain2,Apply=true,ApplyStain=true});
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new{
            FileVersion=1,Equipment=equipment,GlamAtlasName=Name,
            Customize=new{ModelId=0,Race=new{Value=1,Apply=false},Clan=new{Value=1,Apply=false},
                Gender=new{Value=0,Apply=false},BodyType=new{Value=0,Apply=false}}
        }));
    }
    public static OutfitTemplate Parse(string input)
    {
        if(string.IsNullOrWhiteSpace(input)||input.Length>32768)throw new InvalidDataException("请复制一套模板的分享码。");
        using var doc=JsonDocument.Parse(Convert.FromBase64String(input.Trim()),new JsonDocumentOptions{MaxDepth=10});
        var root=doc.RootElement;
        if(root.GetProperty("FileVersion").GetInt32()!=1)throw new InvalidDataException("不支持该模板版本。");
        List<TemplatePiece> pieces=[];
        foreach(var entry in root.GetProperty("Equipment").EnumerateObject())
        {
            int slot=Array.IndexOf(Slots,entry.Name);
            var v=entry.Value;
            if(slot<0||!v.GetProperty("Apply").GetBoolean())continue;
            pieces.Add(new(slot,v.GetProperty("ItemId").GetUInt32(),v.GetProperty("Stain").GetByte(),v.GetProperty("Stain2").GetByte()));
        }
        var result=new OutfitTemplate(root.TryGetProperty("GlamAtlasName",out var n)?Clean(n.GetString()):"导入模板",pieces.OrderBy(p=>p.Slot).ToArray());
        result.Check();
        return result;
    }
}

sealed class TemplateStore(string path)
{
    public OutfitTemplate[] Items {get;private set;}=[];
    public void Load()
    {
        if(!File.Exists(path))return;
        var items=JsonSerializer.Deserialize<OutfitTemplate[]>(File.ReadAllBytes(path))??throw new InvalidDataException();
        foreach(var t in items)t.Check();
        Items=items;
    }
    public void Commit(OutfitTemplate[] next)
    {
        foreach(var t in next)t.Check();
        File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(next));
        if(File.Exists(path))File.Replace(path+".tmp",path,path+".bak");
        else File.Move(path+".tmp",path);
        Items=next;
    }
    public int Add(IEnumerable<OutfitTemplate> incoming)
    {
        var added=new List<OutfitTemplate>();
        foreach(var t in incoming)
            if(!Items.Concat(added).Any(old=>old.Name==t.Name&&old.Pieces.SequenceEqual(t.Pieces)))added.Add(t);
        if(added.Count>0)Commit([..added,..Items]);
        return added.Count;
    }
}
