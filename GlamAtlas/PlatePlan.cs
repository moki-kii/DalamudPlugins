namespace GlamAtlas;

readonly record struct PlateSource(bool Cabinet,uint Index,byte First,byte Second)
{
    public int Changes(byte?[] colors)=>
        (colors[0] is byte a && a!=First?1:0)+(colors[1] is byte b && b!=Second?1:0);
}

readonly record struct PlateDye(byte Color,uint ItemId,int Stack,bool Missing)
{
    public bool Apply=>Stack>=0;
}

static class PlatePlan
{
    public static int Slot(ReadOnlySpan<sbyte> slots,HashSet<int> taken)
    {
        // Negative entries only block another slot (e.g. a two-handed weapon).
        for(int i=0;i<slots.Length;i++)
            if(slots[i]>0&&!taken.Contains(i))return i;
        return -1;
    }

    public static string Normalize(string name)
    {
        var value=name.Trim();
        if(value is "无染色" or "未染色" or "松节油")return "未染色";
        if(value.StartsWith("特制"))value=value[2..];
        return value.EndsWith("染剂")?value[..^2]:value;
    }

    // Keep the actual channel index even if only the second color needs a dye.
    public static PlateDye[] Pair(byte first,byte second,byte?[] targets,int channels,
        List<(uint Id,int Count)> stacks,Func<byte,uint[]> materials)
    {
        PlateDye[] pair=[new(first,0,-1,false),new(second,0,-1,false)];
        for(int k=0;k<Math.Min(channels,2);k++)
        {
            var original=pair[k].Color;
            var color=targets[k]??original;
            var index=color==original?-1:Reserve(stacks,materials(color));
            if(index>=0)pair[k]=new(color,stacks[index].Id,index,false);
            else pair[k]=new(original,materials(original).FirstOrDefault(id=>id!=0),-1,color!=original);
        }
        return pair;
    }

    public static int Reserve(List<(uint Id,int Count)> stacks,uint[] allowed)
    {
        foreach(var id in allowed)
        {
            if(id==0)continue;
            for(int i=0;i<stacks.Count;i++)
                if(stacks[i].Id==id && stacks[i].Count>0)
                {
                    stacks[i]=(id,stacks[i].Count-1);
                    return i;
                }
        }
        return -1;
    }
}
