namespace AutoGATE;

// GATE types and forecast adapted from Puni.sh Saucy, see Saucy-LICENCE.txt.
internal enum Gate : byte { None, Bird = 1, Wind = 5, Leap = 6, Air = 7, Slice = 8 }

internal sealed class PresetLease
{
    private string? saved, applied;
    public bool Active => applied != null;
    public bool Apply(string preset, string? current, Func<string, bool> set)
    {
        if (Active) return current == applied;
        if (current != preset && !set(preset)) return false;
        saved = current;
        applied = preset;
        return true;
    }

    public bool Restore(string? current, Func<string?, bool> set)
    {
        // A manual change after entry belongs to the player.
        if (Active && current == applied && saved != applied && !set(saved)) return false;
        saved = applied = null;
        return true;
    }
}

internal static class Schedule
{
    public static string Label(this Gate g) => g switch
    {
        Gate.Air => "空军装甲驾驶员", Gate.Wind => "喷风中的幸存者",
        Gate.Slice => "必中一闪快刀斩魔", Gate.Bird => "小雏鸟的营救者",
        Gate.Leap => "虚景跳跳乐大挑战", _ => "未知"
    };

    public static Gate Predict(long slot)
    {
        var x = unchecked((uint)slot);
        x ^= x << 11;
        var roll = (x ^ (x >> 8)) % 100;
        return (slot / 1200 % 3) switch
        {
            0 => roll < 32 ? Gate.Air : roll < 65 ? Gate.Bird : Gate.Leap,
            1 => roll < 45 ? Gate.Wind : roll < 78 ? Gate.Slice : Gate.Air,
            _ => roll < 12 ? Gate.Slice : roll < 25 ? Gate.Leap : Gate.Air
        };
    }

    public static bool Open(Gate g, long age) => age >= 0 && age < (g switch
    {
        Gate.Wind or Gate.Slice => 115,
        Gate.Air or Gate.Leap or Gate.Bird => 595,
        _ => 0
    });

    public static bool MatchPrompt(Gate gate, string text) =>
        !text.Contains("规则") && !text.Contains("说明") && !text.Contains("组队") &&
        !text.Contains("放弃") && !text.Contains("退出") && !text.Contains("取消") &&
        !text.Contains("离开") && !text.Contains("传送") &&
        (text.Contains("参加机遇临门") || text.Contains("参与机遇临门") || gate switch
        {
            Gate.Air => text.Contains("空军装甲"),
            Gate.Leap => text.Contains("跳跳乐"),
            Gate.Bird => text.Contains("雏鸟"),
            Gate.Wind => text.Contains("喷风") || text.Contains("提丰"),
            Gate.Slice => text.Contains("快刀斩魔") || text.Contains("必中一闪"),
            _ => false
        });

    public static uint Actor(Gate g) => g switch
    {
        Gate.Bird => 1010447, Gate.Wind => 1010476, Gate.Slice => 1031796, Gate.Air or Gate.Leap => 1016306, _ => 0
    };

    // Only after an interaction with the current GATE's attendant.
    public static bool JoinChoice(Gate gate, string raw)
    {
        var s = string.Concat(raw.Where(c => !char.IsWhiteSpace(c))).TrimEnd('？','?','。','！','!');
        if (s=="要前往赛道吗") return gate==Gate.Leap;
        if (s=="要前往特设区域吗") return gate is Gate.Air or Gate.Leap or Gate.Bird;
        if (s is "要登上舞台吗" or "要登上舞台么" or "要前往舞台吗" or "要上舞台吗") return gate is Gate.Wind or Gate.Slice;
        if (Actor(gate) == 0 || new[]{"不想","不打算","不挑战","不接受","放棄","中止","结束","返回","离队","辞退","撤销","不参加","不参与","不报名","放弃","退出","离开","取消","规则","说明","了解","组队","邀请","支付","消耗","传送","拒绝","如何","什么","报酬"}.Any(s.Contains))
            return false;
        foreach (var other in new[]{Gate.Wind,Gate.Slice,Gate.Air,Gate.Leap,Gate.Bird})
            if (other != gate && (s.Contains(other.Label()) || other switch
            {
                Gate.Air=>s.Contains("空军装甲"), Gate.Leap=>s.Contains("跳跳乐"),
                Gate.Bird=>s.Contains("雏鸟"), Gate.Wind=>s.Contains("喷风") || s.Contains("提丰"),
                Gate.Slice=>s.Contains("快刀斩魔") || s.Contains("必中一闪"), _=>false
            }))return false;
        if(gate==Gate.Bird && (s is "要前往起点吗" or "要回到起点吗" or "要再次进行挑战吗" or "要再次挑战吗" or "要重新进行挑战吗" or "要重新挑战吗" or "要前往挑战地点吗" ||
            s.Contains("雏鸟") && (s.Contains("救") || s.Contains("帮助"))))return true;
        if (MatchPrompt(gate,s) && (s == gate.Label() || s.Contains("参加") || s.Contains("参与") || s.Contains("挑战") || s.Contains("报名"))) return true;
        foreach (var prefix in new[]{"是否要","是否","要","我要","我想",""})
        {
            if (!s.StartsWith(prefix)) continue;
            var action = s[prefix.Length..].TrimEnd('吗','呢');
            if (action is "进行游戏" or "开始游戏" or "加入挑战" or "参加比赛" or "开始比赛" or "进行比赛" or "接受报名" or "申请参加") return true;
            if (action is "参加" or "参与" or "报名" or "报名参加" or "接受挑战" or "挑战" or "报名挑战" or "报名参赛" or "参赛" or "进行挑战" or "开始挑战" or "参加挑战" or "参加机遇任务" or "参与机遇任务" or "报名参加机遇任务") return true;
        }
        return false;
    }

    public static bool OwnDialog(ulong npc, ulong target, long elapsed) =>
        npc != 0 && npc == target && elapsed is >= 0 and < 25;

    public static bool ContinuePrompt(ulong npc,ulong target,bool nearby,Gate joining,Gate live,string? previous,string? current) =>
        npc!=0 && npc==target && nearby && joining==live && previous!=null &&
        previous==current && JoinChoice(joining,previous);

    public static bool AirPop(Gate joining, long sinceConfirm, bool regular, uint territory, string name) =>
        joining == Gate.Air && sinceConfirm is >= 0 and < 60 && regular &&
        (territory is 832 or 1335 || territory == 0 && name.Contains("空军装甲"));

    public static bool DutyPop(Gate gate, long age, bool regular, uint territory, string name) =>
        AirPop(gate,age,regular,territory,name) ||
        gate == Gate.Leap && age is >= 0 and < 60 && regular && territory is 792 or 899 or 1098;
}

// A matching prompt can remain visible longer than the initial interaction window.
// Bind only the uninterrupted queue that follows it.
internal sealed class GateQueue
{
    private Gate gate;
    private long last;
    private bool queued;
    public void Clear() { gate=Gate.None; last=0; queued=false; }
    public void Observe(Gate current,long time)
    {
        if(current is not (Gate.Air or Gate.Leap)) return;
        gate=current; last=time; queued=false;
    }
    public bool Update(Gate current,long time,bool inQueue)
    {
        if(current!=gate || gate==Gate.None || time<last || time-last>=60 || queued && !inQueue)
        { Clear();return false; }
        if(!inQueue)return false;
        queued=true;last=time;
        return true;
    }

    public static bool Matches(Gate current,uint duty,uint zone,bool regular) => regular && current switch
    {
        Gate.Air => zone==832 && duty is >=640 and <=642 || zone==1335 && duty is >=1081 and <=1083,
        Gate.Leap => zone==792 && duty is >=600 and <=608 || zone==899 && duty is >=705 and <=713 ||
                     zone==1098 && duty is >=927 and <=935,
        _=>false
    };
}

internal sealed class Session
{
    public int? Held { get; private set; }
    public int Earned { get; private set; }
    public bool Running { get; private set; }
    public int Goal { get; private set; }
    public bool SessionGoal { get; private set; }

    public bool Start(int count, int goal, bool sessionGoal)
    {
        if (Running || count < 0 || goal <= 0) return false;
        Held = count;
        Goal = goal;
        SessionGoal = sessionGoal;
        Earned = 0;
        Running = sessionGoal || count < goal;
        return Running;
    }

    public bool Observe(int? count)
    {
        if (count is null or < 0) return false;
        if (Running && Held is int before) Earned += Math.Max(0, count.Value - before);
        Held = count;
        if (!Running || (SessionGoal ? Earned : count) < Goal) return false;
        Running = false;
        return true;
    }

    public void Stop() => Running = false;
}
