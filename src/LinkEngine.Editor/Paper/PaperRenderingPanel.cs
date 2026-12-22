using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>Paper Rendering panel: quality/Forward+ settings, live frame-time monitor and render graph pass timings.</summary>
public sealed class PaperRenderingPanel
{
    private readonly EditorApplication _app;
    private float _scrollY;
    private RectF _rect;
    private readonly string[] _qualityNames = { "Low", "Medium", "High", "Ultra", "Custom" };
    private readonly string[] _tonemapNames = { "None", "ACES", "Reinhard" };
    private readonly int[] _shadowSizes = { 1024, 2048, 4096 };
    private readonly string[] _shadowNames = { "1024", "2048", "4096" };
    private readonly int[] _tileSizes = { 16, 32 };

    public PaperRenderingPanel(EditorApplication app) { _app = app; }

    private static RenderResult ActiveResult(EditorState st) => st.SceneResult ?? st.GameResult;

    private void Changed(bool presetCustom = true)
    {
        if (presetCustom) _app.State.RenderSettings.Quality = RenderQualityPreset.Custom;
        _app.State.SaveRenderSettings();
    }

    public void Build(PaperUi ui)
    {
        var st = _app.State; var s = st.RenderSettings; var t = ui.Theme;
        var root = ui.Box("rendering.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) return;
            const float contentH = 1260f;
            float x = 14f, w = W - 32f;
            var sc = ui.Column("rendering.scroll").Name("rendering").Position(0, 0).Size(W, H).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
            using (sc.Enter())
            {
                ui.Box("rendering.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                float y = 12f;
                void Section(string title, string icon)
                {
                    ui.IconAt("sec.icon." + title, icon, x, y + 2f, 15f, t.Accent);
                    float tw = ui.TextWidth(title, 12.5f, true);
                    ui.TextAt("sec.title." + title, title, x + 22f, y, tw + 4f, t.TextDim, 12.5f, true);
                    ui.Box("sec.rule." + title).Position(x + 22f + tw + 10f, y + 10f).Size(MathF.Max(0f, w - 32f - tw), 1f).BackgroundColor(t.Border).IsNotInteractable();
                    y += 26f;
                }

                // ================= Quality & output
                Section("QUALITY & OUTPUT", "shader");
                y += 4f;
                float colW = (w - 10f) * 0.5f;
                int qi = (int)s.Quality;
                ui.TextAt("rs_l_preset", "Preset", x, y + 5f, 64f, t.TextDim, t.SmallFontSize + 1);
                ui.Dropdown("rs_quality", () => (int)s.Quality, i => { if (i < 4) { s.ApplyPreset((RenderQualityPreset)i); st.SaveRenderSettings(); } }, _qualityNames).Position(x + 62f, y).Size(colW - 62f, 27f);
                ui.TextAt("rs_l_tonemap", "Tonemap", x + colW + 10f, y + 5f, 64f, t.TextDim, t.SmallFontSize + 1);
                ui.Dropdown("rs_tonemap", () => (int)s.Tonemap, i => { s.Tonemap = (TonemapMode)i; Changed(); }, _tonemapNames).Position(x + colW + 76f, y).Size(colW - 76f, 27f);
                y += 35f;
                ui.Slider("rs_scale", () => s.RenderScale, v => { float nv = MathF.Round(v * 20f) / 20f; if (MathF.Abs(nv - s.RenderScale) > 0.001f) { s.RenderScale = nv; Changed(); } }, 0.5f, 1.5f, "0.00", "Render Scale").Position(x, y).Size(colW, 26f);
                ui.Slider("rs_exposure", () => s.Exposure, v => { float nv = MathF.Round(v * 50f) / 50f; if (MathF.Abs(nv - s.Exposure) > 0.001f) { s.Exposure = nv; Changed(); } }, 0.3f, 2.5f, "0.00", "Exposure").Position(x + colW + 10f, y).Size(colW, 26f);
                y += 31f;
                ui.Slider("rs_ambient", () => s.AmbientIntensity, v => { float nv = MathF.Round(v * 50f) / 50f; if (MathF.Abs(nv - s.AmbientIntensity) > 0.001f) { s.AmbientIntensity = nv; Changed(); } }, 0f, 2f, "0.00", "Ambient").Position(x, y).Size(colW, 26f);
                ui.Slider("rs_shadowdist", () => s.ShadowDistance, v => { float nv = MathF.Round(v); if (MathF.Abs(nv - s.ShadowDistance) > 0.001f) { s.ShadowDistance = nv; Changed(); } }, 8f, 60f, "0", "Shadow Dist").Position(x + colW + 10f, y).Size(colW, 26f);
                y += 34f;
                float cx = x, cy = y;
                void Chk(string id, string label, bool val, float width, Action<bool> set)
                {
                    ui.Checkbox(id, () => val, set, label, true).Position(cx, cy).Height(26f);
                    cx += width;
                }
                Chk("rs_hdr", "HDR", s.HDR, 72f, v => { s.HDR = v; Changed(); });
                Chk("rs_sky", "Sky", s.Sky, 72f, v => { s.Sky = v; Changed(); });
                Chk("rs_shadows", "Shadows", s.Shadows, 105f, v => { s.Shadows = v; Changed(); });
                Chk("rs_grid", "Grid", s.Grid, 70f, v => { s.Grid = v; Changed(); });
                if (cx + 110f > x + w) { cx = x; cy += 28f; }
                Chk("rs_tilesov", "Light Tiles Overlay", s.LightComplexityOverlay, 175f, v => { s.LightComplexityOverlay = v; Changed(false); });
                y = cy + 34f;
                int si = Math.Max(0, Array.IndexOf(_shadowSizes, s.ShadowResolution));
                ui.TextAt("rs_l_shadowres", "Shadow Map", x, y + 5f, 88f, t.TextDim, t.SmallFontSize + 1);
                ui.Dropdown("rs_shadowres", () => Math.Max(0, Array.IndexOf(_shadowSizes, s.ShadowResolution)), i => { s.ShadowResolution = _shadowSizes[Math.Clamp(i, 0, 2)]; Changed(); }, _shadowNames).Position(x + 90f, y).Size(colW - 90f, 27f);
                ui.TextAt("rs_rendertarget", "Render target  " + (ActiveResult(st) != null ? $"{ActiveResult(st).Width} × {ActiveResult(st).Height}" : "—"), x + colW + 10f, y + 6f, colW, t.TextDim, t.SmallFontSize + 1, false, true);
                y += 42f;

                // ================= Forward+ light culling
                Section("FORWARD+ LIGHT CULLING", "light");
                y += 4f;
                ui.Checkbox("rs_locallights", () => s.LocalLights, v => { s.LocalLights = v; Changed(); }, "Local Lights (Point / Spot)", true).Position(x, y).Height(26f);
                y += 30f;
                ui.TextAt("rs_l_tilesize", "Tile Size", x, y + 5f, 66f, t.TextDim, t.SmallFontSize + 1);
                ui.Dropdown("rs_tilesize", () => s.TileSize >= 32 ? 1 : 0, i => { s.TileSize = _tileSizes[Math.Clamp(i, 0, 1)]; Changed(); }, new[] { "16 × 16", "32 × 32" }).Position(x + 68f, y).Size(colW - 68f, 27f);
                ui.TextAt("rs_l_maxlights", "Max Lights / Tile", x + colW + 10f, y + 5f, 96f, t.TextDim, t.SmallFontSize + 1);
                ui.NumericField("rs_maxlights_tile", () => s.MaxLightsPerTile, v => { int nv = (int)MathF.Round(v); if (nv != s.MaxLightsPerTile) { s.MaxLightsPerTile = nv; Changed(); } }, 0.5f, 4, 255, "0").Position(x + colW + 10f + 100f, y).Size(colW - 100f, 27f);
                y += 33f;
                ui.TextAt("rs_l_maxlocal", "Max Local Lights", x, y + 5f, 96f, t.TextDim, t.SmallFontSize + 1);
                ui.NumericField("rs_maxlocal", () => s.MaxLocalLights, v => { int nv = (int)MathF.Round(v); if (nv != s.MaxLocalLights) { s.MaxLocalLights = nv; Changed(); } }, 0.5f, 0, 256, "0").Position(x + 100f, y).Size(colW - 100f, 27f);
                ui.TextAt("rs_l_gridnote", "Per-tile grid + light index list are generated by a compute pass each frame.", x + colW + 10f, y + 5f, colW, t.TextDim, t.SmallFontSize);
                y += 42f;

                // ================= Performance monitor
                Section("PERFORMANCE MONITOR", "info");
                y += 6f;
                var stats = ActiveResult(st)?.Stats;
                float cardY = y;
                ui.Box("rendering.perfcard").Position(x, cardY).Size(w, 104f).BackgroundColor(t.InputBg).Border(t.Border, 1f).Rounded(t.CornerRadius)
                    .Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        UiColor fpsCol = _app.Fps >= 50 ? t.Success : (_app.Fps >= 30 ? t.Warning : t.Danger);
                        Canvas.Text(ui, $"{_app.Fps:F0}", r.X + 14f, r.Y + 10f, fpsCol, 30f, true);
                        float fw = Canvas.TextWidth(ui, $"{_app.Fps:F0}", 30f, true);
                        Canvas.Text(ui, "FPS", r.X + 16f + fw, r.Y + 26f, t.TextDim, 12f, true);
                        Canvas.Label(ui, $"Frame  {(_app.FrameDelta * 1000f):F2} ms", r.X + 14f, r.Y + 58f, 150f, t.Text, 13f, true, true);
                        Canvas.Label(ui, $"GPU  {(stats?.GpuTotalMs ?? 0):F2} ms", r.X + 14f, r.Y + 77f, 150f, t.TextDim, 13f, false, true);
                        var plot = new RectF(r.X + 170f, r.Y + 12f, MathF.Max(20f, r.W - 190f), r.H - 24f);
                        Canvas.Rect(dl, plot.X, plot.Y, plot.W, plot.H, t.PanelBg, 5f);
                        for (int i = 1; i < 4; i++) Canvas.Rect(dl, plot.X, plot.Y + plot.H * i / 4f, plot.W, 1f, new UiColor(1, 1, 1, 0.05f));
                        var hist = _app.FrameTimeHistory;
                        if (hist.Count > 1)
                        {
                            float maxMs = MathF.Max(16.7f, hist.Max()); var pts = new List<(float x, float y)>();
                            int n = Math.Min(hist.Count, 160); int start = hist.Count - n;
                            for (int i = 0; i < n; i++) { float px = plot.X + 3f + (plot.W - 6f) * i / MathF.Max(1, n - 1); float py = plot.Bottom - 4f - MathUtil.Clamp01(hist[start + i] * 1000f / maxMs) * (plot.H - 8f); pts.Add((px, py)); }
                            for (int i = 0; i + 1 < pts.Count; i++) Canvas.Line(dl, pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, t.Accent, 1.7f);
                            float ms16 = plot.Bottom - 4f - MathUtil.Clamp01(16.7f / maxMs) * (plot.H - 8f);
                            Canvas.Label(ui, "16.7 ms", plot.Right - 52f, ms16 - 14f, 48f, t.TextDisabled, 11f, false, false, 2);
                        }
                        dl.PopClip();
                    });
                y += 104f + 12f;
                if (stats != null)
                {
                    // 2 rows x 4 stat tiles
                    float tileY = y;
                    float sw = (w - 3 * 8f) / 4f;
                    ui.Box("rendering.stats").Position(x, tileY).Size(w, 96f).Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        void Tile(string label, string val, float sx, float sy, float tw2)
                        {
                            Canvas.Rect(dl, sx, sy, tw2, 44f, t.PanelAlt, 6f);
                            Canvas.Label(ui, label, sx + 9f, sy + 5f, tw2 - 16f, t.TextDim, t.SmallFontSize);
                            Canvas.Label(ui, val, sx + 9f, sy + 21f, tw2 - 16f, t.Text, t.BaseFontSize, true);
                        }
                        Tile("DRAW CALLS", stats.DrawCalls.ToString(), r.X, r.Y, sw);
                        Tile("TRIANGLES", stats.Triangles.ToString("N0"), r.X + sw + 8f, r.Y, sw);
                        Tile("RENDERABLES", stats.RenderableObjects.ToString(), r.X + 2 * (sw + 8f), r.Y, sw);
                        Tile("LOCAL LIGHTS", stats.LocalLights.ToString(), r.X + 3 * (sw + 8f), r.Y, sw);
                        Tile("OPAQUE DRAWS", stats.OpaqueDraws.ToString(), r.X, r.Y + 52f, sw);
                        Tile("TRANSPARENT", stats.TransparentDraws.ToString(), r.X + sw + 8f, r.Y + 52f, sw);
                        Tile("SHADOW DRAWS", stats.ShadowDraws.ToString(), r.X + 2 * (sw + 8f), r.Y + 52f, sw);
                        Tile("TILES", $"{stats.TilesX}×{stats.TilesY}", r.X + 3 * (sw + 8f), r.Y + 52f, sw);
                        dl.PopClip();
                    });
                    y += 104f;
                    string mem = $"CPU render {stats.CpuRenderMs:F2} ms · Graph CPU {stats.GraphCpuMs:F2} ms · Pooled RT {ActiveResult(st).PooledTextures} (reuse {ActiveResult(st).PoolReuses}) · Programs {_app.Resources.Shaders.CachedProgramCount} · Textures {_app.Resources.GetLoadedTextureCount} · Models {_app.Resources.GetLoadedModelCount}";
                    ui.TextAt("rendering.mem", mem, x, y, w, t.TextDim, t.SmallFontSize, false, true); y += 24f;
                }
                else { ui.TextAt("rendering.nodata", "No render data yet — open the Scene tab.", x, y, w, t.TextDim, t.SmallFontSize + 1); y += 26f; }
                y += 10f;

                // ================= Render graph passes
                Section("RENDER GRAPH", "grid");
                y += 6f;
                var passes = ActiveResult(st)?.Passes;
                if (passes != null)
                {
                    float col1 = w * 0.46f, col2 = w * 0.18f, col3 = w * 0.36f;
                    ui.TextAt("rg_h_pass", "PASS", x + 8f, y, col1, t.TextDim, 11f, true);
                    ui.TextAt("rg_h_gpu", "GPU", x + col1, y, col2, t.TextDim, 11f, true, false, 2);
                    ui.TextAt("rg_h_res", "RESOURCES (R / W)", x + col1 + col2 + 6f, y, col3 - 6f, t.TextDim, 11f, true);
                    y += 20f;
                    var result = ActiveResult(st);
                    float passesY = y;
                    float passesH = passes.Count * 28f + 30f;
                    ui.Box("rendering.passes").Position(x, passesY).Size(w, passesH).Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        double total = Math.Max(0.001, passes.Sum(p => p.GpuMilliseconds));
                        float maxMs = MathF.Max(0.05f, (float)passes.Max(p => p.GpuMilliseconds));
                        float py = r.Y;
                        foreach (var p in passes)
                        {
                            var row = new RectF(r.X, py, r.W, 26f);
                            Canvas.Rect(dl, row.X, row.Y, row.W, row.H, p.Culled ? t.PanelAlt.WithAlpha(0.35f) : t.PanelAlt, 4f);
                            Canvas.Circle(dl, row.X + 12f, row.Center.Y, 3f, p.Culled ? t.TextDisabled : (p.SideEffect ? t.Warning : t.Accent));
                            Canvas.Label(ui, p.Name, row.X + 22f, row.Center.Y - 9f, col1 - 28f, p.Culled ? t.TextDisabled : t.Text, 13f, !p.Culled);
                            float bw = MathF.Max(0f, (col2 - 58f) * (p.GpuMilliseconds > 0 ? (float)(p.GpuMilliseconds / maxMs) : 0));
                            Canvas.Rect(dl, row.X + col1, row.Center.Y - 4f, col2 - 58f, 8f, t.InputBg, 4f);
                            if (bw > 1f) Canvas.Rect(dl, row.X + col1, row.Center.Y - 4f, bw, 8f, t.Accent, 4f);
                            Canvas.Label(ui, $"{p.GpuMilliseconds:F2} ms", row.X + col1, row.Center.Y - 9f, col2 - 6f, p.GpuMilliseconds > 0 ? t.Text : t.TextDisabled, 12f, false, true, 2);
                            string res = "R[" + string.Join(",", p.Reads.Select(rd => rd[2..])) + "] → W[" + string.Join(",", p.Writes.Select(wr => wr[2..])) + "]";
                            Canvas.Label(ui, p.Culled ? "(culled)" : res, row.X + col1 + col2 + 6f, row.Center.Y - 9f, col3 - 6f, t.TextDim, 11f, false, true);
                            py += 28f;
                        }
                        Canvas.Label(ui, $"Graph execution: {result.LastPassCount} passes · GPU total {result.Stats.GpuTotalMs:F2} ms", r.X, py + 2f, r.W, t.TextDim, t.SmallFontSize, false, true);
                        dl.PopClip();
                    });
                    y = passesY + passesH;
                }
            }
        }
    }
}
