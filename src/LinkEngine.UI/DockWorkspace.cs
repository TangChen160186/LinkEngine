using System.Numerics;
using LinkEngine.Core;

namespace LinkEngine.UI;

public enum DockZone { None, Center, Left, Right, Top, Bottom }

public sealed class DockPanel
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "component";
    public bool Closable { get; set; } = true;
    public Action<RectF> Draw { get; set; }
}

public abstract class DockNode
{
    public DockSplitNode Parent { get; internal set; }
}

public sealed class DockLeafNode : DockNode
{
    public string Id { get; set; } = "leaf";
    public List<string> Tabs { get; set; } = new();
    public string ActiveTab { get; set; } = "";
}

public sealed class DockSplitNode : DockNode
{
    /// <summary>True = children side by side (left to right); false = stacked top to bottom.</summary>
    public bool Horizontal { get; set; } = true;
    public List<DockNode> Children { get; set; } = new();
    public List<float> Ratios { get; set; } = new();
}

public sealed class FloatingDockWindow
{
    public string Id { get; set; } = "";
    public string PanelId { get; set; } = "";
    public RectF Rect { get; set; }
}

/// <summary>
/// Dockable panel workspace: split tree with tabbed leaves, draggable splitters, floating windows that follow the
/// mouse while dragging, docking with directional hints (Left/Right/Top/Bottom/Center) and re-docking by release.
/// </summary>
public sealed class DockWorkspace
{
    public const float TabBarHeight = 33f;
    public const float TitleBarHeight = 34f;
    public const float SplitterSize = 4f;
    public const float FloatingTitleHeight = 32f;

    private readonly Dictionary<string, DockPanel> _panels = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DockPanel> _panelOrder = new();
    private readonly Dictionary<DockNode, RectF> _nodeRects = new();
    private readonly List<LeafHit> _leafHits = new();
    private readonly List<FloatingDockWindow> _floating = new();
    private DockNode _root;
    private RectF _bounds;
    private string _defaultDockLeafId = "center";

    private enum DragMode { None, TabPending, WindowMove, Splitter, WindowResize }
    private DragMode _dragMode = DragMode.None;
    private DockLeafNode _pendingLeaf; private string _pendingPanelId; private Vector2 _pressPos; private float _tabGrabOffset;
    private FloatingDockWindow _dragWindow; private Vector2 _dragOffset; private Vector2 _dragOrigin;
    private DockSplitNode _splitNode; private int _splitIndex; private float _splitStartPos; private float _ratioA, _ratioB;
    private RectF _resizeStartRect; private Vector2 _resizeStartMouse;
    private int _windowCounter;
    // VS-style docking guide: a 5-way cross shown while a floating window is dragged over a docked leaf
    private DockLeafNode _guideLeaf; private DockZone _guideZone = DockZone.None; private Vector2 _guideAnchor;
    public string DefaultDockLeafId { get => _defaultDockLeafId; set => _defaultDockLeafId = value; }
    public DockNode Root => _root;
    public IReadOnlyList<FloatingDockWindow> FloatingWindows => _floating;
    public IReadOnlyList<DockPanel> Panels => _panelOrder;
    public bool IsDragging => _dragMode == DragMode.WindowMove;
    public int FloatingCount => _floating.Count;

    private struct LeafHit { public DockLeafNode Leaf; public RectF Content; public RectF TabBar; public RectF Total; }

    // ================================================================ panel registry & layout construction
    public void RegisterPanel(DockPanel panel)
    {
        if (string.IsNullOrEmpty(panel.Id)) throw new ArgumentException("Panel needs an id");
        if (!_panels.ContainsKey(panel.Id)) { _panelOrder.Add(panel); }
        _panels[panel.Id] = panel;
    }

    public DockPanel GetPanel(string id) => id != null && _panels.TryGetValue(id, out var p) ? p : null;
    public bool HasPanel(string id) => id != null && _panels.ContainsKey(id);

    public static DockLeafNode Leaf(string id, params string[] tabs) => new() { Id = id, Tabs = tabs.ToList(), ActiveTab = tabs.Length > 0 ? tabs[0] : "" };
    public static DockSplitNode Split(bool horizontal, params (DockNode node, float ratio)[] children)
    {
        var s = new DockSplitNode { Horizontal = horizontal };
        foreach (var (node, ratio) in children) { s.Children.Add(node); s.Ratios.Add(ratio); node.Parent = s; }
        return s;
    }

    public void SetLayout(DockNode root)
    {
        _root = root; if (_root != null) _root.Parent = null;
        _floating.Clear(); _dragMode = DragMode.None; ResetGuide(); _nodeRects.Clear(); _leafHits.Clear();
    }

    public void ClearLayout() { SetLayout(null); }

    // ================================================================ tree helpers
    private DockLeafNode FindLeaf(DockNode node, string id)
    {
        if (node == null || string.IsNullOrEmpty(id)) return null;
        if (node is DockLeafNode l) return l.Id == id ? l : null;
        if (node is DockSplitNode s) foreach (var c in s.Children) { var r = FindLeaf(c, id); if (r != null) return r; }
        return null;
    }
    private DockLeafNode FirstLeaf(DockNode node)
    {
        if (node is DockLeafNode l) return l;
        if (node is DockSplitNode s) { foreach (var c in s.Children) { var r = FirstLeaf(c); if (r != null) return r; } }
        return null;
    }
    private void CollectLeaves(DockNode node, List<DockLeafNode> leaves) { if (node is DockLeafNode l) leaves.Add(l); else if (node is DockSplitNode s) foreach (var c in s.Children) CollectLeaves(c, leaves); }

    private DockLeafNode FindLeafOfPanel(string panelId)
    {
        var leaves = new List<DockLeafNode>(); CollectLeaves(_root, leaves);
        return leaves.FirstOrDefault(l => l.Tabs.Contains(panelId));
    }
    private FloatingDockWindow FindFloatingOfPanel(string panelId) => _floating.FirstOrDefault(w => w.PanelId == panelId);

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
        if (!_panels.TryGetValue(panelId, out var panel)) { Logger.Warn($"DockWorkspace: unknown panel '{panelId}'.", "UI"); return false; }
        if (IsPanelOpen(panelId)) { ActivatePanel(panelId); return true; }
        var target = FindLeaf(_root, targetLeafId) ?? FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root);
        if (target == null) { target = new DockLeafNode { Id = string.IsNullOrEmpty(targetLeafId) ? "root" : targetLeafId }; _root = target; }
        DockPanelInternal(panelId, target, zone);
        return true;
    }

    /// <summary>Opens a registered panel directly as a floating window (used for Preferences/dialogs).</summary>
    public bool OpenPanelFloating(string panelId, RectF rect)
    {
        if (!_panels.ContainsKey(panelId)) return false;
        if (IsPanelOpen(panelId)) { ActivatePanel(panelId); return true; }
        float w = MathF.Max(260, rect.W), h = MathF.Max(180, rect.H);
        float x = rect.X, y = rect.Y;
        // Before the first layout pass the workspace bounds are unknown: keep the requested position; it is clamped once drawn.
        if (_bounds.W > 0 && _bounds.H > 0)
        {
            x = Math.Clamp(rect.X, _bounds.X + 4, MathF.Max(_bounds.X + 4, _bounds.Right - w - 4));
            y = Math.Clamp(rect.Y, _bounds.Y + 4, MathF.Max(_bounds.Y + 4, _bounds.Bottom - 40));
        }
        _floating.Add(new FloatingDockWindow { Id = "float_" + (_windowCounter++), PanelId = panelId, Rect = new RectF(x, y, w, h) });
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
    }

    private void RemoveLeaf(DockLeafNode leaf)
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
            else { int pi = gp.Children.IndexOf(parent); if (pi >= 0) { gp.Children.RemoveAt(pi); gp.Ratios.RemoveAt(pi); if (gp.Children.Count == 1) { var only = gp.Children[0]; var ggp = gp.Parent; if (ggp == null) { _root = only; only.Parent = null; } else { int ggi = ggp.Children.IndexOf(gp); if (ggi >= 0) { ggp.Children[ggi] = only; only.Parent = ggp; } } } } }
        }
        NormalizeRatios(parent);
    }

    private void NormalizeRatios(DockSplitNode s)
    {
        if (s.Children.Count == 0) return;
        while (s.Ratios.Count < s.Children.Count) s.Ratios.Add(1f);
        float sum = 0; foreach (var r in s.Ratios) sum += MathF.Max(0.01f, r);
        for (int i = 0; i < s.Ratios.Count; i++) s.Ratios[i] = MathF.Max(0.01f, s.Ratios[i]) / sum;
    }

    private void DockPanelInternal(string panelId, DockLeafNode target, DockZone zone)
    {
        if (target == null) return;
        var oldLeaf = FindLeafOfPanel(panelId);
        var oldWin = FindFloatingOfPanel(panelId);
        if (zone == DockZone.None) zone = DockZone.Center;
        if (oldLeaf == target && zone == DockZone.Center) { target.ActiveTab = panelId; return; }
        if (oldLeaf == target && oldLeaf.Tabs.Count == 1) return; // cannot split a lone tab against itself
        // remove from existing location
        if (oldLeaf != null)
        {
            oldLeaf.Tabs.Remove(panelId);
            if (oldLeaf.ActiveTab == panelId) oldLeaf.ActiveTab = oldLeaf.Tabs.Count > 0 ? oldLeaf.Tabs[^1] : "";
            if (oldLeaf.Tabs.Count == 0) RemoveLeaf(oldLeaf);
        }
        if (oldWin != null) _floating.Remove(oldWin);
        // target may have been collapsed only if it was the old leaf (which had >1 tabs, so it survived)
        if (!IsLeafInTree(target)) target = FirstLeaf(_root);
        if (target == null) return;
        if (zone == DockZone.Center)
        {
            if (!target.Tabs.Contains(panelId)) target.Tabs.Add(panelId);
            target.ActiveTab = panelId; return;
        }
        var newLeaf = new DockLeafNode { Id = "leaf_" + Guid.NewGuid().ToString("N")[..6], Tabs = { panelId }, ActiveTab = panelId };
        bool horizontal = zone is DockZone.Left or DockZone.Right;
        bool before = zone is DockZone.Left or DockZone.Top;
        // Replace target leaf in its parent (or root) with a new split containing target and newLeaf.
        var parent = target.Parent;
        int idx = parent != null ? parent.Children.IndexOf(target) : -1;
        var split = new DockSplitNode { Horizontal = horizontal };
        DockNode first = before ? newLeaf : target; DockNode second = before ? target : newLeaf;
        split.Children.Add(first); split.Children.Add(second); split.Ratios.Add(0.5f); split.Ratios.Add(0.5f);
        if (parent == null) { _root = split; split.Parent = null; }
        else { parent.Children[idx] = split; split.Parent = parent; }
        first.Parent = split; second.Parent = split;
        RefreshLayout();
    }

    private void RefreshLayout()
    {
        _nodeRects.Clear(); _leafHits.Clear();
        if (_root != null && _bounds.W > 0 && _bounds.H > 0) LayoutNode(_root, _bounds);
    }

    private bool IsLeafInTree(DockLeafNode leaf) { var leaves = new List<DockLeafNode>(); CollectLeaves(_root, leaves); return leaves.Contains(leaf); }

    // ================================================================ drawing & interaction
    public void Draw(UiContext ui, RectF bounds)
    {
        _bounds = bounds; _nodeRects.Clear(); _leafHits.Clear();
        var input = ui.Input;
        if (_root == null)
        {
            ui.Label("No dock layout. Use Window menu to open panels.", bounds.X + 20, bounds.Y + 20, bounds.W - 40, ui.Theme.TextDim);
        }
        else
        {
            LayoutNode(_root, bounds);
            DrawNode(ui, _root);
            DrawSplitters(ui);
        }
        // update tab-pending drag before floating windows are drawn so the newly detached window appears under the cursor immediately
        if (_dragMode == DragMode.TabPending)
        {
            if (!input.LeftDown) _dragMode = DragMode.None;
            else if ((input.Mouse - _pressPos).Length() > 5f)
            {
                StartTabDrag(ui, input.Mouse);
            }
        }
        if (_dragMode == DragMode.Splitter) UpdateSplitterDrag(input);
        // floating windows
        for (int i = 0; i < _floating.Count; i++) DrawFloatingWindow(ui, _floating[i], i == _floating.Count - 1);
        // active drag updates
        if (_dragMode == DragMode.WindowMove && _dragWindow != null)
        {
            if (input.LeftDown)
            {
                float nx = input.Mouse.X - _dragOffset.X, ny = input.Mouse.Y - _dragOffset.Y;
                var r = _dragWindow.Rect;
                nx = Math.Clamp(nx, _bounds.X - r.W + 120, _bounds.Right - 80);
                ny = Math.Clamp(ny, _bounds.Y, _bounds.Bottom - 40);
                _dragWindow.Rect = new RectF(nx, ny, r.W, r.H);
                UpdateDockGuide(input.Mouse);
            }
            else
            {
                UpdateDockGuide(input.Mouse);
                if (_guideLeaf != null && _guideZone != DockZone.None && _dragWindow != null)
                {
                    // released on one of the five guide buttons: dock into that zone of the target leaf
                    string pid = _dragWindow.PanelId; var target = _guideLeaf; var zone = _guideZone;
                    _floating.Remove(_dragWindow);
                    _dragMode = DragMode.None; _dragWindow = null; ResetGuide();
                    DockPanelInternal(pid, target, zone);
                }
                else
                {
                    // released away from the guide: the panel stays floating where it was dropped
                    _dragMode = DragMode.None; _dragWindow = null; ResetGuide();
                }
            }
        }
        else if (_dragMode == DragMode.WindowResize && _dragWindow != null)
        {
            if (input.LeftDown)
            {
                float w = MathF.Max(260, _resizeStartRect.W + (input.Mouse.X - _resizeStartMouse.X));
                float h = MathF.Max(180, _resizeStartRect.H + (input.Mouse.Y - _resizeStartMouse.Y));
                var r = _dragWindow.Rect; _dragWindow.Rect = new RectF(r.X, r.Y, MathF.Min(w, _bounds.Right - r.X), MathF.Min(h, _bounds.Bottom - r.Y));
            }
            else { _dragMode = DragMode.None; }
        }
        // docking guide drawn last so it sits on top of every panel and floating window
        if (_dragMode == DragMode.WindowMove && _dragWindow != null) DrawDockGuide(ui);
    }

    private void LayoutNode(DockNode node, RectF rect)
    {
        _nodeRects[node] = rect;
        if (node is DockLeafNode leaf)
        {
            _leafHits.Add(new LeafHit { Leaf = leaf, Total = rect, TabBar = new RectF(rect.X, rect.Y, rect.W, TabBarHeight), Content = new RectF(rect.X, rect.Y + TabBarHeight, rect.W, MathF.Max(0, rect.H - TabBarHeight)) });
            return;
        }
        var split = (DockSplitNode)node; int n = split.Children.Count; if (n == 0) return;
        NormalizeRatios(split);
        float total = (split.Horizontal ? rect.W : rect.H) - SplitterSize * (n - 1);
        float pos = split.Horizontal ? rect.X : rect.Y; float used = 0;
        for (int i = 0; i < n; i++)
        {
            float size = i == n - 1 ? total - used : MathF.Max(30f, total * split.Ratios[i]);
            used += size;
            RectF childRect = split.Horizontal ? new RectF(pos, rect.Y, size, rect.H) : new RectF(rect.X, pos, rect.W, size);
            if (i == n - 1) { if (split.Horizontal) childRect.W = rect.Right - childRect.X; else childRect.H = rect.Bottom - childRect.Y; }
            LayoutNode(split.Children[i], childRect);
            pos += size + SplitterSize;
        }
    }

    private void DrawNode(UiContext ui, DockNode node)
    {
        if (node is DockLeafNode leaf) { DrawLeaf(ui, leaf); return; }
        if (node is DockSplitNode split) foreach (var c in split.Children) DrawNode(ui, c);
    }

    private void DrawLeaf(UiContext ui, DockLeafNode leaf)
    {
        if (!_nodeRects.TryGetValue(leaf, out var rect)) return;
        var t = ui.Theme; var input = ui.Input;
        ui.RegisterRect("dock." + leaf.Id, rect); ui.RegisterRect("dock." + leaf.Id + ".content", new RectF(rect.X, rect.Y + TabBarHeight, rect.W, MathF.Max(0, rect.H - TabBarHeight)));
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        var tabBar = new RectF(rect.X, rect.Y, rect.W, TabBarHeight);
        ui.Renderer.DrawRect(tabBar.X, tabBar.Y, tabBar.W, tabBar.H, t.TabBarBg);
        ui.Renderer.DrawRect(tabBar.X, tabBar.Bottom - 1, tabBar.W, 1, t.Border);
        // remove invalid tabs defensively
        leaf.Tabs.RemoveAll(id => !_panels.ContainsKey(id));
        if (leaf.Tabs.Count > 0 && !leaf.Tabs.Contains(leaf.ActiveTab)) leaf.ActiveTab = leaf.Tabs[0];
        var font = ui.Fonts.Get(MathF.Max(12f, t.BaseFontSize - 2f));
        bool blocked = ui.IsPointerBlockedNow(0, leaf.Id) || ui.HasPopup;
        float tx = rect.X + 4; float tabY = rect.Y + 4; float tabH = TabBarHeight - 4;
        var tabRects = new List<(string id, RectF rect, RectF close, bool active)>();
        foreach (var pid in leaf.Tabs)
        {
            var panel = _panels[pid];
            float tw = MathF.Min(190f, MathF.Max(86f, font.Measure(panel.Title) + 58f));
            var tr = new RectF(tx, tabY, tw, tabH);
            bool active = pid == leaf.ActiveTab;
            bool hover = tr.Contains(input.Mouse) && !blocked;
            if (active) { ui.Renderer.DrawRect(tr.X, tr.Y, tr.W, tr.H, t.TabActiveBg, 6f); ui.Renderer.DrawRect(tr.X + 6, tr.Y, tr.W - 12, 2.2f, t.Accent, 1.1f); }
            else if (hover) ui.Renderer.DrawRect(tr.X, tr.Y, tr.W, tr.H, t.TabHoverBg, 6f);
            ui.DrawIcon(panel.Icon, tr.X + 9, tr.Center.Y - 7, 14, active ? t.Accent : t.TextDim);
            ui.Label(panel.Title, tr.X + 28, tr.Y + (tr.H - font.LineHeight) * 0.5f, tw - (panel.Closable ? 48 : 36), active ? t.Text : t.TextDim, font.LogicalSize, false, false, 0);
            RectF closeRect = default;
            if (panel.Closable)
            {
                closeRect = new RectF(tr.Right - 24, tr.Center.Y - 9, 18, 18);
                if (closeRect.Contains(input.Mouse) && !blocked) ui.Renderer.DrawRect(closeRect.X, closeRect.Y, closeRect.W, closeRect.H, t.Hover, 4f);
                ui.DrawIcon("close", closeRect.X + 3, closeRect.Y + 3, 12, closeRect.Contains(input.Mouse) && !blocked ? t.Text : t.TextDim);
            }
            tabRects.Add((pid, tr, closeRect, active)); ui.RegisterRect("tab." + pid, tr);
            tx += tw + 2;
        }
        // tab input
        if (!blocked && input.LeftPressed && _dragMode == DragMode.None && rect.Contains(input.Mouse))
        {
            foreach (var (pid, tr, closeRect, active) in tabRects)
            {
                if (!tr.Contains(input.Mouse)) continue;
                if (closeRect.W > 0 && closeRect.Contains(input.Mouse)) { ClosePanel(pid); _activeIdReset(); return; }
                leaf.ActiveTab = pid;
                _dragMode = DragMode.TabPending; _pendingLeaf = leaf; _pendingPanelId = pid; _pressPos = input.Mouse; _tabGrabOffset = MathF.Max(0, input.Mouse.X - tr.X);
                break;
            }
        }
        // right-click on a tab: float the panel in its own window / close it
        if (!blocked && input.RightPressed && _dragMode == DragMode.None && rect.Contains(input.Mouse))
        {
            foreach (var (pid, tr, closeRect, active) in tabRects)
                if (tr.Contains(input.Mouse)) { OpenTabMenu(ui, leaf, pid); break; }
        }
        // content
        var hit = _leafHits.FirstOrDefault(h => h.Leaf == leaf);
        var content = hit.Content.W > 0 ? hit.Content : new RectF(rect.X, rect.Y + TabBarHeight, rect.W, rect.H - TabBarHeight);
        if (content.H > 0 && _panels.TryGetValue(leaf.ActiveTab ?? "", out var activePanel))
        {
            ui.Renderer.PushClip(content);
            ui.PushOwner(leaf.Id, 0);
            try { activePanel.Draw?.Invoke(content); }
            catch (Exception ex) { Logger.Error($"Panel '{activePanel.Id}' draw error: {ex.Message}", "UI"); ui.Label("Panel error: " + ex.Message, content.X + 12, content.Y + 12, content.W - 24, t.Danger); }
            ui.PopOwner();
            ui.Renderer.PopClip();
        }
        else
        {
            ui.Label("Empty dock", rect.X + 12, rect.Y + TabBarHeight + 12, rect.W - 24, t.TextDisabled);
        }
    }

    private void _activeIdReset() { /* placeholder to keep control flow clear */ }

    private void DrawSplitters(UiContext ui)
    {
        var input = ui.Input; var t = ui.Theme;
        foreach (var node in _nodeRects.Keys.ToList())
        {
            if (node is not DockSplitNode split || split.Children.Count < 2) continue;
            var rect = _nodeRects[split];
            for (int i = 0; i < split.Children.Count - 1; i++)
            {
                if (!_nodeRects.TryGetValue(split.Children[i], out var a)) continue;
                if (!_nodeRects.TryGetValue(split.Children[i + 1], out var b)) continue;
                RectF sep = split.Horizontal ? new RectF(a.Right, rect.Y, SplitterSize, rect.H) : new RectF(rect.X, a.Bottom, rect.W, SplitterSize);
                var hit = split.Horizontal ? new RectF(sep.X - 2, sep.Y, sep.W + 4, sep.H) : new RectF(sep.X, sep.Y - 2, sep.W, sep.H + 4);
                bool hover = hit.Contains(input.Mouse) && !ui.IsPointerBlockedNow(0, "__splitters") && !ui.HasPopup;
                bool dragging = _dragMode == DragMode.Splitter && _splitNode == split && _splitIndex == i;
                ui.Renderer.DrawRect(sep.X, sep.Y, sep.W, sep.H, dragging || hover ? t.Accent : t.Splitter);
                if (hover && input.LeftPressed && _dragMode == DragMode.None)
                {
                    _dragMode = DragMode.Splitter; _splitNode = split; _splitIndex = i; _splitStartPos = split.Horizontal ? input.Mouse.X : input.Mouse.Y;
                    _ratioA = split.Ratios[i]; _ratioB = split.Ratios[i + 1];
                }
            }
        }
    }

    private void UpdateSplitterDrag(UiInputState input)
    {
        if (_splitNode == null || !_nodeRects.TryGetValue(_splitNode, out var rect)) { _dragMode = DragMode.None; return; }
        if (!input.LeftDown) { _dragMode = DragMode.None; _splitNode = null; return; }
        float total = (_splitNode.Horizontal ? rect.W : rect.H) - SplitterSize * (_splitNode.Children.Count - 1);
        float delta = ((_splitNode.Horizontal ? input.Mouse.X : input.Mouse.Y) - _splitStartPos) / MathF.Max(1f, total);
        float pair = _ratioA + _ratioB; float minR = MathF.Min(0.08f, pair * 0.3f);
        float na = Math.Clamp(_ratioA + delta, minR, pair - minR); float nb = pair - na;
        _splitNode.Ratios[_splitIndex] = na; _splitNode.Ratios[_splitIndex + 1] = nb;
    }

    private void StartTabDrag(UiContext ui, Vector2 mouse)
    {
        if (_pendingLeaf == null || _pendingPanelId == null) { _dragMode = DragMode.None; return; }
        var leaf = _pendingLeaf; var pid = _pendingPanelId;
        float x = Math.Clamp(mouse.X - _tabGrabOffset, _bounds.X - 400, _bounds.Right - 80);
        float y = Math.Clamp(mouse.Y - 14f, _bounds.Y, _bounds.Bottom - 40);
        var win = DetachToFloating(leaf, pid, x, y);
        _dragWindow = win; _dragMode = DragMode.WindowMove; _dragOffset = new Vector2(_tabGrabOffset, 14f);
        _dragOrigin = mouse;
        _pendingLeaf = null; _pendingPanelId = null; ResetGuide();
    }

    /// <summary>Removes a tab from its docked leaf and turns it into a floating window at (x, y).</summary>
    private FloatingDockWindow DetachToFloating(DockLeafNode leaf, string pid, float x, float y)
    {
        float w = 520, h = 380;
        if (_nodeRects.TryGetValue(leaf, out var leafRect)) { w = Math.Clamp(leafRect.W * 0.72f, 360f, 760f); h = Math.Clamp(leafRect.H * 0.72f, 260f, 560f); }
        leaf.Tabs.Remove(pid);
        if (leaf.ActiveTab == pid) leaf.ActiveTab = leaf.Tabs.Count > 0 ? leaf.Tabs[^1] : "";
        if (leaf.Tabs.Count == 0) RemoveLeaf(leaf);
        x = Math.Clamp(x, _bounds.X - w + 120, MathF.Max(_bounds.X - w + 120, _bounds.Right - 80));
        y = Math.Clamp(y, _bounds.Y, MathF.Max(_bounds.Y, _bounds.Bottom - 40));
        var win = new FloatingDockWindow { Id = "float_" + (_windowCounter++), PanelId = pid, Rect = new RectF(x, y, w, h) };
        _floating.Add(win);
        RefreshLayout();
        return win;
    }

    private void OpenTabMenu(UiContext ui, DockLeafNode leaf, string pid)
    {
        var panel = _panels.GetValueOrDefault(pid);
        var items = new List<UiMenuItem>
        {
            new("Float in New Window", () =>
            {
                var win = DetachToFloating(leaf, pid, ui.Input.Mouse.X - 60f, ui.Input.Mouse.Y - 16f);
                _floating.Remove(win); _floating.Add(win); // bring to front
            }) { Icon = "float" },
        };
        if (panel != null && panel.Closable)
        {
            items.Add(UiMenuItem.Sep());
            items.Add(new("Close", () => ClosePanel(pid)) { Icon = "close" });
        }
        ui.OpenMenu(ui.Input.Mouse.X, ui.Input.Mouse.Y, items, 210);
    }

    private void DrawFloatingWindow(UiContext ui, FloatingDockWindow win, bool topmost)
    {
        var t = ui.Theme; var input = ui.Input;
        // keep window inside bounds
        var r = win.Rect;
        if (r.Right > _bounds.Right) r.X = _bounds.Right - r.W; if (r.X < _bounds.X - r.W + 120) r.X = MathF.Max(_bounds.X - r.W + 120, _bounds.Right - r.W);
        if (r.Bottom > _bounds.Bottom) r.H = MathF.Max(140, _bounds.Bottom - r.Y);
        win.Rect = r;
        bool mine = _dragMode == DragMode.WindowMove && _dragWindow == win;
        ui.PushOwner(win.Id, 1);
        ui.AddBlocker(r);
        ui.RegisterRect("window." + win.PanelId, r); ui.RegisterRect("window." + win.PanelId + ".title", new RectF(r.X + 1, r.Y + 1, r.W - 2, FloatingTitleHeight));
        ui.Renderer.DrawShadow(r.X, r.Y, r.W, r.H, 8f, mine ? 22f : 14f, 0.95f);
        ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.FloatingBg, 8f);
        ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, mine ? t.Accent : t.BorderStrong, mine ? 1.6f : 1f, 8f);
        var title = new RectF(r.X + 1, r.Y + 1, r.W - 2, FloatingTitleHeight);
        ui.Renderer.DrawRect(title.X, title.Y, title.W, title.H, t.FloatingTitleBg, 7f);
        ui.Renderer.DrawRect(title.X, title.Bottom - 6, title.W, 6, t.FloatingTitleBg);
        ui.Renderer.DrawRect(title.X, title.Bottom - 1, title.W, 1, t.Border);
        var panel = _panels.GetValueOrDefault(win.PanelId);
        string ptitle = panel?.Title ?? win.PanelId; string picon = panel?.Icon ?? "component";
        ui.DrawIcon(picon, r.X + 11, r.Y + 10, 14, t.Accent);
        var font = ui.Fonts.Get(MathF.Max(12f, t.BaseFontSize - 1f), true);
        ui.Label(ptitle, r.X + 32, r.Y + (FloatingTitleHeight - font.LineHeight) * 0.5f + 1, r.W - 100, t.Text, font.LogicalSize, true);
        // title buttons: dock-back and close
        var dockBtn = new RectF(r.Right - 54, r.Y + 6, 22, 22); var closeBtn = new RectF(r.Right - 28, r.Y + 6, 22, 22);
        ui.RegisterRect("window." + win.PanelId + ".dock", dockBtn); ui.RegisterRect("window." + win.PanelId + ".close", closeBtn);
        bool blocked = ui.IsPointerBlockedAt(input.Mouse, 1, win.Id) || ui.HasPopup;
        bool hoverDock = dockBtn.Contains(input.Mouse) && !blocked; bool hoverClose = closeBtn.Contains(input.Mouse) && !blocked;
        if (hoverDock) ui.Renderer.DrawRect(dockBtn.X, dockBtn.Y, dockBtn.W, dockBtn.H, t.Hover, 4f);
        if (hoverClose) ui.Renderer.DrawRect(closeBtn.X, closeBtn.Y, closeBtn.W, closeBtn.H, t.Danger.WithAlpha(0.85f), 4f);
        ui.DrawIcon("dock", dockBtn.X + 3, dockBtn.Y + 3, 16, hoverDock ? t.Text : t.TextDim);
        ui.DrawIcon("close", closeBtn.X + 4, closeBtn.Y + 4, 14, hoverClose ? Color4.White : t.TextDim);
        // content
        var content = new RectF(r.X + 1, r.Y + FloatingTitleHeight, r.W - 2, r.H - FloatingTitleHeight - 1);
        if (panel != null && content.H > 0)
        {
            ui.Renderer.PushClip(content);
            try { panel.Draw?.Invoke(content); }
            catch (Exception ex) { Logger.Error($"Panel '{panel.Id}' draw error: {ex.Message}", "UI"); ui.Label("Panel error: " + ex.Message, content.X + 12, content.Y + 12, content.W - 24, t.Danger); }
            ui.Renderer.PopClip();
        }
        // resize grip
        var grip = new RectF(r.Right - 16, r.Bottom - 16, 15, 15);
        var gc = grip.Contains(input.Mouse) && !blocked ? t.Text : t.TextDim;
        ui.Line(r.Right - 4, r.Bottom - 11, r.Right - 11, r.Bottom - 4, gc, 1.5f); ui.Line(r.Right - 4, r.Bottom - 6, r.Right - 6, r.Bottom - 4, gc, 1.5f);
        // input handling
        if (!blocked && input.LeftPressed && _dragMode == DragMode.None && topmost)
        {
            if (closeBtn.Contains(input.Mouse)) { ClosePanel(win.PanelId); ui.PopOwner(); return; }
            if (dockBtn.Contains(input.Mouse)) { ui.PopOwner(); var pid = win.PanelId; _floating.Remove(win); var target = FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root); if (target == null) { target = new DockLeafNode { Id = "center" }; _root = target; } DockPanelInternal(pid, target, DockZone.Center); return; }
            if (grip.Contains(input.Mouse))
            {
                _dragMode = DragMode.WindowResize; _dragWindow = win; _resizeStartRect = r; _resizeStartMouse = input.Mouse;
            }
            else if (title.Contains(input.Mouse))
            {
                if (input.DoubleClick) { ui.PopOwner(); var pid = win.PanelId; _floating.Remove(win); var target = FindLeaf(_root, _defaultDockLeafId) ?? FirstLeaf(_root); if (target == null) { target = new DockLeafNode { Id = "center" }; _root = target; } DockPanelInternal(pid, target, DockZone.Center); return; }
                // bring to front
                _floating.Remove(win); _floating.Add(win);
                _dragMode = DragMode.WindowMove; _dragWindow = win; _dragOffset = input.Mouse - new Vector2(r.X, r.Y);
                _dragOrigin = input.Mouse; ResetGuide();
            }
        }
        ui.PopOwner();
    }

    // ================================================================ docking guide (VS-style 5-way cross)
    private const float GuideButtonSize = 26f, GuideArm = 32f;

    private void ResetGuide() { _guideLeaf = null; _guideZone = DockZone.None; }

    /// <summary>
    /// While a floating window (or a detached tab) is dragged: once the pointer has travelled past a small threshold,
    /// the dock leaf under the cursor becomes the target and a cross of five buttons (top / left / centre / right /
    /// bottom) is shown at the centre of that panel (it does not follow the cursor). Only releasing on one of those
    /// buttons docks the panel; releasing anywhere else leaves the window floating.
    /// </summary>
    private void UpdateDockGuide(Vector2 mouse)
    {
        if ((mouse - _dragOrigin).Length() < 26f) { _guideLeaf = null; _guideZone = DockZone.None; return; }
        DockLeafNode leaf = null;
        foreach (var hit in _leafHits) if (IsLeafInTree(hit.Leaf) && hit.Total.Contains(mouse)) { leaf = hit.Leaf; break; }
        if (leaf != _guideLeaf)
        {
            _guideLeaf = leaf; _guideZone = DockZone.None;
            if (leaf != null)
            {
                var hit = _leafHits.FirstOrDefault(h => h.Leaf == leaf);
                var c = hit.Content.W > 0 ? hit.Content : hit.Total;
                float m = GuideArm + GuideButtonSize * 0.5f + 4f;
                // the guide sits at the centre of the hovered panel (clamped only so tiny panels keep the cross inside)
                _guideAnchor = new Vector2(
                    Math.Clamp(c.Center.X, c.X + m, MathF.Max(c.X + m, c.Right - m)),
                    Math.Clamp(c.Center.Y, c.Y + m, MathF.Max(c.Y + m, c.Bottom - m)));
            }
        }
        _guideZone = _guideLeaf == null ? DockZone.None : HitGuide(mouse);
    }

    private RectF GuideButton(DockZone zone)
    {
        float h = GuideButtonSize * 0.5f; float cx = _guideAnchor.X, cy = _guideAnchor.Y;
        return zone switch
        {
            DockZone.Top => new RectF(cx - h, cy - GuideArm - h, GuideButtonSize, GuideButtonSize),
            DockZone.Bottom => new RectF(cx - h, cy + GuideArm - h, GuideButtonSize, GuideButtonSize),
            DockZone.Left => new RectF(cx - GuideArm - h, cy - h, GuideButtonSize, GuideButtonSize),
            DockZone.Right => new RectF(cx + GuideArm - h, cy - h, GuideButtonSize, GuideButtonSize),
            _ => new RectF(cx - h, cy - h, GuideButtonSize, GuideButtonSize),
        };
    }

    private DockZone HitGuide(Vector2 mouse)
    {
        foreach (var z in GuideZones) if (GuideButton(z).Contains(mouse)) return z;
        return DockZone.None;
    }

    private static readonly DockZone[] GuideZones = { DockZone.Top, DockZone.Left, DockZone.Center, DockZone.Right, DockZone.Bottom };

    private static string ZoneName(DockZone z) => z switch { DockZone.Left => "left", DockZone.Right => "right", DockZone.Top => "top", DockZone.Bottom => "bottom", _ => "center" };

    private void DrawDockGuide(UiContext ui)
    {
        if (_guideLeaf == null) return;
        var t = ui.Theme;
        var hit = _leafHits.FirstOrDefault(h => h.Leaf == _guideLeaf);
        if (hit.Total.W <= 0) return;
        ui.PushOwner("dock_guide", 3);
        // outline the panel that will receive the dock
        ui.Renderer.DrawStroke(hit.Total.X + 1.5f, hit.Total.Y + 1.5f, hit.Total.W - 3, hit.Total.H - 3, t.Accent.WithAlpha(0.6f), 2f, 6f);
        var fgHot = t.IsLight ? Color4.White : new Color4(0.04f, 0.07f, 0.12f, 1f);
        foreach (var z in GuideZones)
        {
            var r = GuideButton(z); bool hot = _guideZone == z;
            ui.RegisterRect("dock.drop." + ZoneName(z), r);
            ui.Renderer.DrawShadow(r.X, r.Y, r.W, r.H, 5f, hot ? 10f : 6f, 0.75f);
            ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, hot ? t.Accent : t.PopupBg, 5f);
            ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, hot ? t.AccentHover : t.BorderStrong, 1f, 5f);
            DrawDockGlyph(ui, r, z, hot ? fgHot : t.Text);
        }
        ui.PopOwner();
    }

    /// <summary>Mini pane glyph: an outlined panel with the half the docked panel will take filled in.</summary>
    private static void DrawDockGlyph(UiContext ui, RectF r, DockZone zone, Color4 fg)
    {
        float w = 15f, h = 11f; float x = r.Center.X - w * 0.5f, y = r.Center.Y - h * 0.5f;
        ui.Renderer.DrawStroke(x, y, w, h, fg, 1.25f, 1.5f);
        switch (zone)
        {
            case DockZone.Left: ui.Renderer.DrawRect(x + 2, y + 2, w * 0.5f - 2.5f, h - 4, fg, 1f); break;
            case DockZone.Right: ui.Renderer.DrawRect(x + w * 0.5f + 0.5f, y + 2, w * 0.5f - 2.5f, h - 4, fg, 1f); break;
            case DockZone.Top: ui.Renderer.DrawRect(x + 2, y + 2, w - 4, h * 0.5f - 2.5f, fg, 1f); break;
            case DockZone.Bottom: ui.Renderer.DrawRect(x + 2, y + h * 0.5f + 0.5f, w - 4, h * 0.5f - 2.5f, fg, 1f); break;
            default:
                ui.Renderer.DrawRect(x + 2, y + 2, w - 4, 2.6f, fg, 0.8f);    // tab strip
                ui.Renderer.DrawRect(x + 2, y + 6f, w - 4, h - 8f, fg, 0.8f); // tab group
                break;
        }
    }

    public void ResetInteraction() { _dragMode = DragMode.None; _dragWindow = null; _pendingLeaf = null; _pendingPanelId = null; _splitNode = null; ResetGuide(); }
}
