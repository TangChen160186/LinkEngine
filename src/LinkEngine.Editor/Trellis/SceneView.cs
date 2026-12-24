using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>Transparent child widget covering a custom-drawn hot zone: handles clicks, tooltips and cursors on top of a panel canvas.</summary>
public sealed class Hotspot : Widget
{
    public Action Clicked;
    public Action<PointerEvent> RightClicked;
    public Action<PointerEvent> DoubleClicked;
    protected override Vector2 MeasureCore(BoxConstraints c) => Vector2.Zero;
    public override void OnClick(PointerEvent e) { Clicked?.Invoke(); if (Clicked != null || RightClicked == null) e.Handle(); }
    public override void OnRightClick(PointerEvent e) { RightClicked?.Invoke(e); e.Handle(); }
    public override void OnDoubleClick(PointerEvent e) { DoubleClicked?.Invoke(e); e.Handle(); }
}

/// <summary>
/// Trellis Scene view: Unity-style tool row docked above the viewport, click / Ctrl-click / Shift-click picking,
/// transform gizmos (Move, Rotate, Scale, combined Transform) with hover highlighting and snapping, silhouette
/// selection outline, camera/light actor icons, RMB fly / Alt+LMB orbit / MMB pan / wheel zoom and an in-viewport HUD
/// (Statistics overlay, orientation gizmo, light complexity legend).
/// </summary>
public sealed class SceneViewPanel : EditorPanel
{
    private const float SceneToolbarH = 36f;
    private EditorApplication _appRef;

    private readonly IconButton _bView, _bMove, _bRotate, _bScale, _bTransform, _bSnap, _bGizmos, _bGrid, _bTiles;
    private readonly Button _bSpace, _bStats;
    private readonly Hotspot _snapHot, _camHot;

    private bool _showGizmos = true, _showStats = true;
    private UiRect _size, _barLocal, _areaWorld, _statsWorld, _camWorld;
    private OverlayHandle _snapHandle;

    // navigation
    private bool _lookDrag, _orbitDrag, _panDrag;
    private Vector2 _navLast;

    // gizmo state
    private enum GizmoHandle { None, MoveAxis, MovePlane, RotateAxis, RotateView, ScaleAxis, ScaleUniform }
    private struct StartXf { public GameObject Go; public Vector3 Pos; public Quaternion Rot; public Vector3 Scale; }
    private bool _gizmoDragging, _hoverEnabled;
    private GizmoHandle _dragHandle = GizmoHandle.None, _hoverHandle = GizmoHandle.None;
    private int _dragAxis = -1, _hoverAxis = -1;
    private Vector3 _gizmoOrigin, _gizmoAxisDir, _gizmoStartVec, _gizmoPlaneNormal, _gizmoStartHit;
    private float _gizmoStartT, _gizmoHandleLen, _gizmoStartDist;
    private Vector2 _gizmoOriginScreen;
    private readonly List<StartXf> _gizmoStarts = new();

    private sealed class MeshEdges { public int Count; public int[] A, B, T0, T1; }
    private readonly Dictionary<MeshData, MeshEdges> _meshEdges = new();

    private bool SnapOpen => _snapHandle != null && _snapHandle.IsOpen;
    public bool IsNavigating => _lookDrag || _orbitDrag || _panDrag;
    public bool PointerOverViewport => _areaWorld.W > 8 && _areaWorld.Contains(Ui.PointerPosition);

    // ================================================================ construction
    public SceneViewPanel(EditorApplication app) : base(app)
    {
        Name = "scene.root";
        _bView = Tool("View", "hand", TransformTool.View, "View tool (Q)");
        _bMove = Tool("Move", "move", TransformTool.Move, "Move tool (W)");
        _bRotate = Tool("Rotate", "rotate", TransformTool.Rotate, "Rotate tool (E)");
        _bScale = Tool("Scale", "scale", TransformTool.Scale, "Scale tool (R)");
        _bTransform = Tool("Transform", "transform", TransformTool.Transform, "Transform tool (Y) — move, rotate and scale together");
        _bSpace = new Button("Global", null, ButtonVariant.Default, "local") { Name = "sc_space", FontSize = 13f };
        _bSpace.Clicked = () => { St.LocalSpace = !St.LocalSpace; };
        _bSpace.AddBinding(() => { string t = St.LocalSpace ? "Local" : "Global"; if (_bSpace.Text != t) _bSpace.Text = t; _bSpace.Tooltip = St.LocalSpace ? "Transform space: Local (object axes) — click to switch to Global" : "Transform space: Global (world axes) — click to switch to Local"; });
        _bSnap = new IconButton("snap", () => St.SnapEnabled = !St.SnapEnabled) { Name = "sc_snap" };
        _bSnap.BindToggled(() => St.SnapEnabled);
        _bSnap.AddBinding(() => _bSnap.Tooltip = $"Snap increment: move {St.MoveSnap:0.##} · rotate {St.RotateSnap:0.#}° · scale {St.ScaleSnap:0.##}");
        _snapHot = new Hotspot { Name = "sc_snap_settings" };
        _snapHot.Clicked = OpenSnapPopup;
        _snapHot.AddBinding(() => _snapHot.Tooltip = $"Snap increments — Move {St.MoveSnap:0.##} m · Rotate {St.RotateSnap:0.#}° · Scale {St.ScaleSnap:0.##} (click to edit)");
        _bGizmos = new IconButton("component", () => _showGizmos = !_showGizmos) { Name = "sc_gizmos", Tooltip = "Toggle scene gizmos (icons, ranges, colliders, outline)" };
        _bGizmos.BindToggled(() => _showGizmos);
        _bGrid = new IconButton("grid", () => { St.RenderSettings.Grid = !St.RenderSettings.Grid; St.SaveRenderSettings(); }) { Name = "sc_grid", Tooltip = "Toggle grid (Forward+ Gizmos.Grid pass)" };
        _bGrid.BindToggled(() => St.RenderSettings.Grid);
        _bTiles = new IconButton("light", () => { St.RenderSettings.LightComplexityOverlay = !St.RenderSettings.LightComplexityOverlay; St.SaveRenderSettings(); }) { Name = "sc_tiles", Tooltip = "Forward+ light complexity overlay" };
        _bTiles.BindToggled(() => St.RenderSettings.LightComplexityOverlay);
        _bStats = new Button("Stats", () => _showStats = !_showStats, ButtonVariant.Default, "stats") { Name = "sc_stats_toggle", FontSize = 12.5f };
        _bStats.AddBinding(() => _bStats.Tooltip = _showStats ? "Hide the Statistics panel" : "Show the Statistics panel (Unity-style Stats overlay)");
        _camHot = new Hotspot { Name = "scene.cam_info", Tooltip = "Scene camera — FOV, position X/Y/Z · RMB fly, Alt+LMB orbit, MMB pan, wheel zoom, F focus" };
        AddRange(_bView, _bMove, _bRotate, _bScale, _bTransform, _bSpace, _bSnap, _snapHot, _bGizmos, _bGrid, _bTiles, _bStats, _camHot);
    }

    private IconButton Tool(string toolName, string icon, TransformTool tool, string tip)
    {
        var b = new IconButton(icon, () => St.Tool = tool) { Name = "sc_tool_" + toolName, IconSize = 15f, Tooltip = tip };
        b.BindToggled(() => St.Tool == tool);
        return b;
    }

    protected override void OnLayout(UiRect s)
    {
        _size = s;
        St.SceneViewVisible = true; St.SceneViewActiveTab = true;
        float W = s.W, H = s.H;
        _barLocal = new RectF(0, 0, W, SceneToolbarH);
        float ax = Bounds.X, ay = Bounds.Y;
        _areaWorld = new RectF(ax, ay + SceneToolbarH, W, MathF.Max(1f, H - SceneToolbarH));
        St.SceneViewRect = _areaWorld;
        // ---- toolbar place
        float cy = SceneToolbarH * 0.5f, bx = 8f;
        void PlaceBtn(Widget b, float w) { Place(b, bx, cy - 13f, w, 26f); bx += w + 2f; }
        PlaceBtn(_bView, 28f); PlaceBtn(_bMove, 28f); PlaceBtn(_bRotate, 28f); PlaceBtn(_bScale, 28f); PlaceBtn(_bTransform, 28f);
        bx += 7f;
        Place(_bSpace, bx, cy - 13f, 68f, 26f); bx += 68f + 2f;
        PlaceBtn(_bSnap, 28f);
        string snapTxt = $"{St.MoveSnap:0.##} · {St.RotateSnap:0.#}° · {St.ScaleSnap:0.##}";
        float snapW = MathF.Max(86f, TW(snapTxt, 11f, false, true) + 28f);
        Place(_snapHot, bx, cy - 13f, snapW, 26f); bx += snapW + 4f;
        bx += 3f;
        PlaceBtn(_bGizmos, 28f); PlaceBtn(_bGrid, 28f); PlaceBtn(_bTiles, 28f);
        float statsW = 82f, statsX = W - 8f - statsW;
        Place(_bStats, statsX, cy - 13f, statsW, 26f);
        // camera info
        string camTxt = $"FOV {St.SceneCamera.FieldOfView:F0}° · {St.SceneCamera.Position.X:F1}, {St.SceneCamera.Position.Y:F1}, {St.SceneCamera.Position.Z:F1}";
        float camW = TW(camTxt, 11.5f, false, true) + 18f;
        float camX = statsX - 12f - camW;
        if (camX > bx + 8f) { Place(_camHot, camX, cy - 10f, camW, 20f); _camWorld = new RectF(ax + camX, ay + cy - 10f, camW, 20f); }
        else _camWorld = RectF.Empty;
    }
    protected override void OnPaintPanel(UiPainter p) { PaintScene(p); }

    // ================================================================ scene painting
    private void PaintScene(UiPainter p)
    {
        var app = App; var st = St; var t = T; var ui = Ui;
        float W = _size.W, H = _size.H; var ax = Bounds.X; var ay = Bounds.Y;
        // toolbar bg
        p.FillRect(new RectF(ax, ay, W, SceneToolbarH), t.PanelAlt);
        p.FillRect(new RectF(ax, ay + SceneToolbarH - 1f, W, 1f), t.Border);
        PublishRegion("sc_toolbar", new RectF(ax, ay, W, SceneToolbarH));
        // separators + snap readout + camera info + play badge
        float cy = ay + SceneToolbarH * 0.5f;
        if (_camWorld.W > 0)
        {
            p.DrawIcon("camera", _camWorld.X, _camWorld.Center.Y - 7f, 14f, t.TextDim);
            string camTxt = $"FOV {st.SceneCamera.FieldOfView:F0}° · {st.SceneCamera.Position.X:F1}, {st.SceneCamera.Position.Y:F1}, {st.SceneCamera.Position.Z:F1}";
            p.Label(camTxt, _camWorld.X + 18f, CY(_camWorld.Center.Y, 11.5f, false, true), _camWorld.W - 18f, t.TextDim, 11.5f, false, true);
            PublishRegion("scene.cam_info", _camWorld);
            if (st.IsPlaying)
            {
                string ptxt = st.PlayState == PlayState.Paused ? "PAUSED" : "PLAYING";
                float pw = TW(ptxt, 10.5f, true) + 14f;
                var pr = new RectF(_camWorld.X - 8f - pw, cy - 9f, pw, 18f);
                if (pr.X > ax + 280f)
                {
                    p.FillRect(pr, (st.PlayState == PlayState.Paused ? t.Warning : t.Success).WithAlpha(0.9f), 4f);
                    p.Label(ptxt, pr.X, CY(cy, 10.5f, true), pr.W, t.Text, 10.5f, true, false, 1);
                    PublishRegion("scene.play_badge", pr);
                }
            }
        }
        // snap readout drawing (hotspot child is transparent)
        {
            var sr = new RectF(_snapHot.Bounds.X, _snapHot.Bounds.Y, _snapHot.Bounds.W, _snapHot.Bounds.H);
            bool hover = _snapHot.IsHovered;
            UiColor bg = hover ? t.ButtonHover : t.InputBg, border = hover ? t.BorderStrong : t.InputBorder;
            // the button itself has no background; draw only when not drawn by us? Hotspot draws nothing so paint here
            p.FillRect(sr, bg, 5f); p.StrokeRect(sr, border, 1f, 5f);
            string snapTxt = $"{st.MoveSnap:0.##} · {st.RotateSnap:0.#}° · {st.ScaleSnap:0.##}";
            p.Label(snapTxt, sr.X + 8f, CY(cy, 11f, false, true), sr.W - 24f, t.Text, 11f, false, true);
            p.DrawIcon("chevron-down", sr.Right - 17f, sr.Center.Y - 6f, 12f, t.TextDim);
            PublishRegion("sc_snap_settings", sr);
        }

        // ---- viewport
        var area = _areaWorld;
        var vp = new RectF(area.X, area.Y, area.W, area.H);
        p.PushClip(vp);
        p.FillRect(vp, UiColor.FromHex("#0B0F14"));
        var result = st.SceneResult;
        if (result != null && result.HasScene && result.Width > 0)
        {
            p.Texture(result.OutputTextureId, vp, null, 0f, flipY: true);
            PublishRegion("viewport.scene", vp);
            float aspect = vp.W / MathF.Max(1f, vp.H);
            var camInfo = st.SceneCamera.ToInfo(aspect);
            bool overStats = _showStats && StatsOverlayRect(area).Contains(Ui.PointerPosition);
            bool hovered = vp.Contains(Ui.PointerPosition) && !Ui.HasBlockingOverlay && !overStats;
            _hoverEnabled = hovered;
            if (!hovered) { _hoverHandle = GizmoHandle.None; _hoverAxis = -1; }
            if (st.RenderSettings.LightComplexityOverlay) DrawLightTiles(p, area);
            if (_showGizmos) { DrawSelectionVisuals(p, area, camInfo); DrawActorIcons(p, camInfo, area); }
            if (_hoverEnabled && !_gizmoDragging && !IsNavigating && st.Selection.Count > 0 && st.Tool != TransformTool.View)
            {
                _hoverHandle = GizmoHandle.None; _hoverAxis = -1;
                HitGizmo(camInfo, area, Ui.PointerPosition, out _hoverHandle, out _hoverAxis);
            }
            if (_showGizmos && st.Selection.Count > 0 && st.Tool != TransformTool.View && !IsNavigating) DrawTransformGizmo(p, area, camInfo);
            DrawHud(p, area, camInfo);
        }
        else p.Label("Rendering scene…", vp.X, vp.Y + vp.H * 0.5f - 10f, vp.W, t.TextDim, t.BaseFontSize, false, false, 1);
        p.PopClip();
        _ = W; _ = H; _ = app;
    }

    // ================================================================ snap popup
    private void OpenSnapPopup()
    {
        if (SnapOpen) return;
        var content = new SnapPopup(App);
        var anchor = new RectF(Bounds.X + _snapHot.Bounds.X, Bounds.Y + SceneToolbarH + 2f, 0, 0);
        _snapHandle = Ui.Overlay.Show(content, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = anchor, Gap = 0f, Flip = false, ClampToViewport = true });
    }

    private sealed class SnapPopup : FreePanel
    {
        private readonly NumericField _move, _rotate, _scale;
        private readonly Label _title, _note;
        private const float W = 264f, H = 148f;
        public SnapPopup(EditorApplication app)
        {
            Name = "popup.root"; Width = W;
            var t = app.Ui.Theme; var st = app.State;
            Background = t.PopupBg; BorderColor = t.BorderStrong; BorderThickness = 1f; CornerRadius = t.CornerRadius + 1f;
            _title = new Label("Snap increments", 11.5f, t.Text, bold: true, mono: true) { Name = "sc_snap.title" };
            _move = new NumericField { Name = "snap_move", Speed = 0.01f, Min = 0.01f, Max = 100f, Format = "0.###" };
            _move.BindValue(() => st.MoveSnap, v => { float nv = Math.Clamp(v, 0.01f, 100f); if (MathF.Abs(nv - st.MoveSnap) > 1e-6f) st.MoveSnap = nv; });
            _rotate = new NumericField { Name = "snap_rotate", Speed = 0.5f, Min = 1f, Max = 90f, Format = "0.#" };
            _rotate.BindValue(() => st.RotateSnap, v => { float nv = Math.Clamp(v, 1f, 90f); if (MathF.Abs(nv - st.RotateSnap) > 1e-6f) st.RotateSnap = nv; });
            _scale = new NumericField { Name = "snap_scale", Speed = 0.01f, Min = 0.01f, Max = 10f, Format = "0.##" };
            _scale.BindValue(() => st.ScaleSnap, v => { float nv = Math.Clamp(v, 0.01f, 10f); if (MathF.Abs(nv - st.ScaleSnap) > 1e-6f) st.ScaleSnap = nv; });
            _note = new Label("Applies to gizmo drags while Snap is on", 10.5f, t.TextDim, mono: true) { Name = "sc_snap.note" };
            AddRange(_title, _move, _rotate, _scale, _note);
        }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(W, H);
        protected override void ArrangeCore(UiRect rect)
        {
            base.ArrangeCore(rect); // ensure ContentRect known
            float x = 12f, cw = W - 24f;
            // place relative to our ContentRect (local slots)
            _title.Width = cw;
            PlaceAt(_title, x, 10f, cw, 16f);
            PlaceAt(_move, x + 88f, 34f, cw - 88f, 24f);
            PlaceAt(_rotate, x + 88f, 64f, cw - 88f, 24f);
            PlaceAt(_scale, x + 88f, 94f, cw - 88f, 24f);
            PlaceAt(_note, x, 124f, cw, 16f);
            base.ArrangeCore(rect);
        }
        private void PlaceAt(Widget w, float x, float y, float ww, float hh)
        {
            // children of FreePanel use local slots relative to the panel content origin
            if (w.Parent != this) Add(w);
            w.Measure(BoxConstraints.Tight(ww, hh));
            w.Arrange(new RectF(ContentRect.X + x, ContentRect.Y + y, ww, hh));
        }
        protected override void OnPaint(UiPainter p)
        {
            p.Shadow(new RectF(Bounds.X, Bounds.Y + 3f, Bounds.W, Bounds.H), CornerRadius, 16f, 0.55f);
            base.OnPaint(p);
            var t = Ui?.Theme ?? UiTheme.Graphite();
            float x = Bounds.X + 12f;
            float cy = Bounds.Y + 34f + 12f; float fs = t.SmallFontSize;
            var pt = Ui?.Painter;
            p.Label("Move (m)", x, pt != null ? pt.TextCenterY(cy, fs) : cy - 8f, 84f, t.TextDim, fs);
            p.Label("Rotate (°)", x, pt != null ? pt.TextCenterY(cy + 30f, fs) : cy + 22f, 84f, t.TextDim, fs);
            p.Label("Scale", x, pt != null ? pt.TextCenterY(cy + 60f, fs) : cy + 52f, 84f, t.TextDim, fs);
        }
    }

    // ================================================================ navigation
    public override void OnPointerPressed(PointerEvent e)
    {
        var st = St;
        if (!_areaWorld.Contains(e.Position) || Ui.HasBlockingOverlay) return;
        if (_showStats && StatsOverlayRect(_areaWorld).Contains(e.Position)) return;
        if (e.Button == UiMouseButton.Right && !e.HasAlt) { _lookDrag = true; _navLast = e.Position; CapturePointer(); e.Handle(); return; }
        if (e.Button == UiMouseButton.Left && e.HasAlt) { _orbitDrag = true; _navLast = e.Position; CapturePointer(); e.Handle(); return; }
        if (e.Button == UiMouseButton.Middle) { _panDrag = true; _navLast = e.Position; CapturePointer(); e.Handle(); return; }
        if (e.Button == UiMouseButton.Left && st.Scene != null)
        {
            var camInfo = st.SceneCamera.ToInfo(_areaWorld.W / MathF.Max(1f, _areaWorld.H));
            if (_gizmoDragging) return;
            bool canGizmo = _showGizmos && st.Selection.Count > 0 && st.Tool != TransformTool.View;
            if (canGizmo)
            {
                HitGizmo(camInfo, _areaWorld, e.Position, out _hoverHandle, out _hoverAxis);
                if (_hoverHandle != GizmoHandle.None) { BeginGizmoDrag(camInfo, _areaWorld, e.Position, st); CapturePointer(); e.Handle(); return; }
            }
            PickAt(_areaWorld, camInfo, e.Position, e.HasCtrl || e.HasShift);
            e.Handle(); return;
        }
    }

    public override void OnPointerMove(PointerEvent e)
    {
        var st = St;
        if (_gizmoDragging)
        {
            var camInfo = st.SceneCamera.ToInfo(_areaWorld.W / MathF.Max(1f, _areaWorld.H));
            UpdateGizmoDrag(camInfo, _areaWorld, e.Position, st);
            return;
        }
        if (_lookDrag || _orbitDrag || _panDrag)
        {
            var cam = st.SceneCamera; float dx = e.Position.X - _navLast.X, dy = e.Position.Y - _navLast.Y; _navLast = e.Position;
            if (_lookDrag)
            {
                cam.YawDegrees -= dx * 0.16f; cam.PitchDegrees = Math.Clamp(cam.PitchDegrees - dy * 0.16f, -88f, 88f);
                cam.FocusPoint = cam.Position + cam.Forward * cam.FocusDistance;
                st.Hint($"Scene camera  pos ({cam.Position.X:F1}, {cam.Position.Y:F1}, {cam.Position.Z:F1})");
            }
            else if (_orbitDrag)
            {
                cam.YawDegrees -= dx * 0.22f; cam.PitchDegrees = Math.Clamp(cam.PitchDegrees - dy * 0.22f, -86f, 86f);
                float dist = Vector3.Distance(cam.Position, cam.FocusPoint); dist = Math.Clamp(dist, 0.3f, 300f);
                cam.Position = cam.FocusPoint - cam.Forward * dist; cam.FocusDistance = dist;
            }
            else if (_panDrag)
            {
                float scale = MathF.Max(0.5f, cam.FocusDistance) * 0.0016f;
                var delta = -cam.Right * dx * scale + cam.Up * dy * scale;
                cam.Position += delta; cam.FocusPoint += delta;
            }
        }
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (_gizmoDragging && e.Button == UiMouseButton.Left)
        {
            _gizmoDragging = false; _dragHandle = GizmoHandle.None; _dragAxis = -1; St.Hint(""); ReleasePointer(); return;
        }
        if (e.Button == UiMouseButton.Right && _lookDrag) { _lookDrag = false; ReleasePointer(); }
        else if (e.Button == UiMouseButton.Left && _orbitDrag) { _orbitDrag = false; ReleasePointer(); }
        else if (e.Button == UiMouseButton.Middle && _panDrag) { _panDrag = false; ReleasePointer(); }
    }

    public override void OnPointerWheel(WheelEvent e)
    {
        if (!_areaWorld.Contains(e.Position) || Ui.HasBlockingOverlay || _gizmoDragging) return;
        if (_showStats && StatsOverlayRect(_areaWorld).Contains(e.Position)) return;
        var cam = St.SceneCamera;
        float step = e.DeltaY * MathF.Max(0.35f, cam.FocusDistance * 0.12f);
        cam.Position += cam.Forward * step; cam.FocusPoint = cam.Position + cam.Forward * MathF.Max(0.2f, cam.FocusDistance);
        e.Handle();
    }

    public override void OnTick(float dt)
    {
        if (!_lookDrag) return;
        var cam = St.SceneCamera; var ui = Ui;
        float speed = MathF.Max(1.5f, cam.FocusDistance * 0.55f) * (ui.ShiftDown ? 3.2f : 1f) * dt;
        Vector3 move = Vector3.Zero;
        if (ui.IsKeyDown(UiKey.W)) move += cam.Forward; if (ui.IsKeyDown(UiKey.S)) move -= cam.Forward;
        if (ui.IsKeyDown(UiKey.D)) move += cam.Right; if (ui.IsKeyDown(UiKey.A)) move -= cam.Right;
        if (ui.IsKeyDown(UiKey.E)) move += Vector3.UnitY; if (ui.IsKeyDown(UiKey.Q)) move -= Vector3.UnitY;
        if (move.LengthSquared() > 0.0001f) { cam.Position += Vector3.Normalize(move) * speed; cam.FocusPoint = cam.Position + cam.Forward * cam.FocusDistance; }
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
    private static UiColor AxisColor(int axis, bool highlight = false) => highlight ? UiColor.FromHex("#FFE066") : axis == 0 ? UiColor.FromHex("#F2645A") : axis == 1 ? UiColor.FromHex("#63D471") : UiColor.FromHex("#4F9BFF");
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
        var st = St; var go = st.SelectedObject;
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

    // ================================================================ gizmo hit testing & drag
    private void HitGizmo(RenderCameraInfo cam, RectF area, Vector2 mouse, out GizmoHandle kind, out int axis)
    {
        kind = GizmoHandle.None; axis = -1;
        var st = St; var primary = st.SelectedObject; if (primary == null) return;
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
        if (move && kind != GizmoHandle.ScaleUniform)
        {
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
            var pt = center + (u * MathF.Cos(ang) + v * MathF.Sin(ang)) * r;
            if (!ClipPoint(cam, ref pt)) { has = false; continue; }
            if (Project(cam, area, pt, out var s, out _)) { if (has) best = MathF.Min(best, DistToSegment(mouse, prev, s)); prev = s; has = true; } else has = false;
        }
        return best;
    }

    private void BeginGizmoDrag(RenderCameraInfo cam, RectF area, Vector2 mouse, EditorState st)
    {
        var primary = st.SelectedObject; if (primary == null) return;
        Vector3 origin = primary.Position; float len = GizmoHandleLength(cam, origin, area);
        GetGizmoAxes(out var ax, out var ay, out var az); var axes = new[] { ax, ay, az };
        _gizmoDragging = true; _dragHandle = _hoverHandle; _dragAxis = _hoverAxis; _gizmoOrigin = origin; _gizmoHandleLen = len;
        _gizmoStarts.Clear();
        foreach (var g in st.Selection) if (g != null) _gizmoStarts.Add(new StartXf { Go = g, Pos = g.Transform.Position, Rot = g.Transform.Rotation, Scale = g.Transform.LocalScale });
        var axisDir = _dragAxis >= 0 ? axes[_dragAxis] : Vector3.Zero;
        _gizmoAxisDir = axisDir;
        switch (_hoverHandle)
        {
            case GizmoHandle.MoveAxis:
            case GizmoHandle.ScaleAxis: RayLineT(cam, area, mouse, origin, axisDir, out _gizmoStartT); break;
            case GizmoHandle.MovePlane: _gizmoPlaneNormal = axisDir; RayPlanePoint(cam, area, mouse, origin, axisDir, out _gizmoStartHit); break;
            case GizmoHandle.RotateAxis:
                if (RayPlanePoint(cam, area, mouse, origin, axisDir, out var h1)) _gizmoStartVec = Vector3.Normalize(h1 - origin);
                else _gizmoStartVec = Vector3.Normalize(Vector3.Cross(axisDir, Vector3.UnitY) + new Vector3(0.01f));
                break;
            case GizmoHandle.RotateView:
                _gizmoAxisDir = cam.ForwardWorld;
                if (RayPlanePoint(cam, area, mouse, origin, cam.ForwardWorld, out var h2)) _gizmoStartVec = Vector3.Normalize(h2 - origin);
                else { GetBasis(cam.ForwardWorld, out var bu, out _); _gizmoStartVec = bu; }
                break;
            case GizmoHandle.ScaleUniform:
                Project(cam, area, origin, out _gizmoOriginScreen, out _);
                _gizmoStartDist = MathF.Max(6f, Vector2.Distance(mouse, _gizmoOriginScreen));
                break;
        }
    }

    private void UpdateGizmoDrag(RenderCameraInfo cam, RectF area, Vector2 mouse, EditorState st)
    {
        bool snap = st.SnapEnabled; float snapM = MathF.Max(0.001f, st.MoveSnap), snapR = MathF.Max(0.1f, st.RotateSnap), snapS = MathF.Max(0.01f, st.ScaleSnap);
        switch (_dragHandle)
        {
            case GizmoHandle.MoveAxis:
                if (RayLineT(cam, area, mouse, _gizmoOrigin, _gizmoAxisDir, out float tNow))
                {
                    float d = tNow - _gizmoStartT; if (snap) d = MathF.Round(d / snapM) * snapM;
                    var delta = _gizmoAxisDir * d;
                    foreach (var s in _gizmoStarts) if (s.Go != null) s.Go.Transform.Position = s.Pos + delta;
                    st.Hint($"Move {AxisName(_dragAxis)}: {d:F3}");
                }
                break;
            case GizmoHandle.MovePlane:
                if (RayPlanePoint(cam, area, mouse, _gizmoOrigin, _gizmoPlaneNormal, out var hp))
                {
                    var delta = hp - _gizmoStartHit;
                    if (snap) delta = new Vector3(MathF.Round(delta.X / snapM) * snapM, MathF.Round(delta.Y / snapM) * snapM, MathF.Round(delta.Z / snapM) * snapM);
                    foreach (var s in _gizmoStarts) if (s.Go != null) s.Go.Transform.Position = s.Pos + delta;
                    st.Hint($"Move {AxisName((_dragAxis + 1) % 3)}{AxisName((_dragAxis + 2) % 3)}: {delta.X:F2}, {delta.Y:F2}, {delta.Z:F2}");
                }
                break;
            case GizmoHandle.RotateAxis:
            case GizmoHandle.RotateView:
                if (RayPlanePoint(cam, area, mouse, _gizmoOrigin, _gizmoAxisDir, out var hr))
                {
                    var curVec = Vector3.Normalize(hr - _gizmoOrigin);
                    float angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(_gizmoStartVec, curVec), _gizmoAxisDir), Vector3.Dot(_gizmoStartVec, curVec));
                    if (snap) angle = MathF.Round(angle * MathUtil.Rad2Deg / snapR) * snapR * MathUtil.Deg2Rad;
                    foreach (var s in _gizmoStarts) { if (s.Go == null) continue; var dq = Quaternion.CreateFromAxisAngle(_gizmoAxisDir, angle); s.Go.Transform.Rotation = MathUtil.ApplyLocalDelta(s.Rot, dq); }
                    st.Hint($"Rotate {(_dragHandle == GizmoHandle.RotateView ? "View" : AxisName(_dragAxis))} {MathUtil.Rad2Deg * angle:F1}°");
                }
                break;
            case GizmoHandle.ScaleAxis:
                if (RayLineT(cam, area, mouse, _gizmoOrigin, _gizmoAxisDir, out float ts))
                {
                    float factor = Math.Clamp(1f + (ts - _gizmoStartT) / MathF.Max(0.001f, _gizmoHandleLen), 0.05f, 25f);
                    if (snap) factor = MathF.Max(snapS, MathF.Round(factor / snapS) * snapS);
                    foreach (var s in _gizmoStarts)
                    {
                        if (s.Go == null) continue;
                        var sc = s.Scale;
                        if (_dragAxis == 0) sc.X *= factor; else if (_dragAxis == 1) sc.Y *= factor; else sc.Z *= factor;
                        s.Go.Transform.LocalScale = sc;
                    }
                    st.Hint($"Scale {AxisName(_dragAxis)}: {factor:F2}×");
                }
                break;
            case GizmoHandle.ScaleUniform:
                Project(cam, area, _gizmoOrigin, out var os, out _);
                float f = Math.Clamp(Vector2.Distance(mouse, os) / _gizmoStartDist, 0.05f, 25f);
                if (snap) f = MathF.Max(snapS, MathF.Round(f / snapS) * snapS);
                foreach (var s in _gizmoStarts) if (s.Go != null) s.Go.Transform.LocalScale = s.Scale * f;
                st.Hint($"Scale: {f:F2}×");
                break;
        }
    }

    // ================================================================ drawing: gizmo & rings
    private void DrawTransformGizmo(UiPainter p, RectF area, RenderCameraInfo cam)
    {
        var st = St; var primary = st.SelectedObject; if (primary == null) return;
        Vector3 origin = primary.Position; float len = GizmoHandleLength(cam, origin, area);
        GetGizmoAxes(out var ax, out var ay, out var az); var axes = new[] { ax, ay, az };
        if (!Project(cam, area, origin, out var o, out _)) return;
        var tool = st.Tool;
        bool move = tool == TransformTool.Move || tool == TransformTool.Transform;
        bool rot = tool == TransformTool.Rotate || tool == TransformTool.Transform;
        bool scale = tool == TransformTool.Scale || tool == TransformTool.Transform;
        bool combined = tool == TransformTool.Transform;
        bool Hot(GizmoHandle kind, int axis) => _gizmoDragging ? (_dragHandle == kind && _dragAxis == axis) : (_hoverHandle == kind && _hoverAxis == axis);
        UiColor Col(int axis, bool hi) => AxisColor(axis, hi);
        var yellow = UiColor.FromHex("#FFE066");
        var t = T;
        PublishRegion("gizmo.origin", new RectF(o.X - 8, o.Y - 8, 16, 16));
        if (rot)
        {
            float rl = combined ? len * 0.95f : len;
            for (int a = 0; a < 3; a++)
            {
                bool hi = Hot(GizmoHandle.RotateAxis, a);
                DrawRing(p, cam, area, origin, axes[a], rl, Col(a, hi), hi ? 3.2f : 2.4f);
                GetBasis(axes[a], out var ru, out _);
                if (Project(cam, area, origin + ru * rl, out var ra, out _)) PublishRegion("gizmo.ring." + AxisName(a), new RectF(ra.X - 7, ra.Y - 7, 14, 14));
            }
            bool vh = Hot(GizmoHandle.RotateView, -1);
            DrawRing(p, cam, area, origin, cam.ForwardWorld, rl * 1.16f, vh ? yellow : t.Text.WithAlpha(0.8f), vh ? 3.2f : 2.0f);
            { GetBasis(cam.ForwardWorld, out var vu, out _); if (Project(cam, area, origin + vu * rl * 1.16f, out var va, out _)) PublishRegion("gizmo.ring.view", new RectF(va.X - 7, va.Y - 7, 14, 14)); }
        }
        if (move)
        {
            for (int n = 0; n < 3; n++)
            {
                int a = (n + 1) % 3, b = (n + 2) % 3;
                if (!Project(cam, area, origin + (axes[a] + axes[b]) * (0.3f * len), out var ps, out _)) continue;
                bool hi = Hot(GizmoHandle.MovePlane, n); var c = Col(n, hi);
                p.FillRect(new RectF(ps.X - 6, ps.Y - 6, 12, 12), c.WithAlpha(hi ? 0.55f : 0.20f), 1.5f);
                p.StrokeRect(new RectF(ps.X - 6, ps.Y - 6, 12, 12), c, 1.7f, 1.5f);
            }
            for (int a = 0; a < 3; a++)
            {
                if (!Project(cam, area, origin + axes[a] * len, out var tip, out _)) continue;
                bool hi = Hot(GizmoHandle.MoveAxis, a); var c = Col(a, hi);
                var dir = tip - o; float dl = dir.Length(); if (dl < 8f) continue; dir /= dl;
                var shaftEnd = tip - dir * 13f; var n2 = Perp(dir);
                p.Line(o.X, o.Y, shaftEnd.X, shaftEnd.Y, c, hi ? 3.4f : 2.6f);
                p.Triangle(tip, shaftEnd + n2 * 5.4f, shaftEnd - n2 * 5.4f, c);
                PublishRegion("gizmo.move." + AxisName(a), new RectF(tip.X - 8, tip.Y - 8, 16, 16));
            }
        }
        if (scale)
        {
            float sl = combined ? len * 0.62f : len;
            for (int a = 0; a < 3; a++)
            {
                if (!Project(cam, area, origin + axes[a] * sl, out var tip, out _)) continue;
                bool hi = Hot(GizmoHandle.ScaleAxis, a); var c = Col(a, hi);
                p.Line(o.X, o.Y, tip.X, tip.Y, c, hi ? 3.2f : (combined ? 1.8f : 2.6f));
                p.FillRect(new RectF(tip.X - 5, tip.Y - 5, 10, 10), c, 1.5f);
                PublishRegion("gizmo.scale." + AxisName(a), new RectF(tip.X - 8, tip.Y - 8, 16, 16));
            }
            bool uni = Hot(GizmoHandle.ScaleUniform, -1); var uc = uni ? yellow : t.Text;
            p.FillRect(new RectF(o.X - 5.5f, o.Y - 5.5f, 11f, 11f), t.PanelBg, 1.5f);
            p.FillRect(new RectF(o.X - 4.5f, o.Y - 4.5f, 9f, 9f), uc.WithAlpha(uni ? 0.9f : 0.45f), 1.2f);
            p.StrokeRect(new RectF(o.X - 5.5f, o.Y - 5.5f, 11f, 11f), uc, 1.7f, 1.5f);
            PublishRegion("gizmo.scale.center", new RectF(o.X - 8, o.Y - 8, 16, 16));
        }
        else if (rot || move) p.Circle(o.X, o.Y, 2.2f, t.PanelBg);
    }

    private void DrawRing(UiPainter p, RenderCameraInfo cam, RectF area, Vector3 center, Vector3 axis, float r, UiColor col, float th)
    {
        GetBasis(axis, out var u, out var v);
        Vector2 prev = default; bool has = false; const int seg = 64;
        for (int i = 0; i <= seg; i++)
        {
            float ang = MathF.PI * 2f * i / seg;
            var pt = center + (u * MathF.Cos(ang) + v * MathF.Sin(ang)) * r;
            if (!ClipPoint(cam, ref pt)) { has = false; continue; }
            if (Project(cam, area, pt, out var s, out _)) { if (has) p.Line(prev.X, prev.Y, s.X, s.Y, col, th); prev = s; has = true; } else has = false;
        }
    }

    // ================================================================ selection visuals (colliders / lights / cameras / outline)
    private void DrawSelectionVisuals(UiPainter p, RectF area, RenderCameraInfo cam)
    {
        var st = St; var t = T;
        UiColor lightCol = UiColor.FromHex("#FFC857"), selCol = t.Accent, cc = UiColor.FromHex("#6FE3A1");
        foreach (var go in st.Selection.ToList())
        {
            if (go == null) continue;
            bool hasCollider = false;
            if (go.TryGetComponent<BoxCollider>(out var box)) { DrawWireBox(p, cam, area, box.GetLocalBounds(), go.WorldMatrix, cc, 1.4f); hasCollider = true; }
            if (go.TryGetComponent<SphereCollider>(out var sph))
            {
                var c = go.Transform.Position + Vector3.Transform(sph.Center, go.Transform.Rotation) * Unif(go); float r = sph.Radius * Unif(go);
                DrawWireCircle(p, cam, area, c, Vector3.UnitX, Vector3.UnitY, r, cc, 1.3f); DrawWireCircle(p, cam, area, c, Vector3.UnitX, Vector3.UnitZ, r, cc, 1.3f); DrawWireCircle(p, cam, area, c, Vector3.UnitY, Vector3.UnitZ, r, cc, 1.3f);
                hasCollider = true;
            }
            if (go.TryGetComponent<CapsuleCollider>(out var cap))
            {
                var s = Unif(go); var c = go.Transform.Position + Vector3.Transform(cap.Center, go.Transform.Rotation) * s; float r = cap.Radius * s; float hh = MathF.Max(cap.Height * s * 0.5f - r, 0f);
                var up = go.Transform.Up; var top = c + up * hh; var bot = c - up * hh;
                DrawWireCircle(p, cam, area, top, go.Transform.Right, go.Transform.Forward, r, cc, 1.3f); DrawWireCircle(p, cam, area, bot, go.Transform.Right, go.Transform.Forward, r, cc, 1.3f);
                DrawLine3D(p, cam, area, top + go.Transform.Right * r, bot + go.Transform.Right * r, cc, 1.2f); DrawLine3D(p, cam, area, top - go.Transform.Right * r, bot - go.Transform.Right * r, cc, 1.2f);
                DrawLine3D(p, cam, area, top + go.Transform.Forward * r, bot + go.Transform.Forward * r, cc, 1.2f); DrawLine3D(p, cam, area, top - go.Transform.Forward * r, bot - go.Transform.Forward * r, cc, 1.2f);
                hasCollider = true;
            }
            if (hasCollider && Project(cam, area, go.Transform.Position, out var colSp, out _)) PublishRegion("gizmo.collider." + go.Name, new RectF(colSp.X - 8, colSp.Y - 8, 16, 16));
            DrawSelectionOutline(p, cam, area, go);
        }
        if (st.Scene == null) return;
        foreach (var light in st.Scene.FindComponents<Light>())
        {
            if (!light.GameObject.ActiveInHierarchy) continue;
            if (!st.Selection.Contains(light.GameObject)) continue;
            var pos = light.Position;
            if (light.Type == LightType.Directional) { DrawLine3D(p, cam, area, pos, pos + light.Direction * 2.2f, lightCol, 1.6f); DrawArrow3D(p, cam, area, pos + light.Direction * 2.2f, light.Direction, 0.25f, lightCol); DrawWireCircle(p, cam, area, pos, Vector3.UnitX, Vector3.UnitZ, 0.45f, lightCol, 1.2f); }
            else
            {
                float r = light.Range; UiColor rc = lightCol.WithAlpha(0.55f);
                DrawWireCircle(p, cam, area, pos, Vector3.UnitX, Vector3.UnitZ, r, rc, 1.2f); DrawWireCircle(p, cam, area, pos, Vector3.UnitX, Vector3.UnitY, r, rc, 1.2f); DrawWireCircle(p, cam, area, pos, Vector3.UnitY, Vector3.UnitZ, r, rc, 1.2f);
                if (light.Type == LightType.Spot) { float half = light.SpotAngle * 0.5f * MathUtil.Deg2Rad; GetBasis(light.Direction, out var u, out var v); for (int i = 0; i < 4; i++) { float a = i * MathF.PI * 0.5f; var off = (u * MathF.Cos(a) + v * MathF.Sin(a)) * (r * MathF.Sin(half)) + light.Direction * (r * MathF.Cos(half)); DrawLine3D(p, cam, area, pos, pos + off, lightCol.WithAlpha(0.45f), 1.2f); } }
            }
        }
        foreach (var c in st.Scene.FindComponents<Camera>())
        {
            if (!c.GameObject.ActiveInHierarchy) continue;
            if (!st.Selection.Contains(c.GameObject)) continue;
            var pos = c.Transform.Position; var fwd = c.Forward; var up = c.Up; var right = MathUtil.SafeNormalize(Vector3.Cross(fwd, up));
            float aspect = 16f / 9f; float tanH = MathF.Tan(c.FieldOfView * 0.5f * MathUtil.Deg2Rad);
            float nearD = 0.6f, farD = 1.9f; float nh = nearD * tanH, nw = nh * aspect, fh = farD * tanH, fw = fh * aspect;
            Vector3 nc = pos + fwd * nearD, fc = pos + fwd * farD;
            var n0 = nc - right * nw + up * nh; var n1 = nc + right * nw + up * nh; var n2 = nc + right * nw - up * nh; var n3 = nc - right * nw - up * nh;
            var f0 = fc - right * fw + up * fh; var f1 = fc + right * fw + up * fh; var f2 = fc + right * fw - up * fh; var f3 = fc - right * fw - up * fh;
            const float th = 1.6f;
            DrawLine3D(p, cam, area, n0, n1, selCol, th); DrawLine3D(p, cam, area, n1, n2, selCol, th); DrawLine3D(p, cam, area, n2, n3, selCol, th); DrawLine3D(p, cam, area, n3, n0, selCol, th);
            DrawLine3D(p, cam, area, n0, f0, selCol, th); DrawLine3D(p, cam, area, n1, f1, selCol, th); DrawLine3D(p, cam, area, n2, f2, selCol, th); DrawLine3D(p, cam, area, n3, f3, selCol, th);
            DrawLine3D(p, cam, area, f0, f1, selCol, th); DrawLine3D(p, cam, area, f1, f2, selCol, th); DrawLine3D(p, cam, area, f2, f3, selCol, th); DrawLine3D(p, cam, area, f3, f0, selCol, th);
        }
    }

    private void DrawActorIcons(UiPainter p, RenderCameraInfo cam, RectF area)
    {
        var st = St; var t = T; if (st.Scene == null) return;
        UiColor lightCol = UiColor.FromHex("#FFC857"), camCol = UiColor.FromHex("#8FC7FF");
        foreach (var light in st.Scene.FindComponents<Light>())
        {
            if (!light.GameObject.ActiveInHierarchy) continue;
            if (!Project(cam, area, light.Position, out var sp, out _)) continue;
            bool selected = st.Selection.Contains(light.GameObject);
            var iconRect = new RectF(sp.X - 11, sp.Y - 11, 22, 22);
            PublishRegion("scene.icon.light." + light.GameObject.Name, iconRect);
            if (selected) PublishRegion("gizmo.light." + light.GameObject.Name, iconRect);
            float r = selected ? 11f : 9.5f;
            p.Circle(sp.X, sp.Y, r, t.PopupBg.WithAlpha(selected ? 0.92f : 0.62f));
            p.StrokeRect(new RectF(sp.X - r, sp.Y - r, r * 2f, r * 2f), selected ? t.Accent : lightCol.WithAlpha(0.6f), selected ? 1.5f : 1f, r);
            p.DrawIcon(light.Type == LightType.Directional ? "sun" : "light", sp.X - 7, sp.Y - 7, 14, lightCol.WithAlpha(selected ? 1f : 0.85f));
        }
        foreach (var c in st.Scene.FindComponents<Camera>())
        {
            if (!c.GameObject.ActiveInHierarchy) continue;
            if (!Project(cam, area, c.Transform.Position, out var sp, out _)) continue;
            bool selected = st.Selection.Contains(c.GameObject);
            var iconRect = new RectF(sp.X - 11, sp.Y - 11, 22, 22);
            PublishRegion("scene.icon.camera." + c.GameObject.Name, iconRect);
            if (selected) PublishRegion("gizmo.camera." + c.GameObject.Name, iconRect);
            float r = selected ? 11f : 9.5f;
            p.Circle(sp.X, sp.Y, r, t.PopupBg.WithAlpha(selected ? 0.92f : 0.62f));
            p.StrokeRect(new RectF(sp.X - r, sp.Y - r, r * 2f, r * 2f), selected ? t.Accent : camCol.WithAlpha(0.6f), selected ? 1.5f : 1f, r);
            p.DrawIcon("camera", sp.X - 7, sp.Y - 7, 14, camCol.WithAlpha(selected ? 1f : 0.85f));
        }
    }

    private void DrawSelectionOutline(UiPainter p, RenderCameraInfo cam, RectF area, GameObject go)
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
                var pos = mesh.Positions[i]; var w = mesh.BoneWeights[i]; var acc = Vector3.Zero;
                int b0 = mesh.BoneIndices[i * 4], b1 = mesh.BoneIndices[i * 4 + 1], b2 = mesh.BoneIndices[i * 4 + 2], b3 = mesh.BoneIndices[i * 4 + 3];
                if (w.X > 0 && b0 >= 0 && b0 < skin.Length) acc += Vector3.Transform(pos, skin[b0]) * w.X;
                if (w.Y > 0 && b1 >= 0 && b1 < skin.Length) acc += Vector3.Transform(pos, skin[b1]) * w.Y;
                if (w.Z > 0 && b2 >= 0 && b2 < skin.Length) acc += Vector3.Transform(pos, skin[b2]) * w.Z;
                if (w.W > 0 && b3 >= 0 && b3 < skin.Length) acc += Vector3.Transform(pos, skin[b3]) * w.W;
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
        UiColor line = UiColor.FromHex("#FF9432"), glow = line.WithAlpha(0.26f);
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
                p.Line(pa.X, pa.Y, pb.X, pb.Y, glow, 5.2f);
                p.Line(pa.X, pa.Y, pb.X, pb.Y, line, 2.0f);
            }
        }
    }

    private bool TryGetRenderMesh(GameObject go, out MeshData mesh, out Matrix4x4[] skin)
    {
        mesh = null; skin = null;
        var mf = go.GetComponent<MeshFilter>(); var mr = go.GetComponent<MeshRenderer>();
        var smr = go.GetComponent<SkinnedMeshRenderer>();
        if (mf != null && mf.Enabled && mr != null && mr.Enabled) { try { mesh = mf.LoadMesh(App.Db); } catch { mesh = null; } }
        else if (smr != null && smr.Enabled)
        {
            try { mesh = smr.LoadMesh(App.Db); } catch { mesh = null; }
            if (mesh != null) skin = LinkEngine.Runtime.SceneRenderExtractor.ComputeSkinMatrices(smr, App.Db);
        }
        return mesh != null;
    }

    private MeshEdges GetEdgeAdjacency(MeshData mesh)
    {
        if (_meshEdges.TryGetValue(mesh, out var cached)) return cached;
        var map = new Dictionary<long, int>();
        var a = new List<int>(); var b = new List<int>(); var t0 = new List<int>(); var t1 = new List<int>();
        var idx = mesh.Indices; int tc = idx.Count / 3;
        void AddEdge(int u, int v, int tri)
        {
            if (u == v) return;
            int lo = Math.Min(u, v), hi = Math.Max(u, v); long key = ((long)lo << 32) | (uint)hi;
            if (map.TryGetValue(key, out int e)) { t1[e] = tri; return; }
            map[key] = a.Count; a.Add(lo); b.Add(hi); t0.Add(tri); t1.Add(-1);
        }
        for (int t = 0; t < tc; t++) { int i0 = idx[t * 3], i1 = idx[t * 3 + 1], i2 = idx[t * 3 + 2]; AddEdge(i0, i1, t); AddEdge(i1, i2, t); AddEdge(i2, i0, t); }
        var res = new MeshEdges { Count = a.Count, A = a.ToArray(), B = b.ToArray(), T0 = t0.ToArray(), T1 = t1.ToArray() };
        _meshEdges[mesh] = res; return res;
    }

    private static float Unif(GameObject go) { var s = go.Transform.LossyScale; return (MathF.Abs(s.X) + MathF.Abs(s.Y) + MathF.Abs(s.Z)) / 3f; }

    private void DrawLine3D(UiPainter p, RenderCameraInfo cam, RectF area, Vector3 a, Vector3 b, UiColor col, float th)
    {
        if (!ClipNear(cam, ref a, ref b)) return;
        if (Project(cam, area, a, out var pa, out _) && Project(cam, area, b, out var pb, out _)) p.Line(pa.X, pa.Y, pb.X, pb.Y, col, th);
    }
    private static bool ClipNear(RenderCameraInfo cam, ref Vector3 a, ref Vector3 b)
    {
        float da = Vector3.Dot(a - cam.Position, cam.ForwardWorld), db = Vector3.Dot(b - cam.Position, cam.ForwardWorld); float near = 0.06f;
        if (da < near && db < near) return false;
        if (da < near) { float t = (near - da) / (db - da); a = a + (b - a) * t; }
        else if (db < near) { float t = (near - db) / (da - db); b = b + (a - b) * t; }
        return true;
    }
    private void DrawArrow3D(UiPainter p, RenderCameraInfo cam, RectF area, Vector3 tip, Vector3 dir, float size, UiColor col)
    {
        GetBasis(dir, out var u, out _);
        var p1 = tip - dir * size + u * size * 0.45f; var p2 = tip - dir * size - u * size * 0.45f;
        DrawLine3D(p, cam, area, tip, p1, col, 1.6f); DrawLine3D(p, cam, area, tip, p2, col, 1.6f);
    }
    private void DrawWireBox(UiPainter p, RenderCameraInfo cam, RectF area, Bounds3 b, Matrix4x4 m, UiColor col, float th)
    {
        var c = b.Corners(); var w = new Vector3[8]; for (int i = 0; i < 8; i++) w[i] = Vector3.Transform(c[i], m);
        void L(int a, int bb) => DrawLine3D(p, cam, area, w[a], w[bb], col, th);
        L(0, 1); L(1, 2); L(2, 3); L(3, 0); L(4, 5); L(5, 6); L(6, 7); L(7, 4); L(0, 4); L(1, 5); L(2, 6); L(3, 7);
    }
    private void DrawWireCircle(UiPainter p, RenderCameraInfo cam, RectF area, Vector3 center, Vector3 u, Vector3 v, float r, UiColor col, float th, int seg = 48)
    {
        Vector2 prev = default; bool has = false;
        for (int i = 0; i <= seg; i++) { float a = MathF.PI * 2f * i / seg; var pt = center + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r; if (!ClipPoint(cam, ref pt)) { has = false; continue; } if (Project(cam, area, pt, out var s, out _)) { if (has) p.Line(prev.X, prev.Y, s.X, s.Y, col, th); prev = s; has = true; } else has = false; }
    }
    private static bool ClipPoint(RenderCameraInfo cam, ref Vector3 pt) => Vector3.Dot(pt - cam.Position, cam.ForwardWorld) > 0.06f;

    // ================================================================ HUD
    private const float StatsW = 252f, StatsH = 202f;
    private static RectF StatsOverlayRect(RectF area) => new(area.X + 12f, area.Y + 12f, MathF.Min(StatsW, MathF.Max(150f, area.W - 24f)), StatsH);

    private void DrawHud(UiPainter p, RectF area, RenderCameraInfo camInfo)
    {
        if (_showStats) DrawStatsOverlay(p, area);
        DrawOrientationGizmo(p, area, camInfo);
        if (St.RenderSettings.LightComplexityOverlay) DrawLightLegend(p, area);
    }

    private void DrawStatsOverlay(UiPainter p, RectF area)
    {
        var app = App; var t = T; var sr = app.State.SceneResult?.Stats; if (sr == null) return;
        var r = StatsOverlayRect(area);
        PublishRegion("sc_stats", r);
        p.FillRect(r, t.PopupBg.WithAlpha(0.82f), 7f);
        p.StrokeRect(r.Inset(0.5f), t.Border.WithAlpha(0.75f), 1f, 7f);
        float x = r.X + 10f, y = r.Y + 8f, cw = r.W - 20f;
        p.Label("Statistics", x, y, cw, t.Text, 11.5f, true, true);
        y += 17f;
        void Row(string key, string val, UiColor? vc = null)
        {
            p.Label(key, x, y, cw, t.TextDim, 10.8f, false, true);
            p.Label(val, x, y, cw, vc ?? t.Text, 10.8f, false, true, 2);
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
        p.Label("Passes", x, y, cw, t.TextDim, 10.5f, false, true); y += 13f;
        foreach (var line in new[] { "Forward+  Shadow → Depth →", "Light Cull → Sky → Opaque →", "Transparent → Tonemap" })
        { p.Label(line, x, y, cw, t.TextDim, 10.3f, false, true); y += 12.5f; }
    }

    private void DrawOrientationGizmo(UiPainter p, RectF area, RenderCameraInfo cam)
    {
        var t = T; float cx = area.Right - 46f, cy = area.Y + 46f, len = 23f;
        PublishRegion("scene.hud.axes", new RectF(cx - 33f, cy - 33f, 66f, 66f));
        p.Circle(cx, cy, 33f, t.PopupBg.WithAlpha(0.72f)); p.StrokeRect(new RectF(cx - 33, cy - 33, 66, 66), t.Border.WithAlpha(0.55f), 1f, 33f);
        var axes = new (Vector3 dir, string label, UiColor col)[] { (Vector3.UnitX, "X", AxisColor(0)), (Vector3.UnitY, "Y", AxisColor(1)), (Vector3.UnitZ, "Z", AxisColor(2)) };
        var items = new List<(float depth, Vector2 p, UiColor col, string label)>();
        foreach (var (dir, label, col) in axes)
        {
            var v = Vector3.TransformNormal(dir, cam.View);
            float dist = -v.Z; var pt = new Vector2(cx + v.X * len, cy - v.Y * len); items.Add((dist, pt, col.WithAlpha(0.95f), label));
        }
        items.Sort((a, b) => a.depth.CompareTo(b.depth));
        foreach (var it in items)
        {
            p.Line(cx, cy, it.p.X, it.p.Y, it.col, 2f); p.Circle(it.p.X, it.p.Y, 8f, it.col);
            p.Label(it.label, it.p.X - 6f, it.p.Y - 7f, 12f, UiColor.White, 10.5f, true, false, 1, false);
        }
        p.Circle(cx, cy, 2.5f, t.Text);
        p.Label("Persp", cx - 30f, cy + 36f, 60f, t.TextDim, 10.5f, false, true, 1, false);
    }

    private void DrawLightTiles(UiPainter p, RectF area)
    {
        var pipeline = App.ScenePipeline; var counts = pipeline.TileLightCounts;
        int cols = pipeline.TileColumns, rows = pipeline.TileRows; if (cols <= 0 || rows <= 0 || counts.Length < cols * rows) return;
        float tw = area.W / cols, th = area.H / rows;
        for (int ty = 0; ty < rows; ty++)
            for (int tx = 0; tx < cols; tx++)
            {
                int c = counts[ty * cols + tx]; if (c <= 0) continue;
                int uiRow = rows - 1 - ty;
                UiColor col = c == 1 ? UiColor.FromHex("#3B82F6") : c == 2 ? UiColor.FromHex("#22C55E") : c == 3 ? UiColor.FromHex("#EAB308") : c <= 5 ? UiColor.FromHex("#F97316") : UiColor.FromHex("#EF4444");
                var r = new RectF(area.X + tx * tw, area.Y + uiRow * th, tw + 0.5f, th + 0.5f);
                p.FillRect(r, col.WithAlpha(0.42f)); p.StrokeRect(r.Inset(0.5f), col.WithAlpha(0.55f), 1f);
                if (tw >= 24 && th >= 18) p.Label(c.ToString(), r.X, r.Center.Y - 7f, r.W, UiColor.White, 11f, true, false, 1, false);
            }
    }

    private void DrawLightLegend(UiPainter p, RectF area)
    {
        var t = T; float w = 250, h = 44; var r = new RectF(area.X + 12, area.Y + (_showStats ? StatsH + 20f : 12f), w, h);
        p.FillRect(r, t.PopupBg.WithAlpha(0.88f), 6f); p.StrokeRect(r.Inset(0.5f), t.Border, 1f, 6f);
        p.Label("Forward+ light complexity (lights / tile)", r.X + 10, r.Y + 6, w - 20, t.Text, 11.5f, true);
        var cols = new[] { ("1", "#3B82F6"), ("2", "#22C55E"), ("3", "#EAB308"), ("4-5", "#F97316"), ("6+", "#EF4444") };
        float x = r.X + 10; foreach (var (label, hex) in cols) { p.FillRect(new RectF(x, r.Y + 25, 12, 11), UiColor.FromHex(hex), 2.5f); p.Label(label, x + 15, r.Y + 23, 0, t.TextDim, 11f); x += 44; }
    }

    // ================================================================ picking
    private bool PickAt(RectF area, RenderCameraInfo cam, Vector2 mouse, bool additive)
    {
        var st = St; if (st.Scene == null) return false;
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
        if (iconHit != null) { if (additive) st.ToggleSelect(iconHit); else st.SelectSingle(iconHit); st.SelectedAsset = AssetRef.None; return true; }
        if (!cam.ScreenPointToRay(mouse - area.TopLeft, area.W, area.H).Direction.Equals(default)) { }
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
                if (Intersect.RayTriangle(lray.Origin, lray.Direction, verts[a], verts[b], verts[c], out float tt, out _, out _, false))
                {
                    var worldPoint = Vector3.Transform(lray.At(tt), world);
                    float wd = (worldPoint - ray.Origin).Length();
                    if (wd < bestDist) { bestDist = wd; best = go; }
                }
            }
        }
        if (best != null) { if (additive) st.ToggleSelect(best); else st.SelectSingle(best); st.SelectedAsset = AssetRef.None; return true; }
        if (!additive) { st.ClearSelection(); st.SelectedAsset = AssetRef.None; }
        return false;
    }
}

/// <summary>Trellis Game view: renders the game camera output texture, overlay pills, the shared FPS HUD and a play-mode overlay button.</summary>
public sealed class GameViewPanel : EditorPanel
{
    private readonly Button _playOverlay;
    private UiRect _size;
    public GameViewPanel(EditorApplication app) : base(app)
    {
        Name = "game.root";
        _playOverlay = new Button("Enter Play Mode", () => App.StartPlay(), ButtonVariant.Primary, "play") { Name = "game_play_overlay" };
        Add(_playOverlay);
    }

    protected override void OnLayout(UiRect s)
    {
        _size = s;
        var st = St;
        st.GameViewVisible = true; st.GameViewActiveTab = true;
        st.GameViewRect = new RectF(Bounds.X, Bounds.Y, s.W, s.H);
        bool stopped = st.PlayState == PlayState.Stopped;
        _playOverlay.IsVisible = stopped;
        if (stopped) Place(_playOverlay, MathF.Round(s.W * 0.5f - 96f), MathF.Max(0f, s.H - 46f), 192f, 34f);
    }

    protected override void OnPaintPanel(UiPainter p)
    {
        var app = App; var st = St; var t = T;
        float W = _size.W, H = _size.H; var r = new RectF(Bounds.X, Bounds.Y, W, H);
        p.FillRect(r, UiColor.FromHex("#0A0D12"));
        var result = st.GameResult;
        if (result == null || !result.HasScene || result.Width <= 0)
        {
            p.Label("No active camera in scene", r.X, r.Y + H * 0.5f - 22f, W, t.TextDim, t.HeaderFontSize, false, false, 1);
            p.Label("Create a Camera (GameObject menu in Hierarchy) and make sure it is active.", r.X, r.Y + H * 0.5f + 10f, W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
            return;
        }
        PublishRegion("viewport.game", r);
        p.PushClip(r);
        p.Texture(result.OutputTextureId, r, null, 0f, flipY: true);
        var runtime = st.Runtime;
        bool fpsHud = runtime != null && runtime.HasFirstPerson;
        if (!fpsHud)
        {
            string label = st.PlayState == PlayState.Playing ? "GAME  ·  PLAYING" : st.PlayState == PlayState.Paused ? "GAME  ·  PAUSED" : "GAME  ·  PREVIEW";
            UiColor dot = st.PlayState == PlayState.Playing ? t.Success : st.PlayState == PlayState.Paused ? t.Warning : t.TextDim;
            float lw = TW(label, 12f, true) + 34f; var pill = new RectF(r.X + 12f, r.Y + 12f, lw, 24f);
            p.FillRect(pill, t.PopupBg.WithAlpha(0.84f), 6f);
            p.Circle(pill.X + 12f, pill.Center.Y, 4f, dot);
            p.Label(label, pill.X + 22f, pill.Y + 4f, lw - 26f, t.Text, 12f, true);
        }
        var sr = result.Stats;
        string stats = $"{sr.InternalWidth}×{sr.InternalHeight}   {app.Fps:F0} FPS   {sr.DrawCalls} calls   {sr.Triangles:N0} tris";
        float sw = TW(stats, 11.5f, false, true);
        var sp = new RectF(r.Right - sw - 24f, r.Y + 12f, sw + 24f, 24f);
        p.FillRect(sp, t.PopupBg.WithAlpha(0.8f), 6f);
        p.Label(stats, sp.X + 12f, sp.Y + 4f, sp.W - 20f, t.TextDim, 11.5f, false, true);
        if (fpsHud) FpsHudRenderer.Draw(p, r, runtime.Hud);
        else if (st.PlayState == PlayState.Playing)
        {
            string hint = "WASD move  ·  Shift run  ·  Space jump  ·  RMB orbit camera  ·  Wheel zoom";
            float hw = TW(hint, 11.5f) + 22f; var hr = new RectF(r.Center.X - hw * 0.5f, r.Bottom - 34f, hw, 24f);
            p.FillRect(hr, t.PopupBg.WithAlpha(0.8f), 6f);
            p.Label(hint, hr.X + 11f, hr.Y + 4f, hw - 20f, t.Text, 11.5f, false, false, 1);
        }
        p.PopClip();
    }
}
