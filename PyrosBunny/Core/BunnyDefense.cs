using System.Numerics;

namespace PyrosBunny.Core;

// Runs only while a south-bunny departure is pending. The normal FATE loop
// has released its target by then and the treasure survey has not started.
internal sealed class BunnyDefense(Navigation nav, ICoffers game, IFateBattle battle)
{
    private const float MaxDistanceSquared=35*35;
    private ulong focus;
    private long nextAction, nextPath;
    private int dismounts;
    private Vector3? origin;

    private void Release()
    {
        if (nav.Defending) nav.Stop("");
        if (focus!=0) battle.Release();
        focus=0;
        nextPath=0;
    }

    public void Stop()
    {
        Release();
        origin=null;
        dismounts=0;
        nextAction=0;
    }

    public string Tick(Vector3 player,long now,bool occupied)
    {
        origin??=player;
        // Do not chase a mob away from the reward area or take over a manual route.
        if (!FateLoop.NearEvent(origin.Value,nav.North) || Vector3.DistanceSquared(origin.Value,player)>MaxDistanceSquared ||
            nav.Active && !nav.Defending)
        {
            Release();
            return "已获得南兔，等待脱战。";
        }

        var foe=battle.Attackers()
            .Where(u=>Vector3.DistanceSquared(u.Position,origin.Value)<=MaxDistanceSquared &&
                      Vector3.DistanceSquared(u.Position,player)<=MaxDistanceSquared)
            .OrderByDescending(u=>u.Id==focus)
            .ThenBy(u=>Vector3.DistanceSquared(player,u.Position)).FirstOrDefault();
        if (foe.Id!=focus)
        {
            Release();
            focus=foe.Id;
        }
        if (focus==0) return "已获得南兔，未发现正在攻击你的普通敌怪，等待脱战。";
        if (occupied) return "出发前清怪，等待角色空闲。";
        if (game.Mounted)
        {
            if (dismounts>=3) return "出发前清怪，请手动下坐骑。";
            if (now>=nextAction)
            {
                game.Dismount();
                dismounts++;
                nextAction=now+1500;
            }
            return "已获得南兔，正在下坐骑准备清怪。";
        }
        var range=BasicActions.Range(battle.Job,true);
        if (range<=0) return "当前职业没有可用的单体技能，请手动脱战。";
        if (Vector3.Distance(player,foe.Position)>range+foe.Radius)
        {
            if (nav.Defending && Vector3.Distance(nav.Target!.Value.World,foe.Position)>4)
                nav.Stop("");
            if (now>=nextPath && nav.CanAutoStart)
            {
                nav.Intercept(foe.Position,player,now);
                nextPath=now+1100;
            }
            return "已获得南兔，正在接近攻击你的敌怪。";
        }
        if (nav.Defending) nav.Stop("");
        if (now>=nextAction)
        {
            nextAction=now+250;
            battle.Defend(foe);
        }
        return battle.Problem ?? (battle.Delegated
            ? "已选中攻击你的敌怪，等待输出插件清怪后寻宝。"
            : "正在清理攻击你的敌怪，脱战后开始寻宝。");
    }
}
