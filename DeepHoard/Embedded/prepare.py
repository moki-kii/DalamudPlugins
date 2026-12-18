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
patch("Updaters/ActionUpdater.cs", 'EzIPC.Init(typeof(ActionUpdater), "RotationSolverReborn.ActionUpdater")', '[]')
patch("Configuration/Configs.cs", "public void Save()", "public void Save() { }\n\tprivate void StandaloneSaveDisabled()")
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
