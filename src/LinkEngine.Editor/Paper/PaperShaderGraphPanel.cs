using Color4 = LinkEngine.UI.Core.UiColor;
using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Paper Shader Graph editor: toolbar (save, compile status, add node, fit, code), blackboard with properties and pass
/// configuration, node-graph canvas (pan/zoom, node drag, port linking, context menus) painted via a Draw callback, a
/// context inspector and a collapsible generated-GLSL panel.
/// </summary>
public sealed class PaperShaderGraphPanel
{
    private readonly EditorApplication _app;
    public AssetRef CurrentGraph { get; private set; }
    private ShaderGraphData _graph;
    private readonly PaperGraphView _view = new();
    private bool _needFit = true;
    private bool _dirty; private double _dirtyTime;
    private bool _showCode; private int _codePass = 0;
    private float _bbScroll, _inspScroll, _codeScroll;
    // selection
    private int _selectedNodeId = -1; private int _selectedLink = -1; private string _selectedProp;
    // node drag
    private int _dragNodeId = -1; private Vector2 _dragOffset; private bool _dragMoved;
    // link drag
    private bool _linking; private int _linkNodeId = -1; private string _linkPort = ""; private bool _linkFromOutput;
    private List<string> _glErrors = new();

    private RectF _rect;
    private float _inspWorldX, _inspWorldY;
    private readonly EditorMenu _ctxMenu = new() { PopupId = "sg.ctx.popup", BackdropId = "sg.ctx.backdrop" };
    private readonly EditorMenu _addPropMenu = new() { PopupId = "sg.addprop.popup", BackdropId = "sg.addprop.backdrop" };
    private readonly PaperColorPickerPopup _colorPicker = new();
    private RectF _colorAnchorWorld;
    private readonly PaperAssetPickerPopup _assetPicker = new();
    private bool _addNodeOpen; private float _addNodeX, _addNodeY; private Vector2 _addNodeGraphPos;
    private string _addNodeSearch = ""; private float _addNodeScroll;
    private Vector2 _pendingAddGraphPos; private float _pendingAddPopupX, _pendingAddPopupY;

    private struct NodeLayout { public float W, H; public Vector2[] In, Out; }
    private struct PortHit { public int NodeId; public string Port; public bool IsOutput; }

    public PaperShaderGraphPanel(EditorApplication app) { _app = app; }

    // ================================================================ opening / saving
    public void OpenFirstAvailable()
    {
        var a = _app.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.ShaderGraph && x.Name.Equals("StandardPBR", StringComparison.OrdinalIgnoreCase)) ?? _app.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.ShaderGraph);
        if (a != null) OpenGraph(new AssetRef(a.Guid));
    }

    public void OpenGraph(AssetRef r)
    {
        if (r.IsEmpty) return;
        if (_dirty && !CurrentGraph.IsEmpty) SaveGraph();
        var g = _app.Db.LoadShaderGraph(r);
        if (g == null) { _app.State.Hint("Failed to load shader graph"); return; }
        CurrentGraph = r; _graph = g;
        _selectedNodeId = -1; _selectedLink = -1; _selectedProp = null; _linking = false; _dirty = false; _needFit = true;
        _colorPicker.Close(); _assetPicker.Close(); _addNodeOpen = false; _ctxMenu.Close(); _addPropMenu.Close();
        _view.Zoom = 0.9f;
        _app.State.ActiveGraphAsset = r.Guid;
        var ws = _app.State.PaperWorkspace;
        ws.OpenPanel("shadergraph", "center"); ws.ActivatePanel("shadergraph");
        CompileStatus();
        _app.State.Hint($"Opened shader graph '{g.Name}'");
    }

    private void MarkDirty() { _dirty = true; _dirtyTime = EngineTime.TotalTime; }

    private void CompileStatus()
    {
        _glErrors = new List<string>();
        if (_graph == null) return;
        _graph.EnsureSurfaceDefaults();
        try { _app.Resources.Shaders.ValidateWithGl(_graph, out var errs); _glErrors = errs ?? new List<string>(); }
        catch (Exception ex) { _glErrors = new List<string> { ex.Message }; }
    }

    private void SaveGraph()
    {
        if (_graph == null || CurrentGraph.IsEmpty) return;
        var errs = _graph.Nodes.Where(n => !ShaderNodeRegistry.All.Any(d => d.Type == n.Type)).Select(n => n.Type).ToList();
        _app.Db.SaveShaderGraph(CurrentGraph.Guid, _graph);
        _dirty = false;
        CompileStatus();
    }

    // ================================================================ layout helpers
    private static ShaderPortType PortType(ShaderNode node, string port, bool isOutput)
    {
        var def = ShaderNodeRegistry.Get(node.Type); if (def == null) return ShaderPortType.Any;
        var p = (isOutput ? def.Outputs : def.Inputs).FirstOrDefault(x => x.Name == port); return p?.Type ?? ShaderPortType.Any;
    }

    private NodeLayout Layout(ShaderNode node)
    {
        var def = ShaderNodeRegistry.Get(node.Type);
        int ni = def?.Inputs.Length ?? 0, no = def?.Outputs.Length ?? 0;
        float w = node.Type == "Master.Surface" ? 224f : (node.Type == "Master.Vertex" ? 204f : 188f);
        if (node.Type is "Property.Float" or "Property.Color" or "Property.Vector2" or "Property.Vector3" or "Texture.Sample") w = 200f;
        int rows = Math.Max(1, Math.Max(ni, no)); float h = 30f + rows * 22f + 10f;
        if (node.Type == "Master.Surface") h += 38f; else if (node.Type == "Texture.Sample") h += 8f; else if (node.Type.StartsWith("Property.")) h += 8f;
        var l = new NodeLayout { W = w, H = h, In = new Vector2[ni], Out = new Vector2[no] };
        for (int i = 0; i < ni; i++) l.In[i] = new Vector2(node.X, node.Y + 30f + i * 22f + 11f);
        for (int i = 0; i < no; i++) l.Out[i] = new Vector2(node.X + w, node.Y + 30f + i * 22f + 11f);
        return l;
    }

    private static Color4 PortColor(ShaderPortType type) => type switch
    {
        ShaderPortType.Float or ShaderPortType.Any => Color4.FromHex("#B8C4D6"), ShaderPortType.Vec2 => Color4.FromHex("#6FD08C"), ShaderPortType.Vec3 => Color4.FromHex("#F0B44C"), ShaderPortType.Vec4 => Color4.FromHex("#E883B0"), _ => Color4.FromHex("#8C9BAE")
    };
    private static string PortTypeName(ShaderPortType type) => type switch { ShaderPortType.Any => "any", ShaderPortType.Float => "float", ShaderPortType.Vec2 => "vec2", ShaderPortType.Vec3 => "vec3", ShaderPortType.Vec4 => "vec4", _ => "tex" };
    private static bool IsNumeric(ShaderPortType t) => t is ShaderPortType.Any or ShaderPortType.Float or ShaderPortType.Vec2 or ShaderPortType.Vec3 or ShaderPortType.Vec4;
    private static string PropertyTypeName(ShaderPropertyType t) => t switch { ShaderPropertyType.Float => "Float", ShaderPropertyType.Color => "Color", ShaderPropertyType.Vector2 => "Vector2", ShaderPropertyType.Vector3 => "Vector3", _ => "Texture2D" };
    private static string NodePropertyKind(ShaderPropertyType t) => t switch { ShaderPropertyType.Float => "Property.Float", ShaderPropertyType.Color => "Property.Color", ShaderPropertyType.Vector2 => "Property.Vector2", ShaderPropertyType.Vector3 => "Property.Vector3", _ => "Texture.Sample" };

    private string NodeTitle(ShaderNode node)
    {
        var def = ShaderNodeRegistry.Get(node.Type);
        if (def == null) return node.Type;
        if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample")
        {
            if (_graph.FindProperty(node.PropertyName) is { } p) return (node.Type == "Texture.Sample" ? "Sample: " : "") + p.Name;
            return (node.Type == "Texture.Sample" ? "Sample: " : "") + "<missing property>";
        }
        if (node.Type == "Const.Float") return $"Float  {node.FloatValue:0.###}";
        if (node.Type == "Const.Vector3") return $"Vector3 ({node.Vector3Value.X:0.#}, {node.Vector3Value.Y:0.#}, {node.Vector3Value.Z:0.#})";
        if (node.Type == "Const.Vector2") return $"Vector2 ({node.Vector2Value.X:0.#}, {node.Vector2Value.Y:0.#})";
        if (node.Type == "Master.Surface") return "Surface Master";
        return def.Title;
    }

    // ================================================================ build
    public void Build(PaperUi ui)
    {
        var t = ui.Theme;
        var root = ui.Box("sg.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) { }
            else if (_graph == null)
            {
                float cy = H * 0.36f;
                ui.IconAt("sg.empty.icon", "shader", W * 0.5f - 26f, cy - 30f, 52f, t.TextDim.WithAlpha(0.6f));
                ui.TextAt("sg.empty.title", "Shader Graph Editor", 0f, cy + 34f, W, t.TextDim, t.HeaderFontSize, true, false, 1);
                ui.TextAt("sg.empty.sub", "Double-click a .lgraph asset in the Project panel, or open the first available graph.", 0f, cy + 64f, W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
                Eui.ButtonAt(ui, "sg_open_first", new RectF(W * 0.5f - 90f, cy + 96f, 180f, 32f), "Open Shader Graph", OpenFirstAvailable, ButtonVariant.Primary, "shader");
            }
            else
            {
                // auto-save when idle (debounced)
                if (_dirty && !ui.LeftDown && !ui.IsEditing && !_view.IsPanning && EngineTime.TotalTime - _dirtyTime > 0.35) SaveGraph();
                const float tbh = 39f;
                BuildToolbar(ui, W);
                float leftW = MathF.Min(226f, W * 0.24f), rightW = MathF.Min(250f, W * 0.26f);
                float codeH = _showCode ? Math.Clamp(H * 0.22f, 120f, 190f) : 0f;
                var left = new RectF(0, tbh, leftW, MathF.Max(1f, H - tbh));
                var right = new RectF(W - rightW, tbh, rightW, MathF.Max(1f, H - tbh));
                var canvas = new RectF(leftW, tbh, MathF.Max(60f, W - leftW - rightW), MathF.Max(1f, H - tbh - codeH));
                var code = new RectF(canvas.X, canvas.Y + canvas.H, canvas.W, codeH);
                BuildBlackboard(ui, left, H - tbh);
                BuildCanvasElement(ui, canvas);
                BuildInspector(ui, right, tbh, H - tbh);
                if (_showCode) BuildCodePanel(ui, code);
            }
        }
        _ctxMenu.Build(ui);
        _addPropMenu.Build(ui);
        BuildAddNodePopup(ui);
        _assetPicker.Build(ui);
        _colorPicker.Build(ui, _colorAnchorWorld);
    }

    private static float Paragraph(PaperUi ui, string id, string text, float x, float y, float w, UiColor color, float fontSize = 0f)
    {
        float fs = fontSize <= 0f ? ui.Theme.SmallFontSize : fontSize;
        ui.Box(id).Position(x, y).Width(MathF.Max(10f, w)).Text(text).FontSize(fs).TextColor(color).TextWrap(true).IsNotInteractable();
        float tw = ui.TextWidth(text, fs);
        int lines = Math.Max(1, (int)MathF.Ceiling(tw / MathF.Max(10f, w)));
        return lines * ui.FontLineHeight(fs) + 3f;
    }

    // ================================================================ toolbar
    private void BuildToolbar(PaperUi ui, float W)
    {
        var t = ui.Theme;
        const float tbh = 39f;
        ui.Box("sg.toolbar").Position(0, 0).Size(W, tbh).BackgroundColor(t.PanelAlt)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).IsNotInteractable();
        float y = 0f, cy = tbh * 0.5f, x = 8f;
        Eui.ButtonAt(ui, "sg_save", new RectF(x, cy - 13f, 88f, 27f), "Save", SaveGraph, _dirty ? ButtonVariant.Primary : ButtonVariant.Default, "save"); x += 94f;

        bool ok = _glErrors.Count == 0 && _dirty == false;
        int errCount = _glErrors.Count(g => !g.Contains("warning]"));
        string status = _dirty ? "Unsaved…" : (errCount == 0 ? "Compiled · GLSL 450" : $"{errCount} compile error(s)");
        Color4 scol = _dirty ? t.Warning : (errCount == 0 ? t.Success : t.Danger);
        float pw = ui.TextWidth(status, 12f, true) + 28f;
        var pill = ui.Box("sg.status").Position(x, cy - 12f).Size(pw, 24f).Rounded(12f).BackgroundColor(scol.WithAlpha(0.14f)).IsNotInteractable()
            .Draw((dl, r) => { Canvas.Circle(dl, r.X + 11f, r.Center.Y, 3.5f, scol); Canvas.Label(ui, status, r.X + 19f, Canvas.CenterY(ui, r.Center.Y, 12f, true), r.W - 24f, scol, 12f, true); });
        if (errCount > 0) pill.Tooltip(string.Join(" | ", _glErrors.Take(8)));
        x += pw + 8f;
        if (errCount > 0)
        {
            Eui.ButtonAt(ui, "sg_show_err", new RectF(x, cy - 12f, 76f, 24f), _showCode ? "Hide Code" : "Show Code", () => _showCode = !_showCode, _showCode ? ButtonVariant.Primary : ButtonVariant.Default);
            x += 82f;
        }
        var addRect = new RectF(x, cy - 13f, 98f, 27f);
        Eui.ButtonAt(ui, "sg_add", addRect, "Add Node", () =>
        {
            OpenAddNodePopup(_rect.X + addRect.X, _rect.Y + addRect.Bottom + 2f, _view.ScreenToGraph(new Vector2(160f, 120f)));
        }, ButtonVariant.Default, "plus");
        x += 104f;
        Eui.ButtonAt(ui, "sg_fit", new RectF(x, cy - 13f, 64f, 27f), "Fit", () => _needFit = true, ButtonVariant.Default, "locate"); x += 70f;
        ui.TextAt("sg.zoom", $"{_view.Zoom * 100f:F0}%", x, cy - 9f, 44f, t.TextDim, 12.5f, false, true); x += 48f;
        Eui.ButtonAt(ui, "sg_code", new RectF(x, cy - 13f, 76f, 27f), "Code", () => _showCode = !_showCode, _showCode ? ButtonVariant.Primary : ButtonVariant.Default, "script");
        float infoW = MathF.Max(60f, W - x - 8f);
        ui.TextAt("sg.info", $"{_graph.Name} · {_graph.Properties.Count} props · {_graph.Nodes.Count} nodes · {_graph.Links.Count} links", W - infoW - 8f, cy - 8f, infoW, t.TextDim, 11f, false, true, 2);
        _ = y;
    }

    // ================================================================ blackboard (properties + passes)
    private void BuildBlackboard(PaperUi ui, RectF rect, float bodyH)
    {
        var t = ui.Theme; var g = _graph;
        var scroll = ui.Column("sg_bb").Name("sg_bb").Position(rect.X, rect.Y).Size(MathF.Max(10f, rect.W - 1f), MathF.Max(10f, bodyH))
            .Clip().BackgroundColor(t.PanelAlt).Scrollable(() => _bbScroll, v => _bbScroll = v, 42f);
        scroll.DrawForeground((dl, r) => dl.DrawRect(r.Right - 1f, r.Y, 1f, r.H, t.Border));
        using (scroll.Enter())
        {
            float x = 10f, w = MathF.Max(60f, rect.W - 22f);
            float y = 10f;
            ui.TextAt("sg.props.title", "PROPERTIES", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20f;
            ui.Box("sg.props.rule").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 8f;
            var props = g.Properties.ToList();
            for (int pi = 0; pi < props.Count; pi++)
            {
                var p = props[pi];
                bool sel = _selectedProp == p.Name;
                Color4 dot = p.Type switch { ShaderPropertyType.Float => Color4.FromHex("#B8C4D6"), ShaderPropertyType.Color => p.ColorDefault.ToUi(), ShaderPropertyType.Vector2 => Color4.FromHex("#6FD08C"), ShaderPropertyType.Vector3 => Color4.FromHex("#F0B44C"), _ => Color4.FromHex("#8C9BAE") };
                string pname = p.Name; string ptype = PropertyTypeName(p.Type);
                var row = ui.Box("sg.prop.row", pi).Position(x, y).Size(w, 28f).Rounded(5f)
                    .BackgroundColor(sel ? t.Selection : UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.08f);
                row.Hovered.BackgroundColor(sel ? t.Selection : t.Hover).End();
                row.OnClick(() => { _selectedProp = pname; _selectedNodeId = -1; _selectedLink = -1; _inspScroll = 0; });
                row.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    Canvas.Circle(dl, r.X + 11f, r.Center.Y, 4.5f, dot);
                    Canvas.Label(ui, pname, r.X + 22f, Canvas.CenterY(ui, r.Center.Y), r.W - 60f, t.Text, 13f, sel);
                    Canvas.Label(ui, ptype, r.X, Canvas.CenterY(ui, r.Center.Y), r.W - 6f, t.TextDim, 11f, false, false, 2);
                    dl.PopClip();
                });
                y += 30f;
            }
            if (g.Properties.Count == 0) { ui.TextAt("sg.props.empty", "No properties yet.", x, y, w, t.TextDisabled, t.SmallFontSize + 1f); y += 22f; }
            y += 2f;
            var addRect = new RectF(x, y, w, 27f);
            Eui.ButtonAt(ui, "sg_addprop", addRect, "Add Property", () =>
            {
                float ax = _rect.X + rect.X + 1f + addRect.X, ay = _rect.Y + rect.Y + addRect.Bottom + 2f - _bbScroll;
                _addPropMenu.Open(ax, ay, new List<MenuItemDef>
                {
                    new("Float", () => AddProperty(ShaderPropertyType.Float)),
                    new("Color (Vec4)", () => AddProperty(ShaderPropertyType.Color)),
                    new("Vector2", () => AddProperty(ShaderPropertyType.Vector2)),
                    new("Vector3", () => AddProperty(ShaderPropertyType.Vector3)),
                    new("Texture2D", () => AddProperty(ShaderPropertyType.Texture2D)),
                }, 190f);
            }, ButtonVariant.Default, "plus");
            y += 40f;

            // ---- pass configuration (surface master)
            var surf = g.SurfaceNode;
            ui.TextAt("sg.pass.title", "PASS CONFIGURATION", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20f;
            ui.Box("sg.pass.rule").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 8f;
            if (surf != null)
            {
                ui.TextAt("sg_domain_lbl", "Domain", x, ui.CenterY(y + 13f), 58f, t.TextDim, 12.5f);
                var domains = new[] { "Opaque (PBR)", "Transparent (PBR)", "Unlit" };
                ui.Dropdown("sg_domain", () => (int)surf.Domain, i => { surf.Domain = (ShaderDomain)i; surf.Passes = SurfPassesFor(surf.Domain, surf.Passes); MarkDirty(); }, domains).Position(x + 60f, y).Size(w - 60f, 27f);
                y += 32f;
                ui.TextAt("sg_cull_lbl", "Culling", x, ui.CenterY(y + 13f), 58f, t.TextDim, 12.5f);
                var culls = new[] { "Back", "Front", "Off (Two-sided)" };
                ui.Dropdown("sg_cull", () => (int)surf.CullMode, i => { surf.CullMode = (CullMode)i; MarkDirty(); }, culls).Position(x + 60f, y).Size(w - 60f, 27f);
                y += 34f;
                string colorPass = surf.Domain switch { ShaderDomain.Opaque => "Forward+ Opaque", ShaderDomain.Transparent => "Forward+ Transparent", _ => "Forward+ Unlit" };
                ui.TextAt("sg.colorpass_lbl", "Color pass", x, y + 4f, w, t.TextDim, 12f); y += 18f;
                ui.Box("sg.colorpass").Position(x, y).Size(w, 26f).Rounded(5f).BackgroundColor(t.AccentSoft).IsNotInteractable()
                    .Draw((dl, r) => { Canvas.Circle(dl, r.X + 12f, r.Center.Y, 3.5f, t.Accent); Canvas.Label(ui, colorPass + "  (always generated)", r.X + 22f, Canvas.CenterY(ui, r.Center.Y), r.W - 28f, t.Accent, 12.5f, true); });
                y += 31f;
                ui.Checkbox("sg_pass_shadow", () => surf.Passes.HasFlag(ShaderPassFlags.ShadowCaster), v => { SetFlag(surf, ShaderPassFlags.ShadowCaster, v); MarkDirty(); }, "Shadow Caster pass").Position(x, y).Height(24f); y += 26f;
                ui.Checkbox("sg_pass_depth", () => surf.Passes.HasFlag(ShaderPassFlags.DepthPrepass), v => { SetFlag(surf, ShaderPassFlags.DepthPrepass, v); MarkDirty(); }, "Depth Prepass pass").Position(x, y).Height(24f); y += 28f;
                ui.Checkbox("sg_clip", () => surf.UseAlphaClip, v => { if (v != surf.UseAlphaClip) { surf.UseAlphaClip = v; MarkDirty(); } }, "Alpha Clip (opaque)", surf.Domain == ShaderDomain.Opaque).Position(x, y).Height(24f); y += 28f;
                if (surf.UseAlphaClip)
                {
                    ui.TextAt("sg_cutoff_lbl", "Cutoff", x, ui.CenterY(y + 13f), 52f, t.TextDim, 12.5f);
                    float cut = surf.AlphaCutoff;
                    ui.Slider("sg_cutoff", () => cut, v => { if (MathF.Abs(v - surf.AlphaCutoff) > 0.002f) { surf.AlphaCutoff = v; MarkDirty(); } }, 0f, 1f, "0.00").Position(x + 54f, y).Size(w - 54f, 26f);
                    y += 30f;
                }
                y += Paragraph(ui, "sg.pass.note", "Passes are compiled to GLSL 4.50 and used by the Forward+ pipeline (Opaque/Transparent/Shadow/Depth).", x, y, w, t.TextDisabled, 11.5f) + 8f;
            }
            else y += Paragraph(ui, "sg.pass.missing", "Surface Master is missing. Add one from Add Node > Master.", x, y, w, t.Danger, 12.5f) + 4f;
            float contentH = MathF.Max(bodyH + 20f, y - 10f + 24f);
            ui.Box("sg_bb.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
        }
    }

    private static void SetFlag(ShaderNode surf, ShaderPassFlags flag, bool on) { if (on) surf.Passes |= flag; else surf.Passes &= ~flag; }

    private static ShaderPassFlags SurfPassesFor(ShaderDomain d, ShaderPassFlags cur)
    {
        cur &= ~(ShaderPassFlags.Opaque | ShaderPassFlags.Transparent);
        if (d == ShaderDomain.Transparent) cur |= ShaderPassFlags.Transparent; else cur |= ShaderPassFlags.Opaque;
        return cur;
    }

    private ShaderNode FindPropertyNode(ShaderProperty p) => _graph.Nodes.FirstOrDefault(n => (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample") && n.PropertyName == p.Name);

    // ================================================================ properties / nodes management
    private void AddProperty(ShaderPropertyType type)
    {
        string baseName = type switch { ShaderPropertyType.Float => "float", ShaderPropertyType.Color => "color", ShaderPropertyType.Vector2 => "vector2", ShaderPropertyType.Vector3 => "vector3", _ => "texture" };
        string name = baseName; int k = 1; while (_graph.FindProperty(name) != null) name = baseName + (++k);
        var p = new ShaderProperty { Name = name, DisplayName = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name), Type = type, FloatDefault = 0.5f, ColorDefault = Color4.White.ToEngine(), Vector2Default = new Vector2(0.5f), Vector3Default = new Vector3(0.5f), SRGB = type == ShaderPropertyType.Texture2D };
        if (type == ShaderPropertyType.Texture2D) p.SRGB = true;
        _graph.Properties.Add(p); _selectedProp = name; _selectedNodeId = -1; MarkDirty(); _app.State.Hint($"Added {type} property '{name}'");
    }

    private ShaderNode CreateNodeAt(string type, Vector2 graphPos, bool registerUndo = false)
    {
        var def = ShaderNodeRegistry.Get(type); if (def == null) return null;
        if (type == "Master.Surface" && _graph.SurfaceNode != null) { _app.State.Hint("A Surface Master already exists"); return null; }
        if (type == "Master.Vertex" && _graph.VertexNode != null) { _app.State.Hint("A Vertex Master already exists"); return null; }
        var n = _graph.AddNode(type, MathF.Round(graphPos.X / 8f) * 8f, MathF.Round(graphPos.Y / 8f) * 8f);
        if (type.StartsWith("Property.") || type == "Texture.Sample")
        {
            ShaderPropertyType want = type switch { "Property.Float" => ShaderPropertyType.Float, "Property.Color" => ShaderPropertyType.Color, "Property.Vector2" => ShaderPropertyType.Vector2, "Property.Vector3" => ShaderPropertyType.Vector3, _ => ShaderPropertyType.Texture2D };
            var p = _graph.Properties.FirstOrDefault(x => x.Type == want);
            if (p == null)
            {
                string baseName = type == "Texture.Sample" ? "texture" : want.ToString().ToLowerInvariant(); string name = baseName; int k = 1; while (_graph.FindProperty(name) != null) name = baseName + (++k);
                p = new ShaderProperty { Name = name, DisplayName = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name), Type = want, FloatDefault = 0.5f, ColorDefault = Color4.White.ToEngine(), Vector3Default = new Vector3(0.5f), Vector2Default = new Vector2(0.5f), SRGB = true };
                _graph.Properties.Add(p);
            }
            n.PropertyName = p.Name;
        }
        if (type == "Master.Surface") { n.Domain = ShaderDomain.Opaque; n.Passes = ShaderPassFlags.Opaque | ShaderPassFlags.ShadowCaster | ShaderPassFlags.DepthPrepass; }
        MarkDirty(); return n;
    }

    private void DeleteSelected()
    {
        if (_selectedLink >= 0 && _selectedLink < _graph.Links.Count) { _graph.Links.RemoveAt(_selectedLink); _selectedLink = -1; MarkDirty(); return; }
        if (_selectedNodeId >= 0)
        {
            var n = _graph.FindNode(_selectedNodeId); if (n == null) return; var def = ShaderNodeRegistry.Get(n.Type);
            if (def != null && !def.Deletable) { _app.State.Hint("Master nodes cannot be deleted"); return; }
            _graph.Links.RemoveAll(l => l.FromNode == _selectedNodeId || l.ToNode == _selectedNodeId);
            _graph.Nodes.Remove(n); _selectedNodeId = -1; MarkDirty();
        }
    }

    // ================================================================ canvas element + draw callback
    private void BuildCanvasElement(PaperUi ui, RectF canvas)
    {
        var el = ui.Box("sg.canvas").Name("sg.canvas").Position(canvas.X, canvas.Y).Size(canvas.W, canvas.H).Clip();
        int cid = el.ElementId;
        el.Draw((dl, r) => DrawCanvas(ui, r, cid));
    }

    private void DrawCanvas(PaperUi ui, RectF canvas, int canvasId)
    {
        var app = _app; var t = ui.Theme; var dl = ui.DrawList; var g = _graph;
        // background + grid
        Canvas.Rect(dl, canvas.X, canvas.Y, canvas.W, canvas.H, t.NodeCanvasBg);
        dl.PushClip(canvas);
        DrawGrid(ui, canvas);
        if (_needFit && canvas.W > 40 && canvas.H > 40)
        {
            float minX = g.Nodes.Count > 0 ? g.Nodes.Min(n => n.X) : 0, minY = g.Nodes.Count > 0 ? g.Nodes.Min(n => n.Y) : 0;
            float maxX = g.Nodes.Count > 0 ? g.Nodes.Max(n => n.X + Layout(n).W) : 400, maxY = g.Nodes.Count > 0 ? g.Nodes.Max(n => n.Y + Layout(n).H) : 300;
            _view.Fit(canvas, minX, minY, maxX, maxY, 56f); _needFit = false;
        }
        var input = new CanvasInput(ui);
        bool hovered = canvas.Contains(input.Mouse) && !ui.HasBackdrop && ui.IsElementHovered(canvasId) && !ui.IsEditing;
        bool panning = _view.HandleInput(input, ui.IsEditing, ui.HasBackdrop, canvas, hovered);
        Vector2 mouseG = _view.ScreenToGraph(input.Mouse - canvas.TopLeft);
        // ---------- input (before drawing so drags feel immediate)
        if (!panning && !_view.ContextMenuRequested && hovered && !ui.IsEditing)
        {
            if (input.KeyPressed(Key.Delete) || input.KeyPressed(Key.Backspace)) DeleteSelected();
            if (input.LeftPressed)
            {
                var ph = FindPortAt(canvas, input.Mouse, ignoreId: -1);
                if (ph.NodeId >= 0)
                {
                    if (ph.IsOutput) { _linking = true; _linkNodeId = ph.NodeId; _linkPort = ph.Port; _linkFromOutput = true; _selectedLink = -1; }
                    else
                    {
                        int existing = g.Links.FindIndex(l => l.ToNode == ph.NodeId && l.ToPort == ph.Port);
                        if (existing >= 0) { var l = g.Links[existing]; g.Links.RemoveAt(existing); _linking = true; _linkNodeId = l.FromNode; _linkPort = l.FromPort; _linkFromOutput = true; MarkDirty(); }
                        else { _linking = true; _linkNodeId = ph.NodeId; _linkPort = ph.Port; _linkFromOutput = false; }
                        _selectedLink = -1;
                    }
                }
                else
                {
                    int lnk = FindLinkAt(canvas, input.Mouse);
                    var nh = FindNodeAt(canvas, input.Mouse);
                    if (nh == null && lnk >= 0) { _selectedLink = lnk; _selectedNodeId = -1; _selectedProp = null; }
                    else if (nh != null)
                    {
                        _selectedNodeId = nh.Id; _selectedLink = -1; _selectedProp = null;
                        // bring to front for clean overlap
                        g.Nodes.Remove(nh); g.Nodes.Add(nh);
                        _dragNodeId = nh.Id; _dragOffset = mouseG - new Vector2(nh.X, nh.Y); _dragMoved = false;
                    }
                    else { _selectedNodeId = -1; _selectedLink = -1; _selectedProp = null; }
                }
            }
            if (_dragNodeId >= 0)
            {
                var dn = g.FindNode(_dragNodeId);
                if (dn == null || !input.LeftDown) { if (_dragMoved && dn != null) { dn.X = MathF.Round(dn.X / 4f) * 4f; dn.Y = MathF.Round(dn.Y / 4f) * 4f; MarkDirty(); } _dragNodeId = -1; }
                else { var np = mouseG - _dragOffset; dn.X = np.X; dn.Y = np.Y; _dragMoved = true; MarkDirty(); }
            }
            if (_linking)
            {
                if (!input.LeftDown)
                {
                    var target = FindPortAt(canvas, input.Mouse, _linkNodeId);
                    if (target.NodeId >= 0 && target.IsOutput != _linkFromOutput)
                    {
                        int outNode = _linkFromOutput ? _linkNodeId : target.NodeId; string outPort = _linkFromOutput ? _linkPort : target.Port;
                        int inNode = _linkFromOutput ? target.NodeId : _linkNodeId; string inPort = _linkFromOutput ? target.Port : _linkPort;
                        if (CanConnect(outNode, outPort, inNode, inPort)) { g.Connect(outNode, outPort, inNode, inPort); MarkDirty(); }
                        else app.State.Hint("Incompatible ports: " + PortTypeName(PortType(g.FindNode(outNode), outPort, true)) + " → " + PortTypeName(PortType(g.FindNode(inNode), inPort, false)));
                    }
                    _linking = false; _linkNodeId = -1;
                }
            }
        }
        // ---------- draw links
        foreach (var l in g.Links.ToList()) DrawLink(ui, canvas, l, selected: g.Links.IndexOf(l) == _selectedLink, activeColor: null);
        // in-progress link
        if (_linking)
        {
            var srcNode = g.FindNode(_linkNodeId); if (srcNode != null)
            {
                var lay = Layout(srcNode); Vector2 graphPos;
                if (_linkFromOutput) { int idx = ShaderNodeRegistry.Get(srcNode.Type)?.Outputs.ToList().FindIndex(p => p.Name == _linkPort) ?? 0; graphPos = lay.Out[Math.Max(0, idx)]; }
                else { int idx = ShaderNodeRegistry.Get(srcNode.Type)?.Inputs.ToList().FindIndex(p => p.Name == _linkPort) ?? 0; graphPos = lay.In[Math.Max(0, idx)]; }
                var from = canvas.TopLeft + _view.GraphToScreen(graphPos);
                Color4 lc = _linkFromOutput ? PortColor(PortType(srcNode, _linkPort, true)) : Color4.FromHex("#FFD866");
                DrawBezierSegments(ui, from, input.Mouse, lc, 2.2f, true);
                // port compatibility ring on hovered target
                var target = FindPortAt(canvas, input.Mouse, _linkNodeId);
                if (target.NodeId >= 0 && target.IsOutput != _linkFromOutput)
                {
                    bool ok = _linkFromOutput ? CanConnect(_linkNodeId, _linkPort, target.NodeId, target.Port) : CanConnect(target.NodeId, target.Port, _linkNodeId, _linkPort);
                    var tpos = PortScreenPos(canvas, target); Canvas.Circle(dl, tpos.X, tpos.Y, 9f, (ok ? Color4.FromHex("#55E08A") : Color4.FromHex("#E5534B")).WithAlpha(0.45f));
                }
            }
        }
        // ---------- draw nodes (nodes list order: later = topmost)
        foreach (var node in g.Nodes) DrawNode(ui, canvas, node);
        // ---------- overlays: compatibility ports while linking, help pill
        if (_linking)
        {
            foreach (var node in g.Nodes)
            {
                var def = ShaderNodeRegistry.Get(node.Type); if (def == null) continue; var lay = Layout(node);
                if (_linkFromOutput)
                {
                    for (int i = 0; i < def.Inputs.Length; i++) { bool ok = CanConnect(_linkNodeId, _linkPort, node.Id, def.Inputs[i].Name); var sp = canvas.TopLeft + _view.GraphToScreen(lay.In[i]); dl.DrawStroke(sp.X - 7, sp.Y - 7, 14, 14, (ok ? Color4.FromHex("#55E08A") : Color4.FromHex("#E5534B")).WithAlpha(0.85f), 1.8f, 7f); }
                }
                else
                {
                    for (int i = 0; i < def.Outputs.Length; i++) { bool ok = CanConnect(node.Id, def.Outputs[i].Name, _linkNodeId, _linkPort); var sp = canvas.TopLeft + _view.GraphToScreen(lay.Out[i]); dl.DrawStroke(sp.X - 7, sp.Y - 7, 14, 14, (ok ? Color4.FromHex("#55E08A") : Color4.FromHex("#E5534B")).WithAlpha(0.85f), 1.8f, 7f); }
                }
            }
        }
        DrawCanvasHelp(ui, canvas);
        dl.PopClip();

        // ---------- context menu
        if (_view.ContextMenuRequested)
        {
            var items = new List<MenuItemDef>();
            var underNode = FindNodeAt(canvas, input.Mouse);
            if (underNode != null)
            {
                _selectedNodeId = underNode.Id; _selectedLink = -1; _selectedProp = null;
                var def = ShaderNodeRegistry.Get(underNode.Type);
                if (def != null && def.Deletable) items.Add(new MenuItemDef("Delete Node", DeleteSelected, "Del", "trash"));
                items.Add(new MenuItemDef("Disconnect Inputs", () => { g.Links.RemoveAll(l => l.ToNode == underNode.Id); MarkDirty(); }, null, "close"));
                items.Add(new MenuItemDef("Disconnect Outputs", () => { g.Links.RemoveAll(l => l.FromNode == underNode.Id); MarkDirty(); }, null, "close"));
            }
            else
            {
                int lnk = FindLinkAt(canvas, input.Mouse);
                if (lnk >= 0) items.Add(new MenuItemDef("Delete Link", () => { _selectedLink = lnk; DeleteSelected(); }, "Del", "trash"));
                _pendingAddGraphPos = _view.ContextMenuGraphPos;
                _pendingAddPopupX = Math.Clamp(input.Mouse.X, canvas.X + 4f, MathF.Max(canvas.X + 4f, canvas.Right - 330f));
                _pendingAddPopupY = Math.Clamp(input.Mouse.Y, canvas.Y + 4f, MathF.Max(canvas.Y + 4f, canvas.Bottom - 380f));
                items.Add(new MenuItemDef("Add Node…", () =>
                {
                    _addNodeX = _pendingAddPopupX; _addNodeY = _pendingAddPopupY; _addNodeGraphPos = _pendingAddGraphPos;
                    _addNodeSearch = ""; _addNodeScroll = 0f; _addNodeOpen = true;
                }, null, "plus"));
                items.Add(MenuItemDef.Sep());
                items.Add(new MenuItemDef("Fit Graph to View", () => _needFit = true, "F"));
            }
            _ctxMenu.Open(input.Mouse.X, input.Mouse.Y, items, 220f);
        }
    }

    private Vector2 PortScreenPos(RectF canvas, PortHit hit)
    {
        var n = _graph.FindNode(hit.NodeId); if (n == null) return default; var def = ShaderNodeRegistry.Get(n.Type); if (def == null) return default; var lay = Layout(n);
        if (hit.IsOutput) { int i = def.Outputs.ToList().FindIndex(p => p.Name == hit.Port); return canvas.TopLeft + _view.GraphToScreen(lay.Out[Math.Max(0, i)]); }
        int j = def.Inputs.ToList().FindIndex(p => p.Name == hit.Port); return canvas.TopLeft + _view.GraphToScreen(lay.In[Math.Max(0, j)]);
    }

    private void DrawGrid(PaperUi ui, RectF canvas)
    {
        var t = ui.Theme; float spacing = 32f * _view.Zoom; if (spacing < 12f) spacing *= 2f; if (spacing < 12f) spacing *= 2f;
        float ox = canvas.X + (_view.Pan.X % spacing + spacing) % spacing, oy = canvas.Y + (_view.Pan.Y % spacing + spacing) % spacing;
        var col = t.NodeGrid;
        var dl = ui.DrawList;
        for (float x = ox; x < canvas.Right; x += spacing) for (float y = oy; y < canvas.Bottom; y += spacing) dl.DrawRect(x, y, 1.4f, 1.4f, col.WithAlpha(0.30f));
    }

    private void DrawCanvasHelp(PaperUi ui, RectF canvas)
    {
        var t = ui.Theme; string hint = "RMB click: menu  ·  Space+LMB / Alt+LMB / RMB-drag: pan  ·  Wheel: zoom  ·  Drag ports to link  ·  Del: delete";
        float tw = ui.TextWidth(hint, 11f) + 20; var r = new RectF(canvas.X + 10, canvas.Bottom - 26, MathF.Min(tw, canvas.W - 20), 20);
        Canvas.Rect(ui.DrawList, r.X, r.Y, r.W, r.H, t.PopupBg.WithAlpha(0.72f), 5f);
        Canvas.Label(ui, hint, r.X + 10, r.Y + 2, r.W - 20, t.TextDim, 11f);
    }

    private void DrawBezierSegments(PaperUi ui, Vector2 a, Vector2 b, Color4 col, float th, bool glow = false)
    {
        var dl = ui.DrawList;
        float dx = MathF.Max(36f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y), c2 = new(b.X - dx, b.Y);
        Vector2 prev = a;
        for (int i = 1; i <= 18; i++)
        {
            float t = i / 18f, u = 1 - t;
            var p = new Vector2(u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X, u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
            if (glow) Canvas.Line(dl, prev.X, prev.Y, p.X, p.Y, col.WithAlpha(0.22f), th + 5f);
            Canvas.Line(dl, prev.X, prev.Y, p.X, p.Y, col, th); prev = p;
        }
    }

    private void DrawLink(PaperUi ui, RectF canvas, ShaderLink l, bool selected, Color4? activeColor)
    {
        var fn = _graph.FindNode(l.FromNode); var tn = _graph.FindNode(l.ToNode); if (fn == null || tn == null) return;
        var fl = Layout(fn); var tl = Layout(tn);
        var fdef = ShaderNodeRegistry.Get(fn.Type); var tdef = ShaderNodeRegistry.Get(tn.Type); if (fdef == null || tdef == null) return;
        int fi = Array.FindIndex(fdef.Outputs, p => p.Name == l.FromPort), ti = Array.FindIndex(tdef.Inputs, p => p.Name == l.ToPort);
        if (fi < 0 || ti < 0) return;
        var a = canvas.TopLeft + _view.GraphToScreen(fl.Out[fi]); var b = canvas.TopLeft + _view.GraphToScreen(tl.In[ti]);
        Color4 col = activeColor ?? PortColor(fdef.Outputs[fi].Type);
        if (selected) col = Color4.FromHex("#FFD866");
        DrawBezierSegments(ui, a, b, col, selected ? 2.8f : 2.0f, selected);
    }

    private void DrawNode(PaperUi ui, RectF canvas, ShaderNode node)
    {
        var t = ui.Theme; var dl = ui.DrawList; var def = ShaderNodeRegistry.Get(node.Type); if (def == null) return; var lay = Layout(node);
        Vector2 pos = canvas.TopLeft + _view.GraphToScreen(new Vector2(node.X, node.Y)); float w = lay.W * _view.Zoom, h = lay.H * _view.Zoom;
        var rect = new RectF(pos.X, pos.Y, w, h); bool selected = node.Id == _selectedNodeId;
        Color4 catCol = ShaderNodeRegistry.GetCategoryColor(def.Category).ToUi();
        if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample") catCol = Color4.FromHex("#3BA55D");
        float rad = 8f * MathF.Max(0.7f, _view.Zoom);
        dl.DrawShadow(rect.X, rect.Y + 3, rect.W, rect.H, rad, 9f, 0.65f);
        dl.DrawRect(rect.X, rect.Y, rect.W, rect.H, Color4.FromHex("#252D38"), rad);
        // header gradient-ish
        float hh = 28f * _view.Zoom;
        dl.DrawRect(rect.X, rect.Y, rect.W, hh, new Color4(catCol.R * 0.62f, catCol.G * 0.62f, catCol.B * 0.62f, 1f), rad);
        dl.DrawRect(rect.X, rect.Y + hh - rad, rect.W, rad, new Color4(catCol.R * 0.62f, catCol.G * 0.62f, catCol.B * 0.62f, 1f));
        dl.DrawRect(rect.X + 6, rect.Y + 1, rect.W - 12, 2.5f * MathF.Max(0.6f, _view.Zoom), catCol, 2f);
        dl.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, selected ? Color4.FromHex("#FFFFFF") : new Color4(0, 0, 0, 0.45f), selected ? 2f : 1f, rad);
        float fs = Math.Clamp(t.SmallFontSize * _view.Zoom + 1.5f, 8.5f, 14f);
        var font = ui.Fonts.Get(fs, true);
        Canvas.Label(ui, NodeTitle(node), rect.X + 9, rect.Y + (hh - font.LineHeight) * 0.5f + 1, rect.W - 18, Color4.White, fs, true);
        // ports
        float ps = Math.Clamp(t.SmallFontSize * _view.Zoom - 0.5f, 7.5f, 12.5f); var pfont = ui.Fonts.Get(ps);
        float pinR = Math.Clamp(4.6f * _view.Zoom, 3.6f, 6f);
        for (int i = 0; i < def.Inputs.Length; i++)
        {
            var p = def.Inputs[i]; var sp = canvas.TopLeft + _view.GraphToScreen(lay.In[i]); var col = PortColor(p.Type);
            bool connected = _graph.Links.Any(l => l.ToNode == node.Id && l.ToPort == p.Name);
            Canvas.Circle(dl, sp.X, sp.Y, pinR + 1.4f, Color4.FromHex("#151B23")); Canvas.Circle(dl, sp.X, sp.Y, pinR, connected ? col : col.WithAlpha(0.75f));
            if (_view.Zoom > 0.5f) Canvas.Label(ui, p.Name + (p.Type is ShaderPortType.Any or ShaderPortType.Float ? "" : ":" + PortTypeName(p.Type)), sp.X + 11, sp.Y - pfont.LineHeight * 0.5f, rect.Right - sp.X - 18, Color4.FromHex("#C4CEDC"), ps);
        }
        for (int i = 0; i < def.Outputs.Length; i++)
        {
            var p = def.Outputs[i]; var sp = canvas.TopLeft + _view.GraphToScreen(lay.Out[i]); var col = PortColor(p.Type);
            bool connected = _graph.Links.Any(l => l.FromNode == node.Id && l.FromPort == p.Name);
            Canvas.Circle(dl, sp.X, sp.Y, pinR + 1.4f, Color4.FromHex("#151B23")); Canvas.Circle(dl, sp.X, sp.Y, pinR, connected ? col : col.WithAlpha(0.75f));
            if (_view.Zoom > 0.5f) Canvas.Label(ui, p.Name + (p.Type is ShaderPortType.Any or ShaderPortType.Float ? "" : ":" + PortTypeName(p.Type)), rect.X + 10, sp.Y - pfont.LineHeight * 0.5f, sp.X - rect.X - 20, Color4.FromHex("#C4CEDC"), ps, false, false, 2);
        }
        // footer info
        if (node.Type == "Master.Surface")
        {
            string tag = node.Domain switch { ShaderDomain.Opaque => "Opaque · PBR", ShaderDomain.Transparent => "Transparent · PBR", _ => "Unlit" };
            string passes = (node.Passes.HasFlag(ShaderPassFlags.ShadowCaster) ? "Shadow " : "") + (node.Passes.HasFlag(ShaderPassFlags.DepthPrepass) ? "Depth" : "");
            var fr = new RectF(rect.X + 10, rect.Y + h - 34f * _view.Zoom, rect.W - 20, 26f * _view.Zoom);
            dl.DrawRect(fr.X, fr.Y, fr.W, fr.H, Color4.FromHex("#1A212B"), 4f);
            Canvas.Label(ui, tag + (passes.Length > 0 ? "  ·  " + passes.Trim() : "  ·  color pass only"), fr.X + 6, fr.Center.Y - pfont.LineHeight * 0.5f, fr.W - 12, Color4.FromHex("#9FB0C4"), pfont.LogicalSize, false, false, 0);
        }
        else if (node.Type == "Master.Vertex")
        {
            Canvas.Label(ui, "Position Offset (object space)", rect.X + 10, rect.Y + 30f * _view.Zoom + 3, rect.W - 20, Color4.FromHex("#8A97A8"), pfont.LogicalSize, false, false, 0);
        }
        else if (node.Type is "Property.Float" or "Property.Color" or "Property.Vector2" or "Property.Vector3" or "Texture.Sample")
        {
            var prop = _graph.FindProperty(node.PropertyName);
            string sub = prop == null ? "⚠ missing property" : (node.Type == "Texture.Sample" ? $"Texture2D · {prop.Name}" : $"{PropertyTypeName(prop.Type)} uniform");
            Canvas.Label(ui, sub, rect.X + 10, rect.Y + 30f * _view.Zoom + 4, rect.W - 20, prop == null ? Color4.FromHex("#FF8A80") : Color4.FromHex("#8FA3B8"), pfont.LogicalSize, false, false, 0);
        }
    }

    private PortHit FindPortAt(RectF canvas, Vector2 screenMouse, int ignoreId)
    {
        float best = 11f; PortHit hit = default; hit.NodeId = -1;
        for (int ni = _graph.Nodes.Count - 1; ni >= 0; ni--)
        {
            var node = _graph.Nodes[ni]; if (node.Id == ignoreId) continue; var def = ShaderNodeRegistry.Get(node.Type); if (def == null) continue; var lay = Layout(node);
            for (int i = 0; i < def.Outputs.Length; i++) { var sp = canvas.TopLeft + _view.GraphToScreen(lay.Out[i]); float d = Vector2.Distance(sp, screenMouse); if (d < best) { best = d; hit = new PortHit { NodeId = node.Id, Port = def.Outputs[i].Name, IsOutput = true }; } }
            for (int i = 0; i < def.Inputs.Length; i++) { var sp = canvas.TopLeft + _view.GraphToScreen(lay.In[i]); float d = Vector2.Distance(sp, screenMouse); if (d < best) { best = d; hit = new PortHit { NodeId = node.Id, Port = def.Inputs[i].Name, IsOutput = false }; } }
        }
        return hit;
    }

    private ShaderNode FindNodeAt(RectF canvas, Vector2 screenMouse)
    {
        for (int i = _graph.Nodes.Count - 1; i >= 0; i--)
        {
            var n = _graph.Nodes[i]; var lay = Layout(n); Vector2 pos = canvas.TopLeft + _view.GraphToScreen(new Vector2(n.X, n.Y));
            if (screenMouse.X >= pos.X && screenMouse.Y >= pos.Y && screenMouse.X <= pos.X + lay.W * _view.Zoom && screenMouse.Y <= pos.Y + lay.H * _view.Zoom) return n;
        }
        return null;
    }

    private bool CanConnect(int outNodeId, string outPort, int inNodeId, string inPort)
    {
        var on = _graph.FindNode(outNodeId); var inn = _graph.FindNode(inNodeId); if (on == null || inn == null || outNodeId == inNodeId) return false;
        var ot = PortType(on, outPort, true); var it = PortType(inn, inPort, false);
        if (ot == ShaderPortType.Texture2D || it == ShaderPortType.Texture2D) return false;
        return IsNumeric(ot) && IsNumeric(it);
    }

    private int FindLinkAt(RectF canvas, Vector2 mouse)
    {
        int best = -1; float bestD = 7f;
        for (int li = 0; li < _graph.Links.Count; li++)
        {
            var l = _graph.Links[li]; var fn = _graph.FindNode(l.FromNode); var tn = _graph.FindNode(l.ToNode); if (fn == null || tn == null) continue;
            var fl = Layout(fn); var tl = Layout(tn); var fdef = ShaderNodeRegistry.Get(fn.Type); var tdef = ShaderNodeRegistry.Get(tn.Type); if (fdef == null || tdef == null) continue;
            int fi = Array.FindIndex(fdef.Outputs, p => p.Name == l.FromPort), ti = Array.FindIndex(tdef.Inputs, p => p.Name == l.ToPort); if (fi < 0 || ti < 0) continue;
            var a = canvas.TopLeft + _view.GraphToScreen(fl.Out[fi]); var b = canvas.TopLeft + _view.GraphToScreen(tl.In[ti]);
            float dx = MathF.Max(36f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y), c2 = new(b.X - dx, b.Y); Vector2 prev = a;
            for (int i = 1; i <= 14; i++)
            {
                float t = i / 14f, u = 1 - t; var p = new Vector2(u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X, u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
                float d = DistSeg(mouse, prev, p); if (d < bestD) { bestD = d; best = li; } prev = p;
            }
        }
        return best;
    }
    private static float DistSeg(Vector2 p, Vector2 a, Vector2 b) { var ab = b - a; float l2 = ab.LengthSquared(); if (l2 < 1e-6f) return (p - a).Length(); float t = MathUtil.Clamp01(Vector2.Dot(p - a, ab) / l2); return (p - (a + ab * t)).Length(); }

    // ================================================================ add node popup
    private void OpenAddNodePopup(float x, float y, Vector2 graphPos)
    {
        _addNodeX = x; _addNodeY = y; _addNodeGraphPos = graphPos; _addNodeSearch = ""; _addNodeScroll = 0f; _addNodeOpen = true;
    }

    private void BuildAddNodePopup(PaperUi ui)
    {
        if (!_addNodeOpen) return;
        if (_graph == null || ui.IsKeyPressed(UiKey.Escape)) { _addNodeOpen = false; return; }
        var t = ui.Theme;
        const float w = 330f, h = 380f, rowH = 30f, catH = 20f;
        float x = Math.Clamp(_addNodeX, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = Math.Clamp(_addNodeY, 4f, MathF.Max(4f, ui.Height - h - 4f));
        string filter = _addNodeSearch ?? "";
        var defs = ShaderNodeRegistry.All.Where(d => filter.Length == 0 || d.Title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || d.Category.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || d.Type.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        float listW = w - 8f, listH = h - 44f;
        // layout: category headers + node rows in content coordinates
        var entries = new List<(ShaderNodeDef def, string cat, float y, float h)>();
        float cy = 2f; string lastCat = null;
        foreach (var d in defs)
        {
            if (d.Category != lastCat) { lastCat = d.Category; entries.Add((null, d.Category, cy, catH)); cy += catH; }
            entries.Add((d, null, cy, rowH)); cy += rowH;
        }
        float contentH = MathF.Max(listH, cy + 6f);
        _addNodeScroll = Math.Clamp(_addNodeScroll, 0f, MathF.Max(0f, contentH - listH));

        ui.Backdrop("sg_addnode.backdrop", () => _addNodeOpen = false);
        using (ui.PopupPanel("sg_addnode", x, y, w, h).Name("popup.root").Enter())
        {
            ui.TextField("sg_add_search", () => _addNodeSearch, v => _addNodeSearch = v, "Search nodes…").Position(8f, 7f).Size(w - 16f, 28f);
            var list = ui.Column("sg_addnode_list").Position(4f, 40f).Size(listW, listH).Clip().Scrollable(() => _addNodeScroll, v => _addNodeScroll = v, 44f);
            using (list.Enter())
            {
                ui.Box("sg_addnode_extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                if (entries.Count == 0) ui.TextAt("sg_addnode.empty", "No matching nodes.", 10f, 8f, listW - 20f, t.TextDim, 12.5f);
                int rowIndex = 0;
                for (int ei = 0; ei < entries.Count; ei++)
                {
                    var e = entries[ei];
                    if (e.def == null)
                    {
                        ui.TextAt("sg_addnode.cat." + ei, e.cat.ToUpperInvariant(), 8f, e.y + 4f, listW - 16f, t.TextDim, 10.5f, true);
                        continue;
                    }
                    var d = e.def; int ri = rowIndex++;
                    Color4 col = Color4.FromHex("#" + d.ColorHex.ToString("X6"));
                    var row = ui.Box("sg.addnode.row." + ri).Name("sg.addnode." + d.Type).Position(2f, e.y).Size(listW - 8f, rowH - 2f).Rounded(5f)
                        .BackgroundColor(UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.08f);
                    row.Hovered.BackgroundColor(t.Hover).End();
                    string type = d.Type; string title = d.Title;
                    row.OnClick(() =>
                    {
                        var n = CreateNodeAt(type, _addNodeGraphPos);
                        if (n != null) { _selectedNodeId = n.Id; _selectedProp = null; _selectedLink = -1; _app.State.Hint($"Added node '{title}'"); }
                        _addNodeOpen = false;
                    });
                    row.Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        Canvas.Rect(dl, r.X + 7f, r.Y + 8f, 11f, 11f, col, 3f);
                        Canvas.Label(ui, title, r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 34f, t.Text, 13.5f);
                        dl.PopClip();
                    });
                }
            }
        }
    }

    // ================================================================ right inspector
    private RectF InspWorld(RectF contentRect) => new(_inspWorldX + contentRect.X, _inspWorldY + contentRect.Y - _inspScroll, contentRect.W, contentRect.H);

    private void ColorFieldAt(PaperUi ui, string id, RectF rect, UiColor color, Action<UiColor> onChange)
    {
        bool hover = !ui.HasBackdrop && InspWorld(rect).Contains(ui.PointerPosition);
        bool pressed = PaperColorField.Build(ui, id, rect, color, hover);
        if (!pressed) return;
        if (_colorPicker.IsOpen && _colorPicker.FieldId == id) _colorPicker.Close();
        else { _colorAnchorWorld = InspWorld(rect); _colorPicker.Open(id, color, onChange, ui.FrameIndex); }
    }

    private void AssetFieldAt(PaperUi ui, string id, RectF rect, AssetRef current, AssetType acceptType, Action<AssetRef> onPick, bool allowNone = true, string noneLabel = "None")
    {
        bool hover = !ui.HasBackdrop && InspWorld(rect).Contains(ui.PointerPosition);
        var info = _app.Db.GetInfo(current);
        PaperAssetField.Build(ui, _app, id, rect, current, acceptType, info == null ? noneLabel : null, null, hover);
        if (!(hover && ui.LeftPressed)) return;
        if (ui.DoubleClick && info != null) { _assetPicker.Close(); _app.LocateAssetInProject(current); return; }
        if (_assetPicker.IsOpenFor(id)) { _assetPicker.Close(); return; }
        _assetPicker.Open(_app, id, InspWorld(rect), current, acceptType, onPick, allowNone, noneLabel, null, ui.FrameIndex);
    }

    private void BuildInspector(PaperUi ui, RectF rect, float tbH, float bodyH)
    {
        var t = ui.Theme; var g = _graph;
        _inspWorldX = _rect.X + rect.X + 1f; _inspWorldY = _rect.Y + tbH;
        var scroll = ui.Column("sg_insp").Name("sg_insp").Position(rect.X + 1f, rect.Y).Size(MathF.Max(10f, rect.W - 1f), MathF.Max(10f, bodyH))
            .Clip().BackgroundColor(t.PanelAlt).Scrollable(() => _inspScroll, v => _inspScroll = v, 42f);
        scroll.DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, 1f, r.H, t.Border));
        using (scroll.Enter())
        {
            float x = 12f, w = MathF.Max(60f, rect.W - 26f);
            float y = 12f;
            var prop = _selectedProp != null ? g.FindProperty(_selectedProp) : null;
            if (prop != null)
            {
                ui.TextAt("sg_prop.title", "PROPERTY", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                // name
                ui.TextAt("sg_prop_name_lbl", "Name", x, y + 5f, 76f, t.TextDim, 13f);
                ui.TextField("sg_prop_name", () => prop.Name, _ => { }, "name", true, true, 0f, s => RenameProperty(prop, s)).Position(x + 78f, y).Size(w - 78f, 27f); y += 32f;
                ui.TextAt("sg_prop_disp_lbl", "Display", x, y + 5f, 76f, t.TextDim, 13f);
                ui.TextField("sg_prop_disp", () => prop.DisplayName, s => { if (s != prop.DisplayName) { prop.DisplayName = s; MarkDirty(); } }, "Display name", false, true).Position(x + 78f, y).Size(w - 78f, 27f); y += 32f;
                ui.TextAt("sg_prop_type_lbl", "Type", x, y + 5f, 76f, t.TextDim, 13f);
                ui.TextAt("sg_prop_type_val", PropertyTypeName(prop.Type), x + 78f, y + 5f, w - 78f, t.Accent, 13f, true, true); y += 30f;
                switch (prop.Type)
                {
                    case ShaderPropertyType.Float:
                        ui.TextAt("sg_pf_lbl", "Default", x, y + 5f, 76f, t.TextDim, 13f);
                        ui.NumericField("sg_pf", () => prop.FloatDefault, v => { if (MathF.Abs(v - prop.FloatDefault) > 1e-6f) { prop.FloatDefault = v; MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 78f, y).Size(w - 78f, 27f);
                        y += 32f; break;
                    case ShaderPropertyType.Color:
                        ui.TextAt("sg_pc_lbl", "Default", x, y + 5f, 76f, t.TextDim, 13f);
                        ColorFieldAt(ui, "sg_pc", new RectF(x + 78f, y, w - 78f, 27f), prop.ColorDefault.ToUi(), c => { prop.ColorDefault = c.ToEngine(); MarkDirty(); });
                        y += 32f; break;
                    case ShaderPropertyType.Vector2:
                        {
                            ui.TextAt("sg_pv2_lbl", "Default", x, y + 5f, 76f, t.TextDim, 13f);
                            float cellW = MathF.Max(10f, (w - 82f) / 2f);
                            ui.NumericField("sg_pv2x", () => prop.Vector2Default.X, v => { if (MathF.Abs(v - prop.Vector2Default.X) > 1e-6f) { prop.Vector2Default = new Vector2(v, prop.Vector2Default.Y); MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 78f, y).Size(cellW, 27f);
                            ui.NumericField("sg_pv2y", () => prop.Vector2Default.Y, v => { if (MathF.Abs(v - prop.Vector2Default.Y) > 1e-6f) { prop.Vector2Default = new Vector2(prop.Vector2Default.X, v); MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 82f + cellW, y).Size(cellW, 27f);
                            y += 32f; break;
                        }
                    case ShaderPropertyType.Vector3:
                        {
                            ui.TextAt("sg_pv3_lbl", "Default", x, y + 5f, 76f, t.TextDim, 13f);
                            PaperInspectorWidgets.AxisVec3(ui, "sg_pv3", x + 78f, y, w - 78f, "", prop.Vector3Default, 0.01f, v => { prop.Vector3Default = v; MarkDirty(); }, "0.###", false);
                            y += 32f; break;
                        }
                    case ShaderPropertyType.Texture2D:
                        ui.Checkbox("sg_psrgb", () => prop.SRGB, v => { if (v != prop.SRGB) { prop.SRGB = v; MarkDirty(); } }, "sRGB Texture").Position(x, y).Height(24f); y += 28f;
                        ui.TextAt("sg_ptex_lbl", "Default", x, y + 5f, 76f, t.TextDim, 13f);
                        AssetFieldAt(ui, "sg_ptex", new RectF(x + 78f, y, w - 78f, 30f), AssetRef.Parse(prop.TextureDefault ?? ""), AssetType.Texture,
                            r => { prop.TextureDefault = r.IsEmpty ? "" : r.Key; MarkDirty(); }, true, "(None)");
                        y += 38f; break;
                }
                y += 6f;
                Eui.ButtonAt(ui, "sg_delprop", new RectF(x, y, w, 28f), "Delete Property", () => RemoveProperty(prop), ButtonVariant.Default, "trash"); y += 40f;
                var users = g.Nodes.Where(n => n.PropertyName == prop.Name && (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample")).ToList();
                ui.TextAt("sg_prop_usedby.title", "Used by", x, y, w, t.TextDim, 11.5f, true); y += 20f;
                if (users.Count == 0) { y += Paragraph(ui, "sg_prop_usedby.none", "No nodes reference this property yet. Add a node and assign it here.", x, y, w, t.TextDisabled, 12.5f) + 10f; }
                for (int ui2 = 0; ui2 < users.Count; ui2++) { ui.TextAt("sg_prop_user." + ui2, $"{users[ui2].Type}  (#{users[ui2].Id})", x, y, w, t.Text, 13f); y += 21f; }
            }
            else if (_selectedNodeId >= 0 && g.FindNode(_selectedNodeId) is { } node)
            {
                var def = ShaderNodeRegistry.Get(node.Type);
                if (def != null)
                {
                    Color4 catCol = ShaderNodeRegistry.GetCategoryColor(def.Category).ToUi();
                    ui.Box("sg_node.catbar").Position(x, y).Size(w, 4f).Rounded(2f).BackgroundColor(catCol).IsNotInteractable(); y += 12f;
                    ui.TextAt("sg_node.title", def.Title, x, y, w, t.Text, t.HeaderFontSize, true); y += 28f;
                    ui.TextAt("sg_node.sub", $"{def.Type}  ·  node #{node.Id}", x, y, w, t.TextDim, 12f, false, true); y += 24f;
                    ui.Box("sg_node.sep").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); y += 10f;
                    switch (node.Type)
                    {
                        case "Const.Float":
                            ui.TextAt("sg_nf_lbl", "Value", x, y + 5f, 76f, t.TextDim, 13f);
                            ui.NumericField("sg_nf", () => node.FloatValue, v => { if (MathF.Abs(v - node.FloatValue) > 1e-6f) { node.FloatValue = v; MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 78f, y).Size(w - 78f, 27f);
                            y += 34f; break;
                        case "Const.Vector2":
                            {
                                ui.TextAt("sg_nv2_lbl", "Value", x, y + 5f, 60f, t.TextDim, 13f);
                                float cellW = MathF.Max(10f, (w - 66f) / 2f);
                                ui.NumericField("sg_nv2x", () => node.Vector2Value.X, v => { if (MathF.Abs(v - node.Vector2Value.X) > 1e-6f) { node.Vector2Value = new Vector2(v, node.Vector2Value.Y); MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 62f, y).Size(cellW, 27f);
                                ui.NumericField("sg_nv2y", () => node.Vector2Value.Y, v => { if (MathF.Abs(v - node.Vector2Value.Y) > 1e-6f) { node.Vector2Value = new Vector2(node.Vector2Value.X, v); MarkDirty(); } }, 0.01f, -1e9f, 1e9f, "0.###").Position(x + 66f + cellW, y).Size(cellW, 27f);
                                y += 34f; break;
                            }
                        case "Const.Vector3":
                            ui.TextAt("sg_nv3_lbl", "Value", x, y + 5f, 60f, t.TextDim, 13f);
                            PaperInspectorWidgets.AxisVec3(ui, "sg_nv3", x + 62f, y, w - 62f, "", node.Vector3Value, 0.01f, v => { node.Vector3Value = v; MarkDirty(); }, "0.###", false);
                            y += 34f; break;
                        case "Const.Color":
                            ui.TextAt("sg_nc_lbl", "Color", x, y + 5f, 60f, t.TextDim, 13f);
                            ColorFieldAt(ui, "sg_nc", new RectF(x + 62f, y, w - 62f, 27f), node.ColorValue.ToUi(), c => { node.ColorValue = c.ToEngine(); MarkDirty(); });
                            y += 34f; break;
                        case "Master.Surface":
                            {
                                ui.TextAt("sg_md_lbl", "Domain", x, y + 5f, 64f, t.TextDim, 13f);
                                var domains = new[] { "Opaque (PBR)", "Transparent (PBR)", "Unlit" };
                                ui.Dropdown("sg_md", () => (int)node.Domain, i => { node.Domain = (ShaderDomain)i; node.Passes = SurfPassesFor(node.Domain, node.Passes); MarkDirty(); }, domains).Position(x + 66f, y).Size(w - 66f, 27f); y += 34f;
                                ui.TextAt("sg_mc_lbl", "Cull", x, y + 5f, 64f, t.TextDim, 13f);
                                var culls = new[] { "Back", "Front", "Off" };
                                ui.Dropdown("sg_mc", () => (int)node.CullMode, i => { node.CullMode = (CullMode)i; MarkDirty(); }, culls).Position(x + 66f, y).Size(w - 66f, 27f); y += 34f;
                                break;
                            }
                        case "Master.Vertex":
                            y += Paragraph(ui, "sg_vertex_note", "Optional vertex stage. Connect a world/object-space vector to PositionOffset; it is applied to vertices in all passes, including Shadow Caster and Depth Prepass.", x, y, w, t.TextDim, 13f) + 14f; break;
                        default:
                            if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample")
                            {
                                ShaderPropertyType want = node.Type switch { "Property.Float" => ShaderPropertyType.Float, "Property.Color" => ShaderPropertyType.Color, "Property.Vector2" => ShaderPropertyType.Vector2, "Property.Vector3" => ShaderPropertyType.Vector3, _ => ShaderPropertyType.Texture2D };
                                var opts = g.Properties.Where(p => p.Type == want).ToList();
                                if (opts.Count > 0)
                                {
                                    ui.TextAt("sg_np_lbl", "Property", x, y + 5f, 76f, t.TextDim, 13f);
                                    int cur = opts.FindIndex(p => p.Name == node.PropertyName); cur = Math.Max(0, cur);
                                    var names = opts.Select(p => p.Name).ToList();
                                    string nodeType = node.Type;
                                    ui.Dropdown("sg_np", () => cur, i => { if (i >= 0 && i < _graph.Properties.Count) { var picked = _graph.Properties.Where(p => p.Type == want).ToList(); if (i < picked.Count) { node.PropertyName = picked[i].Name; MarkDirty(); } } }, names).Position(x + 78f, y).Size(w - 78f, 27f); y += 34f;
                                }
                                else { string wantName = PropertyTypeName(want); y += Paragraph(ui, "sg_np_none", $"No {wantName} properties exist. Create one from the blackboard.", x, y, w, t.Warning, 12.5f) + 12f; }
                            }
                            else
                            {
                                string desc = def.Category switch { "Input" => "Built-in surface/vertex input from the Forward+ shader.", "Math" => "Arithmetic node. Numeric inputs are widened automatically (float, vec2, vec3, vec4).", "Normals" => "Converts a sampled normal map color into a tangent-space normal vector.", _ => "" };
                                if (desc.Length > 0) y += Paragraph(ui, "sg_node_desc", desc, x, y, w, t.TextDim, 13f) + 14f;
                            }
                            break;
                    }
                    // connections summary
                    y += 8f; ui.TextAt("sg_node.conn.title", "Connections", x, y, w, t.TextDim, 11.5f, true); y += 20f;
                    int inCount = g.Links.Count(l => l.ToNode == node.Id), outCount = g.Links.Count(l => l.FromNode == node.Id);
                    ui.TextAt("sg_node.conn", $"Inputs wired: {inCount}   ·   Outputs wired: {outCount}", x, y, w, t.Text, 12.5f); y += 28f;
                    bool canDel = def.Deletable;
                    Eui.ButtonAt(ui, "sg_delnode", new RectF(x, y, w, 28f), canDel ? "Delete Node" : "Master (required)", DeleteSelected, ButtonVariant.Default, "trash", null, canDel); y += 38f;
                }
            }
            else if (_selectedLink >= 0 && _selectedLink < g.Links.Count)
            {
                var l = g.Links[_selectedLink]; var fn = g.FindNode(l.FromNode); var tn = g.FindNode(l.ToNode);
                ui.TextAt("sg_link.title", "LINK", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                ui.TextAt("sg_link.from", $"{NodeTitle(fn)}.{l.FromPort}", x, y, w, t.Text, 13.5f, true); y += 22f;
                ui.TextAt("sg_link.to", "→ " + $"{NodeTitle(tn)}.{l.ToPort}", x, y, w, t.Text, 13.5f, true); y += 26f;
                y += Paragraph(ui, "sg_link.note", "Type conversion is inserted automatically when needed.", x, y, w, t.TextDim, 12.5f) + 10f;
                Eui.ButtonAt(ui, "sg_dellink", new RectF(x, y, w, 28f), "Delete Link", () => { if (_selectedLink >= 0 && _selectedLink < g.Links.Count) { g.Links.RemoveAt(_selectedLink); _selectedLink = -1; MarkDirty(); } }, ButtonVariant.Default, "trash"); y += 38f;
            }
            else
            {
                ui.TextAt("sg_insp.title", "INSPECTOR", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                y += Paragraph(ui, "sg_insp.hint", "Select a node, link or property to edit its settings.", x, y, w, t.TextDim, 13f) + 14f;
                ui.TextAt("sg_insp.shortcuts", "SHORTCUTS", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                void K(string k, string d) { ui.TextAt("sg.k.s." + k, k, x, y, 86f, t.Text, 11.5f, true, true); ui.TextAt("sg.k.d." + k, d, x + 90f, y, MathF.Max(10f, w - 90f), t.TextDim, 11.5f); y += 25f; }
                K("RMB click", "Node / link actions"); y += 4f;
                K("Space+LMB", "Pan (Alt / RMB drag)"); y += 4f;
                K("Wheel", "Zoom at cursor"); y += 4f;
                K("LMB drag", "Move node / drag port"); y += 4f;
                K("Drag input", "Rewire existing link"); y += 4f;
                K("Delete", "Delete selected"); y += 4f;
                K("Fit", "Fit graph in view"); y += 14f;
                ui.TextAt("sg_insp.stats.title", "GRAPH STATS", x, y, w, t.TextDim, 11.5f, true); y += 22f;
                ui.TextAt("sg_insp.stats", $"Nodes {g.Nodes.Count} · Links {g.Links.Count}", x, y, w, t.Text, 12.5f, false, true); y += 22f;
                ui.TextAt("sg_insp.props", $"Properties {g.Properties.Count}", x, y, w, t.Text, 12.5f, false, true); y += 22f;
                string dom = g.SurfaceNode?.Domain.ToString() ?? "Missing master";
                ui.TextAt("sg_insp.dom", $"Surface: {dom}", x, y, w, t.TextDim, 12.5f); y += 24f;
            }
            float contentH = MathF.Max(bodyH + 20f, y - 12f + 30f);
            ui.Box("sg_insp.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
        }
    }

    private void RenameProperty(ShaderProperty prop, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        string old = prop.Name; string sanitized = PathUtil.SanitizeIdentifier(raw);
        if (sanitized == old) return;
        if (_graph.FindProperty(sanitized) != null) return;
        foreach (var n in _graph.Nodes) if (n.PropertyName == old) n.PropertyName = sanitized;
        prop.Name = sanitized; _selectedProp = sanitized; MarkDirty();
    }

    private void RemoveProperty(ShaderProperty p)
    {
        var g = _graph;
        g.Properties.Remove(p);
        var affected = g.Nodes.Where(n => n.PropertyName == p.Name && (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample")).ToList();
        foreach (var n in affected) { g.Links.RemoveAll(l => l.FromNode == n.Id || l.ToNode == n.Id); g.Nodes.Remove(n); }
        _selectedProp = null; MarkDirty();
    }

    // ================================================================ code panel
    private string CompileCode()
    {
        string code;
        try
        {
            if (_codePass == 0) code = ShaderGraphCompiler.Compile(_graph, ShaderPassKind.Surface).FragmentSource;
            else if (_codePass == 1) code = ShaderGraphCompiler.Compile(_graph, ShaderPassKind.Surface).VertexSource;
            else if (_codePass == 2) code = ShaderGraphCompiler.Compile(_graph, ShaderPassKind.Shadow).FragmentSource;
            else code = ShaderGraphCompiler.BuildComputeCullerSource();
        }
        catch (Exception ex) { code = "// compile exception: " + ex.Message; }
        return code ?? "";
    }

    private void BuildCodePanel(PaperUi ui, RectF rect)
    {
        var t = ui.Theme;
        ui.Box("sg.code.bg").Position(rect.X, rect.Y).Size(rect.W, rect.H).BackgroundColor(Color4.FromHex("#11161D"))
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, r.W, 1f, t.Border)).IsNotInteractable();
        const float headH = 28f;
        ui.Box("sg.code.head").Position(rect.X, rect.Y).Size(rect.W, headH).BackgroundColor(t.PanelAlt).IsNotInteractable();
        string[] passNames = { "Surface (Fragment)", "Surface (Vertex)", "Shadow / Depth (Fragment)", "Light Culling (Compute)" };
        ui.Dropdown("sg_codepass", () => _codePass, i => _codePass = i, passNames).Position(rect.X + 8f, rect.Y + 3f).Size(190f, 23f);
        int errs = _glErrors.Count(e => !e.Contains("warning]"));
        string status = errs == 0 ? "Generated GLSL 450 · live preview" : string.Join("  |  ", _glErrors.Take(1)).Replace("\n", " ");
        ui.TextAt("sg_code_status", status, rect.X + 208f, rect.Y + 6f, MathF.Max(30f, rect.W - 218f), errs == 0 ? t.Success : t.Danger, 12f, false, true);

        string code = CompileCode();
        var lines = code.Split('\n');
        const float lineH = 16f;
        float contentH = lines.Length * lineH + 16f;
        float maxW = 0f; foreach (var l in lines) maxW = MathF.Max(maxW, l.Length * 7.4f);
        float bodyY = rect.Y + headH, bodyH = rect.H - headH;
        if (bodyH < 4f) return;
        var scroll = ui.Column("sg_code_scroll").Position(rect.X, bodyY).Size(rect.W, bodyH).Clip()
            .Scrollable(() => _codeScroll, v => _codeScroll = v, 48f);
        using (scroll.Enter())
        {
            ui.Box("sg_code_extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
            float cvW = MathF.Max(10f, MathF.Max(rect.W, maxW + 70f));
            var cv = ui.Box("sg_code_canvas").Position(0, 0).Size(cvW, contentH).Clip();
            var bodyWorld = new RectF(_rect.X + rect.X, _rect.Y + bodyY, rect.W, bodyH);
            cv.Draw((dl, r) =>
            {
                dl.PushClip(bodyWorld);
                int lineNo = 1;
                float ly = r.Y + 8f;
                foreach (var l in lines)
                {
                    if (ly + lineH >= bodyWorld.Y && ly <= bodyWorld.Bottom)
                    {
                        Canvas.Label(ui, lineNo.ToString(), bodyWorld.X + 8f, ly, 34f, t.TextDisabled, 11.5f, false, true, 2);
                        var col = l.TrimStart().StartsWith("//") || l.TrimStart().StartsWith("#") ? Color4.FromHex("#6FA8DC") : Color4.FromHex("#D7E0EC");
                        Canvas.Label(ui, l, bodyWorld.X + 50f, ly, 0f, col, 11.5f, false, true, 0, false);
                    }
                    ly += lineH; lineNo++;
                }
                dl.PopClip();
            });
        }
    }
}
