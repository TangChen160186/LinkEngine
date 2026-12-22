using Color4 = LinkEngine.UI.Core.UiColor;
using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Paper Unity-style Animator Controller editor: layer/parameter sidebar with live-preview controls, node-graph canvas
/// (entry / any state / exit / states / transition curves, pan &amp; zoom, drag, make-transition, context menus) and a
/// context inspector. Controls are regular Paper elements; the node canvas paints and polls raw input via a Draw callback.
/// </summary>
public sealed class PaperAnimatorPanel
{
    private readonly EditorApplication _app;
    public AssetRef CurrentController { get; private set; }
    private AnimatorControllerData _controller;
    private int _activeLayer;
    private readonly PaperGraphView _view = new();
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

    private RectF _rect;
    private float _inspWorldX, _inspWorldY;
    private float _tbH = 39f;

    // overlays / menus
    private readonly EditorMenu _ctxMenu = new() { PopupId = "anim.ctx.popup", BackdropId = "anim.ctx.backdrop" };
    private readonly EditorMenu _layerMenu = new() { PopupId = "anim.layer.popup", BackdropId = "anim.layer.backdrop" };
    private readonly EditorMenu _paramMenu = new() { PopupId = "anim.addparam.popup", BackdropId = "anim.addparam.backdrop" };
    private readonly PaperAssetPickerPopup _assetPicker = new();

    // clip picker popup state
    private bool _clipPickerOpen; private float _clipPickerX, _clipPickerY; private Vector2 _clipPickerGraphPos;
    private string _clipSearch = ""; private float _clipScroll;

    // canvas context-menu pending add-state position
    private bool _pendingMenuPick; private Vector2 _pendingMenuPos, _menuPendingAddPos;

    public PaperAnimatorPanel(EditorApplication app) { _app = app; }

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
        var ws = _app.State.PaperWorkspace;
        ws.OpenPanel("animator", "center"); ws.ActivatePanel("animator");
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

    private AnimatorRuntime PreviewRuntime()
    {
        var st = _app.State; if (st.Scene == null) return null;
        if (_previewObject == null || _previewObject.Scene != st.Scene || _previewObject.GetComponent<AnimatorComponent>() is not { } ac0 || ac0.ControllerGuid != CurrentController.Guid)
        {
            _previewObject = st.Scene.AllObjects().FirstOrDefault(g => g.GetComponent<AnimatorComponent>() is { } a && a.ControllerGuid == CurrentController.Guid);
        }
        return _previewObject?.GetComponent<AnimatorComponent>()?.ActiveRuntime;
    }

    // ================================================================ build
    public void Build(PaperUi ui)
    {
        var t = ui.Theme;
        var root = ui.Box("anim.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) { }
            else if (_controller == null)
            {
                float cy = H * 0.36f;
                ui.IconAt("anim.empty.icon", "animator", W * 0.5f - 26f, cy - 30f, 52f, t.TextDim.WithAlpha(0.6f));
                ui.TextAt("anim.empty.title", "Animator Editor", 0f, cy + 34f, W, t.TextDim, t.HeaderFontSize, true, false, 1);
                ui.TextAt("anim.empty.sub", "Unity-style controllers: layers, parameters, states, Any State, exit time and crossfade transitions.", 0f, cy + 64f, W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
                Eui.ButtonAt(ui, "anim_open_first", new RectF(W * 0.5f - 100f, cy + 96f, 200f, 32f), "Open Animator Controller", OpenFirstAvailable, ButtonVariant.Primary, "animator");
            }
            else
            {
                if (_dirty && !ui.LeftDown && !ui.IsEditing && !_view.IsPanning && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
                _controller.EnsureValid(); if (_activeLayer >= _controller.Layers.Count) _activeLayer = 0;
                float tbh = _tbH;
                float leftW = MathF.Min(250f, W * 0.25f), rightW = MathF.Min(268f, W * 0.28f);
                var tb = new RectF(0, 0, W, tbh);
                var left = new RectF(0, tbh, leftW, MathF.Max(1f, H - tbh));
                var right = new RectF(W - rightW, tbh, rightW, MathF.Max(1f, H - tbh));
                var canvas = new RectF(leftW, tbh, MathF.Max(80f, W - leftW - rightW), MathF.Max(1f, H - tbh));
                BuildToolbar(ui, tb, W);
                BuildLeft(ui, left, H - tbh);
                BuildCanvasElement(ui, canvas);
                BuildInspector(ui, right, tbh);
            }
        }
        BuildClipPicker(ui);
        _ctxMenu.Build(ui);
        _layerMenu.Build(ui);
        _paramMenu.Build(ui);
        _assetPicker.Build(ui);
    }

    private static float Paragraph(PaperUi ui, string id, string text, float x, float y, float w, UiColor color, float fontSize = 0f)
    {
        float fs = fontSize <= 0f ? ui.Theme.SmallFontSize + 1f : fontSize;
        ui.Box(id).Position(x, y).Width(MathF.Max(10f, w)).Text(text).FontSize(fs).TextColor(color).TextWrap(true).IsNotInteractable();
        float tw = ui.TextWidth(text, fs);
        int lines = Math.Max(1, (int)MathF.Ceiling(tw / MathF.Max(10f, w)));
        return lines * ui.FontLineHeight(fs) + 3f;
    }

    // ================================================================ toolbar
    private void BuildToolbar(PaperUi ui, RectF tb, float W)
    {
        var t = ui.Theme;
        ui.Box("anim.toolbar").Position(tb.X, tb.Y).Size(tb.W, tb.H).BackgroundColor(t.PanelAlt)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).IsNotInteractable();
        float x = 8f, cy = tb.Y + tb.H * 0.5f;
        Eui.ButtonAt(ui, "anim_save", new RectF(x, cy - 13f, 84f, 27f), "Save", Save, _dirty ? ButtonVariant.Primary : ButtonVariant.Default, "save"); x += 90f;
        string status = _dirty ? "Unsaved…" : "Synced"; Color4 scol = _dirty ? t.Warning : t.Success;
        float pw = ui.TextWidth(status, 12f, true) + 28f;
        ui.Box("anim.status").Position(x, cy - 12f).Size(pw, 24f).Rounded(12f).BackgroundColor(scol.WithAlpha(0.14f)).IsNotInteractable()
            .Draw((dl, r) => { Canvas.Circle(dl, r.X + 11f, r.Center.Y, 3.5f, scol); Canvas.Label(ui, status, r.X + 19f, Canvas.CenterY(ui, r.Center.Y, 12f, true), r.W - 24f, scol, 12f, true); });
        x += pw + 8f;
        var addRect = new RectF(x, cy - 13f, 96f, 27f);
        Eui.ButtonAt(ui, "anim_addstate", addRect, "Add State", () =>
        {
            var gp = _view.ScreenToGraph(new Vector2(280f, 160f));
            OpenClipPicker(_rect.X + addRect.X, _rect.Y + addRect.Bottom + 2f, gp);
        }, ButtonVariant.Default, "plus");
        x += 102f;
        ui.Button("anim_fit", "Fit", () => _needFit = true, ButtonVariant.Default, "locate", null, true, 27f).Position(x, cy - 13f).Width(64f); x += 70f;
        ui.TextAt("anim.zoom", $"{_view.Zoom * 100f:F0}%", x, cy - 9f, 44f, t.TextDim, 12.5f, false, true); x += 48f;
        var rt = PreviewRuntime();
        if (rt != null)
        {
            var dbg = rt.GetLayerDebug(_activeLayer);
            string cur = dbg.InTransition ? $"{dbg.FromStateName} → {dbg.ToStateName}" : dbg.CurrentStateName;
            ui.Box("anim.livepill").Position(x, cy - 12f).Size(164f, 24f).Rounded(12f).BackgroundColor(t.InputBg).IsNotInteractable()
                .Draw((dl, r) =>
                {
                    Canvas.Circle(dl, r.X + 11f, r.Center.Y, 3.5f, Color4.FromHex("#F0B44C"));
                    Canvas.Label(ui, "Live: " + cur, r.X + 19f, Canvas.CenterY(ui, r.Center.Y, 12f, true), r.W - 24f, t.Text, 12f, true);
                });
            x += 170f;
            if (dbg.InTransition) ui.ProgressBar("anim.live.progress", MathUtil.Clamp01(dbg.TransitionAlpha), Color4.FromHex("#F0B44C"), 8f).Position(x, cy - 4f).Width(70f);
        }
        float infoW = MathF.Min(360f, W * 0.32f);
        ui.TextAt("anim.info", $"{_controller.Name}  ·  {_controller.Layers.Count} layer(s)  ·  {_controller.BaseLayerAt(_activeLayer).States.Count} states", tb.Right - infoW - 8f, cy - 9f, infoW, t.TextDim, 12.5f, false, true, 2);
    }

    // ================================================================ left sidebar
    private void BuildLeft(PaperUi ui, RectF rect, float bodyH)
    {
        var t = ui.Theme; var c = _controller;
        var scroll = ui.Column("anim_left").Name("anim_left").Position(rect.X, rect.Y).Size(MathF.Max(10f, rect.W - 1f), MathF.Max(10f, bodyH))
            .Clip().BackgroundColor(t.PanelAlt).Scrollable(() => _leftScroll, v => _leftScroll = v, 42f);
        scroll.DrawForeground((dl, r) => dl.DrawRect(r.Right - 1f, r.Y, 1f, r.H, t.Border));
        using (scroll.Enter())
        {
            float x = 10f, w = MathF.Max(60f, rect.W - 22f);
            float y = 10f;
            // ---- layers
            ui.TextAt("anim.layers.title", "LAYERS", x, y, w - 70f, t.TextDim, t.SmallFontSize, true);
            Eui.ButtonAt(ui, "anim_addlayer", new RectF(x + w - 76f, y - 3f, 76f, 22f), "Add Layer", () =>
            {
                c.Layers.Add(new AnimatorLayerData { Name = "Layer " + c.Layers.Count, Weight = 1f });
                _activeLayer = c.Layers.Count - 1; _needFit = true; MarkDirty();
            }, ButtonVariant.Default);
            y += 20f;
            ui.Box("anim.layers.rule").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 6f;
            for (int li = 0; li < c.Layers.Count; li++)
            {
                int idx = li; var lw = c.Layers[li]; bool sel = li == _activeLayer;
                var row = ui.Box("anim.layer.row", li).Position(x, y).Size(w, 28f).Rounded(5f)
                    .BackgroundColor(sel ? t.Selection : UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.09f);
                row.Hovered.BackgroundColor(sel ? t.Selection : t.Hover).End();
                row.OnClick(() => { _activeLayer = idx; _selectedStateId = -1; _selectedTransitionId = -1; _selectedParam = null; _needFit = true; _makingTransition = false; });
                if (li > 0) row.OnRightClick(ev => OpenLayerMenu(ev.PointerPos, idx));
                string lname = lw.Name; string blend = $"{lw.BlendMode} {lw.Weight:0.##}";
                row.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    ui.DrawIcon("animator", r.X + 6f, r.Center.Y - 7f, 14f, sel ? t.Accent : t.TextDim);
                    Canvas.Label(ui, lname, r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 62f, t.Text, 13f, sel);
                    Canvas.Label(ui, blend, r.X, Canvas.CenterY(ui, r.Center.Y), r.W - 8f, t.TextDim, 11f, false, false, 2);
                    dl.PopClip();
                });
                y += 30f;
            }
            if (_activeLayer > 0)
            {
                var al = c.Layers[_activeLayer];
                ui.TextAt("anim_lw_label", "Weight", x, ui.CenterY(y + 13f), 56f, t.TextDim, 12.5f);
                float wv = al.Weight;
                ui.Slider("anim_lw", () => wv, nv => { if (MathF.Abs(nv - al.Weight) > 0.002f) { al.Weight = nv; MarkDirty(); } }, 0f, 1f, "0.00").Position(x + 58f, y).Size(w - 58f, 26f);
                y += 30f;
                ui.TextAt("anim_lb_label", "Blend", x, ui.CenterY(y + 13f), 56f, t.TextDim, 12.5f);
                var blends = new[] { "Override", "Additive" };
                ui.Dropdown("anim_lb", () => (int)al.BlendMode, i => { al.BlendMode = (AnimatorLayerBlendMode)i; MarkDirty(); }, blends).Position(x + 58f, y).Size(w - 58f, 26f);
                y += 32f;
                ui.TextAt("anim_lname_label", "Layer Name", x, ui.CenterY(y + 13f), 84f, t.TextDim, 12.5f);
                ui.TextField("anim_lname", () => al.Name, s => { if (s != al.Name) { al.Name = s; MarkDirty(); } }, "Layer name").Position(x + 86f, y).Size(w - 86f, 27f);
                y += 34f;
            }
            y += 8f;
            // ---- parameters
            ui.TextAt("anim.params.title", "PARAMETERS", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20f;
            ui.Box("anim.params.rule").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 6f;
            var paramSnapshot = c.Parameters.ToList();
            for (int pi = 0; pi < paramSnapshot.Count; pi++)
            {
                var p = paramSnapshot[pi];
                string pname = p.Name; var pt = p.Type; bool sel = _selectedParam == pname;
                var row = ui.Box("anim.param.row", pi).Position(x, y).Size(w, 27f).Rounded(5f)
                    .BackgroundColor(sel ? t.Selection : UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.09f);
                row.Hovered.BackgroundColor(sel ? t.Selection : t.Hover).End();
                row.OnClick(() => { _selectedParam = pname; _selectedStateId = -1; _selectedTransitionId = -1; _inspScroll = 0; });
                Color4 pc = pt switch { AnimatorParameterType.Float => Color4.FromHex("#6FD08C"), AnimatorParameterType.Int => Color4.FromHex("#4F9BFF"), AnimatorParameterType.Bool => Color4.FromHex("#F0B44C"), _ => Color4.FromHex("#E36FB4") };
                string typeName = pt.ToString();
                row.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    Canvas.Circle(dl, r.X + 10f, r.Center.Y, 4f, pc);
                    Canvas.Label(ui, pname, r.X + 22f, Canvas.CenterY(ui, r.Center.Y), r.W - 92f, t.Text, 13f, sel);
                    Canvas.Label(ui, typeName, r.X, Canvas.CenterY(ui, r.Center.Y), r.W - 30f, t.TextDim, 11f, false, false, 2);
                    dl.PopClip();
                });
                y += 29f;
            }
            if (c.Parameters.Count == 0) { ui.TextAt("anim.params.empty", "No parameters yet.", x, y, w, t.TextDisabled, 12.5f); y += 20f; }
            var addP = new RectF(x, y + 2f, w, 26f);
            Eui.ButtonAt(ui, "anim_addparam", addP, "Add Parameter", () =>
            {
                float ax = _rect.X + addP.X, ay = _rect.Y + _tbH + addP.Bottom + 2f - _leftScroll;
                _paramMenu.Open(ax, ay, new List<MenuItemDef>
                {
                    new("Float", () => AddParameter(AnimatorParameterType.Float)),
                    new("Int", () => AddParameter(AnimatorParameterType.Int)),
                    new("Bool", () => AddParameter(AnimatorParameterType.Bool)),
                    new("Trigger", () => AddParameter(AnimatorParameterType.Trigger)),
                }, 170f);
            }, ButtonVariant.Default, "plus");
            y += 40f;
            // ---- live preview controls
            ui.TextAt("anim.live.title", "LIVE PREVIEW", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20f;
            ui.Box("anim.live.rule").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 8f;
            var rt = PreviewRuntime();
            if (rt == null)
            {
                y += Paragraph(ui, "anim.live.none", "No scene object uses this controller. Assign it to an Animator component to drive parameters live.", x, y, w, t.TextDim, 12.5f) + 44f;
            }
            else
            {
                ui.TextAt("anim.live.obj", _previewObject.Name, x, y, w, t.Accent, 13f, true); y += 22f;
                var d = rt.GetLayerDebug(_activeLayer);
                string cur = d.InTransition ? $"{d.FromStateName} → {d.ToStateName}  {d.TransitionAlpha * 100f:F0}%" : d.CurrentStateName;
                ui.TextAt("anim.live.cur", cur, x, y, w, t.Text, 13f, false, true); y += 22f;
                if (d.InTransition) { ui.ProgressBar("anim.live.prog", MathUtil.Clamp01(d.TransitionAlpha), Color4.FromHex("#F0B44C"), 6f).Position(x, y).Width(w); y += 12f; }
                int maxControls = 8, shown = 0;
                foreach (var p in c.Parameters)
                {
                    if (shown >= maxControls) break; shown++;
                    string pname = p.Name;
                    switch (p.Type)
                    {
                        case AnimatorParameterType.Float:
                            {
                                float v = rt.GetFloat(pname);
                                ui.Slider("anim_pv_" + pname, () => v, nv => rt.SetFloat(pname, MathF.Round(nv * 100f) / 100f), -1f, MathF.Max(6f, v + 1f), "0.00", pname, true, 72f).Position(x, y).Size(w, 26f);
                                y += 30f; break;
                            }
                        case AnimatorParameterType.Int:
                            {
                                float v = rt.GetInt(pname);
                                ui.TextAt("anim_pv_lbl_" + pname, pname, x, ui.CenterY(y + 13f), 96f, t.Text, 13f);
                                ui.NumericField("anim_pv_" + pname, () => v, nv => rt.SetInt(pname, (int)MathF.Round(nv)), 0.2f, -1e9f, 1e9f, "0").Position(x + 100f, y + 1f).Size(MathF.Max(30f, w - 100f), 26f);
                                y += 30f; break;
                            }
                        case AnimatorParameterType.Bool:
                            {
                                bool v = rt.GetBool(pname);
                                ui.Checkbox("anim_pv_" + pname, () => v, nv => rt.SetBool(pname, nv), pname).Position(x, y).Width(w).Height(24f);
                                y += 28f; break;
                            }
                        case AnimatorParameterType.Trigger:
                            {
                                Eui.ButtonAt(ui, "anim_pv_" + pname, new RectF(x, y, w, 26f), "Trigger: " + pname, () => rt.SetTrigger(pname), rt.GetBool(pname) ? ButtonVariant.Primary : ButtonVariant.Default, "play");
                                y += 30f; break;
                            }
                    }
                }
                if (rt.Controller.Layers.Count > _activeLayer)
                {
                    ui.TextAt("anim.jump.title", "Jump to state (debug)", x, y + 2f, w, t.TextDim, 11.5f); y += 20f;
                    float bx = x;
                    foreach (var s in c.BaseLayerAt(_activeLayer).States)
                    {
                        int sid = s.Id; string sname = s.Name;
                        float bw = ui.TextWidth(sname, 11.5f) + 24f;
                        if (bx + bw > x + w) { bx = x; y += 26f; }
                        ui.Button("anim_jump_" + sid, sname, () => rt.CrossFade(sid, 0f, 0.15f, _activeLayer), ButtonVariant.Default, null, null, true, 22f).Position(bx, y).Width(bw).Height(22f);
                        bx += bw + 4f;
                    }
                    y += 28f;
                }
                y += 4f;
            }
            float contentH = MathF.Max(bodyH + 20f, y - 10f + 24f);
            ui.Box("anim_left.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
        }
    }

    private void OpenLayerMenu(Vector2 screenPos, int layerIndex)
    {
        var c = _controller;
        _layerMenu.Open(screenPos.X, screenPos.Y, new List<MenuItemDef>
        {
            new("Delete Layer", () =>
            {
                if (layerIndex <= 0 || layerIndex >= c.Layers.Count) return;
                c.Layers.RemoveAt(layerIndex);
                if (_activeLayer >= c.Layers.Count) _activeLayer = c.Layers.Count - 1;
                MarkDirty();
            }, null, "trash"),
        }, 180f);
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
        foreach (var l in _controller.Layers) foreach (var tr in l.Transitions) tr.Conditions.RemoveAll(c => c.Parameter == p.Name);
        if (_selectedParam == p.Name) _selectedParam = null;
    }

    // ================================================================ node geometry
    private (Vector2 pos, float w, float h) EntryPos(AnimatorLayerData l) => (new Vector2(l.EntryX, l.EntryY), EntryW, EntryH);
    private (Vector2 pos, float w, float h) AnyPos(AnimatorLayerData l) => (new Vector2(l.AnyX, l.AnyY), AnyW, AnyH);
    private (Vector2 pos, float w, float h) ExitPos(AnimatorLayerData l) => (new Vector2(l.ExitX, l.ExitY), ExitW, ExitH);
    private (Vector2 pos, float w, float h) StatePos(AnimatorStateData s) => (new Vector2(s.X, s.Y), StateW, StateH);

    // ================================================================ canvas element + draw callback
    private void BuildCanvasElement(PaperUi ui, RectF canvas)
    {
        var el = ui.Box("anim.canvas").Name("anim.canvas").Position(canvas.X, canvas.Y).Size(canvas.W, canvas.H).Clip();
        int cid = el.ElementId;
        el.Draw((dl, r) => DrawCanvas(ui, r, cid));
    }

    private void DrawCanvas(PaperUi ui, RectF canvas, int canvasId)
    {
        var app = _app; var t = ui.Theme; var dl = ui.DrawList; var c = _controller; var layer = Layer;
        dl.PushClip(canvas);
        Canvas.Rect(dl, canvas.X, canvas.Y, canvas.W, canvas.H, t.NodeCanvasBg);
        DrawGrid(ui, canvas);
        if (_needFit && canvas.W > 40)
        {
            float minX = MathF.Min(layer.EntryX, MathF.Min(layer.AnyX, layer.States.Count > 0 ? layer.States.Min(s => s.X) : 0));
            float minY = MathF.Min(MathF.Min(layer.EntryY, layer.AnyY), layer.States.Count > 0 ? layer.States.Min(s => s.Y) : 0);
            float maxX = MathF.Max(MathF.Max(layer.EntryX + EntryW, layer.AnyX + AnyW), layer.States.Count > 0 ? layer.States.Max(s => s.X + StateW) : 400);
            float maxY = MathF.Max(MathF.Max(layer.EntryY + EntryH, layer.AnyY + AnyH), layer.States.Count > 0 ? layer.States.Max(s => s.Y + StateH) : 260);
            _view.Fit(canvas, minX, minY, maxX, maxY, 64f); _needFit = false;
        }
        var input = new CanvasInput(ui);
        bool hovered = canvas.Contains(input.Mouse) && !ui.HasBackdrop && ui.IsElementHovered(canvasId) && !ui.IsEditing;
        bool panning = _view.HandleInput(input, ui.IsEditing, ui.HasBackdrop, canvas, hovered);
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
                    var target = FindStateAt(canvas, input.Mouse);
                    if (target != null) { CreateTransition(_transitionFrom, target.Id.ToString()); }
                    else if (!IsNodeHitAt(canvas, input.Mouse)) { _makingTransition = false; }
                }
                else
                {
                    var port = FindPortAt(canvas, input.Mouse);
                    if (port != null) { _makingTransition = true; _transitionFrom = port.Value.id; app.State.Hint("Make transition: click a target state (Esc to cancel)"); }
                    else
                    {
                        var st = FindStateAt(canvas, input.Mouse);
                        int tr = FindTransitionAt(canvas, input.Mouse);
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
        dl.PopClip();

        // ---------------- context menu
        if (_view.ContextMenuRequested)
        {
            var items = new List<MenuItemDef>();
            var underState = FindStateAt(canvas, input.Mouse); var underAny = HitRect(canvas, AnyPos(layer).pos, AnyW, AnyH, input.Mouse);
            if (underState != null)
            {
                _selectedStateId = underState.Id; _selectedTransitionId = -1; _selectedParam = null;
                var sid = underState.Id; var sname = underState.Name; var stateSrc = underState;
                items.Add(new MenuItemDef("Make Transition", () => { _transitionFrom = sid.ToString(); _makingTransition = true; app.State.Hint("Make transition: click a target state (Esc to cancel)"); }, null, "animator"));
                items.Add(new MenuItemDef("Set as Default State", () => { layer.DefaultStateId = sid; MarkDirty(); }, null, "success"));
                items.Add(new MenuItemDef("Duplicate State", () =>
                {
                    var copy = stateSrc.Clone(); copy.Id = layer.NextStateId(); copy.Name = CopyName(sname); copy.X += 36; copy.Y += 36;
                    layer.States.Add(copy); _selectedStateId = copy.Id; MarkDirty();
                }, "Ctrl+D", "duplicate"));
                items.Add(MenuItemDef.Sep());
                items.Add(new MenuItemDef("Delete State", () => { DeleteStateById(layer, sid); }, "Del", "trash"));
            }
            else if (underAny)
            {
                items.Add(new MenuItemDef("Make Transition from Any State", () => { _transitionFrom = "Any"; _makingTransition = true; app.State.Hint("Make transition from Any State: click a target state"); }, null, "animator"));
            }
            else
            {
                int ti = FindTransitionAt(canvas, input.Mouse);
                if (ti >= 0)
                {
                    var tr = layer.Transitions[ti]; _selectedTransitionId = tr.Id; _selectedStateId = -1;
                    items.Add(new MenuItemDef("Delete Transition", DeleteSelected, "Del", "trash"));
                    items.Add(new MenuItemDef("Toggle Mute", () => { if (ti < Layer.Transitions.Count) { Layer.Transitions[ti].Mute = !Layer.Transitions[ti].Mute; MarkDirty(); } }) { Checked = () => ti < Layer.Transitions.Count && Layer.Transitions[ti].Mute });
                }
                else
                {
                    _menuPendingAddPos = mouseG; _pendingMenuPos = mouseLocal;
                    items.Add(new MenuItemDef("Add State…", () => { _pendingMenuPick = true; }, null, "plus"));
                    items.Add(MenuItemDef.Sep());
                    items.Add(new MenuItemDef("Fit Graph to View", () => _needFit = true, "F"));
                }
            }
            _ctxMenu.Open(input.Mouse.X, input.Mouse.Y, items, 230f);
        }
        if (_pendingMenuPick)
        {
            _pendingMenuPick = false;
            float px = Math.Clamp(canvas.X + _pendingMenuPos.X, canvas.X + 4f, MathF.Max(canvas.X + 4f, canvas.Right - 330f));
            float py = Math.Clamp(canvas.Y + _pendingMenuPos.Y, canvas.Y + 4f, MathF.Max(canvas.Y + 4f, canvas.Bottom - 380f));
            OpenClipPicker(px, py, _menuPendingAddPos);
        }
    }

    private string CopyName(string name) { string b = name + " Copy"; string n = b; int k = 1; while (Layer.FindStateByName(n) != null) n = b + " " + (++k); return n; }

    private Vector2 GetSourcePort(AnimatorLayerData layer, string from)
    {
        if (string.Equals(from, "Any", StringComparison.OrdinalIgnoreCase)) { var ap = AnyPos(layer); return ap.pos + new Vector2(AnyW, AnyH * 0.5f); }
        if (int.TryParse(from, out int id) && layer.FindState(id) is { } s) { var sp = StatePos(s); return sp.pos + new Vector2(StateW, StateH * 0.5f); }
        return new Vector2(0, 0);
    }

    private struct PortHitAnim { public string id; }

    private PortHitAnim? FindPortAt(RectF canvas, Vector2 mouse)
    {
        float best = 11f; string bestId = null;
        var layer = Layer;
        void Test(string id, Vector2 gp) { var sp = canvas.TopLeft + _view.GraphToScreen(gp); float d = Vector2.Distance(sp, mouse); if (d < best) { best = d; bestId = id; } }
        var ap = AnyPos(layer); Test("Any", ap.pos + new Vector2(AnyW, AnyH * 0.5f));
        foreach (var s in layer.States) { var sp = StatePos(s); Test(s.Id.ToString(), sp.pos + new Vector2(StateW, StateH * 0.5f)); }
        return bestId != null ? new PortHitAnim { id = bestId } : null;
    }

    private AnimatorStateData FindStateAt(RectF canvas, Vector2 mouse)
    {
        var layer = Layer; for (int i = layer.States.Count - 1; i >= 0; i--) { var s = layer.States[i]; var sp = StatePos(s); if (HitRect(canvas, sp.pos, StateW, StateH, mouse)) return s; }
        return null;
    }

    private bool IsNodeHitAt(RectF canvas, Vector2 mouse)
    {
        var layer = Layer; var ap = AnyPos(layer); var ep = EntryPos(layer); var xp = ExitPos(layer);
        return HitRect(canvas, ap.pos, AnyW, AnyH, mouse) || HitRect(canvas, ep.pos, EntryW, EntryH, mouse) || HitRect(canvas, xp.pos, ExitW, ExitH, mouse);
    }

    private bool HitRect(RectF canvas, Vector2 gp, float w, float h, Vector2 mouse)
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
    private void DrawGrid(PaperUi ui, RectF canvas)
    {
        var t = ui.Theme; float spacing = 40f * _view.Zoom; if (spacing < 14f) spacing *= 2f; if (spacing < 14f) spacing *= 2f;
        float ox = canvas.X + ((_view.Pan.X % spacing) + spacing) % spacing, oy = canvas.Y + ((_view.Pan.Y % spacing) + spacing) % spacing;
        var dl = ui.DrawList;
        for (float x = ox; x < canvas.Right; x += spacing) for (float y = oy; y < canvas.Bottom; y += spacing) dl.DrawRect(x, y, 1.4f, 1.4f, t.NodeGrid.WithAlpha(0.32f));
    }

    private void DrawCurveSegments(PaperUi ui, Vector2 a, Vector2 b, Color4 col, float th, float bend, bool dashed = false)
    {
        var dl = ui.DrawList;
        float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y + bend), c2 = new(b.X - dx, b.Y + bend); Vector2 prev = a;
        for (int i = 1; i <= 20; i++)
        {
            float tt = i / 20f, u = 1 - tt; var p = new Vector2(u * u * u * a.X + 3 * u * u * tt * c1.X + 3 * u * tt * tt * c2.X + tt * tt * tt * b.X, u * u * u * a.Y + 3 * u * u * tt * c1.Y + 3 * u * tt * tt * c2.Y + tt * tt * tt * b.Y);
            if (dashed) { if (i % 2 == 0) Canvas.Line(dl, prev.X, prev.Y, p.X, p.Y, col, th); }
            else Canvas.Line(dl, prev.X, prev.Y, p.X, p.Y, col, th);
            prev = p;
        }
        // arrowhead
        var dir = b - prev; if (dir.LengthSquared() > 1e-4f) { dir = Vector2.Normalize(dir); var perp = new Vector2(-dir.Y, dir.X); float s = MathF.Max(8f, 9f * _view.Zoom + 3f); dl.DrawTriangle(b, b - dir * s + perp * s * 0.5f, b - dir * s - perp * s * 0.5f, col); }
    }

    private void DrawTransitionCurve(PaperUi ui, RectF canvas, Vector2 ga, Vector2 gb, Color4 col, float th, float bend, int conditions, float? activeProg, bool isEntryArrow, bool mute = false)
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
            var dl = ui.DrawList;
            dl.DrawRect(badge.X, badge.Y, badge.W, badge.H, ui.Theme.PopupBg, 9f); dl.DrawStroke(badge.X + 0.5f, badge.Y + 0.5f, badge.W - 1, badge.H - 1, col.WithAlpha(0.8f), 1f, 9f);
            Canvas.Label(ui, conditions.ToString() + (mute ? "m" : ""), badge.X, badge.Y + 1, badge.W, col, 11f, true, false, 1, false);
        }
        if (activeProg.HasValue && activeProg.Value > 0.001f)
        {
            // progress dot along the curve
            float tt = MathUtil.Clamp01(activeProg.Value); float dx = MathF.Max(42f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y + bendPx), c2 = new(b.X - dx, b.Y + bendPx); float u = 1 - tt;
            var dp = new Vector2(u * u * u * a.X + 3 * u * u * tt * c1.X + 3 * u * tt * tt * c2.X + tt * tt * tt * b.X, u * u * u * a.Y + 3 * u * u * tt * c1.Y + 3 * u * tt * tt * c2.Y + tt * tt * tt * b.Y);
            Canvas.Circle(ui.DrawList, dp.X, dp.Y, 7f, Color4.FromHex("#FFD866")); Canvas.Circle(ui.DrawList, dp.X, dp.Y, 3.5f, ui.Theme.PopupBg);
        }
    }

    private int FindTransitionAt(RectF canvas, Vector2 mouse)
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

    private void DrawSpecialNode(PaperUi ui, RectF canvas, string title, (Vector2 pos, float w, float h) n, Color4 bg, Color4 accent, string ports, bool selected, bool active)
    {
        var dl = ui.DrawList;
        Vector2 pos = canvas.TopLeft + _view.GraphToScreen(n.pos); float w = n.w * _view.Zoom, h = n.h * _view.Zoom; var r = new RectF(pos.X, pos.Y, w, h); float rad = 7f * MathF.Max(0.7f, _view.Zoom);
        dl.DrawShadow(r.X, r.Y + 2, r.W, r.H, rad, 8f, 0.6f);
        dl.DrawRect(r.X, r.Y, r.W, r.H, bg, rad); dl.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, accent.WithAlpha(0.85f), 1.6f, rad);
        float fs = Math.Clamp(ui.Theme.BaseFontSize * _view.Zoom + 0.5f, 9f, 15f); var font = ui.Fonts.Get(fs, true);
        Canvas.Label(ui, title, r.X + 6, r.Y + (r.H - font.LineHeight) * 0.5f, r.W - 12, Color4.White, fs, true, false, 1);
        float pr = Math.Clamp(5f * _view.Zoom, 4f, 7f); var pc = accent;
        if (ports is "left" or "both") { var pp = pos + new Vector2(0, h * 0.5f); Canvas.Circle(dl, pp.X, pp.Y, pr + 1.5f, Color4.FromHex("#141A22")); Canvas.Circle(dl, pp.X, pp.Y, pr, pc); }
        if (ports is "right" or "both") { var pp = pos + new Vector2(w, h * 0.5f); Canvas.Circle(dl, pp.X, pp.Y, pr + 1.5f, Color4.FromHex("#141A22")); Canvas.Circle(dl, pp.X, pp.Y, pr, pc); }
    }

    private void DrawStateNode(PaperUi ui, RectF canvas, AnimatorLayerData layer, AnimatorStateData st, bool selected, bool active, bool isDefault, float normTime, AnimatorLayerDebug dbg)
    {
        var t = ui.Theme; var dl = ui.DrawList; var n = StatePos(st); Vector2 pos = canvas.TopLeft + _view.GraphToScreen(n.pos); float w = StateW * _view.Zoom, h = StateH * _view.Zoom; var r = new RectF(pos.X, pos.Y, w, h); float rad = 8f * MathF.Max(0.7f, _view.Zoom);
        Color4 border = selected ? Color4.FromHex("#FFD866") : active ? Color4.FromHex("#FFB02E") : isDefault ? Color4.FromHex("#4FD18C") : Color4.FromHex("#3C4859");
        if (active) dl.DrawShadow(r.X - 3, r.Y - 3, r.W + 6, r.H + 6, rad + 3, 16f, 0.8f);
        dl.DrawShadow(r.X, r.Y + 3, r.W, r.H, rad, 9f, 0.65f);
        dl.DrawRect(r.X, r.Y, r.W, r.H, Color4.FromHex(active ? "#2A3748" : "#242C37"), rad);
        // header strip
        Color4 headerCol = isDefault ? Color4.FromHex("#2E6B4F") : Color4.FromHex("#303B4A");
        dl.DrawRect(r.X, r.Y, r.W, 19f * _view.Zoom, headerCol, rad); dl.DrawRect(r.X, r.Y + 19f * _view.Zoom - rad, r.W, rad, headerCol);
        float fs = Math.Clamp(t.SmallFontSize * _view.Zoom + 1.5f, 8.5f, 14f); var font = ui.Fonts.Get(fs, true);
        Canvas.Label(ui, st.Name, r.X + 8, r.Y + (19f * _view.Zoom - font.LineHeight) * 0.5f + 1, r.W - 16, Color4.White, fs, true);
        // thumbnail
        float thumbS = MathF.Min(34f * _view.Zoom, r.H - 24f * _view.Zoom);
        var tr = new RectF(r.X + 7, r.Y + 24f * _view.Zoom, thumbS, thumbS); int thumbId = 0;
        var clipInfo = _app.Db.GetInfo(AssetRef.Parse(st.Clip ?? ""));
        if (clipInfo != null) thumbId = _app.Textures.Get(clipInfo.ThumbnailPath);
        dl.DrawRect(tr.X, tr.Y, tr.W, tr.H, Color4.FromHex("#171D25"), 4f);
        if (thumbId != 0) Canvas.Texture(dl, thumbId, tr.X, tr.Y, tr.W, tr.H, false, null, 4f); else ui.DrawIcon("animator", tr.X + tr.W * 0.22f, tr.Y + tr.H * 0.22f, tr.W * 0.56f, Color4.FromHex("#7C8BA0"));
        // clip name + info
        float tx = tr.Right + 7; float pfs = Math.Clamp(t.SmallFontSize * _view.Zoom, 7.5f, 12f);
        string clipName = string.IsNullOrEmpty(st.Clip) ? "(no clip)" : (st.Clip.Contains(':') ? st.Clip[(st.Clip.LastIndexOf(':') + 1)..] : st.Clip);
        Canvas.Label(ui, clipName, tx, tr.Y + 1, r.Right - tx - 6, Color4.FromHex("#DCE5F0"), pfs + 0.5f, false, false);
        Canvas.Label(ui, $"Speed {st.Speed:0.##}" + (isDefault ? "  ·  Default" : ""), tx, tr.Y + pfs + 4, r.Right - tx - 6, Color4.FromHex("#8FA0B4"), pfs);
        // active progress bar
        if (active)
        {
            float frac = normTime - MathF.Floor(normTime);
            if (dbg != null && dbg.InTransition) frac = dbg.TransitionAlpha;
            var pr = new RectF(r.X + 5, r.Bottom - 5f * MathF.Max(0.7f, _view.Zoom), r.W - 10, 3.2f * MathF.Max(0.7f, _view.Zoom));
            dl.DrawRect(pr.X, pr.Y, pr.W, pr.H, Color4.FromHex("#10151C"), 2f); dl.DrawRect(pr.X, pr.Y, MathF.Max(pr.H, pr.W * MathUtil.Clamp01(frac)), pr.H, Color4.FromHex("#FFB02E"), 2f);
        }
        dl.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, border, selected || active || isDefault ? 2f : 1f, rad);
        // ports
        float pr2 = Math.Clamp(5f * _view.Zoom, 4f, 7f); var pin = pos + new Vector2(0, h * 0.5f); var pout = pos + new Vector2(w, h * 0.5f);
        foreach (var pp in new[] { pin, pout }) { Canvas.Circle(dl, pp.X, pp.Y, pr2 + 1.5f, Color4.FromHex("#141A22")); Canvas.Circle(dl, pp.X, pp.Y, pr2, Color4.FromHex("#C9D4E3")); }
    }

    private void DrawCanvasHelp(PaperUi ui, RectF canvas)
    {
        var t = ui.Theme; string hint = "RMB state: Make Transition  ·  Space+LMB / Alt+LMB / RMB-drag: pan  ·  Wheel: zoom  ·  Del: delete  ·  Esc: cancel";
        float tw = ui.TextWidth(hint, 11f) + 20; var r = new RectF(canvas.X + 10, canvas.Bottom - 26, MathF.Min(tw, canvas.W - 20), 20);
        Canvas.Rect(ui.DrawList, r.X, r.Y, r.W, r.H, t.PopupBg.WithAlpha(0.72f), 5f);
        Canvas.Label(ui, hint, r.X + 10, r.Y + 2, r.W - 20, t.TextDim, 11f);
    }

    // ================================================================ clip picker popup
    private void OpenClipPicker(float screenX, float screenY, Vector2 graphPos)
    {
        _clipPickerOpen = true; _clipPickerX = screenX; _clipPickerY = screenY; _clipPickerGraphPos = graphPos; _clipSearch = ""; _clipScroll = 0f;
    }

    private void BuildClipPicker(PaperUi ui)
    {
        if (!_clipPickerOpen) return;
        if (ui.IsKeyPressed(UiKey.Escape)) { _clipPickerOpen = false; return; }
        var db = _app.Db; var t = ui.Theme;
        const float w = 330f, h = 380f, rowH = 40f;
        float x = Math.Clamp(_clipPickerX, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = _clipPickerY;
        if (y + h > ui.Height - 4f) y = MathF.Max(4f, ui.Height - h - 4f);
        var clips = db.AllAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        var filtered = clips.Where(a => _clipSearch.Length == 0 || a.DisplayName.IndexOf(_clipSearch, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        float listW = w - 8f, listH = h - 44f;
        float contentH = (filtered.Count + 1) * rowH + 6f;
        _clipScroll = Math.Clamp(_clipScroll, 0f, MathF.Max(0f, contentH - listH));
        ui.Backdrop("anim_clip_picker.backdrop", () => _clipPickerOpen = false);
        using (ui.PopupPanel("anim_clip_picker", x, y, w, h).Name("popup.root").Enter())
        {
            ui.TextField("anim_clip_search", () => _clipSearch, v => _clipSearch = v, "Search animation clips…").Position(8f, 7f).Size(w - 16f, 28f);
            var list = ui.Column("anim_clip_list").Position(4f, 40f).Size(listW, listH).Clip().Scrollable(() => _clipScroll, v => _clipScroll = v, 46f);
            using (list.Enter())
            {
                ui.Box("anim_clip_extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                float ry = 2f;
                var gp0 = _clipPickerGraphPos;
                var emptyRow = ui.Box("anim_clip_empty", 0).Position(2f, ry).Size(listW - 8f, rowH - 2f).Rounded(5f).BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                emptyRow.OnClick(() => { _clipPickerOpen = false; AddState("", gp0); });
                emptyRow.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    ui.DrawIcon("plus", r.X + 8f, r.Center.Y - 8f, 16f, t.TextDim);
                    Canvas.Label(ui, "Empty State (no clip)", r.X + 34f, Canvas.CenterY(ui, r.Center.Y), r.W - 40f, t.Text);
                    dl.PopClip();
                });
                ry += rowH;
                for (int ci = 0; ci < filtered.Count; ci++)
                {
                    var clip = filtered[ci];
                    if (ry + rowH >= _clipScroll - 1f && ry <= _clipScroll + listH + 1f)
                    {
                        string key = clip.Key; var gp = _clipPickerGraphPos; int tt = _app.Textures.Get(clip.ThumbnailPath);
                        var row = ui.Box("anim_clip_row", ci).Position(2f, ry).Size(listW - 8f, rowH - 2f).Rounded(5f).BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                        row.OnClick(() => { _clipPickerOpen = false; AddState(key, gp); });
                        row.Draw((dl, r) =>
                        {
                            dl.PushClip(r);
                            var tr = new RectF(r.X + 5f, r.Y + 4f, 32f, 32f);
                            if (tt != 0) dl.DrawTexture(tt, tr, null, 4f); else ui.DrawIcon("animator", tr.X + 7f, tr.Y + 7f, 18f, t.TextDim);
                            Canvas.Label(ui, clip.DisplayName, r.X + 44f, r.Y + 2f, r.W - 100f, t.Text);
                            Canvas.Label(ui, clip.RelativeFolder + "  ·  " + clip.SubKey, r.X + 44f, r.Y + 20f, r.W - 50f, t.TextDim, 11.5f);
                            dl.PopClip();
                        });
                    }
                    ry += rowH;
                }
                if (filtered.Count == 0) ui.TextAt("anim_clip_empty_hint", "No animation clips in project. Import a model with animations (e.g. Fox.glb).", 10f, ry + 8f, listW - 20f, t.TextDim, 12.5f);
            }
        }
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
    private RectF InspWorld(RectF contentRect) => new(_inspWorldX + contentRect.X, _inspWorldY + contentRect.Y - _inspScroll, contentRect.W, contentRect.H);

    private void BuildInspector(PaperUi ui, RectF rect, float tbH)
    {
        var t = ui.Theme; var c = _controller; var layer = Layer;
        _inspWorldX = _rect.X + rect.X + 1f; _inspWorldY = _rect.Y + tbH;
        var scroll = ui.Column("anim_insp").Name("anim_insp").Position(rect.X + 1f, rect.Y).Size(MathF.Max(10f, rect.W - 1f), MathF.Max(10f, rect.H))
            .Clip().BackgroundColor(t.PanelAlt).Scrollable(() => _inspScroll, v => _inspScroll = v, 42f);
        scroll.DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, 1f, r.H, t.Border));
        using (scroll.Enter())
        {
            float x = 12f, w = MathF.Max(60f, rect.W - 26f);
            float y = 12f;
            var state = _selectedStateId >= 0 ? layer.FindState(_selectedStateId) : null;
            var transition = _selectedTransitionId >= 0 ? layer.Transitions.FirstOrDefault(tr => tr.Id == _selectedTransitionId) : null;
            var param = _selectedParam != null ? c.FindParameter(_selectedParam) : null;
            if (state != null) DrawStateInspector(ui, x, ref y, w, layer, state);
            else if (transition != null) DrawTransitionInspector(ui, x, ref y, w, layer, transition);
            else if (param != null) DrawParamInspector(ui, x, ref y, w, param);
            else
            {
                ui.TextAt("anim.insp.title", "INSPECTOR", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                y += Paragraph(ui, "anim.insp.hint", "Select a state, transition or parameter to edit it. Right-click a state and choose Make Transition, then click the target state.", x, y, w, t.TextDim, 13f) + 14f;
                ui.TextAt("anim.insp.summary.title", "LAYER SUMMARY", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "anim.kv_layer", x, y, w, "Layer", layer.Name); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "anim.kv_states", x, y, w, "States", layer.States.Count.ToString()); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "anim.kv_trans", x, y, w, "Transitions", layer.Transitions.Count.ToString()); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "anim.kv_default", x, y, w, "Default", layer.FindState(layer.DefaultStateId)?.Name ?? "<none>"); y += 30f;
                ui.TextAt("anim.insp.shortcuts.title", "SHORTCUTS", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                void K(string k, string d) { ui.TextAt("anim.k.s." + k, k, x, y, 86f, t.Text, 11.5f, true, true); ui.TextAt("anim.k.d." + k, d, x + 90f, y, MathF.Max(10f, w - 90f), t.TextDim, 11.5f); y += 25f; }
                K("RMB state", "Transition / Default"); y += 4f; K("Drag port", "Link to a state"); y += 4f;
                K("Space+LMB", "Pan (Alt / RMB drag)"); y += 4f; K("Wheel", "Zoom at cursor"); y += 4f;
                K("Delete", "Delete selection"); y += 4f; K("Esc", "Cancel transition"); y += 4f;
            }
            float contentH = MathF.Max(rect.H + 20f, y - 12f + 30f);
            ui.Box("anim_insp.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
        }
    }

    private void DrawStateInspector(PaperUi ui, float x, ref float y, float w, AnimatorLayerData layer, AnimatorStateData st)
    {
        var t = ui.Theme;
        ui.TextAt("anim.state.title", "STATE", x, y, w, t.TextDim, 11.5f, true); y += 22f;
        ui.TextAt("as_name_lbl", "Name", x, y + 5f, 64f, t.TextDim, 13f);
        ui.TextField("as_name", () => st.Name, s => { if (s != st.Name) { st.Name = s; MarkDirty(); } }, "State name").Position(x + 66f, y).Size(w - 66f, 27f); y += 32f;
        ui.TextAt("as_clip_lbl", "Clip", x, y + 5f, 64f, t.TextDim, 13f);
        var fieldRect = new RectF(x + 66f, y, w - 66f, 30f);
        var clipRef = AssetRef.Parse(st.Clip ?? "");
        bool hover = !ui.HasBackdrop && InspWorld(fieldRect).Contains(ui.PointerPosition);
        PaperAssetField.Build(ui, _app, "as_clip", fieldRect, clipRef, AssetType.AnimationClip, clipRef.IsEmpty ? "(No Clip)" : null, null, hover);
        if (hover && ui.LeftPressed)
        {
            var info = _app.Db.GetInfo(clipRef);
            if (ui.DoubleClick && info != null) { _assetPicker.Close(); _app.LocateAssetInProject(clipRef); }
            else if (_assetPicker.IsOpenFor("as_clip")) _assetPicker.Close();
            else _assetPicker.Open(_app, "as_clip", InspWorld(fieldRect), clipRef, AssetType.AnimationClip, r => { st.Clip = r.IsEmpty ? "" : r.Key; MarkDirty(); }, true, "(No Clip)", null);
        }
        y += 38f;
        float sp = st.Speed;
        ui.Slider("as_speed", () => sp, v => { float n = MathF.Round(v * 100f) / 100f; if (MathF.Abs(n - st.Speed) > 0.002f) { st.Speed = n; MarkDirty(); } }, -2f, 4f, "0.00", "Speed", true, 84f).Position(x, y).Size(w, 26f); y += 30f;
        float co = st.CycleOffset;
        ui.Slider("as_offset", () => co, v => { float n = MathF.Round(v * 100f) / 100f; if (MathF.Abs(n - st.CycleOffset) > 0.002f) { st.CycleOffset = n; MarkDirty(); } }, 0f, 1f, "0.00", "Cycle Offset", true, 84f).Position(x, y).Size(w, 26f); y += 30f;
        bool wd = st.WriteDefaultValues;
        ui.Checkbox("as_write", () => wd, v => { if (v != st.WriteDefaultValues) { st.WriteDefaultValues = v; MarkDirty(); } }, "Write Default Values").Position(x, y).Height(24f); y += 28f;
        var rt = PreviewRuntime();
        if (rt != null && rt.Controller.Layers.Count > _activeLayer)
        {
            var lr = rt.GetLayer(_activeLayer); var dbg = lr.GetDebug(); bool active = !dbg.InTransition && dbg.CurrentStateId == st.Id;
            PaperInspectorWidgets.KeyValue(ui, "as_live", x, y, w, "Live", active ? "Playing" : (dbg.InTransition && dbg.ToStateId == st.Id ? "Transitioning in" : "—")); y += 22f;
        }
        var clip = _app.Db.LoadClip(clipRef);
        if (clip != null) { PaperInspectorWidgets.KeyValue(ui, "as_clipinfo", x, y, w, "Clip", $"{clip.Duration:F2}s  ·  loop {(clip.Loop ? "on" : "off")}  ·  {clip.Tracks.Count} property tracks"); y += 22f; }
        y += 6f;
        bool isDef = layer.DefaultStateId == st.Id;
        if (isDef)
        {
            ui.Box("as_defaultbadge").Position(x, y).Size(w, 26f).Rounded(5f).BackgroundColor(t.Success.WithAlpha(0.14f)).IsNotInteractable();
            ui.TextAt("as_defaultbadge.lbl", "Default State (Entry)", x + 8f, ui.CenterY(y + 13f), w - 16f, t.Success, 12.5f, true); y += 32f;
        }
        else
        {
            Eui.ButtonAt(ui, "as_default", new RectF(x, y, w, 28f), "Set as Default State", () => { layer.DefaultStateId = st.Id; MarkDirty(); }, ButtonVariant.Default, "success"); y += 34f;
        }
        var transBtn = Eui.ButtonAt(ui, "as_transition", new RectF(x, y, w, 28f), "Make Transition from This State", () => { _transitionFrom = st.Id.ToString(); _makingTransition = true; }, ButtonVariant.Default, "animator");
        transBtn.Tooltip("Click a target state on the canvas"); y += 34f;
        Eui.ButtonAt(ui, "as_delete", new RectF(x, y, w, 28f), "Delete State", () => DeleteStateById(layer, st.Id), ButtonVariant.Default, "trash"); y += 34f;
    }

    private void DrawTransitionInspector(PaperUi ui, float x, ref float y, float w, AnimatorLayerData layer, AnimatorTransitionData tr)
    {
        var t = ui.Theme; var c = _controller;
        bool isAny = string.Equals(tr.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
        string fromName = isAny ? "Any State" : (int.TryParse(tr.FromStateId, out int fid) && layer.FindState(fid) is { } fs ? fs.Name : "<missing>");
        string toName = int.TryParse(tr.ToStateId, out int tid) && layer.FindState(tid) is { } ts ? ts.Name : "<missing>";
        ui.TextAt("anim.trans.title", "TRANSITION", x, y, w, t.TextDim, 11.5f, true); y += 22f;
        ui.TextAt("tr_route", $"{fromName}  →  {toName}", x, y, w, t.Text, t.BaseFontSize, true); y += 26f;
        if (!isAny)
        {
            bool het = tr.HasExitTime;
            ui.Checkbox("tr_exit", () => het, v => { if (v != tr.HasExitTime) { tr.HasExitTime = v; MarkDirty(); } }, "Has Exit Time").Position(x, y).Height(24f); y += 28f;
            if (tr.HasExitTime)
            {
                float et = tr.ExitTime;
                ui.Slider("tr_exittime", () => et, v => { float n = MathF.Round(v * 100f) / 100f; if (MathF.Abs(n - tr.ExitTime) > 0.002f) { tr.ExitTime = n; MarkDirty(); } }, 0f, 3f, "0.00", "Exit Time", true, 84f).Position(x, y).Size(w, 26f); y += 30f;
                ui.TextAt("tr_exittime_hint", "Normalized; > 1 waits extra loops.", x, y, w, t.TextDisabled, 11.5f); y += 20f;
            }
        }
        bool hfd = tr.HasFixedDuration;
        ui.Checkbox("tr_fixed", () => hfd, v => { if (v != tr.HasFixedDuration) { tr.HasFixedDuration = v; MarkDirty(); } }, "Fixed Duration (seconds)").Position(x, y).Height(24f); y += 28f;
        float td = tr.TransitionDuration;
        float durMax = tr.HasFixedDuration ? 2f : 1.5f;
        ui.Slider("tr_dur", () => td, v => { float n = MathF.Round(v * 100f) / 100f; if (MathF.Abs(n - tr.TransitionDuration) > 0.002f) { tr.TransitionDuration = n; MarkDirty(); } }, 0f, durMax, "0.00", tr.HasFixedDuration ? "Duration (s)" : "Duration (norm)", true, 96f).Position(x, y).Size(w, 26f); y += 30f;
        float to = tr.TransitionOffset;
        ui.Slider("tr_off", () => to, v => { float n = MathF.Round(v * 100f) / 100f; if (MathF.Abs(n - tr.TransitionOffset) > 0.002f) { tr.TransitionOffset = n; MarkDirty(); } }, 0f, 1f, "0.00", "Offset", true, 84f).Position(x, y).Size(w, 26f); y += 32f;
        ui.TextAt("tr_cond.title", "CONDITIONS", x, y, w, t.TextDim, 11.5f, true); y += 20f;
        if (tr.Conditions.Count == 0)
        {
            y += Paragraph(ui, "tr_cond.none", tr.HasExitTime ? "No conditions: transitions when exit time is reached." : "No conditions and no exit time: transition will never trigger. Add a condition or enable exit time.", x, y, w, tr.HasExitTime ? t.TextDisabled : t.Warning, 12f) + 8f;
        }
        string[] modes = { "If", "If Not", "Greater", "Less", "Equals", "Not Equal" };
        var pNames = c.Parameters.Select(p => p.Name).ToList(); if (pNames.Count == 0) pNames.Add("<no params>");
        for (int ci = 0; ci < tr.Conditions.Count; ci++)
        {
            var cond = tr.Conditions[ci]; int idx = ci;
            PaperInspectorWidgets.CardBox(ui, "tr_cbox_" + ci, x, y, w, 76f, t.InputBg.WithAlpha(0.55f));
            float modeW = 96f;
            ui.Dropdown("tr_cmode_" + ci, () => (int)cond.Mode, i => { cond.Mode = (AnimatorConditionMode)i; MarkDirty(); }, modes).Position(x + 5f, y + 5f).Size(modeW, 25f);
            int curP = Math.Max(0, c.Parameters.FindIndex(p => p.Name == cond.Parameter));
            ui.Dropdown("tr_cparam_" + ci, () => curP, i => { if (i >= 0 && i < c.Parameters.Count) { cond.Parameter = c.Parameters[i].Name; MarkDirty(); } }, pNames).Position(x + modeW + 9f, y + 5f).Size(MathF.Max(30f, w - modeW - 44f), 25f);
            Eui.IconButtonAt(ui, "tr_cdel_" + ci, new RectF(x + w - 28f, y + 6f, 23f, 23f), "close", () => { if (idx < tr.Conditions.Count) tr.Conditions.RemoveAt(idx); MarkDirty(); }, false, true, t.TextDim, 11f, "Remove condition");
            var pFound = c.Parameters.FirstOrDefault(p => p.Name == cond.Parameter);
            bool needsThreshold = cond.Mode is AnimatorConditionMode.Greater or AnimatorConditionMode.Less or AnimatorConditionMode.Equals or AnimatorConditionMode.NotEqual;
            if (pFound != null) ui.TextAt("tr_cinfo_" + ci, $"{pFound.Name}: {pFound.Type}", x + 8f, y + 38f, w - 16f, t.TextDim, 12f);
            if (needsThreshold && pFound != null && pFound.Type is AnimatorParameterType.Float or AnimatorParameterType.Int)
            {
                bool intP = pFound.Type == AnimatorParameterType.Int;
                ui.TextAt("tr_cth_lbl_" + ci, "Threshold", x + 8f, y + 56f, 64f, t.TextDim, 12f);
                ui.NumericField("tr_cth_" + ci, () => cond.Threshold, v => { float n = intP ? MathF.Round(v) : v; if (MathF.Abs(n - cond.Threshold) > 1e-5f) { cond.Threshold = n; MarkDirty(); } }, intP ? 0.2f : 0.02f, -1e9f, 1e9f, intP ? "0" : "0.###").Position(x + 74f, y + 49f).Size(80f, 23f);
            }
            y += 80f;
        }
        if (c.Parameters.Count == 0) { ui.TextAt("tr_cond.noparams", "Create parameters in the left panel first.", x, y, w, t.TextDisabled, 12f); y += 24f; }
        else
        {
            Eui.ButtonAt(ui, "tr_addcond", new RectF(x, y, w, 26f), "Add Condition", () =>
            {
                var p0 = c.Parameters[0];
                tr.Conditions.Add(new AnimatorConditionData { Parameter = p0.Name, Mode = p0.Type == AnimatorParameterType.Float || p0.Type == AnimatorParameterType.Int ? AnimatorConditionMode.Greater : AnimatorConditionMode.If });
                MarkDirty();
            }, ButtonVariant.Default, "plus"); y += 30f;
        }
        y += 4f;
        ui.Box("tr_sep").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 10f;
        bool mute = tr.Mute;
        ui.Checkbox("tr_mute", () => mute, v => { if (v != tr.Mute) { tr.Mute = v; MarkDirty(); } }, "Mute").Position(x, y).Height(24f);
        bool solo = tr.Solo;
        ui.Checkbox("tr_solo", () => solo, v => { if (v != tr.Solo) { tr.Solo = v; MarkDirty(); } }, "Solo").Position(x + 90f, y).Height(24f); y += 28f;
        ui.TextAt("tr_prio_lbl", "Priority", x, ui.CenterY(y + 13f), 84f, t.TextDim, 13f);
        ui.NumericField("tr_prio", () => tr.Priority, v => { int n = (int)MathF.Round(v); n = Math.Clamp(n, -100, 100); if (n != tr.Priority) { tr.Priority = n; MarkDirty(); } }, 0.2f, -100f, 100f, "0").Position(x + 90f, y).Size(70f, 26f); y += 34f;
        Eui.ButtonAt(ui, "tr_delete", new RectF(x, y, w, 28f), "Delete Transition", () => { layer.Transitions.Remove(tr); _selectedTransitionId = -1; MarkDirty(); }, ButtonVariant.Default, "trash"); y += 34f;
    }

    private void RenameParameter(AnimatorParameterData p, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        string old = p.Name; string sanitized = PathUtil.SanitizeIdentifier(raw);
        if (sanitized == old) return;
        if (_controller.Parameters.Any(q => q != p && string.Equals(q.Name, sanitized, StringComparison.OrdinalIgnoreCase))) return;
        foreach (var l in _controller.Layers) foreach (var tr in l.Transitions) foreach (var cond in tr.Conditions) if (cond.Parameter == old) cond.Parameter = sanitized;
        p.Name = sanitized; _selectedParam = sanitized; MarkDirty();
    }

    private void DrawParamInspector(PaperUi ui, float x, ref float y, float w, AnimatorParameterData p)
    {
        var t = ui.Theme;
        ui.TextAt("anim.param.title", "PARAMETER", x, y, w, t.TextDim, 11.5f, true); y += 22f;
        ui.TextAt("ap_name_lbl", "Name", x, y + 5f, 64f, t.TextDim, 13f);
        ui.TextField("ap_name", () => p.Name, _ => { }, "name", true, false, 0f, s => RenameParameter(p, s)).Position(x + 66f, y).Size(w - 66f, 27f); y += 32f;
        ui.TextAt("ap_type_lbl", "Type", x, y + 5f, 64f, t.TextDim, 13f);
        ui.TextAt("ap_type_val", p.Type.ToString(), x + 66f, y + 5f, w - 66f, t.Accent, 13f, true, true); y += 30f;
        switch (p.Type)
        {
            case AnimatorParameterType.Float:
                ui.TextAt("ap_f_lbl", "Default", x, y + 5f, 64f, t.TextDim, 13f);
                ui.NumericField("ap_f", () => p.FloatDefault, v => { if (MathF.Abs(v - p.FloatDefault) > 1e-6f) { p.FloatDefault = v; MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 66f, y).Size(w - 66f, 27f);
                y += 34f; break;
            case AnimatorParameterType.Int:
                ui.TextAt("ap_i_lbl", "Default", x, y + 5f, 64f, t.TextDim, 13f);
                ui.NumericField("ap_i", () => p.IntDefault, v => { int n = (int)MathF.Round(v); if (n != p.IntDefault) { p.IntDefault = n; MarkDirty(); } }, 0.2f, -1e9f, 1e9f, "0").Position(x + 66f, y).Size(w - 66f, 27f);
                y += 34f; break;
            case AnimatorParameterType.Bool:
                {
                    bool bv = p.BoolDefault;
                    ui.Checkbox("ap_b", () => bv, v => { if (v != p.BoolDefault) { p.BoolDefault = v; MarkDirty(); } }, "Default: " + (bv ? "true" : "false")).Position(x, y).Height(24f);
                    y += 30f; break;
                }
            case AnimatorParameterType.Trigger:
                y += Paragraph(ui, "ap_trigger_note", "Triggers reset automatically when consumed by a transition.", x, y, w, t.TextDim, 12.5f) + 12f; break;
        }
        y += 6f;
        Eui.ButtonAt(ui, "ap_del", new RectF(x, y, w, 28f), "Delete Parameter", () => { RemoveParameter(p); MarkDirty(); }, ButtonVariant.Default, "trash"); y += 34f;
    }
}

internal static class AnimatorDataExtensions
{
    public static AnimatorLayerData BaseLayerAt(this AnimatorControllerData c, int index) => c.Layers[Math.Clamp(index, 0, Math.Max(0, c.Layers.Count - 1))];
}
