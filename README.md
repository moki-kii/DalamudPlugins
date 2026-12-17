# 国服卫月插件合集

适用环境为 Windows x64、国服 Dalamud API 15。按需安装，六个插件可独立更新。

## 订阅安装

在游戏中输入 `/xlsettings`，打开「实验性功能」中的「自定义插件仓库」，粘贴下面的地址，点击加号并保存。

```text
https://raw.githubusercontent.com/moki-kii/DalamudPlugins/main/pluginmaster.json
```

输入 `/xlplugins` 刷新列表，按中文名搜索安装。如果已经加载同名开发版，请先停用，避免重复运行。

## 插件目录

点击插件名查看使用说明和源码。[下载独立 ZIP 与 SHA-256 校验清单](https://github.com/moki-kii/DalamudPlugins/releases/latest)

| 插件 | 入口 | 用途与注意事项 |
| --- | --- | --- |
| [兵武塔工兵助手](ScoutBA/) | `/scoutba` | 查看候选雷点、探景记录和小怪感知范围。用 `/scoutba practice` 在塔外练习。候选点含估算值。 |
| [文理自动融合](AutoLogos/) | `/autologos` | 收藏配方、选择碎晶并重试融合。重试会消耗材料。 |
| [连续鉴定与开箱](AutoInspect/) | `/ainspect` | 在 NPC 列表连续鉴定或开箱。用 `/ainspect stop` 停止。 |
| [背包框选助手](BagBatch/) | `/bagbatch` | 批量丢弃或出售物品。确认前逐项核对清单，已执行的操作无法由插件撤回。 |
| [市场雇员署名](MarketOwner/) | `/mowner` | 测试版。悬停查询可能向游戏服务器发送请求，推断的世界名可能有误。 |
| [稳如磐石](KnockbackGuard/) | `/kbguard` | **首次启用即生效**，过滤击退与吸引，可能干扰副本机制并带来封号风险。 |

第三方插件存在账号风险。离线测试不涵盖游戏内行为，客户端更新后请先确认兼容性。反馈问题时请附插件版本、卫月版本和复现步骤，隐去角色名、账号及本机路径。

## 构建与发布

需要 PowerShell 7、.NET 10 SDK 和国服卫月开发库。默认从 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev` 读取依赖，也可设置 `DalamudLibPath`。单独运行测试可用 `dotnet run --project ScoutBA.Tests -c Release`，AutoLogos 的测试目录为 `Tests`。

1. 修改插件后同步更新对应的 csproj 和 JSON 版本。运行 `./package.ps1 -Tag v2026.12.17`，将示例标签换成新版本号。
2. 脚本依次构建、运行测试并核对程序集版本，输出 `dist/releases/<标签>/` 和根目录的 `pluginmaster.json`。每个 ZIP 根目录只有同名 DLL 和 JSON。
3. 将源码和清单提交到发布分支，用相同标签创建 GitHub Release，上传六个 ZIP 和 SHA256SUMS.txt。确认下载正常后将该提交合入 main，保留旧版附件。

构建脚本不会重载游戏内插件。单独执行 `ScoutBA/publish.ps1` 会更新本机开发插件目录，仅供本地调试。
