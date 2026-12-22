using System.Numerics;

namespace ScoutBA;

internal enum Sense { Sight, Sound, Magic, Blood }
internal enum Result { Unknown, Found, Nearby, Empty, Manual }

// The same action can arrive through log, toast and chat in separate frames.
internal sealed class SurveyEvents
{
    long? last;
    public void Reset()=>last=null;
    public bool Accept(Result result,long now)
    {
        if(result==Result.Unknown || (last is long t && now-t<1500))return false;
        last=now;
        return true;
    }
    public static Result FromLog(uint id)=>id switch
    {
        9103=>Result.Found, 9104=>Result.Nearby, 9105=>Result.Empty, _=>Result.Unknown
    };
}

internal sealed class Survey(Site[]? sites=null,bool independentQuadrants=false)
{
    public const float Reveal = 15, Detect = 36;

    public static Result Simulate(Vector3 player, IEnumerable<Vector3> hidden)
    {
        var result = Result.Empty;
        foreach (var point in hidden)
        {
            float d = Distance(point,player);
            if (d <= Reveal) return Result.Found;
            if (d <= Detect) result = Result.Nearby;
        }
        return result;
    }

    public static float Distance(Vector3 a,Vector3 b) =>
        Vector2.Distance(new(a.X,a.Z),new(b.X,b.Z));

    public static Result Parse(string text) => text.Trim().TrimEnd('!', '！','。') switch
    {
        "发现了隐藏的陷阱" => Result.Found,
        "附近感觉到有隐藏的陷阱" => Result.Nearby,
        "附近没感觉到隐藏的陷阱" => Result.Empty,
        _ => Result.Unknown
    };

    public readonly Site[] Sites = sites??Points.All;
    public Site? Match(Vector3 pos)
    {
        // Only the four separated sites in each second room use the wider tolerance.
        foreach(var site in Sites)
            if(Math.Abs(site.Position.Y-pos.Y)<3 &&
                Distance(site.Position,pos)<(site.SecondRoom || site.Kind==Kind.Portal?1.5f:.1f))return site;
        return null;
    }
    readonly HashSet<int> hidden = [];
    readonly Stack<(List<int> Removed,int? GuideGroup)> history = [];
    readonly HashSet<int> foundGroups=[];
    public bool GuideGroupDone(int group)=>foundGroups.Contains(group);
    public bool Pending(int index) => !hidden.Contains(index);
    public int Steps => history.Count;
    public void Reset() { history.Clear(); hidden.Clear(); foundGroups.Clear(); }
    public void Undo()
    {
        if(!history.TryPop(out var last))return;
        hidden.ExceptWith(last.Removed);
        if(last.GuideGroup is int group)foundGroups.Remove(group);
    }

    public int Scan(Result result, Vector3 position, IEnumerable<Vector3> recent,
        IEnumerable<Vector3>? confirmed=null)
    {
        if(result==Result.Unknown) return 0;
        var samples=recent.Append(position).ToArray();
        var pending=Enumerable.Range(0,Sites.Length).Where(Pending).ToArray();
        HashSet<int> changed=[];
        List<int> sensed=[];
        List<int> revealed=[];
        foreach(int i in pending)
        {
            var a=Sites[i];
            bool Inside(Vector3 p,float r)=>Math.Abs(p.Y-a.Position.Y)<=5 && Distance(a.Position,p)<=r;
            if(result==Result.Found && samples.Any(p=>Inside(p,Reveal)))revealed.Add(i);
            float radius=result==Result.Empty?Detect:Reveal;
            // A moving player can just have crossed the 15 m line in a second room.
            if(a.SecondRoom ? Inside(position,radius) : samples.All(p=>Inside(p,radius)))
            {
                changed.Add(i);
                if(!independentQuadrants && result==Result.Nearby && a.Group==0)
                    changed.UnionWith(pending.Where(j=>Sites[j].Group==0 && Sites[j].Id%3==a.Id%3));
            }
            else if(result==Result.Nearby && samples.Any(p=>Inside(p,Detect))) sensed.Add(i);
        }
        void EliminateAlternatives(List<int> possible)
        {
            if(possible.Count==0) return;
            int group=Sites[possible[0]].Group;
            if(possible.Any(i=>Sites[i].Group!=group)) return;
            if(group==0 && independentQuadrants){
                // A nearby result may refer to any other quadrant. Only a
                // confirmed object can retire the alternatives in its quadrant.
                return;
            }
            foreach(int j in pending)
                if(Sites[j].Group==group && !possible.Any(i=>group==0 ? Sites[i].Id%3==Sites[j].Id%3 : i==j))
                    changed.Add(j);
        }
        EliminateAlternatives(sensed);
        // A second room has one trap. Once found, even before the object loads,
        // its location cannot be a point outside every possible reveal circle.
        if(revealed.Count>0 && revealed.All(i=>Sites[i].SecondRoom))
            EliminateAlternatives(revealed);
        if(confirmed!=null)
            foreach(var p in confirmed)
            {
                int i=Array.IndexOf(Sites,Match(p));
                if(i<0) continue;
                if(independentQuadrants && Sites[i].Group==0)
                    changed.UnionWith(pending.Where(j=>Sites[i].SameQuadrant(Sites[j])));
                else EliminateAlternatives([i]);
                if(Pending(i)) changed.Add(i);
            }
        // Only retire guides on an unambiguous single-bomb result. This does
        // not remove safety markers while waiting for a visible game object.
        int? guideGroup=null;
        if(revealed.Count>0){
            var hit=Sites[revealed[0]];
            if(hit.Kind!=Kind.Portal && hit.Group>0 && revealed.All(i=>Sites[i].Group==hit.Group)
                && foundGroups.Add(hit.Group))guideGroup=hit.Group;
        }
        if(changed.Count>0 || guideGroup!=null)
        {
            hidden.UnionWith(changed);
            history.Push(([..changed],guideGroup));
        }
        return changed.Count;
    }
}
