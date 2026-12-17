namespace PyrosBunny.Core;

internal readonly record struct Shards(int Healing,int Protective)
{
    public Shards GainFrom(Shards before) =>
        new(Math.Max(0,Healing-before.Healing),Math.Max(0,Protective-before.Protective));
}

[Serializable]
public sealed class LootStats
{
    public long Bronze {get;set;}
    public long Silver {get;set;}
    public long Gold {get;set;}
    public long Healing {get;set;}
    public long Protective {get;set;}

    internal string Record(Coffer chest,Shards? gain)
    {
        switch(chest.Kind)
        {
            case 2009530: Gold++; break;
            case 2009531: Silver++; break;
            case 2009532: Bronze++; break;
            default: throw new ArgumentOutOfRangeException(nameof(chest));
        }
        var detail="碎晶数量未能确认";
        if (gain is { } items)
        {
            Healing+=items.Healing;
            Protective+=items.Protective;
            detail=$"治愈碎晶 +{items.Healing}，守势碎晶 +{items.Protective}";
        }
        return $"[南兔] 本次开启{chest.Name}宝箱，{detail}。累计 {Bronze+Silver+Gold} 箱。";
    }
}
