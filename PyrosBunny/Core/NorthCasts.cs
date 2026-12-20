using System.Numerics;

namespace PyrosBunny.Core;

internal readonly record struct NorthCasts(Vector3? Danger,Vector3? Boost,float Seconds);

internal sealed partial class FateLoop
{
    private Vector3? dangerCentre,boostCentre;
    private long dangerUntil,boostUntil,nextMechanic;
    private bool avoiding;
    private int directionTrial;

    private void ResetNorthCasts()
    {
        dangerCentre=boostCentre=null;
        dangerUntil=boostUntil=nextMechanic=directionTrial=0;
        avoiding=false;
    }

    // Read the telegraph during the cast; retain it briefly for the server snapshot.
    private bool HandleNorthCasts(Vector3 player,long now)
    {
        var cast=battle.ReadNorthCasts();
        if (cast.Danger is { } centre)
        {
            if (dangerCentre!=centre) { directionTrial=0; nextMechanic=0; }
            dangerCentre=centre;
            dangerUntil=now+350;
        }
        if (now>=dangerUntil) dangerCentre=null;
        if (cast.Boost is { } rabbit)
        {
            boostCentre=rabbit;
            boostUntil=now+300;
        }
        if (now>=boostUntil) boostCentre=null;
        // A distant circle must not freeze combat or suppress a reachable rabbit.
        // Re-evaluate each tick as we approach its outer buffer.
        var dodge=dangerCentre is { } hazard && Locator.Horizontal(player-hazard)<10f;
        if (!dodge && ClearHawk(player,now)) return true;
        var own=nav.Fighting && approachKind==ApproachKind.Mechanic;
        if (!dodge && (boostCentre==null || now<engageAt || battle.HoldingTenChiJin))
        {
            if (own) nav.Stop("");
            if (approachKind==ApproachKind.Mechanic)
            {
                nextPath=nextMechanic=directionTrial=0;
                approachKind=ApproachKind.FiringPosition;
                spacing.Reset();
            }
            return false;
        }
        var centrePoint=(dodge ? dangerCentre : boostCentre)!.Value;
        var distance=Locator.Horizontal(player-centrePoint);
        var move=dodge ? distance<6.3f : distance>8.6f;
        // Do not abandon an attack for a buff that will resolve before we arrive.
        if (!dodge && move && (cast.Boost==null || (!own || avoiding) && distance-8.6f>Math.Max(0,cast.Seconds-0.25f)*6))
        {
            if (own) nav.Stop("");
            if (own) nextPath=0;
            return false;
        }
        if (nav.Fighting && (!own || !move || avoiding!=dodge ||
            (nav.Target is { } goal && (dodge ? Locator.Horizontal(goal.World-centrePoint)<6.5f :
                Locator.Horizontal(goal.World-centrePoint)>8.5f))))
        {
            nav.Stop("");
            nextMechanic=0;
        }
        avoiding=dodge;
        approachKind=ApproachKind.Mechanic;
        if (move && !nav.Active && now>=nextMechanic && nav.CanAutoStart)
        {
            nextMechanic=now+200;
            var outward=player-centrePoint;
            outward.Y=0;
            if (outward.LengthSquared()<0.01f)
            {
                outward=Hunt.NorthSpawn-centrePoint;
                outward.Y=0;
                if (outward.LengthSquared()<0.01f) outward=Vector3.UnitX;
            }
            outward=Vector3.Normalize(outward);
            var side=new Vector3(-outward.Z,0,outward.X);
            for(int i=0;i<16;i++)
            {
                var n=(i+directionTrial)%16;
                var angle=((n+1)/2)*(n%2==0 ? -1 : 1)*MathF.PI/8;
                var raw=centrePoint+(outward*MathF.Cos(angle)+side*MathF.Sin(angle))*(dodge ? 7.5f : 6.5f);
                if (nav.CombatGround(raw) is not { } ground) continue;
                var gap=Locator.Horizontal(ground-centrePoint);
                if (dodge ? gap<6.7f : gap>8f) continue;
                if (!dodge && Locator.Horizontal(ground-player)>cast.Seconds*6+2) continue;
                nav.Engage(ground,player,now,precise:true,dodgeSilica:dodge);
                directionTrial=(n+1)%16;
                break;
            }
        }
        if (!move) directionTrial=0;
        if (now>=engageAt && !game.Occupied && !battle.Casting && now>=nextAction)
        {
            var units=battle.Nearby().Where(u=>u.Enemy || u.Player).DistinctBy(u=>u.Id).ToArray();
            var range=BasicActions.Range(battle.Job,true);
            var foe=FateTarget.Choose(units,player,range,focus);
            if (foe.Enemy && Vector3.Distance(player,foe.Position)<=range+foe.Radius && (!move || range>3))
            {
                if (focus!=foe.Id) { ReleaseTarget(); focus=foe.Id; lastAttack=now; }
                var aim=battle.Delegated ? new CombatAim(foe,1) : battle.BasicArea.Best(player,foe,units);
                if (!aim.Area) aim=new(foe,1);
                Attack(aim,units,now,move && !battle.Delegated);
                if (!Enabled) return true;
            }
        }
        Status=dodge ? (move ? "躲避硅化落点。" : "已在硅化范围外，等待结算。")
            : move ? "靠近北兔，准备接收增伤。" : "已在北兔增伤范围内，等待结算。";
        return true;
    }
}
