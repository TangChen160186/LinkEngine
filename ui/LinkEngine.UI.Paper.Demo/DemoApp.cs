using System.Linq;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper.Demo;

/// <summary>
/// "Paper Assets" — a small asset-library application built exclusively with LinkEngine.UI.Paper. It exercises the
/// framework end to end: menu bar with overlay menus, searchable/wrapping card grid in a scroll container, category
/// sidebar, live inspector bound to the selected asset, confirm/about dialogs, keyboard shortcuts and theme switching.
/// Menus and dialogs are ordinary elements (Backdrop + PopupPanel + MenuItem/Button) declared while state says open.
/// </summary>
public sealed class DemoApp
{
    private sealed class Asset
    {
        public int Id; public string Name; public string Kind; public float SizeKb; public float Rating; public bool Favorite;
        public List<string> Tags = new();
    }

    private enum DialogKind { None, Delete, About }

    private static readonly string[] Kinds = { "Model", "Texture", "Audio", "Script" };
    private static readonly (string Key, string Label, string Icon)[] Categories =
    {
        ("all", "All", "folder"), ("Model", "Models", "mesh"), ("Texture", "Textures", "texture"), ("Audio", "Audio", "gamepad"), ("Script", "Scripts", "script"),
    };
    private const float MenuW = 216f;

    private readonly PaperTheme _dark, _light;
    private readonly List<Asset> _assets = new();
    private readonly string _autoState;
    private bool _autoApplied;
    private int _nextId = 1, _selectedId, _tagSeq = 1;
    private string _query = "", _category = "all", _status = "Ready";
    private bool _favoritesOnly, _sortAsc = true, _isLight;
    private float _scroll;
    private bool _menuOpen; private string _menuKind = "file"; private float _menuX, _menuY;
    private UiRect _fileMenuBounds;
    private DialogKind _dialog;

    public DemoApp(string state = "default")
    {
        _autoState = state ?? "default";
        _dark = PaperTheme.Dark();
        _light = PaperTheme.Light();
        if (_autoState == "light") _isLight = true;
        Seed();
    }

    public PaperTheme Theme => _isLight ? _light : _dark;
    public PaperUi CreateUi(IUiFontProvider fonts) => new(fonts, Theme, BuiltInIcons.EnsureDefault());

    private Asset Selected => _assets.FirstOrDefault(a => a.Id == _selectedId);

    private void Seed()
    {
        AddSeed("Harbor_Crane.fbx", "Model", 2458f, 4.5f, true, "env", "hero");
        AddSeed("StoneWall_Albedo.png", "Texture", 48f, 3.0f, false, "env");
        AddSeed("Wind_Loop.wav", "Audio", 312f, 4.0f, false, "ambient");
        AddSeed("PlayerController.cs", "Script", 12f, 5.0f, true, "gameplay");
        AddSeed("Fox_Scout.fbx", "Model", 864f, 4.2f, false, "character");
        AddSeed("Brick_Normal.png", "Texture", 96f, 2.5f, false, "env");
        AddSeed("Crate_01.fbx", "Model", 128f, 3.6f, true, "prop");
        AddSeed("Footstep_Grass.wav", "Audio", 64f, 4.8f, false, "ambient");
        _selectedId = 1;
    }

    private void AddSeed(string name, string kind, float sizeKb, float rating, bool favorite, params string[] tags)
    {
        var a = new Asset { Id = _nextId++, Name = name, Kind = kind, SizeKb = sizeKb, Rating = rating, Favorite = favorite };
        a.Tags.AddRange(tags);
        _assets.Add(a);
    }

    // ================================================================ frame
    public void Build(PaperUi ui, float deltaTime)
    {
        // scripted initial states for captures (they drive the same state fields the widgets drive)
        if (_autoState == "menu" && !_autoApplied && ui.Time > 0.15f && _fileMenuBounds.W > 0f)
        {
            _menuOpen = true; _menuKind = "file"; _menuX = _fileMenuBounds.X; _menuY = _fileMenuBounds.Bottom + 3f; _autoApplied = true;
        }
        else if (_autoState == "delete" && !_autoApplied && ui.Time > 0.05f) { _dialog = DialogKind.Delete; _autoApplied = true; }
        else if (_autoState == "about" && !_autoApplied && ui.Time > 0.05f) { _dialog = DialogKind.About; _autoApplied = true; }
        else if (_autoState == "light" && !_autoApplied && ui.Time > 0.05f) { _isLight = true; _autoApplied = true; }

        ui.Theme = Theme;
        var t = Theme;

        // keyboard shortcuts read the framework's input device directly
        if (ui.IsKeyPressed(UiKey.Escape))
        {
            if (_menuOpen) { _menuOpen = false; _status = "Menu closed"; }
            else if (_dialog != DialogKind.None) { _dialog = DialogKind.None; _status = "Cancelled"; }
        }
        if (_dialog == DialogKind.None && !ui.IsEditing)
        {
            if (ui.CtrlDown && ui.IsKeyPressed(UiKey.N)) AddNew();
            else if (ui.CtrlDown && ui.IsKeyPressed(UiKey.D)) DuplicateSelected();
            else if (ui.IsKeyPressed(UiKey.Delete)) RequestDelete();
        }

        var visible = ComputeVisible();
        using (ui.Column("dm_root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.WindowBg).Enter())
        {
            BuildMenuBar(ui, t);
            using (ui.Row("dm_body").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Gap(10).Padding(10).Enter())
            {
                BuildSidebar(ui, t);
                BuildCenter(ui, t, visible);
                BuildInspector(ui, t);
            }
            BuildStatusBar(ui, t, visible.Count);
        }
        if (_menuOpen) BuildMenuOverlay(ui, t);
        if (_dialog != DialogKind.None) BuildDialogOverlay(ui, t);
    }

    private List<Asset> ComputeVisible()
    {
        string q = _query.Trim();
        IEnumerable<Asset> seq = _assets;
        if (_category != "all") seq = seq.Where(a => a.Kind == _category);
        if (_favoritesOnly) seq = seq.Where(a => a.Favorite);
        if (q.Length > 0) seq = seq.Where(a => a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        return (_sortAsc ? seq.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase) : seq.OrderByDescending(a => a.Name, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    // ================================================================ menu bar
    private void BuildMenuBar(PaperUi ui, PaperTheme t)
    {
        using (ui.Row("dm_menubar").Height(34).Padding(10, 0).Gap(6).AlignItems(UiAlign.Center).BackgroundColor(t.ToolbarBg)
            .Draw((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).Enter())
        {
            ui.Box("brand_icon").Size(18).Icon("mesh", 16, t.Accent).IsNotInteractable();
            ui.Box("brand").Text("Paper Assets").FontSize(13.5f).Bold().TextColor(t.Text).IsNotInteractable();
            ui.Box("brand_sub").Text("demo").FontSize(10.5f).TextColor(t.TextDim).IsNotInteractable();
            ui.Box("brand_gap").Width(6).Height(1).IsNotInteractable();
            foreach (var (key, label) in new[] { ("file", "File"), ("edit", "Edit"), ("view", "View"), ("help", "Help") })
            {
                var mb = ui.Button("dm_menu_" + key, label, null, ButtonVariant.Flat).Height(24).Padding(10, 0).Name("dm_menu_" + key);
                if (key == "file") mb.OnPostLayout(r => _fileMenuBounds = r);
                if (_menuOpen && _menuKind == key) mb.If(true).BackgroundColor(t.AccentSoft).End();
                mb.OnClick(() =>
                {
                    var b = ui.Find(mb.ElementId).Bounds;
                    _menuOpen = true; _menuKind = key; _menuX = b.X; _menuY = b.Bottom + 3f; _status = label + " menu";
                });
            }
            ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
            ui.Box("search_icon").Size(16).Icon("search", 14, t.TextDim).IsNotInteractable();
            ui.TextField("dm_search", () => _query, v => { _query = v; _scroll = 0f; _status = v.Length == 0 ? "Search cleared" : "Searching \"" + v + "\""; }, "Search assets…").Width(230);
            ui.IconButton("dm_theme", _isLight ? "eye-off" : "eye", () => { _isLight = !_isLight; _status = _isLight ? "Light theme" : "Dark theme"; }, tooltip: "Toggle theme");
            ui.Button("dm_new", "New Asset", AddNew, ButtonVariant.Primary, icon: "plus").Tooltip("Create a new asset (Ctrl+N)");
        }
    }

    // ================================================================ sidebar
    private void BuildSidebar(PaperUi ui, PaperTheme t)
    {
        using (ui.Column("dm_side").Width(198).Height(UnitValue.Stretch()).Gap(10).Enter())
        {
            using (ui.Column("dm_lib").Width(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(8).Gap(2).Enter())
            {
                using (ui.Row("lib_head").Width(UnitValue.Stretch()).Height(24).Padding(6, 0).AlignItems(UiAlign.Center).Enter())
                    ui.Label("lib_title", "LIBRARY", 11f, t.TextDim, bold: true);
                for (int ci = 0; ci < Categories.Length; ci++)
                {
                    var (key, label, icon) = Categories[ci];
                    bool sel = _category == key;
                    int count = key == "all" ? _assets.Count : _assets.Count(a => a.Kind == key);
                    string keyLocal = key, labelLocal = label;
                    var row = ui.Row("dm_cat", ci).Height(28).Width(UnitValue.Stretch()).Padding(8, 0).Gap(8).Rounded(5).AlignItems(UiAlign.Center)
                        .BackgroundColor(sel ? t.SelectionSoft : UiColor.Transparent).Name("dm_cat." + key);
                    row.Hovered.BackgroundColor(sel ? t.Selection : t.Hover).End();
                    row.Active.BackgroundColor(t.Pressed).End();
                    row.OnClick(() => { _category = keyLocal; _scroll = 0f; _status = "Category: " + labelLocal; });
                    using (row.Enter())
                    {
                        ui.Box("ic", 0).Size(16).Icon(icon, 14, sel ? t.Accent : t.TextDim).IsNotInteractable();
                        ui.Box("lbl", 0).Text(label).FontSize(12.5f).TextColor(sel ? t.Accent : t.Text).Bold(sel).IsNotInteractable();
                        ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                        ui.Box("cnt", 0).Text(count.ToString()).FontSize(11f).TextColor(t.TextDim).Mono().IsNotInteractable();
                    }
                }
                ui.Separator("lib_sep", 4f);
                using (ui.Box("fav_row").Width(UnitValue.Stretch()).Padding(6, 0).Enter())
                    ui.Checkbox("dm_favs", () => _favoritesOnly, v => { _favoritesOnly = v; _scroll = 0f; _status = v ? "Showing favorites" : "Showing all assets"; }, "Favorites only");
            }

            float totalKb = _assets.Sum(a => a.SizeKb);
            float usage = Math.Clamp(totalKb / 8000f, 0f, 1f);
            using (ui.Column("dm_storage").Width(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(12).Gap(8).Enter())
            {
                ui.Label("st_title", "STORAGE", 11f, t.TextDim, bold: true);
                ui.Label("st_value", $"{totalKb:0} KB of 8 MB", 12f, t.Text, mono: true);
                ui.ProgressBar("dm_usage", usage, usage > 0.8f ? t.Danger : t.Accent).Width(UnitValue.Stretch()).Height(8f);
                ui.Box("st_hint").Text("ProgressBar is bound to the total size of the library; duplicate or delete assets to watch it move.").FontSize(11f).TextColor(t.TextDim).TextWrap().IsNotInteractable();
            }
            ui.Box("side_sp").Height(UnitValue.Stretch()).IsNotInteractable();
        }
    }

    // ================================================================ center: toolbar + wrapping scrollable grid
    private void BuildCenter(PaperUi ui, PaperTheme t, List<Asset> visible)
    {
        using (ui.Column("dm_center").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Gap(10).Enter())
        {
            using (ui.Row("dm_toolbar").Width(UnitValue.Stretch()).Height(28).Padding(2, 0).Gap(8).AlignItems(UiAlign.Center).Enter())
            {
                ui.Label("dm_heading", "Assets", 14f, t.Text, bold: true);
                ui.Label("dm_count", $"{visible.Count} of {_assets.Count} shown", 11.5f, t.TextDim);
                ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                ui.Label("dm_hint", "click a card to edit · wheel to scroll", 11.5f, t.TextDim);
                ui.Button("dm_sort", "Name " + (_sortAsc ? "A→Z" : "Z→A"), () => { _sortAsc = !_sortAsc; _status = _sortAsc ? "Sorted A→Z" : "Sorted Z→A"; }, ButtonVariant.Flat, icon: "refresh").Height(24);
                ui.Button("dm_clear", "Clear filters", ClearFilters, ButtonVariant.Flat, icon: "close").Height(24);
            }
            using (ui.Column("dm_panel").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(10)
                .BoxShadow(new UiColor(0f, 0f, 0f, t.IsLight ? 0.10f : 0.22f), 10f, 0f, 3f).Enter())
            {
                if (visible.Count == 0)
                {
                    using (ui.Column("dm_empty").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).AlignItems(UiAlign.Center).JustifyContent(UiJustify.Center).Gap(8).Enter())
                    {
                        ui.Box("empty_icon").Size(36).Icon("search", 30, t.TextDim).IsNotInteractable();
                        ui.Box("empty_title").Text("No assets match your filters").FontSize(13.5f).TextColor(t.Text).Bold().IsNotInteractable();
                        ui.Box("empty_hint").Text("Try a different search or category, or clear the filters.").FontSize(11.5f).TextColor(t.TextDim).IsNotInteractable();
                        ui.Button("dm_empty_btn", "Clear filters", ClearFilters, ButtonVariant.Default, icon: "refresh");
                    }
                }
                else
                {
                    using (ui.Row("dm_grid").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Wrap(true).Gap(10).LineGap(10).AlignItems(UiAlign.Start).Scrollable(() => _scroll, v => _scroll = v, 64f).Enter())
                    {
                        foreach (var a in visible) BuildCard(ui, t, a);
                    }
                }
            }
        }
    }

    private void BuildCard(PaperUi ui, PaperTheme t, Asset a)
    {
        bool sel = a.Id == _selectedId;
        var card = ui.Column("dm_card", a.Id).Width(196).Height(106).Padding(10).Gap(4).Rounded(8).AlignItems(UiAlign.Start)
            .BackgroundColor(sel ? t.SelectionSoft : t.PanelAlt).Border(sel ? t.Accent : t.BorderSoft, 1f)
            .Transition(UiProp.BackgroundColor, 0.1f).Transition(UiProp.BorderColor, 0.1f).Name("dm.card." + a.Id);
        card.Hovered.BackgroundColor(sel ? t.Selection : t.Hover).End();
        card.Active.BackgroundColor(t.Pressed).End();
        card.OnClick(() => { _selectedId = a.Id; _status = "Selected " + a.Name; });
        using (card.Enter())
        {
            using (ui.Row("top", 0).Width(UnitValue.Stretch()).Gap(6).AlignItems(UiAlign.Center).Enter())
            {
                ui.Box("icon", 0).Size(28).Rounded(6).BackgroundColor(sel ? t.AccentSoft : t.PanelBg).Icon(IconFor(a.Kind), 16, sel ? t.Accent : t.Text).IsNotInteractable();
                ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                if (a.Favorite) ui.Box("fav", 0).Size(14).Icon("success", 13, t.Warning).IsNotInteractable();
            }
            ui.Box("name", 0).Text(a.Name).FontSize(12.5f).TextColor(sel ? t.Accent : t.Text).Bold(sel).Width(UnitValue.Stretch()).TextTruncate().IsNotInteractable();
            ui.Box("meta", 0).Text($"{a.Kind} · {a.SizeKb:0} KB").FontSize(11f).TextColor(t.TextDim).Mono().IsNotInteractable();
            ui.Box("rating", 0).Text($"Rating {a.Rating:0.0} / 5.0").FontSize(11f).TextColor(t.TextDim).IsNotInteractable();
        }
    }

    // ================================================================ inspector
    private void BuildInspector(PaperUi ui, PaperTheme t)
    {
        var a = Selected;
        using (ui.Column("dm_inspector").Width(276).Height(UnitValue.Stretch()).Gap(10).Enter())
        {
            if (a == null)
            {
                using (ui.Column("dm_insp_card").Width(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(14).Gap(8).Enter())
                {
                    ui.Label("i_empty_title", "INSPECTOR", 11f, t.TextDim, bold: true);
                    ui.Box("i_empty").Text("Select an asset card to inspect and edit its properties.").FontSize(12f).TextColor(t.TextDim).TextWrap().IsNotInteractable();
                }
                return;
            }
            using (ui.Column("dm_insp_card").Width(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(12).Gap(8)
                .BoxShadow(new UiColor(0f, 0f, 0f, t.IsLight ? 0.10f : 0.22f), 10f, 0f, 3f).Enter())
            {
                using (ui.Row("i_head").Width(UnitValue.Stretch()).AlignItems(UiAlign.Center).Enter())
                {
                    ui.Label("i_title", "INSPECTOR", 11f, t.TextDim, bold: true);
                    ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                    ui.Label("i_id", "#" + a.Id.ToString("00"), 11f, t.TextDim, mono: true);
                }
                using (ui.Row("i_preview").Width(UnitValue.Stretch()).Gap(10).AlignItems(UiAlign.Center).Enter())
                {
                    ui.Box("i_art").Size(42).Rounded(8).BackgroundColor(t.AccentSoft).Icon(IconFor(a.Kind), 22, t.Accent).IsNotInteractable();
                    using (ui.Column("i_preview_txt").Width(UnitValue.Stretch()).Gap(2).Enter())
                    {
                        ui.Box("i_name").Text(a.Name).FontSize(13f).Bold().TextColor(t.Text).TextTruncate().IsNotInteractable();
                        ui.Box("i_sub").Text($"{a.Kind} · {(a.Favorite ? "Favorite" : "Standard")}").FontSize(11.5f).TextColor(t.TextDim).IsNotInteractable();
                    }
                }
                ui.Separator("i_sep1", 2f);
                ui.Label("l_name", "Name", 11f, t.TextDim);
                ui.TextField("dm_name", () => a.Name, v => { a.Name = v; _status = "Renamed to " + v; }, "Asset name");
                ui.Label("l_kind", "Kind", 11f, t.TextDim);
                ui.Dropdown("dm_kind", () => Array.IndexOf(Kinds, a.Kind), v => { a.Kind = Kinds[Math.Clamp(v, 0, Kinds.Length - 1)]; _status = "Kind → " + a.Kind; }, Kinds);
                ui.Label("l_size", "Size (KB) · drag to scrub", 11f, t.TextDim);
                ui.NumericField("dm_size", () => a.SizeKb, v => a.SizeKb = v, speed: 0.5f, min: 0f, max: 9999f, format: "0");
                ui.Label("l_rating", "Rating", 11f, t.TextDim);
                ui.Slider("dm_rating", () => a.Rating, v => a.Rating = v, 0f, 5f, "0.0");
                ui.Checkbox("dm_fav", () => a.Favorite, v => { a.Favorite = v; _status = v ? "Marked favorite" : "Removed favorite"; }, "Favorite", style: ToggleStyle.Switch);
                using (ui.Row("i_tags_head").Width(UnitValue.Stretch()).AlignItems(UiAlign.Center).Enter())
                {
                    ui.Label("l_tags", "Tags", 11f, t.TextDim);
                    ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                    var add = ui.Button("dm_addtag", "+ Tag", () => { if (a.Tags.Count < 5) a.Tags.Add("tag" + _tagSeq++); _status = "Tag added"; }, ButtonVariant.Flat, icon: "plus").Height(20);
                    add.Padding(6, 0);
                }
                using (ui.Row("i_tags").Width(UnitValue.Stretch()).Gap(6).Wrap(true).LineGap(6).Enter())
                {
                    if (a.Tags.Count == 0) ui.Box("no_tags").Text("no tags").FontSize(11f).TextColor(t.TextDim).Mono().IsNotInteractable();
                    else for (int ti = 0; ti < a.Tags.Count; ti++)
                        ui.Box("chip", ti).Height(20).Padding(8, 0).Rounded(10).BackgroundColor(t.PanelAlt).Border(t.BorderSoft, 1f)
                            .Text(a.Tags[ti]).FontSize(10.5f).TextColor(t.TextDim).Alignment(UiTextAlignment.Center).IsNotInteractable();
                }
                ui.Separator("i_sep2", 2f);
                using (ui.Row("i_actions").Width(UnitValue.Stretch()).Gap(8).Enter())
                {
                    ui.Button("dm_dup", "Duplicate", DuplicateSelected, ButtonVariant.Default, icon: "copy").Width(UnitValue.Stretch());
                    ui.Button("dm_delete", "Delete", RequestDelete, ButtonVariant.Danger, icon: "trash").Width(UnitValue.Stretch());
                }
            }
            using (ui.Column("dm_tips").Width(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(12).Gap(6).Enter())
            {
                ui.Label("tips_title", "SHORTCUTS", 11f, t.TextDim, bold: true);
                ui.Box("tip1").Text("Ctrl+N  new asset      Ctrl+D  duplicate").FontSize(11f).TextColor(t.TextDim).Mono().IsNotInteractable();
                ui.Box("tip2").Text("Delete  remove asset   Esc     close overlay").FontSize(11f).TextColor(t.TextDim).Mono().IsNotInteractable();
            }
        }
    }

    // ================================================================ status bar
    private void BuildStatusBar(PaperUi ui, PaperTheme t, int visibleCount)
    {
        using (ui.Row("dm_status").Height(24).Padding(12, 0).Gap(12).AlignItems(UiAlign.Center).BackgroundColor(t.PanelAlt)
            .Draw((dl, r) => dl.DrawRect(r.X, r.Y, r.W, 1f, t.Border)).Enter())
        {
            ui.Box("status_dot").Size(6).Rounded(3).BackgroundColor(t.Success).IsNotInteractable();
            ui.Box("dm_status_text").Text(_status).FontSize(11.5f).TextColor(t.TextDim).IsNotInteractable();
            ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
            ui.Box("dm_stat_count").Text($"{_assets.Count} assets · {visibleCount} shown").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
            ui.Box("dm_stat_perf").Text($"{ui.ElementCount} el · {ui.MillisecondsSpent:0.00} ms").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
            ui.Box("dm_stat_theme").Text(t.Name).FontSize(11.5f).TextColor(t.Accent).Mono().IsNotInteractable();
        }
    }

    // ================================================================ overlays
    private void BuildMenuOverlay(PaperUi ui, PaperTheme t)
    {
        float x = Math.Clamp(_menuX, 4f, MathF.Max(4f, ui.Width - MenuW - 4f));
        float y = Math.Clamp(_menuY, 4f, MathF.Max(4f, ui.Height - 280f));
        ui.Backdrop("dm_menu.backdrop", () => { _menuOpen = false; _status = "Menu closed"; });
        using (ui.PopupPanel("dm_menu.panel", x, y, MenuW).Padding(4).Gap(1f).Enter())
        {
            int item = 0, sep = 0;
            var sel = Selected;
            void Entry(string label, Action action, string shortcut = null, string icon = null, bool enabled = true, bool check = false)
            {
                ui.MenuItem("mi", item, label, () => { _menuOpen = false; action?.Invoke(); }, shortcut, icon, enabled, check).Name("dm_menu.item." + item);
                item++;
            }
            void Sep() => ui.Box("msep", sep++).Height(1).Margin(4, 4).BackgroundColor(t.BorderSoft).IsNotInteractable();
            switch (_menuKind)
            {
                case "file":
                    Entry("New Asset", AddNew, "Ctrl+N", "plus");
                    Entry("Duplicate", DuplicateSelected, "Ctrl+D", "duplicate", enabled: sel != null);
                    Sep();
                    Entry("Delete…", RequestDelete, "Del", "trash", enabled: sel != null);
                    Sep();
                    Entry("Clear Filters", ClearFilters, null, "refresh");
                    Entry("Toggle Theme", () => { _isLight = !_isLight; _status = _isLight ? "Light theme" : "Dark theme"; }, null, "eye");
                    break;
                case "edit":
                    Entry("Toggle Favorite", () => { if (sel != null) { sel.Favorite = !sel.Favorite; _status = sel.Favorite ? "Marked favorite" : "Removed favorite"; } }, null, "success", enabled: sel != null);
                    Entry("Add Tag", () => { if (sel != null && sel.Tags.Count < 5) { sel.Tags.Add("tag" + _tagSeq++); _status = "Tag added"; } }, null, "tag", enabled: sel != null);
                    Sep();
                    Entry("Delete…", RequestDelete, "Del", "trash", enabled: sel != null);
                    break;
                case "view":
                    Entry("Dark Theme", () => { _isLight = false; _status = "Dark theme"; }, null, "eye", check: !_isLight);
                    Entry("Light Theme", () => { _isLight = true; _status = "Light theme"; }, null, "eye-off", check: _isLight);
                    Sep();
                    Entry("Favorites Only", () => { _favoritesOnly = !_favoritesOnly; _scroll = 0f; _status = _favoritesOnly ? "Showing favorites" : "Showing all assets"; }, null, "success", check: _favoritesOnly);
                    Entry("Sort " + (_sortAsc ? "A→Z" : "Z→A"), () => { _sortAsc = !_sortAsc; _status = _sortAsc ? "Sorted A→Z" : "Sorted Z→A"; }, null, "refresh");
                    Entry("Reset Scroll", () => { _scroll = 0f; _status = "Scrolled to top"; }, null, "frame-first");
                    break;
                default:
                    Entry("About Paper UI…", () => _dialog = DialogKind.About, null, "info");
                    Entry("Shortcuts…", () => _dialog = DialogKind.About, null, "script");
                    break;
            }
        }
    }

    private void BuildDialogOverlay(PaperUi ui, PaperTheme t)
    {
        if (_dialog == DialogKind.Delete)
        {
            var a = Selected;
            float w = 400f, h = 188f;
            float x = MathF.Max(8f, (ui.Width - w) * 0.5f), y = MathF.Max(8f, (ui.Height - h) * 0.5f);
            ui.Backdrop("dm_dialog.backdrop", () => { _dialog = DialogKind.None; _status = "Delete cancelled"; }, 0.4f);
            using (ui.PopupPanel("dm_dialog.panel", x, y, w, h).Padding(18).Gap(10).Enter())
            {
                using (ui.Row("d_head").Width(UnitValue.Stretch()).Gap(10).AlignItems(UiAlign.Center).Enter())
                {
                    ui.Box("d_icon").Size(22).Icon("warning", 20, t.Danger).IsNotInteractable();
                    ui.Box("d_title").Text("Delete asset?").FontSize(16f).Bold().TextColor(t.Text).IsNotInteractable();
                }
                ui.Box("d_msg").Text(a != null ? $"\"{a.Name}\" will be removed from the library. This cannot be undone." : "No asset selected.").FontSize(12.5f).TextColor(t.TextDim).TextWrap().IsNotInteractable();
                ui.Box("d_sp").Height(UnitValue.Stretch()).IsNotInteractable();
                using (ui.Row("d_row").Width(UnitValue.Stretch()).Gap(8).JustifyContent(UiJustify.End).Enter())
                {
                    ui.Button("dm_dialog_cancel", "Cancel", () => { _dialog = DialogKind.None; _status = "Delete cancelled"; }, ButtonVariant.Flat).Width(96);
                    ui.Button("dm_dialog_confirm", "Delete", ConfirmDelete, ButtonVariant.Danger, icon: "trash", enabled: a != null).Width(104);
                }
            }
        }
        else if (_dialog == DialogKind.About)
        {
            float w = 430f, h = 240f;
            float x = MathF.Max(8f, (ui.Width - w) * 0.5f), y = MathF.Max(8f, (ui.Height - h) * 0.5f);
            ui.Backdrop("dm_dialog.backdrop", () => { _dialog = DialogKind.None; _status = "Closed about"; }, 0.4f);
            using (ui.PopupPanel("dm_dialog.panel", x, y, w, h).Padding(18).Gap(10).Enter())
            {
                using (ui.Row("d_head").Width(UnitValue.Stretch()).Gap(10).AlignItems(UiAlign.Center).Enter())
                {
                    ui.Box("d_icon").Size(22).Icon("info", 20, t.Accent).IsNotInteractable();
                    ui.Box("d_title").Text("Paper UI Demo").FontSize(16f).Bold().TextColor(t.Text).IsNotInteractable();
                }
                ui.Box("d_msg").Text("This asset library is a complete application written with LinkEngine.UI.Paper only: immediate element tree, composite-unit layout, state-driven styles, transitions, scroll view, text / numeric / slider / dropdown widgets and overlay elements declared from state. No window manager and no legacy UI toolkit involved.").FontSize(12.5f).TextColor(t.TextDim).TextWrap().IsNotInteractable();
                ui.Box("d_sp").Height(UnitValue.Stretch()).IsNotInteractable();
                using (ui.Row("d_row").Width(UnitValue.Stretch()).Gap(8).JustifyContent(UiJustify.End).Enter())
                    ui.Button("dm_dialog_ok", "Close", () => { _dialog = DialogKind.None; _status = "Closed about"; }, ButtonVariant.Primary, icon: "check").Width(96);
            }
        }
    }

    // ================================================================ actions
    private void AddNew()
    {
        int id = _nextId++;
        string kind = Kinds[(id - 1) % Kinds.Length];
        float size = kind == "Model" ? 512f : kind == "Texture" ? 64f : kind == "Audio" ? 128f : 8f;
        var a = new Asset { Id = id, Name = $"New_{kind}_{id:00}", Kind = kind, SizeKb = size, Rating = 3f, Favorite = false };
        a.Tags.Add("new");
        _assets.Add(a); _selectedId = id; _category = "all"; _query = ""; _favoritesOnly = false; _scroll = 0f; _status = "Created " + a.Name;
    }

    private void DuplicateSelected()
    {
        var src = Selected;
        if (src == null) { _status = "Select an asset to duplicate"; return; }
        int id = _nextId++;
        var copy = new Asset { Id = id, Name = src.Name + " Copy", Kind = src.Kind, SizeKb = src.SizeKb, Rating = src.Rating, Favorite = src.Favorite };
        copy.Tags.AddRange(src.Tags);
        _assets.Add(copy); _selectedId = id; _status = "Duplicated as " + copy.Name;
    }

    private void RequestDelete()
    {
        if (Selected == null) { _status = "Select an asset to delete"; return; }
        _menuOpen = false; _dialog = DialogKind.Delete; _status = "Delete requested";
    }

    private void ConfirmDelete()
    {
        var a = Selected;
        if (a != null) { _assets.Remove(a); _selectedId = _assets.Count > 0 ? _assets[0].Id : 0; _status = "Deleted " + a.Name; }
        _dialog = DialogKind.None;
    }

    private void ClearFilters() { _query = ""; _category = "all"; _favoritesOnly = false; _scroll = 0f; _status = "Filters cleared"; }

    private static string IconFor(string kind) => kind switch
    {
        "Model" => "mesh", "Texture" => "texture", "Audio" => "gamepad", "Script" => "script", _ => "cube",
    };
}
