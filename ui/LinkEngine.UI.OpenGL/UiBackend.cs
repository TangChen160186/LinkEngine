using System.Numerics;
using LinkEngine.UI.Foundation;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.UI.OpenGL;

internal struct SdfBatch
{
    public int FirstVertex;
    public int VertexCount;
    public int Texture;
    public UiRect Clip;
}

/// <summary>Pure-data translation from a frame command buffer into the batched SDF vertex stream (16 floats per vertex).</summary>
internal sealed class SdfBatcher
{
    public const int FloatsPerVertex = 16;
    public readonly List<float> Vertices = new();
    public readonly List<SdfBatch> Batches = new();
    public int VertexCount => Vertices.Count / FloatsPerVertex;

    private int _batchStart, _batchTexture;
    private UiRect _batchClip;
    private bool _hasBatch;

    public void Clear() { Vertices.Clear(); Batches.Clear(); _hasBatch = false; }

    public void Build(UiFrameBuffer frame)
    {
        Clear();
        if (frame == null) return;
        var commands = frame.Commands;
        for (int i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            int texture = cmd.Kind == UiCommandKind.Texture || cmd.Kind == UiCommandKind.Glyph ? cmd.Texture : 0;
            int before = VertexCount;
            Emit(cmd);
            int after = VertexCount;
            if (after == before) continue;
            if (_hasBatch && (texture != _batchTexture || cmd.Clip != _batchClip))
            {
                Batches.Add(new SdfBatch { FirstVertex = _batchStart, VertexCount = before - _batchStart, Texture = _batchTexture, Clip = _batchClip });
                _hasBatch = false;
            }
            if (!_hasBatch) { _hasBatch = true; _batchStart = before; _batchTexture = texture; _batchClip = cmd.Clip; }
        }
        if (_hasBatch)
        {
            Batches.Add(new SdfBatch { FirstVertex = _batchStart, VertexCount = VertexCount - _batchStart, Texture = _batchTexture, Clip = _batchClip });
            _hasBatch = false;
        }
    }

    private void Emit(in UiCommand cmd)
    {
        switch (cmd.Kind)
        {
            case UiCommandKind.Rect: EmitFilledRect(cmd.Rect, cmd.Color, cmd.Radius); break;
            case UiCommandKind.Shadow: EmitShadow(cmd.Rect, cmd.Radius, cmd.Thickness, cmd.Opacity); break;
            case UiCommandKind.Stroke: EmitStroke(cmd.Rect, cmd.Color, cmd.Radius, cmd.Thickness); break;
            case UiCommandKind.Texture: EmitTexture(cmd); break;
            case UiCommandKind.Glyph: EmitGlyph(cmd); break;
            case UiCommandKind.Line: EmitLine(cmd.P0, cmd.P1, cmd.Color, cmd.Thickness); break;
            case UiCommandKind.Triangle: EmitTriangle(cmd.P0, cmd.P1, cmd.P2, cmd.Color); break;
            case UiCommandKind.RotatedRect: EmitRotatedRect(cmd.Rect.X + cmd.Rect.W * 0.5f, cmd.Rect.Y + cmd.Rect.H * 0.5f, cmd.Rect.W, cmd.Thickness, cmd.Angle, cmd.Color); break;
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

    private void EmitTexture(in UiCommand cmd)
    {
        if (cmd.Texture == 0 || cmd.Rect.W <= 0f || cmd.Rect.H <= 0f) return;
        bool flipY = (cmd.Flags & 1) != 0;
        float va = flipY ? cmd.V1 : cmd.V0, vb = flipY ? cmd.V0 : cmd.V1;
        AddQuad(cmd.Rect, cmd.U0, va, cmd.U1, vb, cmd.Color, cmd.Rect.W * 0.5f, cmd.Rect.H * 0.5f, cmd.Radius, 1);
    }

    private void EmitGlyph(in UiCommand cmd)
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
        AddVertex(x0 - nx, y0 - ny, color, 4, 0);
        AddVertex(x1 - nx, y1 - ny, color, 4, 0);
        AddVertex(x1 + nx, y1 + ny, color, 4, 0);
        AddVertex(x0 - nx, y0 - ny, color, 4, 0);
        AddVertex(x1 + nx, y1 + ny, color, 4, 0);
        AddVertex(x0 + nx, y0 + ny, color, 4, 0);
    }

    private void EmitTriangle(Vector2 a, Vector2 b, Vector2 c, UiColor color)
    {
        AddVertex(a.X, a.Y, color, 4, 0);
        AddVertex(b.X, b.Y, color, 4, 0);
        AddVertex(c.X, c.Y, color, 4, 0);
    }

    private void AddVertex(float x, float y, UiColor c, float mode, float soft)
    {
        Vertices.Add(x); Vertices.Add(y); Vertices.Add(0); Vertices.Add(0);
        Vertices.Add(c.R); Vertices.Add(c.G); Vertices.Add(c.B); Vertices.Add(c.A);
        Vertices.Add(0); Vertices.Add(0);
        Vertices.Add(0); Vertices.Add(0); Vertices.Add(0); Vertices.Add(0);
        Vertices.Add(mode); Vertices.Add(soft);
    }

    private void AddQuad(UiRect r, float u0, float v0, float u1, float v1, UiColor c, float hw, float hh, float rad, float mode, float soft = 0f)
    {
        float ax = r.X, ay = r.Y, bx = r.Right, by = r.Bottom;
        float lx = -hw, ly = -hh, rx = hw, ry = hh;
        void V(float x, float y, float u, float v, float px, float py) =>
            AddRaw(x, y, u, v, c, px, py, hw, hh, rad, mode, soft);
        V(ax, ay, u0, v0, lx, ly); V(bx, ay, u1, v0, rx, ly); V(bx, by, u1, v1, rx, ry);
        V(ax, ay, u0, v0, lx, ly); V(bx, by, u1, v1, rx, ry); V(ax, by, u0, v1, lx, ry);
    }

    private void AddRaw(float x, float y, float u, float v, UiColor c, float lx, float ly, float hw, float hh, float rad, float mode, float soft)
    {
        Vertices.Add(x); Vertices.Add(y); Vertices.Add(u); Vertices.Add(v);
        Vertices.Add(c.R); Vertices.Add(c.G); Vertices.Add(c.B); Vertices.Add(c.A);
        Vertices.Add(lx); Vertices.Add(ly);
        Vertices.Add(hw); Vertices.Add(hh); Vertices.Add(rad); Vertices.Add(0f);
        Vertices.Add(mode); Vertices.Add(soft);
    }
}

/// <summary>
/// OpenGL 4.5 Core backend implementing <see cref="IUiBackend"/>: consumes a finished <see cref="UiFrameBuffer"/>,
/// batches it through <see cref="SdfBatcher"/> (rounded rects, soft shadows, borders, textures, R8 glyphs, lines,
/// triangles) and issues one scissored draw per (clip, texture) batch. Also implements <see cref="IUiTextureService"/>
/// for font atlases and user textures. Depends only on OpenTK and Foundation.
/// </summary>
public sealed class UiBackend : IUiBackend, IUiBackendDiagnostics, IUiTextureService, IDisposable
{
    private int _program, _vao, _vbo;
    private int _vboCapacity;
    private float[] _uploadScratch = Array.Empty<float>();
    private readonly SdfBatcher _batcher = new();
    public string LastError { get; private set; } = "";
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

    public UiBackend()
    {
        _program = CreateProgram(VertexShader, FragmentShader, out string err);
        if (_program == 0) { LastError = err; throw new InvalidOperationException("UI shader failed: " + err); }
        _vao = GL.GenVertexArray(); _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao); GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        _vboCapacity = 64 * 4096;
        GL.BufferData(BufferTarget.ArrayBuffer, _vboCapacity, IntPtr.Zero, BufferUsageHint.StreamDraw);
        int stride = SdfBatcher.FloatsPerVertex * sizeof(float);
        GL.EnableVertexAttribArray(0); GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1); GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 2 * 4);
        GL.EnableVertexAttribArray(2); GL.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, 4 * 4);
        GL.EnableVertexAttribArray(3); GL.VertexAttribPointer(3, 2, VertexAttribPointerType.Float, false, stride, 8 * 4);
        GL.EnableVertexAttribArray(4); GL.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, stride, 10 * 4);
        GL.EnableVertexAttribArray(5); GL.VertexAttribPointer(5, 1, VertexAttribPointerType.Float, false, stride, 14 * 4);
        GL.EnableVertexAttribArray(6); GL.VertexAttribPointer(6, 1, VertexAttribPointerType.Float, false, stride, 15 * 4);
        GL.BindVertexArray(0); GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    private static int CreateProgram(string vsSource, string fsSource, out string error)
    {
        error = "";
        int vs = Compile(ShaderType.VertexShader, vsSource, out string vsErr);
        int fs = Compile(ShaderType.FragmentShader, fsSource, out string fsErr);
        if (vs == 0 || fs == 0)
        {
            error = string.Join(" | ", new[] { vsErr, fsErr }.Where(e => !string.IsNullOrEmpty(e)));
            if (vs != 0) GL.DeleteShader(vs);
            if (fs != 0) GL.DeleteShader(fs);
            return 0;
        }
        int program = GL.CreateProgram();
        GL.AttachShader(program, vs); GL.AttachShader(program, fs);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int ok);
        if (ok == 0) error = GL.GetProgramInfoLog(program);
        GL.DetachShader(program, vs); GL.DetachShader(program, fs);
        GL.DeleteShader(vs); GL.DeleteShader(fs);
        if (ok == 0) { GL.DeleteProgram(program); return 0; }
        return program;

        static int Compile(ShaderType type, string source, out string log)
        {
            log = "";
            int sh = GL.CreateShader(type);
            GL.ShaderSource(sh, source);
            GL.CompileShader(sh);
            GL.GetShader(sh, ShaderParameter.CompileStatus, out int status);
            if (status == 0) { log = GL.GetShaderInfoLog(sh); GL.DeleteShader(sh); return 0; }
            return sh;
        }
    }

    public void Render(UiFrameBuffer frame, in UiSurface surface)
    {
        LogicalWidth = surface.LogicalWidth; LogicalHeight = surface.LogicalHeight;
        FramebufferWidth = surface.FramebufferWidth; FramebufferHeight = surface.FramebufferHeight;
        PixelRatio = surface.PixelRatio;
        DrawCallCount = 0; VertexCount = 0;
        _batcher.Build(frame);
        int vertexCount = _batcher.VertexCount;
        if (vertexCount == 0) return;

        GL.Viewport(0, 0, FramebufferWidth, FramebufferHeight);
        GL.Disable(EnableCap.DepthTest); GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.Blend); GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Enable(EnableCap.ScissorTest);
        GL.UseProgram(_program);
        GL.Uniform2(GL.GetUniformLocation(_program, "uViewport"), (float)LogicalWidth, (float)LogicalHeight);
        GL.Uniform1(GL.GetUniformLocation(_program, "uTexture"), 0);

        GL.BindVertexArray(_vao); GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        var verts = _batcher.Vertices;
        int floatCount = verts.Count;
        int bytes = floatCount * sizeof(float);
        if (bytes > _vboCapacity) { _vboCapacity = Math.Max(bytes, _vboCapacity * 2); GL.BufferData(BufferTarget.ArrayBuffer, _vboCapacity, IntPtr.Zero, BufferUsageHint.StreamDraw); }
        if (_uploadScratch.Length < floatCount) _uploadScratch = new float[Math.Max(floatCount, _uploadScratch.Length * 2)];
        verts.CopyTo(_uploadScratch);
        GL.BufferData(BufferTarget.ArrayBuffer, bytes, _uploadScratch, BufferUsageHint.StreamDraw);

        GL.ActiveTexture(TextureUnit.Texture0);
        float ratio = PixelRatio;
        foreach (var batch in _batcher.Batches)
        {
            int sx = (int)MathF.Floor(batch.Clip.X * ratio), sy = (int)MathF.Floor((LogicalHeight - batch.Clip.Bottom) * ratio);
            int sw = (int)MathF.Ceiling(batch.Clip.W * ratio), sh = (int)MathF.Ceiling(batch.Clip.H * ratio);
            GL.Scissor(Math.Max(0, sx), Math.Max(0, sy), Math.Max(0, sw), Math.Max(0, sh));
            GL.BindTexture(TextureTarget.Texture2D, batch.Texture > 0 ? batch.Texture : 0);
            GL.DrawArrays(PrimitiveType.Triangles, batch.FirstVertex, batch.VertexCount);
            DrawCallCount++; VertexCount += batch.VertexCount;
        }

        GL.BindVertexArray(0); GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        GL.BindTexture(TextureTarget.Texture2D, 0); GL.UseProgram(0);
        GL.Disable(EnableCap.ScissorTest);
    }

    public int CreateTexture(int width, int height, ReadOnlySpan<byte> pixels, UiTextureFormat format, bool linearFilter = true, bool clamp = true)
    {
        int tex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, tex);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        var internalFormat = format == UiTextureFormat.R8 ? (PixelInternalFormat)0x8229 : PixelInternalFormat.Rgba8;
        var pixelFormat = format == UiTextureFormat.R8 ? PixelFormat.Red : PixelFormat.Rgba;
        int expected = width * height * (format == UiTextureFormat.R8 ? 1 : 4);
        if (pixels.Length >= expected && expected > 0)
        {
            unsafe { fixed (byte* ptr = pixels) GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, width, height, 0, pixelFormat, PixelType.UnsignedByte, (IntPtr)ptr); }
        }
        else GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, width, height, 0, pixelFormat, PixelType.UnsignedByte, IntPtr.Zero);
        var filter = linearFilter ? (int)TextureMinFilter.Linear : (int)TextureMinFilter.Nearest;
        var wrap = clamp ? (int)TextureWrapMode.ClampToEdge : (int)TextureWrapMode.Repeat;
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, filter);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, filter);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, wrap);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, wrap);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        return tex;
    }

    public void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels)
    {
        if (texture == 0 || width <= 0 || height <= 0 || pixels.Length == 0) return;
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        unsafe { fixed (byte* ptr = pixels) GL.TexSubImage2D(TextureTarget.Texture2D, 0, x, y, width, height, PixelFormat.Red, PixelType.UnsignedByte, (IntPtr)ptr); }
        GL.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void DestroyTexture(int texture) { if (texture != 0) GL.DeleteTexture(texture); }

    public void Dispose()
    {
        if (_program != 0) { GL.DeleteProgram(_program); _program = 0; }
        if (_vao != 0) { GL.DeleteVertexArray(_vao); GL.DeleteBuffer(_vbo); _vao = _vbo = 0; }
    }
}
