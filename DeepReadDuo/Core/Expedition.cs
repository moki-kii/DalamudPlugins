namespace DeepReadDuo.Core;

public enum RewardChoice { Manual, Need, Greed, Pass }
public enum PersonalChestStep { Wait, Interact, Confirm, Complete }
public enum Room { Unknown, Start, Pari, Sword, Sea, Vault }
public sealed record RoomInfo(Room Id,Planar Gate,BossProfile? Boss,uint Chest,Planar Box,string[] Labels)
{
    public uint Flow=>Id switch {
        Room.Start=>0x1EBFADu,
        Room.Pari=>(uint)Encounters.Pari.OID.AetherialFlow,
        Room.Sword=>(uint)Encounters.Sword.OID._Gen_AetherialFlow,
        Room.Sea=>(uint)Encounters.Sea.OID._Gen_AetherialFlow,
        _=>0
    };
    // 个人箱只看本轮领取记录、宝箱状态及本机交互结果。门或投票书先出现不代表开过箱。
    public PersonalChestStep PersonalChest(bool claimed,bool present,bool opened,bool clicked,long now,long retryAt)
    {
        if (Chest==0 || claimed) return PersonalChestStep.Complete;
        if (present) return opened ? PersonalChestStep.Confirm : PersonalChestStep.Interact;
        return clicked && now>=retryAt ? PersonalChestStep.Confirm : PersonalChestStep.Wait;
    }
    public Planar Entry => new(Gate.X,Gate.Z+13);
    public bool Contains(Planar p) => Boss==null ? p.DistanceTo(Gate)<(Id==Room.Start?30:17) :
        p.Inside(Boss,-2) || Math.Abs(p.X-Gate.X)<9 && p.Z-Gate.Z is >=19 and <38;
}

public static class Expedition
{
    public const uint Book=(uint)Encounters.Pari.OID.TheMerchantsTaleAbridged;
    public const uint Shared=0x7A2;
    public static readonly Planar BigBox=new(-513.5f,871);
    public static readonly RoomInfo[] Rooms=[
        new(Room.Start,new(-583.3f,754.6f),null,0,default,[]),
        new(Room.Pari,new(-760,-805),BossCatalog.Pari,0x79F,new(-760,-801),["睡火之间","火仙女佩莉"]),
        new(Room.Sword,new(170,-815),BossCatalog.Swordmaster,0x7A1,new(170,-810),["刚剑试炼场","剑术大师"]),
        new(Room.Sea,new(375,530),BossCatalog.Darya,0x7A0,new(375,534),["人鱼的石舞台","人鱼达莉娅"]),
        new(Room.Vault,new(-515,871),null,0x79D,new(-516.5f,871),["宝物库","宝库","领取报酬","领取奖励","宝箱房间"])
    ];
    public static RoomInfo? Locate(Planar p)=>Rooms.FirstOrDefault(r=>r.Contains(p));

    // Only the final room can finish with the original duo's other member already gone.
    public static bool VaultRosterReady(ulong local, ulong boundLocal, ulong boundPartner, ulong visiblePartner, int count)
        => local!=0 && count<=2 && (boundLocal==0 || boundLocal==local) &&
           (visiblePartner!=0 ? visiblePartner!=local && (boundPartner==0 || visiblePartner==boundPartner)
                              : boundLocal==local && boundPartner!=0 && boundPartner!=local);

    // Empty means the game supplied a readable loot list containing no pending items.
    // The second player can miss the short two-item window while opening their personal chest.
    public static bool VaultReadyToLeave(bool personal, bool shared, bool pairedAndCleared, bool empty, long now, ref long emptySince)
    {
        if (!personal || !shared || !empty) { emptySince=0; return false; }
        if (emptySince==0) emptySince=now;
        return now-emptySince >= (pairedAndCleared ? 2500 : 10000);
    }

    public static int Vote(IEnumerable<string> labels,HashSet<Room> done)
    {
        var options=labels.ToArray();
        foreach(var r in Rooms.Skip(1))
        {
            if(done.Contains(r.Id)) continue;
            if(r.Id==Room.Vault && !Rooms.Where(q=>q.Boss!=null).All(q=>done.Contains(q.Id))) return -1;
            var matches=Enumerable.Range(0,options.Length).Where(i=>r.Labels.Any(options[i].Contains)).ToArray();
            if(matches.Length>1) return -1;
            if(matches.Length==1) return matches[0];
        }
        return -1;
    }

    public static RewardChoice Resolve(RewardChoice choice,bool need,bool greed,bool pass) =>
        choice switch {
            RewardChoice.Need when need=>choice,
            RewardChoice.Greed when greed=>choice,
            RewardChoice.Pass when pass=>choice,
            _=>RewardChoice.Manual
        };
    public static bool Pair(uint chest,IReadOnlyList<(uint chest,uint index,uint item)> rows,out uint first,out uint second)
    {
        first=second=0;
        if(chest is 0 or 0xE0000000) return false;
        var ids=rows.Where(x=>x.chest==chest && x.item!=0).Select(x=>x.index).Order().ToArray();
        if(ids.Length!=2 || ids[0]==ids[1] || ids[1]>255) return false;
        first=ids[0]; second=ids[1]; return true;
    }
}