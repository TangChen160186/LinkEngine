using System.Numerics;
using System.Text;
using System.Text.Json;
using LinkEngine.Core;

namespace LinkEngine.Assets;

/// <summary>Self-contained glTF 2.0 / GLB importer (embedded and external buffers, textures, skins, animations).</summary>
public sealed class GltfImporter
{
    private readonly ModelImportSettings _settings;
    private readonly List<string> _warnings;
    private JsonElement _doc;
    private byte[][] _buffers;
    private string _baseDir;
    private readonly Matrix4x4[] _nodeGlobal;
    private readonly int[] _nodeParent;
    private readonly int[] _nodeMesh, _nodeSkin;
    private readonly string[] _nodeName;
    private readonly Matrix4x4[] _nodeLocal;
    private readonly int _nodeCount;
    /// <summary>Object path of each glTF node relative to the model root ("root/_rootJoint/b_Hip_01"); null when unreachable.</summary>
    private string[] _nodePath;

    private GltfImporter(JsonElement doc, byte[][] buffers, string baseDir, ModelImportSettings settings, List<string> warnings)
    {
        _doc = doc; _buffers = buffers; _baseDir = baseDir; _settings = settings; _warnings = warnings;
        var nodes = GetArray("nodes");
        _nodeCount = nodes.ValueKind == JsonValueKind.Array ? nodes.GetArrayLength() : 0;
        _nodeMesh = new int[_nodeCount]; _nodeSkin = new int[_nodeCount]; _nodeName = new string[_nodeCount]; _nodeLocal = new Matrix4x4[_nodeCount]; _nodeGlobal = new Matrix4x4[_nodeCount]; _nodeParent = new int[_nodeCount];
        for (int i = 0; i < _nodeCount; i++) { _nodeMesh[i] = -1; _nodeSkin[i] = -1; _nodeName[i] = "node"; _nodeLocal[i] = Matrix4x4.Identity; _nodeParent[i] = -1; }
    }

    public static ModelArtifact Load(string path, ModelImportSettings settings, List<string> warnings = null)
    {
        warnings ??= new List<string>();
        var bytes = File.ReadAllBytes(path);
        var baseDir = Path.GetDirectoryName(path) ?? ".";
        if (bytes.Length >= 12 && bytes[0] == 'g' && bytes[1] == 'l' && bytes[2] == 'T' && bytes[3] == 'F')
            return LoadGlb(bytes, baseDir, settings, warnings);
        // .gltf JSON
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var buffers = LoadBuffers(doc.RootElement, baseDir, null);
        var imp = new GltfImporter(doc.RootElement.Clone(), buffers, baseDir, settings, warnings);
        return imp.Import();
    }

    private static ModelArtifact LoadGlb(byte[] bytes, string baseDir, ModelImportSettings settings, List<string> warnings)
    {
        int offset = 12; JsonElement? json = null; byte[] bin = null;
        while (offset + 8 <= bytes.Length)
        {
            int len = BitConverter.ToInt32(bytes, offset); int type = BitConverter.ToInt32(bytes, offset + 4); offset += 8;
            if (offset + len > bytes.Length) break;
            if (type == 0x4E4F534A) json = JsonDocument.Parse(bytes.AsMemory(offset, len), new JsonDocumentOptions { AllowTrailingCommas = true }).RootElement.Clone();
            else if (type == 0x004E4942) bin = bytes.AsSpan(offset, len).ToArray();
            offset += len;
        }
        if (json == null) throw new InvalidDataException("GLB file has no JSON chunk.");
        var buffers = LoadBuffers(json.Value, baseDir, bin);
        var imp = new GltfImporter(json.Value, buffers, baseDir, settings, warnings);
        return imp.Import();
    }

    private static byte[][] LoadBuffers(JsonElement doc, string baseDir, byte[] glbBin)
    {
        var arr = doc.TryGetProperty("buffers", out var b) ? b : default;
        if (arr.ValueKind != JsonValueKind.Array) return Array.Empty<byte[]>();
        var list = new List<byte[]>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.TryGetProperty("uri", out var uriEl))
            {
                var uri = uriEl.GetString() ?? "";
                if (uri.StartsWith("data:")) { int comma = uri.IndexOf(','); list.Add(Convert.FromBase64String(uri[(comma + 1)..])); }
                else list.Add(File.ReadAllBytes(Path.Combine(baseDir, Uri.UnescapeDataString(uri))));
            }
            else if (glbBin != null) list.Add(glbBin);
            else list.Add(Array.Empty<byte>());
        }
        return list.ToArray();
    }

    private JsonElement GetArray(string name) => _doc.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v : default;
    private static string GetString(JsonElement e, string name, string def = null) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : def;
    private static int GetInt(JsonElement e, string name, int def = -1) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : def;
    private static float GetFloat(JsonElement e, string name, float def = 0f) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : def;

    private ModelArtifact Import()
    {
        var artifact = new ModelArtifact { Name = Path.GetFileNameWithoutExtension(_baseDir), SourceFormat = "gltf/glb", ImportScale = _settings.Scale };
        ParseMaterials(artifact);
        ParseNodes();

        // ---- Skeleton (first skin)
        SkeletonData skeleton = null; Dictionary<int, int> nodeToBone = new();
        var skins = GetArray("skins");
        if (skins.ValueKind == JsonValueKind.Array && skins.GetArrayLength() > 0) skeleton = ParseSkeleton(skins[0], nodeToBone);

        // ---- Mesh nodes
        var sceneArr = GetArray("scenes");
        var rootNodes = new List<int>();
        if (sceneArr.ValueKind == JsonValueKind.Array && sceneArr.GetArrayLength() > 0)
        {
            var scene = sceneArr[0];
            if (scene.TryGetProperty("nodes", out var sn) && sn.ValueKind == JsonValueKind.Array) foreach (var n in sn.EnumerateArray()) rootNodes.Add(n.GetInt32());
        }
        if (rootNodes.Count == 0) for (int i = 0; i < _nodeCount; i++) if (_nodeParent[i] < 0) rootNodes.Add(i);
        var visited = new HashSet<int>();
        var meshUsageCount = new Dictionary<int, int>();
        void Collect(int n) { if (!visited.Add(n)) return; if (_nodeMesh[n] >= 0) meshUsageCount[_nodeMesh[n]] = meshUsageCount.GetValueOrDefault(_nodeMesh[n]) + 1; foreach (var c in Children(n)) Collect(c); }
        foreach (var r in rootNodes) Collect(r);
        foreach (var kv in meshUsageCount) { } // just counted
        var meshNameCounter = new Dictionary<int, int>();
        var nodeArtifactMesh = new int[_nodeCount]; Array.Fill(nodeArtifactMesh, -1);

        void Visit(int n)
        {
            if (_nodeMesh[n] >= 0)
            {
                var meshEl = GetArray("meshes")[_nodeMesh[n]];
                string mname = GetString(meshEl, "name", "Mesh");
                int usage = meshNameCounter.GetValueOrDefault(_nodeMesh[n]); meshNameCounter[_nodeMesh[n]] = usage + 1;
                if (meshUsageCount.GetValueOrDefault(_nodeMesh[n]) > 1) mname = $"{mname}_{usage}";
                var mesh = ParseMesh(meshEl, _nodeMesh[n], _nodeSkin[n], mname, skeleton);
                if (mesh != null) { artifact.Meshes.Add(mesh); nodeArtifactMesh[n] = artifact.Meshes.Count - 1; }
            }
            foreach (var c in Children(n)) Visit(c);
        }
        foreach (var r in rootNodes) Visit(r);

        // ---- Full node hierarchy (bones, mesh nodes and helper nodes) with root-relative object paths
        _nodePath = new string[_nodeCount];
        float importScale = _settings.Scale;
        int BuildNode(int n, int parentIndex, string parentPath)
        {
            MathUtil.Decompose(_nodeLocal[n], out var lp, out var lr, out var ls);
            string path = string.IsNullOrEmpty(parentPath) ? _nodeName[n] : parentPath + "/" + _nodeName[n];
            _nodePath[n] = path;
            int meshIndex = nodeArtifactMesh[n];
            // Import scale convention (matches the mesh importer and SkeletonData): local TRS stay in source units and
            // every scene-root node carries the uniform import scale, so bone worlds become S * g_bind exactly like the
            // skeleton rest pose and the glTF inverse bind matrices (unscaled) cancel against them.
            var node = new ModelNodeData
            {
                Name = _nodeName[n], Parent = parentIndex,
                BoneIndex = nodeToBone.TryGetValue(n, out int bone) ? bone : -1,
                MeshIndex = meshIndex, SkinnedMesh = meshIndex >= 0 && artifact.Meshes[meshIndex].Skinned,
                LocalPosition = lp, LocalRotation = lr, LocalScale = parentIndex < 0 ? ls * importScale : ls
            };
            int index = artifact.Nodes.Count; artifact.Nodes.Add(node);
            foreach (var c in Children(n)) BuildNode(c, index, path);
            return index;
        }
        foreach (var r in rootNodes) BuildNode(r, -1, null);

        // Make sure there is at least a default material.
        if (artifact.Materials.Count == 0) artifact.Materials.Add(new ModelMaterialData());
        artifact.Skeleton = skeleton;

        // ---- Animations (every node's TRS channels, not just joints)
        if (_settings.ImportAnimations && _nodeCount > 0)
        {
            var clips = ParseAnimations();
            var used = new HashSet<string>();
            foreach (var c in clips)
            {
                string baseName = string.IsNullOrWhiteSpace(c.Name) ? "Animation" : c.Name;
                string name = baseName; int k = 1;
                while (!used.Add(name)) name = $"{baseName}_{k++}";
                c.Name = name; artifact.Animations.Add(c);
            }
        }
        if (artifact.Animations.Count == 0 && meshNameCounter.Count > 0) { /* static model */ }
        return artifact;
    }

    private IEnumerable<int> Children(int n)
    {
        var nodes = GetArray("nodes");
        if (n < 0 || n >= nodes.GetArrayLength()) yield break;
        if (nodes[n].TryGetProperty("children", out var ch) && ch.ValueKind == JsonValueKind.Array)
            foreach (var c in ch.EnumerateArray()) yield return c.GetInt32();
    }

    private void ParseNodes()
    {
        var nodes = GetArray("nodes");
        for (int i = 0; i < _nodeCount; i++)
        {
            var n = nodes[i];
            _nodeName[i] = GetString(n, "name", $"node_{i}");
            _nodeMesh[i] = GetInt(n, "mesh", -1); _nodeSkin[i] = GetInt(n, "skin", -1);
            if (n.TryGetProperty("children", out var ch) && ch.ValueKind == JsonValueKind.Array)
                foreach (var c in ch.EnumerateArray()) { int ci = c.GetInt32(); if (ci >= 0 && ci < _nodeCount) _nodeParent[ci] = i; }
            _nodeLocal[i] = ReadNodeLocal(n);
        }
        var state = new int[_nodeCount];
        Matrix4x4 Global(int i)
        {
            if (state[i] == 2) return _nodeGlobal[i];
            if (state[i] == 1) return _nodeLocal[i]; // cycle guard
            state[i] = 1;
            var g = _nodeParent[i] >= 0 ? _nodeLocal[i] * Global(_nodeParent[i]) : _nodeLocal[i];
            _nodeGlobal[i] = g; state[i] = 2; return g;
        }
        for (int i = 0; i < _nodeCount; i++) Global(i);
    }

    private static Matrix4x4 ReadNodeLocal(JsonElement n)
    {
        if (n.TryGetProperty("matrix", out var m) && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() == 16)
        {
            var a = new float[16]; int k = 0; foreach (var x in m.EnumerateArray()) a[k++] = x.GetSingle();
            // glTF matrices are column-major; transpose into System.Numerics row-vector layout.
            return new Matrix4x4(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]);
        }
        var t = new Vector3(0, 0, 0); var r = Quaternion.Identity; var s = Vector3.One;
        if (n.TryGetProperty("translation", out var te)) t = new Vector3(te[0].GetSingle(), te[1].GetSingle(), te[2].GetSingle());
        if (n.TryGetProperty("rotation", out var re)) r = Quaternion.Normalize(new Quaternion(re[0].GetSingle(), re[1].GetSingle(), re[2].GetSingle(), re[3].GetSingle()));
        if (n.TryGetProperty("scale", out var se)) s = new Vector3(se[0].GetSingle(), se[1].GetSingle(), se[2].GetSingle());
        return MathUtil.Compose(t, r, s);
    }

    private SkeletonData ParseSkeleton(JsonElement skin, Dictionary<int, int> nodeToBone)
    {
        var jointsEl = skin.GetProperty("joints");
        var joints = new List<int>(); foreach (var j in jointsEl.EnumerateArray()) joints.Add(j.GetInt32());
        int jointCount = joints.Count;
        for (int i = 0; i < jointCount; i++) nodeToBone[joints[i]] = i;
        float scale = _settings.Scale;
        var scaleM = Matrix4x4.CreateScale(scale);
        var invScaleM = Matrix4x4.CreateScale(scale == 0 ? 1f : 1f / scale);
        var sk = new SkeletonData { Bones = new List<BoneData>(jointCount) };
        // inverse bind accessor
        float[] ibm = null; int ibmAccessor = GetInt(skin, "inverseBindMatrices", -1);
        if (ibmAccessor >= 0) ibm = ReadAccessorFloats(ibmAccessor);
        var boneByNode = new Dictionary<int, int>();
        for (int b = 0; b < jointCount; b++) boneByNode[joints[b]] = b;
        for (int b = 0; b < jointCount; b++)
        {
            int node = joints[b];
            int parentBone = -1; int p = _nodeParent[node];
            while (p >= 0) { if (boneByNode.TryGetValue(p, out var pb)) { parentBone = pb; break; } p = _nodeParent[p]; }
            var gScaled = _nodeGlobal[node] * scaleM;
            Matrix4x4 local;
            if (parentBone >= 0)
            {
                var parentGlobal = _nodeGlobal[joints[parentBone]] * scaleM;
                local = Matrix4x4.Invert(parentGlobal, out var invP) ? gScaled * invP : gScaled;
            }
            else local = gScaled;
            MathUtil.Decompose(local, out var rp, out var rr, out var rs);
            Matrix4x4 invBind;
            if (ibm != null && b * 16 + 15 < ibm.Length)
            {
                int o = b * 16;
                // column-major -> row-vector transpose
                invBind = new Matrix4x4(ibm[o], ibm[o + 1], ibm[o + 2], ibm[o + 3], ibm[o + 4], ibm[o + 5], ibm[o + 6], ibm[o + 7], ibm[o + 8], ibm[o + 9], ibm[o + 10], ibm[o + 11], ibm[o + 12], ibm[o + 13], ibm[o + 14], ibm[o + 15]);
            }
            else
            {
                // No explicit bind matrices: inverse of the unscaled joint global transform.
                var gUnscaled = gScaled * Matrix4x4.CreateScale(scale != 0 ? 1f / scale : 1f);
                invBind = Matrix4x4.Invert(gUnscaled, out var invLocal) ? invLocal : Matrix4x4.Identity;
            }
            sk.Bones.Add(new BoneData
            {
                Name = _nodeName[node], Parent = parentBone, RestPosition = rp, RestRotation = rr, RestScale = rs, InverseBindRow = invBind
            });
        }
        sk.RootBone = 0; for (int b = 0; b < jointCount; b++) if (sk.Bones[b].Parent < 0) { sk.RootBone = b; break; }
        sk.SkinPostScale = scale != 0 ? 1f / scale : 1f;
        return sk;
    }

    private MeshData ParseMesh(JsonElement meshEl, int meshIndex, int skinIndex, string name, SkeletonData skeleton)
    {
        if (!meshEl.TryGetProperty("primitives", out var prims) || prims.ValueKind != JsonValueKind.Array) return null;
        bool skinned = skinIndex >= 0 && skeleton != null && skeleton.IsValid;
        var mesh = new MeshData { Name = name, Skinned = skinned };
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var tan = new List<Vector4>(); var uv = new List<Vector2>(); var col = new List<Vector4>();
        var bIdx = new List<int>(); var bW = new List<Vector4>(); var idx = new List<int>();
        bool anyNormals = true, anyTangents = true;
        float scale = _settings.Scale;
        var scaleM = Matrix4x4.CreateScale(scale);
        var global = _nodeGlobal[meshIndex] * scaleM;

        foreach (var p in prims.EnumerateArray())
        {
            if (p.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) { _warnings.Add($"Skipping non-triangle primitive in mesh '{name}' (mode {mode.GetInt32()})."); continue; }
            var attrs = p.GetProperty("attributes");
            int baseVertex = pos.Count;
            float[] positions = ReadAccessorFloats(GetInt(attrs, "POSITION", -1));
            int vcount = positions.Length / 3;
            for (int i = 0; i < vcount; i++)
            {
                var v = new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
                pos.Add(skinned ? v * scale : Vector3.Transform(v, global));
            }
            if (attrs.TryGetProperty("NORMAL", out var na))
            {
                var n = ReadAccessorFloats(na.GetInt32());
                for (int i = 0; i < vcount; i++)
                {
                    var nv = new Vector3(n[i * 3], n[i * 3 + 1], n[i * 3 + 2]);
                    if (skinned) { } else nv = Vector3.TransformNormal(nv, global);
                    nrm.Add(nv.LengthSquared() > 1e-10f ? Vector3.Normalize(nv) : Vector3.UnitY);
                }
            }
            else { anyNormals = false; for (int i = 0; i < vcount; i++) nrm.Add(Vector3.UnitY); }

            if (attrs.TryGetProperty("TANGENT", out var ta))
            {
                var t = ReadAccessorFloats(ta.GetInt32());
                for (int i = 0; i < vcount; i++)
                {
                    var tv = new Vector4(t[i * 4], t[i * 4 + 1], t[i * 4 + 2], t[i * 4 + 3]);
                    if (!skinned) tv = new Vector4(Vector3.TransformNormal(new Vector3(tv.X, tv.Y, tv.Z), global), tv.W);
                    tan.Add(tv);
                }
            }
            else { anyTangents = false; for (int i = 0; i < vcount; i++) tan.Add(new Vector4(1, 0, 0, 1)); }

            if (attrs.TryGetProperty("TEXCOORD_0", out var ua))
            {
                var u = ReadAccessorFloats(ua.GetInt32());
                for (int i = 0; i < vcount; i++) uv.Add(new Vector2(u[i * 2], u[i * 2 + 1]));
            }
            else for (int i = 0; i < vcount; i++) uv.Add(Vector2.Zero);

            if (attrs.TryGetProperty("COLOR_0", out var ca))
            {
                var acc = GetAccessorInfo(ca.GetInt32()); var c = ReadAccessorFloats(ca.GetInt32());
                for (int i = 0; i < vcount; i++)
                {
                    if (acc.Components >= 4) col.Add(new Vector4(c[i * acc.Components], c[i * acc.Components + 1], c[i * acc.Components + 2], c[i * acc.Components + 3]));
                    else col.Add(new Vector4(c[i * acc.Components], c[i * acc.Components + 1], c[i * acc.Components + 2], 1f));
                }
            }
            else for (int i = 0; i < vcount; i++) col.Add(Vector4.One);

            if (attrs.TryGetProperty("JOINTS_0", out var ja) && attrs.TryGetProperty("WEIGHTS_0", out var wa))
            {
                var j = ReadAccessorFloats(ja.GetInt32()); var w = ReadAccessorFloats(wa.GetInt32());
                int jc = GetAccessorInfo(ja.GetInt32()).Components, wc = GetAccessorInfo(wa.GetInt32()).Components;
                for (int i = 0; i < vcount; i++)
                {
                    int j0 = (int)MathF.Round(j[i * jc]), j1 = jc > 1 ? (int)MathF.Round(j[i * jc + 1]) : 0, j2 = jc > 2 ? (int)MathF.Round(j[i * jc + 2]) : 0, j3 = jc > 3 ? (int)MathF.Round(j[i * jc + 3]) : 0;
                    float w0 = w[i * wc], w1 = wc > 1 ? w[i * wc + 1] : 0, w2 = wc > 2 ? w[i * wc + 2] : 0, w3 = wc > 3 ? w[i * wc + 3] : 0;
                    float sum = w0 + w1 + w2 + w3; if (sum < 1e-6f) { w0 = 1; w1 = w2 = w3 = 0; sum = 1; }
                    int maxBones = skeleton?.Bones.Count ?? 0;
                    if (maxBones > 0) { j0 = Math.Clamp(j0, 0, maxBones - 1); j1 = Math.Clamp(j1, 0, maxBones - 1); j2 = Math.Clamp(j2, 0, maxBones - 1); j3 = Math.Clamp(j3, 0, maxBones - 1); }
                    bIdx.Add(j0); bIdx.Add(j1); bIdx.Add(j2); bIdx.Add(j3);
                    bW.Add(new Vector4(w0 / sum, w1 / sum, w2 / sum, w3 / sum));
                }
            }
            else
            {
                for (int i = 0; i < vcount; i++) { bIdx.Add(0); bIdx.Add(0); bIdx.Add(0); bIdx.Add(0); bW.Add(new Vector4(1, 0, 0, 0)); }
            }

            int indexStart = idx.Count;
            if (p.TryGetProperty("indices", out var ie))
            {
                var iv = ReadAccessorFloats(ie.GetInt32());
                foreach (var f in iv) idx.Add((int)MathF.Round(f) + baseVertex);
            }
            else for (int i = 0; i < vcount; i++) idx.Add(baseVertex + i);
            int matIndex = GetInt(p, "material", 0); if (matIndex < 0) matIndex = 0;
            mesh.SubMeshes.Add(new SubMeshData { Name = $"{name}_{mesh.SubMeshes.Count}", IndexStart = indexStart, IndexCount = idx.Count - indexStart, MaterialIndex = matIndex, VertexCount = vcount });
        }
        mesh.Positions = pos; mesh.Normals = nrm; mesh.Tangents = tan; mesh.TexCoords = uv; mesh.Colors = col; mesh.BoneIndices = bIdx; mesh.BoneWeights = bW; mesh.Indices = idx;
        if (!anyNormals || _settings.GenerateNormals) mesh.GenerateNormals();
        if (!anyTangents || _settings.GenerateTangents) mesh.GenerateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    private List<AnimationClipData> ParseAnimations()
    {
        var clips = new List<AnimationClipData>();
        var anims = GetArray("animations");
        if (anims.ValueKind != JsonValueKind.Array) return clips;
        float scale = _settings.Scale;
        foreach (var a in anims.EnumerateArray())
        {
            var clip = new AnimationClipData { Name = GetString(a, "name", "Animation"), Loop = _settings.LoopAnimations };
            var tracks = new Dictionary<string, AnimPropertyTrackData>(StringComparer.Ordinal);
            var samplers = a.GetProperty("samplers"); float maxTime = 0f;
            foreach (var ch in a.GetProperty("channels").EnumerateArray())
            {
                var target = ch.GetProperty("target");
                int node = GetInt(target, "node", -1); string path = GetString(target, "path", "");
                if (node < 0 || node >= _nodeCount) continue;
                string objectPath = _nodePath != null ? _nodePath[node] : null;
                if (string.IsNullOrEmpty(objectPath)) continue;
                string property = path switch { "translation" => AnimProperties.LocalPosition, "rotation" => AnimProperties.LocalRotation, "scale" => AnimProperties.LocalScale, _ => null };
                if (property == null) continue;
                var sampler = samplers[GetInt(ch, "sampler", 0)];
                var times = ReadAccessorFloats(GetInt(sampler, "input", -1));
                var outAcc = GetAccessorInfo(GetInt(sampler, "output", -1));
                var values = ReadAccessorFloats(GetInt(sampler, "output", -1));
                string interp = GetString(sampler, "interpolation", "LINEAR");
                int comps = outAcc.Components;
                int stride = interp == "CUBICSPLINE" ? 3 : 1;
                string key = objectPath + "|" + property;
                if (!tracks.TryGetValue(key, out var tr)) { tr = new AnimPropertyTrackData { Path = objectPath, Property = property }; tracks[key] = tr; }
                for (int k = 0; k < times.Length; k++)
                {
                    float t = times[k]; maxTime = MathF.Max(maxTime, t);
                    int vi = (k * stride + (interp == "CUBICSPLINE" ? 1 : 0)) * comps;
                    if (vi + 2 >= values.Length) break;
                    if (property == AnimProperties.LocalPosition)
                        tr.VectorKeys.Add(new Vector3Key { Time = t, Value = new Vector3(values[vi], values[vi + 1], values[vi + 2]) }); // source units, like the node rest translations
                    else if (property == AnimProperties.LocalScale)
                        tr.VectorKeys.Add(new Vector3Key { Time = t, Value = new Vector3(values[vi], values[vi + 1], values[vi + 2]) });
                    else if (comps >= 4)
                    {
                        var q = new Quaternion(values[vi], values[vi + 1], values[vi + 2], values[vi + 3]);
                        if (q.LengthSquared() < 1e-10f) q = Quaternion.Identity;
                        tr.RotationKeys.Add(new QuaternionKey { Time = t, Value = Quaternion.Normalize(q) });
                    }
                }
            }
            clip.Tracks = tracks.Values.OrderBy(t => t.Path, StringComparer.Ordinal).ThenBy(t => t.Property, StringComparer.Ordinal).ToList();
            clip.Duration = MathF.Max(maxTime, 0.01f);
            clip.FrameRate = 30f;
            if (clip.Tracks.Count > 0) clips.Add(clip);
        }
        return clips;
    }

    private void ParseMaterials(ModelArtifact artifact)
    {
        var mats = GetArray("materials");
        var texInfo = ParseTextures(artifact);
        if (mats.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in mats.EnumerateArray())
            {
                var md = new ModelMaterialData { Name = GetString(m, "name", "Material") };
                if (m.TryGetProperty("pbrMetallicRoughness", out var pbr) && pbr.ValueKind == JsonValueKind.Object)
                {
                    if (pbr.TryGetProperty("baseColorFactor", out var bcf) && bcf.GetArrayLength() >= 4)
                        md.BaseColorFactor = new Color4(bcf[0].GetSingle(), bcf[1].GetSingle(), bcf[2].GetSingle(), bcf[3].GetSingle());
                    if (pbr.TryGetProperty("baseColorTexture", out var bct)) md.BaseColorTexture = MapTexture(GetInt(bct, "index", -1), texInfo);
                    md.Metallic = GetFloat(pbr, "metallicFactor", 1f); md.Roughness = GetFloat(pbr, "roughnessFactor", 1f);
                    if (pbr.TryGetProperty("metallicRoughnessTexture", out var mrt)) md.MetallicRoughnessTexture = MapTexture(GetInt(mrt, "index", -1), texInfo);
                }
                if (m.TryGetProperty("normalTexture", out var nt)) { md.NormalTexture = MapTexture(GetInt(nt, "index", -1), texInfo); md.NormalScale = GetFloat(nt, "scale", 1f); }
                if (m.TryGetProperty("occlusionTexture", out var ot)) { md.OcclusionTexture = MapTexture(GetInt(ot, "index", -1), texInfo); md.OcclusionStrength = GetFloat(ot, "strength", 1f); }
                if (m.TryGetProperty("emissiveTexture", out var et)) md.EmissiveTexture = MapTexture(GetInt(et, "index", -1), texInfo);
                if (m.TryGetProperty("emissiveFactor", out var ef) && ef.GetArrayLength() >= 3) md.EmissiveFactor = new Vector3(ef[0].GetSingle(), ef[1].GetSingle(), ef[2].GetSingle());
                md.AlphaMode = GetString(m, "alphaMode", "OPAQUE"); md.AlphaCutoff = GetFloat(m, "alphaCutoff", 0.5f); md.DoubleSided = m.TryGetProperty("doubleSided", out var ds) && ds.ValueKind == JsonValueKind.True;
                artifact.Materials.Add(md);
            }
        }
        if (artifact.Materials.Count == 0) artifact.Materials.Add(new ModelMaterialData());
    }

    private Dictionary<int, int> ParseTextures(ModelArtifact artifact)
    {
        var map = new Dictionary<int, int>();
        var textures = GetArray("textures"); var images = GetArray("images");
        if (textures.ValueKind != JsonValueKind.Array) return map;
        int ti = 0;
        foreach (var t in textures.EnumerateArray())
        {
            int src = GetInt(t, "source", -1);
            if (src < 0 || images.ValueKind != JsonValueKind.Array || src >= images.GetArrayLength()) { ti++; continue; }
            try
            {
                var img = images[src]; string name = GetString(img, "name", $"texture_{ti}"); string mime = GetString(img, "mimeType", "image/png");
                byte[] data;
                if (img.TryGetProperty("bufferView", out var bv))
                {
                    var view = GetArray("bufferViews")[bv.GetInt32()];
                    int buf = GetInt(view, "buffer", 0); int off = GetInt(view, "byteOffset", 0); int len = GetInt(view, "byteLength", 0);
                    data = _buffers[buf].AsSpan(off, len).ToArray();
                }
                else if (img.TryGetProperty("uri", out var uriEl))
                {
                    var uri = uriEl.GetString() ?? "";
                    data = uri.StartsWith("data:") ? Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..]) : File.ReadAllBytes(Path.Combine(_baseDir, Uri.UnescapeDataString(uri)));
                }
                else { ti++; continue; }
                var decoded = ImageUtil.Decode(data);
                artifact.Textures.Add(new ModelTextureData { Name = name, MimeType = mime, Data = data, Width = decoded.Width, Height = decoded.Height });
                map[ti] = artifact.Textures.Count - 1;
            }
            catch (Exception ex) { _warnings.Add($"Failed to decode texture #{ti}: {ex.Message}"); }
            ti++;
        }
        return map;
    }
    private static int MapTexture(int index, Dictionary<int, int> map) => index >= 0 && map.TryGetValue(index, out var v) ? v : -1;

    // ---------------- accessors ----------------
    private sealed class AccessorInfo { public int Count, Components, ComponentType; public bool Normalized; public string Type; }
    private AccessorInfo GetAccessorInfo(int index)
    {
        var acc = _doc.GetProperty("accessors")[index];
        string type = GetString(acc, "type", "SCALAR");
        int comps = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT2" => 4, "MAT3" => 9, "MAT4" => 16, _ => 1 };
        return new AccessorInfo { Count = GetInt(acc, "count", 0), Components = comps, ComponentType = GetInt(acc, "componentType", 5126), Normalized = acc.TryGetProperty("normalized", out var n) && n.ValueKind == JsonValueKind.True, Type = type };
    }

    private float[] ReadAccessorFloats(int index)
    {
        if (index < 0) return Array.Empty<float>();
        var acc = _doc.GetProperty("accessors")[index];
        var info = GetAccessorInfo(index);
        var result = new float[info.Count * info.Components];
        if (!acc.TryGetProperty("bufferView", out var bvEl)) return result;
        var view = _doc.GetProperty("bufferViews")[bvEl.GetInt32()];
        int bufIdx = GetInt(view, "buffer", 0); var buf = _buffers[bufIdx];
        int baseOffset = GetInt(view, "byteOffset", 0) + GetInt(acc, "byteOffset", 0);
        int elemBytes = info.ComponentType switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => 4 };
        int compSize = elemBytes;
        int stride = GetInt(view, "byteStride", 0); if (stride <= 0) stride = info.Components * compSize;
        for (int i = 0; i < info.Count; i++)
        {
            int o = baseOffset + i * stride;
            for (int c = 0; c < info.Components; c++)
            {
                int co = o + c * compSize;
                if (co + compSize > buf.Length) { result[i * info.Components + c] = 0; continue; }
                float val = info.ComponentType switch
                {
                    5120 => (sbyte)buf[co],
                    5121 => buf[co],
                    5122 => BitConverter.ToInt16(buf, co),
                    5123 => BitConverter.ToUInt16(buf, co),
                    5125 => BitConverter.ToUInt32(buf, co),
                    5126 => BitConverter.ToSingle(buf, co),
                    _ => 0
                };
                if (info.Normalized)
                {
                    val = info.ComponentType switch
                    {
                        5120 => MathF.Max(val / 127f, -1f),
                        5121 => val / 255f,
                        5122 => MathF.Max(val / 32767f, -1f),
                        5123 => val / 65535f,
                        _ => val
                    };
                }
                result[i * info.Components + c] = val;
            }
        }
        return result;
    }
}
