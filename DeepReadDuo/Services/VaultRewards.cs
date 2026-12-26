using Dalamud.Plugin.Services;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System.Runtime.InteropServices;

namespace DeepReadDuo.Services;

// ChestItemIndex identifies the reward. The game command instead wants the current Loot.Items array index.
internal unsafe sealed class VaultRewards(ISigScanner scanner,RunDiagnostics trace)
{
    private delegate bool Submit(Loot* list,RollResult choice,uint index);
    private Submit? submit;
    private uint chest,first,second;
    private bool paired,failed;
    private long next;
    private readonly HashSet<uint> sent=[];
    public string Status { get; private set; }="";
    public bool Paired => paired;
    public bool Completed { get; private set; }
    public void Reset()
    {
        chest=first=second=0; paired=failed=Completed=false; sent.Clear(); next=0; Status="";
    }
    public static bool ConfirmedEmpty()
    {
        var loot=Loot.Instance();
        if(loot==null) return false;
        foreach(ref readonly var item in loot->Items)
            if(item.ItemId!=0) return false;
        return true;
    }
    public void Update(uint id,DuoConfig cfg,long now)
    {
        if(id is not (0 or 0xE0000000) && id!=chest) { Reset(); chest=id; }
        if(now<next || failed) return;
        next=now+300;
        var loot=Loot.Instance();
        if(loot==null) return;
        var items=loot->Items;
        // 即使大箱未提前登记（例如手动开箱或不同档位箱体），也从活跃战利品列表自动捕获唯一的双件共享箱。
        if(chest==0)
        {
            uint detected=0;
            var all=new List<(uint chest,uint index,uint item)>();
            foreach(ref readonly var item in items)
            {
                if(item.ItemId==0 || item.ChestObjectId is 0 or 0xE0000000) continue;
                if(detected==0) detected=item.ChestObjectId;
                else if(detected!=item.ChestObjectId) return;
                all.Add((item.ChestObjectId,item.ChestItemIndex,item.ItemId));
            }
            if(detected==0 || !Expedition.Pair(detected,all,out _,out _)) return;
            chest=detected;
            trace.Add(new("loot","adopted-chest",chest,Value:all.Count));
        }
        var rows=new List<(uint chest,uint index,uint item)>();
        foreach(ref readonly var item in items)
            if(item.ChestObjectId==chest && item.ItemId!=0) rows.Add((chest,item.ChestItemIndex,item.ItemId));
        if(trace.Enabled)
        {
            trace.Change("loot-count",new("loot","items",Value:rows.Count),now);
            foreach(ref readonly var item in items)
                if(item.ChestObjectId==chest && item.ItemId!=0)
                    trace.Change("loot/"+item.ChestItemIndex,new("loot",$"{item.RollState}/{item.RollResult}",item.ItemId,Value:item.ChestItemIndex),now);
        }
        if(!paired)
        {
            if(!Expedition.Pair(chest,rows,out first,out second))
            { Status="等待共享箱两份奖励"; return; }
            paired=true;
        }
        if(rows.Count==0) { Completed=true; Status="共享箱投点列表已清空"; return; }
        if(rows.Count>2 || rows.Any(r=>r.index!=first && r.index!=second)) { Status="奖励发生变化，请手动投点"; return; }
        Status="等待结算或手动投点";
        for(int i=0;i<items.Length;i++)
        {
            ref readonly var row=ref items[i];
            if(row.ChestObjectId!=chest || row.ItemId==0 || row.RollResult!=RollResult.UnAwarded ||
                sent.Contains(row.ChestItemIndex)) continue;
            var index=row.ChestItemIndex;
            var choice=Expedition.Resolve(index==first?cfg.FirstReward:cfg.SecondReward,
                row.RollState==RollState.UpToNeed,row.RollState is RollState.UpToNeed or RollState.UpToGreed,
                row.RollState is RollState.UpToNeed or RollState.UpToGreed or RollState.UpToPass);
            if(choice==RewardChoice.Manual) continue;
            var result=choice switch {RewardChoice.Need=>RollResult.Needed,RewardChoice.Greed=>RollResult.Greeded,
                RewardChoice.Pass=>RollResult.Passed,_=>RollResult.UnAwarded};
            try
            {
                submit??=Marshal.GetDelegateForFunctionPointer<Submit>(scanner.ScanText("41 83 F8 ?? 0F 83 ?? ?? ?? ?? 48 89 5C 24 08"));
                var itemId=row.ItemId;
                bool accepted=submit(loot,result,(uint)i);
                trace.Add(new("roll",choice.ToString(),itemId,To:index==first?"first":"second",Value:accepted?1:0));
                if(!accepted) { failed=true; Status="投点请求未接受，请手动确认"; return; }
                sent.Add(index); next=now+800;
                Status=$"第 {(index==first?1:2)} 份已提交 {choice}";
            }
            catch { trace.Add(new("roll","interface-failed")); failed=true; Status="投点接口不可用，请手动投点"; }
            return;
        }
    }
}