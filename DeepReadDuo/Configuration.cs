using Dalamud.Configuration;
using DeepReadDuo.Core;

namespace DeepReadDuo;

/// <summary>
/// Dalamud 持久化入口。v1 的主机、房间码、自动拉线、强制 BossMod 目的地和“默认开启输出”
/// 都只作为遗留 JSON 字段保留用于丢弃；迁移会强制关闭执行类选项。
/// </summary>
[Serializable]
public sealed class Configuration : DuoConfig, IPluginConfiguration
{
}
