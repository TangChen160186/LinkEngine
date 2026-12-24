using System.Numerics;

namespace LinkEngine.UI.Foundation;

/// <summary>Logical and framebuffer dimensions of the surface a frame is drawn onto.</summary>
public readonly struct UiSurface
{
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public int FramebufferWidth { get; }
    public int FramebufferHeight { get; }
    public float PixelRatio => LogicalWidth > 0 ? FramebufferWidth / (float)LogicalWidth : 1f;

    public UiSurface(int logicalWidth, int logicalHeight, int framebufferWidth, int framebufferHeight)
    {
        LogicalWidth = Math.Max(1, logicalWidth);
        LogicalHeight = Math.Max(1, logicalHeight);
        FramebufferWidth = Math.Max(1, framebufferWidth);
        FramebufferHeight = Math.Max(1, framebufferHeight);
    }
}

public enum UiTextureFormat { R8, RGBA8 }

/// <summary>Texture lifetime service used by font atlases and user images (implemented by a graphics backend).</summary>
public interface IUiTextureService
{
    int CreateTexture(int width, int height, ReadOnlySpan<byte> pixels, UiTextureFormat format, bool linearFilter = true, bool clamp = true);
    void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels);
    void DestroyTexture(int texture);
}

/// <summary>Graphics backend contract: executes one frame's recorded <see cref="UiFrameBuffer"/>.</summary>
public interface IUiBackend
{
    void Render(UiFrameBuffer frame, in UiSurface surface);
}

/// <summary>Optional diagnostics a backend may expose after <see cref="IUiBackend.Render"/>.</summary>
public interface IUiBackendDiagnostics
{
    int DrawCallCount { get; }
    int VertexCount { get; }
}

public enum UiCommandKind
{
    /// <summary>Filled rounded rectangle (circles are boxes with radius = half the box).</summary>
    Rect,
    /// <summary>Soft drop shadow of a rounded rectangle: Rect, Radius, Thickness = blur, Opacity = strength.</summary>
    Shadow,
    /// <summary>Rounded rectangle outline: Rect, Color, Radius, Thickness.</summary>
    Stroke,
    /// <summary>Backend texture quad: Rect, Color = tint, Radius, Texture, UVs, Flags bit0 = flipY.</summary>
    Texture,
    /// <summary>Single-channel glyph quad: Rect, Color, Texture, UVs.</summary>
    Glyph,
    /// <summary>Stroked segment P0→P1 with thickness.</summary>
    Line,
    /// <summary>Filled triangle P0/P1/P2.</summary>
    Triangle,
    /// <summary>Rotated rectangle: center = Rect.Center, W = length, H = thickness, Angle radians.</summary>
    RotatedRect,
    /// <summary>Backend-specific command.</summary>
    Custom
}

/// <summary>One recorded drawing command: pure data carrying the effective clip rectangle at record time.</summary>
public struct UiCommand
{
    public UiCommandKind Kind;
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
/// Backend-neutral frame command buffer recorded by <see cref="UiPainter"/> every frame. Commands are in logical
/// pixels (top-left origin, y down) and carry their effective clip rectangle. The buffer owns the clip, translation
/// and opacity state stacks; a backend replays the finished list without any graphics state.
/// </summary>
public sealed class UiFrameBuffer
{
    private readonly List<UiCommand> _commands = new(512);
    private readonly List<object> _payloads = new();
    private readonly List<UiRect> _clipStack = new();
    private readonly List<Vector2> _translateStack = new();
    private readonly List<float> _opacityStack = new();
    private UiRect _clip;
    private Vector2 _translate;
    private float _opacity = 1f;
    private UiSurface _surface;

    public IReadOnlyList<UiCommand> Commands => _commands;
    public IReadOnlyList<object> Payloads => _payloads;
    public int Count => _commands.Count;
    public UiRect CurrentClip => _clip;
    public Vector2 Translation => _translate;
    public float Opacity => _opacity;
    public UiSurface Surface => _surface;
    public int LogicalWidth => _surface.LogicalWidth;
    public int LogicalHeight => _surface.LogicalHeight;

    /// <summary>Starts a frame on the given surface: clears commands, payloads and state stacks.</summary>
    public void Begin(in UiSurface surface)
    {
        _commands.Clear(); _payloads.Clear();
        _clipStack.Clear(); _translateStack.Clear(); _opacityStack.Clear();
        _surface = surface;
        _clip = new UiRect(0, 0, surface.LogicalWidth, surface.LogicalHeight);
        _translate = Vector2.Zero; _opacity = 1f;
    }

    public void PushClip(UiRect rect) { _clipStack.Add(_clip); var r = Offset(rect); _clip = _clip.Clip(r); }

    public void PopClip()
    {
        if (_clipStack.Count > 0) { _clip = _clipStack[^1]; _clipStack.RemoveAt(_clipStack.Count - 1); }
        else _clip = new UiRect(0, 0, _surface.LogicalWidth, _surface.LogicalHeight);
    }

    public void PushTranslate(float dx, float dy) { _translateStack.Add(_translate); _translate += new Vector2(dx, dy); }

    public void PopTranslate()
    {
        if (_translateStack.Count > 0) { _translate = _translateStack[^1]; _translateStack.RemoveAt(_translateStack.Count - 1); }
        else _translate = Vector2.Zero;
    }

    public void PushOpacity(float multiplier) { _opacityStack.Add(_opacity); _opacity *= Math.Clamp(multiplier, 0f, 1f); }

    public void PopOpacity()
    {
        if (_opacityStack.Count > 0) { _opacity = _opacityStack[^1]; _opacityStack.RemoveAt(_opacityStack.Count - 1); }
        else _opacity = 1f;
    }

    private UiRect Offset(UiRect r) => _translate == Vector2.Zero ? r : new UiRect(r.X + _translate.X, r.Y + _translate.Y, r.W, r.H);
    private Vector2 Offset(Vector2 p) => p + _translate;
    private UiColor Fade(UiColor c) => _opacity >= 0.999f ? c : new UiColor(c.R, c.G, c.B, c.A * _opacity);

    public void FillRect(float x, float y, float w, float h, UiColor color, float radius = 0f) => FillRect(new UiRect(x, y, w, h), color, radius);

    public void FillRect(UiRect r, UiColor color, float radius = 0f)
    {
        if (r.W <= 0f || r.H <= 0f || color.A <= 0f) return;
        Add(new UiCommand { Kind = UiCommandKind.Rect, Rect = Offset(r), Color = Fade(color), Radius = MathF.Min(radius, MathF.Min(r.W, r.H) * 0.5f) });
    }

    public void Circle(float cx, float cy, float radius, UiColor color)
    {
        if (radius <= 0f) return;
        FillRect(new UiRect(cx - radius, cy - radius, radius * 2f, radius * 2f), color, radius);
    }

    public void Shadow(UiRect r, float radius, float blur, float opacity = 1f)
    {
        if (blur <= 0.1f || opacity <= 0f) return;
        Add(new UiCommand { Kind = UiCommandKind.Shadow, Rect = Offset(r), Radius = radius, Thickness = blur, Opacity = opacity * _opacity });
    }

    public void StrokeRect(float x, float y, float w, float h, UiColor color, float thickness, float radius = 0f) => StrokeRect(new UiRect(x, y, w, h), color, thickness, radius);

    public void StrokeRect(UiRect r, UiColor color, float thickness, float radius = 0f)
    {
        if (r.W <= 0f || r.H <= 0f || thickness <= 0f || color.A <= 0f) return;
        Add(new UiCommand { Kind = UiCommandKind.Stroke, Rect = Offset(r), Color = Fade(color), Radius = MathF.Min(radius, MathF.Min(r.W, r.H) * 0.5f), Thickness = thickness });
    }

    public void Texture(int texture, float x, float y, float w, float h, UiColor? tint = null, float radius = 0f, bool flipY = false, float u0 = 0, float v0 = 0, float u1 = 1, float v1 = 1)
    {
        if (texture == 0 || w <= 0f || h <= 0f) return;
        Add(new UiCommand
        {
            Kind = UiCommandKind.Texture, Rect = Offset(new UiRect(x, y, w, h)), Color = Fade(tint ?? UiColor.White), Radius = radius,
            Texture = texture, U0 = u0, V0 = v0, U1 = u1, V1 = v1, Flags = flipY ? 1 : 0
        });
    }

    public void Glyph(int atlasTexture, float x, float y, float w, float h, float u0, float v0, float u1, float v1, UiColor color)
    {
        if (w <= 0f || h <= 0f) return;
        var p = Offset(new Vector2(x, y));
        Add(new UiCommand { Kind = UiCommandKind.Glyph, Rect = new UiRect(p.X, p.Y, w, h), Color = Fade(color), Texture = atlasTexture, U0 = u0, V0 = v0, U1 = u1, V1 = v1 });
    }

    public void Line(float x0, float y0, float x1, float y1, UiColor color, float thickness = 1.5f)
    {
        if (color.A <= 0f || thickness <= 0f) return;
        var a = Offset(new Vector2(x0, y0)); var b = Offset(new Vector2(x1, y1));
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.001f) return;
        float half = thickness * 0.5f;
        var bounds = UiRect.FromLTRB(MathF.Min(a.X, b.X) - half, MathF.Min(a.Y, b.Y) - half, MathF.Max(a.X, b.X) + half, MathF.Max(a.Y, b.Y) + half);
        Add(new UiCommand { Kind = UiCommandKind.Line, Rect = bounds, Color = Fade(color), Thickness = thickness, P0 = a, P1 = b });
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, UiColor color)
    {
        if (color.A <= 0f) return;
        var ta = Offset(a); var tb = Offset(b); var tc = Offset(c);
        float minX = MathF.Min(ta.X, MathF.Min(tb.X, tc.X)), minY = MathF.Min(ta.Y, MathF.Min(tb.Y, tc.Y));
        float maxX = MathF.Max(ta.X, MathF.Max(tb.X, tc.X)), maxY = MathF.Max(ta.Y, MathF.Max(tb.Y, tc.Y));
        Add(new UiCommand { Kind = UiCommandKind.Triangle, Rect = UiRect.FromLTRB(minX, minY, maxX, maxY), Color = Fade(color), P0 = ta, P1 = tb, P2 = tc });
    }

    public void RotatedRect(float cx, float cy, float length, float thickness, float angleRad, UiColor color)
    {
        if (length <= 0f || thickness <= 0f || color.A <= 0f) return;
        var c = Offset(new Vector2(cx, cy));
        Add(new UiCommand { Kind = UiCommandKind.RotatedRect, Rect = new UiRect(c.X - length * 0.5f, c.Y - thickness * 0.5f, length, thickness), Color = Fade(color), Thickness = thickness, Angle = angleRad });
    }

    public void Custom(int customId, UiRect bounds, object payload = null)
    {
        int index = -1;
        if (payload != null) { index = _payloads.Count; _payloads.Add(payload); }
        Add(new UiCommand { Kind = UiCommandKind.Custom, Rect = Offset(bounds), CustomId = customId, DataIndex = index });
    }

    private void Add(UiCommand cmd)
    {
        cmd.Clip = _clip;
        _commands.Add(cmd);
    }

    public int CountOf(UiCommandKind kind)
    {
        int n = 0;
        for (int i = 0; i < _commands.Count; i++) if (_commands[i].Kind == kind) n++;
        return n;
    }
}
