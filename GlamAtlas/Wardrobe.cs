using System.Text.Json;

namespace GlamAtlas;

sealed record Stock(HashSet<uint> Items,DateTimeOffset Time);
sealed class RetainerStock
{
    public string Name { get; set; }="";
    public Stock? Inventory { get; set; }
    public Stock? Equipment { get; set; }
}
sealed class Wardrobe
{
    public HashSet<uint> Dresser { get; set; }=[];
    public HashSet<uint> Cabinet { get; set; }=[];
    public DateTimeOffset? DresserTime { get; set; }
    public DateTimeOffset? CabinetTime { get; set; }

    public static uint BaseId(uint id)=>id is >=1_000_000 and <1_500_000 ? id-1_000_000 : id;
    public bool Update(HashSet<uint>? dresser,HashSet<uint>? cabinet, bool firstDresser,bool firstCabinet)
    {
        bool changed=false;
        if(dresser!=null && (firstDresser || !Dresser.SetEquals(dresser)))
        {
            Dresser=dresser;
            DresserTime=DateTimeOffset.Now;
            changed=true;
        }
        if(cabinet!=null && (firstCabinet || !Cabinet.SetEquals(cabinet)))
        {
            Cabinet=cabinet;
            CabinetTime=DateTimeOffset.Now;
            changed=true;
        }
        return changed;
    }
    public Stock? Saddle { get; set; }
    public Stock? Premium { get; set; }
    public Dictionary<ulong,RetainerStock> Retainers { get; set; }=[];

    // null means the server has not supplied the full container. An empty set is a real snapshot.
    static Stock? Merge(Stock? previous,HashSet<uint>? items,bool first)
        =>items==null || (!first && previous!=null && previous.Items.SetEquals(items))
            ? previous : new Stock(items,DateTimeOffset.Now);

    public bool UpdateBags(HashSet<uint>? normal,HashSet<uint>? extra,bool firstNormal,bool firstExtra)
    {
        var a=Merge(Saddle,normal,firstNormal);
        var b=Merge(Premium,extra,firstExtra);
        var changed=a!=Saddle||b!=Premium;
        Saddle=a;
        Premium=b;
        return changed;
    }
    public bool UpdateRetainer(ulong id,string name,HashSet<uint>? inventory,HashSet<uint>? equipment,bool first)
    {
        if(id==0||inventory==null||string.IsNullOrWhiteSpace(name))return false;
        if(!Retainers.TryGetValue(id,out var entry))Retainers[id]=entry=new();
        var a=Merge(entry.Inventory,inventory,first);
        var b=Merge(entry.Equipment,equipment,first);
        var changed=entry.Name!=name||a!=entry.Inventory||b!=entry.Equipment;
        entry.Name=name;
        entry.Inventory=a;
        entry.Equipment=b;
        return changed;
    }
    public string? Location(uint id,HashSet<uint> bag)
    {
        List<string> found=[];
        if(bag.Contains(id))found.Add("随身装备、背包或兵装库");
        if(Dresser.Contains(id))found.Add("投影台");
        if(Cabinet.Contains(id))found.Add("收藏柜");
        if(Saddle?.Items.Contains(id)==true)found.Add("陆行鸟鞍囊");
        if(Premium?.Items.Contains(id)==true)found.Add("扩容鞍囊");
        foreach(var entry in Retainers.Values)
        {
            if(entry.Inventory?.Items.Contains(id)==true)found.Add("雇员 · "+entry.Name);
            if(entry.Equipment?.Items.Contains(id)==true)found.Add("雇员穿戴 · "+entry.Name);
        }
        return found.Count==0?null:string.Join("\n",found);
    }
    public static string FileFor(string folder,ulong cid)=>Path.Combine(folder,$"wardrobe-{cid:X16}.json");
    public static Wardrobe Load(string file)=>File.Exists(file)?JsonSerializer.Deserialize<Wardrobe>(File.ReadAllText(file))??new():new();
    public void Save(string file)
    {
        File.WriteAllText(file+".tmp",JsonSerializer.Serialize(this));
        File.Move(file+".tmp",file,true);
    }
}
