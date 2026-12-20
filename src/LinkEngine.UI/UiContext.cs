using System.Globalization;
using System.Numerics;
using System.Text;
using LinkEngine.Core;

namespace LinkEngine.UI;

public sealed class UiMenuItem
{
    public string Text { get; set; } = "";
    public string Icon { get; set; }
    public string Shortcut { get; set; }
    public Action Action { get; set; }
    public bool Separator { get; set; }
    public bool Enabled { get; set; } = true;
    public Func<bool> Checked { get; set; }
    public UiMenuItem() { }
    public UiMenuItem(string text, Action action = null, string shortcut = null, string icon = null) { Text = text; Action = action; Shortcut = shortcut; Icon = icon; }
    public static UiMenuItem Sep() => new() { Separator = true };
}

/// <summary>
/// Self-made immediate-retained UI context: widgets are called like an immediate API every frame, while focus,
/// active drags, foldouts, edit buffers, popups and hover ordering are retained between frames.
/// </summary>
public sealed class UiContext : IDisposable
{
    public UiRenderer Renderer { get; }
    public FontManager Fonts { get; }
    public UiTheme Theme { get; set; }
    public UiInputState Input { get; private set; } = new();

    private readonly List<string> _scope = new();
    private readonly List<(string owner, int layer)> _ownerStack = new();
    private string _owner = "root"; private int _layer;
    private readonly List<(RectF rect, int layer, string owner)> _blockersPrev = new();
    private readonly List<(RectF rect, int layer, string owner)> _blockersCur = new();
    private ulong _hotId, _activeId, _focusId;
    private bool _focusClaimed, _wantFocusClaim;
    private double _tooltipShowAt; private string _tooltipCandidate; private string _tooltipText; private Vector2 _tooltipPos; private string _lastTooltipCandidate;
    public string TooltipText => _tooltipText ?? "";
    private readonly Dictionary<ulong, bool> _toggles = new();
    private readonly Dictionary<string, float> _misc = new();

    // ---- editing state
    private sealed class EditState { public ulong Id; public StringBuilder Text = new(); public int Caret; public int Anchor; public bool Numeric; public float ScrollX; public bool Dragging; }
    private EditState _edit;
    private bool _editProcessed;

    // ---- numeric drag state
    private sealed class DragState { public ulong Id; public float StartX; public float StartValue; public bool Scrubbing; public int StartInt; }
    private DragState _drag;

    // ---- popup state
    private sealed class PopupState
    {
        public ulong Id; public RectF Rect; public Action<RectF> Draw; public Action OnClose; public float ScrollY; public float ContentH; public bool HasScroll; public bool CloseOnOutside = true;
    }
    private PopupState _popup; private PopupState _pendingPopup;
    private sealed class PopupRequest
    {
        public ulong Id; public float X, Y, W, H; public bool FlipAbove; public float AnchorTop; public Action<RectF> Draw; public Action OnClose; public bool CloseOnOutside = true;
    }
    private PopupRequest _popupRequest;

    // ---- scroll state
    private sealed class ScrollState { public ulong Id; public RectF View; public float ContentHeight; public float ScrollY; public float ThumbY, ThumbH; public bool Dragging; public float DragStartY, DragStartScroll; }
    private ScrollState _scroll;

    public bool IsEditing => _edit != null;
    public bool HasPopup => _popup != null || _popupRequest != null;
    /// <summary>Id of the popup currently open (0 when none) — lets a widget toggle its own dropdown on a second click.</summary>
    public ulong PopupId => _popup?.Id ?? 0;

    // ---- layout rect registry: every widget/panel records its rectangle so automation (tests, demos) can query a
    // control by id and click its centre without hard-coding pixel coordinates.
    private readonly Dictionary<string, RectF> _rects = new(StringComparer.Ordinal);
    public void RegisterRect(string id, RectF rect) { if (!string.IsNullOrEmpty(id)) _rects[id] = rect; }
    public bool TryGetRect(string id, out RectF rect) => _rects.TryGetValue(id, out rect);
    public IReadOnlyDictionary<string, RectF> LayoutRects => _rects;

    public UiContext(UiRenderer renderer, FontManager fonts, UiTheme theme)
    {
        Renderer = renderer; Fonts = fonts; Theme = theme;
        Input.GetClipboard = () => "";
        Input.SetClipboard = _ => { };
    }

    // ================================================================ frame lifecycle
    public void BeginFrame(UiInputState input, float pixelRatio)
    {
        Input = input;
        Fonts.SetPixelRatio(pixelRatio);
        _rects.Clear();
        _blockersPrev.Clear(); _blockersPrev.AddRange(_blockersCur); _blockersCur.Clear();
        _owner = "root"; _layer = 0; _ownerStack.Clear();
        _hotId = 0; _focusClaimed = false; _editProcessed = false;
        _lastTooltipCandidate = null;
        ReleaseStaleActiveWidget();
    }

    /// <summary>
    /// Drops the armed widget once the left button is fully up. The release frame itself must be allowed to see the
    /// armed id, otherwise a press in one frame and a release in a later frame never produces a click.
    /// </summary>
    private void ReleaseStaleActiveWidget()
    {
        if (!Input.LeftDown && !Input.LeftPressed && !Input.LeftReleased) { _activeId = 0; _drag = null; }
    }

    public void EndFrame()
    {
        // Popup requested this frame replaces any currently open popup.
        bool openedThisFrame = false;
        if (_popupRequest != null)
        {
            var r = _popupRequest; _popupRequest = null;
            float W = Renderer.LogicalWidth, H = Renderer.LogicalHeight;
            float w = MathF.Min(r.W, W - 8), h = MathF.Min(r.H, H - 8);
            float x = Math.Clamp(r.X, 4, MathF.Max(4, W - w - 4));
            float y = r.Y; if (r.FlipAbove && y + h > H - 4) y = r.AnchorTop - h - 2;
            y = Math.Clamp(y, 4, MathF.Max(4, H - h - 4));
            _popup?.OnClose?.Invoke();
            _popup = new PopupState { Id = r.Id, Rect = new RectF(x, y, w, h), Draw = r.Draw, OnClose = r.OnClose, CloseOnOutside = r.CloseOnOutside };
            openedThisFrame = true;
        }

        if (_popup != null)
        {
            var popup = _popup;
            // Close on outside click (blockers from the previous frame are used for hover ordering, so draw explicitly at layer 2).
            // The press that requested this popup must not also count as an outside click: the cursor is still on the
            // widget that opened it, which lies outside the popup rectangle. Without this guard every popup opened from
            // a press edge (menu bar, dropdowns, colour and asset pickers) was created and closed within one frame.
            bool outsideClick = popup.CloseOnOutside && !openedThisFrame && Input.LeftPressed && !popup.Rect.Contains(Input.Mouse);
            if (outsideClick) { ClosePopup(); }
            else
            {
                RegisterRect("popup.root", popup.Rect);
                PushOwner("popup", 2);
                Renderer.DrawShadow(popup.Rect.X, popup.Rect.Y, popup.Rect.W, popup.Rect.H, Theme.CornerRadius + 2, 14f, 0.9f);
                Renderer.DrawRect(popup.Rect, Theme.PopupBg, Theme.CornerRadius + 2);
                Renderer.DrawStroke(popup.Rect, Theme.BorderStrong, 1f, Theme.CornerRadius + 2);
                Renderer.PushClip(popup.Rect.Inset(1));
                popup.Draw?.Invoke(popup.Rect);
                Renderer.PopClip();
                PopOwner();
                _blockersCur.Add((popup.Rect, 2, "popup"));
            }
        }

        // Text edit widgets that were not drawn this frame lose their edit session. This sweep must run after popups are
        // drawn: popup-hosted fields (numeric rows, pickers) draw at the end of the frame and would otherwise lose the edit
        // session created on one frame before their next ProcessEdit call.
        if (_edit != null && !_editProcessed) _edit = null;

        // Tooltip (layer 3, no input): shown after hovering the same target for ~0.35 s; hides when leaving or when a popup is open.
        if (!string.IsNullOrEmpty(_lastTooltipCandidate) && _popup == null)
        {
            if (_tooltipCandidate != _lastTooltipCandidate)
            {
                _tooltipCandidate = _lastTooltipCandidate;
                _tooltipShowAt = EngineTime.TotalTime + 0.35;
                _tooltipText = null;
            }
            if (EngineTime.TotalTime >= _tooltipShowAt && !Input.LeftDown) { _tooltipText = _tooltipCandidate; _tooltipPos = Input.Mouse; }
        }
        else { _tooltipCandidate = null; _tooltipText = null; }
        if (!string.IsNullOrEmpty(_tooltipText))
        {
            var font = Fonts.Get(Theme.SmallFontSize, false);
            float tw = font.Measure(_tooltipText) + 16, th = font.LineHeight + 10;
            float tx = Math.Clamp(_tooltipPos.X + 14, 4, Renderer.LogicalWidth - tw - 4);
            float ty = _tooltipPos.Y + 18; if (ty + th > Renderer.LogicalHeight - 4) ty = _tooltipPos.Y - th - 8;
            Renderer.DrawShadow(tx, ty, tw, th, 5, 8, 0.7f);
            Renderer.DrawRect(tx, ty, tw, th, Theme.PopupBg, 5);
            Renderer.DrawStroke(new RectF(tx, ty, tw, th), Theme.BorderStrong, 1, 5);
            DrawTextInternal(_tooltipText, tx + 8, ty + 5, Theme.Text, Theme.SmallFontSize, false, false);
            RegisterRect("tooltip", new RectF(tx, ty, tw, th));
        }

        ReleaseStaleActiveWidget();
        Input.EndFrame();
    }

    public void ClosePopup()
    {
        if (_popup != null) { var p = _popup; _popup = null; p.OnClose?.Invoke(); }
        _popupRequest = null;
    }

    public void PushOwner(string owner, int layer)
    {
        _ownerStack.Add((_owner, _layer)); _owner = owner; _layer = layer;
    }
    public void PopOwner()
    {
        if (_ownerStack.Count > 0) { var t = _ownerStack[^1]; _ownerStack.RemoveAt(_ownerStack.Count - 1); _owner = t.owner; _layer = t.layer; }
    }
    public void AddBlocker(RectF rect) => _blockersCur.Add((rect, _layer, _owner));
    public string CurrentOwner => _owner;
    public int CurrentLayer => _layer;

    private bool IsObstructed(Vector2 mouse) => IsPointerBlockedAt(mouse, _layer, _owner);
    public bool IsPointerBlockedAt(Vector2 mouse, int layer, string owner)
    {
        for (int i = _blockersPrev.Count - 1; i >= 0; i--)
        {
            var b = _blockersPrev[i];
            if (!b.rect.Contains(mouse)) continue;
            if (b.layer > layer) return true;
            if (b.layer < layer) return false;
            return b.owner != owner;
        }
        return false;
    }
    public bool IsPointerBlockedNow(int layer, string owner) => IsPointerBlockedAt(Input.Mouse, layer, owner);

    // ================================================================ ids
    public void PushId(string s) => _scope.Add(s);
    public void PopId() { if (_scope.Count > 0) _scope.RemoveAt(_scope.Count - 1); }
    public ulong Id(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (var sc in _scope) { foreach (char c in sc) { h ^= c; h *= 1099511628211UL; } h ^= 0x1F; h *= 1099511628211UL; }
        if (s != null) foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
        return h == 0 ? 1 : h;
    }

    // ================================================================ primitives
    public void Rect(RectF r, Color4 c, float rad = 0, bool shadow = false)
    {
        if (shadow) Renderer.DrawShadow(r.X, r.Y, r.W, r.H, rad, 12f, 0.9f);
        Renderer.DrawRect(r.X, r.Y, r.W, r.H, c, rad);
    }
    public void Stroke(RectF r, Color4 c, float th = 1f, float rad = 0) => Renderer.DrawStroke(r.X, r.Y, r.W, r.H, c, th, rad);
    public void Line(float x0, float y0, float x1, float y1, Color4 c, float th = 1.5f) => Renderer.DrawLine(x0, y0, x1, y1, c, th);
    public void Circle(float cx, float cy, float r, Color4 c) => Renderer.DrawCircle(cx, cy, r, c);
    public void RotRect(float cx, float cy, float len, float th, float angle, Color4 c) => Renderer.DrawRotatedRect(cx, cy, len, th, angle, c);
    public void Triangle(Vector2 a, Vector2 b, Vector2 c, Color4 color) => Renderer.DrawTriangle(a, b, c, color);
    public void PushClip(RectF r) => Renderer.PushClip(r);
    public void PopClip() => Renderer.PopClip();
    public void Texture(int texId, RectF r, bool flipY = false, Color4? tint = null, float rad = 0, bool shadow = false, float u0 = 0, float v0 = 0, float u1 = 1, float v1 = 1)
    {
        if (shadow) Renderer.DrawShadow(r.X, r.Y, r.W, r.H, rad, 8f, 0.8f);
        Renderer.DrawTexture(texId, r.X, r.Y, r.W, r.H, tint, rad, flipY, u0, v0, u1, v1);
    }

    // ================================================================ text
    public float TextWidth(string text, float fontSize = 0, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        var font = Fonts.Get(fontSize <= 0 ? Theme.BaseFontSize : fontSize, bold, mono);
        return font.Measure(text);
    }

    public string Ellipsis(string text, float maxWidth, float fontSize = 0, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var font = Fonts.Get(fontSize <= 0 ? Theme.BaseFontSize : fontSize, bold, mono);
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

    public void DrawText(string text, float x, float y, Color4 color, float fontSize = 0, bool bold = false, bool mono = false) => DrawTextInternal(text, x, y, color, fontSize, bold, mono);

    private float DrawTextInternal(string text, float x, float y, Color4 color, float fontSize, bool bold, bool mono)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float size = fontSize <= 0 ? Theme.BaseFontSize : fontSize;
        return DrawTextWithFont(Fonts.Get(size, bold, mono), text, x, y, color);
    }

    private float DrawTextWithFont(UiFont font, string text, float x, float y, Color4 color)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float pen = x; int prev = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.ConvertToUtf32(text, i);
            bool surrogate = char.IsHighSurrogate(text[i]) && i + 1 < text.Length;
            if (prev != 0) pen += font.GetKerning(prev, cp);
            var g = font.GetGlyph(cp);
            if (g.HasBitmap)
            {
                float gx = pen + g.X0, gy = y + g.Y0, gw = g.X1 - g.X0, gh = g.Y1 - g.Y0;
                Renderer.DrawGlyph(font.AtlasTexture, gx, gy, gw, gh, g.U0, g.V0, g.U1, g.V1, color);
            }
            pen += g.Advance; prev = cp;
            if (surrogate) i++;
        }
        return pen - x;
    }

    /// <summary>Draws a single line of text with optional width, color, size, alignment (0 left, 1 center, 2 right) and ellipsis.</summary>
    public float Label(string text, float x, float y, float width = 0, Color4? color = null, float fontSize = 0, bool bold = false, bool mono = false, int align = 0, bool clip = true)
    {
        text ??= "";
        float size = fontSize <= 0 ? Theme.BaseFontSize : fontSize;
        var font = Fonts.Get(size, bold, mono);
        if (width > 0 && clip) text = Ellipsis(text, width, size, bold, mono);
        float tw = font.Measure(text);
        float dx = x;
        if (width > 0) { if (align == 1) dx = x + (width - tw) * 0.5f; else if (align == 2) dx = x + width - tw; }
        float th = font.LineHeight;
        DrawTextInternal(text, dx, y + (th - font.LineHeight) * 0.5f, color ?? Theme.Text, size, bold, mono);
        return tw;
    }

    // ================================================================ hover & click helpers
    private bool Hover(RectF rect, ulong id)
    {
        if (!rect.Contains(Input.Mouse)) return false;
        if (!Renderer.CurrentClip.Contains(Input.Mouse)) return false;
        if (IsObstructed(Input.Mouse)) return false;
        _hotId = id; return true;
    }
    private bool Clicked(ulong id, RectF rect, bool hover, bool enabled, out bool pressed)
    {
        pressed = false;
        if (!enabled) { if (_activeId == id) _activeId = 0; return false; }
        // Arm on the press edge, then evaluate the release edge in the same call: a press and a release can land in
        // the same frame (fast click, slow frame) or in two different frames, and both must register exactly once.
        if (hover && Input.LeftPressed) { _activeId = id; _focusClaimed = true; }
        if (_activeId != id) return false;
        pressed = true;
        if (!Input.LeftReleased) return false;
        _activeId = 0;
        return hover;
    }

    public void Tooltip(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        _lastTooltipCandidate = text;
    }

    // ================================================================ buttons
    public bool Button(string id, RectF rect, string label = null, string icon = null, bool primary = false, bool enabled = true, bool toggled = false, bool flat = false, string tooltip = null)
    {
        RegisterRect(id, rect);
        ulong uid = Id(id); bool hover = enabled && Hover(rect, uid);
        bool clicked = Clicked(uid, rect, hover, enabled, out bool pressed);
        if (hover && !string.IsNullOrEmpty(tooltip)) _lastTooltipCandidate = tooltip;
        float rad = Theme.CornerRadius;
        Color4 bg, fg, border;
        if (!enabled) { bg = Theme.ButtonBg; fg = Theme.TextDisabled; border = Theme.BorderSoft; }
        else if (primary) { bg = pressed ? Theme.Accent : (hover ? Theme.AccentHover : Theme.Accent); fg = Theme.IsLight ? Color4.White : new Color4(0.04f, 0.07f, 0.12f, 1f); border = bg; }
        else if (toggled) { bg = pressed ? Theme.Accent : (hover ? Theme.AccentHover : Theme.AccentSoft); fg = hover || pressed ? (Theme.IsLight ? Color4.White : new Color4(0.05f, 0.08f, 0.12f, 1f)) : Theme.Accent; border = Theme.Accent; }
        else if (flat) { bg = pressed ? Theme.Pressed : (hover ? Theme.Hover : new Color4(0, 0, 0, 0)); fg = enabled ? Theme.Text : Theme.TextDisabled; border = new Color4(0, 0, 0, 0); }
        else { bg = pressed ? Theme.ButtonPressed : (hover ? Theme.ButtonHover : Theme.ButtonBg); fg = enabled ? Theme.Text : Theme.TextDisabled; border = Theme.Border; }
        if (!flat || toggled || hover || pressed) Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, bg, rad);
        if ((!flat || toggled) && border.A > 0.01f) Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1f, rect.H - 1f, border, 1f, rad);
        float textSize = Theme.BaseFontSize;
        float iconSize = MathF.Min(18f, rect.H - 10f);
        float totalW = 0f; if (!string.IsNullOrEmpty(icon)) totalW += iconSize; if (!string.IsNullOrEmpty(label)) totalW += (totalW > 0 ? 6f : 0f) + TextWidth(label, textSize, false);
        float tx = rect.X + (rect.W - totalW) * 0.5f; float cy = rect.Center.Y;
        if (!string.IsNullOrEmpty(icon)) { DrawIcon(icon, tx, cy - iconSize * 0.5f, iconSize, fg); tx += iconSize + 6f; }
        if (!string.IsNullOrEmpty(label)) Renderer.DrawTextSafe(this, label, tx, TextCenterY(cy, textSize), fg, textSize);
        return clicked;
    }

    /// <summary>
    /// Top y that puts the visual centre of capital letters / digits of the given font exactly on <paramref name="cy"/>.
    /// LineHeight centring leaves mono fonts (which carry a tall line gap) sitting ~2 px above the box centre; centring on
    /// the measured 'H' glyph bounds keeps labels optically centred inside buttons and read-out boxes.
    /// </summary>
    public float TextCenterY(float cy, float fontSize = 0, bool bold = false, bool mono = false)
    {
        var font = Fonts.Get(fontSize <= 0 ? Theme.BaseFontSize : fontSize, bold, mono);
        var g = font.GetGlyph('H');
        if (g.HasBitmap && g.Y1 > g.Y0) return cy - (g.Y0 + g.Y1) * 0.5f;
        return cy - font.LineHeight * 0.5f;
    }

    public bool IconButton(string id, RectF rect, string icon, bool toggled = false, bool enabled = true, Color4? tint = null, float iconSize = 0, string tooltip = null)
    {
        RegisterRect(id, rect);
        ulong uid = Id(id); bool hover = enabled && Hover(rect, uid);
        bool clicked = Clicked(uid, rect, hover, enabled, out bool pressed);
        if (toggled || hover || pressed)
        {
            var bg = pressed ? Theme.Pressed : (toggled ? Theme.AccentSoft : Theme.Hover);
            Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, bg, Theme.CornerRadius - 1f);
            if (toggled) Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, Theme.Accent.WithAlpha(0.7f), 1f, Theme.CornerRadius - 1f);
        }
        float s = iconSize <= 0 ? MathF.Min(18f, MathF.Min(rect.W, rect.H) - 8f) : iconSize;
        var col = !enabled ? Theme.TextDisabled : (tint ?? (toggled ? Theme.Accent : Theme.Text));
        DrawIcon(icon, rect.Center.X - s * 0.5f, rect.Center.Y - s * 0.5f, s, col);
        if (hover && !string.IsNullOrEmpty(tooltip)) _lastTooltipCandidate = tooltip;
        return clicked;
    }

    /// <summary>Edge length of the square checkbox box (compact, refined).</summary>
    public const float CheckboxBox = 14f;

    public bool Checkbox(string id, float x, float y, string label, bool value, bool enabled = true)
    {
        ulong uid = Id(id);
        float fontH = Fonts.Get(Theme.BaseFontSize).LineHeight;
        float box = CheckboxBox; float tw = string.IsNullOrEmpty(label) ? 0 : TextWidth(label) + 8f;
        float h = MathF.Max(box, fontH + 2); var rect = new RectF(x, y, box + tw, h);
        RegisterRect(id, rect);
        bool hover = enabled && Hover(rect, uid);
        bool clicked = Clicked(uid, rect, hover, enabled, out _);
        var boxRect = new RectF(x, y + (h - box) * 0.5f, box, box);
        float rad = 3.5f;
        Renderer.DrawRect(boxRect.X, boxRect.Y, box, box, value ? Theme.Accent : Theme.InputBg, rad);
        Renderer.DrawStroke(boxRect.X + 0.5f, boxRect.Y + 0.5f, box - 1, box - 1, value ? Theme.Accent : (hover ? Theme.BorderStrong : Theme.InputBorder), 1f, rad);
        if (value)
        {
            var chk = Theme.IsLight ? Color4.White : new Color4(0.04f, 0.07f, 0.12f, 1f);
            Renderer.DrawLine(boxRect.X + 3.2f, boxRect.Y + 7.1f, boxRect.X + 5.9f, boxRect.Y + 9.9f, chk, 1.8f);
            Renderer.DrawLine(boxRect.X + 5.9f, boxRect.Y + 9.9f, boxRect.X + 10.9f, boxRect.Y + 4.3f, chk, 1.8f);
        }
        if (!string.IsNullOrEmpty(label)) Renderer.DrawTextSafe(this, label, x + box + 8f, y + (h - fontH) * 0.5f, enabled ? Theme.Text : Theme.TextDisabled, 0);
        if (clicked) return !value;
        return value;
    }

    // ================================================================ slider / numeric drags
    public float Slider(string id, RectF rect, string label, float value, float min, float max, string format = "0.##", bool showValue = true)
    {
        RegisterRect(id, rect);
        ulong uid = Id(id); var font = Fonts.Get(Theme.BaseFontSize);
        bool hover = Hover(rect, uid);
        if (hover && Input.LeftPressed) { _activeId = uid; _focusClaimed = true; }
        bool dragging = _activeId == uid;
        float labelW = string.IsNullOrEmpty(label) ? 0f : MathF.Min(rect.W * 0.38f, TextWidth(label) + 10f);
        string valText = value.ToString(format, CultureInfo.InvariantCulture);
        float valW = showValue ? MathF.Min(rect.W * 0.25f, TextWidth(valText, Theme.SmallFontSize) + 10f) : 0f;
        float trackX = rect.X + labelW, trackW = MathF.Max(10f, rect.W - labelW - valW);
        float cy = rect.Center.Y;
        if (!string.IsNullOrEmpty(label)) Renderer.DrawTextSafe(this, label, rect.X, cy - font.LineHeight * 0.5f, Theme.Text, 0);
        if (dragging)
        {
            float t = MathUtil.Clamp01((Input.Mouse.X - trackX - 2f) / MathF.Max(1f, trackW - 4f));
            value = MathUtil.Lerp(min, max, t);
            if (max - min < 0.0001f) value = min;
            _focusClaimed = true;
        }
        value = Math.Clamp(value, MathF.Min(min, max), MathF.Max(min, max));
        float norm = MathF.Abs(max - min) > 1e-8f ? MathUtil.Clamp01((value - min) / (max - min)) : 0f;
        float trackH = 5f;
        Renderer.DrawRect(trackX + 2, cy - trackH * 0.5f, trackW - 4, trackH, Theme.InputBg, trackH * 0.5f);
        Renderer.DrawRect(trackX + 2, cy - trackH * 0.5f, MathF.Max(trackH, (trackW - 4) * norm), trackH, hover || dragging ? Theme.AccentHover : Theme.Accent, trackH * 0.5f);
        float knobX = trackX + 2 + (trackW - 4) * norm;
        Renderer.DrawCircle(knobX, cy, dragging ? 7.5f : 6.5f, Theme.IsLight ? Color4.White : Theme.Text);
        Renderer.DrawCircle(knobX, cy, dragging ? 5f : 4.2f, Theme.Accent);
        if (showValue && valW > 0) Renderer.DrawTextSafe(this, valText, trackX + trackW + 4, cy - Fonts.Get(Theme.SmallFontSize).LineHeight * 0.5f, Theme.TextDim, Theme.SmallFontSize, false, false, 2, valW - 4);
        return value;
    }

    private float DragNumeric(ulong uid, RectF rect, float value, float speed, float min, float max, string format, bool integer, bool enabled, bool drawBackground, string prefix = null, Color4? prefixColor = null)
    {
        bool hover = enabled && Hover(rect, uid);
        bool editingThis = _edit != null && _edit.Id == uid;
        float rad = Theme.CornerRadius - 1f;
        if (!editingThis && enabled)
        {
            if (hover && Input.DoubleClick) { _drag = null; BeginEdit(uid, integer ? ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture) : value.ToString("0.######", CultureInfo.InvariantCulture), integer); _focusClaimed = true; editingThis = true; }
            else if (hover && Input.LeftPressed && _drag == null)
            {
                _activeId = uid; _focusClaimed = true;
                _drag = new DragState { Id = uid, StartX = Input.Mouse.X, StartValue = value, StartInt = (int)MathF.Round(value), Scrubbing = false };
            }
            if (_drag != null && _drag.Id == uid && _activeId == uid)
            {
                if (Input.LeftDown)
                {
                    float dx = Input.Mouse.X - _drag.StartX;
                    if (!_drag.Scrubbing && MathF.Abs(dx) > 2f) _drag.Scrubbing = true;
                    if (_drag.Scrubbing)
                    {
                        float mult = Input.Shift ? 0.15f : (Input.Ctrl ? 4f : 1f);
                        if (integer) { value = Math.Clamp(MathF.Round(_drag.StartValue + dx * MathF.Max(0.05f, speed) * mult), min, max); }
                        else value = Math.Clamp(_drag.StartValue + dx * speed * mult, min, max);
                        _focusClaimed = true;
                    }
                }
                else if (Input.LeftReleased)
                {
                    // The button went up: a scrub simply ends, a click without movement enters keyboard editing.
                    bool scrubbed = _drag.Scrubbing;
                    _drag = null; _activeId = 0;
                    if (!scrubbed)
                    {
                        BeginEdit(uid, integer ? ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture) : value.ToString("0.######", CultureInfo.InvariantCulture), integer);
                        editingThis = true;
                    }
                }
                else { _drag = null; _activeId = 0; } // button up without a release edge: the release event was lost
            }
        }
        if (drawBackground)
        {
            var bg = Theme.InputBg; var border = hover && enabled ? Theme.BorderStrong : Theme.InputBorder;
            if (editingThis) border = Theme.Accent;
            Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, bg, rad);
            Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, border, editingThis ? 1.5f : 1f, rad);
        }
        // Unity-style in-field prefix (the coloured X / Y / Z axis letter) with the value area to its right.
        float prefixW = 0f;
        if (!string.IsNullOrEmpty(prefix))
        {
            prefixW = Fonts.Get(Theme.BaseFontSize, true).Measure(prefix) + 18f;
            Renderer.DrawTextSafe(this, prefix, rect.X + 8f, TextCenterY(rect.Center.Y, Theme.BaseFontSize, true), prefixColor ?? Theme.TextDim, Theme.BaseFontSize, true);
        }
        var content = prefixW > 0f ? new RectF(rect.X + prefixW, rect.Y, MathF.Max(10f, rect.W - prefixW), rect.H) : rect;
        var font = Fonts.Get(Theme.BaseFontSize);
        if (editingThis)
        {
            string committedText = ProcessEdit(uid, content, font, Theme.Text, integer, "", enabled);
            if (_edit != null && _edit.Id == uid) { if (float.TryParse(_edit.Text.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float nv)) { value = Math.Clamp(integer ? MathF.Round(nv) : nv, min, max); } }
            else
            {
                // Edit just ended: use last edit value if the buffer was committed.
                if (float.TryParse(committedText, NumberStyles.Float, CultureInfo.InvariantCulture, out float nv)) value = Math.Clamp(integer ? MathF.Round(nv) : nv, min, max);
            }
            if (integer) value = MathF.Round(value);
            return value;
        }
        string text = integer ? ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture) : value.ToString(format, CultureInfo.InvariantCulture);
        if (integer) value = MathF.Round(value);
        Renderer.PushClip(content.Inset(1));
        Renderer.DrawTextSafe(this, text, content.X + 6, TextCenterY(content.Center.Y, Theme.BaseFontSize), enabled ? Theme.Text : Theme.TextDisabled, 0);
        Renderer.PopClip();
        return value;
    }

    public float DragFloat(string id, RectF rect, float value, float speed = 0.1f, float min = -1e9f, float max = 1e9f, string format = "0.###", bool enabled = true, string prefix = null, Color4? prefixColor = null)
    {
        RegisterRect(id, rect);
        return DragNumeric(Id(id), rect, value, speed, min, max, format, false, enabled, true, prefix, prefixColor);
    }

    public int DragInt(string id, RectF rect, int value, float speed = 0.1f, int min = int.MinValue, int max = int.MaxValue, bool enabled = true, string prefix = null, Color4? prefixColor = null)
    {
        RegisterRect(id, rect);
        return (int)MathF.Round(DragNumeric(Id(id), rect, value, MathF.Max(speed, 0.1f), min, max, "0", true, enabled, true, prefix, prefixColor));
    }

    // ================================================================ text editing
    private void BeginEdit(ulong id, string initial, bool numeric)
    {
        _edit = new EditState { Id = id, Numeric = numeric };
        _edit.Text.Append(initial ?? ""); _edit.Caret = _edit.Text.Length; _edit.Anchor = _edit.Caret; _focusId = id;
        // The edit session was created by a widget that is being drawn right now; without this the end-of-frame sweep
        // ("edits not processed this frame are dropped") discards it for widgets that start editing on the press edge
        // and only draw the editor on the next frame (e.g. SearchField).
        _editProcessed = true;
    }

    private void ReplaceSelection(EditState e, string insert)
    {
        int s = Math.Min(e.Caret, e.Anchor), en = Math.Max(e.Caret, e.Anchor);
        e.Text.Remove(s, en - s); e.Text.Insert(s, insert); e.Caret = s + insert.Length; e.Anchor = e.Caret;
    }

    private void DeleteSelection(EditState e)
    {
        int s = Math.Min(e.Caret, e.Anchor), en = Math.Max(e.Caret, e.Anchor);
        if (en > s) { e.Text.Remove(s, en - s); e.Caret = s; e.Anchor = s; }
    }

    private string SelectedText(EditState e) { int s = Math.Min(e.Caret, e.Anchor), en = Math.Max(e.Caret, e.Anchor); return en > s ? e.Text.ToString(s, en - s) : ""; }

    private int CaretFromMouse(UiFont font, EditState e, RectF rect, float mouseX)
    {
        string txt = e.Text.ToString(); float x = mouseX - (rect.X + 6) + e.ScrollX;
        float best = float.MaxValue; int bestIdx = 0; float acc = 0; int prev = 0;
        for (int i = 0; i <= txt.Length; i++)
        {
            float d = MathF.Abs(acc - x); if (d < best) { best = d; bestIdx = i; }
            if (i == txt.Length) break;
            int cp = char.ConvertToUtf32(txt, i);
            if (prev != 0) acc += font.GetKerning(prev, cp);
            acc += font.GetGlyph(cp).Advance; prev = cp;
            if (char.IsHighSurrogate(txt[i]) && i + 1 < txt.Length) i++;
        }
        string full = txt.Substring(0, bestIdx); return full.Length;
    }

    /// <summary>Draws and processes an active text edit session. Returns the committed buffer text (even when the edit ends this frame).</summary>
    private string ProcessEdit(ulong id, RectF rect, UiFont font, Color4 color, bool numeric, string placeholder, bool enabled)
    {
        if (_edit == null || _edit.Id != id) return "";
        var e = _edit; _editProcessed = true;
        // ---- mouse
        if (enabled)
        {
            if (Input.LeftPressed)
            {
                if (rect.Contains(Input.Mouse) && !IsObstructed(Input.Mouse)) { _focusClaimed = true; e.Caret = e.Anchor = CaretFromMouse(font, e, rect, Input.Mouse.X); e.Dragging = true; }
                else { string committed = e.Text.ToString(); _edit = null; return committed; }
            }
            if (e.Dragging)
            {
                if (Input.LeftDown) { int c = CaretFromMouse(font, e, rect, Input.Mouse.X); e.Caret = c; _focusClaimed = true; }
                else e.Dragging = false;
            }
            // ---- keyboard
            bool ctrl = Input.Ctrl;
            string typed = Input.TakeTypedText();
            if (ctrl && Input.KeyPressed(Key.A)) { e.Anchor = 0; e.Caret = e.Text.Length; }
            else if (ctrl && Input.KeyPressed(Key.C)) { var sel = SelectedText(e); if (sel.Length > 0) Input.SetClipboard?.Invoke(sel); }
            else if (ctrl && Input.KeyPressed(Key.X)) { var sel = SelectedText(e); if (sel.Length > 0) { Input.SetClipboard?.Invoke(sel); DeleteSelection(e); } }
            else if (ctrl && Input.KeyPressed(Key.V)) { var cb = Input.GetClipboard?.Invoke() ?? ""; cb = cb.Replace("\r", "").Replace("\n", " "); if (numeric) cb = FilterNumeric(cb); if (cb.Length > 0) ReplaceSelection(e, cb); }
            if (!ctrl && typed.Length > 0)
            {
                if (numeric) typed = FilterNumeric(typed);
                if (typed.Length > 0) ReplaceSelection(e, typed);
            }
            bool shift = Input.Shift;
            void Move(int newCaret, bool keepAnchor)
            {
                int old = e.Caret;
                if (!keepAnchor) e.Anchor = newCaret;
                e.Caret = Math.Clamp(newCaret, 0, e.Text.Length);
                if (keepAnchor && e.Anchor == old && e.Caret != old) e.Anchor = old;
                if (!keepAnchor) e.Anchor = e.Caret;
            }
            if (Input.KeyPressed(Key.Backspace)) { if (e.Caret != e.Anchor) DeleteSelection(e); else if (e.Caret > 0) { e.Text.Remove(e.Caret - 1, 1); e.Caret--; e.Anchor = e.Caret; } }
            if (Input.KeyPressed(Key.Delete)) { if (e.Caret != e.Anchor) DeleteSelection(e); else if (e.Caret < e.Text.Length) e.Text.Remove(e.Caret, 1); }
            if (Input.KeyPressed(Key.Left))
            {
                if (!shift && e.Caret != e.Anchor) { e.Caret = Math.Min(e.Caret, e.Anchor); e.Anchor = e.Caret; }
                else { e.Caret = Math.Max(0, e.Caret - 1); if (!shift) e.Anchor = e.Caret; }
            }
            if (Input.KeyPressed(Key.Right))
            {
                if (!shift && e.Caret != e.Anchor) { e.Caret = Math.Max(e.Caret, e.Anchor); e.Anchor = e.Caret; }
                else { e.Caret = Math.Min(e.Text.Length, e.Caret + 1); if (!shift) e.Anchor = e.Caret; }
            }
            if (Input.KeyPressed(Key.Home)) { e.Caret = 0; e.Anchor = 0; }
            if (Input.KeyPressed(Key.End)) { e.Caret = e.Text.Length; e.Anchor = e.Caret; }
            if (Input.KeyPressed(Key.Enter) || Input.KeyPressed(Key.Tab)) { string committed = e.Text.ToString(); _edit = null; return committed; }
            if (Input.KeyPressed(Key.Escape)) { _edit = null; return null; }
        }
        // ---- drawing
        e.Caret = Math.Clamp(e.Caret, 0, e.Text.Length); e.Anchor = Math.Clamp(e.Anchor, 0, e.Text.Length);
        string txt = e.Text.ToString();
        float innerPad = 6f; float innerW = MathF.Max(4f, rect.W - innerPad * 2);
        float caretPx = font.Measure(txt, 0, e.Caret);
        if (caretPx - e.ScrollX > innerW - 2) e.ScrollX = caretPx - innerW + 2;
        if (caretPx - e.ScrollX < 0) e.ScrollX = caretPx;
        e.ScrollX = MathF.Max(0, e.ScrollX);
        Renderer.PushClip(new RectF(rect.X + 2, rect.Y + 1, rect.W - 4, rect.H - 2));
        float textY = rect.Center.Y - font.LineHeight * 0.5f;
        int s = Math.Min(e.Caret, e.Anchor), en = Math.Max(e.Caret, e.Anchor);
        if (en > s)
        {
            float sx = rect.X + innerPad - e.ScrollX + font.Measure(txt, 0, s), ex = rect.X + innerPad - e.ScrollX + font.Measure(txt, 0, en);
            Renderer.DrawRect(sx, rect.Y + 4, MathF.Max(1, ex - sx), rect.H - 8, Theme.Selection, 2);
        }
        if (txt.Length > 0) DrawTextWithFont(font, txt, rect.X + innerPad - e.ScrollX, textY, color);
        else if (!string.IsNullOrEmpty(placeholder) && !numeric) DrawTextWithFont(font, placeholder, rect.X + innerPad, textY, Theme.TextDisabled);
        if ((EngineTime.TotalTime * 1.7f) % 1f < 0.62f)
        {
            float cx = rect.X + innerPad - e.ScrollX + caretPx;
            Renderer.DrawRect(cx, rect.Y + 4, 1.6f, rect.H - 8, Theme.Accent, 0.8f);
        }
        Renderer.PopClip();
        return txt;
    }

    private static string FilterNumeric(string s)
    {
        var sb = new StringBuilder(); foreach (char c in s) if ((c >= '0' && c <= '9') || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E') sb.Append(c); return sb.ToString();
    }

    public string TextInput(string id, RectF rect, string value, string placeholder = "", bool mono = false, bool enabled = true, Action<string> onChanged = null, Action<string> onSubmit = null, float fontSize = 0)
    {
        RegisterRect(id, rect);
        ulong uid = Id(id); bool hover = enabled && Hover(rect, uid);
        float rad = Theme.CornerRadius - 1f;
        bool editing = _edit != null && _edit.Id == uid;
        if (!editing && hover && Input.LeftPressed && enabled)
        {
            BeginEdit(uid, value, false); _edit.Caret = _edit.Anchor = CaretFromMouse(Fonts.Get(fontSize <= 0 ? Theme.BaseFontSize : fontSize, false, mono), _edit, rect, Input.Mouse.X); _edit.Dragging = true;
            _focusClaimed = true; editing = true;
        }
        Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, enabled ? Theme.InputBg : Theme.PanelAlt, rad);
        Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, editing ? Theme.Accent : (hover ? Theme.BorderStrong : Theme.InputBorder), editing ? 1.5f : 1f, rad);
        float size = fontSize <= 0 ? Theme.BaseFontSize : fontSize;
        var font = Fonts.Get(size, false, mono);
        if (editing)
        {
            string old = _edit.Text.ToString();
            string res = ProcessEdit(uid, rect, font, Theme.Text, false, placeholder ?? "", enabled);
            if (_edit != null && _edit.Id == uid)
            {
                string cur = _edit.Text.ToString(); if (cur != old) onChanged?.Invoke(cur); return cur;
            }
            else
            {
                if (res != null) { onChanged?.Invoke(res); onSubmit?.Invoke(res); return res; }
                return value;
            }
        }
        Renderer.PushClip(rect.Inset(1));
        float ty = rect.Center.Y - font.LineHeight * 0.5f;
        if (string.IsNullOrEmpty(value)) DrawTextWithFont(font, placeholder ?? "", rect.X + 7, ty, Theme.TextDisabled);
        else DrawTextWithFont(font, Ellipsis(value, rect.W - 14, size, false, mono), rect.X + 7, ty, enabled ? Theme.Text : Theme.TextDisabled);
        Renderer.PopClip();
        return value;
    }

    public bool SearchField(string id, RectF rect, ref string query, string placeholder = "Search", Action<string> onChanged = null)
    {
        RegisterRect(id, rect);
        ulong uid = Id(id);
        var fieldRect = new RectF(rect.X + 28, rect.Y, rect.W - 28, rect.H);
        DrawIcon("search", rect.X + 6, rect.Center.Y - 8, 16, Theme.TextDim);
        string old = query;
        query ??= "";
        if (_edit != null && _edit.Id == uid)
        {
            // Search field has no icon shift inside editing: temporarily draw edit box separately.
            bool hover = Hover(rect, uid);
            Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, Theme.InputBg, Theme.CornerRadius - 1f);
            Renderer.DrawStroke(new RectF(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1), Theme.Accent, 1.5f, Theme.CornerRadius - 1f);
            var font = Fonts.Get(Theme.BaseFontSize);
            var editRect = new RectF(rect.X + 4, rect.Y, rect.W - 8, rect.H);
            string res = ProcessEdit(uid, editRect, font, Theme.Text, false, placeholder, true);
            if (_edit != null && _edit.Id == uid) { query = _edit.Text.ToString(); if (query != old) onChanged?.Invoke(query); return query != old; }
            query = res ?? query; if (query != old) { onChanged?.Invoke(query); return true; }
            return false;
        }
        bool hover2 = Hover(rect, uid);
        Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, Theme.InputBg, Theme.CornerRadius - 1f);
        Renderer.DrawStroke(new RectF(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1), hover2 ? Theme.BorderStrong : Theme.InputBorder, 1f, Theme.CornerRadius - 1f);
        DrawIcon("search", rect.X + 8, rect.Center.Y - 8, 16, Theme.TextDim);
        var f = Fonts.Get(Theme.BaseFontSize);
        Renderer.PushClip(rect.Inset(1));
        if (string.IsNullOrEmpty(query)) DrawTextInternal(placeholder, rect.X + 30, rect.Center.Y - f.LineHeight * 0.5f, Theme.TextDisabled, 0, false, false);
        else DrawTextInternal(Ellipsis(query, rect.W - 58, 0, false), rect.X + 30, rect.Center.Y - f.LineHeight * 0.5f, Theme.Text, 0, false, false);
        Renderer.PopClip();
        var clearRect = new RectF(rect.Right - 26, rect.Center.Y - 10, 20, 20);
        bool onClear = !string.IsNullOrEmpty(query) && clearRect.Contains(Input.Mouse);
        if (!string.IsNullOrEmpty(query))
        {
            if (IconButton(id + "_clear", clearRect, "close", false, true, Theme.TextDim, 10)) { query = ""; onChanged?.Invoke(""); return true; }
        }
        // Pressing the clear button must not also start editing, otherwise the editor replaces the button before its release.
        if (hover2 && Input.LeftPressed && !onClear) { BeginEdit(uid, query, false); _edit.Caret = _edit.Anchor = _edit.Text.Length; _focusClaimed = true; }
        return query != old;
    }

    // ================================================================ dropdowns, popups, menus
    public void OpenPopupAt(ulong id, float x, float y, float width, float height, Action<RectF> draw, bool flipAbove = false, float anchorTop = 0, Action onClose = null, bool closeOnOutside = true)
    {
        _popupRequest = new PopupRequest { Id = id, X = x, Y = y, W = width, H = height, FlipAbove = flipAbove, AnchorTop = anchorTop, Draw = draw, OnClose = onClose, CloseOnOutside = closeOnOutside };
    }

    public void OpenMenu(float x, float y, IList<UiMenuItem> items, float width = 236)
    {
        float itemH = 28f, pad = 6f; float h = pad * 2;
        foreach (var it in items) h += it.Separator ? 9f : itemH;
        OpenPopupAt(Id("__menu"), x, y, width, h, rect =>
        {
            float cy = rect.Y + pad; int itemIndex = 0;
            foreach (var it in items)
            {
                if (it.Separator) { Renderer.DrawRect(rect.X + 8, cy + 4, rect.W - 16, 1, Theme.Border); cy += 9f; continue; }
                var row = new RectF(rect.X + 4, cy, rect.W - 8, itemH);
                RegisterRect("menuitem." + itemIndex, row); itemIndex++;
                bool hover = it.Enabled && rect.Contains(Input.Mouse) && row.Contains(Input.Mouse);
                if (hover) Renderer.DrawRect(row.X, row.Y, row.W, row.H, Theme.AccentSoft, Theme.CornerRadius - 1f);
                var col = it.Enabled ? Theme.Text : Theme.TextDisabled;
                float tx = rect.X + 12;
                if (!string.IsNullOrEmpty(it.Icon)) { DrawIcon(it.Icon, tx, cy + 6, 16, hover ? Theme.Accent : col); tx += 24; }
                bool isChecked = it.Checked?.Invoke() ?? false;
                if (it.Checked != null) { if (isChecked) DrawIcon("check", tx - 2, cy + 7, 14, Theme.Accent); }
                Renderer.DrawTextSafe(this, it.Text, tx + (it.Checked != null ? 18 : 0), cy + (itemH - Fonts.Get(Theme.BaseFontSize).LineHeight) * 0.5f, col, 0);
                if (!string.IsNullOrEmpty(it.Shortcut)) Renderer.DrawTextSafe(this, it.Shortcut, row.Right - 90, cy + (itemH - Fonts.Get(Theme.SmallFontSize).LineHeight) * 0.5f, Theme.TextDim, Theme.SmallFontSize, false, false, 2, 84);
                if (hover && Input.LeftPressed) { var act = it.Action; ClosePopup(); act?.Invoke(); }
                cy += itemH;
            }
        }, false, 0);
    }

    public int Dropdown(string id, RectF rect, int selected, IList<string> options, Action<int> onSelect = null, bool enabled = true)
    {
        RegisterRect(id, rect);
        ulong uid = Id(id); bool hover = enabled && Hover(rect, uid);
        Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, enabled ? Theme.InputBg : Theme.PanelAlt, Theme.CornerRadius - 1f);
        Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, hover ? Theme.BorderStrong : Theme.InputBorder, 1f, Theme.CornerRadius - 1f);
        string label = selected >= 0 && selected < options.Count ? options[selected] : "";
        var font = Fonts.Get(Theme.BaseFontSize);
        Renderer.PushClip(rect.Inset(1));
        Renderer.DrawTextSafe(this, label, rect.X + 9, rect.Center.Y - font.LineHeight * 0.5f, enabled ? Theme.Text : Theme.TextDisabled, 0);
        Renderer.PopClip();
        DrawIcon("chevron-down", rect.Right - 22, rect.Center.Y - 7, 14, Theme.TextDim);
        if (hover && Input.LeftPressed)
        {
            _focusClaimed = true;
            if (_popup != null && _popup.Id == uid) { ClosePopup(); return selected; }
            float rowH = MathF.Max(28f, font.LineHeight + 8f);
            float h = MathF.Min(options.Count * rowH + 8, 300f); float scroll = 0f; float contentH = options.Count * rowH + 8;
            OpenPopupAt(uid, rect.X, rect.Bottom + 2, rect.W, h, pr =>
            {
                // popup scrolling
                if (pr.Contains(Input.Mouse) && Input.Scroll.Y != 0) scroll = Math.Clamp(scroll - Input.Scroll.Y * rowH, 0, MathF.Max(0, contentH - pr.H));
                Renderer.PushClip(pr);
                float cy = pr.Y + 4 - scroll;
                for (int i = 0; i < options.Count; i++)
                {
                    var row = new RectF(pr.X + 4, cy, pr.W - 8, rowH);
                    if (row.Bottom >= pr.Y && row.Y <= pr.Bottom)
                    {
                        RegisterRect(id + ".item." + i, row);
                        bool rh = row.Contains(Input.Mouse);
                        if (rh) Renderer.DrawRect(row.X, row.Y, row.W, row.H, i == selected ? Theme.Selection : Theme.Hover, Theme.CornerRadius - 1f);
                        else if (i == selected) Renderer.DrawRect(row.X, row.Y, row.W, row.H, Theme.SelectionSoft, Theme.CornerRadius - 1f);
                        Renderer.DrawTextSafe(this, options[i], row.X + 8, row.Y + (rowH - font.LineHeight) * 0.5f, Theme.Text, 0);
                        if (rh && Input.LeftPressed) { ClosePopup(); onSelect?.Invoke(i); }
                    }
                    cy += rowH;
                }
                Renderer.PopClip();
                if (contentH > pr.H + 1)
                {
                    float th = MathF.Max(24, pr.H * pr.H / contentH); float ty = pr.Y + (pr.H - th) * (scroll / MathF.Max(1, contentH - pr.H));
                    Renderer.DrawRect(pr.Right - 5, ty, 3, th, Theme.ScrollThumb, 1.5f);
                }
            }, true, rect.Y, null);
        }
        return selected;
    }

    // ================================================================ misc widgets
    public bool Foldout(string id, float x, float y, float width, string label, bool defaultOpen = true, bool bold = true, string icon = null, float fontSize = 0)
    {
        ulong uid = Id(id); if (!_toggles.TryGetValue(uid, out bool open)) { open = defaultOpen; _toggles[uid] = open; }
        float size = fontSize <= 0 ? Theme.BaseFontSize : fontSize; var font = Fonts.Get(size, bold);
        float h = MathF.Max(24f, font.LineHeight + 4); var rect = new RectF(x, y, width, h);
        RegisterRect(id, rect);
        bool hover = Hover(rect, uid);
        if (hover && Input.LeftPressed) { open = !open; _toggles[uid] = open; _activeId = 0; _focusClaimed = true; }
        float cy = y + h * 0.5f;
        DrawChevron(x + 4, cy, 10, Theme.TextDim, open);
        float tx = x + 20;
        if (!string.IsNullOrEmpty(icon)) { DrawIcon(icon, tx, cy - 8, 16, hover ? Theme.Accent : Theme.TextDim); tx += 22; }
        Renderer.DrawTextSafe(this, label, tx, cy - font.LineHeight * 0.5f, hover ? Theme.Text : Theme.Text, size, bold);
        return open;
    }

    public void ProgressBar(RectF rect, float value01, Color4? color = null)
    {
        Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, Theme.InputBg, rect.H * 0.5f);
        float w = MathF.Max(0, rect.W * MathUtil.Clamp01(value01));
        if (w > 0.5f) Renderer.DrawRect(rect.X, rect.Y, MathF.Max(rect.H, w), rect.H, color ?? Theme.Accent, rect.H * 0.5f);
    }

    public void PushScroll(string id, RectF viewRect, float contentHeight, ref float scrollY)
    {
        RegisterRect(id, viewRect); // scroll view rectangle (wheel / scrollbar tests target it by id)
        ulong uid = Id(id + "_scroll");
        float maxScroll = MathF.Max(0, contentHeight - viewRect.H);
        bool hover = viewRect.Contains(Input.Mouse) && Renderer.CurrentClip.Contains(Input.Mouse) && !IsObstructed(Input.Mouse);
        // Active thumb drag
        if (Input.LeftDown && _activeId == uid && _scroll != null && _scroll.Id == uid)
        {
            float trackH = viewRect.H - 4; float range = MathF.Max(1, trackH - _scroll.ThumbH);
            scrollY = Math.Clamp(_scroll.DragStartScroll + (Input.Mouse.Y - _scroll.DragStartY) / range * maxScroll, 0, maxScroll);
        }
        if (hover && Input.Scroll.Y != 0) scrollY = Math.Clamp(scrollY - Input.Scroll.Y * 42f, 0, maxScroll);
        scrollY = Math.Clamp(scrollY, 0, maxScroll);
        _scroll = new ScrollState { Id = uid, View = viewRect, ContentHeight = contentHeight, ScrollY = scrollY };
        _scroll.ThumbH = contentHeight > viewRect.H + 1 ? MathF.Max(28f, (viewRect.H - 4) * viewRect.H / MathF.Max(1f, contentHeight)) : 0f;
        _scroll.ThumbY = viewRect.Y + 2 + (viewRect.H - 4 - _scroll.ThumbH) * (maxScroll > 0 ? scrollY / maxScroll : 0f);
        if (hover && Input.LeftPressed && _scroll.ThumbH > 0 && Input.Mouse.X >= viewRect.Right - 12 && Input.Mouse.X <= viewRect.Right)
        {
            _activeId = uid; _focusClaimed = true; _scroll.Dragging = true; _scroll.DragStartY = Input.Mouse.Y; _scroll.DragStartScroll = scrollY;
            // jump to clicked track position
            if (Input.Mouse.Y < _scroll.ThumbY || Input.Mouse.Y > _scroll.ThumbY + _scroll.ThumbH)
            {
                float t = MathUtil.Clamp01((Input.Mouse.Y - viewRect.Y - 2 - _scroll.ThumbH * 0.5f) / MathF.Max(1, viewRect.H - 4 - _scroll.ThumbH));
                scrollY = t * maxScroll; _scroll.ScrollY = scrollY; _scroll.DragStartScroll = scrollY; _scroll.DragStartY = Input.Mouse.Y;
                _scroll.ThumbY = viewRect.Y + 2 + (viewRect.H - 4 - _scroll.ThumbH) * t;
            }
        }
        Renderer.PushClip(viewRect);
    }

    public void PopScroll(ref float scrollY)
    {
        Renderer.PopClip();
        var s = _scroll; if (s == null) return;
        if (s.ThumbH > 0)
        {
            Renderer.DrawRect(s.View.Right - 9, s.View.Y + 2, 6, s.View.H - 4, new Color4(0, 0, 0, 0.12f), 3f);
            Renderer.DrawRect(s.View.Right - 8, s.ThumbY, 4, s.ThumbH, (_activeId == s.Id || (s.View.Right - 10 <= Input.Mouse.X && Input.Mouse.X <= s.View.Right && Input.Mouse.Y >= s.ThumbY && Input.Mouse.Y <= s.ThumbY + s.ThumbH)) ? Theme.ScrollThumbHover : Theme.ScrollThumb, 2f);
        }
        if (_activeId == s.Id && Input.LeftReleased) _activeId = 0;
        scrollY = s.ScrollY;
    }

    // ================================================================ vector icons
    // Unified "LE Line" icon family: every glyph is designed on a 24x24 grid, drawn with a constant-weight stroke
    // (2 grid units, round caps and joins) and kept inside 3..21 so its optical centre lands on (12,12) of the box.
    private void DrawChevron(float x, float cy, float size, Color4 col, bool open, bool right = false)
        => DrawIcon(right ? "chevron-right" : (open ? "chevron-down" : "chevron-up"), x, cy - size * 0.5f, size, col);

    /// <summary>Names drawn by <see cref="DrawIcon"/> (also feeds the --demo-ui icon sheet).</summary>
    public static readonly string[] IconNames =
    {
        "hand", "move", "rotate", "scale", "transform", "local", "snap", "grid", "stats", "camera",
        "light", "sun", "mesh", "cube", "sphere", "capsulecollider", "boxcollider", "spherecollider", "rigidbody", "physics",
        "gameplay", "component", "gamepad", "game", "scene", "texture", "material", "shader", "shadergraph", "animator",
        "script", "folder", "folder-open", "folder-plus", "save", "copy", "cut", "paste", "trash", "duplicate",
        "settings", "inspector", "hierarchy", "console", "rendering", "info", "warning", "error", "success", "lock",
        "eye", "eye-off", "search", "plus", "minus", "close", "check", "refresh", "locate", "dock",
        "float", "max", "play", "pause", "step", "stop", "chevron-down", "chevron-up", "chevron-left", "chevron-right",
        "tag", "layers",
    };

    /// <summary>Draws a crisp vector icon from the unified 24-grid line family scaled to <paramref name="size"/>.</summary>
    public void DrawIcon(string name, float x, float y, float size, Color4 color)
    {
        if (string.IsNullOrEmpty(name) || size <= 0.5f) return;
        float u = size / 24f;
        float th = MathF.Max(1.2f, 2.0f * u);
        float Stroke(float w) => w > 0 ? MathF.Max(1.15f, w * u) : th;
        Color4 A(float a) => new Color4(color.R, color.G, color.B, color.A * a);
        Vector2 P(float px, float py) => new Vector2(x + px * u, y + py * u);
        void Seg(float x0, float y0, float x1, float y1, float t) => Renderer.DrawLine(x + x0 * u, y + y0 * u, x + x1 * u, y + y1 * u, color, t);
        void L(float x0, float y0, float x1, float y1, float w = 0f)
        {
            float t = Stroke(w); Seg(x0, y0, x1, y1, t);
            Renderer.DrawCircle(x + x0 * u, y + y0 * u, t * 0.5f, color);
            Renderer.DrawCircle(x + x1 * u, y + y1 * u, t * 0.5f, color);
        }
        void Poly(params float[] p)
        {
            if (p.Length < 4) return;
            for (int i = 0; i + 3 < p.Length; i += 2) Seg(p[i], p[i + 1], p[i + 2], p[i + 3], th);
            for (int i = 0; i + 1 < p.Length; i += 2) Renderer.DrawCircle(x + p[i] * u, y + p[i + 1] * u, th * 0.5f, color);
        }
        void RR(float rx, float ry, float rw, float rh, float rad = 2f, float w = 0f) => Renderer.DrawStroke(x + rx * u, y + ry * u, rw * u, rh * u, color, Stroke(w), rad * u);
        void FillRR(float rx, float ry, float rw, float rh, float rad) => Renderer.DrawRect(x + rx * u, y + ry * u, rw * u, rh * u, color, rad * u);
        void Circle(float cx, float cy, float r, float w = 0f) => Renderer.DrawStroke(x + (cx - r) * u, y + (cy - r) * u, r * 2 * u, r * 2 * u, color, Stroke(w), r * u);
        void Dot(float cx, float cy, float r) => Renderer.DrawCircle(x + cx * u, y + cy * u, r * u, color);
        void Arc(float cx, float cy, float r, float a0, float a1, float w = 0f)
        {
            float t = Stroke(w); int n = Math.Max(3, (int)MathF.Ceiling(MathF.Abs(a1 - a0) / 12f));
            float px = 0, py = 0;
            for (int i = 0; i <= n; i++)
            {
                float a = (a0 + (a1 - a0) * i / n) * MathF.PI / 180f;
                float qx = cx + MathF.Cos(a) * r, qy = cy + MathF.Sin(a) * r;
                if (i > 0) Seg(px, py, qx, qy, t);
                Renderer.DrawCircle(x + qx * u, y + qy * u, t * 0.5f, color);
                px = qx; py = qy;
            }
        }
        void Orbit(float cx, float cy, float rx, float ry, float rotDeg, float w = 0f)
        {
            float t = Stroke(w); float rot = rotDeg * MathF.PI / 180f, cr = MathF.Cos(rot), sr = MathF.Sin(rot); int n = 32;
            float px = 0, py = 0;
            for (int i = 0; i <= n; i++)
            {
                float a = (i % n) / (float)n * MathF.PI * 2f;
                float ex = MathF.Cos(a) * rx, ey = MathF.Sin(a) * ry;
                float qx = cx + ex * cr - ey * sr, qy = cy + ex * sr + ey * cr;
                if (i > 0) Seg(px, py, qx, qy, t);
                px = qx; py = qy;
            }
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * MathF.PI * 2f;
                float ex = MathF.Cos(a) * rx, ey = MathF.Sin(a) * ry;
                Renderer.DrawCircle(x + (cx + ex * cr - ey * sr) * u, y + (cy + ex * sr + ey * cr) * u, t * 0.5f, color);
            }
        }
        void ArrowHead(float tipX, float tipY, float dirDeg, float len)
        {
            float a = dirDeg * MathF.PI / 180f;
            float b1 = a + 150f * MathF.PI / 180f, b2 = a - 150f * MathF.PI / 180f;
            L(tipX, tipY, tipX + MathF.Cos(b1) * len, tipY + MathF.Sin(b1) * len);
            L(tipX, tipY, tipX + MathF.Cos(b2) * len, tipY + MathF.Sin(b2) * len);
        }
        switch (name)
        {
            // ---- navigation
            case "chevron-down": Poly(6, 9, 12, 15, 18, 9); break;
            case "chevron-up": Poly(6, 15, 12, 9, 18, 15); break;
            case "chevron-right": Poly(9, 6, 15, 12, 9, 18); break;
            case "chevron-left": Poly(15, 6, 9, 12, 15, 18); break;
            // ---- transport (solid)
            case "play": Renderer.DrawTriangle(P(8, 4), P(20, 12), P(8, 20), color); break;
            case "pause": FillRR(7, 4.5f, 3.4f, 15, 1.3f); FillRR(13.6f, 4.5f, 3.4f, 15, 1.3f); break;
            case "stop": FillRR(5.5f, 5.5f, 13, 13, 2.4f); break;
            case "step": Renderer.DrawTriangle(P(5, 4.5f), P(15, 12), P(5, 19.5f), color); FillRR(17, 4.5f, 2.5f, 15, 1.1f); break;
            // ---- basic
            case "plus": L(5, 12, 19, 12); L(12, 5, 12, 19); break;
            case "minus": L(5, 12, 19, 12); break;
            case "close": L(6, 6, 18, 18); L(18, 6, 6, 18); break;
            case "check": Poly(5, 12.5f, 10, 17.5f, 19, 7); break;
            case "search": Circle(10.5f, 10.5f, 6.4f); L(15.4f, 15.4f, 19.6f, 19.6f); break;
            // ---- scene tools
            case "hand":
                FillRR(7.2f, 10.8f, 12.2f, 9.6f, 3.4f);
                FillRR(8.3f, 4.4f, 2.3f, 9f, 1.15f);
                FillRR(11.2f, 3.3f, 2.3f, 10f, 1.15f);
                FillRR(14.1f, 4f, 2.3f, 9.3f, 1.15f);
                FillRR(16.9f, 6.6f, 2.2f, 7f, 1.1f);
                L(8.3f, 13.2f, 5.6f, 16.4f, 2.7f);
                break;
            case "move":
                L(12, 4.6f, 12, 19.4f); L(4.6f, 12, 19.4f, 12);
                Poly(9, 7.4f, 12, 4.4f, 15, 7.4f);
                Poly(9, 16.6f, 12, 19.6f, 15, 16.6f);
                Poly(7.4f, 9, 4.4f, 12, 7.4f, 15);
                Poly(16.6f, 9, 19.6f, 12, 16.6f, 15);
                break;
            case "rotate":
                Arc(12, 12.4f, 7.8f, 340, 630);
                ArrowHead(12, 4.6f, 0, 3.2f);
                break;
            case "refresh":
                Arc(12, 12, 7.6f, -55, 55);
                Arc(12, 12, 7.6f, 125, 235);
                ArrowHead(16.36f, 18.23f, 145, 3.5f);
                ArrowHead(7.64f, 5.77f, 325, 3.5f);
                break;
            case "scale":
                L(10.8f, 13.2f, 19.4f, 4.6f);
                Poly(14.6f, 4.6f, 19.4f, 4.6f, 19.4f, 9.4f);
                RR(4, 14, 6.2f, 6.2f, 1.8f);
                break;
            case "transform":
                RR(5, 5, 14, 14, 2.2f);
                FillRR(3.3f, 3.3f, 3.4f, 3.4f, 1f);
                FillRR(17.3f, 3.3f, 3.4f, 3.4f, 1f);
                FillRR(3.3f, 17.3f, 3.4f, 3.4f, 1f);
                FillRR(17.3f, 17.3f, 3.4f, 3.4f, 1f);
                break;
            case "local":
                Circle(12, 12, 5.4f, 1.9f);
                Dot(12, 12, 1.5f);
                L(12, 2.8f, 12, 5.2f, 1.9f); L(12, 18.8f, 12, 21.2f, 1.9f);
                L(2.8f, 12, 5.2f, 12, 1.9f); L(18.8f, 12, 21.2f, 12, 1.9f);
                break;
            case "snap":
                L(7, 6, 7, 13); L(17, 6, 17, 13);
                Arc(12, 13, 5, 180, 0);
                L(4.8f, 6, 9.2f, 6, 2.2f); L(14.8f, 6, 19.2f, 6, 2.2f);
                break;
            // ---- scene actors & assets
            case "camera":
                RR(3, 5.8f, 12.6f, 12.4f, 2.6f);
                Poly(16.6f, 10f, 21, 7f, 21, 17f, 16.6f, 14f, 16.6f, 10f);
                break;
            case "light":
                Circle(12, 12, 4.2f);
                for (int i = 0; i < 8; i++) { float a = i * MathF.PI / 4f; L(12 + MathF.Cos(a) * 6.4f, 12 + MathF.Sin(a) * 6.4f, 12 + MathF.Cos(a) * 8.8f, 12 + MathF.Sin(a) * 8.8f); }
                break;
            case "sun":
                Dot(12, 12, 3);
                for (int i = 0; i < 8; i++) { float a = i * MathF.PI / 4f; L(12 + MathF.Cos(a) * 6.2f, 12 + MathF.Sin(a) * 6.2f, 12 + MathF.Cos(a) * 8.8f, 12 + MathF.Sin(a) * 8.8f); }
                break;
            case "mesh":
                Poly(12, 3, 19.5f, 7.4f, 19.5f, 16.6f, 12, 21, 4.5f, 16.6f, 4.5f, 7.4f, 12, 3);
                Poly(4.5f, 7.4f, 12, 11.8f, 19.5f, 7.4f);
                L(12, 11.8f, 12, 21);
                break;
            case "cube": case "boxcollider":
                {
                    var pTop = P(12, 3.2f); var pUR = P(19.4f, 7.4f); var pLR = P(19.4f, 16.6f); var pBot = P(12, 20.8f); var pLL = P(4.6f, 16.6f); var pUL = P(4.6f, 7.4f); var pMid = P(12, 11.6f);
                    Renderer.DrawTriangle(pTop, pUR, pMid, A(0.24f)); Renderer.DrawTriangle(pTop, pMid, pUL, A(0.24f));
                    Renderer.DrawTriangle(pUL, pMid, pBot, A(0.38f)); Renderer.DrawTriangle(pUL, pBot, pLL, A(0.38f));
                    Renderer.DrawTriangle(pMid, pUR, pLR, A(0.52f)); Renderer.DrawTriangle(pMid, pLR, pBot, A(0.52f));
                    Poly(12, 3.2f, 19.4f, 7.4f, 19.4f, 16.6f, 12, 20.8f, 4.6f, 16.6f, 4.6f, 7.4f, 12, 3.2f);
                    Poly(4.6f, 7.4f, 12, 11.6f, 19.4f, 7.4f);
                    L(12, 11.6f, 12, 20.8f);
                }
                break;
            case "sphere": case "spherecollider":
                Renderer.DrawCircle(x + 12 * u, y + 12 * u, 8.3f * u, A(0.32f));
                Circle(12, 12, 8.3f);
                break;
            case "capsulecollider":
                RR(6.4f, 3.4f, 11.2f, 17.2f, 5.6f);
                break;
            case "rigidbody":
                Circle(12, 5.2f, 2.5f);
                Poly(8.2f, 9, 15.8f, 9, 19.4f, 20.4f, 4.6f, 20.4f, 8.2f, 9);
                break;
            case "physics":
                Poly(13.6f, 2.6f, 5.6f, 13.6f, 11, 13.6f, 9.6f, 21.4f, 18.4f, 10.4f, 13, 10.4f, 13.6f, 2.6f);
                break;
            case "gameplay":
                Circle(12, 12, 8.4f);
                Circle(12, 12, 4.3f);
                Dot(12, 12, 1.5f);
                break;
            case "component":
                Poly(12, 3.4f, 20.4f, 7.8f, 12, 12.2f, 3.6f, 7.8f, 12, 3.4f);
                Poly(3.6f, 11.8f, 12, 16.2f, 20.4f, 11.8f);
                Poly(3.6f, 15.8f, 12, 20.2f, 20.4f, 15.8f);
                break;
            case "gamepad":
                RR(2.6f, 6.8f, 18.8f, 10.6f, 4.4f);
                L(7, 10.6f, 7, 14.4f, 1.9f);
                L(5.1f, 12.5f, 8.9f, 12.5f, 1.9f);
                Dot(15.4f, 11.5f, 1.25f); Dot(17.8f, 13.9f, 1.25f);
                break;
            case "game":
                RR(3, 5, 18, 14, 3);
                Renderer.DrawTriangle(P(10.2f, 8.4f), P(16.2f, 12), P(10.2f, 15.6f), color);
                break;
            case "scene":
                RR(3.4f, 8.2f, 17.2f, 11.6f, 2.2f);
                Poly(3.6f, 8.2f, 6.1f, 4.4f, 20.4f, 4.4f, 17.9f, 8.2f, 3.6f, 8.2f);
                L(9, 4.6f, 7.5f, 8, 1.8f);
                L(14.2f, 4.6f, 12.7f, 8, 1.8f);
                break;
            case "texture": case "rendering":
                RR(3, 4.4f, 18, 15.2f, 2.4f);
                Dot(8.6f, 9.4f, 1.6f);
                Poly(4.2f, 17.6f, 9.4f, 12.2f, 13.6f, 16.2f, 16.4f, 13.6f, 20, 17.4f);
                break;
            case "material":
                Circle(12, 14, 6);
                L(12, 3.2f, 7.0f, 10.7f);
                L(12, 3.2f, 17.0f, 10.7f);
                break;
            case "shader":
                Poly(7.4f, 4, 16.6f, 4, 20.6f, 9.2f, 12, 20.4f, 3.4f, 9.2f, 7.4f, 4);
                L(4.2f, 9.2f, 19.8f, 9.2f, 1.8f);
                L(7.6f, 4.4f, 10, 9.2f, 1.7f);
                L(16.4f, 4.4f, 14, 9.2f, 1.7f);
                break;
            case "animator":
                Dot(5.8f, 12, 2.6f); Dot(18, 6.4f, 2.6f); Dot(18, 17.6f, 2.6f);
                L(8.2f, 11, 15.8f, 7.4f, 1.9f);
                L(8.2f, 13, 15.8f, 16.6f, 1.9f);
                break;
            // ---- files & editing
            case "folder":
                Poly(3.2f, 19.2f, 3.2f, 6.6f, 8.8f, 6.6f, 10.6f, 4.2f, 17.4f, 4.2f, 20.8f, 7.4f, 20.8f, 19.2f, 3.2f, 19.2f);
                break;
            case "folder-open":
                Poly(3.2f, 9.4f, 3.2f, 6.6f, 8.8f, 6.6f, 10.6f, 4.2f, 17.4f, 4.2f, 20.4f, 7.2f, 20.4f, 9.4f);
                Poly(3.2f, 19.2f, 5.4f, 9.6f, 21.2f, 9.6f, 19, 19.2f, 3.2f, 19.2f);
                break;
            case "folder-plus":
                Poly(3.2f, 19.2f, 3.2f, 6.6f, 8.8f, 6.6f, 10.6f, 4.2f, 17.4f, 4.2f, 20.8f, 7.4f, 20.8f, 19.2f, 3.2f, 19.2f);
                L(12, 10.4f, 12, 15.8f); L(9.3f, 13.1f, 14.7f, 13.1f);
                break;
            case "save":
                RR(4, 4, 16, 16, 2.6f);
                RR(8.4f, 4.2f, 6.6f, 4.8f, 1f);
                RR(8, 11.4f, 8, 8.6f, 1.2f);
                break;
            case "copy": case "duplicate":
                RR(3.5f, 3.5f, 12, 12, 2.4f);
                Renderer.DrawRect(x + 8.5f * u, y + 8.5f * u, 12 * u, 12 * u, A(0.30f), 2.4f * u);
                RR(8.5f, 8.5f, 12, 12, 2.4f);
                break;
            case "cut":
                Circle(6.4f, 6.6f, 2.7f, 1.9f);
                Circle(6.4f, 17.4f, 2.7f, 1.9f);
                L(8.7f, 8.4f, 20.4f, 18.4f);
                L(8.7f, 15.6f, 20.4f, 5.6f);
                break;
            case "paste":
                RR(4.5f, 5.2f, 15, 15.6f, 2.4f);
                FillRR(8.4f, 2.8f, 7.2f, 4.4f, 1.5f);
                L(8.4f, 11, 15.4f, 11, 1.8f);
                L(8.4f, 15, 13.4f, 15, 1.8f);
                break;
            case "trash":
                L(4, 6.6f, 20, 6.6f);
                Poly(9.2f, 6.6f, 9.8f, 4.2f, 14.2f, 4.2f, 14.8f, 6.6f);
                Poly(5.8f, 6.6f, 6.8f, 19.4f, 17.2f, 19.4f, 18.2f, 6.6f);
                L(10, 10.2f, 10.3f, 16, 1.8f);
                L(14, 10.2f, 13.7f, 16, 1.8f);
                break;
            case "script":
                Poly(5.4f, 20.8f, 5.4f, 3.2f, 13.8f, 3.2f, 18.8f, 8.2f, 18.8f, 20.8f, 5.4f, 20.8f);
                Poly(13.8f, 3.2f, 13.8f, 8.2f, 18.8f, 8.2f);
                Poly(9.2f, 12.8f, 11.8f, 15.2f, 9.2f, 17.6f, 1.7f);
                L(13.2f, 17.6f, 15.8f, 17.6f, 1.7f);
                break;
            case "eye": case "eye-off":
                Arc(12, 16.2f, 9.8f, 205.4f, 334.6f);
                Arc(12, 7.8f, 9.8f, 25.4f, 154.6f);
                Circle(12, 12, 3.2f, 1.9f);
                Dot(12, 12, 1.3f);
                if (name == "eye-off") L(4, 4, 20, 20, 2.0f);
                break;
            case "lock":
                RR(4.5f, 9.6f, 15, 10.4f, 2.6f);
                Arc(12, 9.6f, 4.8f, 180, 360);
                Dot(12, 14.6f, 1.5f);
                break;
            // ---- panels & status
            case "settings":
                Circle(12, 12, 5.6f, 2.0f);
                Circle(12, 12, 2.4f, 1.8f);
                for (int i = 0; i < 8; i++)
                {
                    float a = i * MathF.PI / 4f + MathF.PI / 8f;
                    L(12 + MathF.Cos(a) * 5.8f, 12 + MathF.Sin(a) * 5.8f, 12 + MathF.Cos(a) * 7.7f, 12 + MathF.Sin(a) * 7.7f, 2.8f);
                }
                break;
            case "inspector":
                L(4, 6.6f, 12.7f, 6.6f); L(17.3f, 6.6f, 20, 6.6f); Circle(15, 6.6f, 2.2f, 1.8f);
                L(4, 12, 6.2f, 12); L(10.6f, 12, 20, 12); Circle(8.4f, 12, 2.2f, 1.8f);
                L(4, 17.4f, 11.2f, 17.4f); L(15.6f, 17.4f, 20, 17.4f); Circle(13.4f, 17.4f, 2.2f, 1.8f);
                break;
            case "hierarchy":
                RR(8.4f, 3.2f, 7.2f, 4.8f, 1.4f);
                L(12, 8, 12, 11.8f);
                L(5.9f, 11.8f, 18.1f, 11.8f);
                L(5.9f, 11.8f, 5.9f, 14.8f);
                L(18.1f, 11.8f, 18.1f, 14.8f);
                RR(3.2f, 14.8f, 5.4f, 5.4f, 1.3f);
                RR(15.4f, 14.8f, 5.4f, 5.4f, 1.3f);
                break;
            case "console":
                RR(3, 4.2f, 18, 15.6f, 2.4f);
                Poly(7.4f, 9.4f, 10.8f, 12.2f, 7.4f, 15f);
                L(13.2f, 15f, 16.6f, 15f, 1.9f);
                break;
            case "shadergraph":
                RR(3, 4, 7.2f, 5.6f, 1.5f);
                RR(13.8f, 4, 7.2f, 5.6f, 1.5f);
                RR(8.4f, 14.4f, 7.2f, 5.6f, 1.5f);
                L(10.2f, 6.8f, 13.8f, 6.8f, 1.8f);
                L(12, 6.8f, 12, 14.4f, 1.8f);
                break;
            case "info":
                Circle(12, 12, 8.4f);
                Dot(12, 7.9f, 1.3f);
                L(12, 11, 12, 16.4f, 2.0f);
                break;
            case "warning":
                Poly(12, 4.2f, 20.6f, 19.4f, 3.4f, 19.4f, 12, 4.2f);
                L(12, 9.6f, 12, 14, 2.0f);
                Dot(12, 17, 1.25f);
                break;
            case "error":
                Circle(12, 12, 8.4f);
                L(8.9f, 8.9f, 15.1f, 15.1f, 2.0f);
                L(15.1f, 8.9f, 8.9f, 15.1f, 2.0f);
                break;
            case "success":
                Circle(12, 12, 8.4f);
                Poly(8.2f, 12.3f, 11, 15.2f, 16.4f, 8.9f);
                break;
            case "stats":
                FillRR(4.4f, 12.8f, 3.6f, 7.2f, 1.1f);
                FillRR(10.2f, 8.4f, 3.6f, 11.6f, 1.1f);
                FillRR(16, 4, 3.6f, 16, 1.1f);
                break;
            case "grid":
                RR(4, 4, 16, 16, 2.4f);
                L(9.33f, 4.3f, 9.33f, 19.7f, 1.6f);
                L(14.67f, 4.3f, 14.67f, 19.7f, 1.6f);
                L(4.3f, 9.33f, 19.7f, 9.33f, 1.6f);
                L(4.3f, 14.67f, 19.7f, 14.67f, 1.6f);
                break;
            case "locate":
                Circle(12, 12, 5.6f, 1.9f);
                Dot(12, 12, 1.5f);
                L(12, 3, 12, 6.2f, 1.9f); L(12, 17.8f, 12, 21, 1.9f);
                L(3, 12, 6.2f, 12, 1.9f); L(17.8f, 12, 21, 12, 1.9f);
                break;
            case "dock":
                RR(3, 4, 18, 16, 2.4f);
                L(14.6f, 4.4f, 14.6f, 19.6f, 1.8f);
                Renderer.DrawRect(x + 15.8f * u, y + 5.6f * u, 4 * u, 12.8f * u, A(0.5f), 1.2f * u);
                break;
            case "float":
                RR(3.4f, 4.4f, 12.2f, 10.6f, 2.2f);
                Renderer.DrawRect(x + 8.4f * u, y + 9f * u, 12.2f * u, 10.6f * u, A(0.28f), 2.2f * u);
                RR(8.4f, 9, 12.2f, 10.6f, 2.2f);
                break;
            case "max":
                Poly(9, 4, 4, 4, 4, 9);
                Poly(15, 4, 20, 4, 20, 9);
                Poly(20, 15, 20, 20, 15, 20);
                Poly(9, 20, 4, 20, 4, 15);
                break;
            case "tag":
                Poly(3.6f, 12.4f, 11.6f, 4.4f, 20.4f, 4.4f, 20.4f, 13.2f, 12.4f, 21.2f, 3.6f, 12.4f);
                Circle(16.2f, 8.6f, 1.5f);
                break;
            case "layers":
                Poly(12, 3.6f, 20.8f, 8, 12, 12.4f, 3.2f, 8, 12, 3.6f);
                Poly(3.2f, 12, 12, 16.4f, 20.8f, 12);
                Poly(3.2f, 16, 12, 20.4f, 20.8f, 16);
                break;
            default:
                RR(4, 4, 16, 16, 6);
                Dot(12, 12, 1.8f);
                break;
        }
    }

    public void Dispose() { }
}

/// <summary>Small helper so text drawing can be called without exposing internals.</summary>
public static class UiTextExt
{
    public static void DrawTextSafe(this UiRenderer r, UiContext ui, string text, float x, float y, Color4 color, float fontSize = 0, bool bold = false, bool mono = false, int align = 0, float width = 0, bool clip = true)
    {
        // DrawText handles alignment via Label when width/align are used; direct path is faster for single runs.
        if (align == 0 && width <= 0) { ui.DrawText(text ?? "", x, y, color, fontSize, bold, mono); return; }
        ui.Label(text ?? "", align == 0 ? x : x, y, width, color, fontSize, bold, mono, align, clip);
    }
}
