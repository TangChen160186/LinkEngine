using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.Rendering;

public static class GlConvert
{
    public const int GL_RGBA16F = 0x881A;
    public const int GL_RGBA8 = 0x8058;
    public const int GL_SRGB8_ALPHA8 = 0x8C43;
    public const int GL_R32F = 0x822E;
    public const int GL_RGBA = 0x1908;
    public const int GL_RED = 0x1903;
    public const int GL_DEPTH_COMPONENT = 0x1902;

    public static float[] ToGlMatrix(in Matrix4x4 m)
    {
        // CPU row-vector matrix uploaded column-major for GLSL (M^T): rows of CPU matrix map to columns of the GLSL matrix.
        return new[]
        {
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44
        };
    }

    public static void WriteGlMatrix(in Matrix4x4 m, float[] dst, int offset)
    {
        dst[offset] = m.M11; dst[offset + 1] = m.M12; dst[offset + 2] = m.M13; dst[offset + 3] = m.M14;
        dst[offset + 4] = m.M21; dst[offset + 5] = m.M22; dst[offset + 6] = m.M23; dst[offset + 7] = m.M24;
        dst[offset + 8] = m.M31; dst[offset + 9] = m.M32; dst[offset + 10] = m.M33; dst[offset + 11] = m.M34;
        dst[offset + 12] = m.M41; dst[offset + 13] = m.M42; dst[offset + 14] = m.M43; dst[offset + 15] = m.M44;
    }
}

public sealed class GlProgram
{
    public int Handle { get; private set; }
    public string Name { get; }
    public string LastError { get; private set; } = "";
    public bool Valid => Handle != 0;
    private readonly Dictionary<string, int> _uniforms = new();
    private readonly float[] _mat = new float[16];

    private GlProgram(int handle, string name) { Handle = handle; Name = name; }

    public static GlProgram CreateGraphics(string name, string vsSource, string fsSource, out string error)
    {
        error = "";
        int vs = CompileStage(ShaderType.VertexShader, vsSource, name + ".vert", out string e1);
        int fs = CompileStage(ShaderType.FragmentShader, fsSource, name + ".frag", out string e2);
        if (vs == 0 || fs == 0) { error = (e1 + "\n" + e2).Trim(); if (vs != 0) GL.DeleteShader(vs); if (fs != 0) GL.DeleteShader(fs); return new GlProgram(0, name) { LastError = error }; }
        int program = GL.CreateProgram(); GL.AttachShader(program, vs); GL.AttachShader(program, fs); GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linked);
        string info = GL.GetProgramInfoLog(program);
        GL.DetachShader(program, vs); GL.DetachShader(program, fs); GL.DeleteShader(vs); GL.DeleteShader(fs);
        if (linked == 0)
        {
            error = $"Link error ({name}): {info}\n{Truncate(e1)}\n{Truncate(e2)}";
            GL.DeleteProgram(program);
            return new GlProgram(0, name) { LastError = error };
        }
        var p = new GlProgram(program, name);
        if (!string.IsNullOrWhiteSpace(info)) Logger.Warn($"Shader '{name}' link log: {info.Trim()}", "GL");
        return p;
    }

    public static GlProgram CreateCompute(string name, string csSource, out string error)
    {
        error = "";
        int cs = CompileStage(ShaderType.ComputeShader, csSource, name + ".comp", out string e1);
        if (cs == 0) { error = e1; return new GlProgram(0, name) { LastError = error }; }
        int program = GL.CreateProgram(); GL.AttachShader(program, cs); GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linked);
        string info = GL.GetProgramInfoLog(program);
        GL.DetachShader(program, cs); GL.DeleteShader(cs);
        if (linked == 0) { error = $"Link error ({name}): {info}"; GL.DeleteProgram(program); return new GlProgram(0, name) { LastError = error }; }
        return new GlProgram(program, name);
    }

    private static string Truncate(string s) => string.IsNullOrEmpty(s) ? "" : s.Length > 600 ? s[..600] + "..." : s;

    private static int CompileStage(ShaderType type, string source, string debugName, out string error)
    {
        error = "";
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source); GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int status);
        if (status == 0)
        {
            error = $"{type} compile error ({debugName}):\n{GL.GetShaderInfoLog(shader)}";
            GL.DeleteShader(shader); return 0;
        }
        return shader;
    }

    public void Use() => GL.UseProgram(Handle);
    public int Uniform(string name)
    {
        if (_uniforms.TryGetValue(name, out int loc)) return loc;
        loc = GL.GetUniformLocation(Handle, name); _uniforms[name] = loc; return loc;
    }
    public void SetInt(string name, int value) { int l = Uniform(name); if (l >= 0) GL.Uniform1(l, value); }
    public void SetFloat(string name, float value) { int l = Uniform(name); if (l >= 0) GL.Uniform1(l, value); }
    public void SetVector2(string name, Vector2 v) { int l = Uniform(name); if (l >= 0) GL.Uniform2(l, v.X, v.Y); }
    public void SetVector3(string name, Vector3 v) { int l = Uniform(name); if (l >= 0) GL.Uniform3(l, v.X, v.Y, v.Z); }
    public void SetVector4(string name, Vector4 v) { int l = Uniform(name); if (l >= 0) GL.Uniform4(l, v.X, v.Y, v.Z, v.W); }
    public void SetMatrix(string name, in Matrix4x4 m)
    {
        int l = Uniform(name); if (l < 0) return;
        GlConvert.WriteGlMatrix(m, _mat, 0);
        GL.UniformMatrix4(l, 1, false, _mat);
    }
    public void Dispose() { if (Handle != 0) { GL.DeleteProgram(Handle); Handle = 0; } }
    public override string ToString() => $"{Name}#{Handle}";
}

/// <summary>GPU texture with import-aware format selection (BC1/BC3/BC5, sRGB, mip chain, wrap/filter/aniso).</summary>
public sealed class GpuTexture : IDisposable
{
    public int Id { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public string SourceFormat { get; private set; } = "RGBA8";
    public bool IsSRGB { get; private set; }

    private GpuTexture(int id, int w, int h, string format, bool srgb) { Id = id; Width = w; Height = h; SourceFormat = format; IsSRGB = srgb; }

    public void Bind(int unit)
    {
        GL.ActiveTexture(TextureUnit.Texture0 + unit);
        GL.BindTexture(TextureTarget.Texture2D, Id);
    }

    public static GpuTexture FromImported(ImportedTexture tex)
    {
        var m = tex.Meta;
        int id = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, id);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        bool hasMips = m.Levels.Count > 1;
        bool srgb = m.SRGB;
        TextureCompression comp = ThumbnailGenerator.ParseCompression(m.Format);
        foreach (var level in m.Levels)
        {
            if (comp == TextureCompression.None)
            {
                int internalFmt = srgb ? GlConvert.GL_SRGB8_ALPHA8 : GlConvert.GL_RGBA8;
                GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)internalFmt, m.Width, m.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                // Use explicit levels rather than level 0 for each mip.
                for (int lv = 0; lv < m.Levels.Count; lv++)
                {
                    var l = m.Levels[lv];
                    unsafe { fixed (byte* ptr = &tex.Data[l.Offset]) GL.TexImage2D(TextureTarget.Texture2D, lv, (PixelInternalFormat)internalFmt, l.Width, l.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, (IntPtr)(ptr)); }
                }
                break;
            }
            else
            {
                int fmt = comp switch
                {
                    TextureCompression.BC1 => srgb ? 0x8C4D : 0x83F1,
                    TextureCompression.BC5 => 0x8DBD,
                    _ => srgb ? 0x8C4F : 0x83F3
                };
                // For compressed textures level index equals array index.
                for (int lv = 0; lv < m.Levels.Count; lv++)
                {
                    var l = m.Levels[lv];
                    unsafe { fixed (byte* ptr = &tex.Data[l.Offset]) GL.CompressedTexImage2D(TextureTarget.Texture2D, lv, (InternalFormat)fmt, l.Width, l.Height, 0, l.Size, (IntPtr)(ptr)); }
                }
                break;
            }
        }
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)WrapToGl(m.Wrap));
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)WrapToGl(m.Wrap));
        bool mipFilter = hasMips && m.Filter == TextureFilter.Trilinear;
        int minFilter = m.Filter switch
        {
            TextureFilter.Point => hasMips ? (int)TextureMinFilter.NearestMipmapNearest : (int)TextureMinFilter.Nearest,
            TextureFilter.Bilinear => hasMips ? (int)TextureMinFilter.LinearMipmapNearest : (int)TextureMinFilter.Linear,
            _ => hasMips ? (int)TextureMinFilter.LinearMipmapLinear : (int)TextureMinFilter.Linear
        };
        int magFilter = m.Filter == TextureFilter.Point ? (int)TextureMagFilter.Nearest : (int)TextureMagFilter.Linear;
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, minFilter);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, magFilter);
        if (m.Filter == TextureFilter.Trilinear && m.AnisoLevel > 1f)
        {
            float maxAniso = 1f; try { maxAniso = GL.GetFloat((GetPName)0x84FF); } catch { }
            GL.TexParameter(TextureTarget.Texture2D, (TextureParameterName)0x84FE, MathF.Min(m.AnisoLevel, MathF.Min(16f, maxAniso)));
        }
        GL.BindTexture(TextureTarget.Texture2D, 0);
        return new GpuTexture(id, m.Width, m.Height, m.Format, srgb);
    }

    public static TextureWrapMode WrapToGl(TextureWrap w) => w switch { TextureWrap.Clamp => TextureWrapMode.ClampToEdge, TextureWrap.Mirror => TextureWrapMode.MirroredRepeat, _ => TextureWrapMode.Repeat };

    public static GpuTexture FromRaw(RawImage img, bool srgb, bool mipmaps = true, TextureWrap wrap = TextureWrap.Repeat)
    {
        int id = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, id);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        int internalFmt = srgb ? GlConvert.GL_SRGB8_ALPHA8 : GlConvert.GL_RGBA8;
        byte[] data = img.RGBA;
        unsafe { fixed (byte* ptr = data) GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)internalFmt, img.Width, img.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, (IntPtr)ptr); }
        if (mipmaps) GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)WrapToGl(wrap));
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)WrapToGl(wrap));
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(mipmaps ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.Linear));
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        return new GpuTexture(id, img.Width, img.Height, "RGBA8", srgb);
    }

    public static GpuTexture FromEncoded(byte[] encoded, bool srgb, bool mipmaps = true, TextureWrap wrap = TextureWrap.Repeat) => FromRaw(ImageUtil.Decode(encoded), srgb, mipmaps, wrap);
    public static GpuTexture White { get; set; }
    public static GpuTexture FlatNormal { get; set; }
    public static void InitializeDefaultTextures()
    {
        if (White == null) { var w = new RawImage(1, 1); w.RGBA[0] = w.RGBA[1] = w.RGBA[2] = w.RGBA[3] = 255; White = FromRaw(w, false, false); }
        if (FlatNormal == null) { var n = new RawImage(1, 1); n.RGBA[0] = 128; n.RGBA[1] = 128; n.RGBA[2] = 255; n.RGBA[3] = 255; FlatNormal = FromRaw(n, false, false); }
    }
    public void Dispose() { if (Id != 0) { GL.DeleteTexture(Id); Id = 0; } }
}

/// <summary>GPU mesh with interleaved 96-byte vertex layout matching the Forward+ vertex shader attributes.</summary>
public sealed class GpuMesh : IDisposable
{
    public int Vao { get; private set; }
    public int Vbo { get; private set; }
    public int Ebo { get; private set; }
    public int IndexCount { get; private set; }
    public int VertexCount { get; private set; }
    public Bounds3 Bounds { get; private set; }
    public bool Skinned { get; private set; }
    public List<SubMeshData> SubMeshes { get; private set; } = new();
    public MeshData Source { get; private set; }

    public static GpuMesh Create(MeshData mesh)
    {
        int vc = mesh.VertexCount;
        const int floatsPerVertex = 24;
        var buffer = new float[vc * floatsPerVertex];
        int o = 0;
        for (int i = 0; i < vc; i++)
        {
            var p = mesh.Positions[i]; buffer[o++] = p.X; buffer[o++] = p.Y; buffer[o++] = p.Z;
            var n = i < mesh.Normals.Count ? mesh.Normals[i] : Vector3.UnitY; buffer[o++] = n.X; buffer[o++] = n.Y; buffer[o++] = n.Z;
            var t = i < mesh.Tangents.Count ? mesh.Tangents[i] : new Vector4(1, 0, 0, 1); buffer[o++] = t.X; buffer[o++] = t.Y; buffer[o++] = t.Z; buffer[o++] = t.W;
            var uv = i < mesh.TexCoords.Count ? mesh.TexCoords[i] : Vector2.Zero; buffer[o++] = uv.X; buffer[o++] = uv.Y;
            var c = i < mesh.Colors.Count ? mesh.Colors[i] : Vector4.One; buffer[o++] = c.X; buffer[o++] = c.Y; buffer[o++] = c.Z; buffer[o++] = c.W;
            int bi = i * 4 < mesh.BoneIndices.Count ? i * 4 : -1;
            buffer[o++] = bi >= 0 ? mesh.BoneIndices[bi] : 0; buffer[o++] = bi >= 0 ? mesh.BoneIndices[bi + 1] : 0; buffer[o++] = bi >= 0 ? mesh.BoneIndices[bi + 2] : 0; buffer[o++] = bi >= 0 ? mesh.BoneIndices[bi + 3] : 0;
            var w = i < mesh.BoneWeights.Count ? mesh.BoneWeights[i] : new Vector4(1, 0, 0, 0); buffer[o++] = w.X; buffer[o++] = w.Y; buffer[o++] = w.Z; buffer[o++] = w.W;
        }
        var indices = new uint[mesh.Indices.Count];
        for (int i = 0; i < indices.Length; i++) indices[i] = (uint)Math.Max(0, mesh.Indices[i]);

        int vao = GL.GenVertexArray(); int vbo = GL.GenBuffer(); int ebo = GL.GenBuffer();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, buffer.Length * sizeof(float), buffer, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), indices, BufferUsageHint.StaticDraw);
        int stride = floatsPerVertex * sizeof(float);
        // 0 position, 1 normal, 2 tangent, 3 uv, 4 color, 5 bones, 6 weights
        GL.EnableVertexAttribArray(0); GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1); GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, 3 * 4);
        GL.EnableVertexAttribArray(2); GL.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, 6 * 4);
        GL.EnableVertexAttribArray(3); GL.VertexAttribPointer(3, 2, VertexAttribPointerType.Float, false, stride, 10 * 4);
        GL.EnableVertexAttribArray(4); GL.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, stride, 12 * 4);
        GL.EnableVertexAttribArray(5); GL.VertexAttribPointer(5, 4, VertexAttribPointerType.Float, false, stride, 16 * 4);
        GL.EnableVertexAttribArray(6); GL.VertexAttribPointer(6, 4, VertexAttribPointerType.Float, false, stride, 20 * 4);
        GL.BindVertexArray(0); GL.BindBuffer(BufferTarget.ArrayBuffer, 0); GL.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        return new GpuMesh { Vao = vao, Vbo = vbo, Ebo = ebo, IndexCount = indices.Length, VertexCount = vc, Bounds = mesh.Bounds, Skinned = mesh.Skinned, SubMeshes = mesh.SubMeshes, Source = mesh };
    }

    public void DrawAll()
    {
        if (Vao == 0 || IndexCount == 0) return;
        GL.BindVertexArray(Vao);
        GL.DrawElements(PrimitiveType.Triangles, IndexCount, DrawElementsType.UnsignedInt, 0);
    }

    public void DrawSubMesh(int index)
    {
        if (Vao == 0 || index < 0 || index >= SubMeshes.Count) return;
        var sm = SubMeshes[index]; if (sm.IndexCount <= 0) return;
        GL.BindVertexArray(Vao);
        GL.DrawElements(PrimitiveType.Triangles, sm.IndexCount, DrawElementsType.UnsignedInt, sm.IndexStart * sizeof(uint));
    }

    public void Dispose() { if (Vao != 0) { GL.DeleteVertexArray(Vao); GL.DeleteBuffer(Vbo); GL.DeleteBuffer(Ebo); Vao = Vbo = Ebo = 0; } }
}

public enum RenderQualityPreset { Low, Medium, High, Ultra, Custom }
public enum TonemapMode { None, ACES, Reinhard }

/// <summary>User-configurable rendering settings exposed by the Rendering panel and saved with project settings.</summary>
public sealed class RenderSettings
{
    public RenderQualityPreset Quality { get; set; } = RenderQualityPreset.High;
    public float RenderScale { get; set; } = 1.0f;
    public bool HDR { get; set; } = true;
    public bool Shadows { get; set; } = true;
    public int ShadowResolution { get; set; } = 2048;
    public float ShadowDistance { get; set; } = 26f;
    public bool Sky { get; set; } = true;
    public bool LocalLights { get; set; } = true;
    public int TileSize { get; set; } = 16;
    public int MaxLightsPerTile { get; set; } = 64;
    public int MaxLocalLights { get; set; } = 64;
    public TonemapMode Tonemap { get; set; } = TonemapMode.ACES;
    public float Exposure { get; set; } = 1.05f;
    public float AmbientIntensity { get; set; } = 1.0f;
    public bool Wireframe { get; set; }
    public bool Grid { get; set; } = true;
    public bool LightComplexityOverlay { get; set; }

    public void ApplyPreset(RenderQualityPreset preset)
    {
        Quality = preset;
        switch (preset)
        {
            case RenderQualityPreset.Low: RenderScale = 0.75f; HDR = true; Shadows = false; ShadowResolution = 1024; Sky = true; LocalLights = true; TileSize = 32; MaxLightsPerTile = 16; MaxLocalLights = 16; Tonemap = TonemapMode.ACES; Exposure = 1.05f; break;
            case RenderQualityPreset.Medium: RenderScale = 1.0f; HDR = true; Shadows = true; ShadowResolution = 1024; Sky = true; LocalLights = true; TileSize = 32; MaxLightsPerTile = 32; MaxLocalLights = 32; Tonemap = TonemapMode.ACES; Exposure = 1.05f; break;
            case RenderQualityPreset.High: RenderScale = 1.0f; HDR = true; Shadows = true; ShadowResolution = 2048; Sky = true; LocalLights = true; TileSize = 16; MaxLightsPerTile = 64; MaxLocalLights = 64; Tonemap = TonemapMode.ACES; Exposure = 1.05f; break;
            case RenderQualityPreset.Ultra: RenderScale = 1.0f; HDR = true; Shadows = true; ShadowResolution = 4096; Sky = true; LocalLights = true; TileSize = 16; MaxLightsPerTile = 128; MaxLocalLights = 128; Tonemap = TonemapMode.ACES; Exposure = 1.05f; break;
        }
    }

    public RenderSettings Clone() => (RenderSettings)MemberwiseClone();
}

public sealed class RenderStats
{
    public int DrawCalls;
    public int Triangles;
    public int Vertices;
    public int RenderableObjects;
    public int OpaqueDraws;
    public int TransparentDraws;
    public int ShadowDraws;
    public int LocalLights;
    public int DirectionalLights;
    public int TilesX;
    public int TilesY;
    public int InternalWidth;
    public int InternalHeight;
    public int ShadowResolution;
    public double CpuRenderMs;
    public double GraphCpuMs;
    public double GpuTotalMs;
    public string ActiveCamera = "";

    public void Reset()
    {
        DrawCalls = Triangles = Vertices = RenderableObjects = OpaqueDraws = TransparentDraws = ShadowDraws = LocalLights = DirectionalLights = TilesX = TilesY = 0;
        CpuRenderMs = GraphCpuMs = GpuTotalMs = 0;
    }
}

public sealed class RenderResult
{
    public int OutputTextureId { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool HasScene { get; set; }
    public RenderStats Stats { get; set; } = new();
    public List<RenderGraphPassDebug> Passes { get; set; } = new();
    public Dictionary<string, double> PassTimings { get; set; } = new();
    public int PooledTextures { get; set; }
    public int PoolReuses { get; set; }
    public int LastPassCount { get; set; }
}
