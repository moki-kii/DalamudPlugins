# 深宫挖宝·内置战斗 · DeepHoardEmbedded

本项目基于 [transparent-duck/NewFolder3 v0.7.55.27](https://github.com/transparent-duck/NewFolder3/tree/v0.7.55.27) 的公开源码修改。上游插件清单署名 **John Smith**。**moki-kii** 维护本仓库的非官方简体测试版，首次整理于 2026-12-18。原项目说明见 [UPSTREAM.md](UPSTREAM.md)，本目录沿用 [GNU GPL v3](LICENSE)。

内置战斗分支 `codex/deephoard-embedded`，普通版留在 `main`。两版的清单、命令与配置目录分开，可分别安装。一次只启用一版，使用内置模式时也请停用其他输出插件。原版 NewFolder3 与 FSD 的互斥保护保留。通过[同一订阅库](https://raw.githubusercontent.com/moki-kii/DalamudPlugins/main/pluginmaster.json)独立更新。分支项目文件中的版本为起始版本，实际发布版本以订阅清单为准。

## 单人赶路辅助

在 `/sgwbex` 的「FSD → 通用辅助」下设置。仅在内置战斗模式、单人运行普通楼层时检查。战斗、选敌、机制停手、切层、施法、动作排队、魔土器使用中或需要优先喝回复药时跳过。

- 自动疾跑与速行默认开启。移动中优先冲刺，冷却时由已学会速行的远敏职业补速行。已有加速时不叠加。
- 自动进食默认关闭。先从普通背包中选择食品，普通和 HQ 分开，再勾选自动进食。入场后从楼层准备阶段开始检查，没有进食效果就会在安全时尝试使用。无需移动、选定赶路目标或开启加速。开箱、挖宝和传送交互时等待。任何进食效果存在时都不会覆盖。用完后等待补货，不换食品或品质。客户端受理后须观察到进食效果再等其消失，避免重复消耗。可在面板查看等待原因，卫月日志中搜索 `[Meal]` 查看请求和确认。

## 内置循环

输入 `/sgwbex`，停止 FSD 后在「战斗诊断」中选择模式。默认选择内置 RSR 核心。外部 RSR 模式沿用普通版的 IPC 逻辑。关闭接管时不重启、不补技，也不会替你关闭其他独立运行的输出插件。关闭诊断并不会关闭内置循环。

[核心适配](Embedded/Core.cs) 和 [构建脚本](Embedded/prepare.py) 基于 The CombatReborn Team 的 [RotationSolverReborn 7.5.8.25](https://github.com/FFXIV-CombatReborn/RotationSolverReborn/tree/cb79d9b4a1ea490e27f524ff8af1d69f5ad520b2)。保留职业循环、目标信息、本人技能事件、战斗状态与下一动作计算。替换独立插件入口，停用其单独的命令、窗口注册、配置写入、IPC 提供、自动选敌、独立调度与副本策略。使用默认职业循环和独立内存配置，不导入外部 RSR 的个人设置。程序集仍含部分未注册的界面类型和依赖。

[执行模块](EmbeddedCombat.cs) 仅在单人 FSD 中运行。FSD 本帧允许攻击且当前目标一致时才会计算技能。允许对该敌人或自身施放，通过 FSD 的动作限制和就绪检查。使用 Cleave 和避免引新怪选项，跳过标记为位移或地面放置的技能，药品由 FSD 管理。仍可能存在范围伤害。未复用外部 RSR 的全部特殊执行逻辑，如忍者的专用技能处理。部分职业的手感、开怪和循环完整性有待游戏实测。

日志记录 engine、NextSkill、NextGcd 与 lastDispatchAccepted（最近一次发送是否被接受）。内置模式下重启会清空已选动作、当前循环引用和战斗记录，随后重新计算，不操作外部 RSR。观察到普通版、NewFolder3 或外部 RotationSolver 已加载时暂停内置输出。其他输出插件须自行停用。

## 导入原版配置

停用原版后输入 `/sgwbex`，在「说明」页点击「一键导入原版配置」。插件读取同一启动器的 `pluginConfigs/NewFolder3.json`，兼容使用同名配置的旧简体诊断版。运行 FSD 期间不能导入或恢复。

地宫、楼层、开箱偏好、循环、药剂和 Y 轴设置会立即生效。诊断与恢复选项仅在源文件包含对应字段时迁移。不会复制安装标识、日志、地图数据或 RSR 自身配置，在线详细地图保持关闭。原版文件只读。

导入前的设置保存在 `pluginConfigs/DeepHoardEmbedded/BeforeImport.json`。在同一页点击「恢复导入前配置」即可撤销。每次导入会更新这份备份，只保留最近一次。文件无法读取或未通过校验时保留现有设置。

## 全职业单次补技（测试）

在「战斗诊断」开启记录、自动恢复和全职业补技，默认关闭。单人 FSD 重启 RSR 后仍未恢复公共冷却时，尝试一次本职业基础单体技能。补技后 15 秒仍无后续技能时暂停恢复，直到再次施放或战斗结束。客户端拒绝或未确认时不会连续补按。

## 外部 RSR 模式与职业

在「战斗诊断」中设置恢复模式。两个模式均可在单人 FSD 中触发恢复，要求 [RotationSolverReborn](https://github.com/FFXIV-CombatReborn/RotationSolverReborn) 已开启。公开接口仅提供开关状态，重启时使用下表中的设置。

| RSR 模式 | 重启后使用 Auto | 选敌行为 |
| --- | --- | --- |
| Manual（推荐） | 不勾选，默认 | FSD 选怪，RSR 对当前目标输出 |
| Auto | 勾选 | RSR 可主动切换目标，可能与 FSD 争抢目标 |

检测与恢复覆盖所有战斗职能。坦克和近战按碰撞体边缘距离 3 米判断，远程、治疗和法系按 25 米判断。生产与采集职业不触发恢复。副本准入、特殊挑战的原有职业限制及 RSR 本身的循环支持范围保持不变。

第三方插件有账号风险。自动恢复可能误判，请先在场测试。

## 改动模块

| 模块 | 本版改动 |
| --- | --- |
| [界面](FsdWindow.cs) 与 [详细地图提示](MapNotice.cs) | 主窗口、FSD 设置、楼层状态及部分日志改为简体中文。移除详细地图悬停图片和嵌入资源，保留文字说明。沿用上游公开构建的离线配置，不提供在线详细地图。 |
| [战斗观测](shared/DeepDungeon.Fsd/Gameplay/Encounter/EncounterMechanicHost.Events.cs) 与 [技能请求](shared/DeepDungeon.Fsd/Gameplay/Encounter/MechanicActionGate.cs) | 复用原有事件，分别记录最近一次普通技能请求、客户端接受结果、机制拦截和本人直接伤害技能。普攻、自身增益和宠物伤害不重置计时。 |
| [FSD 状态读取](shared/DeepDungeon.Fsd/Dalamud/FsdApplication.cs) | 汇总目标、机制停手提示与技能观测状态，供诊断模块读取。保留原有 Boss 机制限制。 |
| [战斗诊断](CombatWatch.cs) 与 [恢复策略](WatchPolicy.cs) | 新增本地滚动日志、同目标停手计时、重新选敌及 RSR 模式恢复。通过 [插件入口](Plugin.cs) 接入更新循环，开关保存在 [配置](Configuration.cs) 中。 |
| [Y 轴偏移](YAxisAdjustController.cs) | 自动偏移已开启时，Boss 层即使楼层状态未更新，也会将偏离零的设置校正为零。手动模式只记录异常。 |
| [离线测试](WatchTests/Program.cs) 与 [打包](build.ps1) | 包含战斗策略、配置迁移、攻击许可组合、核心及宿主程序集加载检查、固定版本依赖校验和独立打包脚本。 |

原有寻路、Palantir 点位读取、职业输出循环与 Boss 机制设计不作为本版原创功能。未集成上游私有构建模块。

## 构建与使用

准备 Windows x64、Python 3、PowerShell 7、.NET 10 SDK 和国服卫月 API 15 开发库。默认从本机 XIVLauncherCN 读取开发库。在仓库根目录运行

```powershell
./DeepHoard/build.ps1
```

脚本自动还原 NuGet 依赖。可用 `-RsrSource` 指定原始 RSR 源码 ZIP，或将源码包随附的 `rsr-7.5.8.25.zip` 放在 `DeepHoard/deps/` 下。代码生成在 deps/core 中完成，原始 RSR ZIP 保持只读。随包提供上游 COPYING、COPYING.LESSER。另使用 NightmareXIV 的 [ECommons 3.2.1.28](https://github.com/NightmareXIV/ECommons/tree/ec8f28d86c50eaa06563757687abb90f1e63f919) 与 The CombatReborn Team 的 [RebornMaterial 7.5.8.22](https://github.com/LTS-FFXIV/RebornMaterial/tree/35a90b204c8f729f3813cf9aac7485a2c26d8c4d)。

脚本从 [上游发布页](https://github.com/transparent-duck/NewFolder3/releases/tag/v0.7.55.27) 下载原版 ZIP，校验固定 SHA-256 后提取依赖。已有原版包时可运行 `./DeepHoard/build.ps1 -UpstreamZip 'D:\Downloads\NewFolder3.zip'`。本地生成的包位于 `DeepHoard/artifacts/DeepHoardEmbedded.zip`。

1. 备份配置、停用原版。完整解压至独立目录，在卫月开发插件中添加解压后的 `DeepHoardEmbedded.dll`。
2. 内置模式请停用外部 RSR，保持原有导航和点位插件可用。先在场测试开怪、循环、机制停手和停止 FSD。
3. 在「战斗诊断」页检查两个默认开启的选项。也可关闭自动恢复，只收集记录。观察正常打出攻击技能后计时是否归零。

## 内置版诊断字段

开启「记录战斗诊断」后，CombatWatch.jsonl 中的 trace 记录内置核心的候选技能 candidate、剩余公共冷却 remaining、提前释放窗口 ahead、动作队列 queued、动画锁 animationLock 和最后一次决策距今毫秒数 decisionAgeMs。reason 记录最新判断，counts 汇总两条日志间各决策结果的次数，包含正常等待及客户端接受。lastRejectedSkill、lastRejected 和 lastRejectedStatus 保留区间内最近被挡下的非零候选技能、原因及可用的客户端状态码。空状态码表示未走到该项检查。NextGcd 是预计技能，NextSkill 是通过核心检查后交给宿主的动作。

selfHp、selfMaxHp 为自身血量，hpDelta 为相邻采样的净变化，hp 仍为敌方血量。incomingHits 和 incomingDamage 是本次新增的外部直接伤害事件数和合计值。lastIncomingAction、lastIncomingAmount、lastIncomingFromTarget 对应最后一条新增伤害，targetAttackingSelf 表示采样时目标是否选中自己。侦测到直接伤害或净掉血会提前写入日志。护盾、持续伤害、治疗和事件采样间隔可能导致两类数值不同。没有伤害事件不代表敌人没有尝试攻击。

## 内置 GCD 修正

每次内置决策读取原生公共冷却组 58（下标 57），同一次计算共用一份读数。冷却未激活时剩余时间为零。读取失败或激活时数据无效则回退到原有估算。技能自身冷却、动作队列、动画锁、目标和 FSD 机制限制保持生效。此修正不依赖补技开关，不修改外部 RSR。

trace 中 estimatedGcd 为旧算法估值，nativeGcd 为原生剩余秒数，remaining 为实际采用值，correctedFrames 统计区间内原生已就绪但旧估值超出提前窗口的决策次数。若已开启补技、观察过本场 GCD、当前敌人正在攻击自己，且连续至少 3 秒出现上述矛盾且持续停手，则约 10 秒重新选中、15 秒重置、20 秒起检查一次补技机会。原生冷却恢复或目标变化会中止本次提前恢复。其余情况沿用普通计时。

## 自动恢复与日志

公共冷却组编号 58 对应客户端数组下标 57。启用单次补技后，日志中 gcdObserved 表示本场已观察到公共冷却，gcdElapsed 是采样时当前公共冷却的已过秒数，空值表示采样时没有正在进行的冷却或未开启该监测。

仅监测单人 FSD。以下为外部模式。关闭补技时，自动恢复要求 RSR 已开启。同一有效目标连续 10 秒没有观测到直接伤害技能时记录异常，15 秒重新选中原目标，25 秒尝试通过 IPC 先发送 Off，再按设置发送 Manual 或 Auto。60 秒仍异常时记录警告。连续停手期间最多重启一次，两次重启至少相隔 90 秒。

换层、死亡、无目标、超出距离或机制要求停手时中断计时，读条期间延后恢复。免疫、仅宠物输出或长时间走位仍可能触发误判。离线测试只覆盖计时与恢复决策，尚未在游戏内验证 RSR 联动。

日志位于 `%APPDATA%\XIVLauncherCN\pluginConfigs\DeepHoardEmbedded\CombatWatch.jsonl`，约 4 MiB 时轮换为同名 `.old`。新增诊断模块仅写本地。排查时对照时间、职业、楼层、技能请求和实际伤害。Restart 代表尝试重启，OutputSeen 代表重新检测到伤害技能。分享前请检查隐私信息。

## 参考项目与依赖

- [RotationSolverReborn 7.5.8.22](https://github.com/FFXIV-CombatReborn/RotationSolverReborn/tree/7.5.8.22) 与 [7.5.8.25](https://github.com/FFXIV-CombatReborn/RotationSolverReborn/tree/7.5.8.25) 用于核对 Auto、Manual 模式和 IPC 行为。用户自行安装 RSR。
- 上游机制库注明部分几何和时间轴源自 BossModReborn，另含 Clipper2。详见 [来源说明](shared/DeepDungeon.Fsd/MechanicRuntime/PROVENANCE.md)、[BSD 许可](shared/DeepDungeon.Fsd/MechanicRuntime/LICENSE.BossModReborn) 和 [Native 许可](shared/DeepDungeon.Fsd/Native/LICENSE)。
- 主程序、Core、Runtime、Dalamud 和 Gameplay 从源码构建。OmenTools、PreEcho、FFXIVClientStructs.Expansion、GuerrillaNtp、TinyPinyin 取自原版发布包。构建时按固定校验值从上游提取这五个 DLL，随订阅安装包分发。[OmenTools](https://github.com/AtmoOmen/OmenTools) 对应提交 `6b8f1244bee6a8eca741b8c27e1cfc229ceef66c` 未能取得，无法确认完整的第三方依赖源码。再次分发前请核实相应许可和源码要求。
