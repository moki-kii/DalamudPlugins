# Third-party notices · DeepReadDuo 1.0.0

自动战斗及只读探测共用随包核心。各组件仍受原始许可证约束。

| 组件（随包文件名） | 来源与版本 | 许可证 | 随包许可文本 |
| --- | --- | --- | --- |
| BossModReborn 三首领枚举（编入 DeepReadDuo.dll） | 7.5.8.19，Ad01TheMerchantsTale 下三个 Enums.cs，调整命名空间 | BSD-3-Clause | `BossModReborn.LICENSE` |
| `DeepHoard.RotationCore.dll` | DeepHoardEmbedded-1.0.9.0.zip；`RotationSolver.RotationCore` 1.0.0，ProductVersion `1.0.0` | GPL-3.0（随原 RSR 项目附带的 COPYING 文本） | `LICENSE.DeepHoard-Native`, `RSR.COPYING`, `RSR.COPYING.LESSER` |
| `ECommons.dll` | ECommons 3.2.1.28；https://github.com/NightmareXIV/ECommons | MIT | `ECommons.LICENSE.md` |
| `RebornMaterial.dll` | RebornMaterial 7.5.8.22；https://github.com/LTS-FFXIV/RebornMaterial | LGPL-3.0-or-later（NuGet 包元数据；许可证文本取自上游仓库 LICENSE） | `RebornMaterial.LICENSE.md`, `RSR.COPYING` |
| `TerraFX.Interop.Windows.dll` | TerraFX.Interop.Windows 10.0.26100.5，取自本机 Dalamud 开发目录；https://github.com/terrafx/terrafx.interop.windows | MIT | `TerraFX.LICENSE.md` |

`ECommons.dll`、`RebornMaterial.dll` 与 `TerraFX.Interop.Windows.dll` 是内置核心的私有运行时依赖，不是 DeepReadDuo 自有代码。核心的其他宿主依赖（例如 Dalamud 本身、FFXIVClientStructs、Serilog 等）不由本包重新分发，预期由实际客户端运行环境提供；是否全部可解析尚未在游戏内验证。

投点参数参考 https://github.com/PunishXIV/LazyLoot/blob/master/LazyLoot/Roller.cs ，目的地控件布局参考 ECommons VVDVoteRoute。未附带 LazyLoot 程序。

## SHA-256（本发布包中的二进制）

- `DeepHoard.RotationCore.dll` — `282063d937d8c225e11b7eab9bf8c26c396ed235ef1b32b3d2a9683f28bea813`
- `ECommons.dll` — `d496394e166c1c87ef55128d24628eac867e30775e66e3b71989dba3c52b7126`
- `RebornMaterial.dll` — `3b1b8814d0d6b623cb66ae65b5a6694647db0cf134c9070c5c7be1ed03b0965f`
- `TerraFX.Interop.Windows.dll` — `bddaf6329ea235bfa8eb50d8437851e3df8134d352e7db6598d2afc40e66a01b`

上述二进制未经修改。构建只读探测适配器时不直接引用这些 DLL；用户开启自动战斗或手动初始化探测时通过反射延迟加载。内置核心源码见 [DeepHoardEmbedded](https://github.com/moki-kii/DalamudPlugins/tree/a7ccbe7f83b18c7a49b3b4d859357bb2a9b9a64c/DeepHoard)。
