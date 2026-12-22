using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper.Gallery;

/// <summary>
/// The Paper UI component gallery: controls, state styles, transitions, scrolling and overlay elements, all built with
/// the public PaperUi builder API. No popup manager is involved — the menu and the dialog are ordinary elements
/// (Backdrop + PopupPanel + MenuItem/Button) declared while this class's own state says they are open.
/// </summary>
public sealed class GalleryApp
{
    private struct DemoItem { public string Name, Kind, Icon, Badge, Size; }

    public static readonly string[] Choices = { "Graphite", "Midnight", "High Contrast", "Light" };

    private readonly PaperTheme _dark, _light;
    private readonly List<DemoItem> _items = new();
    private readonly UiColor _danger = new(0.90f, 0.33f, 0.29f, 1f);
    private readonly string _state;
    private bool _menuApplied, _dialogApplied;

    // state driven by widgets (callbacks fire during PaperUi.EndFrame)
    public int Counter;
    public bool Enabled = true;
    public float Volume = 68f;
    public float Speed = 2.5f;
    public string Name = "";
    public int Choice;
    public int SelectedItem = 1;
    public float Scroll;
    public bool IsLight;
    public bool MenuOpen, DialogOpen;
    public string LastAction = "ready";
    public int DialogClosed;

    private float _menuX, _menuY, _menuW = 220f;
    private UiRect _menuButtonBounds;

    public GalleryApp(string state = "default")
    {
        _state = state ?? "default";
        _dark = PaperTheme.Dark();
        _light = PaperTheme.Light();
        if (_state == "light") IsLight = true;

        string[] icons = { "mesh", "cube", "sphere", "material", "texture", "script", "shader", "animator", "camera", "light" };
        string[] kinds = { "Mesh", "Prefab", "Stock", "Material", "Texture", "Script", "Shader", "Controller", "Camera", "Light" };
        for (int i = 0; i < 28; i++)
        {
            int k = i % icons.Length;
            _items.Add(new DemoItem
            {
                Name = i % 7 == 3 ? "Environment/Props/Container_" + i.ToString("00") : "Assets/Sandbox/Asset_" + i.ToString("00"),
                Kind = kinds[k], Icon = icons[k], Badge = k == 8 ? "scene" : kinds[k].ToLowerInvariant(), Size = (4 + (i * 7) % 46) + " KB",
            });
        }
    }

    public PaperTheme Theme => IsLight ? _light : _dark;

    public PaperUi CreateUi(IUiFontProvider fonts) => new(fonts, Theme, BuiltInIcons.EnsureDefault());

    public void Build(PaperUi ui, float deltaTime)
    {
        // scripted initial states for screenshots (drive the same state the widgets drive)
        if (_state == "menu" && !_menuApplied && ui.Time > 0.15f && _menuButtonBounds.W > 0f)
        {
            MenuOpen = true; _menuW = 220f; _menuX = MathF.Max(8f, _menuButtonBounds.Right - 220f); _menuY = _menuButtonBounds.Bottom + 4f; _menuApplied = true;
        }
        if (_state == "dialog" && !_dialogApplied && ui.Time > 0.05f) { DialogOpen = true; _dialogApplied = true; }

        ui.Theme = Theme;
        BuildGallery(ui, Theme);
    }

    // ================================================================ gallery
    private void BuildGallery(PaperUi ui, PaperTheme t)
    {
        using (ui.Column("pd_root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.WindowBg).Enter())
        {
            BuildTitleBar(ui, t);
            using (ui.Row("pd_body").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Gap(12).Padding(12).Enter())
            {
                using (ui.Column("pd_side").Width(264).Gap(12).Enter())
                {
                    Card(ui, "pd_card_ctrl", "Controls", 0f, () => BuildControls(ui, t));
                    Card(ui, "pd_card_actions", "Actions & overlays", 0f, () => BuildActions(ui, t));
                }
                using (ui.Column("pd_main").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Gap(12).Enter())
                {
                    using (ui.Row("pd_top").Width(UnitValue.Stretch()).Height(226).Gap(12).Enter())
                    {
                        Card(ui, "pd_card_states", "Buttons & state styles", 0f, () => BuildStates(ui, t));
                        Card(ui, "pd_card_tween", "Transitions & animation", 286f, () => BuildTransitions(ui, t));
                    }
                    BuildList(ui, t);
                }
            }
            BuildStatusBar(ui, t);
        }
        if (MenuOpen) BuildMenuOverlay(ui, t);
        if (DialogOpen) BuildDialogOverlay(ui, t);
    }

    private void BuildTitleBar(PaperUi ui, PaperTheme t)
    {
        using (ui.Row("pd_title").Height(36).Padding(12, 0).Gap(10).AlignItems(UiAlign.Center).BackgroundColor(t.ToolbarBg)
            .Draw((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).Enter())
        {
            ui.Box("logo").Size(18).Icon("dock", 16, t.Accent).IsNotInteractable();
            ui.Box("title").Text("LinkEngine.UI.Paper · Gallery").FontSize(14f).Bold().TextColor(t.Text).IsNotInteractable();
            ui.Box("sub").Text("immediate element tree · composite-unit layout · state-driven styles · transitions · overlay elements").FontSize(11.5f).TextColor(t.TextDim).IsNotInteractable();
            ui.Box("spring").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
            ui.Button("pd_theme", IsLight ? "Dark theme" : "Light theme", () => { IsLight = !IsLight; LastAction = IsLight ? "light theme" : "dark theme"; }, ButtonVariant.Flat, icon: IsLight ? "eye-off" : "eye").Tooltip("Switch palette");
            var menuBtn = ui.Button("pd_menu", "Menu", null, ButtonVariant.Flat, icon: "hierarchy").Tooltip("Menu overlay (Backdrop + PopupPanel + MenuItem)");
            menuBtn.OnPostLayout(r => _menuButtonBounds = r);
            menuBtn.OnClick(() =>
            {
                var b = ui.Find(menuBtn.ElementId).Bounds;
                MenuOpen = true; _menuX = MathF.Max(8f, b.Right - 220f); _menuY = b.Bottom + 4f; _menuW = 220f;
                LastAction = "menu opened";
            });
        }
    }

    private void Card(PaperUi ui, string id, string title, float width, Action body)
    {
        var t = ui.Theme;
        var b = ui.Column(id).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(12).Gap(8)
            .BoxShadow(new UiColor(0f, 0f, 0f, t.IsLight ? 0.10f : 0.22f), 10f, 0f, 3f);
        if (width > 0f) b.Width(width); else b.Width(UnitValue.Stretch());
        using (b.Enter())
        {
            using (ui.Row("head", 0).Width(UnitValue.Stretch()).Gap(8).AlignItems(UiAlign.Center).Enter())
                ui.Label("title", title, 12.5f, t.TextDim, bold: true);
            body();
        }
    }

    private void BuildControls(PaperUi ui, PaperTheme t)
    {
        using (ui.Row("row_count").Width(UnitValue.Stretch()).Gap(8).AlignItems(UiAlign.Center).Enter())
        {
            ui.Button("pd_inc", "Increment", () => Counter++, ButtonVariant.Primary, icon: "plus").Height(28);
            ui.Box("pd_counter").Height(28).Width(UnitValue.Stretch()).Rounded(t.CornerRadius).BackgroundColor(t.AccentSoft)
                .Text(Counter.ToString()).FontSize(13f).Bold().TextColor(t.Accent).Alignment(UiTextAlignment.Center).IsNotInteractable();
        }
        ui.Checkbox("pd_toggle", () => Enabled, v => Enabled = v, "Enable animated glow");
        ui.Checkbox("pd_switch", () => Enabled, v => Enabled = v, "Same flag as a switch", style: ToggleStyle.Switch);
        ui.Slider("pd_slider", () => Volume, v => Volume = v, 0f, 100f, "0", "Volume");
        ui.TextField("pd_name", () => Name, v => Name = v, "Type your name…");
        ui.NumericField("pd_speed", () => Speed, v => Speed = v, speed: 0.05f, min: 1f, max: 10f, format: "0.0", prefix: "×", prefixColor: t.TextDim);
        ui.Dropdown("pd_drop", () => Choice, v => { Choice = v; LastAction = "theme choice → " + Choices[Math.Clamp(v, 0, Choices.Length - 1)]; }, Choices);
    }

    private void BuildActions(PaperUi ui, PaperTheme t)
    {
        using (ui.Row("row_actions").Width(UnitValue.Stretch()).Gap(8).AlignItems(UiAlign.Center).Enter())
        {
            var popup = ui.Button("pd_popup", "Popup menu", null, ButtonVariant.Default, icon: "hierarchy");
            popup.OnClick(() =>
            {
                var b = ui.Find(popup.ElementId).Bounds;
                MenuOpen = true; _menuX = b.X; _menuY = b.Bottom + 4f; _menuW = MathF.Max(b.W, 220f);
                LastAction = "menu opened";
            });
            ui.Button("pd_dialog", "Open dialog", () => { DialogOpen = true; LastAction = "dialog opened"; }, ButtonVariant.Default, icon: "info");
        }
        using (ui.Row("row_action2").Width(UnitValue.Stretch()).Gap(8).AlignItems(UiAlign.Center).Enter())
        {
            ui.Button("pd_add", "Add item", () =>
            {
                int n = _items.Count;
                _items.Insert(0, new DemoItem { Name = $"Assets/Sandbox/New_{n:00}", Kind = "New", Icon = "plus", Badge = "new", Size = "1 KB" });
                SelectedItem = 0; Scroll = 0f; LastAction = "item added"; Counter++;
            }, ButtonVariant.Flat, icon: "plus");
            ui.Button("pd_reset", "Reset", () =>
            {
                Counter = 0; Enabled = true; Volume = 68f; Speed = 2.5f; Name = ""; Choice = 0; SelectedItem = 1; Scroll = 0f; IsLight = false;
                MenuOpen = false; DialogOpen = false; LastAction = "ready"; DialogClosed = 0;
            }, ButtonVariant.Flat, icon: "refresh");
        }
        ui.Box("hint").Text(LastAction).FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
    }

    private void BuildStates(PaperUi ui, PaperTheme t)
    {
        using (ui.Row("row_btn1").Width(UnitValue.Stretch()).Gap(8).Wrap(true).LineGap(8).AlignItems(UiAlign.Center).Enter())
        {
            ui.Button("pd_b_default", "Default", () => LastAction = "default clicked");
            ui.Button("pd_b_primary", "Primary", () => { Counter++; LastAction = "primary clicked"; }, ButtonVariant.Primary, icon: "play");
            ui.Button("pd_b_danger", "Danger", () => { Counter = 0; LastAction = "counter reset"; }, ButtonVariant.Danger, icon: "trash");
            ui.Button("pd_b_flat", "Flat", () => { Counter = Math.Max(0, Counter - 1); LastAction = "decremented"; }, ButtonVariant.Flat, icon: "minus");
            ui.Button("pd_b_disabled", "Disabled", enabled: false, icon: "lock");
            ui.IconButton("pd_ib_grid", "grid", () => LastAction = "grid toggled", toggled: true, tooltip: "Grid snap (toggled)");
            ui.IconButton("pd_ib_snap", "snap", () => LastAction = "snap", tooltip: "Snap settings");
            ui.IconButton("pd_ib_lock", "lock", () => LastAction = "locked", tooltip: "Lock");
        }
        ui.Separator("sep1", 2f);
        using (ui.Row("row_swatch").Width(UnitValue.Stretch()).Gap(8).AlignItems(UiAlign.Center).Enter())
        {
            ui.Label("sw_lbl", "Palette", 12f, t.TextDim);
            UiColor[] swatches = { t.Accent, t.Success, t.Warning, _danger, t.TextDim, t.BorderStrong };
            for (int i = 0; i < swatches.Length; i++)
            {
                var c = swatches[i];
                ui.Box("sw", i).Size(26).Rounded(7).BackgroundColor(c).Border(t.Border, 1f)
                    .Hovered.BorderColor(t.Text).BorderWidth(2f).End()
                    .Active.Opacity(0.7f).End()
                    .Tooltip($"Swatch #{i} · {c.ToHex()}")
                    .OnClick(() => LastAction = "swatch " + c.ToHex());
            }
        }
        ui.Separator("sep2", 2f);
        using (ui.Row("row_text").Width(UnitValue.Stretch()).Gap(12).AlignItems(UiAlign.Center).Enter())
        {
            ui.Label("txt_bold", "Bold label", 13.5f, t.Text, bold: true);
            ui.Label("txt_dim", "Dim label", 13f, t.TextDim);
            ui.Label("txt_mono", "mono=0.25", 12.5f, t.Success, mono: true);
            ui.Box("txt_trunc").Text("This label is too long for its box and truncates with an ellipsis").FontSize(12.5f).TextColor(t.TextDim).TextTruncate()
                .Width(UnitValue.Stretch()).IsNotInteractable();
        }
        ui.Separator("sep3", 2f);
        ui.Box("state_note").Text("Hovered / Active / Focused chains are evaluated from the previous frame's interaction state; Transition(UiProp) tweens the declared colours. Animate* helpers smooth values per element and call site.")
            .FontSize(11.5f).TextColor(t.TextDim).TextWrap().IsNotInteractable();
    }

    private void BuildTransitions(PaperUi ui, PaperTheme t)
    {
        float glow = ui.AnimateBool(Enabled, 0.25f, UiEasing.CubicOut, "glow");
        float fill = ui.AnimateFloat(Math.Clamp(Volume / 100f, 0f, 1f), 6f, "vol");
        float cnt = ui.AnimateFloat(Math.Clamp(Counter / 10f, 0f, 1f), 5f, "cnt");
        float pulse = 0.5f + 0.5f * MathF.Sin(ui.Time * 3.2f);

        ui.Label("lbl_glow", $"AnimateBool(glow) → {glow:0.00}", 12f, t.TextDim);
        using (ui.Row("row_glow").Width(UnitValue.Stretch()).Height(22).Gap(10).AlignItems(UiAlign.Center).Enter())
        {
            UiColor dot = UiColor.Lerp(t.ScrollTrack, t.Accent, glow);
            ui.Box("dot").Size(16).Rounded(8).BackgroundColor(dot).BorderColor(UiColor.Lerp(t.Border, t.Accent, glow)).BorderWidth(1f).IsNotInteractable();
            ui.Box("bar").Height(8).Width(UnitValue.Stretch()).Rounded(4).BackgroundColor(t.ScrollTrack).IsNotInteractable()
                .Draw((dl, r) => { if (glow > 0.01f) dl.DrawRect(r.X, r.Y, MathF.Max(8f, r.W * glow), r.H, UiColor.Lerp(t.ScrollTrack, t.Accent, glow), 4f); });
        }
        ui.Label("lbl_vol", $"AnimateFloat(volume) → {fill:0.00}", 12f, t.TextDim);
        ui.Box("bar_vol").Height(8).Width(UnitValue.Stretch()).Rounded(4).BackgroundColor(t.ScrollTrack).IsNotInteractable()
            .Draw((dl, r) => { if (fill > 0.01f) dl.DrawRect(r.X, r.Y, MathF.Max(8f, r.W * fill), r.H, t.Success, 4f); });
        ui.Label("lbl_cnt", $"AnimateFloat(counter) → {cnt:0.00}", 12f, t.TextDim);
        ui.Box("bar_cnt").Height(8).Width(UnitValue.Stretch()).Rounded(4).BackgroundColor(t.ScrollTrack).IsNotInteractable()
            .Draw((dl, r) => { if (cnt > 0.01f) dl.DrawRect(r.X, r.Y, MathF.Max(8f, r.W * cnt), r.H, t.Accent, 4f); });
        ui.Label("lbl_prog", "ProgressBar + time pulse", 12f, t.TextDim);
        ui.ProgressBar("pd_progress", fill, UiColor.Lerp(t.Accent, t.Warning, pulse * 0.65f)).Width(UnitValue.Stretch()).Height(8f);
    }

    private void BuildList(PaperUi ui, PaperTheme t)
    {
        using (ui.Column("pd_card_list").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(8).Padding(12).Gap(8)
            .BoxShadow(new UiColor(0f, 0f, 0f, t.IsLight ? 0.10f : 0.22f), 10f, 0f, 3f).Enter())
        {
            using (ui.Row("pd_list_head").Width(UnitValue.Stretch()).Gap(10).AlignItems(UiAlign.Center).Enter())
            {
                ui.Label("h1", "Scrollable list", 12.5f, t.TextDim, bold: true);
                ui.Label("h2", "wheel to scroll · clipped viewport · hover / active / selected rows", 11.5f, t.TextDim);
                ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                ui.Box("stats").Text($"{_items.Count} items · selected #{SelectedItem} · scroll {Scroll:0}").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
            }
            using (ui.Column("pd_list").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Gap(4f).PaddingRight(6f).Scrollable(() => Scroll, v => Scroll = v, 48f).Enter())
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    int idx = i; var item = _items[i]; bool sel = idx == SelectedItem;
                    var row = ui.Row("row", i).Height(34).Width(UnitValue.Stretch()).Padding(10, 0).Gap(10).Rounded(6).AlignItems(UiAlign.Center)
                        .BackgroundColor(sel ? t.SelectionSoft : UiColor.Transparent).Name("pd.row." + i);
                    row.Hovered.BackgroundColor(sel ? t.Selection : t.Hover).End();
                    row.Active.BackgroundColor(t.Pressed).End();
                    row.OnClick(() => { SelectedItem = idx; LastAction = "selected " + item.Kind + "_" + idx.ToString("00"); });
                    using (row.Enter())
                    {
                        ui.Box("ic", 0).Size(18).Icon(item.Icon, 15, sel ? t.Accent : t.TextDim).IsNotInteractable();
                        ui.Box("name", 0).Text(item.Name).FontSize(13f).TextColor(sel ? t.Accent : t.Text).Bold(sel).IsNotInteractable();
                        ui.Box("kind", 0).Text(item.Kind).FontSize(11.5f).TextColor(t.TextDim).IsNotInteractable();
                        ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
                        ui.Box("size", 0).Text(item.Size).FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
                        ui.Box("badge", 0).Height(18).Padding(7, 0).Rounded(9).BackgroundColor(sel ? t.AccentSoft : t.PanelAlt)
                            .Text(item.Badge).FontSize(10.5f).TextColor(sel ? t.Accent : t.TextDim).Alignment(UiTextAlignment.Center).IsNotInteractable();
                    }
                }
                ui.Box("tail").Height(6).Width(UnitValue.Stretch()).IsNotInteractable();
            }
        }
    }

    private void BuildStatusBar(PaperUi ui, PaperTheme t)
    {
        using (ui.Row("pd_status").Height(24).Padding(12, 0).Gap(14).AlignItems(UiAlign.Center).BackgroundColor(t.PanelAlt)
            .Draw((dl, r) => dl.DrawRect(r.X, r.Y, r.W, 1f, t.Border)).Enter())
        {
            ui.Box("k1").Text("PaperUi").FontSize(11.5f).TextColor(t.Accent).Bold().IsNotInteractable();
            ui.Box("s1").Text($"{ui.ElementCount} elements · {ui.MillisecondsSpent:0.00} ms/frame").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
            string hovered = ui.HoveredElementId != 0 ? ((uint)ui.HoveredElementId).ToString("x8") : "—";
            string focused = ui.FocusedElementId != 0 ? ((uint)ui.FocusedElementId).ToString("x8") : "—";
            ui.Box("s2").Text($"hovered {hovered} · focused {focused} · {(ui.IsEditing ? "editing" : "idle")}").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
            ui.Box("sp").Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
            ui.Box("s3").Text("LinkEngine.UI.Paper.Gallery").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
        }
    }

    // ================================================================ overlays (plain elements, state-driven)
    private void BuildMenuOverlay(PaperUi ui, PaperTheme t)
    {
        float h = 4 + 26 * 4 + 9 + 4 + 4;
        float x = Math.Clamp(_menuX, 4f, MathF.Max(4f, ui.Width - _menuW - 4f));
        float y = Math.Clamp(_menuY, 4f, MathF.Max(4f, ui.Height - h - 4f));
        ui.Backdrop("pd_menu.backdrop", () => { MenuOpen = false; LastAction = "menu dismissed"; });
        using (ui.PopupPanel("pd_menu.panel", x, y, _menuW).Padding(4).Gap(1f).Enter())
        {
            ui.MenuItem("item", 0, "New Scene", () => { MenuOpen = false; LastAction = "menu: new scene"; }, "Ctrl+N", "scene").Name("pd_menu.item.0");
            ui.MenuItem("item", 1, "Save Scene", () => { MenuOpen = false; LastAction = "menu: save scene"; }, "Ctrl+S", "save").Name("pd_menu.item.1");
            ui.Box("sep", 0).Height(1).Margin(4, 4).BackgroundColor(t.BorderSoft).IsNotInteractable();
            ui.MenuItem("item", 3, "Duplicate", null, "Ctrl+D", "duplicate", enabled: false).Name("pd_menu.item.3");
            ui.MenuItem("item", 4, "Delete", () => { Counter = 0; MenuOpen = false; LastAction = "menu: delete"; }, "Del", "trash").Name("pd_menu.item.4");
        }
    }

    private void BuildDialogOverlay(PaperUi ui, PaperTheme t)
    {
        float x = MathF.Max(8f, (ui.Width - 380f) * 0.5f), y = MathF.Max(8f, (ui.Height - 196f) * 0.5f);
        ui.Backdrop("pd_dialog.backdrop", () => { DialogOpen = false; DialogClosed++; LastAction = "dialog dismissed"; }, 0.35f);
        using (ui.PopupPanel("pd_dialog.panel", x, y, 380f, 196f).Padding(18).Gap(10).Enter())
        {
            using (ui.Row("dlg_head").Width(UnitValue.Stretch()).Gap(10).AlignItems(UiAlign.Center).Enter())
            {
                ui.Box("dlg_icon").Size(22).Icon("info", 20, t.Accent).IsNotInteractable();
                ui.Box("dlg_title").Text("Create new scene?").FontSize(16f).Bold().TextColor(t.Text).IsNotInteractable();
            }
            ui.Box("dlg_msg").Text("This dialog is a Paper overlay: a Backdrop shield plus a PopupPanel on the overlay layer, both declared while the caller's state says it is open. Closing is ordinary widget logic.").FontSize(12.5f).TextColor(t.TextDim).TextWrap().IsNotInteractable();
            ui.Spacer("dlg_sp", 1f);
            using (ui.Row("dlg_row").Width(UnitValue.Stretch()).Gap(8).JustifyContent(UiJustify.End).Enter())
            {
                ui.Button("pd_dialog_cancel", "Cancel", () => { DialogOpen = false; DialogClosed++; LastAction = "dialog cancelled"; }, ButtonVariant.Flat).Width(96);
                ui.Button("pd_dialog_ok", "Create", () => { DialogOpen = false; DialogClosed++; LastAction = "dialog confirmed"; Counter++; }, ButtonVariant.Primary, icon: "check").Width(104);
            }
        }
    }
}
