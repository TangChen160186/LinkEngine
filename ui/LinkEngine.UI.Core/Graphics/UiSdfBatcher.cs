using System.Numerics;

namespace LinkEngine.UI.Core;

/// <summary>One draw batch produced by <see cref="UiSdfBatcher"/>: a contiguous vertex run with one texture and one scissor rect.</summary>
public struct UiSdfBatch
{
    public int FirstVertex;
    public int VertexCount;
    /// <summary>Backend texture handle bound for this batch (0 = untextured).</summary>
    public int Texture;
    /// <summary>Logical-pixel scissor rectangle (effective clip of the commands in this batch).</summary>
    public UiRect Clip;
}

/// <summary>
/// Optional reusable translation from <see cref="UiDrawList"/> to the batched SDF vertex stream expected by the
/// toolkit's reference shader (16 floats per vertex: position, uv, colour, local position, shape(hw,hh,radius,spread),
/// mode, softness). It is pure data processing — no graphics API — so any backend that uses the reference shader
/// (OpenGL / Vulkan / D3D / software) can share it. Backends with native primitives can ignore it and consume
/// <see cref="UiDrawList"/> directly.
/// </summary>
public sealed class UiSdfBatcher
{
    public const int FloatsPerVertex = 16;
    public readonly List<float> Vertices = new();
    public readonly List<UiSdfBatch> Batches = new();
    public int VertexCount => Vertices.Count / FloatsPerVertex;
    public int BatchCount => Batches.Count;

    private int _batchStart, _batchTexture;
    private UiRect _batchClip;
    private bool _hasBatch;

    public void Clear() { Vertices.Clear(); Batches.Clear(); _hasBatch = false; }

    /// <summary>Rebuilds vertices and batches from a draw list (lists are reused between frames).</summary>
    public void Build(UiDrawList drawList)
    {
        Clear();
        if (drawList == null) return;
        var commands = drawList.Commands;
        for (int i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            int texture = cmd.Kind == UiDrawCommandKind.Texture || cmd.Kind == UiDrawCommandKind.Glyph ? cmd.Texture : 0;
            int before = VertexCount;
            Emit(cmd);
            int after = VertexCount;
            if (after == before) continue; // custom / empty command produced no geometry

            if (_hasBatch && (texture != _batchTexture || cmd.Clip != _batchClip))
            {
                Batches.Add(new UiSdfBatch { FirstVertex = _batchStart, VertexCount = before - _batchStart, Texture = _batchTexture, Clip = _batchClip });
                _hasBatch = false;
            }
            if (!_hasBatch)
            {
                _hasBatch = true; _batchStart = before; _batchTexture = texture; _batchClip = cmd.Clip;
            }
        }
        if (_hasBatch)
        {
            Batches.Add(new UiSdfBatch { FirstVertex = _batchStart, VertexCount = VertexCount - _batchStart, Texture = _batchTexture, Clip = _batchClip });
            _hasBatch = false;
        }
    }

    private void Emit(in UiDrawCommand cmd)
    {
        switch (cmd.Kind)
        {
            case UiDrawCommandKind.Rect:
                EmitFilledRect(cmd.Rect, cmd.Color, cmd.Radius);
                break;
            case UiDrawCommandKind.Shadow:
                EmitShadow(cmd.Rect, cmd.Radius, cmd.Thickness, cmd.Opacity);
                break;
            case UiDrawCommandKind.Stroke:
                EmitStroke(cmd.Rect, cmd.Color, cmd.Radius, cmd.Thickness);
                break;
            case UiDrawCommandKind.Texture:
                EmitTexture(cmd);
                break;
            case UiDrawCommandKind.Glyph:
                EmitGlyph(cmd);
                break;
            case UiDrawCommandKind.Line:
                EmitLine(cmd.P0, cmd.P1, cmd.Color, cmd.Thickness);
                break;
            case UiDrawCommandKind.Triangle:
                EmitTriangle(cmd.P0, cmd.P1, cmd.P2, cmd.Color);
                break;
            case UiDrawCommandKind.RotatedRect:
                EmitRotatedRect(cmd.Rect.X + cmd.Rect.W * 0.5f, cmd.Rect.Y + cmd.Rect.H * 0.5f, cmd.Rect.W, cmd.Thickness, cmd.Angle, cmd.Color);
                break;
            // Custom commands are backend-specific data: the SDF batcher intentionally ignores them.
        }
    }

    private void EmitFilledRect(UiRect r, UiColor c, float radius)
    {
        if (r.W <= 0f || r.H <= 0f || c.A <= 0f) return;
        radius = MathF.Min(radius, MathF.Min(r.W, r.H) * 0.5f);
        AddQuad(r, 0, 0, 0, 0, c, r.W * 0.5f, r.H * 0.5f, radius, 0);
    }

    private void EmitShadow(UiRect rect, float radius, float blur, float opacity)
    {
        if (blur <= 0.1f || opacity <= 0f) return;
        float b = blur;
        var r = new UiRect(rect.X - b, rect.Y - b + blur * 0.25f, rect.W + b * 2, rect.H + b * 2);
        var c = new UiColor(0, 0, 0, 0.42f * opacity);
        AddQuad(r, 0, 0, 0, 0, c, r.W * 0.5f, r.H * 0.5f, radius + b, 0, b * 1.6f);
    }

    private void EmitStroke(UiRect r, UiColor c, float radius, float thickness)
    {
        if (r.W <= 0f || r.H <= 0f || thickness <= 0f || c.A <= 0f) return;
        radius = MathF.Min(radius, MathF.Min(r.W, r.H) * 0.5f);
        AddQuad(r, 0, 0, 0, 0, c, r.W * 0.5f, r.H * 0.5f, radius, 3, thickness);
    }

    private void EmitTexture(in UiDrawCommand cmd)
    {
        if (cmd.Texture == 0 || cmd.Rect.W <= 0f || cmd.Rect.H <= 0f) return;
        bool flipY = (cmd.Flags & 1) != 0;
        float va = flipY ? cmd.V1 : cmd.V0, vb = flipY ? cmd.V0 : cmd.V1;
        AddQuad(cmd.Rect, cmd.U0, va, cmd.U1, vb, cmd.Color, cmd.Rect.W * 0.5f, cmd.Rect.H * 0.5f, cmd.Radius, 1);
    }

    private void EmitGlyph(in UiDrawCommand cmd)
    {
        if (cmd.Rect.W <= 0f || cmd.Rect.H <= 0f) return;
        AddQuad(cmd.Rect, cmd.U0, cmd.V0, cmd.U1, cmd.V1, cmd.Color, cmd.Rect.W * 0.5f, cmd.Rect.H * 0.5f, 0f, 2);
    }

    private void EmitLine(Vector2 a, Vector2 b, UiColor color, float thickness)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.001f) return;
        EmitRotatedRect((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f, len, thickness, MathF.Atan2(dy, dx), color);
        if (thickness >= 1.8f)
        {
            float rr = thickness * 0.5f * 0.85f;
            EmitFilledRect(new UiRect(a.X - rr, a.Y - rr, rr * 2f, rr * 2f), color, rr);
            EmitFilledRect(new UiRect(b.X - rr, b.Y - rr, rr * 2f, rr * 2f), color, rr);
        }
    }

    private void EmitRotatedRect(float cx, float cy, float length, float thickness, float angleRad, UiColor color)
    {
        if (length <= 0f || thickness <= 0f || color.A <= 0f) return;
        float c = MathF.Cos(angleRad), s = MathF.Sin(angleRad);
        float hx = c * length * 0.5f, hy = s * length * 0.5f;
        float nx = -s * thickness * 0.5f, ny = c * thickness * 0.5f;
        float x0 = cx - hx, y0 = cy - hy, x1 = cx + hx, y1 = cy + hy;
        AddVertex(x0 - nx, y0 - ny, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(x1 - nx, y1 - ny, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(x1 + nx, y1 + ny, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(x0 - nx, y0 - ny, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(x1 + nx, y1 + ny, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(x0 + nx, y0 + ny, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
    }

    private void EmitTriangle(Vector2 a, Vector2 b, Vector2 c, UiColor color)
    {
        AddVertex(a.X, a.Y, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(b.X, b.Y, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        AddVertex(c.X, c.Y, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
    }

    private void AddVertex(float x, float y, float u, float v, UiColor c, float lx, float ly, float hw, float hh, float rad, float mode, float soft, float spread = 0f)
    {
        Vertices.Add(x); Vertices.Add(y); Vertices.Add(u); Vertices.Add(v);
        Vertices.Add(c.R); Vertices.Add(c.G); Vertices.Add(c.B); Vertices.Add(c.A);
        Vertices.Add(lx); Vertices.Add(ly);
        Vertices.Add(hw); Vertices.Add(hh); Vertices.Add(rad); Vertices.Add(spread);
        Vertices.Add(mode); Vertices.Add(soft);
    }

    private void AddQuad(UiRect r, float u0, float v0, float u1, float v1, UiColor c, float hw, float hh, float rad, float mode, float soft = 0f, float spread = 0f)
    {
        float ax = r.X, ay = r.Y, bx = r.Right, by = r.Bottom;
        float lx = -hw, ly = -hh, rx = hw, ry = hh;
        AddVertex(ax, ay, u0, v0, c, lx, ly, hw, hh, rad, mode, soft, spread);
        AddVertex(bx, ay, u1, v0, c, rx, ly, hw, hh, rad, mode, soft, spread);
        AddVertex(bx, by, u1, v1, c, rx, ry, hw, hh, rad, mode, soft, spread);
        AddVertex(ax, ay, u0, v0, c, lx, ly, hw, hh, rad, mode, soft, spread);
        AddVertex(bx, by, u1, v1, c, rx, ry, hw, hh, rad, mode, soft, spread);
        AddVertex(ax, by, u0, v1, c, lx, ry, hw, hh, rad, mode, soft, spread);
    }
}
