using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.UI.Trellis.Gallery;

/// <summary>
/// Component gallery built as a single persistent Trellis widget tree: header + menu, sidebar, scrollable cards with
/// controls / transitions / a keyed list, and a status bar. Buttons, sliders, checkboxes and list rows write back
/// through delegates; labels and progress bars pull state through per-frame bindings.
/// </summary>
public sealed class GalleryApp
{
    private readonly UiRuntime _ui;
    private readonly string _state;
    private readonly UiTheme _theme;

    private string _textValue = "Retained widgets";
    private float _exposure = 0.55f;
    private bool _shadows = true;
    private int _dropdownIndex = 1;
    private string _status = "Ready";
    private GalleryRowItem _selected;
    private readonly List<GalleryRowItem> _rows = new();
    private int _clickCount;

    private sealed class GalleryRowItem
    {
        public string Name; public string Kind; public string Badge; public string Icon; public UiColor Tint;
    }

    public UiTheme Theme => _theme;

    public GalleryApp(UiRuntime ui, string state)
    {
        _ui = ui; _state = state ?? "default"; _theme = ui.Theme;
        for (int i = 0; i < 28; i++)
        {
            string kind = i % 3 == 0 ? "Material" : i % 3 == 1 ? "Texture" : "Shader Graph";
            _rows.Add(new GalleryRowItem { Name = $"{kind} {i + 1:00}", Kind = kind, Badge = kind == "Material" ? "MAT" : kind == "Texture" ? "TEX" : "FX", Icon = kind == "Material" ? "material" : kind == "Texture" ? "texture" : "shader", Tint = kind == "Material" ? UiColor.FromHex("#E7974A") : kind == "Texture" ? UiColor.FromHex("#4A9BFF") : UiColor.FromHex("#C77DD6") });
        }
        _selected = _rows[2];
        _status = $"Selected: {_selected.Name}";
    }

    private float Small => _theme.SmallFontSize;

    public void Build()
    {
        var ui = _ui; var t = _theme;
        var root = new StackPanel(UiOrientation.Vertical) { Name = "gallery.root", Background = t.WindowBg };
        ui.Root.Add(root);

        // ---------------- header
        var header = new StackPanel(UiOrientation.Horizontal, 10) { Height = 48, Padding = new UiEdges(16, 0), Background = t.ToolbarBg, VAlign = UiAlign.Stretch };
        root.Add(header);
        header.Add(new Label("Trellis Gallery", t.BaseFontSize + 1f, t.Text, bold: true) { VAlign = UiAlign.Center });
        var menuButton = new Button("Menu", null, ButtonVariant.Flat, "menu") { Name = "gallery.menu" };
        menuButton.Clicked = () => OpenMenu(menuButton);
        header.Add(menuButton);
        header.Add(new Label("retained widget tree · pull bindings · constraint layout · overlay service", t.SmallFontSize, t.TextDim, mono: false) { Width = Length.Fill(), Align = 2, VAlign = UiAlign.Center, Ellipsis = true });

        // ---------------- body: sidebar + content
        var body = new StackPanel(UiOrientation.Horizontal) { Height = Length.Fill() };
        root.Add(body);

        var sidebar = new StackPanel(UiOrientation.Vertical, 4) { Width = 196, Padding = new UiEdges(14, 14), Background = t.PanelAlt };
        body.Add(sidebar);
        sidebar.Add(new Label("GALLERY", Small, t.TextDim, bold: true));
        foreach (var (name, icon) in new[] { ("Controls", "component"), ("Transitions", "animator"), ("Keyed list", "hierarchy"), ("Theming", "settings") })
        {
            var row = new NavRow(name, icon, t) { Height = 30 };
            row.Clicked = () => SetStatus("Section: " + name);
            sidebar.Add(row);
        }
        sidebar.Add(new Panel { Height = Length.Fill() });
        sidebar.Add(new Label("Trellis UI\nRetained · code-first", Small - 1f, t.TextDisabled));
        // (single-line labels: keep the note short)
        var note = sidebar.Children[^1] as Label; if (note != null) { note.Text = "Trellis UI — code-first"; note.Align = 0; }

        var scroll = new ScrollView { Width = Length.Fill(), Height = Length.Fill() };
        body.Add(scroll);
        var content = new StackPanel(UiOrientation.Vertical, 16) { Padding = new UiEdges(22, 20), Width = Length.Fill() };
        scroll.Content = content;

        content.Add(BuildControlsCard());
        content.Add(BuildTransitionsCard());
        content.Add(BuildListCard());

        // ---------------- status bar
        var status = new StackPanel(UiOrientation.Horizontal, 12) { Height = 26, Padding = new UiEdges(12, 0), Background = t.ToolbarBg };
        root.Add(status);
        var statusLabel = new Label("status.label", Small - 1f, t.TextDim) { Width = Length.Fill(), VAlign = UiAlign.Center, Ellipsis = true };
        statusLabel.BindText(() => _status);
        status.Add(statusLabel);
        var statusRight = new Label("status.fps", Small - 1f, t.TextDisabled, mono: true) { Width = 240, Align = 2, VAlign = UiAlign.Center };
        statusRight.BindText(() => $"commands {_ui.FrameBuffer.Count}  ·  frame {_ui.FrameIndex}");
        status.Add(statusRight);

        // ---------------- startup state overlays
        if (_state == "menu") OpenMenu(menuButton);
        else if (_state == "dialog")
            Dialogs.Confirm(ui, "Apply changes?", "This replaces the open scene's lighting with the gallery preset. This action cannot be undone.", "Apply", "Cancel",
                () => SetStatus("Applied"), () => SetStatus("Cancelled"));
    }

    private void SetStatus(string s) => _status = s;

    private Widget BuildControlsCard()
    {
        var t = _theme; var ui = _ui;
        var card = Card("CONTROLS");
        card.Add(Row("Buttons", new Button("Default", () => { _clickCount++; SetStatus($"Button clicked {_clickCount}×"); }),
            new Button("Primary", () => SetStatus("Primary clicked"), ButtonVariant.Primary),
            new Button("Danger", () => SetStatus("Danger clicked"), ButtonVariant.Danger),
            new Button("Flat", () => SetStatus("Flat clicked"), ButtonVariant.Flat, "plus"),
            new Button("Disabled") { IsEnabled = false },
            new IconButton("play", () => SetStatus("Play"), toggled: true),
            new IconButton("pause", () => SetStatus("Pause")),
            new IconButton("stop", () => SetStatus("Stop"))));

        var toggles = Row("Toggles",
            new Checkbox("Cast Shadows", _shadows, v => { _shadows = v; SetStatus("Cast Shadows = " + v); }),
            new Checkbox("Receive Shadows", false, v => SetStatus("Receive Shadows = " + v)),
            new Checkbox("Disabled option", true) { IsEnabled = false });
        card.Add(toggles);

        float sliderW = 230f;
        var slider1 = new Slider("Exposure", _exposure, 0f, 1.5f, v => { _exposure = MathF.Round(v * 50f) / 50f; SetStatus($"Exposure {_exposure:0.00}"); });
        var slider2 = new Slider("Metallic", 0.2f, 0f, 1f, null) { Width = sliderW };
        slider1.Width = sliderW;
        var sliders = Row("Sliders", slider1, slider2);
        card.Add(sliders);

        var field = new TextField(_textValue, s => SetStatus("Text committed: " + s)) { Width = 220, Placeholder = "Name…" };
        field.Changed = s => { _textValue = s; };
        var numeric = new NumericField(3.5f, v => SetStatus($"Numeric = {v:0.##}"), 0.5f, 0f, 100f, "0.##") { Width = 110, Prefix = "X", PrefixColor = UiColor.FromHex("#E5534B") };
        var dropdown = new Dropdown(new[] { "Low", "Medium", "High", "Ultra" }, _dropdownIndex, i => { _dropdownIndex = i; SetStatus("Preset = " + new[] { "Low", "Medium", "High", "Ultra" }[i]); }) { Width = 150, Name = "gallery.preset" };
        card.Add(Row("Inputs", field, numeric, dropdown));

        var progress = new ProgressBar { Height = 6, Width = Length.Fill() };
        progress.AddBinding(() => progress.Value01 = 0.5f + 0.42f * MathF.Sin(_ui.Time * 1.8f));
        card.Add(Row("Progress (binding)", progress));
        return card;
    }

    private Widget BuildTransitionsCard()
    {
        var t = _theme;
        var card = Card("TRANSITIONS & STATE STYLES");
        card.Add(new Label("Buttons fade between normal / hover / pressed states; the progress bar and the colour tile pull values through per-frame bindings.", t.SmallFontSize, t.TextDim));
        var swatch = new SwatchTile(_ui) { Height = 42, Width = Length.Fill() };
        card.Add(swatch);
        return card;
    }

    private Widget BuildListCard()
    {
        var t = _theme;
        var card = Card("KEYED LIST · SCROLL");
        var head = Row("List header", new Label("28 items reconciled by key", t.SmallFontSize, t.TextDim), new Label("selected row updates through state", t.SmallFontSize, t.TextDisabled) { Width = Length.Fill(), Align = 2 });
        card.Add(head);
        var list = new KeyedList<GalleryRowItem>(item => item.Name, item => new ListRow(item, () => ReferenceEquals(_selected, item), rowItem => { _selected = rowItem; SetStatus("Selected: " + rowItem.Name); }));
        list.BindItems(() => _rows);
        list.Name = "gallery.list";
        var sv = new ScrollView { Height = 230, Width = Length.Fill() };
        sv.Content = list;
        card.Add(sv);
        return card;
    }

    private StackPanel Card(string title)
    {
        var t = _theme;
        var card = new StackPanel(UiOrientation.Vertical, 12)
        {
            Padding = new UiEdges(18, 16), Background = t.PanelBg, BorderColor = t.Border, BorderThickness = 1f, CornerRadius = 8f
        };
        card.Add(new Label(title, 13f, t.TextDim, bold: true));
        return card;
    }

    private static StackPanel Row(string name, params Widget[] children)
    {
        var row = new StackPanel(UiOrientation.Horizontal, 10) { Name = name, HAlign = UiAlign.Stretch };
        foreach (var c in children)
        {
            if (c.VAlign == UiAlign.Stretch && c is Button or IconButton or Checkbox or NumericField or TextField or Dropdown or Label or ProgressBar) c.VAlign = UiAlign.Center;
            row.Add(c);
        }
        return row;
    }

    private void OpenMenu(Button anchor)
    {
        var items = new List<MenuItemModel>
        {
            new("New Window", () => SetStatus("New Window")) { Icon = "plus", Shortcut = "Ctrl+N" },
            new("Open…", () => SetStatus("Open")) { Icon = "folder-open", Shortcut = "Ctrl+O" },
            new("Recent", null) { Icon = "clock", Enabled = false },
            MenuItemModel.Sep(),
            new("About Trellis", () => Dialogs.Alert(_ui, "About Trellis", "Trellis — a retained, code-first UI framework: persistent widget tree, constraint layout, pull bindings, explicit input routing and a first-class overlay service.", "OK")) { Icon = "info" },
        };
        _ui.Overlay.Show(new MenuList(items, 236f, "menuitem."), new OverlayOptions { Kind = OverlayKind.Dismissable, Anchor = anchor, Gap = 2f, Flip = false, ClampToViewport = true, AutoFocus = true });
    }

    // ================================================================ small custom widgets
    private sealed class NavRow : Widget
    {
        private readonly string _icon; private readonly UiTheme _theme; private float _hoverT;
        public Action Clicked;
        public NavRow(string text, string icon, UiTheme theme) { Name = "nav." + text; Text = text; _icon = icon; _theme = theme; }
        public string Text { get; }
        public override void OnTick(float dt) => _hoverT = Anim.Approach(_hoverT, IsHovered ? 1f : 0f, dt, 16f);
        protected override Vector2 MeasureCore(BoxConstraints c) => new(160f, 30f);
        protected override void OnPaint(UiPainter p)
        {
            var t = _theme;
            if (_hoverT > 0.01f) p.FillRect(Bounds, t.Hover.WithAlpha(t.Hover.A * _hoverT), 5f);
            p.DrawIcon(_icon, Bounds.X + 8f, Bounds.Center.Y - 7f, 14f, t.TextDim);
            p.Label(Text, Bounds.X + 30f, p.TextCenterY(Bounds.Center.Y, t.SmallFontSize + 1f), Bounds.W - 34f, t.Text, t.SmallFontSize + 1f);
        }
        public override void OnClick(PointerEvent e) { Clicked?.Invoke(); e.Handle(); }
    }

    private sealed class ListRow : Widget
    {
        private readonly GalleryRowItem _item; private readonly Func<bool> _isSelected; private readonly Action<GalleryRowItem> _onSelect;
        private float _hoverT;
        public ListRow(GalleryRowItem item, Func<bool> isSelected, Action<GalleryRowItem> onSelect)
        { _item = item; _isSelected = isSelected; _onSelect = onSelect; Name = "row." + item.Name; Height = 30; }
        public override void OnTick(float dt) => _hoverT = Anim.Approach(_hoverT, IsHovered ? 1f : 0f, dt, 16f);
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 300f, 30f);
        protected override void OnPaint(UiPainter p)
        {
            var t = Ui.Theme; bool sel = _isSelected();
            if (sel) p.FillRect(Bounds, t.Selection, 4f);
            else if (_hoverT > 0.01f) p.FillRect(Bounds, t.Hover.WithAlpha(t.Hover.A * _hoverT), 4f);
            float cy = Bounds.Center.Y;
            p.DrawIcon(_item.Icon, Bounds.X + 8f, cy - 7f, 14f, _item.Tint);
            p.Label(_item.Name, Bounds.X + 30f, p.TextCenterY(cy, t.BaseFontSize - 2f), Bounds.W - 140f, t.Text, t.BaseFontSize - 2f);
            p.Label(_item.Kind, Bounds.X + Bounds.W - 150f, p.TextCenterY(cy, t.SmallFontSize), 80f, t.TextDim, t.SmallFontSize);
            var br = new UiRect(Bounds.Right - 56f, cy - 9f, 44f, 18f);
            p.FillRect(br, _item.Tint.WithAlpha(0.22f), 4f);
            p.Label(_item.Badge, br.X, p.TextCenterY(cy, 11f, true), br.W, _item.Tint, 11f, true, false, 1, false);
        }
        public override void OnClick(PointerEvent e) { _onSelect(_item); e.Handle(); }
    }

    private sealed class SwatchTile : Widget
    {
        private readonly UiRuntime _ui; private float _phase;
        public SwatchTile(UiRuntime ui) { _ui = ui; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(200f, 42f);
        protected override void OnPaint(UiPainter p)
        {
            var t = _ui.Theme; float k = 0.5f + 0.5f * MathF.Sin(_ui.Time * 1.5f);
            var col = UiColor.Lerp(t.Accent, t.Success, k);
            p.FillRect(Bounds, col.WithAlpha(0.85f), 6f);
            p.Label($"accent ↔ success  {k:0.00}", Bounds.X + 12f, p.TextCenterY(Bounds.Center.Y, t.SmallFontSize + 1f, true), Bounds.W - 24f, t.InkOn(col.WithAlpha(1f)), t.SmallFontSize + 1f, true);
        }
    }
}
