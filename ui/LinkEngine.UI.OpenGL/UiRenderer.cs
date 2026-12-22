using LinkEngine.UI.Core;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.UI.OpenGL;

/// <summary>
/// OpenGL 4.5 Core backend for the LinkEngine Paper UI toolkit. Implements the single-method <see cref="IUiRenderer"/> contract by
/// consuming a <see cref="UiDrawList"/>: the shared <see cref="UiSdfBatcher"/> turns the draw list into the batched
/// SDF vertex stream (rounded rects, soft shadows, borders, RGBA textures, R8 glyphs, lines and triangles), and this
/// class only uploads those vertices and issues one scissored draw per (clip, texture) batch. It also implements
/// <see cref="IUiTextureService"/> for font atlases and user textures. Depends only on OpenTK and Core — never on the
/// engine renderer — so any OpenGL 4.5 host can reuse it.
/// </summary>
public sealed class UiRenderer : IUiRenderer, IUiRendererDiagnostics, IUiTextureService, IDisposable
{
    private int _program, _vao, _vbo;
    private int _vboCapacity;
    private float[] _uploadScratch = Array.Empty<float>();
    private readonly UiSdfBatcher _batcher = new();
    public string LastError { get; private set; } = "";
    public float PixelRatio { get; private set; } = 1f;
    public int LogicalWidth { get; private set; }
    public int LogicalHeight { get; private set; }
    public int FramebufferWidth { get; private set; }
    public int FramebufferHeight { get; private set; }
    public int DrawCallCount { get; private set; }
    public int VertexCount { get; private set; }
    /// <summary>Reusable SDF batcher used by the last Render call (exposed for diagnostics/tests).</summary>
    public UiSdfBatcher Batcher => _batcher;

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
        _program = CreateProgram(VertexShader, FragmentShader, out string err);
        if (_program == 0) { LastError = err; throw new InvalidOperationException("UI shader failed: " + err); }
        _vao = GL.GenVertexArray(); _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao); GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        _vboCapacity = 64 * 4096;
        GL.BufferData(BufferTarget.ArrayBuffer, _vboCapacity, IntPtr.Zero, BufferUsageHint.StreamDraw);
        int stride = UiSdfBatcher.FloatsPerVertex * sizeof(float);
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

    // ================================================================ IUiRenderer (single entry point)
    public void Render(UiDrawList drawList, in UiSurfaceInfo surface)
    {
        LogicalWidth = surface.LogicalWidth; LogicalHeight = surface.LogicalHeight;
        FramebufferWidth = surface.FramebufferWidth; FramebufferHeight = surface.FramebufferHeight;
        PixelRatio = surface.PixelRatio;
        DrawCallCount = 0; VertexCount = 0;
        _batcher.Build(drawList);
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

    // ================================================================ IUiTextureService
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

    public void DestroyTexture(int texture)
    {
        if (texture != 0) GL.DeleteTexture(texture);
    }

    public void Dispose()
    {
        if (_program != 0) { GL.DeleteProgram(_program); _program = 0; }
        if (_vao != 0) { GL.DeleteVertexArray(_vao); GL.DeleteBuffer(_vbo); _vao = _vbo = 0; }
    }
}
