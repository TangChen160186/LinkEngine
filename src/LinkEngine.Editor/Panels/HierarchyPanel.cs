using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using LinkEngine.UI;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

/// <summary>
/// Unity-style Hierarchy panel. Toolbar: "+" create menu and a search field. Tree: indented rows with foldout arrows,
/// type icons and names (dimmed when inactive), full-width selection, click / Ctrl-click / Shift-click selection,
/// click-again or F2 inline rename, arrow-key navigation (Up/Down walk rows, Left/Right collapse/expand or move to
/// parent/first child), drag &amp; drop of one or many selected objects: drop on a row to parent, on a row's top/bottom
/// edge to insert before/after it (which is also how a child is dragged back out of its parent), on empty space to
/// move to the scene root; plus context menus on rows and on empty space.
/// </summary>
public sealed class HierarchyPanel
{
    private readonly EditorApplication _app;
    private string _query = "";
    private float _scrollY;
    private readonly Dictionary<int, bool> _expanded = new();
    private int _renamingId;
    private int _pendingRenameId;
    private GameObject _pendingClickSelection;
    private int _lastSelectedId = -1;
    private bool _revealSelected;
    private readonly List<Row> _rows = new();

    // drag state: every top-most selected object travels together
    private readonly List<GameObject> _dragGos = new();
    private Vector2 _dragStart; private bool _dragging;
    private enum DropMode { None, Into, Before, After }
    private DropMode _dropMode; private int _dropRow = -1; private bool _dropValid;

    private struct Row
    {
        public GameObject Go; public int Depth; public bool HasChildren; public bool Expanded; public int MatchStart; public int MatchLen;
    }

    public HierarchyPanel(EditorApplication app) { _app = app; }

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

    public void Draw(UiContext ui, RectF rect)
    {
        var app = _app; var st = app.State; var t = st.Theme; var input = ui.Input;
        if (st.Scene == null) { ui.Label("No scene loaded", rect.X + 12, rect.Y + 12, 0, t.TextDim); return; }
        ui.RegisterRect("panel.hierarchy", rect);
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);

        // ---------------- toolbar: "+" create menu on the left, search field filling the rest (Unity layout)
        const float tbH = 34f; var tb = new RectF(rect.X, rect.Y, rect.W, tbH);
        ui.Renderer.DrawRect(tb.X, tb.Y, tb.W, tb.H, t.PanelAlt); ui.Renderer.DrawRect(tb.X, tb.Bottom - 1, tb.W, 1, t.Border);
        var addRect = new RectF(tb.X + 6, tb.Center.Y - 11, 26, 22);
        if (ui.IconButton("hier_add", addRect, "plus", false, true, null, 14, "Create new object")) OpenCreateMenu(ui, addRect.X, addRect.Bottom + 2);
        var searchRect = new RectF(addRect.Right + 6, tb.Center.Y - 12, MathF.Max(60, tb.Right - addRect.Right - 12), 24);
        ui.SearchField("hier_search", searchRect, ref _query, "Search…");

        if (_renamingId != 0 && st.Scene.FindByInstanceId(_renamingId) == null) _renamingId = 0;
        if (_dragGos.Count > 0 && _dragGos.Any(g => g == null || g.Scene != st.Scene)) { _dragGos.Clear(); _dragging = false; _dropMode = DropMode.None; _dropRow = -1; _dropValid = false; }

        BuildRows(st.Scene);
        bool blocked = ui.IsPointerBlockedNow(0, ui.CurrentOwner) || ui.HasPopup;
        var list = new RectF(rect.X, tb.Bottom, rect.W, MathF.Max(10, rect.H - tbH));
        float rowH = 21f * Math.Clamp(t.Density, 0.9f, 1.2f);
        // extra empty strip at the end of the list: while dragging it gives a generous "move to scene root" target
        float contentH = MathF.Max(list.H, _rows.Count * rowH + (_dragging ? 52f : 10f));
        bool filtering = _query.Trim().Length > 0;
        bool listHovered = list.Contains(input.Mouse) && !blocked;
        var font = ui.Fonts.Get(t.BaseFontSize - 2f); float fontSize = font.LogicalSize;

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
        if (_dragging && input.LeftDown && input.Mouse.X >= list.X && input.Mouse.X <= list.Right && input.Mouse.Y >= list.Y - 36f && input.Mouse.Y <= list.Bottom + 36f)
        {
            if (input.Mouse.Y < list.Y + 20f) _scrollY = MathF.Max(0, _scrollY - 7f);
            else if (input.Mouse.Y > list.Bottom - 20f) _scrollY += 7f;
        }

        // ---------------- rows
        ui.PushScroll("hier_list", list, contentH, ref _scrollY);
        float y0 = list.Y + 4f - _scrollY;
        ComputeDrop(list, rowH, y0);
        int hoverRow = !blocked && list.Contains(input.Mouse) ? RowAt(input.Mouse, list, rowH, y0) : -1;

        for (int ri = 0; ri < _rows.Count; ri++)
        {
            var r = _rows[ri]; var go = r.Go;
            float y = y0 + ri * rowH;
            var row = new RectF(list.X, y, MathF.Max(0, list.W - 12), rowH);
            if (row.Bottom < list.Y - 1 || row.Y > list.Bottom + 1) continue;
            ui.RegisterRect("hier.row." + ri, row);

            bool selected = st.Selection.Contains(go);
            bool hover = hoverRow == ri;
            if (selected) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Selection);
            else if (hover) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover);
            if (_dragging && _dropValid && _dropMode == DropMode.Into && _dropRow == ri)
            {
                ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.AccentSoft);
                ui.Renderer.DrawStroke(row.X + 0.5f, row.Y + 0.5f, row.W - 1, row.H - 1, t.Accent, 1.4f, 3f);
            }

            float indent = 6f + r.Depth * 14f; float cy = row.Center.Y;
            var arrowRect = new RectF(row.X + indent, y, 16, rowH);
            if (r.HasChildren)
            {
                bool arrowHover = hover && arrowRect.Contains(input.Mouse);
                if (arrowHover) ui.Renderer.DrawRect(arrowRect.X + 1, cy - 8, 14, 16, t.Pressed, 3f);
                ui.DrawIcon(r.Expanded ? "chevron-down" : "chevron-right", arrowRect.X + 3, cy - 6, 11, arrowHover ? t.Text : t.TextDim);
            }
            float iconX = row.X + indent + 16f; // foldout space is always reserved so icons line up per depth
            ui.DrawIcon(IconFor(go), iconX, cy - 7, 14, !go.ActiveInHierarchy ? t.TextDisabled : (selected ? t.Text : t.TextDim));
            float nameX = iconX + 19f, nameW = MathF.Max(24, row.Right - nameX - 30);
            // per-row visibility toggle on the right edge: open eye = active, struck-through eye = inactive
            var activeRect = new RectF(row.Right - 23f, cy - 11f, 22f, 22f);
            bool eyeHover = hover && activeRect.Contains(input.Mouse);
            Color4 eyeTint = go.ActiveSelf ? (eyeHover ? t.Text : t.TextDim) : (eyeHover ? t.TextDim : t.TextDisabled);
            if (ui.IconButton("hier_active." + ri, activeRect, go.ActiveSelf ? "eye" : "eye-off", false, true, eyeTint, 15, go.ActiveSelf ? "Deactivate object" : "Activate object"))
            {
                go.SetActive(!go.ActiveSelf);
                st.Hint((go.ActiveSelf ? "Activated " : "Deactivated ") + $"'{go.Name}'");
            }
            bool overActive = activeRect.Contains(input.Mouse);

            if (_renamingId == go.InstanceId)
            {
                string val = go.Name;
                var fr = new RectF(nameX - 3, y + 1.5f, MathF.Max(90, row.Right - nameX - 4), rowH - 3);
                ui.TextInput("hier_rename_" + go.InstanceId, fr, val, "", false, true,
                    s => go.Name = s,
                    s => { _renamingId = 0; st.Scene.NotifyHierarchyChanged(); });
                if (ui.Input.KeyPressed(Key.Escape)) _renamingId = 0;
            }
            else
            {
                if (r.MatchLen > 0)
                {
                    float hx = nameX + ui.TextWidth(go.Name[..r.MatchStart], fontSize);
                    float hw = ui.TextWidth(go.Name.Substring(r.MatchStart, r.MatchLen), fontSize);
                    ui.Renderer.DrawRect(hx - 1, y + 3, hw + 2, rowH - 6, t.AccentSoft, 2f);
                }
                ui.Label(go.Name, nameX, cy - font.LineHeight * 0.5f, nameW, !go.ActiveInHierarchy ? t.TextDisabled : t.Text, fontSize);
            }

            // drag & drop indicator: insertion line between rows, outline when dropping into a row
            if (_dragging && _dropValid && _dropRow == ri && _dropMode == DropMode.Before) ui.Renderer.DrawRect(row.X, y - 1, row.W, 2, t.Accent);
            if (_dragging && _dropValid && _dropRow == ri && _dropMode == DropMode.After) ui.Renderer.DrawRect(row.X, y + rowH - 1, row.W, 2, t.Accent);

            // ---------------- mouse interaction
            if (hover && !overActive && _renamingId != go.InstanceId)
            {
                if (input.LeftPressed)
                {
                    if (r.HasChildren && arrowRect.Contains(input.Mouse) && !filtering) _expanded[go.InstanceId] = !r.Expanded;
                    else
                    {
                        bool inSelection = st.Selection.Contains(go);
                        bool alreadySingle = inSelection && st.Selection.Count == 1;
                        _pendingClickSelection = null;
                        if (input.Shift && st.SelectedObject != null) st.SelectRange(go, _rows.Select(x => x.Go).ToList());
                        else if (input.Ctrl) st.ToggleSelect(go);
                        else if (inSelection) _pendingClickSelection = go;   // keep the multi-selection alive so the whole group can be dragged
                        else st.SelectSingle(go);
                        st.SelectedAsset = AssetRef.None;

                        if (st.Selection.Contains(go))
                        {
                            // every top-most selected object travels together
                            _dragGos.Clear(); _dragGos.AddRange(TopMostSelection(st));
                            _dragStart = input.Mouse; _dragging = false;
                            // Unity: clicking the name of the already-selected single object (not part of a double click) renames it
                            _pendingRenameId = alreadySingle && !input.Ctrl && !input.Shift && !input.DoubleClick ? go.InstanceId : 0;
                            if (!alreadySingle) _renamingId = 0;
                        }
                        else { _dragGos.Clear(); _pendingRenameId = 0; }
                    }
                }
                if (input.DoubleClick && !(r.HasChildren && arrowRect.Contains(input.Mouse)))
                {
                    // double click focuses in the scene view; the press that triggered it may still start a drag
                    st.SelectSingle(go); st.SelectedAsset = AssetRef.None; _pendingRenameId = 0; _renamingId = 0; _pendingClickSelection = null;
                    _dragGos.Clear(); _dragGos.Add(go);
                    st.FocusObjectRequested?.Invoke(go);
                }
                if (input.RightPressed) { SelectForMenu(go); OpenObjectMenu(ui, go); }
            }
        }
        ui.PopScroll(ref _scrollY);

        // ---------------- click without drag on the selected row: collapse a multi-selection to it, or start inline rename
        if (!input.LeftDown)
        {
            if (_pendingClickSelection != null && !_dragging)
            {
                st.SelectSingle(_pendingClickSelection); st.SelectedAsset = AssetRef.None;
            }
            _pendingClickSelection = null;
            if (_pendingRenameId != 0)
            {
                if (!_dragging && hoverRow >= 0 && _rows[hoverRow].Go.InstanceId == _pendingRenameId) _renamingId = _pendingRenameId;
                _pendingRenameId = 0;
            }
        }

        // ---------------- blank area: clear selection / create menu
        if (!blocked && list.Contains(input.Mouse) && hoverRow < 0)
        {
            if (input.LeftPressed && !_dragging) { st.ClearSelection(); st.SelectedAsset = AssetRef.None; _renamingId = 0; }
            if (input.RightPressed) OpenCreateMenu(ui, input.Mouse.X, input.Mouse.Y, includePaste: true);
        }

        if (_rows.Count == 0) ui.Label(filtering ? "No objects match the search" : "Scene is empty", list.X + 14, list.Y + 10, 0, t.TextDisabled, fontSize);

        // ---------------- drag & drop state
        if (_dragGos.Count > 0)
        {
            if (input.LeftDown)
            {
                if (!_dragging && (input.Mouse - _dragStart).Length() > 6f) { _dragging = true; _pendingRenameId = 0; _pendingClickSelection = null; }
                if (_dragging)
                {
                    string count = _dragGos.Count > 1 ? $" ({_dragGos.Count} objects)" : "";
                    ui.Tooltip(_dropRow < 0 ? "Drop here to move to scene root" : !_dropValid ? "Cannot drop into itself" : _dropMode == DropMode.Into ? $"Drop into '{_rows[_dropRow].Go.Name}'{count}" : _dropMode == DropMode.Before ? $"Insert before '{_rows[_dropRow].Go.Name}'{count}" : $"Insert after '{_rows[_dropRow].Go.Name}'{count}");
                }
            }
            else
            {
                if (_dragging) CompleteDrop(list, st);
                _dragGos.Clear(); _dragging = false; _dropMode = DropMode.None; _dropRow = -1; _dropValid = false;
            }
        }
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

    private bool HandleKeyboard(UiContext ui, EditorState st)
    {
        var input = ui.Input;
        if (_rows.Count == 0) return false;
        int selIdx = -1;
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].Go == st.SelectedObject) { selIdx = i; break; }
        bool reveal = false;

        if (input.KeyPressed(Key.Up))
        {
            SelectRow(st, selIdx <= 0 ? 0 : selIdx - 1); reveal = true;
        }
        else if (input.KeyPressed(Key.Down))
        {
            SelectRow(st, selIdx < 0 ? 0 : Math.Min(_rows.Count - 1, selIdx + 1)); reveal = true;
        }
        else if (input.KeyPressed(Key.Right) && selIdx >= 0)
        {
            var r = _rows[selIdx];
            if (r.HasChildren && !r.Expanded) { _expanded[r.Go.InstanceId] = true; }
            else if (r.HasChildren && selIdx + 1 < _rows.Count && _rows[selIdx + 1].Depth == r.Depth + 1) { SelectRow(st, selIdx + 1); reveal = true; }
        }
        else if (input.KeyPressed(Key.Left) && selIdx >= 0)
        {
            var r = _rows[selIdx];
            if (r.HasChildren && r.Expanded) { _expanded[r.Go.InstanceId] = false; }
            else if (r.Go.Parent != null) { st.SelectSingle(r.Go.Parent); st.SelectedAsset = AssetRef.None; }
        }
        else if (input.KeyPressed(Key.F2) && st.SelectedObject != null)
        {
            _renamingId = st.SelectedObject.InstanceId; _revealSelected = true;
        }
        else if (input.KeyPressed(Key.Delete))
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
    /// <summary>Selected objects that do not sit underneath another selected object, in visible row order.</summary>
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

    private void ComputeDrop(RectF list, float rowH, float y0)
    {
        _dropMode = DropMode.None; _dropRow = -1; _dropValid = false;
        if (!_dragging || _dragGos.Count == 0) return;
        var m = _app.Ui.Input.Mouse;
        // outside the list (or on the scrollbar column) the drop is only meaningful inside the list rect
        if (m.Y < list.Y || m.Y > list.Bottom || m.X > list.Right - 12f) return;
        int idx = RowAt(m, list, rowH, y0);
        if (idx < 0) return; // empty area below the rows: release moves the selection to the scene root
        var target = _rows[idx].Go;
        if (_dragGos.Contains(target)) return;
        float fy = (m.Y - (y0 + idx * rowH)) / rowH;
        var mode = fy < 0.3f ? DropMode.Before : fy > 0.7f ? DropMode.After : DropMode.Into;
        if (mode == DropMode.Into)
        {
            if (target.IsDescendantOfAny(_dragGos)) return;
        }
        else
        {
            // insertion is relative to the target's parent; that must not be inside the dragged set (cycle)
            var parent = target.Parent;
            if (parent != null && IsDraggedOrDescendant(parent)) return;
            if (target.IsDescendantOfAny(_dragGos)) return;
        }
        _dropMode = mode; _dropRow = idx; _dropValid = true;
    }

    private void CompleteDrop(RectF list, EditorState st)
    {
        if (_dragGos.Count == 0) return;
        for (int i = _dragGos.Count - 1; i >= 0; i--) if (_dragGos[i] == null || _dragGos[i].Scene == null) _dragGos.RemoveAt(i);
        if (_dragGos.Count == 0) return;
        var m = _app.Ui.Input.Mouse;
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
        // dropped on the empty area of the list: move the whole selection to the scene root (end of the list)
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

    private void OpenCreateMenu(UiContext ui, float x, float y, bool includePaste = false)
    {
        var app = _app; var items = new List<UiMenuItem>();
        if (includePaste)
        {
            items.Add(new("Paste", app.PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = app.ClipboardHasObjects });
            items.Add(UiMenuItem.Sep());
        }
        items.Add(new("Create Empty", () => app.CreateEmptyObject()) { Icon = "plus" });
        items.Add(UiMenuItem.Sep());
        items.AddRange(new[]
        {
            new("Cube", () => app.CreatePrimitive(BuiltinMesh.Cube, "Cube")) { Icon = "cube" },
            new("Sphere", () => app.CreatePrimitive(BuiltinMesh.Sphere, "Sphere")) { Icon = "sphere" },
            new("Plane", () => app.CreatePrimitive(BuiltinMesh.Plane, "Plane")) { Icon = "grid" },
            new("Cylinder", () => app.CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder")) { Icon = "cube" },
            new("Cone", () => app.CreatePrimitive(BuiltinMesh.Cone, "Cone")) { Icon = "cube" },
            new("Torus", () => app.CreatePrimitive(BuiltinMesh.Torus, "Torus")) { Icon = "sphere" },
            UiMenuItem.Sep(),
            new("Directional Light", () => app.CreateLight(LightType.Directional)) { Icon = "sun" },
            new("Point Light", () => app.CreateLight(LightType.Point)) { Icon = "light" },
            new("Spot Light", () => app.CreateLight(LightType.Spot)) { Icon = "light" },
            new("Camera", () => app.CreateCameraObject()) { Icon = "camera" },
        });
        // Unity flow: model prefabs are dropped into the scene — here each project model instantiates with its bone hierarchy.
        var models = app.Db?.MainAssets.Where(a => a.Type == AssetType.Model).ToList() ?? new List<AssetInfo>();
        if (models.Count > 0)
        {
            items.Add(UiMenuItem.Sep());
            foreach (var model in models)
            {
                var captured = new AssetRef(model.Guid);
                items.Add(new("Model: " + (string.IsNullOrEmpty(model.Name) ? "Model" : model.Name), () => app.InstantiateModel(captured)) { Icon = "mesh" });
            }
        }
        ui.OpenMenu(x, y, items, 220);
    }

    private void OpenObjectMenu(UiContext ui, GameObject go)
    {
        var app = _app; var st = app.State;
        // creating under a specific object is done from its context menu (Unity flow); the "+" menu always creates at the root
        GameObject Created(GameObject child) { _expanded[go.InstanceId] = true; _renamingId = 0; return child; }
        var items = new List<UiMenuItem>
        {
            new("Cut", app.CutSelection) { Icon = "cut", Shortcut = "Ctrl+X" },
            new("Copy", app.CopySelection) { Icon = "copy", Shortcut = "Ctrl+C" },
            new("Paste", app.PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = app.ClipboardHasObjects },
            UiMenuItem.Sep(),
            new("Rename", () => { _renamingId = go.InstanceId; _revealSelected = true; }) { Icon = "script", Shortcut = "F2" },
            new("Duplicate", app.DuplicateSelection) { Icon = "duplicate", Shortcut = "Ctrl+D" },
            new("Delete", app.DeleteSelection) { Icon = "trash", Shortcut = "Del" },
            UiMenuItem.Sep(),
            new("Create Empty Child", () => Created(app.CreateEmptyObject(go))) { Icon = "plus" },
            new("Create Cube Child", () => Created(app.CreatePrimitive(BuiltinMesh.Cube, "Cube", true, null, true, null, go))) { Icon = "cube" },
            new("Create Sphere Child", () => Created(app.CreatePrimitive(BuiltinMesh.Sphere, "Sphere", true, null, true, null, go))) { Icon = "sphere" },
            new("Create Plane Child", () => Created(app.CreatePrimitive(BuiltinMesh.Plane, "Plane", true, null, true, null, go))) { Icon = "grid" },
            new("Create Cylinder Child", () => Created(app.CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder", true, null, true, null, go))) { Icon = "cube" },
            new("Create Cone Child", () => Created(app.CreatePrimitive(BuiltinMesh.Cone, "Cone", true, null, true, null, go))) { Icon = "cube" },
            new("Create Torus Child", () => Created(app.CreatePrimitive(BuiltinMesh.Torus, "Torus", true, null, true, null, go))) { Icon = "sphere" },
            new("Create Point Light Child", () => Created(app.CreateLight(LightType.Point, go))) { Icon = "light" },
            new("Create Camera Child", () => Created(app.CreateCameraObject(go))) { Icon = "camera" },
            UiMenuItem.Sep(),
            new("Focus in Scene", () => st.FocusObjectRequested?.Invoke(go)) { Icon = "locate", Shortcut = "F" },
            new("Move to Scene Root", () => { if (go.Parent != null) { go.SetParent(null, true); st.Scene.NotifyHierarchyChanged(); } }) { Icon = "move" },
        };
        ui.OpenMenu(ui.Input.Mouse.X, ui.Input.Mouse.Y, items, 244);
    }
}

internal static class HierarchyDropHelpers
{
    /// <summary>True when <paramref name="g"/> is one of <paramref name="set"/> or sits underneath one of them.</summary>
    public static bool IsDescendantOfAny(this GameObject g, List<GameObject> set)
    {
        for (var p = g; p != null; p = p.Parent) if (set.Contains(p)) return true;
        return false;
    }
}
