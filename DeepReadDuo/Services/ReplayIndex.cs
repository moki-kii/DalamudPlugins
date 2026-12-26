using System.Security.Cryptography;
using System.Text;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

// Files can belong to the other client. Keep every overlapping candidate, never attach a replay by guess.
internal sealed class ReplayIndex(string pluginDirectory)
{
    private Task<RunEntry[]>? scan;
    private long next;
    private readonly string directory=Path.Combine(pluginDirectory,"..","BossModReborn","replays");
    public string Status {get;private set;}="等待扫描";
    public bool Due(long now)=>scan?.IsCompleted==true || scan==null && now>=next;
    public void Reset() { scan=null; next=0; Status="等待扫描"; }

    public void Poll(RunDiagnostics trace,long now,string shortName)
    {
        if(scan is {IsCompleted:true})
        {
            if(scan.IsCompletedSuccessfully)
            {
                int candidates=scan.Result.Count(e=>e.Value!=0);
                Status=candidates==0?"尚未匹配近期回放":$"近期回放候选 {candidates}，角色简称匹配 {scan.Result.Count(e=>e.Code==1)}";
                foreach(var e in scan.Result) trace.Change("replay/"+e.Detail,e,now);
            }
            else { _=scan.Exception; Status="扫描失败"; trace.Add(new("replay","scan-failed")); }
            scan=null;
        }
        if(scan!=null || now<next) return;
        next=now+15000;
        var since=DateTime.UtcNow.AddSeconds(-90);
        scan=Task.Run(()=>Find(directory,since,shortName));
    }

    public static RunEntry[] Find(string directory,DateTime since,string shortName)
    {
        try
        {
            if(!Directory.Exists(directory)) return [new("replay","folder-missing")];
            var result=new List<RunEntry>();
            foreach(var f in new DirectoryInfo(directory).EnumerateFiles("*.log")
                .Where(f=>f.LastWriteTimeUtc>=since || f.CreationTimeUtc>=since)
                .OrderByDescending(f=>f.LastWriteTimeUtc).Take(8))
            {
                var tag=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(f.Name)))[..16];
                bool hint=shortName.Length!=0 && f.Name.Contains("_"+shortName+"_",StringComparison.Ordinal);
                result.Add(new("replay",tag,hint?1u:0u,Value:new DateTimeOffset(f.CreationTimeUtc).ToUnixTimeMilliseconds()));
            }
            return result.Count==0?[new("replay","no-recent-file")]:result.ToArray();
        }
        catch { return [new("replay","scan-failed")]; }
    }
}