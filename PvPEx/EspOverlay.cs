using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace PvPEx;

/// <summary>只读透视层：雷达、隔墙名牌/血条、读条条、目标连线与屏外箭头。</summary>
internal sealed unsafe class EspOverlay
{
    private readonly IObjectTable objects;
    private readonly IGameGui gameGui;
    private readonly IDataManager data;
    private readonly IPluginLog log;

    private Lumina.Excel.ExcelSheet<Lumina.Excel.Sheets.Action>? actionSheet;
    private bool sheetTried;
    private readonly Dictionary<uint, string> actionNames = new();
    private long lastErrorAt;

    internal EspOverlay(IObjectTable objects, IGameGui gameGui, IDataManager data, IPluginLog log)
    {
        this.objects = objects;
        this.gameGui = gameGui;
        this.data = data;
        this.log = log;
    }

    private static uint Rgba(byte r, byte g, byte b, byte a = 255) =>
        ((uint)a << 24) | ((uint)b << 16) | ((uint)g << 8) | r;

    private static bool IsFinite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    /// <summary>
    /// 镜头水平前方在 X/Z 平面上的方向角（0 = +Z）。原生 Camera.DirH 的 0 表示镜头位于北侧，
    /// 视线朝南，因此镜头前方角 = DirH + π；取不到镜头时退回角色朝向。
    /// </summary>
    private static float GetCameraYaw(float fallbackRotation)
    {
        try
        {
            var manager = CameraManager.Instance();
            var camera = manager != null ? manager->GetActiveCamera() : null;
            if (camera != null && float.IsFinite(camera->DirH))
                return camera->DirH + MathF.PI;
        }
        catch
        {
            // 镜头不可用时退回角色朝向
        }
        return fallbackRotation;
    }

    /// <summary>把世界 X/Z 相对位移换算成屏幕方向：X 向右、Y 向下（即镜头前方朝上）。</summary>
    private static Vector2 ToScreenRelative(Vector2 worldXz, float cameraYaw)
    {
        var sin = MathF.Sin(cameraYaw);
        var cos = MathF.Cos(cameraYaw);
        var right = worldXz.X * cos - worldXz.Y * sin;   // 点乘镜头右方向 (cos, -sin)
        var forward = worldXz.X * sin + worldXz.Y * cos; // 点乘镜头前方向 (sin, cos)
        return new Vector2(right, -forward);
    }

    private static bool IsCandidate(IGameObject obj, IPlayerCharacter local, ulong targetId, bool onlyHostile,
        out bool hostile, out bool isTarget)
    {
        hostile = false;
        isTarget = obj.GameObjectId == targetId;

        if (obj.Address == 0 || obj.Address == local.Address)
            return false;
        if (obj.ObjectKind is not (ObjectKind.Pc or ObjectKind.BattleNpc))
            return false;
        if (obj.IsDead)
            return false;
        if (obj is ICharacter character && (character.StatusFlags & StatusFlags.Hostile) != 0)
            hostile = true;

        if (onlyHostile && !hostile && !isTarget)
            return false;
        return true;
    }

    private string ActionName(uint id)
    {
        if (id == 0) return "?";
        if (actionNames.TryGetValue(id, out var cached))
            return cached;

        var name = $"#{id}";
        try
        {
            if (!sheetTried)
            {
                sheetTried = true;
                actionSheet = data.GetExcelSheet<Lumina.Excel.Sheets.Action>();
            }
            if (actionSheet != null)
            {
                var row = actionSheet.GetRow(id);
                var text = row.Name.ToString();
                if (!string.IsNullOrWhiteSpace(text))
                    name = text;
            }
        }
        catch
        {
            // 查不到名称时显示 ID
        }

        actionNames[id] = name;
        return name;
    }

    private static void TextCentered(Vector2 center, uint col, string text)
    {
        var dl = ImGui.GetForegroundDrawList();
        var size = ImGui.CalcTextSize(text);
        var pos = new Vector2(center.X - size.X * 0.5f, center.Y);
        dl.AddText(pos + new Vector2(1, 1), Rgba(0, 0, 0, 220), text);
        dl.AddText(pos, col, text);
    }

    internal void Draw(Configuration cfg, bool active, IGameObject? _)
    {
        if (!active)
            return;

        try
        {
            DrawInternal(cfg);
        }
        catch (Exception ex)
        {
            var now = Environment.TickCount64;
            if (now - lastErrorAt > 5000)
            {
                lastErrorAt = now;
                log.Error(ex, "PvPEx ESP 绘制异常");
            }
        }
    }

    private void DrawInternal(Configuration cfg)
    {
        var local = objects.LocalPlayer;
        if (local == null)
            return;

        var display = ImGui.GetIO().DisplaySize;
        if (display.X < 2f || display.Y < 2f)
            return;

        var targetId = local.TargetObjectId;
        if (cfg.EspRadar)
            DrawRadar(cfg, local, targetId);

        var dl = ImGui.GetForegroundDrawList();
        var localPos = local.Position;

        // ---- 目标连线 / 屏外目标箭头 ----
        if (cfg.EspTargetLine)
        {
            var target = local.TargetObject;
            if (target != null && target.Address != 0 && target.Address != local.Address)
            {
                var tpos = target.Position + new Vector3(0f, 1.5f, 0f);
                var ok = gameGui.WorldToScreen(tpos, out var tsp);
                var anchor = new Vector2(display.X * 0.5f, display.Y * 0.72f);
                var inView = ok && tsp.X >= 0f && tsp.X <= display.X && tsp.Y >= 0f && tsp.Y <= display.Y;
                var tcol = Rgba(255, 220, 60, 220);

                if (inView)
                {
                    dl.AddLine(anchor, tsp, Rgba(255, 220, 60, 140), 1.5f);
                    dl.AddCircle(tsp, 5f, tcol, 16, 1.6f);
                }
                else if (cfg.EspOffscreenArrows && IsFinite(tsp))
                {
                    var center = display * 0.5f;
                    var dir = tsp - center;
                    if (dir.LengthSquared() > 1f)
                    {
                        dir = Vector2.Normalize(dir);
                        var perp = new Vector2(-dir.Y, dir.X);
                        var radius = MathF.Min(display.X, display.Y) * 0.34f;
                        var tip = center + dir * radius;
                        var baseCenter = center + dir * (radius - 18f);
                        dl.AddLine(center + dir * (radius - 70f), tip, tcol, 2.5f);
                        dl.AddTriangleFilled(tip, baseCenter + perp * 9f, baseCenter - perp * 9f, tcol);
                        var dist = Vector3.Distance(localPos, target.Position);
                        TextCentered(center + dir * (radius + 16f), tcol, $"{target.Name} {dist:0}y");
                    }
                }
            }
        }

        // ---- 隔墙名牌 / 血条 / 读条 / 屏外敌人箭头 ----
        for (var i = 0; i < objects.Length; i++)
        {
            var obj = objects[i];
            if (obj == null)
                continue;
            if (!IsCandidate(obj, local, targetId, cfg.EspOnlyHostile, out var hostile, out var isTarget))
                continue;

            var pos = obj.Position;
            var dist = Vector3.Distance(localPos, pos);
            var name = obj.Name?.ToString() ?? "?";
            var color = hostile ? Rgba(255, 95, 95, 255) : isTarget ? Rgba(255, 220, 60, 255) : Rgba(95, 220, 145, 255);
            var head = new Vector3(pos.X, pos.Y + (obj.ObjectKind == ObjectKind.BattleNpc ? 2.3f : 2.05f), pos.Z);
            var ok = gameGui.WorldToScreen(head, out var sp);
            var inView = ok && sp.X > -80f && sp.X < display.X + 80f && sp.Y > -40f && sp.Y < display.Y + 40f;

            if (inView)
            {
                if (cfg.EspNames)
                {
                    var text = $"{name}  {dist:0}y";
                    var sz = ImGui.CalcTextSize(text);
                    var tp = new Vector2(sp.X - sz.X * 0.5f, sp.Y - 18f);
                    dl.AddRectFilled(new Vector2(tp.X - 4f, tp.Y - 2f), new Vector2(tp.X + sz.X + 4f, tp.Y + sz.Y + 2f),
                        Rgba(0, 0, 0, 120), 3f);
                    dl.AddText(tp + new Vector2(1, 1), Rgba(0, 0, 0, 230), text);
                    dl.AddText(tp, color, text);

                    if (obj is ICharacter ch && ch.MaxHp > 0)
                    {
                        const float w = 130f, h = 5f;
                        var bmin = new Vector2(sp.X - w * 0.5f, tp.Y + sz.Y + 4f);
                        var bmax = new Vector2(sp.X + w * 0.5f, bmin.Y + h);
                        dl.AddRectFilled(bmin, bmax, Rgba(0, 0, 0, 190));
                        var ratio = Math.Clamp((float)ch.CurrentHp / ch.MaxHp, 0f, 1f);
                        dl.AddRectFilled(bmin, new Vector2(bmin.X + w * ratio, bmax.Y),
                            hostile ? Rgba(235, 70, 70, 235) : Rgba(80, 200, 130, 235));
                        dl.AddRect(bmin, bmax, Rgba(255, 255, 255, 70));
                    }
                }

                if (cfg.EspCastBars && obj is IBattleChara caster && caster.IsCasting && caster.TotalCastTime > 0f)
                {
                    var remaining = MathF.Max(0f, caster.TotalCastTime - caster.CurrentCastTime);
                    var ctext = $"{ActionName(caster.CastActionId)}  {remaining:0.0}s";
                    const float cw = 172f, chh = 16f;
                    var cmin = new Vector2(sp.X - cw * 0.5f, sp.Y - 48f);
                    var cmax = new Vector2(cmin.X + cw, cmin.Y + chh);
                    dl.AddRectFilled(cmin, cmax, Rgba(0, 0, 0, 200), 3f);
                    var ratio = Math.Clamp(caster.CurrentCastTime / caster.TotalCastTime, 0f, 1f);
                    dl.AddRectFilled(new Vector2(cmin.X + 1f, cmin.Y + 1f),
                        new Vector2(cmin.X + 1f + (cw - 2f) * ratio, cmax.Y - 1f), Rgba(240, 150, 40, 235), 2f);
                    dl.AddRect(cmin, cmax, Rgba(255, 255, 255, 170));
                    var csz = ImGui.CalcTextSize(ctext);
                    var ctp = new Vector2(cmin.X + (cw - csz.X) * 0.5f, cmin.Y + (chh - csz.Y) * 0.5f - 1f);
                    dl.AddText(ctp + new Vector2(1, 1), Rgba(0, 0, 0, 240), ctext);
                    dl.AddText(ctp, Rgba(255, 255, 255, 255), ctext);
                }
            }
            else if (cfg.EspOffscreenArrows && IsFinite(sp))
            {
                var center = display * 0.5f;
                var dir = sp - center;
                if (dir.LengthSquared() <= 1f)
                    continue;

                dir = Vector2.Normalize(dir);
                var perp = new Vector2(-dir.Y, dir.X);
                var radius = MathF.Min(display.X, display.Y) * 0.34f;
                var tip = center + dir * radius;
                var baseCenter = center + dir * (radius - 18f);
                dl.AddLine(center + dir * (radius - 70f), tip, color, 2.5f);
                dl.AddTriangleFilled(tip, baseCenter + perp * 9f, baseCenter - perp * 9f, color);
                TextCentered(center + dir * (radius + 16f), color, $"{name} {dist:0}y");
            }
        }
    }

    private void DrawRadar(Configuration cfg, IPlayerCharacter local, ulong targetId)
    {
        var size = Math.Clamp(cfg.RadarSize, 120f, 360f);
        ImGui.SetNextWindowPos(new Vector2(cfg.RadarX, cfg.RadarY), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(size, size), ImGuiCond.Always);
        var open = true;
        var expanded = ImGui.Begin("PvP雷达###PvPExRadar", ref open,
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings);
        try
        {
            if (!expanded)
                return;

            var wp = ImGui.GetWindowPos();
            cfg.RadarX = wp.X;
            cfg.RadarY = wp.Y;

            var dl = ImGui.GetWindowDrawList();
            var origin = ImGui.GetCursorScreenPos();
            var avail = ImGui.GetContentRegionAvail();
            var side = MathF.Min(avail.X, avail.Y);
            if (side < 60f)
                side = size - 16f;
            var center = origin + new Vector2(avail.X * 0.5f, avail.Y * 0.5f);
            var radiusPx = side * 0.5f - 2f;
            var radiusWorld = Math.Clamp(cfg.RadarRadius, 5f, 200f);
            var scale = radiusPx / radiusWorld;

            dl.AddCircleFilled(center, radiusPx, Rgba(8, 12, 18, 180));
            dl.AddCircle(center, radiusPx, Rgba(120, 200, 255, 230), 56, 1.5f);
            dl.AddCircle(center, radiusPx * 0.5f, Rgba(120, 160, 190, 110), 36, 1f);
            dl.AddLine(center - new Vector2(radiusPx, 0f), center + new Vector2(radiusPx, 0f), Rgba(120, 160, 190, 90), 1f);
            dl.AddLine(center - new Vector2(0f, radiusPx), center + new Vector2(0f, radiusPx), Rgba(120, 160, 190, 90), 1f);

            var localPos = local.Position;
            var rotating = cfg.EspRadarRotate;
            var cameraYaw = rotating ? GetCameraYaw(local.Rotation) : 0f;
            for (var i = 0; i < objects.Length; i++)
            {
                var obj = objects[i];
                if (obj == null)
                    continue;
                if (!IsCandidate(obj, local, targetId, cfg.EspOnlyHostile, out var hostile, out var isTarget))
                    continue;

                var rel = new Vector2(obj.Position.X - localPos.X, obj.Position.Z - localPos.Z);
                if (rel.Length() > radiusWorld)
                    continue;

                var mapped = rotating ? ToScreenRelative(rel, cameraYaw) : rel;
                var pt = center + mapped * scale;
                var col = isTarget ? Rgba(255, 220, 60, 255) : hostile ? Rgba(255, 85, 85, 255) : Rgba(95, 220, 145, 255);
                dl.AddCircleFilled(pt, isTarget ? 4.5f : 3.5f, col);
                if (isTarget)
                    dl.AddCircle(pt, 7.5f, Rgba(255, 220, 60, 230), 16, 1.5f);
            }

            // 玩家朝向：固定模式为世界 X/Z（+Z 向下）；随镜头模式与目标点使用同一旋转换算。
            var rotation = local.Rotation;
            var worldForward = new Vector2(MathF.Sin(rotation), MathF.Cos(rotation));
            var forward = rotating ? ToScreenRelative(worldForward, cameraYaw) : worldForward;
            var sideDir = new Vector2(-forward.Y, forward.X);
            var tip = center + forward * 9f;
            var baseLeft = center - forward * 5f + sideDir * 5f;
            var baseRight = center - forward * 5f - sideDir * 5f;
            dl.AddTriangleFilled(tip, baseLeft, baseRight, Rgba(120, 220, 255, 255));
            dl.AddCircleFilled(center, 2f, Rgba(255, 255, 255, 230));

            if (rotating)
            {
                // 旋转模式下在边缘标出世界北，方便对照地图方位。
                var north = ToScreenRelative(new Vector2(0f, 1f), cameraYaw);
                var np = center + north * (radiusPx - 10f);
                var nsize = ImGui.CalcTextSize("N");
                dl.AddText(np - nsize * 0.5f, Rgba(200, 230, 255, 200), "N");
            }

            dl.AddText(origin + new Vector2(8f, 6f), Rgba(200, 230, 255, 230), $"{radiusWorld:0}y");
        }
        finally
        {
            ImGui.End();
        }
    }
}
