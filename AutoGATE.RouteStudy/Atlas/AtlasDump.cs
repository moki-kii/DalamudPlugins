using AutoGATE;
using System.Numerics;
using System.Text.Json;

internal static class AtlasDump
{
    private static readonly Lazy<LeapPath[]> routes = new(()=>LeapPath.Load());
    public static void Write(string folder,Grid grid,uint zone,uint duty,uint filter,string course,
        Vector3 start,Vector3 finish,TrophyRange[] trophies,Vector3[] pads,Vector3[] exits,
        List<(Vector3,Vector3)> links,LeapStep[]? bird,Vector3? desk=null)
    {
        static float[] P(Vector3 p)=>[MathF.Round(p.X,3),MathF.Round(p.Y,3),MathF.Round(p.Z,3)];
        var steps=bird??routes.Value.Where(r=>r.Duty==duty && r.Filter==filter && !r.Collect).MinBy(r=>r.Speed)!.Steps;
        var meta=new{zone,duty,filter,course,name=LeapLayout.Name(zone)??"小雏鸟",
            start=P(start),finish=P(finish),desk=desk.HasValue?P(desk.Value):null,
            trophies=trophies.Select(x=>new{id=x.Id,p=P(x.Point),scale=x.Scale}),
            pads=pads.Select(P),exits=exits.Select(P),links=links.Select(l=>new[]{P(l.Item1),P(l.Item2)}),
            path=steps.Select(s=>new{a=s.Action.ToString(),p=P(s.Point)})};
        File.WriteAllText(Path.Combine(folder,$"{duty}.json"),JsonSerializer.Serialize(meta));
        using var stream=new BinaryWriter(File.Create(Path.Combine(folder,$"{duty}.bin")));
        foreach(int i in grid.Cells.Values.SelectMany(x=>x).OrderBy(i=>grid.Points[i].Y))
        {
            var p=grid.Points[i];
            foreach(float n in new[]{p.X,p.Y,p.Z})stream.Write(checked((short)MathF.Round(n*100)));
        }
        Console.WriteLine($" {duty} atlas={stream.BaseStream.Length/6}");
    }
}
