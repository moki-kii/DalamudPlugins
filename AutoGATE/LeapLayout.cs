using System.Numerics;
using Lumina.Data.Files;
using static Lumina.Data.Parsing.Layer.LayerCommon;

namespace AutoGATE;

internal readonly record struct TrophyRange(uint Id, Vector3 Point, float Scale);
internal sealed record LeapLayout(uint Zone, uint Duty, uint Filter, string Course, Vector3[] Anchors)
{
    public TrophyRange[] Trophies {get;init;}=[];
    public static string? Name(uint zone) => zone switch
    {
        792 => "贝拉哈迪亚遗迹", 899 => "尼姆浮游遗迹", 1098 => "妖精领", _ => null
    };

    // Resolve layer references from LGP1. In this Lumina build the decoded
    // LayerSetReferences array points at instance counts instead of filter IDs.
    private static uint[] Filters(LgbFile file, int index)
    {
        var data = file.Data;
        int Read(int offset) => BitConverter.ToInt32(data,offset);
        var layer = file.Layers[index];
        if (!data.AsSpan(0,4).SequenceEqual("LGB1"u8) || !data.AsSpan(12,4).SequenceEqual("LGP1"u8)
            || Read(32)!=file.Layers.Length) throw new InvalidDataException("LGB header");
        checked
        {
            int table=20+Read(28);
            int start=table+Read(table+4*index);
            if (Read(start)!=layer.LayerId) throw new InvalidDataException("LGB layer");
            int list=start+(int)layer._LayerSetReferencedList;
            if(Read(list)!=1) return [];
            int n=Read(list+8);
            if(n is < 1 or > 64) throw new InvalidDataException("LGB filter count");
            int ids=list+Read(list+4);
            return Enumerable.Range(0,n).Select(i=>BitConverter.ToUInt32(data,ids+i*4)).ToArray();
        }
    }

    public static LeapLayout[] Read(uint zone, LgbFile bg, LgbFile plan, byte[] level)
    {
        var layouts=new List<LeapLayout>();
        for(int i=0;i<plan.Layers.Length;i++)
        {
            var name=plan.Layers[i].Name.ToString();
            if(!name.StartsWith("LVD_course",StringComparison.Ordinal)) continue;
            var key=Filters(plan,i).Single();
            var offset=level.AsSpan().IndexOf(BitConverter.GetBytes(key));
            if(offset<0 || BitConverter.ToUInt16(level,offset+12)!=zone) throw new InvalidDataException("LVB territory");
            var duty=BitConverter.ToUInt16(level,offset+14);
            var anchors=new List<Vector3>();
            int matched=0;
            for(int j=0;j<bg.Layers.Length;j++)
            {
                var layer=bg.Layers[j];
                var label=layer.Name.ToString();
                if(!(label.Contains("_a0_course") || label.Contains("_foothold_")) || !Filters(bg,j).Contains(key)) continue;
                matched++;
                foreach(var item in layer.InstanceObjects)
                {
                    if(item.Object is not BGInstanceObject b || b.CollisionType.ToString() is not ("Box" or "Replace")) continue;
                    var p=item.Transform.Translation;
                    var point=new Vector3(p.X,p.Y,p.Z);
                    if(float.IsFinite(point.LengthSquared())) anchors.Add(point);
                }
            }
            if(matched!=2 || anchors.Count==0 || duty==0) throw new InvalidDataException("LGB course layers");
            layouts.Add(new(zone,duty,key,name["LVD_course".Length..].TrimStart('_','0'),anchors.Distinct().ToArray())
            {
                Trophies=plan.Layers[i].InstanceObjects.Where(o=>o.Object is EventRangeInstanceObject &&
                    o.Transform.Scale.X<1).Select(o=>{
                        var p=o.Transform.Translation;
                        return new TrophyRange(o.InstanceId,new(p.X,p.Y,p.Z),o.Transform.Scale.X);
                    }).ToArray()
            });
        }
        if(layouts.Count!=9 || layouts.DistinctBy(x=>x.Filter).Count()!=9 || layouts.DistinctBy(x=>x.Duty).Count()!=9)
            throw new InvalidDataException("Incomplete course index");
        return layouts.ToArray();
    }
}
