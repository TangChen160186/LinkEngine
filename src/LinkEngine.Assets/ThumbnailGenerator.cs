using System.Numerics;
using LinkEngine.Core;

namespace LinkEngine.Assets;

/// <summary>Software thumbnail generation for all imported asset types. Thumbnails are 128x128 PNG files.</summary>
public static class ThumbnailGenerator
{
    public const int Size = 128;
    private const int SS = 2; // supersampling factor for generated scenes
    private readonly struct PointF { public readonly float X, Y; public PointF(float x, float y) { X = x; Y = y; } }

    // ------------------------------------------------------------------ Texture
    public static RawImage Texture(ImportedTexture tex)
    {
        var canvas = new ThumbnailCanvas(Size, Size);
        // checkerboard background
        for (int y = 0; y < Size; y += 16)
            for (int x = 0; x < Size; x += 16)
                canvas.FillRect(x, y, 16, 16, ((x / 16 + y / 16) & 1) == 0 ? ThumbnailCanvas.Hex("#252C36") : ThumbnailCanvas.Hex("#1D232C"));
        var top = BcCodec.Decode(tex.Data, tex.Meta.Width, tex.Meta.Height, ParseCompression(tex.Meta.Format));
        if (tex.Meta.Format == "BC5") BcCodec.ReconstructNormalBlue(top);
        // Decode respects the imported resolution; resizing to 128 reveals blur/blockiness from import settings.
        bool point = tex.Meta.Filter == TextureFilter.Point;
        float scale = MathF.Min(120f / top.Width, 120f / top.Height);
        int tw = Math.Max(1, (int)MathF.Round(top.Width * scale)), th = Math.Max(1, (int)MathF.Round(top.Height * scale));
        var fit = ImageUtil.Resize(top, tw, th, !point);
        int ox = (Size - tw) / 2, oy = (Size - th) / 2;
        canvas.Blit(fit, ox, oy, tw, th);
        canvas.StrokeRect(ox - 0.5f, oy - 0.5f, tw + 1, th + 1, new Color4(1, 1, 1, 0.18f), 1f);
        return canvas.Image;
    }

    public static TextureCompression ParseCompression(string format) => format switch { "BC1" => TextureCompression.BC1, "BC3" => TextureCompression.BC3, "BC5" => TextureCompression.BC5, _ => TextureCompression.None };

    // ------------------------------------------------------------------ Generic fallback
    public static RawImage Default(AssetType type)
    {
        var c = new ThumbnailCanvas(Size, Size);
        c.FillGradient(ThumbnailCanvas.Hex("#242B35"), ThumbnailCanvas.Hex("#161B22"));
        var (col, glyph) = type switch
        {
            AssetType.Texture => (ThumbnailCanvas.Hex("#4A90D9"), "tex"),
            AssetType.Model => (ThumbnailCanvas.Hex("#3BA55D"), "3d"),
            AssetType.Material => (ThumbnailCanvas.Hex("#D9823B"), "mat"),
            AssetType.ShaderGraph => (ThumbnailCanvas.Hex("#C06A9E"), "fx"),
            AssetType.AnimatorController => (ThumbnailCanvas.Hex("#3BA55D"), "sm"),
            AssetType.Scene => (ThumbnailCanvas.Hex("#4A90D9"), "scn"),
            AssetType.Prefab => (ThumbnailCanvas.Hex("#4A90D9"), "pf"),
            _ => (ThumbnailCanvas.Hex("#6C7A89"), "?")
        };
        c.FillRadialGlow(64, 64, 60, col, 0.25f);
        c.FillRect(30, 22, 68, 84, ThumbnailCanvas.Hex("#2B3440"), 9f);
        c.StrokeRect(30, 22, 68, 84, col, 2f, 9f);
        c.FillRect(30, 22, 68, 20, col.WithAlpha(0.35f), 9f);
        c.FillRect(42, 58, 44, 5, col.WithAlpha(0.7f), 2.5f);
        c.FillRect(42, 70, 30, 5, col.WithAlpha(0.45f), 2.5f);
        c.FillRect(42, 82, 36, 5, col.WithAlpha(0.45f), 2.5f);
        return c.Image;
    }

    // ------------------------------------------------------------------ Model (software rasterizer)
    public static RawImage Model(ModelArtifact model, ModelImportSettings settings)
    {
        if (model == null || model.Meshes.Count == 0) return Default(AssetType.Model);
        int S = Size * SS;
        var canvas = new ThumbnailCanvas(S, S);
        canvas.FillGradient(ThumbnailCanvas.Hex("#2A3340"), ThumbnailCanvas.Hex("#141920"));
        canvas.FillRadialGlow(S * 0.5f, S * 0.48f, S * 0.6f, ThumbnailCanvas.Hex("#6B8CA8"), 0.22f);
        var zbuf = new float[S * S]; Array.Fill(zbuf, float.PositiveInfinity);

        Bounds3 bounds = Bounds3.Empty; foreach (var m in model.Meshes) bounds.Encapsulate(m.Bounds);
        if (!bounds.IsValid) bounds = new Bounds3(new Vector3(-1), new Vector3(1));
        float radius = MathF.Max(bounds.Extents.Length(), 0.001f);
        Vector3 center = bounds.Center;
        float yaw = 35, pitch = 20;
        var yp = (settings?.ThumbnailYawPitch ?? "35,20").Split(',');
        if (yp.Length == 2) { float.TryParse(yp[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out yaw); float.TryParse(yp[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pitch); }
        float yawR = yaw * MathUtil.Deg2Rad, pitchR = pitch * MathUtil.Deg2Rad;
        Vector3 dir = new(MathF.Sin(yawR) * MathF.Cos(pitchR), MathF.Sin(pitchR), MathF.Cos(yawR) * MathF.Cos(pitchR));
        float fov = 32f * MathUtil.Deg2Rad;
        float dist = radius / MathF.Sin(fov * 0.5f) * 1.12f;
        Vector3 eye = center + dir * dist;
        var view = MathUtil.LookAt(eye, center, Vector3.UnitY);
        var proj = MathUtil.Perspective(fov, 1f, MathF.Max(0.01f, dist - radius * 3f), dist + radius * 6f);
        var vp = view * proj;
        Vector3 lightDir = Vector3.Normalize(new Vector3(-0.45f, 0.75f, 0.6f));
        Vector3 lightDir2 = Vector3.Normalize(new Vector3(0.6f, 0.3f, 0.5f));

        var texCache = new Dictionary<int, RawImage>();
        RawImage GetTex(int idx)
        {
            if (idx < 0 || idx >= model.Textures.Count) return null;
            if (texCache.TryGetValue(idx, out var img)) return img;
            try { img = ImageUtil.Decode(model.Textures[idx].Data); } catch { img = null; }
            texCache[idx] = img; return img;
        }
        bool hasVisibleTriangles = false;
        foreach (var mesh in model.Meshes)
        {
            if (mesh.VertexCount == 0 || mesh.Indices.Count < 3) continue;
            var projVerts = new Vector4[mesh.VertexCount];
            for (int i = 0; i < mesh.VertexCount; i++) projVerts[i] = Vector4.Transform(new Vector4(mesh.Positions[i], 1f), vp);
            for (int si = 0; si + 2 < mesh.Indices.Count; si += 3)
            {
                int ia = mesh.Indices[si], ib = mesh.Indices[si + 1], ic = mesh.Indices[si + 2];
                if (ia >= mesh.VertexCount || ib >= mesh.VertexCount || ic >= mesh.VertexCount) continue;
                // find material via submesh
                int matIndex = 0; foreach (var sm in mesh.SubMeshes) if (si >= sm.IndexStart && si < sm.IndexStart + sm.IndexCount) { matIndex = sm.MaterialIndex; break; }
                var mat = matIndex >= 0 && matIndex < model.Materials.Count ? model.Materials[matIndex] : new ModelMaterialData();
                var ca = projVerts[ia]; var cb = projVerts[ib]; var cc = projVerts[ic];
                if (ca.W <= 1e-5f || cb.W <= 1e-5f || cc.W <= 1e-5f) continue;
                float x0 = (ca.X / ca.W * 0.5f + 0.5f) * S, y0 = (1f - (ca.Y / ca.W * 0.5f + 0.5f)) * S, z0 = ca.Z / ca.W;
                float x1 = (cb.X / cb.W * 0.5f + 0.5f) * S, y1 = (1f - (cb.Y / cb.W * 0.5f + 0.5f)) * S, z1 = cb.Z / cb.W;
                float x2 = (cc.X / cc.W * 0.5f + 0.5f) * S, y2 = (1f - (cc.Y / cc.W * 0.5f + 0.5f)) * S, z2 = cc.Z / cc.W;
                float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                if (MathF.Abs(area) < 0.001f) continue;
                hasVisibleTriangles = true;
                // Cull back faces using world-space geometric normal
                var wp0 = mesh.Positions[ia]; var wp1 = mesh.Positions[ib]; var wp2 = mesh.Positions[ic];
                var faceN = Vector3.Cross(wp1 - wp0, wp2 - wp0);
                bool back = Vector3.Dot(faceN, eye - wp0) < 0f;
                if (back && !mat.DoubleSided) continue;
                int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, MathF.Min(x1, x2)))), maxX = Math.Min(S - 1, (int)MathF.Ceiling(MathF.Max(x0, MathF.Max(x1, x2))));
                int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, MathF.Min(y1, y2)))), maxY = Math.Min(S - 1, (int)MathF.Ceiling(MathF.Max(y0, MathF.Max(y1, y2))));
                float invArea = 1f / area;
                var tex = GetTex(mat.BaseColorTexture);
                var n0 = ia < mesh.Normals.Count ? mesh.Normals[ia] : Vector3.UnitY; var n1 = ib < mesh.Normals.Count ? mesh.Normals[ib] : Vector3.UnitY; var n2 = ic < mesh.Normals.Count ? mesh.Normals[ic] : Vector3.UnitY;
                var u0 = ia < mesh.TexCoords.Count ? mesh.TexCoords[ia] : Vector2.Zero; var u1 = ib < mesh.TexCoords.Count ? mesh.TexCoords[ib] : Vector2.Zero; var u2 = ic < mesh.TexCoords.Count ? mesh.TexCoords[ic] : Vector2.Zero;
                for (int py = minY; py <= maxY; py++)
                    for (int px = minX; px <= maxX; px++)
                    {
                        float fx = px + 0.5f, fy = py + 0.5f;
                        float w0 = ((x1 - fx) * (y2 - fy) - (x2 - fx) * (y1 - fy)) * invArea;
                        float w1 = ((x2 - fx) * (y0 - fy) - (x0 - fx) * (y2 - fy)) * invArea;
                        float w2 = 1f - w0 - w1;
                        if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;
                        float z = w0 * z0 + w1 * z1 + w2 * z2;
                        int pi = py * S + px;
                        if (z >= zbuf[pi]) continue;
                        zbuf[pi] = z;
                        Vector3 N = Vector3.Normalize(n0 * w0 + n1 * w1 + n2 * w2);
                        if (Vector3.Dot(N, eye - (wp0 * w0 + wp1 * w1 + wp2 * w2)) < 0) N = -N; // two-sided lighting
                        Vector3 baseCol = new(mat.BaseColorFactor.R, mat.BaseColorFactor.G, mat.BaseColorFactor.B);
                        if (tex != null)
                        {
                            Vector2 uv = u0 * w0 + u1 * w1 + u2 * w2;
                            int tx = (((int)MathF.Floor(uv.X * tex.Width) % tex.Width) + tex.Width) % tex.Width;
                            int ty = (((int)MathF.Floor((1f - uv.Y) * tex.Height) % tex.Height) + tex.Height) % tex.Height;
                            int ti = (ty * tex.Width + tx) * 4;
                            baseCol = new Vector3(tex.RGBA[ti] / 255f, tex.RGBA[ti + 1] / 255f, tex.RGBA[ti + 2] / 255f) * baseCol;
                        }
                        baseCol = new Vector3(MathF.Pow(baseCol.X, 2.2f), MathF.Pow(baseCol.Y, 2.2f), MathF.Pow(baseCol.Z, 2.2f));
                        float d1 = MathF.Max(Vector3.Dot(N, lightDir), 0f), d2 = MathF.Max(Vector3.Dot(N, lightDir2), 0f);
                        float hemi = N.Y * 0.5f + 0.5f;
                        Vector3 col = baseCol * (0.32f + 0.12f * hemi + 0.85f * d1 + 0.25f * d2);
                        Vector3 V = Vector3.Normalize(eye - (wp0 * w0 + wp1 * w1 + wp2 * w2));
                        Vector3 H = Vector3.Normalize(V + lightDir);
                        float spec = MathF.Pow(MathF.Max(Vector3.Dot(N, H), 0f), 28f) * (0.06f + mat.Roughness * -0.04f + 0.08f);
                        col += new Vector3(spec) + new Vector3(mat.EmissiveFactor.X, mat.EmissiveFactor.Y, mat.EmissiveFactor.Z) * 0.5f;
                        col = new Vector3(MathF.Pow(MathUtil.Clamp01(col.X), 1f / 2.2f), MathF.Pow(MathUtil.Clamp01(col.Y), 1f / 2.2f), MathF.Pow(MathUtil.Clamp01(col.Z), 1f / 2.2f));
                        int di = pi * 4;
                        canvas.Image.RGBA[di] = (byte)(MathUtil.Clamp01(col.X) * 255); canvas.Image.RGBA[di + 1] = (byte)(MathUtil.Clamp01(col.Y) * 255); canvas.Image.RGBA[di + 2] = (byte)(MathUtil.Clamp01(col.Z) * 255); canvas.Image.RGBA[di + 3] = 255;
                    }
            }
        }
        return canvas.Downsample(SS);
    }

    // ------------------------------------------------------------------ Material sphere preview
    public static RawImage Material(MaterialAsset mat, ShaderGraphData graph, Func<AssetRef, RawImage> loadTexturePreview)
    {
        int S = Size * SS;
        var canvas = new ThumbnailCanvas(S, S);
        canvas.FillGradient(ThumbnailCanvas.Hex("#2B3442"), ThumbnailCanvas.Hex("#131820"));
        canvas.FillRadialGlow(S * 0.5f, S * 0.46f, S * 0.55f, ThumbnailCanvas.Hex("#7A93B0"), 0.20f);
        // contact shadow
        for (int i = 8; i >= 1; i--) canvas.FillRect(S * 0.5f - S * 0.26f - i * 2, S * 0.80f - i, S * 0.52f + i * 4, S * 0.06f + i * 2, new Color4(0, 0, 0, 0.05f), S * 0.03f + i, 4f);

        var domain = graph?.SurfaceNode?.Domain ?? ShaderDomain.Opaque;
        var baseCol = PropColor(mat, graph, "baseColor", new Color4(0.8f, 0.8f, 0.82f, 1f));
        var albedoRef = PropTexture(mat, graph, "albedoTex");
        var albedo = albedoRef.IsEmpty ? null : loadTexturePreview?.Invoke(albedoRef);
        float metallic = PropFloat(mat, graph, "metallic", 0f);
        float roughness = PropFloat(mat, graph, "roughness", 0.45f);
        var emisCol = PropColor(mat, graph, "emissionColor", new Color4(0, 0, 0, 1));
        float emisStr = PropFloat(mat, graph, "emissionStrength", 0f);
        // Alternate property names used by unlit / hologram graphs
        var tint = PropColor(mat, graph, "tint", PropColor(mat, graph, "color", baseCol));
        var rimCol = PropColor(mat, graph, "rimColor", new Color4(0.6f, 0.95f, 1f, 1f));
        if (domain == ShaderDomain.Unlit) baseCol = tint;
        if (albedo == null && graph != null && domain != ShaderDomain.Opaque) baseCol = tint;

        float cx = S * 0.5f, cy = S * 0.48f, R = S * 0.31f;
        var light = Vector3.Normalize(new Vector3(-0.5f, 0.65f, 0.75f));
        var light2 = Vector3.Normalize(new Vector3(0.7f, 0.2f, 0.45f));
        for (int py = (int)(cy - R - 2); py <= (int)(cy + R + 2); py++)
            for (int px = (int)(cx - R - 2); px <= (int)(cx + R + 2); px++)
            {
                float nx = (px + 0.5f - cx) / R, ny = -(py + 0.5f - cy) / R; float r2 = nx * nx + ny * ny;
                if (r2 > 1.08f) continue;
                float cov = MathUtil.Clamp01((1f - MathF.Sqrt(r2)) * R + 0.5f);
                float nz = MathF.Sqrt(MathF.Max(0.0f, 1f - MathF.Min(1f, r2)));
                Vector3 N = new(nx, ny, nz);
                Vector3 V = new(0, 0, 1);
                // rotate normal a bit for a more interesting preview
                Vector3 albedoCol = new(baseCol.R, baseCol.G, baseCol.B);
                if (albedo != null)
                {
                    float u = 0.5f + MathF.Atan2(N.X, N.Z) / MathUtils.TwoPi, v = 0.5f - MathF.Asin(MathUtil.Clamp(N.Y, -1f, 1f)) / MathF.PI;
                    int tx = Math.Clamp((int)(u * albedo.Width), 0, albedo.Width - 1), ty = Math.Clamp((int)((1f - v) * albedo.Height), 0, albedo.Height - 1);
                    int ti = (ty * albedo.Width + tx) * 4;
                    var tex = new Vector3(MathF.Pow(albedo.RGBA[ti] / 255f, 2.2f), MathF.Pow(albedo.RGBA[ti + 1] / 255f, 2.2f), MathF.Pow(albedo.RGBA[ti + 2] / 255f, 2.2f));
                    albedoCol = new Vector3(MathF.Pow(albedoCol.X, 2.2f), MathF.Pow(albedoCol.Y, 2.2f), MathF.Pow(albedoCol.Z, 2.2f)) * tex;
                }
                else albedoCol = new Vector3(MathF.Pow(albedoCol.X, 2.2f), MathF.Pow(albedoCol.Y, 2.2f), MathF.Pow(albedoCol.Z, 2.2f));
                Vector3 col;
                float opacity = 1f;
                if (domain == ShaderDomain.Unlit)
                {
                    col = albedoCol * (0.72f + 0.28f * MathF.Max(N.Y, 0f)) + new Vector3(0.08f) * (1f - nz);
                }
                else
                {
                    float rough = MathUtil.Clamp(roughness, 0.05f, 1f);
                    float metal = MathUtil.Clamp(metallic, 0f, 1f);
                    Vector3 f0 = Vector3.Lerp(new Vector3(0.04f), albedoCol, metal);
                    col = Vector3.Zero;
                    void AddLight(Vector3 L, Vector3 radiance)
                    {
                        float nl = MathF.Max(Vector3.Dot(N, L), 0f); if (nl <= 0) return;
                        Vector3 H = Vector3.Normalize(V + L); float nh = MathF.Max(Vector3.Dot(N, H), 0f);
                        float specPow = MathF.Pow(2f, 10f * (1f - rough) + 1f);
                        float spec = MathF.Pow(nh, specPow) * (0.08f + (1f - rough) * 1.5f);
                        col += (albedoCol * (1f - metal) / MathF.PI * nl + f0 * spec * nl) * radiance;
                    }
                    AddLight(light, new Vector3(3.2f, 3.0f, 2.8f));
                    AddLight(light2, new Vector3(0.8f, 0.9f, 1.1f));
                    float hemi = N.Y * 0.5f + 0.5f;
                    col += albedoCol * (1f - metal) * Vector3.Lerp(new Vector3(0.10f, 0.09f, 0.085f), new Vector3(0.28f, 0.33f, 0.42f), hemi);
                    float fres = MathF.Pow(1f - MathF.Max(Vector3.Dot(N, V), 0f), 4f);
                    col += Vector3.Lerp(f0, new Vector3(1f), fres) * (0.12f + 0.25f * fres) * hemi;
                    var e = new Vector3(emisCol.R, emisCol.G, emisCol.B) * emisStr * 0.6f;
                    col += e;
                    if (domain == ShaderDomain.Transparent)
                    {
                        Vector3 rim = new(rimCol.R, rimCol.G, rimCol.B);
                        col = albedoCol * (0.35f + 0.25f * hemi) + rim * fres * 1.4f;
                        opacity = 0.82f;
                    }
                }
                col = new Vector3(MathF.Pow(MathUtil.Clamp01(col.X), 1f / 2.2f), MathF.Pow(MathUtil.Clamp01(col.Y), 1f / 2.2f), MathF.Pow(MathUtil.Clamp01(col.Z), 1f / 2.2f));
                canvas.Blend(px, py, new Color4(col.X, col.Y, col.Z, opacity), cov);
            }
        return canvas.Downsample(SS);
    }

    private static Color4 PropColor(MaterialAsset m, ShaderGraphData g, string name, Color4 fallback) => m.GetColor(name, g?.FindProperty(name)?.ColorDefault ?? fallback);
    private static float PropFloat(MaterialAsset m, ShaderGraphData g, string name, float fallback) => m.GetFloat(name, g?.FindProperty(name)?.FloatDefault ?? fallback);
    private static AssetRef PropTexture(MaterialAsset m, ShaderGraphData g, string name)
    {
        var r = m.GetTexture(name); if (!r.IsEmpty) return r;
        var p = g?.FindProperty(name); return p != null && !string.IsNullOrEmpty(p.TextureDefault) ? AssetRef.Parse(p.TextureDefault) : AssetRef.None;
    }

    // ------------------------------------------------------------------ Shader Graph / Animator Controller mini-graph
    public static RawImage ShaderGraph(ShaderGraphData graph)
    {
        var c = new ThumbnailCanvas(Size, Size);
        DrawGraphBackground(c);
        if (graph == null || graph.Nodes.Count == 0) return c.Image;
        if (graph.Nodes.Count == 1)
        {
            c.FillRect(34, 44, 60, 40, ThumbnailCanvas.Hex("#D9534F"), 7f); c.FillRect(44, 58, 40, 5, new Color4(1, 1, 1, 0.7f), 2.5f); c.FillRect(44, 68, 26, 5, new Color4(1, 1, 1, 0.45f), 2.5f);
            return c.Image;
        }
        float minX = graph.Nodes.Min(n => n.X), maxX = graph.Nodes.Max(n => n.X) + 180, minY = graph.Nodes.Min(n => n.Y), maxY = graph.Nodes.Max(n => n.Y) + 90;
        float sx = 96f / MathF.Max(1, maxX - minX), sy = 84f / MathF.Max(1, maxY - minY); float s = MathF.Min(sx, sy);
        s = MathF.Min(s, 0.35f);
        float contentW = (maxX - minX) * s, contentH = (maxY - minY) * s;
        float ox = (Size - contentW) * 0.5f - minX * s, oy = (Size - contentH) * 0.5f - minY * s;
        PointF P(float x, float y) => new(x * s + ox, y * s + oy);
        foreach (var l in graph.Links)
        {
            var fn = graph.FindNode(l.FromNode); var tn = graph.FindNode(l.ToNode); if (fn == null || tn == null) continue;
            var a = P(fn.X + 160, fn.Y + 28); var b = P(tn.X, tn.Y + 28);
            float dx = MathF.Max(12f, MathF.Abs(b.X - a.X) * 0.45f);
            c.DrawBezier(a.X, a.Y, a.X + dx, a.Y, b.X - dx, b.Y, b.X, b.Y, ThumbnailCanvas.Hex("#7FB4FF").WithAlpha(0.85f), 1.6f, 16);
        }
        foreach (var n in graph.Nodes)
        {
            var def = ShaderNodeRegistry.Get(n.Type); var category = def?.Category ?? "Math"; var col = ShaderNodeRegistry.GetCategoryColor(category);
            var p = P(n.X, n.Y); float w = Math.Clamp(150 * s, 14, 44), h = Math.Clamp(52 * s, 8, 22);
            c.FillRect(p.X, p.Y, w, h, new Color4(col.R, col.G, col.B, 0.95f), 4f);
            c.FillRect(p.X, p.Y, w, MathF.Max(3, h * 0.3f), new Color4(1, 1, 1, 0.28f), 4f);
            c.FillCircle(p.X, p.Y + h * 0.55f, 1.6f, new Color4(1, 1, 1, 0.85f));
            c.FillCircle(p.X + w, p.Y + h * 0.55f, 1.6f, new Color4(1, 1, 1, 0.85f));
        }
        return c.Image;
    }

    public static RawImage AnimatorController(AnimatorControllerData controller)
    {
        var c = new ThumbnailCanvas(Size, Size);
        DrawGraphBackground(c);
        if (controller == null) return c.Image;
        var layer = controller.Layers.FirstOrDefault(); if (layer == null || layer.States.Count == 0) return c.Image;
        float minX = layer.States.Min(s => s.X), maxX = layer.States.Max(s => s.X) + 170, minY = layer.States.Min(s => s.Y), maxY = layer.States.Max(s => s.Y) + 70;
        float s = MathF.Min(96f / MathF.Max(1, maxX - minX), 84f / MathF.Max(1, maxY - minY)); s = MathF.Min(s, 0.4f);
        float contentW = (maxX - minX) * s, contentH = (maxY - minY) * s;
        float ox = (128 - contentW) * 0.5f - minX * s, oy = (128 - contentH) * 0.5f - minY * s;
        PointF P(float x, float y) => new(x * s + ox, y * s + oy);
        foreach (var t in layer.Transitions)
        {
            AnimatorStateData from = t.FromStateId == "Any" ? null : layer.FindState(int.TryParse(t.FromStateId, out var fid) ? fid : -1);
            var to = layer.FindState(int.TryParse(t.ToStateId, out var tid) ? tid : -1); if (to == null) continue;
            var b = P(to.X, to.Y + 28); var a = from != null ? P(from.X + 160, from.Y + 28) : P(10, 118);
            c.DrawBezier(a.X, a.Y, (a.X + b.X) * 0.5f, a.Y, (a.X + b.X) * 0.5f, b.Y, b.X, b.Y, ThumbnailCanvas.Hex("#F0B44C").WithAlpha(0.9f), 1.7f, 16);
            if (from == null) c.DrawLine(10, 118, b.X, b.Y, ThumbnailCanvas.Hex("#F0B44C").WithAlpha(0.7f), 1.2f);
        }
        var def = layer.FindState(layer.DefaultStateId);
        foreach (var st in layer.States)
        {
            var p = P(st.X, st.Y); float w = Math.Clamp(160 * s, 18, 50), h = Math.Clamp(60 * s, 12, 26);
            bool isDef = def != null && st.Id == def.Id;
            c.FillRect(p.X, p.Y, w, h, ThumbnailCanvas.Hex(isDef ? "#2E6B4F" : "#33404F"), 5f);
            c.StrokeRect(p.X, p.Y, w, h, ThumbnailCanvas.Hex(isDef ? "#54D18C" : "#7D8FA5"), 1.6f, 5f);
            c.FillRect(p.X + 4, p.Y + 4, w * 0.35f, h - 8, ThumbnailCanvas.Hex("#54D18C").WithAlpha(0.35f), 3f);
            c.FillRect(p.X + w * 0.45f, p.Y + h * 0.32f, w * 0.42f, 2.2f, new Color4(1, 1, 1, 0.75f), 1.1f);
            c.FillRect(p.X + w * 0.45f, p.Y + h * 0.56f, w * 0.28f, 2.2f, new Color4(1, 1, 1, 0.4f), 1.1f);
        }
        return c.Image;
    }

    private static void DrawGraphBackground(ThumbnailCanvas c)
    {
        c.FillGradient(ThumbnailCanvas.Hex("#202731"), ThumbnailCanvas.Hex("#141920"));
        for (int y = 8; y < 128; y += 16) for (int x = 8; x < 128; x += 16) c.FillCircle(x, y, 0.8f, new Color4(1, 1, 1, 0.10f));
        c.StrokeRect(0.5f, 0.5f, 127, 127, new Color4(1, 1, 1, 0.08f), 1f);
    }

    // ------------------------------------------------------------------ Animation clip curves
    public static RawImage AnimationClip(AnimationClipData clip)
    {
        var c = new ThumbnailCanvas(Size, Size);
        c.FillGradient(ThumbnailCanvas.Hex("#212B34"), ThumbnailCanvas.Hex("#141A20"));
        for (int y = 28; y <= 100; y += 18) c.DrawLine(10, y, 118, y, new Color4(1, 1, 1, 0.07f), 1f);
        for (int x = 10; x <= 118; x += 18) c.DrawLine(x, 22, x, 108, new Color4(1, 1, 1, 0.06f), 1f);
        if (clip == null || clip.Duration <= 0) return c.Image;
        // Motion intensity curve + sampled primary rotation track.
        int N = 56;
        var sig = new float[N]; var sig2 = new float[N];
        float maxSig = 1e-5f;
        for (int i = 0; i < N; i++)
        {
            float t = clip.Duration * i / (N - 1);
            float sum = 0f; float primary = 0f; int k = 0;
            foreach (var tr in clip.Tracks)
            {
                float rot = 0f;
                if (tr.RotationKeys.Count > 0)
                {
                    var q = SampleQuat(tr.RotationKeys, t); var q0 = tr.RotationKeys[0].Value;
                    float dot = MathF.Min(1f, MathF.Abs(Quaternion.Dot(q, q0))); rot = 2f * MathF.Acos(dot);
                    if (k == 0) primary = rot;
                }
                float pos = tr.Property == AnimProperties.LocalPosition && tr.VectorKeys.Count > 0 ? (SampleVec(tr.VectorKeys, t) - tr.VectorKeys[0].Value).Length() * 0.15f : 0f;
                sum += rot + pos; k++;
            }
            sig[i] = sum / MathF.Max(1, k); sig2[i] = primary; maxSig = MathF.Max(maxSig, MathF.Max(sig[i], sig2[i])); k = 0;
        }
        void DrawCurve(float[] data, Color4 col, float th)
        {
            PointF Pt(int i) => new(10 + 108f * i / (N - 1), 100 - 70f * MathUtil.Clamp01(data[i] / maxSig));
            for (int i = 0; i + 1 < N; i++) { var a = Pt(i); var b = Pt(i + 1); c.DrawLine(a.X, a.Y, b.X, b.Y, col.WithAlpha(0.25f), th + 3.5f); c.DrawLine(a.X, a.Y, b.X, b.Y, col, th); }
        }
        DrawCurve(sig2, ThumbnailCanvas.Hex("#4FD1C5"), 1.6f);
        DrawCurve(sig, ThumbnailCanvas.Hex("#F6AD55"), 2.2f);
        // timeline bar
        c.FillRect(10, 108, 108, 4, new Color4(1, 1, 1, 0.12f), 2f);
        c.FillRect(10, 108, 40, 4, ThumbnailCanvas.Hex("#F6AD55"), 2f);
        c.FillCircle(50, 110, 3.4f, ThumbnailCanvas.Hex("#F6AD55"));
        c.FillCircle(110, 110, 2f, new Color4(1, 1, 1, 0.4f));
        return c.Image;
    }

    private static Vector3 SampleVec(List<Vector3Key> keys, float t)
    {
        if (keys.Count == 0) return Vector3.Zero; if (t <= keys[0].Time) return keys[0].Value; if (t >= keys[^1].Time) return keys[^1].Value;
        int lo = 0, hi = keys.Count - 1; while (hi - lo > 1) { int mid = (lo + hi) / 2; if (keys[mid].Time <= t) lo = mid; else hi = mid; }
        float span = keys[hi].Time - keys[lo].Time; float u = span > 1e-6f ? (t - keys[lo].Time) / span : 0f; return Vector3.Lerp(keys[lo].Value, keys[hi].Value, u);
    }
    private static Quaternion SampleQuat(List<QuaternionKey> keys, float t)
    {
        if (keys.Count == 0) return Quaternion.Identity; if (t <= keys[0].Time) return keys[0].Value; if (t >= keys[^1].Time) return keys[^1].Value;
        int lo = 0, hi = keys.Count - 1; while (hi - lo > 1) { int mid = (lo + hi) / 2; if (keys[mid].Time <= t) lo = mid; else hi = mid; }
        float span = keys[hi].Time - keys[lo].Time; float u = span > 1e-6f ? (t - keys[lo].Time) / span : 0f; return Quaternion.Normalize(Quaternion.Slerp(keys[lo].Value, keys[hi].Value, u));
    }
}

internal static class MathUtils { public const float TwoPi = MathF.PI * 2f; }
