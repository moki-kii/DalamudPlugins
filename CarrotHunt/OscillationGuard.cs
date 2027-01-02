using System.Numerics;

namespace CarrotHunt;

// Independent stop condition using only observed player positions.
internal sealed class OscillationGuard
{
    private long start, last;
    private Vector3 origin;
    private float previous, low, high;
    private int direction, changes;
    private bool active;

    public void Reset() => active = false;

    public string? Check(long now, Vector3 position)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
            return "角色坐标无效";
        var dx = position.X - origin.X;
        var dz = position.Z - origin.Z;
        if (!active || now < last || now - last > 500 || dx * dx + dz * dz > 0.25f ||
            now - start > 2500)
        {
            active = true;
            start = last = now;
            origin = position;
            previous = low = high = position.Y;
            direction = changes = 0;
            return null;
        }
        last = now;
        low = Math.Min(low, position.Y);
        high = Math.Max(high, position.Y);
        var dy = position.Y - previous;
        if (Math.Abs(dy) >= 0.02f)
        {
            var sign = Math.Sign(dy);
            if (direction != 0 && sign != direction) changes++;
            direction = sign;
            previous = position.Y;
        }
        if (now - start >= 1500 && changes >= 12 && high - low >= 0.1f)
            return $"检测到原地高度震荡，{now - start} 毫秒内反转 {changes} 次，高度跨度 {high - low:F2} 米";
        return null;
    }
}
