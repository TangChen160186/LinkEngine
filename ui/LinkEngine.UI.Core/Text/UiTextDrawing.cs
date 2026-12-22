namespace LinkEngine.UI.Core;

/// <summary>Backend-agnostic text layout and drawing helpers shared by immediate widgets, retained controls and HUD overlays.</summary>
public static class UiTextDrawing
{
    /// <summary>Draws a single run of text with a rasterized font at (x, y) = top-left of the line box; returns the pen advance.</summary>
    public static float DrawText(UiDrawList drawList, IUiFont font, string text, float x, float y, UiColor color)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float pen = x; int prev = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.ConvertToUtf32(text, i);
            bool surrogate = char.IsHighSurrogate(text[i]) && i + 1 < text.Length;
            if (prev != 0) pen += font.GetKerning(prev, cp);
            var g = font.GetGlyph(cp);
            if (g.HasBitmap)
                drawList.DrawGlyph(font.AtlasTexture, pen + g.X0, y + g.Y0, g.X1 - g.X0, g.Y1 - g.Y0, g.U0, g.V0, g.U1, g.V1, color);
            pen += g.Advance; prev = cp;
            if (surrogate) i++;
        }
        return pen - x;
    }

    public static float DrawText(UiDrawList drawList, IUiFontProvider fonts, string text, float x, float y, UiColor color, float fontSize, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        return DrawText(drawList, fonts.Get(fontSize <= 0 ? 16f : fontSize, bold, mono), text, x, y, color);
    }

    public static float Measure(IUiFontProvider fonts, string text, float fontSize, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text) || fonts == null) return 0f;
        return fonts.Get(fontSize <= 0 ? 16f : fontSize, bold, mono).Measure(text);
    }

    public static string Ellipsis(IUiFontProvider fonts, string text, float maxWidth, float fontSize, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text) || fonts == null) return text ?? "";
        var font = fonts.Get(fontSize <= 0 ? 16f : fontSize, bold, mono);
        if (font.Measure(text) <= maxWidth) return text;
        const string dots = "…";
        float dotsW = font.Measure(dots);
        if (maxWidth <= dotsW) return dots;
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (font.Measure(text, 0, mid) + dotsW <= maxWidth) lo = mid; else hi = mid - 1;
        }
        return text[..lo].TrimEnd() + dots;
    }

    /// <summary>
    /// Top y that puts the visual centre of capital letters / digits of the font exactly on <paramref name="cy"/>.
    /// LineHeight centring leaves mono fonts (tall line gap) above the optical centre; centring on 'H' is optical.
    /// </summary>
    public static float TextCenterY(IUiFontProvider fonts, float cy, float fontSize, bool bold = false, bool mono = false)
    {
        var font = fonts.Get(fontSize <= 0 ? 16f : fontSize, bold, mono);
        var g = font.GetGlyph('H');
        if (g.HasBitmap && g.Y1 > g.Y0) return cy - (g.Y0 + g.Y1) * 0.5f;
        return cy - font.LineHeight * 0.5f;
    }

    /// <summary>
    /// Single line of text with optional width, alignment (0 left, 1 centre, 2 right) and ellipsis. Returns the drawn width.
    /// </summary>
    public static float Label(UiDrawList drawList, IUiFontProvider fonts, string text, float x, float y, float width, UiColor color, float fontSize, bool bold = false, bool mono = false, int align = 0, bool clip = true)
    {
        text ??= "";
        float size = fontSize <= 0 ? 16f : fontSize;
        var font = fonts.Get(size, bold, mono);
        if (width > 0 && clip) text = Ellipsis(fonts, text, width, size, bold, mono);
        float tw = font.Measure(text);
        float dx = x;
        if (width > 0) { if (align == 1) dx = x + (width - tw) * 0.5f; else if (align == 2) dx = x + width - tw; }
        DrawText(drawList, font, text, dx, y, color);
        return tw;
    }
}
