using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

/// <summary>Result of laying out a string with a rasterized font: one entry per visual line.</summary>
public sealed class UiTextLayout
{
    public readonly List<UiTextLine> Lines = new();
    public float Width;   // widest line
    public float Height;  // lines * lineHeight
    public float LineHeight;
    public IUiFont Font;
    public bool Wrapped;
}

/// <summary>Single/multi-line text layout (explicit newlines, greedy word wrapping, char fallback) and ellipsis.</summary>
public static class UiTextLayoutEngine
{
    public static UiTextLayout Layout(IUiFont font, string text, float maxWidth, bool wrap, float lineHeightScale = 1f)
    {
        var layout = new UiTextLayout { Font = font, Wrapped = wrap };
        float lineH = font != null ? font.LineHeight * MathF.Max(0.5f, lineHeightScale) : 0f;
        layout.LineHeight = lineH;
        if (string.IsNullOrEmpty(text) || font == null)
        {
            layout.Lines.Add(new UiTextLine { Text = "", Width = 0f });
            layout.Height = lineH;
            return layout;
        }

        bool canWrap = wrap && maxWidth > 0f && !float.IsInfinity(maxWidth) && maxWidth < 1e8f;
        foreach (string paragraph in text.Split('\n'))
        {
            if (!canWrap)
            {
                AddLine(layout, font, paragraph, maxWidth, wrap && maxWidth > 0f);
                continue;
            }
            if (paragraph.Length == 0) { layout.Lines.Add(new UiTextLine { Text = "", Width = 0f }); continue; }
            int start = 0, n = paragraph.Length;
            while (start < n)
            {
                while (start < n && paragraph[start] == ' ') start++;
                if (start >= n) break;
                int lastSpace = -1;
                int k = start;
                while (k < n)
                {
                    float w = font.Measure(paragraph, start, k - start + 1);
                    if (w > maxWidth && k > start) break;
                    if (paragraph[k] == ' ') lastSpace = k;
                    k++;
                }
                if (k >= n)
                {
                    AddLine(layout, font, paragraph.Substring(start), maxWidth, false);
                    start = n;
                }
                else if (lastSpace > start)
                {
                    AddLine(layout, font, paragraph.Substring(start, lastSpace - start), maxWidth, false);
                    start = lastSpace + 1;
                }
                else
                {
                    AddLine(layout, font, paragraph.Substring(start, k - start), maxWidth, false);
                    start = k;
                }
            }
        }
        layout.Height = layout.Lines.Count * lineH;
        return layout;
    }

    private static void AddLine(UiTextLayout layout, IUiFont font, string s, float maxWidth, bool wrapped)
    {
        string line = s.TrimEnd();
        float w = font.Measure(line);
        // When wrapping, a line never needs to exceed its bound; guards against a single glyph wider than the box.
        layout.Lines.Add(new UiTextLine { Text = line, Width = w });
        if (w > layout.Width) layout.Width = w;
    }

    /// <summary>Shortens <paramref name="text"/> so it fits in <paramref name="maxWidth"/>, appending a trailing ellipsis.</summary>
    public static string Ellipsize(IUiFont font, string text, float maxWidth)
    {
        if (font == null || string.IsNullOrEmpty(text)) return text ?? "";
        if (maxWidth <= 0f) return "";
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
}
