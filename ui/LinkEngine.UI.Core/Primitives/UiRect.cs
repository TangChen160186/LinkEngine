using System.Numerics;

namespace LinkEngine.UI.Core;

/// <summary>Logical-pixel rectangle in top-left origin coordinates (y down), the coordinate space of the UI layer.</summary>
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
    public UiRect Inset(float dx, float dy, float dx2, float dy2) => new(X + dx, Y + dy, MathF.Max(0, W - dx - dx2), MathF.Max(0, H - dy - dy2));
    public UiRect Inset(UiInsets t) => Inset(t.Left, t.Top, t.Right, t.Bottom);
    public UiRect Offset(float dx, float dy) => new(X + dx, Y + dy, W, H);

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
    public static UiRect FromSize(float x, float y, Vector2 size) => new(x, y, size.X, size.Y);
    public static UiRect FromCenter(Vector2 center, float w, float h) => new(center.X - w * 0.5f, center.Y - h * 0.5f, w, h);

    public bool Equals(UiRect o) => X == o.X && Y == o.Y && W == o.W && H == o.H;
    public override bool Equals(object obj) => obj is UiRect o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(X, Y, W, H);
    public static bool operator ==(UiRect a, UiRect b) => a.Equals(b);
    public static bool operator !=(UiRect a, UiRect b) => !a.Equals(b);

    public override string ToString() => $"({X:0.##},{Y:0.##} {W:0.##}x{H:0.##})";
}

/// <summary>Four-sided logical pixel insets (padding, margin, border thickness per side).</summary>
public struct UiInsets
{
    public float Left, Top, Right, Bottom;

    public UiInsets(float uniform) { Left = Top = Right = Bottom = uniform; }
    public UiInsets(float left, float top, float right, float bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }

    public static UiInsets Zero => default;
    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;
}
