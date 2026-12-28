using AutoGATE;
using System.Numerics;
using Lumina;
using Lumina.Excel.Sheets;
using Lumina.Data.Files;
using static Lumina.Data.Parsing.Layer.LayerCommon;

if (args.Length==0) throw new ArgumentException("Pass the local sqpack directory");
using var game=new GameData(args[0],new LuminaOptions{DefaultExcelLanguage=Lumina.Data.Language.ChineseSimplified});
var geometry=new Geometry(game);
if(args.Length>1 && args[1]=="bird")
{
    BirdBake.Run(game,geometry);
    return;
}
bool atlas=args.Length==3 && args[1]=="atlas";
if(atlas)
{
    Directory.CreateDirectory(args[2]);
    BirdBake.Run(game,geometry,args[2]);
}
var paths=new List<LeapPath>();
Graph.Probe=args.Length>1 && args[1]=="check";
foreach(uint zone in new uint[]{792,899,1098})
{
    var r=game.GetExcelSheet<TerritoryType>()!.GetRow(zone);
    var path="bg/"+r.Bg.ToString();
    var dir=path[..(path.LastIndexOf('/')+1)];
    var bg=game.GetFile<LgbFile>(dir+"bg.lgb")!;
    var plan=game.GetFile<LgbFile>(dir+"planmap.lgb")!;
    var layouts=LeapLayout.Read(zone,bg,plan,game.GetFile(path+".lvb")!.Data);
    static Vector3 Point(InstanceObject o){var p=o.Transform.Translation;return new(p.X,p.Y,p.Z);}
    var common=plan.Layers.Where(l=>!l.Name.ToString().Contains("course")).SelectMany(l=>l.InstanceObjects).ToArray();
    var start=Point(common.First(a=>a.AssetType.ToString()=="PopRange"));
    var end=Point(common.Single(a=>a.AssetType.ToString()=="EventRange" && Math.Abs(a.Transform.Scale.X-1.5f)<.1f));
    foreach(var m in layouts)
    {
        if(!atlas && args.Length>1 && (args[1]=="check"?m.Duty is not(706 or 711 or 927 or 928 or 929):uint.Parse(args[1])!=m.Duty)) continue;
        var course=plan.Layers.Single(l=>l.Name.ToString().StartsWith("LVD_course")&&
            l.Name.ToString()["LVD_course".Length..].TrimStart('_','0')==m.Course).InstanceObjects;
        var items=course.Where(a=>a.Object is EventRangeInstanceObject && a.Transform.Scale.X<1).Select(Point).ToArray();
        var pads=course.Where(a=>a.Object is EventRangeInstanceObject && a.Transform.Scale.X>=1).Select(Point).ToArray();
        var exits=course.Where(a=>a.AssetType.ToString()=="PopRange").Select(Point).ToArray();
        // Preserve existing validated samples outside the four affected variants.
        var grid=m.Duty switch
        {
            706=>new Grid(.68f),
            927 or 928 or 929=>new Grid(.68f,16),
            _=>new Grid()
        };
        var objects=course.ToList();
        var group=m.Course[0]; var variant=m.Course[2];
        foreach(var l in bg.Layers)
        {
            var name=l.Name.ToString();
            if(!name.EndsWith("_phs01") && !name.EndsWith($"_foothold_base{group}") &&
                !name.EndsWith($"_foothold_{group}-{variant}") && !name.EndsWith($"_a0_course0{group}_base") &&
                !name.EndsWith($"_a0_course0{group}_0{variant}")) continue;
            foreach(var item in l.InstanceObjects) geometry.Add(grid,item);
            objects.AddRange(l.InstanceObjects);
        }
        Console.Write($"covered={grid.RemoveCovered()} ");
        Console.Write($"{m.Duty} {m.Course} grid={grid.Points.Count} start={grid.Snap(start,2,1)>=0} goal={grid.Snap(end,2,1)>=0} item={items.Count(i=>grid.Snap(i,.55f,.4f)>=0)}/{items.Length} pads={pads.Length}/{exits.Length} ");
        var devices=new List<(Vector3,Vector3)>();
        if(zone==899 && pads.Length==exits.Length) devices.AddRange(pads.Zip(exits));
        if(zone==1098 && exits.Length==1)
        {
            var red=objects.Where(o=>o.Object is SharedGroupInstanceObject b &&
                b.AssetPath.ToString().EndsWith("_red01.sgb")).Select(Point).ToArray();
            foreach(var pad in pads)
                if(red.Any(p=>Vector3.Distance(pad,p)<3)) devices.Add((pad,exits[0]));
        }
        if(atlas)
        {
            AtlasDump.Write(args[2],grid,m.Zone,m.Duty,m.Filter,m.Course,start,end,
                m.Trophies,pads,exits,devices,null);
            continue;
        }
        foreach(float speed in Graph.Probe || m.Duty is 706 or 927 or 928 or 929 ? new[]{6f}:new[]{6f,7.2f,7.8f})
        {
            var graph=new Graph(grid,speed);
            Console.Write($"v={speed} "+graph.Check(start,end,items,devices)+" ");
            if(graph.Steps.Count==0) continue;
            foreach(bool collect in new[]{false,true})
            {
                var steps=(collect?graph.Steps:graph.Direct).ToArray();
                bool invalid=steps.Zip(steps.Skip(1)).Any(pair=>{
                    if(pair.Second.Action!=LeapAction.Jump)return false;
                    var d=pair.Second.Point-pair.First.Point;
                    return d.Y>1.79f || d.Y< -grid.MaxDrop || new Vector2(d.X,d.Z).Length() is <1.2f or >20f;
                });
                if(invalid)
                {
                    var fallback=paths.LastOrDefault(p=>p.Duty==m.Duty && p.Collect==collect && p.Speed<speed)
                        ?? throw new InvalidDataException($"Invalid jump in {m.Duty} at {speed}");
                    Console.Write($"fallback({collect})={fallback.Speed} ");
                    steps=fallback.Steps;
                }
                paths.Add(new(zone,m.Duty,m.Filter,speed,collect,steps){Bridges=collect ? graph.Bridges(paths[^1].Steps,steps) : []});
            }
        }
        if(m.Duty==711 && args.Length>2)
        {
            int total=0,hits=0;
            foreach(var line in File.ReadLines(args[2]))
            {
                var coords=line.Split(',').Select(s=>float.Parse(s,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                total++;
                if(grid.Snap(new(coords[0],coords[1],coords[2]),.35f,.2f)>=0) hits++;
            }
            Console.Write($"observed={hits}/{total} ");
        }
        Console.WriteLine();
    }
}
if(args.Length==1)
{
    using var output=new System.IO.Compression.GZipStream(File.Create("LeapPaths.gz"),System.IO.Compression.CompressionLevel.Optimal);
    System.Text.Json.JsonSerializer.Serialize(output,paths,new System.Text.Json.JsonSerializerOptions{IncludeFields=true});
}
