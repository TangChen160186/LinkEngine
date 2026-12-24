using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Trellis Hierarchy panel: scene tree with expand/collapse arrows, per-row active toggle, search filter, add / context
/// menus, inline rename, keyboard navigation and drag reorder / reparent.
/// </summary>
public sealed class HierarchyPanel : EditorPanel
{
    private sealed class Row
    {
        public GameObject Go; public int Depth; public bool HasChildren; public bool Expanded; public int VisibleIndex;
    }

    private const float ToolbarH = 34f, RowH = 24f;

    private readonly TextField _addSearch;
    private readonly TextField _renameField;
    private readonly HashSet<int> _collapsed = new();
    private readonly List<Row> _rows = new();
    private readonly Dictionary<int, UiRect> _rowRects = new(); // panel-local rects from the last paint
    private UiRect _size, _listRect, _addRect, _clearRect;
    private string _query = "";
    private float _scrollY;
    private bool _rowsDirty = true;
    private bool _suppressClick;

    // inline rename
    private GameObject _renameGo;
    private UiRect _renameRect;

    // drag & drop
    private GameObject _pressGo; private Vector2 _pressPos; private bool _dragging;
    private GameObject _dropTarget; private int _dropMode; // -1 above, +1 below, 0 into
    private int _dropIndex = -1;

    public HierarchyPanel(EditorApplication app) : base(app)
    {
        Name = "hier.root"; Focusable = true; ClipChildren = true;
        _addSearch = new TextField { Name = "hier_search", Placeholder = "Search scene…" };
        _addSearch.Changed = v => { _query = v ?? ""; _rowsDirty = true; _scrollY = 0f; InvalidateLayout(); };
        _renameField = new TextField { Name = "hier_rename", IsVisible = false };
        _renameField.Submitted = s => CommitRename(s);
        AddRange(_addSearch, _renameField);
    }

    protected override void OnLayout(UiRect s)
    {
        _size = s;
        _listRect = new UiRect(0, ToolbarH, s.W, MathF.Max(1f, s.H - ToolbarH));
        Place(_addSearch, s.W - 190f, 4f, 156f, 26f);
        if (_renameGo != null && !_renameRect.IsEmpty) Place(_renameField, _renameRect.X, _renameRect.Y, MathF.Max(80f, _renameRect.W), RowH - 1f);
    }

    private void RebuildRows()
    {
        _rowsDirty = false;
        var scene = St.Scene;
        _rows.Clear();
        if (scene == null) return;
        string q = (_query ?? "").Trim();
        if (q.Length > 0)
        {
            bool HasMatch(GameObject g)
            {
                if (g == null) return false;
                if (g.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                foreach (var c in g.Children) if (HasMatch(c)) return true;
                return false;
            }
            void WalkFiltered(GameObject go, int depth)
            {
                if (go == null || !HasMatch(go)) return;
                _rows.Add(new Row { Go = go, Depth = depth, HasChildren = go.Children.Count > 0, Expanded = true, VisibleIndex = _rows.Count });
                foreach (var c in go.Children) WalkFiltered(c, depth + 1);
            }
            foreach (var r in scene.RootObjects) WalkFiltered(r, 0);
            return;
        }
        void Walk(GameObject go, int depth)
        {
            if (go == null) return;
            bool collapsed = _collapsed.Contains(go.InstanceId);
            var row = new Row { Go = go, Depth = depth, HasChildren = go.Children.Count > 0, Expanded = !collapsed, VisibleIndex = _rows.Count };
            _rows.Add(row);
            if (collapsed) return;
            foreach (var c in go.Children) Walk(c, depth + 1);
        }
        foreach (var r in scene.RootObjects) Walk(r, 0);
    }

    private float ContentH => _rows.Count * RowH + 8f;
    private float MaxScroll => MathF.Max(0f, ContentH - _listRect.H);

    private string IconFor(GameObject go)
    {
        if (go == null) return "component";
        if (go.GetComponent<Camera>() != null) return "camera";
        if (go.GetComponent<Light>() != null) return "light";
        if (go.GetComponent<SkinnedMeshRenderer>() != null) return "mesh";
        if (go.GetComponent<MeshRenderer>() != null) return "cube";
        if (go.GetComponent<PlayerController>() != null || go.GetComponent<FirstPersonController>() != null) return "gameplay";
        return "component";
    }

    private UiRect EyeRect(Row row)
    {
        var rr = _rowRects.TryGetValue(row.VisibleIndex, out var r) ? r : UiRect.Empty;
        return new UiRect(rr.Right - 26f, rr.Y, 22f, RowH);
    }

    protected override void OnPaintPanel(UiPainter p)
    {
        RebuildRows();
        var st = St; var t = T; float W = _size.W, H = _size.H;
        p.FillRect(Bounds, t.PanelBg);
        // toolbar
        p.FillRect(new UiRect(Bounds.X, Bounds.Y, W, ToolbarH), t.PanelAlt);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + ToolbarH - 1f, W, 1f), t.Border);
        _listRect = new UiRect(0, ToolbarH, W, MathF.Max(1f, H - ToolbarH));
        _addRect = new UiRect(6f, 4f, 26f, 26f);
        _clearRect = new UiRect(W - 28f, 7f, 20f, 20f);
        {
            var ar = _addRect.Offset(Bounds.X, Bounds.Y);
            bool hover = HoverLocal(_addRect);
            if (hover) p.FillRect(ar, t.Hover, 4f);
            p.DrawIcon("plus", ar.X + 5f, ar.Center.Y - 8f, 16f, hover ? t.Text : t.TextDim);
            PublishRegion("hier_add", ar);
        }
        if (_query.Length > 0)
        {
            var cr = _clearRect.Offset(Bounds.X, Bounds.Y);
            bool hover = HoverLocal(_clearRect);
            if (hover) p.FillRect(cr, t.Hover, 4f);
            p.DrawIcon("close", cr.X + 4f, cr.Y + 4f, 12f, hover ? t.Text : t.TextDim);
            PublishRegion("hier_search_clear", cr);
        }

        // list
        var list = _listRect;
        var listWorld = new UiRect(Bounds.X + list.X, Bounds.Y + list.Y, list.W, list.H);
        PublishRegion("hier_list", listWorld);
        _scrollY = Math.Clamp(_scrollY, 0f, MaxScroll);
        p.PushClip(listWorld);
        _rowRects.Clear();
        if (st.Scene == null || _rows.Count == 0)
        {
            p.Label(st.Scene == null ? "No scene open" : _rows.Count == 0 && _query.Length > 0 ? "No matches" : "Scene is empty", listWorld.X + 14f, listWorld.Y + 12f, MathF.Max(40f, W - 20f), t.TextDisabled, t.SmallFontSize + 1f);
        }
        var pointer = Ui.PointerPosition - new Vector2(Bounds.X, Bounds.Y); var pointerWorld = Ui.PointerPosition;
        bool blocked = Ui.HasBlockingOverlay;
        float y = list.Y + 4f - _scrollY;
        var sel = st.Selection;
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i]; var go = row.Go;
            var local = new UiRect(0f, y, W - 8f, RowH);
            if (y + RowH >= list.Y - 1f && y <= list.Bottom + 1f)
            {
                _rowRects[row.VisibleIndex] = local;
                var wr = local.Offset(Bounds.X, Bounds.Y);
                bool selected = sel.Contains(go);
                bool hover = !blocked && local.Contains(pointer) && _dragging == false;
                if (selected) p.FillRect(wr, t.Selection, 4f);
                else if (hover || (st.SelectedAsset.IsEmpty && ReferenceEquals(st.SelectedObject, go) && selected)) p.FillRect(wr, t.Hover.WithAlpha(hover ? 0.9f : 0.6f), 4f);
                float cy = wr.Center.Y;
                float ax = 6f + row.Depth * 14f;
                if (row.HasChildren && _query.Length == 0)
                    p.DrawIcon(row.Expanded ? "chevron-down" : "chevron-right", wr.X + ax, cy - 6f, 12f, t.TextDim);
                p.DrawIcon(IconFor(go), wr.X + ax + 15f, cy - 7f, 14f, go.ActiveInHierarchy ? (st.SelectedAsset.IsEmpty ? t.TextDim : t.TextDim) : t.TextDisabled);
                float nameX = wr.X + ax + 34f;
                // eye / active toggle
                var eyeLocal = new UiRect(local.Right - 26f, y, 22f, RowH);
                var eyeWorld = eyeLocal.Offset(Bounds.X, Bounds.Y);
                bool eyeHover = !blocked && eyeLocal.Contains(pointer);
                if (eyeHover) p.FillRect(eyeWorld, t.Pressed, 4f);
                p.DrawIcon(go.ActiveSelf ? "eye" : "eye-off", eyeWorld.X + 4f, cy - 6.5f, 13f, go.ActiveSelf ? (eyeHover ? t.Text : t.TextDim) : t.TextDisabled);
                bool renaming = ReferenceEquals(_renameGo, go);
                if (!renaming)
                    p.Label(go.Name, nameX, CY(cy, t.BaseFontSize - 1f, selected), MathF.Max(10f, eyeWorld.X - nameX - 4f), selected ? t.Text : (go.ActiveInHierarchy ? t.Text : t.TextDisabled), t.BaseFontSize - 1f, selected);
                PublishRegion("hier.row." + row.VisibleIndex, wr);
                PublishRegion("hier_active." + row.VisibleIndex, eyeWorld);
                if (selected && st.Selection.Count > 1 && ReferenceEquals(st.SelectedObject, go)) { }
            }
            y += RowH;
        }
        // drop indicator
        if (_dragging && _dropIndex >= 0 && _dropIndex < _rows.Count)
        {
            var row = _rows[_dropIndex];
            if (_rowRects.TryGetValue(row.VisibleIndex, out var rr))
            {
                var wr = rr.Offset(Bounds.X, Bounds.Y);
                if (_dropMode == 0) p.StrokeRect(wr.Inset(0.5f), t.Accent, 1.5f, 4f);
                else
                {
                    float ly = _dropMode < 0 ? wr.Y - 1f : wr.Bottom - 1f;
                    p.FillRect(new UiRect(wr.X + 10f, ly, MathF.Max(10f, wr.W - 14f), 2f), t.Accent, 1f);
                    p.Circle(wr.X + 10f, ly + 1f, 3f, t.Accent);
                }
            }
        }
        else if (_dragging && _dropIndex == -1 && pointer.Y >= list.Y && pointer.Y <= list.Bottom)
        {
            p.FillRect(new UiRect(listWorld.X + 10f, listWorld.Bottom - 4f, MathF.Max(10f, W - 24f), 2f), t.Accent, 1f);
        }
        p.PopClip();
        // scrollbar
        if (MaxScroll > 0.5f)
        {
            float vh = listWorld.H;
            float contentH = ContentH;
            float thumbH = MathF.Max(24f, vh * (vh / contentH));
            float ty = listWorld.Y + (vh - thumbH) * (_scrollY / MaxScroll);
            p.FillRect(new UiRect(listWorld.Right - 7f, listWorld.Y, 5f, vh), t.ScrollTrack, 2.5f);
            p.FillRect(new UiRect(listWorld.Right - 7f, ty, 5f, thumbH), t.ScrollThumb, 2.5f);
        }
    }

    private int RowAt(Vector2 local)
    {
        for (int i = 0; i < _rows.Count; i++) if (_rowRects.TryGetValue(_rows[i].VisibleIndex, out var r) && r.Contains(local)) return i;
        return -1;
    }

    // ================================================================ menus
    private void OpenCreateMenu(Vector2 localAnchor, GameObject parent)
    {
        var items = new List<MenuItemModel>
        {
            new("Create Empty", () => CreateChild(parent, null)) { Icon = "plus" },
            new("Cube", () => CreateChild(parent, BuiltinMesh.Cube)) { Icon = "cube" },
            new("Sphere", () => CreateChild(parent, BuiltinMesh.Sphere)) { Icon = "sphere" },
            new("Plane", () => CreateChild(parent, BuiltinMesh.Plane)) { Icon = "grid" },
            new("Cylinder", () => CreateChild(parent, BuiltinMesh.Cylinder)) { Icon = "cube" },
            MenuItemModel.Sep(),
            new("Directional Light", () => CreateChild(parent, BuiltinMesh.Cube, LightType.Directional)) { Icon = "sun" },
            new("Point Light", () => CreateChild(parent, BuiltinMesh.Cube, LightType.Point)) { Icon = "light" },
            new("Camera", () => CreateChild(parent, BuiltinMesh.Cube, null, true)) { Icon = "camera" },
        };
        var worldAnchor = new UiRect(Bounds.X + localAnchor.X, Bounds.Y + localAnchor.Y, 0, 0);
        MenuPopup.Show(Ui, worldAnchor, items, 210f, "menuitem.");
    }

    private void CreateChild(GameObject parent, BuiltinMesh? mesh, LightType? light = null, bool camera = false)
    {
        GameObject go;
        if (light.HasValue) go = App.CreateLight(light.Value, parent);
        else if (camera) go = App.CreateCameraObject(parent);
        else if (mesh.HasValue) go = App.CreatePrimitive(mesh.Value, mesh.Value.ToString(), parent: parent);
        else go = App.CreateEmptyObject(parent);
        if (parent != null)
        {
            _collapsed.Remove(parent.InstanceId);
            go.LocalPosition = Vector3.Zero;
        }
        St.Scene?.NotifyHierarchyChanged();
        _rowsDirty = true;
        App.RefreshProjectAndInspector();
    }

    private void OpenRowMenu(Vector2 pointerWorld, GameObject go)
    {
        GameObject Created(GameObject child) { _collapsed.Remove(go.InstanceId); _rowsDirty = true; return child; }
        var items = new List<MenuItemModel>
        {
            new("Cut", App.CutSelection) { Icon = "cut", Shortcut = "Ctrl+X" },
            new("Copy", App.CopySelection) { Icon = "copy", Shortcut = "Ctrl+C" },
            new("Paste", App.PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = App.ClipboardHasObjects },
            MenuItemModel.Sep(),
            new("Rename", () => BeginRename(go)) { Icon = "script", Shortcut = "F2" },
            new("Duplicate", App.DuplicateSelection) { Icon = "duplicate", Shortcut = "Ctrl+D" },
            new("Delete", App.DeleteSelection) { Icon = "trash", Shortcut = "Del" },
            MenuItemModel.Sep(),
            new("Create Empty Child", () => Created(App.CreateEmptyObject(go))) { Icon = "plus" },
            new("Create Cube Child", () => Created(App.CreatePrimitive(BuiltinMesh.Cube, "Cube", true, null, true, null, go))) { Icon = "cube" },
            new("Create Sphere Child", () => Created(App.CreatePrimitive(BuiltinMesh.Sphere, "Sphere", true, null, true, null, go))) { Icon = "sphere" },
            new("Create Plane Child", () => Created(App.CreatePrimitive(BuiltinMesh.Plane, "Plane", true, null, true, null, go))) { Icon = "grid" },
            new("Create Cylinder Child", () => Created(App.CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder", true, null, true, null, go))) { Icon = "cube" },
            new("Create Cone Child", () => Created(App.CreatePrimitive(BuiltinMesh.Cone, "Cone", true, null, true, null, go))) { Icon = "cube" },
            new("Create Torus Child", () => Created(App.CreatePrimitive(BuiltinMesh.Torus, "Torus", true, null, true, null, go))) { Icon = "sphere" },
            new("Create Point Light Child", () => Created(App.CreateLight(LightType.Point, go))) { Icon = "light" },
            new("Create Camera Child", () => Created(App.CreateCameraObject(go))) { Icon = "camera" },
            MenuItemModel.Sep(),
            new("Focus in Scene", () => St.FocusObjectRequested?.Invoke(go)) { Icon = "locate", Shortcut = "F" },
            new("Move to Scene Root", () => { if (go.Parent != null) { go.SetParent(null, true); St.Scene?.NotifyHierarchyChanged(); _rowsDirty = true; } }) { Icon = "move" },
        };
        MenuPopup.ShowAtPointer(Ui, items, 244f, "menuitem.");
    }

    // ================================================================ inline rename
    private void BeginRename(GameObject go)
    {
        if (go == null) return;
        _renameGo = go;
        if (_rowRects.TryGetValue(FindRowIndex(go), out var rr)) _renameRect = new UiRect(rr.X + 24f, rr.Y, rr.W - 56f, RowH);
        else _renameRect = new UiRect(20f, ToolbarH, _size.W - 60f, RowH);
        _renameField.IsVisible = true; _renameField.Text = go.Name;
        InvalidateLayout();
        _renameField.Focus(); _renameField.FocusAndSelectAll();
    }

    private int FindRowIndex(GameObject go)
    {
        for (int i = 0; i < _rows.Count; i++) if (ReferenceEquals(_rows[i].Go, go)) return _rows[i].VisibleIndex;
        return -1;
    }

    private void CommitRename(string newName)
    {
        var go = _renameGo;
        _renameGo = null; _renameField.IsVisible = false;
        _renameField.Blur();
        if (go != null)
        {
            string n = (newName ?? "").Trim();
            if (n.Length > 0 && n != go.Name) { go.Name = n; St.Scene?.NotifyHierarchyChanged(); St.Hint($"Renamed to '{n}'"); }
            _rowsDirty = true; InvalidateLayout();
        }
    }

    public override void OnTick(float dt)
    {
        if (_renameGo != null && !_renameField.IsFocused) CommitRename(_renameField.Text);
    }

    // ================================================================ pointer input
    public override void OnClick(PointerEvent e)
    {
        if (_suppressClick) { _suppressClick = false; e.Handle(); return; }
        var lm = LocalPoint(e);
        if (lm.Y < ToolbarH)
        {
            if (_addRect.Contains(lm)) { OpenCreateMenu(new Vector2(_addRect.X, _addRect.Bottom + 2f), null); e.Handle(); }
            else if (_query.Length > 0 && _clearRect.Contains(lm)) { _query = ""; _addSearch.Text = ""; _rowsDirty = true; _scrollY = 0f; InvalidateLayout(); e.Handle(); }
            return;
        }
        if (!_listRect.Contains(lm)) return;
        if (_rowsDirty) RebuildRows();
        int ri = RowAt(lm);
        if (ri < 0)
        {
            if (!e.HasCtrl && !e.HasShift) { St.ClearSelection(); St.SelectedAsset = AssetRef.None; }
            e.Handle(); return;
        }
        var row = _rows[ri]; var go = row.Go; var st = St;
        // arrow hit toggles expansion
        float arrowX = 6f + row.Depth * 14f;
        if (row.HasChildren && _query.Length == 0 && lm.X >= arrowX - 2f && lm.X <= arrowX + 16f)
        {
            if (!_collapsed.Remove(go.InstanceId)) _collapsed.Add(go.InstanceId);
            _rowsDirty = true; e.Handle(); return;
        }
        var eye = EyeRect(row);
        if (eye.Contains(lm))
        {
            go.SetActive(!go.ActiveSelf); st.Hint($"{go.Name}: {(go.ActiveSelf ? "active" : "inactive")}");
            _rowsDirty = true; e.Handle(); return;
        }
        if (e.HasCtrl) { st.ToggleSelect(go); st.SelectedAsset = AssetRef.None; e.Handle(); return; }
        if (e.HasShift) { st.SelectRange(go, _rows.Select(r => r.Go).ToList()); st.SelectedAsset = AssetRef.None; e.Handle(); return; }
        bool alreadySingle = st.Selection.Count == 1 && ReferenceEquals(st.SelectedObject, go);
        if (!alreadySingle) { st.SelectSingle(go); st.SelectedAsset = AssetRef.None; e.Handle(); return; }
        // second click on the sole selected row starts inline rename
        BeginRename(go); e.Handle();
    }

    public override void OnDoubleClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        if (_renameGo != null) return;
        int ri = RowAt(lm); if (ri < 0) return;
        var row = _rows[ri];
        if (row.HasChildren && _query.Length == 0) { if (!_collapsed.Remove(row.Go.InstanceId)) _collapsed.Add(row.Go.InstanceId); _rowsDirty = true; }
    }

    public override void OnRightClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        if (!_listRect.Contains(lm) || lm.Y < ToolbarH) return;
        if (_rowsDirty) RebuildRows();
        int ri = RowAt(lm); if (ri < 0) return;
        var go = _rows[ri].Go;
        if (!St.Selection.Contains(go)) { St.SelectSingle(go); St.SelectedAsset = AssetRef.None; }
        OpenRowMenu(e.Position, go);
        e.Handle();
    }

    public override void OnPointerPressed(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        var lm = LocalPoint(e);
        if (!_listRect.Contains(lm)) return;
        if (_rowsDirty) RebuildRows();
        int ri = RowAt(lm); if (ri < 0) return;
        var row = _rows[ri];
        float arrowX = 6f + row.Depth * 14f;
        if (row.HasChildren && _query.Length == 0 && lm.X >= arrowX - 2f && lm.X <= arrowX + 16f) return;
        if (EyeRect(row).Contains(lm)) return;
        _pressGo = row.Go; _pressPos = e.Position; _dragging = false;
    }

    public override void OnPointerMove(PointerEvent e)
    {
        if (_pressGo == null) return;
        if (!_dragging)
        {
            if ((e.Position - _pressPos).Length() < 6f) return;
            _dragging = true; CapturePointer();
        }
        var lm = e.Position - new Vector2(Bounds.X, Bounds.Y);
        int ri = RowAt(lm);
        _dropIndex = ri; _dropMode = 0;
        if (ri >= 0 && _rowRects.TryGetValue(_rows[ri].VisibleIndex, out var rr))
        {
            float rel = (lm.Y - rr.Y) / RowH;
            _dropMode = rel < 0.28f ? -1 : rel > 0.72f ? 1 : 0;
            _dropTarget = _rows[ri].Go;
        }
        else _dropTarget = null;
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (_pressGo == null) return;
        var dragged = _pressGo; _pressGo = null;
        if (!_dragging) return;
        _dragging = false; _suppressClick = true; ReleasePointer();
        var target = _dropTarget; int mode = _dropMode;
        _dropTarget = null; _dropIndex = -1;
        var group = new List<GameObject>();
        var sourceSet = St.Selection.Contains(dragged) ? St.Selection.ToList() : new List<GameObject> { dragged };
        foreach (var g in sourceSet) if (g != null && g.Scene == St.Scene && (target == null || (g != target && !target.IsDescendantOf(g)))) group.Add(g);
        if (group.Count == 0) return;
        var lm = e.Position - new Vector2(Bounds.X, Bounds.Y);
        bool below = target == null && lm.Y > _listRect.Y + _listRect.H - 20f;
        foreach (var g in group)
        {
            if (target != null)
            {
                if (mode == 0) { g.SetParent(target, true); _collapsed.Remove(target.InstanceId); }
                else { g.SetParent(target.Parent, true); g.SetSiblingRelativeTo(target, mode < 0); }
            }
            else
            {
                // dropped on empty list area: move to the scene root (append at the end, or before the first row when above)
                g.SetParent(null, true);
                if (_rows.Count > 0 && lm.Y < _listRect.Y + 12f) g.SetSiblingRelativeTo(_rows[0].Go, true);
            }
        }
        _rowsDirty = true;
        St.Scene?.NotifyHierarchyChanged();
        St.Hint($"Moved {group.Count} object(s)");
    }

    // ================================================================ wheel + keyboard
    public override void OnPointerWheel(WheelEvent e)
    {
        var lm = e.Position - new Vector2(Bounds.X, Bounds.Y);
        if (!_listRect.Contains(lm)) return;
        if (MaxScroll <= 0.01f) return;
        _scrollY = Math.Clamp(_scrollY - e.DeltaY * 42f, 0f, MaxScroll);
        e.Handle();
    }

    public override void OnKeyDown(KeyEvent e)
    {
        if (_rowsDirty) RebuildRows();
        if (_rows.Count == 0 || _renameGo != null) return;
        var sel = St.SelectedObject;
        int idx = sel != null ? _rows.FindIndex(r => ReferenceEquals(r.Go, sel)) : -1;
        switch (e.Key)
        {
            case UiKey.Down: if (idx + 1 < _rows.Count) { SelectRow(idx + 1); e.Handle(); } break;
            case UiKey.Up: if (idx > 0) { SelectRow(idx - 1); e.Handle(); } break;
            case UiKey.Right:
                if (idx >= 0)
                {
                    var row = _rows[idx];
                    if (row.HasChildren && _collapsed.Contains(row.Go.InstanceId)) { _collapsed.Remove(row.Go.InstanceId); _rowsDirty = true; }
                    else if (row.HasChildren && idx + 1 < _rows.Count) SelectRow(idx + 1);
                    e.Handle();
                }
                break;
            case UiKey.Left:
                if (idx >= 0)
                {
                    var row = _rows[idx];
                    if (row.HasChildren && !_collapsed.Contains(row.Go.InstanceId)) { _collapsed.Add(row.Go.InstanceId); _rowsDirty = true; }
                    else if (row.Go.Parent != null) { St.SelectSingle(row.Go.Parent); St.SelectedAsset = AssetRef.None; EnsureVisible(row.Go.Parent); }
                    e.Handle();
                }
                break;
            case UiKey.F2: if (idx >= 0) { BeginRename(_rows[idx].Go); e.Handle(); } break;
        }
    }

    private void SelectRow(int idx)
    {
        var go = _rows[idx].Go;
        St.SelectSingle(go); St.SelectedAsset = AssetRef.None;
        EnsureVisible(go);
    }

    private void EnsureVisible(GameObject go)
    {
        int vi = FindRowIndex(go); if (vi < 0) return;
        float top = 4f + vi * RowH, h = _listRect.H;
        if (top < _scrollY) _scrollY = top;
        else if (top + RowH > _scrollY + h) _scrollY = top + RowH - h;
        _scrollY = Math.Clamp(_scrollY, 0f, MaxScroll);
    }
}
