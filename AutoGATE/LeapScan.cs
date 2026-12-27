using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using Lumina.Data.Files;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private readonly Dictionary<uint,LeapLayout[]> leapCache = new();
    private LeapLayout? course;
    private string courseHint="";
    private long scanAt;
    private bool scanFailed, showAnchors=true;
    private readonly List<Vector3> nearby = new();
    private Vector3? lastScanPosition;

    private LeapLayout[] LoadLayouts(uint zone)
    {
        if (leapCache.TryGetValue(zone,out var cached)) return cached;
        var level="bg/"+Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRow(zone).Bg.ToString();
        var dir=level[..(level.LastIndexOf('/')+1)];
        var layouts=LeapLayout.Read(zone,Data.GetFile<LgbFile>(dir+"bg.lgb")!,
            Data.GetFile<LgbFile>(dir+"planmap.lgb")!,Data.GetFile(level+".lvb")!.Data);
        leapCache.Add(zone,layouts);
        return layouts;
    }

    private void IndexCourses()
    {
        if (plan!=null || pendingTrial || Loading() || recorder.InAir)
        { Chat.Print("[AutoGATE] 请在站稳后读取课程"); return; }
        foreach (var zone in new uint[]{792,899,1098})
        {
            try
            {
                var layouts=LoadLayouts(zone);
                Chat.Print($"[AutoGATE] {LeapLayout.Name(zone)} · {layouts.Length} 个课程配置");
                foreach(var m in layouts)
                    trace.Event("LEAP_INDEX",$"zone={m.Zone} cfc={m.Duty} course={m.Course} filter={m.Filter:X} anchors={m.Anchors.Length}");
            }
            catch(Exception ex)
            {
                trace.Failure("LEAP_INDEX",ex);
                Chat.Print($"[AutoGATE] {LeapLayout.Name(zone)} 读取失败，详见日志");
            }
        }
    }

    private void ClearCourse()
    {
        course=null;
        courseHint="";
        nearby.Clear();
        scanAt=0;
        scanFailed=false;
        displayedFit=null;
        refreshFit=0;
        lastScanPosition=null;
    }

    private void ScanCourse(Vector3 pos)
    {
        if (LeapLayout.Name(captureZone) is not {} name || scanFailed || plan!=null || pendingTrial ||
            Environment.TickCount64<scanAt) return;
        scanAt=Environment.TickCount64+400;
        try
        {
            var game=GameMain.Instance();
            if(game==null || game->CurrentTerritoryTypeId!=captureZone) return;
            var duty=game->CurrentContentFinderConditionId;
            var filter=game->CurrentTerritoryFilterKey;
            var layouts=LoadLayouts(captureZone);
            var found=layouts.FirstOrDefault(x=>x.Filter==filter);
            var byDuty=layouts.FirstOrDefault(x=>x.Duty==duty);
            if (found!=null && byDuty!=null && byDuty!=found) found=null;
            else found ??= byDuty;
            if (found==null)
            {
                nearby.Clear();
                course=null;
                courseHint=$"{name} · 等待课程识别";
                trace.State("LEAP_WAIT",$"zone={captureZone} cfc={duty} filter={filter:X}",5);
                return;
            }
            if (found!=course)
            {
                course=found;
                nearby.Clear();
                lastScanPosition=null;
                courseHint=$"{name} · 课程 {course.Course}";
                trace.Event("LEAP_COURSE",$"zone={captureZone} cfc={duty} filter={filter:X} course={course.Course} expected={course.Duty}/{course.Filter:X} anchors={course.Anchors.Length} pos={pos:F3}");
            }
            if (!showAnchors || recorder.InAir || !visible || motion.Latest.Frame.Flags!=0 ||
                Ballistics.Flat(motion.Latest.Velocity).Length()>.15f)
            { nearby.Clear(); return; }
            var framework=GameFramework.Instance();
            var module=framework==null?null:framework->BGCollisionModule;
            if(module==null || module->ShuttingDown || module->SceneManager==null ||
                module->SceneManager->NumScenes==0) return;
            nearby.Clear();
            // Model origins are hints only. Reject walls and narrow or unsupported edges.
            foreach(var a in course.Anchors.Where(a=>Math.Abs(a.Y-pos.Y)<=32 &&
                PointPicker.InMarkerRange(pos,a)).OrderBy(a=>Vector3.DistanceSquared(pos,a)).Take(24))
            {
                var start=new Vector3(a.X,a.Y+2.1f,a.Z);
                if (!FootRay(start,-Vector3.UnitY,out var hit,4.65f)) continue;
                Vector3 point=hit.Point;
                if(!PointPicker.InMarkerRange(pos,point) || nearby.Any(p=>Vector3.DistanceSquared(p,point)<.64f)) continue;
                bool supported=true;
                for(int i=0;i<8;i++)
                {
                    var edge=point+Ballistics.Forward(i*MathF.PI/4)*.35f+Vector3.UnitY*.25f;
                    if(!FootRay(edge,-Vector3.UnitY,out var h,.5f) ||
                        Math.Abs(h.Point.Y-point.Y)>.12f) { supported=false; break; }
                }
                if(supported) nearby.Add(point);
                if(nearby.Count==8) break;
            }
            if(lastScanPosition==null || Vector3.DistanceSquared(lastScanPosition.Value,pos)>1)
            {
                var startProbe=pos+Vector3.UnitY*.25f;
                var feet=FootRay(startProbe,-Vector3.UnitY,out var foot,.65f);
                var standard=BGCollisionModule.RaycastMaterialFilter(startProbe,-Vector3.UnitY,out var old,.65f);
                trace.Event("LEAP_SCAN",$"cfc={course.Duty} pos={pos:F2} feet={feet}/{foot.Normal.Y:F2}/{foot.Material:X} camera={standard}/{old.Normal.Y:F2} candidates={nearby.Count} "+string.Join(" ",nearby.Select(p=>p.ToString("F2"))));
                lastScanPosition=pos;
            }
        }
        catch(Exception ex)
        {
            scanFailed=true;
            nearby.Clear();
            courseHint="课程解析失败，仍可手动选点";
            trace.Failure("LEAP_SCAN",ex);
        }
    }

    private void CoursePanel()
    {
        if (courseHint=="") return;
        ImGui.TextUnformatted(courseHint);
        ImGui.Checkbox("紫圈显示附近候选点",ref showAnchors);
        if(showAnchors) ImGui.TextUnformatted($"地面采样 {nearby.Count} 处 · 未检查助跑路径或头顶障碍");
    }
}
