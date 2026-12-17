using AutoLogos.Core;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
}

static Frame Ready(params int[] ids)
{
    var stock = new int[29];
    foreach (var id in ids) stock[id]++;
    return new Frame(Phase.Ready, true, false, stock, new byte[6], 0, 0);
}

static Frame FillAndSubmit(Fusion job, Frame frame, ref long clock)
{
    var plan = job.Current!;
    var slots = new byte[6];
    foreach (var side in new[] { 0, 1 })
    {
        var pos = 3 * side;
        foreach (var shard in side == 0 ? plan.Astral : plan.Umbral)
        {
            var input = job.Tick(frame with { Slots = slots }, clock += 250);
            Check(input == new Input(Operation.Place, side, shard), "placement");
            Check(job.Tick(frame, clock + 1) == null, "placement debounced");
            slots[pos++] = shard;
        }
    }
    Check(slots.SequenceEqual(plan.Slots), "packing");
    var filled = frame with { Slots = slots };
    Check(job.Tick(filled with { Updating = true }, clock += 250) == null, "wait for UI");
    Check(job.Tick(filled, clock += 250) == new Input(Operation.Extract), "submit");
    Check(job.Tick(filled with { Phase = Phase.Extracting }, clock += 250) == null, "no duplicate");
    Check(job.Tick(filled with { Phase = Phase.Animation }, clock += 500) == null, "animation");
    return filled with { Phase = Phase.Result, Stock = plan.Deduct(frame.Stock) };
}

var full = Ready() with { Stock = Enumerable.Repeat(100, 29).ToArray() };
var unique = new HashSet<string>();
var combinations = 0;
Check(Recipes.BySkill.Length == 57, "56 actions");
for (var a = 1; a <= 56; a++)
{
    foreach (var recipe in Recipes.BySkill[a])
    {
        Check(recipe.Length is >= 1 and <= 3 && recipe.All(i => i is >= 1 and <= 28), "valid shard id");
        Check(unique.Add(string.Join(",", recipe.Order())), "ambiguous recipe");
        Check(Planner.Choose(new Selection(a, 0), Ready(recipe.Select(i => (int)i).ToArray()).Stock) != null, "recipe");
    }
    for (var b = 0; b <= 56; b++)
    {
        var plan = Planner.Choose(new Selection(a, b), full.Stock);
        if (a == b) { Check(plan == null, "duplicate skill"); continue; }
        var min = Recipes.BySkill[a].Min(x => x.Length) + Recipes.BySkill[b].Min(x => x.Length);
        Check(plan?.Total == min, "minimal cost");
        var session = new Fusion();
        long time = 0;
        session.Start(full, new Selection(a, b, Locked: false), time);
        var result = FillAndSubmit(session, full, ref time) with { FirstResult = (byte)a, SecondResult = (byte)b };
        Check(session.Tick(result, time += 500) == new Input(Operation.Confirm), "confirm success");
        Check(!session.Running && session.Attempts == 1 && session.Tick(full, time + 1000) == null, "stop on success");
        combinations++;
    }
}
Check(unique.Count == 114, "recipe count");
Console.WriteLine($"PASS {unique.Count} recipes, {combinations} single/paired success cases");

Check(Planner.Choose(new Selection(40, 41), Ready(13, 14, 15, 4, 24).Stock) == null, "shared ingredient");
Check(Planner.Choose(new Selection(4, 40), Ready(13, 14, 15, 3, 4).Stock)?.Astral.Length == 2, "joint fallback");
Check(Planner.Choose(new Selection(7, 0), Ready(21).Stock) == null, "two identical ingredients");

foreach (var pin in new[] { false, true })
{
    var stock = Ready(13, 3, 4, 10, 12, 26, 10, 12, 26);
    var job = new Fusion();
    long t = 0;
    job.Start(stock, new Selection(4, 56, Locked: pin), t);
    var failed = FillAndSubmit(job, stock, ref t);
    Check(job.Tick(failed, t += 100) == new Input(Operation.Confirm), "confirm failure");
    Check(job.Tick(failed, t += 500) == null, "confirm only once");
    Check(job.Tick(stock, t += 500) == null && job.Attempts == 1, "stale inventory");
    var refreshed = stock with { Stock = failed.Stock };
    Check(job.Tick(refreshed, t += 500) == null, "refresh");
    Check(job.Running != pin, "respect lock");
    if (pin) continue;
    Check(job.Current!.Astral.SequenceEqual(new byte[] { 3, 4 }), "substitute recipe");
    failed = FillAndSubmit(job, refreshed, ref t);
    Check(job.Tick(failed, t += 300) == new Input(Operation.Confirm), "second failure");
    Check(job.Tick(stock with { Stock = failed.Stock }, t += 500) == null, "exhausted");
    Check(!job.Running && job.Attempts == 2, "stop exhausted");
}

foreach (var state in new[] { full with { Dual = false }, full with { Phase = Phase.Previous },
         full with { Blocked = true }, full with { Slots = [2, 0, 0, 0, 0, 0] }, Ready() })
{
    var job = new Fusion();
    job.Start(state, new Selection(1, 2, Locked: false), 0);
    Check(!job.Running, "invalid initial state");
}

foreach (var scenario in new[] { "full", "unexpected", "timeout", "cancel", "success", "stale" })
{
    var job = new Fusion();
    long t = 0;
    job.Start(full, new Selection(40, 41, Locked: false), t);
    var failed = FillAndSubmit(job, full, ref t);
    Check(job.Tick(failed, t += 100) == new Input(Operation.Confirm), "failure");
    var next = full with { Stock = failed.Stock };
    if (scenario == "stale")
    {
        Check(job.Tick(full, t += 9000) == null && !job.Running, "stale timeout");
        continue;
    }
    job.Tick(next, t += 500);
    var result = FillAndSubmit(job, next, ref t);
    if (scenario == "cancel") job.Stop("cancelled");
    var input = scenario switch
    {
        "full" => job.Tick(result with { Phase = Phase.Replace }, t + 500),
        "unexpected" => job.Tick(result with { FirstResult = 11 }, t + 500),
        "timeout" => job.Tick(result with { Phase = Phase.Extracting }, t + 32000),
        _ => job.Tick(result with { FirstResult = 40, SecondResult = 41 }, t + 500)
    };
    Check((input == new Input(Operation.Confirm)) == (scenario == "success"), scenario);
    Check(!job.Running && job.Attempts == 2 && job.Tick(full, t + 5000) == null, scenario);
}

var interrupted = new Fusion();
interrupted.Start(full, new Selection(1, 0, Locked: false), 0);
Check(interrupted.Tick(full, 250)?.Operation == Operation.Place, "place");
Check(interrupted.Tick(full, 500) == null && !interrupted.Running, "missing slot echo");
Console.WriteLine("PASS retry, inventory, lock, shared costs, interruption, timeout, board and cancellation");

var manualCases = 0;
for (var a = 1; a <= 56; a++)
for (var b = 0; b <= 56; b++)
{
    if (a == b) continue;
    foreach (var left in Recipes.BySkill[a])
    foreach (var right in Recipes.BySkill[b])
    {
        var selection = new Selection(a, b, Selection.Key(left), Selection.Key(right));
        var plan = Planner.Choose(selection, full.Stock)!;
        Check(plan.Astral.SequenceEqual(left) && plan.Umbral.SequenceEqual(right), "exact manual recipe");
        manualCases++;
    }
}
Console.WriteLine($"PASS {manualCases} explicit single/paired recipe choices");

var fixedLeft = new Selection(4, 5, Astral: Selection.Key([3, 4]));
var fixedRight = new Selection(5, 4, Umbral: Selection.Key([3, 4]));
var both = fixedLeft with { Umbral = Selection.Key([1, 10]) };
var costlyOnly = Ready(13, 14);
foreach (var preference in new[] { fixedLeft, fixedRight, both })
{
    Check(Planner.Choose(preference, costlyOnly.Stock) == null, "no costly substitution");
    var missing = Planner.Choose(preference, costlyOnly.Stock, preview: true);
    Check(missing != null && missing.Available(costlyOnly.Stock) == 0 && missing.Cost[3] == 1, "shortage preview");
    var job = new Fusion();
    job.Start(costlyOnly, preference, 0);
    Check(!job.Running, "do not start on preview");
}
Check(Planner.Choose(new Selection(4, 12, Selection.Key([3, 4])), Ready(13, 3, 4).Stock) == null,
    "do not spend a shared ingredient twice");
Check(!new Selection(4, 0, Selection.Key([1])).IsValid, "recipe belongs to wrong skill");
Check(!new Selection(4, 0, Umbral: Selection.Key([4])).IsValid, "empty side cannot have a recipe");

foreach (var preference in new[] { fixedLeft, fixedRight, both, fixedLeft with { Locked = true } })
{
    // Skill 4 has a single-shard alternative (13) that must never be consumed.
    var stock = Ready(13, 3, 4, 3, 4, 1, 10, 23, 23, 23, 1, 9, 9);
    var job = new Fusion();
    long t = 0;
    job.Start(stock, preference, t);
    Check(job.Current!.Cost[13] == 0 && job.Current.Total == 4, "manual overrides higher probability");
    var failed = FillAndSubmit(job, stock, ref t);
    job.Tick(failed, t += 300);
    var next = stock with { Stock = failed.Stock };
    job.Tick(next, t += 500);
    if (preference == both || preference.Locked)
    {
        Check(!job.Running && job.Attempts == 1, "locked or fully explicit exhausted");
        continue;
    }
    Check(job.Current!.Cost[13] == 0 && job.Current.Total == 5, "only automatic side can change");
    failed = FillAndSubmit(job, next, ref t);
    job.Tick(failed, t += 300);
    job.Tick(next with { Stock = failed.Stock }, t += 500);
    Check(!job.Running && job.Attempts == 2 && failed.Stock[13] == 1, "stop with expensive shard untouched");
}

var directory = Directory.CreateTempSubdirectory("AutoLogosTests-");
try
{
    var library = new Favorites(directory.FullName);
    Check(library.Items.Count == 0, "initial favorites");
    library.Save(new Selection(1, 0), "");
    library.Save(fixedLeft, "便宜组合");
    library.Save(both with { Locked = true }, "固定两侧");
    library.Save(fixedLeft, "  改名  ");
    var reopened = new Favorites(directory.FullName);
    Check(reopened.Items.Count == 3 && reopened.Items[1] == new Favorite("改名", fixedLeft), "rename and reopen");
    Check(reopened.Items[2].Choice == (both with { Locked = true }), "restore both recipes and lock");
    Check(reopened.Items[0].Choice == new Selection(1, 0), "restore single skill");
    reopened.Remove(fixedLeft);
    var remaining = new Favorites(directory.FullName).Items;
    Check(remaining.Count == 2 && remaining.All(f => f.Choice != fixedLeft), "remove exact favorite");
    var file = Path.Combine(directory.FullName, "favorites.json");
    var invalid = System.Text.Json.JsonSerializer.Serialize(new[] { new Favorite("invalid", new Selection(99, 0)) });
    File.WriteAllText(file, invalid);
    try { _ = new Favorites(directory.FullName); throw new Exception("accepted invalid favorite"); }
    catch (InvalidDataException) { Check(File.ReadAllText(file) == invalid, "preserve invalid file"); }
}
finally
{
    File.Delete(Path.Combine(directory.FullName, "favorites.json"));
    directory.Delete();
}
Console.WriteLine("PASS manual retry constraints, favorite save, reload, rename, remove and validation");
