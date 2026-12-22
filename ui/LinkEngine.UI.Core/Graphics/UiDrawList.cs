using System.Numerics;

namespace LinkEngine.UI.Core;

/// <summary>Logical and framebuffer dimensions of the surface a frame is drawn onto.</summary>
public readonly struct UiSurfaceInfo
{
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public int FramebufferWidth { get; }
    public int FramebufferHeight { get; }
    public float PixelRatio => LogicalWidth > 0 ? FramebufferWidth / (float)LogicalWidth : 1f;

    public UiSurfaceInfo(int logicalWidth, int logicalHeight, int framebufferWidth, int framebufferHeight)
    {
        LogicalWidth = Math.Max(1, logicalWidth);
        LogicalHeight = Math.Max(1, logicalHeight);
        FramebufferWidth = Math.Max(1, framebufferWidth);
        FramebufferHeight = Math.Max(1, framebufferHeight);
    }
}

public enum UiDrawCommandKind
{
    /// <summary>Filled rounded rectangle (also used for circles: radius = half the box).</summary>
    Rect,
    /// <summary>Soft drop shadow of a rounded rectangle: Rect = element rect, Radius = corner radius, Thickness = blur, Opacity = alpha scale.</summary>
    Shadow,
    /// <summary>Rounded rectangle outline: Rect, Color, Radius, Thickness.</summary>
    Stroke,
    /// <summary>Backend texture quad: Rect, Color = tint, Radius, Texture handle, UVs, Flags bit0 = flipY.</summary>
    Texture,
    /// <summary>Single-channel glyph quad from a font atlas: Rect, Color, Texture handle, UVs.</summary>
    Glyph,
    /// <summary>Stroked segment P0→P1 with thickness (round caps are a backend/batcher detail).</summary>
    Line,
    /// <summary>Filled triangle P0/P1/P2.</summary>
    Triangle,
    /// <summary>Rotated rectangle: Rect = axis-aligned bounds at angle 0 (center = Rect.Center, W = length, H = thickness), Angle in radians.</summary>
    RotatedRect,
    /// <summary>Backend-specific command (CustomId + optional payload object in <see cref="UiDrawList.Payloads"/>).</summary>
    Custom
}

/// <summary>
/// One recorded drawing command. Commands are pure data (no virtual calls, no graphics state) and carry the effective
/// clip rectangle active when they were recorded, so a backend can replay the list without a clip stack.
/// Fields are shared between kinds; the doc on <see cref="UiDrawCommandKind"/> describes which fields each kind uses.
/// </summary>
public struct UiDrawCommand
{
    public UiDrawCommandKind Kind;
    public UiRect Rect;
    public UiRect Clip;
    public UiColor Color;
    public float Radius;
    public float Thickness;
    public float Opacity;
    public float Angle;
    public Vector2 P0, P1, P2;
    public float U0, V0, U1, V1;
    public int Texture;
    public int Flags;
    public int CustomId;
    public int DataIndex;
}

/// <summary>
/// Backend-neutral display list recorded by the UI layer each frame. It is the only drawing surface widgets,
/// retained controls and custom controls write to; the toolkit itself never calls a graphics API. Commands are
/// expressed in logical pixels (top-left origin, y down) and carry their effective clip rectangle.
/// <para>
/// A graphics backend implements <see cref="IUiRenderer"/> (a single <c>Render(UiDrawList, UiSurfaceInfo)</c> entry
/// point) and consumes this list: either directly (native rounded rects / text / images), or through the reusable
/// <see cref="UiSdfBatcher"/> which converts the list into the batched SDF vertex stream used by the shipped shader.
/// </para>
/// </summary>
public sealed class UiDrawList
{
    private readonly List<UiDrawCommand> _commands = new(256);
    private readonly List<object> _payloads = new();
    private readonly List<UiRect> _clipStack = new();
    private UiRect _clip;
    private UiSurfaceInfo _surface;

    public IReadOnlyList<UiDrawCommand> Commands => _commands;
    /// <summary>Payload objects referenced by <see cref="UiDrawCommand.DataIndex"/> of Custom commands.</summary>
    public IReadOnlyList<object> Payloads => _payloads;
    public int Count => _commands.Count;
    public UiRect CurrentClip => _clip;
    public int ClipDepth => _clipStack.Count;
    public UiSurfaceInfo Surface => _surface;
    public float PixelRatio => _surface.PixelRatio;
    public int LogicalWidth => _surface.LogicalWidth;
    public int LogicalHeight => _surface.LogicalHeight;

    /// <summary>Starts a new frame on the given surface: clears commands/payloads and resets the clip to the full viewport.</summary>
    public void Begin(in UiSurfaceInfo surface)
    {
        _commands.Clear(); _payloads.Clear(); _clipStack.Clear();
        _surface = surface;
        _clip = new UiRect(0, 0, surface.LogicalWidth, surface.LogicalHeight);
    }

    public void Clear() { _commands.Clear(); _payloads.Clear(); _clipStack.Clear(); }

    // ================================================================ clip stack
    public void PushClip(UiRect rect)
    {
        _clipStack.Add(_clip);
        _clip = _clip.Clip(rect);
    }

    public void PopClip()
    {
        if (_clipStack.Count > 0)
        {
            _clip = _clipStack[^1];
            _clipStack.RemoveAt(_clipStack.Count - 1);
        }
        else _clip = new UiRect(0, 0, _surface.LogicalWidth, _surface.LogicalHeight);
    }

    // ================================================================ recording primitives
    public void DrawRect(float x, float y, float w, float h, UiColor color, float radius = 0f) => DrawRect(new UiRect(x, y, w, h), color, radius);

    public void DrawRect(UiRect r, UiColor color, float radius = 0f)
    {
        if (r.W <= 0f || r.H <= 0f || color.A <= 0f) return;
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Rect, Rect = r, Color = color, Radius = MathF.Min(radius, MathF.Min(r.W, r.H) * 0.5f) });
    }

    public void DrawCircle(float cx, float cy, float radius, UiColor color) => DrawRect(cx - radius, cy - radius, radius * 2f, radius * 2f, color, radius);

    public void DrawShadow(float x, float y, float w, float h, float radius, float blur, float opacity = 1f)
        => DrawShadow(new UiRect(x, y, w, h), radius, blur, opacity);

    public void DrawShadow(UiRect r, float radius, float blur, float opacity = 1f)
    {
        if (blur <= 0.1f || opacity <= 0f) return;
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Shadow, Rect = r, Radius = radius, Thickness = blur, Opacity = opacity });
    }

    public void DrawStroke(float x, float y, float w, float h, UiColor color, float thickness, float radius = 0f) => DrawStroke(new UiRect(x, y, w, h), color, thickness, radius);

    public void DrawStroke(UiRect r, UiColor color, float thickness, float radius = 0f)
    {
        if (r.W <= 0f || r.H <= 0f || thickness <= 0f || color.A <= 0f) return;
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Stroke, Rect = r, Color = color, Radius = MathF.Min(radius, MathF.Min(r.W, r.H) * 0.5f), Thickness = thickness });
    }

    public void DrawTexture(int texture, float x, float y, float w, float h, UiColor? tint = null, float radius = 0f, bool flipY = false, float u0 = 0, float v0 = 0, float u1 = 1, float v1 = 1)
        => DrawTexture(texture, new UiRect(x, y, w, h), tint, radius, flipY, u0, v0, u1, v1);

    public void DrawTexture(int texture, UiRect r, UiColor? tint = null, float radius = 0f, bool flipY = false, float u0 = 0, float v0 = 0, float u1 = 1, float v1 = 1)
    {
        if (texture == 0 || r.W <= 0f || r.H <= 0f) return;
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Texture, Rect = r, Color = tint ?? UiColor.White, Radius = radius, Texture = texture, U0 = u0, V0 = v0, U1 = u1, V1 = v1, Flags = flipY ? 1 : 0 });
    }

    public void DrawGlyph(int atlasTexture, float x, float y, float w, float h, float u0, float v0, float u1, float v1, UiColor color)
    {
        if (w <= 0f || h <= 0f) return;
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Glyph, Rect = new UiRect(x, y, w, h), Color = color, Texture = atlasTexture, U0 = u0, V0 = v0, U1 = u1, V1 = v1 });
    }

    public void DrawRotatedRect(float cx, float cy, float length, float thickness, float angleRad, UiColor color)
    {
        if (length <= 0f || thickness <= 0f || color.A <= 0f) return;
        Add(new UiDrawCommand
        {
            Kind = UiDrawCommandKind.RotatedRect, Rect = new UiRect(cx - length * 0.5f, cy - thickness * 0.5f, length, thickness),
            Color = color, Thickness = thickness, Angle = angleRad
        });
    }

    public void DrawLine(float x0, float y0, float x1, float y1, UiColor color, float thickness = 1.5f)
    {
        float dx = x1 - x0, dy = y1 - y0;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.001f) return;
        float half = MathF.Max(0f, thickness) * 0.5f;
        float minX = MathF.Min(x0, x1) - half, minY = MathF.Min(y0, y1) - half, maxX = MathF.Max(x0, x1) + half, maxY = MathF.Max(y0, y1) + half;
        Add(new UiDrawCommand
        {
            Kind = UiDrawCommandKind.Line, Rect = UiRect.FromLTRB(minX, minY, maxX, maxY),
            Color = color, Thickness = thickness, P0 = new Vector2(x0, y0), P1 = new Vector2(x1, y1)
        });
    }

    public void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, UiColor color)
    {
        float minX = MathF.Min(a.X, MathF.Min(b.X, c.X)), minY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
        float maxX = MathF.Max(a.X, MathF.Max(b.X, c.X)), maxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Triangle, Rect = UiRect.FromLTRB(minX, minY, maxX, maxY), Color = color, P0 = a, P1 = b, P2 = c });
    }

    /// <summary>
    /// Records a backend-specific command (e.g. an embedded native view or GPU pass). Backends that do not understand
    /// <paramref name="customId"/> should ignore it; the built-in SDF batcher ignores custom commands by design.
    /// </summary>
    public void DrawCustom(int customId, UiRect bounds, object payload = null)
    {
        int index = -1;
        if (payload != null) { index = _payloads.Count; _payloads.Add(payload); }
        Add(new UiDrawCommand { Kind = UiDrawCommandKind.Custom, Rect = bounds, CustomId = customId, DataIndex = index });
    }

    private void Add(UiDrawCommand cmd)
    {
        cmd.Clip = _clip;
        _commands.Add(cmd);
    }

    public int CountOf(UiDrawCommandKind kind)
    {
        int n = 0;
        for (int i = 0; i < _commands.Count; i++) if (_commands[i].Kind == kind) n++;
        return n;
    }
}
