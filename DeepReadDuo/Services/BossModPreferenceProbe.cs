using System.Reflection;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 只读取 AppDomain 中已经加载的 BossMod 程序集元数据，用来核对本地偏好适配前置条件。
/// 不调用 Assembly.Load、不创建实例、不调用任何 BossMod 方法、不写字段、不注册 Harmony。
/// </summary>
public sealed class BossModPreferenceProbe
{
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags NonPublicDeclaredInstance = NonPublicInstance | BindingFlags.DeclaredOnly;

    public BossModPreferenceAssessment Inspect()
    {
        var copies = 0;
        try
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => string.Equals(a.GetName().Name, BossModPreferencePreflight.ExpectedAssemblyName, StringComparison.Ordinal))
                .ToArray();
            copies = loaded.Length;
            if (copies != 1)
                return BossModPreferencePreflight.Evaluate(new(copies, null, null, null, Array.Empty<string>(), ""));

            var asm = loaded[0];
            var identity = asm.GetName();
            var missing = new List<string>();
            InspectShape(asm, missing);
            return BossModPreferencePreflight.Evaluate(new(
                1,
                identity.Name,
                identity.Version?.ToString(),
                asm.ManifestModule.ModuleVersionId.ToString("D"),
                missing,
                ""));
        }
        catch (Exception ex)
        {
            return BossModPreferencePreflight.Evaluate(new(
                copies,
                null,
                null,
                null,
                Array.Empty<string>(),
                ex.GetType().Name));
        }
    }

    private static void InspectShape(Assembly asm, List<string> missing)
    {
        var hints = asm.GetType("BossMod.AIHints", throwOnError: false);
        var wpos = asm.GetType("BossMod.WPos", throwOnError: false);
        var behaviour = asm.GetType("BossMod.AI.AIBehaviour", throwOnError: false);
        var manager = asm.GetType("BossMod.AI.AIManager", throwOnError: false);

        if (hints == null || !hints.IsPublic || !hints.IsSealed)
            missing.Add("BossMod.AIHints（公共密封类型）");
        if (wpos == null || !wpos.IsPublic || !wpos.IsValueType)
            missing.Add("BossMod.WPos（公共值类型）");

        if (hints != null)
        {
            var goalZones = hints.GetField("GoalZones", PublicInstance);
            var expectedGoalZones = wpos == null || !wpos.IsValueType
                ? null
                : typeof(List<>).MakeGenericType(typeof(Func<,>).MakeGenericType(wpos, typeof(float)));
            if (goalZones == null || !goalZones.IsInitOnly || goalZones.FieldType != expectedGoalZones)
                missing.Add("BossMod.AIHints.GoalZones（公共只读实例字段 List<Func<WPos,float>>）");

            var enabled = hints.GetField("GoalZonesEnabled", PublicInstance);
            if (enabled == null || enabled.IsInitOnly || enabled.FieldType != typeof(bool))
                missing.Add("BossMod.AIHints.GoalZonesEnabled（公共可写实例字段 bool）");

            var copy = hints.GetMethod("CopyPathfindingStateTo", PublicInstance, null, new[] { hints }, null);
            if (copy == null || copy.IsStatic || copy.ReturnType != typeof(void))
                missing.Add("BossMod.AIHints.CopyPathfindingStateTo(AIHints)（公共实例方法，返回 void）");
        }

        if (behaviour == null || behaviour.IsPublic || !behaviour.IsSealed || behaviour.BaseType != typeof(object))
            missing.Add("BossMod.AI.AIBehaviour（非公共 sealed 类）");
        if (behaviour != null && hints != null)
        {
            var buildHints = behaviour.GetField("_buildHints", NonPublicDeclaredInstance);
            if (buildHints == null || !buildHints.IsInitOnly || buildHints.FieldType != hints)
                missing.Add("BossMod.AI.AIBehaviour._buildHints（非公共只读实例字段 AIHints）");

            var start = behaviour.GetMethod("StartPathfind", NonPublicDeclaredInstance);
            var startParameters = start?.GetParameters();
            if (start == null || !start.IsPrivate || start.ReturnType != typeof(void) ||
                startParameters?.Length != 1 || startParameters[0].ParameterType.FullName != "BossMod.Actor")
                missing.Add("BossMod.AI.AIBehaviour.StartPathfind(BossMod.Actor)（私有实例方法，返回 void）");
        }

        if (manager == null || manager.IsPublic || !manager.IsSealed)
            missing.Add("BossMod.AI.AIManager（非公共 sealed 类）");
        if (manager != null)
        {
            var instance = manager.GetField("Instance", BindingFlags.Public | BindingFlags.Static);
            if (instance == null || instance.IsInitOnly || instance.IsLiteral || instance.FieldType != manager)
                missing.Add("BossMod.AI.AIManager.Instance（公共可写静态字段）");
            if (behaviour != null)
            {
                var beh = manager.GetField("Beh", PublicInstance);
                if (beh == null || beh.FieldType != behaviour)
                    missing.Add("BossMod.AI.AIManager.Beh（公共实例字段 AIBehaviour）");
            }
            if (hints != null)
            {
                var heldHints = manager.GetField("_hints", NonPublicDeclaredInstance);
                if (heldHints == null || !heldHints.IsInitOnly || heldHints.FieldType != hints)
                    missing.Add("BossMod.AI.AIManager._hints（非公共只读实例字段 AIHints）");
            }
        }
    }
}
