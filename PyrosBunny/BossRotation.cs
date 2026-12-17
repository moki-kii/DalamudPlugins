using Dalamud.Plugin;

namespace PyrosBunny;

internal sealed class BossRotation(IDalamudPluginInterface pi)
{
    private const string Default="VBM Default";
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string> active=pi.GetIpcSubscriber<string>("BossMod.Presets.GetActive");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string,bool> set=pi.GetIpcSubscriber<string,bool>("BossMod.Presets.SetActive");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> clear=pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> disabled=pi.GetIpcSubscriber<bool>("BossMod.Presets.GetForceDisabled");
    private bool owned;

    public string? Enable()
    {
        try
        {
            if (!active.HasFunction || !set.HasFunction || !clear.HasFunction)
                return "BossMod 预设接口不可用，请检查插件或选择内置输出。";
            if (disabled.HasFunction && disabled.InvokeFunc()) return "BossMod 已禁用输出，请先解除禁用。";
            var current=active.InvokeFunc();
            if (owned && current!=Default) { owned=false; return "BossMod 预设已被切换，南兔循环已停止。"; }
            if (!string.IsNullOrWhiteSpace(current)) return null;
            owned=set.InvokeFunc(Default);
            return owned ? null : "未找到 VBM Default，请在 BossMod 里选好输出预设。";
        }
        catch { return "BossMod 预设接口异常，请检查插件版本。"; }
    }

    public void Release()
    {
        if (!owned) return;
        owned=false;
        try { if (active.InvokeFunc()==Default) clear.InvokeFunc(); }
        catch { /* provider unloaded */ }
    }
}
