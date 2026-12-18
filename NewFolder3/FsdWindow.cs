// 简体中文界面修改，2026-12-18。
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;
using DeepDungeon.Fsd.Dalamud;

namespace NewFolder3;

internal sealed class FsdWindow : Window
{
    private readonly FsdApplication _application;
    private readonly YAxisAdjustController _yAxis;

    private readonly CombatWatch _watch;
    public FsdWindow(FsdApplication application, YAxisAdjustController yAxis, CombatWatch watch)
        : base("你是坏孩子###NewFolder3")
    {
        _watch = watch;
        _application = application ?? throw new ArgumentNullException(nameof(application));
        _yAxis = yAxis ?? throw new ArgumentNullException(nameof(yAxis));
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("##FsdHostTabs"))
            return;

        if (ImGui.BeginTabItem("说明"))
        {
            _application.DrawCompanionSettings();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.TextWrapped("它也许能帮你挖到宝藏，成为死灵术士。");
            ImGui.TextWrapped("请在输出插件中开启非战斗时主动攻击选中目标的功能。");
            ImGui.TextWrapped("除妖宫外，建议关闭输出插件的范围攻击，避免引到危险的敌人。");
            ImGui.TextWrapped("请关闭其他插件中的以下功能");
            ImGui.BulletText("目标选择。");
            ImGui.BulletText("攻击未选中的目标。");
            ImGui.BulletText("移动速度修正。");
            ImGui.BulletText("自动躲避，例如 BossMod Reborn。");
            ImGui.Spacing();
            ImGui.TextWrapped("挑战死灵术士需要较高的电脑性能，请勿将帧率限制得过低。");
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("FSD"))
        {
            _application.DrawDeepDungeonFormalPanel();
            ImGui.Separator();
            ImGui.Text("通用辅助");
            _application.DrawGeneralAssistantSettings();
            _yAxis.DrawSettings();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("战斗诊断"))
        {
            _watch.Draw();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

}
