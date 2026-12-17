using PyrosBunny.Core;
using PyrosBunny.Core.Mixing;

// Regression cases adapted from the user's AutoLogos 1.1 project.
internal static class MixerChecks
{
    public static void Run(Action<bool,string> check)
    {
        static Frame Ready(params int[] ids)
        {
            var stock = new int[29];
            foreach (var id in ids) stock[id]++;
            return new Frame(Phase.Ready, true, false, stock, new byte[6], 0, 0);
        }

        Frame FillAndSubmit(Fusion job, Frame frame, ref long clock)
        {
            var plan = job.Current!;
            var slots = new byte[6];
            foreach (var side in new[] { 0, 1 })
            {
                var pos = 3 * side;
                foreach (var shard in side == 0 ? plan.Astral : plan.Umbral)
                {
                    var input = job.Tick(frame with { Slots = slots }, clock += 250);
                    check(input == new Input(Operation.Place, side, shard), "placement");
                    check(job.Tick(frame, clock + 1) == null, "placement debounced");
                    slots[pos++] = shard;
                }
            }
            check(slots.SequenceEqual(plan.Slots), "packing");
            var filled = frame with { Slots = slots };
            check(job.Tick(filled with { Updating = true }, clock += 250) == null, "wait for UI");
            check(job.Tick(filled, clock += 250) == new Input(Operation.Extract), "submit");
            check(job.Tick(filled with { Phase = Phase.Extracting }, clock += 250) == null, "no duplicate");
            check(job.Tick(filled with { Phase = Phase.Animation }, clock += 500) == null, "animation");
            return filled with { Phase = Phase.Result, Stock = plan.Deduct(frame.Stock) };
        }

        var full = Ready() with { Stock = Enumerable.Repeat(100, 29).ToArray() };
        var unique = new HashSet<string>();
        var combinations = 0;
        check(Recipes.BySkill.Length == 57, "56 actions");
        for (var a = 1; a <= 56; a++)
        {
            foreach (var recipe in Recipes.BySkill[a])
            {
                check(recipe.Length is >= 1 and <= 3 && recipe.All(i => i is >= 1 and <= 28), "valid shard id");
                check(unique.Add(string.Join(",", recipe.Order())), "ambiguous recipe");
                check(Planner.Choose(new Selection(a, 0), Ready(recipe.Select(i => (int)i).ToArray()).Stock) != null, "recipe");
            }
            for (var b = 0; b <= 56; b++)
            {
                var plan = Planner.Choose(new Selection(a, b), full.Stock);
                if (a == b) { check(plan == null, "duplicate skill"); continue; }
                var min = Recipes.BySkill[a].Min(x => x.Length) + Recipes.BySkill[b].Min(x => x.Length);
                check(plan?.Total == min, "minimal cost");
                var session = new Fusion();
                long time = 0;
                session.Start(full, new Selection(a, b, Locked: false), time, 3);
                var result = FillAndSubmit(session, full, ref time) with { FirstResult = (byte)a, SecondResult = (byte)b };
                check(session.Tick(result, time += 500) == new Input(Operation.Confirm), "confirm success");
                check(LogosRun.FusionReply(session)==LogosReply.Done && !session.Running && session.Attempts == 1 && session.Tick(full, time + 1000) == null, "stop on success");
                combinations++;
            }
        }
        check(unique.Count == 114, "recipe count");
        Console.WriteLine($"PASS {unique.Count} recipes, {combinations} single/paired success cases");

        check(Planner.Choose(new Selection(40, 41), Ready(13, 14, 15, 4, 24).Stock) == null, "shared ingredient");
        check(Planner.Choose(new Selection(4, 40), Ready(13, 14, 15, 3, 4).Stock)?.Astral.Length == 2, "joint fallback");
        check(Planner.Choose(new Selection(7, 0), Ready(21).Stock) == null, "two identical ingredients");

        foreach (var pin in new[] { false, true })
        {
            var stock = Ready(13, 3, 4, 10, 12, 26, 10, 12, 26);
            var job = new Fusion();
            long t = 0;
            job.Start(stock, new Selection(4, 56, Locked: pin), t, 3);
            var failed = FillAndSubmit(job, stock, ref t);
            check(job.Tick(failed, t += 100) == new Input(Operation.Confirm), "confirm failure");
            check(job.Tick(failed, t += 500) == null, "confirm only once");
            check(job.Tick(stock, t += 500) == null && job.Attempts == 1, "stale inventory");
            var refreshed = stock with { Stock = failed.Stock };
            check(job.Tick(refreshed, t += 500) == null, "refresh");
            check(job.Running != pin, "respect lock");
            check(LogosRun.FusionReply(job)==(pin ? LogosReply.Skip : LogosReply.Wait), "locked shortage or automatic retry");
            if (pin) continue;
            check(job.Current!.Astral.SequenceEqual(new byte[] { 3, 4 }), "substitute recipe");
            failed = FillAndSubmit(job, refreshed, ref t);
            check(job.Tick(failed, t += 300) == new Input(Operation.Confirm), "second failure");
            check(job.Tick(stock with { Stock = failed.Stock }, t += 500) == null, "exhausted");
            check(LogosRun.FusionReply(job)==LogosReply.Skip && job.Attempts == 2, "skip on exhausted stock");
        }

        foreach (var state in new[] { full with { Dual = false }, full with { Phase = Phase.Previous },
                 full with { Blocked = true }, full with { Slots = [2, 0, 0, 0, 0, 0] }, Ready() })
        {
            var job = new Fusion();
            job.Start(state, new Selection(1, 2, Locked: false), 0, 3);
            check(LogosRun.FusionReply(job)==(state.Stock.All(x=>x==0) ? LogosReply.Skip : LogosReply.Error), "only a real shortage can skip");
        }

        foreach (var scenario in new[] { "full", "unexpected", "timeout", "cancel", "success", "stale" })
        {
            var job = new Fusion();
            long t = 0;
            job.Start(full, new Selection(40, 41, Locked: false), t, 3);
            var failed = FillAndSubmit(job, full, ref t);
            check(job.Tick(failed, t += 100) == new Input(Operation.Confirm), "failure");
            var next = full with { Stock = failed.Stock };
            if (scenario == "stale")
            {
                check(job.Tick(full, t += 9000) == null && LogosRun.FusionReply(job)==LogosReply.Error, "stale timeout");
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
            check((input == new Input(Operation.Confirm)) == (scenario == "success"), scenario);
            check(LogosRun.FusionReply(job)==(scenario=="success" ? LogosReply.Done : LogosReply.Error), "Non-recoverable outcomes "+scenario);
            check(!job.Running && job.Attempts == 2 && job.Tick(full, t + 5000) == null, scenario);
        }

        var interrupted = new Fusion();
        interrupted.Start(full, new Selection(1, 0, Locked: false), 0, 3);
        check(interrupted.Tick(full, 250)?.Operation == Operation.Place, "place");
        check(interrupted.Tick(full, 500) == null && !interrupted.Running, "missing slot echo");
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
                check(plan.Astral.SequenceEqual(left) && plan.Umbral.SequenceEqual(right), "exact manual recipe");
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
            check(Planner.Choose(preference, costlyOnly.Stock) == null, "no costly substitution");
            var missing = Planner.Choose(preference, costlyOnly.Stock, preview: true);
            check(missing != null && missing.Available(costlyOnly.Stock) == 0 && missing.Cost[3] == 1, "shortage preview");
            var job = new Fusion();
            job.Start(costlyOnly, preference, 0, 3);
            check(LogosRun.FusionReply(job)==LogosReply.Skip && job.Attempts==0 && job.Tick(costlyOnly,1000)==null, "skip missing manual recipe without placing shards");
        }
        check(Planner.Choose(new Selection(4, 12, Selection.Key([3, 4])), Ready(13, 3, 4).Stock) == null,
            "do not spend a shared ingredient twice");
        check(!new Selection(4, 0, Selection.Key([1])).IsValid, "recipe belongs to wrong skill");
        check(!new Selection(4, 0, Umbral: Selection.Key([4])).IsValid, "empty side cannot have a recipe");

        foreach (var preference in new[] { fixedLeft, fixedRight, both, fixedLeft with { Locked = true } })
        {
            // Skill 4 has a single-shard alternative (13) that must never be consumed.
            var stock = Ready(13, 3, 4, 3, 4, 1, 10, 23, 23, 23, 1, 9, 9);
            var job = new Fusion();
            long t = 0;
            job.Start(stock, preference, t, 3);
            check(job.Current!.Cost[13] == 0 && job.Current.Total == 4, "manual overrides higher probability");
            var failed = FillAndSubmit(job, stock, ref t);
            job.Tick(failed, t += 300);
            var next = stock with { Stock = failed.Stock };
            job.Tick(next, t += 500);
            if (preference == both || preference.Locked)
            {
                check(LogosRun.FusionReply(job)==LogosReply.Skip && job.Attempts == 1, "locked or fully explicit exhausted");
                continue;
            }
            check(job.Current!.Cost[13] == 0 && job.Current.Total == 5, "only automatic side can change");
            failed = FillAndSubmit(job, next, ref t);
            job.Tick(failed, t += 300);
            job.Tick(next with { Stock = failed.Stock }, t += 500);
            check(!job.Running && job.Attempts == 2 && failed.Stock[13] == 1, "stop with expensive shard untouched");
        }

        foreach (var cap in new[]{1,2,10})
        {
            var fusion=new Fusion();
            var frame=full;
            long time=0;
            fusion.Start(frame,new(54,31),time,cap);
            for (int n=1;n<=cap;n++)
            {
                var failed=FillAndSubmit(fusion,frame,ref time);
                check(fusion.Tick(failed,time+=500)==new Input(Operation.Confirm),"Acknowledge a real failure once");
                frame=frame with {Stock=failed.Stock};
                fusion.Tick(frame,time+=500);
                check(fusion.Attempts==n && fusion.Running==(n<cap) &&
                    LogosRun.FusionReply(fusion)==(n<cap ? LogosReply.Wait : LogosReply.Skip),"Respect per-entry attempt cap");
            }
        }
        var pair=LogosSetup.From(14479,12988,0);
        check(pair.Valid && pair.Allows(31) && !pair.Allows(24) && pair.Chances()==(30,50),"Ranged physical + rapid recast");
        check(pair.MatchesIcons(64654,64628) && pair.MatchesIcons(64628,64654) &&
              !pair.MatchesIcons(64654,0) && !pair.MatchesIcons(64654,64629),"Match both icons only");
        check(pair.Equipped(12988,14479) && !pair.Equipped(12988,12960) && !pair.Complete(14479,12988,_=>false) &&
              pair.Complete(14479,12988,id=>id==1741) && !pair.Complete(14479,0,id=>id==1741),"Check both duty slots and active status");
        var swapped=LogosSetup.From(12988,14479,0);
        check(swapped.NextBuff(_=>false)?.Action==14479 && swapped.NextBuff(buff=>buff==1741)==null &&
            swapped.Complete(12988,0,buff=>buff==1741) && !swapped.Complete(0,0,buff=>buff==1741),
            "Umbral memory plus retained astral skill");
        var bothBuffs=LogosSetup.From(12968,12960);
        check(bothBuffs.Equipped(12960,0,s=>s==1641) && !bothBuffs.Equipped(12960,0,s=>false) &&
              bothBuffs.NextBuff(_=>false)?.Buff==1641 && bothBuffs.NextBuff(s=>s==1641)?.Buff==1633 &&
              bothBuffs.NextBuff(_=>true)==null && bothBuffs.Complete(0,0,_=>true),"Cast compatible effects once");
        check(!LogosSetup.From(12960,14479).Valid && !LogosSetup.From(12960,12960).Valid,"No conflicting memories");
        check(LogosSetup.From(12969,12970).NextBuff(_=>false)==null,"No automatic use of active skills");
        var sample=System.Text.Json.JsonSerializer.Deserialize<LogosFavorite>(
            """{"Name":"示例","Choice":{"First":4,"Second":13,"Astral":772,"Umbral":1034,"Locked":true}}""")!;
        check(new LogosSetup(sample.Choice,2).Valid && new LogosSetup(sample.Choice,2).Chances()==(70,70),"AutoLogos compatible manual pair");
        Console.WriteLine("PASS bounded retries, AutoLogos import, matching pairs and confirmation.");
    }
}
