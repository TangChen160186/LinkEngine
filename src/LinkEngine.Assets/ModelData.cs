using LinkEngine.Core;
using System.Numerics;

namespace LinkEngine.Assets;

public sealed class ModelTextureData
{
    public string Name { get; set; } = "texture";
    public string MimeType { get; set; } = "image/png";
    /// <summary>Encoded image bytes (PNG/JPEG) as stored in the glTF source.</summary>
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class ModelMaterialData
{
    public string Name { get; set; } = "Material";
    public Color4 BaseColorFactor { get; set; } = Color4.White;
    public int BaseColorTexture { get; set; } = -1;
    public float Metallic { get; set; }
    public float Roughness { get; set; } = 0.6f;
    public int MetallicRoughnessTexture { get; set; } = -1;
    public int NormalTexture { get; set; } = -1;
    public float NormalScale { get; set; } = 1f;
    public int OcclusionTexture { get; set; } = -1;
    public float OcclusionStrength { get; set; } = 1f;
    public int EmissiveTexture { get; set; } = -1;
    public Vector3 EmissiveFactor { get; set; } = Vector3.Zero;
    public string AlphaMode { get; set; } = "OPAQUE";
    public float AlphaCutoff { get; set; } = 0.5f;
    public bool DoubleSided { get; set; }
}

public sealed class SubMeshData
{
    public string Name { get; set; } = "SubMesh";
    public int IndexStart { get; set; }
    public int IndexCount { get; set; }
    public int MaterialIndex { get; set; }
    public int VertexCount { get; set; }
    public Bounds3 Bounds { get; set; }
}

/// <summary>Imported mesh geometry with attribute streams stored as parallel arrays (cache-friendly GPU upload).</summary>
public sealed class MeshData
{
    public string Name { get; set; } = "Mesh";
    public List<SubMeshData> SubMeshes { get; set; } = new();
    public List<Vector3> Positions { get; set; } = new();
    public List<Vector3> Normals { get; set; } = new();
    public List<Vector4> Tangents { get; set; } = new();
    public List<Vector2> TexCoords { get; set; } = new();
    public List<Vector4> Colors { get; set; } = new();
    /// <summary>Four bone indices per vertex (flattened, 4 ints per vertex).</summary>
    public List<int> BoneIndices { get; set; } = new();
    public List<Vector4> BoneWeights { get; set; } = new();
    public List<int> Indices { get; set; } = new();
    public Bounds3 Bounds { get; set; } = Bounds3.Empty;
    public bool Skinned { get; set; }
    public int VertexCount => Positions.Count;
    public int TriangleCount => Indices.Count / 3;

    public void RecalculateBounds()
    {
        var bounds = Bounds3.Empty;
        foreach (var p in Positions) bounds.Encapsulate(p);
        if (!bounds.IsValid) bounds = new Bounds3(new Vector3(-0.5f), new Vector3(0.5f));
        Bounds = bounds;
        foreach (var sm in SubMeshes)
        {
            var b = Bounds3.Empty;
            for (int i = sm.IndexStart; i < sm.IndexStart + sm.IndexCount && i < Indices.Count; i++)
            {
                int vi = Indices[i]; if (vi >= 0 && vi < Positions.Count) b.Encapsulate(Positions[vi]);
            }
            sm.Bounds = b.IsValid ? b : Bounds;
        }
    }

    public void GenerateNormals()
    {
        var normals = new Vector3[Positions.Count];
        for (int i = 0; i + 2 < Indices.Count; i += 3)
        {
            int a = Indices[i], b = Indices[i + 1], c = Indices[i + 2];
            if (a >= Positions.Count || b >= Positions.Count || c >= Positions.Count) continue;
            var n = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
            normals[a] += n; normals[b] += n; normals[c] += n;
        }
        Normals = new List<Vector3>(Positions.Count);
        for (int i = 0; i < Positions.Count; i++) Normals.Add(normals[i].LengthSquared() > 1e-12f ? Vector3.Normalize(normals[i]) : Vector3.UnitY);
    }

    public void GenerateTangents()
    {
        var tan = new Vector3[Positions.Count]; var bitan = new Vector3[Positions.Count];
        for (int i = 0; i + 2 < Indices.Count; i += 3)
        {
            int ia = Indices[i], ib = Indices[i + 1], ic = Indices[i + 2];
            if (ia >= Positions.Count || ib >= Positions.Count || ic >= Positions.Count) continue;
            if (ia >= TexCoords.Count || ib >= TexCoords.Count || ic >= TexCoords.Count) continue;
            var p0 = Positions[ia]; var p1 = Positions[ib]; var p2 = Positions[ic];
            var w0 = TexCoords[ia]; var w1 = TexCoords[ib]; var w2 = TexCoords[ic];
            var e1 = p1 - p0; var e2 = p2 - p0; var d1 = w1 - w0; var d2 = w2 - w0;
            float det = d1.X * d2.Y - d2.X * d1.Y; if (MathF.Abs(det) < 1e-10f) continue;
            float r = 1f / det;
            var t = (e1 * d2.Y - e2 * d1.Y) * r; var b = (e2 * d1.X - e1 * d2.X) * r;
            tan[ia] += t; tan[ib] += t; tan[ic] += t; bitan[ia] += b; bitan[ib] += b; bitan[ic] += b;
        }
        Tangents = new List<Vector4>(Positions.Count);
        for (int i = 0; i < Positions.Count; i++)
        {
            var n = i < Normals.Count ? Normals[i] : Vector3.UnitY;
            var t = tan[i] - n * Vector3.Dot(n, tan[i]);
            if (t.LengthSquared() < 1e-10f)
            {
                var axis = MathF.Abs(n.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX;
                t = Vector3.Cross(axis, n);
            }
            t = Vector3.Normalize(t);
            float w = Vector3.Dot(Vector3.Cross(n, t), bitan[i]) < 0f ? -1f : 1f;
            Tangents.Add(new Vector4(t, w));
        }
    }
}

public sealed class SkeletonData
{
    public List<BoneData> Bones { get; set; } = new();
    public int RootBone { get; set; } = 0;
    /// <summary>Uniform scale applied to skin matrices after bind * jointWorld to compensate vertex/rig import scaling.</summary>
    public float SkinPostScale { get; set; } = 1f;
    public bool IsValid => Bones.Count > 0;
}

public sealed class BoneData
{
    public string Name { get; set; } = "Bone";
    public int Parent { get; set; } = -1;
    public Vector3 RestPosition { get; set; }
    public Quaternion RestRotation { get; set; } = Quaternion.Identity;
    public Vector3 RestScale { get; set; } = Vector3.One;
    public Matrix4x4 InverseBindRow { get; set; } = Matrix4x4.Identity;
}

/// <summary>
/// A node of the imported model hierarchy (one glTF node). Bones, mesh nodes and plain helper nodes are all listed so a
/// scene instance can rebuild the exact transform tree Unity-style; animation tracks address nodes by their path.
/// </summary>
public sealed class ModelNodeData
{
    public string Name { get; set; } = "node";
    /// <summary>Index into <see cref="ModelArtifact.Nodes"/>; -1 for a scene root node.</summary>
    public int Parent { get; set; } = -1;
    /// <summary>Skin joint index (index into the skeleton / SkinnedMeshRenderer bones); -1 for non-joint nodes.</summary>
    public int BoneIndex { get; set; } = -1;
    /// <summary>Index into <see cref="ModelArtifact.Meshes"/> when this node carries a mesh; -1 otherwise.</summary>
    public int MeshIndex { get; set; } = -1;
    /// <summary>True when the node's mesh is bound to a skin (drawn by a SkinnedMeshRenderer, not a MeshFilter).</summary>
    public bool SkinnedMesh { get; set; }
    public Vector3 LocalPosition { get; set; }
    public Quaternion LocalRotation { get; set; } = Quaternion.Identity;
    public Vector3 LocalScale { get; set; } = Vector3.One;
}

public sealed class Vector3Key { public float Time { get; set; } public Vector3 Value { get; set; } }
public sealed class QuaternionKey { public float Time { get; set; } public Quaternion Value { get; set; } }

/// <summary>
/// Unity-style animation curve track: an object path relative to the model root (e.g. "root/_rootJoint/b_Hip_01") plus
/// the animated property name ("localPosition" | "localRotation" | "localScale"). Paths match scene object paths under
/// the Animator's GameObject, so clips animate bone and non-bone transforms alike.
/// </summary>
public static class AnimProperties
{
    public const string LocalPosition = "localPosition";
    public const string LocalRotation = "localRotation";
    public const string LocalScale = "localScale";
}

public sealed class AnimPropertyTrackData
{
    public string Path { get; set; } = "";
    public string Property { get; set; } = "";
    /// <summary>Editor enable toggle (the property checkbox in the Animation window). Disabled tracks are skipped when sampling.</summary>
    public bool Enabled { get; set; } = true;
    public List<Vector3Key> VectorKeys { get; set; } = new();
    public List<QuaternionKey> RotationKeys { get; set; } = new();
    public int KeyCount => VectorKeys.Count + RotationKeys.Count;
}

public sealed class AnimationClipData
{
    public string Name { get; set; } = "Animation";
    public float Duration { get; set; } = 1f;
    public bool Loop { get; set; } = true;
    public float FrameRate { get; set; } = 30f;
    public List<AnimPropertyTrackData> Tracks { get; set; } = new();
}

/// <summary>
/// Standalone animation clip asset (.anim). Importing a model with animations extracts every clip into its own .anim
/// file next to the model (one project asset with its own GUID, so controllers bind clips directly instead of reaching
/// into the model file). SourceGuid / SourceClip record the model the clip was extracted from; a hand-authored clip
/// leaves SourceGuid empty and is never overwritten by model reimports.
/// </summary>
public sealed class AnimationClipAsset
{
    public int Version { get; set; } = 1;
    public string SourceGuid { get; set; } = "";
    public string SourceClip { get; set; } = "";
    public AnimationClipData Clip { get; set; } = new();
}

public sealed class ModelArtifact
{
    public string Name { get; set; } = "Model";
    public string SourceFormat { get; set; } = "glb";
    public float ImportScale { get; set; } = 1f;
    public List<MeshData> Meshes { get; set; } = new();
    public List<ModelMaterialData> Materials { get; set; } = new();
    public List<ModelTextureData> Textures { get; set; } = new();
    /// <summary>Full node hierarchy in model space (scene roots have Parent = -1); empty for OBJ imports.</summary>
    public List<ModelNodeData> Nodes { get; set; } = new();
    public SkeletonData Skeleton { get; set; }
    public List<AnimationClipData> Animations { get; set; } = new();

    public int TotalVertexCount => Meshes.Sum(m => m.VertexCount);
    public int TotalTriangleCount => Meshes.Sum(m => m.TriangleCount);
}
