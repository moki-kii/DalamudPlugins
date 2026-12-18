using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private bool rawCamera;

    private static bool Available(AgentBannerEditorState.Dataset set, ushort id)
    {
        if (set.UnlockedEntries == null || set.UnlockedEntriesCount > set.MaxUnlockedEntriesCount
            || set.UnlockedEntriesCount > 10000) return false;
        for (int i=0; i<set.UnlockedEntriesCount; i++)
        {
            var row = set.UnlockedEntries[i];
            if (row != null && row->RowId == id) return true;
        }
        return false;
    }

    private string Apply(Entry e, bool cameraOnly, bool forPreview = false)
    {
        if (!supported || !client.IsLoggedIn || !framework.IsInFrameworkUpdateThread)
            return "请在支持的游戏版本内打开编辑器。";
        var agent = AgentBannerEditor.Instance();
        var s = agent != null && agent->IsAgentActive() ? agent->EditorState : null;
        if (s == null || s->AgentBannerEditor != agent || s->CloseDialogAddonId != 0 || !Ready(s->CharaView))
            return "请先打开自己的肖像编辑器，等角色加载完成并关闭弹窗。";
        var view = s->CharaView;
        var p = e.Pose;
        if (!float.IsFinite(p.AnimationProgress) || p.CameraPosition.Equals(p.CameraTarget)
            || !Finite(p)) return "构图参数不完整，已取消。";
        ExportedPortraitData before = default;
        view->ExportPortraitData(&before);
        var skipped = new List<string>();
        if (cameraOnly || !Available(s->Poses, p.BannerTimeline))
        {
            if (forPreview) return "当前职业或角色无法使用这个动作，未改动编辑器。";
            if (!cameraOnly) skipped.Add("动作和视线");
            p.BannerTimeline = before.BannerTimeline;
            p.AnimationProgress = before.AnimationProgress;
            p.HeadDirection = before.HeadDirection;
            p.EyeDirection = before.EyeDirection;
        }
        if (cameraOnly || !Available(s->Expressions, p.Expression))
        {
            if (!cameraOnly) skipped.Add("表情");
            p.Expression = before.Expression;
        }
        if (cameraOnly || !Available(s->Backgrounds, p.BannerBg))
        {
            if (!cameraOnly) skipped.Add("背景");
            p.BannerBg = before.BannerBg;
        }
        if (rawCamera && !ValidCamera(p)) return "原始镜头坐标无效，未改动编辑器。";
        if (!BeginComposition(agent,s)) return "无法启用本次构图检查选项，未导入。";
        view->ImportPortraitData(&p);
        if (rawCamera) RawCamera(view,p);
        if (!cameraOnly && !forPreview)
        {
            if (e.Frame is not ushort frame || !Available(s->Frames,frame) || !s->SetFrame(frame))
                skipped.Add("相框");
            if (e.Accent is not ushort accent || !Available(s->Accents,accent) || !s->SetAccent(accent))
                skipped.Add("贴饰");
        }
        s->SetHasChanged(true);
        var cameraNote = rawCamera ? CheckCamera(view,p) : "";
        if (forPreview)
        {
            trial = new Trial((nint)s,(nint)view,agent->AddonId,Environment.TickCount64,p.BannerTimeline);
            return cameraNote + (skipped.Count == 0 ? "" : "沿用自己的" + string.Join("、",skipped));
        }
        return "已送入编辑器，请检查后手动保存。" + cameraNote +
            (skipped.Count == 0 ? "" : " 未应用 " + string.Join("、",skipped));
    }

    private static bool ValidCamera(ExportedPortraitData p)
    {
        var a = p.CameraPosition;
        var b = p.CameraTarget;
        return Finite(p) && Half.IsFinite(a.W) && Half.IsFinite(b.W)
            && (a.X != b.X || a.Y != b.Y || a.Z != b.Z);
    }

    private static void RawCamera(CharaViewPortrait* view, ExportedPortraitData p)
    {
        // Work solely on the active editor preview, leaving game-wide validation untouched.
        var a = p.CameraPosition;
        var b = p.CameraTarget;
        view->CameraPosition = new((float)a.X,(float)a.Y,(float)a.Z,view->CameraPosition.W);
        view->CameraTarget = new((float)b.X,(float)b.Y,(float)b.Z,view->CameraTarget.W);
        view->ApplyCameraPositions();
    }

    private static string CheckCamera(CharaViewPortrait* view,ExportedPortraitData p)
    {
        ExportedPortraitData read = default;
        view->ExportPortraitData(&read);
        var a = read.CameraPosition;
        var b = read.CameraTarget;
        var ok = a.X==p.CameraPosition.X && a.Y==p.CameraPosition.Y && a.Z==p.CameraPosition.Z &&
            b.X==p.CameraTarget.X && b.Y==p.CameraTarget.Y && b.Z==p.CameraTarget.Z &&
            read.CameraZoom==p.CameraZoom && read.ImageRotation==p.ImageRotation;
        var note = ok ? "镜头参数已读回一致。" : "游戏调整了部分镜头参数。";
        var error = view->GetPortraitError();
        return error == CharaViewPortrait.PortraitError.None ? note : note + $" 当前构图受限（{error}），可能无法保存。";
    }

    private static bool Finite(ExportedPortraitData p) =>
        Half.IsFinite(p.CameraPosition.X) && Half.IsFinite(p.CameraPosition.Y) && Half.IsFinite(p.CameraPosition.Z)
        && Half.IsFinite(p.CameraTarget.X) && Half.IsFinite(p.CameraTarget.Y) && Half.IsFinite(p.CameraTarget.Z)
        && Half.IsFinite(p.HeadDirection.X) && Half.IsFinite(p.HeadDirection.Y)
        && Half.IsFinite(p.EyeDirection.X) && Half.IsFinite(p.EyeDirection.Y);
}
