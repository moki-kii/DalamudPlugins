using System.Numerics;
using System.Runtime.InteropServices;

namespace PyrosBunny.Core;

// Port of the Y-axis offset used by the deep-dungeon treasure bot. Only the
// outbound PositionUpdate packets are edited; the game keeps our real position.
internal static class YAxisOffset
{
    public const float DefaultMeters = -7f;
    public const float ChestMeters = -2f;
    public const float MinMeters = -15f;
    public const float MaxMeters = 15f;
    public const float Epsilon = 0.0001f;
    public const int RegularPositionOffset = 40;
    public const int InstancePositionOffset = 44;
    public const int InstanceNewPositionOffset = 56;
    private const float MaxComponent = 100000f;
    private const float MaxPlayerDistanceSquared = 2500f;

    public static float Normalize(float meters) =>
        float.IsFinite(meters) ? Math.Clamp(meters, MinMeters, MaxMeters) : DefaultMeters;

    // Travel normally reports -7 m (configurable), but drops to the real surface
    // while any non-whitelisted player is nearby. Once the chest is engaged the
    // reported position moves only to -2 m so it is reachable on the server;
    // after the chest is confirmed finishing stays true briefly with no pending
    // chest, which turns the hook off (0 m) before the trip home.
    public static YAxisDecision Decide(bool enabled, bool north, bool surveyActive, bool finishing, bool islandActive,
        bool chestPending, bool chestEngaged, bool nearbyDetected, float configured)
    {
        if (!enabled) return new(YAxisOffsetReason.Disabled, 0f);
        if (!north || !surveyActive || islandActive || finishing && !chestPending)
            return new(YAxisOffsetReason.Inactive, 0f);
        if (nearbyDetected) return new(YAxisOffsetReason.NearbyPlayer, 0f);
        return finishing && chestPending && chestEngaged
            ? new(YAxisOffsetReason.AtChest, ChestMeters)
            : new(YAxisOffsetReason.Travel, Normalize(configured));
    }

    public static bool IsPlausible(Vector3 position, Vector3 playerPosition) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z) &&
        MathF.Abs(position.X) < MaxComponent && MathF.Abs(position.Y) < MaxComponent &&
        MathF.Abs(position.Z) < MaxComponent &&
        Vector3.DistanceSquared(position, playerPosition) < MaxPlayerDistanceSquared;

    public static bool TryAdjust(nint packet, bool instance, float delta, Vector3 playerPosition)
    {
        if (packet == 0 || !float.IsFinite(delta) || MathF.Abs(delta) <= Epsilon) return false;
        var shift = Math.Clamp(delta, MinMeters, MaxMeters);
        var offset = instance ? InstancePositionOffset : RegularPositionOffset;
        var position = Marshal.PtrToStructure<Vector3>(packet + offset);
        if (!IsPlausible(position, playerPosition)) return false;
        position.Y += shift;
        Marshal.StructureToPtr(position, packet + offset, false);
        if (instance)
        {
            var updated = Marshal.PtrToStructure<Vector3>(packet + InstanceNewPositionOffset);
            if (IsPlausible(updated, playerPosition))
            {
                updated.Y = position.Y;
                Marshal.StructureToPtr(updated, packet + InstanceNewPositionOffset, false);
            }
        }
        return true;
    }
}

internal enum YAxisOffsetReason { Disabled, Inactive, NearbyPlayer, Travel, AtChest }

internal readonly record struct YAxisDecision(YAxisOffsetReason Reason, float Meters)
{
    public bool Active => (Reason is YAxisOffsetReason.Travel or YAxisOffsetReason.AtChest) &&
                          MathF.Abs(Meters) > YAxisOffset.Epsilon;
}
