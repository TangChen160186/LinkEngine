using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Trellis Preferences window: category rail (Editor Style / Fonts) and a scrollable page. Every control applies
/// immediately and persists to ProjectSettings/EditorStyle.json; the live preview uses real Trellis widgets.
/// </summary>
public sealed class PreferencesPanel : EditorPanel
{
    private enum Page { Style, Fonts }
    private Page _page = Page.Style;
    private readonly ScrollView _scroll;
    private readonly Body _body;

    private const float RailW = 136f;
    private static readonly (string key, string name, string accent)[] Presets =
    {
        ("Graphite", "Graphite", "#4C9AFF"), ("Midnight", "Midnight", "#9D8CFF"), ("Light", "Light", "#2F7DE1"), ("HighContrast", "High Contrast", "#FFC83D"),
    };
    private static readonly string[] AccentSwatches = { "#4C9AFF", "#6C8CFF", "#9D8CFF", "#E36FB4", "#F2734D", "#F2A93B", "#43C59E", "#2EC4D6" };
    private static readonly (string key, string label, string hint, Func<EditorStyleConfig, string> get, Action<EditorStyleConfig, string> set, string def)[] FontSlots =
    {
        ("regular", "UI Regular", "Interface labels, values and body text", c => c.RegularFont, (c, v) => c.RegularFont = v, new EditorStyleConfig().RegularFont),
        ("bold", "UI Bold", "Component titles, headings and selected tabs", c => c.BoldFont, (c, v) => c.BoldFont = v, new EditorStyleConfig().BoldFont),
        ("mono", "Monospace", "Numeric fields, paths and code samples", c => c.MonoFont, (c, v) => c.MonoFont = v, new EditorStyleConfig().MonoFont),
        ("monobold", "Monospace Bold", "Bold monospace accents", c => c.MonoBoldFont, (c, v) => c.MonoBoldFont = v, new EditorStyleConfig().MonoBoldFont),
    };

    private TextField _hexField, _prevText, _prevField;
    private Slider _fsSlider, _dnSlider, _crSlider, _prevSlider;
    private Checkbox _prevCheck;
    private Button _prevPrimary, _prevDefault, _openFonts, _resetButton, _resetFonts;
    private readonly TextField[] _fontFields = new TextField[4];
    private readonly Button[] _fontBrowse = new Button[4], _fontReset = new Button[4];
    private string _prevTextValue = "Text field";
    private bool _prevCheckValue = true;
    private float _prevSliderValue = 0.55f;
    private readonly List<Widget> _styleWidgets = new(), _fontWidgets = new();
    private UiRect _size;
    private float _bodyHeight = 800f;
    private readonly Dictionary<string, UiRect> _hitRects = new(); // local (panel) rects of custom-drawn hits
    // computed content rects for drawn preview
    private UiRect _previewRect, _fontsPreviewRect;

    private sealed class Body : SlotWidget
    {
        private readonly PreferencesPanel _p;
        public Body(PreferencesPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, _p._bodyHeight);
        protected override void ArrangeCore(UiRect rect) { float before = _p._bodyHeight; _p.BodyLayout(this, rect); ArrangeSlotChildren(rect); if (MathF.Abs(before - _p._bodyHeight) > 0.5f) InvalidateLayout(); }
        protected override void OnPaint(UiPainter p) => _p.BodyPaint(this, p);
    }

    public PreferencesPanel(EditorApplication app) : base(app)
    {
        Name = "panel.preferences";
        _body = new Body(this) { Name = "prefs.body" };
        _scroll = new ScrollView(_body) { Name = "prefs_scroll" };
        Add(_scroll);
        BuildControls();
    }

    private void Apply(EditorStyleConfig cfg)
    {
        St.ApplyStyleConfig(cfg);
        App.Fonts.SetFontPaths(cfg.RegularFont, cfg.BoldFont, cfg.MonoFont, cfg.MonoBoldFont);
    }

    private static bool IsKnownPreset(string preset) { foreach (var p in Presets) if (p.key.Equals(preset, StringComparison.OrdinalIgnoreCase)) return true; return false; }

    private static string NormalizeHex(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s.Trim(); if (!s.StartsWith('#')) s = "#" + s;
        string body = s[1..]; if (body.Length != 6) return "";
        foreach (char c in body) if (!Uri.IsHexDigit(c)) return "";
        return "#" + body.ToUpperInvariant();
    }

    private void BuildControls()
    {
        var t = T;
        _hexField = new TextField { Name = "pref_hex", Placeholder = "#4C9AFF", Mono = true };
        _hexField.Submitted = s => { string h = NormalizeHex(s); if (h.Length > 0 && !h.Equals(St.StyleConfig.AccentHex, StringComparison.OrdinalIgnoreCase)) { St.StyleConfig.AccentHex = h; Apply(St.StyleConfig); } };
        _fsSlider = new Slider("Base Font Size", 16f, 11f, 24f, null, 92f) { Name = "pref_fs" };
        _fsSlider.BindValue(() => St.StyleConfig.FontSize, v => { float n = MathF.Round(v); if (MathF.Abs(n - St.StyleConfig.FontSize) > 0.01f) { St.StyleConfig.FontSize = n; Apply(St.StyleConfig); } });
        _dnSlider = new Slider("UI Density", 1f, 0.85f, 1.25f, null, 78f) { Name = "pref_dn" };
        _dnSlider.BindValue(() => St.StyleConfig.Density, v => { float n = MathF.Round(v * 20f) / 20f; if (MathF.Abs(n - St.StyleConfig.Density) > 0.001f) { St.StyleConfig.Density = n; Apply(St.StyleConfig); } });
        _crSlider = new Slider("Corner Radius", 6f, 0f, 14f, null, 92f) { Name = "pref_cr" };
        _crSlider.BindValue(() => St.StyleConfig.CornerRadius, v => { float n = MathF.Round(v); if (MathF.Abs(n - St.StyleConfig.CornerRadius) > 0.01f) { St.StyleConfig.CornerRadius = n; Apply(St.StyleConfig); } });
        _openFonts = new Button("Open Fonts Page", () => { _page = Page.Fonts; _scroll.ScrollY = 0; InvalidateLayout(); }, ButtonVariant.Default, "script") { Name = "pref_open_fonts" };
        _prevText = new TextField { Name = "pref_prev_text", Placeholder = "Text field" };
        _prevText.Changed = v => _prevTextValue = v;
        _prevPrimary = new Button("Primary", () => St.Hint("Preview button — primary"), ButtonVariant.Primary) { Name = "pref_prev_primary" };
        _prevDefault = new Button("Default", () => St.Hint("Preview button — default")) { Name = "pref_prev_default" };
        _prevCheck = new Checkbox("Cast Shadows", true, v => _prevCheckValue = v) { Name = "pref_prev_check" };
        _prevSlider = new Slider("", 0.55f, 0f, 1f, v => _prevSliderValue = v, 0f) { Name = "pref_prev_slider" };
        _resetButton = new Button("Reset to Defaults", () =>
        {
            var fresh = new EditorStyleConfig(); var cfg = St.StyleConfig;
            cfg.Preset = fresh.Preset; cfg.AccentHex = fresh.AccentHex; cfg.FontSize = fresh.FontSize; cfg.CornerRadius = fresh.CornerRadius; cfg.Density = fresh.Density;
            Apply(cfg); InvalidateLayout();
        }, ButtonVariant.Default, "refresh") { Name = "pref_reset" };
        _styleWidgets.AddRange(new Widget[] { _hexField, _fsSlider, _dnSlider, _crSlider, _openFonts, _prevText, _prevPrimary, _prevDefault, _prevCheck, _prevSlider, _resetButton });

        for (int i = 0; i < FontSlots.Length; i++)
        {
            int idx = i; var slot = FontSlots[i];
            var f = new TextField { Name = "pref_font_" + slot.key, Placeholder = slot.def, Mono = true };
            f.Submitted = s => SetFont(idx, s);
            var b = new Button("Browse…", () => BrowseFont(idx), ButtonVariant.Default, "folder-open") { Name = "pref_font_" + slot.key + "_browse" };
            var r = new Button("Reset", () => SetFont(idx, FontSlots[idx].def), ButtonVariant.Default, "refresh") { Name = "pref_font_" + slot.key + "_reset" };
            _fontFields[i] = f; _fontBrowse[i] = b; _fontReset[i] = r;
            _fontWidgets.AddRange(new Widget[] { f, b, r });
        }
        _resetFonts = new Button("Reset All Fonts", () => { foreach (var slot in FontSlots) slot.set(St.StyleConfig, slot.def); Apply(St.StyleConfig); InvalidateLayout(); }, ButtonVariant.Default, "refresh") { Name = "pref_fonts_reset_all" };
        _fontWidgets.Add(_resetFonts);
    }

    protected override void OnLayout(UiRect s)
    {
        _size = s;
        Place(_scroll, RailW + 1f, 0f, MathF.Max(1f, s.W - RailW - 1f), s.H);
    }
    protected override void OnPaintPanel(UiPainter p)
    {
        var t = T; float W = _size.W, H = _size.H;
        // rail
        p.FillRect(new RectF(Bounds.X, Bounds.Y, RailW, H), t.PanelAlt);
        p.FillRect(new RectF(Bounds.X + RailW - 1f, Bounds.Y, 1f, H), t.Border);
        _hitRects.Clear();
        float ry = 14f;
        void PageItem(string id, string label, string icon, Page page)
        {
            var local = new RectF(8f, ry, RailW - 16f, 30f); var wr = local.Offset(Bounds.X, Bounds.Y);
            bool active = _page == page; bool hover = HoverLocal(local);
            if (active) p.FillRect(wr, t.Selection, 5f); else if (hover) p.FillRect(wr, t.Hover, 5f);
            if (active) p.FillRect(new RectF(wr.X, wr.Y, 2.5f, wr.H), t.Accent, 1.25f);
            p.DrawIcon(icon, wr.X + 9f, wr.Center.Y - 7f, 15f, active ? t.Accent : t.TextDim);
            p.Label(label, wr.X + 31f, CY(wr.Center.Y, t.BaseFontSize, active), wr.W - 36f, active ? t.Text : t.TextDim, t.BaseFontSize, active);
            _hitRects[id] = local; PublishRegion(id, wr);
            ry += 34f;
        }
        PageItem("prefs_page_style", "Editor Style", "settings", Page.Style);
        PageItem("prefs_page_fonts", "Fonts", "script", Page.Fonts);
        float footLine = LH(t.SmallFontSize - 1f) + 1f;
        var si = new RectF(Bounds.X + 14f, Bounds.Y + H - 16f - footLine * 3f - 16f, 13f, 13f); p.DrawIcon("save", si.X, si.Y, 13f, t.TextDisabled);
        for (int i = 0; i < 3; i++)
            p.Label(i == 0 ? "Auto-saved to" : i == 1 ? "ProjectSettings/" : "EditorStyle.json", Bounds.X + 14f, Bounds.Y + H - 16f - footLine * (3 - i), RailW - 22f, t.TextDisabled, t.SmallFontSize - 1f);
    }

    // ================================================================ body (page content)
    private float HeaderH => LH(T.HeaderFontSize + 1f);
    private float SmallH => LH(T.SmallFontSize);

    private void BodyLayout(Body body, UiRect rect)
    {
        float W = rect.W; float x = 18f, w = W - 44f;
        foreach (var sw in _styleWidgets) sw.IsVisible = _page == Page.Style;
        foreach (var fw in _fontWidgets) fw.IsVisible = _page == Page.Fonts;
        _hitRects.Clear();
        if (_page == Page.Style) LayoutStyle(body, x, w);
        else LayoutFonts(body, x, w);
    }

    private void LayoutStyle(Body body, float x, float w)
    {
        float y = 14f + HeaderH + 4f;
        y += ParagraphHeight(w, "Configure the look and density of the tool UI. Changes apply immediately and are saved to ProjectSettings/EditorStyle.json.", T.SmallFontSize + 0.5f) + 10f;
        // section THEME PRESET
        y += SmallH + 8f;
        float gap = 10f, cw = (w - gap * (Presets.Length - 1)) / Presets.Length, cardH = 64f;
        for (int i = 0; i < Presets.Length; i++)
        {
            _hitRects["pref_preset_" + Presets[i].key] = new RectF(x + i * (cw + gap), y, cw, cardH + 6f + LH(T.SmallFontSize + 1f));
        }
        y += cardH + 6f + LH(T.SmallFontSize + 1f) + 10f;
        y += SmallH + 8f; // ACCENT COLOR title
        for (int i = 0; i < AccentSwatches.Length; i++) _hitRects["pref_accent_" + i] = new RectF(x + i * 36f, y, 28f, 28f);
        body.Place(_hexField, x + 8 * 36f + 42f, y + 1f, 94f, 26f);
        y += 44f;
        float colGap = 22f, colW = (w - colGap) * 0.5f;
        float ly = y, ry = y;
        // sliders with labels+hints above
        float step = LH(T.SmallFontSize + 1f) + 2f + 30f + 12f;
        body.Place(_fsSlider, x, ly + LH(T.SmallFontSize + 1f) + 2f, colW, 26f);
        body.Place(_dnSlider, x, ly + step + LH(T.SmallFontSize + 1f) + 2f, colW, 26f);
        ly += step * 2f;
        body.Place(_crSlider, x + colW + colGap, ry + LH(T.SmallFontSize + 1f) + 2f, colW, 26f);
        float cardY = ry + step;
        body.Place(_openFonts, x + colW + colGap + 12f, cardY + 110f - 32f, 128f, 26f);
        ry = cardY + 110f;
        _hitRects["prefs.fonts_card"] = new RectF(x + colW + colGap, cardY, colW, 110f);
        y = MathF.Max(ly, ry + 6f);
        // LIVE PREVIEW section title
        y += SmallH + 8f;
        _previewRect = new RectF(x, y, w, 162f);
        float splitX = x + w * 0.56f, lx = x + 14f, lw = splitX - lx - 12f;
        float lyBase = y + 39f + LH(T.BaseFontSize + 1f) + 3f + 27f;
        body.Place(_prevText, lx, lyBase, lw, 27f);
        body.Place(_prevPrimary, lx, lyBase + 33f, 84f, 27f);
        body.Place(_prevDefault, lx + 90f, lyBase + 33f, 84f, 27f);
        float rx2 = splitX + 14f, rw2 = x + w - rx2 - 12f;
        float chipY = y + 39f + LH(T.BaseFontSize + 1f) + 3f;
        body.Place(_prevCheck, rx2, chipY + 32f, rw2, 24f);
        body.Place(_prevSlider, rx2, chipY + 62f, rw2, 24f);
        y += 162f + 16f;
        body.Place(_resetButton, x, y, 172f, 30f);
        y += 38f;
        y += ParagraphHeight(w, "Reset restores the theme preset, accent colour, font size, corner radius and density. Font files are reset on the Fonts page.", T.SmallFontSize - 1f) + 8f;
        _bodyHeight = MathF.Max(600f, y + 22f);
    }

    private void LayoutFonts(Body body, float x, float w)
    {
        float y = 14f + HeaderH + 4f;
        y += ParagraphHeight(w, "TrueType / OpenType files used by the editor UI. A missing file falls back to the system font. Changes apply immediately and are saved with the rest of the editor style.", T.SmallFontSize + 0.5f) + 12f;
        float rowBaseH = LH(T.BaseFontSize);
        float browseW = 82f, resetW = 64f, fieldW = w - browseW - resetW - 12f;
        for (int i = 0; i < FontSlots.Length; i++)
        {
            var slot = FontSlots[i];
            if (!_fontFields[i].IsFocused) _fontFields[i].Text = slot.get(St.StyleConfig);
            y += rowBaseH + 4f;
            body.Place(_fontFields[i], x, y, fieldW, 28f);
            body.Place(_fontBrowse[i], x + fieldW + 6f, y, browseW, 28f);
            body.Place(_fontReset[i], x + fieldW + 6f + browseW + 6f, y, resetW, 28f);
            y += 32f;
            y += LH(T.SmallFontSize - 1f) + 14f;
        }
        body.Place(_resetFonts, x, y, 168f, 30f);
        y += 44f;
        y += SmallH + 8f; // PREVIEW title
        _fontsPreviewRect = new RectF(x, y, w, 108f);
        y += 108f + 12f + 8f;
        _bodyHeight = MathF.Max(600f, y + 16f);
    }

    private float ParagraphHeight(float w, string text, float fs)
    {
        float lh = LH(fs); int lines = 1; float cur = 0f;
        foreach (var word in text.Split(' '))
        {
            float ww = TW(word + " ", fs);
            if (cur + ww > w && cur > 0) { lines++; cur = 0; }
            cur += ww;
        }
        return lines * (lh + 1f);
    }

    private float DrawParagraph(UiPainter p, float ox, float oy, float x, float y, float w, string text, UiColor c, float fs)
    {
        float lh = LH(fs) + 1f; float cur = 0f; string line = "";
        void Flush() { if (line.Length == 0) return; p.Label(line, ox + x, oy + y, w, c, fs, false, false, 0, false); y += lh; }
        foreach (var word in text.Split(' '))
        {
            string cand = line.Length == 0 ? word : line + " " + word;
            if (TW(cand, fs) > w && line.Length > 0) { Flush(); line = word; } else line = cand;
            cur = TW(line, fs);
        }
        if (line.Length > 0) { p.Label(line, ox + x, oy + y, w, c, fs, false, false, 0, false); y += lh; }
        return y;
    }

    private void BodyPaint(Body body, UiPainter p)
    {
        var st = St; var cfg = st.StyleConfig; var t = T;
        float ox = body.Bounds.X, oy = body.Bounds.Y; float x = 18f, w = body.Bounds.W - 44f;
        var lm = LocalMouse - new Vector2(ox, oy);
        bool blocked = Ui.HasBlockingOverlay;
        if (_page == Page.Style) PaintStyle(p, st, cfg, t, ox, oy, x, w, lm, blocked);
        else PaintFonts(p, st, cfg, t, ox, oy, x, w);
        body.PublishRegion("prefs.body", body.Bounds);
    }

    private void PaintStyle(UiPainter p, EditorState st, EditorStyleConfig cfg, UiTheme t, float ox, float oy, float x, float w, Vector2 lm, bool blocked)
    {
        float y = 14f;
        p.Label("Editor Style", ox + x, oy + y, w, t.Text, t.HeaderFontSize + 1f, true);
        y += HeaderH + 4f;
        y = DrawParagraph(p, ox, oy, x, y, w, "Configure the look and density of the tool UI. Changes apply immediately and are saved to ProjectSettings/EditorStyle.json.", t.TextDim, t.SmallFontSize + 0.5f) + 10f;
        // theme presets
        p.Label("THEME PRESET", ox + x, oy + y, w, t.TextDim, t.SmallFontSize, true);
        y += SmallH + 8f;
        float gap = 10f, cw = (w - gap * (Presets.Length - 1)) / Presets.Length, cardH = 64f;
        for (int i = 0; i < Presets.Length; i++)
        {
            var pr = Presets[i];
            var local = new RectF(x + i * (cw + gap), y, cw, cardH); var wr = local.Offset(ox, oy);
            bool active = cfg.Preset.Equals(pr.key, StringComparison.OrdinalIgnoreCase) || (pr.key == "Graphite" && !IsKnownPreset(cfg.Preset));
            bool hover = !blocked && local.Contains(lm);
            var preview = UiTheme.Preset(pr.key).WithAccent(UiColor.FromHex(pr.accent));
            p.Shadow(wr, t.CornerRadius, active ? 10f : 5f, active ? 0.8f : 0.35f);
            p.FillRect(wr, preview.WindowBg, t.CornerRadius);
            p.StrokeRect(wr, active ? t.Accent : (hover ? t.BorderStrong : t.Border), active ? 2f : 1f, t.CornerRadius);
            float pad = 8f, innerW = wr.W - pad * 2f;
            p.FillRect(new RectF(wr.X + pad, wr.Y + pad, innerW, 11f), preview.ToolbarBg, 3.5f);
            float bodyY = wr.Y + pad + 15f, bodyH = wr.H - pad * 2f - 18f;
            p.FillRect(new RectF(wr.X + pad, bodyY, innerW * 0.34f, bodyH), preview.PanelBg, 3.5f);
            p.FillRect(new RectF(wr.X + pad + innerW * 0.34f + 4f, bodyY, innerW * 0.66f - 4f, bodyH), preview.PanelAlt, 3.5f);
            p.Circle(wr.X + pad + 5f, wr.Y + pad + 5.5f, 2.6f, UiColor.FromHex(pr.accent));
            float tx = wr.X + pad + innerW * 0.34f + 11f, tw2 = innerW * 0.66f - 30f;
            p.FillRect(new RectF(tx, bodyY + 6f, tw2 * 0.68f, 5f), preview.Accent, 2.5f);
            p.FillRect(new RectF(tx, bodyY + 16f, tw2, 4f), preview.TextDim.WithAlpha(0.5f), 2f);
            p.FillRect(new RectF(tx, bodyY + 25f, tw2 * 0.58f, 4f), preview.TextDim.WithAlpha(0.35f), 2f);
            p.Label(pr.name, wr.X, wr.Y + wr.H + 6f, wr.W, active ? t.Text : t.TextDim, t.SmallFontSize + 1f, active, false, 1);
            PublishRegion("pref_preset_" + pr.key, wr);
            _hitRects["pref_preset_" + pr.key] = local;
        }
        y += cardH + 6f + LH(t.SmallFontSize + 1f) + 10f;
        // accent colours
        p.Label("ACCENT COLOR", ox + x, oy + y, w, t.TextDim, t.SmallFontSize, true);
        y += SmallH + 8f;
        for (int i = 0; i < AccentSwatches.Length; i++)
        {
            string hex = AccentSwatches[i]; var col = UiColor.FromHex(hex);
            var local = new RectF(x + i * 36f, y, 28f, 28f); var sw = local.Offset(ox, oy);
            bool selected = cfg.AccentHex.Equals(hex, StringComparison.OrdinalIgnoreCase);
            bool hover = !blocked && local.Contains(lm);
            p.FillRect(sw, col, 7f);
            p.StrokeRect(sw, selected ? t.Text : hover ? t.BorderStrong : UiColor.Transparent, selected ? 2f : 1.5f, 7f);
            PublishRegion("pref_accent_" + i, sw);
            _hitRects["pref_accent_" + i] = local;
        }
        p.Label("Hex", ox + x + 8 * 36f + 8f, CY(oy + y + 14f, t.BaseFontSize), 30f, t.TextDim, t.BaseFontSize);
        y += 44f;
        // sliders (two columns)
        float colGap = 22f, colW = (w - colGap) * 0.5f;
        float ly = y, ry = y;
        void SliderCell(string label, string hint, float sx, ref float sy)
        {
            float titleH = LH(t.SmallFontSize + 1f);
            p.Label(label, ox + sx, oy + sy, colW, t.Text, t.SmallFontSize + 1f, true);
            if (!string.IsNullOrEmpty(hint)) p.Label(hint, ox + sx, oy + sy + 1f, colW, t.TextDisabled, t.SmallFontSize - 1f, false, false, 2);
            sy += titleH + 2f + 30f + 12f;
        }
        SliderCell("Base Font Size", "11 – 24 px", x, ref ly);
        SliderCell("UI Density", "Hierarchy row height · 0.85 – 1.25", x, ref ly);
        SliderCell("Corner Radius", "0 – 14", x + colW + colGap, ref ry);
        // fonts card
        {
            var card = new RectF(x + colW + colGap, ry, colW, 110f);
            var wr = card.Offset(ox, oy);
            p.FillRect(wr, t.PanelAlt, t.CornerRadius);
            p.DrawIcon("script", wr.X + 12f, wr.Y + 10f, 16f, t.Accent);
            p.Label("Fonts", wr.X + 34f, wr.Y + 9f, MathF.Max(10f, wr.W - 46f), t.Text, t.BaseFontSize, true);
            DrawParagraph(p, ox, oy, card.X + 12f, card.Y + 34f, card.W - 24f, "UI, bold and monospace font files live on their own page.", t.TextDim, t.SmallFontSize);
            _ = _openFonts;
        }
        ry += 110f;
        // live preview
        float pvY = MathF.Max(ly, ry + 6f) + SmallH + 8f;
        p.Label("LIVE PREVIEW", ox + x, oy + pvY, w, t.TextDim, t.SmallFontSize, true);
        pvY += SmallH + 8f;
        var pv = new RectF(x, pvY, w, 162f); var pr2 = pv.Offset(ox, oy);
        p.FillRect(pr2, t.PanelBg, t.CornerRadius);
        p.StrokeRect(pr2, t.Border, 1f, t.CornerRadius);
        p.PushClip(pr2.Inset(1f));
        p.FillRect(new RectF(pr2.X + 1f, pr2.Y + 1f, pr2.W - 2f, 29f), t.TabBarBg, MathF.Max(0f, t.CornerRadius - 1f));
        p.FillRect(new RectF(pr2.X + 1f, pr2.Y + 18f, pr2.W - 2f, 12f), t.TabBarBg);
        p.FillRect(new RectF(pr2.X, pr2.Y + 30f, pr2.W, 1f), t.Border);
        var tab = new RectF(pr2.X + 8f, pr2.Y + 4f, 94f, 24f);
        p.FillRect(tab, t.TabActiveBg, 5f);
        p.FillRect(new RectF(tab.X + 8f, tab.Y + tab.H - 2.5f, 32f, 2.2f), t.Accent, 1.1f);
        p.DrawIcon("scene", tab.X + 9f, tab.Center.Y - 7f, 14f, t.Accent);
        p.Label("Scene", tab.X + 28f, CY(tab.Center.Y, t.SmallFontSize + 1f), tab.W - 32f, t.Text, t.SmallFontSize + 1f);
        p.DrawIcon("animator", tab.Right + 14f, tab.Center.Y - 7f, 14f, t.TextDim);
        p.Label("Animator", tab.Right + 32f, CY(tab.Center.Y, t.SmallFontSize + 1f), 90f, t.TextDim, t.SmallFontSize + 1f);
        float split = pr2.X + pr2.W * 0.56f;
        p.FillRect(new RectF(split, pr2.Y + 31f, 1f, pr2.H - 32f), t.Border);
        p.Label("Inspector", pr2.X + 14f, pr2.Y + 39f, split - pr2.X - 26f, t.Text, t.BaseFontSize + 1f, true);
        float ly0 = pr2.Y + 39f + LH(t.BaseFontSize + 1f) + 3f;
        p.Label("Base Color", pr2.X + 14f, CY(ly0 + 11f, t.SmallFontSize + 1f), 80f, t.TextDim, t.SmallFontSize + 1f);
        p.FillRect(new RectF(pr2.X + 98f, ly0, 22f, 22f), t.Accent, 4f);
        p.Label("#" + t.Accent.WithAlpha(1f).ToHex(), pr2.X + 128f, CY(ly0 + 11f, t.SmallFontSize + 1f), MathF.Max(10f, split - pr2.X - 150f), t.Text, t.SmallFontSize + 1f, false, true);
        float rx2 = split + 14f, rw2 = pr2.Right - rx2 - 12f;
        p.Label("Animator", rx2, pr2.Y + 39f, rw2, t.Text, t.BaseFontSize + 1f, true);
        float chipY = pr2.Y + 39f + LH(t.BaseFontSize + 1f) + 3f;
        string chipText = "Forward+ PBR";
        float chipW = MathF.Min(rw2, TW(chipText, t.SmallFontSize, true) + 22f);
        var chip = new RectF(rx2, chipY, chipW, 24f);
        p.FillRect(chip, t.AccentSoft, 12f);
        p.StrokeRect(chip, t.Accent.WithAlpha(0.8f), 1f, 12f);
        p.Label(chipText, chip.X, CY(chip.Center.Y, t.SmallFontSize, true), chip.W, t.Accent, t.SmallFontSize, true, false, 1);
        p.PopClip();
        float py = pvY + 162f + 16f;
        float resetNoteY = pvY + 162f + 16f + 38f;
        DrawParagraph(p, ox, oy, x, resetNoteY, w, "Reset restores the theme preset, accent colour, font size, corner radius and density. Font files are reset on the Fonts page.", t.TextDisabled, t.SmallFontSize - 1f);
    }

    private void PaintFonts(UiPainter p, EditorState st, EditorStyleConfig cfg, UiTheme t, float ox, float oy, float x, float w)
    {
        float y = 14f;
        p.Label("Fonts", ox + x, oy + y, w, t.Text, t.HeaderFontSize + 1f, true);
        y += HeaderH + 4f;
        y = DrawParagraph(p, ox, oy, x, y, w, "TrueType / OpenType files used by the editor UI. A missing file falls back to the system font. Changes apply immediately and are saved with the rest of the editor style.", t.TextDim, t.SmallFontSize + 0.5f) + 12f;
        float rowBaseH = LH(t.BaseFontSize);
        for (int i = 0; i < FontSlots.Length; i++)
        {
            var slot = FontSlots[i];
            string path = slot.get(cfg); bool exists = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
            p.Label(slot.label, ox + x, oy + y, MathF.Max(10f, w - 160f), t.Text, t.BaseFontSize, true);
            p.Label(exists ? "loaded" : "not found · fallback", ox + x, CY(oy + y + rowBaseH * 0.5f, t.SmallFontSize), w, exists ? t.Success : t.Warning, t.SmallFontSize, false, false, 2);
            y += rowBaseH + 4f + 32f;
            p.Label(slot.hint, ox + x, oy + y, w, t.TextDisabled, t.SmallFontSize - 1f);
            y += LH(t.SmallFontSize - 1f) + 14f;
        }
        y += 44f; // reset-all button placed by layout
        p.Label("PREVIEW", ox + x, oy + y, w, t.TextDim, t.SmallFontSize, true);
        y += SmallH + 8f;
        var pv = new RectF(x, y, w, 108f); var pr = pv.Offset(ox, oy);
        p.FillRect(pr, t.PanelBg, t.CornerRadius); p.StrokeRect(pr, t.Border, 1f, t.CornerRadius);
        float py = pr.Y + 11f, capW = 74f, lineW = pr.W - 28f - capW; float sampleY = y + 11f;
        void Sample(string text, float size, bool bold, bool mono, string caption)
        {
            float lh = LH(size, bold, mono);
            p.Label(text, pr.X + 14f, pr.Y + (py - oy), lineW, t.Text, size, bold, mono);
            p.Label(caption, pr.X, py + (lh - LH(t.SmallFontSize)) * 0.5f, pr.W - 14f, t.TextDisabled, t.SmallFontSize, false, false, 2);
            py += MathF.Max(lh, LH(t.SmallFontSize)) + 5f;
        }
        Sample("The quick brown fox jumps over the lazy dog 0123456789", t.BaseFontSize, false, false, "Regular");
        Sample("The quick brown fox jumps over the lazy dog 0123456789", t.BaseFontSize, true, false, "Bold");
        Sample("foreach (var go in scene.AllObjects()) { ... }", t.SmallFontSize + 1f, false, true, "Mono");
    }

    // ================================================================ actions
    private void SetFont(int slotIndex, string path)
    {
        var slot = FontSlots[slotIndex]; var cfg = St.StyleConfig;
        path = (path ?? "").Trim();
        slot.set(cfg, path); Apply(cfg);
        string name = string.IsNullOrEmpty(path) ? "(empty)" : Path.GetFileName(path);
        St.Hint(File.Exists(path) ? $"Font updated: {name}" : $"Font '{name}' not found — falling back to the system font");
        if (!_fontFields[slotIndex].IsFocused) _fontFields[slotIndex].Text = path;
    }

    private void BrowseFont(int slotIndex)
    {
        try
        {
            using var dlg = new System.Windows.Forms.OpenFileDialog
            {
                Title = "Select " + FontSlots[slotIndex].label + " font",
                Filter = "Font files (*.ttf;*.otf;*.ttc)|*.ttf;*.otf;*.ttc|All files (*.*)|*.*",
                CheckFileExists = true,
                InitialDirectory = Directory.Exists(@"C:\Windows\Fonts") ? @"C:\Windows\Fonts" : "",
            };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) SetFont(slotIndex, dlg.FileName);
        }
        catch (Exception ex) { LinkEngine.Core.Logger.Warn($"Font picker failed: {ex.Message}", "Editor"); }
    }

    public override void OnClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        // rail clicks
        if (lm.X < RailW)
        {
            if (_hitRects.TryGetValue("prefs_page_style", out var r1) && r1.Contains(lm)) { _page = Page.Style; _scroll.ScrollY = 0; InvalidateLayout(); e.Handle(); }
            else if (_hitRects.TryGetValue("prefs_page_fonts", out var r2) && r2.Contains(lm)) { _page = Page.Fonts; _scroll.ScrollY = 0; InvalidateLayout(); e.Handle(); }
            return;
        }
        if (lm.X <= RailW + 1f) return;
        if (_page != Page.Style) return;
        var cfg = St.StyleConfig;
        // custom-drawn hit rects live in body content coordinates
        var bodyLocal = e.Position - new Vector2(_body.Bounds.X, _body.Bounds.Y);
        foreach (var pr in Presets)
        {
            if (_hitRects.TryGetValue("pref_preset_" + pr.key, out var r) && r.Contains(bodyLocal))
            {
                cfg.Preset = pr.key; cfg.AccentHex = pr.accent; Apply(cfg); InvalidateLayout(); e.Handle(); return;
            }
        }
        for (int i = 0; i < AccentSwatches.Length; i++)
        {
            if (_hitRects.TryGetValue("pref_accent_" + i, out var r) && r.Contains(bodyLocal))
            {
                if (!cfg.AccentHex.Equals(AccentSwatches[i], StringComparison.OrdinalIgnoreCase)) { cfg.AccentHex = AccentSwatches[i]; Apply(cfg); }
                e.Handle(); return;
            }
        }
    }
}
