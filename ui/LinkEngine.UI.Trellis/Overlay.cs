using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

public enum OverlayKind
{
    /// <summary>Light-dismiss layer: outside presses close it and fall through to the layer below (menus, dropdowns, context menus).</summary>
    Dismissable,
    /// <summary>Modal layer: blocks the base tree and captures the focus scope; optional scrim dims the window.</summary>
    Modal,
    /// <summary>Non-interactive decoration drawn above everything (drag ghosts, notices).</summary>
    Passive,
    /// <summary>Floating window: painted above the base tree but does not block pointers outside its own bounds.</summary>
    Window
}

public sealed class OverlayOptions
{
    public OverlayKind Kind = OverlayKind.Dismissable;
    public Widget Anchor;
    public UiRect? AnchorRect;
    public bool AtPointer;
    public float Gap = 4f;
    public bool Flip = true;
    public bool ClampToViewport = true;
    public bool MatchAnchorWidth;
    public bool Centered;
    public float MaxHeight;
    public float Dim;
    public bool CloseOnOutsidePress = true;
    public bool CloseOnEscape = true;
    public bool CloseOnAnchorDetached = true;
    public bool AutoFocus;
    /// <summary>When set, the overlay content is laid out at this exact window rectangle (floating windows, guides).</summary>
    public UiRect? ExplicitRect;
    public Action Closed;
}

public sealed class OverlayHandle
{
    private readonly OverlayService _owner;
    internal OverlayHandle(OverlayService owner, Widget content, OverlayOptions options, Widget previousFocus)
    {
        _owner = owner; Content = content; Options = options; PreviousFocus = previousFocus;
    }

    public Widget Content { get; internal set; }
    public OverlayOptions Options { get; }
    public bool IsOpen { get; internal set; } = true;
    internal Widget PreviousFocus { get; }
    internal UiRect ComputedBounds;
    public void Close() => _owner.CloseOverlay(this);
}

/// <summary>
/// First-class overlay/layer service: menus, dropdowns, context menus, dialogs, floating windows and passive
/// decorations all live here. Handles anchoring, flipping/clamping, light dismissal, modal scrims, focus capture and
/// Esc handling uniformly; the base widget tree never has to declare or delay backdrops.
/// </summary>
public sealed class OverlayService
{
    private readonly UiRuntime _ui;
    private readonly List<OverlayHandle> _entries = new();

    internal OverlayService(UiRuntime ui) { _ui = ui; }

    public IReadOnlyList<OverlayHandle> Entries => _entries;
    public int Count => _entries.Count;

    public bool HasBlocking
    {
        get { for (int i = 0; i < _entries.Count; i++) { var k = _entries[i].Options.Kind; if (k == OverlayKind.Dismissable || k == OverlayKind.Modal) return true; } return false; }
    }

    public bool HasModal
    {
        get { for (int i = 0; i < _entries.Count; i++) if (_entries[i].Options.Kind == OverlayKind.Modal) return true; return false; }
    }

    public OverlayHandle TopBlocking
    {
        get { for (int i = _entries.Count - 1; i >= 0; i--) { var k = _entries[i].Options.Kind; if (k == OverlayKind.Dismissable || k == OverlayKind.Modal) return _entries[i]; } return null; }
    }

    public OverlayHandle Top => _entries.Count > 0 ? _entries[^1] : null;

    public OverlayHandle HandleFor(Widget content)
    {
        for (int i = _entries.Count - 1; i >= 0; i--) if (ReferenceEquals(_entries[i].Content, content)) return _entries[i];
        return null;
    }

    public OverlayHandle Show(Widget content, OverlayOptions options = null)
    {
        if (content == null) return null;
        options ??= new OverlayOptions();
        if (options.AtPointer && !options.AnchorRect.HasValue)
            options.AnchorRect = new UiRect(_ui.PointerPosition.X, _ui.PointerPosition.Y, 0, 0);
        if (options.Kind != OverlayKind.Passive && options.Kind != OverlayKind.Window && !options.Centered && !options.AnchorRect.HasValue && options.Anchor == null)
            options.Centered = true;
        var handle = new OverlayHandle(this, content, options, _ui.Focused);
        content.Parent?.Remove(content);
        content.SetRuntime(_ui);
        _entries.Add(handle);
        _ui.InvalidateLayout();
        if (options.AutoFocus) _ui.FocusFirstIn(content);
        return handle;
    }

    internal bool CloseOverlay(OverlayHandle handle)
    {
        if (handle == null || !_entries.Remove(handle)) return false;
        handle.IsOpen = false;
        var content = handle.Content;
        if (content != null) content.SetRuntime(null);
        _ui.OnOverlayClosed(handle);
        try { handle.Options.Closed?.Invoke(); } catch { }
        _ui.InvalidateLayout();
        return true;
    }

    public void CloseTop()
    {
        if (_entries.Count > 0) CloseOverlay(_entries[^1]);
    }

    public void CloseAll()
    {
        for (int i = _entries.Count - 1; i >= 0; i--) CloseOverlay(_entries[i]);
    }

    public void CloseAllOfKind(OverlayKind kind)
    {
        for (int i = _entries.Count - 1; i >= 0; i--) if (_entries[i].Options.Kind == kind) CloseOverlay(_entries[i]);
    }

    /// <summary>Closes every entry whose content is <paramref name="content"/> or contains it.</summary>
    public void CloseFor(Widget content)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var c = _entries[i].Content;
            if (c == content || IsInside(content, c)) CloseOverlay(_entries[i]);
        }
    }

    private static bool IsInside(Widget needle, Widget root)
    {
        for (var w = needle; w != null; w = w.Parent) if (w == root) return true;
        return false;
    }

    internal void RemoveDetachedAnchored()
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var e = _entries[i];
            if (e.Options.CloseOnAnchorDetached && e.Options.Anchor != null && !e.Options.Anchor.IsAttached) CloseOverlay(e);
        }
    }
}
