using System.Numerics;
using LinkEngine.Core;

namespace LinkEngine.Assets;

public enum BuiltinMesh { Cube, Sphere, Plane, Quad, Cylinder, Cone, Torus }

/// <summary>Procedural built-in primitive meshes (Unity-style Create > 3D Object).</summary>
public static class PrimitiveMeshFactory
{
    private static readonly Dictionary<BuiltinMesh, MeshData> s_cache = new();

    public static MeshData Get(BuiltinMesh type)
    {
        if (s_cache.TryGetValue(type, out var m)) return m;
        m = type switch
        {
            BuiltinMesh.Cube => BuildCube(),
            BuiltinMesh.Sphere => BuildSphere(0.5f, 32, 20, "Sphere"),
            BuiltinMesh.Plane => BuildPlane(10f, 10, "Plane"),
            BuiltinMesh.Quad => BuildQuad(),
            BuiltinMesh.Cylinder => BuildCylinder(0.5f, 1f, 32, "Cylinder"),
            BuiltinMesh.Cone => BuildCone(0.5f, 1f, 32, "Cone"),
            BuiltinMesh.Torus => BuildTorus(0.38f, 0.14f, 32, 16, "Torus"),
            _ => BuildCube()
        };
        s_cache[type] = m; return m;
    }

    public static string DisplayName(BuiltinMesh type) => type switch { BuiltinMesh.Cube => "Cube", BuiltinMesh.Sphere => "Sphere", BuiltinMesh.Plane => "Plane", BuiltinMesh.Quad => "Quad", BuiltinMesh.Cylinder => "Cylinder", BuiltinMesh.Cone => "Cone", BuiltinMesh.Torus => "Torus", _ => type.ToString() };

    private sealed class Builder
    {
        public MeshData Mesh = new() { Name = "Primitive" };
        public void Vertex(Vector3 p, Vector3 n, Vector2 uv)
        {
            Mesh.Positions.Add(p); Mesh.Normals.Add(n); Mesh.TexCoords.Add(uv); Mesh.Colors.Add(Vector4.One);
            Mesh.Tangents.Add(new Vector4(1, 0, 0, 1)); Mesh.BoneIndices.AddRange(new[] { 0, 0, 0, 0 }); Mesh.BoneWeights.Add(new Vector4(1, 0, 0, 0));
        }
        public void Quad(int a, int b, int c, int d) { Mesh.Indices.AddRange(new[] { a, b, c, a, c, d }); }
        public void Tri(int a, int b, int c) { Mesh.Indices.AddRange(new[] { a, b, c }); }
        public MeshData Finish()
        {
            Mesh.GenerateTangents();
            Mesh.SubMeshes.Add(new SubMeshData { Name = Mesh.Name, IndexStart = 0, IndexCount = Mesh.Indices.Count, MaterialIndex = 0, VertexCount = Mesh.VertexCount });
            Mesh.RecalculateBounds();
            return Mesh;
        }
    }

    private static void AddFace(Builder b, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal, Vector3 tangent)
    {
        int i = b.Mesh.VertexCount;
        // UVs derived from tangent (u) and bitangent = cross(normal, tangent) (v)
        var bit = Vector3.Cross(normal, tangent);
        foreach (var (p, u, v) in new[] { (p0, 0f, 0f), (p1, 1f, 0f), (p2, 1f, 1f), (p3, 0f, 1f) })
        {
            var rel = p - p0;
            float uu = Vector3.Dot(rel, tangent), vv = Vector3.Dot(rel, bit);
            b.Vertex(p, normal, new Vector2(uu, vv));
        }
        b.Quad(i, i + 1, i + 2, i + 3);
    }

    private static MeshData BuildCube()
    {
        var b = new Builder { Mesh = new MeshData { Name = "Cube" } };
        float h = 0.5f;
        AddFace(b, new(h, -h, h), new(h, -h, -h), new(h, h, -h), new(h, h, h), Vector3.UnitX, new Vector3(0, 0, -1));   // +X
        AddFace(b, new(-h, -h, -h), new(-h, -h, h), new(-h, h, h), new(-h, h, -h), -Vector3.UnitX, new Vector3(0, 0, 1)); // -X
        AddFace(b, new(-h, h, h), new(h, h, h), new(h, h, -h), new(-h, h, -h), Vector3.UnitY, new Vector3(1, 0, 0));     // +Y
        AddFace(b, new(-h, -h, -h), new(h, -h, -h), new(h, -h, h), new(-h, -h, h), -Vector3.UnitY, new Vector3(1, 0, 0));  // -Y
        AddFace(b, new(-h, -h, h), new(h, -h, h), new(h, h, h), new(-h, h, h), Vector3.UnitZ, new Vector3(1, 0, 0));      // +Z
        AddFace(b, new(h, -h, -h), new(-h, -h, -h), new(-h, h, -h), new(h, h, -h), -Vector3.UnitZ, new Vector3(-1, 0, 0)); // -Z
        return b.Finish();
    }

    private static MeshData BuildQuad()
    {
        var b = new Builder { Mesh = new MeshData { Name = "Quad" } };
        float h = 0.5f;
        AddFace(b, new(-h, -h, 0), new(h, -h, 0), new(h, h, 0), new(-h, h, 0), Vector3.UnitZ, Vector3.UnitX);
        return b.Finish();
    }

    private static MeshData BuildPlane(float size, int subdiv, string name)
    {
        var b = new Builder { Mesh = new MeshData { Name = name } };
        float half = size * 0.5f; int n = subdiv + 1;
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float px = -half + size * x / subdiv, pz = -half + size * z / subdiv;
                b.Vertex(new Vector3(px, 0, pz), Vector3.UnitY, new Vector2(x / (float)subdiv, 1f - z / (float)subdiv));
            }
        for (int z = 0; z < subdiv; z++)
            for (int x = 0; x < subdiv; x++)
            {
                int a = z * n + x, bb = z * n + x + 1, c = (z + 1) * n + x + 1, d = (z + 1) * n + x;
                b.Quad(a, d, c, bb);
            }
        return b.Finish();
    }

    private static MeshData BuildSphere(float radius, int segments, int rings, string name)
    {
        var b = new Builder { Mesh = new MeshData { Name = name } };
        for (int i = 0; i <= rings; i++)
        {
            float theta = MathF.PI * i / rings; float sinT = MathF.Sin(theta), cosT = MathF.Cos(theta);
            for (int j = 0; j <= segments; j++)
            {
                float phi = MathF.PI * 2f * j / segments;
                var n = new Vector3(sinT * MathF.Sin(phi), cosT, sinT * MathF.Cos(phi));
                b.Vertex(n * radius, n, new Vector2(j / (float)segments, 1f - i / (float)rings));
            }
        }
        int stride = segments + 1;
        for (int i = 0; i < rings; i++)
            for (int j = 0; j < segments; j++)
            {
                int a = i * stride + j, bb = (i + 1) * stride + j, c = (i + 1) * stride + j + 1, d = i * stride + j + 1;
                b.Quad(a, bb, c, d);
            }
        return b.Finish();
    }

    private static MeshData BuildCylinder(float radius, float height, int segments, string name)
    {
        var b = new Builder { Mesh = new MeshData { Name = name } };
        float y0 = -height * 0.5f, y1 = height * 0.5f;
        // side
        int sideStart = b.Mesh.VertexCount;
        for (int j = 0; j <= segments; j++)
        {
            float phi = MathF.PI * 2f * j / segments; float sx = MathF.Sin(phi), cz = MathF.Cos(phi);
            b.Vertex(new Vector3(radius * sx, y0, radius * cz), new Vector3(sx, 0, cz), new Vector2(j / (float)segments, 0));
            b.Vertex(new Vector3(radius * sx, y1, radius * cz), new Vector3(sx, 0, cz), new Vector2(j / (float)segments, 1));
        }
        for (int j = 0; j < segments; j++)
        {
            int a = sideStart + j * 2, d = a + 1, bb = a + 2, c = a + 3;
            b.Quad(a, bb, c, d);
        }
        // top cap (+Y)
        int topCenter = b.Mesh.VertexCount; b.Vertex(new Vector3(0, y1, 0), Vector3.UnitY, new Vector2(0.5f, 0.5f));
        int topRim = b.Mesh.VertexCount;
        for (int j = 0; j <= segments; j++) { float phi = MathF.PI * 2f * j / segments; float sx = MathF.Sin(phi), cz = MathF.Cos(phi); b.Vertex(new Vector3(radius * sx, y1, radius * cz), Vector3.UnitY, new Vector2(0.5f + sx * 0.5f, 0.5f + cz * 0.5f)); }
        for (int j = 0; j < segments; j++) b.Tri(topCenter, topRim + j, topRim + j + 1);
        // bottom cap (-Y)
        int botCenter = b.Mesh.VertexCount; b.Vertex(new Vector3(0, y0, 0), -Vector3.UnitY, new Vector2(0.5f, 0.5f));
        int botRim = b.Mesh.VertexCount;
        for (int j = 0; j <= segments; j++) { float phi = MathF.PI * 2f * j / segments; float sx = MathF.Sin(phi), cz = MathF.Cos(phi); b.Vertex(new Vector3(radius * sx, y0, radius * cz), -Vector3.UnitY, new Vector2(0.5f + sx * 0.5f, 0.5f - cz * 0.5f)); }
        for (int j = 0; j < segments; j++) b.Tri(botCenter, botRim + j + 1, botRim + j);
        return b.Finish();
    }

    private static MeshData BuildCone(float radius, float height, int segments, string name)
    {
        var b = new Builder { Mesh = new MeshData { Name = name } };
        float y0 = -height * 0.5f, y1 = height * 0.5f;
        float slope = radius / height; float ny = slope;
        int sideStart = b.Mesh.VertexCount;
        for (int j = 0; j <= segments; j++)
        {
            float phi = MathF.PI * 2f * j / segments; float sx = MathF.Sin(phi), cz = MathF.Cos(phi);
            var n = Vector3.Normalize(new Vector3(sx * height, radius, cz * height));
            b.Vertex(new Vector3(radius * sx, y0, radius * cz), n, new Vector2(j / (float)segments, 0));
            b.Vertex(new Vector3(0, y1, 0), n, new Vector2(j / (float)segments + 0.5f / segments, 1));
        }
        for (int j = 0; j < segments; j++)
        {
            int a = sideStart + j * 2, d = a + 1, bb = a + 2, c = a + 3;
            if (j == segments - 1) { /* keep degenerate apex quad for simple strip */ }
            b.Quad(a, bb, c, d);
        }
        int botCenter = b.Mesh.VertexCount; b.Vertex(new Vector3(0, y0, 0), -Vector3.UnitY, new Vector2(0.5f, 0.5f));
        int botRim = b.Mesh.VertexCount;
        for (int j = 0; j <= segments; j++) { float phi = MathF.PI * 2f * j / segments; float sx = MathF.Sin(phi), cz = MathF.Cos(phi); b.Vertex(new Vector3(radius * sx, y0, radius * cz), -Vector3.UnitY, new Vector2(0.5f + sx * 0.5f, 0.5f - cz * 0.5f)); }
        for (int j = 0; j < segments; j++) b.Tri(botCenter, botRim + j + 1, botRim + j);
        return b.Finish();
    }

    private static MeshData BuildTorus(float R, float r, int major, int minor, string name)
    {
        var b = new Builder { Mesh = new MeshData { Name = name } };
        int stride = minor + 1;
        for (int i = 0; i <= major; i++)
        {
            float u = MathF.PI * 2f * i / major; float cu = MathF.Cos(u), su = MathF.Sin(u);
            for (int j = 0; j <= minor; j++)
            {
                float v = MathF.PI * 2f * j / minor; float cv = MathF.Cos(v), sv = MathF.Sin(v);
                var center = new Vector3(R * cu, 0, R * su);
                var n = new Vector3(cv * cu, sv, cv * su);
                b.Vertex(center + n * r, n, new Vector2(i / (float)major, j / (float)minor));
            }
        }
        for (int i = 0; i < major; i++)
            for (int j = 0; j < minor; j++)
            {
                int a = i * stride + j, bb = (i + 1) * stride + j, c = (i + 1) * stride + j + 1, d = i * stride + j + 1;
                // choose winding so geometric normal agrees with vertex normal
                var p0 = b.Mesh.Positions[a]; var p1 = b.Mesh.Positions[bb]; var p2 = b.Mesh.Positions[c];
                var gn = Vector3.Cross(p1 - p0, p2 - p0);
                if (Vector3.Dot(gn, b.Mesh.Normals[a]) >= 0) b.Quad(a, bb, c, d); else b.Quad(a, d, c, bb);
            }
        return b.Finish();
    }
}
