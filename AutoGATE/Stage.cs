// Geometry and timing from Saucy SliceIsRightModule, see Saucy-LICENCE.txt.
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using System.Numerics;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private readonly Dictionary<ulong, long> firstSeen = new();
    private readonly HashSet<ulong> present = new();

    private void DrawStage()
    {
        if (!session.Running || !cfg.Overlay || Client.TerritoryType != 144 || playing is not (Gate.Wind or Gate.Slice))
        {
            firstSeen.Clear();
            return;
        }
        if (Loading() || Objects.LocalPlayer is not { } me || now - lastPlaying > 4)
        {
            if (now - lastPlaying > 4) firstSeen.Clear();
            return;
        }
        var draw = ImGui.GetBackgroundDrawList();
        if (playing == Gate.Wind)
        {
            if (Gui.WorldToScreen(WindPoint, out var point))
                draw.AddCircleFilled(point, 6, Vector3.Distance(me.Position, WindPoint) <= 0.25f ? 0xff68ee82 : 0xff40abff);
            return;
        }
        present.Clear();
        var ticks = Environment.TickCount64;
        foreach (var obj in Objects)
        {
            if (Vector3.DistanceSquared(me.Position, obj.Position) > 900) continue;
            var type = obj.BaseId;
            if (type is < 2010777 or > 2010779 && obj.ObjectKind == ObjectKind.EventObj)
                type = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address)->GimmickId;
            if (type is < 2010777 or > 2010779) continue;
            var id = obj.GameObjectId;
            present.Add(id);
            if (firstSeen.TryAdd(id, ticks)) trace.Event("SLICE", $"竹子 type={type} rotation={obj.Rotation:F2}");
            if (ticks - firstSeen[id] is < 5000 or >= 12000) continue;
            var p = obj.Position;
            if (type == 2010779)
            {
                for (int i = 0; i < 48; i++)
                    Triangle(p, p + Dir(i * MathF.Tau / 48) * 11, p + Dir((i + 1) * MathF.Tau / 48) * 11, 0x703535ff);
            }
            else
            {
                var forward = Dir(obj.Rotation + MathF.PI / 2);
                var side = Dir(obj.Rotation) * 2.5f;
                uint color = type == 2010777 ? 0x70ff9944u : 0x7077ff66u;
                for (int i = type == 2010777 ? 0 : -25; i < 25; i++)
                {
                    var a = p + i * forward;
                    var b = a + forward;
                    Triangle(a - side, a + side, b + side, color);
                    Triangle(a - side, b + side, b - side, color);
                }
            }
        }
        if (present.Count != firstSeen.Count)
            foreach (var id in firstSeen.Keys.Where(id => !present.Contains(id)).ToArray()) firstSeen.Remove(id);

        static Vector3 Dir(float r) => new(MathF.Sin(r), 0, MathF.Cos(r));
        void Triangle(Vector3 a, Vector3 b, Vector3 c, uint color)
        {
            if (Gui.WorldToScreen(a, out var x) && Gui.WorldToScreen(b, out var y) && Gui.WorldToScreen(c, out var z))
                draw.AddTriangleFilled(x, y, z, color);
        }
    }
}
