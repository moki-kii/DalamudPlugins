using System.Numerics;

namespace PyrosBunny.Core;

// Both ends are inclusive. A lead longer than a full spawn cycle has no effect.
internal readonly record struct ReturnLeadRange
{
    public const int DefaultMin=30, DefaultMax=180, Limit=600;
    public int Min { get; }
    public int Max { get; }

    public ReturnLeadRange(int first,int second)
    {
        Min=Math.Clamp(Math.Min(first,second),0,Limit);
        Max=Math.Clamp(Math.Max(first,second),0,Limit);
    }

    public int Pick(Random random)=>Min==Max ? Min : random.Next(Min,Max+1);
}

// Use one clock for all deadlines. Only consult server time when translating the FATE start.
internal sealed class SouthTiming(Random? random=null,Func<ReturnLeadRange>? returnRange=null,Func<bool>? useWestTransit=null,bool north=false)
{
    // Shortest observed start-to-start intervals, not server guarantees.
    public const int SouthSeconds=638, NorthSeconds=636;
    private readonly int cycleSeconds=north ? NorthSeconds : SouthSeconds;
    private int? leadSeconds;
    // One draw per FATE, shared by previews, repairs and replans.
    public int LeadSeconds=>leadSeconds??=(returnRange?.Invoke() ??
        new ReturnLeadRange(ReturnLeadRange.DefaultMin,ReturnLeadRange.DefaultMax)).Pick(random ?? Random.Shared);
    private long? nextSpawn, currentRound;
    private long lastSample, lastObserved;
    private long? observedStart;
    public long? RecentStart(long now)=>now-lastObserved is >=0 and <=2000 ? observedStart : null;
    private Vector3 lastPosition;
    private readonly Queue<float> speeds=new();
    public long? Due=>currentRound==nextSpawn ? currentRound : null;
    public long? PredictedNext=>nextSpawn;
    public float RideSpeed=>speeds.Count>=5 ? speeds.Order().ElementAt(speeds.Count/2) : 10f;

    public int EstimatedReturnSeconds(Vector3 player, bool north)
    {
        if (north && useWestTransit?.Invoke() == true && NorthRoutePlan.ShouldReturnViaA10(player))
        {
            var leg1 = Vector3.Distance(player, NorthRoutePlan.Northwest);
            return (int)Math.Ceiling((leg1 * 1.25f + 323f) / Math.Max(7f, RideSpeed)) + 15 + 45;
        }
        var home = north ? Hunt.NorthSpawn : Hunt.ReturnCenter;
        var distance = Vector3.Distance(player, home);
        return (int)Math.Ceiling(distance * 1.35f / Math.Max(7f, RideSpeed)) + 45;
    }

    public long? ReturnBufferSeconds(Vector3 player, long now, bool north) =>
        Due is long due ? (due - now) / 1000L - EstimatedReturnSeconds(player, north) : null;

    public bool MustReturnForSpawn(Vector3 player, long now, bool north) =>
        Due is long due && now >= due - EstimatedReturnSeconds(player, north) * 1000L;

    public void Reset()
    {
        nextSpawn=currentRound=observedStart=null;
        leadSeconds=null;
        speeds.Clear();
        lastSample=0;
    }

    public void Observe(long now,long unixSeconds,long startEpoch,int duration,long remaining)
    {
        observedStart=null;
        var elapsed=unixSeconds-startEpoch;
        if (startEpoch<=0 || elapsed is <0 or >3600)
        {
            if (duration<=0 || remaining<=0 || remaining>duration) { nextSpawn=null; return; }
            elapsed=duration-remaining;
        }
        lastObserved=now;
        observedStart=now-elapsed*1000;
        if (elapsed>=cycleSeconds) { nextSpawn=null; return; }
        var predicted=now+(cycleSeconds-elapsed)*1000;
        if (nextSpawn==null || Math.Abs(nextSpawn.Value-predicted)>3000) nextSpawn=predicted;
    }

    // A later spawn cannot postpone an old chest's departure by another cycle.
    public void GotBunny(long now)
    {
        var due=nextSpawn>now ? nextSpawn : null;
        if (due!=currentRound) leadSeconds=null;
        currentRound=due;
        speeds.Clear();
        lastSample=0;
    }

    public void Sample(long now,Vector3 player,bool riding)
    {
        if (!riding) { lastSample=0; return; }
        var dt=now-lastSample;
        if (lastSample!=0 && dt<400) return;
        if (lastSample!=0 && dt<=1000)
        {
            var speed=Locator.Horizontal(player-lastPosition)*1000/dt;
            if (speed is >=7 and <=22)
            {
                if (speeds.Count>=81) speeds.Dequeue();
                speeds.Enqueue(speed);
            }
        }
        lastPosition=player;
        lastSample=now;
    }
}

// Preview the route without issuing a movement command. A failed preview never blocks a normal return.
internal sealed class ReturnPlan(INavmesh mesh,SouthTiming timing,Vector3 origin,Vector3 home,long due,long started,float extraMeters=0,int extraSeconds=0)
{
    private readonly CancellationTokenSource cancel=new();
    private Task<List<Vector3>>? preview;
    private readonly Vector3 from=Navigation.ReturnStart(origin);
    public long? Depart { get; private set; }
    public long Due=>due;
    public int LeadSeconds { get; }=timing.LeadSeconds;
    public int TravelSeconds { get; private set; }
    public bool Wait(Vector3 player,long now)
    {
        if (timing.Due!=due || now>=due-LeadSeconds*1000L || Vector3.Distance(player,origin)>4) return false;
        if (Depart!=null) return now<Depart;
        try
        {
            if (now-started>=4000 || mesh.Busy || !mesh.Ready || !mesh.MovementAllowed) return false;
            preview??=mesh.Find(from,home,cancel.Token);
            if (!preview.IsCompleted) return true;
            if (!preview.IsCompletedSuccessfully || preview.Result is not { Count:>0 } points ||
                Vector3.Distance(points[^1],home)>5) return false;
            float length=0;
            var last=from;
            foreach (var point in points)
            {
                length+=Vector3.Distance(last,point);
                last=point;
            }
            length+=Vector3.Distance(last,home);
            if (!float.IsFinite(length) || length<=0 || length>6000) return false;
            // Include mounting, navigation startup, the two platform exits and the snowbank detour.
            TravelSeconds=(int)Math.Ceiling((length+extraMeters)/timing.RideSpeed)+5+extraSeconds+(from==origin ? 0 : 4)+
                (Navigation.CrossesSnow(from,points) ? 4 : 0);
            Depart=due-(LeadSeconds+TravelSeconds)*1000L;
            return now<Depart;
        }
        catch (Exception) { return false; }
    }

    public void Cancel()
    {
        if (preview!=null)
            _=preview.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        try { cancel.Cancel(); } catch (AggregateException) { }
        cancel.Dispose();
    }
}
