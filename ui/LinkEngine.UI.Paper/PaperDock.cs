using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

public enum DockZone { None, Center, Left, Right, Top, Bottom }

/// <summary>A panel that can be hosted by <see cref="PaperDockWorkspace"/>: metadata + a Paper builder for its content.</summary>
public sealed class PaperDockPanel
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "component";
    public bool Closable { get; set; } = true;
    /// <summary>Builds the panel content into the current builder scope (the workspace enters the leaf's content element first).</summary>
    public Action<PaperUi> Build { get; set; }
}

public abstract class PaperDockNode
{
    public PaperDockSplit Parent { get; internal set; }
}

public sealed class PaperDockLeaf : PaperDockNode
{
    public string Id { get; set; } = "leaf";
    public List<string> Tabs { get; set; } = new();
    public string ActiveTab { get; set; } = "";
    internal UiRect LastRect;
}

public sealed class PaperDockSplit : PaperDockNode
{
    public string Id { get; set; } = "split";
    /// <summary>True = children side by side (left to right); false = stacked top to bottom.</summary>
    public bool Horizontal { get; set; } = true;
    public List<PaperDockNode> Children { get; set; } = new();
    public List<float> Ratios { get; set; } = new();
}

public sealed class PaperDockFloating
{
    public string Id { get; set; } = "";
    public string PanelId { get; set; } = "";
    public UiRect Rect { get; set; }
}

/// <summary>
/// Paper-native dockable workspace: split tree with tabbed leaves, draggable splitters, tab drag-out into floating
/// windows and VS-style five-way dock guides. Built entirely from Paper elements (rows/columns with weighted Grow,
/// overlay floating windows, declarative context menu); panels are Paper builder callbacks, so every control inside
/// a panel is a regular Paper element with stable names for automation.
/// Docked leaf ids: <c>dock.&lt;leafId&gt;</c>, content <c>dock.&lt;leafId&gt;.content</c>, tabs <c>tab.&lt;panelId&gt;</c>,
/// floating windows <c>window.&lt;panelId&gt;</c> (+ <c>.title</c>, <c>.dock</c>, <c>.close</c>), guide buttons
/// <c>dock.drop.&lt;zone&gt;</c>.
/// </summary>
public sealed class PaperDockWorkspace
{
    public const float TabBarHeight = 33f;
    public const float FloatingTitleHeight = 32f;
    public const float SplitterSize = 4f;

    private readonly Dictionary<string, PaperDockPanel> _panels = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PaperDockPanel> _panelOrder = new();
    private readonly List<PaperDockFloating> _floating = new();
    private readonly Dictionary<PaperDockLeaf, UiRect> _leafRects = new();
    private readonly Dictionary<string, UiRect> _tabRects = new(StringComparer.Ordinal);
    private readonly Dictionary<PaperDockSplit, UiRect> _splitRects = new();
    private PaperDockNode _root;
    private UiRect _bounds;
    private string _defaultDockLeafId = "center";
    private string _lastError = "";

    private enum DragMode { None, TabPending, WindowMove, Splitter, WindowResize }
    private DragMode _dragMode = DragMode.None;
    private PaperDockLeaf _pendingLeaf; private string _pendingPanelId; private Vector2 _pressPos; private float _tabGrabOffset;
    private PaperDockFloating _dragWindow; private Vector2 _dragOffset; private Vector2 _dragOrigin;
    private PaperDockSplit _splitNode; private int _splitIndex; private float _splitStartPos; private float _splitSpan; private float _ratioA, _ratioB;
    private UiRect _resizeStartRect; private Vector2 _resizeStartMouse;
    private int _windowCounter;
    private PaperDockLeaf _guideLeaf; private DockZone _guideZone = DockZone.None; private Vector2 _guideAnchor;
    private string _menuPanelId; private string _menuLeafId; private Vector2 _menuPos;

    public string DefaultDockLeafId { get => _defaultDockLeafId; set => _defaultDockLeafId = value; }
    public PaperDockNode Root => _root;
    public IReadOnlyList<PaperDockFloating> FloatingWindows => _floating;
    public IReadOnlyList<PaperDockPanel> Panels => _panelOrder;
    public bool IsDragging => _dragMode == DragMode.WindowMove;
    public string LastError { get => _lastError; private set => _lastError = value; }
    public int FloatingCount => _floating.Count;

    // ================================================================ panel registry & layout construction
    public void RegisterPanel(PaperDockPanel panel)
    {
        if (string.IsNullOrEmpty(panel.Id)) throw new ArgumentException("Panel needs an id");
        if (!_panels.ContainsKey(panel.Id)) _panelOrder.Add(panel);
        _panels[panel.Id] = panel;
    }

    public PaperDockPanel GetPanel(string id) => id != null && _panels.TryGetValue(id, out var p) ? p : null;
    public bool HasPanel(string id) => id != null && _panels.ContainsKey(id);

    public static PaperDockLeaf Leaf(string id, params string[] tabs)
        => new() { Id = id, Tabs = tabs.ToList(), ActiveTab = tabs.Length > 0 ? tabs[0] : "" };

    public static PaperDockSplit Split(bool horizontal, params (PaperDockNode node, float ratio)[] children)
    {
        var s = new PaperDockSplit { Id = "split_" + Guid.NewGuid().ToString("N")[..6], Horizontal = horizontal };
        foreach (var (node, ratio) in children) { s.Children.Add(node); s.Ratios.Add(ratio); node.Parent = s; }
        return s;
    }

    public void SetLayout(PaperDockNode root)
    {
        _root = root; if (_root != null) _root.Parent = null;
        _floating.Clear(); _dragMode = DragMode.None; ResetGuide(); _leafRects.Clear(); _tabRects.Clear(); _splitRects.Clear();
        CloseTabMenu();
    }

    public void ClearLayout() { SetLayout(null); }

    // ================================================================ tree helpers
    private PaperDockLeaf FindLeaf(PaperDockNode node, string id)
    {
        if (node == null || string.IsNullOrEmpty(id)) return null;
        if (node is PaperDockLeaf l) return l.Id == id ? l : null;
        if (node is PaperDockSplit s) foreach (var c in s.Children) { var r = FindLeaf(c, id); if (r != null) return r; }
        return null;
    }
    private PaperDockLeaf FirstLeaf(PaperDockNode node)
    {
        if (node is PaperDockLeaf l) return l;
        if (node is PaperDockSplit s) { foreach (var c in s.Children) { var r = FirstLeaf(c); if (r != null) return r; } }
        return null;
    }
    private void CollectLeaves(PaperDockNode node, List<PaperDockLeaf> leaves) { if (node is PaperDockLeaf l) leaves.Add(l); else if (node is PaperDockSplit s) foreach (var c in s.Children) CollectLeaves(c, leaves); }

    private PaperDockLeaf FindLeafOfPanel(string panelId)
    {
        var leaves = new List<PaperDockLeaf>(); CollectLeaves(_root, leaves);
        return leaves.FirstOrDefault(l => l.Tabs.Contains(panelId));
    }
    private PaperDockFloating FindFloatingOfPanel(string panelId) => _floating.FirstOrDefault(w => w.PanelId == panelId);
    private bool IsLeafInTree(PaperDockLeaf leaf) { var leaves = new List<PaperDockLeaf>(); CollectLeaves(_root, leaves); return leaves.Contains(leaf); }

    public bool IsPanelOpen(string panelId) => FindLeafOfPanel(panelId) != null || FindFloatingOfPanel(panelId) != null;
    public string GetActiveTab(string leafId) => FindLeaf(_root, leafId)?.ActiveTab;

    public void ActivatePanel(string panelId)
    {
        var leaf = FindLeafOfPanel(panelId);
        if (leaf != null) { leaf.ActiveTab = panelId; return; }
        var win = FindFloatingOfPanel(panelId);
        if (win != null) { _floating.Remove(win); _floating.Add(win); }
    }

    public bool OpenPanel(string panelId, string targetLeafId = null, DockZone zone = DockZone.Center)
    {
        if (!_panels.TryGetValue(panelId, out _)) { LastError = $"PaperDockWorkspace: unknown panel '{panelId}'."; return false; }
        if (IsPanelOpen(panelId)) { ActivatePanel(panelId); return true; }
        var target = FindLeaf(_root, targetLeafId) ?? FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root);
        if (target == null) { target = new PaperDockLeaf { Id = string.IsNullOrEmpty(targetLeafId) ? "root" : targetLeafId }; _root = target; }
        DockPanelInternal(panelId, target, zone);
        return true;
    }

    /// <summary>Opens a registered panel directly as a floating window (used for Preferences / dialogs).</summary>
    public bool OpenPanelFloating(string panelId, UiRect rect)
    {
        if (!_panels.ContainsKey(panelId)) return false;
        if (IsPanelOpen(panelId)) { ActivatePanel(panelId); return true; }
        float w = MathF.Max(260, rect.W), h = MathF.Max(180, rect.H);
        float x = rect.X, y = rect.Y;
        if (_bounds.W > 0 && _bounds.H > 0)
        {
            x = Math.Clamp(rect.X, _bounds.X + 4, MathF.Max(_bounds.X + 4, _bounds.Right - w - 4));
            y = Math.Clamp(rect.Y, _bounds.Y + 4, MathF.Max(_bounds.Y + 4, _bounds.Bottom - 40));
        }
        _floating.Add(new PaperDockFloating { Id = "float_" + (_windowCounter++), PanelId = panelId, Rect = new UiRect(x, y, w, h) });
        return true;
    }

    public void ClosePanel(string panelId)
    {
        var leaf = FindLeafOfPanel(panelId);
        if (leaf != null)
        {
            leaf.Tabs.Remove(panelId);
            if (leaf.ActiveTab == panelId) leaf.ActiveTab = leaf.Tabs.Count > 0 ? leaf.Tabs[^1] : "";
            if (leaf.Tabs.Count == 0) RemoveLeaf(leaf);
        }
        var win = FindFloatingOfPanel(panelId);
        if (win != null) { _floating.Remove(win); if (_dragWindow == win) { _dragMode = DragMode.None; _dragWindow = null; } }
        if (_menuPanelId == panelId) CloseTabMenu();
    }

    private void RemoveLeaf(PaperDockLeaf leaf)
    {
        if (leaf.Parent == null) { if (_root == leaf) _root = null; return; }
        var parent = leaf.Parent; int idx = parent.Children.IndexOf(leaf); if (idx < 0) return;
        parent.Children.RemoveAt(idx); parent.Ratios.RemoveAt(idx); leaf.Parent = null;
        if (parent.Children.Count == 1)
        {
            var only = parent.Children[0]; var gp = parent.Parent;
            if (gp == null) { _root = only; only.Parent = null; }
            else { int pi = gp.Children.IndexOf(parent); if (pi >= 0) { gp.Children[pi] = only; only.Parent = gp; } }
        }
        else if (parent.Children.Count == 0)
        {
            var gp = parent.Parent;
            if (gp == null) _root = null;
            else
            {
                int pi = gp.Children.IndexOf(parent);
                if (pi >= 0)
                {
                    gp.Children.RemoveAt(pi); gp.Ratios.RemoveAt(pi);
                    if (gp.Children.Count == 1)
                    {
                        var only = gp.Children[0]; var ggp = gp.Parent;
                        if (ggp == null) { _root = only; only.Parent = null; }
                        else { int ggi = ggp.Children.IndexOf(gp); if (ggi >= 0) { ggp.Children[ggi] = only; only.Parent = ggp; } }
                    }
                }
            }
        }
        NormalizeRatios(parent);
    }

    private static void NormalizeRatios(PaperDockSplit s)
    {
        if (s.Children.Count == 0) return;
        while (s.Ratios.Count < s.Children.Count) s.Ratios.Add(1f);
        float sum = 0; foreach (var r in s.Ratios) sum += MathF.Max(0.01f, r);
        for (int i = 0; i < s.Ratios.Count; i++) s.Ratios[i] = MathF.Max(0.01f, s.Ratios[i]) / sum;
    }

    private void DockPanelInternal(string panelId, PaperDockLeaf target, DockZone zone)
    {
        if (target == null) return;
        var oldLeaf = FindLeafOfPanel(panelId);
        var oldWin = FindFloatingOfPanel(panelId);
        if (zone == DockZone.None) zone = DockZone.Center;
        if (oldLeaf == target && zone == DockZone.Center) { target.ActiveTab = panelId; return; }
        if (oldLeaf == target && oldLeaf.Tabs.Count == 1) return; // cannot split a lone tab against itself
        if (oldLeaf != null)
        {
            oldLeaf.Tabs.Remove(panelId);
            if (oldLeaf.ActiveTab == panelId) oldLeaf.ActiveTab = oldLeaf.Tabs.Count > 0 ? oldLeaf.Tabs[^1] : "";
            if (oldLeaf.Tabs.Count == 0) RemoveLeaf(oldLeaf);
        }
        if (oldWin != null) _floating.Remove(oldWin);
        if (!IsLeafInTree(target)) target = FirstLeaf(_root);
        if (target == null) return;
        if (zone == DockZone.Center)
        {
            if (!target.Tabs.Contains(panelId)) target.Tabs.Add(panelId);
            target.ActiveTab = panelId; return;
        }
        var newLeaf = new PaperDockLeaf { Id = "leaf_" + Guid.NewGuid().ToString("N")[..6], Tabs = { panelId }, ActiveTab = panelId };
        bool horizontal = zone is DockZone.Left or DockZone.Right;
        bool before = zone is DockZone.Left or DockZone.Top;
        var parent = target.Parent;
        int idx = parent != null ? parent.Children.IndexOf(target) : -1;
        var split = new PaperDockSplit { Id = "split_" + Guid.NewGuid().ToString("N")[..6], Horizontal = horizontal };
        PaperDockNode first = before ? newLeaf : target; PaperDockNode second = before ? target : newLeaf;
        split.Children.Add(first); split.Children.Add(second); split.Ratios.Add(0.5f); split.Ratios.Add(0.5f);
        if (parent == null) { _root = split; split.Parent = null; }
        else { parent.Children[idx] = split; split.Parent = parent; }
        first.Parent = split; second.Parent = split;
    }

    // ================================================================ build (called every frame from the host)
    public void Build(PaperUi ui)
    {
        TickDrag(ui);
        using (ui.Box("dock.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Clip().OnPostLayout(r => _bounds = r).Enter())
        {
            // _leafRects intentionally survives the build: TickDrag/BuildGuide read the previous frame's leaf rects
            // (layout callbacks only refresh them at the end of this frame); stale entries are filtered by IsLeafInTree.
            _tabRects.Clear(); _splitRects.Clear();
            if (_root == null) ui.Label("dock.empty", "No dock layout. Use the Window menu to open panels.", 14f, ui.Theme.TextDim).Padding(20, 16);
            else BuildNode(ui, _root, Axis.Both, 1f);
        }
        for (int i = 0; i < _floating.Count; i++) BuildFloating(ui, _floating[i]);
        if (_dragMode == DragMode.WindowMove && _dragWindow != null) BuildGuide(ui);
        BuildTabMenu(ui);
    }

    private enum Axis { Both, Horizontal, Vertical }

    private static void ApplyAxis(UiBuilder b, Axis axis, float weight)
    {
        switch (axis)
        {
            case Axis.Both: b.Width(UnitValue.Stretch()).Height(UnitValue.Stretch()); break;
            case Axis.Horizontal: b.Width(UnitValue.Stretch(MathF.Max(0.01f, weight))); break;
            case Axis.Vertical: b.Height(UnitValue.Stretch(MathF.Max(0.01f, weight))); break;
        }
    }

    private void BuildNode(PaperUi ui, PaperDockNode node, Axis axis, float weight)
    {
        if (node is PaperDockLeaf leaf) { BuildLeaf(ui, leaf, axis, weight); return; }
        var split = (PaperDockSplit)node;
        NormalizeRatios(split);
        var b = split.Horizontal ? ui.Row("dock.split." + split.Id) : ui.Column("dock.split." + split.Id);
        b.Clip(); ApplyAxis(b, axis, weight);
        b.OnPostLayout(r => _splitRects[split] = r);
        using (b.Enter())
        {
            for (int i = 0; i < split.Children.Count; i++)
            {
                BuildNode(ui, split.Children[i], split.Horizontal ? Axis.Horizontal : Axis.Vertical, i < split.Ratios.Count ? split.Ratios[i] : 1f);
                if (i < split.Children.Count - 1) BuildSplitter(ui, split, i);
            }
        }
    }

    private void BuildSplitter(PaperUi ui, PaperDockSplit split, int index)
    {
        var t = ui.Theme;
        bool dragging = _dragMode == DragMode.Splitter && _splitNode == split && _splitIndex == index;
        var s = split.Horizontal ? ui.Box("dock.splitter." + split.Id + "." + index).Width(SplitterSize) : ui.Box("dock.splitter." + split.Id + "." + index).Height(SplitterSize);
        s.BackgroundColor(t.Splitter)
            .Hovered.BackgroundColor(t.SplitterHover).End()
            .If(dragging).BackgroundColor(t.Accent).End()
            .OnPress(() => BeginSplitterDrag(ui, split, index));
    }

    private void BeginSplitterDrag(PaperUi ui, PaperDockSplit split, int index)
    {
        if (_dragMode != DragMode.None) return;
        if (index < 0 || index + 1 >= split.Ratios.Count) return;
        NormalizeRatios(split);
        var p = ui.PointerPosition;
        _dragMode = DragMode.Splitter; _splitNode = split; _splitIndex = index;
        _splitStartPos = split.Horizontal ? p.X : p.Y;
        _ratioA = split.Ratios[index]; _ratioB = split.Ratios[index + 1];
        _splitSpan = _splitRects.TryGetValue(split, out var sr) ? (split.Horizontal ? sr.W : sr.H) : 0f;
    }

    private void BuildLeaf(PaperUi ui, PaperDockLeaf leaf, Axis axis, float weight)
    {
        var t = ui.Theme;
        leaf.Tabs.RemoveAll(id => !_panels.ContainsKey(id));
        if (leaf.Tabs.Count > 0 && !leaf.Tabs.Contains(leaf.ActiveTab)) leaf.ActiveTab = leaf.Tabs[0];
        var b = ui.Column("dock." + leaf.Id).Clip();
        ApplyAxis(b, axis, weight);
        b.BackgroundColor(t.PanelBg).OnPostLayout(r => { leaf.LastRect = r; _leafRects[leaf] = r; });
        using (b.Enter())
        {
            BuildTabBar(ui, leaf);
            var content = ui.Box("dock." + leaf.Id + ".content").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
            using (content.Enter())
            {
                if (leaf.ActiveTab != null && _panels.TryGetValue(leaf.ActiveTab, out var activePanel))
                {
                    try { activePanel.Build?.Invoke(ui); }
                    catch (Exception ex)
                    {
                        LastError = $"Panel '{activePanel.Id}' build error: {ex.Message}";
                        ui.Label("dock.panelError." + activePanel.Id, "Panel error: " + ex.Message, 14f, t.Danger).Padding(12, 10);
                    }
                }
                else ui.Label("dock.emptyLeaf." + leaf.Id, "Empty dock", 14f, t.TextDisabled).Padding(12, 10);
            }
        }
    }

    private void BuildTabBar(PaperUi ui, PaperDockLeaf leaf)
    {
        var t = ui.Theme;
        float fs = MathF.Max(12f, t.BaseFontSize - 2f);
        float tabH = TabBarHeight - 4f;
        var bar = ui.Row("dock.tabs." + leaf.Id).Height(TabBarHeight).Width(UnitValue.Stretch()).BackgroundColor(t.TabBarBg)
            .Padding(4, 0).Gap(2).AlignItems(UiAlign.Center).Clip()
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1, r.W, 1, t.Border));
        using (bar.Enter())
        {
            foreach (var pid in leaf.Tabs)
            {
                if (!_panels.TryGetValue(pid, out var panel)) continue;
                string title = panel.Title, icon = panel.Icon; bool closable = panel.Closable;
                float tw = MathF.Min(190f, MathF.Max(86f, ui.TextWidth(title, fs) + 58f));
                bool active = pid == leaf.ActiveTab;
                var tab = ui.Row("tab." + pid).Height(tabH).Width(tw).Padding(7, 0).Gap(6).Rounded(6).AlignItems(UiAlign.Center).Clip()
                    .BackgroundColor(UiColor.Transparent).TextColor(active ? t.Text : t.TextDim)
                    .Hovered.BackgroundColor(t.TabHoverBg).End()
                    .If(active).BackgroundColor(t.TabActiveBg).End()
                    .OnPress(() => BeginTabPress(ui, leaf, pid))
                    .OnRightClick(() => OpenTabMenu(pid, leaf, ui.PointerPosition));
                if (active) tab.DrawForeground((dl, r) => dl.DrawRect(r.X + 6, r.Y + 0.5f, r.W - 12, 2f, t.Accent, 1f));
                tab.OnPostLayout(r => _tabRects[pid] = r);
                using (tab.Enter())
                {
                    ui.Box("icon").Size(14).Icon(icon, 14, active ? t.Accent : t.TextDim).IsNotInteractable();
                    ui.Box("title").Width(UnitValue.Stretch()).Text(title).FontSize(fs).TextColor(active ? t.Text : t.TextDim).TextTruncate().IsNotInteractable();
                    if (closable)
                    {
                        var close = ui.Box("close").Size(18).Rounded(4).Hovered.BackgroundColor(t.Hover).End()
                            .Icon("close", 11, t.TextDim).StopPropagation()
                            .OnClick(() => ClosePanel(pid));
                        _ = close;
                    }
                }
            }
        }
    }

    private void BeginTabPress(PaperUi ui, PaperDockLeaf leaf, string pid)
    {
        leaf.ActiveTab = pid;
        if (_dragMode != DragMode.None) return;
        var p = ui.PointerPosition;
        _dragMode = DragMode.TabPending; _pendingLeaf = leaf; _pendingPanelId = pid; _pressPos = p;
        _tabGrabOffset = _tabRects.TryGetValue(pid, out var tr) ? MathF.Max(0f, p.X - tr.X) : 40f;
    }

    private void OpenTabMenu(string pid, PaperDockLeaf leaf, Vector2 pos)
    {
        _menuPanelId = pid; _menuLeafId = leaf?.Id ?? ""; _menuPos = pos;
    }

    private void CloseTabMenu() { _menuPanelId = null; _menuLeafId = null; }

    private void BuildTabMenu(PaperUi ui)
    {
        if (_menuPanelId == null) return;
        var t = ui.Theme;
        string pid = _menuPanelId; string leafId = _menuLeafId;
        var panel = _panels.GetValueOrDefault(pid);
        float w = 210f;
        float mx = Math.Clamp(_menuPos.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float my = Math.Clamp(_menuPos.Y, 4f, MathF.Max(4f, ui.Height - 120f));
        ui.Backdrop("dock.menu.backdrop", CloseTabMenu);
        using (ui.PopupPanel("dock.menu.panel", mx, my, w).Padding(4).Gap(1).Enter())
        {
            ui.MenuItem("dock.menu.float", 0, "Float in New Window", () =>
            {
                CloseTabMenu();
                var leaf = FindLeaf(_root, leafId) ?? FindLeafOfPanel(pid);
                if (leaf != null)
                {
                    var win = DetachToFloating(leaf, pid, mx + 20f, my + 20f);
                    _floating.Remove(win); _floating.Add(win);
                }
                else if (!IsPanelOpen(pid)) OpenPanelFloating(pid, new UiRect(mx + 20f, my + 20f, 520f, 380f));
            }, icon: "float").Name("dock.menu.float");
            if (panel != null && panel.Closable)
            {
                ui.Separator("dock.menu.sep");
                ui.MenuItem("dock.menu.close", 1, "Close", () => { CloseTabMenu(); ClosePanel(pid); }, icon: "close").Name("dock.menu.close");
            }
        }
    }

    // ================================================================ floating windows
    private UiRect ClampRect(UiRect r, PaperUi ui)
    {
        bool has = _bounds.W > 0 && _bounds.H > 0;
        float bx = has ? _bounds.X : 0f, by = has ? _bounds.Y : 0f;
        float br = has ? _bounds.Right : ui.Width, bb = has ? _bounds.Bottom : ui.Height;
        if (r.Right > br) r.X = br - r.W;
        if (r.X < bx - r.W + 120f) r.X = MathF.Max(bx - r.W + 120f, br - r.W);
        if (r.Bottom > bb) r.H = MathF.Max(140f, bb - r.Y);
        return r;
    }

    private void BuildFloating(PaperUi ui, PaperDockFloating win)
    {
        var t = ui.Theme;
        var r = ClampRect(win.Rect, ui); win.Rect = r;
        bool mine = _dragMode == DragMode.WindowMove && _dragWindow == win;
        var panel = _panels.GetValueOrDefault(win.PanelId);
        string pid = win.PanelId;
        var w = ui.Column("window." + pid).MoveToRoot().Layer(PaperUi.LayerOverlay).Position(r.X, r.Y).Size(r.W, r.H)
            .BackgroundColor(t.FloatingBg).Border(mine ? t.Accent : t.BorderStrong, mine ? 1.6f : 1f).Rounded(8).BoxShadow(t.Shadow, 18f, 0f, 6f).Clip();
        using (w.Enter())
        {
            var tb = ui.Row("window." + pid + ".title").Height(FloatingTitleHeight).Width(UnitValue.Stretch()).BackgroundColor(t.FloatingTitleBg)
                .Padding(10, 0).Gap(6).AlignItems(UiAlign.Center).Clip()
                .DrawForeground((dl, br) => dl.DrawRect(br.X, br.Bottom - 1, br.W, 1, t.Border))
                .OnPress(() => BeginWindowPress(ui, win));
            using (tb.Enter())
            {
                ui.Box("icon").Size(14).Icon(panel?.Icon ?? "component", 14, t.Accent).IsNotInteractable();
                ui.Box("title").Width(UnitValue.Stretch()).Text(panel?.Title ?? pid).FontSize(MathF.Max(12f, t.BaseFontSize - 1f)).Bold().TextColor(t.Text).TextTruncate().IsNotInteractable();
                ui.IconButton("window." + pid + ".dock", "dock", () => DockBack(win), tint: t.TextDim, iconSize: 14, tooltip: "Dock back", size: 22f).StopPropagation();
                ui.IconButton("window." + pid + ".close", "close", () => ClosePanel(pid), tint: t.TextDim, iconSize: 13, tooltip: "Close", size: 22f).StopPropagation();
            }
            var content = ui.Box("window." + pid + ".content").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Clip();
            using (content.Enter())
            {
                if (panel != null)
                {
                    try { panel.Build?.Invoke(ui); }
                    catch (Exception ex)
                    {
                        LastError = $"Panel '{panel.Id}' build error: {ex.Message}";
                        ui.Label("window." + pid + ".error", "Panel error: " + ex.Message, 14f, t.Danger).Padding(12, 10);
                    }
                }
            }
            ui.Box("window." + pid + ".grip").PositionType(UiPositionType.SelfDirected).Right(0).Bottom(0).Size(16, 16)
                .Draw((dl, gr) =>
                {
                    dl.DrawLine(gr.Right - 3.5f, gr.Bottom - 11f, gr.Right - 11f, gr.Bottom - 3.5f, t.TextDim, 1.5f);
                    dl.DrawLine(gr.Right - 3.5f, gr.Bottom - 6f, gr.Right - 6f, gr.Bottom - 3.5f, t.TextDim, 1.5f);
                })
                .OnPress(() =>
                {
                    if (_dragMode != DragMode.None) return;
                    _dragMode = DragMode.WindowResize; _dragWindow = win; _resizeStartRect = win.Rect; _resizeStartMouse = ui.PointerPosition;
                });
        }
    }

    private void BeginWindowPress(PaperUi ui, PaperDockFloating win)
    {
        if (_dragMode != DragMode.None) return;
        if (ui.DoubleClick) { DockBack(win); return; }
        var ptr = ui.PointerPosition;
        if (_floating.Remove(win)) _floating.Add(win);
        _dragMode = DragMode.WindowMove; _dragWindow = win;
        _dragOffset = ptr - new Vector2(win.Rect.X, win.Rect.Y);
        _dragOrigin = ptr; ResetGuide();
    }

    private void DockBack(PaperDockFloating win)
    {
        string pid = win.PanelId;
        _floating.Remove(win);
        if (_dragWindow == win) { _dragMode = DragMode.None; _dragWindow = null; }
        ResetGuide();
        var target = FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root);
        if (target == null) { target = new PaperDockLeaf { Id = "center" }; _root = target; }
        DockPanelInternal(pid, target, DockZone.Center);
    }

    // ================================================================ pointer-driven drag state
    private void TickDrag(PaperUi ui)
    {
        var ptr = ui.PointerPosition;
        if (_dragMode == DragMode.TabPending)
        {
            if (!ui.LeftDown) { _dragMode = DragMode.None; _pendingLeaf = null; _pendingPanelId = null; }
            else if ((ptr - _pressPos).Length() > 5f) StartTabDrag(ui, ptr);
            return;
        }
        if (_dragMode == DragMode.Splitter)
        {
            if (!ui.LeftDown || _splitNode == null) { _dragMode = DragMode.None; _splitNode = null; return; }
            float total = _splitSpan - SplitterSize * Math.Max(0, _splitNode.Children.Count - 1);
            float delta = ((_splitNode.Horizontal ? ptr.X : ptr.Y) - _splitStartPos) / MathF.Max(1f, total);
            float pair = _ratioA + _ratioB; float minR = MathF.Min(0.08f, pair * 0.3f);
            float na = Math.Clamp(_ratioA + delta, minR, pair - minR); float nb = pair - na;
            if (_splitIndex >= 0 && _splitIndex + 1 < _splitNode.Ratios.Count)
            {
                _splitNode.Ratios[_splitIndex] = na; _splitNode.Ratios[_splitIndex + 1] = nb;
            }
            return;
        }
        if (_dragMode == DragMode.WindowMove && _dragWindow != null)
        {
            if (ui.LeftDown)
            {
                float nx = ptr.X - _dragOffset.X, ny = ptr.Y - _dragOffset.Y;
                var r = _dragWindow.Rect;
                bool has = _bounds.W > 0 && _bounds.H > 0;
                float bx = has ? _bounds.X : 0f, by = has ? _bounds.Y : 0f, br = has ? _bounds.Right : ui.Width, bb = has ? _bounds.Bottom : ui.Height;
                nx = Math.Clamp(nx, bx - r.W + 120f, br - 80f);
                ny = Math.Clamp(ny, by, bb - 40f);
                _dragWindow.Rect = new UiRect(nx, ny, r.W, r.H);
                UpdateGuide(ptr);
            }
            else
            {
                UpdateGuide(ptr);
                if (_guideLeaf != null && _guideZone != DockZone.None && _dragWindow != null)
                {
                    string pid = _dragWindow.PanelId; var target = _guideLeaf; var zone = _guideZone;
                    _floating.Remove(_dragWindow);
                    _dragMode = DragMode.None; _dragWindow = null; ResetGuide();
                    DockPanelInternal(pid, target, zone);
                }
                else { _dragMode = DragMode.None; _dragWindow = null; ResetGuide(); }
            }
            return;
        }
        if (_dragMode == DragMode.WindowResize && _dragWindow != null)
        {
            if (ui.LeftDown)
            {
                var r = _dragWindow.Rect;
                float w = MathF.Max(260f, _resizeStartRect.W + (ptr.X - _resizeStartMouse.X));
                float h = MathF.Max(180f, _resizeStartRect.H + (ptr.Y - _resizeStartMouse.Y));
                bool has = _bounds.W > 0 && _bounds.H > 0;
                float maxR = has ? _bounds.Right : ui.Width, maxB = has ? _bounds.Bottom : ui.Height;
                _dragWindow.Rect = new UiRect(r.X, r.Y, MathF.Min(w, MathF.Max(260f, maxR - r.X)), MathF.Min(h, MathF.Max(180f, maxB - r.Y)));
            }
            else _dragMode = DragMode.None;
        }
    }

    private void StartTabDrag(PaperUi ui, Vector2 ptr)
    {
        if (_pendingLeaf == null || _pendingPanelId == null) { _dragMode = DragMode.None; return; }
        var leaf = _pendingLeaf; var pid = _pendingPanelId;
        bool has = _bounds.W > 0 && _bounds.H > 0;
        float bx = has ? _bounds.X : 0f, by = has ? _bounds.Y : 0f, br = has ? _bounds.Right : ui.Width, bb = has ? _bounds.Bottom : ui.Height;
        float x = Math.Clamp(ptr.X - _tabGrabOffset, bx - 400f, br - 80f);
        float y = Math.Clamp(ptr.Y - 14f, by, bb - 40f);
        var win = DetachToFloating(leaf, pid, x, y);
        _dragWindow = win; _dragMode = DragMode.WindowMove;
        _dragOffset = new Vector2(_tabGrabOffset, 14f); _dragOrigin = ptr;
        _pendingLeaf = null; _pendingPanelId = null; ResetGuide();
    }

    private PaperDockFloating DetachToFloating(PaperDockLeaf leaf, string pid, float x, float y)
    {
        float w = 520f, h = 380f;
        if (leaf != null && leaf.LastRect.W > 0)
        {
            w = Math.Clamp(leaf.LastRect.W * 0.72f, 360f, 760f);
            h = Math.Clamp(leaf.LastRect.H * 0.72f, 260f, 560f);
        }
        if (leaf != null && leaf.Tabs.Remove(pid))
        {
            if (leaf.ActiveTab == pid) leaf.ActiveTab = leaf.Tabs.Count > 0 ? leaf.Tabs[^1] : "";
            if (leaf.Tabs.Count == 0) RemoveLeaf(leaf);
        }
        bool has = _bounds.W > 0 && _bounds.H > 0;
        float bx = has ? _bounds.X : 0f, by = has ? _bounds.Y : 0f, br = has ? _bounds.Right : x + w + 400f, bb = has ? _bounds.Bottom : y + h + 400f;
        x = Math.Clamp(x, bx - w + 120f, MathF.Max(bx - w + 120f, br - 80f));
        y = Math.Clamp(y, by, MathF.Max(by, bb - 40f));
        var win = new PaperDockFloating { Id = "float_" + (_windowCounter++), PanelId = pid, Rect = new UiRect(x, y, w, h) };
        _floating.Add(win);
        return win;
    }

    // ================================================================ docking guide (VS-style 5-way cross)
    private const float GuideButtonSize = 26f, GuideArm = 32f;
    private static readonly DockZone[] GuideZones = { DockZone.Top, DockZone.Left, DockZone.Center, DockZone.Right, DockZone.Bottom };

    private void ResetGuide() { _guideLeaf = null; _guideZone = DockZone.None; }

    private static string ZoneName(DockZone z) => z switch { DockZone.Left => "left", DockZone.Right => "right", DockZone.Top => "top", DockZone.Bottom => "bottom", _ => "center" };

    private UiRect GuideButton(DockZone zone)
    {
        float h = GuideButtonSize * 0.5f; float cx = _guideAnchor.X, cy = _guideAnchor.Y;
        return zone switch
        {
            DockZone.Top => new UiRect(cx - h, cy - GuideArm - h, GuideButtonSize, GuideButtonSize),
            DockZone.Bottom => new UiRect(cx - h, cy + GuideArm - h, GuideButtonSize, GuideButtonSize),
            DockZone.Left => new UiRect(cx - GuideArm - h, cy - h, GuideButtonSize, GuideButtonSize),
            DockZone.Right => new UiRect(cx + GuideArm - h, cy - h, GuideButtonSize, GuideButtonSize),
            _ => new UiRect(cx - h, cy - h, GuideButtonSize, GuideButtonSize),
        };
    }

    private DockZone HitGuide(Vector2 mouse)
    {
        if (_guideLeaf == null) return DockZone.None;
        foreach (var z in GuideZones) if (GuideButton(z).Contains(mouse)) return z;
        return DockZone.None;
    }

    private void UpdateGuide(Vector2 mouse)
    {
        if ((mouse - _dragOrigin).Length() < 26f) { ResetGuide(); return; }
        PaperDockLeaf leaf = null;
        foreach (var kv in _leafRects) if (IsLeafInTree(kv.Key) && kv.Value.Contains(mouse)) { leaf = kv.Key; break; }
        if (leaf != _guideLeaf)
        {
            _guideLeaf = leaf; _guideZone = DockZone.None;
            if (leaf != null && _leafRects.TryGetValue(leaf, out var lr))
            {
                var c = new UiRect(lr.X, lr.Y + TabBarHeight, lr.W, MathF.Max(0f, lr.H - TabBarHeight));
                if (c.W <= 0 || c.H <= 0) c = lr;
                float m = GuideArm + GuideButtonSize * 0.5f + 4f;
                _guideAnchor = new Vector2(
                    Math.Clamp(c.Center.X, c.X + m, MathF.Max(c.X + m, c.Right - m)),
                    Math.Clamp(c.Center.Y, c.Y + m, MathF.Max(c.Y + m, c.Bottom - m)));
            }
        }
        _guideZone = HitGuide(mouse);
    }

    private void BuildGuide(PaperUi ui)
    {
        if (_guideLeaf == null) return;
        var t = ui.Theme;
        if (!_leafRects.TryGetValue(_guideLeaf, out var hit) || hit.W <= 0) return;
        ui.Box("dock.drop.outline").MoveToRoot().Layer(PaperUi.LayerOverlay).Position(hit.X + 1.5f, hit.Y + 1.5f)
            .Width(UnitValue.Pixels(hit.W - 3f)).Height(UnitValue.Pixels(hit.H - 3f))
            .Border(t.Accent.WithAlpha(0.6f), 2f).Rounded(6).IsNotInteractable();
        var fgHot = t.IsLight ? UiColor.White : new UiColor(0.04f, 0.07f, 0.12f, 1f);
        foreach (var z in GuideZones)
        {
            var r = GuideButton(z); bool hot = _guideZone == z;
            ui.Box("dock.drop." + ZoneName(z)).MoveToRoot().Layer(PaperUi.LayerOverlay).Position(r.X, r.Y).Size(r.W, r.H).Rounded(5)
                .BackgroundColor(hot ? t.Accent : t.PopupBg).Border(hot ? t.AccentHover : t.BorderStrong, 1f).BoxShadow(t.Shadow, hot ? 10f : 6f, 0f, 2f)
                .Draw((dl, gr) => DrawGuideGlyph(dl, gr, z, hot ? fgHot : t.Text))
                .IsNotInteractable();
        }
    }

    /// <summary>Mini pane glyph: an outlined panel with the half the docked panel will take filled in.</summary>
    private static void DrawGuideGlyph(UiDrawList dl, UiRect r, DockZone zone, UiColor fg)
    {
        float w = 15f, h = 11f; float x = r.Center.X - w * 0.5f, y = r.Center.Y - h * 0.5f;
        dl.DrawStroke(x, y, w, h, fg, 1.25f, 1.5f);
        switch (zone)
        {
            case DockZone.Left: dl.DrawRect(x + 2, y + 2, w * 0.5f - 2.5f, h - 4, fg, 1f); break;
            case DockZone.Right: dl.DrawRect(x + w * 0.5f + 0.5f, y + 2, w * 0.5f - 2.5f, h - 4, fg, 1f); break;
            case DockZone.Top: dl.DrawRect(x + 2, y + 2, w - 4, h * 0.5f - 2.5f, fg, 1f); break;
            case DockZone.Bottom: dl.DrawRect(x + 2, y + h * 0.5f + 0.5f, w - 4, h * 0.5f - 2.5f, fg, 1f); break;
            default:
                dl.DrawRect(x + 2, y + 2, w - 4, 2.6f, fg, 0.8f);
                dl.DrawRect(x + 2, y + 6f, w - 4, h - 8f, fg, 0.8f);
                break;
        }
    }

    public void ResetInteraction()
    {
        _dragMode = DragMode.None; _dragWindow = null; _pendingLeaf = null; _pendingPanelId = null; _splitNode = null; ResetGuide(); CloseTabMenu();
    }
}
