using System.Diagnostics;
using System.Numerics;
using System.Text;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

/// <summary>Result of a named or id-based element lookup: the element's identity and its rectangle from the published frame.</summary>
public readonly struct PaperElement
{
    public readonly int Id;
    public readonly string Name;
    public readonly UiRect Bounds;
    public readonly bool Found;

    internal PaperElement(int id, string name, UiRect bounds) { Id = id; Name = name; Bounds = bounds; Found = true; }
    public Vector2 Center => Bounds.Center;
    public bool Contains(Vector2 point) => Bounds.Contains(point);
}

/// <summary>
/// Paper-style immediate-mode UI runtime. Each frame the caller declares a tree of elements with fluent builders; at
/// <see cref="EndFrame"/> the runtime updates persistent per-id styles/transitions, lays the tree out with
/// <see cref="UiLayoutTree"/>, routes the framework's own input device (hover / press / click / drag / wheel / keys /
/// text), then emits every element into <see cref="DrawList"/> as pure data for the backend.
/// The host feeds raw events through <see cref="SetResolution"/>, <see cref="SetPointerPosition"/>,
/// <see cref="SetPointerButton"/>, <see cref="SetPointerWheel"/>, <see cref="SetKey"/>, <see cref="AddInputCharacter"/>
/// and <see cref="SetModifiers"/>; the framework owns edge latching and per-frame cleanup.
/// </summary>
public sealed partial class PaperUi
{
    public const int RootId = 1;
    public const int LayerBase = 0, LayerOverlay = 100, LayerTopmost = 200;

    // ================================================================ services
    /// <summary>Frame display list; reset at <see cref="BeginFrame"/> and consumed by an <see cref="IUiRenderer"/>.</summary>
    public UiDrawList DrawList { get; } = new();
    public IUiFontProvider Fonts { get; }
    public PaperTheme Theme { get; set; }
    /// <summary>Icon registry cloned on construction; add custom icons with <see cref="RegisterIcon"/>.</summary>
    public UiIconRegistry Icons { get; }
    public float DeltaTime { get; private set; }
    public float Time { get; private set; }
    public int FrameIndex { get; private set; }
    public UiSurfaceInfo Surface => _surface;
    public float Width => _surface.LogicalWidth;
    public float Height => _surface.LogicalHeight;
    public float DpiScale => _surface.PixelRatio;
    public float MillisecondsSpent { get; private set; }
    public int ElementCount { get; private set; }
    /// <summary>True while a text-editing widget (text field / numeric field) was built this frame.</summary>
    public bool IsEditing { get; private set; }
    /// <summary>True for the rest of the frame once a <see cref="Backdrop"/> shield was declared (a menu / dialog / dropdown overlay is open).</summary>
    public bool HasBackdrop { get; private set; }
    /// <summary>True when this frame actually declared an overlay <see cref="Backdrop"/> (excludes the carried-over seed).</summary>
    public bool BackdropDeclared { get; private set; }
    /// <summary>Clipboard access for text widgets; the host wires this to the OS/input clipboard.</summary>
    public Func<string> GetClipboard { get; set; } = () => "";
    public Action<string> SetClipboard { get; set; } = _ => { };

    // ================================================================ frame data
    private UiSurfaceInfo _surface = new(800, 600, 800, 600);
    private readonly List<UiElementData> _elements = new(256);
    private readonly Dictionary<int, int> _indexById = new();
    private readonly List<int> _stack = new();
    private readonly List<int> _idScope = new();
    private int _scopeHash;
    private readonly HashSet<int> _createdIds = new();
    private readonly List<int> _paintOrder = new();
    private readonly Dictionary<string, PaperElement> _named = new(StringComparer.Ordinal);

    // persistent (per element id) tables, pruned when an id is not recreated
    private readonly Dictionary<int, UiElementStyle> _styles = new();
    private readonly Dictionary<int, UiElementPersist> _persist = new();
    private readonly Dictionary<string, object> _rootStorage = new();
    private readonly Dictionary<(int id, string key, int line), AnimSlot> _anims = new();
    private readonly HashSet<(int id, string key, int line)> _animsTouched = new();

    // interaction state survives between frames; builder state queries read the previous frame's result
    private readonly HashSet<int> _hoverPath = new();
    private int _hoveredId;
    private int _activeId, _draggingId;
    private Vector2 _pressPos;
    private bool _pressWasDouble;
    private int _focusedId;
    private readonly HashSet<int> _focusWithinIds = new();

    // tooltip
    private string _tooltipText; private Vector2 _tooltipPos;
    public string TooltipText => _tooltipText ?? "";
    private readonly Dictionary<(string text, float size, bool bold, bool mono, int wrapW), (float W, float H)> _textSizeCache = new();

    private struct AnimSlot
    {
        public float A, B, C, D, Target, Progress, Velocity; public bool Initialized, Forward;
    }

    // ================================================================ input device (owned by the framework)
    private float _ptrX, _ptrY, _prevPtrX, _prevPtrY;
    private bool _leftHeld, _rightHeld, _middleHeld;
    private int _pendingLeftPress, _pendingLeftRelease, _pendingRightPress, _pendingRightRelease, _pendingMiddlePress;
    private bool _leftPressed, _leftReleased, _rightPressed, _rightReleased, _middlePressed;
    private bool _pendingDoubleClick, _doubleClick;
    private Vector2 _wheel;
    private readonly HashSet<UiKey> _keysDown = new();
    private readonly HashSet<UiKey> _keysPressed = new();
    private readonly StringBuilder _textQueue = new();
    private double _lastClickTime = -10.0; private float _lastClickX, _lastClickY;

    public Vector2 PointerPosition => new(_ptrX, _ptrY);
    public Vector2 PointerDelta => new(_ptrX - _prevPtrX, _ptrY - _prevPtrY);
    public bool LeftDown => _leftHeld;
    public bool RightDown => _rightHeld;
    public bool MiddleDown => _middleHeld;
    public bool LeftPressed => _leftPressed;
    public bool LeftReleased => _leftReleased;
    public bool RightPressed => _rightPressed;
    public bool MiddlePressed => _middlePressed;
    public bool DoubleClick => _doubleClick;
    public Vector2 Wheel => _wheel;
    public bool ShiftDown { get; private set; }
    public bool CtrlDown { get; private set; }
    public bool AltDown { get; private set; }
    public IReadOnlyCollection<UiKey> PressedKeys => _keysPressed;

    // ================================================================ construction
    public PaperUi(IUiFontProvider fonts, PaperTheme theme = null, UiIconRegistry icons = null)
    {
        Fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
        Theme = theme ?? PaperTheme.Dark();
        Icons = (icons ?? new UiIconRegistry()).Clone();
    }

    public UiIconRegistry RegisterIcon(string name, Action<UiIconBuilder> build) { Icons.Register(name, build); return Icons; }

    // ================================================================ host-facing device API
    /// <summary>Sets the logical viewport size and display scale; the next <see cref="BeginFrame"/> prepares the draw list for it.</summary>
    public void SetResolution(float width, float height, float dpiScale = 1f)
    {
        float w = MathF.Max(1f, width), h = MathF.Max(1f, height), scale = dpiScale > 0f ? dpiScale : 1f;
        _surface = new UiSurfaceInfo(Math.Max(1, (int)MathF.Round(w)), Math.Max(1, (int)MathF.Round(h)), Math.Max(1, (int)MathF.Round(w * scale)), Math.Max(1, (int)MathF.Round(h * scale)));
    }

    public void SetClipboardHandler(Func<string> get, Action<string> set)
    {
        GetClipboard = get ?? (() => "");
        SetClipboard = set ?? (_ => { });
    }

    public void SetPointerPosition(float x, float y) { _ptrX = x; _ptrY = y; }

    /// <summary>Reports a pointer button press/release; edges and double-clicks are latched until the next <see cref="BeginFrame"/>.</summary>
    public void SetPointerButton(UiMouseButton button, bool down)
    {
        if (button == UiMouseButton.Left)
        {
            if (down)
            {
                double now = Time;
                if (now - _lastClickTime < 0.35 && MathF.Abs(_ptrX - _lastClickX) < 5f && MathF.Abs(_ptrY - _lastClickY) < 5f) _pendingDoubleClick = true;
                _lastClickTime = now; _lastClickX = _ptrX; _lastClickY = _ptrY;
                _leftHeld = true; _pendingLeftPress++;
            }
            else { _leftHeld = false; _pendingLeftRelease++; }
        }
        else if (button == UiMouseButton.Right)
        {
            if (down) { _rightHeld = true; _pendingRightPress++; } else { _rightHeld = false; _pendingRightRelease++; }
        }
        else
        {
            if (down) { _middleHeld = true; _pendingMiddlePress++; } else _middleHeld = false;
        }
    }

    /// <summary>Accumulates wheel motion until the next frame (positive Y scrolls up / away from the user).</summary>
    public void SetPointerWheel(float deltaY, float deltaX = 0f) { _wheel += new Vector2(deltaX, deltaY); }

    /// <summary>Reports a key press/release. Presses are latched as frame edges (repeated calls model key repeat).</summary>
    public void SetKey(UiKey key, bool down)
    {
        if (down) { _keysDown.Add(key); _keysPressed.Add(key); }
        else _keysDown.Remove(key);
    }

    public bool IsKeyDown(UiKey key) => _keysDown.Contains(key);
    public bool IsKeyPressed(UiKey key) => _keysPressed.Contains(key);

    public void SetModifiers(bool shift, bool ctrl, bool alt) { ShiftDown = shift; CtrlDown = ctrl; AltDown = alt; }

    /// <summary>Queues one typed character (text input for the focused element).</summary>
    public void PushInputText(char character) { _textQueue.Append(character); }

    /// <summary>Queues typed text for the focused element (control characters are ignored by single-line widgets).</summary>
    public void AddInputCharacter(string text) { if (!string.IsNullOrEmpty(text)) _textQueue.Append(text); }

    private string TakeInputText()
    {
        if (_textQueue.Length == 0) return "";
        string s = _textQueue.ToString(); _textQueue.Clear();
        return s;
    }

    /// <summary>
    /// Carries the previous frame's backdrop state into this frame before content is built. Overlays are declared at the
    /// end of the build pass (or closed in the interaction pass), so panels polling raw input early in the build need the
    /// flag to know that a full-frame shield is still present.
    /// </summary>
    public void SeedBackdrop(bool active) { if (active) HasBackdrop = true; }

    /// <summary>Drops all latched input state (focus/hover persistence is reset as well).</summary>
    public void ClearInput()
    {
        _leftHeld = _rightHeld = _middleHeld = false;
        _pendingLeftPress = _pendingLeftRelease = _pendingRightPress = _pendingRightRelease = _pendingMiddlePress = 0;
        _leftPressed = _leftReleased = _rightPressed = _rightReleased = _middlePressed = _doubleClick = false;
        _pendingDoubleClick = false;
        _wheel = Vector2.Zero; _keysDown.Clear(); _keysPressed.Clear(); _textQueue.Clear();
        ShiftDown = CtrlDown = AltDown = false;
        _activeId = _draggingId = _focusedId = _hoveredId = 0; _hoverPath.Clear(); _focusWithinIds.Clear();
    }

    // ================================================================ frame lifecycle
    /// <summary>Starts a frame: promotes latched input edges, resets per-frame elements, hierarchy, id map and draw list.</summary>
    public void BeginFrame(float deltaTime = 1f / 60f)
    {
        FrameIndex++;
        DeltaTime = MathF.Max(0f, deltaTime);
        Time += DeltaTime;
        DrawList.Begin(_surface);
        Fonts.SetPixelRatio(_surface.PixelRatio);

        // promote input edges latched since the last frame
        _leftPressed = _pendingLeftPress > 0; _pendingLeftPress = 0;
        _leftReleased = _pendingLeftRelease > 0; _pendingLeftRelease = 0;
        _rightPressed = _pendingRightPress > 0; _pendingRightPress = 0;
        _rightReleased = _pendingRightRelease > 0; _pendingRightRelease = 0;
        _middlePressed = _pendingMiddlePress > 0; _pendingMiddlePress = 0;
        _doubleClick = _pendingDoubleClick; _pendingDoubleClick = false;

        _elements.Clear(); _indexById.Clear(); _stack.Clear(); _idScope.Clear(); _scopeHash = 0;
        _createdIds.Clear(); _named.Clear(); _paintOrder.Clear(); _textSizeCache.Clear();
        IsEditing = false; HasBackdrop = false; BackdropDeclared = false; _tooltipText = null;
        _animsTouched.Clear();

        var root = new UiElementData { Index = 0, Id = RootId, Parent = -1, StringId = "__root" };
        root.Layout = UiLayoutStyle.Default with { Layout = UiLayoutType.Column, AlignItems = UiAlign.Stretch };
        _elements.Add(root); _indexById[RootId] = 0; _createdIds.Add(RootId);
        _stack.Add(0);

        if (!_styles.ContainsKey(RootId)) _styles[RootId] = new UiElementStyle();
    }

    /// <summary>Finishes the frame: resolves styles, lays out, routes input, emits draw commands and clears one-shot input edges.</summary>
    public void EndFrame()
    {
        long t0 = Stopwatch.GetTimestamp();
        UpdateStyles(DeltaTime);
        BuildLayout();
        ApplyScrollOffsets();
        PublishRectsAndClips();
        HandleInteractions();
        RenderFrame();
        CleanupFrame();

        // end of the framework's input frame: deltas are relative to the pointer position at this point
        _prevPtrX = _ptrX; _prevPtrY = _ptrY;
        _wheel = Vector2.Zero;
        _keysPressed.Clear();
        _textQueue.Clear();
        _leftPressed = _leftReleased = _rightPressed = _rightReleased = _middlePressed = _doubleClick = false;

        MillisecondsSpent = (float)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
        ElementCount = _elements.Count;
    }

    // ================================================================ element creation & scopes
    internal UiElementData Data(int index) => _elements[index];
    internal UiElementData CurrentData => _elements[_stack[^1]];
    internal int CurrentIndex => _stack[^1];
    internal UiElementStyle CurrentStyle(int index) => _styles.TryGetValue(_elements[index].Id, out var s) ? s : null;

    private UiBuilder NewElement(string id, int intId, int line, UiLayoutType layout)
    {
        int parentIdx = _stack[^1];
        int parentId = _elements[parentIdx].Id;
        int key = MakeId(parentId, id, intId, line);
        if (_indexById.ContainsKey(key))
            throw new InvalidOperationException($"PaperUi: duplicate element id '{id}' (intId={intId}, line={line}) under parent {parentId}. Pass a distinct intId when creating repeated elements in a loop.");
        var data = new UiElementData { Index = _elements.Count, Id = key, Parent = parentIdx, StringId = id ?? "", IntId = intId, Line = line };
        data.Layout = UiLayoutStyle.Default with { Layout = layout };
        _elements.Add(data); _indexById[key] = data.Index; _elements[parentIdx].Children.Add(data.Index); _createdIds.Add(key);
        if (!_styles.ContainsKey(key)) _styles[key] = new UiElementStyle();
        return new UiBuilder(this, data.Index);
    }

    private int MakeId(int parentId, string stringId, int intId, int line)
        => HashCode.Combine(parentId, _scopeHash, stringId ?? "", intId, line);

    /// <summary>Generic container (default column layout).</summary>
    public UiBuilder Box(string id, int intId = 0, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => NewElement(id, intId, line, UiLayoutType.Column);
    public UiBuilder Column(string id, int intId = 0, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => NewElement(id, intId, line, UiLayoutType.Column);
    public UiBuilder Row(string id, int intId = 0, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => NewElement(id, intId, line, UiLayoutType.Row);
    public UiBuilder Grid(string id, int intId = 0, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => NewElement(id, intId, line, UiLayoutType.Grid);
    public UiBuilder Overlay(string id, int intId = 0, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => NewElement(id, intId, line, UiLayoutType.Overlay);

    /// <summary>Reparents an element to the root (screen coordinates, painted on its own layer). Overlays use this.</summary>
    internal void MoveElementToRoot(int index)
    {
        var e = _elements[index];
        if (e.Parent == 0 || e.Parent < 0) return;
        _elements[e.Parent].Children.Remove(index);
        e.Parent = 0;
        _elements[0].Children.Add(index);
    }

    internal void PushElement(int index) => _stack.Add(index);
    internal void PopElement(int index)
    {
        if (_stack.Count > 1 && _stack[^1] == index) { _stack.RemoveAt(_stack.Count - 1); return; }
        int pos = _stack.LastIndexOf(index);
        if (pos > 0) _stack.RemoveAt(pos);
    }

    /// <summary>Pushes a scope onto the id stack: every element created inside hashes differently (loops, lists, panels).</summary>
    public IDisposable PushId(string id)
    {
        int h = id != null ? id.GetHashCode() : 0;
        _idScope.Add(h); _scopeHash = HashCode.Combine(_scopeHash, h);
        return new ScopeGuard(this);
    }
    public IDisposable PushId(int id)
    {
        _idScope.Add(id); _scopeHash = HashCode.Combine(_scopeHash, id);
        return new ScopeGuard(this);
    }
    public void PopId()
    {
        if (_idScope.Count == 0) return;
        _idScope.RemoveAt(_idScope.Count - 1);
        _scopeHash = 0;
        foreach (int h in _idScope) _scopeHash = HashCode.Combine(_scopeHash, h);
    }
    private sealed class ScopeGuard : IDisposable
    {
        private PaperUi _ui; private bool _done;
        public ScopeGuard(PaperUi ui) { _ui = ui; }
        public void Dispose() { if (!_done) { _done = true; _ui.PopId(); } }
    }

    // ================================================================ state queries (previous frame's settled state)
    /// <summary>Settled style (post-transition values) of an element built this frame, or null if the id was not built.</summary>
    public UiElementStyle GetElementStyle(int elementId) => _styles.TryGetValue(elementId, out var s) ? s : null;

    public bool IsElementHovered(int id) => _hoverPath.Contains(id);
    public bool IsElementActive(int id) => id != 0 && id == _activeId;
    public bool IsElementDragging(int id) => id != 0 && id == _draggingId;
    public bool IsElementFocused(int id) => id != 0 && id == _focusedId;
    public bool IsElementFocusWithin(int id) => _focusWithinIds.Contains(id);
    public int CurrentElementId => CurrentData.Id;
    public int HoveredElementId => _hoveredId;
    public int ActiveElementId => _activeId;
    public int FocusedElementId => _focusedId;

    // ================================================================ element lookup (published frames)
    /// <summary>Finds an element by its public name (string id, or an explicit <see cref="UiBuilder.Name"/> override).</summary>
    public PaperElement Find(string name) => name != null && _named.TryGetValue(name, out var e) ? e : default;

    /// <summary>Finds an element by its numeric id (builder.ElementId) using the rectangle published this/last frame.</summary>
    public PaperElement Find(int elementId)
        => _persist.TryGetValue(elementId, out var p) && p.HasLastRect ? new PaperElement(elementId, null, p.LastRect) : default;

    // ================================================================ element storage
    public T GetElementStorage<T>(string key, T defaultValue = default) => GetElementStorage(CurrentData.Id, key, defaultValue);
    public void SetElementStorage<T>(string key, T value) => SetElementStorage(CurrentData.Id, key, value);
    public T GetElementStorage<T>(int elementId, string key, T defaultValue = default)
    {
        if (_persist.TryGetValue(elementId, out var p) && p.Storage != null && p.Storage.TryGetValue(key, out object v) && v is T typed) return typed;
        return defaultValue;
    }
    public void SetElementStorage<T>(int elementId, string key, T value)
    {
        if (!_persist.TryGetValue(elementId, out var p)) { p = new UiElementPersist(); _persist[elementId] = p; }
        (p.Storage ??= new Dictionary<string, object>(StringComparer.Ordinal))[key] = value;
    }
    public bool HasElementStorage(int elementId, string key)
        => _persist.TryGetValue(elementId, out var p) && p.Storage != null && p.Storage.ContainsKey(key);

    public T GetRootStorage<T>(string key, T defaultValue = default)
        => _rootStorage.TryGetValue(key, out object v) && v is T typed ? typed : defaultValue;
    public void SetRootStorage<T>(string key, T value) => _rootStorage[key] = value;

    // ================================================================ animation helpers (per element call site)
    private string AnimKey(string key, int line) => key ?? ("#" + line);

    /// <summary>Frame-rate independent exponential chase toward <paramref name="target"/> (speed 8 ≈ 99% in 0.5s).</summary>
    public float AnimateFloat(float target, float speed = 8f, string key = null, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        var k = (CurrentData.Id, AnimKey(key, line), line);
        _animsTouched.Add(k);
        if (!_anims.TryGetValue(k, out var s) || !s.Initialized) { s.A = target; s.Initialized = true; _anims[k] = s; return target; }
        float t = 1f - MathF.Exp(-MathF.Max(0f, speed) * DeltaTime);
        s.A += (target - s.A) * t;
        _anims[k] = s;
        return s.A;
    }

    /// <summary>0..1 state ramp: animates toward 1 while <paramref name="target"/> is true, toward 0 otherwise.</summary>
    public float AnimateBool(bool target, float duration = 0.2f, UiEasing easing = UiEasing.CubicOut, string key = null, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        var k = (CurrentData.Id, AnimKey(key, line), line);
        _animsTouched.Add(k);
        if (!_anims.TryGetValue(k, out var s) || !s.Initialized) { s.Progress = target ? 0f : 1f; s.Initialized = true; s.Forward = target; _anims[k] = s; return 0f; }
        if (s.Forward != target) { s.Forward = target; s.Progress = 1f - s.Progress; }
        float step = duration <= 0f ? 1f : DeltaTime / duration;
        s.Progress = Math.Clamp(s.Progress + step, 0f, 1f);
        _anims[k] = s;
        return target ? UiEasingFunctions.Evaluate(easing, s.Progress) : 1f - UiEasingFunctions.Evaluate(easing, s.Progress);
    }

    /// <summary>Per-channel exponential smoothing of a colour toward <paramref name="target"/>.</summary>
    public UiColor AnimateColor(UiColor target, float speed = 8f, string key = null, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        var k = (CurrentData.Id, AnimKey(key, line), line);
        _animsTouched.Add(k);
        if (!_anims.TryGetValue(k, out var s) || !s.Initialized)
        {
            s.A = target.R; s.B = target.G; s.C = target.B; s.D = target.A; s.Initialized = true; _anims[k] = s; return target;
        }
        float t = 1f - MathF.Exp(-MathF.Max(0f, speed) * DeltaTime);
        s.A += (target.R - s.A) * t; s.B += (target.G - s.B) * t; s.C += (target.B - s.C) * t; s.D += (target.A - s.D) * t;
        _anims[k] = s;
        return new UiColor(s.A, s.B, s.C, s.D);
    }

    // ================================================================ text / icon helpers
    public float TextWidth(string text, float fontSize = 0f, bool bold = false, bool mono = false)
        => string.IsNullOrEmpty(text) ? 0f : Fonts.Get(fontSize <= 0f ? Theme.BaseFontSize : fontSize, bold, mono).Measure(text);
    public float FontLineHeight(float fontSize = 0f, bool bold = false, bool mono = false)
        => Fonts.Get(fontSize <= 0f ? Theme.BaseFontSize : fontSize, bold, mono).LineHeight;
    public void DrawIcon(string name, float x, float y, float size, UiColor color) => Icons.Draw(DrawList, name, x, y, size, color);
}
