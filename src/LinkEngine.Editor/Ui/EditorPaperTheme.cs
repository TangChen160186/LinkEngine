using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Maps the editor's persisted appearance settings (<see cref="EditorStyleConfig"/>: preset, accent hex, font size,
/// corner radius, density) onto the Paper theme used by the editor UI.
/// </summary>
public static class EditorPaperTheme
{
    public static PaperTheme Create(EditorStyleConfig cfg)
    {
        cfg ??= new EditorStyleConfig();
        var t = PaperTheme.Preset(cfg.Preset);
        float baseFont = Math.Clamp(cfg.FontSize, 11f, 24f);
        t.BaseFontSize = baseFont;
        t.SmallFontSize = MathF.Max(10f, baseFont - 3f);
        t.HeaderFontSize = baseFont + 3f;
        t.CornerRadius = Math.Clamp(cfg.CornerRadius, 0f, 14f);
        t.Density = Math.Clamp(cfg.Density, 0.8f, 1.3f);
        UiColor accent = PaperTheme.C("#4C9AFF");
        if (!string.IsNullOrWhiteSpace(cfg.AccentHex))
        {
            try { accent = UiColor.FromHex(cfg.AccentHex.Trim()); } catch { }
        }
        return t.WithAccent(accent);
    }
}
