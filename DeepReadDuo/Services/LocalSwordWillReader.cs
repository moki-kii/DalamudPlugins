using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 主线程只读遍历本帧对象表，只取剑源/转折点的线容器。返回原始临时身份仅用于本帧关系投影；
/// 调用方不得把身份、指针或坐标写入日志或面板。失败时整帧作废，不返回部分链。
/// </summary>
internal static class LocalSwordWillReader
{
    public static SwordWillObservation Scan(IObjectTable? objects)
    {
        if (objects == null) return SwordWillObservation.Unavailable("游戏对象表不可用");
        try
        {
            var actors = new List<SwordWillActorObservation>();
            foreach (var obj in objects)
            {
                if (obj is not ICharacter character) continue;
                var baseId = character.BaseId;
                if (baseId is not (SwordWillPolicy.SourceBaseId or SwordWillPolicy.PivotBaseId)) continue;
                var id = character.GameObjectId;
                actors.Add(new SwordWillActorObservation(id, baseId, !character.IsDead,
                    LocalTetherReader.Read(character, id)));
            }
            return SwordWillObservation.Ok(actors);
        }
        catch (Exception ex)
        {
            return SwordWillObservation.Failed("扫描剑源/转折点线容器失败：" + ex.GetType().Name);
        }
    }
}
