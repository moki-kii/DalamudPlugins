using NewFolder3;
using static NewFolder3.WatchStep;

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
