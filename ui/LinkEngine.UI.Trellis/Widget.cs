using System.Numerics;
using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

/// <summary>Pointer event delivered through the runtime's explicit input routing.</summary>
public sealed class PointerEvent
{
    public UiMouseButton Button;
    public Vector2 Position;
    public Vector2 PressPosition;
    public Vector2 Delta;
    public UiModifiers Modifiers;
    public int ClickCount = 1;
    public bool Handled;

    public void Handle() => Handled = true;
    public bool HasShift => (Modifiers & UiModifiers.Shift) != 0;
    public bool HasCtrl => (Modifiers & UiModifiers.Ctrl) != 0;
    public bool HasAlt => (Modifiers & UiModifiers.Alt) != 0;
}

public sealed class WheelEvent
{
    public Vector2 Position;
    public float DeltaX, DeltaY;
    public UiModifiers Modifiers;
    public bool Handled;
    public void Handle() => Handled = true;
}

public sealed class KeyEvent
{
    public UiKey Key;
    public UiModifiers Modifiers;
    public bool IsRepeat;
    public bool Handled;
    public void Handle() => Handled = true;
    public bool HasShift => (Modifiers & UiModifiers.Shift) != 0;
    public bool HasCtrl => (Modifiers & UiModifiers.Ctrl) != 0;
    public bool HasAlt => (Modifiers & UiModifiers.Alt) != 0;
}

public sealed class TextInputEvent
{
    public string Text = "";
    public bool Handled;
    public void Handle() => Handled = true;
}

/// <summary>
/// Base class of every Trellis widget. Widgets are persistent objects: they are constructed once, keep their state in
/// fields, and are invalidated only when something changes. Each widget takes part in:
/// measure/arrange (constraint layout), paint (via <see cref="UiPainter"/>), pointer/keyboard routing, tick
/// (animations), per-frame pull bindings, and automation lookup through <see cref="Name"/>.
/// </summary>
public abstract class Widget
{
    internal UiRuntime Runtime;

    private Widget _parent;
    private readonly List<Widget> _children = new();
    private readonly Dictionary<Widget, UiRect> _slots = new();

    private UiRect _bounds;
    private UiRect _contentRect;
    private bool _visible = true, _enabled = true, _hitTestVisible = true, _clipChildren;
    private float _opacity = 1f;
    private Length _width = Length.Auto, _height = Length.Auto;
    private float _minWidth, _maxWidth = float.PositiveInfinity, _minHeight, _maxHeight = float.PositiveInfinity;
    private UiEdges _margin = UiEdges.Zero, _padding = UiEdges.Zero;

    public string Name { get; set; } = "";
    public Widget Parent => _parent;
    public IReadOnlyList<Widget> Children => _children;
    public UiRuntime Ui => Runtime;
    public UiRect Bounds => _bounds;
    public UiRect ContentRect => _contentRect;
    public Vector2 DesiredSize { get; private set; }
    public bool IsAttached => Runtime != null;

    // ---- style
    public UiColor Background { get; set; } = UiColor.Transparent;
    public UiColor BorderColor { get; set; } = UiColor.Transparent;
    public float BorderThickness { get; set; }
    public float CornerRadius { get; set; }

    // ---- layout properties (setters invalidate layout)
    public Length Width { get => _width; set { _width = value; InvalidateLayout(); } }
    public Length Height { get => _height; set { _height = value; InvalidateLayout(); } }
    public float MinWidth { get => _minWidth; set { _minWidth = value; InvalidateLayout(); } }
    public float MaxWidth { get => _maxWidth; set { _maxWidth = value; InvalidateLayout(); } }
    public float MinHeight { get => _minHeight; set { _minHeight = value; InvalidateLayout(); } }
    public float MaxHeight { get => _maxHeight; set { _maxHeight = value; InvalidateLayout(); } }
    public UiEdges Margin { get => _margin; set { _margin = value; InvalidateLayout(); } }
    public UiEdges Padding { get => _padding; set { _padding = value; InvalidateLayout(); } }
    public UiAlign HAlign { get; set; } = UiAlign.Stretch;
    public UiAlign VAlign { get; set; } = UiAlign.Stretch;

    public bool IsVisible { get => _visible; set { if (_visible == value) return; _visible = value; InvalidateLayout(); } }
    public bool IsEnabled { get => _enabled; set { _enabled = value; } }
    public bool IsHitTestVisible { get => _hitTestVisible; set => _hitTestVisible = value; }
    public bool ClipChildren { get => _clipChildren; set { _clipChildren = value; InvalidateLayout(); } }
    public float Opacity { get => _opacity; set => _opacity = Math.Clamp(value, 0f, 1f); }
    public bool Focusable { get; set; }
    public string Tooltip { get; set; } = "";
    public UiCursor Cursor { get; set; } = UiCursor.Arrow;

    /// <summary>True when the widget currently owns an active text editing session (runtime.IsEditing reads this).</summary>
    public virtual bool IsEditing => false;

    public bool IsHovered => Runtime != null && Runtime.Hovered == this;
    public bool IsFocused => Runtime != null && Runtime.Focused == this;
    public bool IsPressed => Runtime != null && Runtime.PressedWidget == this;
    public bool IsEffectivelyEnabled
    {
        get { for (var w = this; w != null; w = w._parent) if (!w._enabled) return false; return true; }
    }

    // ---- tree management
    public T Add<T>(T child) where T : Widget
    {
        if (child == null) return null;
        child._parent?.Remove(child);
        _children.Add(child);
        child._parent = this;
        if (Runtime != null) child.SetRuntime(Runtime);
        InvalidateLayout();
        return child;
    }

    public void AddRange(params Widget[] children) { foreach (var c in children) Add(c); }

    public bool Remove(Widget child)
    {
        if (child == null || !_children.Remove(child)) return false;
        child._parent = null;
        child.SetRuntime(null);
        _slots.Remove(child);
        InvalidateLayout();
        return true;
    }

    public void Clear()
    {
        foreach (var c in _children) { c._parent = null; c.SetRuntime(null); }
        _children.Clear(); _slots.Clear();
        InvalidateLayout();
    }

    public void BringToFront(Widget child)
    {
        if (child == null || !_children.Remove(child)) return;
        _children.Add(child);
        InvalidateLayout();
    }

    /// <summary>Places a direct child at a fixed rectangle relative to this widget's content box (used by FreePanel and custom panels).</summary>
    public void Place(Widget child, float x, float y, float w, float h)
    {
        var rect = new UiRect(x, y, w, h);
        if (child.Parent == this && _slots.TryGetValue(child, out var old) && old == rect) return;
        if (child.Parent != this) Add(child);
        _slots[child] = rect;
        InvalidateLayout();
    }

    internal void SetSlotSilent(Widget child, UiRect slot) { _slots[child] = slot; }

    public void Place(Widget child, UiRect rect) => Place(child, rect.X, rect.Y, rect.W, rect.H);

    public bool TryGetSlot(Widget child, out UiRect slot) => _slots.TryGetValue(child, out slot);

    internal void SetRuntime(UiRuntime runtime)
    {
        if (Runtime == runtime) return;
        Runtime = runtime;
        if (runtime != null) OnAttached(); else OnDetached();
        foreach (var c in _children) c.SetRuntime(runtime);
    }

    // ---- invalidation
    public void InvalidateLayout() => Runtime?.InvalidateLayout();

    // ---- bindings
    private List<Action> _bindings;
    public void AddBinding(Action binding) { (_bindings ??= new List<Action>()).Add(binding); }
    internal void AddBindingInternal(Action binding) => AddBinding(binding);
    internal void PullBindings()
    {
        if (_bindings != null) for (int i = 0; i < _bindings.Count; i++) _bindings[i]();
        for (int i = 0; i < _children.Count; i++) _children[i].PullBindings();
    }

    internal void Tick(float dt)
    {
        if (!_visible) return;
        OnTick(dt);
        for (int i = 0; i < _children.Count; i++) _children[i].Tick(dt);
    }

    // ---- layout protocol
    public Vector2 Measure(BoxConstraints c)
    {
        float maxW = MathF.Max(0f, c.MaxWidth - _margin.Horizontal);
        float maxH = MathF.Max(0f, c.MaxHeight - _margin.Vertical);
        float minW = MathF.Max(0f, c.MinWidth - _margin.Horizontal);
        float minH = MathF.Max(0f, c.MinHeight - _margin.Vertical);
        float padH = _padding.Horizontal, padV = _padding.Vertical;

        float? fixedW = ResolveExplicit(_width, maxW, c.WidthBounded);
        float? fixedH = ResolveExplicit(_height, maxH, c.HeightBounded);
        float inMinW = fixedW.HasValue ? MathF.Max(0f, fixedW.Value - padH) : MathF.Max(0f, minW - padH);
        float inMaxW = fixedW.HasValue ? MathF.Max(0f, fixedW.Value - padH) : MathF.Max(0f, maxW - padH);
        float inMinH = fixedH.HasValue ? MathF.Max(0f, fixedH.Value - padV) : MathF.Max(0f, minH - padV);
        float inMaxH = fixedH.HasValue ? MathF.Max(0f, fixedH.Value - padV) : MathF.Max(0f, maxH - padV);

        Vector2 content = MeasureCore(new BoxConstraints(inMinW, inMaxW, inMinH, inMaxH));
        float naturalW = content.X + padH, naturalH = content.Y + padV;
        float w = fixedW ?? naturalW;
        float h = fixedH ?? naturalH;

        if (w < _minWidth) w = _minWidth; if (w > _maxWidth) w = _maxWidth;
        if (h < _minHeight) h = _minHeight; if (h > _maxHeight) h = _maxHeight;
        // the parent's constraints finally win (min forces growth, max forces shrinking)
        if (w < minW) w = minW; if (w > maxW) w = maxW;
        if (h < minH) h = minH; if (h > maxH) h = maxH;
        w = MathF.Max(0f, w); h = MathF.Max(0f, h);
        DesiredSize = new Vector2(w + _margin.Horizontal, h + _margin.Vertical);
        return DesiredSize;
    }

    private static float? ResolveExplicit(Length l, float available, bool bounded)
    {
        switch (l.Kind)
        {
            case LengthKind.Pixels: return MathF.Max(0f, l.Value + l.Offset);
            case LengthKind.Percent: return bounded ? MathF.Max(0f, available * l.Value / 100f + l.Offset) : null;
            case LengthKind.Fill: return bounded ? MathF.Max(0f, available + l.Offset) : null;
            default: return null;
        }
    }

    /// <summary>Arranges the widget into <paramref name="outerRect"/> (including margin). Bounds = rect minus margin; content = minus padding.</summary>
    public void Arrange(UiRect outerRect)
    {
        _bounds = outerRect.Inset(_margin);
        _contentRect = _bounds.Inset(_padding);
        ArrangeCore(_contentRect);
    }

    protected virtual Vector2 MeasureCore(BoxConstraints constraints) => Vector2.Zero;
    protected virtual void ArrangeCore(UiRect rect) { }

    // ---- painting
    internal void PaintTree(UiPainter p)
    {
        if (!_visible) return;
        bool fade = _opacity < 0.999f;
        if (fade) p.PushOpacity(_opacity);
        OnPaint(p);
        if (_children.Count > 0)
        {
            if (_clipChildren) p.PushClip(ContentRect);
            for (int i = 0; i < _children.Count; i++) _children[i].PaintTree(p);
            if (_clipChildren) p.PopClip();
        }
        OnPaintForeground(p);
        if (fade) p.PopOpacity();
    }

    /// <summary>Draws the widget's own visuals (default fills Background / strokes Border).</summary>
    protected virtual void OnPaint(UiPainter p)
    {
        if (Background.A > 0f) p.FillRect(Bounds, Background, CornerRadius);
        if (BorderThickness > 0f && BorderColor.A > 0f) p.StrokeRect(Bounds, BorderColor, BorderThickness, CornerRadius);
    }

    /// <summary>Draws on top of children (markers, overlays that must stay above child controls).</summary>
    protected virtual void OnPaintForeground(UiPainter p) { }

    // ---- hit testing (world coordinates)
    internal virtual bool HitTest(Vector2 point, UiRect clip, out Widget hit)
    {
        hit = null;
        if (!_visible || !_hitTestVisible) return false;
        var myClip = _clipChildren ? clip.Clip(ContentRect) : clip;
        // widgets that lie outside the active clip cannot be hit
        for (int i = _children.Count - 1; i >= 0; i--)
        {
            var c = _children[i];
            if (c.HitTest(point, myClip, out hit)) return true;
        }
        if (!_bounds.Contains(point) || !clip.Contains(point)) return false;
        if (!HitTestCore(point)) return false;
        hit = this; return true;
    }

    /// <summary>Override for non-rectangular shapes (circles, polygons). Default: the widget's bounds rectangle.</summary>
    protected virtual bool HitTestCore(Vector2 point) => _bounds.Contains(point);

    // ---- events (override in subclasses)
    public virtual void OnAttached() { }
    public virtual void OnDetached() { }
    public virtual void OnTick(float dt) { }
    public virtual void OnPointerEnter() { }
    public virtual void OnPointerLeave() { }
    public virtual void OnPointerMove(PointerEvent e) { }
    public virtual void OnPointerPressed(PointerEvent e) { }
    public virtual void OnPointerReleased(PointerEvent e) { }
    public virtual void OnPointerWheel(WheelEvent e) { }
    public virtual void OnClick(PointerEvent e) { }
    public virtual void OnDoubleClick(PointerEvent e) { }
    public virtual void OnRightClick(PointerEvent e) { }
    public virtual void OnKeyDown(KeyEvent e) { }
    public virtual void OnKeyUp(KeyEvent e) { }
    public virtual void OnTextInput(TextInputEvent e) { }
    public virtual void OnFocusChanged(bool focused) { }

    // ---- interaction helpers
    public void CapturePointer() => Runtime?.CapturePointer(this);
    public void ReleasePointer() => Runtime?.ReleasePointer(this);
    public void Focus() => Runtime?.FocusWidget(this);
    public void Blur() { if (IsFocused) Runtime?.FocusWidget(null); }
    public void PublishRegion(string name, UiRect rect) => Runtime?.PublishRegion(name, rect);
}

/// <summary>Base class for widgets that own children and arrange them (StackPanel, GridPanel, FreePanel, ScrollView…). Also usable directly as a plain styled box / spacer.</summary>
public class Panel : Widget
{
}

/// <summary>Small helpers for inline invalidation.</summary>
public static class WidgetExtensions
{
    public static T Named<T>(this T widget, string name) where T : Widget { widget.Name = name; return widget; }
    public static T WithTooltip<T>(this T widget, string tooltip) where T : Widget { widget.Tooltip = tooltip ?? ""; return widget; }
    /// <summary>Registers a pull binding executed once per frame before layout.</summary>
    public static T Bind<T>(this T widget, Action binding) where T : Widget { widget.AddBinding(binding); return widget; }
}
