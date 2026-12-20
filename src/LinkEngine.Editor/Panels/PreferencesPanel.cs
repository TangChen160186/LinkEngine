using LinkEngine.Core;
using LinkEngine.UI;
using DialogResult = System.Windows.Forms.DialogResult;
using OpenFileDialog = System.Windows.Forms.OpenFileDialog;

namespace LinkEngine.Editor;

/// <summary>
/// Preferences floating window (Edit ▸ Preferences…): a left category rail (Editor Style / Fonts) and a scrollable
/// page on the right. Every control applies immediately and is persisted to ProjectSettings/EditorStyle.json; the
/// live preview is built from real widgets so it reflects theme, font and radius changes exactly.
/// </summary>
public sealed class PreferencesPanel
{
    private readonly EditorApplication _app;
    private enum Page { Style, Fonts }
    private Page _page = Page.Style;
    private float _scrollY, _contentH;
    private string _prevText = "Text field";
    private bool _prevCheck = true;
    private float _prevSlider = 0.55f;

    // keys match UiTheme.Create ("HighContrast" has no space); display names are separate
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

    public PreferencesPanel(EditorApplication app) { _app = app; }

    private void Apply(EditorStyleConfig cfg)
    {
        var app = _app; var st = app.State;
        st.ApplyStyleConfig(cfg);
        app.Ui.Theme = st.Theme;
        app.Fonts.SetFontPaths(cfg.RegularFont, cfg.BoldFont, cfg.MonoFont, cfg.MonoBoldFont);
    }

    private static bool IsKnownPreset(string preset) { foreach (var p in Presets) if (p.key.Equals(preset, StringComparison.OrdinalIgnoreCase)) return true; return false; }

    // ================================================================ layout helpers
    private static float SectionTitle(UiContext ui, float x, float y, float w, string text)
    {
        var t = ui.Theme;
        ui.Label(text, x, y, w, t.TextDim, t.SmallFontSize, true);
        return y + ui.Fonts.Get(t.SmallFontSize).LineHeight + 8f;
    }

    private static List<string> WrapLines(UiContext ui, string text, float maxW, float fontSize)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;
        foreach (var raw in text.Split('\n'))
        {
            var words = raw.Split(' ');
            string cur = "";
            foreach (var word in words)
            {
                string cand = cur.Length == 0 ? word : cur + " " + word;
                if (ui.TextWidth(cand, fontSize) <= maxW) { cur = cand; continue; }
                if (cur.Length > 0) { lines.Add(cur); cur = ""; }
                if (ui.TextWidth(word, fontSize) > maxW)
                {
                    string part = "";
                    foreach (char ch in word)
                    {
                        if (part.Length > 0 && ui.TextWidth(part + ch, fontSize) > maxW) { lines.Add(part); part = ""; }
                        part += ch;
                    }
                    cur = part;
                }
                else cur = word;
            }
            lines.Add(cur);
        }
        return lines;
    }

    /// <summary>Wrapped paragraph; returns the y coordinate below the last line.</summary>
    private static float Paragraph(UiContext ui, float x, float y, float w, string text, Color4 color, float fontSize)
    {
        float lineH = ui.Fonts.Get(fontSize).LineHeight;
        foreach (var line in WrapLines(ui, text, w, fontSize)) { ui.Label(line, x, y, 0, color, fontSize); y += lineH + 1f; }
        return y;
    }

    private static string NormalizeHex(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        string body = s[1..];
        if (body.Length != 6) return "";
        foreach (char c in body) if (!Uri.IsHexDigit(c)) return "";
        return "#" + body.ToUpperInvariant();
    }

    private void PageItem(UiContext ui, RectF rail, string id, string label, string icon, Page page, ref float y)
    {
        var t = ui.Theme;
        var r = new RectF(rail.X + 8, y, rail.W - 16, 30);
        ui.RegisterRect(id, r);
        bool active = _page == page;
        bool hover = InspectorWidgets.PointerOver(ui, r) && !ui.HasPopup;
        if (active) { ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.Selection, 5f); ui.Renderer.DrawRect(r.X, r.Y, 2.5f, r.H, t.Accent, 1.25f); }
        else if (hover) ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.Hover, 5f);
        ui.DrawIcon(icon, r.X + 9, r.Center.Y - 7, 15, active ? t.Accent : t.TextDim);
        ui.Label(label, r.X + 31, ui.TextCenterY(r.Center.Y), r.W - 36, active ? t.Text : t.TextDim, 0, active);
        if (hover && ui.Input.LeftPressed) { _page = page; _scrollY = 0; _contentH = 0; }
        y += 34f;
    }

    private static void SliderCell(UiContext ui, string id, float x, ref float y, float w, string label, string hint, float value, float min, float max, string format, Action<float> onChange)
    {
        var t = ui.Theme; float titleH = ui.Fonts.Get(t.SmallFontSize + 1).LineHeight, hintH = ui.Fonts.Get(t.SmallFontSize - 1f).LineHeight;
        ui.Label(label, x, y, w, t.Text, t.SmallFontSize + 1, true);
        if (!string.IsNullOrEmpty(hint)) ui.Label(hint, x, y + (titleH - hintH) * 0.5f + 1f, w, t.TextDisabled, t.SmallFontSize - 1f, false, false, 2);
        y += titleH + 2f;
        float nv = ui.Slider(id, new RectF(x, y, w, 26), "", value, min, max, format, true);
        if (MathF.Abs(nv - value) > 0.0005f) onChange(nv);
        y += 30f + 12f;
    }

    // ================================================================ draw
    public void Draw(UiContext ui, RectF rect)
    {
        var st = _app.State; var t = st.Theme; ui.Theme = t;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        ui.RegisterRect("panel.preferences", rect);

        // ---- category rail
        const float railW = 136f;
        var rail = new RectF(rect.X, rect.Y, railW, rect.H);
        ui.Renderer.DrawRect(rail.X, rail.Y, rail.W, rail.H, t.PanelAlt);
        ui.Renderer.DrawRect(rail.Right, rail.Y, 1, rail.H, t.Border);
        float ry = rail.Y + 14f;
        PageItem(ui, rail, "prefs_page_style", "Editor Style", "settings", Page.Style, ref ry);
        PageItem(ui, rail, "prefs_page_fonts", "Fonts", "script", Page.Fonts, ref ry);
        var footFont = ui.Fonts.Get(t.SmallFontSize - 1f);
        float footLine = footFont.LineHeight + 1f;
        ui.DrawIcon("save", rail.X + 14, rail.Bottom - 16f - footLine * 3f - 16f, 13, t.TextDisabled);
        ui.Label("Auto-saved to", rail.X + 14, rail.Bottom - 16f - footLine * 3f, rail.W - 22, t.TextDisabled, t.SmallFontSize - 1f);
        ui.Label("ProjectSettings/", rail.X + 14, rail.Bottom - 16f - footLine * 2f, rail.W - 22, t.TextDisabled, t.SmallFontSize - 1f);
        ui.Label("EditorStyle.json", rail.X + 14, rail.Bottom - 16f - footLine, rail.W - 22, t.TextDisabled, t.SmallFontSize - 1f);

        // ---- page
        var page = new RectF(rail.Right + 1, rect.Y, rect.W - railW - 1, rect.H);
        ui.PushScroll("prefs_scroll", page, _contentH, ref _scrollY);
        float x = page.X + 18f, w = page.W - 44f, y = page.Y + 14f - _scrollY, top = y;
        y = _page == Page.Style ? DrawStylePage(ui, x, y, w) : DrawFontsPage(ui, x, y, w);
        _contentH = MathF.Max(page.H, y - top + 22f);
        ui.PopScroll(ref _scrollY);
    }

    // ================================================================ editor style page
    private float DrawStylePage(UiContext ui, float x, float y, float w)
    {
        var app = _app; var st = app.State; var cfg = st.StyleConfig; var t = st.Theme;
        ui.DrawText("Editor Style", x, y, t.Text, t.HeaderFontSize + 1, true);
        y += ui.Fonts.Get(t.HeaderFontSize + 1).LineHeight + 4f;
        y = Paragraph(ui, x, y, w, "Configure the look and density of the tool UI. Changes apply immediately and are saved to ProjectSettings/EditorStyle.json.", t.TextDim, t.SmallFontSize + 0.5f) + 10f;

        // ---- theme presets
        y = SectionTitle(ui, x, y, w, "THEME PRESET");
        float gap = 10f, cw = (w - gap * (Presets.Length - 1)) / Presets.Length, cardH = 64f;
        for (int i = 0; i < Presets.Length; i++)
        {
            var p = Presets[i]; var r = new RectF(x + i * (cw + gap), y, cw, cardH);
            ui.RegisterRect("pref_preset_" + p.key, r);
            bool active = cfg.Preset.Equals(p.key, StringComparison.OrdinalIgnoreCase) || (p.key == "Graphite" && !IsKnownPreset(cfg.Preset));
            bool hover = InspectorWidgets.PointerOver(ui, r) && !ui.HasPopup;
            var preview = UiTheme.Create(new EditorStyleConfig { Preset = p.key, AccentHex = p.accent });
            ui.Renderer.DrawShadow(r.X, r.Y, r.W, r.H, t.CornerRadius, active ? 10f : 5f, active ? 0.8f : 0.35f);
            ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, preview.WindowBg, t.CornerRadius);
            // mini layout schematic, proportional to the card so it survives window resizing
            float pad = 8f, innerW = r.W - pad * 2f;
            ui.Renderer.DrawRect(r.X + pad, r.Y + pad, innerW, 11, preview.ToolbarBg, 3.5f);
            float bodyY = r.Y + pad + 15f, bodyH = r.H - pad * 2f - 18f;
            ui.Renderer.DrawRect(r.X + pad, bodyY, innerW * 0.34f, bodyH, preview.PanelBg, 3.5f);
            ui.Renderer.DrawRect(r.X + pad + innerW * 0.34f + 4, bodyY, innerW * 0.66f - 4, bodyH, preview.PanelAlt, 3.5f);
            ui.Renderer.DrawCircle(r.X + pad + 5f, r.Y + pad + 5.5f, 2.6f, Color4.FromHex(p.accent));
            float tx = r.X + pad + innerW * 0.34f + 11f, tw = innerW * 0.66f - 30f;
            ui.Renderer.DrawRect(tx, bodyY + 6, tw * 0.68f, 5, preview.Accent, 2.5f);
            ui.Renderer.DrawRect(tx, bodyY + 16, tw, 4, preview.TextDim.WithAlpha(0.5f), 2f);
            ui.Renderer.DrawRect(tx, bodyY + 25, tw * 0.58f, 4, preview.TextDim.WithAlpha(0.35f), 2f);
            ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, active ? t.Accent : (hover ? t.BorderStrong : t.Border), active ? 2f : 1f, t.CornerRadius);
            if (hover && ui.Input.LeftPressed)
            {
                cfg.Preset = p.key; cfg.AccentHex = p.accent;
                Apply(cfg);
                ui.Label(p.name, r.X, r.Y + r.H + 6, r.W, t.Text, t.SmallFontSize + 1, true, false, 1);
                continue;
            }
            ui.Label(p.name, r.X, r.Y + r.H + 6, r.W, active ? t.Text : t.TextDim, t.SmallFontSize + 1, active, false, 1);
        }
        y += cardH + 6f + ui.Fonts.Get(t.SmallFontSize + 1).LineHeight + 10f;

        // ---- accent colour
        y = SectionTitle(ui, x, y, w, "ACCENT COLOR");
        float sx = x;
        for (int i = 0; i < AccentSwatches.Length; i++)
        {
            string hex = AccentSwatches[i]; var col = Color4.FromHex(hex);
            var sw = new RectF(sx, y, 28, 28);
            ui.RegisterRect("pref_accent_" + i, sw);
            bool selected = cfg.AccentHex.Equals(hex, StringComparison.OrdinalIgnoreCase);
            bool hover = InspectorWidgets.PointerOver(ui, sw) && !ui.HasPopup;
            ui.Renderer.DrawRect(sw.X, sw.Y, sw.W, sw.H, col, 7f);
            if (selected) ui.Renderer.DrawStroke(sw.X - 2, sw.Y - 2, sw.W + 4, sw.H + 4, t.Text, 2f, 9f);
            else if (hover) ui.Renderer.DrawStroke(sw.X - 1, sw.Y - 1, sw.W + 2, sw.H + 2, t.BorderStrong, 1.5f, 8f);
            if (hover && ui.Input.LeftPressed && !selected) { cfg.AccentHex = hex; Apply(cfg); }
            sx += 36f;
        }
        ui.Label("Hex", sx + 8, ui.TextCenterY(y + 14), 30, t.TextDim, 0);
        ui.TextInput("pref_hex", new RectF(sx + 42, y + 1, 94, 26), cfg.AccentHex, "#4C9AFF", true, true, null, s =>
        {
            string h = NormalizeHex(s);
            if (h.Length > 0 && !h.Equals(cfg.AccentHex, StringComparison.OrdinalIgnoreCase)) { cfg.AccentHex = h; Apply(cfg); }
        });
        y += 44f;

        // ---- sliders (two columns) + fonts shortcut
        float colGap = 22f, colW = (w - colGap) * 0.5f;
        float ly = y, ry2 = y;
        SliderCell(ui, "pref_fs", x, ref ly, colW, "Base Font Size", "11 – 24 px", cfg.FontSize, 11f, 24f, "0", v =>
        {
            float n = MathF.Round(v); if (MathF.Abs(n - cfg.FontSize) > 0.01f) { cfg.FontSize = n; Apply(cfg); }
        });
        SliderCell(ui, "pref_dn", x, ref ly, colW, "UI Density", "Hierarchy row height · 0.85 – 1.25", cfg.Density, 0.85f, 1.25f, "0.00", v =>
        {
            float n = MathF.Round(v * 20f) / 20f; if (MathF.Abs(n - cfg.Density) > 0.001f) { cfg.Density = n; Apply(cfg); }
        });
        SliderCell(ui, "pref_cr", x + colW + colGap, ref ry2, colW, "Corner Radius", "0 – 14", cfg.CornerRadius, 0f, 14f, "0", v =>
        {
            float n = MathF.Round(v); if (MathF.Abs(n - cfg.CornerRadius) > 0.01f) { cfg.CornerRadius = n; Apply(cfg); }
        });
        {
            // fonts shortcut card in the right column, aligned with the density cell
            var card = new RectF(x + colW + colGap, ry2, colW, 110f);
            ui.Renderer.DrawRect(card.X, card.Y, card.W, card.H, t.PanelAlt, t.CornerRadius);
            ui.Renderer.DrawStroke(card.X + 0.5f, card.Y + 0.5f, card.W - 1, card.H - 1, t.BorderSoft, 1f, t.CornerRadius);
            ui.DrawIcon("script", card.X + 12, card.Y + 10, 16, t.Accent);
            ui.Label("Fonts", card.X + 34, card.Y + 9, card.W - 46, t.Text, 0, true);
            Paragraph(ui, card.X + 12, card.Y + 34, card.W - 24, "UI, bold and monospace font files live on their own page.", t.TextDim, t.SmallFontSize);
            if (ui.Button("pref_open_fonts", new RectF(card.X + 12, card.Bottom - 32, 128, 26), "Open Fonts Page", "script", false, true, false, false)) { _page = Page.Fonts; _scrollY = 0; _contentH = 0; }
            ry2 += 110f;
        }
        y = MathF.Max(ly, ry2 + 6f);

        // ---- live preview: real widgets rendered with the current theme / fonts / radius
        y = SectionTitle(ui, x, y, w, "LIVE PREVIEW");
        var pv = new RectF(x, y, w, 162f);
        ui.Renderer.DrawRect(pv.X, pv.Y, pv.W, pv.H, t.PanelBg, t.CornerRadius);
        ui.Renderer.DrawStroke(pv.X + 0.5f, pv.Y + 0.5f, pv.W - 1, pv.H - 1, t.Border, 1f, t.CornerRadius);
        ui.Renderer.PushClip(new RectF(pv.X + 1, pv.Y + 1, pv.W - 2, pv.H - 2));
        ui.Renderer.DrawRect(pv.X + 1, pv.Y + 1, pv.W - 2, 29, t.TabBarBg, t.CornerRadius - 1f);
        ui.Renderer.DrawRect(pv.X + 1, pv.Y + 18, pv.W - 2, 12, t.TabBarBg);
        ui.Renderer.DrawRect(pv.X, pv.Y + 30, pv.W, 1, t.Border);
        var tab = new RectF(pv.X + 8, pv.Y + 4, 94, 24);
        ui.Renderer.DrawRect(tab.X, tab.Y, tab.W, tab.H, t.TabActiveBg, 5f);
        ui.Renderer.DrawRect(tab.X + 8, tab.Y + tab.H - 2.5f, 32, 2.2f, t.Accent, 1.1f);
        ui.DrawIcon("scene", tab.X + 9, tab.Center.Y - 7, 14, t.Accent);
        ui.Label("Scene", tab.X + 28, ui.TextCenterY(tab.Center.Y), tab.W - 32, t.Text, t.SmallFontSize + 1);
        ui.DrawIcon("animator", tab.Right + 14, tab.Center.Y - 7, 14, t.TextDim);
        ui.Label("Animator", tab.Right + 32, ui.TextCenterY(tab.Center.Y), 90, t.TextDim, t.SmallFontSize + 1);
        ui.Renderer.PopClip();

        float split = pv.X + pv.W * 0.56f;
        ui.Renderer.DrawRect(split, pv.Y + 31, 1, pv.H - 32, t.Border);
        // left column — inspector-like
        float lx = pv.X + 14, lw = split - lx - 12, lyy = pv.Y + 39;
        ui.Label("Inspector", lx, lyy, lw, t.Text, t.BaseFontSize + 1, true);
        lyy += ui.Fonts.Get(t.BaseFontSize + 1).LineHeight + 3f;
        ui.Label("Base Color", lx, ui.TextCenterY(lyy + 11), 80, t.TextDim, t.SmallFontSize + 1);
        var swq = new RectF(lx + 84, lyy, 22, 22);
        ui.Renderer.DrawRect(swq.X, swq.Y, swq.W, swq.H, t.Accent, 4f);
        ui.Label("#" + t.Accent.WithAlpha(1f).ToHex(), swq.Right + 8, ui.TextCenterY(lyy + 11), lw - 120, t.Text, t.SmallFontSize + 1, false, true);
        lyy += 27f;
        _prevText = ui.TextInput("pref_prev_text", new RectF(lx, lyy, lw, 27), _prevText, "Text field");
        lyy += 33f;
        if (ui.Button("pref_prev_primary", new RectF(lx, lyy, 84, 27), "Primary", null, true)) app.State.Hint("Preview button — primary");
        if (ui.Button("pref_prev_default", new RectF(lx + 90, lyy, 84, 27), "Default")) app.State.Hint("Preview button — default");
        // right column — animator-like
        float rx = split + 14, rw = pv.Right - rx - 12, ryy = pv.Y + 39;
        ui.Label("Animator", rx, ryy, rw, t.Text, t.BaseFontSize + 1, true);
        ryy += ui.Fonts.Get(t.BaseFontSize + 1).LineHeight + 3f;
        string chipText = "Forward+ PBR";
        float chipW = MathF.Min(rw, ui.TextWidth(chipText, t.SmallFontSize, true) + 22f);
        var chip = new RectF(rx, ryy, chipW, 24);
        ui.Renderer.DrawRect(chip.X, chip.Y, chip.W, chip.H, t.AccentSoft, 12f);
        ui.Renderer.DrawStroke(chip.X + 0.5f, chip.Y + 0.5f, chip.W - 1, chip.H - 1, t.Accent.WithAlpha(0.8f), 1f, 12f);
        ui.Label(chipText, chip.X, ui.TextCenterY(chip.Center.Y), chip.W, t.Accent, t.SmallFontSize, true, false, 1);
        ryy += 32f;
        _prevCheck = ui.Checkbox("pref_prev_check", rx, ryy, "Cast Shadows", _prevCheck);
        ryy += 30f;
        _prevSlider = ui.Slider("pref_prev_slider", new RectF(rx, ryy, rw, 24), "", _prevSlider, 0f, 1f, "0.00");
        y += pv.H + 16f;

        // ---- reset
        if (ui.Button("pref_reset", new RectF(x, y, 172, 30), "Reset to Defaults", "refresh"))
        {
            var fresh = new EditorStyleConfig();
            cfg.Preset = fresh.Preset; cfg.AccentHex = fresh.AccentHex; cfg.FontSize = fresh.FontSize; cfg.CornerRadius = fresh.CornerRadius; cfg.Density = fresh.Density;
            Apply(cfg);
        }
        y += 38f;
        y = Paragraph(ui, x, y, w, "Reset restores the theme preset, accent colour, font size, corner radius and density. Font files are reset on the Fonts page.", t.TextDisabled, t.SmallFontSize - 1f);
        return y + 8f;
    }

    // ================================================================ fonts page
    private float DrawFontsPage(UiContext ui, float x, float y, float w)
    {
        var app = _app; var st = app.State; var cfg = st.StyleConfig; var t = st.Theme;
        ui.DrawText("Fonts", x, y, t.Text, t.HeaderFontSize + 1, true);
        y += ui.Fonts.Get(t.HeaderFontSize + 1).LineHeight + 4f;
        y = Paragraph(ui, x, y, w, "TrueType / OpenType files used by the editor UI. A missing file falls back to the system font. Changes apply immediately and are saved with the rest of the editor style.", t.TextDim, t.SmallFontSize + 0.5f) + 12f;

        foreach (var slot in FontSlots)
        {
            string path = slot.get(cfg);
            bool exists = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
            ui.Label(slot.label, x, y, w - 160, t.Text, 0, true);
            ui.Label(exists ? "loaded" : "not found · fallback", x, ui.TextCenterY(y + ui.Fonts.Get(t.BaseFontSize).LineHeight * 0.5f), w, exists ? t.Success : t.Warning, t.SmallFontSize, false, false, 2);
            y += ui.Fonts.Get(t.BaseFontSize).LineHeight + 4f;
            float browseW = 82f, resetW = 64f;
            var field = new RectF(x, y, w - browseW - resetW - 12f, 28f);
            ui.TextInput("pref_font_" + slot.key, field, path, slot.def, true, true, null, s => SetFont(slot, s));
            if (ui.Button("pref_font_" + slot.key + "_browse", new RectF(field.Right + 6, y, browseW, 28), "Browse…", "folder-open", false, true, false, false)) BrowseFont(slot);
            if (ui.Button("pref_font_" + slot.key + "_reset", new RectF(field.Right + 6 + browseW + 6, y, resetW, 28), "Reset", "refresh", false, true, false, false)) SetFont(slot, slot.def);
            y += 32f;
            ui.Label(slot.hint, x, y, w, t.TextDisabled, t.SmallFontSize - 1f);
            y += ui.Fonts.Get(t.SmallFontSize - 1f).LineHeight + 14f;
        }

        if (ui.Button("pref_fonts_reset_all", new RectF(x, y, 168, 30), "Reset All Fonts", "refresh"))
        {
            foreach (var slot in FontSlots) slot.set(cfg, slot.def);
            Apply(cfg);
        }
        y += 44f;

        y = SectionTitle(ui, x, y, w, "PREVIEW");
        var pv = new RectF(x, y, w, 108f);
        ui.Renderer.DrawRect(pv.X, pv.Y, pv.W, pv.H, t.PanelBg, t.CornerRadius);
        ui.Renderer.DrawStroke(pv.X + 0.5f, pv.Y + 0.5f, pv.W - 1, pv.H - 1, t.Border, 1f, t.CornerRadius);
        float py = pv.Y + 11f, capW = 74f, lineW = pv.W - 28f - capW;
        void Sample(string text, float size, bool bold, bool mono, string caption)
        {
            var font = ui.Fonts.Get(size, bold, mono);
            ui.Label(text, pv.X + 14, py, lineW, t.Text, size, bold, mono);
            var capFont = ui.Fonts.Get(t.SmallFontSize);
            ui.Label(caption, pv.X, py + (font.LineHeight - capFont.LineHeight) * 0.5f, pv.Right - 14, t.TextDisabled, t.SmallFontSize, false, false, 2);
            py += MathF.Max(font.LineHeight, capFont.LineHeight) + 5f;
        }
        Sample("The quick brown fox jumps over the lazy dog 0123456789", t.BaseFontSize, false, false, "Regular");
        Sample("The quick brown fox jumps over the lazy dog 0123456789", t.BaseFontSize, true, false, "Bold");
        Sample("foreach (var go in scene.AllObjects()) { ... }", t.SmallFontSize + 1f, false, true, "Mono");
        y += pv.H + 12f;
        return y + 8f;
    }

    private void SetFont((string key, string label, string hint, Func<EditorStyleConfig, string> get, Action<EditorStyleConfig, string> set, string def) slot, string path)
    {
        var st = _app.State; var cfg = st.StyleConfig;
        path = (path ?? "").Trim();
        if (string.Equals(slot.get(cfg), path, StringComparison.OrdinalIgnoreCase)) return;
        slot.set(cfg, path);
        Apply(cfg);
        string name = string.IsNullOrEmpty(path) ? "(empty)" : Path.GetFileName(path);
        st.Hint(File.Exists(path) ? $"Font updated: {name}" : $"Font '{name}' not found — falling back to the system font");
    }

    private void BrowseFont((string key, string label, string hint, Func<EditorStyleConfig, string> get, Action<EditorStyleConfig, string> set, string def) slot)
    {
        try
        {
            using var dlg = new OpenFileDialog
            {
                Title = "Select " + slot.label + " font",
                Filter = "Font files (*.ttf;*.otf;*.ttc)|*.ttf;*.otf;*.ttc|All files (*.*)|*.*",
                CheckFileExists = true,
                InitialDirectory = Directory.Exists(@"C:\Windows\Fonts") ? @"C:\Windows\Fonts" : "",
                FileName = "",
            };
            if (dlg.ShowDialog() == DialogResult.OK) SetFont(slot, dlg.FileName);
        }
        catch (Exception ex) { Logger.Warn($"Font picker failed: {ex.Message}", "Editor"); }
    }
}
