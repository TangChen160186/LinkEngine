using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.UI;

namespace LinkEngine.Editor;

public sealed class RenderingPanel
{
    private readonly EditorApplication _app;
    private float _scrollY;
    /// <summary>Shows the scene viewport stats when visible, otherwise the game viewport (e.g. while playing with the Game tab focused).</summary>
    private static RenderResult ActiveResult(EditorState st) => st.SceneResult ?? st.GameResult;
    private readonly string[] _qualityNames = { "Low", "Medium", "High", "Ultra", "Custom" };
    private readonly string[] _tonemapNames = { "None", "ACES", "Reinhard" };
    private readonly int[] _shadowSizes = { 1024, 2048, 4096 };
    private readonly string[] _shadowNames = { "1024", "2048", "4096" };
    private readonly int[] _tileSizes = { 16, 32 };

    public RenderingPanel(EditorApplication app) { _app = app; }

    private void Changed(bool presetCustom = true)
    {
        if (presetCustom) _app.State.RenderSettings.Quality = RenderQualityPreset.Custom;
        _app.State.SaveRenderSettings();
    }

    public void Draw(UiContext ui, RectF rect)
    {
        var st = _app.State; var s = st.RenderSettings; var t = st.Theme;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        float x = rect.X + 14, w = rect.W - 32, y = rect.Y + 12 - _scrollY;
        float contentH = 1260;
        ui.PushScroll("rendering", rect, contentH, ref _scrollY);
        // ================= Quality
        Section(ui, ref y, x, w, "QUALITY & OUTPUT", "shader");
        y += 4;
        float colW = (w - 10) * 0.5f;
        int qi = (int)s.Quality;
        ui.Label("Preset", x, y + 5, 64, t.TextDim, t.SmallFontSize + 1);
        int nqi = ui.Dropdown("rs_quality", new RectF(x + 62, y, colW - 62, 27), qi, _qualityNames, i => { if (i < 4) { s.ApplyPreset((RenderQualityPreset)i); st.SaveRenderSettings(); } });
        ui.Label("Tonemap", x + colW + 10, y + 5, 64, t.TextDim, t.SmallFontSize + 1);
        ui.Dropdown("rs_tonemap", new RectF(x + colW + 76, y, colW - 76, 27), (int)s.Tonemap, _tonemapNames, i => { s.Tonemap = (TonemapMode)i; Changed(); });
        y += 35;
        float rs = s.RenderScale; float nrs = ui.Slider("rs_scale", new RectF(x, y, colW, 26), "Render Scale", rs, 0.5f, 1.5f, "0.00"); if (MathF.Abs(nrs - rs) > 0.001f) { s.RenderScale = MathF.Round(nrs * 20) / 20f; Changed(); }
        float ex = s.Exposure; float nex = ui.Slider("rs_exposure", new RectF(x + colW + 10, y, colW, 26), "Exposure", ex, 0.3f, 2.5f, "0.00"); if (MathF.Abs(nex - ex) > 0.001f) { s.Exposure = MathF.Round(nex * 50) / 50f; Changed(); }
        y += 31;
        float ai = s.AmbientIntensity; float nai = ui.Slider("rs_ambient", new RectF(x, y, colW, 26), "Ambient", ai, 0f, 2f, "0.00"); if (MathF.Abs(nai - ai) > 0.001f) { s.AmbientIntensity = MathF.Round(nai * 50) / 50f; Changed(); }
        float sd = s.ShadowDistance; float nsd = ui.Slider("rs_shadowdist", new RectF(x + colW + 10, y, colW, 26), "Shadow Dist", sd, 8f, 60f, "0"); if (MathF.Abs(nsd - sd) > 0.001f) { s.ShadowDistance = MathF.Round(nsd); Changed(); }
        y += 34;
        float cx = x; float cy = y;
        void Chk(string id, string label, bool val, float width, Action<bool> set) { bool nv = ui.Checkbox(id, cx, cy, label, val); if (nv != val) set(nv); cx += width; }
        Chk("rs_hdr", "HDR", s.HDR, 72, v => { s.HDR = v; Changed(); });
        Chk("rs_sky", "Sky", s.Sky, 72, v => { s.Sky = v; Changed(); });
        Chk("rs_shadows", "Shadows", s.Shadows, 105, v => { s.Shadows = v; Changed(); });
        Chk("rs_grid", "Grid", s.Grid, 70, v => { s.Grid = v; Changed(); });
        if (cx + 110 > x + w) { cx = x; cy += 28; }
        Chk("rs_tilesov", "Light Tiles Overlay", s.LightComplexityOverlay, 175, v => { s.LightComplexityOverlay = v; Changed(false); });
        y = cy + 34;
        int si = Math.Max(0, Array.IndexOf(_shadowSizes, s.ShadowResolution));
        ui.Label("Shadow Map", x, y + 5, 88, t.TextDim, t.SmallFontSize + 1);
        ui.Dropdown("rs_shadowres", new RectF(x + 90, y, colW - 90, 27), si, _shadowNames, i => { s.ShadowResolution = _shadowSizes[Math.Clamp(i, 0, 2)]; Changed(); });
        ui.Label("Render target  " + (ActiveResult(st) != null ? $"{ActiveResult(st).Width} × {ActiveResult(st).Height}" : "—"), x + colW + 10, y + 6, colW, t.TextDim, t.SmallFontSize + 1, false, true);
        y += 42;
        // ================= Forward+
        Section(ui, ref y, x, w, "FORWARD+ LIGHT CULLING", "light");
        y += 4;
        bool local = s.LocalLights; bool nlocal = ui.Checkbox("rs_locallights", x, y, "Local Lights (Point / Spot)", local); if (nlocal != local) { s.LocalLights = nlocal; Changed(); }
        y += 30;
        int ti = s.TileSize >= 32 ? 1 : 0;
        ui.Label("Tile Size", x, y + 5, 66, t.TextDim, t.SmallFontSize + 1);
        ui.Dropdown("rs_tilesize", new RectF(x + 68, y, colW - 68, 27), ti, new[] { "16 × 16", "32 × 32" }, i => { s.TileSize = _tileSizes[Math.Clamp(i, 0, 1)]; Changed(); });
        int mlt = s.MaxLightsPerTile; int nmlt = ui.DragInt("rs_maxlights_tile", new RectF(x + colW + 10 + 100, y, colW - 100, 27), mlt, 0.5f, 4, 255);
        if (nmlt != mlt) { s.MaxLightsPerTile = nmlt; Changed(); }
        ui.Label("Max Lights / Tile", x + colW + 10, y + 5, 96, t.TextDim, t.SmallFontSize + 1);
        y += 33;
        int mll = s.MaxLocalLights; int nmll = ui.DragInt("rs_maxlocal", new RectF(x + 100, y, colW - 100, 27), mll, 0.5f, 0, 256);
        if (nmll != mll) { s.MaxLocalLights = nmll; Changed(); }
        ui.Label("Max Local Lights", x, y + 5, 96, t.TextDim, t.SmallFontSize + 1);
        ui.Label("Per-tile grid + light index list are generated by a compute pass each frame.", x + colW + 10, y + 5, colW, t.TextDim, t.SmallFontSize);
        y += 42;
        // ================= Performance monitor
        Section(ui, ref y, x, w, "PERFORMANCE MONITOR", "info");
        y += 6;
        var stats = ActiveResult(st)?.Stats;
        // fps + graph card
        var card = new RectF(x, y, w, 104);
        ui.Renderer.DrawRect(card.X, card.Y, card.W, card.H, t.InputBg, t.CornerRadius);
        ui.Renderer.DrawStroke(card.X + 0.5f, card.Y + 0.5f, card.W - 1, card.H - 1, t.Border, 1f, t.CornerRadius);
        ui.DrawText($"{_app.Fps:F0}", card.X + 14, card.Y + 10, _app.Fps >= 50 ? t.Success : (_app.Fps >= 30 ? t.Warning : t.Danger), 30f, true);
        ui.Label("FPS", card.X + 16 + ui.TextWidth($"{_app.Fps:F0}", 30f, true), card.Y + 26, 0, t.TextDim, 12f, true);
        ui.Label($"Frame  {(_app.FrameDelta * 1000f):F2} ms", card.X + 14, card.Y + 58, 150, t.Text, 13f, true, true);
        ui.Label($"GPU  {(stats?.GpuTotalMs ?? 0):F2} ms", card.X + 14, card.Y + 77, 150, t.TextDim, 13f, false, true);
        // sparkline
        var plot = new RectF(card.X + 170, card.Y + 12, card.W - 190, card.H - 24);
        ui.Renderer.DrawRect(plot.X, plot.Y, plot.W, plot.H, t.PanelBg, 5f);
        for (int i = 1; i < 4; i++) ui.Renderer.DrawRect(plot.X, plot.Y + plot.H * i / 4f, plot.W, 1, new Color4(1, 1, 1, 0.05f));
        var hist = _app.FrameTimeHistory;
        if (hist.Count > 1)
        {
            float maxMs = MathF.Max(16.7f, hist.Max()); var pts = new List<(float x, float y)>();
            int n = Math.Min(hist.Count, 160); int start = hist.Count - n;
            for (int i = 0; i < n; i++) { float px = plot.X + 3 + (plot.W - 6) * i / MathF.Max(1, n - 1); float py = plot.Bottom - 4 - MathUtil.Clamp01(hist[start + i] * 1000f / maxMs) * (plot.H - 8); pts.Add((px, py)); }
            for (int i = 0; i + 1 < pts.Count; i++) ui.Line(pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, t.Accent, 1.7f);
            float ms16 = plot.Bottom - 4 - MathUtil.Clamp01(16.7f / maxMs) * (plot.H - 8);
            ui.Label("16.7 ms", plot.Right - 52, ms16 - 14, 48, t.TextDisabled, 11f, false, false, 2);
        }
        y += card.H + 12;
        if (stats != null)
        {
            void Stat(string label, string val, float sx, float sy, float sw)
            {
                ui.Renderer.DrawRect(sx, sy, sw, 44, t.PanelAlt, 6f);
                ui.Label(label, sx + 9, sy + 5, sw - 16, t.TextDim, t.SmallFontSize);
                ui.Label(val, sx + 9, sy + 21, sw - 16, t.Text, t.BaseFontSize, true);
            }
            float sw = (w - 3 * 8) / 4f;
            Stat("DRAW CALLS", stats.DrawCalls.ToString(), x, y, sw);
            Stat("TRIANGLES", stats.Triangles.ToString("N0"), x + (sw + 8), y, sw);
            Stat("RENDERABLES", stats.RenderableObjects.ToString(), x + 2 * (sw + 8), y, sw);
            Stat("LOCAL LIGHTS", stats.LocalLights.ToString(), x + 3 * (sw + 8), y, sw);
            y += 52;
            Stat("OPAQUE DRAWS", stats.OpaqueDraws.ToString(), x, y, sw);
            Stat("TRANSPARENT", stats.TransparentDraws.ToString(), x + (sw + 8), y, sw);
            Stat("SHADOW DRAWS", stats.ShadowDraws.ToString(), x + 2 * (sw + 8), y, sw);
            Stat("TILES", $"{stats.TilesX}×{stats.TilesY}", x + 3 * (sw + 8), y, sw);
            y += 52;
            string mem = $"CPU render {stats.CpuRenderMs:F2} ms · Graph CPU {stats.GraphCpuMs:F2} ms · Pooled RT {ActiveResult(st).PooledTextures} (reuse {ActiveResult(st).PoolReuses}) · Programs {_app.Resources.Shaders.CachedProgramCount} · Textures {_app.Resources.GetLoadedTextureCount} · Models {_app.Resources.GetLoadedModelCount}";
            ui.Label(mem, x, y, w, t.TextDim, t.SmallFontSize, false, true); y += 24;
        }
        else { ui.Label("No render data yet — open the Scene tab.", x, y, w, t.TextDim, t.SmallFontSize + 1); y += 26; }
        y += 10;
        // ================= Render graph passes
        Section(ui, ref y, x, w, "RENDER GRAPH", "grid");
        y += 6;
        var passes = ActiveResult(st)?.Passes;
        if (passes != null)
        {
            float col1 = w * 0.46f, col2 = w * 0.18f, col3 = w * 0.36f;
            ui.Label("PASS", x + 8, y, col1, t.TextDim, 11f, true); ui.Label("GPU", x + col1, y, col2, t.TextDim, 11f, true, false, 2); ui.Label("RESOURCES (R / W)", x + col1 + col2 + 6, y, col3 - 6, t.TextDim, 11f, true);
            y += 20;
            double total = Math.Max(0.001, passes.Sum(p => p.GpuMilliseconds));
            float maxMs = MathF.Max(0.05f, (float)passes.Max(p => p.GpuMilliseconds));
            foreach (var p in passes)
            {
                var row = new RectF(x, y, w, 26);
                ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, p.Culled ? t.PanelAlt.WithAlpha(0.35f) : t.PanelAlt, 4f);
                ui.Circle(row.X + 12, row.Center.Y, 3f, p.Culled ? t.TextDisabled : (p.SideEffect ? t.Warning : t.Accent));
                ui.Label(p.Name, row.X + 22, row.Center.Y - 9, col1 - 28, p.Culled ? t.TextDisabled : t.Text, 13f, !p.Culled);
                // gpu time bar
                float bw = MathF.Max(0, (col2 - 58) * (p.GpuMilliseconds > 0 ? (float)(p.GpuMilliseconds / maxMs) : 0));
                ui.Renderer.DrawRect(row.X + col1, row.Center.Y - 4, col2 - 58, 8, t.InputBg, 4f);
                if (bw > 1) ui.Renderer.DrawRect(row.X + col1, row.Center.Y - 4, bw, 8, t.Accent, 4f);
                ui.Label($"{p.GpuMilliseconds:F2} ms", row.X + col1, row.Center.Y - 9, col2 - 6, p.GpuMilliseconds > 0 ? t.Text : t.TextDisabled, 12f, false, true, 2);
                string res = "R[" + string.Join(",", p.Reads.Select(r => r[2..])) + "] → W[" + string.Join(",", p.Writes.Select(r => r[2..])) + "]";
                ui.Label(p.Culled ? "(culled)" : res, row.X + col1 + col2 + 6, row.Center.Y - 9, col3 - 6, t.TextDim, 11f, false, true);
                if (row.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner)) ui.Tooltip($"{p.Name}: R {string.Join(", ", p.Reads)} | W {string.Join(", ", p.Writes)} | side-effect={p.SideEffect}");
                y += 28;
            }
            ui.Label($"Graph execution: {ActiveResult(st).LastPassCount} passes · GPU total {ActiveResult(st).Stats.GpuTotalMs:F2} ms", x, y + 2, w, t.TextDim, t.SmallFontSize, false, true); y += 26;
        }
        ui.PopScroll(ref _scrollY);
    }

    private void Section(UiContext ui, ref float y, float x, float w, string title, string icon)
    {
        var t = ui.Theme;
        ui.DrawIcon(icon, x, y + 2, 15, t.Accent);
        ui.Label(title, x + 22, y, w - 22, t.TextDim, 12.5f, true);
        ui.Renderer.DrawRect(x + 22 + ui.TextWidth(title, 12.5f, true) + 10, y + 10, MathF.Max(0, w - 32 - ui.TextWidth(title, 12.5f, true)), 1, t.Border);
        y += 26;
    }
}
