using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using WeiyueSearch.Core;
using WeiyueSearch.Services;

namespace WeiyueSearch.UI;

/// <summary>The plugin's only window: dual-pane search on the left, market details on the right.</summary>
public sealed class MainWindow : Window, IDisposable
{
    private const int MaxVisibleHits = 200;
    private const float RowStride = 48f;
    private const float RowVisualHeight = 44f;
    private const float ColumnGap = 14f;
    private static readonly TimeSpan PriceDebounce = TimeSpan.FromMilliseconds(220);

    // Neutral dark slate with warm gold for prices/actions and mint for selection/live state.
    private static readonly Vector4 TextPrimary = Hex(0xEAF0F6);
    private static readonly Vector4 TextSecondary = Hex(0xAEBDCA);
    private static readonly Vector4 Muted = Hex(0x7F90A1);
    private static readonly Vector4 Gold = Hex(0xF4C96B);
    private static readonly Vector4 GoldBright = Hex(0xFFE0A0);
    private static readonly Vector4 GoldDeep = Hex(0xD6A34D);
    private static readonly Vector4 Teal = Hex(0x67D8CD);
    private static readonly Vector4 Green = Hex(0x7AD9A6);
    private static readonly Vector4 Red = Hex(0xFF8D8D);
    private static readonly Vector4 Warning = Hex(0xF3BC72);
    private static readonly Vector4 RarityGreen = Hex(0x8EDB9A);
    private static readonly Vector4 RarityBlue = Hex(0x82C5FF);
    private static readonly Vector4 RarityPurple = Hex(0xD3A6FF);
    private static readonly Vector4 PanelBg = Hex(0x161C24);
    private static readonly Vector4 ChildBg = Hex(0x121820);
    private static readonly Vector4 CardBg = Hex(0x1B2430);
    private static readonly Vector4 CardBorder = Hex(0x2D3B4C);
    private static readonly Vector4 GoldCardBg = Hex(0x262317);
    private static readonly Vector4 GoldCardBorder = Hex(0x5B4B26);
    private static readonly Vector4 ErrorCardBg = Hex(0x2B1C20);
    private static readonly Vector4 ErrorCardBorder = Hex(0x60383F);

    private enum PriceViewMode
    {
        Default,
        Server,
    }

    private enum RightPage
    {
        Search,
        Prices,
        Wiki,
    }

    private readonly PluginServices services;
    private readonly Task<SearchIndex> index;
    private readonly WorldDirectory worlds;
    private readonly UniversalisClient universalis;
    private readonly Task<ItemWiki> wiki;
    private readonly MapMarkerService mapMarkers;
    private readonly Configuration configuration;
    private readonly Dictionary<uint, ItemRecord> itemsById;
    private readonly Dictionary<ushort, ISharedImmediateTexture?> iconCache = new();

    private CancellationTokenSource? searchCts;
    private Task<SearchResponse>? searchTask;
    private string? searchError;
    private string query = string.Empty;
    private string indexedQuery = "\0";
    private IReadOnlyList<SearchHit> hits = Array.Empty<SearchHit>();
    private int totalMatches;
    private uint? selectedId;
    private ItemRecord? selectedItem;
    private int homeWorldId;
    private bool focusInput;
    private bool scrollToSelected;
    private bool scrollPriceToTop;
    private bool disposed;
    private uint? pendingJumpItemId;
    private bool wikiMakingExpanded;
    private bool wikiUsingExpanded;
    private readonly HashSet<string> expandedSourceKinds = new(StringComparer.Ordinal);
    private int wikiLinkSerial;
    private readonly ItemNavigationHistory wikiHistory = new();
    private RightPage rightPage = RightPage.Search;

    private string? feedbackText;
    private Vector4 feedbackColor = Green;
    private DateTime feedbackUntilUtc;

    private PriceViewMode viewMode = PriceViewMode.Default;
    private int customWorldId;
    private WorldInfo? worldTarget;
    private DefaultPrices? defaultPrices;
    private string? defaultError;
    private WorldQuote? worldQuote;
    private string? worldError;
    private bool priceLoading;
    private DateTime? pricesFetchedAt;
    private CancellationTokenSource? priceCts;
    private Task<DefaultPrices>? defaultTask;
    private Task<WorldQuote?>? worldTask;
    private bool defaultRequestPending;
    private DateTime defaultRequestDueUtc;
    private uint pendingDefaultItemId;
    private bool? detailHqFilter;
    private ListingQuote? listingQuote;
    private string? listingError;
    private bool listingLoading;
    private DateTime? listingFetchedAt;
    private CancellationTokenSource? listingCts;
    private Task<ListingQuote?>? listingTask;
    private WorldInfo? detailWorldTarget;
    private float pricePanelWidth;
    private bool resizingPricePanel;
    private bool pricePanelWidthDirty;
    private bool pricePanelResetGesture;
    private float pricePanelDragStartMouseX;
    private float pricePanelDragStartWidth;

    public MainWindow(
        PluginServices services,
        Task<SearchIndex> index,
        IEnumerable<ItemRecord> items,
        WorldDirectory worlds,
        UniversalisClient universalis,
        Task<ItemWiki> wiki,
        MapMarkerService mapMarkers,
        Configuration configuration)
        : base("卫月速搜##WeiyueSearchMain", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.services = services;
        this.index = index;
        this.worlds = worlds;
        this.universalis = universalis;
        this.wiki = wiki;
        this.mapMarkers = mapMarkers;
        this.configuration = configuration;
        this.itemsById = items.ToDictionary(item => item.Id);
        this.pricePanelWidth = configuration.PricePanelWidth;

        this.Size = new Vector2(1160f, 780f);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.focusInput = true;
    }

    public bool IsCapturingHotkey { get; private set; }

    public void OpenSearch()
    {
        this.IsOpen = true;
        this.focusInput = true;
    }

    public void ToggleSearch()
    {
        if (this.IsOpen)
        {
            this.IsOpen = false;
            this.CancelHotkeyCapture();
        }
        else
        {
            this.OpenSearch();
        }
    }

    public void CancelHotkeyCapture() => this.IsCapturingHotkey = false;

    public void CompleteHotkeyCapture(HotkeyConfig captured)
    {
        this.configuration.Hotkey = HotkeyLogic.Sanitize(captured);
        this.IsCapturingHotkey = false;
        this.SetFeedback($"热键已设置为 {HotkeyLogic.Format(this.configuration.Hotkey)}", Green, 4);
    }

    private void BeginHotkeyCapture()
    {
        this.IsCapturingHotkey = true;
        this.feedbackText = null;
    }

    public override void Draw()
    {
        if (this.disposed)
            return;

        var styleVars = 0;
        var styleColors = 0;
        try
        {
            PushStyles(ref styleVars, ref styleColors);
            this.PollPriceTasks();

            var currentHome = (int)(this.services.Objects.LocalPlayer?.CurrentWorld.RowId ?? 0);
            if (currentHome != this.homeWorldId)
            {
                this.homeWorldId = currentHome;
                if (this.viewMode == PriceViewMode.Default && this.selectedItem is { Marketable: true })
                    this.StartDefaultRequest(force: false, keepExisting: false);
            }

            this.DrawHeader();
            this.DrawSearchBar();
            this.UpdateSearchResults();
            this.HandleKeyboard();
            this.DrawPanes();
        }
        finally
        {
            if (styleColors > 0)
                ImGui.PopStyleColor(styleColors);
            if (styleVars > 0)
                ImGui.PopStyleVar(styleVars);
        }
    }

    private static void PushStyles(ref int vars, ref int colors)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(11f, 8f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 8f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12f);
        vars += 7;

        ImGui.PushStyleColor(ImGuiCol.Text, TextPrimary);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, Muted);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Hex(0x10161E));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Hex(0x172230));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Hex(0x1A2938));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ChildBg);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, Hex(0x1A222D));
        ImGui.PushStyleColor(ImGuiCol.Border, CardBorder);
        ImGui.PushStyleColor(ImGuiCol.Button, Hex(0x233446));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Hex(0x2D485E));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Hex(0x385D78));
        ImGui.PushStyleColor(ImGuiCol.Header, Hex(0x203C4A));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Hex(0x2B5265));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, Hex(0x35647B));
        ImGui.PushStyleColor(ImGuiCol.Separator, Hex(0x2A3544));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, Hex(0x334355));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, Hex(0x435A71));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, Hex(0x55718C));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Gold);
        colors += 20;
    }

    private void DrawHeader()
    {
        var start = ImGui.GetCursorPos();
        var contentRight = start.X + ImGui.GetContentRegionAvail().X;
        ImGui.TextColored(Gold, "卫月速搜");
        ImGui.SameLine(0f, 8f);
        ImGui.TextColored(Muted, "WEIYUE SEARCH");
        var titleRight = start.X + ImGui.CalcTextSize("卫月速搜").X + 8f + ImGui.CalcTextSize("WEIYUE SEARCH").X;
        var right = contentRight;

        if (this.IsCapturingHotkey)
        {
            var captureHint = "请按新的键盘或鼠标按键…（Esc 取消）";
            var captureWidth = ImGui.CalcTextSize(captureHint).X;
            var captureX = Math.Max(titleRight + 14f, right - captureWidth);
            ImGui.SameLine(captureX - start.X);
            ImGui.TextColored(Warning, captureHint);
            return;
        }

        const float settingsWidth = 88f;
        var settingsX = right - settingsWidth;
        ImGui.SameLine(settingsX - start.X);
        if (ImGui.Button("设置热键##hotkey_settings", new Vector2(settingsWidth, 0f)))
            this.BeginHotkeyCapture();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "点击后按下新的键盘或鼠标按键，可同时按住 Ctrl / Alt / Shift / Win。\n" +
                "按 Esc 取消。支持鼠标左/右/中键和两个侧键；\n" +
                "左键会与点击界面冲突，推荐右键、中键、侧键或键盘组合键。");
        }
        right = settingsX - 16f;

        var hint = "↑↓ 选择 · 双击 /isearch";
        var hintWidth = ImGui.CalcTextSize(hint).X;
        var hintX = right - hintWidth;
        if (hintX > titleRight + 12f)
        {
            ImGui.SameLine(hintX - start.X);
            ImGui.TextColored(TextSecondary, hint);
            right = hintX - 16f;
        }

        var summon = $"呼出 {HotkeyLogic.Format(this.configuration.Hotkey)}";
        var summonWidth = ImGui.CalcTextSize(summon).X;
        var summonX = right - summonWidth;
        if (summonX > titleRight + 12f)
        {
            ImGui.SameLine(summonX - start.X);
            ImGui.TextColored(Gold, summon);
        }
    }

    private void DrawSearchBar()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var hasQuery = this.query.Length > 0;
        const float clearWidth = 66f;
        var inputWidth = hasQuery ? width - clearWidth - 8f : width;

        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(14f, 11f));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Hex(0x101720));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Hex(0x15202C));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Hex(0x172534));
        ImGui.PushStyleColor(ImGuiCol.Border, Hex(0x2C3B4D));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        if (this.focusInput)
        {
            ImGui.SetKeyboardFocusHere();
            this.focusInput = false;
        }

        ImGui.SetNextItemWidth(inputWidth);
        if (ImGui.InputTextWithHint(
            "##item_search",
            "输入汉字、完整拼音或首字母缩写，例如：传送券 / chuansongquan / csq",
            ref this.query,
            96,
            ImGuiInputTextFlags.None))
            this.pendingJumpItemId = null;
        // DrawSearchBar pushes FramePadding and FrameBorderSize; both must be popped.
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(4);

        if (hasQuery)
        {
            ImGui.SameLine();
            if (ImGui.Button("清空", new Vector2(clearWidth, ImGui.GetFrameHeight())))
            {
                this.pendingJumpItemId = null;
                this.query = string.Empty;
                this.focusInput = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("清空搜索内容");
        }
    }

    private void UpdateSearchResults()
    {
        if (!string.Equals(this.indexedQuery, this.query, StringComparison.Ordinal))
        {
            this.CancelSearch();
            this.indexedQuery = this.query;
            this.searchError = null;
            var text = this.query;
            if (!string.IsNullOrWhiteSpace(text))
            {
                this.hits = Array.Empty<SearchHit>();
                this.totalMatches = 0;
                this.searchCts = new CancellationTokenSource();
                this.searchTask = SearchIndex.SearchAsync(this.index, text, MaxVisibleHits, this.searchCts.Token);
                return;
            }
        }
        else if (this.searchTask is not { IsCompleted: true })
            return;

        var response = SearchResponse.Empty;
        if (this.searchTask is { } task)
        {
            if (task.IsCompletedSuccessfully)
                response = task.Result;
            else
            {
                this.searchError = "搜索失败，请检查插件资源或重新加载插件。";
                if (task.Exception != null)
                    this.services.Log.Error(task.Exception, "Item search failed.");
            }
            this.searchTask = null;
            this.searchCts?.Dispose();
            this.searchCts = null;
        }
        this.hits = response.Hits;
        this.totalMatches = response.TotalMatches;

        var jumpId = this.pendingJumpItemId;
        this.pendingJumpItemId = null;
        if (jumpId.HasValue)
        {
            ItemRecord? target = null;
            foreach (var hit in this.hits)
            {
                if (hit.Item.Id == jumpId.Value)
                {
                    target = hit.Item;
                    break;
                }
            }
            if (target == null)
                this.itemsById.TryGetValue(jumpId.Value, out target);
            if (target != null)
            {
                this.rightPage = RightPage.Wiki;
                this.SelectItem(target);
                this.scrollToSelected = true;
                return;
            }
        }

        // A normal edit/selection is a fresh search context; only wiki jumps and Back keep the stack.
        this.wikiHistory.Clear();
        this.rightPage = RightPage.Search;
        if (this.hits.Count == 0)
        {
            this.SelectItem(null);
        }
        else if (this.selectedId == null || !this.hits.Any(hit => hit.Item.Id == this.selectedId))
        {
            this.SelectItem(this.hits[0].Item);
        }
        this.scrollToSelected = true;
    }

    private void CancelSearch()
    {
        this.searchCts?.Cancel();
        this.searchCts?.Dispose();
        this.searchCts = null;
        this.searchTask = null;
    }

    private void HandleKeyboard()
    {
        if (this.searchTask != null || !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            return;

        if (this.hits.Count > 0)
        {
            var step = 0;
            if (ImGui.IsKeyPressed(ImGuiKey.DownArrow, true))
                step = 1;
            else if (ImGui.IsKeyPressed(ImGuiKey.UpArrow, true))
                step = -1;
            else if (ImGui.IsKeyPressed(ImGuiKey.PageDown, true))
                step = 8;
            else if (ImGui.IsKeyPressed(ImGuiKey.PageUp, true))
                step = -8;

            if (step != 0)
                this.MoveSelection(step);

        }

        if (ImGui.IsKeyPressed(ImGuiKey.F5) && this.selectedItem is { Marketable: true })
            this.RefreshPrice();
    }

    private void MoveSelection(int delta)
    {
        if (this.hits.Count == 0)
            return;
        var current = 0;
        for (var i = 0; i < this.hits.Count; i++)
        {
            if (this.hits[i].Item.Id == this.selectedId)
            {
                current = i;
                break;
            }
        }

        var next = Math.Clamp(current + delta, 0, this.hits.Count - 1);
        if (next == current)
            return;
        this.SelectFromList(this.hits[next].Item);
        this.scrollToSelected = true;
    }

    private void SelectFromList(ItemRecord item)
    {
        // Choosing from the result list is a deliberate new context, unlike Back or
        // an encyclopedia link. Keep the active tab, but do not offer stale Back steps.
        if (item.Id != this.selectedItem?.Id)
            this.wikiHistory.Clear();
        this.SelectItem(item);
    }

    private void SelectItem(ItemRecord? item)
    {
        var changed = item?.Id != this.selectedItem?.Id;
        this.selectedItem = item;
        this.selectedId = item?.Id;
        if (!changed)
            return;

        this.wikiMakingExpanded = false;
        this.wikiUsingExpanded = false;
        this.expandedSourceKinds.Clear();
        this.scrollPriceToTop = true;
        this.feedbackText = null;
        this.CancelPriceRequest();
        this.defaultPrices = null;
        this.defaultError = null;
        this.worldQuote = null;
        this.worldError = null;
        this.worldTarget = null;
        this.viewMode = PriceViewMode.Default;
        this.priceLoading = false;
        this.pricesFetchedAt = null;
        this.ResetDetailState();
        if (item is { Marketable: true })
            this.ScheduleDefaultRequest(item);
    }

    private void DrawPanes()
    {
        var area = ImGui.GetContentRegionAvail();
        if (area.X < 40f || area.Y < 80f)
            return;

        var rightWidth = PanelLayout.ResolveRightWidth(area.X, this.pricePanelWidth);
        var leftWidth = Math.Max(0f, area.X - rightWidth - ColumnGap);
        var origin = ImGui.GetCursorPos();
        var screenOrigin = ImGui.GetCursorScreenPos();
        var headerHeight = ImGui.GetTextLineHeight() + 4f;

        ImGui.TextColored(Teal, "物品");
        var countText = string.IsNullOrWhiteSpace(this.query)
            ? "输入关键词开始搜索"
            : this.searchTask != null ? "正在搜索…"
            : this.totalMatches > this.hits.Count
                ? $"显示前 {this.hits.Count} 个，共 {this.totalMatches} 个匹配"
                : $"找到 {this.hits.Count} 个匹配";
        // 左栏可以缩到最小宽度，计数过长时截断，避免压到右栏标题。
        countText = FitText(countText, Math.Max(20f, leftWidth - 58f));
        var countWidth = ImGui.CalcTextSize(countText).X;
        ImGui.SameLine(Math.Max(origin.X + 58f, origin.X + leftWidth - countWidth));
        ImGui.TextColored(Muted, countText);

        ImGui.SetCursorPos(new Vector2(origin.X + leftWidth + ColumnGap, origin.Y));
        ImGui.TextColored(Gold, "价格与百科");
        var tag = "报价 · 明细 · 百科";
        var tagWidth = ImGui.CalcTextSize(tag).X;
        var rightOriginX = origin.X + leftWidth + ColumnGap;
        var rightTitleWidth = ImGui.CalcTextSize("价格与百科").X;
        // 右栏较窄时让出空间，优先保证标题完整，避免副标题叠字。
        if (area.X - tagWidth >= rightOriginX + rightTitleWidth + 14f)
        {
            ImGui.SameLine(origin.X + area.X - tagWidth);
            ImGui.TextColored(Muted, tag);
        }

        ImGui.SetCursorPos(new Vector2(origin.X, origin.Y + headerHeight + 4f));
        var paneHeight = ImGui.GetContentRegionAvail().Y;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
        ImGui.BeginChild("##results_panel", new Vector2(leftWidth, paneHeight), true, ImGuiWindowFlags.None);
        this.DrawResultsPanel(leftWidth);
        ImGui.EndChild();
        ImGui.PopStyleColor();

        // 分栏手柄位于两栏之间的缝隙上：向左拖动加宽右栏，向右拖动收窄。
        ImGui.SetCursorPos(new Vector2(origin.X + leftWidth, origin.Y + headerHeight + 4f));
        var splitterMin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##price_pane_splitter", new Vector2(ColumnGap, paneHeight));
        var splitterHovered = ImGui.IsItemHovered();
        var splitterActive = ImGui.IsItemActive();
        if (splitterHovered || splitterActive)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);

        if (splitterHovered && !splitterActive && !this.resizingPricePanel)
            ImGui.SetTooltip("拖动调整左右两栏宽度 · 双击恢复默认宽度");

        if (splitterActive && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && !this.pricePanelResetGesture)
        {
            this.pricePanelResetGesture = true;
            this.pricePanelWidth = 0f;
            this.configuration.PricePanelWidth = 0f;
            this.pricePanelWidthDirty = true;
            rightWidth = PanelLayout.ResolveRightWidth(area.X, 0f);
            leftWidth = Math.Max(0f, area.X - rightWidth - ColumnGap);
        }
        else if (this.pricePanelResetGesture)
        {
            if (!splitterActive)
            {
                this.pricePanelResetGesture = false;
                this.resizingPricePanel = false;
                if (this.pricePanelWidthDirty)
                {
                    this.pricePanelWidthDirty = false;
                    this.SavePanelWidth();
                }
            }
        }
        else if (splitterActive)
        {
            if (!this.resizingPricePanel)
            {
                this.resizingPricePanel = true;
                this.pricePanelDragStartMouseX = ImGui.GetMousePos().X;
                this.pricePanelDragStartWidth = rightWidth;
            }

            var deltaX = ImGui.GetMousePos().X - this.pricePanelDragStartMouseX;
            var requestedWidth = this.pricePanelDragStartWidth - deltaX;
            var nextWidth = PanelLayout.ClampRightWidth(area.X, requestedWidth);
            if (Math.Abs(nextWidth - rightWidth) > 0.01f)
            {
                rightWidth = nextWidth;
                leftWidth = Math.Max(0f, area.X - rightWidth - ColumnGap);
                this.pricePanelWidth = rightWidth;
                this.configuration.PricePanelWidth = rightWidth;
                this.pricePanelWidthDirty = true;
            }
        }
        else if (this.resizingPricePanel)
        {
            this.resizingPricePanel = false;
            if (this.pricePanelWidthDirty)
            {
                this.pricePanelWidthDirty = false;
                this.SavePanelWidth();
            }
        }

        // DrawList 只接受屏幕坐标：origin 是窗口内局部坐标，不能直接拿来画手柄。
        // 拖动时左右宽度已在同一帧更新，因此用 screenOrigin 加最新宽度，避免手柄位置滞后或画到窗口左侧。
        var splitterDrawX = screenOrigin.X + leftWidth;
        var splitterCenterX = splitterDrawX + ColumnGap * 0.5f;
        var parentDrawList = ImGui.GetWindowDrawList();
        var gripColor = splitterActive ? Gold : splitterHovered ? Teal : new Vector4(Gold.X, Gold.Y, Gold.Z, 0.52f);
        if (splitterHovered || splitterActive)
        {
            parentDrawList.AddRectFilled(
                new Vector2(splitterDrawX + 1f, splitterMin.Y + 3f),
                new Vector2(splitterDrawX + ColumnGap - 1f, splitterMin.Y + paneHeight - 3f),
                Col(new Vector4(Teal.X, Teal.Y, Teal.Z, 0.12f)),
                6f);
        }
        var gripHeight = splitterHovered || splitterActive ? 54f : 38f;
        var gripCenterY = splitterMin.Y + paneHeight * 0.5f;
        parentDrawList.AddRectFilled(
            new Vector2(splitterCenterX - 1.5f, gripCenterY - gripHeight * 0.5f),
            new Vector2(splitterCenterX + 1.5f, gripCenterY + gripHeight * 0.5f),
            Col(gripColor),
            1.5f);

        ImGui.SetCursorPos(new Vector2(origin.X + leftWidth + ColumnGap, origin.Y + headerHeight + 4f));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
        ImGui.BeginChild("##price_panel", new Vector2(rightWidth, paneHeight), true, ImGuiWindowFlags.None);
        if (this.scrollPriceToTop)
        {
            this.scrollPriceToTop = false;
            ImGui.SetScrollY(0f);
        }
        this.DrawPricePanel(rightWidth);
        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private void DrawResultsPanel(float outerWidth)
    {
        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos();

        if (string.IsNullOrWhiteSpace(this.query))
        {
            DrawSearchEmptyState(dl, origin, width, ImGui.GetContentRegionAvail().Y);
            return;
        }

        if (this.hits.Count == 0)
        {
            var centerY = origin.Y + Math.Min(120f, ImGui.GetContentRegionAvail().Y * 0.24f);
            if (this.searchTask != null || this.searchError != null)
            {
                DrawCentered(dl, origin.X, width, centerY, this.searchError ?? "正在搜索…", TextPrimary);
                return;
            }
            DrawCentered(dl, origin.X, width, centerY, "没有找到相关物品", TextPrimary);
            DrawCentered(dl, origin.X, width, centerY + 28f, "试试减少字数、换成全拼，或检查首字母是否对应。", Muted);
            DrawCentered(dl, origin.X, width, centerY + 52f, "也可以直接输入游戏内的物品名称。", Muted);
            return;
        }

        if (this.scrollToSelected)
        {
            this.scrollToSelected = false;
            var index = -1;
            for (var i = 0; i < this.hits.Count; i++)
            {
                if (this.hits[i].Item.Id == this.selectedId)
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                var viewHeight = ImGui.GetWindowHeight() - ImGui.GetStyle().WindowPadding.Y * 2f;
                var target = Math.Max(0f, index * RowStride - (viewHeight - RowStride) * 0.45f);
                ImGui.SetScrollY(target);
            }
        }

        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        for (var i = 0; i < this.hits.Count; i++)
        {
            DrawResultRow(dl, this.hits[i].Item, i, width);
        }
        ImGui.PopStyleVar();
        _ = outerWidth;
    }

    private void DrawResultRow(ImDrawListPtr dl, ItemRecord item, int index, float width)
    {
        var rowMin = ImGui.GetCursorScreenPos();
        var hovered = ImGui.InvisibleButton($"##result_{item.Id}", new Vector2(width, RowStride));
        if (!ImGui.IsItemVisible()) return;
        hovered = ImGui.IsItemHovered();
        var clicked = ImGui.IsItemClicked(ImGuiMouseButton.Left);
        var selected = this.selectedId == item.Id;
        if (clicked)
        {
            var doubleClick = ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
            if (!selected)
                this.SelectFromList(item);
            if (doubleClick)
                this.SendISearch(item);
        }

        var boxMin = new Vector2(rowMin.X, rowMin.Y + 2f);
        var boxMax = new Vector2(rowMin.X + width, rowMin.Y + 2f + RowVisualHeight);
        if (selected)
        {
            dl.AddRectFilled(boxMin, boxMax, Col(new Vector4(Teal.X, Teal.Y, Teal.Z, 0.14f)), 8f);
            dl.AddRectFilled(boxMin, new Vector2(boxMin.X + 3f, boxMax.Y), Col(Teal), 2f);
        }
        else if (hovered)
        {
            dl.AddRectFilled(boxMin, boxMax, Col(new Vector4(1f, 1f, 1f, 0.055f)), 8f);
        }

        var iconMin = new Vector2(rowMin.X + 10f, rowMin.Y + (RowStride - 34f) * 0.5f);
        DrawGameIcon(dl, item, iconMin, new Vector2(34f, 34f), 7f);

        var tracker = this.services.Storage;
        StockCounts live = default, saved = default;
        if (tracker.Ready)
        {
            foreach (var entry in tracker.Live) live += entry.Lookup(item.Id);
            foreach (var entry in tracker.Cache.Locations.Values) saved += entry.Lookup(item.Id);
        }
        var owned = live.Any || saved.Any;
        var nameX = iconMin.X + 34f + 11f;
        var available = width - (nameX - rowMin.X) - 26f;
        var idText = live.Any ? $"持有 {live.Format(true)}" :
            saved.Any ? $"记录 {saved.Format(true)}" : $"#{item.Id}";
        // Never colour historical qualities as live when both sources match.
        var extra = live.Any && saved.Any ? " +记录" : "";
        var extraWidth = ImGui.CalcTextSize(extra).X;
        if (owned && ImGui.CalcTextSize(idText).X + extraWidth > available * 0.58f)
            idText = live.Any ? "持有" : "有记录";
        if (ImGui.CalcTextSize(idText).X + extraWidth > available - 40f)
        {
            extra = "";
            extraWidth = 0;
            if (owned) idText = live.Any ? "有" : "存";
        }
        var idWidth = ImGui.CalcTextSize(idText).X + extraWidth;
        var maxNameWidth = Math.Max(40f, width - (nameX - rowMin.X) - idWidth - 26f);
        var name = FitText(item.Name, maxNameWidth);
        var textY = rowMin.Y + (RowStride - ImGui.GetTextLineHeight()) * 0.5f;
        var nameColor = selected ? TextPrimary : RarityColor(item.Rarity);
        dl.AddText(new Vector2(nameX, textY), Col(nameColor), name);
        dl.AddText(new Vector2(rowMin.X + width - idWidth - 12f, textY), Col(live.Any ? Green : saved.Any ? Gold : selected ? TextSecondary : Muted), idText);

        if (extraWidth > 0)
            dl.AddText(new Vector2(rowMin.X + width - extraWidth - 12f, textY), Col(Gold), extra);

        if (hovered)
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(Gold, item.Name);
            ImGui.TextColored(Muted, $"物品 ID {item.Id}  ·  {(item.Marketable ? "可交易" : "不可上架")}");
            if (owned) DrawStorageMatches(tracker, item.Id, false);
            ImGui.TextColored(TextSecondary, "单击查看价格、获取途径与制作  ·  双击执行 /isearch");
            ImGui.EndTooltip();
        }

        _ = index;
    }

    private void DrawSearchEmptyState(ImDrawListPtr dl, Vector2 origin, float width, float height)
    {
        var cy = origin.Y + Math.Min(116f, height * 0.24f);
        var circle = new Vector2(origin.X + width * 0.5f, cy);
        dl.AddCircleFilled(circle, 34f, Col(Hex(0x1C3038)), 48);
        dl.AddCircle(circle, 34f, Col(new Vector4(Teal.X, Teal.Y, Teal.Z, 0.45f)), 48, 1.5f);
        var glyph = "搜";
        var glyphSize = ImGui.CalcTextSize(glyph);
        dl.AddText(circle - glyphSize * 0.5f, Col(Gold), glyph);

        DrawCentered(dl, origin.X, width, cy + 56f, "输入任意线索，找到想要的物品", TextPrimary);
        DrawCentered(dl, origin.X, width, cy + 84f, "汉字  ·  完整拼音  ·  拼音首字母缩写", TextSecondary);
        DrawCentered(dl, origin.X, width, cy + 114f, "例如：传送券 / chuansongquan / csq", Muted);
        if (height > 300f)
        {
            DrawCentered(dl, origin.X, width, origin.Y + height - 42f, "支持多音字与常见游戏物品名，最多显示前 200 个结果", Muted);
        }
    }

    private void DrawPricePanel(float outerWidth)
    {
        _ = outerWidth;
        var item = this.selectedItem;
        var width = ImGui.GetContentRegionAvail().X;
        if (item == null || this.searchTask != null)
        {
            DrawPriceEmptyState(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), width, ImGui.GetContentRegionAvail().Y);
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        this.DrawItemHeader(dl, item);
        this.DrawStorage(item.Id);
        this.DrawCommandButton(item);
        this.DrawFeedback();
        this.DrawPageTabs();

        switch (this.rightPage)
        {
            case RightPage.Prices:
                this.DrawPriceDetails(item);
                break;
            case RightPage.Wiki:
                this.DrawWiki(item);
                break;
            default:
                this.DrawSearchOverview(item);
                break;
        }
    }

    private static readonly string[] PageLabels = { "1 搜索报价", "2 价格明细", "3 内置百科" };

    private void DrawPageTabs()
    {
        var width = ImGui.GetContentRegionAvail().X;
        const float gap = 6f;
        var tabWidth = Math.Max(58f, (width - gap * 2f) / 3f);
        var labels = PageLabels;
        for (var i = 0; i < labels.Length; i++)
        {
            var active = (int)this.rightPage == i;
            if (i > 0)
                ImGui.SameLine(0f, gap);
            ImGui.PushStyleColor(ImGuiCol.Button, active ? GoldDeep : Hex(0x202C3A));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, active ? Gold : Hex(0x2D4356));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, active ? Hex(0xE9B85A) : Hex(0x38546B));
            ImGui.PushStyleColor(ImGuiCol.Text, active ? Hex(0x15191F) : TextSecondary);
            if (ImGui.Button($"{labels[i]}##right_page_{i}", new Vector2(tabWidth, 34f)))
                this.rightPage = (RightPage)i;
            ImGui.PopStyleColor(4);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(i switch
                {
                    0 => "第一页：本服与国服最低价速览",
                    1 => "第二页：各服务器在售数量与单价明细",
                    _ => "第三页：获取途径、地图标记与制作配方",
                });
            }
        }
        ImGui.Spacing();
    }

    private void DrawSearchOverview(ItemRecord item)
    {
        if (!item.Marketable)
        {
            this.DrawMessageCard(
                "无法上架的物品",
                TextSecondary,
                "该物品无法在玩家市场交易，因此没有 Universalis 报价。\n仍可在「3 内置百科」查看获取途径与制作配方，或点击上方按钮在游戏内搜索。",
                TextSecondary,
                CardBg,
                CardBorder);
            return;
        }

        this.DrawPriceControls(item);
        if (this.viewMode == PriceViewMode.Default)
            this.DrawDefaultPrices(item);
        else
            this.DrawServerPrice(item);

        ImGui.TextColored(Muted, "第一页只显示最低价；完整挂单请切换到「2 价格明细」");
        ImGui.TextColored(Muted, "报价缓存约 60 秒 · Universalis 挂单价不含交易税");
    }

    private void DrawBackButton()
    {
        var previous = this.wikiHistory.Previous;
        if (previous == null)
            return;
        var name = this.itemsById.TryGetValue(previous.Value.ItemId, out var record)
            ? record.Name
            : $"物品 #{previous.Value.ItemId}";
        var label = $"← 返回 {FitText(name, Math.Max(80f, ImGui.GetContentRegionAvail().X - 116f))}##wiki_back";
        if (ImGui.Button(label, new Vector2(ImGui.GetContentRegionAvail().X, 32f)))
            this.GoBack();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"返回上一件物品（百科跳转记录共 {this.wikiHistory.Count} 条）");
    }

    private void GoBack()
    {
        var previous = this.wikiHistory.Pop();
        if (previous == null)
            return;
        this.query = previous.Value.Query;
        this.indexedQuery = "\0";
        this.pendingJumpItemId = previous.Value.ItemId;
        this.focusInput = false;
        this.rightPage = RightPage.Wiki;
        this.scrollToSelected = true;
        this.scrollPriceToTop = true;
    }

    private void DrawPriceDetails(ItemRecord item)
    {
        if (!item.Marketable)
        {
            this.DrawMessageCard(
                "无需查询价格明细",
                TextSecondary,
                "该物品不可上架，没有挂单记录。\n请前往「3 内置百科」查看获取途径与配方。",
                TextSecondary,
                CardBg,
                CardBorder);
            return;
        }

        if (this.listingFetchedAt == null && this.listingQuote == null && !this.listingLoading && this.listingError == null)
            this.StartListingRequest(force: false, keepExisting: false);

        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.TextColored(Gold, "价格明细");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextColored(Muted, "可按国服全服查看，也可只看某一个服务器。");
        ImGui.PopTextWrapPos();

        // 第二页有独立的服务器选择，不跟随第一页的报价服务器；新物品默认回到国服全服。
        const float detailRefreshWidth = 70f;
        var detailPickerWidth = Math.Max(120f, width - detailRefreshWidth - 8f);
        var detailPreview = this.detailWorldTarget == null
            ? "国服全服 · 所有服务器"
            : $"{this.detailWorldTarget.Name} · {WorldDirectory.RegionLabel(this.detailWorldTarget.Region)}";
        ImGui.SetNextItemWidth(detailPickerWidth);
        if (ImGui.BeginCombo("##detail_server_picker", detailPreview, ImGuiComboFlags.None))
        {
            if (ImGui.Selectable("国服全服（所有服务器）##detail_world_all", this.detailWorldTarget == null))
                this.SelectDetailWorld(null);
            ImGui.Separator();
            foreach (var dc in this.worlds.DataCenters)
            {
                if (dc.Region != WorldDirectory.ChinaRegion)
                    continue;
                ImGui.TextDisabled($"{WorldDirectory.RegionLabel(dc.Region)} · {dc.Name}");
                foreach (var world in dc.Worlds)
                {
                    var selected = this.detailWorldTarget?.Id == world.Id;
                    if (ImGui.Selectable($"{world.Name}##detail_world_{world.Id}", selected))
                        this.SelectDetailWorld(world);
                }
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("默认展示国服全服挂单；选择具体服务器后只查询该服。\n这里的选择与第一页的报价服务器互不影响。");
        ImGui.SameLine();
        if (this.listingLoading)
            ImGui.BeginDisabled();
        if (ImGui.Button("刷新##detail_refresh", new Vector2(detailRefreshWidth, ImGui.GetFrameHeight())))
            this.StartListingRequest(force: true, keepExisting: this.listingQuote != null);
        if (this.listingLoading)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("跳过明细缓存，重新从 Universalis 获取当前范围的挂单（F5）");

        if (item.CanBeHq)
        {
            var filters = new (bool? Value, string Label)[] { (null, "全部"), (false, "仅 NQ"), (true, "仅 HQ") };
            for (var i = 0; i < filters.Length; i++)
            {
                var active = this.detailHqFilter == filters[i].Value;
                if (i > 0)
                    ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Button, active ? GoldDeep : Hex(0x202C3A));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, active ? Gold : Hex(0x2D4356));
                ImGui.PushStyleColor(ImGuiCol.Text, active ? Hex(0x15191F) : TextSecondary);
                if (ImGui.Button($"{filters[i].Label}##detail_filter_{i}") && !active)
                {
                    this.detailHqFilter = filters[i].Value;
                    this.StartListingRequest(force: false, keepExisting: false);
                }
                ImGui.PopStyleColor(3);
            }
        }
        else
            ImGui.Spacing();

        if (this.listingLoading)
            ImGui.TextColored(Teal, this.listingQuote == null ? "正在获取详细挂单…" : "正在刷新详细挂单…");
        else if (this.listingFetchedAt != null)
            ImGui.TextColored(Muted, $"明细更新于 {this.listingFetchedAt.Value:HH:mm:ss}");

        if (this.listingError != null && this.listingQuote != null)
            this.DrawInlineError($"刷新失败：{this.listingError}");

        if (this.listingQuote == null)
        {
            if (this.listingError != null)
                this.DrawErrorCard(this.listingError);
            else if (!this.listingLoading && this.listingFetchedAt != null)
                ImGui.TextColored(Muted, "暂无在售记录或尚未收录，可按 F5 重试。");
            else
                this.DrawLoadingCard("正在获取各服务器挂单…", "Universalis · 单价、数量与服务器");
            return;
        }

        var quote = this.listingQuote;
        var rows = quote.Listings;
        var filterText = this.detailHqFilter == null ? "全部品质" : this.detailHqFilter.Value ? "仅 HQ" : "仅 NQ";
        var scopeText = this.detailWorldTarget == null ? "国服全服" : this.detailWorldTarget.Name;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        if (rows.Count == 0)
        {
            ImGui.TextColored(TextSecondary, $"{scopeText}（{filterText}）当前没有在售记录。");
        }
        else
        {
            var countText = quote.ListingsCount > rows.Count
                ? $"接口共报告 {quote.ListingsCount} 条在售，本页展示价格最低的前 {rows.Count} 条。"
                : $"共 {rows.Count} 条在售挂单，按单价从低到高排列。";
            ImGui.TextColored(TextSecondary, countText);
        }
        ImGui.PopTextWrapPos();

        if (rows.Count > 0)
            this.DrawListingTable(dl, rows, width);

        ImGui.TextColored(Muted, "单价为单件挂单价，不含交易税；数量为该条挂单的剩余件数。");
        ImGui.TextColored(Muted, "可切换服务器与「全部 / 仅 NQ / 仅 HQ」；第一页保留最低价速览。");
    }

    private void DrawListingTable(ImDrawListPtr dl, IReadOnlyList<MarketListing> rows, float width)
    {
        const float rowHeight = 32f;
        const float headerHeight = 34f;
        var pos = ImGui.GetCursorScreenPos();
        var innerWidth = Math.Max(120f, width - 24f);
        var left = pos.X + 12f;
        var right = pos.X + width - 12f;
        var tableHeight = headerHeight + rows.Count * rowHeight + 2f;
        DrawCard(dl, pos, new Vector2(pos.X + width, pos.Y + tableHeight), CardBg, CardBorder);

        var worldX = left + 4f;
        var qualityX = worldX + Math.Max(72f, innerWidth * 0.29f);
        var qtyRight = right - 6f;
        var priceRight = qtyRight - 46f;
        var headerY = pos.Y + 9f;
        dl.AddRectFilled(pos, new Vector2(pos.X + width, pos.Y + headerHeight), Col(Hex(0x23303D)), 10f, ImDrawFlags.RoundCornersTop);
        dl.AddText(new Vector2(worldX, headerY), Col(Gold), "服务器");
        dl.AddText(new Vector2(qualityX, headerY), Col(Gold), "品质");
        dl.AddText(new Vector2(priceRight - ImGui.CalcTextSize("单价").X, headerY), Col(Gold), "单价");
        dl.AddText(new Vector2(qtyRight - ImGui.CalcTextSize("数量").X, headerY), Col(Gold), "数量");
        dl.AddLine(new Vector2(pos.X + 8f, pos.Y + headerHeight), new Vector2(pos.X + width - 8f, pos.Y + headerHeight), Col(CardBorder), 1f);

        var hoveredIndex = -1;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var top = pos.Y + headerHeight + i * rowHeight;
            if (i % 2 == 1)
                dl.AddRectFilled(new Vector2(pos.X + 1f, top), new Vector2(pos.X + width - 1f, top + rowHeight), Col(Hex(0x17212B)));
            var textY = top + (rowHeight - ImGui.GetTextLineHeight()) * 0.5f;
            var worldName = string.IsNullOrWhiteSpace(row.WorldName) ? $"#{row.WorldId}" : row.WorldName!;
            var worldMax = Math.Max(36f, qualityX - worldX - 6f);
            dl.AddText(new Vector2(worldX, textY), Col(TextPrimary), FitText(worldName, worldMax));

            var isHq = row.Hq;
            var badgeText = isHq ? "HQ" : "NQ";
            var badgeColor = isHq ? GoldBright : Teal;
            var badgeWidth = 32f;
            dl.AddRectFilled(new Vector2(qualityX, top + 5f), new Vector2(qualityX + badgeWidth, top + 27f), Col(isHq ? Hex(0x4D3D1F) : Hex(0x1B4244)), 6f);
            var bw = ImGui.CalcTextSize(badgeText).X;
            dl.AddText(new Vector2(qualityX + (badgeWidth - bw) * 0.5f, textY), Col(badgeColor), badgeText);

            var priceText = FitText(FormatGil(row.PricePerUnit), Math.Max(36f, priceRight - (qualityX + badgeWidth) - 8f));
            dl.AddText(new Vector2(priceRight - ImGui.CalcTextSize(priceText).X, textY), Col(GoldBright), priceText);
            var qtyText = $"×{row.Quantity}";
            dl.AddText(new Vector2(qtyRight - ImGui.CalcTextSize(qtyText).X, textY), Col(TextPrimary), qtyText);

            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(new Vector2(pos.X, top), new Vector2(pos.X + width, top + rowHeight)))
                hoveredIndex = i;
        }
        ImGui.Dummy(new Vector2(width, tableHeight + 8f));

        if (hoveredIndex >= 0 && hoveredIndex < rows.Count)
        {
            var row = rows[hoveredIndex];
            ImGui.BeginTooltip();
            ImGui.TextColored(Gold, string.IsNullOrWhiteSpace(row.WorldName) ? $"服务器 #{row.WorldId}" : row.WorldName!);
            ImGui.TextColored(row.Hq ? GoldBright : Teal, row.Hq ? "高品质（HQ）" : "普通品质（NQ）");
            ImGui.TextColored(TextPrimary, $"单价  {FormatGil(row.PricePerUnit)} gil");
            ImGui.TextColored(TextPrimary, $"数量  {row.Quantity} 件");
            ImGui.TextColored(Muted, $"挂单雇员  {(string.IsNullOrWhiteSpace(row.RetainerName) ? "未知" : row.RetainerName)}");
            ImGui.TextColored(Muted, $"挂单时间  {FormatTimestamp(row.LastReviewTime)}");
            ImGui.EndTooltip();
        }
    }

    private void JumpToItem(ItemRecord target)
    {
        if (this.selectedItem != null)
            this.wikiHistory.Push(this.selectedItem.Id, this.query);
        this.query = target.Name;
        this.indexedQuery = "\0";
        this.pendingJumpItemId = target.Id;
        this.focusInput = false;
        this.scrollToSelected = true;
        this.rightPage = RightPage.Wiki;
        this.scrollPriceToTop = true;
    }

    private void DrawWiki(ItemRecord item)
    {
        this.wikiLinkSerial = 0;
        if (!this.wiki.IsCompletedSuccessfully)
        {
            if (this.wiki.IsFaulted)
                this.DrawErrorCard("内置百科加载失败，请检查插件资源。");
            else
                ImGui.TextColored(Muted, "正在加载内置百科…");
            return;
        }
        var sources = this.wiki.Result.GetSources(item.Id);
        var making = this.wiki.Result.GetRecipesMaking(item.Id);
        var usingRecipes = this.wiki.Result.GetRecipesUsing(item.Id);

        ImGui.Separator();
        ImGui.Spacing();
        if (this.wikiHistory.Count > 0)
        {
            this.DrawBackButton();
            ImGui.TextColored(Muted, $"百科跳转记录 {this.wikiHistory.Count} 条 · 可按「返回」逐级回到之前的物品");
            ImGui.Spacing();
        }
        ImGui.TextColored(Teal, "内置物品百科");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Muted, "获取途径来自游戏数据表；配方中的材料与产物可点击，直接跳到对应物品。");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();

        this.DrawWikiSources(sources);
        this.DrawWikiMakingRecipes(making);
        this.DrawWikiUsingRecipes(usingRecipes);

        ImGui.Spacing();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Muted, "说明：离线数据不包含任务、副本掉落、活动等攻略信息；带坐标的 NPC 可点击「地图」在游戏地图上打开位置。");
        ImGui.PopTextWrapPos();
    }

    private void DrawWikiSources(IReadOnlyList<WikiSource> sources)
    {
        ImGui.TextColored(Gold, "获取途径");
        var knownKinds = new[] { "vendor", "exchange", "gather", "fishing", "spear", "venture", "grandcompany", "craft" };
        var shownAny = false;
        foreach (var kind in knownKinds)
        {
            var entries = sources.Where(source => source.Kind == kind).ToList();
            if (entries.Count == 0)
                continue;
            shownAny = true;
            const int previewCount = 3;
            var (label, color) = kind switch
            {
                "vendor" => ("NPC 商店购买", GoldBright),
                "exchange" => ("特殊商店兑换", Teal),
                "gather" => ("野外采集", Green),
                "fishing" => ("钓鱼", RarityBlue),
                "spear" => ("刺鱼", RarityBlue),
                "venture" => ("雇员探索", RarityPurple),
                "grandcompany" => ("军团补给", Warning),
                _ => ("制作获得", Gold),
            };
            ImGui.TextColored(color, entries.Count > 1 ? $"{label} · {entries.Count} 条" : label);
            var expanded = this.expandedSourceKinds.Contains(kind);
            var showCount = expanded ? entries.Count : Math.Min(entries.Count, previewCount);
            for (var i = 0; i < showCount; i++)
            {
                var entry = entries[i];
                var line = string.IsNullOrWhiteSpace(entry.Detail) ? entry.Title : $"{entry.Title} · {entry.Detail}";
                ImGui.Bullet();
                ImGui.SameLine(0f, 4f);
                if (!entry.HasMap)
                {
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
                    ImGui.TextColored(TextSecondary, line);
                    ImGui.PopTextWrapPos();
                }
                else
                {
                    const float mapButtonWidth = 54f;
                    var available = ImGui.GetContentRegionAvail().X;
                    var inline = ImGui.CalcTextSize(line).X + 10f + mapButtonWidth <= available;
                    var wrapWidth = inline ? Math.Max(60f, available - mapButtonWidth - 10f) : available;
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapWidth);
                    ImGui.TextColored(TextSecondary, line);
                    ImGui.PopTextWrapPos();
                    if (inline)
                        ImGui.SameLine(0f, 8f);
                    ImGui.PushStyleColor(ImGuiCol.Button, Hex(0x1D3B4B));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Hex(0x2C6074));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, Hex(0x397A91));
                    ImGui.PushStyleColor(ImGuiCol.Text, Hex(0x9BEAF5));
                    var clicked = ImGui.Button($"地图 ##npc_map_{kind}_{i}", new Vector2(mapButtonWidth, 0f));
                    ImGui.PopStyleColor(4);
                    if (ImGui.IsItemHovered())
                    {
                        var where = string.IsNullOrWhiteSpace(entry.Location) ? entry.Title : entry.Location;
                        var coords = this.mapMarkers.FormatDisplayCoordinates(entry);
                        ImGui.SetTooltip(string.IsNullOrEmpty(coords)
                            ? $"在游戏地图上打开：{where}"
                            : $"在游戏地图上打开：{where}\n{coords}");
                    }
                    if (clicked)
                        this.MarkOnMap(entry);
                }
            }

            if (entries.Count > previewCount)
            {
                var moreLabel = expanded ? "收起##wiki_sources_" + kind : $"展开其余 {entries.Count - previewCount} 条##wiki_sources_{kind}";
                if (ImGui.Button(moreLabel))
                {
                    if (expanded)
                        this.expandedSourceKinds.Remove(kind);
                    else
                        this.expandedSourceKinds.Add(kind);
                }
            }
        }

        if (!shownAny)
            ImGui.TextColored(Muted, "游戏数据表中没有收录该物品的直接获取途径，可能来自任务、副本或特殊活动。");
        ImGui.Spacing();
    }

    private void MarkOnMap(WikiSource source)
    {
        if (!source.HasMap)
            return;
        try
        {
            this.mapMarkers.Mark(source);
            var where = string.IsNullOrWhiteSpace(source.Location) ? source.Title : source.Location;
            var coords = this.mapMarkers.FormatDisplayCoordinates(source);
            this.SetFeedback(string.IsNullOrEmpty(coords)
                ? $"已打开地图：{where}"
                : $"已打开地图：{where}（{coords}）", Teal, 6);
        }
        catch (MapMarkerException ex)
        {
            this.SetFeedback(ex.Message, Warning, 8);
            this.services.Log.Warning(ex, "Could not mark NPC {NpcId} on map {MapId}.", source.NpcId, source.MapId);
        }
        catch (Exception ex)
        {
            this.SetFeedback($"地图标记失败：{ex.Message}", Red, 8);
            this.services.Log.Warning(ex, "Unexpected map marker failure for NPC {NpcId}.", source.NpcId);
        }
    }

    private void DrawWikiMakingRecipes(IReadOnlyList<WikiRecipe> recipes)
    {
        ImGui.TextColored(Gold, "由什么制作");
        if (recipes.Count == 0)
        {
            ImGui.TextColored(Muted, "没有找到制作该物品的配方。");
            ImGui.Spacing();
            return;
        }

        const int previewCount = 6;
        var showCount = this.wikiMakingExpanded ? recipes.Count : Math.Min(recipes.Count, previewCount);
        ImGui.TextColored(Muted, $"以下 {recipes.Count} 个配方可以制作该物品：");
        for (var i = 0; i < showCount; i++)
        {
            var recipe = recipes[i];
            DrawRecipeHeader(recipe);
            DrawWikiLinks(recipe.Ingredients.Select(ingredient => (ingredient.Item, ingredient.Amount)).ToList());
        }
        this.DrawRecipeExpandButton("making", recipes.Count, previewCount, ref this.wikiMakingExpanded);
        ImGui.Spacing();
    }

    private void DrawWikiUsingRecipes(IReadOnlyList<WikiRecipe> recipes)
    {
        ImGui.TextColored(Gold, "可以用来制作");
        if (recipes.Count == 0)
        {
            ImGui.TextColored(Muted, "没有找到消耗该物品的制作配方。");
            return;
        }

        const int previewCount = 8;
        var showCount = this.wikiUsingExpanded ? recipes.Count : Math.Min(recipes.Count, previewCount);
        ImGui.TextColored(Muted, $"该物品可作为以下 {recipes.Count} 个配方的材料，点击产物可跳转：");
        for (var i = 0; i < showCount; i++)
        {
            var recipe = recipes[i];
            DrawRecipeHeader(recipe);
            DrawWikiLinks(new[] { (recipe.Result, recipe.Yield) });
        }
        this.DrawRecipeExpandButton("using", recipes.Count, previewCount, ref this.wikiUsingExpanded);
    }

    private void DrawRecipeExpandButton(string key, int total, int previewCount, ref bool expanded)
    {
        if (total <= previewCount)
            return;
        var label = expanded ? $"收起##wiki_recipes_{key}" : $"展开其余 {total - previewCount} 个配方##wiki_recipes_{key}";
        if (ImGui.Button(label))
            expanded = !expanded;
    }

    private static void DrawRecipeHeader(WikiRecipe recipe)
    {
        ImGui.TextColored(Gold, $"{recipe.Job} Lv.{recipe.Level}");
        ImGui.SameLine(0f, 8f);
        var hq = recipe.HighQuality ? " · 可 HQ" : string.Empty;
        ImGui.TextColored(Muted, $"产出 ×{Math.Max(recipe.Yield, 1)}{hq}");
    }

    private void DrawWikiLinks(IReadOnlyList<(uint ItemId, int Amount)> links)
    {
        if (links.Count == 0)
            return;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var padding = new Vector2(8f, 3f);
        var startX = ImGui.GetCursorPosX();
        var right = startX + ImGui.GetContentRegionAvail().X;
        var lineRight = startX;
        var first = true;
        uint? clickedId = null;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, padding);
        foreach (var (itemId, amount) in links)
        {
            var name = this.itemsById.TryGetValue(itemId, out var record) ? record.Name : $"未知物品 #{itemId}";
            var label = amount > 0 ? $"{name} ×{amount}" : name;
            var chipWidth = ImGui.CalcTextSize(label).X + padding.X * 2f;
            var atLineStart = first;
            if (!first)
            {
                if (lineRight + spacing + chipWidth <= right + 0.5f)
                {
                    ImGui.SameLine();
                }
                else
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                    atLineStart = true;
                }
            }

            if (this.DrawWikiLinkButton(record, label))
                clickedId = itemId;
            lineRight = atLineStart ? startX + chipWidth : lineRight + spacing + chipWidth;
            first = false;
        }
        ImGui.PopStyleVar();
        if (!first)
            ImGui.NewLine();
        if (clickedId.HasValue && this.itemsById.TryGetValue(clickedId.Value, out var target))
            this.JumpToItem(target);
    }

    private bool DrawWikiLinkButton(ItemRecord? target, string label)
    {
        var enabled = target != null;
        if (!enabled)
            ImGui.BeginDisabled();
        ImGui.PushStyleColor(ImGuiCol.Button, Hex(0x20313D));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Hex(0x2B4A5A));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Hex(0x356174));
        ImGui.PushStyleColor(ImGuiCol.Text, Hex(0xD5F3EE));
        var clicked = ImGui.Button($"{label}##wiki_link_{this.wikiLinkSerial++}");
        ImGui.PopStyleColor(4);
        if (!enabled)
        {
            ImGui.EndDisabled();
            return false;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"在速搜中查看：{target!.Name}");
        return clicked;
    }

    private void DrawItemHeader(ImDrawListPtr dl, ItemRecord item)
    {
        var start = ImGui.GetCursorScreenPos();
        const float iconSize = 52f;
        DrawGameIcon(dl, item, start, new Vector2(iconSize, iconSize), 10f);

        ImGui.Dummy(new Vector2(iconSize + 6f, iconSize));
        ImGui.SameLine(0f, 8f);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(start.X + ImGui.GetContentRegionAvail().X - 4f);
        ImGui.TextColored(TextPrimary, item.Name);
        ImGui.PopTextWrapPos();
        var meta = !item.Marketable
            ? $"物品 ID {item.Id}  ·  不可上架"
            : $"物品 ID {item.Id}  ·  {(item.CanBeHq ? "可交易 · 支持 HQ" : "可交易 · 仅 NQ")}";
        ImGui.TextColored(Muted, meta);
        ImGui.EndGroup();
    }

    private static readonly string[] StorageLabels =
        [StorageCache.Dresser, StorageCache.Cabinet, StorageCache.Saddle, StorageCache.Premium];
    private bool showStorage;

    private static bool DrawStorageMatches(StorageTracker tracker, uint id, bool showTime)
    {
        var found = false;
        foreach (var entry in tracker.Live)
        {
            var counts = entry.Lookup(id);
            if (!counts.Any) continue;
            ImGui.TextColored(Green, $"持有 · {entry.Label}  {counts.Format()}");
            found = true;
        }
        foreach (var entry in tracker.Cache.Locations.Values)
        {
            var counts = entry.Lookup(id);
            if (!counts.Any) continue;
            ImGui.TextColored(Gold, $"上次记录 · {entry.Label}  {counts.Format()}");
            if (showTime && ImGui.IsItemHovered())
                ImGui.SetTooltip($"记录于 {entry.Seen.ToLocalTime():yyyy-MM-dd HH:mm:ss}，重新打开该容器可更新。");
            found = true;
        }
        return found;
    }

    private void DrawStorage(uint itemId)
    {
        var tracker = this.services.Storage;
        if (tracker.Error != null) ImGui.TextColored(Red, tracker.Error);
        if (!tracker.Ready)
        {
            ImGui.TextColored(Muted, "本地持有 · 等待角色数据");
            return;
        }

        var locations = tracker.Cache.Locations;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        if (!DrawStorageMatches(tracker, itemId, true))
            ImGui.TextColored(Muted, tracker.Live.Count == 0 && locations.Count == 0
                ? "等待库存数据，请打开对应容器" : "随身及已记录范围内未找到");
        if (ImGui.SmallButton(this.showStorage ? "收起记录##storage" : "查看记录范围与时间##storage"))
            this.showStorage = !this.showStorage;
        if (this.showStorage)
        {
            foreach (var name in StorageLabels)
                if (!locations.ContainsKey(name)) ImGui.TextColored(Muted, $"{name} · 未记录");
            if (!locations.Keys.Any(key => key.StartsWith("retainer-", StringComparison.Ordinal)))
                ImGui.TextColored(Muted, "雇员背包 · 未记录");
            foreach (var entry in locations.Values)
                ImGui.TextColored(TextSecondary, $"{entry.Label} · {entry.Seen.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
            ImGui.TextWrapped("请逐个打开雇员物品管理，停留约 1 秒。绿色为当前持有，金色为历史记录，物品转移后可能重复。旧记录需重新打开才能区分品质。");
        }
        ImGui.PopTextWrapPos();
    }

    private void DrawCommandButton(ItemRecord item)
    {
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.PushStyleColor(ImGuiCol.Button, GoldDeep);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Gold);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Hex(0xE9B85A));
        ImGui.PushStyleColor(ImGuiCol.Text, Hex(0x15191F));
        var clicked = ImGui.Button("/isearch 搜索物品", new Vector2(width, 38f));
        ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("调用游戏原生检索并请求包含 HQ 和收藏品。各品质数量可查看上方持有记录。\n也可以直接双击左侧物品；单击只会查看，不会触发搜索。");
        if (clicked)
            this.SendISearch(item);
    }

    private void DrawFeedback()
    {
        if (this.feedbackText == null)
            return;
        if (DateTime.UtcNow >= this.feedbackUntilUtc)
        {
            this.feedbackText = null;
            return;
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(this.feedbackColor, this.feedbackText);
        ImGui.PopTextWrapPos();
    }

    private unsafe void SendISearch(ItemRecord item)
    {
        try
        {
            var finder = ItemFinderModule.Instance();
            if (finder != null)
            {
                finder->SearchForItem(item.Id, true);
                this.SetFeedback($"已打开原生检索，正在确认「{item.Name}」的持有数量与位置。", Green, 7);
                this.services.Log.Information("Opened native item search for {ItemId} ({ItemName}).", item.Id, item.Name);
                return;
            }

            // Older or partially initialised clients: fall back to the chat command.
            ChatCommandSender.SendCommand(GameCommand.BuildISearch(item.Name));
            this.SetFeedback($"已改用 /isearch {item.Name}，请在游戏聊天栏查看持有情况。", Green, 7);
            this.services.Log.Information("Native item finder unavailable; sent /isearch through chat for {ItemId} ({ItemName}).", item.Id, item.Name);
        }
        catch (Exception ex)
        {
            this.SetFeedback($"执行失败：{ex.Message}", Red, 9);
            this.services.Log.Warning(ex, "Failed to execute /isearch for item {ItemId}.", item.Id);
        }
    }

    private void SetFeedback(string text, Vector4 color, double seconds)
    {
        this.feedbackText = text;
        this.feedbackColor = color;
        this.feedbackUntilUtc = DateTime.UtcNow.AddSeconds(seconds);
    }

    private void SavePanelWidth()
    {
        try
        {
            this.services.PluginInterface.SavePluginConfig(this.configuration);
        }
        catch (Exception ex)
        {
            this.services.Log.Warning(ex, "Failed to save the price panel width.");
        }
    }

    private void DrawPriceControls(ItemRecord item)
    {
        var width = ImGui.GetContentRegionAvail().X;
        const float refreshWidth = 66f;
        var comboWidth = Math.Max(120f, width - refreshWidth - 8f);
        var preview = this.viewMode == PriceViewMode.Default
            ? "默认查询 · 本服 + 国服 NQ/HQ"
            : this.worldTarget == null
                ? "自选服务器"
                : $"{this.worldTarget.Name} · {WorldDirectory.RegionLabel(this.worldTarget.Region)}";

        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.BeginCombo("##server_picker", preview, ImGuiComboFlags.None))
        {
            if (ImGui.Selectable("默认查询（本服 + 国服 NQ/HQ 最低）", this.viewMode == PriceViewMode.Default))
                this.StartDefaultRequest(force: false, keepExisting: false);
            ImGui.Separator();
            foreach (var dc in this.worlds.DataCenters)
            {
                if (dc.Region != WorldDirectory.ChinaRegion)
                    continue;
                ImGui.TextDisabled($"{WorldDirectory.RegionLabel(dc.Region)} · {dc.Name}");
                foreach (var world in dc.Worlds)
                {
                    var selected = this.viewMode == PriceViewMode.Server && this.customWorldId == world.Id;
                    if (ImGui.Selectable($"{world.Name}##server_{world.Id}", selected))
                        this.StartServerRequest(world, force: false, keepExisting: false);
                }
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("默认显示本服与国服的 NQ/HQ 最低价；也可以在这里选择国服服务器单独查询。");

        ImGui.SameLine();
        var disabled = this.priceLoading;
        if (disabled)
            ImGui.BeginDisabled();
        if (ImGui.Button("刷新##price_refresh", new Vector2(refreshWidth, ImGui.GetFrameHeight())))
            this.RefreshPrice();
        if (disabled)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("跳过本地缓存，重新向 Universalis 查询（F5）");

        if (this.priceLoading)
        {
            ImGui.TextColored(Teal, this.viewMode == PriceViewMode.Default ? "正在获取报价…" : "正在查询该服务器…");
        }
        else if (this.pricesFetchedAt != null)
        {
            ImGui.TextColored(Muted, $"更新于 {this.pricesFetchedAt.Value:HH:mm:ss}");
        }

        _ = item;
    }

    private void DrawDefaultPrices(ItemRecord item)
    {
        if (this.defaultPrices == null)
        {
            if (this.defaultError != null)
                this.DrawErrorCard(this.defaultError);
            else
                this.DrawLoadingCard("正在获取本服与国服 NQ/HQ 报价…", "Universalis · 本服与国服并行查询");
            return;
        }

        var data = this.defaultPrices;
        if (this.defaultError != null)
        {
            this.DrawInlineError($"刷新失败：{this.defaultError}");
        }

        this.DrawHomeCard(data, item);
        this.DrawCheapestCard(item, data.CheapestNq, data.CheapestHq);
        if (data.CheapestWarning != null)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
            ImGui.TextColored(Warning, data.CheapestWarning);
            ImGui.PopTextWrapPos();
        }
    }

    private void DrawHomeCard(DefaultPrices data, ItemRecord item)
    {
        if (data.HomeError != null)
        {
            this.DrawMessageCard("本服价格", Gold, data.HomeError, Red, CardBg, CardBorder, 116f);
            return;
        }
        if (data.Home == null || !data.Home.HasData)
        {
            this.DrawMessageCard("本服价格", Gold, "本服当前没有在售记录。", TextSecondary, CardBg, CardBorder, 104f);
            return;
        }

        var quote = data.Home;
        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var height = item.CanBeHq ? 148f : 120f;
        DrawCard(dl, pos, new Vector2(pos.X + width, pos.Y + height), CardBg, CardBorder);
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + 12f), Col(Gold), "本服价格");
        var worldText = quote.WorldName;
        var worldWidth = ImGui.CalcTextSize(worldText).X;
        dl.AddText(new Vector2(pos.X + width - worldWidth - 16f, pos.Y + 12f), Col(TextSecondary), worldText);

        var rowY = pos.Y + 46f;
        DrawQualityPriceRow(dl, pos.X + 16f, pos.X + width - 16f, rowY, "NQ", Teal, quote.LowestNq);
        if (item.CanBeHq)
            DrawQualityPriceRow(dl, pos.X + 16f, pos.X + width - 16f, rowY + 30f, "HQ", Gold, quote.LowestHq);

        var footer = $"在售 {quote.ListingsCount} 条 · 最后更新 {FormatTimestamp(quote.LastUploadTime)}";
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + height - 28f), Col(Muted), footer);
        ImGui.Dummy(new Vector2(width, height + 8f));
    }

    private void DrawCheapestCard(ItemRecord item, RegionOffer? nqOffer, RegionOffer? hqOffer)
    {
        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        const float height = 172f;
        DrawCard(dl, pos, new Vector2(pos.X + width, pos.Y + height), GoldCardBg, GoldCardBorder);
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + 12f), Col(Gold), "国服最低价");
        var hintText = "全服 · 分品质";
        var hintWidth = ImGui.CalcTextSize(hintText).X;
        dl.AddText(new Vector2(pos.X + width - hintWidth - 16f, pos.Y + 12f), Col(Muted), hintText);
        DrawRegionOfferRow(dl, pos.X + 16f, pos.X + width - 16f, pos.Y + 46f, "NQ", Teal, nqOffer, true);
        DrawRegionOfferRow(dl, pos.X + 16f, pos.X + width - 16f, pos.Y + 103f, "HQ", Gold, hqOffer, item.CanBeHq);
        ImGui.Dummy(new Vector2(width, height + 8f));
    }

    private static void DrawRegionOfferRow(ImDrawListPtr dl, float left, float right, float y, string quality, Vector4 color, RegionOffer? offer, bool supported)
    {
        var isHq = quality == "HQ";
        var badgeMin = new Vector2(left, y);
        var badgeMax = new Vector2(left + 34f, y + 22f);
        dl.AddRectFilled(badgeMin, badgeMax, Col(isHq ? Hex(0x4D3D1F) : Hex(0x1B4244)), 6f);
        var qw = ImGui.CalcTextSize(quality).X;
        dl.AddText(new Vector2(badgeMin.X + (34f - qw) * 0.5f, y + 2f), Col(isHq ? GoldBright : Teal), quality);

        if (!supported)
        {
            const string unsupported = "该物品没有 HQ 品质";
            dl.AddText(new Vector2(right - ImGui.CalcTextSize(unsupported).X, y), Col(Muted), unsupported);
            return;
        }

        if (offer == null)
        {
            const string empty = "暂无在售";
            dl.AddText(new Vector2(right - ImGui.CalcTextSize(empty).X, y), Col(Muted), empty);
            return;
        }

        var priceText = $"{FormatGil(offer.PricePerUnit)} gil";
        dl.AddText(new Vector2(right - ImGui.CalcTextSize(priceText).X, y), Col(GoldBright), priceText);
        var serverText = $"服务器  {offer.WorldName}";
        dl.AddText(new Vector2(left + 2f, y + 28f), Col(TextPrimary), serverText);
        var timeText = $"更新 {FormatTimestamp(offer.LastUploadTime)}";
        dl.AddText(new Vector2(right - ImGui.CalcTextSize(timeText).X, y + 28f), Col(Muted), timeText);
    }

    private void DrawServerPrice(ItemRecord item)
    {
        if (this.worldTask == null && this.worldQuote == null && this.worldError == null && !this.priceLoading)
        {
            this.DrawMessageCard("自选服务器", Teal, "请在上方选择要查询的服务器。", TextSecondary, CardBg, CardBorder, 108f);
            return;
        }

        if (this.worldQuote == null)
        {
            if (this.worldError != null)
                this.DrawErrorCard(this.worldError);
            else
                this.DrawLoadingCard($"正在查询 {this.worldTarget?.Name ?? "服务器"}…", "Universalis · 单服务器报价");
            return;
        }

        if (this.worldError != null)
            this.DrawInlineError($"刷新失败：{this.worldError}");

        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var quote = this.worldQuote;
        var region = this.worldTarget == null ? string.Empty : WorldDirectory.RegionLabel(this.worldTarget.Region);
        var dcName = this.worldTarget?.DataCenter ?? string.Empty;
        if (!quote.HasData)
        {
            var title = string.IsNullOrEmpty(region) ? quote.WorldName : $"{quote.WorldName} · {region}";
            this.DrawMessageCard("自选服务器报价", Gold, $"{title}\n当前没有在售记录。", TextSecondary, CardBg, CardBorder, 138f);
            return;
        }

        var height = item.CanBeHq ? 236f : 204f;
        DrawCard(dl, pos, new Vector2(pos.X + width, pos.Y + height), CardBg, CardBorder);
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + 12f), Col(Gold), "自选服务器报价");
        var serverTitle = string.IsNullOrEmpty(region) ? quote.WorldName : $"{quote.WorldName} · {region}";
        var titleWidth = ImGui.CalcTextSize(serverTitle).X;
        dl.AddText(new Vector2(pos.X + width - titleWidth - 16f, pos.Y + 12f), Col(TextSecondary), serverTitle);

        var rowY = pos.Y + 48f;
        DrawQualityPriceRow(dl, pos.X + 16f, pos.X + width - 16f, rowY, "NQ", Teal, quote.LowestNq);
        if (item.CanBeHq)
            DrawQualityPriceRow(dl, pos.X + 16f, pos.X + width - 16f, rowY + 30f, "HQ", Gold, quote.LowestHq);

        var dividerY = pos.Y + (item.CanBeHq ? 112f : 82f);
        dl.AddLine(new Vector2(pos.X + 16f, dividerY), new Vector2(pos.X + width - 16f, dividerY), Col(CardBorder), 1f);
        var infoY = dividerY + 12f;
        var dcLine = string.IsNullOrEmpty(dcName) ? "所属大区  —" : $"所属大区  {dcName}";
        dl.AddText(new Vector2(pos.X + 16f, infoY), Col(TextSecondary), dcLine);
        var countLine = $"在售数量  {quote.ListingsCount} 条";
        var countWidth = ImGui.CalcTextSize(countLine).X;
        dl.AddText(new Vector2(pos.X + width - countWidth - 16f, infoY), Col(TextSecondary), countLine);

        var footer = $"最后更新 {FormatTimestamp(quote.LastUploadTime)}";
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + height - 28f), Col(Muted), footer);
        ImGui.Dummy(new Vector2(width, height + 8f));
    }

    private static void DrawQualityPriceRow(ImDrawListPtr dl, float left, float right, float y, string quality, Vector4 qualityColor, long? price)
    {
        var badgeMin = new Vector2(left, y);
        var badgeMax = new Vector2(left + 34f, y + 22f);
        dl.AddRectFilled(badgeMin, badgeMax, Col(quality == "HQ" ? Hex(0x4D3D1F) : Hex(0x1B4244)), 6f);
        var qw = ImGui.CalcTextSize(quality).X;
        dl.AddText(new Vector2(badgeMin.X + (34f - qw) * 0.5f, y + 2f), Col(quality == "HQ" ? GoldBright : Teal), quality);

        if (price.HasValue && price.Value > 0)
        {
            var text = $"{FormatGil(price.Value)} gil";
            var tw = ImGui.CalcTextSize(text).X;
            dl.AddText(new Vector2(right - tw, y), Col(qualityColor), text);
        }
        else
        {
            var text = "暂无在售";
            var tw = ImGui.CalcTextSize(text).X;
            dl.AddText(new Vector2(right - tw, y), Col(Muted), text);
        }
    }

    private void DrawLoadingCard(string title, string subtitle)
    {
        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        const float height = 112f;
        DrawCard(dl, pos, new Vector2(pos.X + width, pos.Y + height), CardBg, CardBorder);
        var dots = new string('.', 1 + (int)(ImGui.GetTime() * 2.0) % 3);
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + 24f), Col(Teal), title.TrimEnd('.') + dots);
        dl.AddText(new Vector2(pos.X + 16f, pos.Y + 56f), Col(Muted), subtitle);
        ImGui.Dummy(new Vector2(width, height + 8f));
    }

    private void DrawErrorCard(string error)
    {
        this.DrawMessageCard("价格查询失败", Red, error + "\n请稍后点击「刷新」重试。", TextSecondary, ErrorCardBg, ErrorCardBorder, 136f);
    }

    private void DrawInlineError(string error)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Warning, error);
        ImGui.PopTextWrapPos();
    }

    private void DrawMessageCard(string title, Vector4 titleColor, string message, Vector4 messageColor, Vector4 bg, Vector4 border, float height = 132f)
    {
        var dl = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        DrawCard(dl, pos, new Vector2(pos.X + width, pos.Y + height), bg, border);
        ImGui.SetCursorScreenPos(new Vector2(pos.X + 16f, pos.Y + 14f));
        ImGui.TextColored(titleColor, title);
        ImGui.SetCursorScreenPos(new Vector2(pos.X + 16f, pos.Y + 44f));
        ImGui.PushTextWrapPos(pos.X + width - 16f);
        ImGui.TextColored(messageColor, message);
        ImGui.PopTextWrapPos();
        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + height + 8f));
    }

    private void DrawPriceEmptyState(ImDrawListPtr dl, Vector2 origin, float width, float height)
    {
        var cy = origin.Y + Math.Min(132f, height * 0.25f);
        var center = new Vector2(origin.X + width * 0.5f, cy);
        dl.AddCircleFilled(center, 38f, Col(Hex(0x2B2619)), 48);
        dl.AddCircle(center, 38f, Col(new Vector4(Gold.X, Gold.Y, Gold.Z, 0.45f)), 48, 1.5f);
        var glyph = "价";
        var glyphSize = ImGui.CalcTextSize(glyph);
        dl.AddText(center - glyphSize * 0.5f, Col(Gold), glyph);

        DrawCentered(dl, origin.X, width, cy + 62f, "选择一件物品查看报价与百科", TextPrimary);
        ImGui.SetCursorScreenPos(new Vector2(origin.X + 18f, cy + 92f));
        ImGui.PushTextWrapPos(origin.X + width - 18f);
        ImGui.TextColored(TextSecondary, "在左侧输入汉字、完整拼音或拼音首字母缩写，这里会自动显示本服与国服的 NQ/HQ 最低价、获取途径和制作配方。");
        ImGui.PopTextWrapPos();
        ImGui.SetCursorScreenPos(new Vector2(origin.X + 18f, cy + 154f));
        ImGui.PushTextWrapPos(origin.X + width - 18f);
        ImGui.TextColored(Muted, "单击只查看；双击或点 /isearch 会自动打开原生持有情况窗口。");
        ImGui.PopTextWrapPos();
    }

    private void DrawGameIcon(ImDrawListPtr dl, ItemRecord item, Vector2 min, Vector2 size, float rounding)
    {
        var max = min + size;
        dl.AddRectFilled(min, max, Col(Hex(0x10151C)), rounding);
        if (this.TryGetIcon(item.IconId, out var handle))
        {
            dl.AddImage(handle, min, max);
        }
        else
        {
            dl.AddRect(min, max, Col(CardBorder), rounding);
            if (item.Name.Length > 0)
            {
                var glyph = item.Name[..1];
                var glyphSize = ImGui.CalcTextSize(glyph);
                dl.AddText(min + (size - glyphSize) * 0.5f, Col(Muted), glyph);
            }
        }
    }

    private bool TryGetIcon(ushort iconId, out ImTextureID handle)
    {
        handle = default;
        if (iconId == 0)
            return false;
        if (!this.iconCache.TryGetValue(iconId, out var texture))
        {
            try
            {
                if (!this.services.Textures.TryGetFromGameIcon(new GameIconLookup(iconId), out texture))
                    texture = null;
            }
            catch (Exception ex)
            {
                this.services.Log.Debug(ex, "Could not load game icon {IconId}.", iconId);
                texture = null;
            }
            this.iconCache[iconId] = texture;
        }

        if (texture == null)
            return false;
        try
        {
            if (texture.TryGetWrap(out var wrap, out _) && wrap != null)
            {
                handle = wrap.Handle;
                return true;
            }
        }
        catch (Exception ex)
        {
            this.services.Log.Debug(ex, "Game icon {IconId} is not ready.", iconId);
        }
        return false;
    }

    /// <summary>Coalesces requests while the user is still typing or arrowing through results.</summary>
    private void ScheduleDefaultRequest(ItemRecord item)
    {
        this.defaultRequestPending = true;
        this.pendingDefaultItemId = item.Id;
        this.defaultRequestDueUtc = DateTime.UtcNow + PriceDebounce;
    }

    private void StartDefaultRequest(bool force, bool keepExisting)
    {
        var item = this.selectedItem;
        if (item == null || !item.Marketable)
            return;

        this.CancelPriceRequest();
        this.viewMode = PriceViewMode.Default;
        this.worldTarget = null;
        this.worldTask = null;
        this.worldQuote = null;
        this.worldError = null;

        if (!keepExisting)
        {
            this.defaultPrices = null;
            this.pricesFetchedAt = null;
        }
        this.defaultError = null;
        this.priceLoading = true;
        this.priceCts = new CancellationTokenSource();
        var token = this.priceCts.Token;
        try
        {
            this.defaultTask = this.universalis.GetDefaultsAsync(
                item.Id,
                this.homeWorldId,
                force,
                token,
                supportsHq: item.CanBeHq);
        }
        catch (Exception ex)
        {
            this.defaultTask = null;
            this.priceLoading = false;
            this.defaultError = UniversalisClient.DescribeError(ex);
        }
    }

    private void StartServerRequest(WorldInfo world, bool force, bool keepExisting)
    {
        var item = this.selectedItem;
        if (item == null || !item.Marketable)
            return;

        this.CancelPriceRequest();
        this.viewMode = PriceViewMode.Server;
        this.customWorldId = world.Id;
        this.worldTarget = world;
        this.defaultTask = null;

        if (!keepExisting)
        {
            this.worldQuote = null;
            this.pricesFetchedAt = null;
        }
        this.worldError = null;
        this.priceLoading = true;
        this.priceCts = new CancellationTokenSource();
        var token = this.priceCts.Token;
        try
        {
            this.worldTask = this.universalis.GetWorldAsync(world.Id, item.Id, force, token);
        }
        catch (Exception ex)
        {
            this.worldTask = null;
            this.priceLoading = false;
            this.worldError = UniversalisClient.DescribeError(ex);
        }
    }

    private void ResetDetailState()
    {
        this.ResetListingResult();
        this.detailHqFilter = null;
        this.detailWorldTarget = null;
    }

    /// <summary>Clears listing results while keeping the detail page's own server and quality choice.</summary>
    private void ResetListingResult()
    {
        this.CancelListingRequest();
        this.listingQuote = null;
        this.listingError = null;
        this.listingFetchedAt = null;
        this.listingLoading = false;
    }

    private void SelectDetailWorld(WorldInfo? world)
    {
        if (world?.Id == this.detailWorldTarget?.Id)
            return;
        this.detailWorldTarget = world;
        this.StartListingRequest(force: false, keepExisting: false);
    }

    private void StartListingRequest(bool force, bool keepExisting)
    {
        var item = this.selectedItem;
        if (item == null || !item.Marketable)
            return;

        this.CancelListingRequest();
        if (!keepExisting)
        {
            this.listingQuote = null;
            this.listingFetchedAt = null;
        }
        this.listingError = null;
        this.listingLoading = true;
        this.listingCts = new CancellationTokenSource();
        var token = this.listingCts.Token;
        try
        {
            if (this.detailWorldTarget == null)
            {
                this.listingTask = this.universalis.GetRegionListingsAsync(
                    WorldDirectory.ChinaRegion, item.Id, this.detailHqFilter, force, token);
            }
            else
            {
                this.listingTask = this.universalis.GetWorldListingsAsync(
                    this.detailWorldTarget.Id, item.Id, this.detailHqFilter, force, token);
            }
        }
        catch (Exception ex)
        {
            this.listingTask = null;
            this.listingLoading = false;
            this.listingError = UniversalisClient.DescribeError(ex);
        }
    }

    private void CancelListingRequest()
    {
        this.listingTask = null;
        try
        {
            this.listingCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        this.listingCts?.Dispose();
        this.listingCts = null;
    }

    private void RefreshPrice()
    {
        if (this.selectedItem is not { Marketable: true } || this.priceLoading)
        {
            if (this.selectedItem is { Marketable: true } && this.rightPage == RightPage.Prices && !this.listingLoading)
                this.StartListingRequest(force: true, keepExisting: this.listingQuote != null);
            return;
        }
        if (this.rightPage == RightPage.Prices)
        {
            if (!this.listingLoading)
                this.StartListingRequest(force: true, keepExisting: this.listingQuote != null);
            return;
        }
        if (this.viewMode == PriceViewMode.Server && this.worldTarget != null)
            this.StartServerRequest(this.worldTarget, force: true, keepExisting: this.worldQuote != null);
        else
            this.StartDefaultRequest(force: true, keepExisting: this.defaultPrices != null);
    }

    private void PollPriceTasks()
    {
        if (this.defaultRequestPending && DateTime.UtcNow >= this.defaultRequestDueUtc)
        {
            this.defaultRequestPending = false;
            if (this.selectedItem is { Marketable: true } item && item.Id == this.pendingDefaultItemId)
                this.StartDefaultRequest(force: false, keepExisting: false);
        }

        if (this.defaultTask is { IsCompleted: true })
        {
            var task = this.defaultTask;
            this.defaultTask = null;
            this.priceLoading = false;
            if (task.IsCompletedSuccessfully)
            {
                this.defaultPrices = task.Result;
                this.defaultError = null;
                this.pricesFetchedAt = DateTime.Now;
            }
            else
            {
                this.defaultError = UniversalisClient.DescribeError(task.Exception?.GetBaseException() ?? new Exception());
            }
            this.ReleasePriceCts();
        }

        if (this.worldTask is { IsCompleted: true })
        {
            var task = this.worldTask;
            this.worldTask = null;
            this.priceLoading = false;
            if (task.IsCompletedSuccessfully)
            {
                this.worldQuote = task.Result;
                this.worldError = this.worldQuote == null ? "该服务器暂无在售记录，或 Universalis 未收录该物品。" : null;
                this.pricesFetchedAt = DateTime.Now;
            }
            else
            {
                this.worldError = UniversalisClient.DescribeError(task.Exception?.GetBaseException() ?? new Exception());
            }
            this.ReleasePriceCts();
        }

        if (this.listingTask is { IsCompleted: true })
        {
            var task = this.listingTask;
            this.listingTask = null;
            this.listingLoading = false;
            if (task.IsCompletedSuccessfully)
            {
                this.listingQuote = task.Result;
                this.listingError = null;
                this.listingFetchedAt = DateTime.Now;
            }
            else
            {
                this.listingError = UniversalisClient.DescribeError(task.Exception?.GetBaseException() ?? new Exception());
            }
            this.listingCts?.Dispose();
            this.listingCts = null;
        }
    }

    private void CancelPriceRequest()
    {
        this.defaultRequestPending = false;
        this.defaultTask = null;
        this.worldTask = null;
        try
        {
            this.priceCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        this.priceCts?.Dispose();
        this.priceCts = null;
    }

    private void ReleasePriceCts()
    {
        this.priceCts?.Dispose();
        this.priceCts = null;
    }

    private static void DrawCard(ImDrawListPtr dl, Vector2 min, Vector2 max, Vector4 bg, Vector4 border)
    {
        dl.AddRectFilled(min, max, Col(bg), 10f, ImDrawFlags.None);
        dl.AddRect(min, max, Col(border), 10f, ImDrawFlags.None, 1f);
    }

    private static void DrawCentered(ImDrawListPtr dl, float originX, float width, float y, string text, Vector4 color)
    {
        var size = ImGui.CalcTextSize(text);
        dl.AddText(new Vector2(originX + (width - size.X) * 0.5f, y), Col(color), text);
    }

    private static string FitText(string text, float maxWidth)
    {
        if (maxWidth <= 0f)
            return string.Empty;
        if (ImGui.CalcTextSize(text).X <= maxWidth)
            return text;
        const string ellipsis = "…";
        var limit = text.Length;
        while (limit > 0)
        {
            limit--;
            var candidate = text[..limit] + ellipsis;
            if (ImGui.CalcTextSize(candidate).X <= maxWidth)
                return candidate;
        }
        return ellipsis;
    }

    private static string FormatGil(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string FormatTimestamp(long unixMilliseconds)
    {
        if (unixMilliseconds <= 0)
            return "未知";
        try
        {
            // Universalis uses milliseconds for market timestamps; some cached listing
            // records expose lastReviewTime in seconds. Accept both safely.
            if (unixMilliseconds < 100_000_000_000L)
                unixMilliseconds *= 1000L;
            return DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return "未知";
        }
    }

    private static Vector4 RarityColor(byte rarity) => rarity switch
    {
        2 => RarityGreen,
        3 => RarityBlue,
        4 => RarityPurple,
        7 => Gold,
        _ => TextPrimary,
    };

    private static Vector4 Hex(uint rgb, float alpha = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        alpha);

    private static uint Col(Vector4 color) => ImGui.GetColorU32(color);

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        this.CancelSearch();
        this.CancelPriceRequest();
        this.CancelListingRequest();
    }
}
