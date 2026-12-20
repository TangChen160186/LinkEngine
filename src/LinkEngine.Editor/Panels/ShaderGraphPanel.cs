using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.UI;

namespace LinkEngine.Editor;

public sealed class ShaderGraphPanel
{
    private readonly EditorApplication _app;
    public AssetRef CurrentGraph { get; private set; }
    private ShaderGraphData _graph;
    private readonly GraphView _view = new();
    private bool _needFit = true;
    private bool _dirty; private double _dirtyTime;
    private bool _showCode; private int _codePass = 0;
    private float _bbScroll, _inspScroll, _codeScroll, _inspH = 500;
    // selection
    private int _selectedNodeId = -1; private int _selectedLink = -1; private string _selectedProp;
    // node drag
    private int _dragNodeId = -1; private Vector2 _dragOffset; private bool _dragMoved;
    // link drag
    private bool _linking; private int _linkNodeId = -1; private string _linkPort = ""; private bool _linkFromOutput;
    private List<string> _glErrors = new();
    private float _canvasScrollDummy;

    private struct NodeLayout { public float W, H; public Vector2[] In, Out; }
    private struct PortHit { public int NodeId; public string Port; public bool IsOutput; }

    public ShaderGraphPanel(EditorApplication app) { _app = app; }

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
        _view.Zoom = 0.9f;
        _app.State.ActiveGraphAsset = r.Guid;
        _app.State.Workspace.OpenPanel("shadergraph", "center"); _app.State.Workspace.ActivatePanel("shadergraph");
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

    // ================================================================ main draw
    public void Draw(UiContext ui, RectF rect)
    {
        var app = _app; var t = app.State.Theme; ui.PushId("sg");
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        if (_graph == null)
        {
            ui.DrawIcon("shader", rect.X + rect.W * 0.5f - 26, rect.Y + rect.H * 0.36f - 30, 52, t.TextDim.WithAlpha(0.6f));
            ui.Label("Shader Graph Editor", rect.X, rect.Y + rect.H * 0.36f + 34, rect.W, t.TextDim, t.HeaderFontSize, true, false, 1);
            ui.Label("Double-click a .lgraph asset in the Project panel, or open the first available graph.", rect.X, rect.Y + rect.H * 0.36f + 64, rect.W, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
            if (ui.Button("sg_open_first", new RectF(rect.X + rect.W * 0.5f - 90, rect.Y + rect.H * 0.36f + 96, 180, 32), "Open Shader Graph", "shader", true)) OpenFirstAvailable();
            ui.PopId(); return;
        }
        // auto-save when idle (debounced)
        if (_dirty && !ui.Input.LeftDown && !ui.IsEditing && !_view.IsPanning && EngineTime.TotalTime - _dirtyTime > 0.35) SaveGraph();
        float tbh = 39f; var tb = new RectF(rect.X, rect.Y, rect.W, tbh);
        DrawToolbar(ui, tb);
        float leftW = MathF.Min(226f, rect.W * 0.24f), rightW = MathF.Min(250f, rect.W * 0.26f);
        float codeH = _showCode ? Math.Clamp(rect.H * 0.22f, 120f, 190f) : 0f;
        var left = new RectF(rect.X, tb.Bottom, leftW, rect.H - tbh);
        var right = new RectF(rect.Right - rightW, tb.Bottom, rightW, rect.H - tbh);
        var canvas = new RectF(left.Right, tb.Bottom, MathF.Max(60, rect.W - leftW - rightW), rect.H - tbh - codeH);
        var code = new RectF(canvas.X, canvas.Bottom, canvas.W, codeH);
        DrawBlackboard(ui, left);
        DrawCanvas(ui, canvas);
        DrawInspector(ui, right);
        if (_showCode) DrawCodePanel(ui, code);
        ui.PopId();
    }

    private void DrawToolbar(UiContext ui, RectF tb)
    {
        var t = ui.Theme; ui.Renderer.DrawRect(tb.X, tb.Y, tb.W, tb.H, t.PanelAlt); ui.Renderer.DrawRect(tb.X, tb.Bottom - 1, tb.W, 1, t.Border);
        float x = tb.X + 8, cy = tb.Center.Y;
        if (ui.Button("sg_save", new RectF(x, cy - 13, 88, 27), "Save", "save", _dirty)) SaveGraph(); x += 94;
        // compile status pill
        bool ok = _glErrors.Count == 0 && _dirty == false;
        int errCount = _glErrors.Count(g => !g.Contains("warning]"));
        string status = _dirty ? "Unsaved…" : (errCount == 0 ? "Compiled · GLSL 450" : $"{errCount} compile error(s)");
        Color4 scol = _dirty ? t.Warning : (errCount == 0 ? t.Success : t.Danger);
        var pill = new RectF(x, cy - 12, ui.TextWidth(status, 12f, true) + 28, 24);
        ui.Renderer.DrawRect(pill.X, pill.Y, pill.W, pill.H, scol.WithAlpha(0.14f), 12f); ui.Circle(pill.X + 11, cy, 3.5f, scol); ui.Label(status, pill.X + 19, cy - 8, pill.W - 24, scol, 12f, true);
        if (ui.IsPointerBlockedNow(0, ui.CurrentOwner) == false && pill.Contains(ui.Input.Mouse) && errCount > 0) ui.Tooltip(string.Join("\n", _glErrors.Take(8)));
        x += pill.W + 8;
        if (errCount > 0 && ui.Button("sg_show_err", new RectF(x, cy - 12, 76, 24), _showCode ? "Hide Code" : "Show Code", null, false, true, _showCode, true)) _showCode = !_showCode; x += errCount > 0 ? 82 : 0;
        float addW = 98; var addRect = new RectF(x, cy - 13, addW, 27);
        if (ui.Button("sg_add", addRect, "Add Node", "plus")) OpenAddNodePopup(ui, addRect.X, addRect.Bottom + 2, _view.ScreenToGraph(new Vector2(160, 120)));
        x += addW + 6;
        if (ui.Button("sg_fit", new RectF(x, cy - 13, 56, 27), "Fit", "locate")) _needFit = true; x += 62;
        ui.Label($"{_view.Zoom * 100:F0}%", x, cy - 9, 44, t.TextDim, 12.5f, false, true); x += 48;
        if (ui.Button("sg_code", new RectF(x, cy - 13, 70, 27), "Code", "script", false, true, _showCode, true)) _showCode = !_showCode;
        // right side info
        string info = $"{_graph.Name}  ·  {_graph.Properties.Count} props  ·  {_graph.Nodes.Count} nodes  ·  {_graph.Links.Count} links";
        ui.Label(info, tb.Right - MathF.Min(360, tb.W * 0.34f) - 8, cy - 9, MathF.Min(360, tb.W * 0.34f), t.TextDim, 12.5f, false, true, 2);
    }

    // ================================================================ blackboard (properties + passes)
    private void DrawBlackboard(UiContext ui, RectF rect)
    {
        var t = ui.Theme; var g = _graph;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelAlt); ui.Renderer.DrawRect(rect.Right - 1, rect.Y, 1, rect.H, t.Border);
        float x = rect.X + 10, w = rect.W - 22;
        ui.PushScroll("sg_bb", new RectF(rect.X, rect.Y, rect.W - 1, rect.H), 900, ref _bbScroll);
        float y = rect.Y + 10 - _bbScroll;
        ui.Label("PROPERTIES", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20;
        ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 8;
        foreach (var p in g.Properties.ToList())
        {
            var row = new RectF(x, y, w, 28); bool sel = _selectedProp == p.Name;
            bool hover = row.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
            if (sel) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Selection, 5f); else if (hover) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
            Color4 dot = p.Type switch { ShaderPropertyType.Float => Color4.FromHex("#B8C4D6"), ShaderPropertyType.Color => p.ColorDefault.WithAlpha(1f), ShaderPropertyType.Vector2 => Color4.FromHex("#6FD08C"), ShaderPropertyType.Vector3 => Color4.FromHex("#F0B44C"), _ => Color4.FromHex("#8C9BAE") };
            ui.Circle(row.X + 11, row.Center.Y, 4.5f, dot);
            ui.Label(p.Name, row.X + 22, row.Center.Y - 9, row.W - 60, t.Text, 13f, sel, false);
            ui.Label(PropertyTypeName(p.Type), row.X, row.Center.Y - 8, row.W - 6, t.TextDim, 11f, false, false, 2);
            if (hover && ui.Input.LeftPressed) { _selectedProp = p.Name; _selectedNodeId = -1; _selectedLink = -1; _inspScroll = 0; ui.PushId("node_" + p.Name); var dep = FindPropertyNode(p); ui.PopId(); }
            y += 30;
        }
        if (g.Properties.Count == 0) { ui.Label("No properties yet.", x, y, w, t.TextDisabled, t.SmallFontSize + 1); y += 22; }
        y += 2;
        var addRect = new RectF(x, y, w, 27);
        if (ui.Button("sg_addprop", addRect, "Add Property", "plus")) OpenMenuAt(ui, addRect.X, addRect.Bottom + 2, new List<UiMenuItem> {
            new("Float", () => AddProperty(ShaderPropertyType.Float)), new("Color (Vec4)", () => AddProperty(ShaderPropertyType.Color)), new("Vector2", () => AddProperty(ShaderPropertyType.Vector2)), new("Vector3", () => AddProperty(ShaderPropertyType.Vector3)), new("Texture2D", () => AddProperty(ShaderPropertyType.Texture2D)) }, 190);
        y += 40;
        // ---- pass configuration (surface master)
        var surf = g.SurfaceNode;
        ui.Label("PASS CONFIGURATION", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20; ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 8;
        if (surf != null)
        {
            ui.Label("Domain", x, y + 5, 58, t.TextDim, 12.5f);
            ui.Dropdown("sg_domain", new RectF(x + 60, y, w - 60, 27), (int)surf.Domain, new[] { "Opaque (PBR)", "Transparent (PBR)", "Unlit" }, i => { surf.Domain = (ShaderDomain)i; surf.Passes = SurfPassesFor(surf.Domain, surf.Passes); MarkDirty(); });
            y += 32;
            ui.Label("Culling", x, y + 5, 58, t.TextDim, 12.5f);
            ui.Dropdown("sg_cull", new RectF(x + 60, y, w - 60, 27), (int)surf.CullMode, new[] { "Back", "Front", "Off (Two-sided)" }, i => { surf.CullMode = (CullMode)i; MarkDirty(); });
            y += 34;
            string colorPass = surf.Domain switch { ShaderDomain.Opaque => "Forward+ Opaque", ShaderDomain.Transparent => "Forward+ Transparent", _ => "Forward+ Unlit" };
            ui.Label("Color pass", x, y + 4, w, t.TextDim, 12f); y += 18;
            var cp = new RectF(x, y, w, 26); ui.Renderer.DrawRect(cp.X, cp.Y, cp.W, cp.H, t.AccentSoft, 5f); ui.Circle(cp.X + 12, cp.Center.Y, 3.5f, t.Accent); ui.Label(colorPass + "  (always generated)", cp.X + 22, cp.Center.Y - 9, cp.W - 28, t.Accent, 12.5f, true); y += 31;
            bool sh = surf.Passes.HasFlag(ShaderPassFlags.ShadowCaster); bool nsh = ui.Checkbox("sg_pass_shadow", x, y, "Shadow Caster pass", sh); if (nsh != sh) { setFlag(surf, ShaderPassFlags.ShadowCaster, nsh); MarkDirty(); } y += 26;
            bool dep = surf.Passes.HasFlag(ShaderPassFlags.DepthPrepass); bool ndep = ui.Checkbox("sg_pass_depth", x, y, "Depth Prepass pass", dep); if (ndep != dep) { setFlag(surf, ShaderPassFlags.DepthPrepass, ndep); MarkDirty(); } y += 28;
            bool clip = surf.UseAlphaClip; bool nclip = ui.Checkbox("sg_clip", x, y, "Alpha Clip (opaque)", clip, surf.Domain == ShaderDomain.Opaque); if (nclip != clip) { surf.UseAlphaClip = nclip; MarkDirty(); } y += 28;
            if (surf.UseAlphaClip) { ui.Label("Cutoff", x, y + 5, 52, t.TextDim, 12.5f); float cut = surf.AlphaCutoff; float ncut = ui.Slider("sg_cutoff", new RectF(x + 54, y, w - 54, 26), "", cut, 0f, 1f, "0.00"); if (MathF.Abs(ncut - cut) > 0.002f) { surf.AlphaCutoff = ncut; MarkDirty(); } y += 30; }
            ui.Label("Passes are compiled to GLSL 4.50 and used by the Forward+ pipeline (Opaque/Transparent/Shadow/Depth).", x, y, w, t.TextDisabled, 11.5f); y += 34;
        }
        else ui.Label("Surface Master is missing. Add one from Add Node > Master.", x, y, w, t.Danger, 12.5f);
        ui.PopScroll(ref _bbScroll);
    }

    private void setFlag(ShaderNode surf, ShaderPassFlags flag, bool on) { if (on) surf.Passes |= flag; else surf.Passes &= ~flag; }
    private static ShaderPassFlags SurfPassesFor(ShaderDomain d, ShaderPassFlags cur)
    {
        cur &= ~(ShaderPassFlags.Opaque | ShaderPassFlags.Transparent);
        if (d == ShaderDomain.Transparent) cur |= ShaderPassFlags.Transparent; else cur |= ShaderPassFlags.Opaque;
        return cur;
    }
    private ShaderNode FindPropertyNode(ShaderProperty p) => _graph.Nodes.FirstOrDefault(n => (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample") && n.PropertyName == p.Name);

    private void OpenMenuAt(UiContext ui, float x, float y, List<UiMenuItem> items, float width) => ui.OpenMenu(x, y, items, width);

    // ================================================================ properties / nodes management
    private void AddProperty(ShaderPropertyType type)
    {
        string baseName = type switch { ShaderPropertyType.Float => "float", ShaderPropertyType.Color => "color", ShaderPropertyType.Vector2 => "vector2", ShaderPropertyType.Vector3 => "vector3", _ => "texture" };
        string name = baseName; int k = 1; while (_graph.FindProperty(name) != null) name = baseName + (++k);
        var p = new ShaderProperty { Name = name, DisplayName = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name), Type = type, FloatDefault = 0.5f, ColorDefault = Color4.White, Vector2Default = new Vector2(0.5f), Vector3Default = new Vector3(0.5f), SRGB = type == ShaderPropertyType.Texture2D };
        if (type == ShaderPropertyType.Texture2D) p.SRGB = true;
        _graph.Properties.Add(p); _selectedProp = name; _selectedNodeId = -1; MarkDirty(); _app.State.Hint($"Added {type} property '{name}'");
    }

    private void AssignNodeProperty(ShaderNode node, ShaderProperty p)
    {
        node.PropertyName = p.Name;
        if (node.Type == "Texture.Sample" && p.Type != ShaderPropertyType.Texture2D) { }
        else if (node.Type.StartsWith("Property.") && p.Type == ShaderPropertyType.Texture2D) { }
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
                p = new ShaderProperty { Name = name, DisplayName = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name), Type = want, FloatDefault = 0.5f, ColorDefault = Color4.White, Vector3Default = new Vector3(0.5f), Vector2Default = new Vector2(0.5f), SRGB = true };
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

    // ================================================================ canvas
    private void DrawCanvas(UiContext ui, RectF canvas)
    {
        var app = _app; var t = app.State.Theme; var input = ui.Input; var g = _graph;
        // background + grid
        ui.Renderer.DrawRect(canvas.X, canvas.Y, canvas.W, canvas.H, t.NodeCanvasBg);
        ui.PushClip(canvas);
        DrawGrid(ui, canvas);
        if (_needFit && canvas.W > 40 && canvas.H > 40)
        {
            float minX = g.Nodes.Count > 0 ? g.Nodes.Min(n => n.X) : 0, minY = g.Nodes.Count > 0 ? g.Nodes.Min(n => n.Y) : 0;
            float maxX = g.Nodes.Count > 0 ? g.Nodes.Max(n => n.X + Layout(n).W) : 400, maxY = g.Nodes.Count > 0 ? g.Nodes.Max(n => n.Y + Layout(n).H) : 300;
            _view.Fit(canvas, minX, minY, maxX, maxY, 56f); _needFit = false;
        }
        bool hovered = canvas.Contains(input.Mouse) && !ui.IsPointerBlockedAt(input.Mouse, ui.CurrentLayer, ui.CurrentOwner) && !ui.HasPopup;
        bool panning = _view.HandleInput(ui, canvas, hovered);
        Vector2 mouseG = _view.ScreenToGraph(input.Mouse - canvas.TopLeft);
        // ---------- input (before drawing so drags feel immediate)
        if (!panning && !_view.ContextMenuRequested && hovered && !ui.IsEditing)
        {
            if (input.KeyPressed(Key.Delete) || input.KeyPressed(Key.Backspace)) DeleteSelected();
            if (input.LeftPressed)
            {
                var ph = FindPortAt(ui, canvas, input.Mouse, ignoreId: -1);
                if (ph.NodeId >= 0)
                {
                    var node = g.FindNode(ph.NodeId);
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
                    int lnk = FindLinkAt(ui, canvas, input.Mouse);
                    var nh = FindNodeAt(ui, canvas, input.Mouse);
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
                    var target = FindPortAt(ui, canvas, input.Mouse, _linkNodeId);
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
                var from = canvas.TopLeft + _view.GraphToScreen(graphPos); var to = input.Mouse;
                Color4 lc = _linkFromOutput ? PortColor(PortType(srcNode, _linkPort, true)) : Color4.FromHex("#FFD866");
                DrawBezierSegments(ui, from, to, lc, 2.2f, true);
                // port compatibility ring on hovered target
                var target = FindPortAt(ui, canvas, input.Mouse, _linkNodeId);
                if (target.NodeId >= 0 && target.IsOutput != _linkFromOutput)
                {
                    bool ok = _linkFromOutput ? CanConnect(_linkNodeId, _linkPort, target.NodeId, target.Port) : CanConnect(target.NodeId, target.Port, _linkNodeId, _linkPort);
                    var tpos = PortScreenPos(ui, canvas, target); ui.Circle(tpos.X, tpos.Y, 9f, (ok ? Color4.FromHex("#55E08A") : Color4.FromHex("#E5534B")).WithAlpha(0.45f));
                }
            }
        }
        // ---------- draw nodes (reverse? nodes list order: later = topmost)
        foreach (var node in g.Nodes) DrawNode(ui, canvas, node);
        // ---------- overlays: compatibility ports while linking, help pill
        if (_linking)
        {
            foreach (var node in g.Nodes)
            {
                var def = ShaderNodeRegistry.Get(node.Type); if (def == null) continue; var lay = Layout(node);
                if (_linkFromOutput)
                {
                    for (int i = 0; i < def.Inputs.Length; i++) { bool ok = CanConnect(_linkNodeId, _linkPort, node.Id, def.Inputs[i].Name); var sp = canvas.TopLeft + _view.GraphToScreen(lay.In[i]); ui.Renderer.DrawStroke(sp.X - 7, sp.Y - 7, 14, 14, (ok ? Color4.FromHex("#55E08A") : Color4.FromHex("#E5534B")).WithAlpha(0.85f), 1.8f, 7f); }
                }
                else
                {
                    for (int i = 0; i < def.Outputs.Length; i++) { bool ok = CanConnect(node.Id, def.Outputs[i].Name, _linkNodeId, _linkPort); var sp = canvas.TopLeft + _view.GraphToScreen(lay.Out[i]); ui.Renderer.DrawStroke(sp.X - 7, sp.Y - 7, 14, 14, (ok ? Color4.FromHex("#55E08A") : Color4.FromHex("#E5534B")).WithAlpha(0.85f), 1.8f, 7f); }
                }
            }
        }
        DrawCanvasHelp(ui, canvas);
        ui.PopClip();
        // ---------- context menu
        if (_view.ContextMenuRequested)
        {
            var items = new List<UiMenuItem>();
            var underPort = FindPortAt(ui, canvas, input.Mouse, -1);
            var underNode = FindNodeAt(ui, canvas, input.Mouse);
            if (underNode != null)
            {
                _selectedNodeId = underNode.Id; _selectedLink = -1; _selectedProp = null;
                var def = ShaderNodeRegistry.Get(underNode.Type);
                if (def != null && def.Deletable) items.Add(new UiMenuItem("Delete Node", DeleteSelected, "Del", "trash"));
                items.Add(new UiMenuItem("Disconnect Inputs", () => { g.Links.RemoveAll(l => l.ToNode == underNode.Id); MarkDirty(); }, null, "close"));
                items.Add(new UiMenuItem("Disconnect Outputs", () => { g.Links.RemoveAll(l => l.FromNode == underNode.Id); MarkDirty(); }, null, "close"));
            }
            else
            {
                int lnk = FindLinkAt(ui, canvas, input.Mouse);
                if (lnk >= 0) items.Add(new UiMenuItem("Delete Link", () => { _selectedLink = lnk; DeleteSelected(); }, "Del", "trash"));
                items.Add(new UiMenuItem("Add Node…", () => { _pendingAddRequested = true; }, null, "plus"));
                items.Add(UiMenuItem.Sep());
                items.Add(new UiMenuItem("Fit Graph to View", () => _needFit = true, "F"));
            }
            Vector2 sc = input.Mouse;
            float gx = _view.ContextMenuGraphPos.X, gy = _view.ContextMenuGraphPos.Y;
            _pendingAddAt = new Vector2(gx, gy); _pendingAddScreen = sc;
            ui.OpenMenu(sc.X, sc.Y, items, 220);
            // "Add Node..." is the first non-delete entry; complicated to wire actions because OpenMenu actions execute inside popup; store pending add request and open in EndFrame? Instead open searchable popup directly from a dedicated item using closure that queues pending add.
        }
        // handle pending "Add Node..." chosen through menu? Simpler: if context menu requested on empty canvas, directly also show a small secondary? We'll instead handle menu action via special sentinel:
        if (_pendingAddRequested)
        {
            _pendingAddRequested = false; OpenAddNodePopup(ui, Math.Clamp(_pendingAddScreen.X, canvas.X + 4, canvas.Right - 330), Math.Clamp(_pendingAddScreen.Y, canvas.Y + 4, canvas.Bottom - 380), _pendingAddAt);
        }
    }

    private Vector2 _pendingAddAt, _pendingAddScreen; private bool _pendingAddRequested;
    private Vector2 PortScreenPos(UiContext ui, RectF canvas, PortHit hit)
    {
        var n = _graph.FindNode(hit.NodeId); if (n == null) return default; var def = ShaderNodeRegistry.Get(n.Type); if (def == null) return default; var lay = Layout(n);
        if (hit.IsOutput) { int i = def.Outputs.ToList().FindIndex(p => p.Name == hit.Port); return canvas.TopLeft + _view.GraphToScreen(lay.Out[Math.Max(0, i)]); }
        int j = def.Inputs.ToList().FindIndex(p => p.Name == hit.Port); return canvas.TopLeft + _view.GraphToScreen(lay.In[Math.Max(0, j)]);
    }

    private void DrawGrid(UiContext ui, RectF canvas)
    {
        var t = ui.Theme; float spacing = 32f * _view.Zoom; if (spacing < 12f) spacing *= 2f; if (spacing < 12f) spacing *= 2f;
        float ox = canvas.X + (_view.Pan.X % spacing + spacing) % spacing, oy = canvas.Y + (_view.Pan.Y % spacing + spacing) % spacing;
        var col = t.NodeGrid;
        for (float x = ox; x < canvas.Right; x += spacing) for (float y = oy; y < canvas.Bottom; y += spacing) ui.Renderer.DrawRect(x, y, 1.4f, 1.4f, col.WithAlpha(0.30f));
    }

    private void DrawCanvasHelp(UiContext ui, RectF canvas)
    {
        var t = ui.Theme; string hint = "RMB click: menu  ·  Space+LMB / Alt+LMB / RMB-drag: pan  ·  Wheel: zoom  ·  Drag ports to link  ·  Del: delete";
        float tw = ui.TextWidth(hint, 11f) + 20; var r = new RectF(canvas.X + 10, canvas.Bottom - 26, MathF.Min(tw, canvas.W - 20), 20);
        ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.PopupBg.WithAlpha(0.72f), 5f); ui.Label(hint, r.X + 10, r.Y + 2, r.W - 20, t.TextDim, 11f);
    }

    private void DrawBezierSegments(UiContext ui, Vector2 a, Vector2 b, Color4 col, float th, bool glow = false)
    {
        float dx = MathF.Max(36f, MathF.Abs(b.X - a.X) * 0.45f); Vector2 c1 = new(a.X + dx, a.Y), c2 = new(b.X - dx, b.Y);
        Vector2 prev = a;
        for (int i = 1; i <= 18; i++)
        {
            float t = i / 18f, u = 1 - t;
            var p = new Vector2(u * u * u * a.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X, u * u * u * a.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y);
            if (glow) ui.Line(prev.X, prev.Y, p.X, p.Y, col.WithAlpha(0.22f), th + 5f);
            ui.Line(prev.X, prev.Y, p.X, p.Y, col, th); prev = p;
        }
    }

    private void DrawLink(UiContext ui, RectF canvas, ShaderLink l, bool selected, Color4? activeColor)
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

    private void DrawNode(UiContext ui, RectF canvas, ShaderNode node)
    {
        var t = ui.Theme; var def = ShaderNodeRegistry.Get(node.Type); if (def == null) return; var lay = Layout(node);
        Vector2 pos = canvas.TopLeft + _view.GraphToScreen(new Vector2(node.X, node.Y)); float w = lay.W * _view.Zoom, h = lay.H * _view.Zoom;
        var rect = new RectF(pos.X, pos.Y, w, h); bool selected = node.Id == _selectedNodeId;
        Color4 catCol = ShaderNodeRegistry.GetCategoryColor(def.Category);
        if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample") catCol = Color4.FromHex("#3BA55D");
        float rad = 8f * MathF.Max(0.7f, _view.Zoom);
        ui.Renderer.DrawShadow(rect.X, rect.Y + 3, rect.W, rect.H, rad, 9f, 0.65f);
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, Color4.FromHex("#252D38"), rad);
        // header gradient-ish
        float hh = 28f * _view.Zoom;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, hh, new Color4(catCol.R * 0.62f, catCol.G * 0.62f, catCol.B * 0.62f, 1f), rad);
        ui.Renderer.DrawRect(rect.X, rect.Y + hh - rad, rect.W, rad, new Color4(catCol.R * 0.62f, catCol.G * 0.62f, catCol.B * 0.62f, 1f));
        ui.Renderer.DrawRect(rect.X + 6, rect.Y + 1, rect.W - 12, 2.5f * MathF.Max(0.6f, _view.Zoom), catCol, 2f);
        ui.Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, selected ? Color4.FromHex("#FFFFFF") : new Color4(0, 0, 0, 0.45f), selected ? 2f : 1f, rad);
        float fs = Math.Clamp(t.SmallFontSize * _view.Zoom + 1.5f, 8.5f, 14f);
        var font = ui.Fonts.Get(fs, true);
        ui.Label(NodeTitle(node), rect.X + 9, rect.Y + (hh - font.LineHeight) * 0.5f + 1, rect.W - 18, Color4.White, fs, true);
        // ports
        float ps = Math.Clamp(t.SmallFontSize * _view.Zoom - 0.5f, 7.5f, 12.5f); var pfont = ui.Fonts.Get(ps);
        float pinR = Math.Clamp(4.6f * _view.Zoom, 3.6f, 6f);
        for (int i = 0; i < def.Inputs.Length; i++)
        {
            var p = def.Inputs[i]; var sp = canvas.TopLeft + _view.GraphToScreen(lay.In[i]); var col = PortColor(p.Type);
            bool connected = _graph.Links.Any(l => l.ToNode == node.Id && l.ToPort == p.Name);
            ui.Circle(sp.X, sp.Y, pinR + 1.4f, Color4.FromHex("#151B23")); ui.Circle(sp.X, sp.Y, pinR, connected ? col : col.WithAlpha(0.75f));
            if (_view.Zoom > 0.5f) ui.Label(p.Name + (p.Type is ShaderPortType.Any or ShaderPortType.Float ? "" : ":" + PortTypeName(p.Type)), sp.X + 11, sp.Y - pfont.LineHeight * 0.5f, rect.Right - sp.X - 18, Color4.FromHex("#C4CEDC"), ps);
        }
        for (int i = 0; i < def.Outputs.Length; i++)
        {
            var p = def.Outputs[i]; var sp = canvas.TopLeft + _view.GraphToScreen(lay.Out[i]); var col = PortColor(p.Type);
            bool connected = _graph.Links.Any(l => l.FromNode == node.Id && l.FromPort == p.Name);
            ui.Circle(sp.X, sp.Y, pinR + 1.4f, Color4.FromHex("#151B23")); ui.Circle(sp.X, sp.Y, pinR, connected ? col : col.WithAlpha(0.75f));
            if (_view.Zoom > 0.5f) ui.Label(p.Name + (p.Type is ShaderPortType.Any or ShaderPortType.Float ? "" : ":" + PortTypeName(p.Type)), rect.X + 10, sp.Y - pfont.LineHeight * 0.5f, sp.X - rect.X - 20, Color4.FromHex("#C4CEDC"), ps, false, false, 2);
        }
        // footer info
        if (node.Type == "Master.Surface")
        {
            string tag = node.Domain switch { ShaderDomain.Opaque => "Opaque · PBR", ShaderDomain.Transparent => "Transparent · PBR", _ => "Unlit" };
            string passes = (node.Passes.HasFlag(ShaderPassFlags.ShadowCaster) ? "Shadow " : "") + (node.Passes.HasFlag(ShaderPassFlags.DepthPrepass) ? "Depth" : "");
            var fr = new RectF(rect.X + 10, rect.Y + h - 34f * _view.Zoom, rect.W - 20, 26f * _view.Zoom);
            ui.Renderer.DrawRect(fr.X, fr.Y, fr.W, fr.H, Color4.FromHex("#1A212B"), 4f);
            ui.Label(tag + (passes.Length > 0 ? "  ·  " + passes.Trim() : "  ·  color pass only"), fr.X + 6, fr.Center.Y - pfont.LineHeight * 0.5f, fr.W - 12, Color4.FromHex("#9FB0C4"), pfont.LogicalSize, false, false, 0);
        }
        else if (node.Type == "Master.Vertex")
        {
            ui.Label("Position Offset (object space)", rect.X + 10, rect.Y + 30f * _view.Zoom + 3, rect.W - 20, Color4.FromHex("#8A97A8"), pfont.LogicalSize, false, false, 0);
        }
        else if (node.Type is "Property.Float" or "Property.Color" or "Property.Vector2" or "Property.Vector3" or "Texture.Sample")
        {
            var prop = _graph.FindProperty(node.PropertyName);
            string sub = prop == null ? "⚠ missing property" : (node.Type == "Texture.Sample" ? $"Texture2D · {prop.Name}" : $"{PropertyTypeName(prop.Type)} uniform");
            ui.Label(sub, rect.X + 10, rect.Y + 30f * _view.Zoom + 4, rect.W - 20, prop == null ? Color4.FromHex("#FF8A80") : Color4.FromHex("#8FA3B8"), pfont.LogicalSize, false, false, 0);
        }
    }

    private PortHit FindPortAt(UiContext ui, RectF canvas, Vector2 screenMouse, int ignoreId)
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

    private ShaderNode FindNodeAt(UiContext ui, RectF canvas, Vector2 screenMouse)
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

    private int FindLinkAt(UiContext ui, RectF canvas, Vector2 mouse)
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

    private void OpenAddNodePopup(UiContext ui, float x, float y, Vector2 graphPos)
    {
        string filter = ""; float scroll = 0f; float rowH = 30f;
        ui.OpenPopupAt(ui.Id("sg_addnode"), x, y, 330, 380, pr =>
        {
            var t = ui.Theme;
            ui.SearchField("sg_add_search", new RectF(pr.X + 8, pr.Y + 7, pr.W - 16, 28), ref filter, "Search nodes…");
            var defs = ShaderNodeRegistry.All.Where(d => filter.Length == 0 || d.Title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || d.Category.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || d.Type.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var list = new RectF(pr.X + 4, pr.Y + 40, pr.W - 8, pr.H - 44); float contentH = defs.Count * rowH + 6;
            if (pr.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0) scroll = Math.Clamp(scroll - ui.Input.Scroll.Y * 44, 0, MathF.Max(0, contentH - list.H));
            ui.Renderer.PushClip(list);
            float ry = list.Y + 2 - scroll; string lastCat = null;
            foreach (var d in defs)
            {
                if (d.Category != lastCat) { lastCat = d.Category; ui.Label(d.Category.ToUpperInvariant(), list.X + 8, ry + 4, list.W - 16, t.TextDim, 10.5f, true); ry += 20; }
                var row = new RectF(list.X + 2, ry, list.W - 8, rowH - 2);
                if (row.Bottom >= list.Y && row.Y <= list.Bottom)
                {
                    bool rh = row.Contains(ui.Input.Mouse) && pr.Contains(ui.Input.Mouse);
                    if (rh) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
                    var col = Color4.FromHex("#" + d.ColorHex.ToString("X6"));
                    ui.Renderer.DrawRect(row.X + 7, row.Y + 8, 11, 11, col, 3f);
                    ui.Label(d.Title, row.X + 26, row.Center.Y - ui.Fonts.Get(13.5f).LineHeight * 0.5f, row.W - 34, t.Text, 13.5f);
                    if (rh && ui.Input.LeftPressed)
                    {
                        var n = CreateNodeAt(d.Type, graphPos);
                        if (n != null) { _selectedNodeId = n.Id; _selectedProp = null; _selectedLink = -1; _app.State.Hint($"Added node '{d.Title}'"); }
                        ui.ClosePopup();
                    }
                }
                ry += rowH;
            }
            ui.Renderer.PopClip();
            if (contentH > list.H + 1) { float th = MathF.Max(28, list.H * list.H / contentH); float ty = list.Y + (list.H - th) * (scroll / MathF.Max(1, contentH - list.H)); ui.Renderer.DrawRect(pr.Right - 6, ty, 3.5f, th, t.ScrollThumb, 1.75f); }
        }, true, y);
    }

    // ================================================================ right inspector
    private void DrawInspector(UiContext ui, RectF rect)
    {
        var t = ui.Theme; var g = _graph;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelAlt); ui.Renderer.DrawRect(rect.X, rect.Y, 1, rect.H, t.Border);
        float x = rect.X + 12, w = rect.W - 26;
        ui.PushScroll("sg_insp", new RectF(rect.X + 1, rect.Y, rect.W - 1, rect.H), _inspH, ref _inspScroll);
        float y = rect.Y + 12 - _inspScroll; float top = y;
        var prop = _selectedProp != null ? g.FindProperty(_selectedProp) : null;
        if (prop != null)
        {
            ui.Label("PROPERTY", x, y, w, t.TextDim, 11.5f, true); y += 22;
            // name
            ui.Label("Name", x, y + 5, 76, t.TextDim, 13f); string oldName = prop.Name;
            string nn = ui.TextInput("sg_prop_name", new RectF(x + 78, y, w - 78, 27), prop.Name, "name", true, true, s => { }, s => { });
            if (nn != oldName && !string.IsNullOrWhiteSpace(nn))
            {
                string sanitized = PathUtil.SanitizeIdentifier(nn); if (g.FindProperty(sanitized) == null || sanitized == oldName) { foreach (var n in g.Nodes) if (n.PropertyName == oldName) n.PropertyName = sanitized; prop.Name = sanitized; _selectedProp = sanitized; MarkDirty(); }
            }
            y += 32;
            ui.Label("Display", x, y + 5, 76, t.TextDim, 13f); prop.DisplayName = ui.TextInput("sg_prop_disp", new RectF(x + 78, y, w - 78, 27), prop.DisplayName, "Display name", false, true, s => { prop.DisplayName = s; MarkDirty(); }); y += 32;
            ui.Label("Type", x, y + 5, 76, t.TextDim, 13f);
            ui.Label(PropertyTypeName(prop.Type), x + 78, y + 5, w - 78, t.Accent, 13f, true, true); y += 30;
            switch (prop.Type)
            {
                case ShaderPropertyType.Float: ui.Label("Default", x, y + 5, 76, t.TextDim, 13f); float fv = prop.FloatDefault; float nfv = ui.DragFloat("sg_pf", new RectF(x + 78, y, w - 78, 27), fv, 0.01f); if (MathF.Abs(nfv - fv) > 1e-6f) { prop.FloatDefault = nfv; MarkDirty(); } y += 32; break;
                case ShaderPropertyType.Color: ui.Label("Default", x, y + 5, 76, t.TextDim, 13f); InspectorWidgets.ColorField(ui, "sg_pc", new RectF(x + 78, y, w - 78, 27), prop.ColorDefault, c => { prop.ColorDefault = c; MarkDirty(); }); y += 32; break;
                case ShaderPropertyType.Vector2: ui.Label("Default", x, y + 5, 76, t.TextDim, 13f); float vx = ui.DragFloat("sg_pv2x", new RectF(x + 78, y, (w - 82) / 2, 27), prop.Vector2Default.X, 0.01f); float vy = ui.DragFloat("sg_pv2y", new RectF(x + 82 + (w - 82) / 2, y, (w - 82) / 2, 27), prop.Vector2Default.Y, 0.01f); if (MathF.Abs(vx - prop.Vector2Default.X) + MathF.Abs(vy - prop.Vector2Default.Y) > 1e-6f) { prop.Vector2Default = new Vector2(vx, vy); MarkDirty(); } y += 32; break;
                case ShaderPropertyType.Vector3: ui.Label("Default", x, y + 5, 76, t.TextDim, 13f); Vector3 vv = InspectorWidgets.AxisVec3(ui, "sg_pv3", x + 78, y, w - 78, "", prop.Vector3Default, 0.01f, "0.###", false); if (vv != prop.Vector3Default) { prop.Vector3Default = vv; MarkDirty(); } y += 32; break;
                case ShaderPropertyType.Texture2D:
                    bool srgb = prop.SRGB; bool nsrgb = ui.Checkbox("sg_psrgb", x, y, "sRGB Texture", srgb); if (nsrgb != srgb) { prop.SRGB = nsrgb; MarkDirty(); } y += 28;
                    ui.Label("Default", x, y + 5, 76, t.TextDim, 13f); string td = prop.TextureDefault; InspectorWidgets.AssetField(_app, ui, "sg_ptex", new RectF(x + 78, y, w - 78, 30), AssetRef.Parse(td ?? ""), AssetType.Texture, r => { prop.TextureDefault = r.IsEmpty ? "" : r.Key; MarkDirty(); }, true, "(None)"); y += 38; break;
            }
            y += 6;
            if (ui.Button("sg_delprop", new RectF(x, y, w, 28), "Delete Property", "trash")) { RemoveProperty(prop); ui.PopScroll(ref _inspScroll); return; }
            y += 40;
            // usage nodes
            var users = g.Nodes.Where(n => n.PropertyName == prop.Name && (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample")).ToList();
            ui.Label("Used by", x, y, w, t.TextDim, 11.5f, true); y += 20;
            if (users.Count == 0) { ui.Label("No nodes reference this property yet. Add a node and assign it here.", x, y, w, t.TextDisabled, 12.5f); y += 40; }
            foreach (var u in users) { ui.Label($"{u.Type}  (#{u.Id})", x, y, w, t.Text, 13f); y += 21; }
        }
        else if (_selectedNodeId >= 0 && g.FindNode(_selectedNodeId) is { } node)
        {
            var def = ShaderNodeRegistry.Get(node.Type); if (def != null)
            {
                Color4 catCol = ShaderNodeRegistry.GetCategoryColor(def.Category);
                ui.Renderer.DrawRect(x, y, w, 4, catCol, 2f); y += 12;
                ui.Label(def.Title, x, y, w, t.Text, t.HeaderFontSize, true); y += 28;
                ui.Label($"{def.Type}  ·  node #{node.Id}", x, y, w, t.TextDim, 12f, false, true); y += 24;
                ui.Renderer.DrawRect(x, y, w, 1, t.Border); y += 10;
                switch (node.Type)
                {
                    case "Const.Float": ui.Label("Value", x, y + 5, 76, t.TextDim, 13f); float fv = node.FloatValue; float nv = ui.DragFloat("sg_nf", new RectF(x + 78, y, w - 78, 27), fv, 0.01f); if (MathF.Abs(nv - fv) > 1e-6f) { node.FloatValue = nv; MarkDirty(); } y += 34; break;
                    case "Const.Vector2": ui.Label("Value", x, y + 5, 60, t.TextDim, 13f); Vector2 v2 = node.Vector2Value; float nx = ui.DragFloat("sg_nv2x", new RectF(x + 62, y, (w - 66) / 2, 27), v2.X, 0.01f); float ny = ui.DragFloat("sg_nv2y", new RectF(x + 66 + (w - 66) / 2, y, (w - 66) / 2, 27), v2.Y, 0.01f); if (MathF.Abs(nx - v2.X) + MathF.Abs(ny - v2.Y) > 1e-6f) { node.Vector2Value = new Vector2(nx, ny); MarkDirty(); } y += 34; break;
                    case "Const.Vector3": ui.Label("Value", x, y + 5, 60, t.TextDim, 13f); Vector3 v3 = InspectorWidgets.AxisVec3(ui, "sg_nv3", x + 62, y, w - 62, "", node.Vector3Value, 0.01f, "0.###", false); if (v3 != node.Vector3Value) { node.Vector3Value = v3; MarkDirty(); } y += 34; break;
                    case "Const.Color": ui.Label("Color", x, y + 5, 60, t.TextDim, 13f); InspectorWidgets.ColorField(ui, "sg_nc", new RectF(x + 62, y, w - 62, 27), node.ColorValue, c => { node.ColorValue = c; MarkDirty(); }); y += 34; break;
                    case "Master.Surface":
                        ui.Label("Domain", x, y + 5, 64, t.TextDim, 13f); ui.Dropdown("sg_md", new RectF(x + 66, y, w - 66, 27), (int)node.Domain, new[] { "Opaque (PBR)", "Transparent (PBR)", "Unlit" }, i => { node.Domain = (ShaderDomain)i; node.Passes = SurfPassesFor(node.Domain, node.Passes); MarkDirty(); }); y += 34;
                        ui.Label("Cull", x, y + 5, 64, t.TextDim, 13f); ui.Dropdown("sg_mc", new RectF(x + 66, y, w - 66, 27), (int)node.CullMode, new[] { "Back", "Front", "Off" }, i => { node.CullMode = (CullMode)i; MarkDirty(); }); y += 34;
                        break;
                    case "Master.Vertex":
                        ui.Label("Optional vertex stage. Connect a world/object-space vector to PositionOffset; it is applied to vertices in all passes, including Shadow Caster and Depth Prepass.", x, y, w, t.TextDim, 13f); y += 70; break;
                    default:
                        if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample")
                        {
                            ShaderPropertyType want = node.Type switch { "Property.Float" => ShaderPropertyType.Float, "Property.Color" => ShaderPropertyType.Color, "Property.Vector2" => ShaderPropertyType.Vector2, "Property.Vector3" => ShaderPropertyType.Vector3, _ => ShaderPropertyType.Texture2D };
                            var opts = g.Properties.Where(p => p.Type == want).ToList();
                            if (opts.Count > 0)
                            {
                                ui.Label("Property", x, y + 5, 76, t.TextDim, 13f); int cur = opts.FindIndex(p => p.Name == node.PropertyName);
                                ui.Dropdown("sg_np", new RectF(x + 78, y, w - 78, 27), Math.Max(0, cur), opts.Select(p => p.Name).ToList(), i => { if (i >= 0 && i < opts.Count) { node.PropertyName = opts[i].Name; MarkDirty(); } }); y += 34;
                            }
                            else { ui.Label($"No {PropertyTypeName(want)} properties exist. Create one from the blackboard.", x, y, w, t.Warning, 12.5f); y += 42; }
                        }
                        else
                        {
                            string desc = def.Category switch { "Input" => "Built-in surface/vertex input from the Forward+ shader.", "Math" => "Arithmetic node. Numeric inputs are widened automatically (float, vec2, vec3, vec4).", "Normals" => "Converts a sampled normal map color into a tangent-space normal vector.", _ => "" };
                            if (desc.Length > 0) { ui.Label(desc, x, y, w, t.TextDim, 13f); y += 46; }
                        }
                        break;
                }
                // connections summary
                y += 8; ui.Label("Connections", x, y, w, t.TextDim, 11.5f, true); y += 20;
                int inCount = g.Links.Count(l => l.ToNode == node.Id), outCount = g.Links.Count(l => l.FromNode == node.Id);
                ui.Label($"Inputs wired: {inCount}   ·   Outputs wired: {outCount}", x, y, w, t.Text, 12.5f); y += 28;
                bool canDel = def.Deletable;
                if (ui.Button("sg_delnode", new RectF(x, y, w, 28), canDel ? "Delete Node" : "Master (required)", "trash", false, canDel)) DeleteSelected();
                y += 38;
            }
        }
        else if (_selectedLink >= 0 && _selectedLink < g.Links.Count)
        {
            var l = g.Links[_selectedLink]; var fn = g.FindNode(l.FromNode); var tn = g.FindNode(l.ToNode);
            ui.Label("LINK", x, y, w, t.TextDim, 11.5f, true); y += 22;
            ui.Label($"{NodeTitle(fn)}.{l.FromPort}", x, y, w, t.Text, 13.5f, true); y += 22;
            ui.Label("→ " + $"{NodeTitle(tn)}.{l.ToPort}", x, y, w, t.Text, 13.5f, true); y += 26;
            ui.Label($"Type conversion is inserted automatically when needed.", x, y, w, t.TextDim, 12.5f); y += 34;
            if (ui.Button("sg_dellink", new RectF(x, y, w, 28), "Delete Link", "trash")) { g.Links.RemoveAt(_selectedLink); _selectedLink = -1; MarkDirty(); } y += 38;
        }
        else
        {
            ui.Label("INSPECTOR", x, y, w, t.TextDim, 11.5f, true); y += 22;
            ui.Label("Select a node, link or property to edit its settings.", x, y, w, t.TextDim, 13f); y += 44;
            ui.Label("SHORTCUTS", x, y, w, t.TextDim, 11.5f, true); y += 22;
            void K(string k, string d) { ui.Label(k, x, y, 118, t.Text, 12.5f, true, true); ui.Label(d, x + 122, y, w - 122, t.TextDim, 12.5f); y += 26; }
            K("RMB click", "Add node / delete node / delete link"); y += 4;
            K("Space+LMB", "Pan the graph (or Alt+LMB / RMB drag)"); y += 4;
            K("Wheel", "Zoom around the mouse cursor"); y += 4;
            K("LMB drag", "Move nodes or drag from ports to link"); y += 4;
            K("Drag input", "Pick up an existing link to rewire it"); y += 4;
            K("Delete", "Delete selected node or link"); y += 4;
            K("Fit", "Fit all nodes into the view"); y += 14;
            ui.Label("GRAPH STATS", x, y, w, t.TextDim, 11.5f, true); y += 22;
            ui.Label($"Nodes {g.Nodes.Count}  ·  Links {g.Links.Count}  ·  Properties {g.Properties.Count}", x, y, w, t.Text, 12.5f, false, true); y += 24;
            string dom = g.SurfaceNode?.Domain.ToString() ?? "Missing master"; ui.Label($"Surface domain: {dom}", x, y, w, t.TextDim, 12.5f); y += 24;
        }
        _inspH = MathF.Max(rect.H + 20, y - top + 30);
        ui.PopScroll(ref _inspScroll);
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
    private void DrawCodePanel(UiContext ui, RectF rect)
    {
        var t = ui.Theme; ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, Color4.FromHex("#11161D")); ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, 1, t.Border);
        float headH = 28f; var head = new RectF(rect.X, rect.Y, rect.W, headH); ui.Renderer.DrawRect(head.X, head.Y, head.W, head.H, t.PanelAlt);
        string[] passNames = { "Surface (Fragment)", "Surface (Vertex)", "Shadow / Depth (Fragment)", "Light Culling (Compute)" };
        ui.Dropdown("sg_codepass", new RectF(rect.X + 8, rect.Y + 3, 190, 23), _codePass, passNames, i => _codePass = i);
        var surf = _graph.SurfaceNode; int errs = _glErrors.Count(e => !e.Contains("warning]"));
        ui.Label(errs == 0 ? "Generated GLSL 450 · live preview" : string.Join("  |  ", _glErrors.Take(1)).Replace("\n", " "), rect.X + 208, rect.Y + 6, rect.W - 218, errs == 0 ? t.Success : t.Danger, 12f, false, true);
        string code = "";
        try
        {
            if (_codePass == 0) code = ShaderGraphCompiler.Compile(_graph, ShaderPassKind.Surface).FragmentSource;
            else if (_codePass == 1) code = ShaderGraphCompiler.Compile(_graph, ShaderPassKind.Surface).VertexSource;
            else if (_codePass == 2) code = ShaderGraphCompiler.Compile(_graph, ShaderPassKind.Shadow).FragmentSource;
            else code = ShaderGraphCompiler.BuildComputeCullerSource();
        }
        catch (Exception ex) { code = "// compile exception: " + ex.Message; }
        var body = new RectF(rect.X, rect.Bottom - (rect.H - headH), rect.W, rect.H - headH);
        var lines = code.Split('\n'); float lineH = 16f; float contentH = lines.Length * lineH + 16; float maxW = 0; foreach (var l in lines) maxW = MathF.Max(maxW, l.Length * 7.4f);
        _codeScroll = Math.Clamp(_codeScroll, 0, MathF.Max(0, contentH - body.H));
        if (body.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0 && !ui.IsPointerBlockedNow(0, ui.CurrentOwner)) _codeScroll = Math.Clamp(_codeScroll - ui.Input.Scroll.Y * 48f, 0, MathF.Max(0, contentH - body.H));
        ui.Renderer.PushClip(body);
        float ly = body.Y + 8 - _codeScroll; var font = ui.Fonts.Get(11.5f, false, true);
        int lineNo = 1;
        foreach (var l in lines)
        {
            if (ly + lineH >= body.Y && ly <= body.Bottom)
            {
                ui.Label(lineNo.ToString(), body.X + 8, ly, 34, t.TextDisabled, 11.5f, false, true, 2);
                // syntax-ish coloring: comments dim, preprocessor accent
                var col = l.TrimStart().StartsWith("//") || l.TrimStart().StartsWith("#") ? Color4.FromHex("#6FA8DC") : Color4.FromHex("#D7E0EC");
                ui.Label(l, body.X + 50, ly, 0, col, 11.5f, false, true, 0, false);
            }
            ly += lineH; lineNo++;
        }
        ui.Renderer.PopClip();
        float th = MathF.Max(24, body.H * body.H / MathF.Max(body.H, contentH)); float ty = body.Y + (body.H - th) * (_codeScroll / MathF.Max(1, contentH - body.H));
        if (contentH > body.H + 1) ui.Renderer.DrawRect(rect.Right - 6, ty, 4, th, t.ScrollThumb, 2f);
    }
}

