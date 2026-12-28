using System.Numerics;
using Lumina;
using Lumina.Data.Files.Pcb;
using static Lumina.Data.Parsing.Layer.LayerCommon;

// Transform level collision triangles into world coordinates. The Box fallback
// uses visual mesh extents and must be checked against live character probes.
sealed class Geometry(GameData game)
{
    readonly Dictionary<string,List<(Vector3 A,Vector3 B,Vector3 C)>> cache=new();
    public void Terrain(Grid grid,string path)
    {
        var file=game.GetFile<PcbResourceFile>(path)!;
        void AddNode(PcbResourceFile.ResourceNode node)
        {
            if(node.Children!=null)foreach(var child in node.Children)AddNode(child);
            if(node.Polygons==null)return;
            Vector3 V(int i){var p=node.Vertices[i];return new(p.X,p.Y,p.Z);}
            foreach(var poly in node.Polygons)
            {
                var ids=poly.VertexIndex;
                grid.Add(V(ids[0]),V(ids[1]),V(ids[2]));
            }
        }
        foreach(var node in file.Nodes.Children) AddNode(node);
    }
    List<(Vector3,Vector3,Vector3)> Faces(BGInstanceObject b)
    {
        bool box=b.CollisionType.ToString()=="Box";
        string key=box ? b.AssetPath : b.CollisionAssetPath;
        if(cache.TryGetValue(key,out var stored)) return stored;
        var result=new List<(Vector3,Vector3,Vector3)>();
        if(box)
        {
            var model=new Lumina.Models.Models.Model(game,key);
            var lo=new Vector3(float.MaxValue);
            var hi=new Vector3(float.MinValue);
            foreach(var mesh in model.Meshes)
            foreach(var v in mesh.Vertices)
            {
                var p=v.Position!.Value;
                var point=new Vector3(p.X,p.Y,p.Z);
                lo=Vector3.Min(lo,point); hi=Vector3.Max(hi,point);
            }
            var corner=new Vector3(lo.X,hi.Y,lo.Z);
            result.Add((corner,new(lo.X,hi.Y,hi.Z),hi));
            result.Add((corner,hi,new(hi.X,hi.Y,lo.Z)));
        }
        else
        {
            var file=game.GetFile<PcbResourceFile>(key) ?? throw new InvalidDataException(key);
            void Add(PcbResourceFile.ResourceNode node)
            {
                if(node.Children!=null) foreach(var child in node.Children) Add(child);
                if(node.Polygons==null) return;
                Vector3 V(int i) { var v=node.Vertices[i]; return new(v.X,v.Y,v.Z); }
                foreach(var poly in node.Polygons)
                {
                    var ids=poly.VertexIndex;
                    result.Add((V(ids[0]),V(ids[1]),V(ids[2])));
                }
            }
            foreach(var n in file.Nodes.Children) Add(n);
        }
        cache.Add(key,result);
        return result;
    }
    public void Add(Grid grid,InstanceObject item,Matrix4x4? parent=null,int depth=0)
    {
        var t=item.Transform;
        var s=t.Scale; var r=t.Rotation; var p=t.Translation;
        var matrix=Matrix4x4.CreateScale(s.X,s.Y,s.Z)*Matrix4x4.CreateRotationX(r.X)*
            Matrix4x4.CreateRotationY(r.Y)*Matrix4x4.CreateRotationZ(r.Z)*Matrix4x4.CreateTranslation(p.X,p.Y,p.Z);
        if(parent.HasValue) matrix*=parent.Value;
        if(item.Object is SharedGroupInstanceObject group && depth<4)
        {
            var file=game.GetFile<Lumina.Data.Files.SgbFile>(group.AssetPath);
            if(file?.LayerGroups==null) return;
            foreach(var layer in file.LayerGroups.SelectMany(g=>g.Layers))
            foreach(var child in layer.InstanceObjects) Add(grid,child,matrix,depth+1);
            return;
        }
        if(item.Object is not BGInstanceObject b || b.CollisionType.ToString() is not ("Box" or "Replace")) return;
        Vector3 T(Vector3 v)=>Vector3.Transform(v,matrix);
        foreach(var (a,c,d) in Faces(b)) grid.Add(T(a),T(c),T(d));
    }
}

sealed class Grid(float minNormal=.72f, int maxDrop=8)
{
    public readonly int MaxDrop=maxDrop;
    public readonly bool SlopeRoute=minNormal<.72f;
    public const float Step=.30f;
    public Vector3? Center;
    public readonly Dictionary<(int X,int Z),List<int>> Cells=new();
    public readonly List<Vector3> Points=new();
    public void Add(Vector3 a,Vector3 b,Vector3 c)
    {
        var v=b-a; var w=c-a;
        var n=Vector3.Cross(v,w);
        if(n.Y<.00001f || n.Y < minNormal*n.Length()) return;
        var lo=Vector3.Min(a,Vector3.Min(b,c))/Step; var hi=Vector3.Max(a,Vector3.Max(b,c))/Step;
        if(Center is {} center)
        {
            var size=new Vector3(28,22,28);
            lo=Vector3.Max(lo,(center-size)/Step);
            hi=Vector3.Min(hi,(center+size)/Step);
            if(lo.Y>hi.Y)return;
        }
        for(int i=(int)MathF.Ceiling(lo.X);i<=hi.X;i++)
        for(int j=(int)MathF.Ceiling(lo.Z);j<=hi.Z;j++)
        {
            float x=i*Step-a.X,z=j*Step-a.Z;
            float u=(z*w.X-x*w.Z)/n.Y, t=(x*v.Z-z*v.X)/n.Y;
            if(u<-.0001f || t<-.0001f || u+t>1.0001f) continue;
            var y=a.Y+u*v.Y+t*w.Y;
            if(!Cells.TryGetValue((i,j),out var column)) Cells[(i,j)]=column=[];
            if(column.Any(k=>Math.Abs(Points[k].Y-y)<.07f)) continue;
            column.Add(Points.Count);
            Points.Add(new(i*Step,y,j*Step));
        }
    }
    // Exclude buried samples without removing accessible floors under tall bridges.
    public int RemoveCovered()
    {
        int removed=0;
        foreach(var column in Cells.Values)
        {
            if(column.Count<2)continue;
            var levels=column.Select(i=>Points[i].Y).ToArray();
            removed+=column.RemoveAll(i=>levels.Any(y=>y-Points[i].Y is >.09f and <1.45f));
        }
        return removed;
    }

    public int Snap(Vector3 v,float radius=1,float height=.6f)
    {
        float best=float.PositiveInfinity;
        int id=-1;
        int x=(int)MathF.Round(v.X/Step),z=(int)MathF.Round(v.Z/Step),r=(int)MathF.Ceiling(radius/Step);
        for(int i=x-r;i<=x+r;i++) for(int j=z-r;j<=z+r;j++)
        {
            if(!Cells.TryGetValue((i,j),out var col)) continue;
            foreach(var k in col)
            {
                var d=Points[k]-v;
                if(Math.Abs(d.Y)>height || d.X*d.X+d.Z*d.Z>radius*radius) continue;
                var cost=d.LengthSquared()+3*d.Y*d.Y;
                if(cost<best){best=cost;id=k;}
            }
        }
        return id;
    }
}
