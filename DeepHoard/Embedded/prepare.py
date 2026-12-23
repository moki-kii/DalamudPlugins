"""Build a headless library from the pinned upstream source archive."""
import hashlib, sys, zipfile, shutil
from pathlib import Path

here = Path(__file__).resolve().parent
archive = Path(sys.argv[1])
if hashlib.sha256(archive.read_bytes()).hexdigest() != "8f5174358b79ba18f134c261c0197c1b5dbf3785924bb707b62daf5654c5356a":
    sys.exit("Unexpected RotationSolverReborn 7.5.8.25 source")
dest = here.parent / "deps" / "core"
with zipfile.ZipFile(archive) as z:
    z.extractall(dest)
root = dest / "RotationSolverReborn-7.5.8.25"
project = root / "RotationSolver"

def patch(path, before, after):
    path = project / path
    data = path.read_text(encoding="utf-8-sig")
    if data.count(before) != 1:
        sys.exit("Unexpected patch context: " + str(path) + " " + before[:50])
    path.write_text(data.replace(before, after), encoding="utf-8")

patch("RotationSolver.csproj", "<Description>", """<AssemblyName>DeepHoard.RotationCore</AssemblyName>
        <RootNamespace>RotationSolver</RootNamespace>
        <Description>""")
# No independent host, windows, slash commands, IPC exports or config writes.
shutil.copyfile(here / "Core.cs", project / "RotationSolverPlugin.cs")
shutil.copyfile(here / "GcdClock.cs", project / "GcdClock.cs")
patch("Engine/State/DataCenter.JobAndGcd.cs",
      "public static float DefaultGCDRemain => Math.Max(0f, DefaultGCDTotal - DefaultGCDElapsed);",
      """internal static float EstimatedGcdRemaining => Math.Max(0f, DefaultGCDTotal - DefaultGCDElapsed);
    public static float DefaultGCDRemain => global::RotationSolver.RotationCore.DecisionRemaining ?? EstimatedGcdRemaining;""")
patch("Updaters/ActionUpdater.cs", 'EzIPC.Init(typeof(ActionUpdater), "RotationSolverReborn.ActionUpdater")', '[]')
patch("Configuration/Configs.cs", "public void Save()", "public void Save() { }\n\tprivate void StandaloneSaveDisabled()")
# The host schedules travel buffs outside the combat-target loop.
patch("Updaters/StateUpdater.cs", "if (ShouldAddSpeed())", "if (DataCenter.IsPvP && ShouldAddSpeed())")
patch("Updaters/RotationUpdater.cs", "UpdateDutyRotation();", "// Duty logic belongs to FSD.")
patch("Engine/Watcher.cs", "public static void Enable()", """internal static void ObserveSelf() => ActionEffect.ActionEffectEvent += ActionFromSelf;
    public static void Enable()""")
for name in ["COPYING", "COPYING.LESSER"]:
    shutil.copyfile(root / name, here.parent / "deps" / ("RSR." + name))

(project / "DalamudPackager.targets").write_text("<Project />", encoding="utf-8")
patch("Configuration/Configs.CombatAndTarget.cs", "_noNewHostiles = false", "_noNewHostiles = true")

# Filter before rotation selection so a rejected move/item cannot monopolize NextAction.
patch("Engine/Actions/BaseAction.cs", "ActionTracer.Try(this);", """if (TargetInfo.IsTargetArea || Setting.SpecialType is not
            (SpecialActionType.None or SpecialActionType.MeleeRangedAttack)) return false;
        ActionTracer.Try(this);""")
patch("Engine/Actions/BaseItem.cs", "public virtual unsafe bool CanUse(out IAction item, bool clippingCheck = false)", """public virtual unsafe bool CanUse(out IAction item, bool clippingCheck = false)
    {
        item = this;
        return false; // FSD manages items.
    }
    private unsafe bool StandaloneItemCheck(out IAction item, bool clippingCheck)""")

# Annotate the original decisions in place. Do not evaluate click/queue gates twice.
def trace_returns(file, start, stop, literal, labels):
    src = (project / file).read_text(encoding="utf-8-sig")
    a = src.index(start)
    section = src[a:src.index(stop, a)]
    parts = section.split("return " + literal + ";")
    if len(parts) != len(labels) + 1:
        sys.exit("Unexpected gate count in " + start)
    result = parts[0]
    for label, tail in zip(labels, parts[1:]):
        call = f'global::RotationSolver.RotationCore.Gate("{label}", {literal})' if label else literal
        result += "return " + call + ";" + tail
    patch(file, section, result)

updater = "Updaters/ActionUpdater.cs"
trace_returns(updater, "internal static bool CanDoAction()", "internal static bool PlayerHasLockActions()", "false",
              ["仅选敌", "角色不可用", None, "状态禁止行动", "没有候选技能", "读条未结束", "动画锁"])
trace_returns(updater, "private unsafe static bool IsPlayerOccupied()", "private static void LogError", "true",
              ["角色不可选中", "角色忙碌", "队列中有其他动作"])
trace_returns("Commands/RSCommands_Actions.cs", "internal static bool CanDoAnAction(bool isGCD)", "public static void DoAction()", "false",
              ["循环尚未启动", "等待插入窗口", "公共冷却未就绪", "点击间隔"])
