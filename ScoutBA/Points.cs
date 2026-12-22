using System.Numerics;

namespace ScoutBA;

// Numeric reference: https://github.com/iVeigar/BAHelper/tree/4e8efec4647924878b16f3fd387e37b939e14ee1/BAHelper/Modules/Trapper
internal record Zone(string Key,string Name,Vector3 Min,float Width,float Depth)
{
    public Vector3 Center => Min+new Vector3(Width/2,0,Depth/2);
    public bool IsElementRoom=>Key.EndsWith("Room1",StringComparison.Ordinal) || Key.EndsWith("Room2",StringComparison.Ordinal);
    public bool Contains(Vector3 p) => Math.Abs(p.Y-Min.Y)<5 && Math.Abs(p.X-Center.X)<=Width/2 && Math.Abs(p.Z-Center.Z)<=Depth/2;
}
internal record Spot(string Key,Vector3 Position,float Radius,string Tip)
{
    public Site? SenseDoor=>Key is "FireRoom1" or "EarthRoom1"
        ? Array.Find(Points.All,s=>s.Key==Key && s.Kind==Kind.Portal) : null;
    public bool Ready(Vector3 player) => Survey.Distance(player,Position)<=Radius;
}
internal enum Kind { BigBomb, SmallBomb, Portal }
internal record Site(int Id,Vector3 Position,string Key,Kind Kind,int Group)
{
    public bool SecondRoom=>Id is >=61 and <=84;
    public bool SameQuadrant(Site other)=>Group==0 && other.Group==0 && Id/3==other.Id/3;
    // Compare the candidate and the player's range ring on the same plane.
    public Vector3 MarkerAt(Vector3 player)=>Kind==Kind.Portal && (Key is "FireRoom1" or "EarthRoom1")
        ? new(Position.X,player.Y,Position.Z) : Position;
    public bool Estimated=>Id is 108 or 109 or 118 or 119;
    public string Grid=>Id switch {
        100=>"H9",101=>"E6",102=>"H3",103=>"K6",104=>"G1",105=>"K4",106=>"D4",108=>"H8",109=>"I11",
        110=>"I6",111=>"F9",112=>"E3",113=>"C6",114=>"E1",115=>"H5",116=>"F8",118=>"K5",119=>"G8",
        _=>""
    };
    public bool Boxed=>Id is >=100 and <=103 or >=110 and <=113;
    public string Code=>Group switch {
        -1=>"假设",
        0=>$"{((Id/3) switch {0=>"西北",1=>"西南",2=>"东北",_=>"东南"})}{Id%3+1}",
        12 or 15 or 18=>("ABC"[Group==15?2-(Id-Group):Id-Group]).ToString(),
        100 or 110=>Grid==""?"补录":(Estimated?"≈":"")+Grid,
        _=>""
    };
    public float Radius => Kind switch { Kind.BigBomb=>5,Kind.SmallBomb=>3,_=>1 };
    public float Blast => Kind switch { Kind.BigBomb=>7,Kind.SmallBomb=>8,_=>0 };
}
internal record Profile(string Name,Sense Sense,float Range);
internal static class Points
{
    // LVD_Trap_01 PopRange centers, in approach / left / right / far order.
    // These are generation anchors, not confirmed trap sites.
    public static readonly Vector3[] RaidenAnchors=[
        new(97.44351f,56,457.9873f),new(111.8435f,56,443.4873f),
        new(111.8435f,56,472.4873f),new(126.6435f,56,457.9873f)];
    public static readonly Vector3[] SecondAnchors=[
        new(-286.9322f,48,443.5432f),new(-272.5322f,48,458.0432f),
        new(-301.5322f,48,458.0432f),new(-287.0322f,48,472.5432f)];
    public static readonly Vector3 CircularChest=new(-.01531209f,22.61139f,636.7438f);
    public static readonly Vector3 Treasure=new(111.8944f,80.00668f,284.4434f);
    public static readonly Dictionary<uint,Profile> Profiles=new()
    {
        [7985]=new("维京人偶",Sense.Sight,15f),
        [7986]=new("法师人偶",Sense.Sight,15f),
        [7987]=new("抄写员",Sense.Sight,16f),
        [7988]=new("比布鲁斯",Sense.Sight,17f),
        [7989]=new("半人马",Sense.Sight,16f),
        [7990]=new("永世珍本",Sense.Sight,16f),
        [7991]=new("智蛙",Sense.Sight,16.6f),
        [7992]=new("卡尔克布莉娜",Sense.Sight,16f),
        [7993]=new("逻各斯",Sense.Blood,16f),
        [7994]=new("扇",Sense.Sight,16f),
        [7996]=new("魔导书",Sense.Sound,14.8f),
        [7997]=new("斯卡尼特",Sense.Sight,15.6f),
        [7998]=new("卡尔克",Sense.Sight,15f),
        [7999]=new("布莉娜",Sense.Sight,15f),
        [8000]=new("石像魔",Sense.Sight,15.4f),
        [8002]=new("之眼",Sense.Sight,16f),
        [8003]=new("元精",Sense.Magic,16f),
        [8004]=new("死魂",Sense.Blood,16f),
    };
    public static readonly Zone[] Zones = [
        new("Entry", "总部塔入口", new(-73f, -60f, 650f), 132f, 203f),
        new("CorridorFromArt", "黑枪后走廊", new(-95f, 7f, 602f), 32f, 25f),
        new("CorridorFromOwain", "白枪后走廊", new(63f, 7f, 602f), 32f, 25f),
        new("CircularPlatform", "圆形平台房间", new(-32f, 22.124f, 580f), 64f, 64f),
        new("OctagonRoomFromRaiden", "莱汀后平台", new(80f, 56f, 426f), 64f, 64f),
        new("OctagonRoomToRoomGroup1", "一查前平台", new(80f, 80f, 282f), 64f, 64f),
        new("OctagonRoomToRoomGroup2", "二查前平台", new(-319f, 48f, 426f), 64f, 64f),
        new("IceRoom1", "冰", new(-104f, 80f, 254f), 48f, 57f),
        new("LightningRoom1", "雷", new(-40f, 80f, 254f), 48f, 57f),
        new("FireRoom1", "火", new(24f, 80f, 254f), 48f, 57f),
        new("WaterRoom1", "水", new(-104f, 80f, 317f), 48f, 57f),
        new("WindRoom1", "风", new(-40f, 80f, 317f), 48f, 57f),
        new("EarthRoom1", "土", new(24f, 80f, 317f), 48f, 57f),
        new("IceRoom2", "冰", new(-248f, 48f, 398f), 48f, 50f),
        new("LightningRoom2", "雷", new(-184f, 48f, 398f), 48f, 50f),
        new("FireRoom2", "火", new(-120f, 48f, 398f), 48f, 50f),
        new("WaterRoom2", "水", new(-248f, 48f, 468f), 48f, 50f),
        new("WindRoom2", "风", new(-184f, 48f, 468f), 48f, 50f),
        new("EarthRoom2", "土", new(-120f, 48f, 468f), 48f, 50f),
    ];
    public static readonly Spot[] Spots = [
        new("CorridorFromArt", new(-89.7f, 6.992835f, 614.9432f), 1.2f, "黑枪三点"),
        new("CorridorFromOwain", new(89.7f, 6.992835f, 615.0432f), 1.2f, "白枪三点"),
        new("CircularPlatform", new(-26f, 22.12425f, 624f), 1f, "A"),
        new("CircularPlatform", new(-13f, 22.12425f, 635.2f), 1f, "B"),
        new("CircularPlatform", new(13f, 22.12425f, 635.2f), 1f, "D"),
        new("CircularPlatform", new(26f, 22.12425f, 624f), 1f, "C"),
        new("CircularPlatform", new(5.4f, 22.611395f, 610.9f), 1f, "F"),
        new("CircularPlatform", new(-5.28f, 22.611395f, 611.42f), 1f, "E"),
        new("CircularPlatform", new(-14f,22.12425f,610f), 1f, "G"),
        new("OctagonRoomFromRaiden", new(90.8f, 56.00004f, 458f), 1f, "0"),
        new("OctagonRoomFromRaiden", new(105.5f, 56.00004f, 470.5f), 1f, "A-1"),
        new("OctagonRoomFromRaiden", new(105.5f, 56.00004f, 445.5f), 1f, "A-2"),
        new("OctagonRoomFromRaiden", new(119.3f, 56.00004f, 470.5f), 1f, "B-1"),
        new("OctagonRoomFromRaiden", new(128.8f, 56.00004f, 458f), 1f, "B-2"),
        new("OctagonRoomFromRaiden", new(124.5f, 56.00004f, 450.7f), 1f, "B-3"),
        new("OctagonRoomToRoomGroup1", new(111.975f, 80f, 300f), 1.9f, "宝箱三点"),
        new("OctagonRoomToRoomGroup2", new(-287f, 48.00002f, 436.8f), 1f, "0"),
        new("OctagonRoomToRoomGroup2", new(-299.5f, 48.00002f, 451f), 1f, "A-1"),
        new("OctagonRoomToRoomGroup2", new(-274.5f, 48.00002f, 451f), 1f, "A-2"),
        new("OctagonRoomToRoomGroup2", new(-299.5f, 48.00002f, 465.3f), 1f, "B-1"),
        new("OctagonRoomToRoomGroup2", new(-287f, 48.00002f, 474.8f), 1f, "B-2"),
        new("OctagonRoomToRoomGroup2", new(-279.69f, 48.00002f, 470.5f), 1f, "B-3"),
        new("OctagonRoomToRoomGroup2", new(-272f,48f,466f), 1f, "B-4"),
        new("IceRoom1", new(-79.93199f, 80.00002f, 295.2f), 0.3f, "15m前排雷"),
        new("IceRoom1", new(-91.4f, 80.00002f, 278.5f), 0.3f, "15m门+雷"),
        new("IceRoom1", new(-68.58f, 80.00002f, 278.5f), 0.3f, "15m门+雷"),
        new("LightningRoom1", new(-64.66f, 80.00002f, 278.71f), 1f, "雷房左侧门"),
        new("LightningRoom1", new(-16.1f, 79.999954f, 295.2f), 0.3f, "15m脸雷"),
        new("LightningRoom1", new(-27.4f, 79.999954f, 278.5f), 0.3f, "15m门+雷"),
        new("LightningRoom1", new(-4.58f, 79.999954f, 278.5f), 0.3f, "15m门+雷"),
        new("FireRoom1", new(48.00245f, 80.0f, 299.5596f), 0.5f, "36m门"),
        new("WaterRoom1", new(-79.93199f, 80.00000f, 332.8f), 0.3f, "15m前排雷"),
        new("WaterRoom1", new(-91.4f, 80.00000f, 349.5f), 0.3f, "15m门+雷"),
        new("WaterRoom1", new(-68.58f, 80.00000f, 349.5f), 0.3f, "15m门+雷"),
        new("WindRoom1", new(-64.66f, 80.00000f, 349.2432f), 1.2f, "风房右侧门"),
        new("WindRoom1", new(-16.0f, 79.999954f, 343.93f), 0.3f, "中心雷"),
        new("WindRoom1", new(-27.4f, 79.999954f, 349.5f), 0.3f, "15m门+侧雷"),
        new("WindRoom1", new(-4.6f, 79.999954f, 349.5f), 0.3f, "15m门+侧雷"),
        new("EarthRoom1", new(47.90245f, 80f, 328.8596f), 0.5f, "36m门"),
        new("IceRoom2", new(-224.042f, 48.00005f, 443.53f), 0.5f, "15m脸雷"),
        new("LightningRoom2", new(-159.932f, 47.999805f, 443.4233f), 0.5f, "15m脸雷"),
        new("FireRoom2", new(-95.90195f, 48.00012f, 443.5333f), 0.5f, "15m脸雷"),
        new("WaterRoom2", new(-224.142f, 47.999947f, 472.3229f), 0.5f, "15m脸雷"),
        new("WindRoom2", new(-160.032f, 47.99987f, 472.3229f), 0.5f, "15m脸雷"),
        new("EarthRoom2", new(-96.04198f, 48.000122f, 472.3229f), 0.5f, "15m脸雷"),
    ];
    public static readonly Site[] All = [

        new(0, new(-18.91813f, 22.124254f, 598.7612f), "CircularPlatform", Kind.SmallBomb, 0),
        new(1, new(-12.3771305f, 22.124254f, 601.1392f), "CircularPlatform", Kind.SmallBomb, 0),
        new(2, new(-6.8851304f, 22.124254f, 603.7652f), "CircularPlatform", Kind.SmallBomb, 0),
        new(3, new(-18.79713f, 22.124252f, 626.1222f), "CircularPlatform", Kind.SmallBomb, 0),
        new(4, new(-12.37613f, 22.611395f, 628.7342f), "CircularPlatform", Kind.SmallBomb, 0),
        new(5, new(-6.8851304f, 22.611395f, 631.3652f), "CircularPlatform", Kind.SmallBomb, 0),
        new(6, new(5.10786f, 22.488823f, 597.8062f), "CircularPlatform", Kind.SmallBomb, 0),
        new(7, new(11.62486f, 22.124254f, 601.1272f), "CircularPlatform", Kind.SmallBomb, 0),
        new(8, new(17.11486f, 22.124252f, 603.7652f), "CircularPlatform", Kind.SmallBomb, 0),
        new(9, new(5.1228604f, 22.611397f, 625.1842f), "CircularPlatform", Kind.SmallBomb, 0),
        new(10, new(11.62486f, 22.611393f, 628.7262f), "CircularPlatform", Kind.SmallBomb, 0),
        new(11, new(17.11486f, 22.12425f, 631.3652f), "CircularPlatform", Kind.SmallBomb, 0),
        new(12, new(-77.73215f, 6.992835f, 608.9447f), "CorridorFromArt", Kind.BigBomb, 12),
        new(13, new(-77.73215f, 6.992835f, 614.9432f), "CorridorFromArt", Kind.BigBomb, 12),
        new(14, new(-77.73215f, 6.992835f, 620.8428f), "CorridorFromArt", Kind.BigBomb, 12),
        new(15, new(77.66785f, 6.999999f, 609.0447f), "CorridorFromOwain", Kind.BigBomb, 15),
        new(16, new(77.66785f, 7f, 615.0432f), "CorridorFromOwain", Kind.BigBomb, 15),
        new(17, new(77.66785f, 7f, 620.8428f), "CorridorFromOwain", Kind.BigBomb, 15),
        new(18, new(104.368f, 80.00249f, 289.4429f), "OctagonRoomToRoomGroup1", Kind.BigBomb, 18),
        new(19, new(111.968f, 80.00249f, 292.4431f), "OctagonRoomToRoomGroup1", Kind.BigBomb, 18),
        new(20, new(119.5679f, 80.00249f, 289.4429f), "OctagonRoomToRoomGroup1", Kind.BigBomb, 18),
        new(21, new(-94.79746f, 80.0f, 269.1593f), "IceRoom1", Kind.Portal, 21),
        new(22, new(-84.89747f, 80.0f, 269.1593f), "IceRoom1", Kind.Portal, 21),
        new(23, new(-74.99747f, 80.0f, 269.1593f), "IceRoom1", Kind.Portal, 21),
        new(24, new(-65.09753f, 80.0f, 269.1593f), "IceRoom1", Kind.Portal, 21),
        new(25, new(-32.59755f, 80.0f, 265.3596f), "LightningRoom1", Kind.Portal, 21),
        new(26, new(-0.6975479f, 80.0f, 265.3596f), "LightningRoom1", Kind.Portal, 21),
        new(27, new(48.00245f, 80.614265f, 265.3596f), "FireRoom1", Kind.Portal, 21),
        new(28, new(-94.89746f, 80.1745f, 358.6594f), "WaterRoom1", Kind.Portal, 21),
        new(29, new(-84.89747f, 80.1745f, 358.6594f), "WaterRoom1", Kind.Portal, 21),
        new(30, new(-74.89747f, 80.1745f, 358.6594f), "WaterRoom1", Kind.Portal, 21),
        new(31, new(-64.99754f, 80.1745f, 358.6594f), "WaterRoom1", Kind.Portal, 21),
        new(32, new(-32.69755f, 80.0f, 362.6596f), "WindRoom1", Kind.Portal, 21),
        new(33, new(-0.7975483f, 80.0f, 362.6596f), "WindRoom1", Kind.Portal, 21),
        new(34, new(47.90245f, 80.0f, 363.0596f), "EarthRoom1", Kind.Portal, 21),
        new(35, new(-99.832f, 80.0f, 272.7431f), "IceRoom1", Kind.BigBomb, 35),
        new(36, new(-89.832f, 80.0f, 272.7431f), "IceRoom1", Kind.BigBomb, 35),
        new(37, new(-79.932f, 80.0f, 272.7431f), "IceRoom1", Kind.BigBomb, 35),
        new(38, new(-70.032f, 80.0f, 272.7431f), "IceRoom1", Kind.BigBomb, 35),
        new(39, new(-60.132f, 80.13398f, 272.7431f), "IceRoom1", Kind.BigBomb, 35),
        new(40, new(-99.832f, 80.521225f, 284.6432f), "IceRoom1", Kind.BigBomb, 40),
        new(41, new(-89.932f, 80.0f, 284.6432f), "IceRoom1", Kind.BigBomb, 40),
        new(42, new(-79.932f, 80.0f, 284.6432f), "IceRoom1", Kind.BigBomb, 40),
        new(43, new(-69.932f, 80.0f, 284.6432f), "IceRoom1", Kind.BigBomb, 40),
        new(44, new(-60.032f, 80.0f, 284.6432f), "IceRoom1", Kind.BigBomb, 40),
        new(45, new(-21.932f, 80.0f, 272.543f), "LightningRoom1", Kind.BigBomb, 45),
        new(46, new(-16.0328f, 80.0f, 280.6431f), "LightningRoom1", Kind.BigBomb, 45),
        new(47, new(-10.432f, 80.0f, 272.443f), "LightningRoom1", Kind.BigBomb, 45),
        new(48, new(-99.832f, 80.0f, 343.2431f), "WaterRoom1", Kind.BigBomb, 48),
        new(49, new(-89.832f, 80.0f, 343.2431f), "WaterRoom1", Kind.BigBomb, 48),
        new(50, new(-79.932f, 80.0f, 343.2431f), "WaterRoom1", Kind.BigBomb, 48),
        new(51, new(-70.032f, 80.0f, 343.2431f), "WaterRoom1", Kind.BigBomb, 48),
        new(52, new(-60.132f, 80.0f, 343.2431f), "WaterRoom1", Kind.BigBomb, 48),
        new(53, new(-99.832f, 80.201355f, 355.2433f), "WaterRoom1", Kind.BigBomb, 53),
        new(54, new(-89.932f, 80.174484f, 355.2433f), "WaterRoom1", Kind.BigBomb, 53),
        new(55, new(-79.932f, 80.174484f, 355.2433f), "WaterRoom1", Kind.BigBomb, 53),
        new(56, new(-69.932f, 80.17449f, 355.2433f), "WaterRoom1", Kind.BigBomb, 53),
        new(57, new(-60.032f, 80.22714f, 355.2433f), "WaterRoom1", Kind.BigBomb, 53),
        new(58, new(-21.832f, 80.0f, 362.5435f), "WindRoom1", Kind.BigBomb, 58),
        new(59, new(-16.032f, 80.0f, 354.2436f), "WindRoom1", Kind.BigBomb, 58),
        new(60, new(-10.332f, 80.0f, 362.5435f), "WindRoom1", Kind.BigBomb, 58),
        new(61, new(-224.142f, 48.0f, 414.7333f), "IceRoom2", Kind.BigBomb, 61),
        new(62, new(-224.042f, 48.0f, 429.0333f), "IceRoom2", Kind.BigBomb, 61),
        new(63, new(-217.1419f, 48.0f, 421.8332f), "IceRoom2", Kind.BigBomb, 61),
        new(64, new(-231.042f, 48.0f, 421.9332f), "IceRoom2", Kind.BigBomb, 61),
        new(65, new(-160.032f, 48.285446f, 414.6233f), "LightningRoom2", Kind.BigBomb, 65),
        new(66, new(-166.932f, 48.0f, 421.8232f), "LightningRoom2", Kind.BigBomb, 65),
        new(67, new(-159.932f, 48.0f, 428.9233f), "LightningRoom2", Kind.BigBomb, 65),
        new(68, new(-153.0319f, 48.0f, 421.7232f), "LightningRoom2", Kind.BigBomb, 65),
        new(69, new(-96.00196f, 48.0f, 414.7333f), "FireRoom2", Kind.BigBomb, 69),
        new(70, new(-89.00191f, 48.57847f, 421.8332f), "FireRoom2", Kind.BigBomb, 69),
        new(71, new(-95.90195f, 48.0f, 429.0333f), "FireRoom2", Kind.BigBomb, 69),
        new(72, new(-102.902f, 48.23551f, 421.9332f), "FireRoom2", Kind.BigBomb, 69),
        new(73, new(-231.042f, 48.0f, 494.0228f), "WaterRoom2", Kind.BigBomb, 73),
        new(74, new(-224.142f, 48.0f, 486.8229f), "WaterRoom2", Kind.BigBomb, 73),
        new(75, new(-224.042f, 48.174477f, 501.1229f), "WaterRoom2", Kind.BigBomb, 73),
        new(76, new(-217.1419f, 48.0f, 493.9228f), "WaterRoom2", Kind.BigBomb, 73),
        new(77, new(-166.9321f, 48.0f, 494.0228f), "WindRoom2", Kind.BigBomb, 77),
        new(78, new(-160.032f, 48.0f, 486.8229f), "WindRoom2", Kind.BigBomb, 77),
        new(79, new(-159.932f, 48.0f, 501.1229f), "WindRoom2", Kind.BigBomb, 77),
        new(80, new(-153.032f, 48.0f, 493.9228f), "WindRoom2", Kind.BigBomb, 77),
        new(81, new(-102.942f, 48.0f, 494.0228f), "EarthRoom2", Kind.BigBomb, 81),
        new(82, new(-96.04198f, 48.0f, 486.8229f), "EarthRoom2", Kind.BigBomb, 81),
        new(83, new(-89.04194f, 48.0f, 493.9228f), "EarthRoom2", Kind.BigBomb, 81),
        new(84, new(-95.94198f, 48.0f, 501.1229f), "EarthRoom2", Kind.BigBomb, 81),
        new(100, new(102.661514f, 56.0f, 462.2673f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(101, new(117.0615f, 56.0f, 447.7673f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(102, new(131.8615f, 56.0f, 462.2673f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(103, new(117.0615f, 56.0f, 476.7673f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(104, new(140.7815f, 56.0f, 458.6813f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(105, new(125.7615f, 56.0f, 477.8533f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(106, new(126.099495f, 56.0f, 445.3333f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        new(107, new(124.3685f, 56.0f, 468.4923f), "OctagonRoomFromRaiden", Kind.SmallBomb, 100),
        // User diagrams, about 9 px/m, local right/forward measured from the cross.
        new(108,new(107.2f,56,463.9f),"OctagonRoomFromRaiden",Kind.SmallBomb,100),
        new(109,new(92.8f,56,469.5f),"OctagonRoomFromRaiden",Kind.SmallBomb,100),
        new(118,new(-306f,48,468.8f),"OctagonRoomToRoomGroup2",Kind.SmallBomb,110),
        new(119,new(-289f,48,453.8f),"OctagonRoomToRoomGroup2",Kind.SmallBomb,110),
        new(110, new(-296.3142f, 48.0f, 462.3232f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(111, new(-281.7142f, 48.0f, 447.8232f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(112, new(-281.8142f, 48.0f, 476.8232f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(113, new(-267.3142f, 48.0f, 462.3232f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(114, new(-277.1022f, 48.0f, 482.4652f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(115, new(-291.3342f, 48.0f, 467.62622f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(116, new(-283.7812f, 48.0f, 454.6372f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
        new(117, new(-262.2142f, 48.0f, 467.3882f), "OctagonRoomToRoomGroup2", Kind.SmallBomb, 110),
    ];
}
