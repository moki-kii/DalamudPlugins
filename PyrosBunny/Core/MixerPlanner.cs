// Adapted from the local AutoLogos 1.1 project.
namespace PyrosBunny.Core.Mixing;

// Zero means automatic. Use the shard IDs as a stable recipe key so inserting
// or reordering recipes cannot silently change a saved material preference.
internal readonly record struct Selection(int First, int Second, int Astral = 0, int Umbral = 0, bool Locked = false)
{
    public static int Key(byte[] recipe)
    {
        var key = 0;
        foreach (var id in recipe) key = (key << 8) | id;
        return key;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => First > 0 && First != Second && Matches(First, Astral) && Matches(Second, Umbral);

    private static bool Matches(int skill, int key) =>
        skill >= 0 && skill < Recipes.BySkill.Length &&
        (key == 0 || Recipes.BySkill[skill].Any(r => Key(r) == key));
}

internal sealed record Plan(byte[] Astral, byte[] Umbral)
{
    public readonly byte[] Slots = Pack(Astral, Umbral);
    public readonly int[] Cost = Count(Astral, Umbral);
    public int Total => Astral.Length + Umbral.Length;

    private static byte[] Pack(byte[] first, byte[] second)
    {
        var result = new byte[6];
        first.CopyTo(result, 0);
        second.CopyTo(result, 3);
        return result;
    }

    private static int[] Count(byte[] first, byte[] second)
    {
        var result = new int[Recipes.ShardCount + 1];
        foreach (var id in first) result[id]++;
        foreach (var id in second) result[id]++;
        return result;
    }

    public int Available(int[] stock)
    {
        var runs = int.MaxValue;
        for (var i = 1; i < Cost.Length; i++)
            if (Cost[i] > 0) runs = Math.Min(runs, stock[i] / Cost[i]);
        return runs;
    }

    public int[] Deduct(int[] stock) => stock.Zip(Cost, (n, cost) => n - cost).ToArray();
}

internal static class Planner
{
    // Check both sides as one purchase. Ties favor a better supplied recipe.
    public static Plan? Choose(Selection choice, int[] stock, bool preview = false)
    {
        if (!choice.IsValid) return null;

        Plan? best = null;
        Plan? closest = null;
        var missing = int.MaxValue;
        var available = 0;
        foreach (var left in Recipes.BySkill[choice.First])
        foreach (var right in Recipes.BySkill[choice.Second])
        {
            if (choice.Astral != 0 && Selection.Key(left) != choice.Astral) continue;
            if (choice.Umbral != 0 && Selection.Key(right) != choice.Umbral) continue;
            var candidate = new Plan(left, right);
            if (best != null && candidate.Total > best.Total) continue;
            var runs = candidate.Available(stock);
            if (runs == 0)
            {
                if (preview && best == null)
                {
                    var needed = 0;
                    for (var i = 1; i < candidate.Cost.Length; i++)
                        needed += Math.Max(0, candidate.Cost[i] - stock[i]);
                    if (needed < missing) { closest = candidate; missing = needed; }
                }
                continue;
            }
            if (candidate.Total == best?.Total && runs <= available) continue;
            best = candidate;
            available = runs;
        }
        return best ?? closest;
    }
}
