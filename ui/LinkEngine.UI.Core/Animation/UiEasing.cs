namespace LinkEngine.UI.Core;

public enum UiEasing
{
    Linear,
    QuadIn,
    QuadOut,
    QuadInOut,
    CubicIn,
    CubicOut,
    CubicInOut,
    BackOut,
    SineInOut,
    Spring
}

public static class UiEasingFunctions
{
    public static float Evaluate(UiEasing easing, float t)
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
            case UiEasing.BackOut:
                {
                    const float c1 = 1.70158f, c3 = c1 + 1f;
                    return 1f + c3 * MathF.Pow(t - 1f, 3f) + c1 * MathF.Pow(t - 1f, 2f);
                }
            case UiEasing.SineInOut: return -(MathF.Cos(MathF.PI * t) - 1f) * 0.5f;
            case UiEasing.Spring: return t >= 1f ? 1f : 1f - MathF.Exp(-6.5f * t) * MathF.Cos(11f * t);
            default: return t;
        }
    }

    public static float Eval(this UiEasing easing, float t) => Evaluate(easing, t);
}
