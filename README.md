# 国服卫月插件合集

适用环境为 Windows x64、国服 Dalamud API 15。按需安装，各插件可独立更新。

## 订阅安装

在游戏中输入 `/xlsettings`，打开「实验性功能」中的「自定义插件仓库」，粘贴下面的地址，点击加号并保存。

```text
https://raw.githubusercontent.com/moki-kii/DalamudPlugins/main/pluginmaster.json
```

输入 `/xlplugins` 刷新列表，按中文名搜索安装。如果已经加载同名开发版，请先停用，避免重复运行。

## 插件目录

点击插件名查看使用说明和源码。[下载独立 ZIP 与 SHA-256 校验清单](https://github.com/moki-kii/DalamudPlugins/releases)

| 插件 | 入口 | 用途与注意事项 |
| --- | --- | --- |
| [兵武塔工兵助手](ScoutBA/) | `/scoutba` | 查看候选雷点、探景记录和小怪感知范围。用 `/scoutba practice` 在塔外练习。候选点含估算值。 |
| [文理自动融合](AutoLogos/) | `/autologos` | 收藏配方、选择碎晶并重试融合。重试会消耗材料。 |
| [连续鉴定与开箱](AutoInspect/) | `/ainspect` | 在 NPC 列表连续鉴定或开箱，也可按提示处理背包里的箱子和收藏品。用 `/ainspect stop` 停止。 |
| [背包框选助手](BagBatch/) | `/bagbatch` | 批量丢弃或出售物品。确认前逐项核对清单，已执行的操作无法由插件撤回。 |
| [卫月速搜](WeiyueSearch/) | `Alt+I` 或 `/isearchbar` | 中文和拼音查物品，区分当前持有与历史记录，查看各品质数量、市场报价及获取途径。 |
| [铭牌拾影](PlateAlbum/) | `/palbum` | 记录并预览铭牌与肖像，试用样式后手动保存。 |
| [深宫挖宝·内置战斗](https://github.com/moki-kii/DalamudPlugins/tree/codex/deephoard-embedded/DeepHoard) | `/sgwbex` | 基于普通版和 The CombatReborn Team 的 RSR 7.5.8.25，支持内置、外部与关闭接管。内置模式请停用外部 RSR。两版可分别安装，一次只启用一版。 |
| [深宫挖宝](DeepHoard/) | `/sgwb` | 深层迷宫寻宝、全战斗职业停手诊断与 RSR 恢复。基于 transparent-duck 的 NewFolder3（John Smith）。请先停用原版。 |
| [涌火南北兔寻宝](PyrosBunny/) | `/tz` | 自动参战、寻宝开箱、换岛修理与文理；北兔可选遁地寻路，默认关闭。自动移动需要 vnavmesh，`/tz stop` 停止循环。 |
| [新月岛胡萝卜寻宝](CarrotHunt/) | `/carrot` | 新月岛巡查好运胡萝卜并用兔箱，需要 vnavmesh。可选地下潜行（实验性原生位置写入，有账号及卡地形风险），最高 24 m/s；支持北区候选筛选、浮岛投影避让、玩家白名单、用后绑定开箱与亚返回自动确认。会消耗背包中的胡萝卜。 |
| [幻化图鉴](GlamAtlas/) | `/glamatlas` | 在游戏里逛幻化站、收藏与试穿搭配、管理投影模板；试穿不消耗染剂，模板填入后需手动保存。 |
| [PvP 实验室](PvPEx/) | `/pvpex` | 仅在 PVP 区域生效的实验性客户端工具，包含防击退、防吸引、只读透视、传送等；默认只开启少数功能，部分实测无效，使用有封号风险。 |
| [AutoErrand](AutoErrand/) | `/autoerrand` | 自动收派雇员。军票交付记住上次的类别、HQ 和兑换设置，每轮确认一次后连续交付。 |
| [SpeedUp](SpeedUp/) | `/speedup` | 按热键调整移动速度，可开启常驻加速。修改游戏行为存在封号风险。 |
| [不动如山（原稳如磐石）](KnockbackGuard/) | `/kbguard` | 防击退、吸引、强制行走和临时误导，支持热键暂停。升级后新增两项默认勾选，请勿与 Unshaken 或 ForceMoveGuard 同时启用。使用有封号风险。 |

第三方插件存在账号风险。离线测试不涵盖游戏内行为，客户端更新后请先确认兼容性。反馈问题时请附插件版本、卫月版本和复现步骤，隐去角色名、账号及本机路径。


## 自动更新

订阅安装后可在 `/xlplugins` 检查更新。用开发路径加载的用户请先停用本地 DLL，再从订阅安装。GitHub 缓存可能使新版本稍后才显示。

## 开发与发布

普通版从 `main` 发布。内置战斗版只从 `codex/deephoard-embedded` 的 `DeepHoard/` 构建，推送该分支即可触发更新。两个分支共用串行发布工作流，由主分支管理订阅。内置版的上次发布提交记录在 `.github/embedded-source.txt`，版本号以各自的订阅条目为基准。内置版首次本地构建前请获取远程分支并安装 Python 3。

发布范围由 `catalog.ps1` 指定。新插件首次发布沿用项目声明的版本，移出列表的插件会在下次发包时退出订阅。

1. 开发前运行 `git pull --ff-only` 同步机器人提交的版本。修改后推送到 `main` 或合并 PR。
2. [GitHub Actions](https://github.com/moki-kii/DalamudPlugins/actions/workflows/release.yml) 对比上次发布以来的插件源码、项目文件、resx 和同名 JSON。只改文档、测试或换行符不会发布。
3. 默认补丁号加一，例如 `1.3.1.0 → 1.3.2.0`。也可以在项目文件或同名 JSON 中指定更高的四段版本号。请勿手改发布基准 `pluginmaster.json`。
4. 仅构建、测试并打包有变化的插件。所有新包上传并通过 SHA-256 核验后再更新订阅，其他插件沿用旧链接。请保留历史 Release。失败后可在 Actions 手动运行，取消勾选 preview 重试。勾选 preview 只试跑构建和测试。

本地构建需要 PowerShell 7、.NET 10 SDK 和国服卫月开发库。默认读取 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev`，可设置 `DalamudLibPath`。运行 `./package.ps1 -Plugin ScoutBA` 仅测试和打包到 `dist/releases/v0.0/`。CI 固定使用国服 API 15 依赖，升级时同步检查工作流中的依赖提交和清单 API 等级。
