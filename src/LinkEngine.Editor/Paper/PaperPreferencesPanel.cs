using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;
using DialogResult = System.Windows.Forms.DialogResult;
using OpenFileDialog = System.Windows.Forms.OpenFileDialog;

namespace LinkEngine.Editor;

/// <summary>
/// Paper Preferences window (Edit ▸ Preferences…): left category rail (Editor Style / Fonts) and a scrollable page on
/// the right. Every control applies immediately and persists to ProjectSettings/EditorStyle.json; the live preview is
/// built from real Paper widgets so it follows theme, font, radius and density changes.
/// </summary>
public sealed class PaperPreferencesPanel
{
    private readonly EditorApplication _app;
    private enum Page { Style, Fonts }
    private Page _page = Page.Style;
    private float _scrollY;
    private string _prevText = "Text field";
    private bool _prevCheck = true;
    private float _prevSlider = 0.55f;
    private string _hexBuffer = "";
    private RectF _rect;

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

    public PaperPreferencesPanel(EditorApplication app) { _app = app; }

    private void Apply(EditorStyleConfig cfg)
    {
        var app = _app; var st = app.State;
        st.ApplyStyleConfig(cfg);
        app.Fonts.SetFontPaths(cfg.RegularFont, cfg.BoldFont, cfg.MonoFont, cfg.MonoBoldFont);
    }

    private static bool IsKnownPreset(string preset) { foreach (var p in Presets) if (p.key.Equals(preset, StringComparison.OrdinalIgnoreCase)) return true; return false; }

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

    private Vector2 LocalMouse(PaperUi ui) => new(ui.PointerPosition.X - _rect.X, ui.PointerPosition.Y - _rect.Y);
    private bool Over(Vector2 lm, RectF r) => lm.X >= r.X && lm.X <= r.Right && lm.Y >= r.Y && lm.Y <= r.Bottom;

    // ================================================================ build
    public void Build(PaperUi ui)
    {
        var st = _app.State; var t = ui.Theme;
        var root = ui.Box("panel.preferences").Name("panel.preferences").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) return;
            var lm = LocalMouse(ui);
            const float railW = 136f;
            // ---- category rail
            ui.Box("prefs.rail").Position(0, 0).Size(railW, H).BackgroundColor(t.PanelAlt).DrawForeground((dl, r) => dl.DrawRect(r.Right - 1f, r.Y, 1f, r.H, t.Border)).IsNotInteractable();
            float ry = 14f;
            PageItem(ui, "prefs_page_style", 8f, ry, railW - 16f, "Editor Style", "settings", Page.Style, lm); ry += 34f;
            PageItem(ui, "prefs_page_fonts", 8f, ry, railW - 16f, "Fonts", "script", Page.Fonts, lm); ry += 34f;
            float footLine = ui.FontLineHeight(t.SmallFontSize - 1f) + 1f;
            ui.IconAt("prefs.rail.saveicon", "save", 14f, H - 16f - footLine * 3f - 16f, 13f, t.TextDisabled);
            ui.TextAt("prefs.rail.saved1", "Auto-saved to", 14f, H - 16f - footLine * 3f, railW - 22f, t.TextDisabled, t.SmallFontSize - 1f);
            ui.TextAt("prefs.rail.saved2", "ProjectSettings/", 14f, H - 16f - footLine * 2f, railW - 22f, t.TextDisabled, t.SmallFontSize - 1f);
            ui.TextAt("prefs.rail.saved3", "EditorStyle.json", 14f, H - 16f - footLine, railW - 22f, t.TextDisabled, t.SmallFontSize - 1f);

            // ---- page
            float pageW = W - railW - 1f, pageH = H;
            float x = 18f, w = pageW - 44f;
            var page = ui.Column("prefs_scroll").Position(railW + 1f, 0f).Size(pageW, pageH).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
            float endY;
            using (page.Enter())
            {
                float y = 14f;
                if (_page == Page.Style) y = BuildStylePage(ui, x, y, w, lm);
                else y = BuildFontsPage(ui, x, y, w);
                endY = y;
                float contentH = MathF.Max(pageH, endY - 14f + 22f);
                ui.Box("prefs.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
            }
        }
    }

    private void PageItem(PaperUi ui, string id, float x, float y, float w, string label, string icon, Page page, Vector2 lm)
    {
        var t = ui.Theme;
        var r = new RectF(x, y, w, 30f);
        bool active = _page == page;
        bool hover = Over(lm, r) && !ui.HasBackdrop;
        var b = ui.Box(id).Name(id).Position(r.X, r.Y).Size(r.W, r.H).Rounded(5f)
            .BackgroundColor(active ? t.Selection : hover ? t.Hover : UiColor.Transparent);
        if (active) b.DrawForeground((dl, rr) => dl.DrawRect(rr.X, rr.Y, 2.5f, rr.H, t.Accent, 1.25f));
        b.OnClick(() => { _page = page; _scrollY = 0; });
        b.Draw((dl, rr) =>
        {
            dl.PushClip(rr);
            ui.DrawIcon(icon, rr.X + 9f, rr.Center.Y - 7f, 15f, active ? t.Accent : t.TextDim);
            Canvas.Label(ui, label, rr.X + 31f, Canvas.CenterY(ui, rr.Center.Y), rr.W - 36f, active ? t.Text : t.TextDim, t.BaseFontSize, active);
            dl.PopClip();
        });
    }

    // ================================================================ text helpers
    private static float SectionTitle(PaperUi ui, string id, float x, ref float y, float w, string text)
    {
        var t = ui.Theme;
        ui.TextAt(id, text, x, y, w, t.TextDim, t.SmallFontSize, true);
        y += ui.FontLineHeight(t.SmallFontSize) + 8f;
        return y;
    }

    private static List<string> WrapLines(PaperUi ui, string text, float maxW, float fontSize)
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

    /// <summary>Wrapped paragraph as individual label elements; returns the y coordinate below the last line.</summary>
    private static float Paragraph(PaperUi ui, string id, float x, float y, float w, string text, UiColor color, float fontSize)
    {
        float lineH = ui.FontLineHeight(fontSize);
        var lines = WrapLines(ui, text, w, fontSize);
        for (int i = 0; i < lines.Count; i++)
        {
            ui.TextAt(id + ".l" + i, lines[i], x, y, 0f, color, fontSize);
            y += lineH + 1f;
        }
        return y;
    }

    private static void SliderCell(PaperUi ui, string id, float x, ref float y, float w, string label, string hint, float value, float min, float max, string format, Action<float> onChange)
    {
        var t = ui.Theme; float titleH = ui.FontLineHeight(t.SmallFontSize + 1f), hintH = ui.FontLineHeight(t.SmallFontSize - 1f);
        ui.TextAt(id + ".lbl", label, x, y, w, t.Text, t.SmallFontSize + 1f, true);
        if (!string.IsNullOrEmpty(hint)) ui.TextAt(id + ".hint", hint, x, y + (titleH - hintH) * 0.5f + 1f, w, t.TextDisabled, t.SmallFontSize - 1f, false, false, 2);
        y += titleH + 2f;
        ui.Slider(id, () => value, v => { if (MathF.Abs(v - value) > 0.0005f) onChange(v); }, min, max, format, null, true, 0f).Position(x, y).Size(w, 26f);
        y += 30f + 12f;
    }

    // ================================================================ editor style page
    private float BuildStylePage(PaperUi ui, float x, float y, float w, Vector2 lm)
    {
        var app = _app; var st = app.State; var cfg = st.StyleConfig; var t = ui.Theme;
        ui.TextAt("prefs.style.title", "Editor Style", x, y, w, t.Text, t.HeaderFontSize + 1f, true);
        y += ui.FontLineHeight(t.HeaderFontSize + 1f) + 4f;
        y = Paragraph(ui, "prefs.style.desc", x, y, w, "Configure the look and density of the tool UI. Changes apply immediately and are saved to ProjectSettings/EditorStyle.json.", t.TextDim, t.SmallFontSize + 0.5f) + 10f;

        // ---- theme presets
        SectionTitle(ui, "prefs.sec.preset", x, ref y, w, "THEME PRESET");
        float gap = 10f, cw = (w - gap * (Presets.Length - 1)) / Presets.Length, cardH = 64f;
        for (int i = 0; i < Presets.Length; i++)
        {
            var p = Presets[i]; var r = new RectF(x + i * (cw + gap), y, cw, cardH);
            bool active = cfg.Preset.Equals(p.key, StringComparison.OrdinalIgnoreCase) || (p.key == "Graphite" && !IsKnownPreset(cfg.Preset));
            bool hover = Over(lm, r) && !ui.HasBackdrop;
            var preview = PaperTheme.Preset(p.key).WithAccent(UiColor.FromHex(p.accent));
            var card = ui.Box("pref_preset_" + p.key).Name("pref_preset_" + p.key).Position(r.X, r.Y).Size(r.W, r.H).Rounded(t.CornerRadius)
                .Border(active ? t.Accent : (hover ? t.BorderStrong : t.Border), active ? 2f : 1f)
                .Draw((dl, rr) =>
                {
                    dl.PushClip(rr);
                    Canvas.Shadow(dl, rr.X, rr.Y, rr.W, rr.H, t.CornerRadius, active ? 10f : 5f, active ? 0.8f : 0.35f);
                    Canvas.Rect(dl, rr.X, rr.Y, rr.W, rr.H, preview.WindowBg, t.CornerRadius);
                    float pad = 8f, innerW = rr.W - pad * 2f;
                    Canvas.Rect(dl, rr.X + pad, rr.Y + pad, innerW, 11f, preview.ToolbarBg, 3.5f);
                    float bodyY = rr.Y + pad + 15f, bodyH = rr.H - pad * 2f - 18f;
                    Canvas.Rect(dl, rr.X + pad, bodyY, innerW * 0.34f, bodyH, preview.PanelBg, 3.5f);
                    Canvas.Rect(dl, rr.X + pad + innerW * 0.34f + 4f, bodyY, innerW * 0.66f - 4f, bodyH, preview.PanelAlt, 3.5f);
                    Canvas.Circle(dl, rr.X + pad + 5f, rr.Y + pad + 5.5f, 2.6f, UiColor.FromHex(p.accent));
                    float tx = rr.X + pad + innerW * 0.34f + 11f, tw = innerW * 0.66f - 30f;
                    Canvas.Rect(dl, tx, bodyY + 6f, tw * 0.68f, 5f, preview.Accent, 2.5f);
                    Canvas.Rect(dl, tx, bodyY + 16f, tw, 4f, preview.TextDim.WithAlpha(0.5f), 2f);
                    Canvas.Rect(dl, tx, bodyY + 25f, tw * 0.58f, 4f, preview.TextDim.WithAlpha(0.35f), 2f);
                    dl.PopClip();
                });
            var captured = p;
            card.OnClick(() => { cfg.Preset = captured.key; cfg.AccentHex = captured.accent; Apply(cfg); });
            ui.TextAt("pref_preset_lbl_" + p.key, p.name, r.X, r.Y + r.H + 6f, r.W, active ? t.Text : t.TextDim, t.SmallFontSize + 1f, active, false, 1);
        }
        y += cardH + 6f + ui.FontLineHeight(t.SmallFontSize + 1f) + 10f;

        // ---- accent colour
        SectionTitle(ui, "prefs.sec.accent", x, ref y, w, "ACCENT COLOR");
        float sx = x;
        for (int i = 0; i < AccentSwatches.Length; i++)
        {
            string hex = AccentSwatches[i]; var col = UiColor.FromHex(hex);
            var sw = new RectF(sx, y, 28f, 28f);
            bool selected = cfg.AccentHex.Equals(hex, StringComparison.OrdinalIgnoreCase);
            bool hover = Over(lm, sw) && !ui.HasBackdrop;
            var box = ui.Box("pref_accent_" + i).Name("pref_accent_" + i).Position(sw.X, sw.Y).Size(sw.W, sw.H).BackgroundColor(col).Rounded(7f)
                .Border(selected ? t.Text : hover ? t.BorderStrong : UiColor.Transparent, selected ? 2f : 1.5f);
            var capturedHex = hex;
            box.OnClick(() => { if (!selected) { cfg.AccentHex = capturedHex; Apply(cfg); } });
            sx += 36f;
        }
        ui.TextAt("prefs.accent.hexlbl", "Hex", sx + 8f, ui.CenterY(y + 14f), 30f, t.TextDim, 0f);
        ui.TextField("pref_hex", () => cfg.AccentHex, v => _hexBuffer = v, "#4C9AFF", true, true, 0f, s =>
        {
            string h = NormalizeHex(s);
            if (h.Length > 0 && !h.Equals(cfg.AccentHex, StringComparison.OrdinalIgnoreCase)) { cfg.AccentHex = h; Apply(cfg); }
        }).Position(sx + 42f, y + 1f).Size(94f, 26f);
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
            var card = new RectF(x + colW + colGap, ry2, colW, 110f);
            PaperInspectorWidgets.CardBox(ui, "prefs.fonts_card", card.X, card.Y, card.W, card.H, t.PanelAlt, t.CornerRadius);
            ui.IconAt("prefs.fonts_card.icon", "script", card.X + 12f, card.Y + 10f, 16f, t.Accent);
            ui.TextAt("prefs.fonts_card.title", "Fonts", card.X + 34f, card.Y + 9f, MathF.Max(10f, card.W - 46f), t.Text, 0f, true);
            Paragraph(ui, "prefs.fonts_card.desc", card.X + 12f, card.Y + 34f, card.W - 24f, "UI, bold and monospace font files live on their own page.", t.TextDim, t.SmallFontSize);
            Eui.ButtonAt(ui, "pref_open_fonts", new RectF(card.X + 12f, card.Bottom - 32f, 128f, 26f), "Open Fonts Page", () => { _page = Page.Fonts; _scrollY = 0; }, ButtonVariant.Default, "script");
            ry2 += 110f;
        }
        y = MathF.Max(ly, ry2 + 6f);

        // ---- live preview: real widgets rendered with the current theme / fonts / radius
        SectionTitle(ui, "prefs.sec.preview", x, ref y, w, "LIVE PREVIEW");
        var pv = new RectF(x, y, w, 162f);
        ui.Box("prefs.preview.bg").Position(pv.X, pv.Y).Size(pv.W, pv.H).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(t.CornerRadius)
            .Draw((dl, r) =>
            {
                dl.PushClip(new RectF(r.X + 1f, r.Y + 1f, MathF.Max(1f, r.W - 2f), MathF.Max(1f, r.H - 2f)));
                Canvas.Rect(dl, r.X + 1f, r.Y + 1f, r.W - 2f, 29f, t.TabBarBg, MathF.Max(0f, t.CornerRadius - 1f));
                Canvas.Rect(dl, r.X + 1f, r.Y + 18f, r.W - 2f, 12f, t.TabBarBg);
                Canvas.Rect(dl, r.X, r.Y + 30f, r.W, 1f, t.Border);
                var tab = new RectF(r.X + 8f, r.Y + 4f, 94f, 24f);
                Canvas.Rect(dl, tab.X, tab.Y, tab.W, tab.H, t.TabActiveBg, 5f);
                Canvas.Rect(dl, tab.X + 8f, tab.Y + tab.H - 2.5f, 32f, 2.2f, t.Accent, 1.1f);
                ui.DrawIcon("scene", tab.X + 9f, tab.Center.Y - 7f, 14f, t.Accent);
                Canvas.Label(ui, "Scene", tab.X + 28f, Canvas.CenterY(ui, tab.Center.Y), tab.W - 32f, t.Text, t.SmallFontSize + 1f);
                ui.DrawIcon("animator", tab.Right + 14f, tab.Center.Y - 7f, 14f, t.TextDim);
                Canvas.Label(ui, "Animator", tab.Right + 32f, Canvas.CenterY(ui, tab.Center.Y), 90f, t.TextDim, t.SmallFontSize + 1f);
                float split = r.X + r.W * 0.56f;
                Canvas.Rect(dl, split, r.Y + 31f, 1f, r.H - 32f, t.Border);
                Canvas.Label(ui, "Inspector", r.X + 14f, r.Y + 39f, split - r.X - 26f, t.Text, t.BaseFontSize + 1f, true);
                float ly0 = r.Y + 39f + ui.FontLineHeight(t.BaseFontSize + 1f) + 3f;
                Canvas.Label(ui, "Base Color", r.X + 14f, Canvas.CenterY(ui, ly0 + 11f), 80f, t.TextDim, t.SmallFontSize + 1f);
                Canvas.Rect(dl, r.X + 98f, ly0, 22f, 22f, t.Accent, 4f);
                Canvas.Label(ui, "#" + t.Accent.WithAlpha(1f).ToHex(), r.X + 128f, Canvas.CenterY(ui, ly0 + 11f), MathF.Max(10f, split - r.X - 150f), t.Text, t.SmallFontSize + 1f, false, true);
                float rx = split + 14f, rw = r.Right - rx - 12f;
                Canvas.Label(ui, "Animator", rx, r.Y + 39f, rw, t.Text, t.BaseFontSize + 1f, true);
                float ryy = r.Y + 39f + ui.FontLineHeight(t.BaseFontSize + 1f) + 3f + 32f;
                dl.PopClip();
            });
        float splitX = pv.X + pv.W * 0.56f;
        float lx = pv.X + 14f, lw = splitX - lx - 12f;
        float lyBase = pv.Y + 39f + ui.FontLineHeight(t.BaseFontSize + 1f) + 3f + 27f;
        ui.TextField("pref_prev_text", () => _prevText, v => _prevText = v, "Text field").Position(lx, lyBase).Size(lw, 27f);
        Eui.ButtonAt(ui, "pref_prev_primary", new RectF(lx, lyBase + 33f, 84f, 27f), "Primary", () => app.State.Hint("Preview button — primary"), ButtonVariant.Primary);
        Eui.ButtonAt(ui, "pref_prev_default", new RectF(lx + 90f, lyBase + 33f, 84f, 27f), "Default", () => app.State.Hint("Preview button — default"));
        float rx2 = splitX + 14f, rw2 = pv.Right - rx2 - 12f;
        float chipY = pv.Y + 39f + ui.FontLineHeight(t.BaseFontSize + 1f) + 3f;
        string chipText = "Forward+ PBR";
        float chipW = MathF.Min(rw2, ui.TextWidth(chipText, t.SmallFontSize, true) + 22f);
        ui.Box("prefs.preview.chip").Position(rx2, chipY).Size(chipW, 24f).BackgroundColor(t.AccentSoft).Border(t.Accent.WithAlpha(0.8f), 1f).Rounded(12f)
            .Text(chipText).FontSize(t.SmallFontSize).Bold().TextColor(t.Accent).Alignment(UiTextAlignment.Center).IsNotInteractable();
        ui.Checkbox("pref_prev_check", () => _prevCheck, v => _prevCheck = v, "Cast Shadows", true).Position(rx2, chipY + 32f).Height(24f);
        ui.Slider("pref_prev_slider", () => _prevSlider, v => _prevSlider = v, 0f, 1f, "0.00", null, true, 0f).Position(rx2, chipY + 62f).Size(rw2, 24f);
        y += pv.H + 16f;

        // ---- reset
        Eui.ButtonAt(ui, "pref_reset", new RectF(x, y, 172f, 30f), "Reset to Defaults", () =>
        {
            var fresh = new EditorStyleConfig();
            cfg.Preset = fresh.Preset; cfg.AccentHex = fresh.AccentHex; cfg.FontSize = fresh.FontSize; cfg.CornerRadius = fresh.CornerRadius; cfg.Density = fresh.Density;
            Apply(cfg);
        }, ButtonVariant.Default, "refresh");
        y += 38f;
        y = Paragraph(ui, "prefs.style.resetnote", x, y, w, "Reset restores the theme preset, accent colour, font size, corner radius and density. Font files are reset on the Fonts page.", t.TextDisabled, t.SmallFontSize - 1f);
        return y + 8f;
    }

    // ================================================================ fonts page
    private float BuildFontsPage(PaperUi ui, float x, float y, float w)
    {
        var app = _app; var st = app.State; var cfg = st.StyleConfig; var t = ui.Theme;
        ui.TextAt("prefs.fonts.title", "Fonts", x, y, w, t.Text, t.HeaderFontSize + 1f, true);
        y += ui.FontLineHeight(t.HeaderFontSize + 1f) + 4f;
        y = Paragraph(ui, "prefs.fonts.desc", x, y, w, "TrueType / OpenType files used by the editor UI. A missing file falls back to the system font. Changes apply immediately and are saved with the rest of the editor style.", t.TextDim, t.SmallFontSize + 0.5f) + 12f;

        int slotIndex = 0;
        foreach (var slot in FontSlots)
        {
            string path = slot.get(cfg);
            bool exists = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
            float rowBaseH = ui.FontLineHeight(t.BaseFontSize);
            ui.TextAt("prefs.font.label." + slot.key, slot.label, x, y, MathF.Max(10f, w - 160f), t.Text, 0f, true);
            ui.TextAt("prefs.font.status." + slot.key, exists ? "loaded" : "not found · fallback", x, ui.CenterY(y + rowBaseH * 0.5f), w, exists ? t.Success : t.Warning, t.SmallFontSize, false, false, 2);
            y += rowBaseH + 4f;
            float browseW = 82f, resetW = 64f;
            var field = new RectF(x, y, w - browseW - resetW - 12f, 28f);
            ui.TextField("pref_font_" + slot.key, () => slot.get(cfg), v => slot.set(cfg, v), slot.def, true, true, 0f, s => SetFont(slot, s))
                .Position(field.X, field.Y).Size(field.W, field.H);
            Eui.ButtonAt(ui, "pref_font_" + slot.key + "_browse", new RectF(field.Right + 6f, y, browseW, 28f), "Browse…", () => BrowseFont(slot), ButtonVariant.Default, "folder-open");
            Eui.ButtonAt(ui, "pref_font_" + slot.key + "_reset", new RectF(field.Right + 6f + browseW + 6f, y, resetW, 28f), "Reset", () => SetFont(slot, slot.def), ButtonVariant.Default, "refresh");
            y += 32f;
            ui.TextAt("prefs.font.hint." + slot.key, slot.hint, x, y, w, t.TextDisabled, t.SmallFontSize - 1f);
            y += ui.FontLineHeight(t.SmallFontSize - 1f) + 14f;
            slotIndex++;
        }

        Eui.ButtonAt(ui, "pref_fonts_reset_all", new RectF(x, y, 168f, 30f), "Reset All Fonts", () =>
        {
            foreach (var slot in FontSlots) slot.set(cfg, slot.def);
            Apply(cfg);
        }, ButtonVariant.Default, "refresh");
        y += 44f;

        SectionTitle(ui, "prefs.fonts.sec.preview", x, ref y, w, "PREVIEW");
        var pv = new RectF(x, y, w, 108f);
        ui.Box("prefs.fonts.preview.bg").Position(pv.X, pv.Y).Size(pv.W, pv.H).BackgroundColor(t.PanelBg).Border(t.Border, 1f).Rounded(t.CornerRadius).IsNotInteractable();
        float py = pv.Y + 11f, capW = 74f, lineW = pv.W - 28f - capW;
        void Sample(string id, string text, float size, bool bold, bool mono, string caption)
        {
            float lh = ui.FontLineHeight(size, bold, mono);
            ui.Box(id).Position(pv.X + 14f, py).Width(MathF.Max(10f, lineW)).Text(text).FontSize(size).Bold(bold).Mono(mono).TextColor(t.Text).TextTruncate().IsNotInteractable();
            ui.TextAt(id + ".cap", caption, pv.X, py + (lh - ui.FontLineHeight(t.SmallFontSize)) * 0.5f, pv.W - 14f, t.TextDisabled, t.SmallFontSize, false, false, 2);
            py += MathF.Max(lh, ui.FontLineHeight(t.SmallFontSize)) + 5f;
        }
        Sample("prefs.sample.regular", "The quick brown fox jumps over the lazy dog 0123456789", t.BaseFontSize, false, false, "Regular");
        Sample("prefs.sample.bold", "The quick brown fox jumps over the lazy dog 0123456789", t.BaseFontSize, true, false, "Bold");
        Sample("prefs.sample.mono", "foreach (var go in scene.AllObjects()) { ... }", t.SmallFontSize + 1f, false, true, "Mono");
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
