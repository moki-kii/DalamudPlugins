using System.Numerics;
using Lumina;
using Lumina.Data.Files;
using Lumina.Excel.Sheets;
using AutoGATE;
using static Lumina.Data.Parsing.Layer.LayerCommon;

static class BirdBake
{
    // Fit the observed western stepping stones to the CN collision mesh.
    // Keep supported manual landing positions instead of rounding to a grid cell.
    static LeapStep[] Mountain(Grid grid,Vector3 summit)
    {
        List<LeapStep> steps=[];
        void Add(LeapAction action,float x,float y,float z)
        {
            Vector3 p=new(x,y,z);
            if(grid.Snap(p,.31f,.20f)<0)throw new InvalidDataException($"No support near {p}");
            if(action==LeapAction.Jump)
            {
                var delta=p-steps[^1].Point;
                if(delta.Y>1.79f || new Vector2(delta.X,delta.Z).Length() is <1.2f or >7)
                    throw new InvalidDataException($"Invalid hop to {p}");
            }
            steps.Add(new(action,p));
        }
        void W(float x,float y,float z)=>Add(LeapAction.Walk,x,y,z);
        void J(float x,float y,float z)=>Add(LeapAction.Jump,x,y,z);
        Add(LeapAction.Start,-23.1f,5.655f,-48);
        W(-22.8f,5.738f,-54.3f); W(-23.4f,5.7f,-60.3f); W(-24.9f,5.886f,-65.4f);
        W(-25.8f,5.972f,-66); W(-31.5f,6.383f,-65.1f); W(-37.2f,6.949f,-64.2f);
        W(-42.3f,7.354f,-64.2f);
        J(-42.435f,8.068f,-61.765f); J(-42.484f,9.022f,-57.695f);
        J(-42.004f,10.150f,-53.515f); J(-38.154f,10.763f,-51.208f);
        W(-35.4f,10.70f,-51); J(-30.122f,10.627f,-50.889f);
        W(-27.9f,10.529f,-55.5f); W(-24,10.372f,-57);
        J(-26.7f,11.05f,-57); W(-28.2f,12.13f,-62.1f); W(-29.4f,12.254f,-64.2f);
        W(-35.4f,13.608f,-63.6f); W(-37.959f,14.436f,-60.96f);
        J(-36.503f,15.301f,-57.459f); W(-36.051f,15.239f,-54.968f);
        J(-30.359f,15.823f,-53.686f); W(-30.3f,16.302f,-54.9f);
        J(-31.65f,17.833f,-55.98f); W(-33.365f,17.988f,-58.07f);
        steps.Add(new(LeapAction.Finish,summit));
        return steps.ToArray();
    }

    // Keep the stair landings in the supported interior. The upper crossing
    // starts farther east so Sprint has a straight, level approach.
    static LeapStep[] Pillar(Grid grid, Vector3 summit)
    {
        List<LeapStep> steps=[];
        void Add(LeapAction action,float x,float y,float z)
        {
            int id=grid.Snap(new(x,y,z),.08f,.08f);
            if(id<0)throw new InvalidDataException($"Pillar missing support at {x},{y},{z}");
            var p=grid.Points[id];
            if(action==LeapAction.Walk)
            {
                var prev=steps[^1].Point;
                int count=(int)Math.Ceiling(Vector3.Distance(prev,p)/.12f);
                for(int k=1;k<count;k++)
                    if(grid.Snap(Vector3.Lerp(prev,p,(float)k/count),.23f,.24f)<0)
                        throw new InvalidDataException($"Pillar unsupported walk to {p}");
            }
            if(action==LeapAction.Jump)
                for(int k=0;k<8;k++)
                {
                    float angle=k*MathF.PI/4;
                    var side=p+new Vector3(MathF.Cos(angle),0,MathF.Sin(angle))*.45f;
                    if(grid.Snap(side,.23f,.24f)<0)throw new InvalidDataException($"Pillar narrow landing {p}");
                }
            steps.Add(new(action,p));
        }
        Add(LeapAction.Start,41.7f,13.061f,53.1f);
        Add(LeapAction.Walk,37.2f,13.744f,51.0f);
        Add(LeapAction.Walk,34.8f,14.281f,49.2f);
        Add(LeapAction.Walk,30.9f,15.017f,47.7f);
        Add(LeapAction.Walk,27.0f,15.625f,45.6f);
        Add(LeapAction.Walk,26.4f,15.877f,45.0f);
        Add(LeapAction.Walk,23.7f,17.339f,45.9f);
        Add(LeapAction.Walk,19.8f,17.937f,48.6f);
        Add(LeapAction.Walk,17.4f,18.528f,52.2f);
        Add(LeapAction.Walk,16.2f,19.126f,56.4f);
        Add(LeapAction.Walk,15.9f,19.290f,57.6f);
        Add(LeapAction.Jump,16.2f,19.776f,61.2f);
        Add(LeapAction.Walk,16.5f,19.863f,61.8f);
        Add(LeapAction.Jump,18.9f,20.268f,64.8f);
        Add(LeapAction.Walk,17.4f,20.268f,65.7f);
        Add(LeapAction.Jump,17.4f,21.418f,68.4f);
        Add(LeapAction.Walk,20.4f,21.418f,65.7f);
        Add(LeapAction.Jump,19.8f,22.567f,67.5f);
        Add(LeapAction.Walk,18.9f,22.567f,68.4f);
        Add(LeapAction.Jump,21.0f,23.816f,68.1f);
        Add(LeapAction.Walk,27.0f,24.676f,68.7f);
        Add(LeapAction.Walk,29.1f,25.025f,70.5f);
        Add(LeapAction.Walk,29.4f,25.069f,71.4f);
        Add(LeapAction.Jump,31.5f,25.878f,71.4f);
        Add(LeapAction.Jump,33.9f,27.326f,71.4f);
        Add(LeapAction.Jump,36.6f,28.551f,69.6f);
        Add(LeapAction.Jump,39.3f,29.999f,69.0f);
        Add(LeapAction.Walk,39.3f,30.331f,62.4f);
        Add(LeapAction.Walk,41.1f,30.840f,57.3f);
        Add(LeapAction.Jump,34.8f,31.300f,57.3f);
        Add(LeapAction.Walk,29.4f,31.300f,57.9f);
        steps.Add(new(LeapAction.Finish,summit));
        return steps.ToArray();
    }

    public static void Run(GameData game,Geometry geometry,string? atlas=null)
    {
        var bg=game.GetFile<LgbFile>("bg/ffxiv/wil_w1/evt/w1eb/level/bg.lgb")!;
        var levels=game.GetExcelSheet<Level>()!;
        Vector3 LevelAt(uint id){var l=levels.GetRow(id);return new(l.X,l.Y,l.Z);}
        var paths=new List<LeapPath>();
        foreach(var (desk,top) in new[]{(4982056u,4982057u),(4982059u,4982058u)})
        {
            var start=LevelAt(desk==4982059?5053213u:5053505u);var end=LevelAt(top);
            var grid=new Grid(.7f){Center=new(end.X,16,end.Z)};
            foreach(var layer in bg.Layers.Where(l=>l.Name.ToString() is "w1eb_b2_body" or "w1eb_e1_sabo" or "w1eb_tikei" or "w1eb_game" or "w1eb_parts"))
            foreach(var o in layer.InstanceObjects)
            {
                if(o.Object is BGInstanceObject b && b.CollisionType.ToString()=="Replace" ||
                   o.Object is SharedGroupInstanceObject s && s.AssetPath.ToString().EndsWith("_e1_sabo1.sgb"))geometry.Add(grid,o);
            }
            Console.WriteLine($"{desk} {grid.Points.Count} {start} -> {end} nearest {grid.Points.MinBy(p=>Vector3.DistanceSquared(p,start))} {grid.Points.MinBy(p=>Vector3.DistanceSquared(p,end))}");
            foreach(int id in desk==4982056?new[]{1514,1515}:new[]{1616,1617})
                geometry.Terrain(grid,$"bg/ffxiv/wil_w1/evt/w1eb/collision/tr{id}.pcb");
            Console.WriteLine($"covered={grid.RemoveCovered()}");
            if(atlas!=null)
            {
                var steps=desk==4982056?Mountain(grid,end):Pillar(grid,end);
                AtlasDump.Write(atlas,grid,144,desk,top,desk==4982056?"科瑞尔山":"巨人柱",
                    steps[0].Point,end,[],[],[],[],steps,LevelAt(desk));
                continue;
            }
            var graph=new Graph(grid,6);
            Console.WriteLine(graph.Check(start,end,[],[]));
            foreach(var step in graph.Direct)Console.WriteLine($"{step.Action} {step.Point}");
            if(desk==4982056)
            {
                paths.Add(new(144,desk,top,6,false,Mountain(grid,end)));
                continue;
            }
            paths.Add(new(144,desk,top,6,false,Pillar(grid,end)));
        }
        if(atlas!=null)return;
        if(paths.Count!=2)throw new InvalidDataException("Missing Cliffhanger course");
        File.WriteAllText("BirdPaths.json",System.Text.Json.JsonSerializer.Serialize(paths,new System.Text.Json.JsonSerializerOptions{IncludeFields=true}));
    }
}
