using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

/// <summary>Animatable visual properties. Layout properties are not transitioned; they take effect on the next layout pass.</summary>
public enum UiProp
{
    BackgroundColor = 0,
    BorderColor = 1,
    BorderWidth = 2,
    Rounded = 3,
    ShadowOpacity = 4,
    Opacity = 5,
    TextColor = 6,
    FontSize = 7,
}

public enum UiTextAlignment { TopLeft = 0, TopCenter = 1, TopRight = 2, CenterLeft = 3, Center = 4, CenterRight = 5, BottomLeft = 6, BottomCenter = 7, BottomRight = 8 }

/// <summary>
/// The style an element declares during the current frame. A builder writes properties here; state-driven
/// styles write here only while their state is active, so the last declaration wins. At EndFrame the declaration is
/// resolved into the persistent <see cref="UiElementStyle"/> (properties that were not declared fall back to defaults).
/// </summary>
public sealed class UiStyleDecl
{
    public UiColor? BackgroundColor, BorderColor, TextColor, ShadowColor;
    public float? BorderWidth, Rounded, ShadowBlur, ShadowOpacity, ShadowX, ShadowY, Opacity, FontSize, TranslateX, TranslateY, Scale;
    public bool? Bold, Mono, TextWrap, TextTruncate;
    public UiTextAlignment? TextAlignment;
    public List<UiTransitionDecl> Transitions;

    public void SetTransition(UiProp prop, float duration, Func<float, float> easing)
    {
        Transitions ??= new List<UiTransitionDecl>(2);
        // A later declaration for the same property replaces the earlier one (base chain then state override).
        Transitions.Add(new UiTransitionDecl(prop, duration, easing));
    }
}

public readonly record struct UiTransitionDecl(UiProp Prop, float Duration, Func<float, float> Easing);

/// <summary>
/// Per-element persistent style values plus per-property transition slots. Updated once per frame after all builders
/// ran and before layout, so layout and painting both read the settled values.
/// </summary>
public sealed class UiElementStyle
{
    private struct Slot
    {
        public float FromA, FromB, FromC, FromD;
        public float ToA, ToB, ToC, ToD;
        public float Elapsed, Duration;
        public Func<float, float> Easing;
        public bool Active;
    }

    private readonly Slot[] _slots = new Slot[8];
    private readonly float[] _cfgDur = new float[8];
    private readonly Func<float, float>[] _cfgEase = new Func<float, float>[8];
    private bool _initialized;
    private float _defaultFontSize;

    // current (rendered) values
    public UiColor BackgroundColor, BorderColor, TextColor, ShadowColor;
    public float BorderWidth, Rounded, ShadowBlur, ShadowX, ShadowY, ShadowOpacity, Opacity = 1f, FontSize, TranslateX, TranslateY, Scale = 1f;
    public bool Bold, Mono, TextWrap, TextTruncate;
    public UiTextAlignment TextAlignment = UiTextAlignment.TopLeft;

    public void Apply(UiStyleDecl d, float dt, float defaultFontSize, UiColor defaultTextColor)
    {
        _defaultFontSize = defaultFontSize;
        var dur = _cfgDur; var ease = _cfgEase;
        Array.Fill(dur, -1f); Array.Fill(ease, (Func<float, float>)null);
        if (d?.Transitions != null)
            foreach (var t in d.Transitions) { dur[(int)t.Prop] = t.Duration; ease[(int)t.Prop] = t.Easing; }

        bool first = !_initialized;
        _initialized = true;

        ApplyColor(UiProp.BackgroundColor, d?.BackgroundColor ?? UiColor.Transparent, first, dt, dur, ease, ref BackgroundColor);
        ApplyColor(UiProp.BorderColor, d?.BorderColor ?? UiColor.Transparent, first, dt, dur, ease, ref BorderColor);
        ApplyColor(UiProp.TextColor, d?.TextColor ?? defaultTextColor, first, dt, dur, ease, ref TextColor);
        ApplyFloat(UiProp.BorderWidth, d?.BorderWidth ?? 0f, first, dt, dur, ease, ref BorderWidth);
        ApplyFloat(UiProp.Rounded, d?.Rounded ?? 0f, first, dt, dur, ease, ref Rounded);
        ApplyFloat(UiProp.ShadowOpacity, d?.ShadowOpacity ?? 0f, first, dt, dur, ease, ref ShadowOpacity);
        ApplyFloat(UiProp.Opacity, d?.Opacity ?? 1f, first, dt, dur, ease, ref Opacity);
        ApplyFloat(UiProp.FontSize, d?.FontSize ?? defaultFontSize, first, dt, dur, ease, ref FontSize);

        // non-transitioned presentation values snap every frame
        ShadowColor = d?.ShadowColor ?? UiColor.Transparent;
        ShadowBlur = d?.ShadowBlur ?? 0f;
        ShadowX = d?.ShadowX ?? 0f;
        ShadowY = d?.ShadowY ?? 0f;
        TranslateX = d?.TranslateX ?? 0f;
        TranslateY = d?.TranslateY ?? 0f;
        Scale = d?.Scale ?? 1f;
        Bold = d?.Bold ?? false;
        Mono = d?.Mono ?? false;
        TextWrap = d?.TextWrap ?? false;
        TextTruncate = d?.TextTruncate ?? false;
        TextAlignment = d?.TextAlignment ?? UiTextAlignment.TopLeft;
    }

    private static UiColor ColorOf(in Slot s, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new UiColor(s.FromA + (s.ToA - s.FromA) * t, s.FromB + (s.ToB - s.FromB) * t, s.FromC + (s.ToC - s.FromC) * t, s.FromD + (s.ToD - s.FromD) * t);
    }

    private void ApplyColor(UiProp prop, UiColor target, bool init, float dt, float[] dur, Func<float, float>[] ease, ref UiColor current)
    {
        int idx = (int)prop;
        ref Slot s = ref _slots[idx];
        if (init)
        {
            current = target; s.Active = false; s.ToA = target.R; s.ToB = target.G; s.ToC = target.B; s.ToD = target.A;
            return;
        }
        float d = dur[idx];
        bool sameTarget = s.ToA == target.R && s.ToB == target.G && s.ToC == target.B && s.ToD == target.A;
        if (!s.Active || !sameTarget)
        {
            if (d > 0f && (current.R != target.R || current.G != target.G || current.B != target.B || current.A != target.A))
            {
                s.FromA = current.R; s.FromB = current.G; s.FromC = current.B; s.FromD = current.A;
                s.ToA = target.R; s.ToB = target.G; s.ToC = target.B; s.ToD = target.A;
                s.Elapsed = 0f; s.Duration = d; s.Easing = ease[idx] ?? (t => t); s.Active = true;
            }
            else
            {
                s.Active = false; s.ToA = target.R; s.ToB = target.G; s.ToC = target.B; s.ToD = target.A;
                current = target;
            }
        }
        if (s.Active)
        {
            s.Elapsed += dt;
            float t = s.Duration <= 0f ? 1f : Math.Clamp(s.Elapsed / s.Duration, 0f, 1f);
            if (t >= 1f) { current = target; s.Active = false; }
            else current = ColorOf(in s, s.Easing != null ? s.Easing(t) : t);
        }
    }

    private void ApplyFloat(UiProp prop, float target, bool init, float dt, float[] dur, Func<float, float>[] ease, ref float current)
    {
        int idx = (int)prop;
        ref Slot s = ref _slots[idx];
        if (init)
        {
            current = target; s.Active = false; s.ToA = target;
            return;
        }
        float d = dur[idx];
        if (!s.Active || s.ToA != target)
        {
            if (d > 0f && current != target)
            {
                s.FromA = current; s.ToA = target; s.Elapsed = 0f; s.Duration = d; s.Easing = ease[idx] ?? (t => t); s.Active = true;
            }
            else
            {
                s.Active = false; s.ToA = target; current = target;
            }
        }
        if (s.Active)
        {
            s.Elapsed += dt;
            float t = s.Duration <= 0f ? 1f : Math.Clamp(s.Elapsed / s.Duration, 0f, 1f);
            if (t >= 1f) { current = target; s.Active = false; }
            else current = s.FromA + (s.ToA - s.FromA) * (s.Easing != null ? s.Easing(t) : t);
        }
    }

    /// <summary>True while at least one property is still tweening (used by tests / diagnostics).</summary>
    public bool IsTransitioning
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++) if (_slots[i].Active) return true;
            return false;
        }
    }

    /// <summary>Teleports every value to its target (used when an element id is reused for a different visual).</summary>
    public void SnapAll()
    {
        for (int i = 0; i < _slots.Length; i++) _slots[i].Active = false;
    }
}
