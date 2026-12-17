using Dalamud.Configuration;
using WeiyueSearch.Core;

namespace WeiyueSearch;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public HotkeyConfig Hotkey { get; set; } = HotkeyLogic.Default;

    /// <summary>用户拖动分栏后保存的右侧「价格与百科」宽度；0 表示使用默认宽度。</summary>
    public float PricePanelWidth { get; set; }
}
