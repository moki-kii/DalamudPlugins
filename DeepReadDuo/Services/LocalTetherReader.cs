using Dalamud.Game.ClientState.Objects.Types;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace DeepReadDuo.Services;

/// <summary>
/// 只读扫描单个角色自己的 Vfx.Tethers 容器。只在主线程框架更新且已确认相关模块时调用。
/// 不解除引用、不调用游戏方法、不保留指针、不写内存；返回值仅含本帧值类型拷贝。
/// </summary>
internal static unsafe class LocalTetherReader
{
    public static TetherScan Read(ICharacter? character, ulong sourceGameObjectId)
    {
        if (character == null || sourceGameObjectId == 0)
            return TetherScan.Unavailable("角色对象或身份不可用");
        var address = character.Address;
        if (address == IntPtr.Zero)
            return TetherScan.Unavailable("角色地址为空");
        try
        {
            var gameCharacter = (Character*)address;
            var tethers = gameCharacter->Vfx.Tethers;
            var values = new List<TetherSample>(tethers.Length);
            for (var i = 0; i < tethers.Length; i++)
            {
                var t = tethers[i];
                // 固定槽位中 Id == 0 表示空槽，不是一条指向未知对象的线。与 ECommons.GetTethers 的判定一致。
                if (t.Id == 0) continue;
                values.Add(new TetherSample(t.Id, t.Progress, sourceGameObjectId, t.TargetId.Id));
            }
            return TetherScan.Ok(values);
        }
        catch (Exception ex)
        {
            return TetherScan.Failed(ex.GetType().Name);
        }
    }
}
