using System.Globalization;
using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

public enum ButtonVariant { Default, Primary, Danger, Flat }
public enum ToggleStyle { Switch, Checkbox }

internal sealed class TextEditState
{
    public bool Editing;
    public string Text = "";
    public string Original = "";
    public int Caret, Anchor;
    public float ScrollX;
}

internal sealed class NumericEditState
{
    public bool Editing;
    public string Text = "";
    public int Caret, Anchor;
    public float ScrollX;
    public float Original;
    public float DragBase;
}

// Built-in widgets composed from the public builder API. State lives in element storage, values are read through
// getter/setter delegates and painted in the paint pass (so a change made by a callback is visible the same frame).
public sealed partial class PaperUi
{
    private const float DragThreshold = 4f;

    internal static string FormatNumber(float value, string format)
        => value.ToString(string.IsNullOrEmpty(format) ? "0.###" : format, CultureInfo.InvariantCulture);

    private static bool TryParseNumber(string text, out float value)
        => float.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !float.IsNaN(value) && !float.IsInfinity(value);

    private static float Ease(float t) => UiEasingFunctions.Evaluate(UiEasing.CubicOut, Math.Clamp(t, 0f, 1f));

    private static int CaretFromPointerX(IUiFont font, string text, float pointerX, float scrollX, float textLeft)
    {
        float target = pointerX - textLeft + scrollX;
        if (target <= 0f) return 0;
        float prev = 0f;
        for (int i = 1; i <= text.Length; i++)
        {
            float w = font.Measure(text, 0, i);
            if (target < (prev + w) * 0.5f) return i - 1;
            prev = w;
        }
        return text.Length;
    }

    // ================================================================ labels & layout helpers
    public UiBuilder Label(string id, string text, float fontSize = 0f, UiColor? color = null, bool bold = false, bool mono = false, bool dim = false)
        => Box(id).Text(text).FontSize(fontSize > 0f ? fontSize : Theme.FontSmall + 0.5f).TextColor(color ?? (dim ? Theme.TextDim : Theme.Text)).Bold(bold).Mono(mono).IsNotInteractable();

    public UiBuilder Separator(string id, float verticalMargin = 3f)
        => Box(id).Height(1).Margin(0, verticalMargin).BackgroundColor(Theme.BorderSoft).IsNotInteractable();

    public UiBuilder Spacer(string id, float height = 1f)
        => Box(id).Width(UnitValue.Stretch()).Height(height).IsNotInteractable();

    // ================================================================ buttons
    /// <summary>Standard text button with optional leading icon. Click is delivered through <see cref="UiBuilder.OnClick"/> callbacks.</summary>
    public UiBuilder Button(string id, string label, Action onClick = null, ButtonVariant variant = ButtonVariant.Default, string icon = null, string tooltip = null, bool enabled = true, float height = 0f)
    {
        var t = Theme;
        float h = height > 0f ? height : 26f * Math.Clamp(t.Density, 0.9f, 1.25f);
        UiColor bg, hover, press, border, fg;
        switch (variant)
        {
            case ButtonVariant.Primary:
                bg = t.Accent; hover = t.AccentHover; press = t.Accent; border = t.Accent; fg = t.InkOn(t.Accent); break;
            case ButtonVariant.Danger:
                bg = t.Danger; hover = new UiColor(MathF.Min(1f, t.Danger.R + 0.08f), MathF.Min(1f, t.Danger.G + 0.08f), MathF.Min(1f, t.Danger.B + 0.08f), 1f); press = t.Danger; border = t.Danger; fg = t.InkOn(t.Danger); break;
            case ButtonVariant.Flat:
                bg = UiColor.Transparent; hover = t.Hover; press = t.Pressed; border = UiColor.Transparent; fg = t.Text; break;
            default:
                bg = t.ButtonBg; hover = t.ButtonHover; press = t.ButtonPressed; border = t.Border; fg = t.Text; break;
        }
        var b = Row(id).Height(h).Padding(12, 0).Gap(6).Rounded(t.CornerRadius).AlignItems(UiAlign.Center).JustifyContent(UiJustify.Center)
            .BackgroundColor(bg).BorderColor(border).BorderWidth(variant == ButtonVariant.Flat ? 0f : 1f).TextColor(fg)
            .Transition(UiProp.BackgroundColor, 0.09f).Transition(UiProp.BorderColor, 0.09f);
        b.Hovered.BackgroundColor(hover).End();
        b.Active.BackgroundColor(press).End();
        b.Focused.BorderColor(variant == ButtonVariant.Primary || variant == ButtonVariant.Danger ? fg : t.Accent).End();
        if (!enabled) { b.Disabled().Opacity(0.5f).IsNotInteractable(); }
        else if (onClick != null) b.OnClick(onClick);
        if (tooltip != null) b.Tooltip(tooltip);
        using (b.Enter())
        {
            if (!string.IsNullOrEmpty(icon)) Box("ic", 0).Size(14).Icon(icon, 14, fg).IsNotInteractable();
            if (!string.IsNullOrEmpty(label)) Box("lbl", 0).Text(label).FontSize(t.FontSmall + 0.5f).TextColor(fg).IsNotInteractable();
        }
        return b;
    }

    /// <summary>Square icon-only button (toolbar / title bar). Non-toggled buttons are flat; toggled ones show the accent pill.</summary>
    public UiBuilder IconButton(string id, string icon, Action onClick = null, bool toggled = false, bool enabled = true, UiColor? tint = null, float iconSize = 16f, string tooltip = null, float size = 26f)
    {
        var t = Theme;
        float s = size * Math.Clamp(t.Density, 0.9f, 1.25f);
        UiColor fg = toggled ? t.Accent : (tint ?? t.Text);
        UiColor bg = toggled ? t.AccentSoft : UiColor.Transparent;
        var b = Box(id).Size(s, s).Rounded(MathF.Max(2f, t.CornerRadius - 1f)).Icon(icon, iconSize, fg).BackgroundColor(bg).TextColor(fg)
            .Transition(UiProp.BackgroundColor, 0.09f);
        b.Hovered.BackgroundColor(toggled ? t.AccentSoft : t.Hover).End();
        b.Active.BackgroundColor(t.Pressed).End();
        if (toggled) b.Border(t.Accent, 1f);
        b.Focused.BorderColor(t.Accent).End();
        if (!enabled) { b.Disabled().Opacity(0.5f).IsNotInteractable(); }
        else if (onClick != null) b.OnClick(onClick);
        if (tooltip != null) b.Tooltip(tooltip);
        return b;
    }

    // ================================================================ toggle / checkbox
    /// <summary>Checkbox (default) or sliding switch bound to a boolean getter/setter. Click or Space toggles.</summary>
    public UiBuilder Checkbox(string id, Func<bool> get, Action<bool> set, string label = null, bool enabled = true, ToggleStyle style = ToggleStyle.Checkbox)
    {
        var t = Theme;
        var b = Row(id).Height(22).Gap(8).AlignItems(UiAlign.Center).Rounded(4).BackgroundColor(UiColor.Transparent);
        if (enabled)
        {
            b.Focusable();
            b.OnClick(() => set?.Invoke(!(get != null && get())));
            b.OnKeyPressed(k => { if (k.Key == UiKey.Space) set?.Invoke(!(get != null && get())); });
        }
        else b.Disabled().Opacity(0.55f).IsNotInteractable();
        using (b.Enter())
        {
            if (style == ToggleStyle.Switch)
            {
                Box("sw", 0).Size(30, 16).Rounded(8).IsNotInteractable().Draw((dl, r) =>
                {
                    bool on = get != null && get();
                    UiColor track = on ? t.Accent : t.ScrollThumb;
                    dl.DrawRect(r.X, r.Y, r.W, r.H, track, r.H * 0.5f);
                    float kd = r.H - 4f;
                    float kx = on ? r.Right - kd - 2f : r.X + 2f;
                    dl.DrawRect(kx, r.Y + 2f, kd, kd, UiColor.White, kd * 0.5f);
                });
            }
            else
            {
                bool value = get != null && get();
                var box = Box("box", 0).Size(15, 15).Rounded(3).BackgroundColor(value ? t.Accent : t.InputBg).BorderColor(value ? t.Accent : t.InputBorder).BorderWidth(1f).IsNotInteractable();
                if (value) box.Icon("check", 11, t.InkOn(t.Accent));
                if (b.IsHovered && enabled) box.BorderColor(t.Accent);
            }
            if (label != null) Box("lbl", 0).Text(label).FontSize(t.FontSmall + 0.5f).TextColor(t.Text).IsNotInteractable();
        }
        return b;
    }

    // ================================================================ slider
    /// <summary>Horizontal slider with optional left label and right-aligned value text. Press or drag on the track sets the value.</summary>
    public UiBuilder Slider(string id, Func<float> get, Action<float> set, float min, float max, string format = "0.##", string label = null, bool enabled = true, float labelWidth = 0f)
    {
        var t = Theme;
        float span = max - min;
        var b = Row(id).Height(24).Gap(8).AlignItems(UiAlign.Center);
        // track id/rect must be known in callbacks; create row first, then children in its scope
        float fs = t.FontSmall + 0.5f;
        float pad = 7f;
        float ValueAt(Vector2 p, UiRect r)
        {
            float usable = MathF.Max(1f, r.W - pad * 2f);
            float u = Math.Clamp((p.X - r.X - pad) / usable, 0f, 1f);
            return min + span * u;
        }
        using (b.Enter())
        {
            if (!string.IsNullOrEmpty(label))
                Box("label", 0).Text(label).FontSize(fs).TextColor(t.Text).Width(labelWidth > 0f ? labelWidth : 88f).IsNotInteractable();
            int trackId = 0;
            var track = Box("track", 0).Width(UnitValue.Stretch()).Height(20).Name(id + ".track");
            trackId = track.ElementId;
            if (!enabled) track.Opacity(0.45f).IsNotInteractable();
            else
            {
                track.Focusable();
                track.OnPress(ev => set?.Invoke(ValueAt(ev.PointerPos, ev.Rect)));
                track.OnDragStart(ev => set?.Invoke(ValueAt(ev.PointerPos, ev.Rect)));
                track.OnDragging(ev => set?.Invoke(ValueAt(ev.PointerPos, ev.Rect)));
            }
            track.Draw((dl, r) =>
            {
                float cy = r.Y + r.H * 0.5f;
                float v = get != null ? get() : min;
                float u = span > 0.00001f ? Math.Clamp((v - min) / span, 0f, 1f) : 0f;
                float x0 = r.X + pad, x1 = r.Right - pad, usable = MathF.Max(1f, x1 - x0);
                bool hover = enabled && IsElementHovered(trackId);
                float thickness = hover ? 5f : 4f;
                dl.DrawRect(x0, cy - thickness * 0.5f, usable, thickness, t.ScrollTrack, thickness * 0.5f);
                float fx = x0 + u * usable;
                if (fx > x0 + 0.5f) dl.DrawRect(x0, cy - thickness * 0.5f, fx - x0, thickness, enabled ? t.Accent : t.TextDisabled, thickness * 0.5f);
                float kd = hover ? 13f : 12f;
                dl.DrawRect(fx - kd * 0.5f, cy - kd * 0.5f, kd, kd, UiColor.White, kd * 0.5f);
                dl.DrawStroke(fx - kd * 0.5f, cy - kd * 0.5f, kd, kd, enabled ? t.Accent : t.TextDisabled, 1.5f, kd * 0.5f);
            });
            Box("val", 0).Width(44).Text(FormatNumber(get != null ? get() : min, format))
                .FontSize(fs - 0.5f).TextColor(t.TextDim).Alignment(UiTextAlignment.CenterRight).IsNotInteractable().Name(id + ".value");
        }
        return b;
    }

    // ================================================================ progress bar
    public UiBuilder ProgressBar(string id, float value01, UiColor? color = null, float height = 6f)
    {
        var t = Theme;
        float v = Math.Clamp(float.IsNaN(value01) ? 0f : value01, 0f, 1f);
        UiColor fill = color ?? t.Accent;
        float rad = MathF.Min(height * 0.5f, 4f);
        return Box(id).Height(height).Rounded(rad).BackgroundColor(t.ScrollTrack).IsNotInteractable()
            .Draw((dl, r) => { if (v > 0f) dl.DrawRect(r.X, r.Y, MathF.Max(height * 0.5f, r.W * v), r.H, fill, rad); });
    }

    // ================================================================ text field
    /// <summary>
    /// Single-line text input bound to a string getter/setter. Click focuses and starts editing, typing edits live
    /// (setter called on each change), Enter commits, Escape reverts, focus loss commits. Supports selection
    /// (Shift+arrows, Ctrl+A), clipboard (Ctrl+C/X/V), vertical caret placement by click.
    /// </summary>
    public UiBuilder TextField(string id, Func<string> get, Action<string> set, string placeholder = "", bool enabled = true, bool mono = false, float fontSize = 0f, Action<string> onSubmit = null)
    {
        var t = Theme;
        float fs = fontSize > 0f ? fontSize : t.FontSmall + 0.5f;
        string Get() => get != null ? (get() ?? "") : "";
        var b = Box(id).Height(24).Padding(8, 0).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(t.InputBg).BorderColor(t.InputBorder).BorderWidth(1f).TextColor(t.Text).Clip()
            .Transition(UiProp.BorderColor, 0.09f);
        b.Focused.BorderColor(t.InputFocus).End();
        if (!enabled)
        {
            var st0 = GetElementStorage<TextEditState>(b.ElementId, "edit", null);
            string shown = st0 != null && st0.Editing ? st0.Text : Get();
            b.Disabled().Opacity(0.55f).IsNotInteractable().Draw((dl, r) => PaintFieldText(dl, r, fs, mono, shown, placeholder, false, 0, 0, 0f, t.Text));
            return b;
        }
        b.Focusable();
        int eid = b.ElementId;
        var state = GetElementStorage<TextEditState>(eid, "edit", null);
        if (state == null) { state = new TextEditState(); SetElementStorage(eid, "edit", state); }
        if (!state.Editing) state.Text = Get();
        if (state.Editing) IsEditing = true;

        var font = Fonts.Get(fs, false, mono);
        const float inset = 7f;

        void Commit() { if (!state.Editing) return; state.Editing = false; state.Anchor = state.Caret = state.Text.Length; set?.Invoke(state.Text); }
        void Begin(int caret)
        {
            state.Editing = true; state.Text = Get(); state.Original = state.Text;
            state.Caret = state.Anchor = Math.Clamp(caret < 0 ? state.Text.Length : caret, 0, state.Text.Length);
            state.ScrollX = 0f; IsEditing = true;
        }
        bool HasSelection() => state.Caret != state.Anchor;
        void DeleteSelection()
        {
            if (!HasSelection()) return;
            int a = Math.Min(state.Caret, state.Anchor), c = Math.Max(state.Caret, state.Anchor);
            state.Text = state.Text.Remove(a, c - a); state.Caret = state.Anchor = a;
        }
        void ClampCaret() { state.Caret = Math.Clamp(state.Caret, 0, state.Text.Length); state.Anchor = Math.Clamp(state.Anchor, 0, state.Text.Length); }

        b.OnFocusChange(e =>
        {
            if (e.Focused) { if (!state.Editing) Begin(state.Text.Length); }
            else Commit();
        });
        b.OnClick(ev =>
        {
            if (!state.Editing) Begin(state.Text.Length);
            int caret = CaretFromPointerX(font, state.Text, ev.PointerPos.X, state.ScrollX, ev.Rect.X + inset);
            state.Caret = state.Anchor = caret;
        });
        b.OnDoubleClick(() => { if (state.Editing) { state.Anchor = 0; state.Caret = state.Text.Length; } });
        b.OnKeyPressed(ev =>
        {
            if (!state.Editing) { if (ev.Key == UiKey.Escape) return; Begin(state.Text.Length); }
            bool changed = false;
            switch (ev.Key)
            {
                case UiKey.Backspace:
                    if (HasSelection()) DeleteSelection();
                    else if (state.Caret > 0) { state.Text = state.Text.Remove(state.Caret - 1, 1); state.Caret--; state.Anchor = state.Caret; }
                    changed = true; break;
                case UiKey.Delete:
                    if (HasSelection()) DeleteSelection();
                    else if (state.Caret < state.Text.Length) state.Text = state.Text.Remove(state.Caret, 1);
                    changed = true; break;
                case UiKey.Left: if (state.Caret > 0) state.Caret--; if (!ShiftDown) state.Anchor = state.Caret; break;
                case UiKey.Right: if (state.Caret < state.Text.Length) state.Caret++; if (!ShiftDown) state.Anchor = state.Caret; break;
                case UiKey.Home: state.Caret = 0; if (!ShiftDown) state.Anchor = 0; break;
                case UiKey.End: state.Caret = state.Text.Length; if (!ShiftDown) state.Anchor = state.Caret; break;
                case UiKey.Enter: Commit(); onSubmit?.Invoke(state.Text); return;
                case UiKey.Escape:
                    { string orig = state.Original ?? ""; state.Editing = false; state.Anchor = state.Caret = orig.Length; state.Text = orig; state.ScrollX = 0f; set?.Invoke(orig); return; }
                default:
                    if (CtrlDown)
                    {
                        if (ev.Key == UiKey.A) { state.Anchor = 0; state.Caret = state.Text.Length; }
                        else if (ev.Key == UiKey.C)
                        {
                            if (HasSelection()) SetClipboard(state.Text.Substring(Math.Min(state.Caret, state.Anchor), Math.Abs(state.Caret - state.Anchor)));
                        }
                        else if (ev.Key == UiKey.X)
                        {
                            if (HasSelection()) { SetClipboard(state.Text.Substring(Math.Min(state.Caret, state.Anchor), Math.Abs(state.Caret - state.Anchor))); DeleteSelection(); changed = true; }
                        }
                        else if (ev.Key == UiKey.V)
                        {
                            string clip = GetClipboard() ?? "";
                            clip = SanitizeSingleLine(clip);
                            if (clip.Length > 0) { DeleteSelection(); state.Text = state.Text.Insert(state.Caret, clip); state.Caret += clip.Length; state.Anchor = state.Caret; changed = true; }
                        }
                    }
                    break;
            }
            ClampCaret();
            if (changed) set?.Invoke(state.Text);
        });
        b.OnTextInput(ev =>
        {
            if (!state.Editing) Begin(state.Text.Length);
            string s = SanitizeSingleLine(ev.Text);
            if (s.Length == 0) return;
            DeleteSelection();
            state.Text = state.Text.Insert(state.Caret, s);
            state.Caret += s.Length; state.Anchor = state.Caret;
            ClampCaret();
            set?.Invoke(state.Text);
        });

        b.Draw((dl, r) =>
        {
            string text = state.Editing ? state.Text : Get();
            PaintFieldText(dl, r, fs, mono, text, placeholder, state.Editing, state.Caret, state.Anchor, AcqScroll(state, font, r, inset), t.Text);
        });
        return b;
    }

    private static string SanitizeSingleLine(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s) if (c >= ' ' && c != '\u007f' && c != '\n' && c != '\r') sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Computes (and stores) the horizontal text scroll that keeps the caret inside the field.</summary>
    private static float AcqScroll(object state, IUiFont font, UiRect rect, float inset)
    {
        float areaW = MathF.Max(0f, rect.W - inset * 2f);
        if (state is TextEditState ts)
        {
            float total = font.Measure(ts.Text);
            float maxScroll = MathF.Max(0f, total - areaW + 2f);
            float caretX = font.Measure(ts.Text, 0, Math.Clamp(ts.Caret, 0, ts.Text.Length));
            if (caretX - ts.ScrollX > areaW - 2f) ts.ScrollX = caretX - areaW + 2f;
            if (caretX - ts.ScrollX < 0f) ts.ScrollX = MathF.Max(0f, caretX);
            ts.ScrollX = Math.Clamp(ts.ScrollX, 0f, maxScroll);
            return ts.ScrollX;
        }
        if (state is NumericEditState ns)
        {
            float total = font.Measure(ns.Text);
            float maxScroll = MathF.Max(0f, total - areaW + 2f);
            float caretX = font.Measure(ns.Text, 0, Math.Clamp(ns.Caret, 0, ns.Text.Length));
            if (caretX - ns.ScrollX > areaW - 2f) ns.ScrollX = caretX - areaW + 2f;
            if (caretX - ns.ScrollX < 0f) ns.ScrollX = MathF.Max(0f, caretX);
            ns.ScrollX = Math.Clamp(ns.ScrollX, 0f, maxScroll);
            return ns.ScrollX;
        }
        return 0f;
    }

    private void PaintFieldText(UiDrawList dl, UiRect rect, float fontSize, bool mono, string text, string placeholder, bool editing, int caret, int anchor, float scrollX, UiColor color)
    {
        const float inset = 7f;
        UiRect area = new UiRect(rect.X + inset, rect.Y + 2f, MathF.Max(0f, rect.W - inset * 2f), MathF.Max(0f, rect.H - 4f));
        if (area.W <= 1f || area.H <= 1f) return;
        var font = Fonts.Get(fontSize, false, mono);
        float lineH = font.LineHeight;
        float ty = area.Y + (area.H - lineH) * 0.5f;
        dl.PushClip(area);
        text ??= "";
        if (text.Length == 0 && !editing)
        {
            if (!string.IsNullOrEmpty(placeholder))
                UiTextDrawing.DrawText(dl, font, placeholder, area.X, ty, Theme.TextDim.WithAlpha(0.65f));
        }
        else
        {
            float tx = area.X - scrollX;
            if (editing && caret != anchor)
            {
                int a = Math.Clamp(Math.Min(caret, anchor), 0, text.Length), b = Math.Clamp(Math.Max(caret, anchor), 0, text.Length);
                float x0 = tx + font.Measure(text, 0, a), x1 = tx + font.Measure(text, 0, b);
                dl.DrawRect(x0, ty + 1f, MathF.Max(1f, x1 - x0), lineH - 2f, Theme.Selection, 2f);
            }
            UiTextDrawing.DrawText(dl, font, text, tx, ty, color);
            if (editing)
            {
                float cx = tx + font.Measure(text, 0, Math.Clamp(caret, 0, text.Length));
                dl.DrawRect(cx, ty + 1f, 1.2f, lineH - 2f, Theme.Text, 0f);
            }
        }
        dl.PopClip();
    }

    // ================================================================ numeric field (drag + type)
    /// <summary>
    /// Numeric input: drag horizontally to scrub (speed per pixel, Shift ×0.1, Ctrl ×5), single click to type a value
    /// (Enter commits, Escape reverts, focus loss commits). Optional coloured axis prefix (X/Y/Z style).
    /// </summary>
    public UiBuilder NumericField(string id, Func<float> get, Action<float> set, float speed = 0.1f, float min = -1e9f, float max = 1e9f, string format = "0.###",
        bool enabled = true, string prefix = null, UiColor? prefixColor = null, bool mono = true, float fontSize = 0f)
    {
        var t = Theme;
        float fs = fontSize > 0f ? fontSize : t.FontSmall + 0.5f;
        float Get() { float v = get != null ? get() : 0f; return float.IsNaN(v) ? 0f : v; }
        var b = Box(id).Height(24).Padding(8, 0).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(t.InputBg).BorderColor(t.InputBorder).BorderWidth(1f).TextColor(t.Text).Clip()
            .Transition(UiProp.BorderColor, 0.09f);
        b.Hovered.BorderColor(t.BorderStrong).End();
        b.Focused.BorderColor(t.InputFocus).End();
        if (!enabled)
        {
            b.Disabled().Opacity(0.55f).IsNotInteractable();
            b.Draw((dl, r) => PaintNumericText(dl, r, fs, mono, prefix, prefixColor, Get(), format, false, 0, 0, 0f, t.TextDisabled));
            return b;
        }
        b.Focusable();
        int eid = b.ElementId;
        var state = GetElementStorage<NumericEditState>(eid, "num", null);
        if (state == null) { state = new NumericEditState(); SetElementStorage(eid, "num", state); }
        if (state.Editing) IsEditing = true;
        var font = Fonts.Get(fs, false, mono);
        float prefixW = string.IsNullOrEmpty(prefix) ? 0f : font.Measure(prefix);

        void Commit(bool cancel)
        {
            if (!state.Editing) return;
            state.Editing = false;
            state.Anchor = state.Caret = 0; state.ScrollX = 0f;
            if (cancel) set?.Invoke(state.Original);
        }
        void Begin()
        {
            state.Editing = true; state.Text = FormatNumber(Get(), format);
            state.Caret = state.Anchor = state.Text.Length; state.ScrollX = 0f; state.Original = Get(); IsEditing = true;
        }
        void ApplyText()
        {
            if (TryParseNumber(state.Text, out float v)) set?.Invoke(Math.Clamp(v, min, max));
        }

        b.OnFocusChange(e => { if (!e.Focused) Commit(false); });
        b.OnClick(ev =>
        {
            if (!state.Editing) { Begin(); return; }
            int caret = CaretFromPointerX(font, state.Text, ev.PointerPos.X, state.ScrollX, ev.Rect.X + 7f + prefixW);
            state.Caret = state.Anchor = caret;
        });
        b.OnDoubleClick(() => { if (!state.Editing) Begin(); state.Anchor = 0; state.Caret = state.Text.Length; });
        b.OnDragStart(_ => { state.Editing = false; state.DragBase = Get(); });
        b.OnDragging(ev =>
        {
            float mult = ShiftDown ? 0.1f : (CtrlDown ? 5f : 1f);
            float v = state.DragBase + ev.TotalDelta.X * speed * mult;
            if (float.IsNaN(v) || float.IsInfinity(v)) v = min;
            set?.Invoke(Math.Clamp(v, min, max));
        });
        b.OnKeyPressed(ev =>
        {
            if (!state.Editing)
            {
                if (ev.Key == UiKey.Enter) { Begin(); return; }
                return;
            }
            bool changed = false;
            switch (ev.Key)
            {
                case UiKey.Backspace:
                    if (state.Caret > 0) { state.Text = state.Text.Remove(state.Caret - 1, 1); state.Caret--; changed = true; }
                    break;
                case UiKey.Delete:
                    if (state.Caret < state.Text.Length) { state.Text = state.Text.Remove(state.Caret, 1); changed = true; }
                    break;
                case UiKey.Left: if (state.Caret > 0) state.Caret--; state.Anchor = state.Caret; break;
                case UiKey.Right: if (state.Caret < state.Text.Length) state.Caret++; state.Anchor = state.Caret; break;
                case UiKey.Home: state.Caret = state.Anchor = 0; break;
                case UiKey.End: state.Caret = state.Anchor = state.Text.Length; break;
                case UiKey.Enter: ApplyText(); Commit(false); return;
                case UiKey.Escape: Commit(true); return;
                default:
                    if (CtrlDown && ev.Key == UiKey.A) { state.Anchor = 0; state.Caret = state.Text.Length; }
                    break;
            }
            state.Caret = Math.Clamp(state.Caret, 0, state.Text.Length); state.Anchor = Math.Clamp(state.Anchor, 0, state.Text.Length);
            if (changed) ApplyText();
        });
        b.OnTextInput(ev =>
        {
            if (!state.Editing) Begin();
            if (state.Caret != state.Anchor)
            {
                int a = Math.Clamp(Math.Min(state.Caret, state.Anchor), 0, state.Text.Length), z = Math.Clamp(Math.Max(state.Caret, state.Anchor), 0, state.Text.Length);
                state.Text = state.Text.Remove(a, z - a); state.Caret = state.Anchor = a;
            }
            foreach (char c in ev.Text ?? "")
            {
                if (!(char.IsDigit(c) || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E')) continue;
                state.Text = state.Text.Insert(state.Caret, c.ToString());
                state.Caret++; state.Anchor = state.Caret;
            }
            ApplyText();
        });
        b.Draw((dl, r) =>
        {
            if (state.Editing)
            {
                float scroll = AcqScroll(state, font, r, 7f) + prefixW;
                if (!string.IsNullOrEmpty(prefix))
                    UiTextDrawing.DrawText(dl, font, prefix, r.X + 7f, r.Y + (r.H - font.LineHeight) * 0.5f, prefixColor ?? t.TextDim);
                PaintNumericRaw(dl, r, font, state.Text, state.Caret, state.Anchor, scroll, t.Text);
            }
            else PaintNumericText(dl, r, fs, mono, prefix, prefixColor, Get(), format, false, 0, 0, 0f, t.Text);
        });
        return b;
    }

    private void PaintNumericRaw(UiDrawList dl, UiRect rect, IUiFont font, string text, int caret, int anchor, float scrollX, UiColor color)
    {
        const float inset = 7f;
        UiRect area = new UiRect(rect.X + inset, rect.Y + 2f, MathF.Max(0f, rect.W - inset * 2f), MathF.Max(0f, rect.H - 4f));
        if (area.W <= 1f) return;
        float lineH = font.LineHeight, ty = area.Y + (area.H - lineH) * 0.5f;
        dl.PushClip(area);
        float tx = area.X - scrollX;
        if (caret != anchor)
        {
            int a = Math.Clamp(Math.Min(caret, anchor), 0, text.Length), b = Math.Clamp(Math.Max(caret, anchor), 0, text.Length);
            float x0 = tx + font.Measure(text, 0, a), x1 = tx + font.Measure(text, 0, b);
            dl.DrawRect(x0, ty + 1f, MathF.Max(1f, x1 - x0), lineH - 2f, Theme.Selection, 2f);
        }
        UiTextDrawing.DrawText(dl, font, text, tx, ty, color);
        float cx = tx + font.Measure(text, 0, Math.Clamp(caret, 0, text.Length));
        dl.DrawRect(cx, ty + 1f, 1.2f, lineH - 2f, Theme.Text, 0f);
        dl.PopClip();
    }

    private void PaintNumericText(UiDrawList dl, UiRect rect, float fontSize, bool mono, string prefix, UiColor? prefixColor, float value, string format, bool editing, int caret, int anchor, float scrollX, UiColor color)
    {
        const float inset = 7f;
        UiRect area = new UiRect(rect.X + inset, rect.Y + 2f, MathF.Max(0f, rect.W - inset * 2f), MathF.Max(0f, rect.H - 4f));
        var font = Fonts.Get(fontSize, false, mono);
        float ty = area.Y + (area.H - font.LineHeight) * 0.5f;
        float x = area.X;
        dl.PushClip(area);
        if (!string.IsNullOrEmpty(prefix))
        {
            UiTextDrawing.DrawText(dl, font, prefix, x, ty, prefixColor ?? Theme.TextDim);
            x += font.Measure(prefix);
        }
        UiTextDrawing.DrawText(dl, font, FormatNumber(value, format), x, ty, color);
        dl.PopClip();
    }

    // ================================================================ dropdown
    /// <summary>
    /// Dropdown bound to an index getter/setter. While open, the option list is declared as an overlay element
    /// (<see cref="Backdrop"/> + <see cref="PopupPanel"/>) anchored beneath the trigger's previous-frame rectangle;
    /// long lists scroll; a press outside hits the backdrop shield and closes the list. Element names: trigger
    /// <c>id</c>, panel <c>id.popup</c>, items <c>id.item.N</c>.
    /// </summary>
    public UiBuilder Dropdown(string id, Func<int> get, Action<int> set, IList<string> options, bool enabled = true, float itemHeight = 24f, float maxHeight = 260f)
    {
        var t = Theme;
        options ??= Array.Empty<string>();
        int count = options.Count;
        int sel = Math.Clamp(get != null ? get() : 0, 0, Math.Max(0, count - 1));
        string text = count > 0 ? (options[sel] ?? "") : "";
        float fs = t.FontSmall + 0.5f;
        var b = Row(id).Height(24).Padding(8, 0).Gap(6).Rounded(MathF.Max(2f, t.CornerRadius - 1f)).AlignItems(UiAlign.Center).Clip()
            .BackgroundColor(t.InputBg).BorderColor(t.InputBorder).BorderWidth(1f).Transition(UiProp.BorderColor, 0.09f);
        b.Hovered.BorderColor(t.BorderStrong).End();
        b.Focused.BorderColor(t.InputFocus).End();
        int eid = b.ElementId;

        bool open = enabled && GetElementStorage(eid, "open", false);
        if (!enabled) b.Disabled().Opacity(0.55f).IsNotInteractable();
        else
        {
            b.Focusable();
            b.OnClick(() => SetElementStorage(eid, "open", !GetElementStorage(eid, "open", false)));
            b.OnKeyPressed(k => { if (k.Key == UiKey.Escape) SetElementStorage(eid, "open", false); });
        }
        using (b.Enter())
        {
            Box("lbl", 0).Text(text).FontSize(fs).TextColor(enabled ? t.Text : t.TextDisabled).Width(UnitValue.Stretch()).TextTruncate().IsNotInteractable();
            Box("arrow", 0).Size(14).Icon("chevron-down", 12, t.TextDim).IsNotInteractable();
        }
        if (!open) return b;

        var trigger = Find(eid);
        bool hasRect = trigger.Found;
        float x = hasRect ? trigger.Bounds.X : 0f, w = hasRect ? MathF.Max(trigger.Bounds.W, 80f) : 160f;
        float contentH = count * itemHeight + 8f;
        float h = MathF.Min(MathF.Max(contentH, itemHeight + 8f), maxHeight);
        float y = hasRect ? trigger.Bounds.Bottom + 2f : 0f;
        if (hasRect && y + h > Height - 4f) y = MathF.Max(4f, trigger.Bounds.Y - h - 2f);

        // pure element-tree overlay: a shield that dismisses on press, then the list panel above it
        Backdrop(id + ".backdrop", () => SetElementStorage(eid, "open", false));
        var list = PopupPanel(id + ".popup", x, y, w, h).Padding(4).Gap(1f);
        if (contentH > h + 0.5f) list.Scrollable(itemHeight);
        using (list.Enter())
        {
            for (int i = 0; i < count; i++)
            {
                int idx = i; bool selected = i == sel;
                var item = Row("item", i, 0).Height(itemHeight).Padding(8, 0).Gap(6).Rounded(4).AlignItems(UiAlign.Center)
                    .BackgroundColor(selected ? t.SelectionSoft : UiColor.Transparent).Name(id + ".item." + i);
                item.Hovered.BackgroundColor(t.Hover).End();
                item.Active.BackgroundColor(t.Pressed).End();
                item.OnClick(() => { set?.Invoke(idx); SetElementStorage(eid, "open", false); });
                using (item.Enter())
                {
                    Box("lbl", 0).Text(options[i] ?? "").FontSize(fs).TextColor(selected ? t.Accent : t.Text).Width(UnitValue.Stretch()).TextTruncate().IsNotInteractable();
                    if (selected) Box("chk", 0).Size(12).Icon("check", 12, t.Accent).IsNotInteractable();
                }
            }
        }
        return b;
    }
}
