namespace DeepReadDuo.Core;

public sealed class WipeReturn
{
    // 国服双端团灭时记录到未命名的状态 4。只允许检查已经显示的确认框。
    public static bool CanInspect(int state,bool visible)=>state==2 || (state==4 && visible);

    public static bool ReturnPrompt(string text)
    {
        // 国服 Addon 119 使用陈述句，封锁说明另起一段。仅核对完整首行。
        var first=text.Trim().Split(['\r','\n'],2)[0].TrimEnd();
        return first is "即将回到“深读商客奇谭”的开始地点。" or
            "确定要回到“深读商客奇谭”的开始地点吗？" or "确定要回到“商客奇谭”的开始地点吗？";
    }
    public static bool FlowPrompt(string text,long now,long until)=>now<until && text.Trim()=="要进入到迷宫内部吗？";

    private bool wiped;
    private long next;
    public bool Recovering {get;private set;}
    public void Reset() { wiped=Recovering=false; next=0; }
    public bool Poll(long now,bool dead,bool confirmedBothDead,bool samePair)
    {
        if (!dead) { wiped=false; next=0; return false; }
        if (!samePair) return false;
        Recovering=true;
        // The other client may have already teleported by the time this dialog opens.
        if (!wiped && confirmedBothDead) { wiped=true; next=now+800; }
        if (!wiped || now<next) return false;
        next=now+1200;
        return true;
    }
}
