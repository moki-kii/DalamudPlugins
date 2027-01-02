using System.Reflection;
using System.Runtime.InteropServices;

namespace CarrotHunt;

// FFXIVClientStructs recently moved the player movement controller into its generated
// Expansion assembly. Public CI feeds do not all ship that assembly yet, so bind to it only
// when the game is running. Field offsets come from the loaded interop metadata itself, not
// from hard-coded game addresses. With the Expansion assembly present this reads/writes the
// same native fields as the previous strongly typed code.
internal static unsafe class DiveControllerAccess
{
    private const string ControllerType = "FFXIVClientStructs.Expansion.FFXIV.Client.Game.Control.PlayerController";
    private const BindingFlags InstanceFields = BindingFlags.Public | BindingFlags.Instance;
    private static readonly object Sync = new();
    private static bool resolved;
    private static MethodInfo? instanceMethod;
    private static int maskOffset = -1;
    private static int verticalVelocityOffset = -1;
    private static int walkOffset = -1;
    private static int inputLockedOffset = -1;
    private static nint controllerAddress;

    internal static string Resolution { get; private set; } = "尚未解析";

    private static void Resolve()
    {
        lock (Sync)
        {
            if (resolved) return;
            resolved = true;
            try
            {
                var type = Type.GetType(ControllerType + ", FFXIVClientStructs.Expansion", false);
                if (type == null)
                {
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        type = assembly.GetType(ControllerType, false);
                        if (type != null) break;
                    }
                }
                if (type == null)
                {
                    Resolution = "未加载 FFXIVClientStructs.Expansion，移动控制器不可用";
                    return;
                }
                instanceMethod = type.GetMethod("Instance", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                maskOffset = OffsetOf(type.GetField("ControlStateBitmask", InstanceFields));
                verticalVelocityOffset = OffsetOf(type.GetField("VerticalVelocity", InstanceFields));
                var walk = type.GetField("MoveControllerWalk", InstanceFields);
                walkOffset = OffsetOf(walk);
                if (walk != null) inputLockedOffset = OffsetOf(walk.FieldType.GetField("IsMovementInputLocked", InstanceFields));
                if (instanceMethod == null || maskOffset < 0 || verticalVelocityOffset < 0 || walkOffset < 0 || inputLockedOffset < 0)
                {
                    instanceMethod = null;
                    Resolution = "移动控制器字段不完整，原生移动不可用";
                    return;
                }
                Resolution = $"反射绑定成功(掩码={maskOffset},垂直速度={verticalVelocityOffset},行走={walkOffset},输入锁={inputLockedOffset})";
            }
            catch (Exception ex)
            {
                instanceMethod = null;
                Resolution = "解析移动控制器失败：" + ex.GetType().Name;
            }
        }
    }

    private static int OffsetOf(FieldInfo? field)
    {
        if (field == null) return -1;
        var attribute = field.GetCustomAttribute<FieldOffsetAttribute>();
        if (attribute != null) return attribute.Value;
        try { return (int)Marshal.OffsetOf(field.DeclaringType!, field.Name); }
        catch { return -1; }
    }

    internal static byte* Controller()
    {
        Resolve();
        var method = instanceMethod;
        if (method == null) return null;
        try
        {
            if (controllerAddress == 0)
            {
                var result = method.Invoke(null, null);
                if (result == null) return null;
                unsafe
                {
                    if (result is Pointer pointer) controllerAddress = (nint)Pointer.Unbox(pointer);
                    else if (result is nint address) controllerAddress = address;
                    else if (result is IntPtr native) controllerAddress = native;
                }
            }
            return controllerAddress == 0 ? null : (byte*)controllerAddress;
        }
        catch
        {
            return null;
        }
    }

    internal static void PrepareForPlace(byte* controller)
    {
        if (controller == null || maskOffset < 0) return;
        var bits = *(uint*)(controller + maskOffset);
        if (((bits >> 8) & 0xFF) == 3) *(uint*)(controller + maskOffset) = (bits & 0xFFFF00FFu) | 0x00000100u;
    }

    internal static void ClearVerticalVelocity(byte* controller)
    {
        if (controller != null && verticalVelocityOffset >= 0) *(float*)(controller + verticalVelocityOffset) = 0f;
    }

    internal static void SetMovementInputLocked(byte* controller, bool locked)
    {
        if (controller != null && walkOffset >= 0 && inputLockedOffset >= 0)
            *(controller + walkOffset + inputLockedOffset) = (byte)(locked ? 1 : 0);
    }
}
