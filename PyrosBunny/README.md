# 涌火南兔寻宝 · PyrosBunny 0.12.8.7 直接选敌与分散站位测试版

第 2–4 档直接选择南兔事件怪，不再跟随兔子或玩家，也不读取友方的攻击目标来选怪。已同步且到达开打时间后，每次进入无目标状态时随机抽取 15～25 秒的等待时间。持续没有敌怪才向场地中心附近的分散点搜索，距中心水平距离不超过 20 码时就地等待。发现敌怪后立即取消搜索。龙虾阶段清场后原地等结算。

默认沿用原来的随机站位开关。开启后优先选择射程内人少的可走位置，和同层其他玩家相距不足 1.6 码时尝试小幅让位，调整间隔至少 8 秒。无法找到合适位置时优先攻击。各客户端独立选择位置，不能保证完全不重叠。

多个宝箱候选尚未区分时，连续 4 条测量路线不完整，或有失败记录且已无待选测量点时，尝试在附近 5～10 码内换位。每次最多检查 8 个方向，跳过高差过大、绕路过长或终点偏差过大的路线。换位时保留已有测量结果，从实际到达的位置重新规划并避开本次失败的测量点。每轮寻宝最多尝试两次换位，附近没有可用落点时继续尝试剩余测量点。全部路线耗尽或本轮超过 6 分钟时停止。

第 2 档在追击途中按客户端实际读条时间筛选瞬发技能。近战未贴身时尝试可用的远程攻击，学者和黑魔可使用毁坏和崩溃补伤害。天地人期间保持原地。没有可用瞬发时继续移动，到位后恢复正常循环。

位移仅在内置输出追击事件怪时尝试。骑士、战士、暗骑、绝枪、武僧、龙骑、武士、蝰蛇、赤魔和贤者使用锁敌位移。忍者使用缩地。舞者、钐镰客、白魔和绘灵检查朝向与地面后才向前冲。黑魔不再自动位移到队员身边。没有合适位移或技能请求失败时继续寻路。成功后停止旧路线，落地重新选敌。未使用后跳技能。


战斗中保留 80 码事件识别范围，常规站位限制在 75 码内。短距离攻击需要接近圈边时，优先从内侧接近，寻路前检查 78 码警戒线。意外出圈时向圈内返回，重新检查等级同步后继续战斗。等待期间仍可在圈内自由移动。

南兔事件内已标记为 FATE 1407 的单位使用与进圈相同的范围判定，修复第二波陆蟹在圈边被忽略的问题。未标记事件的单位沿用原范围。职业技能射程、敌怪名单和输出循环保持不变。

本版针对第 2 档内置输出。修复蝰蛇和赤魔在敌人数变化时接不上连招、赤魔远距离重复请求剑技、武士双闪误用居合、舞者收尾和武僧兽印计数。拿兔后自卫时，范围技只对已确认攻击自己的目标判定命中。调整团辅、短射程站位、画布与部分能力技优先级。保留忍者和召唤师修复。已做离线回归，仍需游戏内验证。

第 2 档忍者可用 /tz nin 查看最近一次战斗判定。状态码 0 表示客户端允许请求。天地人期间暂停追怪，可在 20 码内换目标继续释放。

第 2 档在南兔范围内等待时，未骑乘且空闲会尝试补召宝石兽。开打时也会检查。手动开龙神后会根据技能变化继续输出。三神按土、火、风的顺序尝试，保留属性技能，召唤不可用时继续尝试其他法术。输入 /tz smn 查看最近一次召唤师战斗的状态、技能编号和状态码。状态码 0 表示客户端当时允许请求，冷却中也会返回非零值。

使用与公开版相同的插件标识和配置。先停用原插件，保留原文件供回退。单独解压后加载本目录的 PyrosBunny.dll，避免同时启用其他使用 /tz 的插件。切换为第 2 档后用 /tz loop 重新启动。

修正公共冷却索引、附加冷却组分类和自身持续伤害识别。修复忍者首印不可用时的基础连击、黑魔群体起手和星灵移位、机工群体高优先级技能、绝枪连段、召唤巴哈姆特及钐镰客资源技能。仅做离线验证。

展开「累计开箱」可查看青铜、白银、黄金箱数和未鉴定的治愈、守势文理碎晶数量。只统计本插件确认的自动开箱，按交互前后的背包净增加量记录碎晶。每箱在本地聊天栏显示结果并保存到当前插件配置。独立版和 DR 分开统计，换岛和重启不会清空，旧版记录无法补算。

在「战斗、开箱与返回设置」中设置「FATE 刷新后几秒开打」，范围 0–120 秒，默认 0。第 2–4 档会先下坐骑和同步，等到设定时间再选怪、接近敌怪和输出。中途加入只等剩余秒数。无法读取开场时间时从检测到事件开始计时。修改从下一轮生效。自行开启的外部输出插件仍可能提前出手。

内置输出、BossMod 和其他输出模式均支持自动疾跑。南兔 FATE 中接近敌怪且剩余移动距离至少 8 码时尝试使用，读条、骑乘或技能不可用时跳过。

## 快速开始

输入 `/tz` 打开面板，选择模式后用 `/tz loop` 启动。停止全部任务用 `/tz stop`。切换模式会停止当前任务并保存新模式，切换后需重新启动。原长指令已停用。

| 命令 | 模式 | 输出方式 |
|---|---|---|
| /tz mode 1 | 纯手动 | 自己用胡萝卜，插件只定位、显示候选和插旗，无需其他插件 |
| /tz mode 2 | vnavmesh，默认 | 内置输出，按命中数和职业资源选技能 |
| /tz mode 3 | vnavmesh + BossMod | 使用已有的输出预设，未选预设时临时启用 VBM Default。只清除本插件启用且未被切换的预设。接口不可用或输出被禁用时停止并提示 |
| /tz mode 4 | vnavmesh + 其他输出插件 | 请在其他插件中开启输出，并设置为攻击当前目标。南兔插件不替其他插件开启或关闭输出 |

第 2–4 档共用进场、等级同步、选怪、寻宝、开箱和返程逻辑。请勿让其他插件同时接管移动或自动切换目标。第 3、4 档的单体、群体、起手和治疗由对应的输出插件决定。

## 战斗、开箱与返回设置

- 返回中心为 X24.4 Y25.9，FATE 的判定范围保持不变。默认启用分散落点。每轮返程前在返回中心周围 7–18 码采样，校验地面和高度，投影后距离中心不超过 20 码。未找到合适地点时使用返回中心。
- 骑乘回到南兔落点且角色空闲时，每次到达只随机选择一次，尝试下坐骑和保持骑乘各有 50% 的概率。等候期间不会反复切换，参战时仍会下坐骑。
- 可在战斗设置中切换「在技能射程内分散站位，避开密集人群」。
- 在「战斗、开箱与返回设置」中可设置换岛阈值（1–180 分钟，默认 15 分钟）。循环确认开箱后，剩余时间大于 0 且严格低于阈值才会自动换岛。触发时跳过原地等候和旧岛返程，离开涌火之地，在黄金港与罗德尼交互，只选择和确认“禁地优雷卡 涌火之地”。重进后先完成下方的文理准备，如有待修装备则先修理再返回南兔。正好等于阈值或时间未知时正常返回。停在其他地图、角色不符、确认框不匹配或等待超时会停止。游戏决定实际分配到的副本实例。
- 换岛中可使用 `/tz stop` 取消后续步骤。已发出的退岛、入岛或排队请求无法撤回。重进前请观察一次游戏内实际操作，首次测试时可先关闭自动换岛。
- 勾选「开箱后按南兔刷新时间安排返程」，按南兔 FATE 开场后 10 分钟估算下一轮。在「提前抵达」填写两个端点，默认提前 30–180 秒。两端均可填 0–600 秒，填反会自动排序。每轮在两端之间随机选一个整数秒数，包含两端。两端相同则固定提前该秒数，点击「恢复默认」可重置范围。插件根据 vnavmesh 路程、去程骑速和下台耗时倒推出发时间。倒计时开始后更改范围从下一轮生效。面板显示本轮目标提前量、预计刷新和出发倒计时。同一轮修理或重算路线时保留原目标。新配置默认开启，旧配置沿用原等候开关。需要修理时先去修理，再从修理工处估算。换岛、丢兔、时间不足、无法估算或等候时进战都会跳过等候。取消勾选可提前出发。卡路、步行和实际刷新偏差会影响到达时间。
- 默认启用自动修理。确认开箱后，若身上任一件可修理装备耐久低于 20%，前往 X16.1 Y23.8 调查队的修理工，花费游戏金币修理当前穿戴的一整套装备。20% 整不触发。修好后再次上坐骑，返回南兔等候。修理交互异常、余额不足或未确认修好时会停止，请查看游戏窗口。不会修理背包或兵装库。

## 职业内置输出优化

本节的职业循环仅针对南部兔子 FATE 的 **70 级技能组**。即使角色原生等级高于 70，决策层也按 70 级封顶，不会请求 71 级及以上的技能、升级版连招或高阶量谱技能；测试也专门检查这一点。内置输出只包含伤害与增伤技能，不包含主动治疗、减伤或复活。

### 龙骑士（已完成）

- 单体连招按当前连击阶段选择 70 级技能：真刺 → 开膛枪补 Power Surge → 苍穹刺补目标 DoT → 龙尾/龙翼大回旋 → 苍天破碎。Power Surge 或 DoT 剩余 8 秒及以内时优先走开膛枪增益分支，否则走 Vorpal Thrust → Full Thrust 的直伤分支；更低等级会自动停在尚未学会的衍生技之前。
- 群体在 70 级只用死天枪（Doom Spike，86）与音速刺（Sonic Thrust，7397）交替；不会请求 72 级的山境酷刑（Coerthan Torment，16477）或更高等级群攻。非群攻场景不会为了填充而打群体连招。
- 爆发技能只包含 70 级可用技能：Lance Charge、Battle Litany、Geirskogul、Jump（不是 High Jump）、Dragonfire Dive，以及 Life of the Dragon 开启且预备状态存在时的 Nastrond；不会重挂仍在持续的增益，也不会在没有 Life of the Dragon 时浪费 Nastrond。
- Life Surge 只留给 70 级可用的强武器技 Full Thrust、Chaos Thrust、Drakesbane，并且不会覆盖已有 Life Surge。
- 插入技时序门控：每个 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒，避免不合适的时机卡掉下一个武器技能。

### 白魔法师（已完成）

- 70 级白魔法师没有 Dia、Glare 或 Afflatus Misery：群体环境外自动维护目标身上的 Aero II（46 级及以上）或 Aero（4–45 级），剩余 4 秒及以内优先续 DoT，再使用 70 级最高可用的 Stone IV（64 级及以上）填充；更低等级按 Stone III / Stone II / Stone 逐级回退。
- 群体在目标 DoT 未到期时只使用 70 级可学的 Holy（139），**不会请求 82 级的 Holy III**，也不会请求 72 级的 Dia、74 级的 Afflatus Misery 或 92 级的 Glare IV / 相关量谱技能。低于 Holy 等级时回到单体填充。
- Assize（56 级）与 Presence of Mind（30 级）在冷却完成后按序插入：每个 GCD 最多两次，第一次至少留 0.8 秒、第二次至少留 1.3 秒；冷却中不会被重复请求。内置层只额外加入这两个进攻/增益技能，不加入治疗 Lily 技能、治疗、减伤、御敌或复活；原有低血量应急自保逻辑保持不变。
- 单体目标时 Assize 仍允许释放（它是自身周围的伤害技能），但不会因为群攻溅射规则而放行 Holy 或任何 70 级以上技能。

### 骑士（已完成）

- 70 级单体连招为 Fast Blade → Riot Blade；26 级起接 Rage of Halone，60 级起改为 Royal Authority。Royal Authority 提供的 Divine Might 会让下一发 Holy Spirit 瞬发并提高威力，满足条件且魔力足够时优先打出，不会在移动中硬读有明显读条的 Holy Spirit。
- Fight or Flight 会给予 Goring Blade Ready；预备存在且已学会（54 级）时优先打出 700 威力的 Goring Blade。它保留连击计时，因此不会因为插入这一刀而丢掉 Riot Blade 后的连招。
- Requiescat（68 级）提供的四层 Requiescat 同样让 Holy Spirit 瞬发并提高威力，只在至少 2000 魔力且仍有层数时逐发消耗。已有 Requiescat 层数或 Divine Might 时不会重开 Requiescat，避免两种瞬发 Holy Spirit 来源互相覆盖。
- 进攻 oGCD 按 Fight or Flight → Requiescat → Circle of Scorn（50 级）→ Spirits Within（60 级）尝试，按行动是否可用与实际冷却检查；每个武器 GCD 最多两次，第一次至少留 0.7 秒、第二次至少留 1.3 秒。
- 70 级骑士没有可造成伤害的范围武器技，因此多目标时仍使用上述最强的单体武器技与范围 oGCD Circle of Scorn，不会请求 76 级 Total Eclipse、80 级 Prominence、Atonement、Confiteor 或任何 71 级以上技能；也不包含治疗、减伤或复活。

### 忍者（已完成）

- 70 级单体连招按连击阶段使用 Spinning Edge → Gust Slash；Gust Slash 后有 Kazematoi 时打 Aeolian Edge 消耗一层，没有层数时打 Armor Crush 补三层，避免在满层时浪费续层或让增益断档。群体只使用 70 级可用的 Death Blossom → Hakke Mujinsatsu，不请求 72 级起的后续技能；低等级按已学技能逐级回退。
- 普通结印按固定顺序分帧发送且不占 GCD：Fuma 为 Ten，Katon 为 Chi→Ten，Raiton 为 Ten→Chi，Suiton 为 Ten→Chi→Jin；结印完成后等 GCD 就绪才发 Ninjutsu。Trick Attack 前约 2.5 秒且自身没有 Shadow Walker 时准备 Suiton，否则单体打 Raiton、群体打 Katon；Katon 只在多目标环境使用，群体环境不会准备 Suiton。
- 生杀予夺生效时不启动天地人。天地人可在单体或群体时使用，按风魔手里剑、雷遁、水遁收尾。
- 水遁后优先检查攻其不备，群怪时也可以对当前目标释放。暂时无法释放时保留普通战技，避免一直等待。
- 只用 70 级以内技能，不请求 71 级后的升级连招、Raiju、Bunshin、Meisui 等；只有伤害和增伤技能，不包含治疗、减伤、复活或手动远程拉怪。

### 战士（已完成）

- 70 级单体按连击打重劈 → 凶残斩 → 暴风碎/暴风眼：Surging Tempest 不存在或剩余不超过 30 秒时用 Storm's Eye 建立/续到最多 60 秒，否则用更高威力的 Storm's Path。不会在增益还很长时重复打 Eye，也不会让增伤断档；更低等级按已学技能回退。
- 怒气达到 50 即消耗：54 级以上单体打原初的解放（Fell Cleave），35–53 级打原初之魂；群体 60 级及以上打地毁人亡（Decimate），45–59 级打钢铁旋风。群体基础连招为超压 → 秘银暴风（40 级起），低等级回到超压。
- 70 级进攻增益与插入技为 Infuriate（50 级起，只在怒气不超过 50、不会溢出时使用）、Inner Release（70 级，仅在 Surging Tempest 已生效时开，爆发期间消耗免费 Fell Cleave/Decimate 而不要求怒气）、Upheaval（64 级）和 Onslaught（62 级）。不包含 Nascent Chaos、Bloodwhetting、Onslaught 的 86 级升级或任何 71 级以上技能。
- 每个武器 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒；是否可用由行动管理器检查，Infuriate/Onslaught 按充能判断。与其他已完成职业一样，防守、减伤、治疗和手动远程拉怪不在内置伤害循环内。

### 武僧（已完成）

- 70 级单体按当前身形选择 Bootshine（Opo-opo）、Twin Snakes（Raptor）和 Demolish（Coeurl）；群体按身形使用 Arm of the Destroyer → Four-point Fury → Rockbreaker，低等级按已学技能逐级回退。70 级尚未学会消耗 Raptor's Fury / Coeurl's Fury 的升级武器技，因此不再像旧逻辑那样因为怒气计数存在就反复打生成技、把计数永久卡住。
- Perfect Balance 期间连续打三次 Dragon Kick，稳定积累三枚 Opo-opo 脉轮后接 Elixir Field（800 威力）；该技能是自身周围的范围攻击，主目标仍吃满额威力，因此单体兔王也允许在近身范围释放，不会把 Perfect Balance 的终结技浪费掉。Masterful Blitz 之后若出现 Formless Fist，单体先用 Twin Snakes 起手，群体用 Rockbreaker 起手；若量谱已经有其他三脉轮组合，则分别用 Flint Strike 或 Celestial Revolution 收尾。
- 进攻 oGCD 顺序为 Riddle of Fire（68 级）→ Brotherhood（70 级）→ Perfect Balance（50 级，已有脉轮或 Perfect Balance 生效时不重开）→ 五气时按场景使用 Forbidden Chakra / Howling Fist / Steel Peak；低等级按已学技能回退。
- 每个武器 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒；爆发冷却中或增益仍在持续时不会重复请求。只使用 70 级以内技能，不请求 Leaping Opo、Rising Raptor、Pouncing Coeurl、Elixir Burst、Riddle of Wind、Enlightenment 或任何 71 级以上技能；不包含治疗、减伤或复活。

### 武士（已完成）

- 70 级单体按连击走 Hakaze → Jinpu/Shifu → Gekko/Kasha，或 Hakaze → Yukikaze 取 Setsu；保持 Fugetsu、Fuka 两个增伤并补齐缺少的雪/月/花，三枚齐后只打居合術（Midare Setsugekka）。群体使用 Fuga → Mangetsu/Oka，两个增伤都照顾到，存两枚即打 Tenka Goken；低等级按已学技能回退。
- 明镜止水（Meikyo Shisui）只在不缺相应居合目标时使用：开启后依次 Gekko → Kasha → Yukikaze 补齐三枚，立刻接 Midare；若已有一到两枚且 Higanbana 已挂但即将到期（剩余 16 秒以内），会暂留明镜止水，先打 Higanbana 再继续循环，避免爆发吃掉续 DoT 所需的笔。开场第一刀仍是 Hakaze，随后才在 GCD 滚动时插入明镜止水。
- 彼岸花（Higanbana）会在没有 DoT 或剩余 16 秒以内时用居合术补上；若已有三枚则先打必暴的 Midare，避免把三枚浪费在两枚的 Higanbana 上。武士的 DoT 段数价值高，因此即使只有一枚也优先补，不会为了攒三枚让 DoT 断档。
- 开怪爆发与资源按顺序插入：明镜止水（50 级）→ 意气冲天 Ikishoten（68 级，只在斗气不超过 50、不会溢出时开）→ 红莲 Guren（70 级）→ 消耗斗气用 Shinten（52 级以上单体）或 Kyuten（62 级以上群体）。Guren 是直线范围技能、同一目标也是 400 威力且只花 25 斗气，所以单体也允许；Shinten 只补刀，不会在群体目标较少时错放 Kyuten。
- 每个武器 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒；是否可用由行动管理器检查。只使用 70 级以内技能，不请求 Senei（72）、Tsubame-gaeshi（74）、Ogi Namikiri 系（76+）、Tendo 系或 71 级以上的升级连招；不包含治疗、减伤、复活或手动远程拉怪。

### 钐镰客 / Reaper（已完成）

- 70 级单体按连击走 Slice → Waxing Slice → Infernal Slice；群体 25 级起用 Spinning Scythe，45 级起接 Nightmare Scythe。Shadow of Death（10 级起）与 Whorl of Death（35 级起，群体）负责 10% 易伤：没有或剩余 12 秒以内会补，并利用延长 30 秒、上限 60 秒的机制。若当前连段仍来得及在易伤结束前打完，会先收掉连段再续，不让刷新打断输出；连段时间不够时立刻补 DoT。
- Soul Reaver 在 70 级最多两层：拥有层数且没有进行中的普通连段时，用 Gibbet 或 Gallows 消耗一层，并优先对应身上的 Enhanced Gibbet / Enhanced Gallows 强化。70 级以下没有这些消耗技，不会乱打，也不会为了等待尚不可用的技能卡住连招。
- 灵魂量谱达到 50 即尝试让化身出手：50 级起单体用 Blood Stalk，55 级起群体用 Grim Swathe；70 级且有强化触发时改用对应威力的 Unveiled Gibbet / Unveiled Gallows。70 级仍有两层 Soul Reaver 时暂缓化身攻击，避免其“已有层数时只补到一层”的覆盖规则浪费一层。
- Soul Slice（60 级起）与 Soul Scythe（65 级起、群体）按公共冷却技能处理，只在没有灵魂或灵魂不超过 50、不会溢出 100 时使用；是否可用按充能判断，不把正在转的下一层充能误判为整组不可用。所有消耗都以实际灵魂值为准。
- 只用 70 级以内技能，不请求 Gluttony（76）、Enshroud / Void / Cross Reaping（80+）、Plentiful Harvest、Arcane Circle、Communio 或 Perfectio 等 71 级以上技能；不加入 Harpe 远程拉怪、Ingress/Egress、Arcane Crest、治疗、团减或复活。每个武器 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒，使用行动管理器的真实可用状态与实际冷却检查。

### 暗黑骑士 / Dark Knight（已完成）

- 70 级单体按连击走 Hard Slash → Syphon Strike → Souleater；62 级起有 50 点暗血时改用 600 威力的 Bloodspiller。群体 6 级起用 Unleash，40 级起接 Stalwart Soul；64 级起有 50 点暗血时改用 Quietus。低于技能学习等级时继续打已学连招，不会提前请求高阶技能。
- 暗血消耗会被 Delirium 的层数代替：68 级起 Delirium（60 秒冷却）同时提供三层免费 Bloodspiller / Quietus 与 Blood Weapon 回蓝，即使暗血不足 50 也会先消耗免费层数；未学 Delirium 时 35 级起改用 Blood Weapon。增益仍在持续或冷却未就绪时不会重开。70 级 Delirium 依然只打原版 Bloodspiller / Quietus，不请求 78 级以上的 Scarlet Delirium / Impalement。
- 30 级起在魔力至少 3000，且出现 Dark Arts 或 Darkside 剩余不超过 30 秒或魔力达到 8000 时消耗魔力：单体 40 级起用 Edge of Darkness，30–39 级与群体用 Flood of Darkness。这样会尽早建立并续上 Darkside，同时在增益仍充足、魔力未接近上限时保留资源，避免过早续增益造成浪费。
- 进攻 oGCD 另包含 52 级起可用的 Salted Earth（90 秒冷却的自中心伤害区域），以及 56 级起的共享 60 秒能力：单体 60 级起用 Carve and Spit，56–59 级或群体用 Abyssal Drain。Salted Earth 与 Abyssal Drain 在单体场景也会对主目标造成完整伤害，因此不会被三目标群攻门槛挡住。
- 每个武器 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒；Delirium、Blood Weapon 与共享能力按行动管理器可用状态判断，Edge/Flood 的短冷却由行动层校验。只用 70 级以内技能，不包含 The Blackest Night、Plunge、Oblation、Shadowbringer、Salt and Darkness 或任何 71 级以上技能，也没有主动减伤、治疗或复活技能。

### 绝枪战士 / Gunbreaker（已完成）

- 70 级单体按连击走 Keen Edge → Brutal Shell → Solid Barrel，Solid Barrel 获得一层弹药；最多只认两格弹药（第三格是 88 级技能）。群体 10 级起用 Demon Slice，40 级起接 Demon Slaughter，Demon Slaughter 同时补充一格弹药，不会为了插入消耗技而打断正在进行的连段。
- Sonic Break 只在 No Mercy 赋予的 Ready to Break 生效且已学会（54 级）时使用，不把它当作普通冷却技能。爆发窗内优先消耗充能的 Gnashing Fang 三连（60 级起为 Gnashing Fang → Savage Claw → Wicked Talon，每次命中后由 Continuation 触发 Jugular Rip / Abdomen Tear / EyeGouge），再用 Burst Strike 消耗剩余弹药。Gnashing Fang 的 7.4 版两层充能按可用层数而非固定冷却判断。
- 每个 weaponskill 之后必须先打掉身上任何 Ready to Rip / Tear / Gouge，否则下一刀会清掉触发；Continuation 在进攻 oGCD 中优先级最高。No Mercy 生效期间不会重复开启，结束后按 60 秒冷却再开；No Mercy 还同时开启 20 秒增伤和 30 秒 Ready to Break。
- 70 级没有可用的范围弹药消耗技：群体仍用 Demon Slice / Demon Slaughter 维持连段和补弹，但在 No Mercy 内或两格弹药即将溢出时，会把满威力的 Gnashing Fang 连招或 Burst Strike 打在主目标上。Fated Circle（72）、Double Down（76）、BlastingZone（80）以及 Ready to Blast 对应的 Hypervelocity（86）都不会被请求；群攻时只额外允许自身周围的 Bow Shock。
- 进攻 oGCD 按 Continuation → No Mercy → Bow Shock（62 级，自带 60 秒冷却的 60 秒持续伤害）→ Danger Zone（18 级，30 秒冷却）尝试，由行动管理器检查真实可用状态；每个武器 GCD 最多两次，第一次至少留 0.7 秒、第二次至少留 1.3 秒。白名单仅含 70 级伤害技能，不包含 Aurora、Camouflage、主动减伤、治疗或复活。

### 学者（已完成）

- 70 级单体维持目标身上的 Bio II（26 级起，状态 189）或更低等级的 Bio，剩余 4 秒内或缺失时优先补 DoT；其余时间按 64 级 Broil II → 54 级 Broil → 38 级 Ruin II → Ruin 选择最高可用填充。群体 46 级起只使用 Art of War，不为了补 DoT 打断群攻；未学会时回到单体循环。
- Aetherflow（45 级）只在没有可用以太超流层数时开启，不会覆盖尚未花掉的层数；有层数时用 Energy Drain 逐层消耗。Chain Stratagem（66 级）只在已学会且行动管理器报告可用时插入，不会因为当前没有 Aetherflow 层数而跳过这次爆发。70 级没有 Ruin IV，不请求需要 Further Ruin 的技能。
- oGCD 只允许 Aetherflow、Energy Drain 与 Chain Stratagem，每个武器 GCD 最多两次，第一次至少留 0.8 秒、第二次至少留 1.3 秒；不包含治疗、复活、减伤或任何 71 级以上技能，也不包含 Ruin III、Ruin IV、Biolysis、Broil III、Broil IV 等更高等级或其他职业的技能。

### 占星术士 / Astrologian（已完成）

- 70 级单体优先维持目标身上的 Combust II（46 级起，状态 843）或较低等级的 Combust（4 级起，状态 838），剩余 4 秒内或缺失时刷新；之后按 64 级 Malefic III → 54 级 Malefic II → Malefic 填充。群体 45 级起只使用 Gravity，不再为单体 DoT 占用群攻 GCD；未学会 Gravity 时仍维持 DoT。
- 沿用 7.0 的 70 级抽牌规则：星极抽牌与灵极抽牌在 70 级都只有 Play I 是伤害牌（星极抽到 Balance、灵极抽到 Spear），Minor Arcana 只在抽到 Lord of Crowns 时使用；Arrow、Spire、Bole、Ewer、Lady 等治疗、护盾或团辅牌不进入输出队列。Draw 冷却完成就抽牌，用 Play I 与 Lord 消耗伤害牌，避免下一轮抽牌覆盖；Divination（50 级）只在可用时开启，不重复覆盖增益。
- Earthly Star（62 级）通过地面目标位置释放到当前敌人脚下，等成长 10 秒进入 Giant Dominance 后再用 Stellar Detonation 引爆满额伤害，不在 Earthly Dominance 阶段提前引爆。地面技能走 ActionManager 的 UseActionLocation，Lord of Crowns 是即时范围伤害，单体也会使用。
- oGCD 白名单仅含 Draw、Play I / 伤害牌、Minor Arcana / Lord of Crowns、Divination、Earthly Star 与 Stellar Detonation；每个 GCD 最多插入两次，第一次至少留 0.8 秒、第二次至少留 1.3 秒。不请求治疗、复活、减伤或 71 级以上技能，也不包含 Malefic IV、Combust III、Gravity II 与 Fall Malefic 等高等级替换。

### 贤者 / Sage（已完成）

- 70 级单体先使用可用的 Phlegma（26 级，两层充能），再用储存的 Addersting 放 Toxikon（66 级）；目标没有 Eukrasian Dosis（状态 2614）或剩余不超过 4 秒时先打 Eukrasia，由游戏把下一发基础 Dosis 替换为 Eukrasian Dosis。其余时间用 Dosis 填充，低等级按解锁情况逐步使用这些技能。
- 群体 46 级起只用 Phlegma（若可用）→ 有 Addersting 时的 Toxikon → Dyskrasia，不在群攻中为单体 DoT 花一个 Eukrasia GCD。70 级没有 Eukrasian Dyskrasia（82 级），因此不会请求它；未学会 Dyskrasia 时回到单体优先级。
- 只请求 70 级以内的伤害技能，不包含 Diagnosis、Prognosis、Kardia 主动治疗、Egeiro 复活、减伤或任何 71 级以上技能。Dosis / Eukrasian Dosis 附带的 Kardia 回血由游戏自身处理，不另加治疗决策；70 级没有需要额外手排的伤害 oGCD，全部由游戏行动管理器校验 GCD 可用性。

### 机工士 / Machinist（已完成）

- 70 级单体按连击走 Split Shot → Slug Shot → Clean Shot（54 / 60 / 64 级依次升级为 Heated 版本），4 级起 Hot Shot 优先于连击，58 级起 Drill 优先于 Hot Shot；群体 18 级起以 Spread Shot 代替基础连击，但仍会先打 Drill / Hot Shot，不会为了填充而浪费高威力单体技能。
- 进入 Overheated 后只打 35 级 Heat Blast（68 级起升级为 Blazing Shot），群体 52 级起改打 Auto Crossbow；1.5 秒高速 GCD 期间最多插入一个进攻 oGCD。状态结束后回到 Drill → Hot Shot → 连击 / Spread Shot 的正常优先级。
- Wildfire（45 级）在可用时先开再进过热窗口；7.x 的 Barrel Stabilizer（66 级）只提供一次免热量 Hypercharge，不再加 50 热量，因此不会覆盖未消耗的 Hypercharged，也不会被当作回热技能。Hypercharge（30 级）仅在未过热、动作可用且有 50 热量或 Hypercharged 时使用。
- Rook Autoturret（40 级）只在电量至少 50 且当前没有炮台时召唤，Rook Overdrive 交给游戏自动处理；Gauss Round（15 级）与 Ricochet（50 级）都可用时交替消耗两层充能，避免一门先溢出。只使用 70 级以内伤害技能，不请求 Air Anchor、Bioblaster、Chainsaw、Double Check、Checkmate、Full Metal Field 等更高等级动作，也不主动使用 Dismantle、Tactician、Flamethrower 或 Reassemble（单体现在由行动层用于 Drill）。
- 普通 2.5 秒 GCD 最多两次进攻 oGCD，第一次至少留 0.7 秒、第二次至少留 1.3 秒；1.5 秒过热 GCD 只允许一次且不双插。新增边界测试覆盖连击、等级门槛、热量 / 电量、炮台、过热高速窗口、全部候选白名单与原生等级高于 70 时的封顶行为。

### 吟游诗人 / Bard（已完成）

- 70 级单体优先维持 Stormbite 与 Caustic Bite；64 级前使用对应的 Windbite / Venomous Bite，低等级按技能解锁逐级回退。56 级起仅在两条持续伤害都已存在、且较短的一条剩余不超过 4 秒时用 Iron Jaws 同时续期；缺少任意一条时会直接补缺失的 DoT，不会把 Iron Jaws 浪费在补 Dot 上。
- 70 级单体填充优先消耗 Refulgent Arrow 触发，否则 Heavy Shot；64 级前用 Straight Shot 触发回退为 Heavy Shot。群体 18 级起改用 Quick Nock，25 级起 Wide Volley 可用时优先 Wide Volley；群体不再逐条补 DoT。只使用 70 级以内伤害技能，不请求 Burst Shot、Shadowbite、Apex Arrow、Radiant Finale 等更高等级动作。
- 无歌曲时按可用情况依次尝试 Wanderer's Minuet → Mage's Ballad → Army's Paeon，有歌期间不覆盖；进攻增益按 Raging Strikes → Battle Voice → Barrage 排布，再消耗 Pitch Perfect、Empyreal Arrow、Sidewinder 与 Bloodletter（45 级起群体用 Rain of Death）。Pitch Perfect 需要 Minuet 生效与 Repertoire，三层立即打，一至两层只在歌曲最后 3 秒内收尾，歌曲结束不再打。
- 目标 DoT 状态同时兼容新旧状态编号（Caustic Bite 1200 / 1321、Stormbite 1201 / 1322，以及低等级 124 / 129）；Pitch Perfect 的自身为中心溅射保留单体判定例外。不主动使用 Troubadour、Nature's Minne、Warden's Paean、Repelling Shot 等辅助或位移技能。新增边界测试覆盖歌曲、三层/收尾 Pitch Perfect、DoT 刷新与缺失补 Dot、群体切换、等级回退、原生等级超过 70 时的封顶、目标状态读取与全部动作白名单。离线检查当前通过 `1,636,557` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

### 舞者 / Dancer（已完成）

- 进入 Standard Step 后按游戏给出的 `NextStep` 依次完成两步再打 Standard Finish；70 级 Technical Step 必须完成四步才允许 Technical Finish。舞蹈期间只推进正确的下一步或收尾，不插入普攻连击，也不为追求伤害提前关闭未完成的舞步；Standard Finish 与 Technical Finish 的自身中心范围伤害均保留群体命中判定。
- 非舞蹈状态先开可用的 Technical Step（70 级），其次 Standard Step（15 级），再消耗触发：单体优先 Silken Flow 的 Fountainfall（40 级）与 Bloodshower 等对应技能，其次 Silken Symmetry 的 ReverseCascade（20 级）/ RisingWindmill（35 级），之后再走 Cascade → Fountain（2 级）或 Windmill → Bladeshower（25 级）连击；低等级按解锁情况逐级回退。
- 群体以 Windmill → Bladeshower 为基础，触发优先 Bloodshower（45 级）再 RisingWindmill（35 级）；15 级前没有 Windmill 时回退单体 Cascade。所有伤害动作只使用 70 级以内技能，不请求 Saber Dance、Flourish、Fan Dance IV、Starfall、Last Dance 等更高等级动作。
- 进攻 oGCD 顺序为 Devilment → Fan Dance III（66 级，需要 Threefold Fan Dance 且不耗羽毛）→ 消耗羽毛的 Fan Dance（30 级；群体且 50 级起改为 Fan Dance II）。70 级时 Devilment 会保留到 Technical Finish 生效后再放；Technical Step 未转好或自身进入爆发窗口后立即使用，70 级前不作此等待。Fan Dance III 的 5 码目标中心溅射保留单体判定例外，Fan Dance II 只在真实群体使用。
- 每个 GCD 最多两个进攻 oGCD，第一次至少剩 0.8 秒、第二次至少剩 1.3 秒；保留行动层原有的应急自保、三目标群攻几何与导航，不加入主动治疗、团减或复活。新增边界测试覆盖标准舞/技巧舞全步数、等级封顶与回退、单体/群体触发、Devilment 时机、羽毛与 Threefold、全部动作白名单、插技窗口和穷举/随机状态。离线检查当前通过 `1,651,153` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

### 黑魔法师 / Black Mage（已完成）

- 70 级单体循环为 Blizzard III → Blizzard IV → Fire III → Fire IV 七连，随后用 Blizzard III 返回冰系；冰阶段先确保三层 Umbral Hearts 与足够魔力，火阶段根据每层心是否仍在决定 Fire IV 的 800 / 1600 魔力门槛。Firestarter 生效时用 Fire III 消耗；Thunderhead 生效且目标雷 DoT 剩余不超过 3 秒时才补 Thunder III（低等级回退 Thunder），不为了额外触发浪费能力技。70 级有 Polyglot 时立即打 Foul，满级封顶后不请求 Despair、Xenoglossy、High Fire/Blizzard 或 Flare Star。
- 70 级群体为 Freeze 建立三层 Umbral Hearts 与魔力 → Transpose → 两次 Flare → Transpose 回冰；等待 Transpose 的冷却时由 Foul、Thunder IV（64 级起；58–63 级用 Thunder II）或继续 Freeze 填充。火系尾段优先使用 Manafont 重置资源与 Flare 计数，再打一轮双 Flare；只有未满足双 Flare 条件时才会转用 Transpose，避免提前切回冰系。40–49 级群体以 Freeze 为主，35–39 级及更低等级按解锁顺序回退到 Blizzard II / Fire II / Blizzard / Fire。
- Ley Lines（52 级）就绪时尝试使用。Ley Lines 以角色脚下为落点、自身已有 Ley Lines 状态时不覆盖。每个 GCD 最多两个进攻 oGCD，考虑 70 级法术吟唱短于 GCD 后，第一次插技窗口放宽到剩余至少 0.4 秒以便实际开出增益，第二次仍需至少 1.25 秒。Foul 的 600 威力对主目标不衰减，因此保留单体判定例外；Flare、Freeze 等其余范围法术仍只在真实三目标以上群体使用。主动位移与功能技能（Triplecast、Between the Lines、Sharpcast 等）不进入伤害循环。
- 纯决策层同时支持低于 70 级的等级回退；无论原生等级多高都按 70 级封顶，绝不请求 71 级以上技能。保留行动层原有的应急自保、三目标群攻几何与导航，不加入主动治疗、团减或复活。新增边界测试覆盖冰冻/星灵切换、七连 Fire IV 与心/魔力边界、双 Flare 与 Manafont 尾段、Thunderhead 与 DoT 窗口、Foul 单体例外、插技窗口、等级回退/原生等级封顶、全部动作白名单及小状态穷举。离线检查当前通过 `1,651,181` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

### 召唤师 / Summoner（已完成）

- 70 级按 Titan → Ifrit → Garuda 的顺序消耗全部宝石兽阶段，再进入 Bahamut；每个阶段用对应元素的直接派生法术，避免在原生等级超过 70 时被游戏自动升级成超过 70 级的技能。70 级 Bahamut 阶段单体打 Astral Impulse、群体打 Astral Flare，随后用 Deathflare 和 Enkindle Bahamut 收尾；Searing Light 在 Bahamut 内且冷却结束时施放。宝石兽阶段和 Bahamut 状态退出后才重新召唤，避免覆盖尚未消耗的 Attunement。
- 非爆发阶段的填充在 54 级起单体用 Ruin III、群体用 Outburst；54 级前按 30 级 Ruin II、1 级 Ruin 逐级回退。目标带有 Further Ruin 且达到 62 级时优先打 Ruin IV；若此时 Bahamut 尚未就绪，则继续等待而不是提前进入下一轮。低等级阶段按 Titan（35 级）→ Ifrit（30 级）→ Garuda（45 级）中已解锁且可用的顺序召唤，对应元素派生法术与填充同样按解锁等级逐级回退。
- Aetherflow 只补到两层，避免浪费充能；可用时先 Energy Drain（52 级起在三目标以上改 Energy Siphon），再消耗剩余层数：群攻用 Painflare（40 级且有三目标以上），单体用 Fester。进一步强化 Ruin 的 Further Ruin 只在 62 级起使用；低等级保持单体 Ruin / Ruin II，不请求 71 级以上任何技能。
- 进攻 oGCD 的插入遵循每 GCD 最多两次：第一次至少剩 0.4 秒、第二次至少剩 1.25 秒，以适应瞬时宝石兽法术后的插技窗口。Searing Light 的施法类型是自身目标的能力技，单独放行；Deathflare 与 Ruin IV 的主目标全额溅射保留单体判定例外，其余群攻依旧要求真实三目标以上。保留行动层原有的应急自保、三目标群攻几何与导航，不加入主动治疗、团减或复活；不做模式 3/4。新增边界测试覆盖各等级派生与封顶、宝石兽顺序和全消耗、Bahamut 入场条件、Aetherflow 管理、全部动作白名单及插技窗口。离线检查当前通过 `1,651,205` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

### 赤魔法师 / Red Mage（已完成）

- 70 级单体以 Jolt II（62 级起，低等级 Jolt）平衡黑白魔元，Dualcast 触发时优先吟唱较长的 Verthunder / Veraero，Verfire / Verstone 触发时替代短吟唱填充；刻意避免长期让一侧魔元高出另一侧 10 点以上，以免低侧获得魔元减半。单体只使用已触发的 Verfire / Verstone；Acceleration 只在没有 Dualcast、也没有尚未消耗的 Acceleration 时开启，避免覆盖或浪费，并用于长吟唱法术保证对应触发。群体三目标以上用 Verthunder II / Veraero II（施放魔元较低的一侧）交替 Impact（66 级起；低等级 Scatter），Dualcast/Acceleration 优先强化 Impact / Scatter。
- 黑白魔元达到各 50 点后（随等级降低按 35/20 及对应连击解锁级别回退）使用附魔近战三段 Riposte → Zwerchhau → Redoublement（群体 Moulinet → Moulinet Deux → Moulinet Trois），随后立刻接 Verflare / Verholy；施放增加较低一侧魔元的终结技（Black ≤ White 用 Verflare，否则用 Verholy；68–69 级只有 Verflare）。70 级不请求 Scorch、Resolution 或任何 71 级以上技能，绝不使用未附魔武器技。没有 Magicked Swordplay 时，付费近战连击只在真实近战范围内起手；Corps-a-corps 用于接近目标，主动把角色后撤的 Displacement 不进入循环。
- 进攻 oGCD 按 Embolden（自身 20 秒魔法增伤）、Manafication、Acceleration、Fleche、ContreSixte、Engagement、Corps-a-corps 的顺序，按解锁等级与就绪状态插入。按 7.4 的 70 级效果，Manafication 不再给魔元，而是提供 3 层 Magicked Swordplay 让下一轮三段附魔近战连击免费并延长至 25 米、持续 30 秒；因此不在近战连击中途、已有 Swordplay 或终结技待打时覆盖它，即使远程起手也可用这三层免费连击。Embolden 作为自身目标能力技单独放行，附魔终结技与 ContreSixte 的主目标全额溅射保留单体例外；其余范围技能只在真实三目标以上使用。
- 纯决策层按低于 70 级的解锁顺序回退，无论原生等级多高都封顶 70 级，绝不请求更高等级技能。保留行动层原有的低血量应急自保、三目标群攻几何与导航，不加入主动治疗、团减或复活，也不使用 Swiftcast、Vercure、Verraise 等非伤害功能技能。新增边界测试覆盖 Dualcast / Acceleration 消耗与触发、魔元平衡与终结技选择、免费/付费近战连击及范围、群体与低等级回退、Manafication 不覆盖连击、全部动作白名单、原生高等级封顶与插技窗口。离线检查当前通过 `1,651,228` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

### 绘灵法师 / Pictomancer（已完成）

- 70 级单体先完成 Landscape、Creature、Weapon 三个 0 威力（纯资源准备）的动机，再用已解锁的 Muse 把对应基础画作兑现：Starry Muse（70 级）开强化与星空场，Living Muse 从 Pom / Winged Muse 两个充能中取用，Striking Muse 接在 Weapon 之后并给予 3 层 Hammer Time。Hammer Time 生效时优先连续打 Hammer Stamp，再用剩下两层继续；Hammer Stamp 是范围伤害，但主目标满额，因此允许对单体使用。动机只在对应 Muse 当前有可用充能时绘制，避免占 GCD 却暂时无法兑现。
- 没有锤子与准备中的画作时，三色基础循环按 Fire in Red → Aero in Green → Water in Blue 推进；Aetherhues 由 Fire / Blizzard 类法术给予，Aetherhues II 由 Aero / Stone 类法术给予，Water / Thunder 类法术消耗 Aetherhues II 并回收调色盘。调色盘到 50 且 Subtractive Palette（60 级）就绪时在能力技窗口切换，随后连续打三层减色法术 Blizzard in Cyan → Stone in Yellow → Thunder in Magenta；三目标以上按解锁等级使用对应 Blizzard II / Stone II / Thunder II in Magenta 与范围 RGB 三连。白色颜料在 70 级没有 Black Paint 消费者，不强行攒或浪费。
- 进攻能力技为 Starry Muse、Subtractive Palette、按对应画作状态与可用次数使用的 Living / Striking Muse；Moogle Portrait 已画好且 Mog of the Ages 就绪时立即打出，优先于继续消耗下一发 Living Muse。Motif 使用基础动作，让游戏在 70 级按自身规则调整为对应基础画作，不会选择 Hammer Brush、Polishing Hammer、Clawed / Fanged Muse、Retribution of the Madeen、Comet in Black、Holy in White、Star Prism 等 71 级以上或非伤害工具技能；原生等级高时仍拒绝超过 70 级的高阶替换行。
- 每个 GCD 最多两个进攻 oGCD，第一次至少剩 0.4 秒、第二次至少剩 1.25 秒。纯决策层保留低于 70 级的逐级回退（RGB 从 2/4 级起，减色 60 级起，35/45 级解锁范围版）；Motif 与 Moogle 仍由范围几何决定三目标门槛，Mog / Living / Striking Muse 的主目标满额伤害保留单体例外。原有应急自保、群攻几何与导航不动，不做模式 3/4，也不加主动治疗、团减或复活。新增边界测试覆盖三色及减色序列、动机完成顺序、Muse 充能与先打 Mog、锤子三连、等级回退与原生高等级封顶、全部动作白名单和插技窗口。离线检查当前通过 `1,651,255` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

### 蝰蛇剑士 / Viper（已完成）

- 70 级单体（5 级起可连击）先按当前 `Honed Steel` / `Honed Reavers` 交替使用 Steel Fangs / Reaving Fangs，再用 Hunter's Sting / Swiftskin's Sting 续上或补回较早结束的增伤；有猎物毒时优先用能消耗它的中段。中段后接对应终结技：Flankstung → Flanksting Strike、Flanksbane → Flanksbane Fang、Hindstung → Hindsting Strike、Hindsbane → Hindsbane Fang，绝不跨中段或错误消耗毒。低等级在学会中段或终结技前只使用已解锁的动作。群体三目标以上 25 级起用 Steel Maw / Reaving Maw → Hunter's Bite / Swiftskin's Bite → Jagged Maw / Bloodied Maw（按 25/35/40/45/50 级逐级回退，并同样交替强化与补增益）；25 级以前继续使用单体循环，40 级前不请求尚未学会的咬击，50 级前不请求范围终结技。
- 65 级起，在没有 Twinblade 连击、也不在双持武器技起手/中段时，用 Vicewinder 开单体 540 威力连击（先选缺增益或更早结束的 Hunter's Coil / Swiftskin's Coil，再用相反 Coil 收尾）；70 级三目标以上改用 Vicepit → Hunter's Den / Swiftskin's Den 的对应成对连击。已经开始的 Coil / Den 连击必定先完成，不中途再用另一个 Vice 技能；双持连击进行中不插入 Twinblade。范围分支不会请求单体的 Coil / Den，单项范围终结技只由真实三目标以上分支发出。
- Death Rattle（55 级）与 Last Lash（60 级）只按 `SerpentCombo` 给出的隐藏连击状态使用：前者接在单体终结技后，后者接在范围终结技后；伤害能力技按第一次至少剩 0.4 秒、第二次至少剩 1.25 秒、每个 GCD 最多两个的窗口插入。始终拒绝通用占位动作 Serpent's Tail（35920），不请求 Reawaken、Twinfang、Twinblood、Uncoiled Fury 及任何 71 级以上技能，也不使用 Writhing Snap、主动治疗、团减或复活。Vicewinder / Vicepit 虽使用独立冷却组，仍按武器技节拍处理；保留原有应急自保、群攻几何与导航，不做模式 3/4。新增边界测试覆盖解锁等级、双持完整循环与缓冲、全部毒—中段—终结技配对、Twinblade 充能与收尾、Death Rattle / Last Lash 的互斥状态、窗口、动作白名单及原生高等级封顶。离线检查当前通过 `1,651,315` 项，Release 构建 0 警告 0 错误；尚未在本局游戏内实战验证。

## 测试换岛和文理准备

在涌火之地内使用第 2–4 档，确认已经脱战、没有兔子、角色和 vnavmesh 均空闲，再输入 `/tz renew`。**这会立即真实退岛并重新排队一次**，跳过开箱、剩余时间和自动换岛开关的检查，不改变保存的开关。即使之前没开南兔循环，准备成功后也会开启。只想测试一轮可在看到勾选后输入 `/tz stop`。

1. 手动进岛不触发。只有插件从涌火之地退出、回到黄金港并重新进入涌火之地后，才等待同一角色和寻路网格连续就绪 3 秒。
2. 手动入岛不准备文理。自动换岛或 /tz renew 重进后，先准备文理，再恢复南兔循环。打开 /tz → 战斗、开箱与返回设置 → 换岛文理。可选「不合成」，也可从 56 种文理、114 套配方中选择星极和可选的灵极技能。默认单重骑兵，旧设置保留原配方。
   - 参考 AutoLogos 1.1 的融合流程。点「从 AutoLogos 收藏载入」会把选中的组合复制到南兔设置，无需运行 AutoLogos。原收藏只读，改动后需点「刷新收藏」再载入。请勿同时操作融合器。
   - 两侧可以分别指定材料或按库存自动选取。自动选择优先消耗较少的碎晶，数量相同时优先库存能支持更多次提取的配方。按两侧合计材料显示单次成功率，自动选材时可能显示范围。
   - 每次换岛最多提取 1–10 次，含首次，默认 1 次。失败会消耗材料。只有确认失败、库存扣减和槽位复位后才继续尝试，成功即停。可锁定本轮配方，手选材料始终固定。
   - 当前职业不能使用整组时跳过。记忆和英杰的加护会自动使用，已有增益不会重复使用。其他技能仅继承。请预留魔素板空位，已有其他任务指令时不会覆盖。碎晶不足或提取失败达到上限时，插件会显示原因，关闭融合器后跳过本次文理并恢复南兔循环。下次换岛仍按原设置尝试。结果无法确认、需要手动处理魔素板或融合器未能正常关闭时仍会停止。
   - 融合器适配国服 2026.11.25.0000.0000，版本校验失败时不投料。需要合成时前往 X15.8 Y23.9 的文理融合器。配方参考 [LogogramHelper](https://github.com/apetih/LogogramHelper)、[中文维基文理技能表](https://ff14.huijiwiki.com/wiki/文理技能) 和 [Gamer Escape](https://ffxiv.gamerescape.com/wiki/Category:Logos_Action)。
3. 确认增益、装备成功或跳过文理准备后，再等角色和网格连续就绪 2 秒，开启并核对「南兔循环」。短暂读图不会立即取消刚开启的循环。
4. 缺材料、需要替换或舍弃技能、无法识别窗口或未确认增益时，会在面板和聊天栏说明原因并停止。提取后中断可能已经消耗碎晶，请先检查魔素板。可以手动处理后用 `/tz loop` 直接开始，无需再次换岛。

## 南兔循环

在涌火之地内，输入 `/tz loop` 或勾选「南兔循环」。启动时远离南兔，会尝试骑乘并自动前往，战斗中无法上坐骑时步行。已有南兔则优先寻宝。需要启用 vnavmesh。循环独立于保存的「拿到南兔后自动开始寻宝」设置。除插件自身触发的换岛外，关闭窗口、换图或重载后如需参战请重新开启。可折叠窗口保留循环。输入 `/tz stop` 停止当前任务并关闭两个开关。

- 进入进行中的南兔 FATE 1407 后自动下坐骑，按元素等级判断是否需要等级同步。确认就绪后再出招。间隔 2.5 秒最多请求 3 次，未确认时等待手动同步。
- 南兔 FATE 进行中只攻击存活、可选且能被攻击的南兔事件怪。丢失目标后，优先选择单体射程内最近的事件怪，计入怪物碰撞半径。目标在射程外时直接接近敌怪，群攻按实际覆盖数选目标。
- 第 2 档内置输出在南兔 FATE 内前往战斗站位时，敌怪进入射程即尝试瞬发技能，继续走到原定点位。途中换目标保持原路线，位移成功、龙虾阶段清场或越界保护触发时重新判断。仅在需要分散站位时调整射程内的位置。活动结束、失去同步或手动停止时中止战斗路线。外部输出档仍由外部插件负责技能。
- 第 2 档按技能范围估算能打中的南兔事件怪，3 只及以上用群攻，1–2 只用单体。会比较不同目标的覆盖数，覆盖相同时保留原目标。只计算存活、可选且可攻击的事件怪。按自身圆形、目标圆形、扇形和直线分别计算，扇形按 90° 估算。敌人位移、障碍、宠物落点或实际判定角度可能影响命中。
- 按职业量谱、触发状态和技能可用性优先使用高威力技能、资源消耗和获取技能，最后用基础连击。例如机工士会尝试整备配钻头、热弹、超荷、过热技能和炮塔，群攻时分别判断散射、自动弩和弹射的覆盖数。不同职业支持程度有差异，仍需手动处理机制。
- 尝试疾跑成功后至少等待 60 秒。第 3、4 档由外部插件决定输出技能。
- 活动结束后等 5 秒接收奖励。等待南兔 FATE 刷新时，可以在事件范围内自由移动。未拿到兔子也会就地等待。圈外启动、开箱或丢兔后的自动返程仍会前往设定落点。等待时主动走出事件范围会停止循环。拿到兔子会先检查战斗状态，开箱和返程期间暂停选怪。确认返回后继续等待。死亡、离开区域、反复无法接近或寻宝失败等情况会停止循环，请查看面板。
- 首次使用请在场观察。第三方插件和自动操作有账号风险。仅想自己打 FATE 时保留原来的 `/tz on` 即可。

## 寻路卡住、返程绕行及高差点位

地面寻路连续 3 秒水平位移不足 1.5 码时，角色会保持前进并尝试跳一次。脱困后沿原路继续，落地后仍卡住则从当前位置重算当前路段一次。跳跃不可用时直接重算。原地起跳的高度变化不算脱困，在同一位置不会连续跳。仍无法前进时沿用原有的超时和恢复处理。规划中、路线被接管、主动停止或平台专用起跳和下台期间不会触发。

自动寻宝会避开 X23.2 Y30.7 冰墙下方的测量点。从东侧接近 #13 时，若南侧坡道入口能区分候选，优先沿上坡路线复测。测量路线终点超出到达范围时会在出发前改选其他测量点。若路线在测量点附近提前结束，会等待在途提示，必要时站定复测。宝箱的到达要求不变。

X21.0 Y27.0 的低石沿可能卡住骑乘角色。回南兔时检查路线的每一段，预计会穿过石沿时先走西侧平地，再由北侧绕回原定落点。在石沿附近起步，或返程时在此停滞超过 2.4 秒，也会尝试绕行。若绕行路线不可用或仍穿过石沿则停止，避免反复撞石。此改动不改变其他宝箱的去程和修理路线。

直达路线不完整时，#08 会改走东南侧近点。#09（X19.4 Y35.2）从台下出发时先绕到北侧，再走到东侧起跳点。已经靠近起跳点或宝箱已出现时直接走东侧。小幅停偏会尝试重新对位一次。单独检查上层台面的落点，避免误取台下地面。落点高度不符时停止并提示。已经在台面上时直接接近宝箱。

X19.4 Y35.2（#09）开箱后先向北下台。X24.7 Y38.3（#18）从北侧对齐后短跳，开箱后沿北侧退出。两处都在确认下台后才规划去修理工或刷新点的路线。

若提示未能登上 #09 或 #18，请手动跳上平台。仍有「指引财宝」时可输入 /tz auto 继续；宝箱已出现则直接手动开箱。随时可输入 /tz stop 停止。两处地面路线经本机涌火网格回放，跳跃和落地仍需在游戏中验证。

国服卫月 API 15 开发插件。用于优雷卡涌火之地南部的 35 级「瞄准珊瑚的幸福兔」。搭配 vnavmesh 可自动使用胡萝卜、测向和前往宝箱。未启用 vnavmesh 时仍可手动定位和插旗。

## 拿兔后自动开始

在南兔 FATE 范围拿到兔子后，若仍在战斗，第 2–4 档会先处理正在以你为目标的普通敌怪。只在出发前检查，接近距离限制为 35 码。内置输出逐只用单体技能，外部输出档由对应插件出招。没有符合条件的敌怪时等待脱战。脱战、角色空闲且寻路就绪持续 1.2 秒后开始寻宝，出发前等待上限为 90 秒。寻宝途中进战仍继续赶路。

1. 启用 vnavmesh 和本插件。输入 /tz on，或在窗口勾选「拿到南兔后自动开始寻宝」。首次默认关闭。卫月会保存这个开关，下次进入岛内无需重设。
2. 单独开启此选项时需要自己参加南兔事件。拿到新的「指引财宝」后，插件按上述流程准备寻宝。同一只兔子只触发一次。重载插件时已有的兔子不会自动触发，需要时可点「开始本轮自动寻宝」或输入 /tz auto。若拿兔后才首次勾选开关，当前这轮也会排入等待。
3. 站稳约 0.8 秒后插件会请求使用幸运胡萝卜。第一次测量后需要移动时先召唤随机坐骑，确认骑乘后出发。若候选不止一处，就按方向区分度、移动距离和高差选测量点。途中持续检查道具状态，收到回复且冷却完成后继续测量。锁定唯一候选后直接前往，途中不再使用胡萝卜。抵达后站定使用胡萝卜挖出宝箱。
4. 自动模式会尝试接近新出现的金、银或铜财宝箱，必要时下坐骑，再尝试开箱。确认开箱后按设置等候或修理，出发时使用国服「随机坐骑」（通用指令 9）。等骑乘状态生效、读条结束后返回 X24.4 Y25.9 附近。若已骑乘则直接返回，若召唤失败或一直不可用，最多尝试 3 次后步行返回。去程与返程使用同样的重试策略。
5. 「跳过本轮」「停止本轮」或关闭窗口会中断当前任务并关闭南兔循环，后续新南兔仍会按保存的设置触发。输入 /tz off 可关闭后续自动开始，已启动的本轮会继续。输入 /tz stop 可停止本轮并关闭自动开始。已提交的坐骑读条可能自行完成。不要同时启动其他移动插件。无法确认停止时请直接在 vnavmesh 中停止。

移动中会等上一次提示返回或超时，再尝试使用道具。站定后 3 秒未收到提示会重试，同一处最多发出 3 次成功请求。移动停滞时最多恢复 2 次。剩多个候选时原地复测，锁定后只重新寻路。连续 3 次站定测量没有缩小范围、站定测量 10 次仍有多个候选或测向阶段超过 6 分钟时停止。移除插件、重测或撤销也会中断。

南兔寻宝和返程途中进战会继续赶路，不能上坐骑时步行。到点仍在战斗时，等脱战后再使用胡萝卜、开箱或修理。途中丢兔会返回刷新点，已开启的南兔循环继续等待下一轮。刚使用胡萝卜且尚未收到结果时，最多等 8 秒确认新宝箱。没有发现财宝提示也没有新箱时按丢兔处理，跳过开箱后的停留、修理和换岛。

使用道具前会记录附近已有宝箱，发现财宝或刚使用道具后失去兔子时，等待本轮新宝箱出现。仅处理符合距离、对象类型、归属和可交互条件的单个新宝箱。开箱后依据该对象持续消失，或不可交互且金币增加判断结果。收到发现财宝提示后找不到对应宝箱、有多个符合条件的宝箱或 3 次交互仍不能确认时停止，不会直接返程。阶段变化写入本机卫月日志，可用 PyrosBunny 筛选。

游戏拒绝请求或出现道具状态码时，请检查角色是否能手动使用幸运胡萝卜。已发出的道具请求无法撤回。自动测量中请勿手动移动或重复使用道具。

## 手动测量配合寻路

1. 在卫月中启用 vnavmesh 和「涌火南兔寻宝」。从旧版升级时，禁用旧版后替换同目录内的运行文件，再重新启用。保留原开发插件路径。
2. 在涌火打开 /tz，确认显示「vnavmesh 已就绪」。首次进图可能需要等待网格生成。建议第一次先手动选择短途目标测试停止功能。
3. 完成一次有效测量后，可点候选旁的「前往」。只剩一处时可点「前往唯一候选」。点击坐标仍然只会插旗。
4. 也可勾选「手动测量时，唯一候选自动前往」。新测量只剩一个候选时出发，包含手动补录。开关默认关闭，在当前地图内可以连续多轮生效。开始本轮自动寻宝时会关闭这个开关。
5. 点击「停止寻路」或关闭窗口会取消本插件发起的寻路并关闭手动测量时的自动前往。失去兔子会转为返程。重测、撤销、提示冲突、切换区域和卸载也会中止当前路线。若插件失联或停止失败，请直接在 vnavmesh 中停止。
6. 到附近后站定，用胡萝卜确认。如果路线经过危险区域，请手动停止。地面寻路不会主动避怪或判断是否能安全跳崖。

## 首次加载

1. 将压缩包完整解压到固定文件夹。保留 release 文件夹内的 DLL 和同名 JSON 等文件。
2. 在游戏内打开卫月设置（/xlsettings），在实验性设置的开发插件路径中添加 release/PyrosBunny.dll 的完整路径，保存。
3. 打开插件安装器（/xlplugins），在开发插件列表中启用「涌火南兔寻宝」。如未显示，可重新扫描开发插件或重启卫月。输入 /tz 检查窗口。
4. 若卫月已升级到其他 API 主版本，先针对当前开发库重新适配编译。

## 手动定位

- 在涌火南部约 X 24.2、Y 26.3 完成小兔子临危受命。获得「指引财宝」后窗口自动打开。
- 站定并使用幸运胡萝卜。核对窗口中的上次提示与测量坐标。如果游戏显示了提示而测量次数没有增加，保持原地，用「手动补录」选择方向和远近。
- 候选较多时，尽量横向移动以改变观察角度，再站定使用胡萝卜。候选按当前水平直线距离排序，最近一行不一定是正确答案。
- 点击候选行可打开地图并插旗，会替换已有旗标。只剩一个候选时，前往附近再次使用胡萝卜确认。插件不会自动清除旗标。
- 读数冲突时会保留此前结果。可撤销最近一次有效测量，或清空数据重新测量。失去状态或离开涌火会清除测量。

| 命令 | 操作 |
| --- | --- |
| /tz | 显示或隐藏主窗口 |
| /tz loop | 本次自动参加南兔、寻宝、返回并等下一轮 |
| /tz on | 开启并保存拿到南兔后自动开始 |
| /tz off | 关闭南兔循环和自动开始，已启动的寻宝继续 |
| /tz auto | 本轮自动复测、前往宝箱、开箱并返回刷新点 |
| /tz undo | 撤销最近一次有效测量 |
| /tz reset | 清空本轮测量 |
| /tz map | 只在有唯一候选点时打开地图并插旗 |
| /tz go | 前往唯一候选点 |
| /tz stop | 停止本轮，关闭南兔循环、自动开始和自动前往 |

## 原理和限制

- 通过国服 LogMessage 9003–9006 的八方向和四档远近匹配财宝提示。监听普通、任务、错误 Toast 和系统消息，不屏蔽或修改原提示。相同提示在 800 毫秒内或相同位置会去重。
- TerritoryType 795，Map 484，状态 1531。首次检测到该状态时，按角色世界坐标 Z > 0 判定为南兔，持续到状态消失。没有读取实际获奖事件。若在跨越南北分界线后才加载插件，可能误判来源。
- 在 XZ 平面上取 45° 方位扇区，留出 4 码定位余量。不同远近档用相对顺序比较。只有平面和三维距离都明显违背该顺序才剔除。未核实国服距离阈值，同一方向第一次测量时四档可能保留相同候选。
- 沿途测量使用请求和收到提示位置的中点，并按移动距离增加容差。超过 2.2 秒或位移超过 25 码的沿途读数不参与筛选。候选点和唯一结果均为推算。
- 地面寻路先计算可取消的路径，再核对终点后启动。20 秒未算出路径、10 秒内未移出 1.5 码或单程超过 5 分钟会中止。水平距离在 2.5 码内且高度差不超过 3 码时视为接近目标。
- vnavmesh 使用全局移动队列。插件通过末尾路点判断路线归属，无法区分终点完全相同的任务。请勿同时运行其他控制移动的插件。
- 本版在国服卫月 15.0.4.2 和 .NET 10 x64 上编译，按 vnavmesh 0.9.5.0 的接口开发。国服 EventItem 2002482 对应幸运胡萝卜，EObjName 2009530 至 2009532 对应金银铜箱。南兔 FATE 判定中心取自 Fate 1407 对应的场景区域 7669653。30 个目标的往返采用模拟测试，本版尚未实机验证。第三方插件和自动移动存在账号风险。

## 开发

需要 Windows x64、.NET 10 SDK 及国服卫月 API 15 开发库。默认使用 %APPDATA%\XIVLauncherCN\addon\Hooks\dev，可令 DalamudLibPath 环境变量指向包含 Dalamud.dll 的目录。项目采用本机程序集引用，无需下载 NuGet 包。

```powershell
dotnet build PyrosBunny -c Release -m:1
dotnet run --project PyrosBunny.Tests -c Release
```

构建结果在 PyrosBunny/bin/Release/net10.0-windows/。PyrosBunny.Tests 可脱离卫月单独运行。Core 包含提示解析、会话管理、候选筛选和寻路控制，Plugin.cs 接入卫月服务，Panel.cs 负责窗口和标点，VNavmesh.cs 对接 [vnavmesh IPC](https://github.com/awgil/ffxiv_navmesh/blob/master/vnavmesh/IPCProvider.cs)。

IslandChecks、MixerChecks 和 LogosChecks 覆盖换岛计时、手动入岛、读图状态反复、库存、单槽和双槽配方、提取重试、增益确认和循环恢复。到文理融合器的路线已用本机网格从四处回放，游戏内按钮、技能继承和实际使用仍需实测。

CombatChecks 测试四种范围、360 个朝向、攻击目标切换和职业资源边界。FateChecks 覆盖追击敌怪时冲刺、重复目标和同步限制。本版还包含两个平台的上下台、耐久阈值、修理失败、等待、分散落点和进场测试。测试使用合成距离档位和预设采样位置，涵盖方向跨界、去重、冲突回退、撤销、状态切换、30 个目标及 3000 组带位置扰动的模拟序列。SurveyChecks 通过模拟导航和道具反馈执行 150 轮搜索，另测超时、战斗、拒绝请求、取消和无路可走等情况。模拟结果不代表实机命中率。

## 点位出处

南部 30 个点来自 [Eureka Linker 的 BunnyChests.cs](https://github.com/Infiziert90/EurekaTrackerAutoPopper/blob/cf2609f2c6f5a8933d5b10073d5dd26e1d1ddab9/EurekaTrackerAutoPopper/BunnyChests.cs)。Copyright (c) 2023 Infi，MIT 许可。完整声明位于 THIRD-PARTY-NOTICES.txt 与嵌入的 Data/pyros-south.json。
