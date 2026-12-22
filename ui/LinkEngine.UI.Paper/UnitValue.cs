namespace LinkEngine.UI.Paper;

/// <summary>
/// A composite layout length: <c>Px + Pct% + Grow * leftoverShare + AutoFactor * contentSize</c>, plus a
/// <see cref="Shrink"/> weight that only matters when siblings overflow their container.
/// Components combine arithmetically, so <c>UnitValue.Stretch(1) + 10</c> reads "a 10px floor plus a share of the
/// leftover" and <c>UnitValue.Percentage(50) - 8</c> reads "half the parent minus 8px".
/// </summary>
public readonly struct UnitValue : IEquatable<UnitValue>
{
    /// <summary>Raw pixel offset.</summary>
    public readonly float Px;
    /// <summary>Percentage of the parent (0..100).</summary>
    public readonly float Pct;
    /// <summary>Share of surplus space along the parent's main axis, weighted against sibling grow factors.</summary>
    public readonly float Grow;
    /// <summary>Content-size multiplier: 1 = natural content size, 0 = ignore content.</summary>
    public readonly float AutoFactor;
    /// <summary>Willingness to give up space under shortfall, weighted by Shrink * base size.</summary>
    public readonly float Shrink;

    public UnitValue(float px = 0f, float pct = 0f, float grow = 0f, float autoFactor = 0f, float shrink = 0f)
    {
        Px = px; Pct = pct; Grow = grow; AutoFactor = autoFactor; Shrink = shrink;
    }

    /// <summary>Sizes to natural content size (the default for widths and heights).</summary>
    public static readonly UnitValue Auto = new(0f, 0f, 0f, 1f);
    public static readonly UnitValue Zero = new(0f);
    public static readonly UnitValue StretchOne = new(0f, 0f, 1f);

    public static UnitValue Pixels(float value) => new(value);
    public static UnitValue Percentage(float percent, float pixelOffset = 0f) => new(pixelOffset, percent);
    public static UnitValue Stretch(float factor = 1f) => new(0f, 0f, factor);

    /// <summary>The same length, but willing to shrink below its base size when siblings overflow.</summary>
    public UnitValue Shrinkable(float factor = 1f) => new(Px, Pct, Grow, AutoFactor, factor);

    public bool HasGrow => Grow > 0f;
    public bool HasShrink => Shrink > 0f;
    public bool HasAuto => AutoFactor > 0f;
    public bool IsAuto => Px == 0f && Pct == 0f && Grow == 0f && AutoFactor == 1f;
    public bool IsFixed => Grow == 0f && AutoFactor == 0f;
    public bool IsZero => Px == 0f && Pct == 0f && Grow == 0f && AutoFactor == 0f && Shrink == 0f;
    public bool IsStretch => Px == 0f && Pct == 0f && AutoFactor == 0f && Grow > 0f;
    public bool IsPixels => Pct == 0f && Grow == 0f && AutoFactor == 0f;
    public bool IsPercentage => Pct != 0f && Grow == 0f && AutoFactor == 0f;

    /// <summary>Px + Pct% of <paramref name="parentValue"/>; excludes stretch and content contributions.</summary>
    public float Floor(float parentValue) => Px + parentValue * Pct / 100f;

    /// <summary>Px + Pct% of the parent + AutoFactor * content. Grow is distributed by the container, not resolved here.</summary>
    public float Resolve(float parentValue, float contentValue) => Px + parentValue * Pct / 100f + AutoFactor * contentValue;

    public static UnitValue operator +(UnitValue a, UnitValue b) => new(a.Px + b.Px, a.Pct + b.Pct, a.Grow + b.Grow, a.AutoFactor + b.AutoFactor, a.Shrink + b.Shrink);
    public static UnitValue operator -(UnitValue a, UnitValue b) => new(a.Px - b.Px, a.Pct - b.Pct, a.Grow - b.Grow, a.AutoFactor - b.AutoFactor, a.Shrink - b.Shrink);
    public static UnitValue operator *(UnitValue a, float s) => new(a.Px * s, a.Pct * s, a.Grow * s, a.AutoFactor * s, a.Shrink * s);
    public static UnitValue operator *(float s, UnitValue a) => a * s;

    public static UnitValue Lerp(UnitValue a, UnitValue b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new UnitValue(a.Px + (b.Px - a.Px) * t, a.Pct + (b.Pct - a.Pct) * t, a.Grow + (b.Grow - a.Grow) * t,
            a.AutoFactor + (b.AutoFactor - a.AutoFactor) * t, a.Shrink + (b.Shrink - a.Shrink) * t);
    }

    public static implicit operator UnitValue(float value) => Pixels(value);
    public static implicit operator UnitValue(int value) => Pixels(value);

    public bool Equals(UnitValue o) => Px == o.Px && Pct == o.Pct && Grow == o.Grow && AutoFactor == o.AutoFactor && Shrink == o.Shrink;
    public override bool Equals(object obj) => obj is UnitValue o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(Px, Pct, Grow, AutoFactor, Shrink);
    public static bool operator ==(UnitValue a, UnitValue b) => a.Equals(b);
    public static bool operator !=(UnitValue a, UnitValue b) => !a.Equals(b);
    public override string ToString()
    {
        var parts = new List<string>(4);
        if (Px != 0f) parts.Add($"{Px:0.##}px");
        if (Pct != 0f) parts.Add($"{Pct:0.##}%");
        if (Grow != 0f) parts.Add($"stretch({Grow:0.##})");
        if (AutoFactor != 0f) parts.Add($"auto({AutoFactor:0.##})");
        if (Shrink != 0f) parts.Add($"shrink({Shrink:0.##})");
        return parts.Count == 0 ? "0" : string.Join("+", parts);
    }
}
