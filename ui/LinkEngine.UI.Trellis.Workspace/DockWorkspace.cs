using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.UI.Trellis.Workspace;

public enum DockZone { None, Center, Left, Right, Top, Bottom }

/// <summary>A dockable panel: metadata plus a factory that creates its persistent content widget once.</summary>
public sealed class DockPanelInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "component";
    public bool Closable { get; set; } = true;
    public Func<Widget> ContentFactory { get; set; }
    private Widget _content;
    public Widget GetOrCreateContent() => _content ??= ContentFactory?.Invoke();
}

public abstract class DockNode { public DockSplit Parent { get; internal set; } }

public sealed class DockLeaf : DockNode
{
    public string Id { get; set; } = "leaf";
    public List<string> Tabs { get; set; } = new();
    public string ActiveTab { get; set; } = "";
    internal UiRect LastRect;
    internal UiRect ContentArea;
}

public sealed class DockSplit : DockNode
{
    public string Id { get; set; } = "split";
    /// <summary>True = children side by side (left to right); false = stacked top to bottom.</summary>
    public bool Horizontal { get; set; } = true;
    public List<DockNode> Children { get; set; } = new();
    public List<float> Ratios { get; set; } = new();
}

public sealed class DockFloating
{
    public string Id { get; set; } = "";
    public string PanelId { get; set; } = "";
    public UiRect Rect;
    public OverlayOptions Options;
    internal DockFloatingWidget Widget;
    internal OverlayHandle Handle;
    internal bool Docking;
}

/// <summary>
/// Dockable workspace widget: split tree with tabbed leaves, draggable splitters, tab tear-off into floating windows
/// (overlay Window entries) and a VS-style five-way drop guide. Panel content widgets are persistent and re-parented
/// between the dock and floating windows without being rebuilt.
/// Automation regions: <c>dock.&lt;leafId&gt;</c>, <c>dock.&lt;leafId&gt;.content</c>, <c>tab.&lt;panelId&gt;</c>,
/// <c>window.&lt;panelId&gt;</c> (+ .title/.dock/.close/.content), <c>dock.drop.&lt;zone&gt;</c>.
/// </summary>
public sealed class DockWorkspace : FreePanel
{
    public const float TabBarHeight = 33f;
    public const float FloatingTitleHeight = 32f;
    public const float SplitterSize = 4f;

    private readonly Dictionary<string, DockPanelInfo> _panels = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DockPanelInfo> _panelOrder = new();
    private readonly List<DockFloating> _floating = new();
    private readonly Dictionary<DockLeaf, UiRect> _leafRects = new();
    private readonly Dictionary<DockSplit, UiRect> _splitRects = new();
    private readonly List<TabHit> _tabHits = new();
    private readonly List<SplitterHit> _splitterHits = new();
    private readonly List<DockLeaf> _leavesScratch = new();
    private DockNode _root;
    private UiRect _area;
    private string _defaultDockLeafId = "center";
    private string _lastError = "";
    private int _windowCounter;

    private sealed class TabHit { public DockLeaf Leaf; public string PanelId; public UiRect Rect, CloseRect; public bool Closable; }
    private sealed class SplitterHit { public DockSplit Split; public int Index; public UiRect Rect; }

    private enum DragMode { None, TabPending, WindowMove, Splitter }
    private DragMode _dragMode = DragMode.None;
    private DockLeaf _pendingLeaf; private string _pendingPanelId; private Vector2 _pressPos; private float _tabGrabOffset;
    private DockFloating _dragWindow; private Vector2 _dragOffset, _dragOrigin;
    private DockSplit _splitNode; private int _splitIndex; private float _splitStartPos, _splitSpan, _ratioA, _ratioB;

    private DockLeaf _guideLeaf; private DockZone _guideZone = DockZone.None; private Vector2 _guideAnchor;
    private DockGuideWidget _guideWidget; private OverlayHandle _guideHandle;

    public string DefaultDockLeafId { get => _defaultDockLeafId; set => _defaultDockLeafId = value; }
    public DockNode Root => _root;
    public IReadOnlyList<DockFloating> FloatingWindows => _floating;
    public IReadOnlyList<DockPanelInfo> Panels => _panelOrder;
    public bool IsDragging => _dragMode == DragMode.WindowMove;
    public string LastError { get => _lastError; private set => _lastError = value; }
    public int FloatingCount => _floating.Count;
    public DockZone GuideZone => _guideZone;
    public bool IsGuideVisible => _guideLeaf != null;
    public Vector2 PointerPositionSafe => Ui?.PointerPosition ?? Vector2.Zero;
    internal void DockBackPublic(DockFloating win) => DockBack(win);
    internal UiRect LeafRectForGuide => _guideLeaf != null && _leafRects.TryGetValue(_guideLeaf, out var r) ? r : UiRect.Empty;

    // ================================================================ registry & layout model
    public void RegisterPanel(DockPanelInfo panel)
    {
        if (string.IsNullOrEmpty(panel.Id)) throw new ArgumentException("Panel needs an id");
        if (!_panels.ContainsKey(panel.Id)) _panelOrder.Add(panel);
        _panels[panel.Id] = panel;
    }

    public DockPanelInfo GetPanel(string id) => id != null && _panels.TryGetValue(id, out var p) ? p : null;
    public bool HasPanel(string id) => id != null && _panels.ContainsKey(id);

    public static DockLeaf Leaf(string id, params string[] tabs) => new() { Id = id, Tabs = tabs.ToList(), ActiveTab = tabs.Length > 0 ? tabs[0] : "" };

    public static DockSplit Split(bool horizontal, params (DockNode node, float ratio)[] children)
    {
        var s = new DockSplit { Id = "split_" + Guid.NewGuid().ToString("N")[..6], Horizontal = horizontal };
        foreach (var (node, ratio) in children) { s.Children.Add(node); s.Ratios.Add(ratio); node.Parent = s; }
        return s;
    }

    public void SetLayout(DockNode root)
    {
        _root = root; if (_root != null) _root.Parent = null;
        CloseAllFloating();
        _dragMode = DragMode.None; ResetGuide();
        _leafRects.Clear(); _splitRects.Clear(); _tabHits.Clear(); _splitterHits.Clear();
        InvalidateLayout();
    }

    public void ClearLayout() => SetLayout(null);

    private void CloseAllFloating()
    {
        foreach (var w in _floating.ToArray())
        {
            if (w.Widget?.ContentWidget != null) w.Widget.ContentWidget.Parent?.Remove(w.Widget.ContentWidget);
            w.Handle?.Close();
        }
        _floating.Clear();
    }

    private DockLeaf FindLeaf(DockNode node, string id)
    {
        if (node == null || string.IsNullOrEmpty(id)) return null;
        if (node is DockLeaf l) return l.Id == id ? l : null;
        if (node is DockSplit s) foreach (var c in s.Children) { var r = FindLeaf(c, id); if (r != null) return r; }
        return null;
    }

    private DockLeaf FirstLeaf(DockNode node)
    {
        if (node is DockLeaf l) return l;
        if (node is DockSplit s) foreach (var c in s.Children) { var r = FirstLeaf(c); if (r != null) return r; }
        return null;
    }

    private void CollectLeaves(DockNode node, List<DockLeaf> leaves)
    {
        if (node is DockLeaf l) leaves.Add(l);
        else if (node is DockSplit s) foreach (var c in s.Children) CollectLeaves(c, leaves);
    }

    private DockLeaf FindLeafOfPanel(string panelId)
    {
        var leaves = new List<DockLeaf>(); CollectLeaves(_root, leaves);
        return leaves.FirstOrDefault(l => l.Tabs.Contains(panelId));
    }

    private DockFloating FindFloatingOfPanel(string panelId) => _floating.FirstOrDefault(w => w.PanelId == panelId);
    private bool IsLeafInTree(DockLeaf leaf) { var leaves = new List<DockLeaf>(); CollectLeaves(_root, leaves); return leaves.Contains(leaf); }

    public bool IsPanelOpen(string panelId) => FindLeafOfPanel(panelId) != null || FindFloatingOfPanel(panelId) != null;

    public string GetActiveTab(string leafId) => FindLeaf(_root, leafId)?.ActiveTab;

    public void ActivatePanel(string panelId)
    {
        var leaf = FindLeafOfPanel(panelId);
        if (leaf != null) { leaf.ActiveTab = panelId; UpdateAttachments(); InvalidateLayout(); return; }
        var win = FindFloatingOfPanel(panelId);
        if (win != null) { _floating.Remove(win); _floating.Add(win); }
    }

    public bool OpenPanel(string panelId, string targetLeafId = null, DockZone zone = DockZone.Center)
    {
        if (!_panels.TryGetValue(panelId, out _)) { LastError = $"DockWorkspace: unknown panel '{panelId}'."; return false; }
        if (IsPanelOpen(panelId)) { ActivatePanel(panelId); return true; }
        var target = FindLeaf(_root, targetLeafId) ?? FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root);
        if (target == null) { target = new DockLeaf { Id = string.IsNullOrEmpty(targetLeafId) ? "center" : targetLeafId }; _root = target; }
        DockPanelInternal(panelId, target, zone);
        return true;
    }

    public bool OpenPanelFloating(string panelId, UiRect rect)
    {
        if (!_panels.ContainsKey(panelId)) return false;
        if (IsPanelOpen(panelId)) { ActivatePanel(panelId); return true; }
        float w = MathF.Max(260f, rect.W), h = MathF.Max(180f, rect.H);
        float x = rect.X, y = rect.Y;
        if (_area.W > 0 && _area.H > 0)
        {
            x = Math.Clamp(rect.X, _area.X + 4f, MathF.Max(_area.X + 4f, _area.Right - w - 4f));
            y = Math.Clamp(rect.Y, _area.Y + 4f, MathF.Max(_area.Y + 4f, _area.Bottom - 40f));
        }
        CreateFloating(panelId, new UiRect(x, y, w, h));
        UpdateAttachments();
        InvalidateLayout();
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
        if (win != null) RemoveFloating(win);
        _dragMode = _dragMode == DragMode.TabPending && _pendingPanelId == panelId ? DragMode.None : _dragMode;
        UpdateAttachments();
        InvalidateLayout();
    }

    private void RemoveLeaf(DockLeaf leaf)
    {
        if (leaf.Parent == null) { if (_root == leaf) _root = null; return; }
        var parent = leaf.Parent; int idx = parent.Children.IndexOf(leaf); if (idx < 0) return;
        parent.Children.RemoveAt(idx); parent.Ratios.RemoveAt(idx); leaf.Parent = null;
        CollapseOrPrune(parent);
        NormalizeRatios(parent);
    }

    private void CollapseOrPrune(DockSplit parent)
    {
        if (parent.Children.Count == 1)
        {
            var only = parent.Children[0]; var gp = parent.Parent;
            if (gp == null) { _root = only; only.Parent = null; }
            else { int pi = gp.Children.IndexOf(parent); if (pi >= 0) { gp.Children[pi] = only; only.Parent = gp; } }
        }
        else if (parent.Children.Count == 0)
        {
            var gp = parent.Parent;
            if (gp == null) { _root = null; return; }
            int pi = gp.Children.IndexOf(parent);
            if (pi < 0) return;
            gp.Children.RemoveAt(pi); gp.Ratios.RemoveAt(pi);
            CollapseOrPrune(gp);
            NormalizeRatios(gp);
        }
    }

    private static void NormalizeRatios(DockSplit s)
    {
        if (s.Children.Count == 0) return;
        while (s.Ratios.Count < s.Children.Count) s.Ratios.Add(1f);
        float sum = 0f; foreach (var r in s.Ratios) sum += MathF.Max(0.01f, r);
        for (int i = 0; i < s.Ratios.Count; i++) s.Ratios[i] = MathF.Max(0.01f, s.Ratios[i]) / sum;
    }

    private void DockPanelInternal(string panelId, DockLeaf target, DockZone zone)
    {
        if (target == null) return;
        var oldLeaf = FindLeafOfPanel(panelId);
        var oldWin = FindFloatingOfPanel(panelId);
        if (zone == DockZone.None) zone = DockZone.Center;
        if (oldLeaf == target && zone == DockZone.Center) { target.ActiveTab = panelId; UpdateAttachments(); InvalidateLayout(); return; }
        if (oldLeaf == target && oldLeaf.Tabs.Count == 1) return;
        if (oldLeaf != null)
        {
            oldLeaf.Tabs.Remove(panelId);
            if (oldLeaf.ActiveTab == panelId) oldLeaf.ActiveTab = oldLeaf.Tabs.Count > 0 ? oldLeaf.Tabs[^1] : "";
            if (oldLeaf.Tabs.Count == 0) RemoveLeaf(oldLeaf);
        }
        if (oldWin != null) RemoveFloating(oldWin);
        if (!IsLeafInTree(target)) target = FirstLeaf(_root);
        if (target == null) { target = new DockLeaf { Id = "center" }; _root = target; }
        if (zone == DockZone.Center)
        {
            if (!target.Tabs.Contains(panelId)) target.Tabs.Add(panelId);
            target.ActiveTab = panelId;
            UpdateAttachments(); InvalidateLayout();
            return;
        }
        var newLeaf = new DockLeaf { Id = "leaf_" + Guid.NewGuid().ToString("N")[..6], Tabs = { panelId }, ActiveTab = panelId };
        bool horizontal = zone is DockZone.Left or DockZone.Right;
        bool before = zone is DockZone.Left or DockZone.Top;
        var parent = target.Parent;
        int idx = parent != null ? parent.Children.IndexOf(target) : -1;
        var split = new DockSplit { Id = "split_" + Guid.NewGuid().ToString("N")[..6], Horizontal = horizontal };
        DockNode first = before ? newLeaf : target; DockNode second = before ? target : newLeaf;
        split.Children.Add(first); split.Children.Add(second); split.Ratios.Add(0.5f); split.Ratios.Add(0.5f);
        if (parent == null) { _root = split; split.Parent = null; }
        else { parent.Children[idx] = split; split.Parent = parent; }
        first.Parent = split; second.Parent = split;
        UpdateAttachments(); InvalidateLayout();
    }

    // ================================================================ floating windows
    private DockFloating CreateFloating(string panelId, UiRect rect)
    {
        var win = new DockFloating { Id = "float_" + (_windowCounter++), PanelId = panelId, Rect = rect };
        var widget = new DockFloatingWidget(this, win);
        win.Widget = widget;
        win.Options = new OverlayOptions { Kind = OverlayKind.Window, ExplicitRect = rect, CloseOnAnchorDetached = false, Flip = false, ClampToViewport = false };
        _floating.Add(win);
        if (Ui != null) win.Handle = Ui.Overlay.Show(widget, win.Options);
        return win;
    }

    private void RemoveFloating(DockFloating win)
    {
        win.Docking = true;
        if (win.Widget != null)
        {
            var c = win.Widget.ContentWidget;
            if (c != null && c.Parent == win.Widget) win.Widget.Remove(c);
            win.Widget.ContentWidget = null;
        }
        win.Handle?.Close(); win.Handle = null;
        _floating.Remove(win);
        if (_dragWindow == win) { _dragWindow = null; _dragMode = DragMode.None; }
    }

    private void DockBack(DockFloating win)
    {
        string pid = win.PanelId;
        RemoveFloating(win);
        ResetGuide();
        var target = FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root);
        if (target == null) { target = new DockLeaf { Id = "center" }; _root = target; }
        DockPanelInternal(pid, target, DockZone.Center);
    }

    public override void OnAttached()
    {
        base.OnAttached();
        foreach (var win in _floating) if (win.Handle == null) { win.Handle = Ui.Overlay.Show(win.Widget, win.Options); }
        UpdateAttachments();
    }

    public override void OnDetached()
    {
        foreach (var win in _floating) { win.Handle?.Close(); win.Handle = null; }
        if (_guideHandle != null) { _guideHandle.Close(); _guideHandle = null; }
        base.OnDetached();
    }

    // ================================================================ attachments (panel content widgets)
    private readonly HashSet<Widget> _desired = new();
    private void UpdateAttachments()
    {
        _desired.Clear();
        _leavesScratch.Clear(); CollectLeaves(_root, _leavesScratch);
        foreach (var leaf in _leavesScratch)
        {
            if (string.IsNullOrEmpty(leaf.ActiveTab)) continue;
            if (_panels.TryGetValue(leaf.ActiveTab, out var info)) { var w = info.GetOrCreateContent(); if (w != null) _desired.Add(w); }
        }
        foreach (var w in _desired)
        {
            if (w.Parent == this) continue;
            w.Parent?.Remove(w);
            Add(w);
        }
        for (int i = Children.Count - 1; i >= 0; i--) { var c = Children[i]; if (!_desired.Contains(c)) Remove(c); }
        foreach (var win in _floating)
        {
            var info = win.PanelId != null && _panels.TryGetValue(win.PanelId, out var p) ? p : null;
            var w = info?.GetOrCreateContent();
            if (win.Widget != null && w != null && win.Widget.ContentWidget != w)
            {
                if (w.Parent != null && w.Parent != win.Widget) w.Parent.Remove(w);
                win.Widget.ContentWidget = w;
                if (w.Parent != win.Widget) win.Widget.Add(w);
            }
        }
    }

    // ================================================================ layout pass
    protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);

    protected override void ArrangeCore(UiRect rect)
    {
        _area = rect;
        UpdateAttachments();
        _tabHits.Clear(); _splitHitsClear(); _leafRects.Clear(); _splitRects.Clear();
        if (_root != null) ArrangeNode(_root, rect);
        base.ArrangeCore(rect);
    }

    private void _splitHitsClear() => _splitterHits.Clear();

    private void ArrangeNode(DockNode node, UiRect rect)
    {
        if (node is DockLeaf leaf) { ArrangeLeaf(leaf, rect); return; }
        var split = (DockSplit)node;
        NormalizeRatios(split);
        _splitRects[split] = rect;
        int n = split.Children.Count; if (n == 0) return;
        float span = split.Horizontal ? rect.W : rect.H;
        float usable = MathF.Max(0f, span - SplitterSize * Math.Max(0, n - 1));
        float cursor = split.Horizontal ? rect.X : rect.Y;
        for (int i = 0; i < n; i++)
        {
            float size = usable * (i < split.Ratios.Count ? split.Ratios[i] : 1f / n);
            UiRect cr = split.Horizontal ? new UiRect(cursor, rect.Y, size, rect.H) : new UiRect(rect.X, cursor, rect.W, size);
            ArrangeNode(split.Children[i], cr);
            cursor += size;
            if (i < n - 1)
            {
                UiRect sr = split.Horizontal ? new UiRect(cursor, rect.Y, SplitterSize, rect.H) : new UiRect(rect.X, cursor, rect.W, SplitterSize);
                _splitterHits.Add(new SplitterHit { Split = split, Index = i, Rect = sr });
                cursor += SplitterSize;
            }
        }
    }

    private void ArrangeLeaf(DockLeaf leaf, UiRect rect)
    {
        leaf.Tabs.RemoveAll(id => !_panels.ContainsKey(id));
        if (leaf.Tabs.Count > 0 && !leaf.Tabs.Contains(leaf.ActiveTab)) leaf.ActiveTab = leaf.Tabs[0];
        if (leaf.Tabs.Count == 0) leaf.ActiveTab = "";
        leaf.LastRect = rect; _leafRects[leaf] = rect;
        var content = new UiRect(rect.X, rect.Y + TabBarHeight, rect.W, MathF.Max(0f, rect.H - TabBarHeight));
        leaf.ContentArea = content;

        float fs = MathF.Max(12f, (Ui?.Theme.BaseFontSize ?? 16f) - 2f);
        float x = rect.X + 4f;
        foreach (var pid in leaf.Tabs)
        {
            if (!_panels.TryGetValue(pid, out var panel)) continue;
            float tw = MathF.Min(190f, MathF.Max(86f, (Ui?.Painter.TextWidth(panel.Title, fs) ?? 60f) + 58f));
            var tr = new UiRect(x, rect.Y + 2f, tw, TabBarHeight - 4f);
            var close = panel.Closable ? new UiRect(tr.Right - 22f, tr.Y + (tr.H - 18f) * 0.5f, 18f, 18f) : UiRect.Empty;
            _tabHits.Add(new TabHit { Leaf = leaf, PanelId = pid, Rect = tr, CloseRect = close, Closable = panel.Closable });
            x += tw + 2f;
        }

        if (!string.IsNullOrEmpty(leaf.ActiveTab) && _panels.TryGetValue(leaf.ActiveTab, out var active))
        {
            var w = active.GetOrCreateContent();
            if (w != null) Place(w, content.X - _area.X, content.Y - _area.Y, content.W, content.H);
        }
    }

    // ================================================================ interactions
    private Vector2 Pointer => Ui?.PointerPosition ?? Vector2.Zero;

    public override void OnPointerPressed(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        var p = e.Position;
        // splitter?
        foreach (var sh in _splitterHits)
        {
            if (sh.Rect.Contains(p))
            {
                BeginSplitterDrag(sh.Split, sh.Index, p); CapturePointer(); e.Handle(); return;
            }
        }
        // tab? (topmost: iterate leaves, tabs within)
        foreach (var th in _tabHits)
        {
            if (th.Rect.Contains(p))
            {
                if (th.Closable && th.CloseRect.Contains(p)) { e.Handle(); ClosePanel(th.PanelId); return; }
                th.Leaf.ActiveTab = th.PanelId;
                UpdateAttachments(); InvalidateLayout();
                _dragMode = DragMode.TabPending; _pendingLeaf = th.Leaf; _pendingPanelId = th.PanelId; _pressPos = p;
                _tabGrabOffset = MathF.Max(0f, p.X - th.Rect.X);
                CapturePointer(); e.Handle(); return;
            }
        }
    }

    public override void OnRightClick(PointerEvent e)
    {
        foreach (var th in _tabHits)
        {
            if (!th.Rect.Contains(e.Position)) continue;
            OpenTabMenu(th, e.Position); e.Handle(); return;
        }
    }

    private void OpenTabMenu(TabHit th, Vector2 pos)
    {
        string pid = th.PanelId; string leafId = th.Leaf.Id; var panel = _panels.GetValueOrDefault(pid);
        var items = new List<MenuItemModel>
        {
            new("Float in New Window", () =>
            {
                var leaf = FindLeaf(_root, leafId) ?? FindLeafOfPanel(pid);
                if (leaf != null) DetachToFloating(leaf, pid, pos.X + 20f, pos.Y + 20f);
                else if (!IsPanelOpen(pid)) OpenPanelFloating(pid, new UiRect(pos.X + 20f, pos.Y + 20f, 520f, 380f));
            }) { Icon = "float", Name = "dock.menu.float" }
        };
        if (panel != null && panel.Closable) items.Add(new("Close", () => ClosePanel(pid)) { Icon = "close", Name = "dock.menu.close" });
        MenuPopup.ShowAtPointer(Ui, items, 210f, "");
    }

    private void BeginSplitterDrag(DockSplit split, int index, Vector2 p)
    {
        if (_dragMode != DragMode.None) return;
        if (index < 0 || index + 1 >= split.Ratios.Count) return;
        NormalizeRatios(split);
        _dragMode = DragMode.Splitter; _splitNode = split; _splitIndex = index;
        _splitStartPos = split.Horizontal ? p.X : p.Y;
        _ratioA = split.Ratios[index]; _ratioB = split.Ratios[index + 1];
        _splitSpan = _splitRects.TryGetValue(split, out var sr) ? (split.Horizontal ? sr.W : sr.H) : 0f;
    }

    private void BeginTabDrag(Vector2 ptr)
    {
        if (_pendingLeaf == null || _pendingPanelId == null) { _dragMode = DragMode.None; return; }
        var leaf = _pendingLeaf; var pid = _pendingPanelId;
        float x = ptr.X - _tabGrabOffset, y = ptr.Y - 14f;
        var win = DetachToFloating(leaf, pid, x, y);
        _dragWindow = win; _dragMode = DragMode.WindowMove;
        _dragOffset = new Vector2(_tabGrabOffset, 14f); _dragOrigin = ptr;
        _pendingLeaf = null; _pendingPanelId = null; ResetGuide();
    }

    private DockFloating DetachToFloating(DockLeaf leaf, string pid, float x, float y)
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
        x = MathF.Max(x, 0f); y = MathF.Max(y, 0f);
        var win = CreateFloating(pid, new UiRect(x, y, w, h));
        UpdateAttachments(); InvalidateLayout();
        return win;
    }

    private UiRect ClampWindowRect(UiRect r)
    {
        bool has = _area.W > 0 && _area.H > 0;
        float bx = has ? _area.X : 0f, by = has ? _area.Y : 0f, br = has ? _area.Right : (Ui?.Width ?? 1280f), bb = has ? _area.Bottom : (Ui?.Height ?? 720f);
        if (r.Right > br) r.X = br - r.W;
        if (r.X < bx - r.W + 120f) r.X = MathF.Max(bx - r.W + 120f, br - r.W);
        if (r.Bottom > bb) r.H = MathF.Max(140f, bb - r.Y);
        return r;
    }

    internal void FloatingBeginDrag(DockFloating win, Vector2 pointer)
    {
        _dragWindow = win; _dragOrigin = pointer; _dragMode = DragMode.WindowMove;
        ResetGuide();
    }

    internal void FloatingMoved(DockFloating win, UiRect rect, Vector2 pointer)
    {
        win.Rect = ClampWindowRect(rect);
        win.Options.ExplicitRect = win.Rect;
        Ui?.InvalidateLayout();
        UpdateGuide(pointer);
    }

    internal void FloatingEndDrag(DockFloating win, Vector2 pointer)
    {
        UpdateGuide(pointer);
        if (_guideLeaf != null && _guideZone != DockZone.None && _floating.Contains(win))
        {
            string pid = win.PanelId; var target = _guideLeaf; var zone = _guideZone;
            _dragMode = DragMode.None; _dragWindow = null;
            ResetGuide();
            DockPanelInternal(pid, target, zone);
            return;
        }
        _dragMode = DragMode.None; _dragWindow = null; ResetGuide();
    }

    public override void OnPointerMove(PointerEvent e)
    {
        var ptr = e.Position;
        if (_dragMode == DragMode.TabPending)
        {
            if ((ptr - _pressPos).Length() > 5f) BeginTabDrag(ptr);
            return;
        }
        if (_dragMode == DragMode.Splitter && _splitNode != null)
        {
            float total = _splitSpan - SplitterSize * Math.Max(0, _splitNode.Children.Count - 1);
            float delta = ((_splitNode.Horizontal ? ptr.X : ptr.Y) - _splitStartPos) / MathF.Max(1f, total);
            float pair = _ratioA + _ratioB; float minR = MathF.Min(0.08f, pair * 0.3f);
            float na = Math.Clamp(_ratioA + delta, minR, pair - minR); float nb = pair - na;
            if (_splitIndex >= 0 && _splitIndex + 1 < _splitNode.Ratios.Count) { _splitNode.Ratios[_splitIndex] = na; _splitNode.Ratios[_splitIndex + 1] = nb; }
            InvalidateLayout();
            return;
        }
        if (_dragMode == DragMode.WindowMove && _dragWindow != null)
        {
            var r = _dragWindow.Rect;
            var nr = new UiRect(ptr.X - _dragOffset.X, ptr.Y - _dragOffset.Y, r.W, r.H);
            FloatingMoved(_dragWindow, nr, ptr);
            InvalidateLayout();
        }
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        if (_dragMode == DragMode.TabPending) { _dragMode = DragMode.None; _pendingLeaf = null; _pendingPanelId = null; ReleasePointer(); return; }
        if (_dragMode == DragMode.Splitter) { _dragMode = DragMode.None; _splitNode = null; ReleasePointer(); InvalidateLayout(); return; }
        if (_dragMode == DragMode.WindowMove && _dragWindow != null)
        {
            var win = _dragWindow;
            ReleasePointer();
            FloatingEndDrag(win, e.Position);
        }
    }

    // ================================================================ drop guide
    private const float GuideButtonSize = 26f, GuideArm = 32f;
    private static readonly DockZone[] GuideZones = { DockZone.Top, DockZone.Left, DockZone.Center, DockZone.Right, DockZone.Bottom };

    private void ResetGuide()
    {
        _guideLeaf = null; _guideZone = DockZone.None;
        if (_guideHandle != null) { _guideHandle.Close(); _guideHandle = null; }
    }

    internal static string ZoneName(DockZone z) => z switch { DockZone.Left => "left", DockZone.Right => "right", DockZone.Top => "top", DockZone.Bottom => "bottom", _ => "center" };

    internal UiRect GuideButton(DockZone zone)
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

    internal void UpdateGuide(Vector2 mouse)
    {
        if (_dragOrigin != Vector2.Zero && (mouse - _dragOrigin).Length() < 26f) { ResetGuide(); return; }
        DockLeaf leaf = null;
        _leavesScratch.Clear(); CollectLeaves(_root, _leavesScratch);
        foreach (var l in _leavesScratch) if (_leafRects.TryGetValue(l, out var lr) && lr.Contains(mouse)) { leaf = l; break; }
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
                if (Ui != null)
                {
                    _guideWidget ??= new DockGuideWidget(this);
                    if (_guideHandle == null) _guideHandle = Ui.Overlay.Show(_guideWidget, new OverlayOptions { Kind = OverlayKind.Passive, ExplicitRect = lr, CloseOnAnchorDetached = false });
                    else _guideHandle.Options.ExplicitRect = lr;
                    Ui.InvalidateLayout();
                }
            }
            else if (_guideHandle != null) { _guideHandle.Close(); _guideHandle = null; }
        }
        _guideZone = HitGuide(mouse);
    }

    public void ResetInteraction()
    {
        _dragMode = DragMode.None; _dragWindow = null; _pendingLeaf = null; _pendingPanelId = null; _splitNode = null;
        ResetGuide();
    }

    // ================================================================ painting
    protected override void OnPaint(UiPainter p)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        p.FillRect(Bounds, t.WindowBg);
        if (_root == null)
        {
            p.Text("No dock layout. Use the Window menu to open panels.", Bounds.X + 20f, Bounds.Y + 18f, t.TextDim, 14f);
            return;
        }
        float fs = MathF.Max(12f, t.BaseFontSize - 2f);
        var pointer = Pointer;
        foreach (var kv in _leafRects)
        {
            var leaf = kv.Key; var r = kv.Value;
            if (!IsLeafInTree(leaf)) continue;
            p.FillRect(r, t.PanelBg);
            // tab bar
            p.FillRect(new UiRect(r.X, r.Y, r.W, TabBarHeight), t.TabBarBg);
            p.FillRect(new UiRect(r.X, r.Y + TabBarHeight - 1f, r.W, 1f), t.Border);
            PublishRegion("dock." + leaf.Id, r);
            PublishRegion("dock.tabs." + leaf.Id, new UiRect(r.X, r.Y, r.W, TabBarHeight));
            PublishRegion("dock." + leaf.Id + ".content", leaf.ContentArea);
            if (leaf.Tabs.Count == 0)
            {
                p.Text("Empty dock", leaf.ContentArea.X + 12f, leaf.ContentArea.Y + 10f, t.TextDisabled, 14f);
                continue;
            }
            foreach (var th in _tabHits)
            {
                if (th.Leaf != leaf) continue;
                var panel = _panels.GetValueOrDefault(th.PanelId); if (panel == null) continue;
                bool active = th.PanelId == leaf.ActiveTab;
                bool hover = th.Rect.Contains(pointer);
                if (active) p.FillRect(th.Rect, t.TabActiveBg, 6f);
                else if (hover) p.FillRect(th.Rect, t.TabHoverBg, 6f);
                if (active) p.FillRect(new UiRect(th.Rect.X + 6f, th.Rect.Y + 0.5f, th.Rect.W - 12f, 2f), t.Accent, 1f);
                p.DrawIcon(panel.Icon, th.Rect.X + 7f, th.Rect.Center.Y - 7f, 14f, active ? t.Accent : t.TextDim);
                p.Label(panel.Title, th.Rect.X + 27f, p.TextCenterY(th.Rect.Center.Y, fs), MathF.Max(0f, th.Rect.W - 27f - (th.Closable ? 26f : 6f)), active ? t.Text : t.TextDim, fs);
                if (th.Closable)
                {
                    bool closeHover = th.CloseRect.Contains(pointer);
                    if (closeHover) p.FillRect(th.CloseRect, t.Hover, 4f);
                    p.DrawIcon("close", th.CloseRect.X + 3.5f, th.CloseRect.Y + 3.5f, 11f, closeHover ? t.Text : t.TextDim);
                }
                PublishRegion("tab." + th.PanelId, th.Rect);
            }
        }
        foreach (var sh in _splitterHits)
        {
            bool dragging = _dragMode == DragMode.Splitter && _splitNode == sh.Split && _splitIndex == sh.Index;
            bool hover = sh.Rect.Contains(pointer) && _dragMode == DragMode.None;
            p.FillRect(sh.Rect, dragging ? t.Accent : (hover ? t.SplitterHover : t.Splitter));
            PublishRegion("dock.splitter." + sh.Split.Id + "." + sh.Index, sh.Rect);
        }
    }

    // ================================================================ layout serialization
    public string SerializeLayout() => System.Text.Json.JsonSerializer.Serialize(DockLayoutCodec.ToDto(_root));

    public bool LoadLayout(string json)
    {
        try
        {
            var dto = System.Text.Json.JsonSerializer.Deserialize<DockNodeDto>(json);
            if (dto == null) return false;
            SetLayout(DockLayoutCodec.FromDto(dto));
            return true;
        }
        catch { return false; }
    }
}

/// <summary>Serializable DTO of a dock layout tree.</summary>
public sealed class DockNodeDto
{
    public string Kind { get; set; } = "leaf"; // leaf | split
    public string Id { get; set; } = "";
    public List<string> Tabs { get; set; }
    public string Active { get; set; }
    public bool Horizontal { get; set; }
    public List<DockNodeDto> Children { get; set; }
    public List<float> Ratios { get; set; }
}

public static class DockLayoutCodec
{
    public static DockNodeDto ToDto(DockNode node)
    {
        if (node is DockLeaf l) return new DockNodeDto { Kind = "leaf", Id = l.Id, Tabs = new List<string>(l.Tabs), Active = l.ActiveTab };
        if (node is DockSplit s) return new DockNodeDto { Kind = "split", Id = s.Id, Horizontal = s.Horizontal, Children = s.Children.Select(ToDto).ToList(), Ratios = new List<float>(s.Ratios) };
        return null;
    }

    public static DockNode FromDto(DockNodeDto dto)
    {
        if (dto == null) return null;
        if (dto.Kind == "split")
        {
            var s = new DockSplit { Id = string.IsNullOrEmpty(dto.Id) ? "split" : dto.Id, Horizontal = dto.Horizontal };
            var kids = dto.Children ?? new List<DockNodeDto>(); var ratios = dto.Ratios ?? new List<float>();
            for (int i = 0; i < kids.Count; i++)
            {
                var c = FromDto(kids[i]); if (c == null) continue;
                s.Children.Add(c); s.Ratios.Add(i < ratios.Count ? MathF.Max(0.01f, ratios[i]) : 1f); c.Parent = s;
            }
            return s;
        }
        return new DockLeaf { Id = string.IsNullOrEmpty(dto.Id) ? "leaf" : dto.Id, Tabs = dto.Tabs != null ? new List<string>(dto.Tabs) : new List<string>(), ActiveTab = dto.Active ?? "" };
    }
}

/// <summary>
/// Floating dock window hosted by an overlay Window entry: title bar (drag, double-click to dock back, dock/close
/// buttons), content host and a bottom-right resize grip. Publishes <c>window.&lt;panelId&gt;*</c> regions.
/// </summary>
public sealed class DockFloatingWidget : FreePanel
{
    private readonly DockWorkspace _workspace;
    private readonly DockFloating _data;
    private bool _moving, _resizing;
    private Vector2 _moveOffset, _resizeStartMouse; private UiRect _resizeStartRect;

    public Widget ContentWidget { get; internal set; }

    internal DockFloatingWidget(DockWorkspace workspace, DockFloating data)
    {
        _workspace = workspace; _data = data;
        Name = "window." + data.PanelId;
    }

    private const float TitleH = DockWorkspace.FloatingTitleHeight;

    private UiRect TitleRect => new(Bounds.X + 4f, Bounds.Y + 2f, MathF.Max(0f, Bounds.W - 62f), TitleH - 4f);
    private UiRect DockRect => new(Bounds.Right - 50f, Bounds.Y + 6f, 22f, TitleH - 12f);
    private UiRect CloseRect => new(Bounds.Right - 26f, Bounds.Y + 6f, 22f, TitleH - 12f);
    private UiRect GripRect => new(Bounds.Right - 18f, Bounds.Bottom - 18f, 18f, 18f);
    private UiRect ContentArea => new(Bounds.X, Bounds.Y + TitleH, Bounds.W, MathF.Max(0f, Bounds.H - TitleH));

    protected override Vector2 MeasureCore(BoxConstraints c) => new(_data.Rect.W, _data.Rect.H);

    protected override void ArrangeCore(UiRect rect)
    {
        var cr = new UiRect(rect.X, rect.Y + TitleH, rect.W, MathF.Max(0f, rect.H - TitleH));
        if (ContentWidget != null)
        {
            ContentWidget.Measure(BoxConstraints.Tight(cr.W, cr.H));
            ContentWidget.Arrange(cr);
        }
    }

    public override void OnPointerPressed(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        var p = e.Position;
        if (CloseRect.Contains(p)) { e.Handle(); _workspace.ClosePanel(_data.PanelId); return; }
        if (DockRect.Contains(p)) { e.Handle(); _workspace.DockBackPublic(_data); return; }
        if (TitleRect.Contains(p))
        {
            _moving = true; _moveOffset = p - new Vector2(_data.Rect.X, _data.Rect.Y);
            _movingOrigin = p;
            _workspace.FloatingBeginDrag(_data, p);
            CapturePointer(); e.Handle(); return;
        }
        if (GripRect.Contains(p)) { _resizing = true; _resizeStartMouse = p; _resizeStartRect = _data.Rect; CapturePointer(); e.Handle(); return; }
    }

    private Vector2 _movingOrigin;

    public override void OnPointerMove(PointerEvent e)
    {
        var p = e.Position;
        if (_moving)
        {
            var r = _data.Rect;
            var nr = new UiRect(p.X - _moveOffset.X, p.Y - _moveOffset.Y, r.W, r.H);
            _workspace.FloatingMoved(_data, nr, p);
            return;
        }
        if (_resizing)
        {
            var s = _resizeStartRect;
            float w = MathF.Max(260f, s.W + (p.X - _resizeStartMouse.X));
            float h = MathF.Max(180f, s.H + (p.Y - _resizeStartMouse.Y));
            _workspace.FloatingMoved(_data, new UiRect(s.X, s.Y, w, h), p);
        }
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        if (_moving) { _moving = false; ReleasePointer(); _workspace.FloatingEndDrag(_data, e.Position); return; }
        if (_resizing) { _resizing = false; ReleasePointer(); }
    }

    public override void OnDoubleClick(PointerEvent e)
    {
        if (TitleRect.Contains(e.Position)) { _workspace.DockBackPublic(_data); e.Handle(); }
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        float r = 8f;
        bool dragging = _workspace.IsDragging;
        p.Shadow(new UiRect(Bounds.X, Bounds.Y + 6f, Bounds.W, Bounds.H), r, 20f, 0.55f);
        p.FillRect(Bounds, t.FloatingBg, r);
        p.StrokeRect(Bounds, dragging && _moving ? t.Accent : t.BorderStrong, _moving ? 1.6f : 1f, r);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y, Bounds.W, TitleH), t.FloatingTitleBg, r);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + TitleH - 8f, Bounds.W, 8f), t.FloatingTitleBg);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + TitleH - 1f, Bounds.W, 1f), t.Border);
        var panel = _workspace.GetPanel(_data.PanelId);
        p.DrawIcon(panel?.Icon ?? "component", Bounds.X + 10f, Bounds.Y + 9f, 14f, t.Accent);
        p.Label(panel?.Title ?? _data.PanelId, Bounds.X + 30f, p.TextCenterY(Bounds.Y + TitleH * 0.5f, MathF.Max(12f, t.BaseFontSize - 1f), true), MathF.Max(0f, Bounds.W - 96f), t.Text, MathF.Max(12f, t.BaseFontSize - 1f), true);
        var pointer = _workspace.PointerPositionSafe;
        bool dockHover = DockRect.Contains(pointer), closeHover = CloseRect.Contains(pointer);
        if (dockHover) p.FillRect(DockRect, t.Hover, 4f);
        p.DrawIcon("dock", DockRect.X + 4f, DockRect.Y + 3f, 14f, dockHover ? t.Text : t.TextDim);
        if (closeHover) p.FillRect(CloseRect, t.Hover, 4f);
        p.DrawIcon("close", CloseRect.X + 5f, CloseRect.Y + 4f, 13f, closeHover ? t.Text : t.TextDim);
        // resize grip lines
        p.Line(Bounds.Right - 4f, Bounds.Bottom - 12f, Bounds.Right - 12f, Bounds.Bottom - 4f, t.TextDim, 1.4f);
        p.Line(Bounds.Right - 4f, Bounds.Bottom - 6.5f, Bounds.Right - 6.5f, Bounds.Bottom - 4f, t.TextDim, 1.4f);

        string pid = _data.PanelId;
        PublishRegion("window." + pid, Bounds);
        PublishRegion("window." + pid + ".title", new UiRect(Bounds.X, Bounds.Y, Bounds.W, TitleH));
        PublishRegion("window." + pid + ".dock", DockRect);
        PublishRegion("window." + pid + ".close", CloseRect);
        PublishRegion("window." + pid + ".content", ContentArea);
    }
}

/// <summary>Passive overlay widget showing the five-way dock guide over the hovered leaf while a window is dragged.</summary>
internal sealed class DockGuideWidget : Widget
{
    private readonly DockWorkspace _ws;
    public DockGuideWidget(DockWorkspace ws) { _ws = ws; Name = "dock.guide"; }
    protected override Vector2 MeasureCore(BoxConstraints c) => Vector2.Zero;

    protected override void OnPaint(UiPainter p)
    {
        var t = _ws.Ui?.Theme ?? UiTheme.Graphite();
        float leafX = _ws.LeafRectForGuide.X, leafY = _ws.LeafRectForGuide.Y, leafW = _ws.LeafRectForGuide.W, leafH = _ws.LeafRectForGuide.H;
        if (leafW <= 0 || leafH <= 0) return;
        var outline = new UiRect(leafX + 1.5f, leafY + 1.5f, leafW - 3f, leafH - 3f);
        p.StrokeRect(outline, t.Accent.WithAlpha(0.6f), 2f, 6f);
        PublishRegion("dock.drop.outline", outline);
        var fgHot = t.InkOn(t.Accent);
        foreach (var z in new[] { DockZone.Top, DockZone.Left, DockZone.Center, DockZone.Right, DockZone.Bottom })
        {
            var r = _ws.GuideButton(z); bool hot = _ws.GuideZone == z;
            p.Shadow(new UiRect(r.X, r.Y + 2f, r.W, r.H), 5f, hot ? 10f : 6f, 0.5f);
            p.FillRect(r, hot ? t.Accent : t.PopupBg, 5f);
            p.StrokeRect(r, hot ? t.AccentHover : t.BorderStrong, 1f, 5f);
            DrawGuideGlyph(p, r, z, hot ? fgHot : t.Text);
            PublishRegion("dock.drop." + DockWorkspace.ZoneName(z), r);
        }
    }

    private static void DrawGuideGlyph(UiPainter p, UiRect r, DockZone zone, UiColor fg)
    {
        float w = 15f, h = 11f; float x = r.Center.X - w * 0.5f, y = r.Center.Y - h * 0.5f;
        p.StrokeRect(x, y, w, h, fg, 1.25f, 1.5f);
        switch (zone)
        {
            case DockZone.Left: p.FillRect(x + 2f, y + 2f, w * 0.5f - 2.5f, h - 4f, fg, 1f); break;
            case DockZone.Right: p.FillRect(x + w * 0.5f + 0.5f, y + 2f, w * 0.5f - 2.5f, h - 4f, fg, 1f); break;
            case DockZone.Top: p.FillRect(x + 2f, y + 2f, w - 4f, h * 0.5f - 2.5f, fg, 1f); break;
            case DockZone.Bottom: p.FillRect(x + 2f, y + h * 0.5f + 0.5f, w - 4f, h * 0.5f - 2.5f, fg, 1f); break;
            default:
                p.FillRect(x + 2f, y + 2f, w - 4f, 2.6f, fg, 0.8f);
                p.FillRect(x + 2f, y + 6f, w - 4f, h - 8f, fg, 0.8f);
                break;
        }
    }
}
