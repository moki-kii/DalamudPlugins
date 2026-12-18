using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private enum Mode { Original, Self, PlateOnly }
    private Mode mode;
    private bool swapSides;
    private const int TrialCapacity = 32;
    private sealed record Snapshot(Entry Owner, Picture Image, string Note);
    private readonly List<Snapshot> snapshots = [];
    private Picture? selfPicture;
    private Snapshot? activeSnapshot;

    private void Remember(Entry owner, Picture picture, string note)
    {
        Forget(owner);
        if (snapshots.Count >= TrialCapacity) Forget(snapshots[0].Owner);
        activeSnapshot = new(owner,picture,note);
        snapshots.Add(activeSnapshot);
        selfPicture = picture;
    }

    private void Forget(Entry owner)
    {
        var index = snapshots.FindIndex(s=>ReferenceEquals(s.Owner,owner));
        if (index < 0) return;
        var old = snapshots[index];
        snapshots.RemoveAt(index);
        if (ReferenceEquals(old,activeSnapshot))
        {
            activeSnapshot = null;
            selfPicture = null;
            selfMessage = "";
        }
        old.Image.Dispose();
    }

    private void ClearTrials()
    {
        ResetSelf();
        foreach (var shot in snapshots) shot.Image.Dispose();
        snapshots.Clear();
    }

    private void Recall(Entry owner)
    {
        var index = snapshots.FindIndex(s=>ReferenceEquals(s.Owner,owner));
        if (index < 0) return;
        activeSnapshot = snapshots[index];
        snapshots.RemoveAt(index);
        snapshots.Add(activeSnapshot);
        selfPicture = activeSnapshot.Image;
        selfMessage = activeSnapshot.Note;
    }
    private string selfMessage = "";
    private record Trial(nint Editor, nint View, uint Addon, long Started, ushort Pose);
    private Trial? trial;
    private Entry? previewEntry;
    private Entry? preview
    {
        get => previewEntry;
        set
        {
            if (ReferenceEquals(previewEntry,value)) return;
            if (activeSnapshot == null && selfPicture?.Image != null && previewEntry is { } owner)
                Remember(owner,selfPicture,selfMessage);
            ResetSelf();
            previewEntry = value;
            swapSides = false;
            if (value != null) Recall(value);
        }
    }

    private void ResetSelf()
    {
        trial = null;
        if (activeSnapshot == null) selfPicture?.Dispose();
        activeSnapshot = null;
        selfPicture = null;
        selfMessage = "";
    }

    private void StartSelf(Entry e)
    {
        ResetSelf();
        try { selfMessage = Apply(e,false,true); }
        catch { EndComposition(); selfMessage = "试用中断，请取消本次编辑。"; }
    }

    private void UpdateSelf(long now)
    {
        if (trial is not { } request)
        {
            if (activeSnapshot == null && selfPicture?.Image != null && preview is { } owner)
                Remember(owner,selfPicture,selfMessage);
            return;
        }
        if (now - request.Started < 450) return;
        try
        {
            var agent = AgentBannerEditor.Instance();
            var state = agent != null && agent->IsAgentActive() ? agent->EditorState : null;
            if (state == null || (nint)state != request.Editor || agent->AddonId != request.Addon ||
                (nint)state->CharaView != request.View || state->CloseDialogAddonId != 0)
            {
                trial = null;
                selfMessage = "编辑器已关闭或切换，请重新生成。";
                return;
            }
            var view = state->CharaView;
            if (now - request.Started > 4000)
            {
                trial = null;
                selfMessage = "未能确认动作或取得人物纹理，请检查编辑器后重试。";
                return;
            }
            if (!Ready(view) || view->ClientObjectIndex >= 8) return;
            ExportedPortraitData actual = default;
            view->ExportPortraitData(&actual);
            if (actual.BannerTimeline != request.Pose) return;
            var rt = RenderTargetManager.Instance();
            if (rt == null) return;
            var texture = rt->GetCharaViewTexture(view->ClientObjectIndex);
            if (texture == null || texture->D3D11ShaderResourceView == null) return;
            selfPicture = new Picture();
            selfPicture.Capture(textures,reader,texture);
            trial = null;
        }
        catch
        {
            ResetSelf();
            selfMessage = "无法读取编辑器画面，请取消本次编辑。";
        }
    }
}
