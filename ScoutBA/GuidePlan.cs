using System.Numerics;

namespace ScoutBA;

// Map each station to the targets it can check, independently of camera distance.
internal sealed class GuidePlan
{
    readonly Dictionary<Spot,int[]> targets=Points.Spots.ToDictionary(spot=>spot,
        spot=>Enumerable.Range(0,Points.All.Length).Where(i=>Covers(spot,Points.All[i])).ToArray());
    readonly bool[] pending=new bool[Points.All.Length];

    static bool Covers(Spot spot,Site site)
    {
        if(spot.Key!=site.Key)return false;
        // These stations are in the adjacent room and only sense a side door.
        if(spot.Tip is "雷房左侧门" or "风房右侧门" or "36m门")
            return site.Kind==Kind.Portal && Survey.Distance(spot.Position,site.Position)<=Survey.Detect;
        return Survey.Distance(spot.Position,site.Position)<=Survey.Reveal;
    }

    public void Refresh(Survey survey,Dictionary<Site,Vector3> observed,Dictionary<string,Vector3> extraSingles)
    {
        for(int i=0;i<pending.Length;i++){
            var site=Points.All[i];
            pending[i]=survey.Pending(i) && !extraSingles.ContainsKey(site.Key);
            if(!pending[i])continue;
            foreach(var known in observed.Keys){
                if(known.Group!=site.Group)continue;
                if(site.Group==0 && known.Id!=site.Id && known.Id%3==site.Id%3)continue;
                pending[i]=false;
                break;
            }
        }
    }

    public bool Candidate(int i)=>pending[i];

    public string? Tip(Spot spot,Survey survey)
    {
        bool door=false,bomb=false;
        foreach(int i in targets[spot]){
            var site=Points.All[i];
            if(!pending[i] || survey.GuideGroupDone(site.Group))continue;
            if(site.Kind==Kind.Portal)door=true;else bomb=true;
        }
        if(!door && !bomb)return null;
        if(spot.Tip.Contains("门+")){
            if(!bomb)return "15m门";
            if(!door)return spot.Tip.Replace("门+","");
        }
        return spot.Tip;
    }
}
