using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.Rendering;

/// <summary>Compiles and caches GL programs produced from shader graphs (one program per graph hash + pass).</summary>
public sealed class ShaderLibrary : IDisposable
{
    private readonly Dictionary<string, (GlProgram program, string error)> _programs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CompiledShader> _compiled = new(StringComparer.OrdinalIgnoreCase);
    public GlProgram SkyProgram { get; private set; }
    public GlProgram SkyFragmentProgram { get; private set; }
    public GlProgram TonemapProgram { get; private set; }
    public GlProgram ComputeCullProgram { get; private set; }
    public GlProgram LineProgram { get; private set; }
    public string LastInitError { get; private set; } = "";
    public int CachedProgramCount => _programs.Count;
    public int ProgramCompileCount { get; private set; }
    public event Action<string> OnProgramCompiled;

    public ShaderLibrary()
    {
        var skyV = GlProgram.CreateGraphics("Sky", GlslTemplates.SkyVertex, GlslTemplates.SkyFragment, out string e1);
        SkyProgram = skyV; SkyFragmentProgram = skyV;
        TonemapProgram = GlProgram.CreateGraphics("Tonemap", GlslTemplates.FullscreenVertex, GlslTemplates.TonemapFragment, out string e2);
        ComputeCullProgram = GlProgram.CreateCompute("LightCulling", GlslTemplates.LightCullingCompute, out string e3);
        LineProgram = GlProgram.CreateGraphics("DebugLines", GlslTemplates.LineVertex, GlslTemplates.LineFragment, out string e4);
        var errs = new List<string>();
        if (!SkyProgram.Valid) errs.Add(e1);
        if (!TonemapProgram.Valid) errs.Add(e2);
        if (!ComputeCullProgram.Valid) errs.Add(e3);
        if (!LineProgram.Valid) errs.Add(e4);
        if (errs.Count > 0) { LastInitError = string.Join("\n", errs); Logger.Error("Built-in shader initialization failed:\n" + LastInitError, "GL"); }
    }

    public CompiledShader CompileGraph(ShaderGraphData graph, ShaderPassKind pass)
    {
        string hash = ShaderGraphCompiler.ComputeHash(graph, pass);
        if (_compiled.TryGetValue(hash, out var c)) return c;
        c = ShaderGraphCompiler.Compile(graph, pass);
        _compiled[hash] = c; return c;
    }

    /// <summary>Returns the linked GL program for a graph/pass, compiling on demand. Returns null when shader compilation fails.</summary>
    public GlProgram GetProgram(ShaderGraphData graph, ShaderPassKind pass, out CompiledShader compiled, out string error)
    {
        compiled = CompileGraph(graph, pass);
        error = "";
        if (!compiled.Success) { error = string.Join("\n", compiled.Errors); return null; }
        string key = compiled.HashKey;
        if (_programs.TryGetValue(key, out var entry)) { error = entry.error ?? ""; return entry.program != null && entry.program.Valid ? entry.program : null; }
        var prog = GlProgram.CreateGraphics($"Graph_{graph.Name}_{pass}", compiled.VertexSource, compiled.FragmentSource, out string linkError);
        if (!prog.Valid)
        {
            error = linkError; _programs[key] = (null, error); Logger.Error($"Shader program failed for graph '{graph.Name}' pass {pass}: {error}", "GL");
            return null;
        }
        _programs[key] = (prog, null); ProgramCompileCount++; OnProgramCompiled?.Invoke(key);
        return prog;
    }

    /// <summary>Validates a graph by compiling + linking all requested passes (used by the Shader Graph editor).</summary>
    public bool ValidateWithGl(ShaderGraphData graph, out List<string> errors)
    {
        errors = new List<string>();
        foreach (var pass in new[] { ShaderPassKind.Surface, ShaderPassKind.Shadow, ShaderPassKind.Depth })
        {
            GetProgram(graph, pass, out var compiled, out string err);
            if (!string.IsNullOrEmpty(err)) errors.Add($"[{pass}] {err}");
            if (compiled != null) errors.AddRange(compiled.Warnings.Select(w => $"[{pass} warning] {w}"));
        }
        return errors.Count == 0;
    }

    public void Dispose()
    {
        foreach (var kv in _programs) kv.Value.program?.Dispose();
        _programs.Clear();
        SkyProgram?.Dispose(); TonemapProgram?.Dispose(); ComputeCullProgram?.Dispose(); LineProgram?.Dispose();
    }
}

/// <summary>A material resolved onto the GPU: value dictionaries, texture bindings and compiled pass programs.</summary>
public sealed class MaterialBinding
{
    public string Key { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public MaterialAsset Material { get; set; }
    public ShaderGraphData Graph { get; set; }
    public ShaderDomain Domain { get; set; }
    public CullMode Cull { get; set; } = CullMode.Back;
    public bool UseAlphaClip { get; set; }
    public float AlphaCutoff { get; set; } = 0.5f;
    public ShaderPassFlags Passes { get; set; }
    public bool IsEmbedded { get; set; }
    public GlProgram SurfaceProgram { get; set; }
    public GlProgram ShadowProgram { get; set; }
    public GlProgram DepthProgram { get; set; }
    public string CompileError { get; set; } = "";
    public bool Transparent => Domain == ShaderDomain.Transparent;
    public bool Unlit => Domain == ShaderDomain.Unlit;

    public Dictionary<string, Color4> Colors { get; } = new();
    public Dictionary<string, float> Floats { get; } = new();
    public Dictionary<string, Vector2> Vector2s { get; } = new();
    public Dictionary<string, Vector3> Vector3s { get; } = new();
    public Dictionary<string, GpuTexture> Textures { get; } = new();
    public List<(string name, ShaderPropertyType type, int binding)> Properties { get; } = new();

    public void ApplyPropertyUniforms(GlProgram program)
    {
        if (program == null || !program.Valid) return;
        foreach (var (name, type, _) in Properties)
        {
            string uniform = "uProp_" + PathUtil.SanitizeIdentifier(name);
            switch (type)
            {
                case ShaderPropertyType.Float:
                    if (Floats.TryGetValue(name, out var f)) program.SetFloat(uniform, f); break;
                case ShaderPropertyType.Color:
                    if (Colors.TryGetValue(name, out var c)) { var lc = c.ToLinear(); program.SetVector4(uniform, new Vector4(lc.X, lc.Y, lc.Z, c.A)); } break;
                case ShaderPropertyType.Vector2:
                    if (Vector2s.TryGetValue(name, out var v2)) program.SetVector2(uniform, v2); break;
                case ShaderPropertyType.Vector3:
                    if (Vector3s.TryGetValue(name, out var v3)) program.SetVector3(uniform, v3); break;
            }
        }
    }

    public void BindTextures()
    {
        foreach (var (name, type, binding) in Properties)
        {
            if (type != ShaderPropertyType.Texture2D) continue;
            GpuTexture tex = null;
            Textures.TryGetValue(name, out tex);
            if (tex == null)
            {
                GpuTexture.InitializeDefaultTextures();
                bool isNormal = name.IndexOf("normal", StringComparison.OrdinalIgnoreCase) >= 0;
                tex = isNormal ? GpuTexture.FlatNormal : GpuTexture.White;
            }
            tex.Bind(binding);
        }
    }

    public void ApplySurfaceState(GlProgram program)
    {
        if (program == null || !program.Valid) return;
        program.SetInt("uSurfaceDomain", (int)Domain);
        program.SetInt("uUseAlphaClip", UseAlphaClip ? 1 : 0);
        program.SetFloat("uAlphaCutoff", AlphaCutoff);
    }
}

public sealed class CachedModel
{
    public ModelArtifact Artifact;
    public List<GpuMesh> Meshes = new();
    public List<MaterialBinding> Materials = new();
    public Dictionary<int, GpuTexture> LinearTextures = new();
    public Dictionary<int, GpuTexture> SRGBTextures = new();
}

/// <summary>Owns GPU textures, meshes and material bindings and keeps them in sync with AssetDatabase modifications.</summary>
public sealed class RenderResourceManager : IDisposable
{
    public AssetDatabase Database { get; }
    public ShaderLibrary Shaders { get; } = new();
    public Dictionary<BuiltinMesh, GpuMesh> BuiltinMeshes { get; } = new();
    private readonly Dictionary<string, GpuTexture> _assetTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedModel> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MaterialBinding> _assetMaterials = new(StringComparer.OrdinalIgnoreCase);

    public RenderResourceManager(AssetDatabase db)
    {
        Database = db;
        if (db != null) db.OnAssetModified += OnAssetModified;
        GpuTexture.InitializeDefaultTextures();
    }

    private void OnAssetModified(string guid)
    {
        if (string.IsNullOrEmpty(guid)) return;
        if (_assetMaterials.Remove(guid, out var mat)) mat.SurfaceProgram = null;
        if (_assetTextures.Remove(guid, out var tex)) tex.Dispose();
        if (_models.Remove(guid, out var model)) DisposeModel(model);
    }

    private static void DisposeModel(CachedModel model)
    {
        foreach (var m in model.Meshes) m.Dispose();
        foreach (var t in model.LinearTextures.Values) t.Dispose();
        foreach (var t in model.SRGBTextures.Values) t.Dispose();
        model.Meshes.Clear(); model.Materials.Clear(); model.LinearTextures.Clear(); model.SRGBTextures.Clear();
    }

    public GpuTexture GetTexture(AssetRef r)
    {
        if (r.IsEmpty || Database == null) return null;
        var info = Database.GetInfo(r);
        if (info == null || info.Type != AssetType.Texture) return null;
        if (_assetTextures.TryGetValue(info.Guid, out var cached)) return cached;
        var imported = Database.LoadTextureArtifact(info.Guid);
        if (imported == null) return null;
        try
        {
            var gpu = GpuTexture.FromImported(imported);
            _assetTextures[info.Guid] = gpu; return gpu;
        }
        catch (Exception ex) { Logger.Error($"Texture upload failed '{info.Name}': {ex.Message}", "GL"); return null; }
    }

    public CachedModel GetModel(string guid)
    {
        if (string.IsNullOrEmpty(guid) || Database == null) return null;
        if (_models.TryGetValue(guid, out var cached)) return cached;
        var artifact = Database.LoadModel(guid);
        if (artifact == null) return null;
        var cm = new CachedModel { Artifact = artifact };
        foreach (var mesh in artifact.Meshes) cm.Meshes.Add(GpuMesh.Create(mesh));
        var standard = ShaderGraphTemplates.CreateStandardPBR("StandardPBR_Embedded");
        for (int i = 0; i < artifact.Materials.Count; i++) cm.Materials.Add(CreateEmbeddedMaterial(standard, artifact, artifact.Materials[i], i));
        _models[guid] = cm;
        BindEmbeddedTextures(cm);
        return cm;
    }

    private GpuTexture GetEmbeddedTexture(CachedModel cm, int index, bool srgb)
    {
        if (index < 0 || index >= cm.Artifact.Textures.Count) return null;
        var dict = srgb ? cm.SRGBTextures : cm.LinearTextures;
        if (dict.TryGetValue(index, out var tex)) return tex;
        try
        {
            var raw = ImageUtil.Decode(cm.Artifact.Textures[index].Data);
            tex = GpuTexture.FromRaw(raw, srgb, true, TextureWrap.Repeat);
            dict[index] = tex; return tex;
        }
        catch (Exception ex) { Logger.Warn($"Embedded texture '{cm.Artifact.Textures[index].Name}' failed: {ex.Message}", "GL"); return null; }
    }

    private MaterialBinding CreateEmbeddedMaterial(ShaderGraphData graph, ModelArtifact artifact, ModelMaterialData md, int index)
    {
        var b = new MaterialBinding { Key = $"embedded:{artifact.Name}:{index}", DisplayName = md.Name, Graph = graph, IsEmbedded = true };
        b.Domain = string.Equals(md.AlphaMode, "BLEND", StringComparison.OrdinalIgnoreCase) ? ShaderDomain.Transparent : ShaderDomain.Opaque;
        b.Cull = md.DoubleSided ? CullMode.Off : CullMode.Back;
        b.UseAlphaClip = string.Equals(md.AlphaMode, "MASK", StringComparison.OrdinalIgnoreCase);
        b.AlphaCutoff = md.AlphaCutoff;
        b.Passes = ShaderPassFlags.Opaque | ShaderPassFlags.ShadowCaster | ShaderPassFlags.DepthPrepass | ShaderPassFlags.Transparent;
        foreach (var p in graph.Properties) b.Properties.Add((p.Name, p.Type, 8 + b.Properties.Count));
        b.Colors["baseColor"] = md.BaseColorFactor;
        b.Floats["metallic"] = md.Metallic; b.Floats["roughness"] = md.Roughness;
        b.Floats["normalStrength"] = md.NormalScale; b.Floats["occlusionStrength"] = md.OcclusionStrength;
        b.Colors["emissionColor"] = new Color4(md.EmissiveFactor.X, md.EmissiveFactor.Y, md.EmissiveFactor.Z, 1f);
        b.Floats["emissionStrength"] = md.EmissiveFactor.LengthSquared() > 1e-8f ? 1f : 0f;
        b.Floats["uvTiling"] = 1f;
        // Embedded textures are attached lazily by the renderer using the owning CachedModel (see AttachEmbeddedTextures).
        _pendingEmbedded.Add((b, artifact, md));
        b.SurfaceProgram = Shaders.GetProgram(graph, ShaderPassKind.Surface, out _, out string e1);
        b.ShadowProgram = Shaders.GetProgram(graph, ShaderPassKind.Shadow, out _, out _);
        b.DepthProgram = Shaders.GetProgram(graph, ShaderPassKind.Depth, out _, out _);
        b.CompileError = e1 ?? "";
        return b;
    }

    private readonly List<(MaterialBinding binding, ModelArtifact artifact, ModelMaterialData md)> _pendingEmbedded = new();
    private MaterialBinding _defaultMaterial;
    private GpuTexture _defaultWhite, _defaultFlatNormal;

    public MaterialBinding GetDefaultMaterial()
    {
        if (_defaultMaterial != null) return _defaultMaterial;
        var graph = ShaderGraphTemplates.CreateStandardPBR("StandardPBR_Default");
        var mat = MaterialAsset.CreateDefault("Default Material", "", graph);
        var b = new MaterialBinding { Key = "builtin:default", DisplayName = mat.Name, Material = mat, Graph = graph, Domain = ShaderDomain.Opaque, Cull = CullMode.Back, Passes = ShaderPassFlags.Opaque | ShaderPassFlags.ShadowCaster | ShaderPassFlags.DepthPrepass | ShaderPassFlags.Transparent };
        foreach (var p in graph.Properties) b.Properties.Add((p.Name, p.Type, 8 + b.Properties.Count));
        foreach (var p in graph.Properties)
        {
            switch (p.Type)
            {
                case ShaderPropertyType.Float: b.Floats[p.Name] = mat.GetFloat(p.Name, p.FloatDefault); break;
                case ShaderPropertyType.Color: b.Colors[p.Name] = mat.Colors.TryGetValue(p.Name, out var c) ? c : p.ColorDefault; break;
                case ShaderPropertyType.Vector2: b.Vector2s[p.Name] = p.Vector2Default; break;
                case ShaderPropertyType.Vector3: b.Vector3s[p.Name] = p.Vector3Default; break;
            }
        }
        b.SurfaceProgram = Shaders.GetProgram(graph, ShaderPassKind.Surface, out _, out string e1);
        b.ShadowProgram = Shaders.GetProgram(graph, ShaderPassKind.Shadow, out _, out _);
        b.DepthProgram = Shaders.GetProgram(graph, ShaderPassKind.Depth, out _, out _);
        b.CompileError = e1 ?? "";
        _defaultMaterial = b;
        return b;
    }

    public void BindEmbeddedTextures(CachedModel cm)
    {
        if (cm == null) return;
        for (int i = 0; i < cm.Materials.Count; i++)
        {
            var b = cm.Materials[i]; var md = _pendingEmbedded.FirstOrDefault(x => x.binding == b).md;
            if (md == null) continue;
            var albedo = GetEmbeddedTexture(cm, md.BaseColorTexture, true);
            if (albedo != null) b.Textures["albedoTex"] = albedo;
            var normal = GetEmbeddedTexture(cm, md.NormalTexture, false);
            if (normal != null) b.Textures["normalTex"] = normal;
            int ormIdx = md.MetallicRoughnessTexture >= 0 ? md.MetallicRoughnessTexture : md.OcclusionTexture;
            var orm = GetEmbeddedTexture(cm, ormIdx, false);
            if (orm != null) b.Textures["ormTex"] = orm;
        }
    }

    public GpuMesh GetBuiltinMesh(BuiltinMesh type)
    {
        if (BuiltinMeshes.TryGetValue(type, out var m)) return m;
        m = GpuMesh.Create(PrimitiveMeshFactory.Get(type));
        BuiltinMeshes[type] = m; return m;
    }

    public MaterialBinding GetAssetMaterial(AssetRef r, ShaderGraphData fallbackGraph = null)
    {
        if (r.IsEmpty || Database == null) return null;
        var info = Database.GetInfo(r);
        if (info == null || info.Type != AssetType.Material) return null;
        if (_assetMaterials.TryGetValue(info.Guid, out var cached)) return cached;
        var mat = Database.LoadMaterial(r, fallbackGraph);
        if (mat == null) return null;
        var graph = Database.LoadShaderGraphByGuid(mat.ShaderGuid, false) ?? fallbackGraph ?? ShaderGraphTemplates.CreateStandardPBR("StandardPBR_Fallback");
        var b = new MaterialBinding { Key = "mat:" + info.Guid, DisplayName = mat.Name, Material = mat, Graph = graph, IsEmbedded = false };
        var surface = graph.SurfaceNode;
        b.Domain = surface?.Domain ?? ShaderDomain.Opaque; b.Cull = surface?.CullMode ?? CullMode.Back;
        b.UseAlphaClip = surface?.UseAlphaClip ?? false; b.AlphaCutoff = surface?.AlphaCutoff ?? 0.5f;
        b.Passes = surface?.Passes ?? ShaderPassFlags.All;
        foreach (var p in graph.Properties) { b.Properties.Add((p.Name, p.Type, 8 + b.Properties.Count)); }
        foreach (var p in graph.Properties)
        {
            switch (p.Type)
            {
                case ShaderPropertyType.Float: b.Floats[p.Name] = mat.GetFloat(p.Name, p.FloatDefault); break;
                case ShaderPropertyType.Color: b.Colors[p.Name] = mat.Colors.TryGetValue(p.Name, out var c) ? c : p.ColorDefault; break;
                case ShaderPropertyType.Vector2: b.Vector2s[p.Name] = mat.Vector2s.TryGetValue(p.Name, out var v2) ? v2 : p.Vector2Default; break;
                case ShaderPropertyType.Vector3: b.Vector3s[p.Name] = mat.Vector3s.TryGetValue(p.Name, out var v3) ? v3 : p.Vector3Default; break;
                case ShaderPropertyType.Texture2D:
                    var tref = mat.GetTexture(p.Name);
                    if (tref.IsEmpty && !string.IsNullOrEmpty(p.TextureDefault)) tref = AssetRef.Parse(p.TextureDefault);
                    var tex = GetTexture(tref); if (tex != null) b.Textures[p.Name] = tex;
                    break;
            }
        }
        var errors = new List<string>();
        b.SurfaceProgram = Shaders.GetProgram(graph, ShaderPassKind.Surface, out var cs, out string e1);
        b.ShadowProgram = b.Passes.HasFlag(ShaderPassFlags.ShadowCaster) ? Shaders.GetProgram(graph, ShaderPassKind.Shadow, out _, out string e2) : null;
        b.DepthProgram = b.Passes.HasFlag(ShaderPassFlags.DepthPrepass) ? Shaders.GetProgram(graph, ShaderPassKind.Depth, out _, out string e3) : null;
        if (b.SurfaceProgram == null) { b.CompileError = e1; Logger.Error($"Material '{mat.Name}' surface shader failed: {e1}", "GL"); }
        _assetMaterials[info.Guid] = b;
        return b;
    }

    public int GetLoadedTextureCount => _assetTextures.Count + _models.Values.Sum(m => m.LinearTextures.Count + m.SRGBTextures.Count);
    public int GetLoadedModelCount => _models.Count;

    public void Dispose()
    {
        if (Database != null) Database.OnAssetModified -= OnAssetModified;
        foreach (var t in _assetTextures.Values) t.Dispose();
        foreach (var m in _models.Values) DisposeModel(m);
        foreach (var kv in BuiltinMeshes) kv.Value.Dispose();
        _assetTextures.Clear(); _models.Clear(); _assetMaterials.Clear(); BuiltinMeshes.Clear();
        GpuTexture.White?.Dispose(); GpuTexture.White = null; GpuTexture.FlatNormal?.Dispose(); GpuTexture.FlatNormal = null;
        Shaders.Dispose();
    }
}
