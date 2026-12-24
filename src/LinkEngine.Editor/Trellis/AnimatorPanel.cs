using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

internal static class AnimatorDataExtensions
{
    public static AnimatorLayerData BaseLayerAt(this AnimatorControllerData c, int index) => c.Layers[Math.Clamp(index, 0, Math.Max(0, c.Layers.Count - 1))];
}

/// <summary>
/// Trellis Unity-style Animator Controller editor: layer / parameter sidebar with live-preview controls, node-graph
/// canvas (Entry / Any State / Exit / states / transitions, pan &amp; zoom, drag, make-transition, context menus) and a
/// context inspector. The graph canvas is a persistent custom widget; the inspector rebuilds real Trellis controls when
/// the selection changes.
/// </summary>
public sealed class AnimatorPanel : EditorPanel
{
    private AssetRef CurrentController { get; set; }
    private AnimatorControllerData _controller;
    private int _activeLayer;
    private readonly GraphViewport _view = new();
    private bool _needFit = true;
    private bool _dirty; private double _dirtyTime;
    private float _leftScroll, _inspScroll;
    // selection
    private int _selectedStateId = -1; private int _selectedTransitionId = -1; private string _selectedParam;
    // drag state
    private int _dragStateId = -1; private Vector2 _dragOffset; private bool _dragMoved;
    private bool _makingTransition; private string _transitionFrom = "";
    private GameObject _previewObject;
    private const float StateW = 176f, StateH = 62f, EntryW = 96f, EntryH = 42f, AnyW = 116f, AnyH = 48f, ExitW = 76f, ExitH = 36f;
    private const float TbH = 39f;
    private string _dragWeightLayer; private string _dragParam; private float _dragParamMin, _dragParamMax;
    private UiRect _size, _canvasRect, _leftRect, _rightRect;

    // persistent children
    private readonly Button _bSave, _bAddState, _bFit;
    private readonly ScrollView _leftScrollView; private readonly LeftBody _leftBody;
    private readonly AnimCanvas _canvas;
    private readonly ScrollView _inspScrollView; private readonly InspContent _inspContent;
    private string _inspKey = ""; private float _inspContentH = 0f;

    private sealed class InspContent : FreePanel
    {
        private readonly AnimatorPanel _p;
        public InspContent(AnimatorPanel p) { _p = p; }
        protected override void OnPaint(UiPainter p) { base.OnPaint(p); _p.PaintInspector(p); }
        public override void OnClick(PointerEvent e) => _p.InspectorClick(e.Position - new Vector2(Bounds.X, Bounds.Y));
    }

    // clip picker popup
    private OverlayHandle _clipPickerHandle;
    private Vector2 _clipPickerGraphPos;
    private string _clipSearch = "";
    private bool _pendingMenuPick; private Vector2 _menuPendingAddPos;

    public AnimatorPanel(EditorApplication app) : base(app)
    {
        Name = "anim.root"; ClipChildren = true;
        _bSave = new Button("Save", Save, ButtonVariant.Default, "save") { Name = "anim_save" };
        _bAddState = new Button("Add State", OnAddStateClicked, ButtonVariant.Default, "plus") { Name = "anim_addstate" };
        _bFit = new Button("Fit", () => _needFit = true, ButtonVariant.Default, "locate") { Name = "anim_fit" };
        _leftBody = new LeftBody(this) { Name = "anim_left" };
        _leftScrollView = new ScrollView(_leftBody) { Name = "anim_left_scroll" };
        _canvas = new AnimCanvas(this) { Name = "anim.canvas", Focusable = true };
        _inspContent = new InspContent(this) { Name = "anim_insp" };
        _inspScrollView = new ScrollView(_inspContent) { Name = "anim_insp_scroll" };
        AddRange(_bSave, _bAddState, _bFit, _leftScrollView, _canvas, _inspScrollView);
    }

    public override void OnTick(float dt) { base.OnTick(dt); if (ComputeInspKey() != _inspKey) InvalidateLayout(); }

    public bool HasController => !CurrentController.IsEmpty;
    // ================================================================ open / save
    public void OpenFirstAvailable()
    {
        var a = App.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimatorController && x.Name.Equals("FoxController", StringComparison.OrdinalIgnoreCase)) ?? App.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimatorController);
        if (a != null) OpenController(new AssetRef(a.Guid));
    }

    public void OpenController(AssetRef r)
    {
        if (r.IsEmpty) return;
        if (_dirty && !CurrentController.IsEmpty) Save();
        var c = App.Db.LoadController(r); if (c == null) { St.Hint("Failed to load animator controller"); return; }
        CurrentController = r; _controller = c; _activeLayer = 0; _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; _dragStateId = -1; _makingTransition = false; _dirty = false; _needFit = true; _previewObject = null;
        _view.Reset(); _view.Zoom = 0.9f; St.ActiveGraphAsset = r.Guid; _inspKey = "";
        St.Workspace.OpenPanel("animator", "center"); St.Workspace.ActivatePanel("animator");
        St.Hint($"Opened animator controller '{c.Name}'");
    }

    private void MarkDirty() { _dirty = true; _dirtyTime = EngineTime.TotalTime; }

    private void Save()
    {
        if (_controller == null || CurrentController.IsEmpty) return;
        _controller.EnsureValid(); App.Db.SaveController(CurrentController.Guid, _controller); _dirty = false;
        RebuildPreviewRuntimes();
    }

    private void RebuildPreviewRuntimes()
    {
        if (St.Scene == null || St.IsPlaying) return;
        foreach (var go in St.Scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null || ac.ControllerGuid != CurrentController.Guid) continue;
            ac.PreviewRuntime = ac.CreateRuntime(App.Db);
        }
    }

    private AnimatorLayerData Layer => _controller.BaseLayerAt(_activeLayer);

    private AnimatorRuntime PreviewRuntime()
    {
        var st = St; if (st.Scene == null || _controller == null) return null;
        if (_previewObject == null || _previewObject.Scene != st.Scene || _previewObject.GetComponent<AnimatorComponent>() is not { } ac0 || ac0.ControllerGuid != CurrentController.Guid)
            _previewObject = st.Scene.AllObjects().FirstOrDefault(g => g.GetComponent<AnimatorComponent>() is { } a && a.ControllerGuid == CurrentController.Guid);
        return _previewObject?.GetComponent<AnimatorComponent>()?.ActiveRuntime;
    }

    // ================================================================ layout
    protected override void OnLayout(UiRect s)
    {
        _size = s;
        float W = s.W, H = s.H;
        if (_controller == null)
        {
            Show(false, false, false);
            return;
        }
        Show(true, true, true);
        float leftW = MathF.Min(250f, W * 0.25f), rightW = MathF.Min(268f, W * 0.28f);
        _leftRect = new UiRect(0, TbH, leftW, MathF.Max(1f, H - TbH));
        _rightRect = new UiRect(W - rightW, TbH, rightW, MathF.Max(1f, H - TbH));
        _canvasRect = new UiRect(leftW, TbH, MathF.Max(80f, W - leftW - rightW), MathF.Max(1f, H - TbH));
        float cy = TbH * 0.5f;
        Place(_bSave, 8f, cy - 13f, 84f, 27f);
        Place(_bAddState, 180f, cy - 13f, 96f, 27f);
        Place(_bFit, 284f, cy - 13f, 64f, 27f);
        Place(_leftScrollView, _leftRect.X, _leftRect.Y, MathF.Max(10f, _leftRect.W - 1f), _leftRect.H);
        Place(_canvas, _canvasRect.X, _canvasRect.Y, _canvasRect.W, _canvasRect.H);
        Place(_inspScrollView, _rightRect.X + 1f, _rightRect.Y, MathF.Max(10f, _rightRect.W - 1f), _rightRect.H);
        EnsureInspector();
        if (_clipSearch == null) _clipSearch = "";
    }

    private void Show(bool save, bool add, bool fit)
    {
        _bSave.IsVisible = save; _bAddState.IsVisible = add; _bFit.IsVisible = fit;
        _leftScrollView.IsVisible = save; _canvas.IsVisible = save; _inspScrollView.IsVisible = save;
    }

    private void OnAddStateClicked()
    {
        if (_controller == null) return;
        var gp = _view.ScreenToGraph(new Vector2(280f, 160f));
        OpenClipPicker(Bounds.X + 180f, Bounds.Y + TbH + 2f, gp);
    }

    // ================================================================ paint
    protected override void OnPaintPanel(UiPainter p)
    {
        var t = T; float W = _size.W, H = _size.H;
        p.FillRect(Bounds, t.PanelBg);
        if (_controller == null)
        {
            float cy = H * 0.36f;
            p.DrawIcon("animator", Bounds.X + W * 0.5f - 26f, Bounds.Y + cy - 30f, 52f, t.TextDim.WithAlpha(0.6f));
            p.Label("Animator Editor", Bounds.X, CY(Bounds.Y + cy + 34f, t.HeaderFontSize, bold: true), W, t.TextDim, t.HeaderFontSize, true, false, 1);
            p.Label("Unity-style controllers: layers, parameters, states, Any State, exit time and crossfade transitions.", Bounds.X, CY(Bounds.Y + cy + 64f, t.SmallFontSize + 1f), W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
            return;
        }
        if (_dirty && !Ui.LeftDown && !Ui.IsEditing && !_view.IsPanning && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
        _controller.EnsureValid(); if (_activeLayer >= _controller.Layers.Count) _activeLayer = 0;
        var tb = new UiRect(Bounds.X, Bounds.Y, W, TbH);
        p.FillRect(tb, t.PanelAlt);
        p.FillRect(new UiRect(tb.X, tb.Bottom - 1f, tb.W, 1f), t.Border);
        float x = 382f, cy2 = TbH * 0.5f;
        string status = _dirty ? "Unsaved…" : "Synced"; UiColor scol = _dirty ? t.Warning : t.Success;
        float pw = TW(status, 12f, true) + 28f;
        var sr = new UiRect(Bounds.X + x, Bounds.Y + cy2 - 12f, pw, 24f);
        p.FillRect(sr, scol.WithAlpha(0.14f), 12f);
        p.Circle(sr.X + 11f, sr.Center.Y, 3.5f, scol);
        p.Label(status, sr.X + 19f, CY(sr.Center.Y, 12f, true), sr.W - 24f, scol, 12f, true);
        x += pw + 8f;
        p.Label($"{_view.Zoom * 100f:F0}%", Bounds.X + x, CY(Bounds.Y + cy2, 12.5f, mono: true), 44f, t.TextDim, 12.5f, false, true);
        x += 52f;
        var rt = PreviewRuntime();
        if (rt != null && _activeLayer < rt.Layers.Count)
        {
            var dbg = rt.GetLayerDebug(_activeLayer);
            string cur = dbg.InTransition ? $"{dbg.FromStateName} → {dbg.ToStateName}" : dbg.CurrentStateName;
            var lr = new UiRect(Bounds.X + x, Bounds.Y + cy2 - 12f, 190f, 24f);
            p.FillRect(lr, t.InputBg, 12f);
            p.Circle(lr.X + 11f, lr.Center.Y, 3.5f, EditorDraw.Hex("#F0B44C"));
            p.Label("Live: " + cur, lr.X + 19f, CY(lr.Center.Y, 12f, true), lr.W - 24f, t.Text, 12f, true);
            x += 198f;
            if (dbg.InTransition) p.FillRect(new UiRect(Bounds.X + x, Bounds.Y + cy2 - 3f, 70f * Math.Clamp(dbg.TransitionAlpha, 0f, 1f), 6f), EditorDraw.Hex("#F0B44C"), 3f);
        }
        float infoW = MathF.Min(360f, W * 0.32f);
        p.Label($"{_controller.Name}  ·  {_controller.Layers.Count} layer(s)  ·  {Layer.States.Count} states", Bounds.X + W - infoW - 8f, CY(Bounds.Y + cy2, 12.5f, mono: true), infoW, t.TextDim, 12.5f, false, true, 2);

        // side slabs
        var leftWorld = new UiRect(Bounds.X + _leftRect.X, Bounds.Y + _leftRect.Y, _leftRect.W - 1f, _leftRect.H);
        p.FillRect(leftWorld, t.PanelAlt);
        p.FillRect(new UiRect(leftWorld.Right, leftWorld.Y, 1f, leftWorld.H), t.Border);
        var rightWorld = new UiRect(Bounds.X + _rightRect.X, Bounds.Y + _rightRect.Y, _rightRect.W, _rightRect.H);
        p.FillRect(rightWorld, t.PanelAlt);
        p.FillRect(new UiRect(rightWorld.X, rightWorld.Y, 1f, rightWorld.H), t.Border);
    }

    // ================================================================ left sidebar body (layers / parameters / live preview)
    private sealed class LeftBody : Widget
    {
        private readonly AnimatorPanel _p;
        private float _height = 400f;
        private readonly Dictionary<string, UiRect> _hits = new(); // content-local rects

        public LeftBody(AnimatorPanel p) { _p = p; ClipChildren = false; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, _p._leftHeight);
        protected override void OnPaint(UiPainter p) => _p.PaintLeft(this, p);
        public override void OnPointerPressed(PointerEvent e) => _p.LeftPressed(this, e.Position - new Vector2(Bounds.X, Bounds.Y));
        public override void OnPointerMove(PointerEvent e) => _p.LeftMoved(this, e.Position - new Vector2(Bounds.X, Bounds.Y));
        public override void OnPointerReleased(PointerEvent e) => _p.LeftReleased(this, e.Position - new Vector2(Bounds.X, Bounds.Y), e.Button);
        public void SetHits(Dictionary<string, UiRect> hits, float height)
        {
            _hits.Clear(); foreach (var kv in hits) _hits[kv.Key] = kv.Value;
            if (MathF.Abs(height - _height) > 0.5f) { _height = height; _p._leftHeight = height; InvalidateLayout(); }
        }
        public bool Hit(string id, Vector2 local) => _hits.TryGetValue(id, out var r) && r.Contains(local);
    }

    private sealed class AnimCanvas : Widget
    {
        private readonly AnimatorPanel _p;
        public AnimCanvas(AnimatorPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void OnPaint(UiPainter p) => _p.PaintCanvas(this, p);
        public override void OnPointerPressed(PointerEvent e) => _p.CanvasPressed(e);
        public override void OnPointerMove(PointerEvent e) => _p.CanvasMoved(e);
        public override void OnPointerReleased(PointerEvent e) => _p.CanvasReleased(e);
        public override void OnPointerWheel(WheelEvent e) => _p.CanvasWheel(e);
        public override void OnKeyDown(KeyEvent e) => _p.CanvasKey(e);
        public override void OnRightClick(PointerEvent e) => _p.CanvasRightClick(e);
    }

    private float _leftHeight = 420f;

    private void PaintLeft(LeftBody body, UiPainter p)
    {
        var t = T; var c = _controller; if (c == null) return;
        var bx = body.Bounds.X; var by = body.Bounds.Y; float w = MathF.Max(60f, body.Bounds.W - 12f); float x = 10f;
        var hits = new Dictionary<string, UiRect>();
        float y = 10f;
        void Sec(string title, string id)
        {
            p.Label(title, bx + x, by + y, w, t.TextDim, t.SmallFontSize, true);
            if (title == "LAYERS")
            {
                var br = new UiRect(x + w - 76f, y - 3f, 76f, 22f);
                hits["anim_addlayer"] = br;
                bool hov = br.Contains(LeftMouse(body) - Vector2.Zero) && !Ui.HasBlockingOverlay;
                p.FillRect(new UiRect(bx + br.X, by + br.Y, br.W, br.H), hov ? t.ButtonHover : t.ButtonBg, 4f);
                p.Label("Add Layer", bx + br.X, CY(by + br.Center.Y, 11.5f), br.W, t.Text, 11.5f, false, false, 1);
            }
            y += 20f;
            p.FillRect(new UiRect(bx + x, by + y, w, 1f), t.Border); y += 6f;
        }
        Sec("LAYERS", "layers");
        for (int li = 0; li < c.Layers.Count; li++)
        {
            var lw = c.Layers[li]; bool sel = li == _activeLayer; string id = "anim.layer.row." + li;
            var row = new UiRect(x, y, w, 28f); hits[id] = row;
            var wr = new UiRect(bx + row.X, by + row.Y, row.W, row.H);
            bool hov = row.Contains(LeftMouse(body)) && !Ui.HasBlockingOverlay;
            p.FillRect(wr, sel ? t.Selection : (hov ? t.Hover : UiColor.Transparent), 5f);
            p.DrawIcon("animator", wr.X + 6f, wr.Center.Y - 7f, 14f, sel ? t.Accent : t.TextDim);
            p.Label(lw.Name, wr.X + 26f, CY(wr.Center.Y, 13f, sel), wr.W - 62f, t.Text, 13f, sel);
            p.Label($"{lw.BlendMode} {lw.Weight:0.##}", wr.X, CY(wr.Center.Y, 11f), wr.W - 8f, t.TextDim, 11f, false, false, 2);
            y += 30f;
        }
        if (_activeLayer > 0)
        {
            var al = c.Layers[_activeLayer];
            p.Label("Weight", bx + x, CY(by + y + 13f, 12.5f), 56f, t.TextDim, 12.5f);
            var tr = new UiRect(x + 58f, y + 8f, w - 58f - 46f, 10f); hits["anim_lw_track"] = tr;
            p.FillRect(new UiRect(bx + tr.X, by + tr.Y, tr.W, 4f), t.Border, 2f);
            p.FillRect(new UiRect(bx + tr.X, by + tr.Y, tr.W * Math.Clamp(al.Weight, 0f, 1f), 4f), t.Accent, 2f);
            p.Circle(bx + tr.X + tr.W * Math.Clamp(al.Weight, 0f, 1f), by + tr.Y + 2f, 6f, t.Text);
            p.Label(al.Weight.ToString("0.00"), bx + x + w - 42f, CY(by + y + 13f, 12f, mono: true), 42f, t.Text, 12f, false, true, 2);
            y += 30f;
            p.Label("Blend", bx + x, CY(by + y + 13f, 12.5f), 56f, t.TextDim, 12.5f);
            var bl = new UiRect(x + 58f, y, 96f, 24f); hits["anim_lb"] = bl;
            p.FillRect(new UiRect(bx + bl.X, by + bl.Y, bl.W, bl.H), t.InputBg, 4f); p.StrokeRect(new UiRect(bx + bl.X, by + bl.Y, bl.W, bl.H), t.Border, 1f, 4f);
            p.Label(al.BlendMode.ToString(), bx + bl.X + 8f, CY(by + bl.Center.Y, 12.5f), bl.W - 22f, t.Text, 12.5f);
            p.DrawIcon("chevron-down", bx + bl.Right - 18f, by + bl.Center.Y - 6f, 12f, t.TextDim);
            y += 32f;
        }
        y += 8f;
        Sec("PARAMETERS", "params");
        for (int pi = 0; pi < c.Parameters.Count; pi++)
        {
            var prm = c.Parameters[pi]; bool sel = _selectedParam == prm.Name; string id = "anim.param.row." + pi;
            var row = new UiRect(x, y, w, 27f); hits[id] = row; var wr = new UiRect(bx + row.X, by + row.Y, row.W, row.H);
            bool hov = row.Contains(LeftMouse(body)) && !Ui.HasBlockingOverlay;
            p.FillRect(wr, sel ? t.Selection : (hov ? t.Hover : UiColor.Transparent), 5f);
            UiColor pc = prm.Type switch { AnimatorParameterType.Float => EditorDraw.Hex("#6FD08C"), AnimatorParameterType.Int => EditorDraw.Hex("#4F9BFF"), AnimatorParameterType.Bool => EditorDraw.Hex("#F0B44C"), _ => EditorDraw.Hex("#E36FB4") };
            p.Circle(wr.X + 10f, wr.Center.Y, 4f, pc);
            p.Label(prm.Name, wr.X + 22f, CY(wr.Center.Y, 13f, sel), wr.W - 92f, t.Text, 13f, sel);
            p.Label(prm.Type.ToString(), wr.X, CY(wr.Center.Y, 11f), wr.W - 30f, t.TextDim, 11f, false, false, 2);
            y += 29f;
        }
        if (c.Parameters.Count == 0) { p.Label("No parameters yet.", bx + x, by + y, w, t.TextDisabled, 12.5f); y += 20f; }
        var ap = new UiRect(x, y + 2f, w, 26f); hits["anim_addparam"] = ap;
        {
            bool hov = ap.Contains(LeftMouse(body)) && !Ui.HasBlockingOverlay;
            var wr = new UiRect(bx + ap.X, by + ap.Y, ap.W, ap.H);
            p.FillRect(wr, hov ? t.ButtonHover : t.ButtonBg, 5f); p.StrokeRect(wr, t.Border, 1f, 5f);
            p.DrawIcon("plus", wr.X + 8f, wr.Center.Y - 7f, 14f, t.TextDim);
            p.Label("Add Parameter", wr.X + 28f, CY(wr.Center.Y, 12.5f), wr.W - 36f, t.Text, 12.5f);
        }
        y += 40f;
        // ---- live preview
        p.Label("LIVE PREVIEW", bx + x, by + y, w, t.TextDim, t.SmallFontSize, true); y += 20f;
        p.FillRect(new UiRect(bx + x, by + y, w, 1f), t.Border); y += 8f;
        var rt = PreviewRuntime();
        if (rt == null)
        {
            Paragraph(p, "No scene object uses this controller. Assign it to an Animator component to drive parameters live.", bx + x, by + y, w, t.TextDim, 12.5f);
            y += 54f;
        }
        else
        {
            p.Label(_previewObject?.Name ?? "", bx + x, by + y, w, t.Accent, 13f, true); y += 22f;
            if (_activeLayer < rt.Layers.Count)
            {
                var d = rt.GetLayerDebug(_activeLayer);
                string cur = d.InTransition ? $"{d.FromStateName} → {d.ToStateName}  {d.TransitionAlpha * 100f:F0}%" : d.CurrentStateName;
                p.Label(cur, bx + x, by + y, w, t.Text, 13f, false, true); y += 22f;
                if (d.InTransition) { p.FillRect(new UiRect(bx + x, by + y, w, 5f), t.Border, 2.5f); p.FillRect(new UiRect(bx + x, by + y, w * Math.Clamp(d.TransitionAlpha, 0f, 1f), 5f), EditorDraw.Hex("#F0B44C"), 2.5f); y += 12f; }
            }
            int shown = 0;
            foreach (var prm in c.Parameters)
            {
                if (shown >= 8) break; shown++;
                string pname = prm.Name;
                if (prm.Type == AnimatorParameterType.Float)
                {
                    float v = rt.GetFloat(pname);
                    p.Label(pname, bx + x, CY(by + y + 11f, 12f), 86f, t.TextDim, 12f);
                    var tr = new UiRect(x + 88f, y + 9f, w - 88f - 44f, 8f); hits["anim_pv_" + pname] = new UiRect(tr.X, tr.Y - 5f, tr.W, 20f);
                    p.FillRect(new UiRect(bx + tr.X, by + tr.Y, tr.W, 4f), t.Border, 2f);
                    p.FillRect(new UiRect(bx + tr.X, by + tr.Y, tr.W * Math.Clamp(v, 0f, 1f), 4f), t.Accent, 2f);
                    p.Circle(bx + tr.X + tr.W * Math.Clamp(v, 0f, 1f), by + tr.Y + 2f, 5.5f, t.Text);
                    p.Label(v.ToString("0.00"), bx + x + w - 40f, CY(by + y + 11f, 12f, mono: true), 40f, t.Text, 12f, false, true, 2);
                    y += 26f;
                }
                else if (prm.Type == AnimatorParameterType.Bool)
                {
                    bool v = rt.GetBool(pname);
                    var rr = new UiRect(x, y, w, 24f); hits["anim_pv_" + pname] = rr; var wr = new UiRect(bx + rr.X, by + rr.Y, rr.W, rr.H);
                    p.FillRect(new UiRect(wr.X, wr.Center.Y - 7f, 14f, 14f), v ? t.Accent : t.InputBg, 3f); p.StrokeRect(new UiRect(wr.X, wr.Center.Y - 7f, 14f, 14f), v ? t.Accent : t.Border, 1f, 3f);
                    if (v) p.DrawIcon("check", wr.X + 1f, wr.Center.Y - 6f, 12f, t.InkOn(t.Accent));
                    p.Label(pname, wr.X + 22f, CY(wr.Center.Y, 12.5f), wr.W - 26f, t.Text, 12.5f);
                    y += 26f;
                }
                else if (prm.Type == AnimatorParameterType.Trigger)
                {
                    var rr = new UiRect(x, y, w, 25f); hits["anim_pv_" + pname] = rr; var wr = new UiRect(bx + rr.X, by + rr.Y, rr.W, rr.H);
                    bool hov = rr.Contains(LeftMouse(body)) && !Ui.HasBlockingOverlay;
                    p.FillRect(wr, hov ? t.ButtonHover : (rt.GetBool(pname) ? t.Accent : t.ButtonBg), 4f);
                    p.Label("Trigger: " + pname, wr.X, CY(wr.Center.Y, 12f), wr.W, t.Text, 12f, false, false, 1);
                    y += 28f;
                }
                else
                {
                    float v = rt.GetInt(pname);
                    var rr = new UiRect(x, y, w, 25f); hits["anim_pv_" + pname] = rr; var wr = new UiRect(bx + rr.X, by + rr.Y, rr.W, rr.H);
                    p.FillRect(wr, t.InputBg, 4f);
                    p.Label(pname, wr.X + 8f, CY(wr.Center.Y, 12.5f), wr.W - 60f, t.Text, 12.5f);
                    p.Label(v.ToString("0"), wr.X, CY(wr.Center.Y, 12f, mono: true), wr.W - 8f, t.Accent, 12f, true, true, 2);
                    y += 28f;
                }
            }
            if (rt.Controller.Layers.Count > _activeLayer)
            {
                p.Label("Jump to state (debug)", bx + x, by + y + 2f, w, t.TextDim, 11.5f); y += 20f;
                float bx0 = x;
                foreach (var s in Layer.States)
                {
                    int sid = s.Id; string sname = s.Name;
                    float bw = TW(sname, 11.5f) + 24f;
                    if (bx0 + bw > x + w) { bx0 = x; y += 26f; }
                    var jr = new UiRect(bx0, y, bw, 22f); hits["anim_jump_" + sid] = jr; var wr = new UiRect(bx + jr.X, by + jr.Y, jr.W, jr.H);
                    bool hov = jr.Contains(LeftMouse(body)) && !Ui.HasBlockingOverlay;
                    p.FillRect(wr, hov ? t.ButtonHover : t.ButtonBg, 4f); p.StrokeRect(wr, t.Border, 1f, 4f);
                    p.Label(sname, wr.X, CY(wr.Center.Y, 11.5f), wr.W, t.Text, 11.5f, false, false, 1);
                    bx0 += bw + 4f;
                }
                y += 28f;
            }
            y += 4f;
        }
        body.SetHits(hits, MathF.Max(300f, y + 24f));
    }

    private static Vector2 LeftMouse(Widget body) => body.Ui.PointerPosition - new Vector2(body.Bounds.X, body.Bounds.Y);

    private static void Paragraph(UiPainter p, string text, float x, float y, float w, UiColor c, float fs)
    {
        // naive wrap by words
        var words = text.Split(' '); string line = ""; float ly = y; float lh = p.LineHeight(fs) + 2f;
        foreach (var word in words)
        {
            string test = line.Length == 0 ? word : line + " " + word;
            if (p.TextWidth(test, fs) > w && line.Length > 0) { p.Label(line, x, ly, w, c, fs, false, false, 0, false); line = word; ly += lh; }
            else line = test;
        }
        if (line.Length > 0) p.Label(line, x, ly, w, c, fs, false, false, 0, false);
    }

    private void LeftPressed(LeftBody body, Vector2 local)
    {
        if (Ui.HasBlockingOverlay || _controller == null) return;
        var c = _controller;
        if (body.Hit("anim_addlayer", local))
        {
            c.Layers.Add(new AnimatorLayerData { Name = "Layer " + c.Layers.Count, Weight = 1f });
            _activeLayer = c.Layers.Count - 1; _needFit = true; MarkDirty(); return;
        }
        if (body.Hit("anim_addparam", local))
        {
            var anchor = new UiRect(body.Bounds.X + 10f, body.Bounds.Y + local.Y, 170f, 26f);
            MenuPopup.Show(Ui, anchor, new List<MenuItemModel>
            {
                new("Float", () => AddParameter(AnimatorParameterType.Float)),
                new("Int", () => AddParameter(AnimatorParameterType.Int)),
                new("Bool", () => AddParameter(AnimatorParameterType.Bool)),
                new("Trigger", () => AddParameter(AnimatorParameterType.Trigger)),
            }, 170f, "anim_addparam.");
            return;
        }
        for (int li = 0; li < c.Layers.Count; li++)
            if (body.Hit("anim.layer.row." + li, local))
            { _activeLayer = li; _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; _needFit = true; _makingTransition = false; _inspKey = ""; return; }
        for (int pi = 0; pi < c.Parameters.Count; pi++)
            if (body.Hit("anim.param.row." + pi, local))
            { _selectedParam = c.Parameters[pi].Name; _selectedStateId = -1; _selectedTransitionId = -1; _inspScroll = 0; _inspKey = ""; return; }
        if (_activeLayer > 0 && body.Hit("anim_lw_track", local))
        {
            float x0 = 10f + 58f, tw = MathF.Max(10f, body.Bounds.W - 12f - 58f - 46f);
            float v = Math.Clamp((local.X - x0) / tw, 0f, 1f);
            var al = c.Layers[_activeLayer]; if (MathF.Abs(v - al.Weight) > 0.002f) { al.Weight = MathF.Round(v * 100f) / 100f; MarkDirty(); }
            _dragWeightLayer = "w"; body.CapturePointer(); return;
        }
        if (_activeLayer > 0 && body.Hit("anim_lb", local))
        {
            var al = c.Layers[_activeLayer]; al.BlendMode = al.BlendMode == AnimatorLayerBlendMode.Override ? AnimatorLayerBlendMode.Additive : AnimatorLayerBlendMode.Override; MarkDirty(); return;
        }
        var rt = PreviewRuntime(); if (rt == null) return;
        foreach (var prm in c.Parameters)
        {
            string pname = prm.Name;
            if (!body.Hit("anim_pv_" + pname, local)) continue;
            if (prm.Type == AnimatorParameterType.Trigger) rt.SetTrigger(pname);
            else if (prm.Type == AnimatorParameterType.Bool) rt.SetBool(pname, !rt.GetBool(pname));
            else if (prm.Type == AnimatorParameterType.Int) rt.SetInt(pname, rt.GetInt(pname) + 1);
            else if (prm.Type == AnimatorParameterType.Float)
            {
                // slider spans [min, max] = [-1, max(6, v+1)]
                float v = rt.GetFloat(pname); float min = -1f, max = MathF.Max(6f, v + 1f);
                float x0 = 10f + 88f, tw = MathF.Max(10f, body.Bounds.W - 12f - 88f - 44f);
                float frac = Math.Clamp((local.X - x0) / tw, 0f, 1f);
                float nv = min + (max - min) * frac;
                _dragParam = pname; _dragParamMin = min; _dragParamMax = max;
                float rounded = MathF.Round(nv * 100f) / 100f;
                rt.SetFloat(pname, rounded);
                body.CapturePointer();
            }
            return;
        }
        for (int i = 0; i < Layer.States.Count; i++)
        {
            var s = Layer.States[i];
            if (body.Hit("anim_jump_" + s.Id, local)) { rt.CrossFade(s.Id, 0f, 0.15f, _activeLayer); return; }
        }
    }

    private void LeftMoved(LeftBody body, Vector2 local)
    {
        if (_controller == null) return;
        if (_dragWeightLayer != null && _activeLayer > 0 && _activeLayer < _controller.Layers.Count)
        {
            float x0 = 10f + 58f, tw = MathF.Max(10f, body.Bounds.W - 12f - 58f - 46f);
            float v = MathF.Round(Math.Clamp((local.X - x0) / tw, 0f, 1f) * 100f) / 100f;
            var al = _controller.Layers[_activeLayer]; if (MathF.Abs(v - al.Weight) > 0.002f) { al.Weight = v; MarkDirty(); }
        }
        if (_dragParam != null)
        {
            var rt = PreviewRuntime(); if (rt == null) return;
            float x0 = 10f + 88f, tw = MathF.Max(10f, body.Bounds.W - 12f - 88f - 44f);
            float frac = Math.Clamp((local.X - x0) / tw, 0f, 1f);
            float nv = MathF.Round((_dragParamMin + (_dragParamMax - _dragParamMin) * frac) * 100f) / 100f;
            rt.SetFloat(_dragParam, nv);
        }
    }

    private void LeftReleased(LeftBody body, Vector2 local, UiMouseButton button)
    {
        if (_dragWeightLayer != null || _dragParam != null) { _dragWeightLayer = null; _dragParam = null; body.ReleasePointer(); }
    }

    private void AddParameter(AnimatorParameterType type)
    {
        string baseName = type.ToString().ToLowerInvariant(); string name = baseName; int k = 1; while (_controller.FindParameter(name) != null) name = baseName + (++k);
        _controller.Parameters.Add(new AnimatorParameterData { Name = name, Type = type, FloatDefault = 0f, IntDefault = 0, BoolDefault = false });
        _selectedParam = name; _selectedStateId = -1; _selectedTransitionId = -1; _inspKey = ""; MarkDirty();
    }

    private void RemoveParameter(AnimatorParameterData prm)
    {
        _controller.Parameters.Remove(prm);
        foreach (var l in _controller.Layers) foreach (var tr in l.Transitions) tr.Conditions.RemoveAll(c => c.Parameter == prm.Name);
        if (_selectedParam == prm.Name) _selectedParam = null;
        _inspKey = ""; MarkDirty();
    }

    // ================================================================ geometry
    private static (Vector2 pos, float w, float h) EntryPos(AnimatorLayerData l) => (new Vector2(l.EntryX, l.EntryY), EntryW, EntryH);
    private static (Vector2 pos, float w, float h) AnyPos(AnimatorLayerData l) => (new Vector2(l.AnyX, l.AnyY), AnyW, AnyH);
    private static (Vector2 pos, float w, float h) ExitPos(AnimatorLayerData l) => (new Vector2(l.ExitX, l.ExitY), ExitW, ExitH);
    private static (Vector2 pos, float w, float h) StatePos(AnimatorStateData s) => (new Vector2(s.X, s.Y), StateW, StateH);
    private Vector2 CanvasOrigin => new(Bounds.X + _canvasRect.X, Bounds.Y + _canvasRect.Y);

    // ================================================================ graph canvas
    private void PaintCanvas(AnimCanvas canvas, UiPainter p)
    {
        var t = T; var c = _controller; if (c == null) return;
        var r = canvas.Bounds; var world = CanvasOrigin; float W = r.W, H = r.H;
        var layer = Layer; var rt = PreviewRuntime(); var dbg = rt != null && _activeLayer < rt.Layers.Count ? rt.GetLayerDebug(_activeLayer) : null;
        p.PushClip(r);
        p.FillRect(r, t.NodeCanvasBg);
        PublishRegion("anim.canvas", r);

        if (_needFit && W > 40)
        {
            float minX = MathF.Min(layer.EntryX, MathF.Min(layer.AnyX, layer.States.Count > 0 ? layer.States.Min(s => s.X) : 0));
            float minY = MathF.Min(MathF.Min(layer.EntryY, layer.AnyY), layer.States.Count > 0 ? layer.States.Min(s => s.Y) : 0);
            float maxX = MathF.Max(MathF.Max(layer.EntryX + EntryW, layer.AnyX + AnyW), layer.States.Count > 0 ? layer.States.Max(s => s.X + StateW) : 400);
            float maxY = MathF.Max(MathF.Max(layer.EntryY + EntryH, layer.AnyY + AnyH), layer.States.Count > 0 ? layer.States.Max(s => s.Y + StateH) : 260);
            _view.Fit(new UiRect(0, 0, W, H), minX, minY, maxX, maxY, 64f); _needFit = false;
        }
        // grid
        float spacing = 40f * _view.Zoom; if (spacing < 14f) spacing *= 2f; if (spacing < 14f) spacing *= 2f;
        float ox = r.X + ((_view.Pan.X % spacing) + spacing) % spacing, oy = r.Y + ((_view.Pan.Y % spacing) + spacing) % spacing;
        for (float gx = ox; gx < r.Right; gx += spacing) for (float gy = oy; gy < r.Bottom; gy += spacing) p.FillRect(gx, gy, 1.4f, 1.4f, t.NodeGrid.WithAlpha(0.32f));

        Vector2 G2S(Vector2 g) => new(world.X + _view.Pan.X + g.X * _view.Zoom, world.Y + _view.Pan.Y + g.Y * _view.Zoom);

        // transitions
        var defState = layer.FindState(layer.DefaultStateId);
        if (defState != null) DrawCurve(p, G2S(EntryPos(layer).pos + new Vector2(EntryW, EntryH * 0.5f)), G2S(StatePos(defState).pos + new Vector2(0, StateH * 0.5f)), EditorDraw.Hex("#55C98A"), 2f, 0f, 0, null, true, false);
        int pairIndex = 0;
        var transitions = layer.Transitions.ToList();
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i]; bool isAny = string.Equals(tr.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
            AnimatorStateData from = isAny ? null : (int.TryParse(tr.FromStateId, out int fid) ? layer.FindState(fid) : null);
            var to = int.TryParse(tr.ToStateId, out int tid) ? layer.FindState(tid) : null; if (to == null) continue;
            Vector2 ga, gb; UiColor col; float bend;
            if (isAny) { var ap = AnyPos(layer); ga = ap.pos + new Vector2(AnyW, AnyH * 0.5f); gb = StatePos(to).pos + new Vector2(0, StateH * 0.5f); col = EditorDraw.Hex("#F0A043"); bend = 28f + (pairIndex++ % 3) * 14f; }
            else
            {
                if (from == null) continue; var fp = StatePos(from); ga = fp.pos + new Vector2(StateW, StateH * 0.5f); gb = StatePos(to).pos + new Vector2(0, StateH * 0.5f); col = EditorDraw.Hex("#C9D4E3"); bend = pairIndex++ % 2 == 0 ? 0f : 16f;
            }
            bool selected = tr.Id == _selectedTransitionId; bool active = dbg != null && dbg.ActiveTransitionId == tr.Id && dbg.InTransition;
            if (tr.Mute) col = col.WithAlpha(0.35f);
            if (selected) col = EditorDraw.Hex("#FFD866");
            if (active) col = EditorDraw.Hex("#FFB02E");
            DrawCurve(p, G2S(ga), G2S(gb), col, selected || active ? 2.9f : 2f, bend * _view.Zoom, tr.Conditions.Count, active ? dbg?.TransitionAlpha : null, false, tr.Mute);
        }
        if (_makingTransition)
        {
            Vector2 a = G2S(GetSourcePort(layer, _transitionFrom));
            Vector2 b = Ui.PointerPosition;
            EditorDraw.Bezier(p, a, b, EditorDraw.Hex("#55E08A"), 2.2f, 18f, true);
        }
        // special nodes
        DrawSpecialNode(p, "Entry", EntryPos(layer), EditorDraw.Hex("#2F8F5B"), EditorDraw.Hex("#7CE0A8"), "left");
        DrawSpecialNode(p, "Any State", AnyPos(layer), EditorDraw.Hex("#9C5F1F"), EditorDraw.Hex("#FFC46B"), "both");
        DrawSpecialNode(p, "Exit", ExitPos(layer), EditorDraw.Hex("#46505E"), EditorDraw.Hex("#A8B4C4"), "none");
        foreach (var st in layer.States)
        {
            bool sel = st.Id == _selectedStateId; bool active = dbg != null && !dbg.InTransition && dbg.CurrentStateId == st.Id; bool defaultSt = st.Id == layer.DefaultStateId;
            DrawStateNode(p, layer, st, sel, active, defaultSt, active ? (dbg?.NormalizedTime ?? 0f) : 0f, dbg);
        }
        // help
        string hint = "RMB state: Make Transition  ·  Space+LMB / Alt+LMB / RMB-drag: pan  ·  Wheel: zoom  ·  Del: delete  ·  Esc: cancel";
        float hw = MathF.Min(TW(hint, 11f) + 20f, W - 20f);
        p.FillRect(new UiRect(r.X + 10f, r.Bottom - 26f, hw, 20f), t.PopupBg.WithAlpha(0.72f), 5f);
        p.Label(hint, r.X + 20f, CY(r.Bottom - 16f, 11f), hw - 20f, t.TextDim, 11f);
        p.PopClip();

        if (_pendingMenuPick)
        {
            _pendingMenuPick = false;
            float px = Math.Clamp(world.X + _view.GraphToScreen(_menuPendingAddPos).X, world.X + 4f, MathF.Max(world.X + 4f, world.X + W - 330f));
            float py = Math.Clamp(world.Y + _view.GraphToScreen(_menuPendingAddPos).Y + 6f, world.Y + 4f, MathF.Max(world.Y + 4f, world.Y + H - 380f));
            OpenClipPicker(px, py, _menuPendingAddPos);
        }
    }

    private void DrawCurve(UiPainter p, Vector2 ga, Vector2 gb, UiColor col, float th, float bendPx, int conditions, float? activeProg, bool isEntryArrow, bool mute)
    {
        Vector2 a = new(ga.X + 8f, ga.Y), b = new(gb.X - 8f, gb.Y);
        EditorDraw.Bezier(p, a, b, col, th, bendPx);
        if (!isEntryArrow && conditions > 0)
        {
            var mid = EditorDraw.BezierPoint(a, b, bendPx, 0.5f);
            var badge = new UiRect(mid.X - 16f, mid.Y - 9f, 32f, 18f);
            p.FillRect(badge, T.PopupBg, 9f); p.StrokeRect(badge, col.WithAlpha(0.8f), 1f, 9f);
            p.Label(conditions + (mute ? "m" : ""), badge.X, Ui.Painter.TextCenterY(badge.Center.Y, 11f, true), badge.W, col, 11f, true, false, 1, false);
        }
        if (activeProg.HasValue && activeProg.Value > 0.001f)
        {
            var dp = EditorDraw.BezierPoint(a, b, bendPx, Math.Clamp(activeProg.Value, 0f, 1f));
            p.Circle(dp.X, dp.Y, 7f, EditorDraw.Hex("#FFD866")); p.Circle(dp.X, dp.Y, 3.5f, T.PopupBg);
        }
    }

    private void DrawSpecialNode(UiPainter p, string title, (Vector2 pos, float w, float h) n, UiColor bg, UiColor accent, string ports)
    {
        var world = CanvasOrigin; var pos = new Vector2(world.X + _view.Pan.X + n.pos.X * _view.Zoom, world.Y + _view.Pan.Y + n.pos.Y * _view.Zoom);
        float w = n.w * _view.Zoom, h = n.h * _view.Zoom; var r = new UiRect(pos.X, pos.Y, w, h); float rad = 7f * MathF.Max(0.7f, _view.Zoom);
        p.Shadow(new UiRect(r.X, r.Y + 2f, r.W, r.H), rad, 8f, 0.6f);
        p.FillRect(r, bg, rad); p.StrokeRect(r, accent.WithAlpha(0.85f), 1.6f, rad);
        float fs = Math.Clamp(T.BaseFontSize * _view.Zoom + 0.5f, 9f, 15f);
        p.Label(title, r.X + 6f, CY(r.Center.Y, fs, true), r.W - 12f, UiColor.White, fs, true, false, 1);
        float pr = Math.Clamp(5f * _view.Zoom, 4f, 7f);
        if (ports is "left" or "both") { p.Circle(pos.X, pos.Y + h * 0.5f, pr + 1.5f, EditorDraw.Hex("#141A22")); p.Circle(pos.X, pos.Y + h * 0.5f, pr, accent); }
        if (ports is "right" or "both") { p.Circle(pos.X + w, pos.Y + h * 0.5f, pr + 1.5f, EditorDraw.Hex("#141A22")); p.Circle(pos.X + w, pos.Y + h * 0.5f, pr, accent); }
    }

    private void DrawStateNode(UiPainter p, AnimatorLayerData layer, AnimatorStateData st, bool selected, bool active, bool isDefault, float normTime, AnimatorLayerDebug dbg)
    {
        var t = T; var n = StatePos(st); var world = CanvasOrigin;
        var pos = new Vector2(world.X + _view.Pan.X + n.pos.X * _view.Zoom, world.Y + _view.Pan.Y + n.pos.Y * _view.Zoom);
        float w = StateW * _view.Zoom, h = StateH * _view.Zoom; var r = new UiRect(pos.X, pos.Y, w, h); float rad = 8f * MathF.Max(0.7f, _view.Zoom);
        UiColor border = selected ? EditorDraw.Hex("#FFD866") : active ? EditorDraw.Hex("#FFB02E") : isDefault ? EditorDraw.Hex("#4FD18C") : EditorDraw.Hex("#3C4859");
        if (active) p.Shadow(new UiRect(r.X - 3f, r.Y - 3f, r.W + 6f, r.H + 6f), rad + 3f, 16f, 0.8f);
        p.Shadow(new UiRect(r.X, r.Y + 3f, r.W, r.H), rad, 9f, 0.65f);
        p.FillRect(r, EditorDraw.Hex(active ? "#2A3748" : "#242C37"), rad);
        UiColor headerCol = isDefault ? EditorDraw.Hex("#2E6B4F") : EditorDraw.Hex("#303B4A");
        p.FillRect(new UiRect(r.X, r.Y, r.W, 19f * _view.Zoom), headerCol, rad);
        p.FillRect(new UiRect(r.X, r.Y + 19f * _view.Zoom - rad, r.W, rad), headerCol);
        float fs = Math.Clamp(t.SmallFontSize * _view.Zoom + 1.5f, 8.5f, 14f);
        p.Label(st.Name, r.X + 8f, CY(r.Y + (19f * _view.Zoom) * 0.5f + 1f, fs, true), r.W - 16f, UiColor.White, fs, true);
        float thumbS = MathF.Min(34f * _view.Zoom, r.H - 24f * _view.Zoom);
        var tr = new UiRect(r.X + 7f, r.Y + 24f * _view.Zoom, thumbS, thumbS); int thumbId = 0;
        var clipInfo = App.Db.GetInfo(AssetRef.Parse(st.Clip ?? ""));
        if (clipInfo != null) thumbId = App.Textures.Get(clipInfo.ThumbnailPath);
        p.FillRect(tr, EditorDraw.Hex("#171D25"), 4f);
        if (thumbId != 0) p.Texture(thumbId, tr, null, 4f); else p.DrawIcon("animator", tr.X + tr.W * 0.22f, tr.Y + tr.H * 0.22f, tr.W * 0.56f, EditorDraw.Hex("#7C8BA0"));
        float tx = tr.Right + 7f; float pfs = Math.Clamp(t.SmallFontSize * _view.Zoom + 0.5f, 7.5f, 12.5f);
        string clipName = string.IsNullOrEmpty(st.Clip) ? "(no clip)" : (st.Clip.Contains(':') ? st.Clip[(st.Clip.LastIndexOf(':') + 1)..] : st.Clip);
        p.Label(clipName, tx, tr.Y + 1f, MathF.Max(10f, r.Right - tx - 6f), EditorDraw.Hex("#DCE5F0"), pfs);
        p.Label($"Speed {st.Speed:0.##}" + (isDefault ? "  ·  Default" : ""), tx, tr.Y + pfs + 5f, MathF.Max(10f, r.Right - tx - 6f), EditorDraw.Hex("#8FA0B4"), pfs - 0.5f);
        if (active)
        {
            float frac = normTime - MathF.Floor(normTime);
            if (dbg != null && dbg.InTransition) frac = dbg.TransitionAlpha;
            var pr = new UiRect(r.X + 5f, r.Bottom - 5f * MathF.Max(0.7f, _view.Zoom), r.W - 10f, 3.2f * MathF.Max(0.7f, _view.Zoom));
            p.FillRect(pr, EditorDraw.Hex("#10151C"), 2f);
            p.FillRect(new UiRect(pr.X, pr.Y, MathF.Max(pr.H, pr.W * Math.Clamp(frac, 0f, 1f)), pr.H), EditorDraw.Hex("#FFB02E"), 2f);
        }
        p.StrokeRect(r, border, selected || active || isDefault ? 2f : 1f, rad);
        float pr2 = Math.Clamp(5f * _view.Zoom, 4f, 7f);
        foreach (var pp in new[] { new Vector2(pos.X, pos.Y + h * 0.5f), new Vector2(pos.X + w, pos.Y + h * 0.5f) })
        { p.Circle(pp.X, pp.Y, pr2 + 1.5f, EditorDraw.Hex("#141A22")); p.Circle(pp.X, pp.Y, pr2, EditorDraw.Hex("#C9D4E3")); }
    }

    private string CopyName(string name) { string b = name + " Copy"; string n = b; int k = 1; while (Layer.FindStateByName(n) != null) n = b + " " + (++k); return n; }

    private Vector2 GetSourcePort(AnimatorLayerData layer, string from)
    {
        if (string.Equals(from, "Any", StringComparison.OrdinalIgnoreCase)) { var ap = AnyPos(layer); return ap.pos + new Vector2(AnyW, AnyH * 0.5f); }
        if (int.TryParse(from, out int id) && layer.FindState(id) is { } s) { var sp = StatePos(s); return sp.pos + new Vector2(StateW, StateH * 0.5f); }
        return new Vector2(0, 0);
    }

    private Vector2 ToGraph(Vector2 screen) => _view.ScreenToGraph(screen - CanvasOrigin);

    private bool HitGraphRect(Vector2 gp, Vector2 pos, float w, float h, Vector2 mouseGraph)
        => mouseGraph.X >= pos.X && mouseGraph.Y >= pos.Y && mouseGraph.X <= pos.X + w && mouseGraph.Y <= pos.Y + h;

    private AnimatorStateData FindStateAt(Vector2 mouseGraph)
    {
        var layer = Layer;
        for (int i = layer.States.Count - 1; i >= 0; i--) { var s = layer.States[i]; if (HitGraphRect(mouseGraph, new Vector2(s.X, s.Y), StateW, StateH, mouseGraph)) return s; }
        return null;
    }

    private string FindPortAt(Vector2 mouseScreen)
    {
        float best = 11f; string bestId = null;
        var layer = Layer; var world = CanvasOrigin;
        void Test(string id, Vector2 gp)
        {
            var sp = new Vector2(world.X + _view.Pan.X + gp.X * _view.Zoom, world.Y + _view.Pan.Y + gp.Y * _view.Zoom);
            float d = Vector2.Distance(sp, mouseScreen); if (d < best) { best = d; bestId = id; }
        }
        var ap = AnyPos(layer); Test("Any", ap.pos + new Vector2(AnyW, AnyH * 0.5f));
        foreach (var s in layer.States) Test(s.Id.ToString(), new Vector2(s.X, s.Y) + new Vector2(StateW, StateH * 0.5f));
        return bestId;
    }

    private int FindTransitionAt(Vector2 mouseGraph)
    {
        var layer = Layer; float bestD = 8f / MathF.Max(0.4f, _view.Zoom); int best = -1;
        for (int i = 0; i < layer.Transitions.Count; i++)
        {
            var tr = layer.Transitions[i]; bool isAny = string.Equals(tr.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
            var to = int.TryParse(tr.ToStateId, out int tid) ? layer.FindState(tid) : null; if (to == null) continue;
            Vector2 ga, gb; float bend;
            if (isAny) { var ap = AnyPos(layer); ga = ap.pos + new Vector2(AnyW, AnyH * 0.5f); gb = new Vector2(to.X, to.Y) + new Vector2(0, StateH * 0.5f); bend = 36f; }
            else
            {
                if (!int.TryParse(tr.FromStateId, out int fid) || layer.FindState(fid) is not { } from) continue;
                ga = new Vector2(from.X, from.Y) + new Vector2(StateW, StateH * 0.5f); gb = new Vector2(to.X, to.Y) + new Vector2(0, StateH * 0.5f); bend = 0f;
            }
            ga.X += 8f / _view.Zoom; gb.X -= 8f / _view.Zoom;
            float d = EditorDraw.DistToBezier(mouseGraph, ga, gb, bend);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private void CanvasPressed(PointerEvent e)
    {
        if (_controller == null) return;
        Focus();
        if (e.Button == UiMouseButton.Right) return; // handled by OnRightClick on release
        if (e.Button == UiMouseButton.Middle || (e.Button == UiMouseButton.Left && (Ui.IsKeyDown(UiKey.Space) || e.HasAlt)))
        { if (_view.OnPressed(Ui, e.Position, e.Button, true)) { _canvas.CapturePointer(); e.Handle(); } return; }
        if (e.Button != UiMouseButton.Left) return;
        var mouseG = ToGraph(e.Position); var layer = Layer;
        if (_makingTransition)
        {
            var target = FindStateAt(mouseG);
            if (target != null) CreateTransition(_transitionFrom, target.Id.ToString());
            else if (!IsSpecialHit(mouseG)) _makingTransition = false;
            e.Handle(); return;
        }
        var port = FindPortAt(e.Position);
        if (port != null)
        {
            _makingTransition = true; _transitionFrom = port; St.Hint("Make transition: click a target state (Esc to cancel)"); e.Handle(); return;
        }
        var st = FindStateAt(mouseG);
        int tr = FindTransitionAt(mouseG);
        if (st != null)
        {
            _selectedStateId = st.Id; _selectedTransitionId = -1; _selectedParam = null; _inspScroll = 0; _inspKey = "";
            layer.States.Remove(st); layer.States.Add(st);
            _dragStateId = st.Id; _dragOffset = mouseG - new Vector2(st.X, st.Y); _dragMoved = false; _canvas.CapturePointer();
        }
        else if (tr >= 0) { _selectedTransitionId = layer.Transitions[tr].Id; _selectedStateId = -1; _selectedParam = null; _inspScroll = 0; _inspKey = ""; }
        else { _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; _inspKey = ""; }
        e.Handle();
    }

    private bool IsSpecialHit(Vector2 mouseG)
    {
        var layer = Layer;
        return HitGraphRect(mouseG, AnyPos(layer).pos, AnyW, AnyH, mouseG) || HitGraphRect(mouseG, EntryPos(layer).pos, EntryW, EntryH, mouseG) || HitGraphRect(mouseG, ExitPos(layer).pos, ExitW, ExitH, mouseG);
    }

    private void CanvasMoved(PointerEvent e)
    {
        if (_controller == null) return;
        if (_view.IsPanning || Ui.IsKeyDown(UiKey.Space) || Ui.MiddleDown) { if (_view.OnMove(Ui, e.Position)) return; }
        if (_view.OnMove(Ui, e.Position)) return;
        if (_dragStateId >= 0 && Ui.LeftDown)
        {
            var layer = Layer; var ds = layer.FindState(_dragStateId);
            if (ds == null) { _dragStateId = -1; return; }
            var np = ToGraph(e.Position) - _dragOffset; ds.X = np.X; ds.Y = np.Y; _dragMoved = true; MarkDirty();
        }
    }

    private void CanvasReleased(PointerEvent e)
    {
        if (_controller == null) return;
        if (e.Button == UiMouseButton.Right)
        {
            bool click = _view.ConsumeRightClick(e.Position, out _);
            _view.OnReleased(e.Button);
            if (click) { OpenCanvasContextMenu(e.Position); e.Handle(); }
            return;
        }
        if (_dragStateId >= 0 && e.Button == UiMouseButton.Left)
        {
            var ds = Layer.FindState(_dragStateId);
            if (_dragMoved && ds != null) { ds.X = MathF.Round(ds.X / 4f) * 4f; ds.Y = MathF.Round(ds.Y / 4f) * 4f; MarkDirty(); }
            _dragStateId = -1; _canvas.ReleasePointer();
        }
        _view.OnReleased(e.Button);
    }

    private void CanvasWheel(WheelEvent e)
    {
        if (_controller == null || Ui.HasBlockingOverlay || Ui.IsEditing) return;
        _view.ZoomAt(e.Position - CanvasOrigin, e.DeltaY);
        e.Handle();
    }

    private void CanvasKey(KeyEvent e)
    {
        if (_controller == null || Ui.IsEditing) return;
        if (e.Key == UiKey.Delete || e.Key == UiKey.Backspace) { DeleteSelected(); e.Handle(); }
        else if (e.Key == UiKey.Escape && _makingTransition) { _makingTransition = false; St.Hint("Transition creation cancelled"); e.Handle(); }
    }

    private void CanvasRightClick(PointerEvent e)
    {
        // Right-click is handled on release in CanvasReleased; nothing to do here.
    }

    private void OpenCanvasContextMenu(Vector2 screen)
    {
        var layer = Layer; var mouseG = ToGraph(screen);
        var items = new List<MenuItemModel>();
        var underState = FindStateAt(mouseG); bool underAny = HitGraphRect(mouseG, AnyPos(layer).pos, AnyW, AnyH, mouseG);
        if (underState != null)
        {
            var sid = underState.Id; var sname = underState.Name; var stateSrc = underState;
            _selectedStateId = sid; _selectedTransitionId = -1; _selectedParam = null; _inspKey = "";
            items.Add(new("Make Transition", () => { _transitionFrom = sid.ToString(); _makingTransition = true; St.Hint("Make transition: click a target state (Esc to cancel)"); }) { Icon = "animator" });
            items.Add(new("Set as Default State", () => { layer.DefaultStateId = sid; MarkDirty(); }) { Icon = "success" });
            items.Add(new("Duplicate State", () =>
            {
                var copy = stateSrc.Clone(); copy.Id = layer.NextStateId(); copy.Name = CopyName(sname); copy.X += 36; copy.Y += 36;
                layer.States.Add(copy); _selectedStateId = copy.Id; _inspKey = ""; MarkDirty();
            }) { Shortcut = "Ctrl+D", Icon = "duplicate" });
            items.Add(MenuItemModel.Sep());
            items.Add(new("Delete State", () => DeleteStateById(layer, sid)) { Shortcut = "Del", Icon = "trash" });
        }
        else if (underAny)
        {
            items.Add(new("Make Transition from Any State", () => { _transitionFrom = "Any"; _makingTransition = true; St.Hint("Make transition from Any State: click a target state"); }) { Icon = "animator" });
        }
        else
        {
            int ti = FindTransitionAt(mouseG);
            if (ti >= 0)
            {
                var tr = layer.Transitions[ti]; _selectedTransitionId = tr.Id; _selectedStateId = -1; _inspKey = "";
                items.Add(new("Delete Transition", DeleteSelected) { Shortcut = "Del", Icon = "trash" });
                items.Add(new("Toggle Mute", () => { if (ti < Layer.Transitions.Count) { Layer.Transitions[ti].Mute = !Layer.Transitions[ti].Mute; MarkDirty(); } }) { Checked = () => ti < Layer.Transitions.Count && Layer.Transitions[ti].Mute });
            }
            else
            {
                _menuPendingAddPos = mouseG;
                items.Add(new("Add State…", () => { _pendingMenuPick = true; }) { Icon = "plus" });
                items.Add(MenuItemModel.Sep());
                items.Add(new("Fit Graph to View", () => _needFit = true) { Shortcut = "F" });
            }
        }
        MenuPopup.ShowAtPointer(Ui, items, 230f, "anim.ctx.");
    }

    private void CreateTransition(string from, string to)
    {
        _makingTransition = false; var layer = Layer;
        if (!int.TryParse(to, out int tid) || layer.FindState(tid) == null) return;
        if (!string.Equals(from, "Any", StringComparison.OrdinalIgnoreCase) && (!int.TryParse(from, out int fid) || fid == tid || layer.FindState(fid) == null)) { St.Hint("A transition needs two different states"); return; }
        var tr = _controller.AddTransition(layer, from, to);
        _selectedTransitionId = tr.Id; _selectedStateId = -1; _selectedParam = null; _inspScroll = 0; _inspKey = ""; MarkDirty();
        St.Hint("Transition created — configure conditions in the Inspector");
    }

    private void DeleteStateById(AnimatorLayerData layer, int sid)
    {
        var s = layer.FindState(sid); if (s == null) return;
        layer.States.Remove(s); string id = sid.ToString();
        layer.Transitions.RemoveAll(t => t.FromStateId == id || t.ToStateId == id);
        if (layer.DefaultStateId == sid) layer.DefaultStateId = layer.States.Count > 0 ? layer.States[0].Id : -1;
        if (_selectedStateId == sid) { _selectedStateId = -1; _inspKey = ""; } MarkDirty();
    }

    private void DeleteSelected()
    {
        var layer = Layer;
        if (_selectedTransitionId >= 0) { layer.Transitions.RemoveAll(t => t.Id == _selectedTransitionId); _selectedTransitionId = -1; _inspKey = ""; MarkDirty(); }
        else if (_selectedStateId >= 0) DeleteStateById(layer, _selectedStateId);
    }

    // ================================================================ clip picker overlay
    private void OpenClipPicker(float screenX, float screenY, Vector2 graphPos)
    {
        _clipPickerHandle?.Close();
        _clipPickerGraphPos = graphPos; _clipSearch = "";
        var popup = new ClipPickerPopup(this);
        const float w = 330f, h = 380f;
        float x = Math.Clamp(screenX, 4f, MathF.Max(4f, Ui.Width - w - 4f));
        float y = screenY; if (y + h > Ui.Height - 4f) y = MathF.Max(4f, Ui.Height - h - 4f);
        _clipPickerHandle = Ui.Overlay.Show(popup, new OverlayOptions { Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(x, y, w, h), ClampToViewport = false });
    }

    private void AddState(string clipKey, Vector2 graphPos)
    {
        if (_controller == null) return;
        var layer = Layer; var st = _controller.AddState("New State", clipKey, 0, 0, layer);
        float snapX = MathF.Round(graphPos.X / 8f) * 8f, snapY = MathF.Round(graphPos.Y / 8f) * 8f;
        int tries = 0; while (layer.States.Any(s => s.Id != st.Id && MathF.Abs(s.X - snapX) < 8 && MathF.Abs(s.Y - snapY) < 8) && tries < 12) { snapX += 28; snapY += 28; tries++; }
        st.X = snapX; st.Y = snapY;
        int k = 1; string baseName = string.IsNullOrEmpty(clipKey) ? "New State" : (clipKey.Contains(':') ? clipKey[(clipKey.LastIndexOf(':') + 1)..] : "New State"); string nm = baseName;
        while (layer.FindStateByName(nm) != null && layer.States.Count(s => s.Name == nm) > 1) nm = baseName + " " + (++k);
        st.Name = nm; _selectedStateId = st.Id; _selectedTransitionId = -1; _selectedParam = null; _inspScroll = 0; _inspKey = ""; MarkDirty();
    }

    private sealed class ClipPickerPopup : PopupPanelBase
    {
        private readonly AnimatorPanel _panel;
        private readonly TextField _search;
        private readonly ClipList _list;
        public ClipPickerPopup(AnimatorPanel panel) : base(panel.App)
        {
            _panel = panel; PanelW = 330f; PanelH = 380f; Name = "anim_clip_picker";
            _search = new TextField { Name = "anim_clip_search", Placeholder = "Search animation clips…" };
            _search.Changed = v => { _panel._clipSearch = v ?? ""; _list.Invalidate(); };
            _list = new ClipList(this) { Name = "anim_clip_list" };
            AddRange(_search, _list);
        }
        protected override void ArrangeChildren(UiRect c)
        {
            PlaceChild(_search, 8f, 7f, PanelW - 16f, 28f);
            PlaceChild(_list, 4f, 40f, PanelW - 8f, PanelH - 44f);
        }
        private sealed class ClipList : Widget
        {
            private readonly ClipPickerPopup _popup;
            public ClipList(ClipPickerPopup popup) { _popup = popup; Focusable = true; ClipChildren = true; }
            protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
            public void Invalidate() { }
            protected override void OnPaint(UiPainter p) => _popup.PaintList(this, p);
            public override void OnPointerWheel(WheelEvent e) => _popup.Wheel(e);
            public override void OnClick(PointerEvent e) => _popup.ListClick(e.Position - new Vector2(Bounds.X, Bounds.Y));
        }
        private float _scroll;
        private const float RowH = 40f;
        private List<AssetInfo> Filtered()
            => App.Db.AllAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Where(a => _panel._clipSearch.Length == 0 || a.DisplayName.IndexOf(_panel._clipSearch, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        private void Wheel(WheelEvent e)
        {
            var items = Filtered(); float listH = PanelH - 44f - 4f; float contentH = (items.Count + 1) * RowH + 6f;
            _scroll = Math.Clamp(_scroll - e.DeltaY * 46f, 0f, MathF.Max(0f, contentH - listH)); e.Handle();
        }
        private void PaintList(Widget list, UiPainter p)
        {
            var t = T; var items = Filtered(); float w = list.Bounds.W, h = list.Bounds.H;
            float contentH = (items.Count + 1) * RowH + 6f;
            _scroll = Math.Clamp(_scroll, 0f, MathF.Max(0f, contentH - h));
            var bx = list.Bounds.X; var by = list.Bounds.Y;
            var mouseLocal = Ui.PointerPosition - new Vector2(bx, by);
            _clipHits.Clear();
            p.PushClip(list.Bounds);
            float ry = 2f - _scroll;
            var gp = _panel._clipPickerGraphPos;
            {
                var rr0 = new UiRect(2f, ry, w - 8f, RowH - 2f);
                bool hov0 = rr0.Contains(mouseLocal) && !Ui.HasBlockingOverlay;
                p.FillRect(new UiRect(bx + rr0.X, by + rr0.Y, rr0.W, rr0.H), hov0 ? t.Hover : UiColor.Transparent, 5f);
                p.DrawIcon("plus", bx + 2f + 8f, by + ry + RowH * 0.5f - 8f, 16f, t.TextDim);
                p.Label("Empty State (no clip)", bx + 2f + 34f, by + ry + RowH * 0.5f - t.BaseFontSize * 0.62f, w - 40f, t.Text, t.BaseFontSize);
                _clipHits.Add(("anim_clip_empty", new UiRect(bx + 2f, by + ry, w - 8f, RowH - 2f), () => { Close(); _panel.AddState("", gp); }));
            }
            ry += RowH;
            for (int ci = 0; ci < items.Count; ci++)
            {
                var clip = items[ci];
                if (ry + RowH >= -1f && ry <= h + 1f)
                {
                    var rr = new UiRect(2f, ry, w - 8f, RowH - 2f); string key = clip.Key; string disp = clip.DisplayName; string sub = clip.RelativeFolder + "  ·  " + clip.SubKey; string rel = clip.ThumbnailPath;
                    bool hov = rr.Contains(mouseLocal) && !Ui.HasBlockingOverlay;
                    p.FillRect(new UiRect(bx + rr.X, by + rr.Y, rr.W, rr.H), hov ? t.Hover : UiColor.Transparent, 5f);
                    var tr = new UiRect(bx + rr.X + 5f, by + rr.Y + 4f, 32f, 32f); int tt = App.Textures.Get(rel);
                    if (tt != 0) p.Texture(tt, tr, null, 4f); else { p.FillRect(tr, EditorDraw.Hex("#171D25"), 4f); p.DrawIcon("animator", tr.X + 7f, tr.Y + 7f, 18f, t.TextDim); }
                    p.Label(disp, bx + rr.X + 44f, by + rr.Y + 2f, rr.W - 100f, t.Text, t.BaseFontSize);
                    p.Label(sub, bx + rr.X + 44f, by + rr.Y + 20f, rr.W - 50f, t.TextDim, 11.5f);
                    _clipHits.Add(("clipitem." + ci, new UiRect(bx + rr.X, by + rr.Y, rr.W, rr.H), () => { Close(); _panel.AddState(key, gp); }));
                }
                ry += RowH;
            }
            if (items.Count == 0)
            {
                float hy = MathF.Max(2f, ry + 8f);
                p.Label("No animation clips in project. Import a model with animations (e.g. Fox.glb).", bx + 10f, by + hy, w - 20f, t.TextDim, 12.5f);
            }
            p.PopClip();
        }
        private readonly List<(string id, UiRect rect, Action act)> _clipHits = new();
        private void ListClick(Vector2 local)
        {
            if (Ui.HasBlockingOverlay && Ui.Overlay.Top != Ui.Overlay.HandleFor(this)) return;
            for (int i = _clipHits.Count - 1; i >= 0; i--) if (_clipHits[i].rect.Contains(local)) { _clipHits[i].act(); return; }
        }
        private void Close() { _panel._clipPickerHandle?.Close(); }
    }

    // ================================================================ inspector (real controls rebuilt on selection change)
    private string ComputeInspKey()
    {
        if (_controller == null) return "none";
        string ctl = CurrentController.Guid;
        if (_selectedStateId >= 0) { var s = Layer.FindState(_selectedStateId); return s == null ? "none" : $"state:{ctl}:{_activeLayer}:{_selectedStateId}:{s.Clip}:{s.Speed}:{s.CycleOffset}:{s.WriteDefaultValues}:{Layer.DefaultStateId}"; }
        if (_selectedTransitionId >= 0)
        {
            var tr = Layer.Transitions.FirstOrDefault(t => t.Id == _selectedTransitionId); if (tr == null) return "none";
            var conds = string.Join(",", tr.Conditions.Select(c => c.Parameter + ":" + c.Mode + ":" + c.Threshold));
            return $"trans:{ctl}:{_activeLayer}:{tr.Id}:{tr.HasExitTime}:{tr.ExitTime}:{tr.HasFixedDuration}:{tr.TransitionDuration}:{tr.TransitionOffset}:{tr.Mute}:{tr.Solo}:{tr.Priority}:{conds}:{_controller.Parameters.Count}";
        }
        if (_selectedParam != null) { var prm = _controller.FindParameter(_selectedParam); return prm == null ? "none" : $"param:{ctl}:{prm.Name}:{prm.Type}:{prm.FloatDefault}:{prm.IntDefault}:{prm.BoolDefault}"; }
        return $"summary:{ctl}:{_activeLayer}:{Layer.States.Count}:{Layer.Transitions.Count}:{Layer.DefaultStateId}";
    }

    private void EnsureInspector()
    {
        string key = ComputeInspKey();
        if (key == _inspKey) return;
        _inspKey = key;
        _inspContent.Clear();
        if (_controller == null) { _inspContent.Height = Length.Px(200f); _inspContentH = 200f; return; }
        float w = MathF.Max(60f, _rightRect.W - 26f); const float x = 12f; float y = 12f;
        void Lbl(string s, float lx, float ly, float lw, UiColor c, float fs = 0f, bool bold = false, bool mono = false) { _drawLabels.Add((s, lx, ly, lw, c, fs, bold, mono)); }
        _drawLabels.Clear(); _customHits.Clear();
        void Add(Widget widget, float wx, float wy, float ww, float hh) { _inspContent.Add(widget); _inspContent.Place(widget, wx, wy, ww, hh); }
        void TextFieldAt(string name, float tx, float ty, float tw, Func<string> get, Action<string> set, string ph = "")
        {
            var f = new TextField { Name = name, Placeholder = ph }; f.BindText(get, set); f.Submitted = set; Add(f, tx, ty, tw, 27f);
        }
        void NumAt(string name, float tx, float ty, float tw, Func<float> get, Action<float> set, float min, float max, string fmt, float speed = 0.1f)
        {
            var nf = new NumericField { Name = name, Speed = speed, Min = min, Max = max, Format = fmt }; nf.BindValue(get, set); Add(nf, tx, ty, tw, 26f);
        }
        void SliderAt(string name, float tx, float ty, float tw, string label, Func<float> get, Action<float> set, float min, float max)
        {
            var s = new Slider(label, get(), min, max, null, 84f) { Name = name }; s.BindValue(get, v => set(MathF.Round(v * 100f) / 100f)); Add(s, tx, ty, tw, 26f);
        }
        void CheckAt(string name, float tx, float ty, string label, Func<bool> get, Action<bool> set, float tw = 0f)
        {
            var cb = new Checkbox(label, get(), v => { }); cb.Name = name; cb.BindChecked(get, v => set(v)); cb.Changed = v => set(v); Add(cb, tx, ty, tw <= 0f ? 160f : tw, 24f);
        }
        void BtnAt(string name, float tx, float ty, float tw, string label, Action onClick, string icon = null)
        {
            var b = new Button(label, onClick, ButtonVariant.Default, icon) { Name = name }; Add(b, tx, ty, tw, 28f);
        }
        void Section(string title)
        {
            Lbl(title, x, y, w, T.TextDim, 11.5f, true); y += 22f;
        }
        void KeyValue(string label, Func<string> value)
        {
            int idx = _drawLabels.Count;
            Lbl(label, x, y, 90f, T.TextDim, 12f);
            Lbl("", x + 92f, y, w - 92f, T.Text, 12f, false, true);
            _kvValues[idx + 1] = value; y += 22f;
        }

        var layer = Layer;
        var state = _selectedStateId >= 0 ? layer.FindState(_selectedStateId) : null;
        var transition = _selectedTransitionId >= 0 ? layer.Transitions.FirstOrDefault(tr => tr.Id == _selectedTransitionId) : null;
        var param = _selectedParam != null ? _controller.FindParameter(_selectedParam) : null;

        if (state != null)
        {
            Section("STATE");
            Lbl("Name", x, y + 5f, 64f, T.TextDim, 13f); TextFieldAt("as_name", x + 66f, y, w - 66f, () => state.Name, s => { if (s != state.Name) { state.Name = s; MarkDirty(); } }, "State name"); y += 32f;
            Lbl("Clip", x, y + 5f, 64f, T.TextDim, 13f);
            var clipRef = AssetRef.Parse(state.Clip ?? "");
            var clipInfo = App.Db.GetInfo(clipRef);
            _customHits.Add((new UiRect(x + 66f, y, w - 66f, 30f), "as_clip", new UiRect(x + 66f, y, w - 66f, 30f), () =>
            {
                var items = new List<MenuItemModel> { new("(No Clip)", () => { state.Clip = ""; MarkDirty(); }) };
                foreach (var a in App.Db.AllAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase))
                { string key = a.Key; items.Add(new(a.DisplayName, () => { state.Clip = key; MarkDirty(); })); }
                MenuPopup.Show(Ui, new UiRect(Bounds.X + _rightRect.X + 66f, Bounds.Y + _rightRect.Y + y + 30f, w - 66f, 26f), items, 240f, "as_clip.item.");
            }));
            _stateClipText = clipInfo?.DisplayName ?? (clipRef.IsEmpty ? "(No Clip)" : clipRef.Key);
            y += 38f;
            SliderAt("as_speed", x, y, w, "Speed", () => state.Speed, v => { if (MathF.Abs(v - state.Speed) > 0.002f) { state.Speed = v; MarkDirty(); } }, -2f, 4f); y += 30f;
            SliderAt("as_offset", x, y, w, "Cycle Offset", () => state.CycleOffset, v => { if (MathF.Abs(v - state.CycleOffset) > 0.002f) { state.CycleOffset = v; MarkDirty(); } }, 0f, 1f); y += 30f;
            CheckAt("as_write", x, y, "Write Default Values", () => state.WriteDefaultValues, v => { if (v != state.WriteDefaultValues) { state.WriteDefaultValues = v; MarkDirty(); } }); y += 28f;
            var rt = PreviewRuntime();
            if (rt != null && rt.Controller.Layers.Count > _activeLayer)
            {
                var lr = rt.GetLayer(_activeLayer); var dbg = lr.GetDebug(); bool active = !dbg.InTransition && dbg.CurrentStateId == state.Id;
                KeyValue("Live", () => active ? "Playing" : (dbg.InTransition && dbg.ToStateId == state.Id ? "Transitioning in" : "—"));
            }
            var clip = App.Db.LoadClip(clipRef);
            if (clip != null) KeyValue("Clip", () => $"{clip.Duration:F2}s  ·  loop {(clip.Loop ? "on" : "off")}  ·  {clip.Tracks.Count} property tracks");
            y += 6f;
            if (layer.DefaultStateId == state.Id)
            {
                _customTexts.Add((new UiRect(x, y, w, 26f), "Default State (Entry)", T.Success));
                y += 32f;
            }
            else BtnAt("as_default", x, y, w, "Set as Default State", () => { layer.DefaultStateId = state.Id; MarkDirty(); _inspKey = ""; }, "success");
            if (layer.DefaultStateId != state.Id) y += 34f;
            BtnAt("as_transition", x, y, w, "Make Transition from This State", () => { _transitionFrom = state.Id.ToString(); _makingTransition = true; FocusCanvas(); }, "animator"); y += 34f;
            BtnAt("as_delete", x, y, w, "Delete State", () => DeleteStateById(layer, state.Id), "trash"); y += 34f;
        }
        else if (transition != null)
        {
            bool isAny = string.Equals(transition.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
            string fromName = isAny ? "Any State" : (int.TryParse(transition.FromStateId, out int fid) && layer.FindState(fid) is { } fs ? fs.Name : "<missing>");
            string toName = int.TryParse(transition.ToStateId, out int tid) && layer.FindState(tid) is { } ts ? ts.Name : "<missing>";
            Section("TRANSITION");
            Lbl($"{fromName}  →  {toName}", x, y, w, T.Text, T.BaseFontSize, true); y += 26f;
            if (!isAny)
            {
                CheckAt("tr_exit", x, y, "Has Exit Time", () => transition.HasExitTime, v => { if (v != transition.HasExitTime) { transition.HasExitTime = v; MarkDirty(); _inspKey = ""; } }); y += 28f;
                if (transition.HasExitTime)
                {
                    SliderAt("tr_exittime", x, y, w, "Exit Time", () => transition.ExitTime, v => { if (MathF.Abs(v - transition.ExitTime) > 0.002f) { transition.ExitTime = v; MarkDirty(); } }, 0f, 3f); y += 30f;
                    Lbl("Normalized; > 1 waits extra loops.", x, y, w, T.TextDisabled, 11.5f); y += 20f;
                }
            }
            CheckAt("tr_fixed", x, y, "Fixed Duration (seconds)", () => transition.HasFixedDuration, v => { if (v != transition.HasFixedDuration) { transition.HasFixedDuration = v; MarkDirty(); _inspKey = ""; } }); y += 28f;
            SliderAt("tr_dur", x, y, w, transition.HasFixedDuration ? "Duration (s)" : "Duration (norm)", () => transition.TransitionDuration, v => { if (MathF.Abs(v - transition.TransitionDuration) > 0.002f) { transition.TransitionDuration = v; MarkDirty(); } }, 0f, transition.HasFixedDuration ? 2f : 1.5f); y += 30f;
            SliderAt("tr_off", x, y, w, "Offset", () => transition.TransitionOffset, v => { if (MathF.Abs(v - transition.TransitionOffset) > 0.002f) { transition.TransitionOffset = v; MarkDirty(); } }, 0f, 1f); y += 32f;
            Lbl("CONDITIONS", x, y, w, T.TextDim, 11.5f, true); y += 20f;
            if (transition.Conditions.Count == 0)
            {
                Lbl(transition.HasExitTime ? "No conditions: transitions when exit time is reached." : "No conditions and no exit time: transition will never trigger. Add a condition or enable exit time.", x, y, w, transition.HasExitTime ? T.TextDisabled : T.Warning, 12f); y += 34f;
            }
            string[] modes = { "If", "If Not", "Greater", "Less", "Equals", "Not Equal" };
            var pNames = _controller.Parameters.Select(p => p.Name).ToList(); if (pNames.Count == 0) pNames.Add("<no params>");
            for (int ci = 0; ci < transition.Conditions.Count; ci++)
            {
                var cond = transition.Conditions[ci]; int idx = ci;
                var cbBox = new UiRect(x, y, w, 76f); _customBoxes.Add(cbBox);
                var mode = new Dropdown(modes, (int)cond.Mode, i => { cond.Mode = (AnimatorConditionMode)i; MarkDirty(); }) { Name = "tr_cmode_" + ci };
                Add(mode, x + 5f, y + 5f, 96f, 25f);
                int curP = Math.Max(0, _controller.Parameters.FindIndex(p => p.Name == cond.Parameter));
                var pd = new Dropdown(pNames, curP, i => { if (i >= 0 && i < _controller.Parameters.Count) { cond.Parameter = _controller.Parameters[i].Name; MarkDirty(); _inspKey = ""; } }) { Name = "tr_cparam_" + ci };
                Add(pd, x + 96f + 9f, y + 5f, MathF.Max(30f, w - 96f - 44f), 25f);
                var del = new IconButton("close", () => { if (idx < transition.Conditions.Count) transition.Conditions.RemoveAt(idx); MarkDirty(); _inspKey = ""; }, false) { Name = "tr_cdel_" + ci, IconSize = 11f, Tint = T.TextDim };
                Add(del, x + w - 28f, y + 6f, 23f, 23f);
                var pFound = _controller.Parameters.FirstOrDefault(p => p.Name == cond.Parameter);
                bool needsThreshold = cond.Mode is AnimatorConditionMode.Greater or AnimatorConditionMode.Less or AnimatorConditionMode.Equals or AnimatorConditionMode.NotEqual;
                if (pFound != null) Lbl($"{pFound.Name}: {pFound.Type}", x + 8f, y + 38f, w - 16f, T.TextDim, 12f);
                if (needsThreshold && pFound != null && pFound.Type is AnimatorParameterType.Float or AnimatorParameterType.Int)
                {
                    bool intP = pFound.Type == AnimatorParameterType.Int;
                    Lbl("Threshold", x + 8f, y + 56f, 64f, T.TextDim, 12f);
                    NumAt("tr_cth_" + ci, x + 74f, y + 49f, 80f, () => cond.Threshold, v => { float n = intP ? MathF.Round(v) : v; if (MathF.Abs(n - cond.Threshold) > 1e-5f) { cond.Threshold = n; MarkDirty(); } }, -1e9f, 1e9f, intP ? "0" : "0.###", intP ? 0.2f : 0.02f);
                }
                y += 80f;
            }
            if (_controller.Parameters.Count == 0) { Lbl("Create parameters in the left panel first.", x, y, w, T.TextDisabled, 12f); y += 24f; }
            else
            {
                BtnAt("tr_addcond", x, y, w, "Add Condition", () =>
                {
                    var p0 = _controller.Parameters[0];
                    transition.Conditions.Add(new AnimatorConditionData { Parameter = p0.Name, Mode = p0.Type is AnimatorParameterType.Float or AnimatorParameterType.Int ? AnimatorConditionMode.Greater : AnimatorConditionMode.If });
                    MarkDirty(); _inspKey = "";
                }, "plus"); y += 30f;
            }
            y += 4f;
            CheckAt("tr_mute", x, y, "Mute", () => transition.Mute, v => { if (v != transition.Mute) { transition.Mute = v; MarkDirty(); } }, 80f);
            CheckAt("tr_solo", x + 90f, y, "Solo", () => transition.Solo, v => { if (v != transition.Solo) { transition.Solo = v; MarkDirty(); } }, 80f); y += 28f;
            Lbl("Priority", x, y + 5f, 84f, T.TextDim, 13f);
            NumAt("tr_prio", x + 90f, y, 70f, () => transition.Priority, v => { int n = Math.Clamp((int)MathF.Round(v), -100, 100); if (n != transition.Priority) { transition.Priority = n; MarkDirty(); } }, -100f, 100f, "0", 0.2f); y += 34f;
            BtnAt("tr_delete", x, y, w, "Delete Transition", () => { layer.Transitions.Remove(transition); _selectedTransitionId = -1; _inspKey = ""; MarkDirty(); }, "trash"); y += 34f;
        }
        else if (param != null)
        {
            Section("PARAMETER");
            Lbl("Name", x, y + 5f, 64f, T.TextDim, 13f);
            TextFieldAt("ap_name", x + 66f, y, w - 66f, () => param.Name, s => { if (s != param.Name && s != null) { param.Name = s; _selectedParam = s; MarkDirty(); _inspKey = ""; } }, "name"); y += 32f;
            Lbl("Type", x, y + 5f, 64f, T.TextDim, 13f);
            Lbl(param.Type.ToString(), x + 66f, y + 5f, w - 66f, T.Accent, 13f, true, true); y += 30f;
            switch (param.Type)
            {
                case AnimatorParameterType.Float:
                    Lbl("Default", x, y + 5f, 64f, T.TextDim, 13f);
                    NumAt("ap_f", x + 66f, y, w - 66f, () => param.FloatDefault, v => { if (MathF.Abs(v - param.FloatDefault) > 1e-6f) { param.FloatDefault = v; MarkDirty(); } }, -1e9f, 1e9f, "0.###", 0.01f); y += 34f; break;
                case AnimatorParameterType.Int:
                    Lbl("Default", x, y + 5f, 64f, T.TextDim, 13f);
                    NumAt("ap_i", x + 66f, y, w - 66f, () => param.IntDefault, v => { int n = (int)MathF.Round(v); if (n != param.IntDefault) { param.IntDefault = n; MarkDirty(); } }, -1e9f, 1e9f, "0", 0.2f); y += 34f; break;
                case AnimatorParameterType.Bool:
                    CheckAt("ap_b", x, y, "Default: " + (param.BoolDefault ? "true" : "false"), () => param.BoolDefault, v => { if (v != param.BoolDefault) { param.BoolDefault = v; MarkDirty(); _inspKey = ""; } }); y += 30f; break;
                case AnimatorParameterType.Trigger:
                    Lbl("Triggers reset automatically when consumed by a transition.", x, y, w, T.TextDim, 12.5f); y += 30f; break;
            }
            y += 6f;
            BtnAt("ap_del", x, y, w, "Delete Parameter", () => { RemoveParameter(param); MarkDirty(); }, "trash"); y += 34f;
        }
        else
        {
            Section("INSPECTOR");
            Lbl("Select a state, transition or parameter to edit it. Right-click a state and choose Make Transition, then click the target state.", x, y, w, T.TextDim, 13f); y += 52f;
            Section("LAYER SUMMARY");
            KeyValue("Layer", () => layer.Name); KeyValue("States", () => layer.States.Count.ToString()); KeyValue("Transitions", () => layer.Transitions.Count.ToString()); KeyValue("Default", () => layer.FindState(layer.DefaultStateId)?.Name ?? "<none>");
            y += 8f; Section("SHORTCUTS");
            void K(string k, string d) { Lbl(k, x, y, 86f, T.Text, 11.5f, true, true); Lbl(d, x + 90f, y, MathF.Max(10f, w - 90f), T.TextDim, 11.5f); y += 25f; }
            K("RMB state", "Transition / Default"); K("Drag port", "Link to a state"); K("Space+LMB", "Pan (Alt / RMB drag)"); K("Wheel", "Zoom at cursor"); K("Delete", "Delete selection"); K("Esc", "Cancel transition");
            y += 18f;
        }
        _inspContentH = MathF.Max(_rightRect.H + 20f, y + 18f);
        _inspContent.Height = Length.Px(_inspContentH);
    }

    private readonly List<(string text, float x, float y, float w, UiColor c, float fs, bool bold, bool mono)> _drawLabels = new();
    private readonly Dictionary<int, Func<string>> _kvValues = new();
    private readonly List<(UiRect rect, string id, UiRect localRect, Action onClick)> _customHits = new();
    private readonly List<UiRect> _customBoxes = new();
    private readonly List<(UiRect rect, string text, UiColor color)> _customTexts = new();
    private string _stateClipText = "";

    private void FocusCanvas() { _canvas.Focus(); }

    // ================================================================ inspector painting / custom hits
    private void PaintInspector(UiPainter p)
    {
        var t = T; if (_controller == null) return;
        float ox = _inspContent.Bounds.X + 12f, oy = _inspContent.Bounds.Y;
        foreach (var b in _customBoxes) p.FillRect(new UiRect(ox - 12f + b.X, oy + b.Y, b.W, b.H), t.InputBg.WithAlpha(0.55f), 5f);
        foreach (var ct in _customTexts)
        {
            var r = new UiRect(ox - 12f + ct.rect.X, oy + ct.rect.Y, ct.rect.W, ct.rect.H);
            p.FillRect(r, t.Success.WithAlpha(0.14f), 5f);
            p.Label(ct.text, r.X + 8f, CY(r.Center.Y, 12.5f, true), r.W - 16f, t.Success, 12.5f, true);
        }
        foreach (var h in _customHits)
        {
            var wr = new UiRect(ox - 12f + h.rect.X, oy + h.rect.Y, h.rect.W, h.rect.H);
            p.FillRect(wr, t.InputBg, 4f); p.StrokeRect(wr, t.Border, 1f, 4f);
            p.Label(_stateClipText ?? "", wr.X + 9f, CY(wr.Center.Y, 13f), wr.W - 30f, t.Text, 13f);
            p.DrawIcon("chevron-down", wr.Right - 20f, wr.Center.Y - 6f, 12f, t.TextDim);
        }
        for (int i = 0; i < _drawLabels.Count; i++)
        {
            var d = _drawLabels[i]; string text = d.text;
            if (_kvValues.TryGetValue(i, out var g)) text = g();
            float fs = d.fs <= 0f ? t.BaseFontSize : d.fs;
            p.Label(text ?? "", ox + d.x, CY(oy + d.y + 8f, fs, d.bold, d.mono), d.w, d.c, fs, d.bold, d.mono);
        }
    }

    private void InspectorClick(Vector2 local)
    {
        if (Ui.HasBlockingOverlay || _controller == null) return;
        for (int i = _customHits.Count - 1; i >= 0; i--)
        {
            if (_customHits[i].rect.Contains(local)) { _customHits[i].onClick(); return; }
        }
    }
}
