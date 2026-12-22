using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

// The layered paint pass that emits UiDrawList commands, plus the tooltip overlay.
public sealed partial class PaperUi
{
    private static UiColor MulA(UiColor c, float a) => new(c.R, c.G, c.B, c.A * a);

    private void RenderFrame()
    {
        var viewport = new UiRect(0f, 0f, Width, Height);
        var layers = new SortedSet<int>();
        foreach (int idx in _paintOrder) layers.Add(_elements[idx].EffectiveLayer);
        foreach (int layer in layers) PaintLayer(0, layer, viewport, 1f);
        DrawTooltip();
    }

    private void PaintLayer(int index, int layer, UiRect clip, float parentOpacity)
    {
        var e = _elements[index];
        if (e.Layout.Hidden) return;
        bool match = e.EffectiveLayer == layer;
        float opacity = parentOpacity * (e.Style != null ? Math.Clamp(e.Style.Opacity, 0f, 1f) : 1f);
        bool clipsChildren = (e.ClipChildren || e.Scrollable) && e.Children.Count > 0;
        if (match) PaintBody(e, opacity);
        if (clipsChildren) DrawList.PushClip(e.Rect);
        UiRect childClip = clipsChildren ? clip.Clip(e.Rect) : clip;
        for (int i = 0; i < e.Children.Count; i++) PaintLayer(e.Children[i], layer, childClip, opacity);
        if (clipsChildren) DrawList.PopClip();
        if (match && e.DrawForeground != null)
        {
            var st = e.Style;
            UiRect fr = st != null && (st.TranslateX != 0f || st.TranslateY != 0f) ? e.Rect.Offset(st.TranslateX, st.TranslateY) : e.Rect;
            e.DrawForeground.Invoke(DrawList, fr);
        }
        if (match && e.Scrollable && e.MaxScroll > 0.5f && e.Rect.H > 8f)
        {
            // slim scrollbar thumb at the right edge of the viewport
            float trackH = e.Rect.H - 4f;
            float thumbH = MathF.Max(24f, trackH * (e.Rect.H / MathF.Max(1f, e.ContentExtent)));
            float t = Math.Clamp(e.ScrollOffset / MathF.Max(0.001f, e.MaxScroll), 0f, 1f);
            float ty = e.Rect.Y + 2f + (trackH - thumbH) * t;
            UiColor thumb = MulA(Theme.ScrollThumb, opacity * 0.9f);
            DrawList.DrawRect(e.Rect.Right - 8f, ty, 4f, thumbH, thumb, 2f);
        }
    }

    private void PaintBody(UiElementData e, float opacity)
    {
        var st = e.Style;
        if (st == null) return;
        UiRect rect = e.Rect;
        if (st.TranslateX != 0f || st.TranslateY != 0f) rect = rect.Offset(st.TranslateX, st.TranslateY);
        float w = rect.W, h = rect.H;
        if (w <= 0f || h <= 0f) return;
        float rad = MathF.Min(st.Rounded, MathF.Min(w, h) * 0.5f);

        if (st.ShadowOpacity > 0f && st.ShadowBlur > 0f)
            DrawList.DrawShadow(new UiRect(rect.X + st.ShadowX, rect.Y + st.ShadowY, w, h), rad, st.ShadowBlur, st.ShadowOpacity * opacity);

        UiColor bg = MulA(st.BackgroundColor, opacity);
        if (bg.A > 0f) DrawList.DrawRect(rect, bg, rad);

        UiColor bc = MulA(st.BorderColor, opacity);
        if (st.BorderWidth > 0f && bc.A > 0f) DrawList.DrawStroke(rect, bc, st.BorderWidth, rad);

        if (!string.IsNullOrEmpty(e.IconName))
        {
            float size = MathF.Min(e.IconSize > 0f ? e.IconSize : 16f, MathF.Min(w, h));
            UiColor icol = MulA(e.IconColor ?? st.TextColor, opacity);
            Icons.Draw(DrawList, e.IconName, rect.X + (w - size) * 0.5f, rect.Y + (h - size) * 0.5f, size, icol);
        }

        if (!string.IsNullOrEmpty(e.Text) && e.TextLayout != null) PaintText(e, rect, opacity);

        e.Draw?.Invoke(DrawList, rect);
    }

    private void PaintText(UiElementData e, UiRect rect, float opacity)
    {
        var st = e.Style;
        var layout = e.TextLayout;
        if (layout == null) return;
        var font = layout.Font ?? Fonts.Get(MathF.Max(1f, st.FontSize), st.Bold, st.Mono);
        UiRect area = e.ContentRect.Offset(st.TranslateX, st.TranslateY);
        if (area.W <= 0.5f || area.H <= 0.5f) return;
        int hAlign = (int)st.TextAlignment % 3, vAlign = (int)st.TextAlignment / 3;
        float totalH = layout.Height;
        float y0 = vAlign == 0 ? area.Y : vAlign == 1 ? area.Y + (area.H - totalH) * 0.5f : area.Y + area.H - totalH;
        UiColor color = MulA(st.TextColor, opacity);
        DrawList.PushClip(rect);
        for (int i = 0; i < layout.Lines.Count; i++)
        {
            var line = layout.Lines[i];
            string text = line.Text; float lw = line.Width;
            if (st.TextTruncate && !st.TextWrap && lw > area.W)
            {
                text = UiTextLayoutEngine.Ellipsize(font, text, area.W);
                lw = font.Measure(text);
            }
            float x = hAlign == 0 ? area.X : hAlign == 1 ? area.X + (area.W - lw) * 0.5f : area.X + area.W - lw;
            float y = y0 + i * layout.LineHeight;
            UiTextDrawing.DrawText(DrawList, font, text, x, y, color);
        }
        DrawList.PopClip();
    }

    private void DrawTooltip()
    {
        if (string.IsNullOrEmpty(_tooltipText)) return;
        float fs = Theme.FontSmall;
        var font = Fonts.Get(fs);
        float tw = font.Measure(_tooltipText), lh = font.LineHeight;
        float padX = 8f, padY = 5f;
        float w = tw + padX * 2f, h = lh + padY * 2f;
        float x = _tooltipPos.X + 14f, y = _tooltipPos.Y + 20f;
        if (x + w > Width - 4f) x = Width - w - 4f;
        if (y + h > Height - 4f) y = _tooltipPos.Y - h - 8f;
        x = MathF.Max(4f, x); y = MathF.Max(4f, y);
        DrawList.DrawShadow(x, y + 2f, w, h, 5f, 8f, 0.5f);
        DrawList.DrawRect(x, y, w, h, Theme.TooltipBg, 5f);
        DrawList.DrawStroke(x, y, w, h, Theme.BorderStrong, 1f, 5f);
        UiTextDrawing.DrawText(DrawList, font, _tooltipText, x + padX, y + padY, Theme.Text);
        _named["tooltip"] = new PaperElement(0, "tooltip", new UiRect(x, y, w, h));
    }
}
