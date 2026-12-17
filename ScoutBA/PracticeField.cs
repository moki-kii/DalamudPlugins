using System.Numerics;

namespace ScoutBA;

internal sealed class PracticeField
{
    internal sealed record Marker(Site Site,bool Empty)
    {
        public bool Scanned;
    }
    public const int Limit=48;
    public readonly List<Marker> Items=[];
    public int Found=>Items.Count(m=>m.Scanned && !m.Empty);
    public Marker? Nearest(Vector3 p)=>Items.Where(m=>!m.Scanned && Math.Abs(m.Site.Position.Y-p.Y)<=5)
        .MinBy(m=>Survey.Distance(p,m.Site.Position));
    public static string Reach(float distance)=>distance<=Survey.Reveal?"可探出":
        distance<=Survey.Detect?$"仅感应 · 还差 {MathF.Ceiling((distance-Survey.Reveal)*10)/10:F1} m":"感应范围外";
    public bool Place(Vector3 p,Kind kind,bool empty)
    {
        if(Items.Count>=Limit || !float.IsFinite(p.LengthSquared()) ||
           Items.Any(m=>Vector3.Distance(m.Site.Position,p)<.25f))return false;
        Items.Add(new(new(Items.Count+1,p,"Practice",kind,-1),empty));
        return true;
    }
    public void Restart(){foreach(var m in Items)m.Scanned=false;}
    public Result Scan(Vector3 p)
    {
        var pending=Items.Where(m=>!m.Scanned && Math.Abs(m.Site.Position.Y-p.Y)<=5).ToArray();
        Result result=Survey.Simulate(p,pending.Where(m=>!m.Empty).Select(m=>m.Site.Position));
        float covered=result==Result.Empty?Survey.Detect:Survey.Reveal;
        foreach(var m in pending)
            if(Survey.Distance(p,m.Site.Position)<=covered)m.Scanned=true;
        return result;
    }
}
