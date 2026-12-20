using System.Numerics;

namespace DeepDungeon.Fsd.Core;

public enum StallAction { None, Refresh, Repath, Patrol, Rebuild }

// Bound to one floor. Target churn, path requests and height adjustments
// aren't progress. Never charge time spent loading or without observations.
public sealed class FloorStallWatch
{
    private Vector2 _origin;
    private long _last = -1, _start, _next;
    private StallAction _stage;
    public long Seconds => (_last - _start) / 1000;

    public static bool CanRun(float remaining, bool exiting, bool combat, bool protectedWork) =>
        float.IsFinite(remaining) && remaining > 10 && !exiting && !combat && !protectedWork;

    public StallAction Sample(long now, Vector2 position, bool eligible)
    {
        if (!eligible || _last < 0 || now < _last || now - _last > 2500 ||
            Vector2.DistanceSquared(position, _origin) >= 1f)
        {
            _origin = position;
            _last = eligible ? now : -1;
            _start = now;
            _stage = StallAction.None;
            _next = now + 15000;
            return StallAction.None;
        }
        _last = now;
        if (now < _next) return StallAction.None;
        if (_stage < StallAction.Rebuild) _stage++;
        _next = _stage == StallAction.Rebuild ? now + 60000 : _start + ((int)_stage + 1) * 15000;
        return _stage;
    }
}
