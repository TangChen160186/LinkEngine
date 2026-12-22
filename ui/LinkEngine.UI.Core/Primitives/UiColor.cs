using System.Globalization;
using System.Numerics;

namespace LinkEngine.UI.Core;

/// <summary>Graphics-backend-agnostic RGBA colour in the 0..1 range. The UI toolkit never references an engine colour type.</summary>
public struct UiColor : IEquatable<UiColor>
{
    public float R, G, B, A;

    public UiColor(float r, float g, float b, float a = 1f) { R = r; G = g; B = b; A = a; }

    public static UiColor Transparent => new(0f, 0f, 0f, 0f);
    public static UiColor White => new(1f, 1f, 1f, 1f);
    public static UiColor Black => new(0f, 0f, 0f, 1f);

    /// <summary>Parses "#RRGGBB", "#RRGGBBAA" or "RRGGBB"; a missing alpha defaults to FF.</summary>
    public static UiColor FromHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Transparent;
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 3) hex = $"{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
        if (hex.Length == 6) hex += "FF";
        if (hex.Length != 8) return Transparent;
        uint v = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new UiColor(((v >> 24) & 255) / 255f, ((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
    }

    public string ToHex()
    {
        static int C(float v) => (int)(Math.Clamp(v, 0f, 1f) * 255f);
        return $"{C(R):X2}{C(G):X2}{C(B):X2}";
    }

    public string ToHexRgba()
    {
        static int C(float v) => (int)(Math.Clamp(v, 0f, 1f) * 255f);
        return $"{C(R):X2}{C(G):X2}{C(B):X2}{C(A):X2}";
    }

    public Vector3 RGB => new(R, G, B);
    public Vector4 Vector4 => new(R, G, B, A);

    public UiColor WithAlpha(float a) => new(R, G, B, a);

    public static UiColor Lerp(UiColor a, UiColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new UiColor(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
    }

    public static UiColor operator *(UiColor c, float s) => new(c.R * s, c.G * s, c.B * s, c.A * s);
    public static UiColor operator *(UiColor a, UiColor b) => new(a.R * b.R, a.G * b.G, a.B * b.B, a.A * b.A);

    public bool Equals(UiColor o) => R == o.R && G == o.G && B == o.B && A == o.A;
    public override bool Equals(object obj) => obj is UiColor o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(R, G, B, A);
    public static bool operator ==(UiColor a, UiColor b) => a.Equals(b);
    public static bool operator !=(UiColor a, UiColor b) => !a.Equals(b);
    public override string ToString() => $"#{ToHexRgba()}";
}
