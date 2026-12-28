
using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

// 每个框架帧重新授权。独占时先清空普通步行，否则只补空白走路输入，不修改自动跑、视角、角色坐标或其他插件的配置。
internal sealed unsafe class WaterLinkMovement(IGameInteropProvider interop, IGameConfig config, ISigScanner scanner) : IDisposable
{
    private delegate void Walk(void* self, float* left, float* forward, float* turn, byte* strafe, byte* unknown, byte additive);
    private delegate byte InputEnabled(void* self);
    private InputEnabled? enabled1, enabled2;
    private Hook<Walk>? hook;
    private long applied;
    public long Applied => Interlocked.Read(ref applied);
    private readonly ArenaReader reader = new(interop);
    private readonly ArenaPlan planner = new();
    private readonly CurrentWaves waves = new();
    private readonly AquaBallTrail trail=new();
    public sealed record Map(BossProfile Profile,byte[,] Cells,long Time);
    public Map? Overlay {get;private set;}
    public bool ShowMap {get;set;}
    public bool All { get; private set; }
    public bool EventsActive => reader.Active;
    public ArenaDecision Decision { get; private set; } = ArenaDecision.Idle;
    public ArenaFrame? Scene {get;private set;}
    public DriveSample? Input {get;private set;}
    public void Record(bool enabled)=>reader.Record(enabled);
    public void Drain(RunDiagnostics trace,long now)=>reader.Drain(trace,now);
    public string Trace { get; private set; } = "";
    private long stuckUntil;
    private readonly SortedSet<string> observed = new();
    private readonly SortedSet<string> planned = new();
    private readonly SortedSet<string> walked = new();
    private string lastInputCode = "";
    private long inspected;
    public string Summary => $"已识别 {observed.Count} 组，已选点 {planned.Count} 组，已填入步行输入 {walked.Count} 组";
    public string Coverage => $"识别 {string.Join(" ",observed)} / 选点 {string.Join(" ",planned)} / 输入 {string.Join(" ",walked)}";
    private void CountInputs()
    {
        var current=Applied;
        if (current>inspected && lastInputCode.Length>0) walked.Add(lastInputCode);
        inspected=current;
    }
    private sealed record Command(Vector2 Input, long Until);
    private volatile Command? command;
    private long manualUntil;
    private readonly EncounterControl encounter=new();
    private EncounterTargets? targets;
    private long rejectedWalk;
    public string ControlStatus=>encounter.Active(Environment.TickCount64)
        ? $"步行独占 · 拦截输入 {Interlocked.Read(ref rejectedWalk)} 次 · {targets?.Status} · /duodr stop 解除" : "";
    public void ReleaseControl()=>encounter.Release();

    public void SyncRepair(Dalamud.Game.ClientState.Objects.Types.IGameObject? vendor)
    {
        if (!Enabled) { ReleaseControl(); return; }
        encounter.SyncRepair(Environment.TickCount64,vendor?.Address??0);
        Interlocked.Exchange(ref manualUntil,0);
        (targets??=new(interop,encounter)).Start();
        if (Plugin.TargetManager.SoftTarget is {} soft && soft.GameObjectId!=vendor?.GameObjectId)
            Plugin.TargetManager.SoftTarget=null;
        if (vendor is {IsTargetable:true} && Plugin.TargetManager.Target?.GameObjectId!=vendor.GameObjectId)
            Plugin.TargetManager.Target=vendor;
    }

    public void SyncControl(ObservationSnapshot snap,bool enabled,bool fighting,bool pull,bool travel,
        Dalamud.Game.ClientState.Objects.Types.IBattleNpc? boss)
    {
        if (!encounter.Sync(snap,Environment.TickCount64,enabled && Enabled && All,fighting,pull,travel,boss?.Address??0))
            return;
        Interlocked.Exchange(ref manualUntil,0);
        (targets??=new(interop,encounter)).Start();
        // Clear a stale soft selection. Reassert the bound boss even while casting or animation locked.
        if (Plugin.TargetManager.SoftTarget is {} soft && soft.GameObjectId!=boss!.GameObjectId)
            Plugin.TargetManager.SoftTarget=null;
        if (boss!.IsTargetable && Plugin.TargetManager.Target?.GameObjectId!=boss.GameObjectId)
            Plugin.TargetManager.Target=boss;
    }
    public bool Manual=>Environment.TickCount64<Interlocked.Read(ref manualUntil);
    public bool IsWalking=>command!=null || Environment.TickCount64<Interlocked.Read(ref manualUntil) ||
        Decision.Goal!=null && Status!="到位";
    private long since, lastDrive;
    private Planar origin;
    private Planar? lastGoal;

    public bool Enabled { get; private set; }
    public string Status { get; private set; } = "关闭";

    public bool Start(bool all)
    {
        Stop();
        try
        {
            observed.Clear(); planned.Clear(); walked.Clear();
            inspected=0; lastInputCode="";
            All = all;
            if (all)
            {
                try { reader.Start(); }
                catch { reader.Stop(); }
            }
            enabled1 ??= System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<InputEnabled>(
                scanner.ScanText("E8 ?? ?? ?? ?? 84 C0 75 10 38 43 3C"));
            enabled2 ??= System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<InputEnabled>(
                scanner.ScanText("E8 ?? ?? ?? ?? 84 C0 75 03 88 47 3F"));
            hook ??= interop.HookFromSignature<Walk>("E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D", OnWalk);
            hook.Enable();
            Enabled = true;
            Status = all ? "等待三首领战斗" : "等待海女水线";
            return true;
        }
        catch (Exception ex) { Stop(); Status = "步行不可用 " + ex.GetType().Name; return false; }
    }

    private void OnWalk(void* self, float* left, float* forward, float* turn, byte* strafe, byte* unknown, byte additive)
    {
        hook!.Original(self, left, forward, turn, strafe, unknown, additive);
        var cmd = command;
        if (left == null || forward == null || turn == null) return;
        var now = Environment.TickCount64;
        bool input=*left!=0 || *forward!=0 || *turn!=0;
        if (encounter.FilterWalk(now,ref *left,ref *forward,ref *turn) && input)
            Interlocked.Increment(ref rejectedWalk);
        if (cmd == null || additive != 0) return;
        if (*left != 0 || *forward != 0 || *turn != 0)
        {
            Interlocked.Exchange(ref manualUntil, now + 350);
            command = null;
            return;
        }
        if (now > cmd.Until || now < Interlocked.Read(ref manualUntil)) return;
        if (self == null || enabled1!(self) == 0 || enabled2!(self) == 0 || command != cmd) return;
        Interlocked.Increment(ref applied);
        *left = cmd.Input.X;
        *forward = cmd.Input.Y;
    }

    public bool StartWalkOnly()
    {
        Stop();
        try
        {
            All = false;
            enabled1 ??= System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<InputEnabled>(
                scanner.ScanText("E8 ?? ?? ?? ?? 84 C0 75 10 38 43 3C"));
            enabled2 ??= System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<InputEnabled>(
                scanner.ScanText("E8 ?? ?? ?? ?? 84 C0 75 03 88 47 3F"));
            hook ??= interop.HookFromSignature<Walk>("E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D", OnWalk);
            hook.Enable();
            Enabled = true;
            Status = "城内步行就绪";
            return true;
        }
        catch (Exception ex) { Stop(); Status = "步行不可用 " + ex.GetType().Name; return false; }
    }

    public void ClearCommand() => command = null;

    /// <summary>本外通用平面步行（海都自动寻路修理等），直接使用本机角色坐标与相机参考角，不依赖 vnavmesh 或副本快照。</summary>
    public void DriveWorld(Planar target, long now)
    {
        command = null;
        if (!Enabled) return;
        if (now < Interlocked.Read(ref manualUntil)) { Status = "手动让行"; return; }
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null || player.IsDead || player.IsCasting || !player.IsTargetable ||
            !config.UiControl.TryGetUInt("MoveMode", out var mode) || mode > 1)
        { Status = "角色或移动模式不可用"; return; }
        var pos = new Planar(player.Position.X, player.Position.Z);
        if (pos.DistanceTo(target) < 0.45f) { Status = "到位"; return; }
        var reference = player.Rotation;
        if (mode == 1)
        {
            var manager = CameraManager.Instance();
            var camera = manager == null ? null : manager->GetActiveCamera();
            if (camera == null) { Status = "镜头不可用"; return; }
            reference = camera->DirH + MathF.PI;
        }
        if (!float.IsFinite(reference)) return;
        var v = WaterLink.Input(pos, target, reference);
        Input = new(target, v.X, v.Y, mode, reference);
        command = new(v, now + 90);
        Status = "自动寻路步行中";
    }

    public void Stop()
    {
        ReleaseControl();
        targets?.Reset();
        Interlocked.Exchange(ref rejectedWalk,0);
        command = null;
        CountInputs();
        Enabled = All = false; Overlay=null; Scene=null; Input=null;
        reader.Stop();
        trail.Reset();
        Overlay=null; planner.Reset(); waves.Reset();
        Trace = "";
        Decision = ArenaDecision.Idle;
        Interlocked.Exchange(ref applied, 0);
        stuckUntil = 0;
        since = lastDrive = 0;
        lastGoal = null;
        Status = "关闭";
        if (hook?.IsEnabled == true) hook.Disable();
    }

    public void Dispose() { Stop(); targets?.Dispose(); reader.Dispose(); hook?.Dispose(); }

    public void Tick(ObservationSnapshot s, DisplacementGuard guard, bool inCombat,float? radius,uint job,Planar? travelGoal)
    {
        Scene=null; Input=null; command = null;
        if (!Enabled) return;
        CountInputs();
        var now = Environment.TickCount64;
        if (All && travelGoal is {} destination)
        {
            if (s.Players.FirstOrDefault(p=>p.IsLocal) is {} local &&
                Expedition.Locate(local.Position) is {} room && room.Contains(destination))
            {
                Overlay=null; planner.Reset(); waves.Reset(); Trace="";
                Decision=new("转场","前往交互点",destination);
                Drive(s,now,null);
                return;
            }
            if (!inCombat && !s.ModuleActive)
            {
                Overlay=null; planner.Reset(); waves.Reset(); Trace="";
                Decision=new("修理","海都自动寻路",destination);
                DriveWorld(destination,now);
                return;
            }
        }
        var frame = inCombat ? reader.Read(s) : null;
        if (frame == null || s.Match.Profile is not {} profile)
        {
            Overlay=null; planner.Reset(); waves.Reset(); since=0; stuckUntil=0; Trace="";
            Decision=ArenaDecision.Idle; Status="等待场内双人战斗"; return;
        }
        frame=waves.Update(s,frame); Scene=frame;
        var trailPoints=trail.Update(s,frame);
        var route = new ArenaRoute(profile,frame,s.Players.FirstOrDefault(p=>p.IsLocal)?.Position,trailPoints);
        route.AdditionalClear=planner.FieldClear;
        Decision = All ? planner.Evaluate(s,frame,guard,route.Safe,route.Immediate,
            job!=0 && !DuoBattle.IsRanged(job) && radius is >0 ? radius.Value+2.25f : 0) :
            new ArenaDecision("A4","水线模式",WaterLink.LocalStep(s,guard));
        if (All)
        {
            if (ShowMap && (Overlay==null || Overlay.Profile!=profile || now-Overlay.Time>=100))
                Overlay=new(profile,route.Sample(),now);
            bool waitingForFlight=Decision.AllowFlightDetour && Decision.Goal==null &&
                float.IsFinite(Decision.CastWindow) && Decision.CastWindow>1.5f;
            if ((Decision.Code.Length==0 || waitingForFlight) && radius is {} r && s.Target is {IsTargetable:true} target &&
                DuoBattle.Ready(s,now,false))
            {
                var pos=s.Players.First(p=>p.IsLocal).Position;
                bool ranged=DuoBattle.IsRanged(job);
                if (DuoBattle.Approach(pos,target.Position,r,ranged) is {} back)
                {
                    if (waitingForFlight)
                    {
                        // Allow for the full detour back to this point before departing for safety.
                        if (Decision.CastWindow>1.5f+2*pos.DistanceTo(back)*1.25f/5.5f && route.Safe(back))
                            Decision=Decision with { Goal=back,Text="飞毯读条中，靠近首领输出",CastWindow=0 };
                    }
                    else if (route.Safe(back)) Decision=new("回位","回到攻击距离",back);
                    else if (trailPoints.Count>0)
                    {
                        var alternate=route.ReturnAroundTrail(pos,target.Position,r,ranged);
                        if(alternate!=null) Decision=new("回位","绕开黄圈回位",alternate);
                    }
                }
            }
            if (trailPoints.Count>0) Decision=Decision with { KeepPosition=true };
            if (Decision.Code is [>= 'A' and <= 'C', >= '1' and <= '7'])
            {
                observed.Add(Decision.Code);
                if (Decision.Goal!=null) planned.Add(Decision.Code);
            }
        }
        Trace = string.Join(",",frame.Actors.Where(o=>o.Cast!=0 || o.Oid is 0x1EBF1B or 0x1EBF1C or 0x1EBF1D or 0x4A75)
            .Select(o=>$"{o.Oid:X}/{o.Cast}@{o.Pos.X:F1},{o.Pos.Z:F1}>{o.Ground.X:F1},{o.Ground.Z:F1}/{o.Angle:F2}")) +
            " | " + string.Join(",",frame.Events.Select(e=>$"{e.Kind}/{e.Id}"));
        Drive(s,now,route);
    }

    private void Drive(ObservationSnapshot s,long now,ArenaRoute? route)
    {
        if (Decision.Goal is not {} goal || now < Interlocked.Read(ref manualUntil))
        {
            since=0; lastGoal=null;
            Status=now < Interlocked.Read(ref manualUntil) ? "手动让行" : Decision.Text;
            return;
        }
        if (now<stuckUntil) { Status="补位遇阻"; return; }
        var player = Plugin.ObjectTable.LocalPlayer;
        var me = s.Players.First(p => p.IsLocal);
        if (player == null || player.GameObjectId != me.GameObjectId || player.IsDead || player.IsCasting ||
            !player.IsTargetable || !config.UiControl.TryGetUInt("MoveMode", out var mode) || mode > 1)
        { Status = "角色或移动模式不可用"; since = 0; return; }
        var reference = player.Rotation;
        if (mode == 1)
        {
            var manager = CameraManager.Instance();
            var camera = manager == null ? null : manager->GetActiveCamera();
            if (camera == null) { Status = "镜头不可用"; return; }
            reference = camera->DirH + MathF.PI;
        }
        if (!float.IsFinite(reference)) return;
        Planar? next = route!=null ? route.Next(me.Position,goal) : me.Position.DistanceTo(goal)<.55f ? null : goal;
        // A detour around an obstacle can steal the tether even if the goal is clear.
        if (Decision.DirectOnly && next!=goal) next=null;
        if (next==null)
        {
            since=0;
            Status=me.Position.DistanceTo(goal)<.55f ? "到位" : "无可达路径";
            return;
        }
        if (since == 0 || lastDrive != 0 && now - lastDrive > 400 ||
            lastGoal == null || lastGoal.Value.DistanceTo(goal) > 0.75f || origin.DistanceTo(me.Position) > 0.5f)
        { since = now; origin = me.Position; lastGoal = goal; }
        lastDrive = now;
        var limit = route != null ? 750 : 550;
        if (now - since > limit) { stuckUntil=now+(route != null ? 350 : 800); since=0; Status="补位遇阻"; return; }
        if (Environment.TickCount64 - s.CollectedAtMs > 80) { Status = "本帧过期"; return; }
        lastInputCode=All && Decision.Code.Length==2 ? Decision.Code : "";
        var v=WaterLink.Input(me.Position,next.Value,reference);
        Input=new(next.Value,v.X,v.Y,mode,reference);
        command = new(v, s.CollectedAtMs + 80);
        Status = Decision.Code+" 步行中";
    }
}
