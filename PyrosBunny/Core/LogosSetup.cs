using PyrosBunny.Core.Mixing;
using System.Text.Json;

namespace PyrosBunny.Core;

internal sealed record LogosSetup(Selection Choice,int Attempts)
{
    public static LogosSetup From(uint first,uint second=0,int astral=-1,int umbral=0,bool locked=false,int attempts=1)
    {
        var primary=LogosRecipe.Find(first);
        var secondary=LogosRecipe.Find(second);
        // Before version 0.12, each saved action implied a fixed set of materials.
        if (astral==-1) astral=primary?.OriginalKey ?? 0;
        return new(new Selection(primary?.Skill ?? (first==0 ? 0 : -1),
            secondary?.Skill ?? (second==0 ? 0 : -1),astral,umbral,locked),attempts);
    }

    public static readonly LogosSetup Default=From(LogosRecipe.DefaultAction);
    public LogosRecipe First=>LogosRecipe.BySkill(Choice.First)!;
    public LogosRecipe? Second=>LogosRecipe.BySkill(Choice.Second);
    public bool Disabled=>Choice.First==0 && Choice.Second==0;
    public bool Valid=>Choice.IsValid && Attempts is >=1 and <=10 && !(First.Memory && Second?.Memory==true);
    public bool Allows(uint job)=>First.Allows(job) && Second?.Allows(job)!=false;
    public string Name=>Second is { } other ? $"{First.Name} + {other.Name}" : First.Name;
    public bool NeedsCast=>First.Buff!=0 || Second is { Buff:>0 };

    public bool MatchesIcons(uint left,uint right)=>
        left==First.Icon && right==(Second?.Icon ?? 0) || right==First.Icon && left==(Second?.Icon ?? 0);

    public bool Equipped(uint left,uint right,Func<uint,bool>? active=null)
    {
        // A spent action can disappear from its slot before the other one is used.
        bool Has(LogosRecipe item)=>left==item.Action || right==item.Action ||
            item.Buff!=0 && active?.Invoke(item.Buff)==true;
        return Has(First) && (Second==null || Has(Second));
    }

    public bool Complete(uint left,uint right,Func<uint,bool> active)
    {
        bool Done(LogosRecipe item)=>item.Buff==0 ? item.Action==left || item.Action==right : active(item.Buff);
        return Done(First) && (Second==null || Done(Second));
    }

    public LogosRecipe? NextBuff(Func<uint,bool> active)
    {
        if (First.Buff!=0 && !active(First.Buff)) return First;
        return Second is { Buff:>0 } item && !active(item.Buff) ? item : null;
    }

    // CN EurekaLogosMixerProbability rows, indexed by total materials across both arrays.
    public static int Chance(int count)=>count switch { >=1 and <=3=>100,4=>70,5=>50,6=>30,_=>0 };
    public (int Min,int Max) Chances()
    {
        var totals=from a in Recipes.BySkill[Choice.First]
                   where Choice.Astral==0 || Choice.Astral==Selection.Key(a)
                   from b in Recipes.BySkill[Choice.Second]
                   where Choice.Umbral==0 || Choice.Umbral==Selection.Key(b)
                   select a.Length+b.Length;
        return (Chance(totals.Max()),Chance(totals.Min()));
    }
}

// Read-only. Loading a favorite copies its stable IDs into the bunny settings.
internal sealed record LogosFavorite(string Name,Selection Choice)
{
    public static LogosFavorite[] Load(string path)
    {
        if (!File.Exists(path)) return [];
        var list=JsonSerializer.Deserialize<LogosFavorite[]>(File.ReadAllText(path));
        if (list==null || list.Any(f=>f==null || f.Name==null || !f.Choice.IsValid))
            throw new InvalidDataException("无法识别 AutoLogos 收藏。");
        return list;
    }
}
