using Color4 = LinkEngine.UI.Core.UiColor;
using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Scene;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Scene view (Unity-style): click / Ctrl-click / Shift-click picking, transform gizmos (Move, Rotate, Scale and the
/// combined Transform tool) with hover highlighting and incremental snapping, a silhouette selection outline instead
/// of a bounding wire box. Camera/light icons stay visible and pickable at all times, while their range visuals
/// (frustums, light ranges, colliders) only appear for selected objects, which can then be edited with the gizmo.
/// The Scene view toolbar is a Unity-style docked row above the viewport (tools, Local/Global, Snap, Gizmos, Grid,
/// light overlay and Stats); the viewport itself only carries lightweight HUD overlays (camera info top-left,
/// orientation gizmo top-right, Statistics panel below it). Also hosts the Game view.
/// </summary>
public sealed class PaperScenePanel
{
    private readonly EditorApplication _app;
    private RectF _sceneViewport, _gameViewport;
    private bool _showGizmos = true, _showStats = true;
    // camera navigation
    private bool _lookDrag, _orbitDrag, _panDrag;
    private Vector2 _lastMouse;
    private const float SceneToolbarH = 36f;

    // ---- transform gizmo state
    private enum GizmoHandle { None, MoveAxis, MovePlane, RotateAxis, RotateView, ScaleAxis, ScaleUniform }
    private struct StartXf { public GameObject Go; public Vector3 Pos; public Quaternion Rot; public Vector3 Scale; }
    private bool _gizmoDragging;
    private GizmoHandle _dragHandle = GizmoHandle.None; private int _dragAxis = -1; private TransformTool _gizmoTool;
    private Vector3 _gizmoOrigin, _gizmoAxisDir, _gizmoStartVec, _gizmoPlaneNormal, _gizmoStartHit;
    private float _gizmoStartT, _gizmoHandleLen, _gizmoStartDist;
    private Vector2 _gizmoOriginScreen;
    private List<StartXf> _gizmoStarts = new();
    private GizmoHandle _hoverHandle = GizmoHandle.None; private int _hoverAxis = -1;

    // ---- selection outline (mesh silhouette) edge cache
    private sealed class MeshEdges { public int Count; public int[] A, B, T0, T1; }
    private readonly Dictionary<MeshData, MeshEdges> _meshEdges = new();

    private RectF _rect;
    private bool _snapOpen; private RectF _snapAnchorWorld;

    public PaperScenePanel(EditorApplication app) { _app = app; }

    private RectF ToWorld(RectF local) => new(_rect.X + local.X, _rect.Y + local.Y, local.W, local.H);

    // ================================================================ Scene view (Paper panel: toolbar elements + viewport canvas)
    public void BuildScene(PaperUi ui)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        st.SceneViewVisible = true; st.SceneViewActiveTab = true;
        var root = ui.Box("scene.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) { BuildSnapPopup(ui); return; }
            var lm = new Vector2(ui.PointerPosition.X - _rect.X, ui.PointerPosition.Y - _rect.Y);
            // ---- Unity-style Scene toolbar: a docked row above the viewport (never overlays the 3D scene)
            const float tbh = SceneToolbarH; var bar = new RectF(0, 0, W, tbh);
            ui.Box("sc_toolbar").Name("sc_toolbar").Position(0, 0).Size(W, tbh).BackgroundColor(t.PanelAlt)
                .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).IsNotInteractable();
            BuildSceneToolbar(ui, bar, lm);
            // ---- 3D viewport fills the rest of the panel
            var area = new RectF(0, bar.Bottom, W, MathF.Max(1f, H - tbh));
            var viewport = ui.Box("viewport.scene").Name("viewport.scene").Position(area.X, area.Y).Size(area.W, area.H).Clip();
            viewport.OnPostLayout(r => { _sceneViewport = r; st.SceneViewRect = r; });
            int vid = viewport.ElementId;
            viewport.Draw((dl, r) => DrawSceneViewport(ui, r, vid));
        }
        BuildSnapPopup(ui);
    }

    private void DrawSceneViewport(PaperUi ui, RectF area, int viewportId)
    {
        var app = _app; var st = app.State; var t = ui.Theme; var dl = ui.DrawList;
        dl.PushClip(area);
        Canvas.Rect(dl, area.X, area.Y, area.W, area.H, Color4.FromHex("#0B0F14"));
        var result = st.SceneResult;
        if (result != null && result.HasScene && result.Width > 0) Canvas.Texture(dl, result.OutputTextureId, area.X, area.Y, area.W, area.H, flipY: true);
        else { Canvas.Label(ui, "Rendering scene…", area.X, area.Y + area.H * 0.5f - 10, area.W, t.TextDim, t.BaseFontSize, false, false, 1); dl.PopClip(); return; }
        float aspect = area.W / MathF.Max(1f, area.H);
        var camInfo = st.SceneCamera.ToInfo(aspect);
        var input = new CanvasInput(ui); var mouse = input.Mouse;
        bool blocked = ui.HasBackdrop;
        bool overStats = _showStats && StatsOverlayRect(area).Contains(mouse);
        bool hovered = area.Contains(mouse) && !blocked && !overStats && ui.IsElementHovered(viewportId);
        // ---- camera navigation (RMB fly, Alt+LMB orbit, MMB pan, wheel zoom, tool hotkeys)
        HandleNavigation(ui, area, hovered);
        // ---- light complexity overlay (heat map over tiles)
        if (st.RenderSettings.LightComplexityOverlay) DrawLightTiles(ui, area);
        // ---- selected-only gizmo visuals first (ranges/frustums/colliders sit under the actor icons)
        if (_showGizmos) { DrawSelectionVisuals(ui, area, camInfo); DrawActorIcons(ui, camInfo, area); }
        // ---- picking + transform gizmo input (always active: a click selects even with nothing selected)
        HandleSceneInput(ui, area, camInfo, hovered);
        // ---- transform gizmo (drawn after input so hover / drag highlights are current)
        if (_showGizmos && st.Selection.Count > 0 && st.Tool != TransformTool.View && !_lookDrag && !_orbitDrag && !_panDrag)
            DrawTransformGizmo(ui, area, camInfo);
        // ---- in-viewport HUD (camera info, Statistics overlay, orientation gizmo, light legend)
        DrawHud(ui, area, camInfo);
        dl.PopClip();
    }

    // ================================================================ Scene toolbar (docked above the viewport)
    private void BuildSceneToolbar(PaperUi ui, RectF bar, Vector2 lm)
    {
        var st = _app.State; var t = ui.Theme; float cy = bar.Center.Y; float bx = bar.X + 8f;
        int sepIndex = 0;
        void Sep(float x) => ui.Box("sc_tb_sep", sepIndex++).Position(x, cy - 12f).Size(1f, 24f).BackgroundColor(t.Border.WithAlpha(0.9f)).IsNotInteractable();
        var tools = new (TransformTool tool, string icon, string tip)[]
        {
            (TransformTool.View, "hand", "View tool (Q)"),
            (TransformTool.Move, "move", "Move tool (W)"),
            (TransformTool.Rotate, "rotate", "Rotate tool (E)"),
            (TransformTool.Scale, "scale", "Scale tool (R)"),
            (TransformTool.Transform, "transform", "Transform tool (Y) — move, rotate and scale together"),
        };
        foreach (var (tool, icon, tip) in tools)
        {
            var capturedTool = tool;
            Eui.IconButtonAt(ui, "sc_tool_" + tool, new RectF(bx, cy - 13, 28, 26), icon, () => st.Tool = capturedTool, st.Tool == tool, true, null, 15f, tip);
            bx += 30f;
        }
        bx += 2f; Sep(bx); bx += 9f;
        var spaceRect = new RectF(bx, cy - 13, 62, 26);
        var sb = ui.Box("sc_space").Name("sc_space").Position(spaceRect.X, spaceRect.Y).Size(spaceRect.W, spaceRect.H).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(st.LocalSpace ? t.AccentSoft : t.ButtonBg).Border(st.LocalSpace ? t.Accent : t.Border, 1f)
            .Hovered.BackgroundColor(st.LocalSpace ? t.AccentSoft : t.ButtonHover).End()
            .Tooltip(st.LocalSpace ? "Transform space: Local (object axes) — click to switch to Global" : "Transform space: Global (world axes) — click to switch to Local")
            .OnClick(() => st.LocalSpace = !st.LocalSpace);
        sb.Draw((dl, r) =>
        {
            dl.PushClip(r);
            ui.DrawIcon("local", r.X + 8f, r.Center.Y - 7f, 14f, st.LocalSpace ? t.Accent : t.Text);
            Canvas.Label(ui, st.LocalSpace ? "Local" : "Global", r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 30f, t.Text, 13f);
            dl.PopClip();
        });
        bx += 68f;
        Eui.IconButtonAt(ui, "sc_snap", new RectF(bx, cy - 13, 28, 26), "snap", () => st.SnapEnabled = !st.SnapEnabled, st.SnapEnabled, true, st.SnapEnabled ? t.Accent : null, 15f,
            $"Snap increment: move {st.MoveSnap:0.##} · rotate {st.RotateSnap:0.#}° · scale {st.ScaleSnap:0.##}");
        bx += 30f;
        // snap increment read-out: shows the current Move / Rotate / Scale snap sizes; click opens the settings popup
        string snapTxt = $"{st.MoveSnap:0.##} · {st.RotateSnap:0.#}° · {st.ScaleSnap:0.##}";
        float snapW = MathF.Max(86f, ui.TextWidth(snapTxt, 11f, false, true) + 28f);
        var snapBox = new RectF(bx, cy - 13, snapW, 26);
        bool snapHover = lm.X >= snapBox.X && lm.X <= snapBox.Right && lm.Y >= snapBox.Y && lm.Y <= snapBox.Bottom && !ui.HasBackdrop;
        var snapEl = ui.Box("sc_snap_settings").Name("sc_snap_settings").Position(snapBox.X, snapBox.Y).Size(snapBox.W, snapBox.H).Rounded(5f)
            .BackgroundColor(snapHover ? t.ButtonHover : t.InputBg).Border(snapHover ? t.BorderStrong : t.InputBorder, 1f)
            .Tooltip($"Snap increments — Move {st.MoveSnap:0.##} m · Rotate {st.RotateSnap:0.#}° · Scale {st.ScaleSnap:0.##} (click to edit)")
            .OnClick(() => { _snapOpen = true; _snapAnchorWorld = ToWorld(snapBox); });
        snapEl.Draw((dl, r) =>
        {
            dl.PushClip(r);
            Canvas.Label(ui, snapTxt, r.X + 8f, Canvas.CenterY(ui, cy, 11f, false, true), r.W - 24f, t.Text, 11f, false, true);
            ui.DrawIcon("chevron-down", r.Right - 17f, cy - 6f, 12f, t.TextDim);
            dl.PopClip();
        });
        bx += snapW + 4f;
        Sep(bx); bx += 9f;
        Eui.IconButtonAt(ui, "sc_gizmos", new RectF(bx, cy - 13, 28, 26), "component", () => _showGizmos = !_showGizmos, _showGizmos, true, null, 15f, "Toggle scene gizmos (icons, ranges, colliders, outline)"); bx += 30f;
        Eui.IconButtonAt(ui, "sc_grid", new RectF(bx, cy - 13, 28, 26), "grid", () => { st.RenderSettings.Grid = !st.RenderSettings.Grid; st.SaveRenderSettings(); }, st.RenderSettings.Grid, true, null, 15f, "Toggle grid (Forward+ Gizmos.Grid pass)"); bx += 30f;
        Eui.IconButtonAt(ui, "sc_tiles", new RectF(bx, cy - 13, 28, 26), "light", () => { st.RenderSettings.LightComplexityOverlay = !st.RenderSettings.LightComplexityOverlay; st.SaveRenderSettings(); }, st.RenderSettings.LightComplexityOverlay, true, null, 15f, "Forward+ light complexity overlay"); bx += 30f;
        // right side: Unity-style Stats toggle for the in-viewport Statistics panel + camera info (FOV / position)
        var statsBtn = new RectF(bar.Right - 8f - 82f, cy - 13f, 82f, 26f);
        Eui.ButtonAt(ui, "sc_stats_toggle", statsBtn, "Stats", () => _showStats = !_showStats, ButtonVariant.Default, "stats",
            _showStats ? "Hide the Statistics panel" : "Show the Statistics panel (Unity-style Stats overlay)");
        string camTxt = $"FOV {st.SceneCamera.FieldOfView:F0}° · {st.SceneCamera.Position.X:F1}, {st.SceneCamera.Position.Y:F1}, {st.SceneCamera.Position.Z:F1}";
        float camW = ui.TextWidth(camTxt, 11.5f, false, true) + 18f;
        float camX = statsBtn.X - 12f - camW;
        if (camX > bx + 8f)
        {
            var camRect = new RectF(camX, cy - 10f, camW, 20f);
            var camEl = ui.Box("scene.cam_info").Name("scene.cam_info").Position(camRect.X, camRect.Y).Size(camRect.W, camRect.H)
                .Tooltip("Scene camera — FOV, position X/Y/Z · RMB fly, Alt+LMB orbit, MMB pan, wheel zoom, F focus");
            camEl.Draw((dl, r) =>
            {
                dl.PushClip(r);
                ui.DrawIcon("camera", r.X, r.Center.Y - 7f, 14f, t.TextDim);
                Canvas.Label(ui, camTxt, r.X + 18f, Canvas.CenterY(ui, r.Center.Y, 11.5f, false, true), r.W - 18f, t.TextDim, 11.5f, false, true);
                dl.PopClip();
            });
            if (st.IsPlaying)
            {
                string ptxt = st.PlayState == PlayState.Paused ? "PAUSED" : "PLAYING";
                float pw = ui.TextWidth(ptxt, 10.5f, true) + 14f;
                var pr = new RectF(camRect.X - 8f - pw, cy - 9f, pw, 18f);
                if (pr.X > bx + 4f)
                {
                    ui.Box("scene.play_badge").Position(pr.X, pr.Y).Size(pr.W, pr.H).Rounded(4f)
                        .BackgroundColor((st.PlayState == PlayState.Paused ? t.Warning : t.Success).WithAlpha(0.9f))
                        .Text(ptxt).FontSize(10.5f).Bold().TextColor(Color4.White).Alignment(UiTextAlignment.Center).IsNotInteractable();
                }
            }
        }
    }

    private void BuildSnapPopup(PaperUi ui)
    {
        if (!_snapOpen) return;
        var st = _app.State; var t = ui.Theme;
        const float w = 264f, h = 148f;
        float x = Math.Clamp(_snapAnchorWorld.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = _snapAnchorWorld.Bottom + 4f; if (y + h > ui.Height - 4f) y = MathF.Max(4f, _snapAnchorWorld.Y - 4f - h);
        ui.Backdrop("sc_snap.backdrop", () => _snapOpen = false);
        using (ui.PopupPanel("sc_snap.popup", x, y, w).Name("popup.root").Height(h).Enter())
        {
            float px = 12f, py = 10f, cw = w - 24f;
            ui.TextAt("sc_snap.title", "Snap increments", px, py, cw, t.Text, 11.5f, true, true);
            py += 22f;
            void NumRow(string label, string id, float value, float speed, float min, float max, string fmt, Action<float> set)
            {
                ui.TextAt(id + "_lbl", label, px, py + 4f, 84f, t.TextDim, 12f);
                ui.NumericField(id, () => value, v => { float nv = Math.Clamp(v, min, max); if (MathF.Abs(nv - value) > 1e-6f) set(nv); }, speed, min, max, fmt)
                    .Position(px + 88f, py).Size(cw - 88f, 24f);
                py += 30f;
            }
            NumRow("Move (m)", "snap_move", st.MoveSnap, 0.01f, 0.01f, 100f, "0.###", v => st.MoveSnap = v);
            NumRow("Rotate (°)", "snap_rotate", st.RotateSnap, 0.5f, 1f, 90f, "0.#", v => st.RotateSnap = v);
            NumRow("Scale", "snap_scale", st.ScaleSnap, 0.01f, 0.01f, 10f, "0.##", v => st.ScaleSnap = v);
            ui.TextAt("sc_snap.note", "Applies to gizmo drags while Snap is on", px, py + 2f, cw, t.TextDim, 10.5f, false, true);
        }
        if (ui.IsKeyPressed(UiKey.Escape)) _snapOpen = false;
    }

    // ================================================================ statistics overlay
    private const float StatsW = 252f, StatsH = 202f;

    private RectF StatsOverlayRect(RectF area)
    {
        float w = MathF.Min(StatsW, MathF.Max(150f, area.W - 24f));
        // Unity-style Statistics panel sits at the far left of the Scene viewport (top-left corner)
        return new RectF(area.X + 12f, area.Y + 12f, w, StatsH);
    }

    /// <summary>Unity-style Statistics overlay: FPS/frame time, draw calls, triangles, passes... drawn in the Scene view.</summary>
    private void DrawStatsOverlay(PaperUi ui, RectF area)
    {
        var app = _app; var t = ui.Theme; var sr = app.State.SceneResult?.Stats; if (sr == null) return;
        var r = StatsOverlayRect(area);
        ui.PublishNamedRect("sc_stats", r);
        ui.DrawList.DrawRect(r.X, r.Y, r.W, r.H, t.PopupBg.WithAlpha(0.82f), 7f);
        ui.DrawList.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1f, r.H - 1f, t.Border.WithAlpha(0.75f), 1f, 7f);
        float x = r.X + 10f, y = r.Y + 8f, cw = r.W - 20f;
        Canvas.Label(ui, "Statistics", x, y, cw, t.Text, 11.5f, true, true);
        y += 17f;
        void Row(string key, string val, Color4? vc = null)
        {
            Canvas.Label(ui, key, x, y, cw, t.TextDim, 10.8f, false, true);
            Canvas.Label(ui, val, x, y, cw, vc ?? t.Text, 10.8f, false, true, 2);
            y += 15f;
        }
        float ms = app.Fps > 1f ? 1000f / app.Fps : 0f;
        Row("FPS", $"{app.Fps:F0}  ({ms:F1} ms)", t.Success);
        Row("Screen", $"{sr.InternalWidth} × {sr.InternalHeight}");
        Row("Draw calls", sr.DrawCalls.ToString());
        Row("Triangles", sr.Triangles.ToString("N0"));
        Row("Opaque / Transparent", $"{sr.OpaqueDraws} / {sr.TransparentDraws}");
        Row("Shadow casters", sr.ShadowDraws.ToString());
        Row("Local lights", sr.LocalLights.ToString());
        Row("GPU", $"{sr.GpuTotalMs:F2} ms");
        y += 4f;
        Canvas.Label(ui, "Passes", x, y, cw, t.TextDim, 10.5f, false, true); y += 13f;
        foreach (var line in new[] { "Forward+  Shadow → Depth →", "Light Cull → Sky → Opaque →", "Transparent → Tonemap" })
        { Canvas.Label(ui, line, x, y, cw, t.TextDim, 10.3f, false, true); y += 12.5f; }
    }

    private void DrawViewportBackground(PaperUi ui, RectF area)
    {
        ui.DrawList.DrawRect(area.X, area.Y, area.W, area.H, Color4.FromHex("#0B0F14"));
    }

    private void HandleNavigation(PaperUi ui, RectF area, bool hovered)
    {
        var st = _app.State; var cam = st.SceneCamera; var input = new CanvasInput(ui); float dt = _app.FrameDelta;
        if (!_lookDrag && !_orbitDrag && !_panDrag && hovered)
        {
            if (input.RightPressed && !input.Alt) { _lookDrag = true; _lastMouse = input.Mouse; }
            else if (input.LeftPressed && input.Alt) { _orbitDrag = true; _lastMouse = input.Mouse; }
            else if (input.MiddlePressed) { _panDrag = true; _lastMouse = input.Mouse; }
        }
        if (_lookDrag)
        {
            if (!input.RightDown) _lookDrag = false;
            else
            {
                float dx = input.Mouse.X - _lastMouse.X, dy = input.Mouse.Y - _lastMouse.Y; _lastMouse = input.Mouse;
                cam.YawDegrees -= dx * 0.16f; cam.PitchDegrees = Math.Clamp(cam.PitchDegrees - dy * 0.16f, -88f, 88f);
                // WASD/QE fly
                float speed = MathF.Max(1.5f, cam.FocusDistance * 0.55f) * (input.Shift ? 3.2f : 1f) * dt;
                Vector3 move = Vector3.Zero;
                if (input.KeyDown(Key.W)) move += cam.Forward; if (input.KeyDown(Key.S)) move -= cam.Forward;
                if (input.KeyDown(Key.D)) move += cam.Right; if (input.KeyDown(Key.A)) move -= cam.Right;
                if (input.KeyDown(Key.E)) move += Vector3.UnitY; if (input.KeyDown(Key.Q)) move -= Vector3.UnitY;
                if (move.LengthSquared() > 0.0001f) cam.Position += Vector3.Normalize(move) * speed;
                cam.FocusPoint = cam.Position + cam.Forward * cam.FocusDistance;
                st.Hint($"Scene camera  pos ({cam.Position.X:F1}, {cam.Position.Y:F1}, {cam.Position.Z:F1})");
            }
        }
        else if (_orbitDrag)
        {
            if (!input.LeftDown) _orbitDrag = false;
            else
            {
                float dx = input.Mouse.X - _lastMouse.X, dy = input.Mouse.Y - _lastMouse.Y; _lastMouse = input.Mouse;
                cam.YawDegrees -= dx * 0.22f; cam.PitchDegrees = Math.Clamp(cam.PitchDegrees - dy * 0.22f, -86f, 86f);
                float dist = Vector3.Distance(cam.Position, cam.FocusPoint); dist = Math.Clamp(dist, 0.3f, 300f);
                cam.Position = cam.FocusPoint - cam.Forward * dist; cam.FocusDistance = dist;
            }
        }
        else if (_panDrag)
        {
            if (!input.MiddleDown) _panDrag = false;
            else
            {
                float dx = input.Mouse.X - _lastMouse.X, dy = input.Mouse.Y - _lastMouse.Y; _lastMouse = input.Mouse;
                float scale = MathF.Max(0.5f, cam.FocusDistance) * 0.0016f;
                var delta = -cam.Right * dx * scale + cam.Up * dy * scale;
                cam.Position += delta; cam.FocusPoint += delta;
            }
        }
        if (hovered && input.Scroll.Y != 0 && !_gizmoDragging)
        {
            float step = input.Scroll.Y * MathF.Max(0.35f, cam.FocusDistance * 0.12f);
            cam.Position += cam.Forward * step; cam.FocusPoint = cam.Position + cam.Forward * MathF.Max(0.2f, cam.FocusDistance);
        }
        // tool hotkeys when hovering the viewport and not editing text/popups
        if (hovered && !input.Ctrl && !input.Alt && !ui.IsEditing && !_lookDrag && !_orbitDrag && !_panDrag)
        {
            if (input.KeyPressed(Key.Q)) st.Tool = TransformTool.View;
            else if (input.KeyPressed(Key.W)) st.Tool = TransformTool.Move;
            else if (input.KeyPressed(Key.E)) st.Tool = TransformTool.Rotate;
            else if (input.KeyPressed(Key.R)) st.Tool = TransformTool.Scale;
            else if (input.KeyPressed(Key.Y)) st.Tool = TransformTool.Transform;
            else if (input.KeyPressed(Key.F) && st.SelectedObject != null) st.FocusObjectRequested?.Invoke(st.SelectedObject);
        }
    }

    // ================================================================ projection helpers
    private static bool Project(RenderCameraInfo cam, RectF area, Vector3 world, out Vector2 screen, out float depth)
    {
        if (cam.WorldToViewport(world, area.W, area.H, out var local, out depth)) { screen = new Vector2(area.X + local.X, area.Y + local.Y); return true; }
        screen = default; return false;
    }
    private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a; float len2 = ab.LengthSquared(); if (len2 < 1e-6f) return (p - a).Length();
        float t = MathUtil.Clamp01(Vector2.Dot(p - a, ab) / len2); return (p - (a + ab * t)).Length();
    }
    private static Color4 AxisColor(int axis, bool highlight = false) => highlight ? Color4.FromHex("#FFE066") : axis == 0 ? Color4.FromHex("#F2645A") : axis == 1 ? Color4.FromHex("#63D471") : Color4.FromHex("#4F9BFF");
    private static string AxisName(int axis) => axis == 0 ? "X" : axis == 1 ? "Y" : "Z";
    private static void GetBasis(Vector3 axis, out Vector3 u, out Vector3 v)
    {
        var helper = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        u = MathUtil.SafeNormalize(Vector3.Cross(axis, helper)); v = Vector3.Cross(axis, u);
    }
    private static Vector2 Perp(Vector2 v) => new(-v.Y, v.X);

    private float GizmoHandleLength(RenderCameraInfo cam, Vector3 origin, RectF area)
    {
        float dist = MathF.Max(0.5f, Vector3.Dot(origin - cam.Position, cam.ForwardWorld));
        float worldPerPixel = 2f * dist * MathF.Tan(cam.FieldOfView * 0.5f * MathUtil.Deg2Rad) / MathF.Max(1f, area.H);
        return worldPerPixel * 86f;
    }

    private void GetGizmoAxes(out Vector3 ax, out Vector3 ay, out Vector3 az)
    {
        var st = _app.State; var go = st.SelectedObject;
        if (st.LocalSpace && go != null) { ax = go.Transform.Right; ay = go.Transform.Up; az = go.Transform.Forward; }
        else { ax = Vector3.UnitX; ay = Vector3.UnitY; az = Vector3.UnitZ; }
    }

    private bool RayLineT(RenderCameraInfo cam, RectF area, Vector2 mouse, Vector3 lineOrigin, Vector3 lineDir, out float t)
    {
        t = 0; var ray = cam.ScreenPointToRay(mouse - area.TopLeft, area.W, area.H);
        Intersect.ClosestPointsLineLine(lineOrigin, lineDir, ray.Origin, ray.Direction, out t, out _);
        return true;
    }

    private bool RayPlanePoint(RenderCameraInfo cam, RectF area, Vector2 mouse, Vector3 planeOrigin, Vector3 planeNormal, out Vector3 hit)
    {
        hit = default; var ray = cam.ScreenPointToRay(mouse - area.TopLeft, area.W, area.H);
        float denom = Vector3.Dot(ray.Direction, planeNormal); if (MathF.Abs(denom) < 1e-5f) return false;
        float tt = Vector3.Dot(planeOrigin - ray.Origin, planeNormal) / denom; if (tt < 0) return false;
        hit = ray.Origin + ray.Direction * tt; return true;
    }

    // ================================================================ picking + gizmo input
    private void HandleSceneInput(PaperUi ui, RectF area, RenderCameraInfo cam, bool hovered)
    {
        var st = _app.State; var input = new CanvasInput(ui);
        if (_gizmoDragging) { UpdateGizmoDrag(cam, area, input, st); return; }

        _hoverHandle = GizmoHandle.None; _hoverAxis = -1;
        bool canGizmo = _showGizmos && st.Selection.Count > 0 && st.Tool != TransformTool.View && hovered && !_lookDrag && !_orbitDrag && !_panDrag && !input.Alt;
        if (canGizmo) HitGizmo(cam, area, input.Mouse, out _hoverHandle, out _hoverAxis);
        if (!hovered) return;

        if (input.LeftPressed && !input.Alt)
        {
            if (canGizmo && _hoverHandle != GizmoHandle.None) { BeginGizmoDrag(cam, area, input, st); return; }
            PickAt(area, cam, input.Mouse, input.Ctrl || input.Shift);
        }
    }

    // ---------------- hit testing
    private void HitGizmo(RenderCameraInfo cam, RectF area, Vector2 mouse, out GizmoHandle kind, out int axis)
    {
        kind = GizmoHandle.None; axis = -1;
        var st = _app.State; var primary = st.SelectedObject; if (primary == null) return;
        Vector3 origin = primary.Position; float len = GizmoHandleLength(cam, origin, area);
        GetGizmoAxes(out var ax, out var ay, out var az); var axes = new[] { ax, ay, az };
        if (!Project(cam, area, origin, out var o, out _)) return;
        var tool = st.Tool;
        bool move = tool == TransformTool.Move || tool == TransformTool.Transform;
        bool rot = tool == TransformTool.Rotate || tool == TransformTool.Transform;
        bool scale = tool == TransformTool.Scale || tool == TransformTool.Transform;
        bool combined = tool == TransformTool.Transform;
        float best = 1000f;

        if (scale)
        {
            float d0 = Vector2.Distance(mouse, o);
            if (d0 < 9f) { best = d0; kind = GizmoHandle.ScaleUniform; axis = -1; }
            float sl = combined ? len * 0.62f : len;
            for (int a = 0; a < 3; a++)
            {
                if (!Project(cam, area, origin + axes[a] * sl, out var tip, out _)) continue;
                float d = Vector2.Distance(mouse, tip);
                if (d < 10f && d - 1.5f < best) { best = d - 1.5f; kind = GizmoHandle.ScaleAxis; axis = a; }
            }
        }
        // a press inside the centre uniform-scale square takes priority over the move-axis shafts, which also start
        // at the gizmo origin (otherwise a Transform-tool click at the centre would grab an axis instead)
        if (move && kind != GizmoHandle.ScaleUniform)
        {
            // plane handles: squares between pairs of axes, normal = remaining axis
            for (int n = 0; n < 3; n++)
            {
                int a = (n + 1) % 3, b = (n + 2) % 3;
                if (!Project(cam, area, origin + (axes[a] + axes[b]) * (0.3f * len), out var ps, out _)) continue;
                float d = MathF.Max(MathF.Abs(mouse.X - ps.X), MathF.Abs(mouse.Y - ps.Y));
                if (d < 8f && d < best) { best = d; kind = GizmoHandle.MovePlane; axis = n; }
            }
            for (int a = 0; a < 3; a++)
            {
                if (!Project(cam, area, origin + axes[a] * len, out var tip, out _)) continue;
                float d = DistToSegment(mouse, o, tip);
                if (Vector2.Distance(mouse, tip) < 10f) d -= 3f;
                if (d < 9f && d < best) { best = d; kind = GizmoHandle.MoveAxis; axis = a; }
            }
        }
        if (rot)
        {
            float rl = combined ? len * 0.95f : len;
            for (int a = 0; a < 3; a++)
            {
                float d = DistToRing(mouse, cam, area, origin, axes[a], rl);
                if (d < 7.5f && d < best) { best = d; kind = GizmoHandle.RotateAxis; axis = a; }
            }
            float dv = DistToRing(mouse, cam, area, origin, cam.ForwardWorld, rl * 1.16f);
            if (dv < 7.5f && dv < best) { best = dv; kind = GizmoHandle.RotateView; axis = -1; }
        }
    }

    private static float DistToRing(Vector2 mouse, RenderCameraInfo cam, RectF area, Vector3 center, Vector3 axis, float r, int seg = 56)
    {
        GetBasis(axis, out var u, out var v);
        float best = float.MaxValue; Vector2 prev = default; bool has = false;
        for (int i = 0; i <= seg; i++)
        {
            float ang = MathF.PI * 2f * i / seg;
            var p = center + (u * MathF.Cos(ang) + v * MathF.Sin(ang)) * r;
            if (!ClipPoint(cam, ref p)) { has = false; continue; }
            if (Project(cam, area, p, out var s, out _)) { if (has) best = MathF.Min(best, DistToSegment(mouse, prev, s)); prev = s; has = true; } else has = false;
        }
        return best;
    }

    // ---------------- drag
    private void BeginGizmoDrag(RenderCameraInfo cam, RectF area, CanvasInput input, EditorState st)
    {
        var primary = st.SelectedObject; if (primary == null) return;
        Vector3 origin = primary.Position; float len = GizmoHandleLength(cam, origin, area);
        GetGizmoAxes(out var ax, out var ay, out var az); var axes = new[] { ax, ay, az };
        _gizmoDragging = true; _dragHandle = _hoverHandle; _dragAxis = _hoverAxis; _gizmoTool = st.Tool;
        _gizmoOrigin = origin; _gizmoHandleLen = len; _dragHandle = _hoverHandle;
        _gizmoStarts = st.Selection.Where(g => g != null).Select(g => new StartXf { Go = g, Pos = g.Transform.Position, Rot = g.Transform.Rotation, Scale = g.Transform.LocalScale }).ToList();
        var axisDir = _dragAxis >= 0 ? axes[_dragAxis] : Vector3.Zero;
        _gizmoAxisDir = axisDir;
        switch (_hoverHandle)
        {
            case GizmoHandle.MoveAxis:
            case GizmoHandle.ScaleAxis:
                RayLineT(cam, area, input.Mouse, origin, axisDir, out _gizmoStartT);
                break;
            case GizmoHandle.MovePlane:
                _gizmoPlaneNormal = axisDir;
                RayPlanePoint(cam, area, input.Mouse, origin, axisDir, out _gizmoStartHit);
                break;
            case GizmoHandle.RotateAxis:
                if (RayPlanePoint(cam, area, input.Mouse, origin, axisDir, out var h1)) _gizmoStartVec = Vector3.Normalize(h1 - origin);
                else _gizmoStartVec = Vector3.Normalize(Vector3.Cross(axisDir, Vector3.UnitY) + new Vector3(0.01f));
                break;
            case GizmoHandle.RotateView:
                _gizmoAxisDir = cam.ForwardWorld;
                if (RayPlanePoint(cam, area, input.Mouse, origin, cam.ForwardWorld, out var h2)) _gizmoStartVec = Vector3.Normalize(h2 - origin);
                else { GetBasis(cam.ForwardWorld, out var bu, out _); _gizmoStartVec = bu; }
                break;
            case GizmoHandle.ScaleUniform:
                Project(cam, area, origin, out _gizmoOriginScreen, out _);
                _gizmoStartDist = MathF.Max(6f, Vector2.Distance(input.Mouse, _gizmoOriginScreen));
                break;
        }
    }

    private void UpdateGizmoDrag(RenderCameraInfo cam, RectF area, CanvasInput input, EditorState st)
    {
        if (!input.LeftDown) { _gizmoDragging = false; _dragHandle = GizmoHandle.None; _dragAxis = -1; st.Hint(""); return; }
        bool snap = st.SnapEnabled; float snapM = MathF.Max(0.001f, st.MoveSnap), snapR = MathF.Max(0.1f, st.RotateSnap), snapS = MathF.Max(0.01f, st.ScaleSnap);
        switch (_dragHandle)
        {
            case GizmoHandle.MoveAxis:
                if (RayLineT(cam, area, input.Mouse, _gizmoOrigin, _gizmoAxisDir, out float tNow))
                {
                    float d = tNow - _gizmoStartT; if (snap) d = MathF.Round(d / snapM) * snapM;
                    var delta = _gizmoAxisDir * d;
                    foreach (var s in _gizmoStarts) if (s.Go != null) s.Go.Transform.Position = s.Pos + delta;
                    st.Hint($"Move {AxisName(_dragAxis)}: {d:F3}");
                }
                break;
            case GizmoHandle.MovePlane:
                if (RayPlanePoint(cam, area, input.Mouse, _gizmoOrigin, _gizmoPlaneNormal, out var hp))
                {
                    var delta = hp - _gizmoStartHit;
                    if (snap) delta = new Vector3(MathF.Round(delta.X / snapM) * snapM, MathF.Round(delta.Y / snapM) * snapM, MathF.Round(delta.Z / snapM) * snapM);
                    foreach (var s in _gizmoStarts) if (s.Go != null) s.Go.Transform.Position = s.Pos + delta;
                    st.Hint($"Move {AxisName((_dragAxis + 1) % 3)}{AxisName((_dragAxis + 2) % 3)}: {delta.X:F2}, {delta.Y:F2}, {delta.Z:F2}");
                }
                break;
            case GizmoHandle.RotateAxis:
            case GizmoHandle.RotateView:
                if (RayPlanePoint(cam, area, input.Mouse, _gizmoOrigin, _gizmoAxisDir, out var hr))
                {
                    var curVec = Vector3.Normalize(hr - _gizmoOrigin);
                    float angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(_gizmoStartVec, curVec), _gizmoAxisDir), Vector3.Dot(_gizmoStartVec, curVec));
                    if (snap) angle = MathF.Round(angle * MathUtil.Rad2Deg / snapR) * snapR * MathUtil.Deg2Rad;
                    foreach (var s in _gizmoStarts) { if (s.Go == null) continue; var dq = Quaternion.CreateFromAxisAngle(_gizmoAxisDir, angle); s.Go.Transform.Rotation = MathUtil.ApplyLocalDelta(s.Rot, dq); }
                    st.Hint($"Rotate {(_dragHandle == GizmoHandle.RotateView ? "View" : AxisName(_dragAxis))} {MathUtil.Rad2Deg * angle:F1}°");
                }
                break;
            case GizmoHandle.ScaleAxis:
                if (RayLineT(cam, area, input.Mouse, _gizmoOrigin, _gizmoAxisDir, out float ts))
                {
                    float factor = Math.Clamp(1f + (ts - _gizmoStartT) / MathF.Max(0.001f, _gizmoHandleLen), 0.05f, 25f);
                    if (snap) factor = MathF.Max(snapS, MathF.Round(factor / snapS) * snapS);
                    foreach (var s in _gizmoStarts)
                    {
                        if (s.Go == null) continue;
                        var sc = s.Scale; // per-axis handle: only the dragged component changes (Unity behaviour)
                        if (_dragAxis == 0) sc.X *= factor; else if (_dragAxis == 1) sc.Y *= factor; else sc.Z *= factor;
                        s.Go.Transform.LocalScale = sc;
                    }
                    st.Hint($"Scale {AxisName(_dragAxis)}: {factor:F2}×");
                }
                break;
            case GizmoHandle.ScaleUniform:
                Project(cam, area, _gizmoOrigin, out var os, out _);
                float f = Math.Clamp(Vector2.Distance(input.Mouse, os) / _gizmoStartDist, 0.05f, 25f);
                if (snap) f = MathF.Max(snapS, MathF.Round(f / snapS) * snapS);
                foreach (var s in _gizmoStarts) if (s.Go != null) s.Go.Transform.LocalScale = s.Scale * f;
                st.Hint($"Scale: {f:F2}×");
                break;
        }
    }

    // ---------------- drawing
    private void DrawTransformGizmo(PaperUi ui, RectF area, RenderCameraInfo cam)
    {
        var st = _app.State; var primary = st.SelectedObject; if (primary == null) return;
        Vector3 origin = primary.Position; float len = GizmoHandleLength(cam, origin, area);
        GetGizmoAxes(out var ax, out var ay, out var az); var axes = new[] { ax, ay, az };
        if (!Project(cam, area, origin, out var o, out _)) return;
        var tool = st.Tool;
        bool move = tool == TransformTool.Move || tool == TransformTool.Transform;
        bool rot = tool == TransformTool.Rotate || tool == TransformTool.Transform;
        bool scale = tool == TransformTool.Scale || tool == TransformTool.Transform;
        bool combined = tool == TransformTool.Transform;
        bool Hot(GizmoHandle kind, int axis) => _gizmoDragging ? (_dragHandle == kind && _dragAxis == axis) : (_hoverHandle == kind && _hoverAxis == axis);
        Color4 Col(int axis, bool hi) => AxisColor(axis, hi);
        var yellow = Color4.FromHex("#FFE066");
        ui.PublishNamedRect("gizmo.origin", new RectF(o.X - 8, o.Y - 8, 16, 16));

        // rotation rings first (they sit under the move arrows)
        if (rot)
        {
            float rl = combined ? len * 0.95f : len;
            for (int a = 0; a < 3; a++)
            {
                bool hi = Hot(GizmoHandle.RotateAxis, a);
                DrawRing(ui, cam, area, origin, axes[a], rl, Col(a, hi), hi ? 3.2f : 2.4f);
                GetBasis(axes[a], out var ru, out _);
                if (Project(cam, area, origin + ru * rl, out var ra, out _)) ui.PublishNamedRect("gizmo.ring." + AxisName(a), new RectF(ra.X - 7, ra.Y - 7, 14, 14));
            }
            bool vh = Hot(GizmoHandle.RotateView, -1);
            DrawRing(ui, cam, area, origin, cam.ForwardWorld, rl * 1.16f, vh ? yellow : ui.Theme.Text.WithAlpha(0.8f), vh ? 3.2f : 2.0f);
            { GetBasis(cam.ForwardWorld, out var vu, out _); if (Project(cam, area, origin + vu * rl * 1.16f, out var va, out _)) ui.PublishNamedRect("gizmo.ring.view", new RectF(va.X - 7, va.Y - 7, 14, 14)); }
        }
        // move: plane handles (squares) + arrows
        if (move)
        {
            for (int n = 0; n < 3; n++)
            {
                int a = (n + 1) % 3, b = (n + 2) % 3;
                if (!Project(cam, area, origin + (axes[a] + axes[b]) * (0.3f * len), out var ps, out _)) continue;
                bool hi = Hot(GizmoHandle.MovePlane, n); var c = Col(n, hi);
                ui.DrawList.DrawRect(ps.X - 6, ps.Y - 6, 12, 12, c.WithAlpha(hi ? 0.55f : 0.20f), 1.5f);
                ui.DrawList.DrawStroke(ps.X - 6, ps.Y - 6, 12, 12, c, 1.7f, 1.5f);
            }
            for (int a = 0; a < 3; a++)
            {
                if (!Project(cam, area, origin + axes[a] * len, out var tip, out _)) continue;
                bool hi = Hot(GizmoHandle.MoveAxis, a); var c = Col(a, hi);
                var dir = tip - o; float dl = dir.Length(); if (dl < 8f) continue; dir /= dl;
                var shaftEnd = tip - dir * 13f; var n2 = Perp(dir);
                ui.DrawList.DrawLine(o.X, o.Y, shaftEnd.X, shaftEnd.Y, c, hi ? 3.4f : 2.6f);
                ui.DrawList.DrawTriangle(tip, shaftEnd + n2 * 5.4f, shaftEnd - n2 * 5.4f, c);
                ui.PublishNamedRect("gizmo.move." + AxisName(a), new RectF(tip.X - 8, tip.Y - 8, 16, 16));
            }
        }
        // scale: axis cubes (shorter in the combined tool) + centre uniform cube
        if (scale)
        {
            float sl = combined ? len * 0.62f : len;
            for (int a = 0; a < 3; a++)
            {
                if (!Project(cam, area, origin + axes[a] * sl, out var tip, out _)) continue;
                bool hi = Hot(GizmoHandle.ScaleAxis, a); var c = Col(a, hi);
                ui.DrawList.DrawLine(o.X, o.Y, tip.X, tip.Y, c, hi ? 3.2f : (combined ? 1.8f : 2.6f));
                ui.DrawList.DrawRect(tip.X - 5, tip.Y - 5, 10, 10, c, 1.5f);
                ui.PublishNamedRect("gizmo.scale." + AxisName(a), new RectF(tip.X - 8, tip.Y - 8, 16, 16));
            }
            bool uni = Hot(GizmoHandle.ScaleUniform, -1); var uc = uni ? yellow : ui.Theme.Text;
            ui.DrawList.DrawRect(o.X - 5.5f, o.Y - 5.5f, 11, 11, ui.Theme.PanelBg, 1.5f);
            ui.DrawList.DrawRect(o.X - 4.5f, o.Y - 4.5f, 9, 9, uc.WithAlpha(uni ? 0.9f : 0.45f), 1.2f);
            ui.DrawList.DrawStroke(o.X - 5.5f, o.Y - 5.5f, 11, 11, uc, 1.7f, 1.5f);
            ui.PublishNamedRect("gizmo.scale.center", new RectF(o.X - 8, o.Y - 8, 16, 16));
        }
        else if (rot || move) Canvas.Circle(ui.DrawList, o.X, o.Y, 2.2f, ui.Theme.PanelBg);
    }

    private void DrawRing(PaperUi ui, RenderCameraInfo cam, RectF area, Vector3 center, Vector3 axis, float r, Color4 col, float th)
    {
        GetBasis(axis, out var u, out var v);
        Vector2 prev = default; bool has = false; const int seg = 64;
        for (int i = 0; i <= seg; i++)
        {
            float ang = MathF.PI * 2f * i / seg;
            var p = center + (u * MathF.Cos(ang) + v * MathF.Sin(ang)) * r;
            if (!ClipPoint(cam, ref p)) { has = false; continue; }
            if (Project(cam, area, p, out var s, out _)) { if (has) Canvas.Line(ui.DrawList, prev.X, prev.Y, s.X, s.Y, col, th); prev = s; has = true; } else has = false;
        }
    }

    // ================================================================ selection visuals
    /// <summary>Silhouette outline of the selected meshes, selected colliders, and actor gizmos for selected objects only.</summary>
    private void DrawSelectionVisuals(PaperUi ui, RectF area, RenderCameraInfo cam)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        Color4 lightCol = Color4.FromHex("#FFC857"), selCol = t.Accent;
        var cc = Color4.FromHex("#6FE3A1");
        foreach (var go in st.Selection.ToList())
        {
            if (go == null) continue;
            // collider wireframes (Unity shows collider gizmos for the selected object only)
            bool hasCollider = false;
            if (go.TryGetComponent<BoxCollider>(out var box)) { DrawWireBox(ui, cam, area, box.GetLocalBounds(), go.WorldMatrix, cc, 1.4f); hasCollider = true; }
            if (go.TryGetComponent<SphereCollider>(out var sph))
            {
                var c = go.Transform.Position + Vector3.Transform(sph.Center, go.Transform.Rotation) * Unif(go); float r = sph.Radius * Unif(go);
                DrawWireCircle(ui, cam, area, c, Vector3.UnitX, Vector3.UnitY, r, cc, 1.3f); DrawWireCircle(ui, cam, area, c, Vector3.UnitX, Vector3.UnitZ, r, cc, 1.3f); DrawWireCircle(ui, cam, area, c, Vector3.UnitY, Vector3.UnitZ, r, cc, 1.3f);
                hasCollider = true;
            }
            if (go.TryGetComponent<CapsuleCollider>(out var cap))
            {
                var s = Unif(go); var c = go.Transform.Position + Vector3.Transform(cap.Center, go.Transform.Rotation) * s; float r = cap.Radius * s; float hh = MathF.Max(cap.Height * s * 0.5f - r, 0f);
                var up = go.Transform.Up; var top = c + up * hh; var bot = c - up * hh;
                DrawWireCircle(ui, cam, area, top, go.Transform.Right, go.Transform.Forward, r, cc, 1.3f); DrawWireCircle(ui, cam, area, bot, go.Transform.Right, go.Transform.Forward, r, cc, 1.3f);
                DrawLine3D(ui, cam, area, top + go.Transform.Right * r, bot + go.Transform.Right * r, cc, 1.2f); DrawLine3D(ui, cam, area, top - go.Transform.Right * r, bot - go.Transform.Right * r, cc, 1.2f);
                DrawLine3D(ui, cam, area, top + go.Transform.Forward * r, bot + go.Transform.Forward * r, cc, 1.2f); DrawLine3D(ui, cam, area, top - go.Transform.Forward * r, bot - go.Transform.Forward * r, cc, 1.2f);
                hasCollider = true;
            }
            if (hasCollider && Project(cam, area, go.Transform.Position, out var colSp, out _))
                ui.PublishNamedRect("gizmo.collider." + go.Name, new RectF(colSp.X - 8, colSp.Y - 8, 16, 16));
            // Unity-style selection outline: silhouette of the mesh itself (never a bounding cube)
            DrawSelectionOutline(ui, cam, area, go);
        }
        // lights: range visuals (range sphere, spot cone, direction arrow) only when selected; the icon itself is
        // always drawn by DrawActorIcons
        foreach (var light in st.Scene.FindComponents<Light>())
        {
            if (!light.GameObject.ActiveInHierarchy) continue;
            if (!st.Selection.Contains(light.GameObject)) continue;
            var pos = light.Position;
            if (light.Type == LightType.Directional) { DrawLine3D(ui, cam, area, pos, pos + light.Direction * 2.2f, lightCol, 1.6f); DrawArrow3D(ui, cam, area, pos + light.Direction * 2.2f, light.Direction, 0.25f, lightCol); DrawWireCircle(ui, cam, area, pos, Vector3.UnitX, Vector3.UnitZ, 0.45f, lightCol, 1.2f); }
            else
            {
                float r = light.Range;
                Color4 rc = lightCol.WithAlpha(0.55f);
                DrawWireCircle(ui, cam, area, pos, Vector3.UnitX, Vector3.UnitZ, r, rc, 1.2f); DrawWireCircle(ui, cam, area, pos, Vector3.UnitX, Vector3.UnitY, r, rc, 1.2f); DrawWireCircle(ui, cam, area, pos, Vector3.UnitY, Vector3.UnitZ, r, rc, 1.2f);
                if (light.Type == LightType.Spot) { float half = light.SpotAngle * 0.5f * MathUtil.Deg2Rad; GetBasis(light.Direction, out var u, out var v); for (int i = 0; i < 4; i++) { float a = i * MathF.PI * 0.5f; var off = (u * MathF.Cos(a) + v * MathF.Sin(a)) * (r * MathF.Sin(half)) + light.Direction * (r * MathF.Cos(half)); DrawLine3D(ui, cam, area, pos, pos + off, lightCol.WithAlpha(0.45f), 1.2f); } }
            }
        }
        // cameras: frustum only when selected (icons for all cameras are drawn by DrawActorIcons)
        foreach (var c in st.Scene.FindComponents<Camera>())
        {
            if (!c.GameObject.ActiveInHierarchy) continue;
            if (!st.Selection.Contains(c.GameObject)) continue;
            var pos = c.Transform.Position; var fwd = c.Forward; var up = c.Up; var right = MathUtil.SafeNormalize(Vector3.Cross(fwd, up));
            float aspect = st.RenderSettings.RenderScale > 0 ? 16f / 9f : 1.6f; float tanH = MathF.Tan(c.FieldOfView * 0.5f * MathUtil.Deg2Rad);
            float nearD = 0.6f, farD = 1.9f; float nh = nearD * tanH, nw = nh * aspect, fh = farD * tanH, fw = fh * aspect;
            Vector3 nc = pos + fwd * nearD, fc = pos + fwd * farD;
            var n0 = nc - right * nw + up * nh; var n1 = nc + right * nw + up * nh; var n2 = nc + right * nw - up * nh; var n3 = nc - right * nw - up * nh;
            var f0 = fc - right * fw + up * fh; var f1 = fc + right * fw + up * fh; var f2 = fc + right * fw - up * fh; var f3 = fc - right * fw - up * fh;
            const float th = 1.6f;
            DrawLine3D(ui, cam, area, n0, n1, selCol, th); DrawLine3D(ui, cam, area, n1, n2, selCol, th); DrawLine3D(ui, cam, area, n2, n3, selCol, th); DrawLine3D(ui, cam, area, n3, n0, selCol, th);
            DrawLine3D(ui, cam, area, n0, f0, selCol, th); DrawLine3D(ui, cam, area, n1, f1, selCol, th); DrawLine3D(ui, cam, area, n2, f2, selCol, th); DrawLine3D(ui, cam, area, n3, f3, selCol, th);
            DrawLine3D(ui, cam, area, f0, f1, selCol, th); DrawLine3D(ui, cam, area, f1, f2, selCol, th); DrawLine3D(ui, cam, area, f2, f3, selCol, th); DrawLine3D(ui, cam, area, f3, f0, selCol, th);
        }
    }

    /// <summary>
    /// Actor icons (cameras / lights) are drawn for every active actor so they can always be seen and picked in the
    /// Scene view. Selected ones get an accent ring plus their range/frustum gizmo (see DrawSelectionVisuals); unselected
    /// ones only show the icon.
    /// </summary>
    private void DrawActorIcons(PaperUi ui, RenderCameraInfo cam, RectF area)
    {
        var st = _app.State; var t = ui.Theme;
        Color4 lightCol = Color4.FromHex("#FFC857"), camCol = Color4.FromHex("#8FC7FF");
        foreach (var light in st.Scene.FindComponents<Light>())
        {
            if (!light.GameObject.ActiveInHierarchy) continue;
            if (!Project(cam, area, light.Position, out var sp, out _)) continue;
            bool selected = st.Selection.Contains(light.GameObject);
            var iconRect = new RectF(sp.X - 11, sp.Y - 11, 22, 22);
            ui.PublishNamedRect("scene.icon.light." + light.GameObject.Name, iconRect);
            if (selected) ui.PublishNamedRect("gizmo.light." + light.GameObject.Name, iconRect);
            float r = selected ? 11f : 9.5f;
            Canvas.Circle(ui.DrawList, sp.X, sp.Y, r, t.PopupBg.WithAlpha(selected ? 0.92f : 0.62f));
            ui.DrawList.DrawStroke(sp.X - r, sp.Y - r, r * 2f, r * 2f, selected ? t.Accent : lightCol.WithAlpha(0.6f), selected ? 1.5f : 1f, r);
            ui.DrawIcon(light.Type == LightType.Directional ? "sun" : "light", sp.X - 7, sp.Y - 7, 14, lightCol.WithAlpha(selected ? 1f : 0.85f));
        }
        foreach (var c in st.Scene.FindComponents<Camera>())
        {
            if (!c.GameObject.ActiveInHierarchy) continue;
            if (!Project(cam, area, c.Transform.Position, out var sp, out _)) continue;
            bool selected = st.Selection.Contains(c.GameObject);
            var iconRect = new RectF(sp.X - 11, sp.Y - 11, 22, 22);
            ui.PublishNamedRect("scene.icon.camera." + c.GameObject.Name, iconRect);
            if (selected) ui.PublishNamedRect("gizmo.camera." + c.GameObject.Name, iconRect);
            float r = selected ? 11f : 9.5f;
            Canvas.Circle(ui.DrawList, sp.X, sp.Y, r, t.PopupBg.WithAlpha(selected ? 0.92f : 0.62f));
            ui.DrawList.DrawStroke(sp.X - r, sp.Y - r, r * 2f, r * 2f, selected ? t.Accent : camCol.WithAlpha(0.6f), selected ? 1.5f : 1f, r);
            ui.DrawIcon("camera", sp.X - 7, sp.Y - 7, 14, camCol.WithAlpha(selected ? 1f : 0.85f));
        }
    }

    /// <summary>
    /// Draws the silhouette of a mesh as it appears on screen: an edge is drawn when exactly one of its adjacent
    /// triangles faces the camera (plus open boundary edges). Skinned meshes use the animated pose.
    /// </summary>
    private void DrawSelectionOutline(PaperUi ui, RenderCameraInfo cam, RectF area, GameObject go)
    {
        if (!TryGetRenderMesh(go, out var mesh, out var skin)) return;
        if (mesh.VertexCount == 0 || mesh.Indices.Count < 3) return;
        var edges = GetEdgeAdjacency(mesh);
        int vc = mesh.VertexCount, tc = mesh.Indices.Count / 3;
        var model = go.WorldMatrix;
        var world = new Vector3[vc];
        if (skin != null && skin.Length > 0 && mesh.BoneIndices.Count >= vc * 4 && mesh.BoneWeights.Count >= vc)
        {
            for (int i = 0; i < vc; i++)
            {
                var p = mesh.Positions[i]; var w = mesh.BoneWeights[i]; var acc = Vector3.Zero;
                int b0 = mesh.BoneIndices[i * 4], b1 = mesh.BoneIndices[i * 4 + 1], b2 = mesh.BoneIndices[i * 4 + 2], b3 = mesh.BoneIndices[i * 4 + 3];
                if (w.X > 0 && b0 >= 0 && b0 < skin.Length) acc += Vector3.Transform(p, skin[b0]) * w.X;
                if (w.Y > 0 && b1 >= 0 && b1 < skin.Length) acc += Vector3.Transform(p, skin[b1]) * w.Y;
                if (w.Z > 0 && b2 >= 0 && b2 < skin.Length) acc += Vector3.Transform(p, skin[b2]) * w.Z;
                if (w.W > 0 && b3 >= 0 && b3 < skin.Length) acc += Vector3.Transform(p, skin[b3]) * w.W;
                world[i] = Vector3.Transform(acc, model);
            }
        }
        else for (int i = 0; i < vc; i++) world[i] = Vector3.Transform(mesh.Positions[i], model);
        var front = new bool[tc];
        var idx = mesh.Indices;
        for (int ti = 0; ti < tc; ti++)
        {
            int a = idx[ti * 3], b = idx[ti * 3 + 1], c = idx[ti * 3 + 2];
            if ((uint)a >= (uint)vc || (uint)b >= (uint)vc || (uint)c >= (uint)vc) continue;
            var n = Vector3.Cross(world[b] - world[a], world[c] - world[a]);
            front[ti] = Vector3.Dot(n, cam.Position - world[a]) > 0f;
        }
        Color4 line = Color4.FromHex("#FF9432"), glow = line.WithAlpha(0.26f);
        int count = edges.Count;
        for (int e = 0; e < count; e++)
        {
            int t0 = edges.T0[e], t1 = edges.T1[e];
            bool f0 = front[t0], f1 = t1 >= 0 && front[t1];
            if (f0 == f1) continue;
            var a = world[edges.A[e]]; var b = world[edges.B[e]];
            if (!ClipNear(cam, ref a, ref b)) continue;
            if (Project(cam, area, a, out var pa, out _) && Project(cam, area, b, out var pb, out _))
            {
                ui.DrawList.DrawLine(pa.X, pa.Y, pb.X, pb.Y, glow, 5.2f);
                ui.DrawList.DrawLine(pa.X, pa.Y, pb.X, pb.Y, line, 2.0f);
            }
        }
    }

    /// <summary>
    /// Resolves the mesh an object draws and the skinning palette that deforms it. Mesh Renderer + Mesh Filter draws a
    /// static mesh (Unity semantics: no skinning); Skinned Mesh Renderer skins its mesh from the bone Transforms it
    /// references, exactly like the render extractor does.
    /// </summary>
    private bool TryGetRenderMesh(GameObject go, out MeshData mesh, out Matrix4x4[] skin)
    {
        mesh = null; skin = null;
        var mf = go.GetComponent<MeshFilter>(); var mr = go.GetComponent<MeshRenderer>();
        var smr = go.GetComponent<SkinnedMeshRenderer>();
        if (mf != null && mf.Enabled && mr != null && mr.Enabled) { try { mesh = mf.LoadMesh(_app.Db); } catch { mesh = null; } }
        else if (smr != null && smr.Enabled)
        {
            try { mesh = smr.LoadMesh(_app.Db); } catch { mesh = null; }
            if (mesh != null) skin = LinkEngine.Runtime.SceneRenderExtractor.ComputeSkinMatrices(smr, _app.Db);
        }
        return mesh != null;
    }

    private MeshEdges GetEdgeAdjacency(MeshData mesh)
    {
        if (_meshEdges.TryGetValue(mesh, out var cached)) return cached;
        var map = new Dictionary<long, int>();
        var a = new List<int>(); var b = new List<int>(); var t0 = new List<int>(); var t1 = new List<int>();
        var idx = mesh.Indices; int tc = idx.Count / 3;
        void Add(int u, int v, int tri)
        {
            if (u == v) return;
            int lo = Math.Min(u, v), hi = Math.Max(u, v); long key = ((long)lo << 32) | (uint)hi;
            if (map.TryGetValue(key, out int e)) { t1[e] = tri; return; }
            map[key] = a.Count; a.Add(lo); b.Add(hi); t0.Add(tri); t1.Add(-1);
        }
        for (int t = 0; t < tc; t++) { int i0 = idx[t * 3], i1 = idx[t * 3 + 1], i2 = idx[t * 3 + 2]; Add(i0, i1, t); Add(i1, i2, t); Add(i2, i0, t); }
        var res = new MeshEdges { Count = a.Count, A = a.ToArray(), B = b.ToArray(), T0 = t0.ToArray(), T1 = t1.ToArray() };
        _meshEdges[mesh] = res; return res;
    }

    private static float Unif(GameObject go) { var s = go.Transform.LossyScale; return (MathF.Abs(s.X) + MathF.Abs(s.Y) + MathF.Abs(s.Z)) / 3f; }

    private void DrawLine3D(PaperUi ui, RenderCameraInfo cam, RectF area, Vector3 a, Vector3 b, Color4 col, float th)
    {
        // simple near-plane clipping for editor overlays
        if (!ClipNear(cam, ref a, ref b)) return;
        if (Project(cam, area, a, out var pa, out _) && Project(cam, area, b, out var pb, out _)) Canvas.Line(ui.DrawList, pa.X, pa.Y, pb.X, pb.Y, col, th);
    }
    private static bool ClipNear(RenderCameraInfo cam, ref Vector3 a, ref Vector3 b)
    {
        float da = Vector3.Dot(a - cam.Position, cam.ForwardWorld), db = Vector3.Dot(b - cam.Position, cam.ForwardWorld); float near = 0.06f;
        if (da < near && db < near) return false;
        if (da < near) { float t = (near - da) / (db - da); a = a + (b - a) * t; }
        else if (db < near) { float t = (near - db) / (da - db); b = b + (a - b) * t; }
        return true;
    }
    private void DrawArrow3D(PaperUi ui, RenderCameraInfo cam, RectF area, Vector3 tip, Vector3 dir, float size, Color4 col)
    {
        GetBasis(dir, out var u, out var v);
        var p1 = tip - dir * size + u * size * 0.45f; var p2 = tip - dir * size - u * size * 0.45f;
        DrawLine3D(ui, cam, area, tip, p1, col, 1.6f); DrawLine3D(ui, cam, area, tip, p2, col, 1.6f);
    }
    private void DrawWireBox(PaperUi ui, RenderCameraInfo cam, RectF area, Bounds3 b, Matrix4x4 m, Color4 col, float th)
    {
        var c = b.Corners(); var w = new Vector3[8]; for (int i = 0; i < 8; i++) w[i] = Vector3.Transform(c[i], m);
        void L(int a, int bb) => DrawLine3D(ui, cam, area, w[a], w[bb], col, th);
        L(0, 1); L(1, 2); L(2, 3); L(3, 0); L(4, 5); L(5, 6); L(6, 7); L(7, 4); L(0, 4); L(1, 5); L(2, 6); L(3, 7);
    }
    private void DrawWireCircle(PaperUi ui, RenderCameraInfo cam, RectF area, Vector3 center, Vector3 u, Vector3 v, float r, Color4 col, float th, int seg = 48)
    {
        Vector2 prev = default; bool has = false;
        for (int i = 0; i <= seg; i++) { float a = MathF.PI * 2f * i / seg; var p = center + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r; if (!ClipPoint(cam, ref p)) { has = false; continue; } if (Project(cam, area, p, out var s, out _)) { if (has) Canvas.Line(ui.DrawList, prev.X, prev.Y, s.X, s.Y, col, th); prev = s; has = true; } else has = false; }
    }
    private static bool ClipPoint(RenderCameraInfo cam, ref Vector3 p) => Vector3.Dot(p - cam.Position, cam.ForwardWorld) > 0.06f;

    // ---------------- HUD
    private void DrawHud(PaperUi ui, RectF area, RenderCameraInfo camInfo)
    {
        var st = _app.State;
        // Unity-style Statistics overlay (far left / top-left of the viewport; toggled from the docked Scene toolbar)
        if (_showStats) DrawStatsOverlay(ui, area);
        // orientation gizmo top-right (Unity layout)
        DrawOrientationGizmo(ui, area, camInfo);
        // light tiles legend (top-left; sits below the Statistics panel while it is visible)
        if (st.RenderSettings.LightComplexityOverlay) DrawLightLegend(ui, area);
    }

    private void DrawOrientationGizmo(PaperUi ui, RectF area, RenderCameraInfo cam)
    {
        var t = ui.Theme; float cx = area.Right - 46f, cy = area.Y + 46f, len = 23f;
        ui.PublishNamedRect("scene.hud.axes", new RectF(cx - 33f, cy - 33f, 66f, 66f));
        Canvas.Circle(ui.DrawList, cx, cy, 33f, t.PopupBg.WithAlpha(0.72f)); ui.DrawList.DrawStroke(cx - 33, cy - 33, 66, 66, t.Border.WithAlpha(0.55f), 1f, 33f);
        var axes = new (Vector3 dir, string label, Color4 col)[] { (Vector3.UnitX, "X", AxisColor(0)), (Vector3.UnitY, "Y", AxisColor(1)), (Vector3.UnitZ, "Z", AxisColor(2)) };
        var items = new List<(float depth, Vector2 p, Color4 col, string label)>();
        foreach (var (dir, label, col) in axes)
        {
            var v = Vector3.TransformNormal(dir, cam.View); // view space: +x right, +y up, -z forward
            float dist = -v.Z; var p = new Vector2(cx + v.X * len, cy - v.Y * len); items.Add((dist, p, col.WithAlpha(0.95f), label));
        }
        items.Sort((a, b) => a.depth.CompareTo(b.depth));
        foreach (var it in items)
        {
            Canvas.Line(ui.DrawList, cx, cy, it.p.X, it.p.Y, it.col, 2f); Canvas.Circle(ui.DrawList, it.p.X, it.p.Y, 8f, it.col);
            Canvas.Label(ui, it.label, it.p.X - 6, it.p.Y - 7, 12, Color4.White, 10.5f, true, false, 1, false);
        }
        Canvas.Circle(ui.DrawList, cx, cy, 2.5f, t.Text);
        Canvas.Label(ui, "Persp", cx - 30f, cy + 36f, 60f, t.TextDim, 10.5f, false, true, 1, false);
    }

    private void DrawLightTiles(PaperUi ui, RectF area)
    {
        var pipeline = _app.ScenePipeline; var counts = pipeline.TileLightCounts;
        int cols = pipeline.TileColumns, rows = pipeline.TileRows; if (cols <= 0 || rows <= 0 || counts.Length < cols * rows) return;
        float tw = area.W / cols, th = area.H / rows;
        for (int ty = 0; ty < rows; ty++)
            for (int tx = 0; tx < cols; tx++)
            {
                int c = counts[ty * cols + tx]; if (c <= 0) continue;
                int uiRow = rows - 1 - ty; // FBO row 0 is bottom
                Color4 col = c == 1 ? Color4.FromHex("#3B82F6") : c == 2 ? Color4.FromHex("#22C55E") : c == 3 ? Color4.FromHex("#EAB308") : c <= 5 ? Color4.FromHex("#F97316") : Color4.FromHex("#EF4444");
                var r = new RectF(area.X + tx * tw, area.Y + uiRow * th, tw + 0.5f, th + 0.5f);
                ui.DrawList.DrawRect(r.X, r.Y, r.W, r.H, col.WithAlpha(0.42f)); ui.DrawList.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, col.WithAlpha(0.55f), 1f);
                if (tw >= 24 && th >= 18) Canvas.Label(ui, c.ToString(), r.X, r.Center.Y - 7, r.W, Color4.White, 11f, true, false, 1, false);
            }
    }
    private void DrawLightLegend(PaperUi ui, RectF area)
    {
        var t = ui.Theme; float w = 250, h = 44; var r = new RectF(area.X + 12, area.Y + (_showStats ? StatsH + 20f : 12f), w, h);
        ui.DrawList.DrawRect(r.X, r.Y, r.W, r.H, t.PopupBg.WithAlpha(0.88f), 6f); ui.DrawList.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, t.Border, 1f, 6f);
        Canvas.Label(ui, "Forward+ light complexity (lights / tile)", r.X + 10, r.Y + 6, w - 20, t.Text, 11.5f, true);
        var cols = new[] { ("1", "#3B82F6"), ("2", "#22C55E"), ("3", "#EAB308"), ("4-5", "#F97316"), ("6+", "#EF4444") };
        float x = r.X + 10; foreach (var (label, hex) in cols) { ui.DrawList.DrawRect(x, r.Y + 25, 12, 11, Color4.FromHex(hex), 2.5f); Canvas.Label(ui, label, x + 15, r.Y + 23, 0, t.TextDim, 11f); x += 44; }
    }

    // ================================================================ picking
    private bool PickAt(RectF area, RenderCameraInfo cam, Vector2 mouse, bool additive)
    {
        var app = _app; var st = app.State;
        // 1) camera / light icons are picked by their projected position
        GameObject iconHit = null; float bestIcon = 16f;
        foreach (var go in st.Scene.AllObjects())
        {
            if (!go.ActiveInHierarchy) continue;
            if (go.GetComponent<Camera>() == null && go.GetComponent<Light>() == null) continue;
            if (Project(cam, area, go.Transform.Position, out var sp, out _))
            {
                float d = Vector2.Distance(sp, mouse); if (d < bestIcon) { bestIcon = d; iconHit = go; }
            }
        }
        if (iconHit != null)
        {
            if (additive) st.ToggleSelect(iconHit); else st.SelectSingle(iconHit);
            st.SelectedAsset = AssetRef.None; return true;
        }
        // 2) mesh raycast: nearest triangle hit wins
        var ray = cam.ScreenPointToRay(mouse - area.TopLeft, area.W, area.H);
        GameObject best = null; float bestDist = float.MaxValue;
        foreach (var go in st.Scene.AllObjects())
        {
            if (!go.ActiveInHierarchy) continue;
            if (!TryGetRenderMesh(go, out var mesh, out _)) continue;
            if (mesh.VertexCount == 0 || mesh.Indices.Count < 3) continue;
            var world = go.WorldMatrix; if (!Matrix4x4.Invert(world, out var inv)) continue;
            var lray = ray.Transformed(inv);
            if (!mesh.Bounds.Expanded(0.001f).IntersectRay(lray.Origin, lray.Direction, out _)) continue;
            var verts = mesh.Positions; var idx = mesh.Indices;
            for (int i = 0; i + 2 < idx.Count; i += 3)
            {
                int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= verts.Count || b >= verts.Count || c >= verts.Count) continue;
                if (Intersect.RayTriangle(lray.Origin, lray.Direction, verts[a], verts[b], verts[c], out float t, out _, out _, false))
                {
                    var worldPoint = Vector3.Transform(lray.At(t), world);
                    float wd = (worldPoint - ray.Origin).Length();
                    if (wd < bestDist) { bestDist = wd; best = go; }
                }
            }
        }
        if (best != null)
        {
            if (additive) st.ToggleSelect(best); else st.SelectSingle(best);
            st.SelectedAsset = AssetRef.None; return true;
        }
        if (!additive) { st.ClearSelection(); st.SelectedAsset = AssetRef.None; }
        return false;
    }

    // ================================================================ Game view
    public void BuildGame(PaperUi ui)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        st.GameViewVisible = true; st.GameViewActiveTab = true;
        var root = ui.Box("game.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(Color4.FromHex("#0A0D12")).Clip();
        // publish the viewport rect even before the first game render exists, so the next frame's RenderViewports produces the texture
        root.OnPostLayout(r => { _rect = r; st.GameViewRect = r; });
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) return;
            var result = st.GameResult;
            if (result == null || !result.HasScene || result.Width <= 0)
            {
                ui.TextAt("game.nocam.title", "No active camera in scene", 0, H * 0.5f - 22, W, t.TextDim, t.HeaderFontSize, false, false, 1);
                ui.TextAt("game.nocam.hint", "Create a Camera (GameObject > Camera) and make sure it is active.", 0, H * 0.5f + 10, W, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
                return;
            }
            var viewport = ui.Box("viewport.game").Name("viewport.game").Position(0, 0).Size(W, H).Clip();
            viewport.OnPostLayout(r => { _gameViewport = r; st.GameViewRect = r; });
            viewport.Draw((dl, r) =>
            {
                dl.PushClip(r);
                Canvas.Texture(dl, result.OutputTextureId, r.X, r.Y, r.W, r.H, flipY: true);
                var runtime = st.Runtime;
                bool fpsHud = runtime != null && runtime.HasFirstPerson;
                if (!fpsHud)
                {
                    string label = st.PlayState == PlayState.Playing ? "GAME  ·  PLAYING" : st.PlayState == PlayState.Paused ? "GAME  ·  PAUSED" : "GAME  ·  PREVIEW";
                    Color4 dot = st.PlayState == PlayState.Playing ? t.Success : st.PlayState == PlayState.Paused ? t.Warning : t.TextDim;
                    float lw = Canvas.TextWidth(ui, label, 12f, true) + 34f; var pill = new RectF(r.X + 12f, r.Y + 12f, lw, 24f);
                    Canvas.Rect(dl, pill.X, pill.Y, pill.W, pill.H, t.PopupBg.WithAlpha(0.84f), 6f);
                    Canvas.Circle(dl, pill.X + 12f, pill.Center.Y, 4f, dot);
                    Canvas.Label(ui, label, pill.X + 22f, pill.Y + 4f, lw - 26f, t.Text, 12f, true);
                }
                var sr = result.Stats;
                string stats = $"{sr.InternalWidth}×{sr.InternalHeight}   {app.Fps:F0} FPS   {sr.DrawCalls} calls   {sr.Triangles:N0} tris";
                float sw = Canvas.TextWidth(ui, stats, 11.5f, false, true);
                var sp = new RectF(r.Right - sw - 24f, r.Y + 12f, sw + 24f, 24f);
                Canvas.Rect(dl, sp.X, sp.Y, sp.W, sp.H, t.PopupBg.WithAlpha(0.8f), 6f);
                Canvas.Label(ui, stats, sp.X + 12f, sp.Y + 4f, sp.W - 20f, t.TextDim, 11.5f, false, true);
                if (fpsHud) FpsHudRenderer.Draw(dl, ui.Fonts, r, runtime.Hud);
                else if (st.PlayState == PlayState.Playing)
                {
                    string hint = "WASD move  ·  Shift run  ·  Space jump  ·  RMB orbit camera  ·  Wheel zoom";
                    float hw = Canvas.TextWidth(ui, hint, 11.5f) + 22f; var hr = new RectF(r.Center.X - hw * 0.5f, r.Bottom - 34f, hw, 24f);
                    Canvas.Rect(dl, hr.X, hr.Y, hr.W, hr.H, t.PopupBg.WithAlpha(0.8f), 6f);
                    Canvas.Label(ui, hint, hr.X + 11f, hr.Y + 4f, hw - 20f, t.Text, 11.5f, false, false, 1);
                }
                dl.PopClip();
            });
            if (st.PlayState == PlayState.Stopped)
            {
                Eui.ButtonAt(ui, "game_play_overlay", new RectF(W * 0.5f - 96f, H - 46f, 192f, 34f), "Enter Play Mode", () => _app.StartPlay(), ButtonVariant.Primary, "play");
            }
        }
    }
}
