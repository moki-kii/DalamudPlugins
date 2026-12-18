# NewFolder3 简体战斗诊断版

本项目基于 [transparent-duck/NewFolder3 v0.7.55.27](https://github.com/transparent-duck/NewFolder3/tree/v0.7.55.27) 的公开源码修改。上游插件清单署名 **John Smith**。**moki-kii** 维护本仓库的非官方简体测试版，首次整理于 2026-12-18。原项目说明见 [UPSTREAM.md](UPSTREAM.md)，本目录沿用 [GNU GPL v3](LICENSE)。

本版用于排查深层迷宫单人战斗中只剩普攻、持续不放技能的情况。沿用上游内部标识和命令 `/newfolder3`，请勿同时启用两个版本。此目录独立构建，暂未加入合集订阅。第三方插件有账号风险。自动恢复可能误判，请先在场测试。

## 改动模块

| 模块 | 本版改动 |
| --- | --- |
| [界面](FsdWindow.cs) 与 [详细地图提示](MapNotice.cs) | 主窗口、FSD 设置、楼层状态及部分日志改为简体中文。移除详细地图悬停图片和嵌入资源，保留文字说明。沿用上游公开构建的离线配置，不提供在线详细地图。 |
| [战斗观测](shared/DeepDungeon.Fsd/Gameplay/Encounter/EncounterMechanicHost.Events.cs) 与 [技能请求](shared/DeepDungeon.Fsd/Gameplay/Encounter/MechanicActionGate.cs) | 复用原有事件，分别记录最近一次普通技能请求、客户端接受结果、机制拦截和本人直接伤害技能。普攻、自身增益和宠物伤害不重置计时。 |
| [FSD 状态读取](shared/DeepDungeon.Fsd/Dalamud/FsdApplication.cs) | 汇总目标、机制停手提示与技能观测状态，供诊断模块读取。保留原有 Boss 机制限制。 |
| [战斗诊断](CombatWatch.cs) 与 [恢复策略](WatchPolicy.cs) | 新增本地滚动日志、同目标停手计时、重新选敌及 RSR 模式恢复。通过 [插件入口](Plugin.cs) 接入更新循环，开关保存在 [配置](Configuration.cs) 中。 |
| [Y 轴偏移](YAxisAdjustController.cs) | 自动偏移已开启时，Boss 层即使楼层状态未更新，也会将偏离零的设置校正为零。手动模式只记录异常。 |
| [离线测试](WatchTests/Program.cs) 与 [打包](build.ps1) | 增加 10 项策略测试、固定版本依赖校验和独立打包脚本。 |

原有寻路、Palantir 点位读取、职业输出循环与 Boss 机制设计不作为本版原创功能。未集成上游私有构建模块。

## 构建与使用

准备 Windows x64、PowerShell 7、.NET 10 SDK 和国服卫月 API 15 开发库。默认从本机 XIVLauncherCN 读取开发库。在仓库根目录运行

```powershell
./NewFolder3/build.ps1
```

脚本从 [上游发布页](https://github.com/transparent-duck/NewFolder3/releases/tag/v0.7.55.27) 下载原版 ZIP，校验固定 SHA-256 后提取依赖。已有原版包时可运行 `./NewFolder3/build.ps1 -UpstreamZip 'D:\Downloads\NewFolder3.zip'`。本地生成的包位于 `NewFolder3/artifacts/NewFolder3-CN-CombatWatch-v1.zip`。

1. 备份配置、停用原版。完整解压至独立目录，在卫月开发插件中添加解压后的 `NewFolder3.dll`。
2. 启用 [RotationSolverReborn](https://github.com/FFXIV-CombatReborn/RotationSolverReborn)，选择 Manual 模式。FSD 选怪，RSR 对选中目标使用技能。保持原有导航和点位插件可用。
3. 在「战斗诊断」页检查两个默认开启的选项。也可关闭自动恢复，只收集记录。观察正常打出攻击技能后计时是否归零。

## 自动恢复与日志

仅监测单人 FSD。自动恢复限机工士、召唤师，且要求 RSR 已开启。同一有效目标连续 10 秒没有观测到直接伤害技能时记录异常，15 秒重新选中原目标，25 秒尝试通过 IPC 发送 Off 和 Manual。恢复后保持 Manual。60 秒仍异常时记录警告。连续停手期间最多重启一次，两次重启至少相隔 90 秒。

换层、死亡、无目标、超出距离或机制要求停手时中断计时，读条期间延后恢复。免疫、仅宠物输出或长时间走位仍可能触发误判。离线测试只覆盖计时与恢复决策，尚未在游戏内验证 RSR 联动。

日志位于 `%APPDATA%\XIVLauncherCN\pluginConfigs\NewFolder3\CombatWatch.jsonl`，约 4 MiB 时轮换为同名 `.old`。新增诊断模块仅写本地。排查时对照时间、职业、楼层、技能请求和实际伤害。Restart 代表尝试重启，OutputSeen 代表重新检测到伤害技能。分享前请检查隐私信息。

## 参考项目与依赖

- [RotationSolverReborn 7.5.8.22](https://github.com/FFXIV-CombatReborn/RotationSolverReborn/tree/7.5.8.22) 与 [7.5.8.25](https://github.com/FFXIV-CombatReborn/RotationSolverReborn/tree/7.5.8.25) 用于核对 Manual 模式和 IPC 行为。用户自行安装 RSR。
- 上游机制库注明部分几何和时间轴源自 BossModReborn，另含 Clipper2。详见 [来源说明](shared/DeepDungeon.Fsd/MechanicRuntime/PROVENANCE.md)、[BSD 许可](shared/DeepDungeon.Fsd/MechanicRuntime/LICENSE.BossModReborn) 和 [Native 许可](shared/DeepDungeon.Fsd/Native/LICENSE)。
- 主程序、Core、Runtime、Dalamud 和 Gameplay 从源码构建。OmenTools、PreEcho、FFXIVClientStructs.Expansion、GuerrillaNtp、TinyPinyin 取自原版发布包。本仓库不托管这五个 DLL。[OmenTools](https://github.com/AtmoOmen/OmenTools) 对应提交 `6b8f1244bee6a8eca741b8c27e1cfc229ceef66c` 未能取得，无法确认完整的第三方依赖源码。再次分发前请核实相应许可和源码要求。
