# 不动如山 · KnockbackGuard 2.0.1.0

合并 Unshaken 的四项功能，保留原 KnockbackGuard 标识、配置、/kbguard 命令和旧版 IPC 别名。已有用户沿用总开关、防击退和防吸引选择，新增防强制行走与防小手指默认勾选，热键默认未设置。

## 安装

仅加载这一份。请勿同时启用独立的 Unshaken、ForceMoveGuard 或旧版 KnockbackGuard。使用开发插件时，解压后保留同名 DLL 和 JSON，选择 KnockbackGuard.dll。输入 /kbguard status 查看各项实际状态。使用有账号处罚风险。

## 2.0.1.0 更新

状态栏和 status 命令按实际可用性列出生效、不可用、等待就绪和过场放行的项目。录制热键时关窗会保留原键。所有功能在初始化前统一校验客户端。

## 四项防护分别做什么

| 项目 | 处理位置 | 效果与边界 |
| --- | --- | --- |
| 防击退 | 动作效果 `Receive` 结算前 | 只从给本地玩家的同步效果表副本里移除击退条目，不改原表，保留伤害、状态、营救以及发给他人的效果。 |
| 防吸引（拉人） | 同上 | 移除给本地玩家的吸引 / 拉近条目；与防击退共用一次过滤，但可分别勾选。 |
| 防强制行走 / 行军 | 强制行走入口 | 被拉走的步行类强制位移拦在入口，角色留在原地；自己的键盘 / 手柄移动照常。**过场动画始终放行**，防止剧情摆位异常。 |
| 防小手指 | 本地玩家 `StatusManager.AddStatus` / `SetStatus` | 「小手指」指 **Temporary Misdirection（临时误导）**：头上旋转的小手，带着它按移动键会按手所指方向走。拦截四个玩家变体状态 ID `1422 / 2936 / 3694 / 3909` 的新写入，让手挂不上，移动键就按原本方向工作。 |

小手指的细节：

- 只拦本地玩家；不改移速、朝向、伤害或别人的状态。
- 每次状态写入（包括刷新）都会计数，所以一次小手指可能让计数增加多次。
- **只防新挂上**。插件加载 / 重新开启防护前已经存在的状态要等它自然结束。
- 不处理魅惑（Seduced，ID `991`；例如妖歌海幽灵的魅惑尖啸）、睡眠、眩晕、定身等其它状态，也不处理魅惑类被支配的自动行走。

## 总开关、独立开关与临时放行

- **总开关**持久化；关闭时四项都不生效，并取消手动临时放行与限时暂停。如果在四项全未勾选时打开总开关，会便利地恢复为四项全开；平时打开 / 关闭总开关不会改四项的勾选。
- 四项开关同样持久化，可只留自己想要的部分。总开关关着时，单独改分项不会自动打开总开关。
- **临时放行**不写配置，不影响常驻勾选：
  - 窗口里的「暂停 10 秒」：10 秒后自动恢复。
  - `/kbguard pause`（默认 10 秒）或 `/kbguard pause 30`（1–300 秒）：限时暂停。
  - 热键按一下**手动放行并一直保持**，再按一下恢复；窗口的「立即恢复」和 `/kbguard resume` 也能恢复。手动放行不限时，别忘恢复。
- **PvP 区域自动停用全部四项**，离开后若未暂停则自动恢复；未登录时四项也不生效。
- 四项里的任一 Hook 初始化失败只会停用对应部分并显示原因，其它部分继续工作。四项共用版本校验。仅支持国服 `2026.11.25.0000.0000`、程序大小 51,916,032 字节。读取失败或不匹配时全部停用，不安装任何 Hook。

## 命令

主命令 `/kbguard`，兼容别名 `/unshaken`、`/fmg`（它们现在指向同一套四项功能，不再各自对应单个旧插件）。

| 命令 | 作用 |
| --- | --- |
| `/kbguard` | 打开控制窗口 |
| `/kbguard on` / `off` / `toggle` | 打开 / 关闭 / 切换持久化总开关；`off` 会取消临时放行 |
| `/kbguard status` | 聊天栏显示当前状态和四项本次拦截计数 |
| `/kbguard pause [秒数]` | 限时暂停四项，默认 10 秒，允许 1–300 |
| `/kbguard resume` | 立即恢复四项（清掉限时或手动放行） |

窗口里还能单独录制一个**临时放行热键**（Esc 或关闭窗口取消录制并保留原热键，鼠标键不可选）。热键只在总开关打开时切换「手动放行 / 恢复」，不改常驻开关。暂停状态不影响框架继续读取输入来检测热键。

## 给自动深读等插件用的 IPC

所有接口都在同一游戏进程内通过 Dalamud `GetIpcProvider` 暴露。布尔 Getter 用 `GetIpcProvider<bool>("名字").InvokeFunc()` 读取；Setter 用 `GetIpcProvider<bool, object>("名字").InvokeAction(值)` 调用。

| IPC 名称 | 类型 | 说明 |
| --- | --- | --- |
| `Unshaken.IsEnabled` | 读 bool | 持久化总开关当前值 |
| `Unshaken.IsPaused` / `Unshaken.IsTemporarilySuspended` | 读 bool | 当前是否处于手动或限时放行 |
| `Unshaken.SetEnabled` | 写 bool | **修改并保存总开关**；`false` 同时取消临时放行 |
| `Unshaken.SetTemporarilySuspended` | 写 bool | 不改配置的临时放行：`true` 手动放行直到 `false`，适合过场 / 必须吃位移的机制 |
| `Unshaken.Is{Knockback,DrawIn,ForcedMovement,Misdirection}Enabled` | 读 bool | 对应分项是否勾选（不表示此刻已通过总门控） |
| `Unshaken.Set{Knockback,DrawIn,ForcedMovement,Misdirection}Enabled` | 写 bool | 修改并保存对应分项，不改变总开关 / 暂停 |
| `Unshaken.Is{Knockback,DrawIn,ForcedMovement,Misdirection}Blocking` | 读 bool | 此刻是否真正在过滤该项（综合考虑 Hook 可用性、总开关、分项、登录、PvP、暂停；强制行走在过场时返回 false） |
| `Unshaken.IsActionEffectsAvailable` / `IsForcedMovementAvailable` / `IsMisdirectionAvailable` | 读 bool | 对应实现是否已安装可用 |

自动化建议用 `SetTemporarilySuspended(true)` → 做必须吃位移的机制 → `SetTemporarilySuspended(false)`，不要用 `SetEnabled(false)`，否则会改掉用户的持久化设置。过场动画无需放行强制行走，已自动处理。

原 `ForceMoveGuard` 0.x 的 IPC 名保留为兼容别名：

- `ForceMoveGuard.IsBlocking` → 强制行走此刻是否在拦截
- `ForceMoveGuard.IsEnabled` → 统一总开关
- `ForceMoveGuard.IsTemporarilySuspended` → `Unshaken.IsPaused`
- `ForceMoveGuard.SetEnabled` → `Unshaken.SetEnabled`
- `ForceMoveGuard.SetTemporarilySuspended` → `Unshaken.SetTemporarilySuspended`（控制全部四项的临时放行）
- `ForceMoveGuard.IsMisdirectionBlocking` / `IsMisdirectionAvailable` / `IsMisdirectionEnabled` / `SetMisdirectionEnabled` → 对应小手指接口

## 构建与验证

使用 .NET 10 SDK 和国服卫月 API 15 开发库。在仓库根目录运行 PowerShell 脚本 `.\KnockbackGuard\build.ps1` 编译、测试并生成 `dist\KnockbackGuard.zip`。可设置 DalamudLibPath 指定开发库路径。

### 已验证范围与限制

- **已通过**：Release 编译、5,075 项离线检查，以及独立的热键录制取消和版本不匹配检查。
- **需要实机确认**：本次统一版本尚未在新进程中实际加载；Hook 能否安装、各机制下的计数和行为以游戏内日志 / 面板为准。四项底层实现沿用此前版本的代码路径，但「合并后一起启用」及 UI 仍需实机验收。
- 所有处理只在本机内存进行：不读、不改、不伪造网络包，不替玩家发送移动或技能输入。它改变的是客户端收到游戏效果后的表现，可能让必须利用强制位移或小手指的机制无法正常处理（先临时放行），也可能造成角色停在伤害里。
- 使用任何过滤 / Hook 插件都存在账号处罚风险，请自行评估。
