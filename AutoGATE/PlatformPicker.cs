using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    // Some footholds have character collision (0x2000) without camera collision
    // (0x4000). Query the same layer for the cursor, platform edges and scan.
    private static bool FootRay(Vector3 start, Vector3 dir, out RaycastHit hit, float distance)
    {
        hit=default;
        var fw=GameFramework.Instance();
        var module=fw==null?null:fw->BGCollisionModule;
        if(module==null || module->ShuttingDown || module->SceneManager==null ||
            module->SceneManager->NumScenes==0 || !float.IsFinite(start.LengthSquared()+dir.LengthSquared())) return false;
        int* mask=stackalloc int[]{0x2000,0,0x2000,0};
        fixed(RaycastHit* output=&hit)
            return module->RaycastMaterialFilter(output,&start,&dir,distance,1,mask) &&
                   float.IsFinite(output->Point.LengthSquared());
    }

    private static bool FloorAt(Vector3 point, out Vector3 ground)
    {
        var found=FootRay(point+Vector3.UnitY*.18f,-Vector3.UnitY,out var check,.36f);
        ground=check.Point;
        return found && PointPicker.SameFloor(point,ground);
    }

    private static readonly Vector2[] ProbeOffsets =
    [
        Vector2.Zero, new(0,-7),new(-7,0),new(7,0),new(0,7),
        new(-10,-10),new(10,-10),new(-10,10),new(10,10),new(0,-16)
    ];

    private bool PickPlatform(Vector2 mouse, Vector2 origin, Vector2 size, Vector3 pos,
        bool hasDefault, Vector3 defaultHit, out Vector3 picked, out string source)
    {
        picked=default;
        source="none";
        var manager=SceneCamera.Instance();
        var camera=manager==null?null:manager->CurrentCamera;
        if(camera==null)
        {
            if(!hasDefault || !PointPicker.InMarkerRange(pos,defaultHit) || !FloorAt(defaultHit,out picked) || !BodyClear(picked))return false;
            source="verified";
            return true;
        }
        float best=float.MaxValue;
        Vector3 choice=default;
        var method="none";
        foreach(var offset in ProbeOffsets)
        {
            var screen=mouse+offset;
            if(!PointPicker.Inside(screen,origin,size)) continue;
            var ray=camera->ScreenPointToRay(screen-origin);
            if(!FootRay(ray.Origin,ray.Direction,out var hit,80)) continue;
            if(!PointPicker.InMarkerRange(pos,hit.Point)) continue;
            if(FloorAt(hit.Point,out var supported)) Consider(supported,offset==Vector2.Zero?"feet":"nearby");
            else
            {
                // On a vertical face, probe just inside its lip. Reject tops
                // that do not project close to the cursor.
                var inset=hit.Point+Ballistics.Flat(ray.Direction)*.08f;
                inset.Y=hit.Point.Y+2.05f;
                if(FootRay(inset,-Vector3.UnitY,out var top,4.6f))
                    Consider(top.Point,"lip");
            }
            if(best<=4) break;
        }
        if(best>4 && hasDefault && PointPicker.InMarkerRange(pos,defaultHit) && FloorAt(defaultHit,out var floor))
            Consider(floor,"verified");
        if(best>4 && course!=null && showAnchors)
            foreach(var pt in nearby)
                if(FloorAt(pt,out var ground)) Consider(ground,"purple");
        picked=choice;
        source=method;
        return best<float.MaxValue;

        void Consider(Vector3 candidate,string kind)
        {
            if (!BodyClear(candidate) || !Gui.WorldToScreen(candidate,out var pixel)) return;
            var score=PointPicker.Score(pos,candidate,Vector2.Distance(mouse,pixel));
            if(score>=best) return;
            best=score;
            choice=candidate;
            method=kind;
        }
    }
}
