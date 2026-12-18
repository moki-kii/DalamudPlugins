using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Error = FFXIVClientStructs.FFXIV.Client.UI.Misc.CharaViewPortrait.PortraitError;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private readonly IGameInteropProvider interop;
    private Hook<CharaViewPortrait.Delegates.GetPortraitError>? portraitErrors;
    private bool relaxComposition;
    private nint importedView;
    private nint importedState;
    private uint importedAddon;
    private const Error Composition = Error.CameraTooClose | Error.CameraTooFar |
        Error.CharacterNotInFrame | Error.ExpressionNotInFrame | Error.Obstructed;

    private static Error EditorResult(Error result, bool active) =>
        active && (result & ~Composition) == 0 ? Error.None : result;

    private Error ReadError(CharaViewPortrait* view)
    {
        var result = portraitErrors!.Original(view);
        return EditorResult(result,view != null && Volatile.Read(ref importedView)==(nint)view);
    }

    private bool BeginComposition(AgentBannerEditor* agent, AgentBannerEditorState* state)
    {
        EndComposition();
        if (!relaxComposition) return true;
        try
        {
            if (portraitErrors == null)
            {
                var address = (nint)CharaViewPortrait.MemberFunctionPointers.GetPortraitError;
                if (address == 0) return false;
                portraitErrors = interop.HookFromAddress<CharaViewPortrait.Delegates.GetPortraitError>(address,ReadError);
            }
            if (!portraitErrors.IsEnabled) portraitErrors.Enable();
            importedState = (nint)state;
            importedAddon = agent->AddonId;
            Volatile.Write(ref importedView,(nint)state->CharaView);
            return true;
        }
        catch { EndComposition(); return false; }
    }

    private void EndComposition()
    {
        Volatile.Write(ref importedView,0);
        importedState = 0;
        importedAddon = 0;
    }

    private void CheckComposition()
    {
        if (!relaxComposition) return;
        if (!client.IsLoggedIn) { EndComposition(); relaxComposition=false; return; }
        var agent = AgentBannerEditor.Instance();
        var state = agent!=null && agent->IsAgentActive() ? agent->EditorState : null;
        if (state==null || state->AgentBannerEditor!=agent || state->CharaView==null)
        {
            EndComposition();
            return;
        }
        if ((nint)state==importedState && (nint)state->CharaView==importedView && agent->AddonId==importedAddon) return;
        if (!BeginComposition(agent,state))
        {
            relaxComposition=false;
            status="当前客户端无法启用构图选项，已关闭。";
        }
    }
    private static string ComparePose(ExportedPortraitData a,ExportedPortraitData b)
    {
        List<string> changes = [];
        if (a.CameraPosition.X!=b.CameraPosition.X || a.CameraPosition.Y!=b.CameraPosition.Y ||
            a.CameraPosition.Z!=b.CameraPosition.Z) changes.Add("镜头位置");
        if (a.CameraTarget.X!=b.CameraTarget.X || a.CameraTarget.Y!=b.CameraTarget.Y ||
            a.CameraTarget.Z!=b.CameraTarget.Z) changes.Add("目标点");
        if (a.CameraZoom!=b.CameraZoom || a.ImageRotation!=b.ImageRotation) changes.Add("缩放或旋转");
        if (a.BannerTimeline!=b.BannerTimeline || Math.Abs(a.AnimationProgress-b.AnimationProgress)>0.001f)
            changes.Add("动作或进度");
        if (!a.HeadDirection.Equals(b.HeadDirection) || !a.EyeDirection.Equals(b.EyeDirection)) changes.Add("头部或视线");
        if (a.Expression!=b.Expression) changes.Add("表情");
        if (a.BannerBg!=b.BannerBg) changes.Add("背景");
        if (a.AmbientLightingColorRed!=b.AmbientLightingColorRed || a.AmbientLightingColorGreen!=b.AmbientLightingColorGreen ||
            a.AmbientLightingColorBlue!=b.AmbientLightingColorBlue || a.AmbientLightingBrightness!=b.AmbientLightingBrightness ||
            a.DirectionalLightingColorRed!=b.DirectionalLightingColorRed || a.DirectionalLightingColorGreen!=b.DirectionalLightingColorGreen ||
            a.DirectionalLightingColorBlue!=b.DirectionalLightingColorBlue || a.DirectionalLightingBrightness!=b.DirectionalLightingBrightness ||
            a.DirectionalLightingHorizontalAngle!=b.DirectionalLightingHorizontalAngle ||
            a.DirectionalLightingVerticalAngle!=b.DirectionalLightingVerticalAngle) changes.Add("灯光");
        return changes.Count == 0 ? "当前编辑器的构图、动作、表情、背景和灯光参数一致。" :
            "与来源不同的参数有 " + string.Join("、",changes);
    }

    private string VerifyEditor(Entry entry)
    {
        if (!client.IsLoggedIn || !framework.IsInFrameworkUpdateThread) return "请在游戏中重开编辑器。";
        var agent = AgentBannerEditor.Instance();
        var state = agent != null && agent->IsAgentActive() ? agent->EditorState : null;
        if (state == null || !Ready(state->CharaView)) return "请重新打开已保存的肖像，等待人物显示。";
        if (state->HasDataChanged) return "当前仍在编辑，请保存并重开后再核对。";
        ExportedPortraitData saved = default;
        state->CharaView->ExportPortraitData(&saved);
        var comparison = ComparePose(entry.Pose,saved);
        if (entry.Frame is ushort frame && state->BannerEntry.BannerFrame != frame) comparison += " 相框不同。";
        if (entry.Accent is ushort accent && state->BannerEntry.BannerDecoration != accent) comparison += " 贴饰不同。";
        return comparison;
    }
}
