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

var batch = plan with { Items = new() { [42] = 2, [77] = 1 } };
var refresh = new DeliveryRefresh();
Check(!refresh.Waiting(0), "opening list does not resume an idle session");
long now = 0;
foreach (var id in new uint[] { 42, 77, 42 })
{
    Check(batch.Includes(id), "item remains in confirmed batch");
    refresh.Submitted(now);
    Check(refresh.Waiting(now + 320), "allow gap between supply and reward");
    now += 750;
    batch.Delivered(id);
    refresh.Settling(now);
    Check(refresh.Waiting(now + 400), "allow empty list during refresh");
    now += 500;
}
Check(batch.Remaining == 0 && !batch.Includes(42), "one batch completes with duplicates");
Check(!refresh.Waiting(now + 1500), "closed list expires");
Check(!default(DeliveryPreferences).AllowHq, "first use excludes HQ");
var prefs = new DeliveryPreferences(true, false, true, false, true);
var json = System.Text.Json.JsonSerializer.Serialize(prefs);
Check(System.Text.Json.JsonSerializer.Deserialize<DeliveryPreferences>(json) == prefs, "remember categories and HQ");
