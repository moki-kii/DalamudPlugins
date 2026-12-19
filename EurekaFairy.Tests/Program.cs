using EurekaFairy;
using System.Numerics;
using System.Text.Json;

int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}
var history = new List<Spot>();
var radar = new Radar(history);
var now = DateTimeOffset.UtcNow;
Check(!radar.Observe(1, Vector3.One, now), "outside");
Check(!radar.Observe(732, new(float.NaN,0,0), now), "bad coordinate");
Check(radar.Observe(827, new(0,0,-1250), now), "Hydatos offset");
foreach (uint zone in new uint[]{732,763,795,827})
{
    radar.NewVisit();
    Check(radar.Observe(zone, Vector3.One, now), "discover");
    Check(!radar.Observe(zone, Vector3.Zero, now), "merge");
    Check(radar.Observe(zone, new(10,0,0), now.AddSeconds(1)), "distinct");
    var second = radar.Points(zone).First();
    radar.BeginScan();
    radar.Observe(zone, Vector3.Zero, now);
    var first = radar.Points(zone).First();
    Check(first.X == 0 && radar.Visible(first), "visible first");
    Check(radar.Message(second,zone,1)!.Contains("最后发现"), "time on stale");
    Check(radar.Message(first,zone,0) == $"/p {Island.Find(zone)!.Name} <flag>", "default");
    Check(radar.Message(first,zone,1)!.StartsWith("/sh "), "shout");
    Check(radar.Message(first,zone,22)!.StartsWith("/cwl8 "), "cross world");
    Check(radar.Message(first,zone,-1) == null, "bad channel");
    radar.NewVisit();
    Check(!radar.Points(zone).Any() && radar.Message(first,zone,0) == null, "reentry");
}
var restored = JsonSerializer.Deserialize<List<Spot>>(JsonSerializer.Serialize(history))!;
Check(restored.SequenceEqual(history) && !new Radar(restored).Points(827).Any(), "reload");
for (int i = 0; i < 300; i++) radar.Observe(732, new(i*5-800,0,0),now.AddMinutes(i+1));
Check(history.Count == 256, "bound");
Console.WriteLine($"{checks} checks passed");
