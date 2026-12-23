using DeepHoard;

internal static class TravelChecks
{
    public static void Run()
    {
        static void Check(bool value, string reason)
        {
            if (!value) throw new Exception(reason);
        }
        var policy = new TravelPolicy();
        for (int mask = 0; mask < 32; mask++)
        {
            bool Has(int bit) => (mask & bit) != 0;
            var action = policy.Choose(0, Has(1), Has(2), Has(4), Has(8), Has(16));
            if (Has(1)) Check(action == TravelAction.Meal, "meal gets one exclusive action");
            else if (!Has(2) || Has(4)) Check(action == TravelAction.None, "standing still or already boosted");
            else if (Has(8)) Check(action == TravelAction.Sprint, "sprint ready");
            else Check(action == (Has(16) ? TravelAction.Peloton : TravelAction.None), "ranged fallback");
        }
        policy.Sent(10, TravelAction.Sprint, true);
        Check(policy.Choose(500, true, true, false, true, true) == TravelAction.None, "shared lock");
        Check(policy.Choose(3100, false, true, true, false, true) == TravelAction.None, "no overlap");
        Check(policy.Choose(21000, false, true, false, false, true) == TravelAction.Peloton, "resume after sprint");
        Check(policy.Choose(61000, false, true, false, true, true) == TravelAction.Sprint, "next cooldown");
        Check(!policy.CanCheckFood(61000, true), "keep existing food");
        policy.Sent(62000, TravelAction.Meal, true);
        Check(!policy.CanCheckFood(130000, false), "no duplicate before confirmation");
        Check(!policy.CanCheckFood(130010, true) && policy.CanCheckFood(2000000, false), "feed again after expiry");
        policy.Sent(2000000, TravelAction.Meal, false);
        Check(!policy.CanCheckFood(2001000, false) && policy.CanCheckFood(2015000, false), "rejection backoff");
        Console.WriteLine("OK travel speed, cooldowns, food confirmation and retry limits");
    }
}
