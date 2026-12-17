namespace PyrosBunny.Core;

// Ordered candidates, not a queue. Always take a fresh gauge snapshot on the next tick.
// Unusable actions are skipped by the client adapter before falling back to the basic combo.
internal static class CombatPriority
{
    public static IEnumerable<uint> Machinist(bool area,int heat,int battery,bool hot,bool ready,bool turret)
    {
        // Do not spend the short overheat window on normal weaponskills.
        if (hot)
        {
            yield return area ? 16497u : 7410u; // Heat Blast upgrades to Blazing Shot
        }
        else if (!area)
        {
            // Spend battery before the generator would overcap it.
            if (!turret && battery>80) yield return 2864;
            yield return 16498; // Drill
            yield return 2872;  // Hot Shot
            if (!turret && battery is >=50 and <=80) yield return 2864;
        }
        if (!hot)
        {
            if (heat>=50 || ready)
            {
                if (!area) yield return 2878;
                yield return 17209; // Hypercharge
            }
            else yield return 7414; // Barrel Stabilizer grants Hypercharge Ready
            if (area) yield return 2876;
        }
        yield return area ? 2890u : 2874u;
    }

    public static IEnumerable<uint> Summoner(bool area,int flow,bool summoned,int attuned,
        bool fire,bool earth,bool wind,bool ruinReady)
    {
        if (summoned) yield return 7429;
        if (attuned>0) yield return area ? 25884u : 25883u;
        if (ruinReady) yield return 7426;
        if (flow>0) yield return area ? 3578u : 181u;
        else yield return area ? 16510u : 16508u;
        if (summoned)
        {
            yield return 25822;
            yield break;
        }
        if (attuned>0) yield break;
        yield return 7427;
        if (earth) yield return 25806;
        if (wind) yield return 25807;
        if (fire) yield return 25805;
    }

    public static IEnumerable<uint> Samurai(bool area,uint combo,int kenki,bool moon,bool flower,bool snow)
    {
        var sen=(moon?1:0)+(flower?1:0)+(snow?1:0);
        if (area ? sen==2 : sen==3) yield return 7867; // Iaijutsu
        if (kenki>=25)
        {
            yield return 7496;
            yield return area ? 7491u : 7490u;
        }
        if (kenki<=50) yield return 16482;
        if (area)
        {
            if (combo==7483) yield return moon && !flower ? 7485u : 7484u;
        }
        else
        {
            if (combo==7477) yield return !moon ? 7478u : !flower ? 7479u : 7480u;
            if (combo==7479) yield return 7482;
        }
    }

    public static IEnumerable<uint> Warrior(bool area,int beast,bool free)
    {
        if (beast>=50 || free) yield return area ? 3550u : 3549u;
        if (!free)
        {
            yield return 7389;
            if (beast<=50) yield return 52;
        }
        if (!area) yield return 7387;
    }

    public static IEnumerable<uint> Reaper(bool area,int soul,bool reaver,bool enhanceGibbet)
    {
        if (reaver)
        {
            yield return area ? 24384u : enhanceGibbet ? 24382u : 24383u;
            yield break;
        }
        if (soul>=50) yield return area ? 24392u : 24389u;
        if (soul<=50) yield return area ? 24381u : 24380u;
    }

    public static IEnumerable<uint> BlackMage(bool area,uint mp,bool fire,bool ice,int hearts,int polyglot)
    {
        if (polyglot>0) yield return 7422;
        if (fire)
        {
            if (area && mp>=800) yield return 162;
            if (!area && mp>=1600) yield return 3577;
            yield return area ? 25793u : 154u;
        }
        else
        {
            if (ice && (hearts<3 || mp<8000)) yield return area ? 159u : 3576u;
            yield return area ? 147u : 152u;
        }
    }
}
