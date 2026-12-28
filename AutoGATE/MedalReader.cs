using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    [DllImport("kernel32.dll",EntryPoint="ReadProcessMemory")]
    private static extern bool ReadOwnSnapshot(nint process,nint address,[Out] byte[] bytes,nuint size,out nuint read);
    private nint medalInstance;
    private double nextTable,clockEnd;
    private int[]? medalCounts;
    private readonly int[] gains=new int[4];
    private Dictionary<uint,byte>? confirmedTable;
    private double lastCountChange;
    private void ReadMedals(double now)
    {
        if(trophies.Length!=16)return;
        var game=EventFramework.Instance();
        if(game==null || game->DirectorModule.DirectorList.Count>3)return;
        var content=game->DirectorModule.ActiveContentDirector;
        if(content==null)return;
        if(medalInstance!=(nint)content)
        {
            medalInstance=(nint)content;
            confirmedTable=null;nextTable=clockEnd=0;medalCounts=null;Array.Clear(gains);
            foreach(var p in trophies)p.ResetPickup();
        }
        if(content->ContentTimeLeft is >0 and <=3600)clockEnd=now+content->ContentTimeLeft;
        if(confirmedTable==null && now>=nextTable)
        {
            nextTable=now+1;
            var buffer=new byte[8192];
            if(ReadOwnSnapshot(-1,(nint)content,buffer,(nuint)buffer.Length,out var count) && count==(nuint)buffer.Length)
                confirmedTable=MedalTable.Decode(buffer,trophies.Select(p=>p.Range.Id).ToHashSet());
            if(confirmedTable==null){trace.State("MEDAL_TABLE","附近对象回退",10);return;}
            foreach(var p in trophies)
            {
                p.Tier=confirmedTable.GetValueOrDefault(p.Range.Id);
                p.Listed=p.Tier!=0;
            }
            refreshTargets=true;
            trace.Event("MEDAL_TABLE",$"duty={trophyDuty} id:tier={string.Join(',',confirmedTable.Select(p=>$"{p.Key}:{p.Value}"))}");
        }
        if(confirmedTable==null)return;
        var need=new int[4];
        foreach(byte tier in confirmedTable.Values)need[tier]++;
        ref var list=ref ((Director*)content)->DirectorTodos;
        if(list.LongCount is <3 or >32){medalCounts=null;trace.State("MEDAL_NO_COUNTER",$"rows={list.LongCount}",15);return;}
        var counts=new int[]{0,-1,-1,-1};
        bool ambiguous=false;
        for(int i=0;i<list.LongCount;i++)
        {
            ref var row=ref list[i];
            if(!row.Enabled || row.CurrentCount<0 || row.CurrentCount>row.NeededCount)continue;
            int tier=MedalTable.TierForCount((int)row.NeededCount);
            if(tier==0)continue;
            if(counts[tier]!=-1)ambiguous=true;
            counts[tier]=(int)row.CurrentCount;
        }
        if(!ambiguous && counts.All(c=>c>=0))
        {
            if(medalCounts!=null)
                for(int j=1;j<=3;j++)
                    if(counts[j]>medalCounts[j])
                    {gains[j]+=counts[j]-medalCounts[j];lastCountChange=now;}
            if(medalCounts==null || !medalCounts.SequenceEqual(counts))
                trace.Event("MEDAL_COUNTS",$"gold={counts[1]} silver={counts[2]} bronze={counts[3]}");
            medalCounts=counts;
            if(now-lastCountChange>1)Array.Clear(gains);
            foreach(var p in trophies.Where(p=>p.Listed && !p.Visited).OrderByDescending(p=>p.Touch))
            {
                if(gains[p.Tier]>0 && now-p.Touch<1.3)
                {
                    gains[p.Tier]--;p.Visited=true;refreshTargets=true;
                    trace.Event("MEDAL_CONFIRM",$"id={p.Range.Id} tier={p.Tier}");
                }
                if(counts[p.Tier]>=need[p.Tier])p.Visited=true;
            }
            return;
        }
        medalCounts=null;
        trace.State("MEDAL_NO_COUNTER",$"rows={list.LongCount} ambiguous={ambiguous} partial={string.Join(',',counts)}",12);
    }
    private bool AwaitPickup(Trophy item,double t)
    {
        if(item.Visited || item.Probable)return false;
        if(medalCounts==null || !item.Listed)
        {
            trace.Event("MEDAL_ESTIMATE",$"id={item.Range.Id} source=position");
            item.Visited=true;return false;
        }
        if(item.Wait==0)item.Wait=t;
        if(t-item.Wait<.5){StopWalk();leapMessage="等待奖杯计数";return true;}
        item.Wait=0;item.Attempts++;item.Defer=item.Attempts>=2;refreshTargets=needsRoute=true;
        trace.Event("MEDAL_PENDING",$"id={item.Range.Id} attempts={item.Attempts}");
        return false;
    }
}
