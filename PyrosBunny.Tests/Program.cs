using PyrosBunny.Core;
using System.Numerics;

var assertions = 0;
void Check(bool pass, string context)
{
    assertions++;
    if (!pass) throw new InvalidOperationException(context);
}

string[] names = ["正北", "东北", "正东", "东南", "正南", "西南", "正西", "西北"];
string[] labels = ["很近", "不远", "稍远", "很远"];
for (int d = 0; d < 8; d++)
for (int r = 0; r < 4; r++)
{
    var message = $"财宝好像是在{names[d]}方向{labels[r]}的地方！";
    Check(Hint.TryParse(message, out var parsed) && parsed == new Hint((Bearing)d, (RangeBand)r), message);
}
Check(Hint.TryParse("\u200b 财宝好像是在正南方\n向不远的地方! ", out var normal)
      && normal == new Hint(Bearing.S, RangeBand.Near), "Normalized spelling");
foreach (var bad in new[] { null, "", "发现了财宝！！", "正北", "财宝好像是在东南方向很远的地方！不对",
         "财宝好像是在东北方向不明的地方！", "财宝好像是在正东方向远的地方！", "请向南方寻宝" })
    Check(!Hint.TryParse(bad, out _), "Unexpected hint " + bad);

var points = Location.Load();
Check(points.Length == 30 && points[0].World.X < -469 && points[^1].World.X > 469, "Dataset");
var hunt = new Hunt();
Vector3 start = new(124,707,256);
Observation initial = new(start, new(Bearing.E, RangeBand.Far), 0);
Check(hunt.Observe(initial) == Result.Inactive, "Outside");
hunt.Update(795, false, start);
Check(hunt.State == HuntState.Waiting && hunt.Observe(initial) == Result.Inactive, "No buff");
hunt.Update(795, true, -start);
hunt.Update(795, true, start);
Check(hunt.State == HuntState.North && hunt.Observe(initial) == Result.Inactive, "North guard");
hunt.Update(795, false, start);
hunt.Update(795, true, start);
Check(hunt.State == HuntState.South && hunt.Observe(initial) == Result.Accepted, "South");
Check(hunt.Observe(initial with { Origin = start + new Vector3(6,0,0), Milliseconds = 200 }) == Result.Duplicate, "Channels");
Check(hunt.Observe(initial with { Milliseconds = 3000 }) == Result.Duplicate, "Stationary");
var before = hunt.Locator.Candidates.ToArray();
Check(before.Length is > 0 and < 30, "Sector reduces pool");
Check(hunt.Observe(initial with { Hint = new(Bearing.W, RangeBand.Near) }) == Result.Conflict, "Conflict");
Check(hunt.Warning != null && hunt.Locator.Candidates.SequenceEqual(before) && hunt.Locator.Samples.Count == 1,
      "Conflict rollback");
hunt.Undo();
Check(hunt.Warning == null && hunt.Locator.Candidates.Count == 30, "Undo");
hunt.Observe(initial);
hunt.Update(795, false, start);
Check(hunt.Locator.Samples.Count == 0, "Lost buff");
hunt.Update(795, true, start);
hunt.Observe(initial);
hunt.Update(827, true, start);
Check(hunt.State == HuntState.Outside && hunt.Locator.Candidates.Count == 30, "Territory switch");

// Two nearby bearings from the same side. The closer report rules out point 2.
var distanceTest = new Locator([new(1,new(0,0,-200)), new(2,new(76,0,-200))]);
distanceTest.Add(new(new(76,0,0), new(Bearing.N,RangeBand.Far),0));
Check(distanceTest.Candidates.Count == 2, "Same sector");
distanceTest.Add(new(new(0,0,0), new(Bearing.N,RangeBand.Near),2000));
Check(distanceTest.Candidates.Count == 1 && distanceTest.Candidates[0].Number == 1, "Band ordering");
distanceTest.Undo();
Check(distanceTest.Candidates.Count == 2 && distanceTest.Samples.Count == 1, "Replay");
var edge = new Locator([new(1, new(0,0,-100)), new(2, new(43,0,-100)), new(3, new(55,0,-100))]);
edge.Add(new(Vector3.Zero, new(Bearing.N, RangeBand.Far), 0));
Check(edge.Candidates.Count == 2, "Angular boundary slack");

// These cutoffs are synthetic test fixtures, never fed into the live solver.
static Hint Simulate(Vector3 delta)
{
    var angle = (Math.Atan2(delta.X, -delta.Z) * 180 / Math.PI + 360) % 360;
    var sector = ((int)Math.Floor((angle + 22.5) / 45)) % 8;
    var band = Math.Sqrt(delta.X*delta.X + delta.Z*delta.Z) switch
    {
        <35 => RangeBand.VeryNear, <120 => RangeBand.Near, <270 => RangeBand.Far, _ => RangeBand.VeryFar
    };
    return new Hint((Bearing)sector, band);
}

int unique = 0;
foreach (var target in points)
{
    var solver = new Locator(points);
    long time = 0;
    foreach (var origin in new Vector3[] { start, new(0,770,500), new(325,750,660), new(-300,660,355),
                target.World + new Vector3(0,0,22), target.World + new Vector3(22,0,0),
                target.World + new Vector3(-16,0,-16), target.World + new Vector3(0,0,-16) })
    {
        time += 3000;
        var result = solver.Add(new(origin, Simulate(target.World - origin), time));
        Check(result != Result.Conflict && solver.Candidates.Contains(target), $"Lost #{target.Number}");
    }
    if (solver.Candidates.Count == 1) unique++;
}
Check(unique == 30, $"Unique {unique}/30");
var random = new Random(795);
for (var i = 0; i < 100; i++)
foreach (var target in points)
{
    var solver = new Locator(points);
    for (int step = 0; step < 5; step++)
    {
        var origin = new Vector3(random.Next(-490,490), random.Next(655,785), random.Next(80,870));
        var jitter = new Vector3(random.Next(-2,3), 0, random.Next(-2,3));
        solver.Add(new(origin+jitter,Simulate(target.World-origin),step*2000));
        Check(solver.Candidates.Contains(target), "Lost target after simulated jitter");
    }
}
NavigationChecks.Run(Check);
SurveyChecks.Run(Check, Simulate);
RoundChecks.Run(Check, Simulate);
TriggerChecks.Run(Check);
NinthChecks.Run(Check);
SnowbankChecks.Run(Check);
FateChecks.Run(Check);
StatsChecks.Run(Check);
CombatChecks.Run(Check);
DrgChecks.Run(Check);
WhmChecks.Run(Check);
NinChecks.Run(Check);
WarChecks.Run(Check);
PldChecks.Run(Check);
MnkChecks.Run(Check);
SamChecks.Run(Check);
    RprChecks.Run(Check);
    DrkChecks.Run(Check);
    GnbChecks.Run(Check);
    SchChecks.Run(Check);
    AstChecks.Run(Check);
    SgeChecks.Run(Check);
    MchChecks.Run(Check);
        BrdChecks.Run(Check);
        DncChecks.Run(Check);
        VprChecks.Run(Check);
        BlmChecks.Run(Check);
        SmnChecks.Run(Check);
        RdmChecks.Run(Check);
        PctChecks.Run(Check);
    IslandChecks.Run(Check);
MixerChecks.Run(Check);
LogosChecks.Run(Check);
AfterChestChecks.Run(Check);
Console.WriteLine($"PASS: {assertions} checks, 32 texts, {unique}/30 scripted targets, 3000 jittered sequences, navigation.");
