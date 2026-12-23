// 简体中文界面修改，2026-12-18。
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;
using DeepDungeon.Fsd.Dalamud;

namespace DeepHoard;

internal sealed class FsdWindow : Window
{
    private readonly FsdApplication _application;
    private readonly YAxisAdjustController _yAxis;

    private readonly CombatWatch _watch;
    private readonly Configuration _configuration;
    private string _message = "";
    private bool _hasBackup;

    public FsdWindow(FsdApplication application, YAxisAdjustController yAxis, CombatWatch watch, Configuration configuration)
        : base("深宫挖宝·内置战斗###DeepHoardEmbedded")
    {
        _configuration = configuration;
        _hasBackup = File.Exists(configuration.BackupPath);
        _watch = watch;
        _application = application ?? throw new ArgumentNullException(nameof(application));
        _yAxis = yAxis ?? throw new ArgumentNullException(nameof(yAxis));
    }

    private void Import(bool restore)
    {
        if (_application.IsRunActive) return;
        try
        {
            _configuration.Import(restore, () =>
            {
                _application.RefreshImportedSettings();
                _yAxis.RefreshPolicy();
            });
            _hasBackup = true;
            _message = restore ? "已恢复导入前配置。" : "导入成功，配置已生效。原版文件未改动。";
        }
        catch (FileNotFoundException)
        {
            _message = restore ? "未找到备份。" : "未找到 pluginConfigs 下的 NewFolder3.json，请确认原版已保存过设置。";
        }
        catch (Exception e)
        {
            _message = $"操作失败（{e.GetType().Name}），请检查配置格式和目录读写权限。";
        }
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("##FsdHostTabs"))
            return;

        if (ImGui.BeginTabItem("说明"))
        {
            bool running = _application.IsRunActive;
            ImGui.BeginDisabled(running);
            if (ImGui.Button("一键导入原版配置")) Import(false);
            ImGui.SameLine();
            ImGui.BeginDisabled(!_hasBackup);
            if (ImGui.Button("恢复导入前配置")) Import(true);
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            ImGui.TextWrapped(running ? "请先停止 FSD，再导入或恢复设置。" :
                "读取 NewFolder3.json，替换当前地宫、开箱、药剂和偏移等设置。导入前自动保留最近一份备份。");
            if (_message.Length != 0) ImGui.TextWrapped(_message);
            ImGui.Separator();
            _application.DrawCompanionSettings();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.TextWrapped("它也许能帮你挖到宝藏，成为死灵术士。");
            ImGui.TextWrapped("内置模式由 FSD 选怪开怪，请停用外部循环。以下输出插件提示仅适用于外部模式。");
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
            _watch.Travel.Draw();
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
