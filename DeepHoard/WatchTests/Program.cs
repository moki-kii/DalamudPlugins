using DeepHoard;
using static DeepHoard.WatchStep;

void Check(string name, Func<int, (ulong id,long skill,bool recover)> frame, params WatchStep[] expected)
{
    var watch = new WatchPolicy();
    List<WatchStep> actual = [];
    for (int t=0; t<=80; ++t)
    {
        var (id,skill,recover)=frame(t);
        var result=watch.Sample(t*1000,id,skill,recover);
        if (result!=None) actual.Add(result);
    }
    if (!actual.SequenceEqual(expected)) throw new Exception(name + " " + string.Join(",",actual));
    Console.WriteLine("OK " + name);
}
Check("healthy", t=>(1,t/3,true));
Check("auto attacks and buffs only", t=>(1,0,true),Suspect,Refocus,Restart,Unresolved);
Check("RSR off", t=>(1,0,false),Suspect,Unresolved);
Check("mechanic suppression", t=>(t%10==9 ? 0UL : 1UL,0,true));
Check("new targets", t=>((ulong)(1+t/9),0,true));
Check("recovered", t=>(1,t<28?0:t,true),Suspect,Refocus,Restart,OutputSeen);
Check("recover after refocus", t=>(1,t<20?0:t,true),Suspect,Refocus,OutputSeen);
Check("cooldown", t=>(1,t<28?0:1,true),Suspect,Refocus,Restart,OutputSeen,Suspect);
Check("cast protection", t=>(1,0,t>=31),Suspect,Refocus,Restart,Unresolved);
var pause=new WatchPolicy();
pause.Sample(1,1,0,true);
if(pause.Sample(31000,1,0,true)!=None || pause.Seconds!=0)throw new Exception("suspend");
Console.WriteLine("OK suspend");

foreach (int role in new[]{1,2,3,4,5})
{
    int reach = role <= 2 ? 3 : 25;
    if (!WatchPolicy.MayRecover(role, reach, true, true, false, true)
        || WatchPolicy.MayRecover(role, reach+0.1f, true, true, false, true)
        || WatchPolicy.MayRecover(role, 1, true, null, false, true)
        || WatchPolicy.MayRecover(role, 1, true, false, false, true)
        || WatchPolicy.MayRecover(role, 1, true, true, true, true)
        || WatchPolicy.MayRecover(role, 1, true, true, false, false)
        || WatchPolicy.MayRecover(role, 1, false, true, false, true))
        throw new Exception($"role {role} eligibility");
    Check($"role {role}", t => (1,0,WatchPolicy.MayRecover(role,reach,true,true,false,true)),Suspect,Refocus,Restart,Unresolved);
}
if (WatchPolicy.MayRecover(0,0,true,true,false,true) || WatchPolicy.MayRecover(6,0,true,true,false,true)
    || WatchPolicy.MayRecover(3,float.NaN,true,true,false,true)) throw new Exception("invalid role or range");
Console.WriteLine("OK invalid role or range");
if (WatchPolicy.RestartMode(false)!="Manual" || WatchPolicy.RestartMode(true)!="Auto") throw new Exception("restart mode");
Console.WriteLine("OK restart mode");

ImportChecks.Run(args);
