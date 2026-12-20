using System.Text.Json.Serialization;
using LinkEngine.Core;

namespace LinkEngine.Assets;

public enum AssetType { Other, Texture, Model, Mesh, Material, ShaderGraph, AnimatorController, AnimationClip, Scene, Prefab, Folder }

public enum TextureCompression { None, BC1, BC3, BC5 }
public enum TextureWrap { Repeat, Clamp, Mirror }
public enum TextureFilter { Point, Bilinear, Trilinear }

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(NativeImportSettings), "native")]
[JsonDerivedType(typeof(TextureImportSettings), "texture")]
[JsonDerivedType(typeof(ModelImportSettings), "model")]
public abstract class ImporterSettings
{
    public abstract ImporterSettings Clone();
}

public sealed class NativeImportSettings : ImporterSettings
{
    public override ImporterSettings Clone() => new NativeImportSettings();
}

public sealed class TextureImportSettings : ImporterSettings
{
    /// <summary>Maximum imported dimension; 0 keeps the source resolution.</summary>
    public int MaxSize { get; set; } = 1024;
    public TextureCompression Compression { get; set; } = TextureCompression.BC1;
    public TextureWrap Wrap { get; set; } = TextureWrap.Repeat;
    public TextureFilter Filter { get; set; } = TextureFilter.Trilinear;
    public bool GenerateMipmaps { get; set; } = true;
    public bool SRGB { get; set; } = true;
    public float AnisoLevel { get; set; } = 4f;
    public bool FlipY { get; set; } = false;
    public override ImporterSettings Clone() => (TextureImportSettings)MemberwiseClone();
}

public sealed class ModelImportSettings : ImporterSettings
{
    public float Scale { get; set; } = 1f;
    public bool GenerateNormals { get; set; } = false;
    public bool GenerateTangents { get; set; } = false;
    public bool ImportAnimations { get; set; } = true;
    public bool ImportMaterials { get; set; } = true;
    public bool LoopAnimations { get; set; } = true;
    public bool AddCollider { get; set; } = false;
    public string ThumbnailYawPitch { get; set; } = "35,20";
    public override ImporterSettings Clone() => (ModelImportSettings)MemberwiseClone();
}

public sealed class AssetMeta
{
    public string Guid { get; set; } = "";
    public string Importer { get; set; } = "Native";
    public int ImporterVersion { get; set; } = 1;
    public ImporterSettings Settings { get; set; } = new NativeImportSettings();
    public List<string> Dependencies { get; set; } = new();
    public string SourceHash { get; set; } = "";
    public string ImportedAtUtc { get; set; } = "";
    /// <summary>True once the thumbnail was produced by a registered custom generator (Scene/Prefab).</summary>
    public bool CustomThumbnail { get; set; }
}

public readonly struct AssetRef : IEquatable<AssetRef>
{
    private readonly string _guid;
    private readonly string _subAsset;
    // default(AssetRef) must behave like AssetRef.None: expose empty strings instead of null so callers can safely read Guid/Key.
    public string Guid => _guid ?? "";
    public string SubAsset => _subAsset ?? "";
    public bool IsEmpty => string.IsNullOrEmpty(_guid);
    public AssetRef(string guid, string subAsset = null) { _guid = guid ?? ""; _subAsset = subAsset ?? ""; }
    public static AssetRef None => default;
    public string Key => string.IsNullOrEmpty(SubAsset) ? Guid : Guid + ":" + SubAsset;
    public static AssetRef Parse(string key)
    {
        if (string.IsNullOrEmpty(key)) return None;
        var i = key.IndexOf(':');
        return i < 0 ? new AssetRef(key) : new AssetRef(key[..i], key[(i + 1)..]);
    }
    public static bool TryParse(string key, out AssetRef r) { r = Parse(key); return !r.IsEmpty; }
    public override string ToString() => Key;
    public bool Equals(AssetRef other) => string.Equals(Key, other.Key, StringComparison.OrdinalIgnoreCase);
    public override bool Equals(object obj) => obj is AssetRef r && Equals(r);
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Key ?? "");
    public static bool operator ==(AssetRef a, AssetRef b) => a.Equals(b);
    public static bool operator !=(AssetRef a, AssetRef b) => !a.Equals(b);
}

public sealed class AssetInfo
{
    public string Guid { get; set; } = "";
    public AssetType Type { get; set; }
    public string RelativePath { get; set; } = "";
    public string FullPath { get; set; } = "";
    public string Name { get; set; } = "";
    public string Extension { get; set; } = "";
    public string SubKey { get; set; } = "";
    public bool IsSubAsset { get; set; }
    public string ParentGuid { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ThumbnailPath { get; set; } = "";
    public string Key => IsSubAsset ? Guid + ":" + SubKey : Guid;
    public string RelativeFolder => RelativePath.Contains('/') ? RelativePath[..RelativePath.LastIndexOf('/')] : "";
}

public sealed class MeshSubAssetInfo
{
    public string Name { get; set; } = "";
    public int Index { get; set; }
    public int VertexCount { get; set; }
    public int TriangleCount { get; set; }
}
