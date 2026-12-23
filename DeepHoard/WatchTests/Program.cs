using DeepHoard;
using RotationSolver;
using Gameplay.Dalamud.Encounter;
using static DeepHoard.WatchStep;

TravelChecks.Run();
TimeoutChecks.Run();
StallChecks.Run();
if (WatchPolicy.GcdRecastIndex != 57) throw new Exception("wrong shared recast slot");
var slots = new float?[59];
slots[57] = 0.2f;
var recastProbe = new GcdProbe();
recastProbe.Observe(5000, 1, slots[WatchPolicy.GcdRecastIndex], true);
slots[57] = null;
slots[58] = 0.1f;
recastProbe.Observe(5250, 1, slots[WatchPolicy.GcdRecastIndex], true);
recastProbe.Observe(5500, 1, slots[WatchPolicy.GcdRecastIndex], true);
if (!recastProbe.SawCooldown || recastProbe.LastStart != 5000)
    throw new Exception("GCD baseline lost or adjacent cooldown counted");
Console.WriteLine("OK GCD group 58 reads slot 57");

foreach (ulong type in new ulong[]{3,5,6})
{
    ulong raw = type | (1234UL << 48);
    if (IncomingDamage.Amount(raw) != 1234 ||
        IncomingDamage.Amount(raw | (0x40UL << 40) | (2UL << 32)) != 132306 ||
        IncomingDamage.Amount(raw | (0x80UL << 40)) != 0)
        throw new Exception("incoming damage flags");
}
if (IncomingDamage.Amount(4UL | (42UL << 48)) != 0 || IncomingDamage.Amount(3) != 0)
    throw new Exception("heals or zero damage counted");
Console.WriteLine("OK incoming normal, block, parry, extended damage, source flag, heals and zero");

// 11:35:27–44, MCH after Blazing Shot. Inactive slot with stale skill estimate.
if (GcdClock.Slot != WatchPolicy.GcdRecastIndex ||
    GcdClock.Resolve(GcdClock.Read(false, 1.5f, 0), 1.5f) != 0 ||
    GcdClock.Resolve(GcdClock.Read(true, 1.5f, 0), 0) != 1.5f ||
    GcdClock.Resolve(GcdClock.Read(true, 1.5f, 1.25f), 1.5f) != 0.25f ||
    GcdClock.Resolve(GcdClock.Read(true, 2.5f, 1), 0) <= 0.375f)
    throw new Exception("native recast priority");
Console.WriteLine("OK stale 1.5s MCH estimate, active cooldown, next cycle and queue window");
foreach (var invalid in new float?[]{null, GcdClock.Read(true, 0, 0),
         GcdClock.Read(true, float.NaN, 1), GcdClock.Read(true, 2, -1), GcdClock.Read(true, 2, float.PositiveInfinity)})
    if (GcdClock.Resolve(invalid, 1.5f) != 1.5f) throw new Exception("invalid native data");
Console.WriteLine("OK invalid or missing clock falls back to original estimate");
foreach (var scenario in new[]{"persistent","transient","recovered","blocked"})
{
    var policy = new WatchPolicy();
    var probe = new GcdProbe();
    int restarted = -1, attempted = -1;
    for (int ms=0; ms<=31000; ms+=250)
    {
        long now = ms+100000;
        bool allow = scenario != "blocked";
        float? elapsed = ms < 1500 || (scenario == "recovered" && ms == 12000) ? 0f : null;
        probe.Observe(now,1,elapsed,allow);
        bool mismatch = elapsed == null && (scenario != "transient" || ms < 4250);
        var step = policy.Sample(now,1,probe.LastStart,allow,mismatch);
        if (step == Restart) { restarted = ms; probe.Arm(now,1); }
        if (probe.ShouldTry(now,1,policy.PersistentMismatch))
        {
            attempted = ms;
            probe.MarkAttempt(now);
        }
    }
    var expected = scenario switch { "persistent" => (15250,20250), "transient" => (25000,30000),
        "recovered" => (27250,-1), _ => (-1,-1) };
    if ((restarted,attempted)!=expected) throw new Exception($"{scenario} {restarted} {attempted}");
}
Console.WriteLine("OK early recovery only for persistent mismatch, normal timing and suppression");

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

static GcdProbe Stalled(int seconds, int interrupted = -1, int switched = -1, int resumed = -1)
{
    var probe = new GcdProbe();
    var watch = new WatchPolicy();
    int attempts = 0;
    for (int ms = 0; ms <= seconds * 1000; ms += 250)
    {
        long now = 100000 + ms;
        ulong id = ms == switched * 1000 ? 2UL : 1UL;
        bool eligible = ms != interrupted * 1000;
        // A GCD at the beginning, then only damage abilities; a fresh GCD cancels the probe.
        float? elapsed = ms < 2000 ? ms / 1000f : ms == resumed * 1000 ? 0f : null;
        probe.Observe(now,id,elapsed,eligible);
        var step = watch.Sample(now,id,probe.LastStart,eligible);
        if (step == WatchStep.Restart) probe.Arm(now,id);
        if (probe.ShouldTry(now,id))
        {
            if (ms != 30000 || ++attempts > 1) throw new Exception("early or duplicate probe");
            probe.MarkAttempt(now);
        }
    }
    int expected = seconds >= 30 && interrupted < 0 && switched < 0 && resumed < 0 ? 1 : 0;
    if (attempts != expected) throw new Exception("probe guard");
    return probe;
}

Stalled(29);
Stalled(42);
Stalled(40,interrupted:27);
Stalled(40,switched:29);
Stalled(40,resumed:30);
Console.WriteLine("OK single GCD timing, suppression, target switch, natural recovery");
var observed = Stalled(30);
if (!observed.Observe(130250,1,0.1f,true).Contains("首次") ||
    observed.Observe(131250,1,1.1f,true)!="" ||
    observed.Observe(132250,1,2.1f,true)!="" ||
    !observed.Observe(132750,1,0.1f,true).Contains("后续"))
    throw new Exception("confirmation requires a second recast");
if (observed.Pending) throw new Exception("still pending");
var retry = new WatchPolicy();
var loop = new GcdProbe();
List<int> attemptsAt = [];
for(int t=0;t<=120000;t+=250)
{
    var old = loop.LastStart;
    bool pending = loop.Pending;
    long now = 100000 + t;
    float? elapsed = t is 0 or 30250 or 32750 or 63000 ? 0f : null;
    loop.Observe(now,1,elapsed,true);
    if (loop.Pending) continue;
    if (pending || old != loop.LastStart) retry.NewEpisode();
    if (retry.Sample(now,1,loop.LastStart,true)==Restart) loop.Arm(now,1);
    if (!loop.ShouldTry(now,1)) continue;
    attemptsAt.Add(t);
    loop.MarkAttempt(now);
    retry.Clear();
}
if (!attemptsAt.SequenceEqual(new[]{30000,62750}) || loop.State != ProbeState.Stuck)
    throw new Exception("repeat after recovery, suppress while stuck");
if (!loop.Observe(220250,1,0f,true).Contains("后续") || loop.Pending)
    throw new Exception("late resumption");
Console.WriteLine("OK two stalls in one fight, no repeat while stuck, late resumption");

foreach (bool atDeadline in new[]{true,false})
{
    var check = Stalled(30);
    check.Observe(130250,1,0f,true);
    for (int t=130500;t<145250;t+=250)
        if (check.Observe(t,1,null,true)!="" || check.State!=ProbeState.AwaitNext)
            throw new Exception("early deadline");
    check.Observe(145250,1,atDeadline ? 0f : null,true);
    if(check.State!=(atDeadline ? ProbeState.Idle : ProbeState.Stuck))
        throw new Exception("15s deadline");
}
Console.WriteLine("OK 15 second boundary");
var gated = Stalled(30);
gated.Observe(130250,1,0f,false);
gated.Observe(130500,0,null,false);
var rejected = Stalled(30);
rejected.Reject();
if(gated.State!=ProbeState.Unconfirmed || rejected.State!=ProbeState.Unconfirmed ||
   Stalled(46).State!=ProbeState.Unconfirmed)
    throw new Exception("unconfirmed cast");
Console.WriteLine("OK interruption, rejected action and missing first recast");
for(uint job=0;job<=43;job++)
{
    bool supported = job is >=1 and <=7 or >=19 and <=42;
    if (BasicGcd.Actions(job).IsEmpty == supported) throw new Exception($"job {job}");
}
if (BasicGcd.Actions(27)[0]!=163 || BasicGcd.Actions(28)[0]!=17869 ||
    !BasicGcd.Actions(31).Contains(7411u)) throw new Exception("action mappings");
Console.WriteLine("OK job coverage and action upgrades");
var noSignal = new GcdProbe();
for(int t=100000;t<=140000;t+=250)
{
    noSignal.Observe(t,1,null,true);
    if(t==125000) noSignal.Arm(t,1);
    if(noSignal.ShouldTry(t,1)) throw new Exception("no recast baseline");
}
Console.WriteLine("OK two GCD confirmation, one-shot limit, missing recast baseline");
if (!CombatPermit.Allows(CombatMode.BuiltIn,true,true,false,true,17,17))
    throw new Exception("FSD must be able to initiate combat");
foreach (var mode in Enum.GetValues<CombatMode>())
for (int bits=0; bits<64; bits++)
{
    bool Flag(int bit) => (bits & (1 << bit)) != 0;
    bool permit = CombatPermit.Allows(mode,Flag(0),Flag(1),!Flag(2),Flag(3),
        Flag(4) ? 17UL : 0UL, Flag(5) ? 17UL : 19UL);
    if (permit != (mode == CombatMode.BuiltIn && bits == 63))
        throw new Exception($"authority leak {mode} {bits}");
}
Console.WriteLine("OK 192 combinations of mode, active run, party, conflict, hold and target");
if (!CombatPermit.CanDispatch(1,1,1,2) || !CombatPermit.CanDispatch(1,1,2,2) ||
    CombatPermit.CanDispatch(1,1,3,2) || CombatPermit.CanDispatch(3,1,1,2) ||
    CombatPermit.CanDispatch(0,0,2,2))
    throw new Exception("dispatch target");
Console.WriteLine("OK only current authorized enemy or self, no target race");

if (args.Length >= 2)
{
    var loader = new System.Runtime.Loader.AssemblyLoadContext("headless-test", true);
    loader.Resolving += (context, name) =>
    {
        foreach (var dir in args)
        {
            var path = Path.GetFullPath(Path.Combine(dir, name.Name + ".dll"));
            if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
        }
        return null;
    };
    var asm = loader.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(args[0], "DeepHoard.RotationCore.dll")));
    var types = asm.GetTypes();
    if (types.Any(t => t.GetInterfaces().Any(i => i.Name is "IDalamudPlugin" or "IAsyncDalamudPlugin")) ||
        asm.GetType("RotationSolver.RotationCore") == null)
        throw new Exception("standalone entry point in rotation library");
    var jobs = types.Where(t => !t.IsAbstract && t.GetInterfaces().Any(i => i.Name=="ICustomRotation") &&
        t.GetConstructor(Type.EmptyTypes)!=null).ToArray();
    if (!jobs.Any(t=>t.Name.Contains("MCH")) || !jobs.Any(t=>t.Name.Contains("SMN")))
        throw new Exception("missing rotations");
    Console.WriteLine($"OK headless core loads with {jobs.Length} rotation types and no plugin entry");
    if (args.Length >= 3)
    {
        var host = loader.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(args[2], "DeepHoardEmbedded.dll")));
        if (host.GetTypes().Count(t => t.GetInterfaces().Any(i => i.Name=="IDalamudPlugin")) != 1)
            throw new Exception("expected one FSD entry");
        Console.WriteLine("OK embedded host has exactly one plugin entry");
    }
    loader.Unload();
}
