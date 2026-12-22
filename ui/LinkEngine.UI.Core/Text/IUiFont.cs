namespace LinkEngine.UI.Core;

/// <summary>Rasterized glyph description: logical offsets relative to the line's top-left plus atlas UVs and advance.</summary>
public sealed class UiGlyph
{
    public int Codepoint;
    public bool HasBitmap;
    public float X0, Y0, X1, Y1;
    public float U0, V0, U1, V1;
    public float Advance;
}

/// <summary>A rasterized font face at a fixed logical size. Text metrics are in logical pixels.</summary>
public interface IUiFont
{
    float LogicalSize { get; }
    float Ascent { get; }
    float Descent { get; }
    float LineHeight { get; }
    float Size { get; }
    int AtlasTexture { get; }
    UiGlyph GetGlyph(int codepoint);
    float GetKerning(int a, int b);
    float Measure(string text, int start = 0, int count = -1);
}

/// <summary>Font cache used by the toolkit for measuring and drawing text; implemented by a text backend (e.g. LinkEngine.UI.Text).</summary>
public interface IUiFontProvider
{
    void SetPixelRatio(float ratio);
    IUiFont Get(float logicalSize, bool bold = false, bool mono = false);
}
