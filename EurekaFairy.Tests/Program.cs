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
    Check(radar.Take(zone,0)?.Line == "/e <flag>", "echo");
    Check(radar.Take(zone,650)?.Point == second, "second echo");
    Check(radar.Take(zone,1300) == null, "no repeat echo");
    Check(!radar.Start(zone,-1), "bad channel");
    Check(radar.Start(zone,0,first) && radar.Take(zone,1300)?.Line == "/p 元灵1<flag>", "default");
    Check(radar.Start(zone,22) && radar.Take(zone,1950)?.Line == "/cwl8 元灵1<flag>", "cross world");
    radar.NewVisit();
    Check(!radar.Points(zone).Any() && !radar.Start(zone,0,first) && radar.Pending == 0, "reentry");
    radar = new Radar(history);
}
var restored = JsonSerializer.Deserialize<List<Spot>>(JsonSerializer.Serialize(history))!;
Check(restored.SequenceEqual(history) && !new Radar(restored).Points(827).Any(), "reload");
for (int i = 0; i < 300; i++) radar.Observe(732, new(i*5-800,0,0),now.AddMinutes(i+1));
Check(history.Count == 256, "bound");
foreach (var (channel, prefix) in new[] { (1, "/sh"), (2, "/y") })
{
    var saved = new List<Spot>();
    var r = new Radar(saved);
    const uint zone = 795;
    for (int i = 1; i <= 3; i++) r.Observe(zone, new(i*10,1,-i*20),now);
    for (int i = 0; i < 3; i++)
        Check(r.Take(zone,i*650) == new Outgoing(saved[i], "/e <flag>"), "distinct echoes");
    Check(r.Start(zone,channel) && !r.Start(zone,0), "no overlapping batch");
    for (int i = 0; i < 3; i++)
    {
        long ticks = 2000 + i*2100;
        r.BeginScan();
        r.Observe(zone,new(30,1,-60),now.AddSeconds(i+1));
        r.EndScan();
        if (i > 0) Check(r.Take(zone,ticks-1) == null, "loud cooldown");
        var item = r.Take(zone,ticks)!;
        Check(item.Line == $"{prefix} 元灵{i+1}<flag>", "one flag per line");
        Check(Radar.Matches(item.Point,10*(i+1),-20*(i+1)), "distinct location");
        Check(!Radar.Matches(item.Point,10*(i+2),-20*(i+2)), "reject wrong flag");
    }
    Check(r.Pending == 0 && r.Take(zone,9000) == null, "batch finished");
    Check(r.Start(zone,channel), "second batch");
    var deleted = saved[2];
    Check(r.Delete(deleted) && saved.Count == 2, "persistent remove");
    r.BeginScan();
    Check(!r.Observe(zone,deleted.Position,now), "do not immediately readd");
    r.EndScan();
    Check(r.Take(zone,9000)?.Point == saved[0], "skip queued deletion");
    r.Cancel();
    Check(r.Take(zone,12000) == null, "cancel");
    r.BeginScan();
    r.EndScan();
    Check(r.Observe(zone,deleted.Position,now), "rediscover after leaving");
    r.NewVisit();
    Check(r.Take(zone,15000) == null && r.Delete(saved[0]), "clear echo and delete history");
}
Console.WriteLine($"{checks} checks passed");
