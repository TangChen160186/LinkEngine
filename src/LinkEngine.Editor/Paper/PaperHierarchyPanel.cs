using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

/// <summary>
/// Paper Hierarchy panel (Unity-style): toolbar with "+" create menu and search field, indented tree rows with
/// foldout arrows / type icons / visibility eye / inline rename, click / Ctrl-click / Shift-click selection, arrow-key
/// navigation, drag &amp; drop re-parenting/reordering and context menus. Input polling happens during the build pass
/// (same frame as the events); rows and controls are Paper elements drawn into the Paper frame.
/// </summary>
public sealed class PaperHierarchyPanel
{
    private readonly EditorApplication _app;
    private string _query = "";
    private float _scrollY;
    private readonly Dictionary<int, bool> _expanded = new();
    private int _renamingId;
    private string _renameOriginal = "";
    private bool _renameFocusPending;
    private int _pendingRenameId;
    private GameObject _pendingClickSelection;
    private int _lastSelectedId = -1;
    private bool _revealSelected;
    private readonly List<Row> _rows = new();
    private RectF _rect;
    private readonly EditorMenu _menu = new() { PopupId = "hier.menu.popup", BackdropId = "hier.menu.backdrop" };

    // drag state: every top-most selected object travels together
    private readonly List<GameObject> _dragGos = new();
    private Vector2 _dragStart; private bool _dragging;
    private enum DropMode { None, Into, Before, After }
    private DropMode _dropMode; private int _dropRow = -1; private bool _dropValid;

    private struct Row
    {
        public GameObject Go; public int Depth; public bool HasChildren; public bool Expanded; public int MatchStart; public int MatchLen;
    }

    public PaperHierarchyPanel(EditorApplication app) { _app = app; }

    private bool IsExpanded(GameObject go) => !_expanded.TryGetValue(go.InstanceId, out bool v) || v;

    private void BuildRows(LScene scene)
    {
        _rows.Clear();
        string filter = _query.Trim();
        bool filtering = filter.Length > 0;
        bool HasMatch(GameObject g)
        {
            if (g.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var c in g.Children) if (HasMatch(c)) return true;
            return false;
        }
        void Add(GameObject g, int depth)
        {
            if (filtering && !HasMatch(g)) return;
            bool hasChildren = g.Children.Count > 0;
            bool expanded = filtering ? true : IsExpanded(g);
            int ms = filtering ? g.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) : -1;
            _rows.Add(new Row { Go = g, Depth = depth, HasChildren = hasChildren, Expanded = expanded, MatchStart = ms, MatchLen = ms >= 0 ? filter.Length : 0 });
            if (!hasChildren || !expanded) return;
            foreach (var c in g.Children) Add(c, depth + 1);
        }
        foreach (var r in scene.RootObjects) Add(r, 0);
    }

    public void Build(PaperUi ui)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        var root = ui.Box("panel.hierarchy").Name("panel.hierarchy").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) { _menu.Build(ui); return; }
            if (st.Scene == null) { ui.TextAt("hier.noscene", "No scene loaded", 12, 12, 0, t.TextDim); _menu.Build(ui); return; }
            var rect = new RectF(0, 0, W, H);
            Vector2 mouse = ui.PointerPosition;
            var local = new Vector2(mouse.X - _rect.X, mouse.Y - _rect.Y);

            // ---------------- toolbar: "+" create menu on the left, search field filling the rest (Unity layout)
            const float tbH = 34f; var tb = new RectF(0, 0, W, tbH);
            ui.Box("hierarchy.toolbar").Position(0, 0).Size(W, tbH).BackgroundColor(t.PanelAlt)
                .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1, r.W, 1, t.Border)).IsNotInteractable();
            var addRect = new RectF(tb.X + 6, tb.Center.Y - 11, 26, 22);
            Eui.IconButtonAt(ui, "hier_add", addRect, "plus", () => OpenCreateMenu(ui, _rect.X + addRect.X, _rect.Y + addRect.Bottom + 2), false, true, null, 14f, "Create new object");
            var searchRect = new RectF(addRect.Right + 6, tb.Center.Y - 12, MathF.Max(60, tb.Right - addRect.Right - 12), 24);
            ui.TextField("hier_search", () => _query, v => _query = v, "Search…").Position(searchRect.X, searchRect.Y).Size(searchRect.W - 22, searchRect.H);
            Eui.IconButtonAt(ui, "hier_search_clear", new RectF(searchRect.Right - 22, searchRect.Y + 2, 20, 20), "close", () => _query = "", false, true, t.TextDim, 11f, "Clear search");

            if (_renamingId != 0 && st.Scene.FindByInstanceId(_renamingId) == null) _renamingId = 0;
            if (_dragGos.Count > 0 && _dragGos.Any(g => g == null || g.Scene != st.Scene)) { _dragGos.Clear(); _dragging = false; _dropMode = DropMode.None; _dropRow = -1; _dropValid = false; }

            BuildRows(st.Scene);
            bool blocked = ui.HasBackdrop;
            var list = new RectF(0, tb.Bottom, W, MathF.Max(10, H - tbH));
            float rowH = 21f * Math.Clamp(t.Density, 0.9f, 1.2f);
            float contentH = MathF.Max(list.H, _rows.Count * rowH + (_dragging ? 52f : 10f));
            bool filtering = _query.Trim().Length > 0;
            bool listHovered = list.Contains(local) && !blocked;
            float fontSize = MathF.Max(1f, t.BaseFontSize - 2f);
            var font = ui.Fonts.Get(fontSize);
            float lineH = font.LineHeight;

            // newest selected object scrolls into view and its ancestors expand (creation, inspector, scene pick), like Unity
            int selId = st.SelectedObject?.InstanceId ?? -1;
            if (selId != _lastSelectedId)
            {
                _lastSelectedId = selId;
                if (selId != -1)
                {
                    _revealSelected = true;
                    for (var p = st.SelectedObject?.Parent; p != null; p = p.Parent) _expanded[p.InstanceId] = true;
                }
            }
            if (_revealSelected) { RevealSelection(list, rowH); _revealSelected = false; }

            // ---------------- keyboard navigation
            if (listHovered && !ui.IsEditing && !blocked)
            {
                if (HandleKeyboard(ui, st)) BuildRows(st.Scene);
                if (_revealSelected) { RevealSelection(list, rowH); _revealSelected = false; }
            }

            // ---------------- auto-scroll while dragging near the top / bottom edge
            if (_dragging && ui.LeftDown && local.X >= list.X && local.X <= list.Right && local.Y >= list.Y - 36f && local.Y <= list.Bottom + 36f)
            {
                if (local.Y < list.Y + 20f) _scrollY = MathF.Max(0, _scrollY - 7f);
                else if (local.Y > list.Bottom - 20f) _scrollY += 7f;
            }

            float listH = list.H;
            float contentExtent = MathF.Max(listH, contentH);
            _scrollY = Math.Clamp(_scrollY, 0f, MathF.Max(0f, contentExtent - listH));
            float y0 = list.Y + 4f - _scrollY;
            ComputeDrop(list, rowH, y0, local);
            int hoverRow = !blocked && list.Contains(local) ? RowAt(local, list, rowH, y0) : -1;

            var scroll = ui.Column("hier_list").Position(list.X, list.Y).Size(list.W, list.H).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
            using (scroll.Enter())
            {
                ui.Box("hier.extent").Position(0, 0).Size(1f, contentExtent).IsNotInteractable();
                for (int ri = 0; ri < _rows.Count; ri++)
                {
                    var r = _rows[ri]; var go = r.Go;
                    float rowTopContent = 4f + ri * rowH;
                    // visible window test (same as the old scroll cull check)
                    if (rowTopContent + rowH < _scrollY - 1f || rowTopContent > _scrollY + list.H + 1f) continue;
                    float rowW = MathF.Max(0, list.W - 12);
                    bool selected = st.Selection.Contains(go);
                    bool hover = hoverRow == ri;
                    bool dropInto = _dragging && _dropValid && _dropMode == DropMode.Into && _dropRow == ri;
                    bool dropBefore = _dragging && _dropValid && _dropRow == ri && _dropMode == DropMode.Before;
                    bool dropAfter = _dragging && _dropValid && _dropRow == ri && _dropMode == DropMode.After;

                    float indent = 6f + r.Depth * 14f; float cy = rowH * 0.5f;
                    float arrowLocalX = indent;
                    bool arrowHover = hover && local.X >= list.X + arrowLocalX && local.X <= list.X + arrowLocalX + 16 && local.Y >= y0 + ri * rowH && local.Y <= y0 + ri * rowH + rowH;
                    float iconX = indent + 16f;
                    float nameX = iconX + 19f, nameW = MathF.Max(24, rowW - nameX - 30);
                    // eye rect in panel-local coordinates (content is scrolled by -_scrollY and offset by list origin)
                    var activeRect = new RectF(list.X + rowW - 23f, list.Y + rowTopContent + cy - 11f - _scrollY, 22f, 22f);

                    var row = ui.Box("hier.row", ri).Name("hier.row." + ri).Position(0, rowTopContent).Size(rowW, rowH)
                        .BackgroundColor(selected ? t.Selection : hover ? t.Hover : UiColor.Transparent)
                        .If(dropInto).BackgroundColor(t.AccentSoft).Border(t.Accent, 1.4f).Rounded(3f).End();
                    var capturedRow = r; bool capturedSelected = selected; bool capturedHover = hover; bool capturedArrowHover = arrowHover;
                    bool capturedRenaming = _renamingId == go.InstanceId;
                    row.Draw((dl, br) =>
                    {
                        dl.PushClip(br);
                        float indentPx = 6f + capturedRow.Depth * 14f; float cyW = br.Center.Y;
                        if (capturedRow.HasChildren)
                        {
                            if (capturedArrowHover) Canvas.Rect(dl, br.X + indentPx + 1f, cyW - 8f, 14f, 16f, t.Pressed, 3f);
                            ui.DrawIcon(capturedRow.Expanded ? "chevron-down" : "chevron-right", br.X + indentPx + 3f, cyW - 6f, 11f, capturedArrowHover ? t.Text : t.TextDim);
                        }
                        float icX = br.X + indentPx + 16f;
                        ui.DrawIcon(IconFor(capturedRow.Go), icX, cyW - 7f, 14f, !capturedRow.Go.ActiveInHierarchy ? t.TextDisabled : (capturedSelected ? t.Text : t.TextDim));
                        float nmX = icX + 19f;
                        if (!capturedRenaming)
                        {
                            if (capturedRow.MatchLen > 0)
                            {
                                float hx = nmX + Canvas.TextWidth(ui, capturedRow.Go.Name[..capturedRow.MatchStart], fontSize);
                                float hw = Canvas.TextWidth(ui, capturedRow.Go.Name.Substring(capturedRow.MatchStart, capturedRow.MatchLen), fontSize);
                                Canvas.Rect(dl, hx - 1f, br.Y + 3f, hw + 2f, br.H - 6f, t.AccentSoft, 2f);
                            }
                            float nw = MathF.Max(24f, br.Right - nmX - 30f);
                            Canvas.Label(ui, capturedRow.Go.Name, nmX, cyW - lineH * 0.5f, nw, !capturedRow.Go.ActiveInHierarchy ? t.TextDisabled : t.Text, fontSize);
                        }
                        if (dropBefore) Canvas.Rect(dl, br.X, br.Y - 1f, br.W, 2f, t.Accent);
                        if (dropAfter) Canvas.Rect(dl, br.X, br.Bottom - 1f, br.W, 2f, t.Accent);
                        dl.PopClip();
                    });

                    // visibility eye toggle on the right edge
                    bool eyeEnabled = true; string eyeIcon = go.ActiveSelf ? "eye" : "eye-off";
                    UiColor eyeTint = go.ActiveSelf ? (hover ? t.Text : t.TextDim) : (hover ? t.TextDim : t.TextDisabled);
                    var capturedGo = go;
                    Eui.IconButtonAt(ui, "hier_active." + ri, new RectF(rowW - 23f, rowTopContent + cy - 11f, 22f, 22f), eyeIcon, () =>
                    {
                        capturedGo.SetActive(!capturedGo.ActiveSelf);
                        st.Hint((capturedGo.ActiveSelf ? "Activated " : "Deactivated ") + $"'{capturedGo.Name}'");
                    }, false, eyeEnabled, eyeTint, 15f, go.ActiveSelf ? "Deactivate object" : "Activate object");

                    if (_renamingId == go.InstanceId)
                    {
                        float frX = nameX - 3f, frW = MathF.Max(90f, rowW - nameX - 4f);
                        var tf = ui.TextField("hier_rename_" + go.InstanceId, () => go.Name, s => go.Name = s, "", true, true, 0f, s =>
                        {
                            _renamingId = 0; st.Scene.NotifyHierarchyChanged();
                        }).Position(frX, rowTopContent + 1.5f).Size(frW, rowH - 3f);
                        if (_renameFocusPending) { ui.FocusElement(tf.ElementId); _renameFocusPending = false; }
                        if (ui.IsKeyPressed(UiKey.Escape)) { go.Name = _renameOriginal; _renamingId = 0; ui.ClearFocus(); }
                    }

                    // ---------------- mouse interaction (pointer polling during build, same frame as the input edge)
                    bool overActive = local.X >= activeRect.X && local.X <= activeRect.Right && local.Y >= activeRect.Y - 0f && local.Y <= activeRect.Y + activeRect.H;
                    if (hover && !blocked && !overActive && _renamingId != go.InstanceId)
                    {
                        if (ui.LeftPressed)
                        {
                            if (r.HasChildren && arrowHover && !filtering) _expanded[go.InstanceId] = !r.Expanded;
                            else
                            {
                                bool inSelection = st.Selection.Contains(go);
                                bool alreadySingle = inSelection && st.Selection.Count == 1;
                                _pendingClickSelection = null;
                                if (ui.ShiftDown && st.SelectedObject != null) st.SelectRange(go, _rows.Select(x => x.Go).ToList());
                                else if (ui.CtrlDown) st.ToggleSelect(go);
                                else if (inSelection) _pendingClickSelection = go;
                                else st.SelectSingle(go);
                                st.SelectedAsset = AssetRef.None;
                                if (st.Selection.Contains(go))
                                {
                                    _dragGos.Clear(); _dragGos.AddRange(TopMostSelection(st));
                                    _dragStart = local; _dragging = false;
                                    _pendingRenameId = alreadySingle && !ui.CtrlDown && !ui.ShiftDown && !ui.DoubleClick ? go.InstanceId : 0;
                                    if (!alreadySingle) { _renamingId = 0; ui.ClearFocus(); }
                                }
                                else { _dragGos.Clear(); _pendingRenameId = 0; }
                            }
                        }
                        if (ui.DoubleClick && !(r.HasChildren && arrowHover))
                        {
                            st.SelectSingle(go); st.SelectedAsset = AssetRef.None; _pendingRenameId = 0; _renamingId = 0; _pendingClickSelection = null;
                            _dragGos.Clear(); _dragGos.Add(go);
                            st.FocusObjectRequested?.Invoke(go);
                        }
                        if (ui.RightPressed) { SelectForMenu(go); OpenObjectMenu(ui, go, mouse); }
                    }
                }
            }

            // ---------------- click without drag on the selected row: collapse a multi-selection to it, or start inline rename
            if (!ui.LeftDown)
            {
                if (_pendingClickSelection != null && !_dragging)
                {
                    st.SelectSingle(_pendingClickSelection); st.SelectedAsset = AssetRef.None;
                }
                _pendingClickSelection = null;
                if (_pendingRenameId != 0)
                {
                    if (!_dragging && hoverRow >= 0 && _rows[hoverRow].Go.InstanceId == _pendingRenameId) BeginRename(_rows[hoverRow].Go);
                    _pendingRenameId = 0;
                }
            }

            // ---------------- blank area: clear selection / create menu
            if (!blocked && list.Contains(local) && hoverRow < 0)
            {
                if (ui.LeftPressed && !_dragging) { st.ClearSelection(); st.SelectedAsset = AssetRef.None; _renamingId = 0; }
                if (ui.RightPressed) OpenCreateMenu(ui, mouse.X, mouse.Y, includePaste: true);
            }

            if (_rows.Count == 0) ui.TextAt("hier.empty", filtering ? "No objects match the search" : "Scene is empty", list.X + 14f, list.Y + 10f, 0f, t.TextDisabled, fontSize);

            // ---------------- drag & drop state
            if (_dragGos.Count > 0)
            {
                if (ui.LeftDown)
                {
                    if (!_dragging && (local - _dragStart).Length() > 6f) { _dragging = true; _pendingRenameId = 0; _pendingClickSelection = null; }
                }
                else
                {
                    if (_dragging) CompleteDrop(list, st, local);
                    _dragGos.Clear(); _dragging = false; _dropMode = DropMode.None; _dropRow = -1; _dropValid = false;
                }
            }
        }
        _menu.Build(ui);
    }

    private void BeginRename(GameObject go)
    {
        if (go == null) return;
        _renamingId = go.InstanceId;
        _renameOriginal = go.Name;
        _renameFocusPending = true;
        _revealSelected = true;
    }

    // ================================================================ hit testing / keyboard
    private int RowAt(Vector2 m, RectF list, float rowH, float y0)
    {
        if (m.X > list.Right - 12f || m.Y < list.Y || m.Y > list.Bottom) return -1;
        int idx = (int)MathF.Floor((m.Y - y0) / rowH);
        return idx >= 0 && idx < _rows.Count ? idx : -1;
    }

    private void RevealSelection(RectF list, float rowH)
    {
        int idx = -1;
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].Go == _app.State.SelectedObject) { idx = i; break; }
        if (idx < 0) return;
        float top = 4f + idx * rowH, bottom = top + rowH;
        float max = MathF.Max(0, _rows.Count * rowH + 10f - list.H);
        if (top - _scrollY < 0) _scrollY = top;
        else if (bottom - _scrollY > list.H) _scrollY = bottom - list.H;
        _scrollY = Math.Clamp(_scrollY, 0, max);
    }

    private bool HandleKeyboard(PaperUi ui, EditorState st)
    {
        if (_rows.Count == 0) return false;
        int selIdx = -1;
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].Go == st.SelectedObject) { selIdx = i; break; }
        bool reveal = false;

        if (ui.IsKeyPressed(UiKey.Up))
        {
            SelectRow(st, selIdx <= 0 ? 0 : selIdx - 1); reveal = true;
        }
        else if (ui.IsKeyPressed(UiKey.Down))
        {
            SelectRow(st, selIdx < 0 ? 0 : Math.Min(_rows.Count - 1, selIdx + 1)); reveal = true;
        }
        else if (ui.IsKeyPressed(UiKey.Right) && selIdx >= 0)
        {
            var r = _rows[selIdx];
            if (r.HasChildren && !r.Expanded) { _expanded[r.Go.InstanceId] = true; }
            else if (r.HasChildren && selIdx + 1 < _rows.Count && _rows[selIdx + 1].Depth == r.Depth + 1) { SelectRow(st, selIdx + 1); reveal = true; }
        }
        else if (ui.IsKeyPressed(UiKey.Left) && selIdx >= 0)
        {
            var r = _rows[selIdx];
            if (r.HasChildren && r.Expanded) { _expanded[r.Go.InstanceId] = false; }
            else if (r.Go.Parent != null) { st.SelectSingle(r.Go.Parent); st.SelectedAsset = AssetRef.None; }
        }
        else if (ui.IsKeyPressed(UiKey.F2) && st.SelectedObject != null)
        {
            BeginRename(st.SelectedObject);
        }
        else if (ui.IsKeyPressed(UiKey.Delete))
        {
            _app.DeleteSelection(); _renamingId = 0;
            return true;
        }
        if (reveal) _revealSelected = true;
        return false;
    }

    private void SelectRow(EditorState st, int idx)
    {
        if (idx < 0 || idx >= _rows.Count) return;
        st.SelectSingle(_rows[idx].Go); st.SelectedAsset = AssetRef.None;
    }

    // ================================================================ drag & drop
    private List<GameObject> TopMostSelection(EditorState st)
    {
        var list = new List<GameObject>();
        foreach (var r in _rows)
        {
            var g = r.Go;
            if (!st.Selection.Contains(g)) continue;
            bool covered = false;
            for (var p = g.Parent; p != null; p = p.Parent) if (st.Selection.Contains(p)) { covered = true; break; }
            if (!covered) list.Add(g);
        }
        return list;
    }

    private bool IsDraggedOrDescendant(GameObject g)
    {
        if (g == null) return false;
        foreach (var d in _dragGos) if (g == d || g.IsDescendantOf(d)) return true;
        return false;
    }

    private static bool IsDescOfAny(GameObject g, List<GameObject> set)
    {
        for (var p = g; p != null; p = p.Parent) if (set.Contains(p)) return true;
        return false;
    }

    private void ComputeDrop(RectF list, float rowH, float y0, Vector2 local)
    {
        _dropMode = DropMode.None; _dropRow = -1; _dropValid = false;
        if (!_dragging || _dragGos.Count == 0) return;
        var m = local;
        if (m.Y < list.Y || m.Y > list.Bottom || m.X > list.Right - 12f) return;
        int idx = RowAt(m, list, rowH, y0);
        if (idx < 0) return;
        var target = _rows[idx].Go;
        if (_dragGos.Contains(target)) return;
        float fy = (m.Y - (y0 + idx * rowH)) / rowH;
        var mode = fy < 0.3f ? DropMode.Before : fy > 0.7f ? DropMode.After : DropMode.Into;
        if (mode == DropMode.Into)
        {
            if (IsDescOfAny(target, _dragGos)) return;
        }
        else
        {
            var parent = target.Parent;
            if (parent != null && IsDraggedOrDescendant(parent)) return;
            if (IsDescOfAny(target, _dragGos)) return;
        }
        _dropMode = mode; _dropRow = idx; _dropValid = true;
    }

    private void CompleteDrop(RectF list, EditorState st, Vector2 local)
    {
        if (_dragGos.Count == 0) return;
        for (int i = _dragGos.Count - 1; i >= 0; i--) if (_dragGos[i] == null || _dragGos[i].Scene == null) _dragGos.RemoveAt(i);
        if (_dragGos.Count == 0) return;
        var m = local;
        string label = _dragGos.Count == 1 ? $"'{_dragGos[0].Name}'" : $"{_dragGos.Count} objects";

        if (_dropValid && _dropRow >= 0 && _dropRow < _rows.Count)
        {
            var target = _rows[_dropRow].Go;
            switch (_dropMode)
            {
                case DropMode.Into:
                    foreach (var g in _dragGos) g.SetParent(target, true);
                    _expanded[target.InstanceId] = true;
                    st.Hint($"Parented {label} under '{target.Name}'");
                    return;
                case DropMode.Before:
                    foreach (var g in _dragGos) g.SetSiblingRelativeTo(target, true);
                    st.Hint($"Moved {label} before '{target.Name}'");
                    return;
                case DropMode.After:
                    GameObject cursor = target;
                    foreach (var g in _dragGos) { g.SetSiblingRelativeTo(cursor, false); cursor = g; }
                    st.Hint($"Moved {label} after '{target.Name}'");
                    return;
            }
        }
        if (m.Y >= list.Y && m.Y <= list.Bottom && m.X <= list.Right - 12f)
        {
            int moved = 0;
            foreach (var g in _dragGos) if (g.Parent != null) { g.SetParent(null, true); moved++; }
            if (moved > 0) st.Hint($"Moved {label} to scene root");
        }
    }

    private void SelectForMenu(GameObject go) { if (!_app.State.Selection.Contains(go)) { _app.State.SelectSingle(go); _app.State.SelectedAsset = AssetRef.None; } }

    // ================================================================ icons & menus
    private static string IconFor(GameObject go)
    {
        if (go.GetComponent<Light>() is { } l) return l.Type == LightType.Directional ? "sun" : "light";
        if (go.GetComponent<Camera>() != null) return "camera";
        if (go.GetComponent<AnimatorComponent>() != null) return "animator";
        if (go.GetComponent<PlayerController>() != null || go.GetComponent<FirstPersonController>() != null) return "gamepad";
        if (go.GetComponent<TargetDummy>() != null) return "gameplay";
        if (go.GetComponent<RigidbodyComponent>() != null || go.GetComponents<Collider>().Any()) return "physics";
        if (go.GetComponent<SkinnedMeshRenderer>() != null) return "animator";
        if (go.GetComponent<MeshFilter>() is { } mf)
        {
            if (mf.IsBuiltin) return mf.BuiltinMesh switch { BuiltinMesh.Sphere => "sphere", BuiltinMesh.Torus => "sphere", BuiltinMesh.Plane => "grid", _ => "cube" };
            return "mesh";
        }
        return "cube";
    }

    private void OpenCreateMenu(PaperUi ui, float x, float y, bool includePaste = false)
    {
        var app = _app; var items = new List<MenuItemDef>();
        if (includePaste)
        {
            items.Add(new("Paste", app.PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = app.ClipboardHasObjects });
            items.Add(MenuItemDef.Sep());
        }
        items.Add(new("Create Empty", () => app.CreateEmptyObject()) { Icon = "plus" });
        items.Add(MenuItemDef.Sep());
        items.AddRange(new[]
        {
            new MenuItemDef("Cube", () => app.CreatePrimitive(BuiltinMesh.Cube, "Cube")) { Icon = "cube" },
            new MenuItemDef("Sphere", () => app.CreatePrimitive(BuiltinMesh.Sphere, "Sphere")) { Icon = "sphere" },
            new MenuItemDef("Plane", () => app.CreatePrimitive(BuiltinMesh.Plane, "Plane")) { Icon = "grid" },
            new MenuItemDef("Cylinder", () => app.CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder")) { Icon = "cube" },
            new MenuItemDef("Cone", () => app.CreatePrimitive(BuiltinMesh.Cone, "Cone")) { Icon = "cube" },
            new MenuItemDef("Torus", () => app.CreatePrimitive(BuiltinMesh.Torus, "Torus")) { Icon = "sphere" },
            MenuItemDef.Sep(),
            new MenuItemDef("Directional Light", () => app.CreateLight(LightType.Directional)) { Icon = "sun" },
            new MenuItemDef("Point Light", () => app.CreateLight(LightType.Point)) { Icon = "light" },
            new MenuItemDef("Spot Light", () => app.CreateLight(LightType.Spot)) { Icon = "light" },
            new MenuItemDef("Camera", () => app.CreateCameraObject()) { Icon = "camera" },
        });
        var models = app.Db?.MainAssets.Where(a => a.Type == AssetType.Model).ToList() ?? new List<AssetInfo>();
        if (models.Count > 0)
        {
            items.Add(MenuItemDef.Sep());
            foreach (var model in models)
            {
                var captured = new AssetRef(model.Guid);
                items.Add(new MenuItemDef("Model: " + (string.IsNullOrEmpty(model.Name) ? "Model" : model.Name), () => app.InstantiateModel(captured)) { Icon = "mesh" });
            }
        }
        _menu.Open(x, y, items, 220);
    }

    private void OpenObjectMenu(PaperUi ui, GameObject go, Vector2 worldPos)
    {
        var app = _app; var st = app.State;
        GameObject Created(GameObject child) { _expanded[go.InstanceId] = true; _renamingId = 0; return child; }
        var items = new List<MenuItemDef>
        {
            new("Cut", app.CutSelection) { Icon = "cut", Shortcut = "Ctrl+X" },
            new("Copy", app.CopySelection) { Icon = "copy", Shortcut = "Ctrl+C" },
            new("Paste", app.PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = app.ClipboardHasObjects },
            MenuItemDef.Sep(),
            new("Rename", () => BeginRename(go)) { Icon = "script", Shortcut = "F2" },
            new("Duplicate", app.DuplicateSelection) { Icon = "duplicate", Shortcut = "Ctrl+D" },
            new("Delete", app.DeleteSelection) { Icon = "trash", Shortcut = "Del" },
            MenuItemDef.Sep(),
            new("Create Empty Child", () => Created(app.CreateEmptyObject(go))) { Icon = "plus" },
            new("Create Cube Child", () => Created(app.CreatePrimitive(BuiltinMesh.Cube, "Cube", true, null, true, null, go))) { Icon = "cube" },
            new("Create Sphere Child", () => Created(app.CreatePrimitive(BuiltinMesh.Sphere, "Sphere", true, null, true, null, go))) { Icon = "sphere" },
            new("Create Plane Child", () => Created(app.CreatePrimitive(BuiltinMesh.Plane, "Plane", true, null, true, null, go))) { Icon = "grid" },
            new("Create Cylinder Child", () => Created(app.CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder", true, null, true, null, go))) { Icon = "cube" },
            new("Create Cone Child", () => Created(app.CreatePrimitive(BuiltinMesh.Cone, "Cone", true, null, true, null, go))) { Icon = "cube" },
            new("Create Torus Child", () => Created(app.CreatePrimitive(BuiltinMesh.Torus, "Torus", true, null, true, null, go))) { Icon = "sphere" },
            new("Create Point Light Child", () => Created(app.CreateLight(LightType.Point, go))) { Icon = "light" },
            new("Create Camera Child", () => Created(app.CreateCameraObject(go))) { Icon = "camera" },
            MenuItemDef.Sep(),
            new("Focus in Scene", () => st.FocusObjectRequested?.Invoke(go)) { Icon = "locate", Shortcut = "F" },
            new("Move to Scene Root", () => { if (go.Parent != null) { go.SetParent(null, true); st.Scene.NotifyHierarchyChanged(); } }) { Icon = "move" },
        };
        _menu.Open(worldPos.X, worldPos.Y, items, 244);
    }
}
