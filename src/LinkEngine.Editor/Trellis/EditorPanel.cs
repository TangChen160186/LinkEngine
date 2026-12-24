using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Base class of every editor dock panel: a persistent <see cref="FreePanel"/> that fills its dock content area.
/// Subclasses place Trellis child controls (text fields, buttons, …) from <see cref="OnLayout"/> using local
/// coordinates and paint custom content in <see cref="OnPaintPanel"/>; pointer and key events arrive through the
/// runtime's explicit routing (no per-frame polling required).
/// </summary>
public abstract class EditorPanel : FreePanel
{
    protected readonly EditorApplication App;
    protected EditorState St => App.State;
    protected new UiRuntime Ui => App.Ui;
    protected UiTheme T => App.Ui.Theme;

    protected EditorPanel(EditorApplication app) { App = app; }

    protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);

    protected override void ArrangeCore(UiRect rect)
    {
        OnLayout(new UiRect(0, 0, rect.W, rect.H));
        base.ArrangeCore(rect);
    }

    /// <summary>Lay out child controls for the given local panel size (call <see cref="Widget.Place(Widget,float,float,float,float)"/>).</summary>
    protected virtual void OnLayout(UiRect size) { }

    protected override void OnPaint(UiPainter p)
    {
        p.FillRect(Bounds, T.PanelBg);
        OnPaintPanel(p);
    }

    protected abstract void OnPaintPanel(UiPainter p);

    // ---- text measuring through the runtime painter (valid during layout and paint)
    protected float TW(string s, float fs, bool bold = false, bool mono = false) => Ui.Painter.TextWidth(s, fs, bold, mono);
    protected float LH(float fs, bool bold = false, bool mono = false) => Ui.Painter.LineHeight(fs, bold, mono);
    protected float CY(float cy, float fs, bool bold = false, bool mono = false) => Ui.Painter.TextCenterY(cy, fs, bold, mono);

    // ---- pointer helpers (local coordinates are relative to the panel's top-left corner)
    protected Vector2 LocalMouse => Ui.PointerPosition - new Vector2(Bounds.X, Bounds.Y);
    protected Vector2 LocalPoint(PointerEvent e) => e.Position - new Vector2(Bounds.X, Bounds.Y);
    protected bool HoverLocal(UiRect localRect) => !Ui.HasBlockingOverlay && localRect.Contains(LocalMouse);

    protected void Text(UiPainter p, string s, float x, float y, float w, UiColor c, float fs = 0f, bool bold = false, bool mono = false, int align = 0, bool ellipsis = true)
        => p.Label(s ?? "", x, y, w, c, fs <= 0 ? T.BaseFontSize : fs, bold, mono, align, ellipsis);

    /// <summary>Text placed at a local position with optical vertical centring around <paramref name="cy"/>.</summary>
    protected void TextAt(UiPainter p, string s, float x, float cy, float w, UiColor c, float fs = 0f, bool bold = false, bool mono = false, int align = 0, bool ellipsis = true)
    {
        float size = fs <= 0 ? T.BaseFontSize : fs;
        p.Label(s ?? "", x, CY(cy, size, bold, mono), w, c, size, bold, mono, align, ellipsis);
    }
}
