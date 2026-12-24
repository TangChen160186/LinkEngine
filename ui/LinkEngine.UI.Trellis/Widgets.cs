using System.Globalization;
using System.Numerics;
using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

internal static class ControlMetrics
{
    public static float TextSize(Widget w, float overrideSize = 0f) => overrideSize > 0f ? overrideSize : MathF.Max(11f, (w.Ui?.Theme.BaseFontSize ?? 16f) - 2f);
    public static UiTheme ThemeOf(Widget w) => w.Ui?.Theme ?? UiTheme.Graphite();
}

/// <summary>Single-line text label (ellipsis when clipped). Optional pull binding via <see cref="BindText"/>.</summary>
public class Label : Widget
{
    private string _text = "";
    public string Text { get => _text; set { var v = value ?? ""; if (v == _text) return; _text = v; InvalidateLayout(); } }
    public float FontSize { get; set; }
    public UiColor? TextColor { get; set; }
    public bool Bold { get; set; }
    public bool Mono { get; set; }
    public int Align { get; set; } // 0 left, 1 center, 2 right
    public bool Ellipsis { get; set; } = true;

    public Label() { IsHitTestVisible = true; }
    public Label(string text, float fontSize = 0f, UiColor? color = null, bool bold = false, bool mono = false) { _text = text ?? ""; FontSize = fontSize; TextColor = color; Bold = bold; Mono = mono; }

    public Label BindText(Func<string> getter) { AddBinding(() => Text = getter() ?? ""); return this; }

    private float Size => FontSize > 0 ? FontSize : (Ui?.Theme.BaseFontSize ?? 16f);

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter;
        float fs = Size;
        float w = p != null ? p.TextWidth(_text, fs, Bold, Mono) : (_text.Length * fs * 0.55f);
        float h = p != null ? p.LineHeight(fs, Bold, Mono) : fs * 1.3f;
        return new Vector2(MathF.Ceiling(w), h);
    }

    protected override void OnPaint(UiPainter p)
    {
        base.OnPaint(p);
        var t = ControlMetrics.ThemeOf(this);
        float fs = Size;
        var col = TextColor ?? t.Text;
        if (!IsEnabled) col = t.TextDisabled;
        float lh = p.LineHeight(fs, Bold, Mono);
        float y = Bounds.Y + (Bounds.H - lh) * 0.5f;
        var r = ContentRect;
        p.Label(_text, r.X, y, r.W, col, fs, Bold, Mono, Align, Ellipsis);
    }
}

public enum ButtonVariant { Default, Primary, Danger, Flat }

/// <summary>Push button with Default / Primary / Danger / Flat variants, hover & press transitions and optional icon.</summary>
public class Button : Widget
{
    public string Text { get; set; } = "";
    public string Icon { get; set; }
    public ButtonVariant Variant { get; set; } = ButtonVariant.Default;
    public Action Clicked { get; set; }
    public float FontSize { get; set; }
    private float _hoverT;

    public Button() { }
    public Button(string text, Action onClick = null, ButtonVariant variant = ButtonVariant.Default, string icon = null)
    { Text = text; Clicked = onClick; Variant = variant; Icon = icon; }

    public Button BindEnabled(Func<bool> enabled) { AddBinding(() => { bool v = enabled(); if (IsEnabled != v) IsEnabled = v; }); return this; }

    public override void OnTick(float dt)
    {
        float target = (IsHovered || IsFocused) && IsEnabled ? 1f : 0f;
        _hoverT = Anim.Approach(_hoverT, target, dt, 18f);
    }

    private float Size => ControlMetrics.TextSize(this, FontSize);

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; float fs = Size;
        float tw = p != null && Text.Length > 0 ? p.TextWidth(Text, fs) : 0f;
        float iw = !string.IsNullOrEmpty(Icon) ? 16f + (tw > 0 ? 5f : 0f) : 0f;
        float h = p != null ? p.LineHeight(fs) : fs * 1.3f;
        return new Vector2(tw + iw + 24f, MathF.Max(28f, h + 10f));
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float r = t.CornerRadius;
        UiColor bg, hov, press, fg, border = UiColor.Transparent;
        switch (Variant)
        {
            case ButtonVariant.Primary: bg = t.Accent; hov = t.AccentHover; press = t.Accent.Darken(0.12f); fg = t.InkOn(t.Accent); break;
            case ButtonVariant.Danger: bg = t.Danger; hov = t.Danger.Lighten(0.08f); press = t.Danger.Darken(0.12f); fg = t.InkOn(t.Danger); break;
            case ButtonVariant.Flat: bg = UiColor.Transparent; hov = t.Hover; press = t.Pressed; fg = t.Text; break;
            default: bg = t.ButtonBg; hov = t.ButtonHover; press = t.ButtonPressed; fg = t.Text; border = t.Border; break;
        }
        var col = UiColor.Lerp(bg, hov, _hoverT);
        if (!IsEnabled) { col = bg.A > 0 ? bg.WithAlpha(bg.A * 0.45f) : bg; fg = t.TextDisabled; }
        else if (IsPressed) col = press;
        if (col.A > 0f) p.FillRect(Bounds, col, r);
        if (IsFocused && IsEnabled) p.StrokeRect(Bounds, t.InputFocus, 1.5f, r);
        else if (border.A > 0f) p.StrokeRect(Bounds, border, 1f, r);

        float fs = Size;
        float tw = Text.Length > 0 ? p.TextWidth(Text, fs) : 0f;
        float iw = !string.IsNullOrEmpty(Icon) ? 16f + (tw > 0 ? 5f : 0f) : 0f;
        float x = Bounds.X + (Bounds.W - (tw + iw)) * 0.5f;
        float cy = Bounds.Center.Y;
        if (!string.IsNullOrEmpty(Icon)) { p.DrawIcon(Icon, x, cy - 8f, 16f, fg); x += iw; }
        if (tw > 0f) p.Text(Text, x, p.TextCenterY(cy, fs), fg, fs);
    }

    public override void OnClick(PointerEvent e)
    {
        if (!IsEnabled) return;
        Clicked?.Invoke();
        e.Handle();
    }

    public override void OnKeyDown(KeyEvent e)
    {
        if (!IsEnabled || !IsFocused) return;
        if (e.Key == UiKey.Space || e.Key == UiKey.Enter) { Clicked?.Invoke(); e.Handle(); }
    }
}

/// <summary>Square icon button (toolbar / title-row actions); optional toggled state paints an accent pill.</summary>
public class IconButton : Widget
{
    public string Icon { get; set; } = "";
    public float IconSize { get; set; } = 15f;
    public bool Toggled { get; set; }
    public UiColor? Tint { get; set; }
    public Action Clicked { get; set; }
    private float _hoverT;

    public IconButton() { }
    public IconButton(string icon, Action onClick = null, bool toggled = false) { Icon = icon; Clicked = onClick; Toggled = toggled; }
    public IconButton BindToggled(Func<bool> toggled) { AddBinding(() => { bool v = toggled(); if (v != Toggled) Toggled = v; }); return this; }
    public IconButton BindEnabled(Func<bool> enabled) { AddBinding(() => { bool v = enabled(); if (IsEnabled != v) IsEnabled = v; }); return this; }

    public override void OnTick(float dt) => _hoverT = Anim.Approach(_hoverT, (IsHovered || IsFocused) && IsEnabled ? 1f : 0f, dt, 18f);

    protected override Vector2 MeasureCore(BoxConstraints c) => new(26f, 24f);

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float r = MathF.Max(2f, t.CornerRadius - 2f);
        UiColor fg = Toggled ? t.Accent : (Tint ?? t.Text);
        if (!IsEnabled) fg = t.TextDisabled;
        if (Toggled) p.FillRect(Bounds, t.AccentSoft, r);
        if (_hoverT > 0.01f && IsEnabled) p.FillRect(Bounds, t.Hover.WithAlpha(t.Hover.A * _hoverT), r);
        if (Toggled) p.StrokeRect(Bounds, t.Accent, 1f, r);
        else if (IsPressed) p.FillRect(Bounds, t.Pressed, r);
        float s = MathF.Min(IconSize, MathF.Min(Bounds.W, Bounds.H) - 4f);
        p.DrawIcon(Icon, Bounds.X + (Bounds.W - s) * 0.5f, Bounds.Y + (Bounds.H - s) * 0.5f, s, fg);
    }

    public override void OnClick(PointerEvent e) { if (!IsEnabled) return; Clicked?.Invoke(); e.Handle(); }
}

/// <summary>Checkbox with label; toggles on click or Space/Enter; supports pull binding with <see cref="BindChecked"/>.</summary>
public class Checkbox : Widget
{
    public bool Checked { get; set; }
    public string Text { get; set; } = "";
    public float FontSize { get; set; }
    public Action<bool> Changed { get; set; }
    private Action<bool> _apply;

    public Checkbox() { Focusable = true; }
    public Checkbox(string text, bool isChecked, Action<bool> changed = null) : this() { Text = text; Checked = isChecked; Changed = changed; }

    public Checkbox BindChecked(Func<bool> get, Action<bool> set)
    {
        _apply = set;
        AddBinding(() => { bool v = get(); if (v != Checked) Checked = v; });
        return this;
    }

    public void Toggle() { Checked = !Checked; Changed?.Invoke(Checked); _apply?.Invoke(Checked); }

    private float Size => ControlMetrics.TextSize(this, FontSize);

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; float fs = Size;
        float tw = p != null && Text.Length > 0 ? p.TextWidth(Text, fs) : 0f;
        float lh = p != null ? p.LineHeight(fs) : fs * 1.3f;
        return new Vector2(18f + (tw > 0 ? 6f + tw : 0f), MathF.Max(22f, lh + 2f));
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float cy = Bounds.Center.Y;
        var box = new UiRect(Bounds.X + 1f, cy - 7.5f, 15f, 15f);
        UiColor fill = Checked ? (IsEnabled ? t.Accent : t.TextDisabled) : t.InputBg;
        p.FillRect(box, fill, 3f);
        p.StrokeRect(box, Checked ? fill : (IsHovered && IsEnabled ? t.BorderStrong : t.InputBorder), 1f, 3f);
        if (Checked) p.DrawIcon("check", box.X + 1.5f, box.Y + 1.5f, 12f, t.InkOn(t.Accent));
        if (Text.Length > 0)
        {
            float fs = Size;
            p.Label(Text, box.Right + 6f, p.TextCenterY(cy, fs), MathF.Max(0f, Bounds.Right - box.Right - 6f), IsEnabled ? t.Text : t.TextDisabled, fs);
        }
    }

    public override void OnClick(PointerEvent e) { if (!IsEnabled) return; Toggle(); e.Handle(); }
    public override void OnKeyDown(KeyEvent e)
    {
        if (!IsEnabled || !IsFocused) return;
        if (e.Key == UiKey.Space || e.Key == UiKey.Enter) { Toggle(); e.Handle(); }
    }
}

/// <summary>Horizontal value slider: optional label (left), track + fill + knob, formatted value text (right). Drag with pointer capture.</summary>
public class Slider : Widget
{
    public float Value { get; set; }
    public float Min { get; set; }
    public float Max { get; set; } = 1f;
    public string Format { get; set; } = "0.00";
    public string Label { get; set; } = "";
    public float LabelWidth { get; set; } = 78f;
    public Action<float> Changed { get; set; }
    private Action<float> _apply;
    private bool _dragging;

    public Slider() { }
    public Slider(string label, float value, float min, float max, Action<float> changed = null, float labelWidth = 78f) { Label = label ?? ""; Value = value; Min = min; Max = max; Changed = changed; LabelWidth = labelWidth; }

    public Slider BindValue(Func<float> get, Action<float> set)
    {
        _apply = set;
        AddBinding(() => { if (_dragging) return; float v = get(); if (MathF.Abs(v - Value) > 1e-5f) Value = v; });
        return this;
    }

    private float LabelW => Label.Length > 0 ? LabelWidth : 0f;
    private float ValW => 46f;
    private float TrackX0 => ContentRect.X + LabelW;
    private float TrackW => MathF.Max(1f, ContentRect.Right - TrackX0 - ValW);

    private void SetFromX(float x)
    {
        float t = Math.Clamp((x - TrackX0) / TrackW, 0f, 1f);
        float v = Min + (Max - Min) * t;
        Value = v; Changed?.Invoke(v); _apply?.Invoke(v);
    }

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; float fs = p != null ? MathF.Max(11f, (Ui?.Theme.SmallFontSize ?? 13f)) : 13f;
        float lh = p != null ? p.LineHeight(fs) : 16f;
        return new Vector2(LabelW + 110f + ValW, MathF.Max(26f, lh + 10f));
    }

    public override void OnPointerPressed(PointerEvent e)
    {
        if (!IsEnabled || e.Button != UiMouseButton.Left) return;
        if (e.Position.X >= TrackX0 - 4f && e.Position.X <= TrackX0 + TrackW + 4f)
        {
            _dragging = true; CapturePointer(); SetFromX(e.Position.X); e.Handle();
        }
    }

    public override void OnPointerMove(PointerEvent e) { if (_dragging && IsEnabled) SetFromX(e.Position.X); }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (_dragging && e.Button == UiMouseButton.Left) { _dragging = false; ReleasePointer(); }
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float cy = Bounds.Center.Y;
        float small = t.SmallFontSize;
        if (Label.Length > 0) p.Label(Label, ContentRect.X, p.TextCenterY(cy, small), LabelW - 6f, IsEnabled ? t.TextDim : t.TextDisabled, small);
        float t01 = Max > Min ? Math.Clamp((Value - Min) / (Max - Min), 0f, 1f) : 0f;
        float trackH = 4f;
        var track = new UiRect(TrackX0, cy - trackH * 0.5f, TrackW, trackH);
        p.FillRect(track, t.InputBg, trackH * 0.5f);
        p.FillRect(new UiRect(track.X, track.Y, TrackW * t01, trackH), IsEnabled ? t.Accent : t.TextDisabled, trackH * 0.5f);
        float kx = TrackX0 + TrackW * t01;
        float kr = _dragging ? 7f : (IsHovered ? 6.5f : 6f);
        p.Circle(kx, cy, kr, IsEnabled ? t.Text : t.TextDisabled);
        if (IsEnabled) p.Circle(kx, cy, kr - 2.5f, t.Accent);
        string val = Value.ToString(Format, CultureInfo.InvariantCulture);
        p.Label(val, ContentRect.Right - ValW + 4f, p.TextCenterY(cy, small - 1f), ValW - 4f, t.TextDim, small - 1f, false, true, 2);
    }
}

/// <summary>Slim determinate progress bar.</summary>
public class ProgressBar : Widget
{
    public float Value01 { get; set; }
    public UiColor? Color { get; set; }

    protected override Vector2 MeasureCore(BoxConstraints c) => new(80f, 6f);

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float r = MathF.Min(Bounds.H, Bounds.W) * 0.5f;
        p.FillRect(Bounds, t.InputBg, r);
        float w = Bounds.W * Math.Clamp(Value01, 0f, 1f);
        if (w > 0.5f) p.FillRect(new UiRect(Bounds.X, Bounds.Y, w, Bounds.H), Color ?? t.Accent, r);
    }
}

/// <summary>
/// Single-line text field with full editing (caret, selection, undo, word navigation, clipboard, Esc revert, Enter
/// submit / blur, horizontal scroll keeping the caret visible). Focus acquisition enters edit mode.
/// </summary>
public class TextField : Widget
{
    private readonly TextEdit _edit = new();
    private string _text = "";
    private string _beforeText = "";
    private float _scrollX;
    private bool _dragging;
    private Action<string> _apply;

    public string Placeholder { get; set; } = "";
    public bool Mono { get; set; }
    public float FontSize { get; set; }
    public Action<string> Submitted { get; set; }
    public Action<string> Changed { get; set; }
    public override bool IsEditing => IsFocused;

    public TextField() { Focusable = true; ClipChildren = true; }
    public TextField(string text = "", Action<string> onSubmit = null) : this() { _text = text ?? ""; Submitted = onSubmit; }

    public string Text
    {
        get => _text;
        set
        {
            if (IsFocused) return;
            var v = value ?? "";
            if (v == _text) return;
            _text = v; _edit.SetText(v); InvalidateLayout();
        }
    }

    public string EditingText => _edit.Text;

    public TextField BindText(Func<string> get, Action<string> set)
    {
        _apply = set;
        AddBinding(() => { if (IsFocused) return; var v = get() ?? ""; if (v != _text) { _text = v; _edit.SetText(v); InvalidateLayout(); } });
        return this;
    }

    private float Size => ControlMetrics.TextSize(this, FontSize);

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; float fs = Size;
        float tw = p != null ? p.TextWidth(string.IsNullOrEmpty(_text) ? Placeholder : _text, fs, false, Mono) : 80f;
        float lh = p != null ? p.LineHeight(fs, false, Mono) : fs * 1.3f;
        return new Vector2(MathF.Max(60f, tw + 14f), MathF.Max(26f, lh + 10f));
    }

    private float XOfIndex(int index, UiPainter p)
    {
        var font = p.Font(Size, false, Mono);
        return ContentRect.X + 5f - _scrollX + font.Measure(_edit.Text, 0, Math.Clamp(index, 0, _edit.Text.Length));
    }

    private int IndexAtX(float x, UiPainter p)
    {
        var font = p.Font(Size, false, Mono);
        float local = x - (ContentRect.X + 5f - _scrollX);
        if (local <= 0f) return 0;
        float acc = 0f; int best = 0; float bestDist = float.MaxValue;
        for (int i = 0; i <= _edit.Text.Length; i++)
        {
            float dist = MathF.Abs(acc - local);
            if (dist < bestDist) { bestDist = dist; best = i; }
            if (i < _edit.Text.Length) acc += font.Measure(_edit.Text, i, 1);
        }
        return best;
    }

    public override void OnFocusChanged(bool focused)
    {
        if (focused)
        {
            _beforeText = _text;
            _edit.BeginEdit(_text);
            _scrollX = 0f;
        }
        else
        {
            _text = _edit.Text; _edit.SetText(_text); _dragging = false;
        }
    }

    private void ApplyLive() { _text = _edit.Text; Changed?.Invoke(_text); _apply?.Invoke(_text); }

    private void Submit()
    {
        _text = _edit.Text; Submitted?.Invoke(_text); _apply?.Invoke(_text);
        if (IsFocused) Ui?.FocusWidget(null);
    }

    private void Cancel()
    {
        _edit.SetText(_beforeText); _text = _beforeText; _apply?.Invoke(_beforeText);
        if (IsFocused) Ui?.FocusWidget(null);
    }

    public void FocusAndSelectAll() { Focus(); _edit.SelectAll(); }

    public override void OnPointerPressed(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        _dragging = true; CapturePointer();
        if (Runtime != null)
        {
            int idx = IndexAtX(e.Position.X, Runtime.Painter);
            _edit.SetCaret(idx, e.HasShift);
        }
        e.Handle();
    }

    public override void OnPointerMove(PointerEvent e)
    {
        if (!_dragging || Runtime == null) return;
        _edit.SetCaret(IndexAtX(e.Position.X, Runtime.Painter), true);
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (_dragging && e.Button == UiMouseButton.Left) { _dragging = false; ReleasePointer(); }
    }

    public override void OnDoubleClick(PointerEvent e) { _edit.SelectAll(); e.Handle(); }

    public override void OnTextInput(TextInputEvent e)
    {
        if (!IsFocused || !IsEnabled) return;
        var text = (e.Text ?? "").Replace("\r", "").Replace("\n", "").Replace("\t", " ");
        if (text.Length == 0) return;
        _edit.Insert(text); ApplyLive(); e.Handle();
    }

    public override void OnKeyDown(KeyEvent e)
    {
        if (!IsFocused || !IsEnabled) return;
        bool shift = e.HasShift, ctrl = e.HasCtrl;
        switch (e.Key)
        {
            case UiKey.Left: _edit.Move(-1, shift, ctrl); break;
            case UiKey.Right: _edit.Move(1, shift, ctrl); break;
            case UiKey.Home: _edit.MoveTo(0, shift); break;
            case UiKey.End: _edit.MoveTo(_edit.Text.Length, shift); break;
            case UiKey.Backspace:
                if (ctrl) _edit.DeleteWordBackward(); else _edit.Backspace();
                ApplyLive(); break;
            case UiKey.Delete: _edit.Delete(); ApplyLive(); break;
            case UiKey.A when ctrl: _edit.SelectAll(); break;
            case UiKey.C when ctrl: if (_edit.HasSelection) Ui?.SetClipboardText(_edit.SelectedText); break;
            case UiKey.X when ctrl:
                if (_edit.HasSelection) { Ui?.SetClipboardText(_edit.SelectedText); _edit.Replace(_edit.SelStart, _edit.SelEnd - _edit.SelStart, ""); ApplyLive(); }
                break;
            case UiKey.V when ctrl:
                { var clip = Ui?.GetClipboard() ?? ""; clip = clip.Replace("\r", "").Replace("\n", ""); if (clip.Length > 0) { _edit.Insert(clip); ApplyLive(); } }
                break;
            case UiKey.Z when ctrl: if (_edit.Undo()) ApplyLive(); break;
            case UiKey.Enter: Submit(); break;
            case UiKey.Escape: Cancel(); break;
            case UiKey.Tab: return; // let runtime move focus (blur commits)
        }
        e.Handle();
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float r = MathF.Max(2f, t.CornerRadius - 1f);
        p.FillRect(Bounds, t.InputBg, r);
        p.StrokeRect(Bounds, IsFocused ? t.InputFocus : (IsHovered && IsEnabled ? t.BorderStrong : t.InputBorder), IsFocused ? 1.5f : 1f, r);
        var cr = ContentRect;
        if (cr.W <= 2f) return;
        float fs = Size;
        var font = p.Font(fs, false, Mono);
        float lineH = font.LineHeight;
        float ty = cr.Center.Y - lineH * 0.5f;
        if (IsFocused)
        {
            // caret visibility -> horizontal scroll
            float avail = MathF.Max(1f, cr.W - 10f);
            float caretOff = font.Measure(_edit.Text, 0, _edit.Caret);
            if (caretOff - _scrollX > avail) _scrollX = caretOff - avail;
            if (caretOff - _scrollX < 0f) _scrollX = caretOff;
            _scrollX = MathF.Max(0f, _scrollX);
            p.PushClip(cr);
            float x0 = cr.X + 5f - _scrollX;
            if (_edit.HasSelection)
            {
                float sx0 = x0 + font.Measure(_edit.Text, 0, _edit.SelStart), sx1 = x0 + font.Measure(_edit.Text, 0, _edit.SelEnd);
                p.FillRect(new UiRect(sx0, cr.Center.Y - lineH * 0.5f, MathF.Max(1f, sx1 - sx0), lineH), t.Selection, 2f);
            }
            p.Text(_edit.Text, x0, ty, t.Text, fs, false, Mono);
            float cx = x0 + caretOff;
            p.FillRect(new UiRect(cx, cr.Center.Y - lineH * 0.5f + 1f, 1.4f, lineH - 2f), t.Accent, 0.7f);
            p.PopClip();
        }
        else if (_text.Length == 0 && Placeholder.Length > 0)
        {
            p.Label(Placeholder, cr.X + 5f, ty, MathF.Max(0f, cr.W - 10f), t.TextDisabled, fs, false, Mono);
        }
        else
        {
            p.Label(_text, cr.X + 5f, ty, MathF.Max(0f, cr.W - 10f), IsEnabled ? t.Text : t.TextDisabled, fs, false, Mono);
        }
    }
}

/// <summary>
/// Numeric field: drag horizontally to scrub the value (Shift ×0.1, Ctrl ×5), click without dragging to enter text
/// editing (Ctrl+A, type, Enter commit, Esc revert).</summary>
public class NumericField : Widget
{
    private readonly TextEdit _edit = new();
    private float _value;
    private bool _editing, _pressActive, _dragging, _suppressClick;
    private Vector2 _pressPos;
    private float _pressValue;
    private Action<float> _apply;

    public float Value { get => _value; set { if (MathF.Abs(value - _value) < 1e-9f) return; _value = value; } }
    public float Speed { get; set; } = 1f;
    public float Min { get; set; } = float.NegativeInfinity;
    public float Max { get; set; } = float.PositiveInfinity;
    public string Format { get; set; } = "0.##";
    public string Prefix { get; set; } = "";
    public UiColor? PrefixColor { get; set; }
    public bool Mono { get; set; } = true;
    public float FontSize { get; set; }
    public Action<float> Changed { get; set; }
    public override bool IsEditing => _editing;

    public NumericField() { Focusable = true; ClipChildren = true; }
    public NumericField(float value, Action<float> changed = null, float speed = 1f, float min = float.NegativeInfinity, float max = float.PositiveInfinity, string format = "0.##") : this()
    { _value = value; Changed = changed; Speed = speed; Min = min; Max = max; Format = format ?? "0.##"; }

    public NumericField BindValue(Func<float> get, Action<float> set)
    {
        _apply = set;
        AddBinding(() => { if (_editing || _dragging) return; float v = get(); if (MathF.Abs(v - _value) > 1e-5f) _value = v; });
        return this;
    }

    private float Size => ControlMetrics.TextSize(this, FontSize);
    private string Formatted => _value.ToString(Format, CultureInfo.InvariantCulture);

    private void SetValue(float v)
    {
        v = Math.Clamp(v, Min, Max);
        if (MathF.Abs(v - _value) < 1e-7f) return;
        _value = v; Changed?.Invoke(v); _apply?.Invoke(v);
    }

    private void EnterEdit()
    {
        _editing = true; _edit.BeginEdit(Formatted);
        if (!IsFocused) Focus();
    }

    private void CommitEdit()
    {
        if (!_editing) return;
        string s = _edit.Text.Trim();
        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)) SetValue(parsed);
        _editing = false;
    }

    private void CancelEdit() { _editing = false; }

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; float fs = Size;
        float lh = p != null ? p.LineHeight(fs, false, Mono) : fs * 1.3f;
        return new Vector2(80f, MathF.Max(26f, lh + 8f));
    }

    public override void OnFocusChanged(bool focused)
    {
        if (!focused)
        {
            if (_editing) CommitEdit();
            _pressActive = false; _dragging = false;
        }
    }

    public override void OnPointerPressed(PointerEvent e)
    {
        if (!IsEnabled || e.Button != UiMouseButton.Left) return;
        if (_editing) CommitEdit();
        _pressActive = true; _dragging = false; _suppressClick = false;
        _pressPos = e.Position; _pressValue = _value;
        e.Handle();
    }

    public override void OnPointerMove(PointerEvent e)
    {
        if (!_pressActive || !_dragging && MathF.Abs(e.Position.X - _pressPos.X) <= 3f) return;
        if (!_dragging) { _dragging = true; _suppressClick = true; CapturePointer(); }
        float speed = Speed * (e.HasShift ? 0.1f : (e.HasCtrl ? 5f : 1f));
        SetValue(_pressValue + (e.Position.X - _pressPos.X) * speed);
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left || !_pressActive) return;
        _pressActive = false;
        if (_dragging) { _dragging = false; ReleasePointer(); }
    }

    public override void OnClick(PointerEvent e)
    {
        if (!IsEnabled || _dragging || _editing) return;
        if (_suppressClick) { _suppressClick = false; e.Handle(); return; }
        EnterEdit(); e.Handle();
    }

    public override void OnTextInput(TextInputEvent e)
    {
        if (!_editing || !IsEnabled) return;
        var text = (e.Text ?? "").Replace("\r", "").Replace("\n", "");
        if (text.Length == 0) return;
        _edit.Insert(text); e.Handle();
    }

    public override void OnKeyDown(KeyEvent e)
    {
        if (!_editing || !IsEnabled) return;
        bool shift = e.HasShift, ctrl = e.HasCtrl;
        switch (e.Key)
        {
            case UiKey.Left: _edit.Move(-1, shift, ctrl); break;
            case UiKey.Right: _edit.Move(1, shift, ctrl); break;
            case UiKey.Home: _edit.MoveTo(0, shift); break;
            case UiKey.End: _edit.MoveTo(_edit.Text.Length, shift); break;
            case UiKey.Backspace: _edit.Backspace(); break;
            case UiKey.Delete: _edit.Delete(); break;
            case UiKey.A when ctrl: _edit.SelectAll(); break;
            case UiKey.C when ctrl: if (_edit.HasSelection) Ui?.SetClipboardText(_edit.SelectedText); break;
            case UiKey.X when ctrl: if (_edit.HasSelection) { Ui?.SetClipboardText(_edit.SelectedText); _edit.Replace(_edit.SelStart, _edit.SelEnd - _edit.SelStart, ""); } break;
            case UiKey.V when ctrl: { var clip = (_edit.Text ?? ""); var cb = (Ui?.GetClipboard() ?? "").Replace("\r", "").Replace("\n", ""); if (cb.Length > 0) _edit.Insert(cb); break; }
            case UiKey.Enter: CommitEdit(); if (IsFocused) Ui?.FocusWidget(null); break;
            case UiKey.Escape: CancelEdit(); if (IsFocused) Ui?.FocusWidget(null); break;
            case UiKey.Tab: return;
        }
        e.Handle();
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float r = MathF.Max(2f, t.CornerRadius - 1f);
        UiColor bg = _dragging ? t.AccentSoft : t.InputBg;
        p.FillRect(Bounds, bg, r);
        p.StrokeRect(Bounds, _editing || IsFocused && _editing ? t.InputFocus : (_dragging ? t.Accent : (IsHovered && IsEnabled ? t.BorderStrong : t.BorderSoft)), _editing ? 1.5f : 1f, r);
        var cr = ContentRect;
        if (cr.W <= 2f) return;
        float fs = Size;
        var font = p.Font(fs, false, Mono);
        float lineH = font.LineHeight;
        float ty = cr.Center.Y - lineH * 0.5f;
        float px = cr.X + 5f;
        if (Prefix.Length > 0)
        {
            var pc = PrefixColor ?? t.TextDim;
            p.Text(Prefix, px, ty, IsEnabled ? pc : t.TextDisabled, fs, false, Mono);
            px += font.Measure(Prefix) + 3f;
        }
        float avail = MathF.Max(1f, cr.Right - 5f - px);
        if (_editing)
        {
            float caretOff = font.Measure(_edit.Text, 0, _edit.Caret);
            float scroll = MathF.Max(0f, caretOff - avail);
            p.PushClip(new UiRect(px, cr.Y, avail, cr.H));
            float x0 = px - scroll;
            if (_edit.HasSelection)
            {
                float sx0 = x0 + font.Measure(_edit.Text, 0, _edit.SelStart), sx1 = x0 + font.Measure(_edit.Text, 0, _edit.SelEnd);
                p.FillRect(new UiRect(sx0, cr.Center.Y - lineH * 0.5f, MathF.Max(1f, sx1 - sx0), lineH), t.Selection, 2f);
            }
            p.Text(_edit.Text, x0, ty, t.Text, fs, false, Mono);
            p.FillRect(new UiRect(x0 + caretOff, cr.Center.Y - lineH * 0.5f + 1f, 1.4f, lineH - 2f), t.Accent, 0.7f);
            p.PopClip();
        }
        else
        {
            p.Label(Formatted, px, ty, avail, IsEnabled ? t.Text : t.TextDisabled, fs, false, Mono);
        }
    }
}

/// <summary>Combo box: click opens a popup option list (OverlayService) with flip/clamp/scroll; items are exposed as <c>Name.item.N</c>.</summary>
public class Dropdown : Widget
{
    private IReadOnlyList<string> _options = Array.Empty<string>();
    private int _selectedIndex = -1;
    private OverlayHandle _popup;
    private Action<int> _apply;

    public IReadOnlyList<string> Options => _options;
    public int SelectedIndex { get => _selectedIndex; set { int v = Options.Count == 0 ? -1 : Math.Clamp(value, -1, Options.Count - 1); _selectedIndex = v; } }
    public string Placeholder { get; set; } = "Select…";
    public float ItemHeight { get; set; } = 26f;
    public float PopupMaxHeight { get; set; } = 240f;
    public float FontSize { get; set; }
    public Action<int> Changed { get; set; }
    public bool IsOpen => _popup != null && _popup.IsOpen;

    public Dropdown() { }
    public Dropdown(IEnumerable<string> options, int selected = -1, Action<int> changed = null) { _options = options?.ToArray() ?? Array.Empty<string>(); _selectedIndex = selected; Changed = changed; }

    public Dropdown BindSelected(Func<int> get, Action<int> set)
    {
        _apply = set;
        AddBinding(() => { if (IsOpen) return; int v = get(); if (v != _selectedIndex) _selectedIndex = v; });
        return this;
    }

    public void SetOptions(IEnumerable<string> options) { _options = options?.ToArray() ?? Array.Empty<string>(); }

    private float Size => ControlMetrics.TextSize(this, FontSize);

    private void OpenPopup()
    {
        if (Runtime == null || Options.Count == 0) return;
        var popup = new DropdownPopup(this);
        _popup = Runtime.Overlay.Show(popup, new OverlayOptions
        {
            Kind = OverlayKind.Dismissable, AnchorRect = Bounds, MatchAnchorWidth = true, Gap = 2f, Flip = true, ClampToViewport = true,
            Closed = () => { _popup = null; }
        });
    }

    private void ClosePopup() { _popup?.Close(); _popup = null; }

    internal void SelectItem(int index, bool close)
    {
        if (index >= 0 && index < Options.Count)
        {
            _selectedIndex = index; Changed?.Invoke(index); _apply?.Invoke(index);
        }
        if (close) ClosePopup();
    }

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; float fs = Size;
        float lh = p != null ? p.LineHeight(fs) : fs * 1.3f;
        return new Vector2(110f, MathF.Max(27f, lh + 10f));
    }

    public override void OnClick(PointerEvent e)
    {
        if (!IsEnabled) return;
        if (IsOpen) ClosePopup(); else OpenPopup();
        e.Handle();
    }

    public override void OnKeyDown(KeyEvent e)
    {
        if (!IsEnabled || !IsFocused) return;
        if (e.Key == UiKey.Down) { SelectedIndex = Math.Min(Options.Count - 1, _selectedIndex + 1); SelectItem(SelectedIndex, false); e.Handle(); }
        else if (e.Key == UiKey.Up) { SelectedIndex = Math.Max(0, _selectedIndex - 1); SelectItem(SelectedIndex, false); e.Handle(); }
        else if (e.Key == UiKey.Enter || e.Key == UiKey.Space) { if (!IsOpen) OpenPopup(); else ClosePopup(); e.Handle(); }
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = ControlMetrics.ThemeOf(this);
        float r = MathF.Max(2f, t.CornerRadius - 1f);
        p.FillRect(Bounds, t.InputBg, r);
        p.StrokeRect(Bounds, IsOpen ? t.InputFocus : (IsHovered && IsEnabled ? t.BorderStrong : t.InputBorder), 1f, r);
        float fs = Size;
        string text = _selectedIndex >= 0 && _selectedIndex < Options.Count ? Options[_selectedIndex] : Placeholder;
        bool placeholder = !(_selectedIndex >= 0 && _selectedIndex < Options.Count);
        p.Label(text, ContentRect.X + 8f, p.TextCenterY(Bounds.Center.Y, fs), MathF.Max(0f, ContentRect.W - 34f), IsEnabled ? (placeholder ? t.TextDisabled : t.Text) : t.TextDisabled, fs);
        p.DrawIcon("chevron-down", Bounds.Right - 24f, Bounds.Center.Y - 7f, 14f, t.TextDim);
    }
}

/// <summary>Popup option list owned by a <see cref="Dropdown"/>: draws rows, publishes <c>owner.ItemName.item.N</c> regions, supports wheel scroll.</summary>
internal sealed class DropdownPopup : Widget
{
    private readonly Dropdown _owner;
    private float _scroll;

    public DropdownPopup(Dropdown owner) { _owner = owner; Name = string.IsNullOrEmpty(owner.Name) ? "dropdown.popup" : owner.Name + ".popup"; }

    private int Count => _owner.Options.Count;
    private float RowH => _owner.ItemHeight;
    private float ContentH => Count * RowH + 8f;
    private float MaxScroll => MathF.Max(0f, ContentH - Bounds.H);

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        float w = MathF.Max(120f, (Runtime?.Painter.TextWidth(Longest(), _owner.Ui?.Theme.BaseFontSize - 2 ?? 14f) ?? 80f) + 24f);
        float h = MathF.Min(ContentH, MathF.Min(_owner.PopupMaxHeight, c.MaxHeight));
        return new Vector2(w, MathF.Max(RowH + 8f, h));
    }

    private string Longest() { string best = ""; foreach (var o in _owner.Options) if (o != null && o.Length > best.Length) best = o; return best; }

    private int RowAt(Vector2 pos)
    {
        if (!Bounds.Contains(pos)) return -1;
        float y = pos.Y - (Bounds.Y + 4f) + _scroll;
        if (y < 0f || y >= Count * RowH) return -1;
        return (int)(y / RowH);
    }

    public override void OnPointerWheel(WheelEvent e)
    {
        if (MaxScroll <= 0.5f) return;
        _scroll = Math.Clamp(_scroll - e.DeltaY * 42f, 0f, MaxScroll);
        e.Handle();
    }

    public override void OnClick(PointerEvent e)
    {
        int idx = RowAt(e.Position);
        if (idx >= 0) { _owner.SelectItem(idx, true); e.Handle(); }
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = _owner.Ui?.Theme ?? UiTheme.Graphite();
        float r = t.CornerRadius + 1f;
        p.Shadow(new UiRect(Bounds.X, Bounds.Y + 2f, Bounds.W, Bounds.H), r, 14f, 0.55f);
        p.FillRect(Bounds, t.PopupBg, r);
        p.StrokeRect(Bounds, t.BorderStrong, 1f, r);
        p.PushClip(Bounds);
        var pointer = _owner.Ui?.PointerPosition ?? new Vector2(-1, -1);
        int hovered = RowAt(pointer);
        float fs = MathF.Max(11f, t.BaseFontSize - 2f);
        var font = p.Font(fs);
        float lineH = font.LineHeight;
        string prefix = _owner.Name + ".item.";
        float viewTop = Bounds.Y + 4f;
        float viewBottom = Bounds.Bottom - 4f;
        for (int i = 0; i < Count; i++)
        {
            float y = viewTop + i * RowH - _scroll;
            if (y + RowH < viewTop - 1f || y > viewBottom + 1f) continue;
            var row = new UiRect(Bounds.X + 4f, y, Bounds.W - 8f, RowH);
            if (i == hovered) p.FillRect(row, t.Hover, MathF.Max(2f, t.CornerRadius - 2f));
            else if (i == _owner.SelectedIndex) p.FillRect(row, t.SelectionSoft, MathF.Max(2f, t.CornerRadius - 2f));
            p.Label(_owner.Options[i] ?? "", row.X + 8f, y + (RowH - lineH) * 0.5f, row.W - 16f, t.Text, fs);
            if (i == _owner.SelectedIndex) p.DrawIcon("check", row.Right - 20f, y + RowH * 0.5f - 7f, 14f, t.Accent);
            PublishRegion(prefix + i, row);
        }
        p.PopClip();
    }
}
