using System.Numerics;
using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

public sealed class FoundElement
{
    public bool Found;
    public UiRect Bounds;
    public Vector2 Center => Bounds.Center;
    public Widget Widget;
    public bool Contains(Vector2 p) => Found && Bounds.Contains(p);
}

public sealed class ShortcutBinding
{
    public UiKey Key;
    public UiModifiers Modifiers;
    public Action Handler;
    public Func<bool> When;
    public Widget Scope;
}

/// <summary>Drag payload plus optional ghost painter; drop targets implement <see cref="IDropTarget"/> in their ancestor chain.</summary>
public interface IDropTarget
{
    bool CanDrop(object payload);
    void DragOver(object payload, Vector2 position, out string hint);
    void DragLeave(object payload);
    void Drop(object payload, Vector2 position);
}

/// <summary>
/// The single owner of mutable UI state. Hosts queue raw input events (pointer/keyboard/text/wheel) and call
/// <see cref="RunFrame"/>, which runs the fixed pipeline:
/// input routing → pull bindings → tick → layout (dirty) → hover/tooltip → paint.
/// Input handlers run before layout and paint, so state changes and overlay open/close take effect in the same frame.
/// </summary>
public sealed class UiRuntime
{
    private enum EvKind { Move, Button, Wheel, Key, Text }
    private struct QueuedEvent
    {
        public EvKind Kind; public float X, Y, Dx, Dy; public UiMouseButton Button; public bool Down; public UiKey Key; public string Text;
    }

    private const float DoubleClickTime = 0.32f;
    private const float TooltipDelay = 0.35f;

    private readonly List<QueuedEvent> _queue = new();
    private readonly Dictionary<string, UiRect> _regions = new();
    private readonly Dictionary<string, UiRect> _frameRegions = new();
    private readonly List<ShortcutBinding> _shortcuts = new();
    private readonly HashSet<UiKey> _keysDown = new();
    private readonly HashSet<UiKey> _keysPressed = new();
    private bool _layoutDirty = true;

    private Widget _pressTarget, _lastClickTarget;
    private UiMouseButton _pressButton;
    private Vector2 _pressPosition;
    private Vector2 _lastClickPosition;
    private int _clickCount, _pressClickCount;
    private float _lastClickTime = -10f;
    private float _hoverDuration;
    private UiRect? _lastTooltipAnchor;

    // drag & drop
    private object _dragPayload;
    private IDropTarget _dragTarget;
    private Action<UiPainter, Vector2> _dragGhost;
    private Vector2 _dragPosition;
    private string _dropHint = "";

    public IFontProvider Fonts { get; }
    public UiIconRegistry Icons { get; }
    public UiTheme Theme { get; set; }
    public Panel Root { get; }
    public OverlayService Overlay { get; }
    public UiFrameBuffer FrameBuffer { get; } = new();
    public UiPainter Painter { get; } = new();

    public float Width { get; private set; } = 1280f;
    public float Height { get; private set; } = 720f;
    public float PixelRatio { get; private set; } = 1f;
    public float Time { get; private set; }
    public int FrameIndex { get; private set; }
    public float LastDelta { get; private set; }

    // pointer / keyboard state
    public Vector2 PointerPosition { get; private set; }
    public Vector2 PointerDelta { get; private set; }
    public UiModifiers Modifiers { get; private set; }
    public bool LeftDown { get; private set; }
    public bool RightDown { get; private set; }
    public bool MiddleDown { get; private set; }
    public bool LeftPressed { get; private set; }
    public bool LeftReleased { get; private set; }
    public bool RightPressed { get; private set; }
    public bool RightReleased { get; private set; }
    public bool MiddlePressed { get; private set; }
    public bool MiddleReleased { get; private set; }
    public bool DoubleClick { get; private set; }
    public float WheelDelta { get; private set; }
    public bool ShiftDown => (Modifiers & UiModifiers.Shift) != 0;
    public bool CtrlDown => (Modifiers & UiModifiers.Ctrl) != 0;
    public bool AltDown => (Modifiers & UiModifiers.Alt) != 0;
    public UiKey LastKey { get; private set; }

    public Widget Hovered { get; private set; }
    public Widget Focused { get; private set; }
    public Widget Captured { get; private set; }
    public Widget PressedWidget => _pressTarget;
    public UiCursor Cursor { get; private set; } = UiCursor.Arrow;
    public string TooltipText { get; private set; } = "";
    public UiRect TooltipAnchor { get; private set; }

    public bool IsEditing
    {
        get
        {
            for (var w = Focused; w != null; w = w.Parent) if (w.IsEditing) return true;
            return false;
        }
    }

    public bool HasBlockingOverlay => Overlay.HasBlocking;
    public bool HasModal => Overlay.HasModal;
    public bool IsDragging => _dragPayload != null;
    public object DragPayload => _dragPayload;
    public Vector2 DragPosition => _dragPosition;
    public string DropHint => _dropHint;

    public UiRuntime(IFontProvider fonts, UiTheme theme, UiIconRegistry icons = null)
    {
        Fonts = fonts; Theme = theme ?? UiTheme.Graphite(); Icons = icons ?? BuiltInIcons.EnsureDefault();
        Overlay = new OverlayService(this);
        Painter.Begin(FrameBuffer, Fonts, Icons); // measurement during layout uses the same painter fonts/icons
        Root = new RootWidget { Name = "__root" };
        Root.SetRuntime(this);
    }

    // ================================================================ host input API
    public void SetViewport(float logicalWidth, float logicalHeight, float pixelRatio = 1f)
    {
        float w = MathF.Max(1f, logicalWidth), h = MathF.Max(1f, logicalHeight);
        float r = pixelRatio <= 0f ? 1f : pixelRatio;
        if (MathF.Abs(w - Width) > 0.01f || MathF.Abs(h - Height) > 0.01f || MathF.Abs(r - PixelRatio) > 0.001f)
        {
            Width = w; Height = h;
            if (MathF.Abs(r - PixelRatio) > 0.001f) { PixelRatio = r; Fonts?.SetPixelRatio(r); }
            _layoutDirty = true;
        }
    }

    public void SetPointerPosition(float x, float y) => _queue.Add(new QueuedEvent { Kind = EvKind.Move, X = x, Y = y });
    public void SetPointerButton(UiMouseButton button, bool down) => _queue.Add(new QueuedEvent { Kind = EvKind.Button, Button = button, Down = down });
    public void SetPointerWheel(float deltaY, float deltaX = 0f) => _queue.Add(new QueuedEvent { Kind = EvKind.Wheel, Dy = deltaY, Dx = deltaX });
    public void SetKey(UiKey key, bool down) => _queue.Add(new QueuedEvent { Kind = EvKind.Key, Key = key, Down = down });
    public void AddInputCharacter(string text) { if (!string.IsNullOrEmpty(text)) _queue.Add(new QueuedEvent { Kind = EvKind.Text, Text = text }); }
    public void SetModifiers(bool shift, bool ctrl, bool alt)
    {
        var m = UiModifiers.None; if (shift) m |= UiModifiers.Shift; if (ctrl) m |= UiModifiers.Ctrl; if (alt) m |= UiModifiers.Alt;
        Modifiers = m;
    }
    public void ClearInput() { _queue.Clear(); _keysDown.Clear(); LeftDown = RightDown = MiddleDown = false; }

    public void SetClipboard(Func<string> get, Action<string> set) { _clipboardGet = get; _clipboardSet = set; }
    private Func<string> _clipboardGet;
    private Action<string> _clipboardSet;
    public string GetClipboard() { try { return _clipboardGet?.Invoke() ?? ""; } catch { return ""; } }
    public void SetClipboardText(string text) { try { _clipboardSet?.Invoke(text ?? ""); } catch { } }

    public bool IsKeyDown(UiKey key) => _keysDown.Contains(key);
    public bool WasKeyPressed(UiKey key) => _keysPressed.Contains(key);
    public bool IsPointerOver(Widget w) => w != null && w.IsAttached && w.Bounds.Contains(PointerPosition);

    // ================================================================ shortcuts
    public ShortcutBinding AddShortcut(UiKey key, UiModifiers modifiers, Action handler, Func<bool> when = null, Widget scope = null)
    {
        var s = new ShortcutBinding { Key = key, Modifiers = modifiers, Handler = handler, When = when, Scope = scope };
        _shortcuts.Add(s);
        return s;
    }
    public void ClearShortcuts() => _shortcuts.Clear();

    // ================================================================ invalidation / focus / capture
    public void InvalidateLayout() => _layoutDirty = true;

    public void FocusWidget(Widget widget)
    {
        if (widget != null && !widget.IsAttached) return;
        if (widget == Focused) return;
        var old = Focused;
        Focused = widget;
        old?.OnFocusChanged(false);
        widget?.OnFocusChanged(true);
    }

    public void CapturePointer(Widget widget) { Captured = widget; }
    public void ReleasePointer(Widget widget) { if (Captured == widget) Captured = null; }

    public void FocusFirstIn(Widget root)
    {
        var all = new List<Widget>(); CollectFocusables(root, all);
        if (all.Count > 0) FocusWidget(all[0]);
    }

    private static void CollectFocusables(Widget w, List<Widget> list)
    {
        if (w == null || !w.IsVisible) return;
        if (w.Focusable && w.IsEffectivelyEnabled) list.Add(w);
        foreach (var c in w.Children) CollectFocusables(c, list);
    }

    private void MoveFocus(int direction)
    {
        var scope = Overlay.TopBlocking?.Content ?? (Widget)Root;
        var list = new List<Widget>();
        CollectFocusables(scope, list);
        if (list.Count == 0) return;
        int idx = Focused != null ? list.IndexOf(Focused) : -1;
        int next = idx < 0 ? (direction > 0 ? 0 : list.Count - 1) : (idx + direction + list.Count) % list.Count;
        FocusWidget(list[next]);
    }

    // ================================================================ drag & drop
    public void BeginDrag(object payload, Widget source = null, Action<UiPainter, Vector2> ghost = null)
    {
        _dragPayload = payload; _dragGhost = ghost; _dragPosition = PointerPosition; _dragTarget = null; _dropHint = "";
    }

    public void CancelDrag()
    {
        if (_dragPayload == null) return;
        _dragTarget?.DragLeave(_dragPayload);
        _dragPayload = null; _dragTarget = null; _dragGhost = null; _dropHint = "";
    }

    // ================================================================ automation
    public void PublishRegion(string name, UiRect rect) { if (!string.IsNullOrEmpty(name)) _frameRegions[name] = rect; }

    public FoundElement Find(string name)
    {
        if (string.IsNullOrEmpty(name)) return new FoundElement();
        for (int i = Overlay.Entries.Count - 1; i >= 0; i--)
        {
            var w = FindInTree(Overlay.Entries[i].Content, name);
            if (w != null) return new FoundElement { Found = true, Bounds = w.Bounds, Widget = w };
        }
        var rw = FindInTree(Root, name);
        if (rw != null) return new FoundElement { Found = true, Bounds = rw.Bounds, Widget = rw };
        if (_regions.TryGetValue(name, out var rect)) return new FoundElement { Found = true, Bounds = rect };
        return new FoundElement();
    }

    public bool TryGetRect(string name, out UiRect rect)
    {
        var f = Find(name);
        rect = f.Bounds;
        return f.Found;
    }

    private static Widget FindInTree(Widget w, string name)
    {
        if (w == null || !w.IsVisible) return null;
        if (w.Name == name) return w;
        for (int i = w.Children.Count - 1; i >= 0; i--)
        {
            var r = FindInTree(w.Children[i], name);
            if (r != null) return r;
        }
        return null;
    }

    // ================================================================ frame
    public void RunFrame(float dt)
    {
        dt = Math.Clamp(dt, 0f, 0.25f);
        LastDelta = dt;
        _frameRegions.Clear();
        LeftPressed = LeftReleased = RightPressed = RightReleased = MiddlePressed = MiddleReleased = DoubleClick = false;
        WheelDelta = 0; _keysPressed.Clear();

        ProcessInputQueue();

        // 1) pull bindings (value changes mark layout dirty)
        Root.PullBindings();
        for (int i = 0; i < Overlay.Entries.Count; i++) Overlay.Entries[i].Content?.PullBindings();

        // 2) tick animations / timers
        Root.Tick(dt);
        for (int i = 0; i < Overlay.Entries.Count; i++) Overlay.Entries[i].Content?.Tick(dt);

        // 3) layout + paint
        Overlay.RemoveDetachedAnchored();
        LayoutAll();
        UpdateHover();
        UpdateTooltip(dt);
        PaintAll();

        // 4) publish frame results (edges stay observable until the next frame starts)
        _regions.Clear();
        foreach (var kv in _frameRegions) _regions[kv.Key] = kv.Value;
        Time += dt; FrameIndex++;
    }

    // ================================================================ input processing
    private void ProcessInputQueue()
    {
        if (_queue.Count == 0) return;
        var batch = _queue.ToArray();
        _queue.Clear();
        foreach (var ev in batch)
        {
            switch (ev.Kind)
            {
                case EvKind.Move: HandleMove(ev.X, ev.Y); break;
                case EvKind.Button: HandleButton(ev.Button, ev.Down); break;
                case EvKind.Wheel: HandleWheel(ev.Dx, ev.Dy); break;
                case EvKind.Key: HandleKey(ev.Key, ev.Down); break;
                case EvKind.Text: HandleText(ev.Text); break;
            }
        }
    }

    private void UpdateHover()
    {
        var target = HitTestAt(PointerPosition);
        if (target != Hovered)
        {
            var old = Hovered;
            Hovered = target;
            old?.OnPointerLeave();
            target?.OnPointerEnter();
            _hoverDuration = 0f; TooltipText = "";
        }
        Cursor = target != null ? target.Cursor : UiCursor.Arrow;
    }

    private Widget HitTestAt(Vector2 p)
    {
        if (Captured != null && Captured.IsAttached) return Captured;
        for (int i = Overlay.Entries.Count - 1; i >= 0; i--)
        {
            var e = Overlay.Entries[i];
            if (e.Options.Kind == OverlayKind.Passive) continue;
            if (e.Content != null && e.Content.Bounds.Contains(p))
            {
                var hit = HitTestIn(e.Content, p);
                return hit ?? (e.Options.Kind == OverlayKind.Window ? null : e.Content);
            }
            if (e.Options.Kind == OverlayKind.Dismissable || e.Options.Kind == OverlayKind.Modal) return null;
        }
        return HitTestIn(Root, p);
    }

    private Widget HitTestIn(Widget tree, Vector2 p)
    {
        if (tree == null || !tree.IsVisible) return null;
        return tree.HitTest(p, new UiRect(0, 0, Width, Height), out var hit) ? hit : null;
    }

    private void HandleMove(float x, float y)
    {
        var old = PointerPosition;
        PointerPosition = new Vector2(x, y);
        PointerDelta = PointerPosition - old;
        if (_dragPayload != null)
        {
            _dragPosition = PointerPosition;
            UpdateDragTarget();
            Hovered = null;
            return;
        }
        UpdateHover();
        if (Captured != null && Captured.IsAttached)
        {
            var e = new PointerEvent { Button = _pressButton, Position = PointerPosition, PressPosition = _pressPosition, Delta = PointerDelta, Modifiers = Modifiers };
            DispatchBubble(Captured, w => w.OnPointerMove(e));
        }
        else if (Hovered != null)
        {
            var e = new PointerEvent { Position = PointerPosition, Delta = PointerDelta, Modifiers = Modifiers };
            DispatchBubble(Hovered, w => w.OnPointerMove(e));
        }
    }

    private void UpdateDragTarget()
    {
        IDropTarget found = null;
        var hit = HitTestAt(_dragPosition);
        for (var w = hit; w != null; w = w.Parent)
        {
            if (w is IDropTarget t && t.CanDrop(_dragPayload)) { found = t; break; }
            // free panels own drop logic through a delegate host
        }
        if (!ReferenceEquals(found, _dragTarget))
        {
            _dragTarget?.DragLeave(_dragPayload);
            _dragTarget = found;
            _dropHint = "";
            if (_dragTarget != null) _dragTarget.DragOver(_dragPayload, _dragPosition, out _dropHint);
        }
        else if (_dragTarget != null) _dragTarget.DragOver(_dragPayload, _dragPosition, out _dropHint);
    }

    private Widget ResolvePressTarget(Vector2 p, out bool consumed)
    {
        consumed = false;
        if (Captured != null && Captured.IsAttached) return Captured;
        for (int i = Overlay.Entries.Count - 1; i >= 0; i--)
        {
            var e = Overlay.Entries[i];
            if (e.Options.Kind == OverlayKind.Passive) continue;
            if (e.Content != null && e.Content.Bounds.Contains(p))
                return HitTestIn(e.Content, p) ?? e.Content;
            if (e.Options.Kind == OverlayKind.Dismissable)
            {
                // Outside press dismisses a dropdown/menu and falls through to the editor underneath (clicking a field twice
                // quickly still reaches the field; clicking a menu bar title switches menus).
                if (e.Options.CloseOnOutsidePress) { Overlay.CloseOverlay(e); i = Overlay.Entries.Count; continue; }
                return null;
            }
            if (e.Options.Kind == OverlayKind.Modal)
            {
                if (e.Options.CloseOnOutsidePress) Overlay.CloseOverlay(e);
                consumed = true;
                return null;
            }
        }
        return HitTestIn(Root, p);
    }

    private void HandleButton(UiMouseButton button, bool down)
    {
        if (down)
        {
            if (button == UiMouseButton.Left) { LeftPressed = true; LeftDown = true; }
            else if (button == UiMouseButton.Right) { RightPressed = true; RightDown = true; }
            else { MiddlePressed = true; MiddleDown = true; }

            if (_dragPayload != null)
            {
                if (button == UiMouseButton.Left)
                {
                    var payload = _dragPayload; var dropTarget = _dragTarget;
                    CancelDrag();
                    if (dropTarget != null) dropTarget.Drop(payload, PointerPosition);
                }
                else CancelDrag();
                return;
            }

            var target = ResolvePressTarget(PointerPosition, out bool consumed);
            if (consumed) { _pressTarget = null; return; }

            if (button == UiMouseButton.Left)
            {
                var focusCandidate = FindFocusable(target);
                if (focusCandidate != null) { if (Focused != focusCandidate) FocusWidget(focusCandidate); }
                else if (target == null || !BelongsToOverlay(target)) FocusWidget(null);

                bool sameClickTarget = target != null && ReferenceEquals(target, _lastClickTarget) && (Time - _lastClickTime) <= DoubleClickTime && Vector2.Distance(PointerPosition, _lastClickPosition) <= 6f;
                if (sameClickTarget) _clickCount++;
                else _clickCount = 1;
                _lastClickTarget = target; _lastClickTime = Time; _lastClickPosition = PointerPosition;
            }

            _pressTarget = target; _pressButton = button; _pressPosition = PointerPosition; _pressClickCount = _clickCount;
            if (target == null) return;

            var e = new PointerEvent { Button = button, Position = PointerPosition, PressPosition = PointerPosition, Modifiers = Modifiers, ClickCount = button == UiMouseButton.Left ? _clickCount : 1 };
            if (!target.IsEffectivelyEnabled) return;

            if (button == UiMouseButton.Right)
            {
                DispatchBubble(target, w => w.OnPointerPressed(e));
                if (!e.Handled)
                {
                    var re = new PointerEvent { Button = button, Position = PointerPosition, PressPosition = PointerPosition, Modifiers = Modifiers };
                    DispatchBubble(target, w => w.OnRightClick(re));
                }
            }
            else DispatchBubble(target, w => w.OnPointerPressed(e));
        }
        else
        {
            if (button == UiMouseButton.Left) { LeftReleased = true; LeftDown = false; }
            else if (button == UiMouseButton.Right) { RightReleased = true; RightDown = false; }
            else { MiddleReleased = true; MiddleDown = false; }

            if (_dragPayload != null) return;
            var target = _pressTarget;
            var pressButton = _pressButton;
            if (target != null && target.IsAttached)
            {
                var e = new PointerEvent { Button = button, Position = PointerPosition, PressPosition = _pressPosition, Delta = PointerPosition - _pressPosition, Modifiers = Modifiers, ClickCount = _pressClickCount };
                DispatchBubble(target, w => w.OnPointerReleased(e));

                if (button == UiMouseButton.Left && pressButton == UiMouseButton.Left && _pressClickCount >= 1 && target.IsEffectivelyEnabled)
                {
                    bool inside = Captured == null ? target.Bounds.Contains(PointerPosition) : Captured == target && target.Bounds.Contains(PointerPosition);
                    if (inside)
                    {
                        var ce = new PointerEvent { Button = UiMouseButton.Left, Position = PointerPosition, PressPosition = _pressPosition, Delta = PointerPosition - _pressPosition, Modifiers = Modifiers, ClickCount = _pressClickCount };
                        DispatchBubble(target, w => w.OnClick(ce));
                        if (_pressClickCount == 2)
                        {
                            DoubleClick = true;
                            var de = new PointerEvent { Button = UiMouseButton.Left, Position = PointerPosition, PressPosition = _pressPosition, Modifiers = Modifiers, ClickCount = _pressClickCount };
                            DispatchBubble(target, w => w.OnDoubleClick(de));
                            _clickCount = 0; _lastClickTarget = null;
                        }
                    }
                }
            }
            if (Captured != null && button == _pressButton) Captured = null;
            _pressTarget = null; _pressButton = button;
            UpdateHover();
        }
    }

    private void HandleWheel(float dx, float dy)
    {
        WheelDelta += dy;
        var e = new WheelEvent { Position = PointerPosition, DeltaX = dx, DeltaY = dy, Modifiers = Modifiers };
        Widget target = null;
        if (Captured != null) target = Captured;
        else
        {
            for (int i = Overlay.Entries.Count - 1; i >= 0 && target == null; i--)
            {
                var en = Overlay.Entries[i];
                if (en.Options.Kind == OverlayKind.Passive) continue;
                if (en.Content != null && en.Content.Bounds.Contains(PointerPosition))
                {
                    target = HitTestIn(en.Content, PointerPosition) ?? en.Content;
                    break;
                }
                if (en.Options.Kind == OverlayKind.Dismissable || en.Options.Kind == OverlayKind.Modal) return; // blocked by overlay
            }
            target ??= HitTestIn(Root, PointerPosition);
        }
        if (target != null) DispatchBubble(target, w => w.OnPointerWheel(e));
    }

    private void HandleKey(UiKey key, bool down)
    {
        bool modifierKey = key is UiKey.LeftShift or UiKey.RightShift or UiKey.LeftControl or UiKey.RightControl or UiKey.LeftAlt or UiKey.RightAlt;
        if (down)
        {
            _keysDown.Add(key);
            if (!_keysPressed.Contains(key)) _keysPressed.Add(key);
            LastKey = key;
            if (modifierKey) RecomputeModifiers();
            if (_dragPayload != null && key == UiKey.Escape) { CancelDrag(); return; }

            var top = Overlay.TopBlocking ?? Overlay.Top;
            if (key == UiKey.Escape && top != null && top.Options.CloseOnEscape) { Overlay.CloseOverlay(top); return; }

            var e = new KeyEvent { Key = key, Modifiers = Modifiers };
            for (var w = Focused; w != null && !e.Handled; w = w.Parent) w.OnKeyDown(e);
            if (e.Handled) return;

            for (int i = 0; i < _shortcuts.Count; i++)
            {
                var s = _shortcuts[i];
                if (s.Key != key) continue;
                if ((Modifiers & (UiModifiers.Shift | UiModifiers.Ctrl | UiModifiers.Alt)) != s.Modifiers) continue;
                if (s.Scope != null && !IsAncestorOrSelf(s.Scope, Focused)) continue;
                if (s.When != null && !s.When()) continue;
                s.Handler?.Invoke();
                return;
            }

            if (key == UiKey.Tab && (Modifiers & (UiModifiers.Ctrl | UiModifiers.Alt)) == 0) MoveFocus((Modifiers & UiModifiers.Shift) != 0 ? -1 : 1);
        }
        else
        {
            _keysDown.Remove(key);
            if (modifierKey) RecomputeModifiers();
            var e = new KeyEvent { Key = key, Modifiers = Modifiers };
            for (var w = Focused; w != null && !e.Handled; w = w.Parent) w.OnKeyUp(e);
        }
    }

    private void RecomputeModifiers()
    {
        var m = UiModifiers.None;
        if (_keysDown.Contains(UiKey.LeftShift) || _keysDown.Contains(UiKey.RightShift)) m |= UiModifiers.Shift;
        if (_keysDown.Contains(UiKey.LeftControl) || _keysDown.Contains(UiKey.RightControl)) m |= UiModifiers.Ctrl;
        if (_keysDown.Contains(UiKey.LeftAlt) || _keysDown.Contains(UiKey.RightAlt)) m |= UiModifiers.Alt;
        Modifiers = m;
    }

    private void HandleText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var e = new TextInputEvent { Text = text };
        for (var w = Focused; w != null && !e.Handled; w = w.Parent) w.OnTextInput(e);
    }

    private static Widget FindFocusable(Widget target)
    {
        for (var w = target; w != null; w = w.Parent) if (w.Focusable && w.IsEffectivelyEnabled) return w;
        return null;
    }

    private static bool BelongsToOverlay(Widget w)
    {
        if (w == null) return false;
        var top = w; while (top.Parent != null) top = top.Parent;
        return top.Runtime != null && top is not RootWidget;
    }

    private static bool IsAncestorOrSelf(Widget ancestor, Widget widget)
    {
        for (var w = widget; w != null; w = w.Parent) if (w == ancestor) return true;
        return false;
    }

    private static void DispatchBubble(Widget target, Action<Widget> action)
    {
        for (var w = target; w != null; w = w.Parent) action(w);
    }

    // called by OverlayService after removing an entry
    internal void OnOverlayClosed(OverlayHandle handle)
    {
        var f = Focused;
        bool focusInside = f != null && (f == handle.Content || IsAncestorOrSelf(handle.Content, f));
        if (focusInside || f == null)
        {
            var prev = handle.PreviousFocus;
            if (prev != null && prev.IsAttached) FocusWidget(prev);
            else if (focusInside) FocusWidget(null);
        }
    }

    // ================================================================ tooltip
    private void UpdateTooltip(float dt)
    {
        bool allow = Hovered != null && Captured == null && !LeftDown && !RightDown && !MiddleDown && !HasBlockingOverlay;
        if (!allow) { _hoverDuration = 0f; TooltipText = ""; return; }
        string text = null;
        for (var w = Hovered; w != null; w = w.Parent) if (!string.IsNullOrEmpty(w.Tooltip)) { text = w.Tooltip; break; }
        if (string.IsNullOrEmpty(text)) { _hoverDuration = 0f; TooltipText = ""; return; }
        _hoverDuration += dt;
        if (_hoverDuration >= TooltipDelay)
        {
            TooltipText = text;
            TooltipAnchor = new UiRect(PointerPosition.X + 14f, PointerPosition.Y + 20f, 0, 0);
        }
        else TooltipText = "";
    }

    // ================================================================ layout
    private void LayoutAll()
    {
        if (!_layoutDirty) return;
        _layoutDirty = false;

        Root.Width = Length.Px(Width); Root.Height = Length.Px(Height);
        Root.Measure(BoxConstraints.Tight(Width, Height));
        Root.Arrange(new UiRect(0, 0, Width, Height));

        foreach (var e in Overlay.Entries)
        {
            var c = e.Content; if (c == null) continue;
            if (e.Options.ExplicitRect.HasValue)
            {
                var er = e.Options.ExplicitRect.Value;
                float ew = MathF.Max(0f, er.W), eh = MathF.Max(0f, er.H);
                c.Measure(BoxConstraints.Tight(ew, eh));
                var rr = new UiRect(er.X, er.Y, ew, eh);
                e.ComputedBounds = rr;
                c.Arrange(rr);
                continue;
            }
            float maxW = MathF.Max(0f, Width - 8f), maxH = MathF.Max(0f, Height - 8f);
            if (e.Options.MaxHeight > 0f) maxH = MathF.Min(maxH, e.Options.MaxHeight);
            c.Measure(BoxConstraints.Loose(maxW, maxH));
            float w = MathF.Min(c.DesiredSize.X, maxW), h = MathF.Min(c.DesiredSize.Y, maxH);
            UiRect anchor = AnchorRectOf(e);
            if (e.Options.MatchAnchorWidth && anchor.W > 0f)
            {
                w = MathF.Max(w, MathF.Min(anchor.W, maxW));
                c.Measure(BoxConstraints.Tight(w, h));
                w = MathF.Min(MathF.Max(w, c.DesiredSize.X), maxW); h = MathF.Min(c.DesiredSize.Y, maxH);
            }
            float x, y;
            if (e.Options.Centered)
            {
                x = MathF.Round((Width - w) * 0.5f); y = MathF.Round((Height - h) * 0.5f);
            }
            else
            {
                x = anchor.X; y = anchor.Bottom + e.Options.Gap;
                if (e.Options.Flip && y + h > Height - 4f && anchor.Y - e.Options.Gap - h >= 4f) y = anchor.Y - e.Options.Gap - h;
                if (e.Options.ClampToViewport)
                {
                    x = Math.Clamp(x, 4f, MathF.Max(4f, Width - w - 4f));
                    y = Math.Clamp(y, 4f, MathF.Max(4f, Height - h - 4f));
                }
            }
            var r = new UiRect(x, y, w, h);
            e.ComputedBounds = r;
            c.Arrange(r);
        }
    }

    private static UiRect AnchorRectOf(OverlayHandle e)
    {
        if (e.Options.AnchorRect.HasValue) return e.Options.AnchorRect.Value;
        if (e.Options.Anchor != null) return e.Options.Anchor.Bounds;
        return UiRect.Empty;
    }

    // ================================================================ paint
    private void PaintAll()
    {
        var surface = new UiSurface((int)MathF.Round(Width), (int)MathF.Round(Height), Math.Max(1, (int)MathF.Round(Width * PixelRatio)), Math.Max(1, (int)MathF.Round(Height * PixelRatio)));
        FrameBuffer.Begin(surface);
        Painter.Begin(FrameBuffer, Fonts, Icons);

        Root.PaintTree(Painter);

        foreach (var e in Overlay.Entries)
        {
            if (e.Options.Dim > 0f) Painter.FillRect(new UiRect(0, 0, Width, Height), new UiColor(0, 0, 0, e.Options.Dim));
            e.Content?.PaintTree(Painter);
        }

        if (_dragPayload != null)
        {
            Painter.PushOpacity(0.85f);
            _dragGhost?.Invoke(Painter, _dragPosition);
            Painter.PopOpacity();
        }

        if (!string.IsNullOrEmpty(TooltipText)) PaintTooltip();
    }

    private void PaintTooltip()
    {
        var t = Theme;
        float fs = MathF.Max(11f, t.SmallFontSize);
        string text = TooltipText;
        string[] lines = text.Split('\n');
        float maxW = 0f; foreach (var l in lines) maxW = MathF.Max(maxW, Painter.TextWidth(l, fs));
        float lineH = Painter.LineHeight(fs);
        float w = maxW + 18f, h = lines.Length * lineH + 10f;
        float x = Math.Clamp(TooltipAnchor.X, 4f, MathF.Max(4f, Width - w - 4f));
        float y = Math.Clamp(TooltipAnchor.Y, 4f, MathF.Max(4f, Height - h - 4f));
        var r = new UiRect(x, y, w, h);
        Painter.Shadow(new UiRect(x, y + 2f, w, h), 5f, 10f, 0.5f);
        Painter.FillRect(r, t.TooltipBg, 5f);
        Painter.StrokeRect(r, t.BorderStrong, 1f, 5f);
        float ty = y + 5f;
        foreach (var l in lines) { Painter.Text(l, x + 9f, ty, t.Text, fs); ty += lineH; }
        PublishRegion("tooltip", r);
    }
}

/// <summary>Root surface widget: lays out every direct child to fill the whole viewport (children size themselves via Width/Height).</summary>
internal sealed class RootWidget : Panel
{
    protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);

    protected override void ArrangeCore(UiRect rect)
    {
        foreach (var ch in Children)
        {
            if (!ch.IsVisible) continue;
            ch.Measure(BoxConstraints.Tight(rect.W, rect.H));
            ch.Arrange(rect);
        }
    }
}
