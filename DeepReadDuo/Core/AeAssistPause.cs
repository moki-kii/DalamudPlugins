namespace DeepReadDuo.Core;

// AEAssist4 shares one deadline across IPC clients. EndNoCasting would also clear other clients' requests.
internal sealed class AeAssistPause(Func<bool?> active, Func<float,bool> trigger)
{
    private long next;
    public string Status { get; private set; } = "";

    public void Sync(bool requested,long now)
    {
        if (!requested) { next=0; Status=""; return; }
        if (now<next) return;
        next=now+250;
        try
        {
            Status=active() switch
            {
                null=>"",
                false=>"AEAssist4 自动循环未运行",
                true=>trigger(0.6f) ? "AEAssist4 已请求禁读条" : "AEAssist4 禁读条接口不可用"
            };
        }
        catch
        {
            Status="AEAssist4 接口调用失败";
            next=now+1000;
        }
    }
}
