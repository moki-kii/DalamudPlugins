using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 把 BossMod 的公开配置/移动暂停 IPC 适配成 Core 的 IBossModControlBus。
/// 只订阅 BossMod.AI.PauseMovement 与 BossMod.Configuration 两个公开端点；不反射 BossMod 私有成员。
/// 端点是否可用由 HasFunction 决定；未安装或版本不匹配时调用方只得到 false，不会隐式加载任何插件。
/// </summary>
public sealed class BossModControlIpc : IBossModControlBus
{
    private readonly ICallGateSubscriber<bool, bool> _pauseMovement;
    private readonly ICallGateSubscriber<List<string>, bool, List<string>> _configuration;

    public BossModControlIpc(IDalamudPluginInterface pluginInterface)
    {
        ArgumentNullException.ThrowIfNull(pluginInterface);
        _pauseMovement = pluginInterface.GetIpcSubscriber<bool, bool>("BossMod.AI.PauseMovement");
        _configuration = pluginInterface.GetIpcSubscriber<List<string>, bool, List<string>>("BossMod.Configuration");
    }

    public bool HasPauseMovement => _pauseMovement.HasFunction;
    public bool HasConfiguration => _configuration.HasFunction;

    public bool TryReadFlag(string fieldName, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(fieldName) || !HasConfiguration) return false;
        var response = _configuration.InvokeFunc(new List<string> { "AIConfig", fieldName }, false);
        return response is { Count: 1 } && bool.TryParse(response[0], out value);
    }

    public bool TryWriteFlag(string fieldName, bool value)
    {
        if (string.IsNullOrWhiteSpace(fieldName) || !HasConfiguration) return false;
        var response = _configuration.InvokeFunc(new List<string> { "AIConfig", fieldName, value.ToString() }, false);
        return response is { Count: 0 };
    }

    public bool TrySetMovementPaused(bool paused)
    {
        if (!HasPauseMovement) return false;
        return _pauseMovement.InvokeFunc(paused);
    }
}
