using Dalamud.Interface.Textures;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateAlbum;

internal sealed class Picture : IDisposable
{
    // Keep a COM reference only for the duration of the texture copy.
    private sealed class Source : IDalamudTextureWrap
    {
        private nint srv;
        public int Width { get; }
        public int Height { get; }
        public ImTextureID Handle => new(srv);
        public Source(nint view, int width, int height)
        {
            Marshal.AddRef(view);
            srv = view;
            Width = width;
            Height = height;
        }
        public IDalamudTextureWrap CreateWrapSharingLowLevelResource() => new Source(srv, Width, Height);
        public void Dispose()
        {
            var previous = Interlocked.Exchange(ref srv, 0);
            if (previous != 0) Marshal.Release(previous);
        }
    }

    public const int Width = 192, Height = 315;
    private static int pendingCopies;
    private Task<IDalamudTextureWrap>? copy;
    public bool Failed => copy == null || copy.IsCanceled || copy.IsFaulted;
    public IDalamudTextureWrap? Image => copy?.IsCompletedSuccessfully == true ? copy.Result : null;
    private string problem = "尚未采集";
    public string Problem => copy?.IsCanceled == true ? "复制已取消" :
        copy?.Exception?.GetBaseException() is { } error ? $"{error.GetType().Name} {error.Message}" : problem;

    public unsafe void Capture(ITextureProvider textures, ITextureReadbackProvider reader, Texture* t)
    {
        if (copy != null && !Failed) return;
        copy = null;
        if (t == null) { problem = "游戏尚未提供人物纹理"; return; }
        if (t->D3D11ShaderResourceView == null) { problem = "人物纹理尚未就绪"; return; }
        if (t->ActualWidth is 0 or > 4096 || t->ActualHeight is 0 or > 4096)
        {
            problem = $"纹理尺寸异常 {t->ActualWidth}×{t->ActualHeight}";
            return;
        }
        if (Volatile.Read(ref pendingCopies) >= 16) { problem = "图像队列已满"; return; }
        problem = "正在复制";
        var source = new Source((nint)t->D3D11ShaderResourceView,(int)t->ActualWidth,(int)t->ActualHeight);
        Interlocked.Increment(ref pendingCopies);
        copy = CopyAsync(textures,reader,source);
        _ = copy.ContinueWith(t => { _ = t.Exception; Interlocked.Decrement(ref pendingCopies); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // Keep the original SRV alive until the asynchronous read actually finishes.
    private static async Task<IDalamudTextureWrap> CopyAsync(ITextureProvider textures,
        ITextureReadbackProvider reader, Source source)
    {
        using (source)
        {
            try
            {
                var (spec,raw) = await reader.GetRawImageAsync(source,new TextureModificationArgs(),true)
                    .ConfigureAwait(false);
                var pixels = Resize(raw,spec.Width,spec.Height,spec.Pitch,spec.DxgiFormat);
                return await textures.CreateFromRawAsync(RawImageSpecification.Rgba32(Width,Height),pixels)
                    .ConfigureAwait(false);
            }
            catch (Exception first)
            {
                try
                {
                    return await textures.CreateFromExistingTextureAsync(source,
                        new() { NewWidth = Width, NewHeight = Height, MakeOpaque = true, DxgiFormat = 28,
                                Uv0 = System.Numerics.Vector2.Zero, Uv1 = System.Numerics.Vector2.One },true)
                        .ConfigureAwait(false);
                }
                catch (Exception second)
                {
                    throw new InvalidOperationException($"读取 {first.Message} / 转换 {second.Message}");
                }
            }
        }
    }

    internal static byte[] Resize(byte[] raw,int w,int h,int pitch,int format)
    {
        bool bgra = format is 87 or 88 or 90 or 91 or 92 or 93;
        if (!bgra && format is not (27 or 28 or 29)) throw new NotSupportedException($"DXGI {format}");
        if (w is <=0 or >4096 || h is <=0 or >4096 || pitch < w*4 || (long)pitch*h > raw.Length)
            throw new InvalidDataException("像素行长度无效");
        var output = new byte[Width*Height*4];
        for (int y=0;y<Height;y++)
        {
            int row = ((2*y+1)*h/(2*Height))*pitch;
            for (int x=0;x<Width;x++)
            {
                int src = row + ((2*x+1)*w/(2*Width))*4;
                int dst = (y*Width+x)*4;
                output[dst] = raw[src+(bgra ? 2 : 0)];
                output[dst+1] = raw[src+1];
                output[dst+2] = raw[src+(bgra ? 0 : 2)];
                output[dst+3] = 255;
            }
        }
        return output;
    }
    public void Dispose()
    {
        var pending = Interlocked.Exchange(ref copy, null);
        if (pending != null) _ = Release(pending);
    }
    private static async Task Release(Task<IDalamudTextureWrap> pending)
    {
        try { (await pending.ConfigureAwait(false)).Dispose(); }
        catch { /* A failed copy owns no output texture. */ }
    }
}

internal sealed record Plate(ushort Base, byte Top, byte Bottom, ushort[] Decorations, bool Flip);
internal sealed record Entry(string Name, string Source, ExportedPortraitData Pose, ushort? Frame,
    ushort? Accent, Plate? Design, string Details, (uint Id, string Name)[] Items)
{
    public (string Text,string? Title,uint? Id)[] Rows { get; init; } = [];
    public DateTime Time { get; } = DateTime.Now;
    public Picture Picture { get; } = new();
    public bool Star;
    public int Index;
}

public sealed unsafe partial class Plugin
{
    private readonly List<Entry> entries = [];
    private readonly Dictionary<int,(string Name,long Since)> visible = [];
    private long next;
    private Entry? retryCard;
    private long retryAfter;
    private int retryCount;
    private bool paused;
    private string warning = "";

    private static bool Ready(CharaViewPortrait* v) =>
        v != null && v->State == 6 && v->CharaViewPortraitCharacterLoaded;

    private void Update(IFramework f)
    {
        var now = Environment.TickCount64;
        if (!supported) return;
        CheckComposition();
        TickPlate(now);
        if (trial != null || selfPicture != null || snapshots.Count != 0)
        {
            if (!client.IsLoggedIn) ClearTrials();
            else UpdateSelf(now);
        }
        if (!client.IsLoggedIn && checkedCharacter != 0) ResetUnlocks();
        if (paused || now < next) return;
        next = now + 100;
        if (!client.IsLoggedIn) { visible.Clear(); retryCard = null; unlocks.Clear(); return; }
        try
        {
            var a = AgentCharaCard.Instance();
            var card = a != null && a->IsAgentActive() ? a->Data : null;
            if (card != null && !card->IsNotCreated && Ready(&card->CharaView))
            {
                var name = card->Name.ToString();
                if (Settled(20, name, card->WorldId, now))
                {
                    var d = card->PlateDesign;
                    var plate = new Plate(d.BasePlate, d.TopBorder, d.BottomBorder,
                        d.Decorations[..Math.Min((int)d.NumDecorations, d.Decorations.Length)].ToArray(),
                        card->InvertPortraitPlacement);
                    retryCount = 0;
                    retryAfter = now + 450;
                    retryCard = Add(name, "铭牌", &card->CharaView, card->PortraitData, card->BannerFrame,
                        card->BannerDecoration, plate, CardTexture(card), card->WorldId);
                }
                else if (retryCard is { } previous && now>=retryAfter && retryCount<2 &&
                    visible.TryGetValue(20,out var state) && state.Since == -1 &&
                    previous.Pose.Equals(card->PortraitData) && previous.Picture.Failed)
                {
                    retryCount++;
                    retryAfter = now+650;
                    previous.Picture.Capture(textures,reader,CardTexture(card));
                }
            }
            else { visible.Remove(20); retryCard = null; }

            var party = AgentBannerParty.Instance();
            Scan(party != null && party->IsAgentActive() ? party->Data : null, 0, now, party == null ? 0 : party->AddonId);
            var mip = AgentBannerMIP.Instance();
            Scan(mip != null && mip->IsAgentActive() ? mip->Data : null, 10, now, mip == null ? 0 : mip->AddonId);
        }
        catch (Exception e)
        {
            paused = true;
            warning = $"读取失败，已暂停记录（{e.GetType().Name}）";
        }
    }

    private static Texture* CardTexture(AgentCharaCard.Storage* card)
    {
        var t = card->PortraitTexture;
        if (t != null && t->D3D11ShaderResourceView != null) return t;
        var rt = RenderTargetManager.Instance();
        var index = card->CharaView.ClientObjectIndex;
        return rt != null && index < 8 ? rt->GetCharaViewTexture(index) : null;
    }

    private bool Settled(int slot, string name, uint world, long now)
    {
        if (string.IsNullOrWhiteSpace(name)) { visible.Remove(slot); return false; }
        var key = $"{name}@{world}";
        if (!visible.TryGetValue(slot, out var old) || old.Name != key)
        {
            visible[slot] = (key, now);
            return false;
        }
        if (old.Since == -1 || now - old.Since < 250) return false;
        visible[slot] = (key, -1);
        return true;
    }

    private void Scan(AgentBannerInterface.Storage* s, int start, long now, uint addonId)
    {
        var count = s != null
            ? Math.Min(8, s->Characters.Length) : 0;
        for (int i = 0; i < 8; i++)
        {
            if (i >= count) { visible.Remove(start+i); continue; }
            ref var c = ref s->Characters[i];
            fixed (CharaViewPortrait* view = &c.CharaView)
            {
                if (!Ready(view)) { visible.Remove(start+i); continue; }
                var name = c.Name1.ToString();
                if (string.IsNullOrWhiteSpace(name)) name = c.Name2.ToString();
                if (!Settled(start+i, name, c.WorldId, now)) continue;
                ExportedPortraitData pose = default;
                view->ExportPortraitData(&pose);
                var rt = RenderTargetManager.Instance();
                var texture = rt != null && view->ClientObjectIndex < 8
                    ? rt->GetCharaViewTexture(view->ClientObjectIndex) : null;
                (ushort? Frame, ushort? Accent) layers = default;
                try { layers = ReadLayers(addonId,texture); }
                catch { warning = "无法验证小队图层，已保留人物记录。"; }
                Add(name, start == 0 ? "小队" : "最优队员", view, pose, layers.Frame, layers.Accent, null, texture, c.WorldId);
            }
        }
    }

    private Entry? Add(string name, string source, CharaViewPortrait* view, ExportedPortraitData pose,
        ushort? frame, ushort? accent, Plate? plate, Texture* texture, uint world)
    {
        var gear = view->PortraitCharacterData;
        var entry = Describe(name, world, source, gear, pose, frame, accent, plate);
        var existing = entries.FirstOrDefault(x => x.Name == entry.Name && x.Details == entry.Details &&
            x.Source == source && x.Pose.Equals(pose));
        if (existing != null) entry = existing;
        else if (!Store(entry)) return null;
        try { entry.Picture.Capture(textures, reader, texture); }
        catch { warning = "部分缩略图不可用，仍可查看清单。"; }
        return entry;
    }

    private const int Capacity = 200;
    private int serial;

    private Entry? pendingDelete;
    private int evicted;

    private bool Store(Entry entry)
    {
        if (entries.Count >= Capacity)
        {
            var oldest = entries.FirstOrDefault(x => !x.Star && (!open || x != selected) && x != preview && x != pendingDelete && x != applying?.Owner);
            if (oldest == null) return false;
            Remove(oldest);
            evicted++;
        }
        entry.Index = ++serial;
        entries.Add(entry);
        return true;
    }

    private void Remove(Entry entry)
    {
        if (!entries.Remove(entry)) return;
        if (selected == entry) { selected = null; status = ""; }
        if (preview == entry) preview = null;
        if (pendingDelete == entry) pendingDelete = null;
        if (retryCard == entry) retryCard = null;
        Forget(entry);
        entry.Picture.Dispose();
    }

    private void Clear()
    {
        relaxComposition=false;
        EndComposition();
        StopPlate("已清空");
        plateMessage = "";
        foreach (var e in entries) e.Picture.Dispose();
        entries.Clear();
        retryCard = null;
        preview = pendingDelete = null;
        ClearTrials();
        evicted = 0;
        ResetUnlocks();
        carried.Clear();
        glamour.Clear();
        refreshAt = 0;
        selected = null;
        status = query = "";
    }
}
