using System.Numerics;

namespace ScoutBA;

internal sealed class ChestTracker
{
    // LVD_zone_PB PopRange positions are reference points only. A room needs a live object.
    internal static readonly (string Key,Vector3 Position)[] References=[
        ("IceRoom1",new(-62.20758f,80.00002f,262.209f)),
        ("WaterRoom1",new(-98.60757f,80.17449f,368.509f)),
        ("LightningRoom1",new(-37.38323f,79.99996f,274.7631f)),
        ("WindRoom1",new(5.187171f,79.99995f,353.2732f)),
        ("FireRoom1",new(69.1339f,79.99998f,274.8291f)),
        ("EarthRoom1",new(26.83414f,80.00006f,353.1476f))
    ];
    static readonly Zone[] Rooms=References.Select(r=>Points.Zones.Single(z=>z.Key==r.Key)).ToArray();
    public sealed record Seen(string Room,Vector3 Position,bool Targetable,long SeenAt);
    public readonly Dictionary<string,Seen> Records=[];
    public static bool InArea(Vector3 p)=>Math.Abs(p.Y-80)<8 && p.X is >-126 and <94 && p.Z is >227 and <400;
    public static bool ChestName(string name)=>name.Contains("宝箱") || name.Contains("寶箱") ||
        name.Contains("Treasure Coffer",StringComparison.OrdinalIgnoreCase) || name.Contains("Treasure Chest",StringComparison.OrdinalIgnoreCase);
    public void Observe(Vector3 position,bool targetable,long now)
    {
        int i=Array.FindIndex(Rooms,z=>z.Contains(position));
        if(i<0)return;
        var room=Rooms[i];
        if(Records.TryGetValue(room.Key,out var old) && old.SeenAt==now &&
           (old.Targetable!=targetable ? old.Targetable :
            Survey.Distance(old.Position,References[i].Position)<=Survey.Distance(position,References[i].Position)))return;
        Records[room.Key]=new(room.Name,position,targetable,now);
    }
    public void Expire(long now)
    {
        foreach(var pair in Records.Where(pair=>now-pair.Value.SeenAt>120000).ToArray())
            Records.Remove(pair.Key);
    }
}
