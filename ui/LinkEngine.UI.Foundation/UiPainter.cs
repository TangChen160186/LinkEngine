using System.Numerics;

namespace LinkEngine.UI.Foundation;

/// <summary>
/// High-level recording surface handed to widgets. Wraps a <see cref="UiFrameBuffer"/> plus font and icon services:
/// widgets draw with logical-pixel primitives and text helpers, and the painter records commands with the active
/// clip / translation / opacity state.
/// </summary>
public sealed class UiPainter
{
    private UiFrameBuffer _frame = new();
    private IFontProvider _fonts;
    private UiIconRegistry _icons;

    public UiFrameBuffer Frame => _frame;
    public IFontProvider Fonts => _fonts;
    public UiIconRegistry Icons => _icons;

    public void Begin(UiFrameBuffer frame, IFontProvider fonts, UiIconRegistry icons)
    {
        _frame = frame; _fonts = fonts; _icons = icons ?? UiIconRegistry.Default;
    }

    // ---- state stacks
    public void PushClip(UiRect rect) => _frame.PushClip(rect);
    public void PopClip() => _frame.PopClip();
    public void PushTranslate(float dx, float dy) => _frame.PushTranslate(dx, dy);
    public void PopTranslate() => _frame.PopTranslate();
    public void PushOpacity(float multiplier) => _frame.PushOpacity(multiplier);
    public void PopOpacity() => _frame.PopOpacity();

    // ---- primitives
    public void FillRect(UiRect r, UiColor color, float radius = 0f) => _frame.FillRect(r, color, radius);
    public void FillRect(float x, float y, float w, float h, UiColor color, float radius = 0f) => _frame.FillRect(x, y, w, h, color, radius);
    public void StrokeRect(UiRect r, UiColor color, float thickness = 1f, float radius = 0f) => _frame.StrokeRect(r, color, thickness, radius);
    public void StrokeRect(float x, float y, float w, float h, UiColor color, float thickness = 1f, float radius = 0f) => _frame.StrokeRect(x, y, w, h, color, thickness, radius);
    public void Circle(float cx, float cy, float radius, UiColor color) => _frame.Circle(cx, cy, radius, color);
    public void Shadow(UiRect r, float radius, float blur, float opacity = 1f) => _frame.Shadow(r, radius, blur, opacity);
    public void Line(float x0, float y0, float x1, float y1, UiColor color, float thickness = 1.5f) => _frame.Line(x0, y0, x1, y1, color, thickness);
    public void Triangle(Vector2 a, Vector2 b, Vector2 c, UiColor color) => _frame.Triangle(a, b, c, color);
    public void RotatedRect(float cx, float cy, float length, float thickness, float angleRad, UiColor color) => _frame.RotatedRect(cx, cy, length, thickness, angleRad, color);
    public void Texture(int texture, UiRect r, UiColor? tint = null, float radius = 0f, bool flipY = false) => _frame.Texture(texture, r.X, r.Y, r.W, r.H, tint, radius, flipY);
    public void Custom(int customId, UiRect bounds, object payload = null) => _frame.Custom(customId, bounds, payload);

    // ---- text
    public IUiFont Font(float fontSize, bool bold = false, bool mono = false) => _fonts.Get(fontSize <= 0 ? 16f : fontSize, bold, mono);
    public float LineHeight(float fontSize, bool bold = false, bool mono = false) => Font(fontSize, bold, mono).LineHeight;
    public float TextWidth(string text, float fontSize, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text) || _fonts == null) return 0f;
        return Font(fontSize, bold, mono).Measure(text);
    }

    /// <summary>Top y that puts the optical centre of capital letters on <paramref name="cy"/>.</summary>
    public float TextCenterY(float cy, float fontSize, bool bold = false, bool mono = false)
    {
        var f = Font(fontSize, bold, mono);
        var g = f.GetGlyph('H');
        if (g.HasBitmap && g.Y1 > g.Y0) return cy - (g.Y0 + g.Y1) * 0.5f;
        return cy - f.LineHeight * 0.5f;
    }

    /// <summary>Draws one run of text with its top-left at (x, y); returns the pen advance.</summary>
    public float Text(string text, float x, float y, UiColor color, float fontSize = 0f, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        var font = Font(fontSize, bold, mono);
        float pen = x; int prev = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.ConvertToUtf32(text, i);
            bool surrogate = char.IsHighSurrogate(text[i]) && i + 1 < text.Length;
            if (prev != 0) pen += font.GetKerning(prev, cp);
            var g = font.GetGlyph(cp);
            if (g.HasBitmap)
                _frame.Glyph(font.AtlasTexture, pen + g.X0, y + g.Y0, g.X1 - g.X0, g.Y1 - g.Y0, g.U0, g.V0, g.U1, g.V1, color);
            pen += g.Advance; prev = cp;
            if (surrogate) i++;
        }
        return pen - x;
    }

    public string Ellipsis(string text, float maxWidth, float fontSize, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var font = Font(fontSize, bold, mono);
        if (maxWidth <= 0f || font.Measure(text) <= maxWidth) return text;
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

    /// <summary>Single line of text with optional width, alignment (0 left, 1 centre, 2 right) and optional ellipsis. Returns the drawn width.</summary>
    public float Label(string text, float x, float y, float width, UiColor color, float fontSize = 0f, bool bold = false, bool mono = false, int align = 0, bool ellipsis = true)
    {
        text ??= "";
        float size = fontSize <= 0 ? 16f : fontSize;
        if (width > 0 && ellipsis) text = Ellipsis(text, width, size, bold, mono);
        float tw = _fonts != null ? Font(size, bold, mono).Measure(text) : 0f;
        float dx = x;
        if (width > 0) { if (align == 1) dx = x + (width - tw) * 0.5f; else if (align == 2) dx = x + width - tw; }
        Text(text, dx, y, color, size, bold, mono);
        return tw;
    }

    // ---- icons
    public void DrawIcon(string name, float x, float y, float size, UiColor color) => UiIconPainter.Draw(_frame, _icons.GetOrFallback(name), x, y, size, color);
}
