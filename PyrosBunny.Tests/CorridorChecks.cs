using System.Numerics;
using PyrosBunny.Core;

internal static partial class SenseChecks
{
    // z3fc mesh outputs. AF = FATE, AC = crystal, AB = return approach.
    // AS and AK are 13:55:11 and 13:55:29. AT = N25.
    private static List<Vector3> CorridorPath(string edge)=>edge switch
    {
        "AF_AC"=>[
            new(172.410f,679.750f,-514.830f), new(166.960f,680.110f,-448.000f), new(170.940f,677.340f,-384.000f),
            new(171.000f,676.750f,-374.500f), new(164.250f,664.250f,-326.500f), new(128.390f,660.250f,-197.340f)],
        "AF_West"=>[
            new(172.410f,679.750f,-514.830f), new(166.750f,679.750f,-480.000f), new(165.250f,679.750f,-472.250f),
            new(149.000f,679.870f,-424.000f)],
        "West_AC"=>[
            new(149.000f,679.870f,-424.000f), new(156.500f,670.250f,-340.250f), new(163.000f,666.250f,-332.000f),
            new(164.250f,665.250f,-329.500f), new(164.250f,664.250f,-326.500f), new(128.390f,660.250f,-197.340f)],
        "AC_AF"=>[
            new(128.390f,660.250f,-197.340f), new(164.250f,664.250f,-326.500f), new(165.750f,669.750f,-346.250f),
            new(167.000f,679.750f,-448.000f), new(172.410f,679.750f,-514.830f)],
        "AB_AF"=>[
            new(165.940f,673.710f,-362.000f), new(167.000f,679.750f,-448.000f), new(172.410f,679.750f,-514.830f)],
        "AB_West"=>[
            new(165.940f,673.710f,-362.000f), new(149.000f,679.870f,-424.000f)],
        "West_AF"=>[
            new(149.000f,679.870f,-424.000f), new(165.250f,679.750f,-472.250f), new(166.750f,679.750f,-480.000f),
            new(172.410f,679.750f,-514.830f)],
        "AS_AT"=>[
            new(233.170f,679.620f,-490.640f), new(234.500f,680.750f,-496.750f), new(236.250f,680.750f,-499.250f),
            new(244.250f,680.000f,-505.500f), new(246.250f,680.500f,-506.750f), new(246.750f,681.000f,-507.000f),
            new(253.350f,681.740f,-507.480f), new(255.670f,679.710f,-508.000f), new(283.750f,677.500f,-508.500f),
            new(288.250f,676.250f,-508.000f), new(290.250f,676.000f,-507.250f), new(292.150f,675.560f,-506.500f),
            new(298.010f,671.750f,-506.500f), new(320.000f,668.250f,-493.000f), new(334.000f,664.500f,-489.250f),
            new(373.750f,660.000f,-488.000f), new(375.500f,660.000f,-487.000f), new(384.000f,660.000f,-481.500f),
            new(415.500f,660.000f,-448.000f), new(426.750f,665.000f,-435.000f), new(429.000f,666.750f,-431.250f),
            new(441.750f,672.750f,-409.250f), new(444.750f,673.000f,-398.750f), new(448.000f,672.250f,-385.250f),
            new(454.770f,674.940f,-354.430f), new(450.090f,666.900f,-349.080f), new(447.610f,666.340f,-341.590f)],
        "AS_Ridge"=>[
            new(233.170f,679.620f,-490.640f), new(237.250f,679.750f,-497.500f), new(245.000f,679.920f,-516.000f)],
        "AK_AT"=>[
            new(247.610f,681.320f,-507.470f), new(253.240f,681.740f,-507.980f), new(255.560f,679.740f,-508.500f),
            new(283.750f,677.500f,-508.500f), new(288.250f,676.250f,-508.000f), new(290.250f,676.000f,-507.250f),
            new(292.150f,675.560f,-506.500f), new(298.010f,671.750f,-506.500f), new(320.000f,668.250f,-493.000f),
            new(334.000f,664.500f,-489.250f), new(373.750f,660.000f,-488.000f), new(375.500f,660.000f,-487.000f),
            new(384.000f,660.000f,-481.500f), new(415.500f,660.000f,-448.000f), new(426.750f,665.000f,-435.000f),
            new(429.000f,666.750f,-431.250f), new(441.750f,672.750f,-409.250f), new(444.750f,673.000f,-398.750f),
            new(448.000f,672.250f,-385.250f), new(454.770f,674.940f,-354.430f), new(450.090f,666.900f,-349.080f),
            new(447.610f,666.340f,-341.590f)],
        "AK_Ridge"=>[
            new(247.610f,681.320f,-507.470f), new(247.000f,680.250f,-509.500f), new(246.250f,679.750f,-512.000f),
            new(245.000f,679.920f,-516.000f)],
        "Ridge_AT"=>[
            new(245.000f,679.920f,-516.000f), new(283.500f,677.330f,-512.000f), new(283.770f,677.380f,-512.000f),
            new(291.250f,673.750f,-509.500f), new(320.000f,668.250f,-493.000f), new(334.000f,664.500f,-489.250f),
            new(373.750f,660.000f,-488.000f), new(375.500f,660.000f,-487.000f), new(384.000f,660.000f,-481.500f),
            new(415.500f,660.000f,-448.000f), new(426.750f,665.000f,-435.000f), new(429.000f,666.750f,-431.250f),
            new(441.750f,672.750f,-409.250f), new(444.750f,673.000f,-398.750f), new(448.000f,672.250f,-385.250f),
            new(454.770f,674.940f,-354.430f), new(450.090f,666.900f,-349.080f), new(447.610f,666.340f,-341.590f)],
        _=>throw new ArgumentException(edge)
    };

    // Initial NPC positions of the three BossMod recordings.
    private static Vector3[] Pack(int second)=>second switch
    {
        20=>[
            new(150.255f,679.858f,-448.386f), new(198.321f,679.427f,-452.628f), new(135.057f,678.981f,-432.700f),
            new(178.698f,680.355f,-432.731f), new(183.245f,680.306f,-438.590f), new(172.106f,680.215f,-422.171f),
            new(183.124f,680.186f,-413.535f), new(141.192f,679.699f,-439.933f), new(174.853f,679.504f,-457.176f),
            new(169.116f,679.266f,-452.934f), new(194.324f,681.099f,-434.165f), new(100.786f,685.705f,-486.076f),
            new(213.580f,678.512f,-452.140f)],
        39=>[
            new(148.913f,679.593f,-438.041f), new(201.862f,679.076f,-447.929f), new(133.928f,679.424f,-426.169f),
            new(177.440f,680.324f,-432.705f), new(177.020f,680.122f,-439.872f), new(174.343f,680.313f,-419.518f),
            new(183.124f,680.186f,-413.535f), new(141.330f,680.004f,-442.284f), new(183.856f,679.688f,-458.640f),
            new(164.440f,679.551f,-450.253f), new(192.798f,681.009f,-426.841f), new(102.149f,685.729f,-483.994f),
            new(211.475f,678.453f,-457.115f), new(176.219f,679.901f,-411.147f), new(187.045f,677.980f,-397.742f)],
        47=>[
            new(148.913f,679.593f,-438.041f), new(201.862f,679.076f,-447.929f), new(133.968f,679.188f,-429.942f),
            new(173.663f,680.191f,-432.639f), new(177.020f,680.122f,-439.872f), new(175.372f,680.294f,-418.296f),
            new(186.870f,679.992f,-412.652f), new(141.558f,680.186f,-446.036f), new(183.856f,679.688f,-458.640f),
            new(161.395f,679.618f,-448.508f), new(176.219f,679.901f,-411.147f), new(192.798f,681.009f,-426.841f),
            new(103.716f,685.813f,-481.590f), new(187.045f,677.980f,-397.742f), new(211.475f,678.453f,-457.115f)],
        _=>throw new ArgumentException()
    };

    public static void Corridors(Action<bool,string> check)
    {
        foreach(var scenario in new[]{"out","back","clear","blocked","partial","timeout","AS","AK"})
        foreach(var second in scenario is "out" or "back" ? new[]{20,39,47} : new[]{47})
        {
            var back=scenario=="back";
            var ridge=scenario is "AS" or "AK";
            var direct=CorridorPath(ridge ? scenario+"_AT" : back ? "AB_AF" : "AF_AC");
            var player=direct[0];
            var h=new Hunt();
            h.Select(true);
            h.Update(795,!back,player);
            var m=new NavigationChecks.Mesh();
            var mobs=Pack(second).Select((p,i)=>new NorthThreat((ulong)i+1,p,0.6f,Detection:Sense.Hawk,NameId:7833)).ToList();
            if (ridge) mobs=[new(61,new(240.19226f,679.68823f,-518.51685f),1.9f,Detection:Sense.Sound),
                new(95,new(226.52014f,679.4335f,-490.74545f),1.9f,Detection:Sense.Sound)];
            if (scenario=="clear") mobs=[new(1,new(211,680,-436),0.6f,Detection:Sense.Hawk)];
            if (scenario=="blocked") mobs.Add(new(101,Navigation.HiveWest,1,Detection:Sense.Sound));
            var nav=new Navigation(h,m){Threats=()=>mobs};
            nav.Quiet.Mode=new Mode();
            long now=0;
            void Reply(List<Vector3> path)
            {
                var req=m.Request;
                m.Request=new();
                req.SetResult(path);
                nav.Tick(player,false,now+=100);
            }
            if (back)
            {
                var entry=player;
                var ac=CorridorPath("AC_AF");
                player=ac[0];
                nav.Threats=()=>[];
                nav.ReturnHome(player,0);
                Reply(ac);
                nav.Threats=()=>mobs;
                check(m.Moves==1,"Return before pack is loaded");
                player=entry;
                m.Path=direct.Skip(1).ToList();
                nav.Tick(player,false,now+=200);
                check(m.Stops==1,"Compare on approach");
            }
            else
            {
                if (ridge)
                {
                    h.Observe(new(player,new(Bearing.SE,RangeBand.Far),0));
                    nav.StartProbe(direct[^1],player,0);
                }
                else nav.ToShard(direct[^1],player,0);
                Reply(direct);
            }
            var via=ridge ? Navigation.RidgeNorth : Navigation.HiveWest;
            check(m.Destination==via,"Compare "+scenario+" "+nav.Status);
            if (scenario=="timeout")
            {
                var token=m.Token;
                nav.Tick(player,false,now+=2000);
                check(token.IsCancellationRequested,"Cancel timed out optional leg");
            }
            else if (scenario=="partial") Reply([player]);
            else
            {
                Reply(CorridorPath(ridge ? scenario+"_Ridge" : back ? "AB_West" : "AF_West"));
                Reply(CorridorPath(ridge ? "Ridge_AT" : back ? "West_AF" : "West_AC"));
            }
            check(nav.IsMoving && m.Path[^1]==direct[^1],"Complete path "+scenario+" "+nav.Status);
            check(m.Path.Contains(via)==(ridge || scenario is "out" or "back"),"Route selection "+scenario+" "+second);
            if (ridge)
            {
                var distance=Navigation.RockDistance(player,m.Path);
                check(scenario=="AS" ? distance>5 : m.Path[1].Z<player.Z,"Rock diversion "+scenario);
                check(nav.Quiet.Active && new NorthAvoidance{CanWalk=true}.IsClear(player,m.Path,mobs),
                    "Stay walking outside tree contact "+scenario);
                Console.WriteLine($"Ridge {scenario} z3fc: closest {distance:F2}, bend {via}");
            }
            else if (scenario is "out" or "back")
            {
                var previous=player;
                var clearance=float.MaxValue;
                foreach (var vertex in m.Path)
                {
                    foreach (var bee in mobs)
                        clearance=Math.Min(clearance,NorthAvoidance.Distance(previous,vertex,bee.Position).Distance-bee.HitboxRadius);
                    previous=vertex;
                }
                check(clearance>=2.6f,"Stay clear of bees "+scenario+" "+second);
                Console.WriteLine($"Hive 13:42:{second} {scenario}: {Navigation.TravelSeconds(player,direct,mobs,false):F2} -> {Navigation.TravelSeconds(player,m.Path,mobs,false):F2}s, edge {clearance:F2}y");
            }
            nav.Stop();
        }
    }
}
