namespace DeepReadDuo.Core;

internal sealed class RepairApproach
{
    public int Interactions { get; private set; }
    public float Range=>Interactions>=2 ? 2.6f : 3.2f;
    private float best=float.MaxValue;
    private long since;
    public void Reset() { Interactions=0; best=float.MaxValue; since=0; }
    public void Sent(long now) { Interactions++; since=now; best=float.MaxValue; }
    public bool CanInteract(float distance,long now)
    {
        if (!float.IsFinite(distance) || distance<0 || distance>4f)
        { best=float.MaxValue; since=0; return false; }
        if (distance<=Range) return true;
        // If the counter blocks further progress, try from the reachable side.
        if (distance<best-.12f || now<since) { best=distance; since=now; }
        return now-since>=1200;
    }
}

internal sealed class RepairLog(string directory)
{
    private readonly string path=Path.Combine(directory,"repair.log");
    public string Error { get; private set; }="";
    public void Write(string entry)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length>=128*1024)
                File.Move(path,path+".1",true);
            File.AppendAllText(path,$"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {entry}{Environment.NewLine}");
            Error="";
        }
        catch(Exception ex) { Error=ex.GetType().Name; }
    }
}
