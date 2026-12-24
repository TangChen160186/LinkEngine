using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>Trellis Rendering panel: quality / Forward+ settings, live frame-time monitor and render graph pass timings.</summary>
public sealed class RenderingPanel : EditorPanel
{
    private readonly ScrollView _scroll;
    private readonly Body _body;
    private Dropdown _quality, _tonemap, _shadowRes, _tileSize;
    private Slider _scale, _exposure, _ambient, _shadowDist;
    private Checkbox _hdr, _sky, _shadows, _grid, _tilesOverlay, _localLights, _tilesOverlay2;
    private NumericField _maxTile, _maxLocal;
    private readonly string[] _qualityNames = { "Low", "Medium", "High", "Ultra", "Custom" };
    private readonly string[] _tonemapNames = { "None", "ACES", "Reinhard" };
    private readonly int[] _shadowSizes = { 1024, 2048, 4096 };
    private readonly string[] _shadowNames = { "1024", "2048", "4096" };
    private readonly int[] _tileSizes = { 16, 32 };
    private UiRect _size;

    private float _cardY, _statsY, _passesY, _headerY, _memY, _contentEnd;
    private float _colW, _x, _w;
    private bool _hasStats; private int _passCount; private float _passesH;

    private sealed class Body : SlotWidget
    {
        private readonly RenderingPanel _p;
        public Body(RenderingPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, 1260f);
        protected override void ArrangeCore(UiRect rect) { _p.BodyLayout(this, rect); ArrangeSlotChildren(rect); }
        protected override void OnPaint(UiPainter p) => _p.BodyPaint(this, p);
    }

    public RenderingPanel(EditorApplication app) : base(app)
    {
        Name = "rendering.root";
        _body = new Body(this) { Name = "rendering.scroll" };
        _scroll = new ScrollView(_body) { Name = "rendering.scroll" };
        Add(_scroll);
        BuildControls();
    }

    private void Changed(bool presetCustom = true)
    {
        if (presetCustom) St.RenderSettings.Quality = RenderQualityPreset.Custom;
        St.SaveRenderSettings();
    }

    private void BuildControls()
    {
        _quality = new Dropdown(_qualityNames, 0, i => { if (i < 4) { St.RenderSettings.ApplyPreset((RenderQualityPreset)i); St.SaveRenderSettings(); } }) { Name = "rs_quality" };
        _quality.BindSelected(() => (int)St.RenderSettings.Quality, i => { if (i < 4) { St.RenderSettings.ApplyPreset((RenderQualityPreset)i); St.SaveRenderSettings(); } });
        _tonemap = new Dropdown(_tonemapNames, 0, i => { St.RenderSettings.Tonemap = (TonemapMode)i; Changed(); }) { Name = "rs_tonemap" };
        _tonemap.BindSelected(() => (int)St.RenderSettings.Tonemap, i => { St.RenderSettings.Tonemap = (TonemapMode)i; Changed(); });
        _shadowRes = new Dropdown(_shadowNames, 1, i => { St.RenderSettings.ShadowResolution = _shadowSizes[Math.Clamp(i, 0, 2)]; Changed(); }) { Name = "rs_shadowres" };
        _shadowRes.BindSelected(() => Math.Max(0, Array.IndexOf(_shadowSizes, St.RenderSettings.ShadowResolution)), i => { St.RenderSettings.ShadowResolution = _shadowSizes[Math.Clamp(i, 0, 2)]; Changed(); });
        _tileSize = new Dropdown(new[] { "16 × 16", "32 × 32" }, 0, i => { St.RenderSettings.TileSize = _tileSizes[Math.Clamp(i, 0, 1)]; Changed(); }) { Name = "rs_tilesize" };
        _tileSize.BindSelected(() => St.RenderSettings.TileSize >= 32 ? 1 : 0, i => { St.RenderSettings.TileSize = _tileSizes[Math.Clamp(i, 0, 1)]; Changed(); });

        _scale = new Slider("Render Scale", 1f, 0.5f, 1.5f, null, 84f) { Name = "rs_scale" };
        _scale.BindValue(() => St.RenderSettings.RenderScale, v => { float nv = MathF.Round(v * 20f) / 20f; if (MathF.Abs(nv - St.RenderSettings.RenderScale) > 0.001f) { St.RenderSettings.RenderScale = nv; Changed(); } });
        _exposure = new Slider("Exposure", 1f, 0.3f, 2.5f, null, 70f) { Name = "rs_exposure" };
        _exposure.BindValue(() => St.RenderSettings.Exposure, v => { float nv = MathF.Round(v * 50f) / 50f; if (MathF.Abs(nv - St.RenderSettings.Exposure) > 0.001f) { St.RenderSettings.Exposure = nv; Changed(); } });
        _ambient = new Slider("Ambient", 1f, 0f, 2f, null, 70f) { Name = "rs_ambient" };
        _ambient.BindValue(() => St.RenderSettings.AmbientIntensity, v => { float nv = MathF.Round(v * 50f) / 50f; if (MathF.Abs(nv - St.RenderSettings.AmbientIntensity) > 0.001f) { St.RenderSettings.AmbientIntensity = nv; Changed(); } });
        _shadowDist = new Slider("Shadow Dist", 24f, 8f, 60f, null, 80f) { Name = "rs_shadowdist" };
        _shadowDist.BindValue(() => St.RenderSettings.ShadowDistance, v => { float nv = MathF.Round(v); if (MathF.Abs(nv - St.RenderSettings.ShadowDistance) > 0.001f) { St.RenderSettings.ShadowDistance = nv; Changed(); } });

        _hdr = new Checkbox("HDR", true, v => { St.RenderSettings.HDR = v; Changed(); }) { Name = "rs_hdr" };
        _hdr.BindChecked(() => St.RenderSettings.HDR, v => { St.RenderSettings.HDR = v; Changed(); });
        _sky = new Checkbox("Sky", true, v => { St.RenderSettings.Sky = v; Changed(); }) { Name = "rs_sky" };
        _sky.BindChecked(() => St.RenderSettings.Sky, v => { St.RenderSettings.Sky = v; Changed(); });
        _shadows = new Checkbox("Shadows", true, v => { St.RenderSettings.Shadows = v; Changed(); }) { Name = "rs_shadows" };
        _shadows.BindChecked(() => St.RenderSettings.Shadows, v => { St.RenderSettings.Shadows = v; Changed(); });
        _grid = new Checkbox("Grid", true, v => { St.RenderSettings.Grid = v; Changed(); }) { Name = "rs_grid" };
        _grid.BindChecked(() => St.RenderSettings.Grid, v => { St.RenderSettings.Grid = v; Changed(); });
        _tilesOverlay = new Checkbox("Light Tiles Overlay", false, v => { St.RenderSettings.LightComplexityOverlay = v; Changed(false); }) { Name = "rs_tilesov" };
        _tilesOverlay.BindChecked(() => St.RenderSettings.LightComplexityOverlay, v => { St.RenderSettings.LightComplexityOverlay = v; Changed(false); });
        _localLights = new Checkbox("Local Lights (Point / Spot)", true, v => { St.RenderSettings.LocalLights = v; Changed(); }) { Name = "rs_locallights" };
        _localLights.BindChecked(() => St.RenderSettings.LocalLights, v => { St.RenderSettings.LocalLights = v; Changed(); });

        _maxTile = new NumericField(16, null, 0.5f, 4f, 255f, "0") { Name = "rs_maxlights_tile" };
        _maxTile.BindValue(() => St.RenderSettings.MaxLightsPerTile, v => { int nv = (int)MathF.Round(v); if (nv != St.RenderSettings.MaxLightsPerTile) { St.RenderSettings.MaxLightsPerTile = nv; Changed(); } });
        _maxLocal = new NumericField(64, null, 0.5f, 0f, 256f, "0") { Name = "rs_maxlocal" };
        _maxLocal.BindValue(() => St.RenderSettings.MaxLocalLights, v => { int nv = (int)MathF.Round(v); if (nv != St.RenderSettings.MaxLocalLights) { St.RenderSettings.MaxLocalLights = nv; Changed(); } });

        _body.AddRange(_quality, _tonemap, _shadowRes, _tileSize, _scale, _exposure, _ambient, _shadowDist, _hdr, _sky, _shadows, _grid, _tilesOverlay, _localLights, _maxTile, _maxLocal);
    }

    protected override void OnLayout(UiRect s) { _size = s; Place(_scroll, 0, 0, s.W, s.H); }
    protected override void OnPaintPanel(UiPainter p) { }

    private float SectionTitleH => LH(12.5f, true);

    private void BodyLayout(Body body, UiRect rect)
    {
        float W = rect.W; _x = 14f; _w = W - 32f; float x = _x, w = _w;
        float colW = (w - 10f) * 0.5f; _colW = colW;
        float y = 12f;
        float AdvSection(float yy) => yy + 26f + 4f;

        // ---- QUALITY & OUTPUT
        y = AdvSection(y);
        body.Place(_quality, x + 62f, y, colW - 62f, 27f);
        body.Place(_tonemap, x + colW + 76f, y, colW - 76f, 27f);
        y += 35f;
        body.Place(_scale, x, y, colW, 26f); body.Place(_exposure, x + colW + 10f, y, colW, 26f);
        y += 31f;
        body.Place(_ambient, x, y, colW, 26f); body.Place(_shadowDist, x + colW + 10f, y, colW, 26f);
        y += 34f;
        float cx = x, cy = y;
        void Chk(Checkbox c, float width) { body.Place(c, cx, cy, width, 26f); cx += width; }
        Chk(_hdr, 70f); Chk(_sky, 66f); Chk(_shadows, 96f); Chk(_grid, 66f);
        cy += 28f; cx = x;
        Chk(_tilesOverlay, 190f);
        cy += 32f;
        body.Place(_shadowRes, x + 90f, cy, colW - 90f, 27f);
        y = cy + 44f;

        // ---- FORWARD+ LIGHT CULLING
        y = AdvSection(y);
        body.Place(_localLights, x, y, MathF.Max(120f, colW), 26f);
        y += 30f;
        body.Place(_tileSize, x + 68f, y, colW - 68f, 27f);
        body.Place(_maxTile, x + colW + 10f + 100f, y, colW - 100f, 27f);
        y += 33f;
        body.Place(_maxLocal, x + 100f, y, colW - 100f, 27f);
        y += 42f;

        // ---- PERFORMANCE MONITOR
        float secY = y;
        y += 26f + 6f;
        _cardY = y; y += 104f + 12f;
        var stats = ActiveResult(St)?.Stats;
        _hasStats = stats != null; _statsY = y;
        if (stats != null) { y += 104f; _memY = y; y += 24f; } else { _memY = y; y += 26f; }
        y += 10f;

        // ---- RENDER GRAPH
        float rgY = y;
        y += 26f + 6f;
        _headerY = y; y += 20f;
        var passes = ActiveResult(St)?.Passes;
        _passesY = y; _passCount = passes?.Count ?? 0;
        _passesH = passes != null ? passes.Count * 28f + 30f : 0f;
        y += _passesH;
        _contentEnd = y + 16f;
        _= secY; _= rgY;
    }

    private static RenderResult ActiveResult(EditorState st) => st.SceneResult ?? st.GameResult;

    private void BodyPaint(Body body, UiPainter p)
    {
        var st = St; var s = st.RenderSettings; var t = T;
        float ox = body.Bounds.X, oy = body.Bounds.Y;
        float x = ox + _x, w = _w, colW = _colW;
        float small = t.SmallFontSize;
        float y = oy + 12f;

        void Section(string title, string icon)
        {
            p.DrawIcon(icon, x, y + 2f, 15f, t.Accent);
            float tw = TW(title, 12.5f, true);
            Text(p, title, x + 22f, y, tw + 4f, t.TextDim, 12.5f, true);
            p.FillRect(new UiRect(x + 22f + tw + 10f, y + 10f, MathF.Max(0f, w - 32f - tw), 1f), t.Border);
            y += 26f + 4f;
        }
        void TextAt(string id, string text, float lx, float ly, float lw, UiColor? color, float fs, bool bold = false, bool mono = false, int align = 0)
        {
            p.Label(text, lx, ly, lw, color ?? t.TextDim, fs, bold, mono, align);
        }
        void LabelAt(string id, string text, float lx, float lcy, float lw, UiColor c, float fs, bool bold = false, bool mono = false)
            => p.Label(text, lx, CY(lcy, fs, bold, mono), lw, c, fs, bold, mono);

        // QUALITY & OUTPUT
        Section("QUALITY & OUTPUT", "shader");
        LabelAt("rs_l_preset", "Preset", x, y + 13.5f, 64f, t.TextDim, small + 1f);
        LabelAt("rs_l_tonemap", "Tonemap", x + colW + 10f, y + 13.5f, 64f, t.TextDim, small + 1f);
        y += 35f; y += 31f; y += 34f;
        y += 28f; y += 32f;
        LabelAt("rs_l_shadowres", "Shadow Map", x, y + 13.5f, 88f, t.TextDim, small + 1f);
        var ar = ActiveResult(st);
        LabelAt("rs_rendertarget", "Render target  " + (ar != null ? $"{ar.Width} × {ar.Height}" : "—"), x + colW + 10f, y + 13.5f, colW, t.TextDim, small + 1f, false, true);
        y += 44f;

        // FORWARD+
        Section("FORWARD+ LIGHT CULLING", "light");
        y += 30f;
        LabelAt("rs_l_tilesize", "Tile Size", x, y + 13.5f, 66f, t.TextDim, small + 1f);
        LabelAt("rs_l_maxlights", "Max Lights / Tile", x + colW + 10f, y + 13.5f, 96f, t.TextDim, small + 1f);
        y += 33f;
        LabelAt("rs_l_maxlocal", "Max Local Lights", x, y + 13.5f, 96f, t.TextDim, small + 1f);
        LabelAt("rs_l_gridnote", "Per-tile grid + light index list are generated by a compute pass each frame.", x + colW + 10f, y + 13.5f, colW, t.TextDim, small);
        y += 42f;

        // PERFORMANCE MONITOR
        Section("PERFORMANCE MONITOR", "info");
        y += 6f;
        var stats = ar?.Stats;
        float cardY = oy + _cardY;
        var card = new UiRect(x, cardY, w, 104f);
        p.FillRect(card, t.InputBg, t.CornerRadius);
        p.StrokeRect(card, t.Border, 1f, t.CornerRadius);
        {
            p.PushClip(card);
            var app = App;
            UiColor fpsCol = app.Fps >= 50 ? t.Success : (app.Fps >= 30 ? t.Warning : t.Danger);
            string fpsStr = $"{app.Fps:F0}";
            p.Text(fpsStr, card.X + 14f, card.Y + 10f, fpsCol, 30f, true);
            float fw = TW(fpsStr, 30f, true);
            p.Text("FPS", card.X + 16f + fw, card.Y + 26f, t.TextDim, 12f, true);
            p.Label($"Frame  {(app.FrameDelta * 1000f):F2} ms", card.X + 14f, card.Y + 58f, 150f, t.Text, 13f, true, true);
            p.Label($"GPU  {(stats?.GpuTotalMs ?? 0):F2} ms", card.X + 14f, card.Y + 77f, 150f, t.TextDim, 13f, false, true);
            var plot = new UiRect(card.X + 170f, card.Y + 12f, MathF.Max(20f, card.W - 190f), card.H - 24f);
            p.FillRect(plot, t.PanelBg, 5f);
            for (int i = 1; i < 4; i++) p.FillRect(new UiRect(plot.X, plot.Y + plot.H * i / 4f, plot.W, 1f), new UiColor(1, 1, 1, 0.05f));
            var hist = app.FrameTimeHistory;
            if (hist.Count > 1)
            {
                float maxMs = MathF.Max(16.7f, hist.Max()); var pts = new List<(float x, float y)>();
                int n = Math.Min(hist.Count, 160); int start = hist.Count - n;
                for (int i = 0; i < n; i++) { float px = plot.X + 3f + (plot.W - 6f) * i / MathF.Max(1, n - 1); float py = plot.Bottom - 4f - MathUtil.Clamp01(hist[start + i] * 1000f / maxMs) * (plot.H - 8f); pts.Add((px, py)); }
                for (int i = 0; i + 1 < pts.Count; i++) p.Line(pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, t.Accent, 1.7f);
                float ms16 = plot.Bottom - 4f - MathUtil.Clamp01(16.7f / maxMs) * (plot.H - 8f);
                p.Label("16.7 ms", plot.Right - 52f, ms16 - 14f, 48f, t.TextDisabled, 11f, false, false, 2);
            }
            p.PopClip();
        }
        if (stats != null)
        {
            float tileY = oy + _statsY;
            float sw = (w - 3 * 8f) / 4f;
            var block = new UiRect(x, tileY, w, 96f);
            p.PushClip(block);
            void Tile(string label, string val, float sx, float sy, float tw2)
            {
                p.FillRect(new UiRect(sx, sy, tw2, 44f), t.PanelAlt, 6f);
                p.Label(label, sx + 9f, sy + 5f, tw2 - 16f, t.TextDim, small);
                p.Label(val, sx + 9f, sy + 21f, tw2 - 16f, t.Text, t.BaseFontSize, true);
            }
            Tile("DRAW CALLS", stats.DrawCalls.ToString(), block.X, block.Y, sw);
            Tile("TRIANGLES", stats.Triangles.ToString("N0"), block.X + sw + 8f, block.Y, sw);
            Tile("RENDERABLES", stats.RenderableObjects.ToString(), block.X + 2 * (sw + 8f), block.Y, sw);
            Tile("LOCAL LIGHTS", stats.LocalLights.ToString(), block.X + 3 * (sw + 8f), block.Y, sw);
            Tile("OPAQUE DRAWS", stats.OpaqueDraws.ToString(), block.X, block.Y + 52f, sw);
            Tile("TRANSPARENT", stats.TransparentDraws.ToString(), block.X + sw + 8f, block.Y + 52f, sw);
            Tile("SHADOW DRAWS", stats.ShadowDraws.ToString(), block.X + 2 * (sw + 8f), block.Y + 52f, sw);
            Tile("TILES", $"{stats.TilesX}×{stats.TilesY}", block.X + 3 * (sw + 8f), block.Y + 52f, sw);
            p.PopClip();
            string mem = $"CPU render {stats.CpuRenderMs:F2} ms · Graph CPU {stats.GraphCpuMs:F2} ms · Pooled RT {ar.PooledTextures} (reuse {ar.PoolReuses}) · Programs {App.Resources.Shaders.CachedProgramCount} · Textures {App.Resources.GetLoadedTextureCount} · Models {App.Resources.GetLoadedModelCount}";
            p.Label(mem, x, oy + _memY + 4f, w, t.TextDim, small, false, true);
        }
        else p.Label("No render data yet — open the Scene tab.", x, oy + _memY + 4f, w, t.TextDim, small + 1f);

        // RENDER GRAPH
        y = oy + _passesY - 26f;
        Section("RENDER GRAPH", "grid");
        var passes = ar?.Passes;
        if (passes != null)
        {
            float col1 = w * 0.46f, col2 = w * 0.18f, col3 = w * 0.36f;
            float hy = oy + _headerY;
            p.Label("PASS", x + 8f, hy + 2f, col1, t.TextDim, 11f, true);
            p.Label("GPU", x + col1, hy + 2f, col2, t.TextDim, 11f, true, false, 2);
            p.Label("RESOURCES (R / W)", x + col1 + col2 + 6f, hy + 2f, col3 - 6f, t.TextDim, 11f, true);
            var block = new UiRect(x, oy + _passesY, w, _passesH);
            p.PushClip(block);
            float maxMs = MathF.Max(0.05f, (float)passes.Max(pp => pp.GpuMilliseconds));
            float py = block.Y;
            foreach (var pp in passes)
            {
                var row = new UiRect(block.X, py, block.W, 26f);
                p.FillRect(row, pp.Culled ? t.PanelAlt.WithAlpha(0.35f) : t.PanelAlt, 4f);
                p.Circle(row.X + 12f, row.Center.Y, 3f, pp.Culled ? t.TextDisabled : (pp.SideEffect ? t.Warning : t.Accent));
                p.Label(pp.Name, row.X + 22f, CY(row.Center.Y, 13f, !pp.Culled), col1 - 28f, pp.Culled ? t.TextDisabled : t.Text, 13f, !pp.Culled);
                float bw = MathF.Max(0f, (col2 - 58f) * (pp.GpuMilliseconds > 0 ? (float)(pp.GpuMilliseconds / maxMs) : 0));
                p.FillRect(new UiRect(row.X + col1, row.Center.Y - 4f, col2 - 58f, 8f), t.InputBg, 4f);
                if (bw > 1f) p.FillRect(new UiRect(row.X + col1, row.Center.Y - 4f, bw, 8f), t.Accent, 4f);
                p.Label($"{pp.GpuMilliseconds:F2} ms", row.X + col1, CY(row.Center.Y, 12f, false, true), col2 - 6f, pp.GpuMilliseconds > 0 ? t.Text : t.TextDisabled, 12f, false, true, 2);
                string res = "R[" + string.Join(",", pp.Reads.Select(rd => rd[2..])) + "] → W[" + string.Join(",", pp.Writes.Select(wr => wr[2..])) + "]";
                p.Label(pp.Culled ? "(culled)" : res, row.X + col1 + col2 + 6f, CY(row.Center.Y, 11f, false, true), col3 - 6f, t.TextDim, 11f, false, true);
                py += 28f;
            }
            p.Label($"Graph execution: {ar.LastPassCount} passes · GPU total {ar.Stats.GpuTotalMs:F2} ms", block.X, py + 4f, block.W, t.TextDim, small, false, true);
            p.PopClip();
        }
        if (!string.IsNullOrEmpty(body.Name)) body.PublishRegion(body.Name, body.Bounds);
    }
}
