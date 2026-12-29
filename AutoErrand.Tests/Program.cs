using AutoErrand;

int passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine($"PASS {++passed} {name}");
}

var plan = new DeliveryPlan(1, false, true, 10, 3, new() { [42] = 2 });
Check(!default(DeliveryPlan).Valid, "idle");
Check(!(plan with { Items = new() }).Valid, "empty selection");
Check(!(plan with { Filter = 3 }).Valid, "unknown filter");
Check(plan.Valid && plan.Includes(42) && !plan.Includes(43), "only selected IDs");
Check(!DeliveryPlan.QualityAllowed(false, 1), "skip mixed HQ");
Check(!DeliveryPlan.QualityAllowed(false, -1), "unknown HQ count");
Check(DeliveryPlan.QualityAllowed(false, 0), "normal quality");
Check(DeliveryPlan.QualityAllowed(true, 2), "explicit HQ opt-in");
Check(!plan.CanExchange(false), "no eligible item blocked");
Check(plan.CanExchange(true), "cap blocked");
Check(!(plan with { ExchangeWhenFull = false }).CanExchange(true), "exchange off");
Check(!(plan with { ExchangeItemId = 0 }).CanExchange(true), "no item");
Check(!(plan with { ExchangeQuantity = 0 }).CanExchange(true), "zero quantity");
plan.Delivered(42);
Check(plan.Includes(42), "one more copy");
plan.Delivered(42);
Check(!plan.Includes(42), "stop at confirmed count");
