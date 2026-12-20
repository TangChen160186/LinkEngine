using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.Rendering;

/// <summary>
/// Forward+ renderer with a RenderGraph: Shadow.Atlas -> DepthPrepass -> Forward+ Light Culling (compute) -> Sky ->
/// Opaque -> Transparent -> Tonemap -> optional Gizmos.Grid. All shaders are GLSL 4.50 core.
/// </summary>
public sealed class RenderPipeline : IDisposable
{
    public RenderResourceManager Resources { get; }
    private readonly RenderGraphExecutor _executor = new();
    private PooledRenderTexture _output;
    private int _emptyVao;
    private int _frameUbo, _boneUbo, _lightBuffer;
    private int _lightBufferBytes;
    private int _gridVao, _gridVbo, _gridVertexCount;
    private int _tileGridBuffer, _lightIndicesBuffer;
    private int _tileGridBytes, _lightIndicesBytes;
    private readonly float[] _frameData = new float[128];
    private readonly float[] _boneData = new float[128 * 16];
    private readonly float[] _matScratch = new float[16];
    private readonly List<GpuLightData> _lights = new();
    private readonly List<DrawItem> _opaque = new();
    private readonly List<DrawItem> _transparent = new();
    private readonly List<DrawItem> _shadowCasters = new();
    public int[] TileLightCounts { get; private set; } = Array.Empty<int>();
    public int TileColumns { get; private set; }
    public int TileRows { get; private set; }
    public int LastTileSize { get; private set; } = 16;
    public RenderResult LastResult { get; private set; } = new();
    private bool _clipControlSet;

    private struct GpuLightData
    {
        public Vector3 Position; public float Range; public Vector3 Color; public float Type; public Vector3 Direction; public float CosOuter; public float CosInner;
    }

    private sealed class DrawItem
    {
        public RenderableInstance Source;
        public GpuMesh Mesh;
        public MaterialBinding Binding;
        public CachedModel Model;
        public int SubMeshIndex;
        public Matrix4x4 ModelMatrix;
        public bool Skinned;
        public Matrix4x4[] SkinMatrices;
        public Bounds3 WorldBounds;
        public float ViewDepth;
        public bool CastShadows = true;
    }

    public RenderPipeline(RenderResourceManager resources)
    {
        Resources = resources;
        _emptyVao = GL.GenVertexArray();
        _frameUbo = GL.GenBuffer(); _boneUbo = GL.GenBuffer(); _lightBuffer = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.UniformBuffer, _frameUbo); GL.BufferData(BufferTarget.UniformBuffer, _frameData.Length * sizeof(float), IntPtr.Zero, BufferUsageHint.DynamicDraw);
        GL.BindBuffer(BufferTarget.UniformBuffer, _boneUbo); GL.BufferData(BufferTarget.UniformBuffer, _boneData.Length * sizeof(float), IntPtr.Zero, BufferUsageHint.DynamicDraw);
        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _lightBuffer); GL.BufferData(BufferTarget.ShaderStorageBuffer, 64, IntPtr.Zero, BufferUsageHint.DynamicDraw); _lightBufferBytes = 64;
        GL.BindBuffer(BufferTarget.UniformBuffer, 0); GL.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        BuildGrid();
    }

    // ================================================================ public API
    public RenderResult Render(RenderSceneSnapshot scene, RenderSettings settings, int viewportWidth, int viewportHeight, bool editorGridOverlay, float timeSeconds)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var stats = new RenderStats();
        settings ??= new RenderSettings();
        if (!_clipControlSet)
        {
            try { GL.ClipControl(ClipOrigin.LowerLeft, ClipDepthMode.ZeroToOne); } catch (Exception ex) { Logger.Error("glClipControl unavailable: " + ex.Message, "GL"); }
            _clipControlSet = true;
        }
        var camera = scene?.Camera;
        viewportWidth = Math.Max(1, viewportWidth); viewportHeight = Math.Max(1, viewportHeight);
        float scale = MathUtil.Clamp(settings.RenderScale, 0.25f, 2f);
        int w = Math.Max(1, (int)MathF.Round(viewportWidth * scale)), h = Math.Max(1, (int)MathF.Round(viewportHeight * scale));
        EnsureOutput(w, h);
        stats.InternalWidth = w; stats.InternalHeight = h;
        var result = new RenderResult { OutputTextureId = _output.GlTexture, Width = w, Height = h, HasScene = camera != null, Stats = stats };
        if (camera == null)
        {
            ClearOutput();
            result.Stats = stats; stats.CpuRenderMs = sw.Elapsed.TotalMilliseconds;
            LastResult = result; return result;
        }
        stats.ActiveCamera = camera.Name ?? "";
        float aspect = w / (float)h;
        BuildDrawLists(scene, camera, settings, stats);
        int tileSize = settings.TileSize >= 32 ? 32 : 16;
        int tilesX = Math.Max(1, (w + tileSize - 1) / tileSize), tilesY = Math.Max(1, (h + tileSize - 1) / tileSize);
        int maxLightsPerTile = Math.Clamp(settings.MaxLightsPerTile, 4, 255);
        stats.TilesX = tilesX; stats.TilesY = tilesY; LastTileSize = tileSize; TileColumns = tilesX; TileRows = tilesY;
        stats.ShadowResolution = settings.Shadows ? ClampShadowRes(settings.ShadowResolution) : 0;

        // ---------------- collect lights & build frame UBO
        var (sunDir, sunColor, sunViewProj) = CollectLights(scene, camera, settings, w, h, tileSize, tilesX, tilesY, maxLightsPerTile, stats);
        WriteFrameData(camera, aspect, sunDir, sunColor, sunViewProj, settings, timeSeconds, tileSize, tilesX, tilesY, maxLightsPerTile, stats);
        UploadFrameUbo();
        UploadLights();
        EnsureGpuBuffers(tilesX * tilesY * 8, tilesX * tilesY * maxLightsPerTile * 4);

        // ---------------- build render graph
        var graph = new RenderGraph { Name = "Forward+ RenderGraph" };
        var sceneColor = graph.CreateTexture(w, h, settings.HDR ? RenderTextureFormat.RGBA16F : RenderTextureFormat.RGBA8, "SceneColor");
        var sceneDepth = graph.CreateTexture(w, h, RenderTextureFormat.Depth32F, "SceneDepth");
        var shadowMap = settings.Shadows ? graph.CreateTexture(stats.ShadowResolution, stats.ShadowResolution, RenderTextureFormat.Depth32F, "ShadowMap") : RenderGraphTexture.Invalid;
        var tileGrid = graph.ImportBuffer(_tileGridBuffer, _tileGridBytes, "TileGrid");
        var lightIndices = graph.ImportBuffer(_lightIndicesBuffer, _lightIndicesBytes, "LightIndices");
        var finalOut = graph.ImportTexture(w, h, RenderTextureFormat.RGBA8, _output.GlTexture, "FinalLDR");

        if (settings.Shadows)
        {
            graph.AddPass("Shadow.Atlas", b => { b.WriteTexture(shadowMap); b.Execute(ctx => ExecuteShadowPass(ctx, shadowMap, stats.ShadowResolution, stats)); });
        }
        graph.AddPass("DepthPrepass", b => { b.WriteTexture(sceneDepth); b.Execute(ctx => ExecuteDepthPrepass(ctx, sceneDepth, w, h, stats)); });
        graph.AddPass("Forward+ Light Culling", b =>
        {
            b.ReadTexture(sceneDepth); b.WriteBuffer(tileGrid); b.WriteBuffer(lightIndices);
            b.Execute(ctx => ExecuteLightCulling(ctx, sceneDepth, tileGrid, lightIndices, w, h, tilesX, tilesY, stats));
        });
        graph.AddPass("Sky", b =>
        {
            b.WriteTexture(sceneColor); b.ReadTexture(sceneDepth);
            b.Execute(ctx => ExecuteSky(ctx, sceneColor, sceneDepth, w, h, settings));
        });
        graph.AddPass("Opaque", b =>
        {
            b.ReadWriteTexture(sceneColor); b.ReadTexture(sceneDepth);
            if (settings.Shadows) b.ReadTexture(shadowMap);
            b.ReadBuffer(tileGrid); b.ReadBuffer(lightIndices);
            b.Execute(ctx => ExecuteGeometry(ctx, sceneColor, sceneDepth, settings.Shadows ? shadowMap : RenderGraphTexture.Invalid, tileGrid, lightIndices, w, h, transparent: false, stats));
        });
        graph.AddPass("Transparent", b =>
        {
            b.ReadWriteTexture(sceneColor); b.ReadTexture(sceneDepth);
            if (settings.Shadows) b.ReadTexture(shadowMap);
            b.ReadBuffer(tileGrid); b.ReadBuffer(lightIndices);
            b.Execute(ctx => ExecuteGeometry(ctx, sceneColor, sceneDepth, settings.Shadows ? shadowMap : RenderGraphTexture.Invalid, tileGrid, lightIndices, w, h, transparent: true, stats));
        });
        graph.AddPass("Tonemap", b =>
        {
            b.ReadTexture(sceneColor); b.WriteTexture(finalOut);
            b.Execute(ctx => ExecuteTonemap(ctx, sceneColor, finalOut, w, h, settings));
        });
        if (editorGridOverlay && settings.Grid)
        {
            graph.AddPass("Gizmos.Grid", b =>
            {
                b.ReadWriteTexture(finalOut); b.ReadTexture(sceneDepth);
                b.Execute(ctx => ExecuteGrid(ctx, finalOut, sceneDepth, w, h));
            });
        }
        graph.MarkOutput(finalOut);
        graph.Compile();
        _executor.Execute(graph, w, h);

        // ---------------- collect results
        stats.DrawCalls = stats.OpaqueDraws + stats.TransparentDraws + stats.ShadowDraws;
        stats.CpuRenderMs = sw.Elapsed.TotalMilliseconds; stats.GraphCpuMs = _executor.LastCpuMilliseconds;
        result.Passes = graph.DebugPasses.ToList();
        foreach (var p in result.Passes) p.GpuMilliseconds = _executor.Timers.GetMs(p.Name);
        result.PassTimings = result.Passes.ToDictionary(p => p.Name, p => p.GpuMilliseconds);
        stats.GpuTotalMs = _executor.Timers.TotalMs;
        result.PooledTextures = _executor.Pool.PooledTextureCount; result.PoolReuses = _executor.Pool.TextureReuseCount;
        result.LastPassCount = _executor.LastPassCount;
        // ---------------- optional tile light count readback for the light complexity overlay
        if (settings.LightComplexityOverlay)
        {
            var counts = new int[tilesX * tilesY];
            try
            {
                GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _tileGridBuffer);
                var raw = new uint[tilesX * tilesY * 2];
                GL.GetBufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, raw.Length * sizeof(uint), raw);
                for (int i = 0; i < counts.Length; i++) counts[i] = (int)raw[i * 2 + 1];
            }
            catch { }
            TileLightCounts = counts;
        }
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.UseProgram(0); GL.BindVertexArray(0);
        GL.Disable(EnableCap.DepthTest); GL.Disable(EnableCap.Blend); GL.Disable(EnableCap.CullFace);
        GL.DepthMask(true); GL.ColorMask(true, true, true, true);
        result.Stats = stats;
        LastResult = result;
        return result;
    }

    private static int ClampShadowRes(int res) { return res <= 1024 ? 1024 : res <= 2048 ? 2048 : res <= 4096 ? 4096 : 8192; }

    private void EnsureOutput(int w, int h)
    {
        if (_output != null && _output.Width == w && _output.Height == h) return;
        _output?.Dispose();
        _executor.Pool.DisposeAll();
        _output = RenderGraphPool.CreateTexture(w, h, RenderTextureFormat.RGBA8);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
    }

    private void ClearOutput()
    {
        int fbo = GL.GenFramebuffer(); GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _output.GlTexture, 0);
        GL.Viewport(0, 0, _output.Width, _output.Height);
        GL.ClearColor(0.07f, 0.085f, 0.10f, 1f); GL.Clear(ClearBufferMask.ColorBufferBit);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0); GL.DeleteFramebuffer(fbo);
        GL.Disable(EnableCap.DepthTest); GL.Disable(EnableCap.Blend); GL.Disable(EnableCap.CullFace);
    }

    // ================================================================ scene collection
    private void BuildDrawLists(RenderSceneSnapshot scene, RenderCameraInfo camera, RenderSettings settings, RenderStats stats)
    {
        _opaque.Clear(); _transparent.Clear(); _shadowCasters.Clear();
        if (scene == null) return;
        var camForward = camera.ForwardWorld; var camPos = camera.Position;
        foreach (var inst in scene.Renderables)
        {
            if (inst == null) continue;
            GpuMesh gpu = null; CachedModel cm = null; MaterialBinding[] embedded = null;
            if (inst.IsBuiltin)
            {
                gpu = Resources.GetBuiltinMesh(inst.BuiltinMesh);
                if (gpu == null) continue;
            }
            else
            {
                cm = Resources.GetModel(inst.ModelGuid); if (cm == null || cm.Meshes.Count == 0) continue;
                Resources.BindEmbeddedTextures(cm);
                int mi = Math.Clamp(inst.MeshIndex, 0, cm.Meshes.Count - 1);
                gpu = cm.Meshes[mi]; embedded = cm.Materials.ToArray();
            }
            if (gpu.SubMeshes.Count == 0) continue;
            stats.RenderableObjects++;
            Matrix4x4 model = inst.ModelMatrix;
            var bounds = Bounds3.Transform(gpu.Bounds, model);
            float depth = Vector3.Dot(bounds.Center - camPos, camForward);
            bool skinned = inst.Skinned && inst.SkinMatrices != null && inst.SkinMatrices.Length > 0;
            for (int si = 0; si < gpu.SubMeshes.Count; si++)
            {
                var sm = gpu.SubMeshes[si];
                MaterialBinding binding = null;
                AssetRef overrideRef = si < inst.MaterialOverrides.Length ? inst.MaterialOverrides[si] : AssetRef.None;
                if (!overrideRef.IsEmpty) binding = Resources.GetAssetMaterial(overrideRef);
                if (binding == null)
                {
                    if (embedded != null && sm.MaterialIndex >= 0 && sm.MaterialIndex < embedded.Length) binding = embedded[sm.MaterialIndex];
                    else binding = Resources.GetDefaultMaterial();
                }
                if (binding == null || binding.SurfaceProgram == null) continue;
                var item = new DrawItem
                {
                    Source = inst, Mesh = gpu, Binding = binding, Model = cm, SubMeshIndex = si, ModelMatrix = model,
                    Skinned = skinned, SkinMatrices = inst.SkinMatrices, WorldBounds = bounds, ViewDepth = depth, CastShadows = inst.CastShadows
                };
                if (binding.Transparent) _transparent.Add(item); else _opaque.Add(item);
                if (inst.CastShadows && binding.ShadowProgram != null) _shadowCasters.Add(item);
            }
        }
        _transparent.Sort((a, b) => b.ViewDepth.CompareTo(a.ViewDepth));
        _opaque.Sort((a, b) => a.ViewDepth.CompareTo(b.ViewDepth));
    }

    // ================================================================ lights & frame data
    private (Vector3 sunDir, Vector3 sunColor, Matrix4x4 sunViewProj) CollectLights(RenderSceneSnapshot scene, RenderCameraInfo camera, RenderSettings settings, int w, int h, int tileSize, int tilesX, int tilesY, int maxLightsPerTile, RenderStats stats)
    {
        _lights.Clear();
        Vector3 sunDir = MathUtil.SafeNormalize(new Vector3(0.42f, -0.78f, 0.46f)); Vector3 sunColor = new Vector3(1.2f, 1.12f, 1.0f) * 1.6f; RenderLightInstance sunLight = null;
        if (scene != null)
        {
            foreach (var l in scene.Lights)
            {
                if (l == null) continue;
                if (l.Kind == RenderLightKind.Directional)
                {
                    stats.DirectionalLights++;
                    if (sunLight == null) sunLight = l;
                    continue;
                }
                if (!settings.LocalLights) continue;
                if (_lights.Count >= Math.Max(0, settings.MaxLocalLights)) continue;
                var c = l.Color * l.Intensity * (l.Kind == RenderLightKind.Spot ? 12f : 10f);
                var dir = MathUtil.SafeNormalize(l.Direction);
                float outer = MathF.Cos(l.SpotAngle * 0.5f * MathUtil.Deg2Rad);
                float innerAngle = MathF.Min(l.InnerSpotAngle, l.SpotAngle - 0.1f);
                float inner = MathF.Cos(innerAngle * 0.5f * MathUtil.Deg2Rad);
                _lights.Add(new GpuLightData
                {
                    Position = l.Position, Range = MathF.Max(0.1f, l.Range), Color = c, Type = l.Kind == RenderLightKind.Spot ? 1f : 0f,
                    Direction = dir, CosOuter = outer, CosInner = inner
                });
            }
        }
        stats.LocalLights = _lights.Count;
        if (sunLight != null)
        {
            sunDir = MathUtil.SafeNormalize(sunLight.Direction);
            sunColor = sunLight.Color * sunLight.Intensity * 3.2f;
        }
        Matrix4x4 sunVP = Matrix4x4.Identity;
        if (settings.Shadows)
        {
            float half = Math.Clamp(settings.ShadowDistance * 0.75f, 8f, 80f);
            Vector3 focus = camera.Position + camera.ForwardWorld * (settings.ShadowDistance * 0.35f);
            focus.Y = 0f;
            Vector3 up = MathF.Abs(Vector3.Dot(sunDir, Vector3.UnitY)) > 0.98f ? Vector3.UnitZ : Vector3.UnitY;
            Vector3 eye = focus - sunDir * MathF.Max(40f, half * 2.2f);
            var lightView = Matrix4x4.CreateLookAt(eye, focus, up);
            var lightProj = Matrix4x4.CreateOrthographic(half * 2f, half * 2f, 0.1f, half * 4f + 60f);
            sunVP = lightView * lightProj;
        }
        return (sunDir, sunColor, sunVP);
    }

    private void WriteFrameData(RenderCameraInfo camera, float aspect, Vector3 sunDir, Vector3 sunColor, Matrix4x4 sunViewProj, RenderSettings settings, float time, int tileSize, int tilesX, int tilesY, int maxLightsPerTile, RenderStats stats)
    {
        var view = camera.View; var proj = Matrix4x4.Invert(camera.Projection, out var invProj) ? camera.Projection : camera.Projection; var invP = Matrix4x4.Invert(camera.Projection, out var ip) ? ip : Matrix4x4.Identity;
        var viewProj = view * camera.Projection;
        var invV = Matrix4x4.Invert(view, out var iv) ? iv : Matrix4x4.Identity;
        GlConvert.WriteGlMatrix(view, _frameData, 0);
        GlConvert.WriteGlMatrix(camera.Projection, _frameData, 16);
        GlConvert.WriteGlMatrix(viewProj, _frameData, 32);
        GlConvert.WriteGlMatrix(settings.Shadows ? sunViewProj : Matrix4x4.Identity, _frameData, 48);
        GlConvert.WriteGlMatrix(invP, _frameData, 64);
        GlConvert.WriteGlMatrix(invV, _frameData, 80);
        void Vec4(int offset, float x, float y, float z, float w) { _frameData[offset] = x; _frameData[offset + 1] = y; _frameData[offset + 2] = z; _frameData[offset + 3] = w; }
        Vec4(96, camera.Position.X, camera.Position.Y, camera.Position.Z, 1f);
        Vec4(100, sunDir.X, sunDir.Y, sunDir.Z, 0f);
        Vec4(104, sunColor.X, sunColor.Y, sunColor.Z, 1f);
        float ai = settings.AmbientIntensity;
        Vec4(108, 0.22f * ai, 0.33f * ai, 0.50f * ai, 1f);   // ambient sky
        Vec4(112, 0.085f * ai, 0.075f * ai, 0.065f * ai, 1f); // ambient ground
        Vec4(116, 0.68f, 0.76f, 0.86f, 1f);                  // fog / horizon color
        Vec4(120, time, settings.Exposure, settings.Shadows ? 1f : 0f, settings.LocalLights ? 1f : 0f);
        _frameData[124] = BitConverter.UInt32BitsToSingle((uint)tileSize);
        _frameData[125] = BitConverter.UInt32BitsToSingle((uint)tilesX);
        _frameData[126] = BitConverter.UInt32BitsToSingle((uint)tilesY);
        _frameData[127] = BitConverter.UInt32BitsToSingle((uint)maxLightsPerTile);
        if (Environment.GetEnvironmentVariable("LE_DEBUG_FRAME") == "1") Console.WriteLine($"FRAME sunDir=({_frameData[100]:F2},{_frameData[101]:F2},{_frameData[102]:F2}) sunCol=({_frameData[104]:F2},{_frameData[105]:F2},{_frameData[106]:F2}) params=({_frameData[120]:F2},{_frameData[121]:F2},{_frameData[122]:F2},{_frameData[123]:F2}) tiles=({_frameData[124]},{_frameData[125]},{_frameData[126]},{_frameData[127]})");
    }

    private void UploadFrameUbo()
    {
        GL.BindBuffer(BufferTarget.UniformBuffer, _frameUbo);
        GL.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, _frameData.Length * sizeof(float), _frameData);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 0, _frameUbo);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 1, _boneUbo);
    }

    private void UploadLights()
    {
        int count = Math.Max(1, _lights.Count);
        int bytes = count * 64;
        if (bytes > _lightBufferBytes)
        {
            GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _lightBuffer);
            GL.BufferData(BufferTarget.ShaderStorageBuffer, bytes, IntPtr.Zero, BufferUsageHint.DynamicDraw);
            _lightBufferBytes = bytes;
        }
        var data = new float[count * 16];
        for (int i = 0; i < _lights.Count; i++)
        {
            var l = _lights[i]; int o = i * 16;
            data[o] = l.Position.X; data[o + 1] = l.Position.Y; data[o + 2] = l.Position.Z; data[o + 3] = l.Range;
            data[o + 4] = l.Color.X; data[o + 5] = l.Color.Y; data[o + 6] = l.Color.Z; data[o + 7] = l.Type;
            data[o + 8] = l.Direction.X; data[o + 9] = l.Direction.Y; data[o + 10] = l.Direction.Z; data[o + 11] = l.CosOuter;
            data[o + 12] = l.CosInner; data[o + 13] = 0; data[o + 14] = 0; data[o + 15] = 0;
        }
        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _lightBuffer);
        GL.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, data.Length * sizeof(float), data);
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 2, _lightBuffer);
    }

    private void EnsureGpuBuffers(int tileGridBytes, int lightIndicesBytes)
    {
        if (tileGridBytes > _tileGridBytes)
        {
            if (_tileGridBuffer != 0) GL.DeleteBuffer(_tileGridBuffer);
            _tileGridBuffer = GL.GenBuffer(); GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _tileGridBuffer);
            GL.BufferData(BufferTarget.ShaderStorageBuffer, tileGridBytes, IntPtr.Zero, BufferUsageHint.DynamicCopy); _tileGridBytes = tileGridBytes;
        }
        if (lightIndicesBytes > _lightIndicesBytes)
        {
            if (_lightIndicesBuffer != 0) GL.DeleteBuffer(_lightIndicesBuffer);
            _lightIndicesBuffer = GL.GenBuffer(); GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _lightIndicesBuffer);
            GL.BufferData(BufferTarget.ShaderStorageBuffer, lightIndicesBytes, IntPtr.Zero, BufferUsageHint.DynamicCopy); _lightIndicesBytes = lightIndicesBytes;
        }
    }

    // ================================================================ passes
    private void BindSceneBuffers(int tileGridId, int lightIndicesId, int shadowTexId)
    {
        if (shadowTexId != 0) { GL.ActiveTexture(TextureUnit.Texture5); GL.BindTexture(TextureTarget.Texture2D, shadowTexId); }
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 2, _lightBuffer);
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 3, tileGridId);
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 4, lightIndicesId);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 0, _frameUbo);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 1, _boneUbo);
    }

    private void ExecuteShadowPass(RenderGraphContext ctx, RenderGraphTexture shadowHandle, int shadowRes, RenderStats stats)
    {
        var shadow = ctx.GetTexture(shadowHandle); if (shadow == null) return;
        int fbo = ctx.GetFramebuffer(null, shadow, depthOnly: true);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, shadow.Width, shadow.Height);
        GL.Disable(EnableCap.ScissorTest);
        GL.Enable(EnableCap.DepthTest); GL.DepthFunc(DepthFunction.Lequal); GL.DepthMask(true);
        GL.Disable(EnableCap.Blend); GL.ColorMask(false, false, false, false);
        GL.ClearDepth(1.0); GL.Clear(ClearBufferMask.DepthBufferBit);
        GL.Enable(EnableCap.CullFace); GL.CullFace(CullFaceMode.Back); GL.FrontFace(FrontFaceDirection.Ccw);
        BindSceneBuffers(0, 0, 0);
        foreach (var item in _shadowCasters)
        {
            var binding = item.Binding; var program = binding.ShadowProgram; if (program == null || !program.Valid) continue;
                        ApplyCull(binding.Cull == CullMode.Off ? CullMode.Back : binding.Cull);
            program.Use();
            program.SetMatrix("uModel", item.ModelMatrix); program.SetInt("uSkinned", item.Skinned ? 1 : 0);
            binding.ApplyPropertyUniforms(program); program.SetInt("uUseAlphaClip", binding.UseAlphaClip ? 1 : 0); program.SetFloat("uAlphaCutoff", binding.AlphaCutoff);
            binding.BindTextures();
            if (item.Skinned) UploadBones(item.SkinMatrices);
            item.Mesh.DrawSubMesh(item.SubMeshIndex); stats.ShadowDraws++;
        }
        GL.ColorMask(true, true, true, true);
    }

    private void ExecuteDepthPrepass(RenderGraphContext ctx, RenderGraphTexture depthHandle, int w, int h, RenderStats stats)
    {
        var depth = ctx.GetTexture(depthHandle); if (depth == null) return;
        int fbo = ctx.GetFramebuffer(null, depth, depthOnly: true);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, w, h);
        GL.Enable(EnableCap.DepthTest); GL.DepthFunc(DepthFunction.Lequal); GL.DepthMask(true);
        GL.Disable(EnableCap.Blend); GL.ColorMask(false, false, false, false);
        GL.ClearDepth(1.0); GL.Clear(ClearBufferMask.DepthBufferBit);
        GL.Enable(EnableCap.CullFace); GL.CullFace(CullFaceMode.Back); GL.FrontFace(FrontFaceDirection.Ccw);
        BindSceneBuffers(0, 0, 0);
        foreach (var item in _opaque)
        {
            var binding = item.Binding;
            if (!binding.Passes.HasFlag(ShaderPassFlags.DepthPrepass) || binding.DepthProgram == null) continue;
            var program = binding.DepthProgram; if (!program.Valid) continue;
            ApplyCull(binding.Cull);
            program.Use(); program.SetMatrix("uModel", item.ModelMatrix); program.SetInt("uSkinned", item.Skinned ? 1 : 0);
            binding.ApplyPropertyUniforms(program);
            program.SetInt("uUseAlphaClip", binding.UseAlphaClip ? 1 : 0); program.SetFloat("uAlphaCutoff", binding.AlphaCutoff);
            binding.BindTextures();
            if (item.Skinned) UploadBones(item.SkinMatrices);
            item.Mesh.DrawSubMesh(item.SubMeshIndex);
        }
        GL.ColorMask(true, true, true, true);
    }

    private void ExecuteLightCulling(RenderGraphContext ctx, RenderGraphTexture depthHandle, RenderGraphBuffer tileGrid, RenderGraphBuffer lightIndices, int w, int h, int tilesX, int tilesY, RenderStats stats)
    {
        var program = Resources.Shaders.ComputeCullProgram; if (program == null || !program.Valid) return;
        program.Use();
        var depthTex = ctx.GetTextureId(depthHandle);
        GL.ActiveTexture(TextureUnit.Texture6); GL.BindTexture(TextureTarget.Texture2D, depthTex);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 0, _frameUbo);
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 2, _lightBuffer);
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 3, ctx.GetBufferId(tileGrid));
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, 4, ctx.GetBufferId(lightIndices));
        program.SetInt("uLightCount", _lights.Count); program.SetInt("uViewportWidth", w); program.SetInt("uViewportHeight", h);
        GL.DispatchCompute(tilesX, tilesY, 1);
        GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit | MemoryBarrierFlags.TextureFetchBarrierBit | MemoryBarrierFlags.CommandBarrierBit);
        GL.UseProgram(0);
    }

    private void ExecuteSky(RenderGraphContext ctx, RenderGraphTexture colorHandle, RenderGraphTexture depthHandle, int w, int h, RenderSettings settings)
    {
        var color = ctx.GetTexture(colorHandle); var depth = ctx.GetTexture(depthHandle);
        int fbo = ctx.GetFramebuffer(color, depth);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, w, h);
        GL.Disable(EnableCap.DepthTest); GL.DepthMask(false); GL.Disable(EnableCap.Blend); GL.Disable(EnableCap.CullFace);
        BindSceneBuffers(0, 0, 0);
        if (!settings.Sky)
        {
            GL.ClearColor(0.045f, 0.06f, 0.085f, 1f); GL.Clear(ClearBufferMask.ColorBufferBit);
            return;
        }
        var program = Resources.Shaders.SkyProgram; if (program == null || !program.Valid) { GL.ClearColor(0.1f, 0.2f, 0.4f, 1f); GL.Clear(ClearBufferMask.ColorBufferBit); return; }
        program.Use(); GL.BindVertexArray(_emptyVao); GL.DrawArrays(PrimitiveType.Triangles, 0, 3); GL.BindVertexArray(0);
    }

    private void ExecuteGeometry(RenderGraphContext ctx, RenderGraphTexture colorHandle, RenderGraphTexture depthHandle, RenderGraphTexture shadowHandle, RenderGraphBuffer tileGrid, RenderGraphBuffer lightIndices, int w, int h, bool transparent, RenderStats stats)
    {
        var color = ctx.GetTexture(colorHandle); var depth = ctx.GetTexture(depthHandle);
        int fbo = ctx.GetFramebuffer(color, depth);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, w, h);
        GL.Enable(EnableCap.DepthTest); GL.DepthFunc(DepthFunction.Lequal); GL.DepthMask(false);
        GL.FrontFace(FrontFaceDirection.Ccw);
        if (transparent)
        {
            GL.Enable(EnableCap.Blend); GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            GL.Enable(EnableCap.CullFace); GL.CullFace(CullFaceMode.Back);
        }
        else
        {
            GL.Disable(EnableCap.Blend); GL.Enable(EnableCap.CullFace); GL.CullFace(CullFaceMode.Back);
        }
        int shadowTex = shadowHandle.IsValid ? ctx.GetTextureId(shadowHandle) : 0;
        BindSceneBuffers(ctx.GetBufferId(tileGrid), ctx.GetBufferId(lightIndices), shadowTex);
        var list = transparent ? _transparent : _opaque;
        foreach (var item in list)
        {
                        var binding = item.Binding; var program = binding.SurfaceProgram; if (program == null || !program.Valid) continue;
            ApplyCull(binding.Cull);
            program.Use();
            program.SetMatrix("uModel", item.ModelMatrix); program.SetInt("uSkinned", item.Skinned ? 1 : 0);
            binding.ApplyPropertyUniforms(program);
            binding.ApplySurfaceState(program);
            binding.BindTextures();
            if (item.Skinned) UploadBones(item.SkinMatrices);
            item.Mesh.DrawSubMesh(item.SubMeshIndex);
            stats.DrawCalls++;
            if (transparent) stats.TransparentDraws++; else stats.OpaqueDraws++;
            stats.Triangles += item.Mesh.SubMeshes[item.SubMeshIndex].IndexCount / 3;
            stats.Vertices += item.Mesh.SubMeshes[item.SubMeshIndex].VertexCount;
        }
        GL.DepthMask(true);
    }

    private void ExecuteTonemap(RenderGraphContext ctx, RenderGraphTexture colorHandle, RenderGraphTexture outHandle, int w, int h, RenderSettings settings)
    {
        var color = ctx.GetTexture(colorHandle); var output = ctx.GetTexture(outHandle);
        int fbo = ctx.GetFramebuffer(output, null, depthOnly: false);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, w, h);
        GL.Disable(EnableCap.DepthTest); GL.DepthMask(false); GL.Disable(EnableCap.Blend); GL.Disable(EnableCap.CullFace);
        var program = Resources.Shaders.TonemapProgram; if (program == null || !program.Valid) return;
        program.Use();
        GL.ActiveTexture(TextureUnit.Texture0); GL.BindTexture(TextureTarget.Texture2D, color.GlTexture);
        program.SetFloat("uExposure", settings.Exposure);
        program.SetInt("uTonemapMode", settings.Tonemap == TonemapMode.ACES ? 1 : settings.Tonemap == TonemapMode.Reinhard ? 2 : 0);
        GL.BindVertexArray(_emptyVao); GL.DrawArrays(PrimitiveType.Triangles, 0, 3); GL.BindVertexArray(0);
    }

    private void ExecuteGrid(RenderGraphContext ctx, RenderGraphTexture colorHandle, RenderGraphTexture depthHandle, int w, int h)
    {
        var color = ctx.GetTexture(colorHandle); var depth = ctx.GetTexture(depthHandle);
        int fbo = ctx.GetFramebuffer(color, depth, depthOnly: false);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, w, h);
        GL.Enable(EnableCap.DepthTest); GL.DepthFunc(DepthFunction.Lequal); GL.DepthMask(false);
        GL.Enable(EnableCap.Blend); GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Disable(EnableCap.CullFace);
        BindSceneBuffers(0, 0, 0);
        var program = Resources.Shaders.LineProgram; if (program == null || !program.Valid) return;
        program.Use(); GL.BindVertexArray(_gridVao); GL.LineWidth(1f);
        GL.DrawArrays(PrimitiveType.Lines, 0, _gridVertexCount); GL.BindVertexArray(0);
        GL.DepthMask(true);
    }

    private void UploadBones(Matrix4x4[] skinMatrices)
    {
        int count = Math.Min(128, skinMatrices.Length);
        for (int i = 0; i < count; i++) GlConvert.WriteGlMatrix(skinMatrices[i], _boneData, i * 16);
        if (count < 128) Array.Clear(_boneData, count * 16, (128 - count) * 16);
        GL.BindBuffer(BufferTarget.UniformBuffer, _boneUbo);
        GL.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, _boneData.Length * sizeof(float), _boneData);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 1, _boneUbo);
    }

    private static void ApplyCull(CullMode mode)
    {
        switch (mode)
        {
            case CullMode.Off: GL.Disable(EnableCap.CullFace); break;
            case CullMode.Front: GL.Enable(EnableCap.CullFace); GL.CullFace(CullFaceMode.Front); break;
            default: GL.Enable(EnableCap.CullFace); GL.CullFace(CullFaceMode.Back); break;
        }
    }

    private void BuildGrid()
    {
        const float extent = 20f; var verts = new List<float>();
        void Line(float x0, float y0, float z0, float x1, float y1, float z1, float r, float g, float b, float a)
        {
            verts.AddRange(new[] { x0, y0, z0, r, g, b, a, x1, y1, z1, r, g, b, a });
        }
        float y = 0.012f;
        for (int i = -(int)extent; i <= (int)extent; i++)
        {
            if (i == 0) continue;
            bool major = i % 5 == 0; float a = major ? 0.42f : 0.20f; float c = major ? 0.62f : 0.5f;
            Line(i, y, -extent, i, y, extent, c, c, c * 1.05f, a);
            Line(-extent, y, i, extent, y, i, c, c, c * 1.05f, a);
        }
        // X axis red, Z axis blue
        Line(-extent, y, 0, extent, y, 0, 0.82f, 0.26f, 0.26f, 0.85f);
        Line(0, y, -extent, 0, y, extent, 0.27f, 0.48f, 0.9f, 0.85f);
        var arr = verts.ToArray();
        _gridVao = GL.GenVertexArray(); _gridVbo = GL.GenBuffer();
        GL.BindVertexArray(_gridVao); GL.BindBuffer(BufferTarget.ArrayBuffer, _gridVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, arr.Length * sizeof(float), arr, BufferUsageHint.StaticDraw);
        int stride = 7 * sizeof(float);
        GL.EnableVertexAttribArray(0); GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1); GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));
        GL.BindVertexArray(0); _gridVertexCount = arr.Length / 7;
    }

    public void Dispose()
    {
        _executor.Dispose(); _executor.Timers.Reset();
        _output?.Dispose();
        if (_emptyVao != 0) GL.DeleteVertexArray(_emptyVao);
        if (_frameUbo != 0) GL.DeleteBuffer(_frameUbo);
        if (_boneUbo != 0) GL.DeleteBuffer(_boneUbo);
        if (_lightBuffer != 0) GL.DeleteBuffer(_lightBuffer);
        if (_tileGridBuffer != 0) GL.DeleteBuffer(_tileGridBuffer);
        if (_lightIndicesBuffer != 0) GL.DeleteBuffer(_lightIndicesBuffer);
        if (_gridVao != 0) { GL.DeleteVertexArray(_gridVao); GL.DeleteBuffer(_gridVbo); }
    }
}
