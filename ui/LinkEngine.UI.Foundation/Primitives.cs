using System.Globalization;
using System.Numerics;

namespace LinkEngine.UI.Foundation;

/// <summary>Backend-agnostic RGBA colour in the 0..1 range (Foundation owns its own primitives; no engine types).</summary>
public struct UiColor : IEquatable<UiColor>
{
    public float R, G, B, A;

    public UiColor(float r, float g, float b, float a = 1f) { R = r; G = g; B = b; A = a; }

    public static UiColor Transparent => new(0f, 0f, 0f, 0f);
    public static UiColor White => new(1f, 1f, 1f, 1f);
    public static UiColor Black => new(0f, 0f, 0f, 1f);

    /// <summary>Parses "#RRGGBB", "#RRGGBBAA" or "RRGGBB"; missing alpha defaults to FF.</summary>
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

    public string ToHex() => $"{C(R):X2}{C(G):X2}{C(B):X2}";
    public string ToHexRgba() => $"{C(R):X2}{C(G):X2}{C(B):X2}{C(A):X2}";
    private static int C(float v) => (int)(Math.Clamp(v, 0f, 1f) * 255f);

    public Vector3 RGB => new(R, G, B);
    public Vector4 Vector4 => new(R, G, B, A);

    public UiColor WithAlpha(float a) => new(R, G, B, a);
    public UiColor Lighten(float amount) => new(MathF.Min(1f, R + amount), MathF.Min(1f, G + amount), MathF.Min(1f, B + amount), A);
    public UiColor Darken(float amount) => new(MathF.Max(0f, R - amount), MathF.Max(0f, G - amount), MathF.Max(0f, B - amount), A);

    public static UiColor Lerp(UiColor a, UiColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new UiColor(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
    }

    /// <summary>Relative luminance (sRGB weights) used to pick contrasting ink on a fill.</summary>
    public float Luminance => 0.2126f * R + 0.7152f * G + 0.0722f * B;

    public static UiColor operator *(UiColor c, float s) => new(c.R * s, c.G * s, c.B * s, c.A * s);
    public static UiColor operator *(UiColor a, UiColor b) => new(a.R * b.R, a.G * b.G, a.B * b.B, a.A * b.A);

    public bool Equals(UiColor o) => R == o.R && G == o.G && B == o.B && A == o.A;
    public override bool Equals(object obj) => obj is UiColor o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(R, G, B, A);
    public static bool operator ==(UiColor a, UiColor b) => a.Equals(b);
    public static bool operator !=(UiColor a, UiColor b) => !a.Equals(b);
    public override string ToString() => $"#{ToHexRgba()}";
}

/// <summary>Logical-pixel rectangle, top-left origin, y down.</summary>
public struct UiRect
{
    public float X, Y, W, H;

    public UiRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

    public static UiRect Empty => new(0, 0, 0, 0);

    public float Left => X;
    public float Top => Y;
    public float Right => X + W;
    public float Bottom => Y + H;
    public Vector2 Center => new(X + W * 0.5f, Y + H * 0.5f);
    public Vector2 TopLeft => new(X, Y);
    public Vector2 TopRight => new(X + W, Y);
    public Vector2 BottomLeft => new(X, Y + H);
    public Vector2 BottomRight => new(X + W, Y + H);
    public Vector2 Size => new(W, H);
    public bool IsEmpty => W <= 0f || H <= 0f;

    public bool Contains(Vector2 p) => p.X >= X && p.Y >= Y && p.X < X + W && p.Y < Y + H;
    public bool Contains(float x, float y) => x >= X && y >= Y && x < X + W && y < Y + H;
    public bool Intersects(UiRect o) => o.X < Right && o.Right > X && o.Y < Bottom && o.Bottom > Y;

    public UiRect Inset(float d) => new(X + d, Y + d, MathF.Max(0, W - 2 * d), MathF.Max(0, H - 2 * d));
    public UiRect Inset(float l, float t, float r, float b) => new(X + l, Y + t, MathF.Max(0, W - l - r), MathF.Max(0, H - t - b));
    public UiRect Inset(UiEdges e) => Inset(e.Left, e.Top, e.Right, e.Bottom);
    public UiRect Offset(float dx, float dy) => new(X + dx, Y + dy, W, H);
    public UiRect Expand(float d) => new(X - d, Y - d, W + 2 * d, H + 2 * d);

    public UiRect Clip(UiRect other)
    {
        float l = MathF.Max(X, other.X), t = MathF.Max(Y, other.Y), r = MathF.Min(Right, other.Right), b = MathF.Min(Bottom, other.Bottom);
        return new UiRect(l, t, MathF.Max(0, r - l), MathF.Max(0, b - t));
    }

    public UiRect Union(UiRect other)
    {
        float l = MathF.Min(X, other.X), t = MathF.Min(Y, other.Y), r = MathF.Max(Right, other.Right), b = MathF.Max(Bottom, other.Bottom);
        return new UiRect(l, t, r - l, b - t);
    }

    public static UiRect FromLTRB(float l, float t, float r, float b) => new(l, t, r - l, b - t);
    public static UiRect FromCenter(Vector2 center, float w, float h) => new(center.X - w * 0.5f, center.Y - h * 0.5f, w, h);

    public bool Equals(UiRect o) => X == o.X && Y == o.Y && W == o.W && H == o.H;
    public override bool Equals(object obj) => obj is UiRect o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(X, Y, W, H);
    public static bool operator ==(UiRect a, UiRect b) => a.Equals(b);
    public static bool operator !=(UiRect a, UiRect b) => !a.Equals(b);

    public override string ToString() => $"({X:0.##},{Y:0.##} {W:0.##}x{H:0.##})";
}

/// <summary>Four-sided logical pixel insets (padding or margin). Implicitly converts from a single pixel value.</summary>
public struct UiEdges
{
    public float Left, Top, Right, Bottom;

    public UiEdges(float uniform) { Left = Top = Right = Bottom = uniform; }
    public UiEdges(float leftRight, float topBottom) { Left = Right = leftRight; Top = Bottom = topBottom; }
    public UiEdges(float left, float top, float right, float bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }

    public static UiEdges Zero => default;
    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;

    public static implicit operator UiEdges(float uniform) => new(uniform);
    public static UiEdges operator +(UiEdges a, UiEdges b) => new(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom);
    public override string ToString() => $"({Left:0.##},{Top:0.##},{Right:0.##},{Bottom:0.##})";
}

public enum UiMouseButton { Left = 0, Right = 1, Middle = 2 }

[Flags]
public enum UiModifiers { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>Requested pointer cursor for the widget under the pointer.</summary>
public enum UiCursor { Arrow, Hand, IBeam, SizeWE, SizeNS, SizeNWSE, SizeNESW, Crosshair, Move }

/// <summary>Hardware-independent key identifiers consumed by the UI layer.</summary>
public enum UiKey
{
    Unknown = 0,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    Escape, Enter, Tab, Backspace, Delete, Insert, Home, End, PageUp, PageDown,
    Left, Right, Up, Down, Space,
    Minus, Equal, LeftBracket, RightBracket, Backslash, Semicolon, Apostrophe, Grave, Comma, Period, Slash,
    LeftShift, RightShift, LeftControl, RightControl, LeftAlt, RightAlt,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12
}
