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
        Check(policy.CanCheckFood(0, false), "first unfed check requires no movement or previous buff");
        Check(policy.ChooseSpeed(0, false, false, true, true) == TravelAction.None, "no speed at rest");
        for (int mask = 0; mask < 16; mask++)
        {
            bool Has(int bit) => (mask & bit) != 0;
            var action = policy.ChooseSpeed(0, Has(1), Has(2), Has(4), Has(8));
            if (!Has(1) || Has(2)) Check(action == TravelAction.None, "standing still or already boosted");
            else if (Has(4)) Check(action == TravelAction.Sprint, "sprint ready");
            else Check(action == (Has(8) ? TravelAction.Peloton : TravelAction.None), "ranged fallback");
        }
        policy.Sent(10, TravelAction.Sprint, true);
        Check(!policy.CanCheckFood(500, false) && policy.CanCheckFood(1510, false), "speed briefly defers food");
        Check(policy.ChooseSpeed(3100, true, true, false, true) == TravelAction.None, "no overlap");
        Check(policy.ChooseSpeed(21000, true, false, false, true) == TravelAction.Peloton, "resume after sprint");
        Check(policy.ChooseSpeed(61000, true, false, true, true) == TravelAction.Sprint, "next cooldown");
        Check(!policy.CanCheckFood(61000, true), "keep existing food");
        policy.Sent(62000, TravelAction.Meal, true);
        Check(policy.ChooseSpeed(62000, true, false, true, true) == TravelAction.None, "meal reserves this action");
        Check(policy.AwaitingMeal, "accepted request waits for buff");
        Check(!policy.CanCheckFood(130000, false), "no duplicate before confirmation");
        Check(!policy.CanCheckFood(130010, true) && policy.CanCheckFood(2000000, false), "feed again after expiry");
        policy.Sent(2000000, TravelAction.Meal, false);
        Check(!policy.CanCheckFood(2001000, false) && policy.CanCheckFood(2015000, false), "rejection backoff");
        Console.WriteLine("OK travel speed, cooldowns, food confirmation and retry limits");
    }
}
