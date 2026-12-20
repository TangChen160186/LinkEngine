using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI;

namespace LinkEngine.Editor;

public sealed class AnimatorPanel
{
    private readonly EditorApplication _app;
    public AssetRef CurrentController { get; private set; }
    private AnimatorControllerData _controller;
    private int _activeLayer;
    private readonly GraphView _view = new();
    private bool _needFit = true;
    private bool _dirty; private double _dirtyTime;
    private float _leftScroll, _inspScroll, _inspH = 500, _leftH = 900;
    // selection
    private int _selectedStateId = -1; private int _selectedTransitionId = -1; private string _selectedParam;
    // drag state
    private int _dragStateId = -1; private Vector2 _dragOffset; private bool _dragMoved;
    private bool _makingTransition; private string _transitionFrom = "";
    private GameObject _previewObject;
    private const float StateW = 176f, StateH = 62f, EntryW = 96f, EntryH = 42f, AnyW = 116f, AnyH = 48f, ExitW = 76f, ExitH = 36f;

    public AnimatorPanel(EditorApplication app) { _app = app; }

    // ================================================================ open / save
    public void OpenFirstAvailable()
    {
        var a = _app.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimatorController && x.Name.Equals("FoxController", StringComparison.OrdinalIgnoreCase)) ?? _app.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimatorController);
        if (a != null) OpenController(new AssetRef(a.Guid));
    }
    public void OpenController(AssetRef r)
    {
        if (r.IsEmpty) return;
        if (_dirty && !CurrentController.IsEmpty) Save();
        var c = _app.Db.LoadController(r); if (c == null) { _app.State.Hint("Failed to load animator controller"); return; }
        CurrentController = r; _controller = c; _activeLayer = 0; _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; _dragStateId = -1; _makingTransition = false; _dirty = false; _needFit = true; _previewObject = null;
        _view.Zoom = 0.9f; _app.State.ActiveGraphAsset = r.Guid;
        _app.State.Workspace.OpenPanel("animator", "center"); _app.State.Workspace.ActivatePanel("animator");
        _app.State.Hint($"Opened animator controller '{c.Name}'");
    }
    private void MarkDirty() { _dirty = true; _dirtyTime = EngineTime.TotalTime; }
    private void Save()
    {
        if (_controller == null || CurrentController.IsEmpty) return;
        _controller.EnsureValid(); _app.Db.SaveController(CurrentController.Guid, _controller); _dirty = false;
        // Rebuild edit-mode preview runtimes on objects using this controller so live preview reflects the edit.
        RebuildPreviewRuntimes();
    }
    private void RebuildPreviewRuntimes()
    {
        if (_app.State.Scene == null || _app.State.IsPlaying) return;
        foreach (var go in _app.State.Scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null || ac.ControllerGuid != CurrentController.Guid) continue;
            ac.PreviewRuntime = ac.CreateRuntime(_app.Db);
        }
    }
    private AnimatorLayerData Layer => _controller.BaseLayerAt(_activeLayer);

    // ================================================================ draw
    public void Draw(UiContext ui, RectF rect)
    {
        var t = ui.Theme; ui.PushId("anim");
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        if (_controller == null)
        {
            ui.DrawIcon("animator", rect.X + rect.W * 0.5f - 26, rect.Y + rect.H * 0.36f - 30, 52, t.TextDim.WithAlpha(0.6f));
            ui.Label("Animator Editor", rect.X, rect.Y + rect.H * 0.36f + 34, rect.W, t.TextDim, t.HeaderFontSize, true, false, 1);
            ui.Label("Unity-style controllers: layers, parameters, states, Any State, exit time and crossfade transitions.", rect.X, rect.Y + rect.H * 0.36f + 64, rect.W, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
            if (ui.Button("anim_open_first", new RectF(rect.X + rect.W * 0.5f - 100, rect.Y + rect.H * 0.36f + 96, 200, 32), "Open Animator Controller", "animator", true)) OpenFirstAvailable();
            ui.PopId(); return;
        }
        if (_dirty && !ui.Input.LeftDown && !ui.IsEditing && !_view.IsPanning && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
        _controller.EnsureValid(); if (_activeLayer >= _controller.Layers.Count) _activeLayer = 0;
        float tbh = 39f; var tb = new RectF(rect.X, rect.Y, rect.W, tbh); DrawToolbar(ui, tb);
        float leftW = MathF.Min(250f, rect.W * 0.25f), rightW = MathF.Min(268f, rect.W * 0.28f);
        var left = new RectF(rect.X, tb.Bottom, leftW, rect.H - tbh);
        var right = new RectF(rect.Right - rightW, tb.Bottom, rightW, rect.H - tbh);
        var canvas = new RectF(left.Right, tb.Bottom, MathF.Max(80, rect.W - leftW - rightW), rect.H - tbh);
        DrawLeft(ui, left);
        DrawCanvas(ui, canvas);
        DrawInspector(ui, right);
        ui.PopId();
    }

    private AnimatorRuntime PreviewRuntime()
    {
        var st = _app.State; if (st.Scene == null) return null;
        if (_previewObject == null || _previewObject.Scene != st.Scene || _previewObject.GetComponent<AnimatorComponent>() is not { } ac0 || ac0.ControllerGuid != CurrentController.Guid)
        {
            _previewObject = st.Scene.AllObjects().FirstOrDefault(g => g.GetComponent<AnimatorComponent>() is { } a && a.ControllerGuid == CurrentController.Guid);
        }
        return _previewObject?.GetComponent<AnimatorComponent>()?.ActiveRuntime;
    }

    private void DrawToolbar(UiContext ui, RectF tb)
    {
        var t = ui.Theme; ui.Renderer.DrawRect(tb.X, tb.Y, tb.W, tb.H, t.PanelAlt); ui.Renderer.DrawRect(tb.X, tb.Bottom - 1, tb.W, 1, t.Border);
        float x = tb.X + 8, cy = tb.Center.Y;
        if (ui.Button("anim_save", new RectF(x, cy - 13, 84, 27), "Save", "save", _dirty)) Save(); x += 90;
        string status = _dirty ? "Unsaved…" : "Synced"; Color4 scol = _dirty ? t.Warning : t.Success;
        var pill = new RectF(x, cy - 12, ui.TextWidth(status, 12f, true) + 28, 24); ui.Renderer.DrawRect(pill.X, pill.Y, pill.W, pill.H, scol.WithAlpha(0.14f), 12f); ui.Circle(pill.X + 11, cy, 3.5f, scol); ui.Label(status, pill.X + 19, cy - 8, pill.W - 24, scol, 12f, true); x += pill.W + 8;
        var addRect = new RectF(x, cy - 13, 96, 27); if (ui.Button("anim_addstate", addRect, "Add State", "plus")) OpenClipPicker(ui, addRect.X, addRect.Bottom + 2, new Vector2(_view.ScreenToGraph(new Vector2(280, 160)).X, _view.ScreenToGraph(new Vector2(280, 160)).Y));
        x += 102;
        if (ui.Button("anim_fit", new RectF(x, cy - 13, 52, 27), "Fit", "locate")) _needFit = true; x += 58;
        ui.Label($"{_view.Zoom * 100:F0}%", x, cy - 9, 44, t.TextDim, 12.5f, false, true); x += 48;
        var rt = PreviewRuntime();
        if (rt != null)
        {
            var dbg = rt.GetLayerDebug(_activeLayer);
            string cur = dbg.InTransition ? $"{dbg.FromStateName} → {dbg.ToStateName}" : dbg.CurrentStateName;
            ui.Renderer.DrawRect(x, cy - 12, 164, 24, t.InputBg, 12f); ui.Circle(x + 11, cy, 3.5f, Color4.FromHex("#F0B44C"));
            ui.Label("Live: " + cur, x + 19, cy - 8, 140, t.Text, 12f, true); x += 170;
            if (dbg.InTransition) ui.ProgressBar(new RectF(x, cy - 4, 70, 8), dbg.TransitionAlpha, Color4.FromHex("#F0B44C"));
        }
        ui.Label($"{_controller.Name}  ·  {_controller.Layers.Count} layer(s)  ·  {_controller.BaseLayerAt(_activeLayer).States.Count} states", tb.Right - MathF.Min(360, tb.W * 0.32f) - 8, cy - 9, MathF.Min(360, tb.W * 0.32f), t.TextDim, 12.5f, false, true, 2);
    }

    // ================================================================ left panel
    private void DrawLeft(UiContext ui, RectF rect)
    {
        var t = ui.Theme; var c = _controller; var layer = Layer;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelAlt); ui.Renderer.DrawRect(rect.Right - 1, rect.Y, 1, rect.H, t.Border);
        float x = rect.X + 10, w = rect.W - 22;
        ui.PushScroll("anim_left", new RectF(rect.X, rect.Y, rect.W - 1, rect.H), _leftH, ref _leftScroll);
        float y = rect.Y + 10 - _leftScroll; float top = y;
        // ---- layers
        ui.Label("LAYERS", x, y, w - 70, t.TextDim, t.SmallFontSize, true);
        if (ui.Button("anim_addlayer", new RectF(x + w - 76, y - 3, 76, 22), "Add Layer", null, false, true, false, true)) { c.Layers.Add(new AnimatorLayerData { Name = "Layer " + c.Layers.Count, Weight = 1f }); _activeLayer = c.Layers.Count - 1; _needFit = true; MarkDirty(); }
        y += 20; ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 6;
        for (int li = 0; li < c.Layers.Count; li++)
        {
            int idx = li; var row = new RectF(x, y, w, 28); bool sel = li == _activeLayer; bool hov = row.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
            if (sel) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Selection, 5f); else if (hov) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
            ui.DrawIcon("animator", row.X + 6, row.Center.Y - 7, 14, sel ? t.Accent : t.TextDim);
            ui.Label(c.Layers[li].Name, row.X + 26, row.Center.Y - 9, row.W - 62, t.Text, 13f, sel);
            ui.Label($"{c.Layers[li].BlendMode} {c.Layers[li].Weight:0.##}", row.X, row.Center.Y - 8, row.W - 8, t.TextDim, 11f, false, false, 2);
            if (hov && ui.Input.LeftPressed) { _activeLayer = idx; _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; _needFit = true; _makingTransition = false; }
            if (hov && ui.Input.RightPressed && li > 0) { int di = li; ui.OpenMenu(ui.Input.Mouse.X, ui.Input.Mouse.Y, new List<UiMenuItem> { new("Delete Layer", () => { c.Layers.RemoveAt(di); if (_activeLayer >= c.Layers.Count) _activeLayer = c.Layers.Count - 1; MarkDirty(); }) { Icon = "trash" } }, 180); }
            y += 30;
        }
        if (_activeLayer > 0)
        {
            var al = c.Layers[_activeLayer]; ui.Label("Weight", x, y + 5, 56, t.TextDim, 12.5f); float wv = al.Weight; float nw = ui.Slider("anim_lw", new RectF(x + 58, y, w - 58, 26), "", wv, 0f, 1f, "0.00"); if (MathF.Abs(nw - wv) > 0.002f) { al.Weight = nw; MarkDirty(); } y += 30;
            ui.Label("Blend", x, y + 5, 56, t.TextDim, 12.5f); ui.Dropdown("anim_lb", new RectF(x + 58, y, w - 58, 26), (int)al.BlendMode, new[] { "Override", "Additive" }, i => { al.BlendMode = (AnimatorLayerBlendMode)i; MarkDirty(); }); y += 32;
            ui.Label("Layer Name", x, y + 5, 84, t.TextDim, 12.5f); string ln = al.Name; string nln = ui.TextInput("anim_lname", new RectF(x + 86, y, w - 86, 27), ln, "Layer name", false, true, s => { al.Name = s; }); y += 34;
        }
        y += 8;
        // ---- parameters
        ui.Label("PARAMETERS", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20; ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 6;
        foreach (var p in c.Parameters.ToList())
        {
            var row = new RectF(x, y, w, 27); bool sel = _selectedParam == p.Name; bool hov = row.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
            if (sel) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Selection, 5f); else if (hov) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
            Color4 pc = p.Type switch { AnimatorParameterType.Float => Color4.FromHex("#6FD08C"), AnimatorParameterType.Int => Color4.FromHex("#4F9BFF"), AnimatorParameterType.Bool => Color4.FromHex("#F0B44C"), _ => Color4.FromHex("#E36FB4") };
            ui.Circle(row.X + 10, row.Center.Y, 4f, pc);
            ui.Label(p.Name, row.X + 22, row.Center.Y - 9, row.W - 92, t.Text, 13f, sel);
            ui.Label(p.Type.ToString(), row.X, row.Center.Y - 8, row.W - 30, t.TextDim, 11f, false, false, 2);
            var del = new RectF(row.Right - 24, row.Center.Y - 10, 20, 20);
            if (hov && del.Contains(ui.Input.Mouse)) { ui.Renderer.DrawRect(del.X, del.Y, del.W, del.H, t.Danger.WithAlpha(0.25f), 4f); ui.DrawIcon("close", del.X + 4, del.Y + 4, 12, t.Danger); }
            if (hov && ui.Input.LeftPressed) { if (del.Contains(ui.Input.Mouse)) { RemoveParameter(p); MarkDirty(); break; } _selectedParam = p.Name; _selectedStateId = -1; _selectedTransitionId = -1; _inspScroll = 0; }
            y += 29;
        }
        if (c.Parameters.Count == 0) { ui.Label("No parameters yet.", x, y, w, t.TextDisabled, 12.5f); y += 20; }
        var addP = new RectF(x, y + 2, w, 26);
        if (ui.Button("anim_addparam", addP, "Add Parameter", "plus")) ui.OpenMenu(addP.X, addP.Bottom + 2, new List<UiMenuItem> { new("Float", () => AddParameter(AnimatorParameterType.Float)), new("Int", () => AddParameter(AnimatorParameterType.Int)), new("Bool", () => AddParameter(AnimatorParameterType.Bool)), new("Trigger", () => AddParameter(AnimatorParameterType.Trigger)) }, 170);
        y += 40;
        // ---- live preview controls
        ui.Label("LIVE PREVIEW", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20; ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 8;
        var rt = PreviewRuntime();
        if (rt == null)
        {
            ui.Label("No scene object uses this controller. Assign it to an Animator component to drive parameters live.", x, y, w, t.TextDim, 12.5f); y += 64;
        }
        else
        {
            ui.Label(_previewObject.Name, x, y, w, t.Accent, 13f, true); y += 22;
            var d = rt.GetLayerDebug(_activeLayer);
            string cur = d.InTransition ? $"{d.FromStateName} → {d.ToStateName}  {d.TransitionAlpha * 100:F0}%" : d.CurrentStateName;
            ui.Label(cur, x, y, w, t.Text, 13f, false, true); y += 22;
            if (d.InTransition) { ui.ProgressBar(new RectF(x, y, w, 6), d.TransitionAlpha, Color4.FromHex("#F0B44C")); y += 12; }
            // driving values: runtime parameters for preview
            int maxControls = 8, shown = 0;
            foreach (var p in c.Parameters)
            {
                if (shown >= maxControls) break; shown++;
                switch (p.Type)
                {
                    case AnimatorParameterType.Float: { float v = rt.GetFloat(p.Name); float nv = ui.Slider("anim_pv_" + p.Name, new RectF(x, y, w, 26), p.Name, v, -1f, MathF.Max(6f, v + 1f), "0.00"); if (MathF.Abs(nv - v) > 0.001f) rt.SetFloat(p.Name, MathF.Round(nv * 100) / 100f); y += 30; break; }
                    case AnimatorParameterType.Int: { int v = rt.GetInt(p.Name); int nv = ui.DragInt("anim_pv_" + p.Name, new RectF(x + 100, y, w - 100, 26), v, 0.2f); ui.Label(p.Name, x, y + 5, 96, t.Text, 13f); if (nv != v) rt.SetInt(p.Name, nv); y += 30; break; }
                    case AnimatorParameterType.Bool: { bool v = rt.GetBool(p.Name); bool nv = ui.Checkbox("anim_pv_" + p.Name, x, y, p.Name, v); if (nv != v) rt.SetBool(p.Name, nv); y += 28; break; }
                    case AnimatorParameterType.Trigger: { if (ui.Button("anim_pv_" + p.Name, new RectF(x, y, w, 26), "Trigger: " + p.Name, "play", rt.GetBool(p.Name))) rt.SetTrigger(p.Name); y += 30; break; }
                }
            }
            if (rt.Controller.Layers.Count > _activeLayer)
            {
                // jump-to-state debug buttons for active layer
                ui.Label("Jump to state (debug)", x, y + 2, w, t.TextDim, 11.5f); y += 20;
                float bx = x;
                foreach (var s in c.BaseLayerAt(_activeLayer).States)
                {
                    float bw = ui.TextWidth(s.Name, 11.5f) + 16; if (bx + bw > x + w) { bx = x; y += 26; }
                    if (ui.Button("anim_jump_" + s.Id, new RectF(bx, y, bw, 22), s.Name, null, false, true, false, true)) rt.CrossFade(s.Id, 0f, 0.15f, _activeLayer);
                    bx += bw + 4;
                }
                y += 28;
            }
            y += 4;
        }
        _leftH = MathF.Max(rect.H + 20, y - top + 24);
        ui.PopScroll(ref _leftScroll);
    }

    private AnimatorParameterData FindParameter(string name) => _controller.FindParameter(name);
    private void AddParameter(AnimatorParameterType type)
    {
        string baseName = type.ToString().ToLowerInvariant(); string name = baseName; int k = 1; while (FindParameter(name) != null) name = baseName + (++k);
        var p = new AnimatorParameterData { Name = name, Type = type, FloatDefault = 0f, IntDefault = 0, BoolDefault = false };
        _controller.Parameters.Add(p); _selectedParam = name; _selectedStateId = -1; _selectedTransitionId = -1; MarkDirty();
    }
    private void RemoveParameter(AnimatorParameterData p)
    {
        _controller.Parameters.Remove(p);
        foreach (var l in _controller.Layers) foreach (var t in l.Transitions) t.Conditions.RemoveAll(c => c.Parameter == p.Name);
        if (_selectedParam == p.Name) _selectedParam = null;
    }

    // ================================================================ node geometry
    private (Vector2 pos, float w, float h) EntryPos(AnimatorLayerData l) => (new Vector2(l.EntryX, l.EntryY), EntryW, EntryH);
    private (Vector2 pos, float w, float h) AnyPos(AnimatorLayerData l) => (new Vector2(l.AnyX, l.AnyY), AnyW, AnyH);
    private (Vector2 pos, float w, float h) ExitPos(AnimatorLayerData l) => (new Vector2(l.ExitX, l.ExitY), ExitW, ExitH);
    private (Vector2 pos, float w, float h) StatePos(AnimatorStateData s) => (new Vector2(s.X, s.Y), StateW, StateH);

    // ================================================================ canvas
    private void DrawCanvas(UiContext ui, RectF canvas)
    {
        var app = _app; var t = app.State.Theme; var input = ui.Input; var c = _controller; var layer = Layer;
        ui.Renderer.DrawRect(canvas.X, canvas.Y, canvas.W, canvas.H, t.NodeCanvasBg); ui.PushClip(canvas);
        DrawGrid(ui, canvas);
        if (_needFit && canvas.W > 40)
        {
            float minX = MathF.Min(layer.EntryX, MathF.Min(layer.AnyX, layer.States.Count > 0 ? layer.States.Min(s => s.X) : 0));
            float minY = MathF.Min(MathF.Min(layer.EntryY, layer.AnyY), layer.States.Count > 0 ? layer.States.Min(s => s.Y) : 0);
            float maxX = MathF.Max(MathF.Max(layer.EntryX + EntryW, layer.AnyX + AnyW), layer.States.Count > 0 ? layer.States.Max(s => s.X + StateW) : 400);
            float maxY = MathF.Max(MathF.Max(layer.EntryY + EntryH, layer.AnyY + AnyH), layer.States.Count > 0 ? layer.States.Max(s => s.Y + StateH) : 260);
            _view.Fit(canvas, minX, minY, maxX, maxY, 64f); _needFit = false;
        }
        bool hovered = canvas.Contains(input.Mouse) && !ui.IsPointerBlockedAt(input.Mouse, ui.CurrentLayer, ui.CurrentOwner) && !ui.HasPopup;
        bool panning = _view.HandleInput(ui, canvas, hovered);
        Vector2 mouseG = _view.ScreenToGraph(input.Mouse - canvas.TopLeft);
        Vector2 mouseLocal = input.Mouse - canvas.TopLeft;
        var rt = PreviewRuntime(); var dbg = rt != null && _activeLayer < rt.Layers.Count ? rt.GetLayerDebug(_activeLayer) : null;

        // ---------------- input
        if (!panning && !_view.ContextMenuRequested && hovered && !ui.IsEditing)
        {
            if (input.KeyPressed(Key.Delete) || input.KeyPressed(Key.Backspace)) DeleteSelected();
            if (input.KeyPressed(Key.Escape) && _makingTransition) { _makingTransition = false; app.State.Hint("Transition creation cancelled"); }
            if (input.LeftPressed)
            {
                if (_makingTransition)
                {
                    var target = FindStateAt(ui, canvas, input.Mouse);
                    if (target != null) { CreateTransition(_transitionFrom, target.Id.ToString()); }
                    else if (!IsNodeHitAt(ui, canvas, input.Mouse)) { _makingTransition = false; }
                }
                else
                {
                    var port = FindPortAt(ui, canvas, input.Mouse);
                    if (port != null) { _makingTransition = true; _transitionFrom = port.Value.id; app.State.Hint("Make transition: click a target state (Esc to cancel)"); }
                    else
                    {
                        var st = FindStateAt(ui, canvas, input.Mouse);
                        int tr = FindTransitionAt(ui, canvas, input.Mouse);
                        if (st != null)
                        {
                            _selectedStateId = st.Id; _selectedTransitionId = -1; _selectedParam = null; _inspScroll = 0;
                            layer.States.Remove(st); layer.States.Add(st);
                            _dragStateId = st.Id; _dragOffset = mouseG - new Vector2(st.X, st.Y); _dragMoved = false;
                        }
                        else if (tr >= 0) { _selectedTransitionId = layer.Transitions[tr].Id; _selectedStateId = -1; _selectedParam = null; _inspScroll = 0; }
                        else { _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; }
                    }
                }
            }
            if (_dragStateId >= 0)
            {
                var ds = layer.FindState(_dragStateId);
                if (ds == null || !input.LeftDown) { if (_dragMoved && ds != null) { ds.X = MathF.Round(ds.X / 4f) * 4f; ds.Y = MathF.Round(ds.Y / 4f) * 4f; MarkDirty(); } _dragStateId = -1; }
                else { var np = mouseG - _dragOffset; ds.X = np.X; ds.Y = np.Y; _dragMoved = true; MarkDirty(); }
            }
        }
        // ---------------- draw transitions
        var defState = layer.FindState(layer.DefaultStateId);
        if (defState != null) DrawTransitionCurve(ui, canvas, EntryPos(layer).pos + new Vector2(EntryW, EntryH * 0.5f), StatePos(defState).pos + new Vector2(0, StateH * 0.5f), Color4.FromHex("#55C98A"), 2f, 0f, 0, null, true);
        int pairIndex = 0;
        var transitions = layer.Transitions.ToList();
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i]; bool isAny = string.Equals(tr.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
            AnimatorStateData? from = isAny ? null : (int.TryParse(tr.FromStateId, out int fid) ? layer.FindState(fid) : null);
            var to = int.TryParse(tr.ToStateId, out int tid) ? layer.FindState(tid) : null; if (to == null) continue;
            Vector2 a, b; Color4 col; float bend = 0;
            if (isAny) { var ap = AnyPos(layer); a = ap.pos + new Vector2(AnyW, AnyH * 0.5f); b = StatePos(to).pos + new Vector2(0, StateH * 0.5f); col = Color4.FromHex("#F0A043"); bend = 28f + (pairIndex++ % 3) * 14f; }
            else
            {
                if (from == null) continue; var fp = StatePos(from); a = fp.pos + new Vector2(StateW, StateH * 0.5f); b = StatePos(to).pos + new Vector2(0, StateH * 0.5f); col = Color4.FromHex("#C9D4E3"); bend = (pairIndex++ % 2 == 0 ? 0f : 16f);
            }
            bool selected = tr.Id == _selectedTransitionId; bool active = dbg != null && dbg.ActiveTransitionId == tr.Id && dbg.InTransition;
            if (tr.Mute) col = col.WithAlpha(0.35f);
            if (selected) col = Color4.FromHex("#FFD866");
            if (active) col = Color4.FromHex("#FFB02E");
            DrawTransitionCurve(ui, canvas, a, b, col, selected || active ? 2.9f : 2f, bend, tr.Conditions.Count, active ? dbg?.TransitionAlpha : null, false, tr.Mute);
        }
        // in-progress transition
        if (_makingTransition)
        {
            Vector2 a = GetSourcePort(layer, _transitionFrom); var toMouse = input.Mouse; Vector2 b = new(_view.Pan.X + canvas.X + mouseG.X * _view.Zoom, _view.Pan.Y + canvas.Y + mouseG.Y * _view.Zoom);
            if (int.TryParse(_transitionFrom, out int fid2) && layer.FindState(fid2) is { } fs) { var fp = StatePos(fs); a = fp.pos + new Vector2(StateW, StateH * 0.5f); }
            else if (string.Equals(_transitionFrom, "Any", StringComparison.OrdinalIgnoreCase)) { var ap = AnyPos(layer); a = ap.pos + new Vector2(AnyW, AnyH * 0.5f); }
            var sa = canvas.TopLeft + _view.GraphToScreen(a); DrawCurveSegments(ui, sa, b, Color4.FromHex("#55E08A"), 2.2f, 18f, true);
        }
        // ---------------- draw special nodes + states
        DrawSpecialNode(ui, canvas, "Entry", EntryPos(layer), Color4.FromHex("#2F8F5B"), Color4.FromHex("#7CE0A8"), "left", selected: false, active: false);
        DrawSpecialNode(ui, canvas, "Any State", AnyPos(layer), Color4.FromHex("#9C5F1F"), Color4.FromHex("#FFC46B"), "both", selected: false, active: false);
        DrawSpecialNode(ui, canvas, "Exit", ExitPos(layer), Color4.FromHex("#46505E"), Color4.FromHex("#A8B4C4"), "none", selected: false, active: false);
        foreach (var st in layer.States)
        {
            bool sel = st.Id == _selectedStateId; bool active = dbg != null && !dbg.InTransition && dbg.CurrentStateId == st.Id; bool defaultSt = st.Id == layer.DefaultStateId;
            DrawStateNode(ui, canvas, layer, st, sel, active, defaultSt, active ? (dbg?.NormalizedTime ?? 0f) : 0f, dbg);
        }
        DrawCanvasHelp(ui, canvas);
        ui.PopClip();
        // ---------------- context menu
        if (_view.ContextMenuRequested)
        {
            var items = new List<UiMenuItem>();
            var underState = FindStateAt(ui, canvas, input.Mouse); var underAny = HitRect(ui, canvas, AnyPos(layer).pos, AnyW, AnyH, input.Mouse);
            if (underState != null)
            {
                _selectedStateId = underState.Id; _selectedTransitionId = -1; _selectedParam = null;
                var sid = underState.Id; var sname = underState.Name; var stateSrc = underState; int toAnyId = nextAnyMenuChoice = 0;
                _menuTargetStateId = sid; _pendingMenuStatePos = mouseG;
                items.Add(new UiMenuItem("Make Transition", () => { _transitionFrom = sid.ToString(); _makingTransition = true; app.State.Hint("Make transition: click a target state (Esc to cancel)"); }, null, "animator"));
                items.Add(new UiMenuItem("Set as Default State", () => { layer.DefaultStateId = sid; MarkDirty(); }, null, "success"));
                items.Add(new UiMenuItem("Duplicate State", () => { var copy = stateSrc.Clone(); copy.Id = layer.NextStateId(); copy.Name = CopyName(sname); copy.X += 36; copy.Y += 36; layer.States.Add(copy); _selectedStateId = copy.Id; MarkDirty(); }, "Ctrl+D", "duplicate"));
                items.Add(UiMenuItem.Sep());
                items.Add(new UiMenuItem("Delete State", () => { DeleteStateById(layer, sid); }, "Del", "trash"));
            }
            else if (underAny)
            {
                items.Add(new UiMenuItem("Make Transition from Any State", () => { _transitionFrom = "Any"; _makingTransition = true; app.State.Hint("Make transition from Any State: click a target state"); }, null, "animator"));
            }
            else
            {
                int ti = FindTransitionAt(ui, canvas, input.Mouse);
                if (ti >= 0)
                {
                    var tr = layer.Transitions[ti]; _selectedTransitionId = tr.Id; _selectedStateId = -1; _menuTransitionIdx = ti;
                    items.Add(new UiMenuItem("Delete Transition", DeleteSelected, "Del", "trash"));
                    items.Add(new UiMenuItem("Toggle Mute", () => { layer.Transitions[ti].Mute = !layer.Transitions[ti].Mute; MarkDirty(); }) { Checked = () => layer.Transitions[ti].Mute });
                }
                else
                {
                    _menuPendingAddPos = mouseG; _pendingMenuPos = mouseLocal; _pendingMenuRequested = true;
                    items.Add(new UiMenuItem("Add State…", () => { _pendingMenuPick = true; }, null, "plus"));
                    items.Add(UiMenuItem.Sep());
                    items.Add(new UiMenuItem("Fit Graph to View", () => _needFit = true, "F"));
                }
            }
            ui.OpenMenu(input.Mouse.X, input.Mouse.Y, items, 230);
        }
        if (_pendingMenuPick)
        {
            _pendingMenuPick = false; _pendingMenuRequested = false;
            OpenClipPicker(ui, Math.Clamp(canvas.X + _pendingMenuPos.X, canvas.X + 4, canvas.Right - 330), Math.Clamp(canvas.Y + _pendingMenuPos.Y, canvas.Y + 4, canvas.Bottom - 380), _menuPendingAddPos);
        }
    }
    private int _menuTargetStateId; private Vector2 _pendingMenuStatePos, _menuPendingAddPos, _pendingMenuPos; private bool _pendingMenuPick, _pendingMenuRequested; private int _menuTransitionIdx; private int nextAnyMenuChoice;
    private string CopyName(string name) { string b = name + " Copy"; string n = b; int k = 1; while (Layer.FindStateByName(n) != null) n = b + " " + (++k); return n; }

    private Vector2 GetSourcePort(AnimatorLayerData layer, string from)
    {
        if (string.Equals(from, "Any", StringComparison.OrdinalIgnoreCase)) { var ap = AnyPos(layer); return ap.pos + new Vector2(AnyW, AnyH * 0.5f); }
        if (int.TryParse(from, out int id) && layer.FindState(id) is { } s) { var sp = StatePos(s); return sp.pos + new Vector2(StateW, StateH * 0.5f); }
        return new Vector2(0, 0);
    }

    private struct PortHitAnim { public string id; }
    private PortHitAnim? FindPortAt(UiContext ui, RectF canvas, Vector2 mouse)
    {
        float best = 11f; string bestId = null;
        var layer = Layer;
        void Test(string id, Vector2 gp) { var sp = canvas.TopLeft + _view.GraphToScreen(gp); float d = Vector2.Distance(sp, mouse); if (d < best) { best = d; bestId = id; } }
        var ap = AnyPos(layer); Test("Any", ap.pos + new Vector2(AnyW, AnyH * 0.5f));
        foreach (var s in layer.States) { var sp = StatePos(s); Test(s.Id.ToString(), sp.pos + new Vector2(StateW, StateH * 0.5f)); }
        return bestId != null ? new PortHitAnim { id = bestId } : null;
    }

    private AnimatorStateData FindStateAt(UiContext ui, RectF canvas, Vector2 mouse)
    {
        var layer = Layer; for (int i = layer.States.Count - 1; i >= 0; i--) { var s = layer.States[i]; var sp = StatePos(s); if (HitRect(ui, canvas, sp.pos, StateW, StateH, mouse)) return s; }
        return null;
    }
    private bool IsNodeHitAt(UiContext ui, RectF canvas, Vector2 mouse)
    {
        var layer = Layer; var ap = AnyPos(layer); var ep = EntryPos(layer); var xp = ExitPos(layer);
        return HitRect(ui, canvas, ap.pos, AnyW, AnyH, mouse) || HitRect(ui, canvas, ep.pos, EntryW, EntryH, mouse) || HitRect(ui, canvas, xp.pos, ExitW, ExitH, mouse);
    }
    private bool HitRect(UiContext ui, RectF canvas, Vector2 gp, float w, float h, Vector2 mouse)
    {
        Vector2 pos = canvas.TopLeft + _view.GraphToScreen(gp); return mouse.X >= pos.X && mouse.Y >= pos.Y && mouse.X <= pos.X + w * _view.Zoom && mouse.Y <= pos.Y + h * _view.Zoom;
    }

    private void CreateTransition(string from, string to)
    {
        _makingTransition = false; var layer = Layer;
        if (!int.TryParse(to, out int tid) || layer.FindState(tid) == null) return;
        if (!string.Equals(from, "Any", StringComparison.OrdinalIgnoreCase) && (!int.TryParse(from, out int fid) || fid == tid || layer.FindState(fid) == null)) { _app.State.Hint("A transition needs two different states"); return; }
        var tr = _controller.AddTransition(layer, from, to);
        _selectedTransitionId = tr.Id; _selectedStateId = -1; _selectedParam = null; _inspScroll = 0; MarkDirty();
        _app.State.Hint("Transition created — configure conditions in the Inspector");
    }

    private void DeleteStateById(AnimatorLayerData layer, int sid)
    {
        var s = layer.FindState(sid); if (s == null) return;
        layer.States.Remove(s); string id = sid.ToString();
        layer.Transitions.RemoveAll(t => t.FromStateId == id || t.ToStateId == id);
        if (layer.DefaultStateId == sid) layer.DefaultStateId = layer.States.Count > 0 ? layer.States[0].Id : -1;
        if (_selectedStateId == sid) _selectedStateId = -1; MarkDirty();
    }
    private void DeleteSelected()
    {
        var layer = Layer;
        if (_selectedTransitionId >= 0) { layer.Transitions.RemoveAll(t => t.Id == _selectedTransitionId); _selectedTransitionId = -1; MarkDirty(); }
        else if (_selectedStateId >= 0) DeleteStateById(layer, _selectedStateId);
    }

    // ---------------- drawing
    private void DrawGrid(UiContext ui, RectF canvas)
    {
        var t = ui.Theme; float spacing = 40f * _view.Zoom; if (spacing < 14f) spacing *= 2f; if (spacing < 14f) spacing *= 2f;
        float ox = canvas.X + ((_view.Pan.X % spacing) + spacing) % spacing, oy = canvas.Y + ((_view.Pan.Y % spacing) + spacing) % spacing;
        for (float x = ox; x < canvas.Right; x += spacing) for (float y = oy; y < canvas.Bottom; y += spacing) ui.Renderer.DrawRect(x, y, 1.4f, 1.4f, t.NodeGrid.WithAlpha(0.32f));
    }

    private void DrawCurveSegments(UiContext ui, Vector2 a, Vector2 b, Color4 col, float th, float bend, bool dashed = false)
    {
        float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y + bend), c2 = new(b.X - dx, b.Y + bend); Vector2 prev = a;
        for (int i = 1; i <= 20; i++)
        {
            float t = i / 20f, u = 1 - t; var p = new Vector2(u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X, u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
            if (dashed) { if (i % 2 == 0) ui.Line(prev.X, prev.Y, p.X, p.Y, col, th); }
            else ui.Line(prev.X, prev.Y, p.X, p.Y, col, th);
            prev = p;
        }
        // arrowhead
        var dir = b - prev; if (dir.LengthSquared() > 1e-4f) { dir = Vector2.Normalize(dir); var perp = new Vector2(-dir.Y, dir.X); float s = MathF.Max(8f, 9f * _view.Zoom + 3f); ui.Renderer.DrawTriangle(b, b - dir * s + perp * s * 0.5f, b - dir * s - perp * s * 0.5f, col); }
    }

    private void DrawTransitionCurve(UiContext ui, RectF canvas, Vector2 ga, Vector2 gb, Color4 col, float th, float bend, int conditions, float? activeProg, bool isEntryArrow, bool mute = false)
    {
        var a = canvas.TopLeft + _view.GraphToScreen(ga); var b = canvas.TopLeft + _view.GraphToScreen(gb);
        float bendPx = bend * _view.Zoom;
        // clip endpoints to node borders: shift start/end slightly outside nodes
        a.X += 8f; b.X -= 8f;
        DrawCurveSegments(ui, a, b, col, th, bendPx);
        if (!isEntryArrow && conditions > 0)
        {
            // small condition count badge at curve midpoint
            float midT = 0.5f; float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y + bendPx), c2 = new(b.X - dx, b.Y + bendPx);
            float u = 0.5f; var mid = new Vector2(u * u * u * a.X + 3 * u * u * midT * c1.X + 3 * u * midT * midT * c2.X + midT * midT * midT * b.X, u * u * u * a.Y + 3 * u * u * midT * c1.Y + 3 * u * midT * midT * c2.Y + midT * midT * midT * b.Y);
            var badge = new RectF(mid.X - 16, mid.Y - 9, 32, 18);
            ui.Renderer.DrawRect(badge.X, badge.Y, badge.W, badge.H, ui.Theme.PopupBg, 9f); ui.Renderer.DrawStroke(badge.X + 0.5f, badge.Y + 0.5f, badge.W - 1, badge.H - 1, col.WithAlpha(0.8f), 1f, 9f);
            ui.Label(conditions.ToString() + (mute ? "m" : ""), badge.X, badge.Y + 1, badge.W, col, 11f, true, false, 1, false);
        }
        if (activeProg.HasValue && activeProg.Value > 0.001f)
        {
            // progress dot along the curve
            float tt = MathUtil.Clamp01(activeProg.Value); float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y + bendPx), c2 = new(b.X - dx, b.Y + bendPx); float u = 1 - tt;
            var dp = new Vector2(u * u * u * a.X + 3 * u * u * tt * c1.X + 3 * u * tt * tt * c2.X + tt * tt * tt * b.X, u * u * u * a.Y + 3 * u * u * tt * c1.Y + 3 * u * tt * tt * c2.Y + tt * tt * tt * b.Y);
            ui.Circle(dp.X, dp.Y, 7f, Color4.FromHex("#FFD866")); ui.Circle(dp.X, dp.Y, 3.5f, ui.Theme.PopupBg);
        }
    }

    private int FindTransitionAt(UiContext ui, RectF canvas, Vector2 mouse)
    {
        var layer = Layer; float bestD = 8f; int best = -1;
        for (int i = 0; i < layer.Transitions.Count; i++)
        {
            var tr = layer.Transitions[i]; bool isAny = string.Equals(tr.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
            var to = int.TryParse(tr.ToStateId, out int tid) ? layer.FindState(tid) : null; if (to == null) continue;
            Vector2 ga, gb; float bend;
            if (isAny) { var ap = AnyPos(layer); ga = ap.pos + new Vector2(AnyW, AnyH * 0.5f); gb = StatePos(to).pos + new Vector2(0, StateH * 0.5f); bend = 36f; }
            else
            {
                if (!int.TryParse(tr.FromStateId, out int fid) || layer.FindState(fid) is not { } from) continue;
                var fp = StatePos(from); ga = fp.pos + new Vector2(StateW, StateH * 0.5f); gb = StatePos(to).pos + new Vector2(0, StateH * 0.5f); bend = 0f;
            }
            var a = canvas.TopLeft + _view.GraphToScreen(ga); var b = canvas.TopLeft + _view.GraphToScreen(gb); a.X += 8; b.X -= 8; float bendPx = bend * _view.Zoom;
            float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y + bendPx), c2 = new(b.X - dx, b.Y + bendPx); Vector2 prev = a;
            for (int k = 1; k <= 16; k++)
            {
                float tt = k / 16f, u = 1 - tt; var p = new Vector2(u * u * u * a.X + 3 * u * u * tt * c1.X + 3 * u * tt * tt * c2.X + tt * tt * tt * b.X, u * u * u * a.Y + 3 * u * u * tt * c1.Y + 3 * u * tt * tt * c2.Y + tt * tt * tt * b.Y);
                float d = DistSeg(mouse, prev, p); if (d < bestD) { bestD = d; best = i; } prev = p;
            }
        }
        return best;
    }
    private static float DistSeg(Vector2 p, Vector2 a, Vector2 b) { var ab = b - a; float l2 = ab.LengthSquared(); if (l2 < 1e-6f) return (p - a).Length(); float t = MathUtil.Clamp01(Vector2.Dot(p - a, ab) / l2); return (p - (a + ab * t)).Length(); }

    private void DrawSpecialNode(UiContext ui, RectF canvas, string title, (Vector2 pos, float w, float h) n, Color4 bg, Color4 accent, string ports, bool selected, bool active)
    {
        Vector2 pos = canvas.TopLeft + _view.GraphToScreen(n.pos); float w = n.w * _view.Zoom, h = n.h * _view.Zoom; var r = new RectF(pos.X, pos.Y, w, h); float rad = 7f * MathF.Max(0.7f, _view.Zoom);
        ui.Renderer.DrawShadow(r.X, r.Y + 2, r.W, r.H, rad, 8f, 0.6f);
        ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, bg, rad); ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, accent.WithAlpha(0.85f), 1.6f, rad);
        float fs = Math.Clamp(ui.Theme.BaseFontSize * _view.Zoom + 0.5f, 9f, 15f); var font = ui.Fonts.Get(fs, true);
        ui.Label(title, r.X + 6, r.Y + (r.H - font.LineHeight) * 0.5f, r.W - 12, Color4.White, fs, true, false, 1);
        float pr = Math.Clamp(5f * _view.Zoom, 4f, 7f); var pc = accent;
        if (ports is "left" or "both") { var pp = pos + new Vector2(0, h * 0.5f); ui.Circle(pp.X, pp.Y, pr + 1.5f, Color4.FromHex("#141A22")); ui.Circle(pp.X, pp.Y, pr, pc); }
        if (ports is "right" or "both") { var pp = pos + new Vector2(w, h * 0.5f); ui.Circle(pp.X, pp.Y, pr + 1.5f, Color4.FromHex("#141A22")); ui.Circle(pp.X, pp.Y, pr, pc); }
    }

    private void DrawStateNode(UiContext ui, RectF canvas, AnimatorLayerData layer, AnimatorStateData st, bool selected, bool active, bool isDefault, float normTime, AnimatorLayerDebug dbg)
    {
        var t = ui.Theme; var n = StatePos(st); Vector2 pos = canvas.TopLeft + _view.GraphToScreen(n.pos); float w = StateW * _view.Zoom, h = StateH * _view.Zoom; var r = new RectF(pos.X, pos.Y, w, h); float rad = 8f * MathF.Max(0.7f, _view.Zoom);
        Color4 border = selected ? Color4.FromHex("#FFD866") : active ? Color4.FromHex("#FFB02E") : isDefault ? Color4.FromHex("#4FD18C") : Color4.FromHex("#3C4859");
        if (active) ui.Renderer.DrawShadow(r.X - 3, r.Y - 3, r.W + 6, r.H + 6, rad + 3, 16f, 0.8f);
        ui.Renderer.DrawShadow(r.X, r.Y + 3, r.W, r.H, rad, 9f, 0.65f);
        ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, Color4.FromHex(active ? "#2A3748" : "#242C37"), rad);
        // header strip
        Color4 headerCol = isDefault ? Color4.FromHex("#2E6B4F") : Color4.FromHex("#303B4A");
        ui.Renderer.DrawRect(r.X, r.Y, r.W, 19f * _view.Zoom, headerCol, rad); ui.Renderer.DrawRect(r.X, r.Y + 19f * _view.Zoom - rad, r.W, rad, headerCol);
        float fs = Math.Clamp(t.SmallFontSize * _view.Zoom + 1.5f, 8.5f, 14f); var font = ui.Fonts.Get(fs, true);
        ui.Label(st.Name, r.X + 8, r.Y + (19f * _view.Zoom - font.LineHeight) * 0.5f + 1, r.W - 16, Color4.White, fs, true);
        // thumbnail
        float thumbS = MathF.Min(34f * _view.Zoom, r.H - 24f * _view.Zoom);
        var tr = new RectF(r.X + 7, r.Y + 24f * _view.Zoom, thumbS, thumbS); int thumbId = 0;
        var clipInfo = _app.Db.GetInfo(AssetRef.Parse(st.Clip ?? ""));
        if (clipInfo != null) thumbId = _app.Textures.Get(clipInfo.ThumbnailPath);
        ui.Renderer.DrawRect(tr.X, tr.Y, tr.W, tr.H, Color4.FromHex("#171D25"), 4f);
        if (thumbId != 0) ui.Texture(thumbId, tr, false, null, 4f); else ui.DrawIcon("animator", tr.X + tr.W * 0.22f, tr.Y + tr.H * 0.22f, tr.W * 0.56f, Color4.FromHex("#7C8BA0"));
        // clip name + info
        float tx = tr.Right + 7; float pfs = Math.Clamp(t.SmallFontSize * _view.Zoom, 7.5f, 12f);
        string clipName = string.IsNullOrEmpty(st.Clip) ? "(no clip)" : (st.Clip.Contains(':') ? st.Clip[(st.Clip.LastIndexOf(':') + 1)..] : st.Clip);
        ui.Label(clipName, tx, tr.Y + 1, r.Right - tx - 6, Color4.FromHex("#DCE5F0"), pfs + 0.5f, false, false);
        ui.Label($"Speed {st.Speed:0.##}" + (isDefault ? "  ·  Default" : ""), tx, tr.Y + pfs + 4, r.Right - tx - 6, Color4.FromHex("#8FA0B4"), pfs);
        // active progress bar
        if (active)
        {
            float frac = normTime - MathF.Floor(normTime);
            if (dbg != null && dbg.InTransition) frac = dbg.TransitionAlpha;
            var pr = new RectF(r.X + 5, r.Bottom - 5f * MathF.Max(0.7f, _view.Zoom), r.W - 10, 3.2f * MathF.Max(0.7f, _view.Zoom));
            ui.Renderer.DrawRect(pr.X, pr.Y, pr.W, pr.H, Color4.FromHex("#10151C"), 2f); ui.Renderer.DrawRect(pr.X, pr.Y, MathF.Max(pr.H, pr.W * MathUtil.Clamp01(frac)), pr.H, Color4.FromHex("#FFB02E"), 2f);
        }
        ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, border, selected || active || isDefault ? 2f : 1f, rad);
        // ports
        float pr2 = Math.Clamp(5f * _view.Zoom, 4f, 7f); var pin = pos + new Vector2(0, h * 0.5f); var pout = pos + new Vector2(w, h * 0.5f);
        foreach (var pp in new[] { pin, pout }) { ui.Circle(pp.X, pp.Y, pr2 + 1.5f, Color4.FromHex("#141A22")); ui.Circle(pp.X, pp.Y, pr2, Color4.FromHex("#C9D4E3")); }
    }

    private void DrawCanvasHelp(UiContext ui, RectF canvas)
    {
        var t = ui.Theme; string hint = "RMB state: Make Transition  ·  Space+LMB / Alt+LMB / RMB-drag: pan  ·  Wheel: zoom  ·  Del: delete  ·  Esc: cancel";
        float tw = ui.TextWidth(hint, 11f) + 20; var r = new RectF(canvas.X + 10, canvas.Bottom - 26, MathF.Min(tw, canvas.W - 20), 20);
        ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.PopupBg.WithAlpha(0.72f), 5f); ui.Label(hint, r.X + 10, r.Y + 2, r.W - 20, t.TextDim, 11f);
    }

    // ================================================================ clip picker popup
    private void OpenClipPicker(UiContext ui, float x, float y, Vector2 graphPos)
    {
        var db = _app.Db; string filter = ""; float scroll = 0f; float rowH = 40f;
        var clips = db.AllAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        ui.OpenPopupAt(ui.Id("anim_clip_picker"), x, y, 330, 380, pr =>
        {
            var t = ui.Theme; ui.SearchField("anim_clip_search", new RectF(pr.X + 8, pr.Y + 7, pr.W - 16, 28), ref filter, "Search animation clips…");
            var list = new RectF(pr.X + 4, pr.Y + 40, pr.W - 8, pr.H - 44);
            var filtered = clips.Where(a => filter.Length == 0 || a.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            float contentH = (filtered.Count + 1) * rowH + 6;
            if (pr.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0) scroll = Math.Clamp(scroll - ui.Input.Scroll.Y * 46, 0, MathF.Max(0, contentH - list.H));
            ui.Renderer.PushClip(list); float ry = list.Y + 2 - scroll;
            var emptyRow = new RectF(list.X + 2, ry, list.W - 8, rowH - 2); bool eh = emptyRow.Contains(ui.Input.Mouse) && pr.Contains(ui.Input.Mouse);
            if (eh) ui.Renderer.DrawRect(emptyRow.X, emptyRow.Y, emptyRow.W, emptyRow.H, t.Hover, 5f);
            ui.DrawIcon("plus", emptyRow.X + 8, emptyRow.Y + 10, 16, t.TextDim); ui.Label("Empty State (no clip)", emptyRow.X + 34, emptyRow.Y + 10, emptyRow.W - 40, t.Text, 0);
            if (eh && ui.Input.LeftPressed) { AddState("", graphPos); ui.ClosePopup(); return; }
            ry += rowH;
            foreach (var clip in filtered)
            {
                var row = new RectF(list.X + 2, ry, list.W - 8, rowH - 2);
                if (row.Bottom >= list.Y && row.Y <= list.Bottom)
                {
                    bool rh = row.Contains(ui.Input.Mouse) && pr.Contains(ui.Input.Mouse);
                    if (rh) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
                    int tt = _app.Textures.Get(clip.ThumbnailPath); var tr = new RectF(row.X + 5, row.Y + 4, 32, 32);
                    if (tt != 0) ui.Texture(tt, tr, false, null, 4f); else ui.DrawIcon("animator", tr.X + 7, tr.Y + 7, 18, t.TextDim);
                    ui.Label(clip.DisplayName, row.X + 44, row.Y + 2, row.W - 100, t.Text, 0);
                    ui.Label(clip.RelativeFolder + "  ·  " + clip.SubKey, row.X + 44, row.Y + 20, row.W - 50, t.TextDim, 11.5f);
                    if (rh && ui.Input.LeftPressed) { AddState(clip.Key, graphPos); ui.ClosePopup(); }
                }
                ry += rowH;
            }
            if (filtered.Count == 0) ui.Label("No animation clips in project. Import a model with animations (e.g. Fox.glb).", new RectF(list.X + 10, ry + 8, list.W - 20, 0).X, ry + 8, list.W - 20, t.TextDim, 12.5f);
            ui.Renderer.PopClip();
            if (contentH > list.H + 1) { float th = MathF.Max(28, list.H * list.H / contentH); float ty = list.Y + (list.H - th) * (scroll / MathF.Max(1, contentH - list.H)); ui.Renderer.DrawRect(pr.Right - 6, ty, 3.5f, th, t.ScrollThumb, 1.75f); }
        }, true, y);
    }

    private void AddState(string clipKey, Vector2 graphPos)
    {
        var layer = Layer; var st = _controller.AddState("New State", clipKey, 0, 0, layer);
        float snapX = MathF.Round(graphPos.X / 8f) * 8f, snapY = MathF.Round(graphPos.Y / 8f) * 8f;
        // avoid exact overlap
        int tries = 0; while (layer.States.Any(s => s.Id != st.Id && MathF.Abs(s.X - snapX) < 8 && MathF.Abs(s.Y - snapY) < 8) && tries < 12) { snapX += 28; snapY += 28; tries++; }
        st.X = snapX; st.Y = snapY;
        int k = 1; string baseName = string.IsNullOrEmpty(clipKey) ? "New State" : (clipKey.Contains(':') ? clipKey[(clipKey.LastIndexOf(':') + 1)..] : "New State"); string nm = baseName;
        while (layer.FindStateByName(nm) != null && layer.States.Count(s => s.Name == nm) > 1) nm = baseName + " " + (++k);
        st.Name = nm; _selectedStateId = st.Id; _selectedTransitionId = -1; _selectedParam = null; _inspScroll = 0; MarkDirty();
    }

    // ================================================================ inspector
    private void DrawInspector(UiContext ui, RectF rect)
    {
        var t = ui.Theme; var c = _controller; var layer = Layer;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelAlt); ui.Renderer.DrawRect(rect.X, rect.Y, 1, rect.H, t.Border);
        float x = rect.X + 12, w = rect.W - 26;
        ui.PushScroll("anim_insp", new RectF(rect.X + 1, rect.Y, rect.W - 1, rect.H), _inspH, ref _inspScroll);
        float y = rect.Y + 12 - _inspScroll; float top = y;
        var state = _selectedStateId >= 0 ? layer.FindState(_selectedStateId) : null;
        var transition = _selectedTransitionId >= 0 ? layer.Transitions.FirstOrDefault(tr => tr.Id == _selectedTransitionId) : null;
        var param = _selectedParam != null ? c.FindParameter(_selectedParam) : null;
        if (state != null) DrawStateInspector(ui, x, ref y, w, layer, state);
        else if (transition != null) DrawTransitionInspector(ui, x, ref y, w, layer, transition);
        else if (param != null) DrawParamInspector(ui, x, ref y, w, param);
        else
        {
            ui.Label("INSPECTOR", x, y, w, t.TextDim, 11.5f, true); y += 22;
            ui.Label("Select a state, transition or parameter to edit it. Right-click a state and choose Make Transition, then click the target state.", x, y, w, t.TextDim, 13f); y += 66;
            ui.Label("LAYER SUMMARY", x, y, w, t.TextDim, 11.5f, true); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Layer", layer.Name); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "States", layer.States.Count.ToString()); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Transitions", layer.Transitions.Count.ToString()); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Default", layer.FindState(layer.DefaultStateId)?.Name ?? "<none>"); y += 30;
            ui.Label("SHORTCUTS", x, y, w, t.TextDim, 11.5f, true); y += 22;
            void K(string k, string d) { ui.Label(k, x, y, 112, t.Text, 12.5f, true, true); ui.Label(d, x + 116, y, w - 116, t.TextDim, 12.5f); y += 26; }
            K("RMB state", "Make Transition / Set Default"); y += 4; K("Drag port", "Link to a target state"); y += 4; K("Space+LMB", "Pan (Alt+LMB / RMB drag too)"); y += 4; K("Wheel", "Zoom around cursor"); y += 4; K("Delete", "Delete selected state / transition"); y += 4; K("Esc", "Cancel transition creation"); y += 4;
        }
        _inspH = MathF.Max(rect.H + 20, y - top + 30);
        ui.PopScroll(ref _inspScroll);
    }

    private void DrawStateInspector(UiContext ui, float x, ref float y, float w, AnimatorLayerData layer, AnimatorStateData st)
    {
        var t = ui.Theme;
        ui.Label("STATE", x, y, w, t.TextDim, 11.5f, true); y += 22;
        ui.Label("Name", x, y + 5, 64, t.TextDim, 13f); string nm = st.Name; string nnm = ui.TextInput("as_name", new RectF(x + 66, y, w - 66, 27), nm, "State name", false, true, s => { st.Name = s; MarkDirty(); }); y += 32;
        ui.Label("Clip", x, y + 5, 64, t.TextDim, 13f); var clipRef = AssetRef.Parse(st.Clip ?? ""); InspectorWidgets.AssetField(_app, ui, "as_clip", new RectF(x + 66, y, w - 66, 30), clipRef, AssetType.AnimationClip, r => { st.Clip = r.IsEmpty ? "" : r.Key; MarkDirty(); }, true, "(No Clip)"); y += 38;
        float sp = st.Speed; float nsp = ui.Slider("as_speed", new RectF(x, y, w, 26), "Speed", sp, -2f, 4f, "0.00"); if (MathF.Abs(nsp - sp) > 0.002f) { st.Speed = MathF.Round(nsp * 100) / 100f; MarkDirty(); } y += 30;
        float co = st.CycleOffset; float nco = ui.Slider("as_offset", new RectF(x, y, w, 26), "Cycle Offset", co, 0f, 1f, "0.00"); if (MathF.Abs(nco - co) > 0.002f) { st.CycleOffset = MathF.Round(nco * 100) / 100f; MarkDirty(); } y += 30;
        bool wd = st.WriteDefaultValues; bool nwd = ui.Checkbox("as_write", x, y, "Write Default Values", wd); if (nwd != wd) { st.WriteDefaultValues = nwd; MarkDirty(); } y += 28;
        var rt = PreviewRuntime();
        if (rt != null && rt.Controller.Layers.Count > _activeLayer)
        {
            var lr = rt.GetLayer(_activeLayer); var dbg = lr.GetDebug(); bool active = !dbg.InTransition && dbg.CurrentStateId == st.Id;
            InspectorWidgets.KeyValue(ui, x, y, w, "Live", active ? "Playing" : (dbg.InTransition && dbg.ToStateId == st.Id ? "Transitioning in" : "—")); y += 22;
        }
        var clip = _app.Db.LoadClip(clipRef);
        if (clip != null) { InspectorWidgets.KeyValue(ui, x, y, w, "Clip", $"{clip.Duration:F2}s  ·  loop {(clip.Loop ? "on" : "off")}  ·  {clip.Tracks.Count} property tracks"); y += 22; }
        y += 6;
        bool isDef = layer.DefaultStateId == st.Id;
        if (isDef) { var pr = new RectF(x, y, w, 26); ui.Renderer.DrawRect(pr.X, pr.Y, pr.W, pr.H, t.Success.WithAlpha(0.14f), 5f); ui.Label("Default State (Entry)", pr.X + 8, pr.Y + 4, pr.W - 16, t.Success, 12.5f, true); y += 32; }
        else { if (ui.Button("as_default", new RectF(x, y, w, 28), "Set as Default State", "success")) { layer.DefaultStateId = st.Id; MarkDirty(); } y += 34; }
        if (ui.Button("as_transition", new RectF(x, y, w, 28), "Make Transition from This State", "animator")) { _transitionFrom = st.Id.ToString(); _makingTransition = true; ui.Tooltip("Click a target state on the canvas"); } y += 34;
        if (ui.Button("as_delete", new RectF(x, y, w, 28), "Delete State", "trash")) { DeleteStateById(layer, st.Id); return; } y += 34;
    }

    private void DrawTransitionInspector(UiContext ui, float x, ref float y, float w, AnimatorLayerData layer, AnimatorTransitionData tr)
    {
        var t = ui.Theme; var c = _controller;
        bool isAny = string.Equals(tr.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
        string fromName = isAny ? "Any State" : (int.TryParse(tr.FromStateId, out int fid) && layer.FindState(fid) is { } fs ? fs.Name : "<missing>");
        string toName = int.TryParse(tr.ToStateId, out int tid) && layer.FindState(tid) is { } ts ? ts.Name : "<missing>";
        ui.Label("TRANSITION", x, y, w, t.TextDim, 11.5f, true); y += 22;
        ui.Label($"{fromName}  →  {toName}", x, y, w, t.Text, t.BaseFontSize, true); y += 26;
        if (!isAny)
        {
            bool het = tr.HasExitTime; bool nhet = ui.Checkbox("tr_exit", x, y, "Has Exit Time", het); if (nhet != het) { tr.HasExitTime = nhet; MarkDirty(); } y += 28;
            if (tr.HasExitTime) { float et = tr.ExitTime; float net = ui.Slider("tr_exittime", new RectF(x, y, w, 26), "Exit Time", et, 0f, 3f, "0.00"); if (MathF.Abs(net - et) > 0.002f) { tr.ExitTime = MathF.Round(net * 100) / 100f; MarkDirty(); } y += 30; ui.Label("Normalized; > 1 waits extra loops.", x, y, w, t.TextDisabled, 11.5f); y += 20; }
        }
        bool hfd = tr.HasFixedDuration; bool nhfd = ui.Checkbox("tr_fixed", x, y, "Fixed Duration (seconds)", hfd); if (nhfd != hfd) { tr.HasFixedDuration = nhfd; MarkDirty(); } y += 28;
        float td = tr.TransitionDuration; float ntd = ui.Slider("tr_dur", new RectF(x, y, w, 26), hfd ? "Duration (s)" : "Duration (norm)", td, 0f, hfd ? 2f : 1.5f, "0.00"); if (MathF.Abs(ntd - td) > 0.002f) { tr.TransitionDuration = MathF.Round(ntd * 100) / 100f; MarkDirty(); } y += 30;
        float to = tr.TransitionOffset; float nto = ui.Slider("tr_off", new RectF(x, y, w, 26), "Offset", to, 0f, 1f, "0.00"); if (MathF.Abs(nto - to) > 0.002f) { tr.TransitionOffset = MathF.Round(nto * 100) / 100f; MarkDirty(); } y += 32;
        ui.Label("CONDITIONS", x, y, w, t.TextDim, 11.5f, true); y += 20;
        if (tr.Conditions.Count == 0) { ui.Label(tr.HasExitTime ? "No conditions: transitions when exit time is reached." : "No conditions and no exit time: transition will never trigger. Add a condition or enable exit time.", x, y, w, tr.HasExitTime ? t.TextDisabled : t.Warning, 12f); y += 40; }
        for (int ci = 0; ci < tr.Conditions.Count; ci++)
        {
            var cond = tr.Conditions[ci]; var box = new RectF(x, y, w, 76); InspectorWidgets.CardBackground(ui, box, t.InputBg.WithAlpha(0.55f));
            float modeW = 96f;
            string[] modes = { "If", "If Not", "Greater", "Less", "Equals", "Not Equal" };
            ui.Dropdown("tr_cmode_" + ci, new RectF(x + 5, y + 5, modeW, 25), (int)cond.Mode, modes, i => { cond.Mode = (AnimatorConditionMode)i; MarkDirty(); });
            var pNames = c.Parameters.Select(p => p.Name).ToList(); if (pNames.Count == 0) pNames.Add("<no params>");
            int curP = Math.Max(0, c.Parameters.FindIndex(p => p.Name == cond.Parameter));
            ui.Dropdown("tr_cparam_" + ci, new RectF(x + modeW + 9, y + 5, w - modeW - 44, 25), curP, pNames, i => { if (i >= 0 && i < c.Parameters.Count) { cond.Parameter = c.Parameters[i].Name; MarkDirty(); } });
            var del = new RectF(x + w - 28, y + 6, 23, 23); if (ui.IconButton("tr_cdel_" + ci, del, "close", false, true, t.TextDim, 11, "Remove condition")) { tr.Conditions.RemoveAt(ci); MarkDirty(); break; }
            var pFound = c.Parameters.FirstOrDefault(p => p.Name == cond.Parameter);
            bool needsThreshold = cond.Mode is AnimatorConditionMode.Greater or AnimatorConditionMode.Less or AnimatorConditionMode.Equals or AnimatorConditionMode.NotEqual;
            if (pFound != null) ui.Label($"{pFound.Name}: {pFound.Type}", x + 8, y + 38, w - 16, t.TextDim, 12f);
            if (needsThreshold && pFound != null && pFound.Type is AnimatorParameterType.Float or AnimatorParameterType.Int)
            {
                ui.Label("Threshold", x + 8, y + 53, 64, t.TextDim, 12f); float th = cond.Threshold; float nth = pFound.Type == AnimatorParameterType.Int ? ui.DragInt("tr_cth_" + ci, new RectF(x + 74, y + 49, 80, 23), (int)th, 0.2f) : ui.DragFloat("tr_cth_" + ci, new RectF(x + 74, y + 49, 80, 23), th, 0.02f); if (MathF.Abs(nth - th) > 1e-5f) { cond.Threshold = nth; MarkDirty(); }
            }
            y += 80;
        }
        if (c.Parameters.Count == 0) { ui.Label("Create parameters in the left panel first.", x, y, w, t.TextDisabled, 12f); y += 24; }
        else if (ui.Button("tr_addcond", new RectF(x, y, w, 26), "Add Condition", "plus")) { var p0 = c.Parameters[0]; tr.Conditions.Add(new AnimatorConditionData { Parameter = p0.Name, Mode = p0.Type == AnimatorParameterType.Float || p0.Type == AnimatorParameterType.Int ? AnimatorConditionMode.Greater : AnimatorConditionMode.If }); MarkDirty(); y += 30; }
        y += 4; ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 10;
        bool mute = tr.Mute; bool nmute = ui.Checkbox("tr_mute", x, y, "Mute", mute); if (nmute != mute) { tr.Mute = nmute; MarkDirty(); } bool solo = tr.Solo; bool nsolo = ui.Checkbox("tr_solo", x + 90, y, "Solo", solo); if (nsolo != solo) { tr.Solo = nsolo; MarkDirty(); } y += 28;
        int prio = tr.Priority; int nprio = ui.DragInt("tr_prio", new RectF(x + 90, y, 70, 26), prio, 0.2f, -100, 100); ui.Label("Priority", x, y + 5, 84, t.TextDim, 13f); if (nprio != prio) { tr.Priority = nprio; MarkDirty(); } y += 34;
        if (ui.Button("tr_delete", new RectF(x, y, w, 28), "Delete Transition", "trash")) { layer.Transitions.Remove(tr); _selectedTransitionId = -1; MarkDirty(); } y += 34;
    }

    private void DrawParamInspector(UiContext ui, float x, ref float y, float w, AnimatorParameterData p)
    {
        var t = ui.Theme;
        ui.Label("PARAMETER", x, y, w, t.TextDim, 11.5f, true); y += 22;
        ui.Label("Name", x, y + 5, 64, t.TextDim, 13f); string old = p.Name; string nn = ui.TextInput("ap_name", new RectF(x + 66, y, w - 66, 27), p.Name, "name", true, true, s => { }, s => { });
        if (nn != old && !string.IsNullOrWhiteSpace(nn))
        {
            string sanitized = PathUtil.SanitizeIdentifier(nn); bool exists = _controller.Parameters.Any(q => q != p && string.Equals(q.Name, sanitized, StringComparison.OrdinalIgnoreCase));
            if (!exists) { foreach (var l in _controller.Layers) foreach (var tr in l.Transitions) foreach (var cond in tr.Conditions) if (cond.Parameter == old) cond.Parameter = sanitized; p.Name = sanitized; _selectedParam = sanitized; MarkDirty(); }
        }
        y += 32;
        ui.Label("Type", x, y + 5, 64, t.TextDim, 13f); ui.Label(p.Type.ToString(), x + 66, y + 5, w - 66, t.Accent, 13f, true, true); y += 30;
        switch (p.Type)
        {
            case AnimatorParameterType.Float: ui.Label("Default", x, y + 5, 64, t.TextDim, 13f); float f = p.FloatDefault; float nf = ui.DragFloat("ap_f", new RectF(x + 66, y, w - 66, 27), f, 0.01f); if (MathF.Abs(nf - f) > 1e-6f) { p.FloatDefault = nf; MarkDirty(); } y += 34; break;
            case AnimatorParameterType.Int: ui.Label("Default", x, y + 5, 64, t.TextDim, 13f); int iv = p.IntDefault; int niv = ui.DragInt("ap_i", new RectF(x + 66, y, w - 66, 27), iv, 0.2f); if (niv != iv) { p.IntDefault = niv; MarkDirty(); } y += 34; break;
            case AnimatorParameterType.Bool: bool bv = p.BoolDefault; bool nbv = ui.Checkbox("ap_b", x, y, "Default: " + (bv ? "true" : "false"), bv); if (nbv != bv) { p.BoolDefault = nbv; MarkDirty(); } y += 30; break;
            case AnimatorParameterType.Trigger: ui.Label("Triggers reset automatically when consumed by a transition.", x, y, w, t.TextDim, 12.5f); y += 40; break;
        }
        y += 6; if (ui.Button("ap_del", new RectF(x, y, w, 28), "Delete Parameter", "trash")) { RemoveParameter(p); MarkDirty(); } y += 34;
    }
}

internal static class AnimatorDataExtensions
{
    public static AnimatorLayerData BaseLayerAt(this AnimatorControllerData c, int index) => c.Layers[Math.Clamp(index, 0, Math.Max(0, c.Layers.Count - 1))];
}
