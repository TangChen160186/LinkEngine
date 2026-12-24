using System.Globalization;
using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.UI.Trellis.Demo;

/// <summary>
/// "Trellis Assets" — a small asset library application built exclusively from Trellis widgets: menu bar with
/// declarative overlay menus, search field, category sidebar, wrap card grid (KeyedList + WrapPanel), inspector with
/// two-way bindings, confirm/about dialogs and keyboard shortcuts.
/// </summary>
public sealed class DemoApp
{
    private readonly UiRuntime _ui;
    private readonly UiTheme _theme;
    private readonly string _state;

    private sealed class AssetItem
    {
        public int Id; public string Name; public string Kind; public string Badge; public string Icon; public UiColor Tint;
        public float SizeKb; public float Rating; public bool Favorite; public string Tags;
    }

    private readonly List<AssetItem> _all = new();
    private readonly List<AssetItem> _filtered = new();
    private AssetItem _selected;
    private string _category = "All";
    private string _sort = "Name";
    private int _nextId = 1;
    private string _status = "Ready";
    private string _query = "";
    private bool _dirtyFilter = true;

    public UiTheme Theme => _theme;

    public DemoApp(UiRuntime ui, string state)
    {
        _ui = ui; _theme = ui.Theme; _state = state ?? "default";
        string[] kinds = { "Model", "Texture", "Material", "Audio", "Script", "Texture", "Material", "Model", "Audio", "Material", "Texture", "Script" };
        string[] names = { "Fox Character", "Stone Bricks Albedo", "Polished Metal", "Footstep Grass", "Player Controller", "Moss Normal Map", "Holo Glass", "Crate Red", "Room Ambience", "Teal Rubber", "Bark Diffuse", "Camera Rig" };
        for (int i = 0; i < 24; i++)
        {
            var kind = kinds[i % kinds.Length];
            _all.Add(new AssetItem
            {
                Id = _nextId++, Name = (i < names.Length ? names[i] : $"{kind} Asset {i + 1:00}"), Kind = kind,
                Badge = kind switch { "Model" => "MODEL", "Texture" => "TEX", "Material" => "MAT", "Audio" => "WAV", _ => "CS" },
                Icon = kind switch { "Model" => "mesh", "Texture" => "texture", "Material" => "material", "Audio" => "play", _ => "script" },
                Tint = kind switch { "Model" => UiColor.FromHex("#48C78E"), "Texture" => UiColor.FromHex("#4A9BFF"), "Material" => UiColor.FromHex("#E7974A"), "Audio" => UiColor.FromHex("#C77DD6"), _ => UiColor.FromHex("#E7B04B") },
                SizeKb = 120f + (i * 197) % 3800, Rating = 2.5f + (i % 6) * 0.5f, Favorite = i % 5 == 0,
                Tags = kind == "Material" ? "pbr, metal, game-ready" : kind == "Texture" ? "2k, seamless" : "imported, verified"
            });
        }
        _selected = _all[1];
        _status = "Selected: " + _selected.Name;
    }

    private float Small => _theme.SmallFontSize;
    private List<AssetItem> Filtered()
    {
        if (!_dirtyFilter) return _filtered;
        _dirtyFilter = false;
        _filtered.Clear();
        string q = (_query ?? "").Trim();
        foreach (var a in _all)
        {
            if (_category == "Favorites" && !a.Favorite) continue;
            if (_category != "All" && _category != "Favorites" && !CategoryMatches(a.Kind, _category)) continue;
            if (q.Length > 0 && a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            _filtered.Add(a);
        }
        _filtered.Sort((a, b) => _sort == "Size" ? b.SizeKb.CompareTo(a.SizeKb) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return _filtered;
    }

    private static bool CategoryMatches(string kind, string category)
        => category switch { "Models" => kind == "Model", "Textures" => kind == "Texture", "Materials" => kind == "Material", "Audio" => kind == "Audio", "Scripts" => kind == "Script", _ => true };

    private void SetStatus(string s) => _status = s;

    private void Dirty() { _dirtyFilter = true; _ui.InvalidateLayout(); }

    // ================================================================ build
    public void Build()
    {
        var ui = _ui; var t = _theme;
        var root = new StackPanel(UiOrientation.Vertical) { Name = "demo.root", Background = t.WindowBg };
        ui.Root.Add(root);

        // ---- menu bar
        var menuBar = new StackPanel(UiOrientation.Horizontal, 2) { Height = 34, Padding = new UiEdges(12, 0), Background = t.ToolbarBg };
        root.Add(menuBar);
        menuBar.Add(new Label("Trellis Assets", t.BaseFontSize, t.Text, bold: true) { VAlign = UiAlign.Center, Margin = new UiEdges(0, 0, 14, 0) });
        var fileButton = MenuButton(menuBar, "File", OpenFileMenu);
        var editButton = MenuButton(menuBar, "Edit", b => OpenEditMenu(b));
        var viewButton = MenuButton(menuBar, "View", b => OpenViewMenu(b));
        MenuButton(menuBar, "Help", b => OpenHelpMenu(b));
        menuBar.Add(new Label("") { Width = Length.Fill() });

        // ---- toolbar: search + actions
        var toolbar = new StackPanel(UiOrientation.Horizontal, 8) { Height = 46, Padding = new UiEdges(14, 0), Background = t.PanelBg };
        root.Add(toolbar);
        var search = new TextField { Width = 280, Placeholder = "Search assets…", Name = "demo.search", VAlign = UiAlign.Center };
        search.Changed = v => { _query = v; Dirty(); };
        search.BindText(() => _query, v => { _query = v; Dirty(); });
        toolbar.Add(search);
        toolbar.Add(new Label("") { Width = Length.Fill() });
        var newBtn = new Button("New Asset", NewAsset, ButtonVariant.Primary, "plus") { Name = "demo.new", VAlign = UiAlign.Center };
        var dupBtn = new Button("Duplicate", DuplicateSelected, ButtonVariant.Default, "duplicate") { Name = "demo.duplicate", VAlign = UiAlign.Center };
        var delBtn = new Button("Delete", RequestDelete, ButtonVariant.Danger, "trash") { Name = "demo.delete", VAlign = UiAlign.Center };
        delBtn.BindEnabled(() => _selected != null);
        dupBtn.BindEnabled(() => _selected != null);
        toolbar.Add(newBtn); toolbar.Add(dupBtn); toolbar.Add(delBtn);

        // ---- body
        var body = new StackPanel(UiOrientation.Horizontal) { Height = Length.Fill() };
        root.Add(body);

        // sidebar
        var side = new StackPanel(UiOrientation.Vertical, 4) { Width = 190, Padding = new UiEdges(12, 12), Background = t.PanelAlt };
        body.Add(side);
        side.Add(new Label("LIBRARY", Small, t.TextDim, bold: true) { Margin = new UiEdges(6, 4, 0, 4) });
        foreach (var cat in new[] { "All", "Models", "Textures", "Materials", "Audio", "Scripts", "Favorites" })
        {
            string captured = cat;
            var row = new CategoryRow(cat, t) { Height = 30 };
            row.Clicked = () => { _category = captured; _dirtyFilter = true; _ui.InvalidateLayout(); SetStatus("Category: " + captured); };
            row.AddBinding(() => row.Active = _category == captured);
            side.Add(row);
        }
        side.Add(new Label("") { Height = Length.Fill() });
        side.Add(new Label("Library usage", Small - 1f, t.TextDim));
        var usage = new ProgressBar { Height = 6, Margin = new UiEdges(0, 2, 0, 6) };
        usage.AddBinding(() => { float totalMb = 0f; foreach (var a in _all) totalMb += a.SizeKb / 1024f; usage.Value01 = Math.Clamp(totalMb / 96f, 0f, 1f); });
        side.Add(usage);
        var usageLabel = new Label("usage.text", Small - 1f, t.TextDisabled, mono: true) { Text = "" };
        usageLabel.BindText(() => { float totalMb = 0f; foreach (var a in _all) totalMb += a.SizeKb / 1024f; return $"{totalMb:0.0} / 96 MB · {_all.Count} assets"; });
        side.Add(usageLabel);

        // center: wrap grid in scroll view
        var center = new StackPanel(UiOrientation.Vertical) { Width = Length.Fill(), Height = Length.Fill(), Background = t.PanelBg };
        body.Add(center);
        var centerHeader = new StackPanel(UiOrientation.Horizontal, 8) { Height = 36, Padding = new UiEdges(14, 0) };
        center.Add(centerHeader);
        var crumbs = new Label("demo.crumbs", Small + 1f, t.Text, bold: true) { VAlign = UiAlign.Center, Width = Length.Fill() };
        crumbs.BindText(() => "Assets / " + _category + (_query.Length > 0 ? $"  ·  search “{_query}”" : ""));
        centerHeader.Add(crumbs);
        var sortBtn = new Button("Sort: Name", null, ButtonVariant.Flat, "grid") { Name = "demo.sort", VAlign = UiAlign.Center };
        sortBtn.Clicked = () => { _sort = _sort == "Name" ? "Size" : "Name"; sortBtn.Text = "Sort: " + _sort; _dirtyFilter = true; _ui.InvalidateLayout(); };
        centerHeader.Add(sortBtn);
        var gridScroll = new ScrollView { Width = Length.Fill(), Height = Length.Fill() };
        center.Add(gridScroll);
        var wrap = new WrapPanel { Spacing = 12, LineSpacing = 12, Padding = new UiEdges(14, 10) };
        var grid = new KeyedWrap<AssetItem>(a => a.Id, a => new AssetCard(a, () => ReferenceEquals(_selected, a), SelectAsset)) { Name = "demo.grid" };
        grid.BindItems(Filtered);
        wrap.Add(grid);
        gridScroll.Content = wrap;

        // right: inspector
        var inspector = new StackPanel(UiOrientation.Vertical, 10) { Width = 286, Padding = new UiEdges(16, 14), Background = t.PanelBg };
        body.Add(inspector);
        inspector.Add(new Label("INSPECTOR", Small, t.TextDim, bold: true));
        var nameLabel = new Label("insp.name", t.BaseFontSize + 1f, t.Text, bold: true) { Ellipsis = true };
        nameLabel.BindText(() => _selected?.Name ?? "Nothing selected");
        inspector.Add(nameLabel);
        var kindLabel = new Label("insp.kind", Small, t.Accent, bold: true);
        kindLabel.BindText(() => _selected != null ? _selected.Kind + "  ·  " + _selected.Badge : "—");
        inspector.Add(kindLabel);
        inspector.Add(new Panel { Height = 1, Background = t.Border, Margin = new UiEdges(0, 2) });
        inspector.Add(FieldRow("Size", LabelBound("insp.size", () => _selected != null ? _selected.SizeKb.ToString("N0", CultureInfo.InvariantCulture) + " KB" : "—", t)));
        inspector.Add(FieldRow("Tags", LabelBound("insp.tags", () => _selected?.Tags ?? "—", t)));
        inspector.Add(FieldRow("Rating", LabelBound("insp.rating", () => _selected != null ? _selected.Rating.ToString("0.0", CultureInfo.InvariantCulture) + " / 5" : "—", t)));
        {
            var fav = new Checkbox("Favorite", false, v => { if (_selected != null) { _selected.Favorite = v; _dirtyFilter = true; _ui.InvalidateLayout(); SetStatus($"{(v ? "Added" : "Removed")} favorite: {_selected.Name}"); } }) { Name = "insp.favorite" };
            fav.BindChecked(() => _selected?.Favorite ?? false, v => { });
            inspector.Add(fav);
        }
        inspector.Add(new Label("") { Height = Length.Fill() });
        var inspButtons = new StackPanel(UiOrientation.Horizontal, 8);
        inspector.Add(inspButtons);
        inspButtons.Add(new Button("Duplicate", DuplicateSelected, ButtonVariant.Default, "duplicate") { Name = "insp.duplicate" });
        inspButtons.Add(new Button("Delete…", RequestDelete, ButtonVariant.Danger, "trash") { Name = "insp.delete" });

        // ---- status bar
        var status = new StackPanel(UiOrientation.Horizontal, 12) { Height = 26, Padding = new UiEdges(12, 0), Background = t.ToolbarBg };
        root.Add(status);
        var statusLabel = new Label("demo.status", Small - 1f, t.TextDim) { Width = Length.Fill(), VAlign = UiAlign.Center, Ellipsis = true };
        statusLabel.BindText(() => _status);
        status.Add(statusLabel);
        var statusRight = new Label("demo.count", Small - 1f, t.TextDisabled, mono: true) { Width = 280, Align = 2, VAlign = UiAlign.Center };
        statusRight.BindText(() => { int n = Filtered().Count; return $"{n} of {_all.Count} assets · Ctrl+N · Ctrl+D · Del"; });
        status.Add(statusRight);

        // ---- keyboard shortcuts (global scope, suppressed while editing / when a modal or menu is open)
        bool Free() => !_ui.IsEditing && !_ui.HasBlockingOverlay;
        _ui.AddShortcut(UiKey.N, UiModifiers.Ctrl, NewAsset, Free);
        _ui.AddShortcut(UiKey.D, UiModifiers.Ctrl, DuplicateSelected, Free);
        _ui.AddShortcut(UiKey.Delete, UiModifiers.None, RequestDelete, Free);

        // ---- startup states
        if (_state == "menu") OpenFileMenu(fileButton);
        else if (_state == "delete") { SelectAsset(_selected); RequestDelete(); }
        else if (_state == "about") OpenAbout();
    }

    private static Button MenuButton(StackPanel bar, string title, Action<Button> onClick)
    {
        var b = new Button(title, null, ButtonVariant.Flat) { Name = "menubar." + title, VAlign = UiAlign.Center, FontSize = 13.5f };
        b.Clicked = () => onClick(b);
        bar.Add(b);
        return b;
    }

    private StackPanel FieldRow(string label, Widget value)
    {
        var row = new StackPanel(UiOrientation.Horizontal, 8) { Height = 22 };
        row.Add(new Label(label, 13f) { TextColor = _theme.TextDim, VAlign = UiAlign.Center, Width = 64 });
        row.Add(value);
        return row;
    }

    private static Label LabelBound(string name, Func<string> text, UiTheme t)
    {
        var l = new Label(name, t.SmallFontSize + 1f, t.Text) { Width = Length.Fill(), VAlign = UiAlign.Center, Ellipsis = true };
        l.BindText(text);
        return l;
    }

    // ================================================================ actions
    private void SelectAsset(AssetItem a) { _selected = a; SetStatus("Selected: " + a.Name); }

    private void NewAsset()
    {
        var a = new AssetItem { Id = _nextId++, Name = $"New Material {_nextId:00}", Kind = "Material", Badge = "MAT", Icon = "material", Tint = UiColor.FromHex("#E7974A"), SizeKb = 48f, Rating = 3f, Tags = "new" };
        _all.Insert(0, a); _selected = a; _category = "All"; _query = ""; Dirty();
        SetStatus("Created " + a.Name);
    }

    private void DuplicateSelected()
    {
        if (_selected == null) return;
        var a = new AssetItem { Id = _nextId++, Name = _selected.Name + " Copy", Kind = _selected.Kind, Badge = _selected.Badge, Icon = _selected.Icon, Tint = _selected.Tint, SizeKb = _selected.SizeKb, Rating = _selected.Rating, Favorite = _selected.Favorite, Tags = _selected.Tags };
        _all.Add(a); _selected = a; Dirty(); SetStatus("Duplicated: " + a.Name);
    }

    private void RequestDelete()
    {
        if (_selected == null) return;
        var target = _selected;
        Dialogs.Confirm(_ui, "Delete asset?", $"“{target.Name}” will be removed from the library. This cannot be undone.", "Delete", "Cancel",
            () => { _all.Remove(target); _selected = _all.Count > 0 ? _all[0] : null; Dirty(); SetStatus("Deleted: " + target.Name); },
            () => SetStatus("Delete cancelled"), 400f, "dialog.delete", "dialog.cancel");
    }

    private void OpenFileMenu(Button anchor)
    {
        var items = new List<MenuItemModel>
        {
            new("New Asset", NewAsset) { Icon = "plus", Shortcut = "Ctrl+N" },
            new("Duplicate", DuplicateSelected) { Icon = "duplicate", Shortcut = "Ctrl+D", Enabled = _selected != null },
            MenuItemModel.Sep(),
            new("Delete…", RequestDelete) { Icon = "trash", Shortcut = "Del", Enabled = _selected != null },
            MenuItemModel.Sep(),
            new("Exit", () => { _ui.Overlay.CloseAll(); SetStatus("Exit requested"); }) { Icon = "close" },
        };
        ShowMenu(anchor, items);
    }

    private void OpenEditMenu(Button anchor)
    {
        ShowMenu(anchor, new List<MenuItemModel>
        {
            new("New Asset", NewAsset) { Icon = "plus", Shortcut = "Ctrl+N" },
            new("Duplicate Selected", DuplicateSelected) { Icon = "duplicate", Shortcut = "Ctrl+D", Enabled = _selected != null },
            new("Toggle Favorite", () => { if (_selected != null) { _selected.Favorite = !_selected.Favorite; _dirtyFilter = true; _ui.InvalidateLayout(); } }) { Icon = "check" },
        });
    }

    private void OpenViewMenu(Button anchor)
    {
        var items = new List<MenuItemModel>();
        foreach (var c in new[] { "All", "Models", "Textures", "Materials", "Audio", "Scripts", "Favorites" })
        {
            string captured = c;
            items.Add(new MenuItemModel(captured, () => { _category = captured; _dirtyFilter = true; _ui.InvalidateLayout(); SetStatus("Category: " + captured); }) { Checked = () => _category == captured });
        }
        ShowMenu(anchor, items);
    }

    private void OpenHelpMenu(Button anchor)
    {
        ShowMenu(anchor, new List<MenuItemModel>
        {
            new("About Trellis Assets", OpenAbout) { Icon = "info" },
            new("Keyboard Shortcuts", () => Dialogs.Alert(_ui, "Shortcuts", "Ctrl+N — new asset\nCtrl+D — duplicate selected\nDelete — delete selected\nEsc — close menus and dialogs", "OK")) { Icon = "info" },
        });
    }

    private void OpenAbout()
    {
        Dialogs.Alert(_ui, "About Trellis Assets", "A sample asset library built entirely with the Trellis retained UI framework: persistent widgets, pull bindings, keyed list reconciliation, overlay menus and modal dialogs.", "OK");
    }

    private void ShowMenu(Button anchor, List<MenuItemModel> items)
    {
        _ui.Overlay.Show(new MenuList(items, 236f, "menuitem."), new OverlayOptions { Kind = OverlayKind.Dismissable, Anchor = anchor, Gap = 2f, Flip = false, ClampToViewport = true, AutoFocus = true });
    }

    // ================================================================ custom widgets
    private sealed class CategoryRow : Widget
    {
        private readonly UiTheme _theme; private float _hoverT;
        public Action Clicked;
        public bool Active;
        public CategoryRow(string text, UiTheme theme) { Text = text; _theme = theme; Name = "cat." + text; }
        public string Text { get; }
        public override void OnTick(float dt) => _hoverT = Anim.Approach(_hoverT, IsHovered ? 1f : 0f, dt, 16f);
        protected override Vector2 MeasureCore(BoxConstraints c) => new(160f, 30f);
        protected override void OnPaint(UiPainter p)
        {
            var t = _theme;
            if (Active) p.FillRect(Bounds, t.Selection, 5f);
            else if (_hoverT > 0.01f) p.FillRect(Bounds, t.Hover.WithAlpha(t.Hover.A * _hoverT), 5f);
            if (Active) p.FillRect(new UiRect(Bounds.X, Bounds.Y + 5f, 2.5f, Bounds.H - 10f), t.Accent, 1.25f);
            p.Label(Text, Bounds.X + 12f, p.TextCenterY(Bounds.Center.Y, t.SmallFontSize + 1f, Active), Bounds.W - 16f, Active ? t.Text : t.TextDim, t.SmallFontSize + 1f, Active);
        }
        public override void OnClick(PointerEvent e) { Clicked?.Invoke(); e.Handle(); }
    }

    private sealed class AssetCard : Widget
    {
        private readonly AssetItem _item; private readonly Func<bool> _isSelected; private readonly Action<AssetItem> _onSelect;
        private float _hoverT;
        public AssetCard(AssetItem item, Func<bool> isSelected, Action<AssetItem> onSelect)
        { _item = item; _isSelected = isSelected; _onSelect = onSelect; Name = "card." + item.Id; Width = 150; Height = 132; }
        public override void OnTick(float dt) => _hoverT = Anim.Approach(_hoverT, IsHovered ? 1f : 0f, dt, 16f);
        protected override Vector2 MeasureCore(BoxConstraints c) => new(150f, 132f);
        protected override void OnPaint(UiPainter p)
        {
            var t = Ui.Theme; bool sel = _isSelected();
            if (sel) { p.FillRect(Bounds, t.Selection, 7f); p.StrokeRect(Bounds, t.Accent, 1.5f, 7f); }
            else if (_hoverT > 0.01f) { p.FillRect(Bounds, t.Hover.WithAlpha(t.Hover.A * _hoverT), 7f); p.StrokeRect(Bounds, t.BorderStrong.WithAlpha(_hoverT), 1f, 7f); }
            var tr = new UiRect(Bounds.X + (Bounds.W - 72f) * 0.5f, Bounds.Y + 10f, 72f, 72f);
            p.FillRect(tr, t.PanelAlt, 6f);
            p.StrokeRect(tr, t.Border, 1f, 6f);
            p.DrawIcon(_item.Icon, tr.X + 19f, tr.Y + 19f, 34f, _item.Tint);
            float bw = p.TextWidth(_item.Badge, 10f, true) + 10f;
            var br = new UiRect(tr.X + 4f, tr.Bottom - 17f, bw, 14f);
            p.FillRect(br, _item.Tint, 3.5f);
            p.Label(_item.Badge, br.X, br.Y + 1f, br.W, t.InkOn(_item.Tint), 10f, true, false, 1, false);
            if (_item.Favorite) p.DrawIcon("check", tr.Right - 20f, tr.Y + 4f, 14f, UiColor.FromHex("#F0B44C"));
            p.Label(_item.Name, Bounds.X + 6f, Bounds.Y + 92f, Bounds.W - 12f, t.Text, t.SmallFontSize, sel, false, 1);
            p.Label($"{_item.Kind} · {_item.SizeKb:0} KB", Bounds.X + 6f, Bounds.Y + 110f, Bounds.W - 12f, t.TextDim, t.SmallFontSize - 1f, false, false, 1);
        }
        public override void OnClick(PointerEvent e) { _onSelect(_item); e.Handle(); }
    }
}
