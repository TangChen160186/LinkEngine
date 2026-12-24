using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

public enum UiEasing { Linear, QuadIn, QuadOut, QuadInOut, CubicIn, CubicOut, CubicInOut, BackOut, SineInOut, Spring }

/// <summary>Small animation helpers: easing functions, exponential approach and a duration-based tween (first frame snaps).</summary>
public static class Anim
{
    public static float Ease(UiEasing easing, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        switch (easing)
        {
            case UiEasing.QuadIn: return t * t;
            case UiEasing.QuadOut: return 1f - (1f - t) * (1f - t);
            case UiEasing.QuadInOut: return t < 0.5f ? 2f * t * t : 1f - MathF.Pow(-2f * t + 2f, 2f) * 0.5f;
            case UiEasing.CubicIn: return t * t * t;
            case UiEasing.CubicOut: return 1f - MathF.Pow(1f - t, 3f);
            case UiEasing.CubicInOut: return t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) * 0.5f;
            case UiEasing.BackOut: { const float c1 = 1.70158f, c3 = c1 + 1f; return 1f + c3 * MathF.Pow(t - 1f, 3f) + c1 * MathF.Pow(t - 1f, 2f); }
            case UiEasing.SineInOut: return -(MathF.Cos(MathF.PI * t) - 1f) * 0.5f;
            case UiEasing.Spring: return t >= 1f ? 1f : 1f - MathF.Exp(-6.5f * t) * MathF.Cos(11f * t);
            default: return t;
        }
    }

    /// <summary>Exponential approach towards a target (frame-rate independent; snaps when within 0.001).</summary>
    public static float Approach(float current, float target, float dt, float speed)
    {
        if (MathF.Abs(target - current) < 0.0015f) return target;
        return current + (target - current) * (1f - MathF.Exp(-speed * MathF.Max(0f, dt)));
    }

    public static UiColor Approach(UiColor current, UiColor target, float dt, float speed)
    {
        float t = 1f - MathF.Exp(-speed * MathF.Max(0f, dt));
        return UiColor.Lerp(current, target, t);
    }
}

/// <summary>Duration-based scalar tween: the first Set snaps (no start-up animation), later targets animate from the current value.</summary>
public sealed class Tween
{
    public float From { get; private set; }
    public float To { get; private set; }
    public float Duration { get; set; } = 0.15f;
    public UiEasing Easing { get; set; } = UiEasing.CubicOut;
    public float Elapsed { get; private set; }
    public bool Active { get; private set; }
    private bool _initialized;

    public Tween(float duration = 0.15f, UiEasing easing = UiEasing.CubicOut) { Duration = duration; Easing = easing; }

    public float Value => !_initialized ? To : (Active && Duration > 0f ? From + (To - From) * Anim.Ease(Easing, Math.Clamp(Elapsed / Duration, 0f, 1f)) : To);

    public void Set(float target)
    {
        if (!_initialized) { _initialized = true; From = To = target; Elapsed = Duration; Active = false; return; }
        if (MathF.Abs(target - To) < 1e-5f) return;
        From = Value; To = target; Elapsed = 0f; Active = true;
    }

    public bool Tick(float dt)
    {
        if (!Active) return false;
        Elapsed += dt;
        if (Elapsed >= Duration) { Elapsed = Duration; Active = false; }
        return true;
    }
}
