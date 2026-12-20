using System.Numerics;
using PyrosBunny.Core;

internal static partial class SenseChecks
{
    public static void Calibrate(Action<bool,string> check)
    {
        // PyrosAtlas mobs.csv at target_on. Distance is player centre to NPC
        // hitbox edge. Exclude the previously identified turning 7841 sample.
        (uint Name,float Radius,(float Edge,float Angle)[] Samples)[] groups=[
            (7829,1.7f,[(7.932f,0.5f), (7.589f,9.0f), (8.289f,24.8f), (5.026f,0.3f), (5.230f,34.2f), (5.644f,6.2f), (8.522f,42.1f), (6.674f,39.6f), (4.818f,4.9f)]),
            (7830,2.0f,[(6.088f,8.4f), (8.005f,38.5f), (6.296f,6.6f), (4.246f,14.8f), (7.411f,20.2f), (7.010f,14.2f), (7.946f,9.2f), (6.302f,26.7f), (7.757f,22.1f), (5.658f,35.3f)]),
            (7832,3.7f,[(8.624f,25.0f), (3.083f,37.4f), (8.241f,4.0f), (8.768f,11.3f), (7.641f,15.2f), (1.861f,35.5f), (3.805f,40.3f), (8.498f,1.4f)]),
            (7835,3.0f,[(2.596f,28.5f), (0.854f,42.6f), (8.252f,5.0f), (4.878f,23.7f), (7.273f,13.6f), (7.558f,13.9f)]),
            (7836,2.47f,[(8.702f,11.2f), (8.340f,5.5f), (3.983f,36.5f), (4.766f,43.1f)]),
            (7837,3.0f,[(5.674f,26.4f), (1.792f,32.6f), (8.577f,8.2f), (7.238f,6.2f), (6.144f,11.6f), (5.310f,4.8f)]),
            (7838,3.6f,[(7.229f,8.7f), (7.895f,11.2f), (1.553f,12.2f), (3.377f,3.9f), (7.638f,37.1f), (0.236f,16.0f), (3.177f,17.9f), (-1.459f,21.8f), (9.104f,5.2f), (0.357f,21.8f), (7.940f,43.5f)]),
            (7839,4.0f,[(7.758f,0.7f), (4.671f,24.9f), (5.850f,43.3f), (7.959f,10.5f)]),
            (7840,1.7f,[(6.080f,35.6f), (7.933f,10.7f), (9.860f,15.4f), (3.332f,4.8f), (3.568f,27.9f), (7.967f,18.0f), (7.698f,12.4f), (7.240f,8.2f), (4.210f,17.9f), (4.605f,13.3f)]),
            (7841,1.6f,[(6.545f,26.3f), (8.667f,23.5f), (2.198f,30.8f), (8.235f,9.0f), (8.818f,15.4f), (9.161f,24.4f), (6.263f,23.9f), (7.101f,9.2f)]),
            (7842,2.0f,[(3.313f,15.9f), (7.422f,33.3f), (6.993f,2.5f), (6.890f,6.5f)]),
            (7843,4.0f,[(8.249f,8.3f), (5.280f,32.4f), (6.502f,33.5f), (2.262f,28.7f), (8.385f,36.0f), (8.468f,8.4f), (8.040f,47.5f)]),
            (7844,4.0f,[(7.064f,5.1f), (6.972f,0.1f), (7.792f,29.9f), (4.516f,0.3f), (2.984f,27.2f), (2.361f,22.5f)]),
            (7846,2.0f,[(4.163f,44.5f), (3.944f,40.4f), (7.913f,7.9f), (8.515f,6.9f), (6.805f,28.9f)]),
            (7847,3.0f,[(8.017f,3.9f), (8.414f,2.7f), (7.801f,3.5f), (4.601f,32.8f), (4.388f,21.4f), (5.830f,6.8f)]),

        ];
        var avoid=new NorthAvoidance();
        foreach (var (name,radius,samples) in groups)
        {
            var mob=new NorthThreat(1,default,radius,Detection:NorthSenses.Classify(name),NameId:name);
            foreach(var (edge,angle) in samples)
            {
                var rad=angle*MathF.PI/180;
                var dir=new Vector3(MathF.Sin(rad),0,MathF.Cos(rad));
                check(!avoid.IsClear(dir*20,[dir*(radius+edge)],[mob]),$"Recorded aggro {name} {edge} {angle}");
            }
        }
        avoid.CanWalk=true;
        var bee=new NorthThreat(1,new(163.60966f,671.6562f,-353.18375f),0.6f,Detection:Sense.Hawk,NameId:7833);
        Vector3 p=new(160.89555f,672.21844f,-353.17242f);
        check(!avoid.IsClear(p-Vector3.UnitZ*8,[p+Vector3.UnitZ*8],[bee]),"15:00:42 avoid logged near pass");
        check(avoid.IsClear(p,[p-Vector3.UnitX*4],[bee]),"Leave bee clearance without deadlock");
        foreach(var (sense,margin) in new[]{(Sense.Hawk,2.3f),(Sense.Sound,1.75f),(Sense.SleepingDragon,1.75f)})
        {
            var mob=bee with {Detection=sense};
            bool Clear(float d)=>avoid.IsClear(mob.Position+new Vector3(d,0,-10),[mob.Position+new Vector3(d,0,10)],[mob]);
            check(!Clear(mob.HitboxRadius+margin-0.05f) && Clear(mob.HitboxRadius+margin+0.05f),"Walk buffer "+sense);
            check(avoid.DangerRadius(mob with {Pursuing=true})==mob.HearingRange,"Pursuit "+sense);
        }
        Console.WriteLine($"Calibration: {groups.Sum(g=>g.Samples.Length)} target_on samples, {groups.Length} sight species, 15:00:42 bee pass");
    }
}
