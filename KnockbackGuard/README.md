# 稳如磐石 · KnockbackGuard 1.0

国服卫月 API 15 开发插件，适配客户端 2026.11.25.0000.0000。首次启用时，防击退和防吸引均默认开启，关闭面板后继续生效。两个选项和总开关会保存到卫月配置。

**使用有封号风险。** [国服官方社区公约](https://ff.web.sdo.com/bbs/)禁止使用破坏游戏平衡的第三方插件。此版本只通过了离线测试，未在游戏中验证。

## 加载

1. 使用原目录里的 DLL，或将 ZIP 解压到固定目录。保留同目录下的 `KnockbackGuard.json`。
2. 打开卫月设置 → 实验性 → 开发插件路径，添加 `KnockbackGuard.dll` 并保存。
3. 在插件安装器的开发插件列表找到「稳如磐石」并启用。输入 `/kbguard status` 检查状态。也可以从插件设置按钮打开面板。

## 操作

| 命令 | 功能 |
| --- | --- |
| `/kbguard` | 打开设置，可以单独开关防击退、防吸引 |
| `/kbguard pause 10` | 暂停 10 秒后自动恢复，可指定 1 至 300 秒，省略秒数时为 10 秒 |
| `/kbguard on` | 开启并取消暂停。如果两项都未选中，则同时开启两项 |
| `/kbguard off` | 关闭并记住设置 |
| `/kbguard status` | 查看状态、暂停剩余时间和本次加载的过滤次数 |

遇到需要被推到安全区、被拉到平台等机制时，请在技能结算前暂停。可将 `/kbguard pause 10` 单独放入游戏宏。暂停仅在本次加载期间有效。过滤次数按动作分类统计，不能证明服务器认可了位置。

## 效果范围

- 插件在本机处理动作效果时过滤针对自己、来自可识别非玩家角色的击退与吸引。玩家施放的营救、自身位移、同一动作的伤害和其他状态保留。PvP 区域自动停用。
- 不施放技能，不消耗冷却，不会出现常驻技能图标或服务器增益。没有亲疏自行的减速反击和沉稳咏唱的防打断效果。可对照官方的[亲疏自行说明](https://na.finalfantasyxiv.com/jobguide/warrior/)和[沉稳咏唱说明](https://na.finalfantasyxiv.com/jobguide/whitemage/)。
- 按动作效果类型判断，范围可能和原技能不同。特殊强制位移、场地移动、来源不明的动作和服务器位置校正可能仍然生效。若发生位置异常或机制受阻，请关闭插件。
- 客户端版本或程序大小不匹配、初始化失败时自动停用。游戏更新后需重新检查兼容性。

## 从源码构建

在工作区根目录使用 PowerShell 运行 `./KnockbackGuard/build.ps1`。需要 Windows x64、.NET 10 SDK、国服卫月开发库。可通过环境变量 `DalamudLibPath` 指定库目录。脚本依次编译、运行离线测试、生成 `dist/KnockbackGuard.zip`，与 AutoLogos 独立。

数据结构参见 [FFXIVClientStructs 的 ActionEffectHandler](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Game/Character/ActionEffectHandler.cs)，效果编号和作用方向参考 [BossMod 的 ActionEffectType](https://github.com/awgil/ffxiv_bossmod/blob/master/BossMod/Data/ActionEffect.cs)。
