namespace PyrosBunny.Core;

// A sent command is not proof that the mount cast has finished.
internal sealed class MountRequest(ICoffers game, long started)
{
    // Called once on completion of a trip, never on idle ticks at home.
    public static void ArriveHome(ICoffers rider,Func<bool>? dismount)
    {
        if (rider.Mounted && !rider.Occupied && (dismount?.Invoke() ?? Random.Shared.Next(2)==0))
            rider.Dismount();
    }

    private long retryAt = long.MinValue;
    private int attempts;
    public bool Walking { get; private set; }
    // Recheck a stale mounted flag or an on-foot combat start, but respect
    // the normal walk fallback once repeated summon attempts have failed.
    private bool recheckRide;
    public bool NeedsRemount(bool combat) => recheckRide && !combat && !game.Mounted && !game.Occupied;
    public string Status { get; private set; } = "准备召唤随机坐骑。";

    public bool Ready(long now, bool inCombat=false)
    {
        if (game.Occupied) return false;
        if (game.Mounted) { recheckRide=true; return true; }
        if (inCombat)
        {
            recheckRide=true;
            Walking=true;
            return true;
        }
        recheckRide=false;
        if (now < retryAt) return false;
        if (attempts >= 3 || now-started >= 16000)
        {
            Walking=true;
            return true;
        }
        var result=game.Mount();
        if (result==UseResult.Wait)
        {
            Status="等待随机坐骑可用…";
            retryAt=now+400;
        }
        else
        {
            attempts++;
            retryAt=now+(result==UseResult.Sent ? 4500 : 1600);
            Status=result==UseResult.Sent ? $"正在召唤坐骑，等待骑乘确认（{attempts}/3）。" :
                "游戏未接受坐骑请求，稍后重试。";
        }
        return false;
    }
}
