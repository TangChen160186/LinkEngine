using System.Numerics;

namespace LinkEngine.UI.Core;

// ================================================================ icon shape model
// Icons are pure data: a list of vector shapes authored on a 24x24 grid. The painter maps them to the generic
// UiDrawList commands, so any backend can draw them and users can register their own icons without touching
// rendering code.

public abstract class UiIconShape
{
    /// <summary>Multiplies the draw colour's alpha (translucent fills / highlights).</summary>
    public float Alpha = 1f;
}

/// <summary>A stroked segment with round caps. Width 0 = the family default stroke (2 grid units).</summary>
public sealed class UiIconLineShape : UiIconShape { public float X0, Y0, X1, Y1, Width; }

/// <summary>Connected segments through all points, with round joins/caps; default stroke weight.</summary>
public sealed class UiIconPolylineShape : UiIconShape { public float[] Points = Array.Empty<float>(); }

public sealed class UiIconArcShape : UiIconShape { public float Cx, Cy, R, A0, A1, Width; }

public enum UiIconCircleMode { Stroke, Fill }
public sealed class UiIconCircleShape : UiIconShape { public float Cx, Cy, R, Width; public UiIconCircleMode Mode = UiIconCircleMode.Stroke; }

public sealed class UiIconDotShape : UiIconShape { public float Cx, Cy, R; }

public sealed class UiIconRoundRectShape : UiIconShape { public float X, Y, W, H, Radius, Width; public bool Filled; }

public sealed class UiIconTriangleShape : UiIconShape { public Vector2 A, B, C; }

/// <summary>Named icon definition (usually built with <see cref="UiIconBuilder"/>).</summary>
public sealed class UiIconDefinition
{
    public string Name { get; set; } = "";
    public List<UiIconShape> Shapes { get; } = new();
}

/// <summary>Fluent authoring API on the 24x24 icon grid used by the built-in "LE Line" family and user icons.</summary>
public sealed class UiIconBuilder
{
    private readonly UiIconDefinition _def;
    internal UiIconBuilder(UiIconDefinition def) { _def = def; }

    /// <summary>The definition being authored (also lets an owner build a definition outside a registry).</summary>
    public UiIconDefinition Definition => _def;

    public UiIconBuilder Line(float x0, float y0, float x1, float y1, float width = 0f, float alpha = 1f)
    { _def.Shapes.Add(new UiIconLineShape { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Width = width, Alpha = alpha }); return this; }

    public UiIconBuilder Poly(params float[] pts)
    { _def.Shapes.Add(new UiIconPolylineShape { Points = (float[])pts.Clone() }); return this; }

    public UiIconBuilder Arc(float cx, float cy, float r, float a0, float a1, float width = 0f)
    { _def.Shapes.Add(new UiIconArcShape { Cx = cx, Cy = cy, R = r, A0 = a0, A1 = a1, Width = width }); return this; }

    /// <summary>Stroked circle (width 0 = default stroke).</summary>
    public UiIconBuilder Circle(float cx, float cy, float r, float width = 0f, float alpha = 1f)
    { _def.Shapes.Add(new UiIconCircleShape { Cx = cx, Cy = cy, R = r, Width = width, Mode = UiIconCircleMode.Stroke, Alpha = alpha }); return this; }

    /// <summary>Filled circle (dot).</summary>
    public UiIconBuilder Dot(float cx, float cy, float r, float alpha = 1f)
    { _def.Shapes.Add(new UiIconDotShape { Cx = cx, Cy = cy, R = r, Alpha = alpha }); return this; }

    /// <summary>Filled circle using the explicit fill shape (kept for clarity when mixing with strokes).</summary>
    public UiIconBuilder FillCircle(float cx, float cy, float r, float alpha = 1f)
    { _def.Shapes.Add(new UiIconCircleShape { Cx = cx, Cy = cy, R = r, Mode = UiIconCircleMode.Fill, Alpha = alpha }); return this; }

    public UiIconBuilder RoundRect(float x, float y, float w, float h, float radius = 2f, float width = 0f, float alpha = 1f)
    { _def.Shapes.Add(new UiIconRoundRectShape { X = x, Y = y, W = w, H = h, Radius = radius, Width = width, Filled = false, Alpha = alpha }); return this; }

    public UiIconBuilder FillRoundRect(float x, float y, float w, float h, float radius, float alpha = 1f)
    { _def.Shapes.Add(new UiIconRoundRectShape { X = x, Y = y, W = w, H = h, Radius = radius, Filled = true, Alpha = alpha }); return this; }

    public UiIconBuilder Triangle(float ax, float ay, float bx, float by, float cx, float cy, float alpha = 1f)
    { _def.Shapes.Add(new UiIconTriangleShape { A = new Vector2(ax, ay), B = new Vector2(bx, by), C = new Vector2(cx, cy), Alpha = alpha }); return this; }
}

/// <summary>Paints icon definitions through the generic renderer using the "LE Line" optical rules (24 grid, 2u round stroke).</summary>
public static class UiIconPainter
{
    public static void Draw(UiDrawList r, UiIconDefinition def, float x, float y, float size, UiColor color)
    {
        if (def == null || r == null || size <= 0.5f) return;
        float u = size / 24f;
        float defaultThickness = MathF.Max(1.2f, 2.0f * u);
        float Stroke(float w) => w > 0 ? MathF.Max(1.15f, w * u) : defaultThickness;
        Vector2 P(float px, float py) => new(x + px * u, y + py * u);
        static UiColor A(UiColor c, float a) => new(c.R, c.G, c.B, c.A * a);
        void Seg(float x0, float y0, float x1, float y1, float t, UiColor col) => r.DrawLine(x + x0 * u, y + y0 * u, x + x1 * u, y + y1 * u, col, t);
        void LineWithCaps(float x0, float y0, float x1, float y1, float t, UiColor col)
        {
            Seg(x0, y0, x1, y1, t, col);
            r.DrawCircle(x + x0 * u, y + y0 * u, t * 0.5f, col);
            r.DrawCircle(x + x1 * u, y + y1 * u, t * 0.5f, col);
        }

        foreach (var shape in def.Shapes)
        {
            if (shape is UiIconLineShape line)
            {
                var col = A(color, shape.Alpha);
                LineWithCaps(line.X0, line.Y0, line.X1, line.Y1, Stroke(line.Width), col);
            }
            else if (shape is UiIconPolylineShape poly)
            {
                var col = A(color, shape.Alpha);
                var p = poly.Points;
                for (int i = 0; i + 3 < p.Length; i += 2) Seg(p[i], p[i + 1], p[i + 2], p[i + 3], defaultThickness, col);
                for (int i = 0; i + 1 < p.Length; i += 2) r.DrawCircle(x + p[i] * u, y + p[i + 1] * u, defaultThickness * 0.5f, col);
            }
            else if (shape is UiIconArcShape arc)
            {
                var col = A(color, shape.Alpha);
                float t = Stroke(arc.Width);
                int n = Math.Max(3, (int)MathF.Ceiling(MathF.Abs(arc.A1 - arc.A0) / 12f));
                float px = 0, py = 0;
                for (int i = 0; i <= n; i++)
                {
                    float a = (arc.A0 + (arc.A1 - arc.A0) * i / n) * MathF.PI / 180f;
                    float qx = arc.Cx + MathF.Cos(a) * arc.R, qy = arc.Cy + MathF.Sin(a) * arc.R;
                    if (i > 0) Seg(px, py, qx, qy, t, col);
                    r.DrawCircle(x + qx * u, y + qy * u, t * 0.5f, col);
                    px = qx; py = qy;
                }
            }
            else if (shape is UiIconCircleShape circle)
            {
                var col = A(color, shape.Alpha);
                if (circle.Mode == UiIconCircleMode.Fill)
                    r.DrawCircle(x + circle.Cx * u, y + circle.Cy * u, circle.R * u, col);
                else
                    r.DrawStroke(x + (circle.Cx - circle.R) * u, y + (circle.Cy - circle.R) * u, circle.R * 2f * u, circle.R * 2f * u, col, Stroke(circle.Width), circle.R * u);
            }
            else if (shape is UiIconDotShape dot)
            {
                r.DrawCircle(x + dot.Cx * u, y + dot.Cy * u, dot.R * u, A(color, shape.Alpha));
            }
            else if (shape is UiIconRoundRectShape rr)
            {
                var col = A(color, shape.Alpha);
                if (rr.Filled) r.DrawRect(x + rr.X * u, y + rr.Y * u, rr.W * u, rr.H * u, col, rr.Radius * u);
                else r.DrawStroke(x + rr.X * u, y + rr.Y * u, rr.W * u, rr.H * u, col, Stroke(rr.Width), rr.Radius * u);
            }
            else if (shape is UiIconTriangleShape tri)
            {
                r.DrawTriangle(P(tri.A.X, tri.A.Y), P(tri.B.X, tri.B.Y), P(tri.C.X, tri.C.Y), A(color, shape.Alpha));
            }
        }
    }
}

/// <summary>Ordered registry of named icons. <see cref="Default"/> ships the built-in family; add custom icons via Register.</summary>
public sealed class UiIconRegistry
{
    private readonly Dictionary<string, UiIconDefinition> _defs = new(StringComparer.Ordinal);
    private readonly List<string> _names = new();
    private readonly UiIconDefinition _fallback = new UiIconBuilder(new UiIconDefinition { Name = "__fallback" }).RoundRect(4, 4, 16, 16, 6).Dot(12, 12, 1.8f).Definition;

    public IReadOnlyList<string> Names => _names;
    public int Count => _names.Count;
    public bool Contains(string name) => name != null && _defs.ContainsKey(name);

    public UiIconDefinition this[string name] { get => Get(name); set => Register(name, value); }

    public UiIconDefinition Register(UiIconDefinition def)
    {
        if (def == null) throw new ArgumentNullException(nameof(def));
        if (string.IsNullOrEmpty(def.Name)) throw new ArgumentException("Icon definition needs a name", nameof(def));
        if (!_defs.ContainsKey(def.Name)) _names.Add(def.Name);
        _defs[def.Name] = def;
        return def;
    }

    public UiIconDefinition Register(string name, Action<UiIconBuilder> build)
    {
        var def = new UiIconDefinition { Name = name };
        build?.Invoke(new UiIconBuilder(def));
        return Register(def);
    }

    public UiIconDefinition Register(string name, UiIconDefinition def)
    {
        if (def == null) throw new ArgumentNullException(nameof(def));
        def.Name = name;
        return Register(def);
    }

    public bool Remove(string name)
    {
        if (name == null || !_defs.Remove(name)) return false;
        _names.Remove(name);
        return true;
    }

    public bool TryGet(string name, out UiIconDefinition def)
    {
        def = null;
        return !string.IsNullOrEmpty(name) && _defs.TryGetValue(name, out def);
    }

    public UiIconDefinition Get(string name) => TryGet(name, out var def) ? def : null;

    /// <summary>Definition for <paramref name="name"/> or the generic placeholder glyph when missing.</summary>
    public UiIconDefinition GetOrFallback(string name) => TryGet(name, out var def) ? def : _fallback;

    public void Draw(UiDrawList renderer, string name, float x, float y, float size, UiColor color)
        => UiIconPainter.Draw(renderer, GetOrFallback(name), x, y, size, color);

    /// <summary>Creates an independent registry with the same definitions (built-ins + user icons) so instances can diverge.</summary>
    public UiIconRegistry Clone()
    {
        var copy = new UiIconRegistry();
        foreach (var name in _names) copy.Register(_defs[name]);
        return copy;
    }

    public static UiIconRegistry Default { get; } = new();
}
