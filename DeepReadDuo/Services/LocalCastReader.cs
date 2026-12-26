using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 只读遍历本帧游戏对象表的活跃读条。按投影只保留匿名技能计数，不保存或输出施法者 ID、目标、坐标。
/// 任何遍历或属性异常都整个本帧作废，不返回部分计数，也不沿用上一帧。
/// </summary>
internal static class LocalCastReader
{
    public static DaryaCastObservation ScanDarya(IObjectTable? objects)
    {
        if (objects == null) return DaryaCastObservation.Unavailable("游戏对象表不可用");
        try
        {
            var samples = new List<LiveCastSample>();
            foreach (var obj in objects)
            {
                if (obj is not IBattleChara battle) continue;
                if (!battle.IsCasting) continue;
                samples.Add(new LiveCastSample(battle.GameObjectId, battle.CastActionId, true));
            }
            return DaryaCastProjector.Classify(samples);
        }
        catch (Exception ex)
        {
            // 只保留异常类型名；不记录原始对象、技能目标或可能含敏感值的异常消息。
            return DaryaCastObservation.Failed("读取活跃读条失败：" + ex.GetType().Name);
        }
    }

    /// <summary>仅投影剑士 B3 辅助读条 46662/46663 的不同施法者计数；不读目标、位置、剩余时间或命中。</summary>
    public static SwordNearFarCastObservation ScanSwordNearFar(IObjectTable? objects)
    {
        if (objects == null) return SwordNearFarCastObservation.Unavailable("游戏对象表不可用");
        try
        {
            var samples = new List<LiveCastSample>();
            foreach (var obj in objects)
            {
                if (obj is not IBattleChara battle) continue;
                if (!battle.IsCasting) continue;
                samples.Add(new LiveCastSample(battle.GameObjectId, battle.CastActionId, true));
            }
            return SwordNearFarCastProjector.Classify(samples);
        }
        catch (Exception ex)
        {
            return SwordNearFarCastObservation.Failed("读取活跃读条失败：" + ex.GetType().Name);
        }
    }
}
