using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private int pickId;
    private ShortJump? displayedFit;
    private long refreshFit;
    private string pickHint = "";
    private long nextPickLog;
    private PickButtons buttons;

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetForegroundWindow();

    private void EndPick(string reason)
    {
        if (!selecting) return;
        trace.Event("PICK_END", $"id={pickId} reason={reason} hasTarget={target.HasValue}");
        selecting = false;
        pickHint = "";
    }

    private Arc? Preview()
    {
        if (recorder.InAir) return frozen;
        var from = motion.Latest.Frame.Position;
        var v = Ballistics.Flat(motion.Recent(.04f));
        var duration = Ballistics.Duration(target?.Y - from.Y ?? 0);
        if (!float.IsFinite(duration)) return null;
        // Stationary preview shows a planned full-speed takeoff or a short jump.
        if (v.Length() < .2f)
        {
            var direction = Ballistics.Forward(motion.Latest.Frame.Facing);
            if (target is {} to && duration > 0)
            {
                var offset = Ballistics.Flat(to - from);
                if (offset.Length() > .01f)
                {
                    direction = Vector3.Normalize(offset);
                    var speed = Math.Min(currentPace.Top(), offset.Length()/duration);
                    var origin = from + direction*Math.Max(0,offset.Length()-speed*duration);
                    return new Arc(origin, direction*speed, duration);
                }
            }
            v = direction * currentPace.Top();
        }
        return new Arc(from,v,duration);
    }

    private void DrawJumpOverlay()
    {
        if (!visible) EndPick("window-hidden");
        var ready = motion.Ready && !Loading() && captureZone == Client.TerritoryType;
        if (!ready && !selecting) return;
        var list = ImGui.GetBackgroundDrawList();
        var pos = motion.Latest.Frame.Position;
        if (selecting)
        {
            var mouse = ImGui.GetMousePos();
            var viewport = ImGuiHelpers.MainViewport;
            var origin = viewport.Pos;
            var size = viewport.Size;
            var inside = PointPicker.Inside(mouse, origin, size);
            var captured = ImGui.GetIO().WantCaptureMouse;
            var hovering = ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
            var window = Pi.UiBuilder.WindowHandlePtr;
            var focused = window != 0 && GetForegroundWindow() == window;
            var nativeLeft = focused && GetAsyncKeyState(1) < 0;
            var nativeRight = focused && GetAsyncKeyState(2) < 0;
            var down = ImGui.IsMouseDown(ImGuiMouseButton.Left);
            var (left,right) = buttons.Step(focused,
                nativeLeft || down || ImGui.IsMouseClicked(ImGuiMouseButton.Left),
                nativeRight || ImGui.IsMouseDown(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Right));
            var at = Vector3.Zero;
            var projected = Vector2.Zero;
            var ray = "skipped";
            var source = "default";
            var original = "skipped";
            var segments = 0;
            var center = false;
            if (ready && inside)
            {
                try
                {
                    var got = Gui.ScreenToWorld(mouse, out var raw, 100f) && float.IsFinite(raw.LengthSquared());
                    original = got ? raw.ToString("F2") : "miss";
                    at = raw;
                    got = PickPlatform(mouse,origin,size,pos,got,raw,out at,out source);
                    ray = got ? "hit" : "miss";
                    if (ray == "hit")
                    {
                        center = Gui.WorldToScreen(at, out projected);
                        segments = Ring(at, Ballistics.ValidateTarget(pos,at) == "" ? 0xff60ff90 : PointPicker.InMarkerRange(pos,at) ? 0xff44bfff : 0xff5050ff);
                    }
                }
                catch (Exception ex)
                {
                    ray = "error";
                    trace.State("PICK_ERROR", $"id={pickId} type={ex.GetType().Name} method={ex.TargetSite?.Name}", 2);
                }
            }
            var why = !focused ? "请切回游戏窗口" : PointPicker.Reason(ready, inside, captured || hovering, ray, pos, at,mark:true);
            var marker = why=="" && Ballistics.ValidateTarget(pos,at)!="";
            var hint = marker ? "可标记，当前位置不能试跳" : why == "" ? "可选，左键确认" : why;
            var tick = Environment.TickCount64;
            if (left || right || hint != pickHint || tick >= nextPickLog)
            {
                var detail = $"id={pickId} zone={captureZone} ready={ready} mouse={mouse:F1} viewport={origin:F0}/{size:F0} inside={inside} capture={captured} hovered={hovering} left={left} right={right} down={down} ray={ray} center={center} segments={segments}/32";
                detail += $" focused={focused} nativeLeft={nativeLeft} nativeRight={nativeRight} source={source} defaultRay={original}";
                if (ray == "hit")
                    detail += $" at={at:F3} horizontal={JumpRecorder.Horizontal(pos,at):F2} dy={at.Y-pos.Y:F2} screen={projected:F1} deltaPx={Vector2.Distance(mouse,projected):F1}";
                trace.Event(left || right ? "PICK_CLICK" : "PICK", $"{detail} result={hint}");
                nextPickLog = tick + 750;
            }
            pickHint = hint;
            if (right) EndPick("right-click");
            else if (left && !captured)
            {
                trialMessage = why;
                if (why.Length == 0) { target = at; EndPick("accepted"); trialMessage = marker ? "已标记，请调整起跑位置" : "已选中地面目标"; }
            }
        }
        if (!ready) return;
        if (showAnchors && course!=null && !recorder.InAir && plan==null)
            foreach(var pt in nearby) Ring(pt,0xffff80cf,.20f);
        if (target is {} goal)
        {
            Ring(goal, 0xff25d0ff);
            if (displayedFit is {} fit && !recorder.InAir && plan==null && drawPrediction &&
                JumpRecorder.Horizontal(pos,goal) is >= 1.5f and <= 5f)
                Ring(goal,0xff358bff,fit.Margin(motion.Latest.Dt));
        }
        if (!drawPrediction || Preview() is not {} arc) return;
        if (!recorder.InAir) Line(pos, arc.Origin, 0xff65df99);
        var previous = arc.Origin;
        for (int i = 1; i <= 36; ++i)
        {
            var next = arc.Point(arc.Duration * i/36);
            Line(previous, next, 0xffffe650);
            previous = next;
        }
        Ring(arc.End, 0xffffe650, .16f);

        bool Line(Vector3 a, Vector3 b, uint color)
        {
            if (!Gui.WorldToScreen(a, out var x) || !Gui.WorldToScreen(b, out var y)) return false;
            list.AddLine(x, y, color, 2);
            return true;
        }

        int Ring(Vector3 at, uint color, float radius = .3f)
        {
            int count = 0;
            for (var i = 0; i < 32; i++)
                if (Line(at + Ballistics.Forward(i*MathF.Tau/32)*radius,
                     at + Ballistics.Forward((i+1)*MathF.Tau/32)*radius, color)) count++;
            return count;
        }
    }

    private void BeginPick(Vector3 pos)
    {
        selecting=true;
        buttons=default;
        nextPickLog=0;
        trialMessage="";
        trace.Event("PICK_BEGIN",$"id={++pickId} zone={captureZone} pos={pos:F3} hasTarget={target.HasValue}");
    }

    private void DrawTrialPanel()
    {
        ImGui.Separator();
        var frame = motion.Latest.Frame;
        var pos = frame.Position;
        var speed = Ballistics.Flat(motion.Recent(.04f)).Length();
        ImGui.TextUnformatted($"状态 {currentPace.Label()}   水平速度 {speed:F2}   垂直 {motion.Latest.Velocity.Y:F2}");
        ImGui.Checkbox("显示轨迹", ref drawPrediction);
        ImGui.SameLine();
        ImGui.TextUnformatted(recorder.InAir ? "空中预测" :
            speed < .2f ? "静止预演，未选点按全速" : "按当前速度预测");
        if (Preview() is {} arc)
            ImGui.TextUnformatted($"预计腾空 {arc.Duration:F3}s   跳距 {arc.Duration*arc.Velocity.Length():F2}   落点 {arc.End:F2}");
        else ImGui.TextUnformatted("当前高差无法预测");
        ImGui.TextUnformatted("黄圈目标 · 绿线助跑 · 青色轨迹与预测落点");
        var locked=TrialBusy;
        ImGui.BeginDisabled(locked || !motion.Ready || recorder.InAir);
        if (ImGui.Button(selecting ? "取消选点" : "鼠标选点"))
        {
            if (selecting) EndPick("button");
            else BeginPick(pos);
        }
        ImGui.SameLine();
        if (ImGui.Button("记当前位置")) { target = pos; EndPick("current"); trialMessage = "请退到起跑位置"; }
        ImGui.SameLine();
        if (ImGui.Button("清除目标")) { target = null; EndPick("clear"); trialMessage = ""; }
        if (selecting) ImGui.TextUnformatted("左键标记，右键取消。水平 20 米，高差 ±32 米。橙圈仅标记。");
        if (selecting) ImGui.TextUnformatted("选点诊断 · " + pickHint);
        ImGui.SetNextItemWidth(170);
        ImGui.SliderFloat("正前方距离", ref forwardDistance, 0, PointPicker.MaxDistance, "%.2f");
        forwardDistance=Math.Clamp(forwardDistance,0,PointPicker.MaxDistance);
        ImGui.SameLine();
        if (ImGui.Button("3 米")) forwardDistance = 3;
        ImGui.SameLine();
        if (ImGui.Button("7 米")) forwardDistance = 7;
        ImGui.SameLine();
        if (ImGui.Button("设正前方为目标"))
        {
            target = pos + Ballistics.Forward(frame.Facing)*forwardDistance;
            EndPick("forward");
            trialMessage = "";
        }
        ImGui.SetNextItemWidth(170);
        ImGui.SliderFloat("起跳提前帧", ref lead, 0, 3, "%.1f");
        ImGui.EndDisabled();
        if (target is {} to)
        {
            ImGui.TextUnformatted($"水平 {JumpRecorder.Horizontal(pos,to):F2}   高差 {to.Y-pos.Y:+0.00;-0.00;0}   目标 {to:F2}");
            var why = Ballistics.ValidateTarget(pos,to);
            if(why=="" && to.Y-pos.Y>Ballistics.DirectRise)
                ImGui.TextUnformatted("高台 · 试跳时寻找较低边缘，落稳后步行到目标");
            else if(why=="" && currentPace.Top()>0)
            {
                if(to.Y-pos.Y>1.79f)ImGui.TextUnformatted("接近跳高上限 · 尽量从平地起跳，落点稍靠平台内侧");
                var airRange=currentPace.Top()*Ballistics.Duration(to.Y-pos.Y);
                ImGui.TextUnformatted($"满速理论最少助跑 {Math.Max(0,JumpRecorder.Horizontal(pos,to)-airRange):F2} 米 · 满速空中距离 {airRange:F2} 米");
            }
            if (why != "") ImGui.TextUnformatted(Ballistics.CanPrepare(pos,to) ? "距离较近，可检查身后地面再后退试跳" : why);
            else if (!locked)
            {
                if (Environment.TickCount64 >= refreshFit)
                {
                    displayedFit = ShortJump.Fit(cfg.JumpSamples,currentPace,JumpRecorder.Horizontal(pos,to),to.Y-pos.Y,motion.FrameTime(),useDefaults:true);
                    refreshFit = Environment.TickCount64 + 150;
                }
                if (displayedFit is {} fit)
                {
                    ImGui.TextUnformatted("短跳优先原地开始，安全时最多向近侧调整落点 1.2 米。");
                    ImGui.TextUnformatted($"短跳 · {currentPace.Label()} · {fit.Count} 条 · " +
                        (manualPlatform ? "只读校准" : lead == 1 ? "自动校准" : "提前帧调回 1 才学习"));
                    ImGui.TextUnformatted($"橙圈估计误差 ±{fit.Margin(motion.Latest.Dt):F2} 米（仅参考）  离地延迟 {fit.Lag*1000:F0} ms");
                }
                else ImGui.TextUnformatted("常规试跳 · 不参与短跳校准");
            }
            if(why=="" && !locked && motion.Ready && !recorder.InAir && SlopeAt(pos,to))
                ImGui.TextUnformatted("下坡起跳 · 单次试跳会自动调整站位，水平最多 1.7 米");
            else ImGui.TextUnformatted("试跳前检查助跑地面和轨迹，请确认平台边缘与落点。");
            if (to.Y-pos.Y < -2.5f) ImGui.TextUnformatted("大落差试跳为实验功能，请核对下层平台和助跑空间。");
            ImGui.TextUnformatted("路径受阻时可自动侧移选角度，必要时使用疾跑。");
            ImGui.BeginDisabled(locked || why!="");
            if (ImGui.Button("单次助跑起跳")) RequestTrial("button");
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextUnformatted("/agate trial");
            if(Ballistics.CanPrepare(pos,to))
            {
                ImGui.BeginDisabled(locked || selecting || !motion.Ready || recorder.InAir);
                if(ImGui.Button("后退并试跳"))RequestTrial("backup");
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.TextUnformatted("先检查身后地面，最多后退 1.7 米");
            }
        }
        if (locked && ImGui.Button("取消试跳")) CancelTrial("手动取消");
        if (trialMessage != "") ImGui.TextUnformatted(trialMessage);
        if (learning != "") ImGui.TextUnformatted(learning);
        if (predictionResult != "") ImGui.TextUnformatted(predictionResult);
        ImGui.Separator();
    }
}
