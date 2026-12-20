using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Rendering;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.UI;

/// <summary>Batched SDF UI renderer: solid rounded rectangles, soft shadows, borders, textures, font glyphs and plain triangles.</summary>
public sealed class UiRenderer : IDisposable
{
    private const int FloatsPerVertex = 16;
    private GlProgram _program;
    private int _vao, _vbo;
    private readonly List<float> _verts = new();
    private readonly List<RectF> _clipStack = new();
    private int _boundTexture = -1;
    private RectF _currentClip;
    public float PixelRatio { get; private set; } = 1f;
    public int LogicalWidth { get; private set; }
    public int LogicalHeight { get; private set; }
    public int FramebufferWidth { get; private set; }
    public int FramebufferHeight { get; private set; }
    public int DrawCallCount { get; private set; }
    public int VertexCount { get; private set; }

    private const string VertexShader = """
#version 450 core
layout(location = 0) in vec2 aPos;
layout(location = 1) in vec2 aUV;
layout(location = 2) in vec4 aColor;
layout(location = 3) in vec2 aLocal;
layout(location = 4) in vec4 aShape;
layout(location = 5) in float aMode;
layout(location = 6) in float aSoft;
uniform vec2 uViewport;
out vec2 vUV; out vec4 vColor; out vec2 vLocal; out vec4 vShape; flat out int vMode; out float vSoft;
void main()
{
    vec2 ndc = vec2(aPos.x / uViewport.x * 2.0 - 1.0, 1.0 - aPos.y / uViewport.y * 2.0);
    gl_Position = vec4(ndc, 0.0, 1.0);
    vUV = aUV; vColor = aColor; vLocal = aLocal; vShape = aShape; vMode = int(aMode + 0.5); vSoft = aSoft;
}
""";

    private const string FragmentShader = """
#version 450 core
in vec2 vUV; in vec4 vColor; in vec2 vLocal; in vec4 vShape; flat in int vMode; in float vSoft;
layout(binding = 0) uniform sampler2D uTexture;
out vec4 FragColor;

float SdRoundBox(vec2 p, vec2 b, float r)
{
    r = min(r, min(b.x, b.y));
    vec2 q = abs(p) - b + vec2(r);
    return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - r;
}

void main()
{
    if (vMode == 4) { FragColor = vColor; return; }
    float d = SdRoundBox(vLocal, vShape.xy, vShape.z);
    if (vMode == 0)
    {
        float cov;
        if (vSoft > 0.001) cov = clamp(0.5 - d / max(vSoft, 0.001), 0.0, 1.0);
        else cov = clamp(0.5 - d, 0.0, 1.0);
        FragColor = vec4(vColor.rgb, vColor.a * cov);
    }
    else if (vMode == 3)
    {
        float cov = clamp(vSoft * 0.5 + 0.5 - abs(d + vSoft * 0.5), 0.0, 1.0);
        FragColor = vec4(vColor.rgb, vColor.a * cov);
    }
    else if (vMode == 1)
    {
        float cov = clamp(0.5 - d, 0.0, 1.0);
        vec4 t = texture(uTexture, vUV);
        FragColor = vec4(t.rgb * vColor.rgb, t.a * vColor.a * cov);
    }
    else if (vMode == 2)
    {
        float cov = clamp(0.5 - d, 0.0, 1.0) * texture(uTexture, vUV).r;
        FragColor = vec4(vColor.rgb, vColor.a * cov);
    }
    else FragColor = vColor;
}
""";

    public UiRenderer()
    {
        _program = GlProgram.CreateGraphics("LinkEngineUI", VertexShader, FragmentShader, out string err);
        if (!_program.Valid) Logger.Error("UI shader failed: " + err, "UI");
        _vao = GL.GenVertexArray(); _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao); GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, 64 * 4096, IntPtr.Zero, BufferUsageHint.StreamDraw);
        int stride = FloatsPerVertex * sizeof(float);
        GL.EnableVertexAttribArray(0); GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1); GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 2 * 4);
        GL.EnableVertexAttribArray(2); GL.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, 4 * 4);
        GL.EnableVertexAttribArray(3); GL.VertexAttribPointer(3, 2, VertexAttribPointerType.Float, false, stride, 8 * 4);
        GL.EnableVertexAttribArray(4); GL.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, stride, 10 * 4);
        GL.EnableVertexAttribArray(5); GL.VertexAttribPointer(5, 1, VertexAttribPointerType.Float, false, stride, 14 * 4);
        GL.EnableVertexAttribArray(6); GL.VertexAttribPointer(6, 1, VertexAttribPointerType.Float, false, stride, 15 * 4);
        GL.BindVertexArray(0); GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    public void Begin(int logicalWidth, int logicalHeight, int framebufferWidth, int framebufferHeight)
    {
        LogicalWidth = Math.Max(1, logicalWidth); LogicalHeight = Math.Max(1, logicalHeight);
        FramebufferWidth = Math.Max(1, framebufferWidth); FramebufferHeight = Math.Max(1, framebufferHeight);
        PixelRatio = FramebufferWidth / (float)LogicalWidth;
        GL.Viewport(0, 0, FramebufferWidth, FramebufferHeight);
        GL.Disable(EnableCap.DepthTest); GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.Blend); GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Enable(EnableCap.ScissorTest);
        _verts.Clear(); _clipStack.Clear(); _boundTexture = -1;
        _currentClip = new RectF(0, 0, LogicalWidth, LogicalHeight);
        ApplyScissor();
        _program.Use(); _program.SetVector2("uViewport", new Vector2(LogicalWidth, LogicalHeight)); _program.SetInt("uTexture", 0);
        DrawCallCount = 0; VertexCount = 0;
    }

    private void ApplyScissor()
    {
        float r = PixelRatio;
        int sx = (int)MathF.Floor(_currentClip.X * r), sy = (int)MathF.Floor((LogicalHeight - _currentClip.Bottom) * r);
        int sw = (int)MathF.Ceiling(_currentClip.W * r), sh = (int)MathF.Ceiling(_currentClip.H * r);
        GL.Scissor(Math.Max(0, sx), Math.Max(0, sy), Math.Max(0, sw), Math.Max(0, sh));
    }

    public void PushClip(RectF rect)
    {
        Flush();
        var c = _clipStack.Count > 0 ? _clipStack[^1].Clip(rect) : rect.Clip(new RectF(0, 0, LogicalWidth, LogicalHeight));
        _clipStack.Add(c); _currentClip = c; ApplyScissor();
    }
    public void PopClip()
    {
        Flush();
        if (_clipStack.Count > 0) _clipStack.RemoveAt(_clipStack.Count - 1);
        _currentClip = _clipStack.Count > 0 ? _clipStack[^1] : new RectF(0, 0, LogicalWidth, LogicalHeight);
        ApplyScissor();
    }
    public RectF CurrentClip => _currentClip;

    private void SetTexture(int id) { if (_boundTexture != id) { Flush(); _boundTexture = id; } }

    private void AddVertex(float x, float y, float u, float v, Color4 c, float lx, float ly, float hw, float hh, float rad, float mode, float soft, float spread = 0)
    {
        _verts.Add(x); _verts.Add(y); _verts.Add(u); _verts.Add(v);
        _verts.Add(c.R); _verts.Add(c.G); _verts.Add(c.B); _verts.Add(c.A);
        _verts.Add(lx); _verts.Add(ly);
        _verts.Add(hw); _verts.Add(hh); _verts.Add(rad); _verts.Add(spread);
        _verts.Add(mode); _verts.Add(soft);
    }

    private void AddQuad(RectF r, float u0, float v0, float u1, float v1, Color4 c, float hw, float hh, float rad, float mode, float soft = 0f, float spread = 0)
    {
        float cx = r.X + r.W * 0.5f, cy = r.Y + r.H * 0.5f;
        float ax = r.X, ay = r.Y, bx = r.Right, by = r.Bottom;
        float lx = -hw, ly = -hh, rx = hw, ry = hh;
        AddVertex(ax, ay, u0, v0, c, lx, ly, hw, hh, rad, mode, soft, spread);
        AddVertex(bx, ay, u1, v0, c, rx, ly, hw, hh, rad, mode, soft, spread);
        AddVertex(bx, by, u1, v1, c, rx, ry, hw, hh, rad, mode, soft, spread);
        AddVertex(ax, ay, u0, v0, c, lx, ly, hw, hh, rad, mode, soft, spread);
        AddVertex(bx, by, u1, v1, c, rx, ry, hw, hh, rad, mode, soft, spread);
        AddVertex(ax, by, u0, v1, c, lx, ry, hw, hh, rad, mode, soft, spread);
    }

    public void DrawRect(float x, float y, float w, float h, Color4 color, float radius = 0f)
    {
        if (w <= 0 || h <= 0 || color.A <= 0) return;
        radius = MathF.Min(radius, MathF.Min(w, h) * 0.5f);
        SetTexture(0);
        AddQuad(new RectF(x, y, w, h), 0, 0, 0, 0, color, w * 0.5f, h * 0.5f, radius, 0);
    }
    public void DrawRect(RectF r, Color4 color, float radius = 0f) => DrawRect(r.X, r.Y, r.W, r.H, color, radius);

    public void DrawShadow(float x, float y, float w, float h, float radius, float blur, float opacity = 1f)
    {
        if (blur <= 0.1f || opacity <= 0) return;
        SetTexture(0);
        float b = blur;
        var r = new RectF(x - b, y - b + blur * 0.25f, w + b * 2, h + b * 2);
        var c = new Color4(0, 0, 0, 0.42f * opacity);
        AddQuad(r, 0, 0, 0, 0, c, r.W * 0.5f, r.H * 0.5f, radius + b, 0, b * 1.6f);
    }

    public void DrawStroke(float x, float y, float w, float h, Color4 color, float thickness, float radius = 0f)
    {
        if (w <= 0 || h <= 0 || thickness <= 0 || color.A <= 0) return;
        SetTexture(0);
        radius = MathF.Min(radius, MathF.Min(w, h) * 0.5f);
        AddQuad(new RectF(x, y, w, h), 0, 0, 0, 0, color, w * 0.5f, h * 0.5f, radius, 3, thickness);
    }
    public void DrawStroke(RectF r, Color4 color, float thickness, float radius = 0f) => DrawStroke(r.X, r.Y, r.W, r.H, color, thickness, radius);

    public void DrawCircle(float cx, float cy, float radius, Color4 color) => DrawRect(cx - radius, cy - radius, radius * 2, radius * 2, color, radius);

    public void DrawTexture(int texture, float x, float y, float w, float h, Color4? tint = null, float radius = 0f, bool flipY = false, float u0 = 0, float v0 = 0, float u1 = 1, float v1 = 1)
    {
        if (texture == 0 || w <= 0 || h <= 0) return;
        SetTexture(texture);
        var c = tint ?? Color4.White;
        float ta = flipY ? v1 : v0, tb = flipY ? v0 : v1;
        AddQuad(new RectF(x, y, w, h), u0, ta, u1, tb, c, w * 0.5f, h * 0.5f, radius, 1);
    }

    public void DrawGlyph(int atlasTexture, float x, float y, float w, float h, float u0, float v0, float u1, float v1, Color4 color)
    {
        if (w <= 0 || h <= 0) return;
        SetTexture(atlasTexture);
        AddQuad(new RectF(x, y, w, h), u0, v0, u1, v1, color, w * 0.5f, h * 0.5f, 0f, 2);
    }

    public void DrawRotatedRect(float cx, float cy, float length, float thickness, float angleRad, Color4 color)
    {
        if (length <= 0 || thickness <= 0 || color.A <= 0) return;
        SetTexture(0);
        float c = MathF.Cos(angleRad), s = MathF.Sin(angleRad);
        float hx = c * length * 0.5f, hy = s * length * 0.5f;
        float nx = -s * thickness * 0.5f, ny = c * thickness * 0.5f;
        float x0 = cx - hx, y0 = cy - hy, x1 = cx + hx, y1 = cy + hy;
        void V(float x, float y) => AddVertex(x, y, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        V(x0 - nx, y0 - ny); V(x1 - nx, y1 - ny); V(x1 + nx, y1 + ny);
        V(x0 - nx, y0 - ny); V(x1 + nx, y1 + ny); V(x0 + nx, y0 + ny);
    }

    public void DrawLine(float x0, float y0, float x1, float y1, Color4 color, float thickness = 1.5f)
    {
        float dx = x1 - x0, dy = y1 - y0; float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.001f) return;
        DrawRotatedRect((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, len, thickness, MathF.Atan2(dy, dx), color);
        if (thickness >= 1.8f)
        {
            float r = thickness * 0.5f * 0.85f;
            DrawCircle(x0, y0, r, color); DrawCircle(x1, y1, r, color);
        }
    }

    public void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, Color4 color)
    {
        SetTexture(0);
        void V(Vector2 p) => AddVertex(p.X, p.Y, 0, 0, color, 0, 0, 0, 0, 0, 4, 0);
        V(a); V(b); V(c);
    }

    public void Flush()
    {
        if (_verts.Count == 0) return;
        int count = _verts.Count / FloatsPerVertex;
        var arr = _verts.ToArray(); _verts.Clear();
        _program.Use();
        GL.BindVertexArray(_vao); GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, arr.Length * sizeof(float), arr, BufferUsageHint.StreamDraw);
        GL.ActiveTexture(TextureUnit.Texture0);
        if (_boundTexture > 0) GL.BindTexture(TextureTarget.Texture2D, _boundTexture);
        else GL.BindTexture(TextureTarget.Texture2D, 0);
        GL.DrawArrays(PrimitiveType.Triangles, 0, count);
        VertexCount += count; DrawCallCount++;
    }

    public void End()
    {
        Flush();
        GL.BindVertexArray(0); GL.BindBuffer(BufferTarget.ArrayBuffer, 0); GL.UseProgram(0);
        GL.Disable(EnableCap.ScissorTest);
    }

    public void Dispose()
    {
        _program?.Dispose();
        if (_vao != 0) { GL.DeleteVertexArray(_vao); GL.DeleteBuffer(_vbo); _vao = _vbo = 0; }
    }
}
