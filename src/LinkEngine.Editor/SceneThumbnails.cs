using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

/// <summary>Software isometric preview thumbnail for scene assets (no GPU context required during import).</summary>
public static class SceneThumbnails
{
    public static RawImage Generate(string scenePath)
    {
        const int S = 128, SS = 2, R = S * SS;
        var canvas = new ThumbnailCanvas(R, R);
        canvas.FillGradient(ThumbnailCanvas.Hex("#253040"), ThumbnailCanvas.Hex("#121821"));
        canvas.FillRadialGlow(R * 0.5f, R * 0.52f, R * 0.62f, ThumbnailCanvas.Hex("#6F8FB5"), 0.22f);
        LScene scene;
        try { scene = SceneSerializer.Load(scenePath); } catch { return ThumbnailGenerator.Default(AssetType.Scene); }
        var db = AssetDatabase.Current;
        var boxes = new List<(Bounds3 bounds, Color4 color, float depth)>();
        var markers = new List<(Vector3 pos, Color4 color, bool camera)>();
        foreach (var go in scene.AllObjects())
        {
            if (!go.ActiveInHierarchy) continue;
            if (go.GetComponent<MeshRenderer>() is { Enabled: true } && go.GetComponent<MeshFilter>() is { Enabled: true } mf)
            {
                Bounds3 local = new(new Vector3(-0.5f), new Vector3(0.5f));
                if (mf.IsBuiltin) local = PrimitiveMeshFactory.Get(mf.BuiltinMesh).Bounds;
                else { var model = db?.LoadModel(mf.ModelGuid); if (model != null && model.Meshes.Count > 0) local = model.Meshes[Math.Clamp(mf.MeshIndex, 0, model.Meshes.Count - 1)].Bounds; }
                var b = Bounds3.Transform(local, go.WorldMatrix);
                if (!b.IsValid) continue;
                if (b.Size.Length() > 40f) b = new Bounds3(b.Center - new Vector3(6), b.Center + new Vector3(6));
                Color4 col = new(0.42f, 0.58f, 0.78f, 1f);
                var mr = go.GetComponent<MeshRenderer>();
                var matKey = mr.Materials.FirstOrDefault(m => !string.IsNullOrEmpty(m));
                if (!string.IsNullOrEmpty(matKey) && db != null) { var mat = db.LoadMaterial(AssetRef.Parse(matKey)); if (mat != null) { col = mat.GetColor("baseColor", mat.GetColor("tint", col)); if (mat.Floats.TryGetValue("emissionStrength", out float es) && es > 2f) col = mat.GetColor("emissionColor", col); } }
                boxes.Add((b, col, b.Center.X + b.Center.Z + b.Center.Y * 0.5f));
            }
            else if (go.GetComponent<Light>() is { Enabled: true }) markers.Add((go.Transform.Position, new Color4(1f, 0.78f, 0.36f, 1f), false));
            else if (go.GetComponent<Camera>() is { Enabled: true }) markers.Add((go.Transform.Position, new Color4(0.72f, 0.55f, 1f, 1f), true));
        }
        // isometric basis
        Vector2 Iso(Vector3 p) => new((p.X - p.Z) * 0.64f, (p.X + p.Z) * 0.30f - p.Y * 0.62f);
        // fit scale from all projected boxes
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        void Acc(Vector3 p) { var q = Iso(p); minX = MathF.Min(minX, q.X); maxX = MathF.Max(maxX, q.X); minY = MathF.Min(minY, q.Y); maxY = MathF.Max(maxY, q.Y); }
        foreach (var b in boxes) foreach (var c in b.bounds.Corners()) Acc(c);
        foreach (var m in markers) Acc(m.pos);
        if (boxes.Count == 0 && markers.Count == 0) return ThumbnailGenerator.Default(AssetType.Scene);
        float spanX = MathF.Max(0.5f, maxX - minX), spanY = MathF.Max(0.5f, maxY - minY);
        float scale = MathF.Min((R - 26) / spanX, (R - 26) / spanY);
        float ox = R * 0.5f - (minX + maxX) * 0.5f * scale, oy = R * 0.5f - (minY + maxY) * 0.5f * scale;
        Vector2 P(Vector3 p) { var q = Iso(p); return new Vector2(ox + q.X * scale, oy + q.Y * scale); }
        // ground diamond
        float groundY = boxes.Count > 0 ? MathF.Min(boxes.Min(b => b.bounds.Min.Y), 0f) : 0f;
        float gs = MathF.Max(4.5f, MathF.Max(MathF.Abs(minX), MathF.Abs(maxX)) * 1.1f / scale);
        var g0 = P(new Vector3(-gs, groundY, -gs)); var g1 = P(new Vector3(gs, groundY, -gs)); var g2 = P(new Vector3(gs, groundY, gs)); var g3 = P(new Vector3(-gs, groundY, gs));
        canvas.FillPolygon(new[] { (g0.X, g0.Y), (g1.X, g1.Y), (g2.X, g2.Y), (g3.X, g3.Y) }, new Color4(0.16f, 0.19f, 0.24f, 0.85f));
        canvas.DrawPolyline(new[] { (g0.X, g0.Y), (g1.X, g1.Y), (g2.X, g2.Y), (g3.X, g3.Y) }, new Color4(1, 1, 1, 0.14f), 1.2f * SS, true);
        // boxes sorted back-to-front
        boxes.Sort((a, b) => a.depth.CompareTo(b.depth));
        foreach (var (b, col, _) in boxes)
        {
            var mn = b.Min; var mx = b.Max;
            var c000 = P(new Vector3(mn.X, mn.Y, mn.Z)); var c010 = P(new Vector3(mn.X, mx.Y, mn.Z)); var c110 = P(new Vector3(mx.X, mx.Y, mn.Z)); var c100 = P(new Vector3(mx.X, mn.Y, mn.Z));
            var c001 = P(new Vector3(mn.X, mn.Y, mx.Z)); var c011 = P(new Vector3(mn.X, mx.Y, mx.Z)); var c111 = P(new Vector3(mx.X, mx.Y, mx.Z)); var c101 = P(new Vector3(mx.X, mn.Y, mx.Z));
            Color4 Shade(Color4 c, float f) => new(MathUtil.Clamp01(c.R * f), MathUtil.Clamp01(c.G * f), MathUtil.Clamp01(c.B * f), 1f);
            void Poly(Color4 c, params Vector2[] pts) { var a = new (float, float)[pts.Length]; for (int i = 0; i < pts.Length; i++) a[i] = (pts[i].X, pts[i].Y); canvas.FillPolygon(a, c); }
            void Edge(params Vector2[] pts) { var a = new (float, float)[pts.Length]; for (int i = 0; i < pts.Length; i++) a[i] = (pts[i].X, pts[i].Y); canvas.DrawPolyline(a, new Color4(1, 1, 1, 0.18f), 1.1f * SS, true); }
            var top = Shade(col, 1.02f); var sideX = Shade(col, 0.62f); var sideZ = Shade(col, 0.42f);
            Poly(sideZ, c001, c011, c111, c101); Edge(c001, c011, c111, c101);
            Poly(sideX, c100, c110, c111, c101); Edge(c100, c110, c111, c101);
            Poly(top, c010, c110, c111, c011); Edge(c010, c110, c111, c011);
        }
        // light/camera markers
        foreach (var (pos, col, isCam) in markers)
        {
            var p = P(pos); float r = 5.2f * SS;
            if (isCam) { canvas.FillPolygon(new[] { (p.X - r, p.Y - r * 0.7f), (p.X + r, p.Y - r * 0.7f), (p.X + r * 1.2f, p.Y + r * 0.7f), (p.X - r * 0.6f, p.Y + r * 0.7f) }, col); canvas.FillCircle(p.X - r * 0.25f, p.Y, r * 0.4f, new Color4(0.1f, 0.1f, 0.15f, 1f)); }
            else { canvas.FillCircle(p.X, p.Y, r * 0.75f, col); for (int i = 0; i < 6; i++) { float a = i * MathF.PI / 3f; canvas.DrawLine(p.X + MathF.Cos(a) * r, p.Y + MathF.Sin(a) * r, p.X + MathF.Cos(a) * r * 1.55f, p.Y + MathF.Sin(a) * r * 1.55f, col, 1.8f * SS); } }
        }
        canvas.StrokeRect(0.5f, 0.5f, R - 1, R - 1, new Color4(0, 0, 0, 0.25f), 1.5f * SS);
        return canvas.Downsample(SS);
    }
}
