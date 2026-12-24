using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Base class for overlay popup cards: rounded surface with a drop shadow. Subclasses place their persistent Trellis
/// controls from <see cref="ArrangeChildren"/> in popup-local coordinates.
/// </summary>
public abstract class PopupPanelBase : FreePanel
{
    protected readonly EditorApplication App;
    protected float PanelW = 300f, PanelH = 200f;
    private UiRect _content;

    protected PopupPanelBase(EditorApplication app)
    {
        App = app;
        var t = app.Ui.Theme;
        Background = t.PopupBg; BorderColor = t.BorderStrong; BorderThickness = 1f; CornerRadius = t.CornerRadius + 1f;
        ClipChildren = false;
    }

    protected UiTheme T => App.Ui.Theme;
    protected UiRuntime UiRt => App.Ui;

    protected override Vector2 MeasureCore(BoxConstraints c) => new(PanelW, PanelH);

    protected override void ArrangeCore(UiRect rect)
    {
        _content = rect;
        ArrangeChildren(rect);
    }

    protected virtual void ArrangeChildren(UiRect content) { }

    protected void PlaceChild(Widget w, float x, float y, float ww, float hh)
    {
        if (w.Parent != this) Add(w);
        w.Measure(BoxConstraints.Tight(ww, hh));
        w.Arrange(new UiRect(_content.X + x, _content.Y + y, ww, hh));
    }

    protected override void OnPaint(UiPainter p)
    {
        p.Shadow(new UiRect(Bounds.X, Bounds.Y + 3f, Bounds.W, Bounds.H), CornerRadius, 16f, 0.5f);
        base.OnPaint(p);
        PaintContent(p);
    }

    /// <summary>Draw custom popup content (called with world coordinates; local = world - Bounds.X/Y).</summary>
    protected virtual void PaintContent(UiPainter p) { }

    protected void Label(UiPainter p, string s, float x, float y, float w, UiColor c, float fs = 12f, bool bold = false, bool mono = false, int align = 0)
        => p.Label(s ?? "", Bounds.X + x, Bounds.Y + y, w, c, fs, bold, mono, align);

    protected void LabelAt(UiPainter p, string s, float x, float cy, float w, UiColor c, float fs = 12f, bool bold = false, bool mono = false, int align = 0)
        => p.Label(s ?? "", Bounds.X + x, Bounds.Y + p.TextCenterY(Bounds.Y + cy, fs, bold, mono), w, c, fs, bold, mono, align);

    protected void PublishLocal(string name, float x, float y, float w, float h)
        => PublishRegion(name, new UiRect(Bounds.X + x, Bounds.Y + y, w, h));
}

/// <summary>Pan / zoom viewport for node-graph canvases (pan with Space+LMB, Alt+LMB, RMB drag or MMB; wheel zoom at cursor).</summary>
public sealed class GraphViewport
{
    public Vector2 Pan { get; set; } = new(40, 40);
    public float Zoom { get; set; } = 1f;
    public bool IsPanning { get; private set; }
    private Vector2 _panStartMouse, _panStartPan;
    private bool _rmbPending, _panLeft, _panRight, _panMiddle;
    private Vector2 _rmbDownPos;

    public Vector2 ScreenToGraph(Vector2 canvasLocal) => (canvasLocal - Pan) / Zoom;
    public Vector2 GraphToScreen(Vector2 graph) => Pan + graph * Zoom;

    public void Reset() { Pan = new Vector2(40, 40); Zoom = 1f; IsPanning = false; _rmbPending = false; _panLeft = _panRight = _panMiddle = false; }

    public void Fit(UiRect canvas, float minX, float minY, float maxX, float maxY, float pad = 56f)
    {
        float gw = MathF.Max(100f, maxX - minX), gh = MathF.Max(60f, maxY - minY);
        Zoom = Math.Clamp(MathF.Min((canvas.W - pad * 2) / gw, (canvas.H - pad * 2) / gh), 0.2f, 1.15f);
        Pan = new Vector2(canvas.W * 0.5f - (minX + maxX) * 0.5f * Zoom, canvas.H * 0.5f - (minY + maxY) * 0.5f * Zoom);
    }

    /// <summary>Wheel zoom around the pointer (canvas-local coordinates).</summary>
    public void ZoomAt(Vector2 mouseLocal, float wheelDelta)
    {
        if (MathF.Abs(wheelDelta) < 1e-5f) return;
        var before = ScreenToGraph(mouseLocal);
        Zoom = Math.Clamp(Zoom * MathF.Pow(1.12f, wheelDelta), 0.25f, 2.4f);
        Pan = mouseLocal - before * Zoom;
    }

    /// <summary>Call from pointer pressed handlers. Returns true when the press started a pan or a pending right-drag.</summary>
    public bool OnPressed(UiRuntime ui, Vector2 screen, UiMouseButton button, bool allowPan)
    {
        if (!allowPan || IsPanning) return false;
        if (button == UiMouseButton.Left && (ui.IsKeyDown(UiKey.Space) || ui.AltDown)) { StartPan(screen, 0); return true; }
        if (button == UiMouseButton.Middle) { StartPan(screen, 2); return true; }
        if (button == UiMouseButton.Right && !ui.AltDown) { _rmbPending = true; _rmbDownPos = screen; _panStartMouse = screen; _panStartPan = Pan; return true; }
        return false;
    }

    public void OnReleased(UiMouseButton button)
    {
        if (_rmbPending && button == UiMouseButton.Right) { _rmbPending = false; }
        if (IsPanning && ((_panLeft && button == UiMouseButton.Left) || (_panRight && button == UiMouseButton.Right) || (_panMiddle && button == UiMouseButton.Middle)))
        { IsPanning = false; _panLeft = _panRight = _panMiddle = false; }
    }

    /// <summary>Call from pointer move handlers. Returns true while panning (the caller should skip hit-testing).</summary>
    public bool OnMove(UiRuntime ui, Vector2 screen)
    {
        if (_rmbPending)
        {
            if (!ui.RightDown) _rmbPending = false;
            else if ((screen - _rmbDownPos).Length() > 5f) { IsPanning = true; _panRight = true; _rmbPending = false; _panStartMouse = _rmbDownPos; _panStartPan = Pan; }
        }
        if (IsPanning)
        {
            if (!ui.LeftDown && !ui.RightDown && !ui.MiddleDown) { IsPanning = false; _panLeft = _panRight = _panMiddle = false; return false; }
            Pan = _panStartPan + (screen - _panStartMouse);
            return true;
        }
        return false;
    }

    /// <summary>True when a right-button release without movement should open a context menu at the pointer.</summary>
    public bool ConsumeRightClick(Vector2 releaseScreen, out Vector2 graphPos)
    {
        graphPos = default;
        if (!_rmbPending) return false;
        _rmbPending = false;
        if ((releaseScreen - _rmbDownPos).Length() >= 5f) return false;
        return true;
    }

    private void StartPan(Vector2 screen, int button)
    {
        IsPanning = true; _panLeft = button == 0; _panMiddle = button == 2; _panRight = false; _rmbPending = false;
        _panStartMouse = screen; _panStartPan = Pan;
    }
}

/// <summary>Small drawing helpers shared by the custom-drawn editor panels.</summary>
internal static class EditorDraw
{
    public static UiColor Hex(string hex) => UiColor.FromHex(hex);

    public static void Bezier(UiPainter p, Vector2 a, Vector2 b, UiColor color, float thickness, float bend = 0f, bool dashed = false, bool arrow = true)
    {
        float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f);
        Vector2 c1 = new(a.X + dx, a.Y + bend), c2 = new(b.X - dx, b.Y + bend);
        Vector2 prev = a;
        for (int i = 1; i <= 20; i++)
        {
            float t = i / 20f, u = 1f - t;
            var pt = new Vector2(
                u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X,
                u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
            if (!dashed || i % 2 == 0) p.Line(prev.X, prev.Y, pt.X, pt.Y, color, thickness);
            prev = pt;
        }
        if (!arrow) return;
        var dir = b - prev;
        if (dir.LengthSquared() > 1e-4f)
        {
            dir = Vector2.Normalize(dir); var perp = new Vector2(-dir.Y, dir.X);
            float s = 9f;
            p.Triangle(b, b - dir * s + perp * s * 0.5f, b - dir * s - perp * s * 0.5f, color);
        }
    }

    public static Vector2 BezierPoint(Vector2 a, Vector2 b, float bend, float t)
    {
        float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f);
        Vector2 c1 = new(a.X + dx, a.Y + bend), c2 = new(b.X - dx, b.Y + bend);
        float u = 1f - t;
        return new Vector2(
            u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X,
            u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
    }

    public static float DistToBezier(Vector2 mouse, Vector2 a, Vector2 b, float bend, int steps = 16)
    {
        float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f);
        Vector2 c1 = new(a.X + dx, a.Y + bend), c2 = new(b.X - dx, b.Y + bend);
        Vector2 prev = a; float best = float.MaxValue;
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps, u = 1f - t;
            var pt = new Vector2(
                u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X,
                u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
            best = MathF.Min(best, DistSeg(mouse, prev, pt));
            prev = pt;
        }
        return best;
    }

    public static float DistSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a; float l2 = ab.LengthSquared();
        if (l2 < 1e-6f) return (p - a).Length();
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f);
        return (p - (a + ab * t)).Length();
    }
}

/// <summary>Custom-painted widget that also arranges its slotted child controls (used by scroll-body panels).</summary>
public class SlotWidget : Widget
{
    protected void ArrangeSlotChildren(UiRect content)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!child.IsVisible || !TryGetSlot(child, out var slot)) continue;
            var r = new UiRect(content.X + slot.X, content.Y + slot.Y, slot.W, slot.H);
            child.Measure(BoxConstraints.Tight(slot.W, slot.H));
            child.Arrange(r);
        }
    }
}
