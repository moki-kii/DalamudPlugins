using PyrosBunny.Core.Mixing;

namespace PyrosBunny.Core;

// CN Action, icon, persistent status (zero = equip only), ClassJobCategory, astral mneme rows.
// Keep the original material choice for configurations saved by v0.11.0.
// Combination reference: https://ffxiv.gamerescape.com/wiki/Category:Logos_Action
internal sealed record LogosRecipe(uint Action,string Name,uint Icon,uint Buff,int Category,params int[] Shards)
{
    public const uint DefaultAction=12960;
    public static readonly LogosRecipe[] All=
    [
        new(12958,"术士的记忆",64601,1631,133,1),
        new(12959,"斗士的记忆",64602,1632,134,2),
        new(12960,"重骑兵的记忆",64603,1633,132,3),
        new(12961,"守护者的记忆",64604,1634,134,13),
        new(12962,"祭司的记忆",64605,1635,133,14),
        new(12963,"武人的记忆",64606,1636,131,15),
        new(12964,"斥候的记忆",64607,1637,134,21,21),
        new(12965,"圣骑士的记忆",64608,1638,133,15,23),
        new(12966,"狂战士的记忆",64609,1639,131,15,13),
        new(12967,"盗贼的记忆",64610,1640,137,25),
        new(12968,"英杰的加护",64611,1641,137,16),
        new(14477,"贤者的记忆",64652,1739,147,1,14,26),
        new(14478,"剑豪的记忆",64653,1740,148,27,15,15),
        new(14479,"弓圣的记忆",64654,1741,139,28,19,18),
        new(14480,"豪杰的记忆",64655,1742,134,27,3,11),
        new(12969,"文理护盾",64612,0,137,4),
        new(12970,"文理魔盾",64613,0,137,17),
        new(12971,"文理即死",64641,0,137,12,20),
        new(12972,"文理蓄力",64642,0,137,15,22),
        new(12973,"文理麻痹",64614,0,137,5),
        new(12974,"文理强麻痹",64615,0,137,5,5,5),
        new(12975,"文理敏捷",64643,0,137,18,18),
        new(12976,"文理飘羽步",64616,0,137,18),
        new(12977,"文理精神镖",64617,0,131,19),
        new(12978,"文理天灾",64618,0,145,19,19,19),
        new(12979,"文理驱魔",64619,0,132,20),
        new(12980,"文理虚枪",64620,0,136,6),
        new(12981,"文理潜行",64621,0,141,21),
        new(12982,"文理以太步",64622,0,137,21,7),
        new(12983,"文理后跳",64623,0,137,7),
        new(12984,"文理镇定",64624,0,137,8),
        new(12985,"文理浴血",64625,0,137,22),
        new(12986,"文理充能",64626,0,137,22,17),
        new(12987,"文理反攻",64627,0,134,15,18),
        new(12988,"文理高速复唱",64628,0,135,20,10),
        new(12989,"文理治疗",64629,0,135,9),
        new(12990,"文理救疗",64630,0,131,23),
        new(12991,"文理石肤",64631,0,137,24),
        new(12992,"文理愈疗",64632,0,135,23,23),
        new(12993,"文理再生",64633,0,135,23,6),
        new(12994,"文理康复",64634,0,135,10),
        new(12995,"文理激怒",64644,0,132,11),
        new(12996,"文理复活",64645,0,135,12),
        new(12997,"文理勇气",64635,0,140,15,13,14),
        new(12998,"文理物理盾",64636,0,132,13,4,24),
        new(12999,"文理魔法盾",64637,0,132,13,17,24),
        new(13000,"文理反射",64646,0,137,14,4,17),
        new(13001,"文理猛击",64638,0,134,15,19,8),
        new(13002,"文理醒神",64647,0,133,1,14,23),
        new(13003,"文理放逐",64639,0,133,1,20,20),
        new(13004,"文理强放逐",64640,0,133,14,20,20),
        new(13005,"文理魔法爆发",64648,0,140,26),
        new(13006,"文理双刃剑",64649,0,138,27),
        new(13007,"文理锐眼追击",64650,0,139,28),
        new(14476,"文理探景",64651,0,131,25,21,20),
        new(14481,"文理献祭",64656,0,133,26,12,10),
    ];
    public static LogosRecipe? Find(uint id)=>Array.Find(All,r=>r.Action==id);

    public int Skill=>(int)Action-(Action>=14476 ? 14425 : 12957);
    public static LogosRecipe? BySkill(int skill)=>Array.Find(All,r=>r.Skill==skill);
    public int OriginalKey=>Selection.Key(Shards.Order().Select(i=>(byte)i).ToArray());
    public bool Memory=>Buff is >=1631 and <=1640 or >=1739 and <=1742;
    public static string Describe(byte[] ids)=>string.Join(" + ",ids.GroupBy(s=>s).Select(g=>
        All.Single(r=>r.Shards.Length==1 && r.Shards[0]==g.Key).Name+(g.Count()>1 ? $" ×{g.Count()}" : "")));

    public string Roles=>Category switch
    {
        131=>"输出",132=>"治疗、输出",133=>"治疗",134=>"防护",135=>"防护、输出",136=>"防护、治疗",
        137=>"全职业",138=>"防护、近战",139=>"远程物理",140=>"治疗、远程魔法",141=>"忍者以外",
        145=>"防护、物理输出",147=>"远程魔法",148=>"近战",_=>"不可用"
    };
    public static bool KnownJob(uint job)=>job is 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 30 or 31 or 32 or 33 or 34 or 35 or 37 or 38 or 39 or 40 or 41 or 42;
    public bool Allows(uint job)
    {
        if (!KnownJob(job)) return false;
        bool tank=job is 19 or 21 or 32 or 37, heal=job is 24 or 28 or 33 or 40;
        bool ranged=job is 23 or 31 or 38, magic=job is 25 or 27 or 35 or 42;
        bool melee=!tank && !heal && !ranged && !magic;
        return Category switch
        {
            131=>!tank && !heal,132=>!tank,133=>heal,134=>tank,135=>!heal,136=>tank || heal,
            137=>true,138=>tank || melee,139=>ranged,140=>heal || magic,141=>job!=30,
            145=>!heal && !magic,147=>magic,148=>melee,_=>false
        };
    }

}
