using System.Collections.Concurrent;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using GameObjectId = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId;

namespace DeepReadDuo.Services;

// 只在联测模式订阅。回调仅复制数值，在框架线程匹配当前场内对象，不持有游戏指针。
internal sealed unsafe class ArenaReader(IGameInteropProvider interop) : IDisposable
{
    private delegate void Control(uint actor, uint kind, uint a, uint b, uint c, uint d,
        uint e, uint f, uint g, uint h, ulong target, byte replay);
    private Hook<Control>? control;
    private Hook<ActionEffectHandler.Delegates.Receive>? effect;
    private readonly ConcurrentQueue<(long At, uint Actor, uint Kind, uint Id)> queue = new();
    private readonly ConcurrentQueue<(long At,uint Source,uint Action,uint Target,byte Type,int Value)> hits=new();
    private volatile bool recording;
    private int lost;
    public void Record(bool enabled)
    {
        if(recording==enabled) return;
        recording=enabled;
        if(!enabled) { hits.Clear(); Interlocked.Exchange(ref lost,0); }
    }
    public void Drain(RunDiagnostics trace,long now)
    {
        var count=Interlocked.Exchange(ref lost,0);
        if(count>0) trace.Add(new("overflow","effects",Value:count));
        while(hits.TryDequeue(out var hit))
        {
            string from=trace.Role(hit.Source),to=trace.Role(hit.Target);
            if(hit.Type is 250 or 251 or 252)
            {
                trace.Add(new("signal",hit.Type==250?"icon":hit.Type==251?"animation":"object",hit.Action,from,Value:hit.Value));
                continue;
            }
            if(from=="?" && to is "?" or "") continue;
            trace.Add(new("effect",hit.Type switch {0=>"action",1=>"miss",2=>"resist",3=>"damage",4=>"heal",
                5=>"blocked",6=>"parried",7=>"immune",14=>"status-target",15=>"status-source",_=>"type-"+hit.Type},
                hit.Action,from,to,hit.Value,(int)Math.Clamp(now-hit.At,0,60000)));
        }
    }
    public bool Active => control?.IsEnabled==true && effect?.IsEnabled==true;
    public void Start()
    {
        queue.Clear();
        control ??= interop.HookFromSignature<Control>("E8 ?? ?? ?? ?? 0F B7 0B 83 E9 64", OnControl);
        effect ??= interop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
            (nint)ActionEffectHandler.MemberFunctionPointers.Receive, OnEffect);
        control.Enable();
        effect.Enable();
    }
    public void Stop()
    {
        Record(false);
        if (control?.IsEnabled == true) control.Disable();
        if (effect?.IsEnabled == true) effect.Disable();
        queue.Clear();
    }
    public void Dispose() { Stop(); control?.Dispose(); effect?.Dispose(); }
    private void OnControl(uint actor, uint kind, uint a, uint b, uint c, uint d,
        uint e, uint f, uint g, uint h, ulong target, byte replay)
    {
        try
        {
            if(recording && replay==0 && kind is 34 or 184 or 413)
            {
                if(hits.Count<512) hits.Enqueue((Environment.TickCount64,actor,a,0,(byte)(kind==34?250:kind==184?251:252),kind==413?(int)b:0));
                else Interlocked.Increment(ref lost);
            }
            if (replay == 0 && (kind == 413 && (a == 16 && b == 32 || a == 1 && b == 2 || a == 4 && b == 8) ||
                kind == 184 && a is >= 2741 and <= 2744 || kind == 34) && queue.Count < 256)
                queue.Enqueue((Environment.TickCount64, actor, kind, kind == 413 ? (a << 16) | b : a));
        }
        finally { control!.Original(actor, kind, a, b, c, d, e, f, g, h, target, replay); }
    }
    private void OnEffect(uint actor, Character* caster, Vector3* pos, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        try
        {
            if (header != null && header->ActionType == 1 &&
                header->ActionId is >= 45000 and <= 49000 && queue.Count < 256)
                queue.Enqueue((Environment.TickCount64, actor, 0, header->ActionId));
            if(recording && header!=null && header->ActionType==1 && header->NumTargets<=32)
            {
                var at=Environment.TickCount64;
                if(header->NumTargets==0 && hits.Count<512)
                    hits.Enqueue((at,actor,header->ActionId,0,0,0));
                if(effects!=null && targets!=null)
                    for(int i=0;i<header->NumTargets;i++)
                    {
                        foreach(var e in effects[i].Effects)
                        {
                            if(e.Type==0) break;
                            if(hits.Count>=512) {Interlocked.Increment(ref lost); break;}
                            int value=e.Type is >=3 and <=6 ? RunDiagnostics.Amount(e.Value,e.Param3,e.Param4) : e.Value;
                            hits.Enqueue((at,actor,header->ActionId,targets[i].ObjectId,e.Type,value));
                        }
                    }
            }
        }
        finally { effect!.Original(actor,caster,pos,header,effects,targets); }
    }

    public ArenaFrame? Read(ObservationSnapshot s)
    {
        if (!s.Match.Matched || s.Match.Profile is not {} boss || !s.Party.Ready || s.Target == null)
        { queue.Clear(); return null; }
        var items = new List<SceneActor>();
        var events = new List<SceneEvent>();
        foreach (var o in Plugin.ObjectTable)
        {
            var id = o.BaseId;
            var battle = o as IBattleNpc;
            if (battle == null && id is not ((uint)Encounters.Sea.OID.HydrofallOrb or (uint)Encounters.Sea.OID.SunkenTreasureOrb or (uint)Encounters.Sea.OID.SunkenTreasureDonut or (uint)Encounters.Sea.OID.AquaSpearVoidzone or (uint)Encounters.Sword.OID.SteelsbreathPuddles or (uint)Encounters.Sword.OID.EchoingHushPuddle or (uint)Encounters.Pari.OID.SparkPuddle)) continue;
            if (id is (uint)Encounters.Sword.OID.EchoingHushPuddle or (uint)Encounters.Pari.OID.SparkPuddle or (uint)Encounters.Sea.OID.AquaSpearVoidzone && (o.Address==0 ||
                ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)o.Address)->EventState==7)) continue;
            if (id==(uint)Encounters.Sword.OID.EchoingHushPuddle && (int)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)o.Address)->RenderFlags!=0) continue;
            var p = new Planar(o.Position.X,o.Position.Z);
            if (!p.Inside(boss,-32)) continue;
            var action = battle is { IsCasting:true } ? battle.CastActionId : 0u;
            if (action == 0 && id != boss.Oid && id is not (>= (uint)Encounters.Sea.OID.SeabornSteed and <= (uint)Encounters.Sea.OID.SeabornSoldier or
                (uint)Encounters.Sword.OID.ForceOfWillSource or (uint)Encounters.Sword.OID.ForceOfWillInter or (uint)Encounters.Pari.OID.CarpetTetherTarget or (uint)Encounters.Pari.OID.FieryBauble or (uint)Encounters.Pari.OID.FalseFlame or (uint)Encounters.Pari.OID.FlyingCarpet or
                (uint)Encounters.Sea.OID.HydrofallOrb or (uint)Encounters.Sea.OID.SunkenTreasureOrb or (uint)Encounters.Sea.OID.SunkenTreasureDonut or (uint)Encounters.Sea.OID.AquaSpearVoidzone or (uint)Encounters.Sword.OID.SteelsbreathPuddles or (uint)Encounters.Sword.OID.EchoingHushPuddle or (uint)Encounters.Pari.OID.SparkPuddle or 0x233C)) continue;
            var ground = p;
            if (action is (uint)Encounters.Sea.AID.NearTide or (uint)Encounters.Sea.AID.FarTide or (uint)Encounters.Sea.AID.AquaBall or (uint)Encounters.Sword.AID.EchoingHush or (uint)Encounters.Sword.AID.EchoingHush1 or (uint)Encounters.Sword.AID.WaitingWounds)
            {
                if (o.Address == 0) return null;
                Vector3 loc = ((BattleChara*)o.Address)->CastInfo.TargetLocation;
                ground = new(loc.X,loc.Z);
                if (!ground.Inside(boss,-10)) return null;
            }
            ulong to = action == 0 ? 0 : battle!.CastTargetObjectId;
            if (id == (uint)Encounters.Pari.OID.CarpetTetherTarget && battle != null)
            {
                var scan = LocalTetherReader.Read(battle,o.GameObjectId);
                if (scan.State == TetherScanState.Ok)
                    to = scan.Values.FirstOrDefault(t => t.Id == (ushort)Encounters.Pari.TetherID.Fireflight)?.TargetGameObjectId ?? 0;
            }
            if (!float.IsFinite(o.Rotation)) return null;
            items.Add(new(o.GameObjectId, o.EntityId, id, p, o.Rotation, action, ground, to,
                action == 0 ? 0 : Math.Max(0,battle!.TotalCastTime - battle.CurrentCastTime)));
        }
        while (queue.TryDequeue(out var e))
        {
            if (s.CollectedAtMs - e.At > 500) continue;
            var actor = items.FirstOrDefault(o => o.Entity == e.Actor);
            var player = s.Players.FirstOrDefault(o => o.EntityId == e.Actor);
            if (e.Kind == 34 && player != null)
                events.Add(new(34,e.Id,player.GameObjectId,player.Position));
            else if (actor != null && (e.Kind!=413 || actor.Oid is (uint)Encounters.Sword.OID.SteelsbreathPuddles or (uint)Encounters.Sea.OID.SunkenTreasureOrb or (uint)Encounters.Sea.OID.SunkenTreasureDonut)) events.Add(new(e.Kind,e.Id,actor.Id,actor.Pos));
        }
        return new(items,events);
    }
}
