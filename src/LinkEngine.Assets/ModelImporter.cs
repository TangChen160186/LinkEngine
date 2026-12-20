using System.Globalization;
using System.Numerics;
using LinkEngine.Core;

namespace LinkEngine.Assets;

/// <summary>Model import entry point for .glb/.gltf/.obj files.</summary>
public static class ModelImporter
{
    public const int CurrentVersion = 7;

    public static ModelArtifact Import(string path, ModelImportSettings settings, List<string> warnings = null)
    {
        warnings ??= new List<string>();
        settings ??= new ModelImportSettings();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string baseName = Path.GetFileNameWithoutExtension(path);
        ModelArtifact artifact;
        if (ext == ".obj")
        {
            artifact = ObjImporter.Load(path, settings, warnings);
            artifact.Name = baseName; artifact.SourceFormat = "obj";
            return artifact;
        }
        if (ext == ".glb" || ext == ".gltf")
        {
            artifact = GltfImporter.Load(path, settings, warnings);
            artifact.Name = baseName;
            // Uniformly scale static meshes was already done inside importer. For OBJ static meshes, done here.
            return artifact;
        }
        throw new NotSupportedException($"Unsupported model format '{ext}'.");
    }

    public static string GetThumbnailKey(ModelImportSettings settings) => $"{settings.ThumbnailYawPitch}|{settings.Scale}";
}

/// <summary>Small Wavefront OBJ importer (triangles/quads/ngons, positions, UVs, normals). Materials are ignored.</summary>
public static class ObjImporter
{
    public static ModelArtifact Load(string path, ModelImportSettings settings, List<string> warnings)
    {
        var positions = new List<Vector3>(); var normals = new List<Vector3>(); var uvs = new List<Vector2>();
        var mesh = new MeshData { Name = Path.GetFileNameWithoutExtension(path) };
        var indexMap = new Dictionary<(int, int, int), int>();
        int currentStart = 0;
        var groups = new List<(string name, int start, int count)>();
        string currentGroup = "default"; int groupStart = 0;
        float scale = settings.Scale;
        bool hasNormals = true; bool anyFace = false;
        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            switch (parts[0])
            {
                case "v" when parts.Length >= 4:
                    positions.Add(new Vector3(ParseF(parts[1]), ParseF(parts[2]), ParseF(parts[3])) * scale); break;
                case "vn" when parts.Length >= 4:
                    normals.Add(new Vector3(ParseF(parts[1]), ParseF(parts[2]), ParseF(parts[3]))); break;
                case "vt" when parts.Length >= 3:
                    uvs.Add(new Vector2(ParseF(parts[1]), ParseF(parts[2]))); break;
                case "g" or "o":
                    if (mesh.Indices.Count > groupStart) groups.Add((currentGroup, groupStart, mesh.Indices.Count - groupStart));
                    currentGroup = parts.Length > 1 ? parts[1] : "default"; groupStart = mesh.Indices.Count; break;
                case "f" when parts.Length >= 4:
                    var face = new List<int>();
                    for (int i = 1; i < parts.Length; i++)
                    {
                        var s = parts[i].Split('/');
                        int vi = ParseIndex(s[0], positions.Count); int ti = s.Length > 1 && s[1].Length > 0 ? ParseIndex(s[1], uvs.Count) : -1; int ni = s.Length > 2 && s[2].Length > 0 ? ParseIndex(s[2], normals.Count) : -1;
                        if (ni < 0) hasNormals = false; anyFace = true;
                        var key = (vi, ti, ni);
                        if (!indexMap.TryGetValue(key, out int outIndex))
                        {
                            outIndex = mesh.Positions.Count; indexMap[key] = outIndex;
                            var p = vi >= 0 && vi < positions.Count ? positions[vi] : Vector3.Zero;
                            mesh.Positions.Add(p); mesh.Normals.Add(ni >= 0 && ni < normals.Count ? normals[ni] : Vector3.UnitY);
                            mesh.TexCoords.Add(ti >= 0 && ti < uvs.Count ? uvs[ti] : Vector2.Zero);
                            mesh.Colors.Add(Vector4.One); mesh.Tangents.Add(new Vector4(1, 0, 0, 1));
                            mesh.BoneIndices.AddRange(new[] { 0, 0, 0, 0 }); mesh.BoneWeights.Add(new Vector4(1, 0, 0, 0));
                        }
                        face.Add(outIndex);
                    }
                    for (int k = 1; k + 1 < face.Count; k++) { mesh.Indices.Add(face[0]); mesh.Indices.Add(face[k]); mesh.Indices.Add(face[k + 1]); }
                    break;
            }
        }
        if (mesh.Indices.Count > groupStart) groups.Add((currentGroup, groupStart, mesh.Indices.Count - groupStart));
        foreach (var g in groups) mesh.SubMeshes.Add(new SubMeshData { Name = g.name, IndexStart = g.start, IndexCount = g.count, MaterialIndex = 0, VertexCount = mesh.Positions.Count });
        if (anyFace && (!hasNormals || settings.GenerateNormals)) mesh.GenerateNormals();
        mesh.GenerateTangents(); mesh.RecalculateBounds();
        var artifact = new ModelArtifact { Name = mesh.Name, SourceFormat = "obj", ImportScale = scale, Meshes = { mesh }, Materials = { new ModelMaterialData { Name = "OBJ Material" } } };
        return artifact;
    }

    private static float ParseF(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;
    private static int ParseIndex(string s, int count)
    {
        if (!int.TryParse(s, out int v)) return -1;
        return v < 0 ? count + v : v - 1;
    }
}
