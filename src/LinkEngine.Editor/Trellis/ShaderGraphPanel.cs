using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Trellis Shader Graph editor: property blackboard, pan / zoom node-graph canvas with typed ports, links and drag /
/// context actions, toolbar with save + compile status, and a context inspector built from real Trellis controls.
/// </summary>
public sealed class ShaderGraphPanel : EditorPanel
{
    private AssetRef CurrentGraph { get; set; }
    private ShaderGraphData _graph;
    private readonly GraphViewport _view = new();
    private bool _needFit = true;
    private bool _dirty; private double _dirtyTime;
    private List<string> _glErrors = new();
    private int _selectedNodeId = -1; private int _selectedLink = -1; private string _selectedProp;

    // linking / dragging
    private int _linkFromNode = -1; private string _linkFromPort; private bool _linkFromOutput;
    private int _dragNodeId = -1; private Vector2 _dragOffset; private bool _dragMoved;
    private readonly Dictionary<int, UiRect> _nodeHitRects = new();

    private const float TbH = 39f, BbW = 240f, InspW = 268f;
    private UiRect _size, _bbRect, _canvasRect, _inspRect;
    private float _bbHeight = 400f;
    private readonly Dictionary<string, UiRect> _leftHits = new();

    private readonly Button _bSave, _bAddNode, _bFit;
    private readonly BlackboardBody _bbBody; private readonly ScrollView _bbScroll;
    private readonly GraphCanvas _canvas;
    private readonly InspContent _inspContent; private readonly ScrollView _inspScroll;
    private string _inspKey = ""; private float _inspContentH = 0f;

    // add node popup
    private OverlayHandle _addNodeHandle; private string _addSearch = ""; private Vector2 _addGraphPos;
    private OverlayHandle _propMenuHandle;

    private sealed class BlackboardBody : Widget
    {
        private readonly ShaderGraphPanel _p;
        public BlackboardBody(ShaderGraphPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, _p._bbHeight);
        protected override void OnPaint(UiPainter p) => _p.PaintBlackboard(this, p);
        public override void OnPointerPressed(PointerEvent e) => _p.BlackboardPressed(this, e.Position - new Vector2(Bounds.X, Bounds.Y));
    }

    private sealed class GraphCanvas : Widget
    {
        private readonly ShaderGraphPanel _p;
        public GraphCanvas(ShaderGraphPanel p) { _p = p; Focusable = true; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void OnPaint(UiPainter p) => _p.PaintCanvas(this, p);
        public override void OnPointerPressed(PointerEvent e) => _p.CanvasPressed(e);
        public override void OnPointerMove(PointerEvent e) => _p.CanvasMoved(e);
        public override void OnPointerReleased(PointerEvent e) => _p.CanvasReleased(e);
        public override void OnPointerWheel(WheelEvent e) => _p.CanvasWheel(e);
        public override void OnKeyDown(KeyEvent e) => _p.CanvasKey(e);
    }

    private sealed class InspContent : FreePanel
    {
        private readonly ShaderGraphPanel _p;
        public InspContent(ShaderGraphPanel p) { _p = p; }
        protected override void OnPaint(UiPainter p) { base.OnPaint(p); _p.PaintInspector(p); }
    }

    public ShaderGraphPanel(EditorApplication app) : base(app)
    {
        Name = "sg.root"; ClipChildren = true;
        _bSave = new Button("Save", SaveGraph, ButtonVariant.Default, "save") { Name = "sg_save" };
        _bAddNode = new Button("Add Node", () => OpenAddNode(Bounds.X + 196f, Bounds.Y + TbH + 2f, _view.ScreenToGraph(new Vector2(160f, 120f))), ButtonVariant.Default, "plus") { Name = "sg_add" };
        _bFit = new Button("Fit", () => _needFit = true, ButtonVariant.Default, "locate") { Name = "sg_fit" };
        _bbBody = new BlackboardBody(this) { Name = "sg_bb" };
        _bbScroll = new ScrollView(_bbBody) { Name = "sg_bb_scroll" };
        _canvas = new GraphCanvas(this) { Name = "sg.canvas" };
        _inspContent = new InspContent(this) { Name = "sg_insp" };
        _inspScroll = new ScrollView(_inspContent) { Name = "sg_insp_scroll" };
        AddRange(_bSave, _bAddNode, _bFit, _bbScroll, _canvas, _inspScroll);
    }

    public bool HasGraph => !CurrentGraph.IsEmpty;
    // ================================================================ open / save
    public void OpenFirstAvailable()
    {
        var a = App.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.ShaderGraph && x.Name.Equals("StandardPBR", StringComparison.OrdinalIgnoreCase)) ?? App.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.ShaderGraph);
        if (a != null) OpenGraph(new AssetRef(a.Guid));
    }

    public void OpenGraph(AssetRef r)
    {
        if (r.IsEmpty) return;
        if (_dirty && !CurrentGraph.IsEmpty) SaveGraph();
        var g = App.Db.LoadShaderGraph(r);
        if (g == null) { St.Hint("Failed to load shader graph"); return; }
        CurrentGraph = r; _graph = g;
        _selectedNodeId = -1; _selectedLink = -1; _selectedProp = null; _linkFromNode = -1; _dirty = false; _needFit = true;
        _addNodeHandle?.Close(); _propMenuHandle?.Close();
        _view.Reset(); _view.Zoom = 0.9f;
        St.ActiveGraphAsset = r.Guid;
        St.Workspace.OpenPanel("shadergraph", "center"); St.Workspace.ActivatePanel("shadergraph");
        CompileStatus();
        _inspKey = ""; InvalidateLayout();
        St.Hint($"Opened shader graph '{g.Name}'");
    }

    private void MarkDirty() { _dirty = true; _dirtyTime = EngineTime.TotalTime; }

    private void CompileStatus()
    {
        _glErrors = new List<string>();
        if (_graph == null) return;
        _graph.EnsureSurfaceDefaults();
        try { App.Resources.Shaders.ValidateWithGl(_graph, out var errs); _glErrors = errs ?? new List<string>(); }
        catch (Exception ex) { _glErrors = new List<string> { ex.Message }; }
    }

    private void SaveGraph()
    {
        if (_graph == null || CurrentGraph.IsEmpty) return;
        App.Db.SaveShaderGraph(CurrentGraph.Guid, _graph);
        _dirty = false;
        CompileStatus();
    }

    // ================================================================ node layout
    private struct NodeLayout { public float W, H; public Vector2[] In, Out; }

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

    private static UiColor PortColor(ShaderPortType type) => type switch
    {
        ShaderPortType.Float or ShaderPortType.Any => EditorDraw.Hex("#B8C4D6"), ShaderPortType.Vec2 => EditorDraw.Hex("#6FD08C"), ShaderPortType.Vec3 => EditorDraw.Hex("#F0B44C"), ShaderPortType.Vec4 => EditorDraw.Hex("#E883B0"), _ => EditorDraw.Hex("#8C9BAE")
    };
    private static string PortTypeName(ShaderPortType type) => type switch { ShaderPortType.Any => "any", ShaderPortType.Float => "float", ShaderPortType.Vec2 => "vec2", ShaderPortType.Vec3 => "vec3", ShaderPortType.Vec4 => "vec4", _ => "tex" };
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

    // ================================================================ layout / paint shell
    protected override void OnLayout(UiRect s)
    {
        _size = s; float W = s.W, H = s.H;
        bool has = _graph != null;
        _bSave.IsVisible = _bAddNode.IsVisible = _bFit.IsVisible = _bbScroll.IsVisible = _canvas.IsVisible = _inspScroll.IsVisible = has;
        if (!has) return;
        _bbRect = new UiRect(0, TbH, BbW, MathF.Max(1f, H - TbH));
        _inspRect = new UiRect(W - InspW, TbH, InspW, MathF.Max(1f, H - TbH));
        _canvasRect = new UiRect(BbW, TbH, MathF.Max(80f, W - BbW - InspW), MathF.Max(1f, H - TbH));
        float cy = TbH * 0.5f;
        Place(_bSave, 8f, cy - 13f, 88f, 27f);
        Place(_bAddNode, 134f, cy - 13f, 98f, 27f);
        Place(_bFit, 238f, cy - 13f, 64f, 27f);
        Place(_bbScroll, _bbRect.X, _bbRect.Y, _bbRect.W - 1f, _bbRect.H);
        Place(_canvas, _canvasRect.X, _canvasRect.Y, _canvasRect.W, _canvasRect.H);
        Place(_inspScroll, _inspRect.X + 1f, _inspRect.Y, _inspRect.W - 1f, _inspRect.H);
        EnsureInspector();
    }

    protected override void OnPaintPanel(UiPainter p)
    {
        var t = T; float W = _size.W, H = _size.H;
        p.FillRect(Bounds, t.PanelBg);
        if (_graph == null)
        {
            float cy = H * 0.36f;
            p.DrawIcon("shader", Bounds.X + W * 0.5f - 26f, Bounds.Y + cy - 30f, 52f, t.TextDim.WithAlpha(0.6f));
            p.Label("Shader Graph", Bounds.X, CY(Bounds.Y + cy + 34f, t.HeaderFontSize, bold: true), W, t.TextDim, t.HeaderFontSize, true, false, 1);
            p.Label("Create or open a .lgraph asset to build Forward+ shaders from typed nodes.", Bounds.X, CY(Bounds.Y + cy + 64f, t.SmallFontSize + 1f), W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
            return;
        }
        if (_dirty && !Ui.LeftDown && !Ui.IsEditing && !_view.IsPanning && EngineTime.TotalTime - _dirtyTime > 0.4) SaveGraph();
        p.FillRect(new UiRect(Bounds.X, Bounds.Y, W, TbH), t.PanelAlt);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + TbH - 1f, W, 1f), t.Border);
        float x = 310f, cy2 = TbH * 0.5f;
        int errCount = _glErrors.Count(g => !g.Contains("warning]"));
        string status = _dirty ? "Unsaved…" : (errCount == 0 ? "Compiled · GLSL 450" : $"{errCount} compile error(s)");
        UiColor scol = _dirty ? t.Warning : (errCount == 0 ? t.Success : t.Danger);
        float pw = TW(status, 12f, true) + 28f;
        var sr = new UiRect(Bounds.X + x, Bounds.Y + cy2 - 12f, pw, 24f);
        p.FillRect(sr, scol.WithAlpha(0.14f), 12f);
        p.Circle(sr.X + 11f, sr.Center.Y, 3.5f, scol);
        p.Label(status, sr.X + 19f, CY(sr.Center.Y, 12f, true), sr.W - 24f, scol, 12f, true);
        x += pw + 8f;
        p.Label($"{_view.Zoom * 100f:F0}%", Bounds.X + x, CY(Bounds.Y + cy2, 12.5f, mono: true), 44f, t.TextDim, 12.5f, false, true);
        float infoW = MathF.Max(60f, W - x - 70f);
        p.Label($"{_graph.Name} · {_graph.Properties.Count} props · {_graph.Nodes.Count} nodes · {_graph.Links.Count} links", Bounds.X + W - infoW - 8f, CY(Bounds.Y + cy2, 11f, mono: true), infoW, t.TextDim, 11f, false, true, 2);
        // side slabs
        var bbWorld = new UiRect(Bounds.X + _bbRect.X, Bounds.Y + _bbRect.Y, _bbRect.W - 1f, _bbRect.H);
        p.FillRect(bbWorld, t.PanelAlt); p.FillRect(new UiRect(bbWorld.Right, bbWorld.Y, 1f, bbWorld.H), t.Border);
        var inWorld = new UiRect(Bounds.X + _inspRect.X, Bounds.Y + _inspRect.Y, _inspRect.W, _inspRect.H);
        p.FillRect(inWorld, t.PanelAlt); p.FillRect(new UiRect(inWorld.X, inWorld.Y, 1f, inWorld.H), t.Border);
    }

    // ================================================================ blackboard
    private void PaintBlackboard(BlackboardBody body, UiPainter p)
    {
        var t = T; var g = _graph; if (g == null) return;
        var bx = body.Bounds.X; var by = body.Bounds.Y; float w = MathF.Max(60f, body.Bounds.W - 12f); float x = 10f; float y = 10f;
        _leftHits.Clear();
        var mouseLocal = Ui.PointerPosition - new Vector2(bx, by);
        void Section(string title, string id, bool addButton)
        {
            p.Label(title, bx + x, by + y, w - 70f, t.TextDim, t.SmallFontSize, true);
            if (addButton)
            {
                var br = new UiRect(x + w - 72f, y - 3f, 72f, 22f);
                _leftHits["sg_addprop"] = br;
                bool hov = br.Contains(mouseLocal);
                p.FillRect(new UiRect(bx + br.X, by + br.Y, br.W, br.H), hov ? t.ButtonHover : t.ButtonBg, 4f);
                p.Label("Add", bx + br.X, CY(by + br.Center.Y, 11.5f), br.W, t.Text, 11.5f, false, false, 1);
            }
            y += 20f;
            p.FillRect(new UiRect(bx + x, by + y, w, 1f), t.Border); y += 6f;
        }
        Section("PROPERTIES", "props", true);
        for (int i = 0; i < g.Properties.Count; i++)
        {
            var prop = g.Properties[i]; bool sel = _selectedProp == prop.Name; string id = "sg.prop.row." + i;
            var row = new UiRect(x, y, w, 30f); _leftHits[id] = row;
            bool hov = row.Contains(mouseLocal);
            p.FillRect(new UiRect(bx + row.X, by + row.Y, row.W, row.H), sel ? t.Selection : (hov ? t.Hover : UiColor.Transparent), 5f);
            UiColor pc = prop.Type switch { ShaderPropertyType.Float => EditorDraw.Hex("#6FD08C"), ShaderPropertyType.Color => EditorDraw.Hex("#E883B0"), ShaderPropertyType.Vector2 => EditorDraw.Hex("#6FD08C"), ShaderPropertyType.Vector3 => EditorDraw.Hex("#F0B44C"), _ => EditorDraw.Hex("#8C9BAE") };
            p.Circle(bx + row.X + 10f, by + row.Y + 11f, 3.6f, pc);
            p.Label(prop.Name, bx + row.X + 22f, by + row.Y + 3f, row.W - 56f, t.Text, 12.5f, sel);
            p.Label(PropertyTypeName(prop.Type), bx + row.X + 22f, by + row.Y + 16f, row.W - 56f, t.TextDim, 10.5f, false, true);
            p.DrawIcon("close", bx + row.Right - 22f, by + row.Y + 8f, 12f, hov ? t.Text : t.TextDim);
            y += 32f;
        }
        if (g.Properties.Count == 0) { p.Label("No properties yet.", bx + x, by + y, w, t.TextDisabled, 12f); y += 22f; }
        y += 10f;
        Section("SURFACE", "surface", false);
        var surf = g.SurfaceNode;
        if (surf != null)
        {
            string[] domains = { "Opaque", "Transparent", "Unlit" };
            p.Label("Domain", bx + x, by + y, 70f, t.TextDim, 12f);
            for (int i = 0; i < domains.Length; i++)
            {
                var dr = new UiRect(x + 72f + i * 54f, y - 2f, 52f, 22f); _leftHits["sg_domain." + i] = dr;
                bool on = (int)surf.Domain == i;
                p.FillRect(new UiRect(bx + dr.X, by + dr.Y, dr.W, dr.H), on ? t.AccentSoft : (dr.Contains(mouseLocal) ? t.Hover : t.ButtonBg), 4f);
                p.Label(domains[i], bx + dr.X, CY(by + dr.Center.Y, 10.5f), dr.W, on ? t.Accent : t.Text, 10.5f, on, false, 1);
            }
            y += 30f;
            void Flag(string label, ShaderPassFlags flag)
            {
                var fr = new UiRect(x, y, w, 24f); _leftHits["sg_pass." + flag] = fr;
                bool on = (surf.Passes & flag) != 0;
                p.FillRect(new UiRect(bx + fr.X + 2f, by + fr.Y + 4f, 14f, 14f), on ? t.Accent : t.InputBg, 3f);
                p.StrokeRect(new UiRect(bx + fr.X + 2f, by + fr.Y + 4f, 14f, 14f), on ? t.Accent : t.Border, 1f, 3f);
                if (on) p.DrawIcon("check", bx + fr.X + 3f, by + fr.Y + 5f, 12f, t.InkOn(t.Accent));
                p.Label(label, bx + fr.X + 24f, CY(by + fr.Center.Y, 12f), fr.W - 28f, t.Text, 12f);
                y += 26f;
            }
            Flag("Shadow Caster pass", ShaderPassFlags.ShadowCaster);
            Flag("Depth prepass", ShaderPassFlags.DepthPrepass);
        }
        y += 8f;
        Section("STATS", "stats", false);
        p.Label($"{g.Nodes.Count} nodes · {g.Links.Count} links", bx + x, by + y, w, t.TextDim, 12f); y += 20f;
        p.Label($"{g.Properties.Count} exposed properties", bx + x, by + y, w, t.TextDim, 12f); y += 20f;
        _bbHeight = MathF.Max(300f, y + 20f);
    }

    private void BlackboardPressed(BlackboardBody body, Vector2 local)
    {
        var g = _graph; if (g == null) return;
        if (_leftHits.TryGetValue("sg_addprop", out var ap) && ap.Contains(local))
        {
            var anchor = new UiRect(body.Bounds.X + ap.X, body.Bounds.Y + ap.Bottom + 2f, ap.W, 22f);
            var items = new List<MenuItemModel>
            {
                new("Float", () => AddProperty(ShaderPropertyType.Float)),
                new("Color", () => AddProperty(ShaderPropertyType.Color)),
                new("Vector2", () => AddProperty(ShaderPropertyType.Vector2)),
                new("Vector3", () => AddProperty(ShaderPropertyType.Vector3)),
                new("Texture2D", () => AddProperty(ShaderPropertyType.Texture2D)),
            };
            _propMenuHandle = MenuPopup.Show(Ui, anchor, items, 170f, "sg_addprop.item.");
            return;
        }
        for (int i = 0; i < g.Properties.Count; i++)
        {
            if (!_leftHits.TryGetValue("sg.prop.row." + i, out var row) || !row.Contains(local)) continue;
            var prop = g.Properties[i];
            if (local.X >= row.Right - 30f) { DeleteProperty(prop); return; }
            _selectedProp = prop.Name; _selectedNodeId = -1; _selectedLink = -1; _inspKey = ""; InvalidateLayout(); return;
        }
        var surf = g.SurfaceNode;
        if (surf != null)
        {
            for (int i = 0; i < 3; i++) if (_leftHits.TryGetValue("sg_domain." + i, out var dr) && dr.Contains(local)) { surf.Domain = (ShaderDomain)i; MarkDirty(); return; }
            foreach (var flag in new[] { ShaderPassFlags.ShadowCaster, ShaderPassFlags.DepthPrepass })
                if (_leftHits.TryGetValue("sg_pass." + flag, out var fr) && fr.Contains(local)) { if ((surf.Passes & flag) != 0) surf.Passes &= ~flag; else surf.Passes |= flag; MarkDirty(); return; }
        }
    }

    private void AddProperty(ShaderPropertyType type)
    {
        string baseName = type switch { ShaderPropertyType.Float => "floatValue", ShaderPropertyType.Color => "color", ShaderPropertyType.Vector2 => "uvValue", ShaderPropertyType.Vector3 => "vector3Value", _ => "texture" };
        string name = baseName; int k = 1; while (_graph.FindProperty(name) != null) name = baseName + (++k);
        var prop = new ShaderProperty { Name = name, DisplayName = name, Type = type, ColorDefault = new Color4(1, 1, 1, 1) };
        _graph.Properties.Add(prop);
        _selectedProp = name; _selectedNodeId = -1; _selectedLink = -1; _inspKey = ""; MarkDirty(); InvalidateLayout();
    }

    private void DeleteProperty(ShaderProperty prop)
    {
        _graph.Properties.Remove(prop);
        _graph.Nodes.RemoveAll(n => (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample") && n.PropertyName == prop.Name);
        _graph.Links.RemoveAll(l => _graph.FindNode(l.FromNode) == null || _graph.FindNode(l.ToNode) == null);
        if (_selectedProp == prop.Name) { _selectedProp = null; _inspKey = ""; }
        MarkDirty(); InvalidateLayout();
    }

    // ================================================================ canvas painting
    private Vector2 CanvasOrigin => new(Bounds.X + _canvasRect.X, Bounds.Y + _canvasRect.Y);

    private void PaintCanvas(GraphCanvas canvas, UiPainter p)
    {
        var t = T; var g = _graph; if (g == null) return;
        var r = canvas.Bounds; var world = CanvasOrigin; float W = r.W, H = r.H;
        p.PushClip(r);
        p.FillRect(r, t.NodeCanvasBg);
        PublishRegion("sg.canvas", r);
        if (_needFit && W > 40)
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var n in g.Nodes)
            {
                var l = Layout(n);
                minX = MathF.Min(minX, n.X); minY = MathF.Min(minY, n.Y); maxX = MathF.Max(maxX, n.X + l.W); maxY = MathF.Max(maxY, n.Y + l.H);
            }
            if (minX > maxX) { minX = 0; minY = 0; maxX = 800; maxY = 600; }
            _view.Fit(new UiRect(0, 0, W, H), minX, minY, maxX, maxY, 48f); _needFit = false;
        }
        float spacing = 32f * _view.Zoom; if (spacing < 12f) spacing *= 2f;
        float ox = r.X + ((_view.Pan.X % spacing) + spacing) % spacing, oy = r.Y + ((_view.Pan.Y % spacing) + spacing) % spacing;
        for (float gx = ox; gx < r.Right; gx += spacing) for (float gy = oy; gy < r.Bottom; gy += spacing) p.FillRect(gx, gy, 1.4f, 1.4f, t.NodeGrid.WithAlpha(0.28f));

        Vector2 G2S(Vector2 gp) => new(world.X + _view.Pan.X + gp.X * _view.Zoom, world.Y + _view.Pan.Y + gp.Y * _view.Zoom);
        _nodeHitRects.Clear();

        // links
        for (int i = 0; i < g.Links.Count; i++)
        {
            var l = g.Links[i]; var from = g.FindNode(l.FromNode); var to = g.FindNode(l.ToNode); if (from == null || to == null) continue;
            var lp = Layout(from); var lt = Layout(to);
            int fi = Array.FindIndex(ShaderNodeRegistry.Get(from.Type)?.Outputs ?? Array.Empty<ShaderPortDef>(), p => p.Name == l.FromPort);
            int ti = Array.FindIndex(ShaderNodeRegistry.Get(to.Type)?.Inputs ?? Array.Empty<ShaderPortDef>(), p => p.Name == l.ToPort);
            if (fi < 0 || ti < 0) continue;
            var a = G2S(lp.Out[fi]); var b = G2S(lt.In[ti]);
            var pt = PortType(from, l.FromPort, true);
            UiColor col = PortColor(pt);
            if (i == _selectedLink) col = EditorDraw.Hex("#FFD866");
            EditorDraw.Bezier(p, a, b, col.WithAlpha(i == _selectedLink ? 1f : 0.85f), i == _selectedLink ? 2.6f : 1.9f, 0f, false, false);
            p.Circle(a.X, a.Y, 2.6f, col); p.Circle(b.X, b.Y, 2.6f, col);
        }
        // in-progress link
        if (_linkFromNode >= 0 && _linkFromPort != null)
        {
            var from = g.FindNode(_linkFromNode);
            if (from != null)
            {
                var lp = Layout(from);
                int fi = Array.FindIndex(ShaderNodeRegistry.Get(from.Type)?.Outputs ?? Array.Empty<ShaderPortDef>(), q => q.Name == _linkFromPort);
                if (fi >= 0)
                {
                    var a = G2S(lp.Out[fi]); var b = Ui.PointerPosition;
                    EditorDraw.Bezier(p, a, b, EditorDraw.Hex("#6FD08C"), 2.2f, 0f, true, false);
                }
            }
        }
        // nodes
        foreach (var n in g.Nodes) DrawNode(p, n, world);

        // help
        string hint = "RMB: add node / delete  ·  Space+LMB / Alt+LMB / RMB-drag: pan  ·  Wheel: zoom  ·  Drag port: connect";
        float hw = MathF.Min(TW(hint, 11f) + 20f, W - 20f);
        p.FillRect(new UiRect(r.X + 10f, r.Bottom - 26f, hw, 20f), t.PopupBg.WithAlpha(0.72f), 5f);
        p.Label(hint, r.X + 20f, CY(r.Bottom - 16f, 11f), hw - 20f, t.TextDim, 11f);
        p.PopClip();
    }

    private void DrawNode(UiPainter p, ShaderNode node, Vector2 world)
    {
        var t = T; var def = ShaderNodeRegistry.Get(node.Type); if (def == null) return; var lay = Layout(node);
        var pos = new Vector2(world.X + _view.Pan.X + node.X * _view.Zoom, world.Y + _view.Pan.Y + node.Y * _view.Zoom);
        float w = lay.W * _view.Zoom, h = lay.H * _view.Zoom; var rect = new UiRect(pos.X, pos.Y, w, h); bool selected = node.Id == _selectedNodeId || (node.Type is "Property.Float" or "Property.Color" or "Property.Vector2" or "Property.Vector3" or "Texture.Sample") && _selectedProp != null && node.PropertyName == _selectedProp;
        UiColor catCol = (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample") ? EditorDraw.Hex("#3BA55D") : EditorDraw.Hex("#" + (def.ColorHex & 0xFFFFFF).ToString("X6"));
        float rad = 8f * MathF.Max(0.7f, _view.Zoom);
        p.Shadow(new UiRect(rect.X, rect.Y + 3f, rect.W, rect.H), rad, 9f, 0.65f);
        p.FillRect(rect, EditorDraw.Hex("#252D38"), rad);
        float hh = 28f * _view.Zoom;
        UiColor hdr = new(catCol.R * 0.62f, catCol.G * 0.62f, catCol.B * 0.62f, 1f);
        p.FillRect(new UiRect(rect.X, rect.Y, rect.W, hh), hdr, rad);
        p.FillRect(new UiRect(rect.X, rect.Y + hh - rad, rect.W, rad), hdr);
        p.FillRect(new UiRect(rect.X + 6f, rect.Y + 1f, MathF.Max(1f, rect.W - 12f), 2.5f * MathF.Max(0.6f, _view.Zoom)), catCol, 2f);
        p.StrokeRect(rect, selected ? UiColor.White : new UiColor(0, 0, 0, 0.45f), selected ? 2f : 1f, rad);
        float fs = Math.Clamp(t.SmallFontSize * _view.Zoom + 1.5f, 8.5f, 14f);
        p.Label(NodeTitle(node), rect.X + 9f, CY(rect.Y + hh * 0.5f + 1f, fs, true), MathF.Max(10f, rect.W - 18f), UiColor.White, fs, true);
        float ps = Math.Clamp(t.SmallFontSize * _view.Zoom - 0.5f, 7.5f, 12.5f);
        float pinR = Math.Clamp(4.6f * _view.Zoom, 3.6f, 6f);
        for (int i = 0; i < def.Inputs.Length; i++)
        {
            var port = def.Inputs[i]; var sp = new Vector2(world.X + _view.Pan.X + lay.In[i].X * _view.Zoom, world.Y + _view.Pan.Y + lay.In[i].Y * _view.Zoom); var col = PortColor(port.Type);
            bool connected = _graph.Links.Any(l => l.ToNode == node.Id && l.ToPort == port.Name);
            p.Circle(sp.X, sp.Y, pinR + 1.4f, EditorDraw.Hex("#151B23")); p.Circle(sp.X, sp.Y, pinR, connected ? col : col.WithAlpha(0.75f));
            if (_view.Zoom > 0.5f) p.Label(port.Name + (port.Type is ShaderPortType.Any or ShaderPortType.Float ? "" : ":" + PortTypeName(port.Type)), sp.X + 11f, CY(sp.Y, ps), MathF.Max(10f, rect.Right - sp.X - 18f), EditorDraw.Hex("#C4CEDC"), ps);
        }
        for (int i = 0; i < def.Outputs.Length; i++)
        {
            var port = def.Outputs[i]; var sp = new Vector2(world.X + _view.Pan.X + lay.Out[i].X * _view.Zoom, world.Y + _view.Pan.Y + lay.Out[i].Y * _view.Zoom); var col = PortColor(port.Type);
            bool connected = _graph.Links.Any(l => l.FromNode == node.Id && l.FromPort == port.Name);
            p.Circle(sp.X, sp.Y, pinR + 1.4f, EditorDraw.Hex("#151B23")); p.Circle(sp.X, sp.Y, pinR, connected ? col : col.WithAlpha(0.75f));
            if (_view.Zoom > 0.5f) p.Label(port.Name + (port.Type is ShaderPortType.Any or ShaderPortType.Float ? "" : ":" + PortTypeName(port.Type)), rect.X + 10f, CY(sp.Y, ps), MathF.Max(10f, sp.X - rect.X - 20f), EditorDraw.Hex("#C4CEDC"), ps, false, false, 2);
        }
        if (node.Type == "Master.Surface")
        {
            string tag = node.Domain switch { ShaderDomain.Opaque => "Opaque · PBR", ShaderDomain.Transparent => "Transparent · PBR", _ => "Unlit" };
            string passes = (node.Passes.HasFlag(ShaderPassFlags.ShadowCaster) ? "Shadow " : "") + (node.Passes.HasFlag(ShaderPassFlags.DepthPrepass) ? "Depth" : "");
            var fr = new UiRect(rect.X + 10f, rect.Y + h - 34f * _view.Zoom, MathF.Max(10f, rect.W - 20f), 26f * _view.Zoom);
            p.FillRect(fr, EditorDraw.Hex("#1A212B"), 4f);
            p.Label(tag + (passes.Length > 0 ? "  ·  " + passes.Trim() : "  ·  color pass only"), fr.X + 6f, CY(fr.Center.Y, ps), MathF.Max(10f, fr.W - 12f), EditorDraw.Hex("#9FB0C4"), ps);
        }
        else if (node.Type == "Master.Vertex")
        {
            p.Label("Position Offset (object space)", rect.X + 10f, rect.Y + 30f * _view.Zoom + 3f, MathF.Max(10f, rect.W - 20f), EditorDraw.Hex("#8A97A8"), ps);
        }
        else if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample")
        {
            var prop = _graph.FindProperty(node.PropertyName);
            string sub = prop == null ? "⚠ missing property" : (node.Type == "Texture.Sample" ? $"Texture2D · {prop.Name}" : $"{PropertyTypeName(prop.Type)} uniform");
            p.Label(sub, rect.X + 10f, rect.Y + 30f * _view.Zoom + 4f, MathF.Max(10f, rect.W - 20f), prop == null ? EditorDraw.Hex("#FF8A80") : EditorDraw.Hex("#8FA3B8"), ps);
        }
        _nodeHitRects[node.Id] = rect;
    }

    // ================================================================ port / node hit testing
    private struct PortHit { public int NodeId; public string Port; public bool IsOutput; }

    private PortHit? FindPortAt(Vector2 screenMouse)
    {
        var world = CanvasOrigin;
        foreach (var n in _graph.Nodes)
        {
            var def = ShaderNodeRegistry.Get(n.Type); if (def == null) continue; var lay = Layout(n);
            for (int i = 0; i < def.Inputs.Length; i++)
            {
                var sp = new Vector2(world.X + _view.Pan.X + lay.In[i].X * _view.Zoom, world.Y + _view.Pan.Y + lay.In[i].Y * _view.Zoom);
                if (Vector2.Distance(sp, screenMouse) <= 9f) return new PortHit { NodeId = n.Id, Port = def.Inputs[i].Name, IsOutput = false };
            }
            for (int i = 0; i < def.Outputs.Length; i++)
            {
                var sp = new Vector2(world.X + _view.Pan.X + lay.Out[i].X * _view.Zoom, world.Y + _view.Pan.Y + lay.Out[i].Y * _view.Zoom);
                if (Vector2.Distance(sp, screenMouse) <= 9f) return new PortHit { NodeId = n.Id, Port = def.Outputs[i].Name, IsOutput = true };
            }
        }
        return null;
    }

    private ShaderNode FindNodeAtScreen(Vector2 screenMouse)
    {
        var world = CanvasOrigin;
        for (int i = _graph.Nodes.Count - 1; i >= 0; i--)
        {
            var n = _graph.Nodes[i]; var lay = Layout(n);
            var pos = new Vector2(world.X + _view.Pan.X + n.X * _view.Zoom, world.Y + _view.Pan.Y + n.Y * _view.Zoom);
            var r = new UiRect(pos.X, pos.Y, lay.W * _view.Zoom, lay.H * _view.Zoom);
            if (r.Contains(screenMouse)) return n;
        }
        return null;
    }

    private int FindLinkAt(Vector2 screenMouse)
    {
        var world = CanvasOrigin; int best = -1; float bestD = 8f;
        for (int i = 0; i < _graph.Links.Count; i++)
        {
            var l = _graph.Links[i]; var from = _graph.FindNode(l.FromNode); var to = _graph.FindNode(l.ToNode); if (from == null || to == null) continue;
            var lp = Layout(from); var lt = Layout(to);
            int fi = Array.FindIndex(ShaderNodeRegistry.Get(from.Type)?.Outputs ?? Array.Empty<ShaderPortDef>(), p => p.Name == l.FromPort);
            int ti = Array.FindIndex(ShaderNodeRegistry.Get(to.Type)?.Inputs ?? Array.Empty<ShaderPortDef>(), p => p.Name == l.ToPort);
            if (fi < 0 || ti < 0) continue;
            var a = new Vector2(world.X + _view.Pan.X + lp.Out[fi].X * _view.Zoom, world.Y + _view.Pan.Y + lp.Out[fi].Y * _view.Zoom);
            var b = new Vector2(world.X + _view.Pan.X + lt.In[ti].X * _view.Zoom, world.Y + _view.Pan.Y + lt.In[ti].Y * _view.Zoom);
            float d = EditorDraw.DistToBezier(screenMouse, a, b, 0f);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private bool CanConnect(int outNodeId, string outPort, int inNodeId, string inPort)
    {
        if (outNodeId == inNodeId) return false;
        var from = _graph.FindNode(outNodeId); var to = _graph.FindNode(inNodeId);
        if (from == null || to == null) return false;
        var a = PortType(from, outPort, true); var b = PortType(to, inPort, false);
        return a == ShaderPortType.Any || b == ShaderPortType.Any || a == b;
    }

    private ShaderNode CreateNodeAt(string type, Vector2 graphPos)
    {
        var def = ShaderNodeRegistry.Get(type); if (def == null) return null;
        var node = _graph.AddNode(type, MathF.Round(graphPos.X / 8f) * 8f, MathF.Round(graphPos.Y / 8f) * 8f);
        if (type.StartsWith("Property.") || type == "Texture.Sample")
        {
            var prop = _graph.Properties.FirstOrDefault(p => NodePropertyKind(p.Type) == type);
            if (prop == null && type == "Property.Float") { prop = _graph.Properties.FirstOrDefault(p => p.Type == ShaderPropertyType.Float); }
            node.PropertyName = prop?.Name ?? "";
        }
        else if (type == "Const.Float") node.FloatValue = 0f;
        _selectedNodeId = node.Id; _selectedLink = -1; _selectedProp = null; _inspKey = ""; MarkDirty(); InvalidateLayout();
        return node;
    }

    private void DeleteSelected()
    {
        bool changed = false;
        if (_selectedNodeId >= 0)
        {
            var n = _graph.FindNode(_selectedNodeId);
            if (n != null && ShaderNodeRegistry.Get(n.Type)?.Deletable != false)
            {
                _graph.Nodes.Remove(n); _graph.Links.RemoveAll(l => l.FromNode == n.Id || l.ToNode == n.Id);
                _selectedNodeId = -1; changed = true;
            }
        }
        else if (_selectedLink >= 0 && _selectedLink < _graph.Links.Count) { _graph.Links.RemoveAt(_selectedLink); _selectedLink = -1; changed = true; }
        if (changed) { _inspKey = ""; MarkDirty(); InvalidateLayout(); }
    }

    // ================================================================ canvas input
    private void CanvasPressed(PointerEvent e)
    {
        if (_graph == null) return;
        Focus();
        if (e.Button == UiMouseButton.Right) return;
        if (e.Button == UiMouseButton.Middle || (e.Button == UiMouseButton.Left && (Ui.IsKeyDown(UiKey.Space) || e.HasAlt)))
        { if (_view.OnPressed(Ui, e.Position, e.Button, true)) { _canvas.CapturePointer(); e.Handle(); } return; }
        if (e.Button != UiMouseButton.Left) return;
        var port = FindPortAt(e.Position);
        if (port.HasValue)
        {
            _linkFromNode = port.Value.NodeId; _linkFromPort = port.Value.Port; _linkFromOutput = port.Value.IsOutput;
            _selectedNodeId = -1; _selectedLink = -1; _inspKey = "";
            _canvas.CapturePointer(); e.Handle(); return;
        }
        var node = FindNodeAtScreen(e.Position);
        if (node != null)
        {
            _selectedNodeId = node.Id; _selectedLink = -1; _selectedProp = null; _inspKey = "";
            _graph.Nodes.Remove(node); _graph.Nodes.Add(node);
            var world = CanvasOrigin;
            _dragNodeId = node.Id; _dragOffset = new Vector2((e.Position.X - world.X - _view.Pan.X) / _view.Zoom - node.X, (e.Position.Y - world.Y - _view.Pan.Y) / _view.Zoom - node.Y); _dragMoved = false;
            _canvas.CapturePointer(); e.Handle(); return;
        }
        int link = FindLinkAt(e.Position);
        _selectedNodeId = -1; _selectedProp = null; _selectedLink = link; _inspKey = "";
        e.Handle();
    }

    private void CanvasMoved(PointerEvent e)
    {
        if (_graph == null) return;
        if (_view.OnMove(Ui, e.Position)) return;
        if (_dragNodeId >= 0 && Ui.LeftDown)
        {
            var n = _graph.FindNode(_dragNodeId); if (n == null) { _dragNodeId = -1; return; }
            var world = CanvasOrigin;
            n.X = (e.Position.X - world.X - _view.Pan.X) / _view.Zoom - _dragOffset.X;
            n.Y = (e.Position.Y - world.Y - _view.Pan.Y) / _view.Zoom - _dragOffset.Y;
            _dragMoved = true; MarkDirty();
        }
    }

    private void CanvasReleased(PointerEvent e)
    {
        if (_graph == null) return;
        if (e.Button == UiMouseButton.Right)
        {
            bool click = _view.ConsumeRightClick(e.Position, out _);
            _view.OnReleased(e.Button);
            if (click) OpenCanvasMenu(e.Position);
            return;
        }
        if (_linkFromNode >= 0 && e.Button == UiMouseButton.Left)
        {
            var port = FindPortAt(e.Position);
            if (port.HasValue && port.Value.IsOutput != _linkFromOutput)
            {
                int outNode = _linkFromOutput ? _linkFromNode : port.Value.NodeId; string outPort = _linkFromOutput ? _linkFromPort : port.Value.Port;
                int inNode = _linkFromOutput ? port.Value.NodeId : _linkFromNode; string inPort = _linkFromOutput ? port.Value.Port : _linkFromPort;
                if (CanConnect(outNode, outPort, inNode, inPort))
                {
                    _graph.Connect(outNode, outPort, inNode, inPort); MarkDirty();
                    _selectedLink = _graph.Links.Count - 1; _inspKey = "";
                }
                else St.Hint("Incompatible port types");
            }
            _linkFromNode = -1; _linkFromPort = null; _canvas.ReleasePointer();
        }
        if (_dragNodeId >= 0 && e.Button == UiMouseButton.Left)
        {
            var n = _graph.FindNode(_dragNodeId);
            if (_dragMoved && n != null) { n.X = MathF.Round(n.X / 8f) * 8f; n.Y = MathF.Round(n.Y / 8f) * 8f; MarkDirty(); }
            _dragNodeId = -1; _canvas.ReleasePointer();
        }
        _view.OnReleased(e.Button);
    }

    private void CanvasWheel(WheelEvent e)
    {
        if (_graph == null || Ui.IsEditing) return;
        _view.ZoomAt(e.Position - CanvasOrigin, e.DeltaY); e.Handle();
    }

    private void CanvasKey(KeyEvent e)
    {
        if (_graph == null || Ui.IsEditing) return;
        if (e.Key == UiKey.Delete || e.Key == UiKey.Backspace) { DeleteSelected(); e.Handle(); }
        else if (e.Key == UiKey.F && (e.Modifiers & (UiModifiers.Ctrl | UiModifiers.Alt)) == 0) { _needFit = true; e.Handle(); }
    }

    private void OpenCanvasMenu(Vector2 screen)
    {
        var world = CanvasOrigin;
        var graphPos = new Vector2((screen.X - world.X - _view.Pan.X) / _view.Zoom, (screen.Y - world.Y - _view.Pan.Y) / _view.Zoom);
        var node = FindNodeAtScreen(screen);
        if (node != null)
        {
            _selectedNodeId = node.Id; _selectedLink = -1; _inspKey = "";
            var items = new List<MenuItemModel>();
            if (ShaderNodeRegistry.Get(node.Type)?.Deletable != false) items.Add(new("Delete Node", DeleteSelected) { Icon = "trash", Shortcut = "Del" });
            foreach (var l in _graph.Links.Where(l => l.FromNode == node.Id || l.ToNode == node.Id).ToList())
                items.Add(new("Disconnect " + l.FromPort + " → " + l.ToPort, () => { _graph.Links.Remove(l); MarkDirty(); _inspKey = ""; }));
            if (items.Count > 0) MenuPopup.ShowAtPointer(Ui, items, 240f, "sg.ctx.");
            return;
        }
        int linkIdx = FindLinkAt(screen);
        if (linkIdx >= 0)
        {
            _selectedLink = linkIdx; _selectedNodeId = -1; _inspKey = "";
            MenuPopup.ShowAtPointer(Ui, new List<MenuItemModel> { new("Delete Link", DeleteSelected) { Icon = "trash" }, new("Disconnect Link", () => { _selectedLink = linkIdx; DeleteSelected(); }) { Icon = "close" } }, 210f, "sg.ctx.");
            return;
        }
        OpenAddNode(screen.X, screen.Y, graphPos);
    }

    // ================================================================ add node popup
    private void OpenAddNode(float screenX, float screenY, Vector2 graphPos)
    {
        if (_graph == null) return;
        _addNodeHandle?.Close();
        _addGraphPos = graphPos; _addSearch = "";
        var popup = new AddNodePopup(this);
        const float w = 320f, h = 400f;
        float x = Math.Clamp(screenX, 4f, MathF.Max(4f, Ui.Width - w - 4f));
        float y = Math.Clamp(screenY, 4f, MathF.Max(4f, Ui.Height - h - 4f));
        _addNodeHandle = Ui.Overlay.Show(popup, new OverlayOptions { Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(x, y, w, h), ClampToViewport = false, AutoFocus = true, Closed = () => { _addNodeHandle = null; } });
    }

    private sealed class AddNodePopup : PopupPanelBase
    {
        private readonly ShaderGraphPanel _p; private readonly TextField _search; private readonly NodeList _list;
        public AddNodePopup(ShaderGraphPanel panel) : base(panel.App)
        {
            _p = panel; PanelW = 320f; PanelH = 400f; Name = "sg_addnode";
            _search = new TextField { Name = "sg_add_search", Placeholder = "Search nodes…" };
            _list = new NodeList(this) { Name = "sg_addnode_list" };
            AddRange(_search, _list);
        }
        protected override void ArrangeChildren(UiRect c)
        {
            PlaceChild(_search, 10f, 10f, PanelW - 20f, 28f);
            PlaceChild(_list, 4f, 46f, PanelW - 8f, PanelH - 54f);
        }
        protected override void PaintContent(UiPainter p) { }
        public string Query => (_search.Text ?? "").Trim().ToLowerInvariant();
        private sealed class NodeList : Widget
        {
            private readonly AddNodePopup _popup;
            public NodeList(AddNodePopup popup) { _popup = popup; Focusable = true; ClipChildren = true; }
            protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
            protected override void OnPaint(UiPainter p) => _popup.PaintList(this, p);
            public override void OnClick(PointerEvent e) { _popup.ClickList(e.Position - new Vector2(Bounds.X, Bounds.Y)); e.Handle(); }
            public override void OnPointerWheel(WheelEvent e) => _popup.Wheel(e);
        }
        private float _scroll;
        private const float RowH = 26f;
        private readonly List<(UiRect local, string type, string id)> _rows = new();
        private List<ShaderNodeDef> Filtered()
        {
            string q = Query;
            return ShaderNodeRegistry.All.Where(d => q.Length == 0 || d.Title.ToLowerInvariant().Contains(q) || d.Category.ToLowerInvariant().Contains(q) || d.Type.ToLowerInvariant().Contains(q)).ToList();
        }
        private void Wheel(WheelEvent e)
        {
            float h = PanelH - 54f; float contentH = Filtered().Count * RowH + 8f;
            _scroll = Math.Clamp(_scroll - e.DeltaY * 40f, 0f, MathF.Max(0f, contentH - h)); e.Handle();
        }
        private void PaintList(Widget list, UiPainter p)
        {
            var t = T; float w = list.Bounds.W, h = list.Bounds.H; var bx = list.Bounds.X; var by = list.Bounds.Y;
            var defs = Filtered(); float contentH = MathF.Max(h, defs.Count * RowH + 8f);
            _scroll = Math.Clamp(_scroll, 0f, MathF.Max(0f, contentH - h));
            var mouseLocal = Ui.PointerPosition - new Vector2(bx, by);
            p.PushClip(list.Bounds);
            _rows.Clear();
            if (defs.Count == 0) p.Label("No matching nodes.", bx + 12f, by + 8f, w - 24f, t.TextDim, 12f);
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i]; var row = new UiRect(2f, 4f + i * RowH - _scroll, w - 4f, RowH);
                if (row.Bottom < 0 || row.Y > h) continue;
                bool hov = row.Contains(mouseLocal);
                p.FillRect(new UiRect(bx + row.X, by + row.Y, row.W, row.H), hov ? t.Hover : UiColor.Transparent, 4f);
                UiColor cat = EditorDraw.Hex("#" + (d.ColorHex & 0xFFFFFF).ToString("X6"));
                p.Circle(bx + row.X + 10f, by + row.Center.Y, 3.4f, cat);
                p.Label(d.Title, bx + row.X + 20f, by + row.Center.Y - 12.5f * 0.62f, row.W - 96f, t.Text, 12.5f);
                p.Label(d.Category, bx + row.X, by + row.Center.Y - 10.5f * 0.62f, row.W - 10f, t.TextDim, 10.5f, false, false, 2);
                string id = "sg_addnode.row." + i;
                PublishRegion(id, new UiRect(bx + row.X, by + row.Y, row.W, row.H));
                _rows.Add((row, d.Type, id));
            }
            p.PopClip();
        }
        private void ClickList(Vector2 local)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!_rows[i].local.Contains(local)) continue;
                string type = _rows[i].type; var gp = _p._addGraphPos;
                _p._addNodeHandle?.Close();
                _p.CreateNodeAt(type, gp);
                return;
            }
        }
    }

    // ================================================================ inspector
    private readonly List<(string text, float x, float y, float w, UiColor c, float fs, bool bold, bool mono)> _drawLabels = new();
    private readonly List<(UiRect rect, Action act)> _hitRects = new();
    private readonly Dictionary<int, Func<string>> _kv = new();

    private string ComputeInspKey()
    {
        if (_graph == null) return "none";
        string ctl = CurrentGraph.Guid;
        if (_selectedNodeId >= 0)
        {
            var n = _graph.FindNode(_selectedNodeId); if (n == null) return "none";
            var lk = _graph.Links.Where(l => l.FromNode == n.Id || l.ToNode == n.Id).Select(l => l.FromNode + ":" + l.FromPort + ">" + l.ToNode + ":" + l.ToPort);
            return $"node:{ctl}:{n.Id}:{n.Type}:{n.PropertyName}:{n.FloatValue}:{n.Vector2Value}:{n.Vector3Value}:{n.Domain}:{n.Passes}:{_graph.Properties.Count}:{string.Join(",", lk)}";
        }
        if (_selectedLink >= 0 && _selectedLink < _graph.Links.Count) { var l = _graph.Links[_selectedLink]; return $"link:{ctl}:{_selectedLink}:{l.FromNode}:{l.FromPort}:{l.ToNode}:{l.ToPort}"; }
        if (_selectedProp != null) { var pr = _graph.FindProperty(_selectedProp); return pr == null ? "none" : $"prop:{ctl}:{pr.Name}:{pr.Type}:{pr.FloatDefault}:{pr.ColorDefault}:{pr.Vector2Default}:{pr.Vector3Default}:{pr.SRGB}:{_graph.Nodes.Count(n => n.PropertyName == pr.Name && (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample"))}"; }
        return $"summary:{ctl}:{_graph.Nodes.Count}:{_graph.Links.Count}:{_graph.Properties.Count}";
    }

    public override void OnTick(float dt) { base.OnTick(dt); if (ComputeInspKey() != _inspKey) InvalidateLayout(); }

    private void EnsureInspector()
    {
        string key = ComputeInspKey();
        if (key == _inspKey) return;
        _inspKey = key;
        _inspContent.Clear(); _drawLabels.Clear(); _hitRects.Clear(); _kv.Clear();
        if (_graph == null) { _inspContent.Height = Length.Px(200f); _inspContentH = 200f; return; }
        float w = MathF.Max(60f, _inspRect.W - 26f); const float x = 12f; float y = 12f;
        void Lbl(string s, float lx, float ly, float lw, UiColor c, float fs = 0f, bool bold = false, bool mono = false) => _drawLabels.Add((s, lx, ly, lw, c, fs, bold, mono));
        void Add(Widget widget, float wx, float wy, float ww, float hh) { _inspContent.Add(widget); _inspContent.Place(widget, wx, wy, ww, hh); }
        void TextFieldAt(string name, float tx, float ty, float tw, Func<string> get, Action<string> set, string ph = "")
        { var f = new TextField { Name = name, Placeholder = ph }; f.BindText(get, set); f.Submitted = set; Add(f, tx, ty, tw, 27f); }
        void NumAt(string name, float tx, float ty, float tw, Func<float> get, Action<float> set, float speed, float min, float max, string fmt, string prefix = null, UiColor? pc = null)
        { var nf = new NumericField { Name = name, Speed = speed, Min = min, Max = max, Format = fmt, Prefix = prefix ?? "", PrefixColor = pc }; nf.BindValue(get, set); Add(nf, tx, ty, tw, 25f); }
        void BtnAt(string name, float tx, float ty, float tw, string label, Action onClick, string icon = null) { Add(new Button(label, onClick, ButtonVariant.Default, icon) { Name = name }, tx, ty, tw, 28f); }
        void Section(string title) { Lbl(title, x, y, w, T.TextDim, 11.5f, true); y += 22f; }
        void KeyValue(string label, Func<string> value) { int idx = _drawLabels.Count; Lbl(label, x, y, 92f, T.TextDim, 12f); Lbl("", x + 94f, y, w - 94f, T.Text, 12f, false, true); _kv[idx + 1] = value; y += 22f; }

        var node = _selectedNodeId >= 0 ? _graph.FindNode(_selectedNodeId) : null;
        var link = _selectedLink >= 0 && _selectedLink < _graph.Links.Count ? _graph.Links[_selectedLink] : null;
        var prop = _selectedProp != null ? _graph.FindProperty(_selectedProp) : null;

        if (node != null)
        {
            var def = ShaderNodeRegistry.Get(node.Type);
            Section("NODE");
            Lbl(def?.Title ?? node.Type, x, y, w, T.Text, 14f, true); y += 24f;
            Lbl(node.Type + "  ·  #" + node.Id, x, y, w, T.TextDim, 11.5f, false, true); y += 22f;
            if (node.Type == "Const.Float")
            {
                Lbl("Value", x, y + 5f, 70f, T.TextDim, 13f);
                NumAt("sg_nf", x + 72f, y, w - 72f, () => node.FloatValue, v => { if (MathF.Abs(v - node.FloatValue) > 1e-6f) { node.FloatValue = v; MarkDirty(); } }, 0.01f, -1e6f, 1e6f, "0.###"); y += 32f;
            }
            else if (node.Type == "Const.Vector2")
            {
                Lbl("X", x, y + 5f, 14f, T.Danger, 12f, true, true); NumAt("sg_nv2x", x + 18f, y, (w - 22f) * 0.5f, () => node.Vector2Value.X, v => { var q = node.Vector2Value; q.X = v; node.Vector2Value = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###"); y += 30f;
                Lbl("Y", x, y + 5f, 14f, T.Success, 12f, true, true); NumAt("sg_nv2y", x + 18f, y, w - 18f, () => node.Vector2Value.Y, v => { var q = node.Vector2Value; q.Y = v; node.Vector2Value = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###"); y += 32f;
            }
            else if (node.Type == "Const.Vector3")
            {
                Lbl("X", x, y + 5f, 14f, T.Danger, 12f, true, true); NumAt("sg_nv3x", x + 18f, y, w - 18f, () => node.Vector3Value.X, v => { var q = node.Vector3Value; q.X = v; node.Vector3Value = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###"); y += 30f;
                Lbl("Y", x, y + 5f, 14f, T.Success, 12f, true, true); NumAt("sg_nv3y", x + 18f, y, w - 18f, () => node.Vector3Value.Y, v => { var q = node.Vector3Value; q.Y = v; node.Vector3Value = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###"); y += 30f;
                Lbl("Z", x, y + 5f, 14f, T.Accent, 12f, true, true); NumAt("sg_nv3z", x + 18f, y, w - 18f, () => node.Vector3Value.Z, v => { var q = node.Vector3Value; q.Z = v; node.Vector3Value = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###"); y += 32f;
            }
            else if (node.Type.StartsWith("Property.") || node.Type == "Texture.Sample")
            {
                var pNames = _graph.Properties.Select(q => q.Name).ToList(); if (pNames.Count == 0) pNames.Add("<no properties>");
                int cur = Math.Max(0, _graph.Properties.FindIndex(q => q.Name == node.PropertyName));
                Lbl("Property", x, y + 5f, 84f, T.TextDim, 13f);
                var dd = new Dropdown(pNames, cur) { Name = "sg_np" };
                dd.BindSelected(() => cur, i => { if (i >= 0 && i < _graph.Properties.Count) { node.PropertyName = _graph.Properties[i].Name; MarkDirty(); _inspKey = ""; } });
                Add(dd, x + 86f, y, w - 86f, 26f); y += 32f;
            }
            else if (node.Type == "Master.Surface")
            {
                Section("SURFACE OPTIONS");
                string[] domains = { "Opaque", "Transparent", "Unlit" };
                Lbl("Domain", x, y + 5f, 84f, T.TextDim, 13f);
                var dd = new Dropdown(domains, (int)node.Domain) { Name = "sg_domain" };
                dd.BindSelected(() => (int)node.Domain, i => { if (i >= 0 && i < 3) { node.Domain = (ShaderDomain)i; MarkDirty(); _inspKey = ""; } });
                Add(dd, x + 86f, y, w - 86f, 26f); y += 32f;
                string[] culls = { "Back", "Front", "Off" };
                Lbl("Cull", x, y + 5f, 84f, T.TextDim, 13f);
                var cd = new Dropdown(culls, (int)node.CullMode) { Name = "sg_cull" };
                cd.BindSelected(() => (int)node.CullMode, i => { if (i >= 0 && i < 3) { node.CullMode = (CullMode)i; MarkDirty(); _inspKey = ""; } });
                Add(cd, x + 86f, y, w - 86f, 26f); y += 32f;
                void Flag(string name, string label, ShaderPassFlags flag)
                {
                    var cb = new Checkbox(label, (node.Passes & flag) != 0) { Name = name };
                    cb.BindChecked(() => (node.Passes & flag) != 0, v => { if (v) node.Passes |= flag; else node.Passes &= ~flag; MarkDirty(); _inspKey = ""; });
                    Add(cb, x, y, w, 24f); y += 28f;
                }
                Flag("sg_pass_shadow", "Shadow Caster", ShaderPassFlags.ShadowCaster);
                Flag("sg_pass_depth", "Depth Prepass", ShaderPassFlags.DepthPrepass);
                var ac = new Checkbox("Alpha Clip", node.UseAlphaClip) { Name = "sg_clip" };
                ac.BindChecked(() => node.UseAlphaClip, v => { node.UseAlphaClip = v; MarkDirty(); _inspKey = ""; });
                Add(ac, x, y, w, 24f); y += 28f;
                if (node.UseAlphaClip)
                {
                    Lbl("Cutoff", x, y + 5f, 84f, T.TextDim, 13f);
                    NumAt("sg_cutoff", x + 86f, y, w - 86f, () => node.AlphaCutoff, v => { node.AlphaCutoff = Math.Clamp(v, 0f, 1f); MarkDirty(); }, 0.01f, 0f, 1f, "0.###"); y += 32f;
                }
            }
            else if (node.Type == "Math.Fresnel")
            {
                Lbl("Normal input uses the surface normal when unconnected.", x, y, w, T.TextDim, 11.5f); y += 34f;
            }
            // connections
            var outs = _graph.Links.Where(l => l.FromNode == node.Id).ToList();
            var ins = _graph.Links.Where(l => l.ToNode == node.Id).ToList();
            if (ins.Count + outs.Count > 0)
            {
                y += 4f; Section("CONNECTIONS");
                foreach (var l in ins)
                {
                    var fn = _graph.FindNode(l.FromNode);
                    string fromName = fn == null ? "<missing>" : NodeTitle(fn);
                    KeyValue(l.ToPort + " ←", () => fromName + "." + l.FromPort);
                }
                foreach (var l in outs)
                {
                    var tn = _graph.FindNode(l.ToNode);
                    string toName = tn == null ? "<missing>" : NodeTitle(tn);
                    KeyValue(l.FromPort + " →", () => toName + "." + l.ToPort);
                }
            }
            y += 6f;
            if (def?.Deletable != false) { BtnAt("sg_delnode", x, y, w, "Delete Node", DeleteSelected, "trash"); y += 34f; }
        }
        else if (link != null)
        {
            Section("LINK");
            var fn = _graph.FindNode(link.FromNode); var tn = _graph.FindNode(link.ToNode);
            KeyValue("From", () => (fn == null ? "<missing>" : NodeTitle(fn)) + "." + link.FromPort);
            KeyValue("To", () => (tn == null ? "<missing>" : NodeTitle(tn)) + "." + link.ToPort);
            KeyValue("Type", () => PortTypeName(fn != null ? PortType(fn, link.FromPort, true) : ShaderPortType.Any));
            y += 14f;
            Lbl("Drag from one port to another to rewire. Click a link to select it.", x, y, w, T.TextDim, 12f); y += 34f;
            BtnAt("sg_dellink", x, y, w, "Delete Link", DeleteSelected, "trash"); y += 34f;
        }
        else if (prop != null)
        {
            Section("PROPERTY");
            Lbl("Name", x, y + 5f, 80f, T.TextDim, 13f);
            TextFieldAt("sg_prop_name", x + 82f, y, w - 82f, () => prop.Name, s => { if (s != null && s != prop.Name) { prop.Name = s; _selectedProp = s; MarkDirty(); _inspKey = ""; } }, "name"); y += 32f;
            Lbl("Display", x, y + 5f, 80f, T.TextDim, 13f);
            TextFieldAt("sg_prop_disp", x + 82f, y, w - 82f, () => prop.DisplayName, s => { if (s != null && s != prop.DisplayName) { prop.DisplayName = s; MarkDirty(); _inspKey = ""; } }, "display name"); y += 32f;
            KeyValue("Type", () => PropertyTypeName(prop.Type));
            y += 4f;
            switch (prop.Type)
            {
                case ShaderPropertyType.Float:
                    Lbl("Default", x, y + 5f, 80f, T.TextDim, 13f);
                    NumAt("sg_pf", x + 82f, y, w - 82f, () => prop.FloatDefault, v => { if (MathF.Abs(v - prop.FloatDefault) > 1e-6f) { prop.FloatDefault = v; MarkDirty(); } }, 0.01f, -1e6f, 1e6f, "0.###"); y += 32f; break;
                case ShaderPropertyType.Vector2:
                    NumAt("sg_pv2x", x, y, (w - 4f) * 0.5f, () => prop.Vector2Default.X, v => { var q = prop.Vector2Default; q.X = v; prop.Vector2Default = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###", "X", T.Danger);
                    NumAt("sg_pv2y", x + (w + 4f) * 0.5f, y, (w - 4f) * 0.5f, () => prop.Vector2Default.Y, v => { var q = prop.Vector2Default; q.Y = v; prop.Vector2Default = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###", "Y", T.Success); y += 32f; break;
                case ShaderPropertyType.Vector3:
                    NumAt("sg_pv3x", x, y, w, () => prop.Vector3Default.X, v => { var q = prop.Vector3Default; q.X = v; prop.Vector3Default = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###", "X", T.Danger); y += 30f;
                    NumAt("sg_pv3y", x, y, w, () => prop.Vector3Default.Y, v => { var q = prop.Vector3Default; q.Y = v; prop.Vector3Default = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###", "Y", T.Success); y += 30f;
                    NumAt("sg_pv3z", x, y, w, () => prop.Vector3Default.Z, v => { var q = prop.Vector3Default; q.Z = v; prop.Vector3Default = q; MarkDirty(); }, 0.01f, -1e6f, 1e6f, "0.###", "Z", T.Accent); y += 32f; break;
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Texture2D:
                    Lbl(prop.Type == ShaderPropertyType.Texture2D ? "Texture defaults are sampled from the material slot." : "Color defaults are edited on material instances.", x, y, w, T.TextDim, 11.5f); y += 36f; break;
            }
            y += 6f; Section("USED BY");
            var users = _graph.Nodes.Where(n => n.PropertyName == prop.Name && (n.Type.StartsWith("Property.") || n.Type == "Texture.Sample")).ToList();
            if (users.Count == 0) { Lbl("No nodes reference this property.", x, y, w, T.TextDisabled, 12f); y += 24f; }
            else { for (int i = 0; i < users.Count && i < 8; i++) { var u = users[i]; _hitRects.Add((new UiRect(x, y, w, 22f), () => { _selectedNodeId = u.Id; _selectedProp = null; _inspKey = ""; InvalidateLayout(); })); _drawLabels.Add((NodeTitle(u) + "  (#" + u.Id + ")", x, y, w, T.Accent, 12f, false, false)); y += 24f; } }
            y += 6f;
            BtnAt("sg_delprop", x, y, w, "Delete Property", () => DeleteProperty(prop), "trash"); y += 34f;
        }
        else
        {
            Section("INSPECTOR");
            Lbl("Select a node, link or property to edit it. Drag from an output port to an input port to connect; right-click the canvas to add nodes.", x, y, w, T.TextDim, 13f); y += 66f;
            Section("GRAPH SUMMARY");
            KeyValue("Name", () => _graph.Name);
            KeyValue("Nodes", () => _graph.Nodes.Count.ToString());
            KeyValue("Links", () => _graph.Links.Count.ToString());
            KeyValue("Properties", () => _graph.Properties.Count.ToString());
            y += 8f; Section("SHORTCUTS");
            void K(string k, string d) { Lbl(k, x, y, 86f, T.Text, 11.5f, true, true); Lbl(d, x + 90f, y, MathF.Max(10f, w - 90f), T.TextDim, 11.5f); y += 25f; }
            K("RMB", "Add node / context"); K("Drag port", "Connect nodes"); K("Space+LMB", "Pan (Alt / RMB drag)"); K("Wheel", "Zoom at cursor"); K("F", "Fit graph"); K("Delete", "Delete selection");
            y += 18f;
        }
        _inspContentH = MathF.Max(_inspRect.H + 20f, y + 18f);
        _inspContent.Height = Length.Px(_inspContentH);
    }

    private void PaintInspector(UiPainter p)
    {
        var t = T; if (_graph == null) return;
        float ox = _inspContent.Bounds.X + 12f, oy = _inspContent.Bounds.Y;
        for (int i = 0; i < _drawLabels.Count; i++)
        {
            var d = _drawLabels[i]; string text = d.text;
            if (_kv.TryGetValue(i, out var g)) text = g();
            float fs = d.fs <= 0f ? t.BaseFontSize : d.fs;
            p.Label(text ?? "", ox + d.x, CY(oy + d.y + 8f, fs, d.bold, d.mono), d.w, d.c, fs, d.bold, d.mono);
        }
    }
}
