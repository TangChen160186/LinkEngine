using System.Numerics;

namespace LinkEngine.UI.Trellis;

public enum LengthKind { Auto, Pixels, Percent, Fill }

/// <summary>
/// One-dimensional size hint: Auto (measure content), Pixels, Percent (of the available constraint) or Fill (share
/// remaining space in a Stack with a weight). Optional ±offset is applied after resolution.
/// </summary>
public readonly struct Length
{
    public LengthKind Kind { get; }
    public float Value { get; }
    public float Offset { get; }

    public Length(LengthKind kind, float value = 0f, float offset = 0f) { Kind = kind; Value = value; Offset = offset; }

    public static Length Auto => new(LengthKind.Auto);
    public static Length Px(float value) => new(LengthKind.Pixels, value);
    public static Length Percent(float percentOfAvailable) => new(LengthKind.Percent, percentOfAvailable);
    public static Length Fill(float weight = 1f) => new(LengthKind.Fill, weight);
    public static Length Stretch(float weight = 1f) => Fill(weight);

    public static implicit operator Length(float pixels) => Px(pixels);
    public static Length operator +(Length l, float offset) => new(l.Kind, l.Value, l.Offset + offset);
    public static Length operator -(Length l, float offset) => new(l.Kind, l.Value, l.Offset - offset);

    public bool IsAuto => Kind == LengthKind.Auto;
    public bool IsFill => Kind == LengthKind.Fill;

    public override string ToString() => Kind switch { LengthKind.Auto => "Auto", LengthKind.Percent => $"{Value:0.##}%{Offset:+0.##;-0.##}", LengthKind.Fill => $"Fill({Value:0.##})", _ => $"{Value + Offset:0.##}px" };
}

public enum UiAlign { Start, Center, End, Stretch }

public enum UiOrientation { Vertical, Horizontal }

/// <summary>Min/max size window passed down the measure pass. Unbounded is float.PositiveInfinity.</summary>
public readonly struct BoxConstraints
{
    public float MinWidth { get; }
    public float MaxWidth { get; }
    public float MinHeight { get; }
    public float MaxHeight { get; }

    public BoxConstraints(float minW, float maxW, float minH, float maxH)
    {
        MaxWidth = MathF.Max(0f, maxW); MaxHeight = MathF.Max(0f, maxH);
        MinWidth = MathF.Min(MathF.Max(0f, minW), MaxWidth); MinHeight = MathF.Min(MathF.Max(0f, minH), MaxHeight);
    }

    public static BoxConstraints Loose(float maxW, float maxH) => new(0, maxW, 0, maxH);
    public static BoxConstraints Tight(float w, float h) => new(w, w, h, h);
    public static BoxConstraints Infinite => new(0, float.PositiveInfinity, 0, float.PositiveInfinity);

    public bool WidthBounded => !float.IsInfinity(MaxWidth);
    public bool HeightBounded => !float.IsInfinity(MaxHeight);

    public Vector2 Constrain(Vector2 size) => new(Math.Clamp(size.X, MinWidth, MaxWidth), Math.Clamp(size.Y, MinHeight, MaxHeight));

    /// <summary>Returns constraints with the max dimensions reduced by the given insets (min stays unless forced).</summary>
    public BoxConstraints Deflate(float width, float height)
        => new(MathF.Max(0f, MinWidth - width), MathF.Max(0f, MaxWidth - width), MathF.Max(0f, MinHeight - height), MathF.Max(0f, MaxHeight - height));

    public BoxConstraints WithWidthMax(float maxW) => new(MinWidth, maxW, MinHeight, MaxHeight);
    public BoxConstraints WithHeightMax(float maxH) => new(MinWidth, MaxWidth, MinHeight, maxH);
    public override string ToString() => $"[{MinWidth:0.##}..{MaxWidth:0.##}, {MinHeight:0.##}..{MaxHeight:0.##}]";
}
