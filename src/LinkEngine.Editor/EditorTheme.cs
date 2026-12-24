using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>Maps the persisted appearance settings (<see cref="EditorStyleConfig"/>) onto the Trellis <see cref="UiTheme"/>.</summary>
public static class EditorTheme
{
    public static UiTheme Create(EditorStyleConfig cfg)
    {
        cfg ??= new EditorStyleConfig();
        var t = UiTheme.Preset(cfg.Preset);
        float baseFont = Math.Clamp(cfg.FontSize, 11f, 24f);
        t.BaseFontSize = baseFont;
        t.SmallFontSize = MathF.Max(10f, baseFont - 3f);
        t.HeaderFontSize = baseFont + 3f;
        t.CornerRadius = Math.Clamp(cfg.CornerRadius, 0f, 14f);
        t.Density = Math.Clamp(cfg.Density, 0.8f, 1.3f);
        UiColor accent = UiColor.FromHex("#4C9AFF");
        if (!string.IsNullOrWhiteSpace(cfg.AccentHex))
        {
            try { accent = UiColor.FromHex(cfg.AccentHex.Trim()); } catch { }
        }
        return t.WithAccent(accent);
    }
}
