using System.Security.Cryptography;
using System.Text;
using LinkEngine.Core;

namespace LinkEngine.Assets;

/// <summary>
/// Unity-style project asset database: sidecar .meta files (stable GUID + importer settings), Library/Artifacts cache,
/// Library/Thumbnails previews, dependency tracking and reimport on change. Windows-only project layout.
/// </summary>
public sealed class AssetDatabase
{
    public static AssetDatabase Current { get; private set; }
    public string ProjectRoot { get; }
    public string AssetsRoot { get; }
    public string LibraryRoot { get; }
    public string ArtifactsRoot { get; }
    public string ThumbnailsRoot { get; }

    private readonly Dictionary<string, AssetMeta> _metas = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _pathByGuid = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AssetInfo> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AssetInfo> _mainInfos = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AssetInfo> _all = new();
    private readonly Dictionary<string, ModelArtifact> _modelCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AnimationClipData> _clipCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _reverseDeps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<AssetType, Func<string, RawImage>> _customThumbnailers = new();
    private bool _scanning;

    public event Action OnChanged;
    public event Action<string> OnAssetModified;
    public IReadOnlyList<AssetInfo> AllAssets => _all;
    public IReadOnlyList<AssetInfo> MainAssets => _mainInfos.Values.OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();

    private AssetDatabase(string projectRoot)
    {
        ProjectRoot = Path.GetFullPath(projectRoot);
        AssetsRoot = Path.Combine(ProjectRoot, "Assets");
        LibraryRoot = Path.Combine(ProjectRoot, "Library");
        ArtifactsRoot = Path.Combine(LibraryRoot, "Artifacts");
        ThumbnailsRoot = Path.Combine(LibraryRoot, "Thumbnails");
    }

    public static AssetDatabase Open(string projectRoot, bool scan = true)
    {
        Directory.CreateDirectory(Path.Combine(projectRoot, "Assets"));
        Directory.CreateDirectory(Path.Combine(projectRoot, "Library"));
        Current = new AssetDatabase(projectRoot);
        if (scan) Current.Scan();
        return Current;
    }

    public static AssetDatabase EnsureOpen(string projectRoot) => Current ?? Open(projectRoot);

    public void RegisterThumbnailGenerator(AssetType type, Func<string, RawImage> generator) => _customThumbnailers[type] = generator;

    // ============================================================ scanning
    public void Scan(bool forceAll = false)
    {
        _scanning = true;
        try
        {
            Directory.CreateDirectory(AssetsRoot); Directory.CreateDirectory(ArtifactsRoot); Directory.CreateDirectory(ThumbnailsRoot);
            // Importing a model extracts its animation clips as standalone .anim assets; a second pass picks the new files up.
            for (int pass = 0; pass < 8; pass++)
            {
                // Rebuild the in-memory meta map from disk on every pass so stale entries from earlier scans cannot collide with loaded metas.
                _metas.Clear(); _pathByGuid.Clear(); _clipCache.Clear();
                var files = Directory.EnumerateFiles(AssetsRoot, "*", SearchOption.AllDirectories)
                    .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                var liveGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var imports = new List<(string file, AssetMeta meta, bool full)>();
                foreach (var file in files)
                {
                    string metaPath = file + ".meta";
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is ".cs" or ".tmp" or ".bak") continue;
                    AssetMeta meta = File.Exists(metaPath) ? TryLoadMeta(metaPath) : null;
                    bool created = false;
                    if (meta == null || string.IsNullOrEmpty(meta.Guid) || (!string.IsNullOrEmpty(meta.Guid) && _metas.ContainsKey(meta.Guid)))
                    {
                        meta = CreateDefaultMeta(file);
                        created = true;
                    }
                    if (meta.Settings == null) meta.Settings = DefaultSettingsFor(file);
                    // If importer/type no longer matches extension, refresh configuration.
                    var (imp, _, ver) = DetectImporter(file);
                    if (meta.Importer != imp) { meta.Importer = imp; meta.ImporterVersion = ver; meta.Settings = DefaultSettingsFor(file); meta.SourceHash = ""; }
                    _metas[meta.Guid] = meta;
                    _pathByGuid[meta.Guid] = file;
                    liveGuids.Add(meta.Guid);
                    if (created) SaveMeta(meta);
                    bool needs = forceAll || created || NeedsImport(file, meta);
                    imports.Add((file, meta, needs));
                }
                // Remove metas without a source file.
                foreach (var metaFile in Directory.EnumerateFiles(AssetsRoot, "*.meta", SearchOption.AllDirectories).ToList())
                {
                    string src = metaFile[..^5];
                    if (!File.Exists(src))
                    {
                        try { File.Delete(metaFile); } catch { }
                    }
                }
                foreach (var (file, meta, full) in imports)
                {
                    if (full) ImportInternal(file, meta);
                    else EnsureThumbnails(meta, file);
                }
                if (!HasUnregisteredAssetFiles()) break;
            }
        }
        finally { _scanning = false; }
        RebuildIndex();
        OnChanged?.Invoke();
    }

    /// <summary>True when an asset source file exists on disk that this scan pass has not registered yet (e.g. freshly extracted .anim clips).</summary>
    private bool HasUnregisteredAssetFiles()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(AssetsRoot, "*", SearchOption.AllDirectories))
            {
                if (f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".cs" or ".tmp" or ".bak") continue;
                bool known = false;
                foreach (var p in _pathByGuid.Values) if (string.Equals(p, f, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                if (!known) return true;
            }
        }
        catch { }
        return false;
    }

    private static AssetMeta TryLoadMeta(string metaPath)
    {
        try { return JsonUtil.LoadFile<AssetMeta>(metaPath); }
        catch (Exception ex) { Logger.Warn($"Failed to read meta '{Path.GetFileName(metaPath)}': {ex.Message}", "Assets"); return null; }
    }

    private AssetMeta CreateDefaultMeta(string file)
    {
        var (imp, settings, ver) = DetectImporter(file);
        return new AssetMeta { Guid = Guid.NewGuid().ToString("N"), Importer = imp, ImporterVersion = ver, Settings = settings };
    }

    public static (string importer, ImporterSettings settings, int version) DetectImporter(string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        switch (ext)
        {
            case ".png": case ".jpg": case ".jpeg": case ".bmp": case ".tga":
                return ("TextureImporter", new TextureImportSettings(), 2);
            case ".glb": case ".gltf": case ".obj":
                return ("ModelImporter", new ModelImportSettings(), ModelImporter.CurrentVersion);
            case ".anim": return ("AnimationClipImporter", new NativeImportSettings(), 1);
            case ".mat": return ("MaterialImporter", new NativeImportSettings(), 1);
            case ".lgraph": return ("ShaderGraphImporter", new NativeImportSettings(), 1);
            case ".controller": return ("AnimatorControllerImporter", new NativeImportSettings(), 1);
            case ".lescene": return ("SceneImporter", new NativeImportSettings(), 1);
            case ".prefab": return ("PrefabImporter", new NativeImportSettings(), 1);
            default: return ("Native", new NativeImportSettings(), 1);
        }
    }

    private static ImporterSettings DefaultSettingsFor(string file) => DetectImporter(file).settings;

    public static AssetType GetTypeFromPath(string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        return ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga" => AssetType.Texture,
            ".glb" or ".gltf" or ".obj" => AssetType.Model,
            ".mat" => AssetType.Material,
            ".lgraph" => AssetType.ShaderGraph,
            ".controller" => AssetType.AnimatorController,
            ".lescene" => AssetType.Scene,
            ".prefab" => AssetType.Prefab,
            ".anim" => AssetType.AnimationClip,
            _ => AssetType.Other
        };
    }

    public static string ExtensionForType(AssetType type) => type switch
    {
        AssetType.Material => ".mat",
        AssetType.ShaderGraph => ".lgraph",
        AssetType.AnimatorController => ".controller",
        AssetType.Scene => ".lescene",
        AssetType.Prefab => ".prefab",
        AssetType.Texture => ".png",
        AssetType.Model => ".glb",
        AssetType.AnimationClip => ".anim",
        _ => ".json"
    };

    private bool NeedsImport(string file, AssetMeta meta)
    {
        int currentVersion = DetectImporter(file).version;
        if (meta.ImporterVersion != currentVersion) return true;
        string hash = ComputeSourceHash(file, meta);
        if (!string.Equals(hash, meta.SourceHash, StringComparison.OrdinalIgnoreCase)) return true;
        if (meta.Settings is TextureImportSettings && !File.Exists(TextureMetaPath(meta.Guid))) return true;
        if (meta.Settings is ModelImportSettings && !File.Exists(ModelArtifactPath(meta.Guid))) return true;
        if (!File.Exists(MainThumbPath(meta.Guid))) return true;
        if (meta.Settings is ModelImportSettings)
        {
            // sub-asset thumbnails are checked after loading the model cache during rebuild
        }
        return false;
    }

    private string ComputeSourceHash(string file, AssetMeta meta)
    {
        try
        {
            using var sha = SHA256.Create();
            var src = File.ReadAllBytes(file);
            var cfg = Encoding.UTF8.GetBytes($"|{meta.Importer}|{meta.ImporterVersion}|{JsonUtil.Serialize(meta.Settings, false)}");
            sha.TransformBlock(src, 0, src.Length, null, 0);
            sha.TransformFinalBlock(cfg, 0, cfg.Length);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }
        catch { return Guid.NewGuid().ToString("N"); }
    }

    public void SaveMeta(AssetMeta meta)
    {
        if (!_pathByGuid.TryGetValue(meta.Guid, out var file)) return;
        try { JsonUtil.SaveFile(file + ".meta", meta); } catch (Exception ex) { Logger.Error($"Failed to write meta for '{Path.GetFileName(file)}': {ex.Message}", "Assets"); }
    }

    public AssetMeta GetMeta(string guid) => guid != null && _metas.TryGetValue(guid, out var m) ? m : null;
    public string GetSourcePathByGuid(string guid) => guid != null && _pathByGuid.TryGetValue(guid, out var p) ? p : null;
    public string GetSourcePath(AssetRef r) => GetSourcePathByGuid(r.Guid);
    public string GetRelativePath(string fullPath) => PathUtil.Relative(ProjectRoot, fullPath);
    public string GetArtifactDir(string guid) => Path.Combine(ArtifactsRoot, guid);
    public string TextureMetaPath(string guid) => Path.Combine(GetArtifactDir(guid), "texture.json");
    public string TextureDataPath(string guid) => Path.Combine(GetArtifactDir(guid), "texture.bin");
    public string ModelArtifactPath(string guid) => Path.Combine(GetArtifactDir(guid), "model.json");
    public string MainThumbPath(string guid) => Path.Combine(ThumbnailsRoot, guid + ".png");
    public string SubThumbPath(string guid, string subKey) => Path.Combine(ThumbnailsRoot, guid + "_" + PathUtil.SanitizeIdentifier(subKey) + ".png");

    // ============================================================ importing
    private void ImportInternal(string file, AssetMeta meta)
    {
        try
        {
            _modelCache.Remove(meta.Guid); _clipCache.Remove(meta.Guid);
            string hash = ComputeSourceHash(file, meta);
            if (meta.Settings is TextureImportSettings ts) ImportTexture(file, meta, ts);
            else if (meta.Settings is ModelImportSettings ms) ImportModel(file, meta, ms);
            else ImportNative(file, meta);
            meta.SourceHash = hash;
            meta.ImporterVersion = DetectImporter(file).version;
            meta.ImportedAtUtc = DateTime.UtcNow.ToString("O");
            SaveMeta(meta);
        }
        catch (Exception ex)
        {
            Logger.Error($"Import failed for '{GetRelativePath(file)}': {ex.Message}", "Assets");
            meta.SourceHash = ""; // permit retry on next scan
            meta.ImportedAtUtc = DateTime.UtcNow.ToString("O");
            SaveMeta(meta);
        }
    }

    public void Reimport(string guid, bool force = true)
    {
        if (!_metas.TryGetValue(guid, out var meta) || !_pathByGuid.TryGetValue(guid, out var file)) return;
        if (!File.Exists(file)) { Scan(); return; }
        if (meta.Settings is ModelImportSettings)
        {
            // Model reimport re-extracts its .anim clips; scan to register/import the written files.
            ImportInternal(file, meta);
            Scan();
        }
        else
        {
            ImportInternal(file, meta);
            RebuildIndex();
        }
        RefreshDependents(guid, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        OnAssetModified?.Invoke(guid);
        OnChanged?.Invoke();
    }

    public void Reimport(AssetRef r) => Reimport(r.Guid);

    private void ImportTexture(string file, AssetMeta meta, TextureImportSettings s)
    {
        var src = ImageUtil.DecodeFile(file);
        if (s.FlipY) ImageUtil.FlipY(src);
        int sw = src.Width, sh = src.Height;
        RawImage img = src;
        if (s.MaxSize > 0 && (src.Width > s.MaxSize || src.Height > s.MaxSize))
        {
            float scale = MathF.Min(s.MaxSize / (float)src.Width, s.MaxSize / (float)src.Height);
            img = ImageUtil.Resize(src, Math.Max(1, (int)MathF.Round(src.Width * scale)), Math.Max(1, (int)MathF.Round(src.Height * scale)), true);
        }
        var mips = new List<RawImage> { img };
        if (s.GenerateMipmaps)
        {
            int w = img.Width, h = img.Height; var cur = img;
            while (w > 1 || h > 1) { w = Math.Max(1, w / 2); h = Math.Max(1, h / 2); var next = ImageUtil.BoxMip(cur, w, h); mips.Add(next); cur = next; }
        }
        var ta = new TextureArtifact
        {
            Width = img.Width, Height = img.Height, SourceWidth = sw, SourceHeight = sh,
            SRGB = s.SRGB, Wrap = s.Wrap, Filter = s.Filter, AnisoLevel = s.AnisoLevel,
            Format = s.Compression switch { TextureCompression.BC1 => "BC1", TextureCompression.BC3 => "BC3", TextureCompression.BC5 => "BC5", _ => "RGBA8" }
        };
        using var ms = new MemoryStream();
        foreach (var mip in mips)
        {
            var encoded = BcCodec.Encode(mip, s.Compression);
            ta.Levels.Add(new TextureMipLevel { Width = mip.Width, Height = mip.Height, Offset = (int)ms.Position, Size = encoded.Length });
            ms.Write(encoded, 0, encoded.Length);
        }
        var data = ms.ToArray();
        ta.DataSize = data.Length;
        Directory.CreateDirectory(GetArtifactDir(meta.Guid));
        File.WriteAllBytes(TextureDataPath(meta.Guid), data);
        JsonUtil.SaveFile(TextureMetaPath(meta.Guid), ta);
        var imported = new ImportedTexture { Meta = ta, Data = data };
        SavePng(MainThumbPath(meta.Guid), ThumbnailGenerator.Texture(imported));
        meta.Dependencies.Clear();
    }

    private void ImportModel(string file, AssetMeta meta, ModelImportSettings s)
    {
        var warnings = new List<string>();
        var artifact = ModelImporter.Import(file, s, warnings);
        foreach (var w in warnings) Logger.Warn($"Model '{Path.GetFileName(file)}': {w}", "Assets");
        Directory.CreateDirectory(GetArtifactDir(meta.Guid));
        JsonUtil.SaveFile(ModelArtifactPath(meta.Guid), artifact);
        _modelCache[meta.Guid] = artifact;
        WriteModelThumbnails(meta.Guid, artifact, s);
        // clips used to be model sub-assets with "_anim_*" thumbnails; they are standalone .anim assets now
        try { foreach (var t in Directory.EnumerateFiles(ThumbnailsRoot, meta.Guid + "_anim_*.png")) File.Delete(t); } catch { }
        ExtractAnimationClips(file, meta, artifact);
        meta.Dependencies.Clear();
    }

    /// <summary>
    /// Extracts the imported model's animation clips into standalone .anim assets inside a folder named after the model
    /// (Assets/Models/Fox.glb -> Assets/Models/Fox/Walk.anim). Existing clips extracted from this model are overwritten
    /// in place (their .meta GUID stays stable so controllers keep working); clips that no longer exist in the model are
    /// removed; hand-authored .anim files in the folder are never touched.
    /// </summary>
    private void ExtractAnimationClips(string modelFile, AssetMeta meta, ModelArtifact artifact)
    {
        string dir = Path.Combine(Path.GetDirectoryName(modelFile) ?? AssetsRoot, Path.GetFileNameWithoutExtension(modelFile));
        var wanted = new Dictionary<string, AnimationClipData>(StringComparer.OrdinalIgnoreCase);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var clip in artifact.Animations ?? new List<AnimationClipData>())
        {
            string baseName = PathUtil.SafeFileName(string.IsNullOrWhiteSpace(clip.Name) ? "Animation" : clip.Name);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Animation";
            string name = baseName; int k = 1;
            while (!usedNames.Add(name)) name = baseName + "_" + k++;
            wanted[Path.Combine(dir, name + ".anim")] = clip;
        }
        if (Directory.Exists(dir))
        {
            foreach (var existing in Directory.EnumerateFiles(dir, "*.anim").ToList())
            {
                if (wanted.ContainsKey(existing)) continue;
                var asset = TryLoadClipAssetFile(existing);
                if (asset != null && string.Equals(asset.SourceGuid, meta.Guid, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(existing); if (File.Exists(existing + ".meta")) File.Delete(existing + ".meta"); } catch { }
                }
            }
        }
        foreach (var (path, clip) in wanted)
        {
            if (File.Exists(path))
            {
                var existing = TryLoadClipAssetFile(path);
                // only refresh clips that belong to this model; never clobber a hand-authored or foreign .anim
                if (existing == null || !string.Equals(existing.SourceGuid, meta.Guid, StringComparison.OrdinalIgnoreCase)) continue;
            }
            Directory.CreateDirectory(dir);
            JsonUtil.SaveFile(path, new AnimationClipAsset { SourceGuid = meta.Guid, SourceClip = clip.Name, Clip = clip });
        }
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
    }

    private static AnimationClipAsset TryLoadClipAssetFile(string path)
    {
        try { return File.Exists(path) ? JsonUtil.LoadFile<AnimationClipAsset>(path) : null; }
        catch { return null; }
    }

    /// <summary>Loads a standalone .anim asset's wrapper (source model info + clip); null when missing or not an AnimationClip asset.</summary>
    public AnimationClipAsset LoadClipAsset(string guid)
    {
        if (string.IsNullOrEmpty(guid) || !_pathByGuid.TryGetValue(guid, out var file)) return null;
        if (GetTypeFromPath(file) != AssetType.AnimationClip) return null;
        return TryLoadClipAssetFile(file);
    }

    /// <summary>Loads an animation clip referenced as a standalone .anim asset (main asset GUID; sub-asset keys are not clips).</summary>
    public AnimationClipData LoadClip(AssetRef r)
    {
        if (r.IsEmpty || !string.IsNullOrEmpty(r.SubAsset)) return null;
        if (_clipCache.TryGetValue(r.Guid, out var cached)) return cached;
        if (!_pathByGuid.TryGetValue(r.Guid, out var file) || GetTypeFromPath(file) != AssetType.AnimationClip) return null;
        var asset = TryLoadClipAssetFile(file);
        var clip = asset?.Clip;
        if (clip == null) return null;
        if (string.IsNullOrWhiteSpace(clip.Name)) clip.Name = Path.GetFileNameWithoutExtension(file);
        _clipCache[r.Guid] = clip;
        return clip;
    }

    public AnimationClipData LoadClip(string clipKey) => string.IsNullOrEmpty(clipKey) ? null : LoadClip(AssetRef.Parse(clipKey));

    /// <summary>
    /// Writes edited clip data back to a standalone .anim asset (the wrapper's SourceGuid / SourceClip provenance is
    /// kept), reimports it so the thumbnail and dependent controller previews refresh, and keeps the asset GUID.
    /// </summary>
    public bool SaveAnimationClip(string guid, AnimationClipData clip)
    {
        if (clip == null || string.IsNullOrEmpty(guid) || !_pathByGuid.TryGetValue(guid, out var file)) return false;
        if (GetTypeFromPath(file) != AssetType.AnimationClip || !_metas.TryGetValue(guid, out var meta)) return false;
        var asset = TryLoadClipAssetFile(file) ?? new AnimationClipAsset();
        asset.Clip = clip;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        JsonUtil.SaveFile(file, asset);
        ImportInternal(file, meta);
        RebuildIndex();
        RefreshDependents(guid, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        OnAssetModified?.Invoke(guid);
        OnChanged?.Invoke();
        return true;
    }

    public AssetRef CreateAnimationClip(string folderRelative, string name, AnimationClipData clip = null)
    {
        name = string.IsNullOrWhiteSpace(name) ? "New Animation Clip" : name;
        if (clip == null) clip = new AnimationClipData { Name = name };
        else if (string.IsNullOrWhiteSpace(clip.Name)) clip.Name = name;
        var asset = new AnimationClipAsset { Version = 1, SourceGuid = "", SourceClip = "", Clip = clip };
        return CreateAsset(AssetType.AnimationClip, folderRelative, name, asset);
    }

    private void WriteModelThumbnails(string guid, ModelArtifact artifact, ModelImportSettings s)
    {
        SavePng(MainThumbPath(guid), ThumbnailGenerator.Model(artifact, s));
        for (int i = 0; i < artifact.Meshes.Count; i++)
        {
            var sub = new ModelArtifact { Name = artifact.Meshes[i].Name, Materials = artifact.Materials, Textures = artifact.Textures, Meshes = { artifact.Meshes[i] } };
            SavePng(SubThumbPath(guid, "mesh:" + i), ThumbnailGenerator.Model(sub, s));
        }
    }

    private void ImportNative(string file, AssetMeta meta)
    {
        var type = GetTypeFromPath(file);
        meta.Dependencies.Clear();
        RawImage thumb = null;
        try
        {
            switch (type)
            {
                case AssetType.Material:
                {
                    var mat = JsonUtil.LoadFile<MaterialAsset>(file);
                    var graph = LoadShaderGraphByGuid(mat.ShaderGuid) ?? ShaderGraphTemplates.CreateStandardPBR("StandardPBR");
                    if (!string.IsNullOrEmpty(mat.ShaderGuid)) meta.Dependencies.Add(mat.ShaderGuid);
                    thumb = ThumbnailGenerator.Material(mat, graph, LoadTexturePreview);
                    foreach (var kv in mat.Textures) { var r = AssetRef.Parse(kv.Value); if (!r.IsEmpty) meta.Dependencies.Add(r.Guid); }
                    break;
                }
                case AssetType.ShaderGraph:
                {
                    var g = JsonUtil.LoadFile<ShaderGraphData>(file);
                    g.EnsureSurfaceDefaults();
                    thumb = ThumbnailGenerator.ShaderGraph(g);
                    foreach (var p in g.Properties) if (p.Type == ShaderPropertyType.Texture2D && !string.IsNullOrEmpty(p.TextureDefault)) { var r = AssetRef.Parse(p.TextureDefault); meta.Dependencies.Add(r.Guid); }
                    break;
                }
                case AssetType.AnimatorController:
                {
                    var c = JsonUtil.LoadFile<AnimatorControllerData>(file);
                    thumb = ThumbnailGenerator.AnimatorController(c);
                    foreach (var st in c.Layers.SelectMany(l => l.States)) { var r = AssetRef.Parse(st.Clip); if (!r.IsEmpty) meta.Dependencies.Add(r.Guid); }
                    break;
                }
                case AssetType.AnimationClip:
                {
                    var clipAsset = TryLoadClipAssetFile(file);
                    if (clipAsset != null && !string.IsNullOrEmpty(clipAsset.SourceGuid)) meta.Dependencies.Add(clipAsset.SourceGuid);
                    thumb = ThumbnailGenerator.AnimationClip(clipAsset?.Clip);
                    break;
                }
                case AssetType.Scene:
                case AssetType.Prefab:
                    if (_customThumbnailers.TryGetValue(type, out var gen)) { thumb = gen(file); meta.CustomThumbnail = true; }
                    else meta.CustomThumbnail = false;
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to validate '{Path.GetFileName(file)}': {ex.Message}", "Assets");
        }
        thumb ??= ThumbnailGenerator.Default(type);
        SavePng(MainThumbPath(meta.Guid), thumb);
    }

    private RawImage LoadTexturePreview(AssetRef r)
    {
        var t = LoadTextureArtifact(r.Guid);
        if (t == null) return null;
        try { var raw = BcCodec.Decode(t.Data, t.Meta.Width, t.Meta.Height, ThumbnailGenerator.ParseCompression(t.Meta.Format)); return ImageUtil.Resize(raw, 128, 128, true); }
        catch { return null; }
    }

    private void EnsureThumbnails(AssetMeta meta, string file)
    {
        // Scene/Prefab thumbnails come from an editor-registered generator; regenerate a placeholder thumb once a generator becomes available.
        if (!meta.CustomThumbnail && _customThumbnailers.ContainsKey(GetTypeFromPath(file)) && meta.Settings is NativeImportSettings)
        {
            RegenerateThumbnail(meta.Guid);
            return;
        }
        if (!File.Exists(MainThumbPath(meta.Guid)))
        {
            if (meta.Settings is TextureImportSettings) { var t = LoadTextureArtifact(meta.Guid); if (t != null) { SavePng(MainThumbPath(meta.Guid), ThumbnailGenerator.Texture(t)); return; } }
            else if (meta.Settings is ModelImportSettings) { var m = LoadModel(meta.Guid); if (m != null) { WriteModelThumbnails(meta.Guid, m, (ModelImportSettings)meta.Settings); return; } }
            RegenerateThumbnail(meta.Guid);
        }
        else if (meta.Settings is ModelImportSettings)
        {
            var m = LoadModel(meta.Guid);
            if (m != null)
            {
                bool missing = false;
                for (int i = 0; i < m.Meshes.Count && !missing; i++) if (!File.Exists(SubThumbPath(meta.Guid, "mesh:" + i))) missing = true;
                if (missing) WriteModelThumbnails(meta.Guid, m, (ModelImportSettings)meta.Settings);
            }
        }
    }

    /// <summary>Regenerates the thumbnail (and sub-asset thumbnails) from current source/artifacts.</summary>
    public void RegenerateThumbnail(string guid)
    {
        if (!_metas.TryGetValue(guid, out var meta) || !_pathByGuid.TryGetValue(guid, out var file)) return;
        try
        {
            if (meta.Settings is TextureImportSettings) { var t = LoadTextureArtifact(guid); if (t != null) SavePng(MainThumbPath(guid), ThumbnailGenerator.Texture(t)); }
            else if (meta.Settings is ModelImportSettings) { var m = LoadModel(guid); if (m != null) WriteModelThumbnails(guid, m, (ModelImportSettings)meta.Settings); }
            else
            {
                var deps = meta.Dependencies.ToList(); bool wasCustom = meta.CustomThumbnail;
                ImportNative(file, meta);
                if (wasCustom != meta.CustomThumbnail || !deps.SequenceEqual(meta.Dependencies)) { SaveMeta(meta); RebuildIndex(); }
            }
        }
        catch (Exception ex) { Logger.Warn($"Thumbnail regeneration failed for {guid}: {ex.Message}", "Assets"); }
    }

    private void RefreshDependents(string guid, HashSet<string> visited)
    {
        if (!visited.Add(guid)) return;
        if (!_reverseDeps.TryGetValue(guid, out var deps)) return;
        foreach (var dep in deps.ToList())
        {
            if (dep.Equals(guid, StringComparison.OrdinalIgnoreCase)) continue;
            RegenerateThumbnail(dep);
            OnAssetModified?.Invoke(dep);
            RefreshDependents(dep, visited);
        }
    }

    public void RefreshAllDependentThumbnails()
    {
        foreach (var info in _mainInfos.Values)
        {
            var type = info.Type;
            if (type is AssetType.Material or AssetType.ShaderGraph or AssetType.AnimatorController or AssetType.Scene or AssetType.Prefab)
                RegenerateThumbnail(info.Guid);
        }
    }

    private static void SavePng(string path, RawImage img)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ImageUtil.SavePng(path, img);
    }

    // ============================================================ index
    private void RebuildIndex()
    {
        _byKey.Clear(); _mainInfos.Clear(); _all.Clear(); _reverseDeps.Clear();
        var sorted = _metas.Values.Where(m => _pathByGuid.ContainsKey(m.Guid)).OrderBy(m => _pathByGuid[m.Guid], StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var meta in sorted)
        {
            var file = _pathByGuid[meta.Guid];
            if (!File.Exists(file)) continue;
            var type = GetTypeFromPath(file);
            string rel = PathUtil.Relative(ProjectRoot, file);
            string name = Path.GetFileNameWithoutExtension(file);
            var info = new AssetInfo
            {
                Guid = meta.Guid, Type = type, RelativePath = rel, FullPath = file, Name = name, DisplayName = name,
                Extension = Path.GetExtension(file), ThumbnailPath = MainThumbPath(meta.Guid)
            };
            _mainInfos[meta.Guid] = info; _byKey[info.Key] = info; _all.Add(info);

            if (type == AssetType.Model)
            {
                var artifact = LoadModel(meta.Guid);
                if (artifact != null)
                {
                    for (int i = 0; i < artifact.Meshes.Count; i++)
                    {
                        var sub = new AssetInfo
                        {
                            Guid = meta.Guid, ParentGuid = meta.Guid, SubKey = "mesh:" + i, Type = AssetType.Mesh, IsSubAsset = true,
                            RelativePath = rel, FullPath = file, Name = artifact.Meshes[i].Name, DisplayName = artifact.Meshes[i].Name, Extension = ".mesh",
                            ThumbnailPath = SubThumbPath(meta.Guid, "mesh:" + i)
                        };
                        _byKey[sub.Key] = sub; _all.Add(sub);
                    }
                }
            }
        }
        foreach (var meta in _metas.Values)
            foreach (var dep in meta.Dependencies)
            {
                if (string.IsNullOrEmpty(dep)) continue;
                if (!_reverseDeps.TryGetValue(dep, out var set)) { set = new HashSet<string>(StringComparer.OrdinalIgnoreCase); _reverseDeps[dep] = set; }
                set.Add(meta.Guid);
            }
    }

    public AssetInfo GetInfo(AssetRef r) => r.IsEmpty ? null : GetInfo(r.Key);
    public AssetInfo GetInfo(string key) => key != null && _byKey.TryGetValue(key, out var info) ? info : null;
    public AssetInfo GetMainInfo(string guid) => guid != null && _mainInfos.TryGetValue(guid, out var info) ? info : null;
    public IReadOnlyList<AssetInfo> GetSubAssets(string guid) => _all.Where(a => a.IsSubAsset && a.ParentGuid.Equals(guid, StringComparison.OrdinalIgnoreCase)).ToList();
    public IReadOnlyList<string> GetDependencies(string guid) => _metas.TryGetValue(guid, out var m) ? m.Dependencies : Array.Empty<string>();

    public AssetRef FindRefByPath(string relativeOrFullPath)
    {
        string full = Path.IsPathRooted(relativeOrFullPath) ? relativeOrFullPath : Path.Combine(ProjectRoot, relativeOrFullPath);
        full = Path.GetFullPath(full);
        foreach (var info in _mainInfos.Values) if (string.Equals(Path.GetFullPath(info.FullPath), full, StringComparison.OrdinalIgnoreCase)) return new AssetRef(info.Guid);
        return AssetRef.None;
    }

    // ============================================================ artifact loading
    public ImportedTexture LoadTextureArtifact(string guid)
    {
        if (string.IsNullOrEmpty(guid)) return null;
        try
        {
            string mp = TextureMetaPath(guid), dp = TextureDataPath(guid);
            if (!File.Exists(mp) || !File.Exists(dp)) return null;
            var meta = JsonUtil.LoadFile<TextureArtifact>(mp);
            return new ImportedTexture { Meta = meta, Data = File.ReadAllBytes(dp) };
        }
        catch (Exception ex) { Logger.Warn($"Failed to load texture artifact {guid}: {ex.Message}", "Assets"); return null; }
    }

    public ModelArtifact LoadModel(string guid)
    {
        if (string.IsNullOrEmpty(guid)) return null;
        if (_modelCache.TryGetValue(guid, out var cached)) return cached;
        try
        {
            string path = ModelArtifactPath(guid);
            if (!File.Exists(path)) return null;
            var m = JsonUtil.LoadFile<ModelArtifact>(path);
            _modelCache[guid] = m; return m;
        }
        catch (Exception ex) { Logger.Warn($"Failed to load model artifact {guid}: {ex.Message}", "Assets"); return null; }
    }

    public ShaderGraphData LoadShaderGraphByGuid(string guid, bool fallbackToStandard = false)
    {
        if (string.IsNullOrEmpty(guid)) return fallbackToStandard ? ShaderGraphTemplates.CreateStandardPBR() : null;
        try
        {
            var path = GetSourcePathByGuid(guid);
            if (path == null || !File.Exists(path)) return fallbackToStandard ? ShaderGraphTemplates.CreateStandardPBR() : null;
            var g = JsonUtil.LoadFile<ShaderGraphData>(path); g.EnsureSurfaceDefaults(); return g;
        }
        catch (Exception ex) { Logger.Warn($"Failed to load shader graph {guid}: {ex.Message}", "Assets"); return fallbackToStandard ? ShaderGraphTemplates.CreateStandardPBR() : null; }
    }

    public ShaderGraphData LoadShaderGraph(AssetRef r, bool fallbackToStandard = false) => r.IsEmpty ? (fallbackToStandard ? ShaderGraphTemplates.CreateStandardPBR() : null) : LoadShaderGraphByGuid(r.Guid, fallbackToStandard);

    public MaterialAsset LoadMaterial(AssetRef r, ShaderGraphData graphFallback = null)
    {
        var info = GetInfo(r); if (info == null) return null;
        try
        {
            var mat = JsonUtil.LoadFile<MaterialAsset>(info.FullPath);
            var graph = LoadShaderGraphByGuid(mat.ShaderGuid, false) ?? graphFallback;
            if (graph != null) mat.ApplyDefaults(graph);
            return mat;
        }
        catch (Exception ex) { Logger.Warn($"Failed to load material {info.Name}: {ex.Message}", "Assets"); return null; }
    }

    public AnimatorControllerData LoadController(AssetRef r)
    {
        var info = GetInfo(r); if (info == null) return null;
        try { var c = JsonUtil.LoadFile<AnimatorControllerData>(info.FullPath); c.EnsureValid(); return c; }
        catch (Exception ex) { Logger.Warn($"Failed to load animator controller {info.Name}: {ex.Message}", "Assets"); return null; }
    }

    // ============================================================ saving / editing
    public bool SaveMaterial(string guid, MaterialAsset mat)
    {
        var path = GetSourcePathByGuid(guid); if (path == null) return false;
        try { mat.Name = Path.GetFileNameWithoutExtension(path); JsonUtil.SaveFile(path, mat); Reimport(guid); return true; }
        catch (Exception ex) { Logger.Error($"Save material failed: {ex.Message}", "Assets"); return false; }
    }

    public bool SaveShaderGraph(string guid, ShaderGraphData graph)
    {
        var path = GetSourcePathByGuid(guid); if (path == null) return false;
        try { graph.Name = Path.GetFileNameWithoutExtension(path); JsonUtil.SaveFile(path, graph); Reimport(guid); return true; }
        catch (Exception ex) { Logger.Error($"Save shader graph failed: {ex.Message}", "Assets"); return false; }
    }

    public bool SaveController(string guid, AnimatorControllerData controller)
    {
        var path = GetSourcePathByGuid(guid); if (path == null) return false;
        try { controller.Name = Path.GetFileNameWithoutExtension(path); JsonUtil.SaveFile(path, controller); Reimport(guid); return true; }
        catch (Exception ex) { Logger.Error($"Save animator controller failed: {ex.Message}", "Assets"); return false; }
    }

    /// <summary>Reimports a texture after importer settings were edited.</summary>
    public void ApplyImportSettings(string guid)
    {
        if (!_metas.TryGetValue(guid, out var meta) || !_pathByGuid.TryGetValue(guid, out var file)) return;
        meta.SourceHash = ""; SaveMeta(meta);
        Reimport(guid);
    }

    public AssetRef CreateAsset(AssetType type, string folderRelative, string baseName, object data)
    {
        string ext = ExtensionForType(type);
        baseName = PathUtil.SafeFileName(string.IsNullOrWhiteSpace(baseName) ? "New " + type : baseName);
        string dir = Path.Combine(AssetsRoot, folderRelative ?? "");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, baseName + ext); int k = 1;
        while (File.Exists(file) || File.Exists(file + ".meta")) file = Path.Combine(dir, $"{baseName}_{k++}{ext}");
        JsonUtil.SaveFile(file, data);
        var meta = CreateDefaultMeta(file);
        _metas[meta.Guid] = meta; _pathByGuid[meta.Guid] = file;
        ImportInternal(file, meta);
        RebuildIndex();
        OnChanged?.Invoke();
        var info = GetMainInfo(meta.Guid);
        if (info != null) Logger.Success($"Created {type} asset '{info.RelativePath}'.", "Assets");
        return new AssetRef(meta.Guid);
    }

    public AssetRef CreateShaderGraph(string folderRelative, string name, ShaderGraphData graph = null)
        => CreateAsset(AssetType.ShaderGraph, folderRelative, name, graph ?? ShaderGraphTemplates.CreateEmpty(name));

    public AssetRef CreateMaterial(string folderRelative, string name, ShaderGraphData graph, string shaderGuid)
    {
        var m = MaterialAsset.CreateDefault(name, shaderGuid, graph);
        return CreateAsset(AssetType.Material, folderRelative, name, m);
    }

    public AssetRef CreateAnimatorController(string folderRelative, string name, AnimatorControllerData controller = null)
        => CreateAsset(AssetType.AnimatorController, folderRelative, name, controller ?? new AnimatorControllerData { Name = name });

    public string CreateFolder(string folderRelative, string name)
    {
        name = PathUtil.SafeFileName(name);
        var dir = Path.Combine(AssetsRoot, folderRelative ?? "", name);
        int k = 1; string baseDir = dir; while (Directory.Exists(dir)) dir = baseDir + "_" + k++;
        Directory.CreateDirectory(dir);
        OnChanged?.Invoke();
        return PathUtil.Relative(AssetsRoot, dir);
    }

    public bool DeleteAsset(string guid)
    {
        if (!_metas.TryGetValue(guid, out var meta) || !_pathByGuid.TryGetValue(guid, out var file)) return false;
        try
        {
            // also delete model subasset thumbnails via prefix
            if (Directory.Exists(GetArtifactDir(guid))) Directory.Delete(GetArtifactDir(guid), true);
            foreach (var thumb in Directory.EnumerateFiles(ThumbnailsRoot, guid + "*.png").ToList()) File.Delete(thumb);
            if (File.Exists(file + ".meta")) File.Delete(file + ".meta");
            if (File.Exists(file)) File.Delete(file);
            _metas.Remove(guid); _pathByGuid.Remove(guid); _modelCache.Remove(guid); _clipCache.Remove(guid);
            Scan();
            return true;
        }
        catch (Exception ex) { Logger.Error($"Delete asset failed: {ex.Message}", "Assets"); return false; }
    }

    public bool RenameAsset(string guid, string newName)
    {
        if (!_pathByGuid.TryGetValue(guid, out var file)) return false;
        newName = PathUtil.SafeFileName(newName); if (string.IsNullOrWhiteSpace(newName)) return false;
        string ext = Path.GetExtension(file);
        string dir = Path.GetDirectoryName(file)!;
        string target = Path.Combine(dir, newName + ext);
        if (string.Equals(target, file, StringComparison.OrdinalIgnoreCase)) return true;
        if (File.Exists(target)) return false;
        try
        {
            File.Move(file, target); File.Move(file + ".meta", target + ".meta");
            _pathByGuid[guid] = target; Scan(); return true;
        }
        catch (Exception ex) { Logger.Error($"Rename failed: {ex.Message}", "Assets"); return false; }
    }

    public bool MoveAsset(string guid, string targetFolderRelative)
    {
        if (!_pathByGuid.TryGetValue(guid, out var file)) return false;
        string dir = Path.Combine(AssetsRoot, targetFolderRelative ?? "");
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, Path.GetFileName(file));
        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)) return true;
        if (File.Exists(target)) return false;
        try { File.Move(file, target); File.Move(file + ".meta", target + ".meta"); _pathByGuid[guid] = target; Scan(); return true; }
        catch (Exception ex) { Logger.Error($"Move failed: {ex.Message}", "Assets"); return false; }
    }

    /// <summary>Loads a 128px thumbnail as pixels (used by tests and CPU previews).</summary>
    public RawImage LoadThumbnail(AssetRef r)
    {
        var info = GetInfo(r); if (info == null || !File.Exists(info.ThumbnailPath)) return null;
        try { return ImageUtil.DecodeFile(info.ThumbnailPath); } catch { return null; }
    }
}
