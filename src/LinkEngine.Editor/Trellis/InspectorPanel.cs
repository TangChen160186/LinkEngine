using System.Numerics;
using System.Reflection;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Trellis Inspector: object header (icon / active toggle / name field / tag &amp; layer), Transform, one section per
/// component with live two-way controls, Add Component browser and an asset header mode.
/// </summary>
public sealed class InspectorPanel : EditorPanel
{
    private readonly ScrollView _scroll;
    private readonly Body _body;
    private readonly Dictionary<string, Widget> _controls = new();
    private readonly List<DrawEntry> _draws = new();
    private readonly List<HitEntry> _hits = new();
    private string _builtKey = "";
    private float _contentH;
    private UiRect _size;
    private object _ctx; // GameObject or AssetInfo
    private AddComponentPopup _addPopup;
    private OverlayHandle _addHandle;

    private enum TKind { Section, Dim, Strong, Accent, Field, Value, Success, Warning, FieldLabel, SmallDim }

    private sealed class DrawEntry { public Func<string> Text; public float X, Y, W, Fs; public TKind Kind; public int Align; public bool Bold; public bool Mono; }
    private sealed class HitEntry
    {
        public UiRect Rect; public string Id; public Action OnClick; public Action OnDoubleClick; public Func<string> Label; public int Style;
        public UiColor? Tint; public bool Enabled = true;
    }

    private sealed class Body : SlotWidget
    {
        private readonly InspectorPanel _p; public Body(InspectorPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, _p._contentH);
        protected override void ArrangeCore(UiRect rect)
        {
            float before = _p._contentH;
            _p.BuildLayout(this, rect.W);
            ArrangeSlotChildren(rect);
            if (MathF.Abs(before - _p._contentH) > 0.5f) InvalidateLayout();
        }
        protected override void OnPaint(UiPainter p) => _p.BodyPaint(this, p);
    }

    public InspectorPanel(EditorApplication app) : base(app)
    {
        Name = "inspector.root";
        _body = new Body(this) { Name = "inspector.body" };
        _scroll = new ScrollView(_body) { Name = "inspector.scroll" };
        Add(_scroll);
    }

    protected override void OnLayout(UiRect s) { _size = s; Place(_scroll, 0, 0, s.W, s.H); }
    protected override void OnPaintPanel(UiPainter p) { }

    // ================================================================ helpers
    private void AddDraw(Func<string> text, float x, float y, float w, TKind kind, float fs = 0f, int align = 0, bool bold = false, bool mono = false)
        => _draws.Add(new DrawEntry { Text = text, X = x, Y = y, W = w, Kind = kind, Fs = fs, Align = align, Bold = bold, Mono = mono });

    private void AddDraw(string text, float x, float y, float w, TKind kind, float fs = 0f, int align = 0, bool bold = false, bool mono = false)
        => AddDraw(() => text, x, y, w, kind, fs, align, bold, mono);

    private T Use<T>(string name, T widget, float x, float y, float w, float h) where T : Widget
    {
        if (!_controls.ContainsKey(name)) { _controls[name] = widget; _body.Add(widget); }
        _body.Place(_controls[name], x, y, w, h);
        return (T)_controls[name];
    }

    private TextField TextFieldAt(string name, float x, float y, float w, float h, Func<string> get, Action<string> set, Action<string> submit = null, string placeholder = "", bool mono = false)
    {
        var f = new TextField { Name = name, Placeholder = placeholder, Mono = mono };
        f.Changed = v => set?.Invoke(v ?? "");
        f.Submitted = s => submit?.Invoke(s ?? "");
        f.BindText(get, v => { }); // setter handled through Changed; binding only pulls the model value
        f.Changed = v => set?.Invoke(v ?? "");
        return Use(name, f, x, y, w, h);
    }

    private NumericField Num(string name, float x, float y, float w, float h, Func<float> get, Action<float> set, float speed = 0.1f, float min = float.NegativeInfinity, float max = float.PositiveInfinity, string fmt = "0.###", string prefix = null, UiColor? prefixColor = null)
    {
        var nf = new NumericField { Name = name, Speed = speed, Min = min, Max = max, Format = fmt, Prefix = prefix ?? "", PrefixColor = prefixColor };
        nf.Changed = v => set?.Invoke(v);
        nf.BindValue(get, v => { });
        nf.Changed = v => set?.Invoke(v);
        return Use(name, nf, x, y, w, h);
    }

    private Checkbox Chk(string name, float x, float y, float w, string label, Func<bool> get, Action<bool> set, float h = 22f)
    {
        var cb = new Checkbox(label, get(), v => { });
        cb.Name = name;
        cb.BindChecked(get, v => set?.Invoke(v));
        cb.Changed = v => set?.Invoke(v);
        return Use(name, cb, x, y, w, h);
    }

    private Dropdown Drop(string name, float x, float y, float w, float h, string[] options, Func<int> get, Action<int> set)
    {
        var dd = new Dropdown(options, get(), i => { });
        dd.Name = name;
        dd.BindSelected(get, i => set?.Invoke(i));
        dd.Changed = i => set?.Invoke(i);
        return Use(name, dd, x, y, w, h);
    }

    private void FieldHit(string id, UiRect local, Func<string> label, Action onClick, Action onDoubleClick = null, int style = 0, UiColor? tint = null, bool enabled = true)
        => _hits.Add(new HitEntry { Rect = local, Id = id, Label = label, OnClick = onClick, OnDoubleClick = onDoubleClick, Style = style, Tint = tint, Enabled = enabled });

    private const float Pad = 14f, RowH = 24f, RowGap = 4f;

    // ================================================================ build / layout
    private string ComputeKey()
    {
        var st = St;
        if (!st.SelectedAsset.IsEmpty && App.Db.GetInfo(st.SelectedAsset) != null) return "asset:" + st.SelectedAsset.Key;
        var go = st.SelectedObject;
        if (go == null) return "none:" + st.Selection.Count;
        return $"obj:{go.InstanceId}:{go.Components.Count}:{st.Selection.Count}";
    }

    private void BuildLayout(Body body, float width)
    {
        _draws.Clear(); _hits.Clear();
        var st = St;
        string key = ComputeKey();
        if (key != _builtKey)
        {
            _builtKey = key;
            _body.Clear(); _controls.Clear();
        }
        float x = Pad, w = MathF.Max(80f, width - Pad * 2f);
        float y = 12f;
        _ctx = null;
        if (key.StartsWith("asset:")) { var info = App.Db.GetInfo(st.SelectedAsset); _ctx = info; BuildAsset(info, ref y, x, w); }
        else if (st.SelectedObject != null) { var go = st.SelectedObject; _ctx = go; BuildObject(go, ref y, x, w); }
        else
        {
            AddDraw(st.Selection.Count > 1 ? $"{st.Selection.Count} objects selected" : "Nothing selected", x, y + 8f, w, TKind.Dim, T.SmallFontSize + 1f);
            AddDraw("Select an object in the Hierarchy or Scene view, or an asset in the Project panel.", x, y + 30f, w, TKind.SmallDim, T.SmallFontSize);
            y += 70f;
        }
        _contentH = MathF.Max(60f, y + 16f);
        _ = body;
    }

    private void BuildAsset(AssetInfo info, ref float y, float x, float w)
    {
        if (info == null) { AddDraw("Asset not found", x, y, w, TKind.Dim); y += 28f; return; }
        float iconS = 36f; var ir = new RectF(x, y, iconS, iconS);
        // icon + kind header
        AddDraw(info.DisplayName, x + iconS + 10f, y + 2f, w - iconS - 10f, TKind.Strong, T.BaseFontSize + 1f, 0, true);
        AddDraw(info.Type.ToString() + (info.IsSubAsset ? "  ·  " + info.SubKey : ""), x + iconS + 10f, y + 24f, w - iconS - 10f, TKind.Accent, T.SmallFontSize, 0, true);
        y += iconS + 10f;
        AddDraw("Path", x, y, 70f, TKind.FieldLabel, T.SmallFontSize);
        AddDraw(info.RelativePath, x + 74f, y, w - 74f, TKind.Value, T.SmallFontSize, 0, false, true);
        y += 22f;
        AddDraw("Size", x, y, 70f, TKind.FieldLabel, T.SmallFontSize);
        try { var fi = new FileInfo(info.FullPath); AddDraw(fi.Exists ? $"{fi.Length:N0} bytes" : "—", x + 74f, y, w - 74f, TKind.Value, T.SmallFontSize, 0, false, true); } catch { AddDraw("—", x + 74f, y, w - 74f, TKind.Value, T.SmallFontSize); }
        y += 22f;
        AddDraw("GUID", x, y, 70f, TKind.FieldLabel, T.SmallFontSize);
        AddDraw(info.Guid, x + 74f, y, w - 74f, TKind.Dim, T.SmallFontSize, 0, false, true);
        y += 26f;
        switch (info.Type)
        {
            case AssetType.Material:
                {
                    var mat = App.Db.LoadMaterial(new AssetRef(info.Guid));
                    var shader = mat != null && !string.IsNullOrEmpty(mat.ShaderGuid) ? App.Db.GetInfo(new AssetRef(mat.ShaderGuid)) : null;
                    AddDraw("SHADER", x, y, w, TKind.Section, T.SmallFontSize, 0, true); y += 22f;
                    AddDraw("Shader", x, y, 70f, TKind.FieldLabel, T.SmallFontSize);
                    AddDraw(shader != null ? shader.DisplayName : (mat != null && !string.IsNullOrEmpty(mat.ShaderGuid) ? "Missing Shader" : "—"), x + 74f, y, w - 74f, TKind.Value, T.SmallFontSize);
                    y += 22f;
                    AddDraw("Properties are edited through the shader graph; select the material in a renderer to assign it.", x, y, w, TKind.SmallDim, T.SmallFontSize);
                    y += 36f;
                    break;
                }
            case AssetType.Scene: AddDraw("Double-click the asset in the Project panel to open the scene.", x, y, w, TKind.SmallDim, T.SmallFontSize); y += 24f; break;
            case AssetType.ShaderGraph: AddDraw("Double-click the asset in the Project panel to open the Shader Graph editor.", x, y, w, TKind.SmallDim, T.SmallFontSize); y += 24f; break;
            case AssetType.AnimatorController: AddDraw("Double-click the asset in the Project panel to open the Animator editor.", x, y, w, TKind.SmallDim, T.SmallFontSize); y += 24f; break;
            case AssetType.AnimationClip: AddDraw("Double-click the asset in the Project panel to open the Animation editor.", x, y, w, TKind.SmallDim, T.SmallFontSize); y += 24f; break;
        }
        _hits.Add(new HitEntry { Rect = new RectF(x, 8f, w, 46f), Id = "asset.header", Label = () => info.DisplayName, Style = 9 });
    }

    private void BuildObject(GameObject go, ref float y, float x, float w)
    {
        var st = St; var t = T;
        // ---- header: icon, active checkbox, name field
        const float iconSize = 36f;
        float hy = y;
        _hits.Add(new HitEntry { Rect = new RectF(x, hy, iconSize, iconSize), Id = "insp_icon", Label = () => "", Style = 8, Tint = t.Accent });
        bool active = go.ActiveSelf;
        var act = Chk("insp_active", x + iconSize + 8f, hy + (iconSize - 20f) * 0.5f, 20f, "", () => go.ActiveSelf, v => { go.ActiveSelf = v; go.Scene?.NotifyHierarchyChanged(); }, 22f);
        _ = act;
        float nameX = x + iconSize + 36f, nameW = MathF.Max(60f, w - (iconSize + 36f));
        TextFieldAt("insp_name", nameX, hy + (iconSize - 28f) * 0.5f, nameW, 28f, () => go.Name, v => { if (!string.IsNullOrWhiteSpace(v)) { go.Name = v; go.Scene?.NotifyHierarchyChanged(); } }, s => { if (!string.IsNullOrWhiteSpace(s)) { go.Name = s.Trim(); go.Scene?.NotifyHierarchyChanged(); } });
        y += iconSize + 8f;
        // tag + layer row
        float half = (w - 8f) * 0.5f;
        FieldHit("insp_tag", new RectF(x, y, half, RowH), () => "Tag: " + go.Tag, () => OpenTagPopup(go), null, 3);
        FieldHit("insp_layer", new RectF(x + half + 8f, y, half, RowH), () => "Layer: " + (St.Tags.LayerName(go.Layer)), () => OpenLayerPopup(go), null, 3);
        y += RowH + 10f;
        _ = active;

        // ---- Transform
        SectionHeader("Transform", "transform", ref y, x, w);
        var tr = go.Transform;
        float lx = x + 60f, fw = (w - 60f - 8f) / 3f, fh = RowH;
        AddDraw("Position", x, y + 4f, 58f, TKind.FieldLabel, T.SmallFontSize);
        Num("pos_X", lx, y, fw, fh, () => tr.LocalPosition.X, v => { var p = tr.LocalPosition; p.X = v; tr.LocalPosition = p; }, 0.05f, prefix: "X", prefixColor: AxisCol(0));
        Num("pos_Y", lx + fw + 4f, y, fw, fh, () => tr.LocalPosition.Y, v => { var p = tr.LocalPosition; p.Y = v; tr.LocalPosition = p; }, 0.05f, prefix: "Y", prefixColor: AxisCol(1));
        Num("pos_Z", lx + (fw + 4f) * 2f, y, fw, fh, () => tr.LocalPosition.Z, v => { var p = tr.LocalPosition; p.Z = v; tr.LocalPosition = p; }, 0.05f, prefix: "Z", prefixColor: AxisCol(2));
        y += RowH + RowGap;
        AddDraw("Rotation", x, y + 4f, 58f, TKind.FieldLabel, T.SmallFontSize);
        Num("rot_X", lx, y, fw, fh, () => tr.LocalEulerAngles.X, v => { var e = tr.LocalEulerAngles; e.X = v; tr.LocalEulerAngles = e; }, 0.25f, fmt: "0.##", prefix: "X", prefixColor: AxisCol(0));
        Num("rot_Y", lx + fw + 4f, y, fw, fh, () => tr.LocalEulerAngles.Y, v => { var e = tr.LocalEulerAngles; e.Y = v; tr.LocalEulerAngles = e; }, 0.25f, fmt: "0.##", prefix: "Y", prefixColor: AxisCol(1));
        Num("rot_Z", lx + (fw + 4f) * 2f, y, fw, fh, () => tr.LocalEulerAngles.Z, v => { var e = tr.LocalEulerAngles; e.Z = v; tr.LocalEulerAngles = e; }, 0.25f, fmt: "0.##", prefix: "Z", prefixColor: AxisCol(2));
        y += RowH + RowGap;
        AddDraw("Scale", x, y + 4f, 58f, TKind.FieldLabel, T.SmallFontSize);
        Num("scl_X", lx, y, fw, fh, () => tr.LocalScale.X, v => { var s = tr.LocalScale; s.X = v; tr.LocalScale = s; }, 0.01f, prefix: "X", prefixColor: AxisCol(0));
        Num("scl_Y", lx + fw + 4f, y, fw, fh, () => tr.LocalScale.Y, v => { var s = tr.LocalScale; s.Y = v; tr.LocalScale = s; }, 0.01f, prefix: "Y", prefixColor: AxisCol(1));
        Num("scl_Z", lx + (fw + 4f) * 2f, y, fw, fh, () => tr.LocalScale.Z, v => { var s = tr.LocalScale; s.Z = v; tr.LocalScale = s; }, 0.01f, prefix: "Z", prefixColor: AxisCol(2));
        y += RowH + 12f;

        // ---- components (skip Transform at index 0)
        for (int ci = 1; ci < go.Components.Count; ci++)
        {
            var comp = go.Components[ci]; if (comp == null) continue;
            string typeName = comp.GetType().Name;
            string cbName = $"en_{go.InstanceId}:{ci}:{typeName}";
            bool enabled = comp.Enabled;
            // component header: checkbox + title (+ remove button for non-Transform components)
            AddDraw(ComponentTitle(comp), x + 26f, y + 4f, w - 60f, TKind.Strong, T.SmallFontSize + 1f, 0, true);
            float titleW = Ui.Painter.TextWidth(ComponentTitle(comp), T.SmallFontSize + 1f, true);
            Chk(cbName, x + 26f + titleW + 10f, y + 3f, 20f, "", () => comp.Enabled, v => comp.Enabled = v, 22f);
            FieldHit("insp_rm_" + ci, new RectF(x + w - 22f, y + 2f, 22f, 22f), () => "", () => { if (go.RemoveComponent(comp)) { go.Scene?.NotifyHierarchyChanged(); InvalidateLayout(); } }, null, 2);
            _ = enabled;
            y += 28f;
            BuildComponentFields(go, comp, ref y, x, w);
            y += 8f;
        }
        // ---- Add Component
        FieldHit("add_component", new RectF(x, y, w, 28f), () => "+ Add Component", OpenAddComponent, null, 4);
        y += 36f;
    }

    private static UiColor AxisCol(int axis) => axis == 0 ? UiColor.FromHex("#F2645A") : axis == 1 ? UiColor.FromHex("#63D471") : UiColor.FromHex("#4F9BFF");

    private static string ComponentTitle(Component c) => c switch
    {
        MeshFilter => "Mesh Filter", MeshRenderer => "Mesh Renderer", SkinnedMeshRenderer => "Skinned Mesh Renderer", Camera => "Camera", Light => "Light",
        AnimatorComponent => "Animator", RigidbodyComponent => "Rigidbody", BoxCollider => "Box Collider", SphereCollider => "Sphere Collider", CapsuleCollider => "Capsule Collider",
        PlayerController => "Player Controller", FirstPersonController => "First Person Controller", TargetDummy => "Target Dummy", CameraFollow => "Camera Follow", RotatorBehaviour => "Rotator", _ => c.GetType().Name
    };

    private void SectionHeader(string title, string icon, ref float y, float x, float w)
    {
        _hits.Add(new HitEntry { Rect = new RectF(x, y, 20f, 20f), Id = "sec.icon." + title, Label = () => "", Style = 8, Tint = T.Accent, Enabled = false });
        AddDraw(title, x + 22f, y + 2f, w - 22f, TKind.Strong, T.SmallFontSize + 2f, 0, true);
        y += 26f;
    }

    private void BuildComponentFields(GameObject go, Component comp, ref float y, float x, float w)
    {
        float labelW = 92f, fx = x + labelW, fw = MathF.Max(60f, w - labelW);
        float halfW = (w - labelW - 8f) / 2f;
        const float fh = RowH;
        void Row(ref float yy, string label, Action<float, float, float> place)
        {
            AddDraw(label, x, yy + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
            place(yy, fx, fw); yy += fh + RowGap;
        }
        void Vec3(ref float yy, string label, string prefix, Func<Vector3> get, Action<Vector3> set, float speed = 0.05f)
        {
            AddDraw(label, x, yy + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
            float cw = (fw - 8f) / 3f;
            for (int a = 0; a < 3; a++)
            {
                int axis = a; string an = axis == 0 ? "X" : axis == 1 ? "Y" : "Z";
                Num(prefix + "_" + an, fx + a * (cw + 4f), yy, cw, fh, () => { var v = get(); return axis == 0 ? v.X : axis == 1 ? v.Y : v.Z; }, v => { var vec = get(); if (axis == 0) vec.X = v; else if (axis == 1) vec.Y = v; else vec.Z = v; set(vec); }, speed, prefix: an, prefixColor: AxisCol(axis));
            }
            yy += fh + RowGap;
        }

        switch (comp)
        {
            case MeshFilter mf:
                {
                    AddDraw("Mesh", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    FieldHit("mf_mesh", new RectF(fx, y, fw, fh), () => MeshFieldLabel(mf), () => OpenMeshPicker(mf), () => LocateMesh(mf), 0);
                    y += fh + RowGap;
                    break;
                }
            case SkinnedMeshRenderer smr:
                {
                    AddDraw("Mesh", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    FieldHit("smr_mesh", new RectF(fx, y, fw, fh), () => SmrFieldLabel(smr), () => OpenSmrMeshPicker(smr), () => LocateSmrMesh(smr), 0);
                    y += fh + RowGap;
                    AddDraw("Root Bone", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    FieldHit("smr_root", new RectF(fx, y, fw, fh), () => string.IsNullOrEmpty(smr.RootBone) ? "None (Root)" : smr.RootBone, null, null, 0, null, false);
                    y += fh + RowGap;
                    AddDraw("Materials", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    y += 20f;
                    Row(ref y, "Size", (yy, lx, fw2) => Num("smr_mat_size", lx, yy, MathF.Min(84f, fw2), fh, () => smr.Materials.Count, v => { int n = Math.Clamp((int)MathF.Round(v), 0, 32); if (n != smr.Materials.Count) { smr.SetMaterialCount(n); InvalidateLayout(); } }, 0.1f, fmt: "0"));
                    BuildMaterialSlots(smr, "smr_mat_", ref y, x, w);
                    Chk("smr_cast", x, y, 150f, "Cast Shadows", () => smr.CastShadows, v => smr.CastShadows = v);
                    Chk("smr_recv", x + 156f, y, 170f, "Receive Shadows", () => smr.ReceiveShadows, v => smr.ReceiveShadows = v);
                    y += 26f;
                    Row(ref y, "Sorting Order", (yy, lx, fw2) => Num("smr_sort", lx, yy, MathF.Min(90f, fw2), fh, () => smr.SortingOrder, v => smr.SortingOrder = (int)MathF.Round(v), 0.2f, fmt: "0"));
                    break;
                }
            case Renderer r:
                {
                    // material slots (MeshRenderer / MeshRenderer-like)
                    AddDraw("Materials", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    y += 20f;
                    BuildMaterialSlots(r, "mr_mat_", ref y, x, w);
                    Chk("rnd_shadows_" + go.InstanceId, x, y, 140f, "Cast Shadows", () => r.CastShadows, v => r.CastShadows = v);
                    Chk("rnd_receive_" + go.InstanceId, x + 146f, y, 150f, "Receive Shadows", () => r.ReceiveShadows, v => r.ReceiveShadows = v);
                    y += 26f;
                    break;
                }
            case Camera cam:
                {
                    Row(ref y, "Field of View", (yy, lx, fw2) => Num("cam_fov", lx, yy, fw2, fh, () => cam.FieldOfView, v => cam.FieldOfView = Math.Clamp(v, 1f, 179f), 0.25f, fmt: "0.##"));
                    Row(ref y, "Near / Far", (yy, lx, fw2) => { float cw = (fw2 - 4f) * 0.5f; Num("cam_near", lx, yy, cw, fh, () => cam.NearClip, v => cam.NearClip = MathF.Max(0.001f, v), 0.01f, fmt: "0.###"); Num("cam_far", lx + cw + 4f, yy, cw, fh, () => cam.FarClip, v => cam.FarClip = MathF.Max(0.1f, v), 0.5f, fmt: "0.##"); });
                    Chk("cam_main", x, y, 160f, "Main Camera", () => cam.IsMainCamera, v => cam.IsMainCamera = v); y += 26f;
                    break;
                }
            case Light lt:
                {
                    AddDraw("Type", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    Drop("light_type", fx, y, fw, fh, new[] { "Directional", "Point", "Spot" }, () => (int)lt.Type, i => lt.Type = (LightType)i);
                    y += fh + RowGap;
                    Row(ref y, "Intensity", (yy, lx, fw2) => Num("light_intensity", lx, yy, fw2, fh, () => lt.Intensity, v => lt.Intensity = MathF.Max(0f, v), 0.02f, fmt: "0.##"));
                    if (lt.Type != LightType.Directional)
                        Row(ref y, "Range", (yy, lx, fw2) => Num("light_range", lx, yy, fw2, fh, () => lt.Range, v => lt.Range = MathF.Max(0.01f, v), 0.05f, fmt: "0.##"));
                    if (lt.Type == LightType.Spot)
                    {
                        Row(ref y, "Spot / Inner", (yy, lx, fw2) => { float cw = (fw2 - 4f) * 0.5f; Num("light_spot", lx, yy, cw, fh, () => lt.SpotAngle, v => lt.SpotAngle = Math.Clamp(v, 1f, 179f), 0.5f, fmt: "0.##"); Num("light_inner", lx + cw + 4f, yy, cw, fh, () => lt.InnerSpotAngle, v => lt.InnerSpotAngle = Math.Clamp(v, 0f, 179f), 0.5f, fmt: "0.##"); });
                    }
                    Chk("light_shadows", x, y, 160f, "Cast Shadows", () => lt.CastShadows, v => lt.CastShadows = v); y += 26f;
                    break;
                }
            case AnimatorComponent ac:
                {
                    AddDraw("Controller", x, y + 4f, labelW, TKind.FieldLabel, T.SmallFontSize);
                    FieldHit("ai_controller", new RectF(fx, y, fw - 26f, fh), () => { var info = string.IsNullOrEmpty(ac.ControllerGuid) ? null : App.Db.GetInfo(new AssetRef(ac.ControllerGuid)); return info != null ? info.DisplayName : "None (Animator Controller)"; }, () => OpenControllerPicker(ac), () => { if (!string.IsNullOrEmpty(ac.ControllerGuid)) App.LocateAssetInProject(new AssetRef(ac.ControllerGuid)); }, 0);
                    _hits.Add(new HitEntry { Rect = new RectF(x + w - 24f, y, 24f, fh), Id = "ai_locate_btn", Label = () => "", Style = 2, Enabled = !string.IsNullOrEmpty(ac.ControllerGuid), OnClick = () => { if (!string.IsNullOrEmpty(ac.ControllerGuid)) App.LocateAssetInProject(new AssetRef(ac.ControllerGuid)); } });
                    y += fh + RowGap;
                    Row(ref y, "Speed", (yy, lx, fw2) => Num("ai_speed", lx, yy, fw2, fh, () => ac.Speed, v => ac.Speed = v, 0.01f, fmt: "0.##"));
                    Chk("ai_rootmotion", x, y, 180f, "Apply Root Motion", () => ac.ApplyRootMotion, v => ac.ApplyRootMotion = v); y += 26f;
                    break;
                }
            case RigidbodyComponent rb:
                {
                    Row(ref y, "Mass", (yy, lx, fw2) => Num("rb_mass", lx, yy, fw2, fh, () => rb.Mass, v => rb.Mass = MathF.Max(0.001f, v), 0.02f, fmt: "0.##"));
                    Chk("rb_gravity", x, y, 140f, "Use Gravity", () => rb.UseGravity, v => rb.UseGravity = v);
                    Chk("rb_kinematic", x + 146f, y, 150f, "Is Kinematic", () => rb.IsKinematic, v => rb.IsKinematic = v); y += 26f;
                    break;
                }
            case BoxCollider bc:
                {
                    Vec3(ref y, "Center", "bc_center", () => bc.Center, v => bc.Center = v);
                    Vec3(ref y, "Size", "bc_size", () => bc.Size, v => bc.Size = v);
                    break;
                }
            case SphereCollider sc:
                {
                    Vec3(ref y, "Center", "sp_center", () => sc.Center, v => sc.Center = v);
                    Row(ref y, "Radius", (yy, lx, fw2) => Num("sp_radius", lx, yy, fw2, fh, () => sc.Radius, v => sc.Radius = MathF.Max(0.001f, v), 0.01f, fmt: "0.###"));
                    break;
                }
            case CapsuleCollider cc:
                {
                    Vec3(ref y, "Center", "cap_center", () => cc.Center, v => cc.Center = v);
                    Row(ref y, "Radius", (yy, lx, fw2) => Num("cap_radius", lx, yy, fw2, fh, () => cc.Radius, v => cc.Radius = MathF.Max(0.001f, v), 0.01f, fmt: "0.###"));
                    Row(ref y, "Height", (yy, lx, fw2) => Num("cap_height", lx, yy, fw2, fh, () => cc.Height, v => cc.Height = MathF.Max(0.001f, v), 0.01f, fmt: "0.###"));
                    break;
                }
            case PlayerController pc:
                {
                    Row(ref y, "Walk Speed", (yy, lx, fw2) => Num("pc_walk", lx, yy, fw2, fh, () => pc.WalkSpeed, v => pc.WalkSpeed = MathF.Max(0f, v), 0.02f));
                    Row(ref y, "Run Speed", (yy, lx, fw2) => Num("pc_run", lx, yy, fw2, fh, () => pc.RunSpeed, v => pc.RunSpeed = MathF.Max(0f, v), 0.02f));
                    Row(ref y, "Jump Speed", (yy, lx, fw2) => Num("pc_jump", lx, yy, fw2, fh, () => pc.JumpSpeed, v => pc.JumpSpeed = MathF.Max(0f, v), 0.05f));
                    Row(ref y, "Gravity", (yy, lx, fw2) => Num("pc_gravity", lx, yy, fw2, fh, () => pc.Gravity, v => pc.Gravity = MathF.Max(0f, v), 0.05f));
                    break;
                }
            case FirstPersonController fp:
                {
                    Row(ref y, "Move Speed", (yy, lx, fw2) => Num("fp_move", lx, yy, fw2, fh, () => fp.MoveSpeed, v => fp.MoveSpeed = MathF.Max(0f, v), 0.02f));
                    Row(ref y, "Sprint Speed", (yy, lx, fw2) => Num("fp_sprint", lx, yy, fw2, fh, () => fp.SprintSpeed, v => fp.SprintSpeed = MathF.Max(0f, v), 0.02f));
                    Row(ref y, "Jump Speed", (yy, lx, fw2) => Num("fp_jump", lx, yy, fw2, fh, () => fp.JumpSpeed, v => fp.JumpSpeed = MathF.Max(0f, v), 0.05f));
                    Row(ref y, "Magazine", (yy, lx, fw2) => Num("fp_magazine", lx, yy, fw2, fh, () => fp.MagazineSize, v => fp.MagazineSize = Math.Max(1, (int)MathF.Round(v)), 0.2f, fmt: "0"));
                    Row(ref y, "Damage", (yy, lx, fw2) => Num("fp_damage", lx, yy, fw2, fh, () => fp.Damage, v => fp.Damage = MathF.Max(0f, v), 0.5f));
                    break;
                }
            case TargetDummy td:
                {
                    Row(ref y, "Health", (yy, lx, fw2) => Num("td_health", lx, yy, fw2, fh, () => td.Health, v => td.Health = MathF.Max(1f, v), 0.5f));
                    Row(ref y, "Score Value", (yy, lx, fw2) => Num("td_score", lx, yy, fw2, fh, () => td.ScoreValue, v => td.ScoreValue = MathF.Max(0f, v), 1f));
                    Row(ref y, "Respawn (s)", (yy, lx, fw2) => Num("td_respawn", lx, yy, fw2, fh, () => td.RespawnSeconds, v => td.RespawnSeconds = MathF.Max(0f, v), 0.05f));
                    break;
                }
            case CameraFollow cf:
                {
                    Row(ref y, "Distance", (yy, lx, fw2) => Num("cf_distance", lx, yy, fw2, fh, () => cf.Distance, v => cf.Distance = MathF.Max(0.1f, v), 0.05f));
                    Row(ref y, "Height", (yy, lx, fw2) => Num("cf_height", lx, yy, fw2, fh, () => cf.Height, v => cf.Height = v, 0.05f));
                    break;
                }
            case RotatorBehaviour rot:
                {
                    Vec3(ref y, "Axis", "rot_axis", () => rot.Axis, v => rot.Axis = v, 0.01f);
                    Row(ref y, "Deg / sec", (yy, lx, fw2) => Num("rot_speed", lx, yy, fw2, fh, () => rot.DegreesPerSecond, v => rot.DegreesPerSecond = v, 1f));
                    break;
                }
        }
        _ = halfW;
    }

    private void BuildMaterialSlots(Renderer r, string prefix, ref float y, float x, float w)
    {
        int slots = Math.Max(1, r.Materials.Count);
        for (int i = 0; i < slots; i++)
        {
            int idx = i;
            FieldHit(prefix + i, new RectF(x, y, w, RowH), () => MaterialLabel(r, idx), () => OpenMaterialPicker(r, idx), () => LocateSlotMaterial(r, idx), 1);
            y += RowH + RowGap;
        }
    }

    private string MaterialLabel(Renderer r, int i)
    {
        var mr = r.GetMaterialOverride(i);
        if (mr.IsEmpty) return "None (Embedded Material)";
        var info = App.Db.GetInfo(mr);
        return info != null ? info.DisplayName : "Missing Material";
    }

    private void LocateSlotMaterial(Renderer r, int i)
    {
        var mr = r.GetMaterialOverride(i); if (mr.IsEmpty) return;
        St.SelectedAsset = mr; App.LocateAssetInProject(mr); InvalidateLayout();
    }

    private void OpenMaterialPicker(Renderer r, int i)
    {
        var items = new List<MenuItemModel> { new("None (Embedded Material)", () => { r.SetMaterialOverride(i, AssetRef.None); App.RefreshProjectAndInspector(); InvalidateLayout(); }) { Icon = "close" }, MenuItemModel.Sep() };
        foreach (var a in App.Db.MainAssets) if (a.Type == AssetType.Material) items.Add(new(a.DisplayName, () => { r.SetMaterialOverride(i, new AssetRef(a.Guid)); InvalidateLayout(); }) { Icon = "material" });
        ShowPicker(items, new RectF(Bounds.X + Pad, Bounds.Y + 60f, 0, 0));
    }

    private string MeshFieldLabel(MeshFilter mf) => mf.IsBuiltin ? mf.BuiltinMesh + " (Builtin)" : ModelMeshName(mf.ModelGuid, mf.MeshIndex);
    private string SmrFieldLabel(SkinnedMeshRenderer smr) => smr.HasMesh ? ModelMeshName(smr.ModelGuid, smr.MeshIndex) : "None (Mesh)";

    private string ModelMeshName(string guid, int index)
    {
        var info = App.Db.GetInfo(new AssetRef(guid)) ?? App.Db.GetMainInfo(guid);
        return (info != null ? info.DisplayName : "Missing Model") + "  ·  mesh " + index;
    }

    private void OpenMeshPicker(MeshFilter mf)
    {
        var items = new List<MenuItemModel>();
        foreach (BuiltinMesh m in Enum.GetValues(typeof(BuiltinMesh))) items.Add(new(m + " (Builtin)", () => { mf.SetBuiltin(m); InvalidateLayout(); }) { Icon = "cube" });
        items.Add(MenuItemModel.Sep());
        AddModelMeshItems(items, (guid, idx) => { mf.SetModel(new AssetRef(guid), idx); InvalidateLayout(); });
        ShowPicker(items, new RectF(Bounds.X + Pad, Bounds.Y + 80f, 0, 0));
    }

    private void OpenSmrMeshPicker(SkinnedMeshRenderer smr)
    {
        var items = new List<MenuItemModel> { new("None (Mesh)", () => { smr.SetMesh(AssetRef.None); InvalidateLayout(); }) { Icon = "close" }, MenuItemModel.Sep() };
        AddModelMeshItems(items, (guid, idx) => { smr.SetMesh(new AssetRef(guid, "mesh:" + idx)); InvalidateLayout(); });
        ShowPicker(items, new RectF(Bounds.X + Pad, Bounds.Y + 80f, 0, 0));
    }

    private void AddModelMeshItems(List<MenuItemModel> items, Action<string, int> pick)
    {
        foreach (var a in App.Db.MainAssets)
        {
            if (a.Type != AssetType.Model) continue;
            var model = App.Db.LoadModel(a.Guid); if (model == null) continue;
            for (int i = 0; i < Math.Max(1, model.Meshes.Count); i++) { int idx = i; string guid = a.Guid; items.Add(new($"{a.DisplayName} · mesh {idx}", () => pick(guid, idx)) { Icon = "mesh" }); }
        }
    }

    private void LocateMesh(MeshFilter mf)
    {
        if (mf.IsBuiltin || string.IsNullOrEmpty(mf.ModelGuid)) return;
        var r = new AssetRef(mf.ModelGuid, mf.MeshSubKey);
        St.LocatedAsset = r; App.LocateAssetInProject(r);
    }

    private void LocateSmrMesh(SkinnedMeshRenderer smr)
    {
        if (!smr.HasMesh) return;
        var r = smr.MeshRef;
        St.LocatedAsset = r; App.LocateAssetInProject(r);
    }

    private void OpenControllerPicker(AnimatorComponent ac)
    {
        var items = new List<MenuItemModel> { new("None (Animator Controller)", () => { ac.ControllerGuid = ""; InvalidateLayout(); }) { Icon = "close" }, MenuItemModel.Sep() };
        foreach (var a in App.Db.MainAssets) if (a.Type == AssetType.AnimatorController) items.Add(new(a.DisplayName, () => { ac.ControllerGuid = a.Guid; InvalidateLayout(); }) { Icon = "animator" });
        ShowPicker(items, new RectF(Bounds.X + Pad, Bounds.Y + 60f, 0, 0));
    }

    private void ShowPicker(List<MenuItemModel> items, UiRect anchor)
        => MenuPopup.Show(Ui, anchor, items, 250f, "pick.");

    private void OpenTagPopup(GameObject go)
    {
        var items = new List<MenuItemModel>();
        foreach (var tag in St.Tags.Tags) { string tg = tag; items.Add(new(tg, () => { go.Tag = tg; go.Scene?.NotifyHierarchyChanged(); }) { Icon = "tag", Checked = () => go.Tag == tg }); }
        MenuPopup.Show(Ui, new RectF(Bounds.X + Pad, Bounds.Y + 100f, 0, 0), items, 190f, "pick.");
    }

    private void OpenLayerPopup(GameObject go)
    {
        var items = new List<MenuItemModel>();
        for (int i = 0; i < TagManager.LayerCount; i++)
        {
            int idx = i; string name = St.Tags.LayerName(i); if (string.IsNullOrEmpty(name)) continue;
            items.Add(new($"{i}: {name}", () => { go.Layer = idx; go.Scene?.NotifyHierarchyChanged(); }) { Checked = () => go.Layer == idx });
        }
        MenuPopup.Show(Ui, new RectF(Bounds.X + Pad + 120f, Bounds.Y + 100f, 0, 0), items, 200f, "pick.");
    }

    // ================================================================ Add Component browser
    private void OpenAddComponent()
    {
        var go = St.SelectedObject; if (go == null) return;
        _addPopup = new AddComponentPopup(this, go);
        _addHandle = Ui.Overlay.Show(_addPopup, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = new RectF(Bounds.X + Pad, Bounds.Y + _size.H - 220f, 0, 0), Gap = 0f, Flip = true, ClampToViewport = true, Closed = () => { _addHandle = null; } });
        _addPopup.FocusSearch();
    }

    internal void AddComponentTo(GameObject go, Type type)
    {
        try
        {
            if (type == null) return;
            go.AddComponent(type);
            go.Scene?.NotifyHierarchyChanged();
            _addHandle?.Close(); _addHandle = null;
            InvalidateLayout();
        }
        catch (Exception ex) { St.Hint("Add component failed: " + ex.Message); }
    }

    // ================================================================ painting
    private void BodyPaint(Body body, UiPainter p)
    {
        var t = T; float ox = body.Bounds.X, oy = body.Bounds.Y;
        foreach (var d in _draws)
        {
            string text = d.Text?.Invoke() ?? "";
            UiColor col; float fs = d.Fs > 0 ? d.Fs : t.BaseFontSize;
            switch (d.Kind)
            {
                case TKind.Section: col = t.TextDim; fs = d.Fs > 0 ? d.Fs : t.SmallFontSize; break;
                case TKind.Dim: col = t.TextDim; break;
                case TKind.SmallDim: col = t.TextDisabled; fs = d.Fs > 0 ? d.Fs : t.SmallFontSize; break;
                case TKind.Strong: col = t.Text; break;
                case TKind.Accent: col = t.Accent; break;
                case TKind.FieldLabel: col = t.TextDim; fs = d.Fs > 0 ? d.Fs : t.SmallFontSize; break;
                case TKind.Value: col = t.Text; break;
                case TKind.Success: col = t.Success; break;
                case TKind.Warning: col = t.Warning; break;
                default: col = t.Text; break;
            }
            float lh = LH(fs, d.Bold, d.Mono);
            float ty = (d.Kind is TKind.FieldLabel or TKind.Section or TKind.SmallDim or TKind.Dim) ? Cy(oy + d.Y, lh) : oy + d.Y;
            p.Label(text, ox + d.X, ty, d.W, col, fs, d.Bold, d.Mono, d.Align);
        }
        var lm = LocalMouse - new Vector2(ox, oy);
        bool blocked = Ui.HasBlockingOverlay;
        foreach (var h in _hits)
        {
            var wr = h.Rect.Offset(ox, oy);
            bool hover = !blocked && h.Enabled && h.Rect.Contains(lm);
            switch (h.Style)
            {
                case 0: // asset field
                case 1: // material slot
                case 3: // tag/layer field
                    {
                        bool field = h.Style != 3;
                        p.FillRect(wr, h.Enabled ? (hover ? t.ButtonHover : t.InputBg) : t.InputBg, MathF.Max(2f, t.CornerRadius - 1f));
                        p.StrokeRect(wr, hover ? t.BorderStrong : t.InputBorder, 1f, MathF.Max(2f, t.CornerRadius - 1f));
                        string text = h.Label?.Invoke() ?? "";
                        float fs = t.SmallFontSize + 1f;
                        p.Label(text, wr.X + 7f, CY(wr.Center.Y, fs), MathF.Max(0f, wr.W - 22f), h.Enabled ? t.Text : t.TextDisabled, fs, false, h.Style != 3);
                        p.DrawIcon("chevron-down", wr.Right - 17f, wr.Center.Y - 6f, 12f, t.TextDim);
                        break;
                    }
                case 2: // small icon button (remove / locate)
                    {
                        if (hover) p.FillRect(wr, t.Hover, 4f);
                        string icon = h.Id.StartsWith("ai_locate") ? "locate" : "trash";
                        p.DrawIcon(icon, wr.X + (wr.W - 13f) * 0.5f, wr.Center.Y - 6.5f, 13f, h.Enabled ? (hover ? t.Text : t.TextDim) : t.TextDisabled);
                        break;
                    }
                case 4: // Add Component button
                    {
                        if (hover) p.FillRect(wr, t.ButtonHover, MathF.Max(2f, t.CornerRadius - 1f));
                        else p.FillRect(wr, t.ButtonBg, MathF.Max(2f, t.CornerRadius - 1f));
                        p.StrokeRect(wr, hover ? t.BorderStrong : t.Border, 1f, MathF.Max(2f, t.CornerRadius - 1f));
                        p.Label(h.Label?.Invoke() ?? "", wr.X, CY(wr.Center.Y, t.BaseFontSize), wr.W, t.Text, t.BaseFontSize, false, false, 1);
                        break;
                    }
                case 8: // icon button (no hit): section bullet / header icon
                    {
                        p.FillRect(wr, t.AccentSoft, 5f);
                        p.DrawIcon(h.Id.StartsWith("insp_icon") ? "cube" : "component", wr.X + (wr.W - 16f) * 0.5f, wr.Center.Y - 8f, 16f, h.Tint ?? t.Accent);
                        break;
                    }
                case 9: break; // asset header handled by draws
            }
            if (!string.IsNullOrEmpty(h.Id) && h.Style != 9) PublishRegion(h.Id, wr);
        }
        // header checkbox label tweak: insp_active is a child checkbox painted by the component tree (no extra drawing)
    }

    private float Cy(float top, float lineHeight) => top; // helper stub kept for clarity

    private string _lastClickId = ""; private double _lastClickTime = -10;

    public override void OnClick(PointerEvent e)
    {
        if (_body?.Parent == null) return;
        var bodyLocal = e.Position - new Vector2(_body.Bounds.X, _body.Bounds.Y);
        foreach (var h in _hits.ToArray())
        {
            if (!h.Enabled || h.OnClick == null) continue;
            if (!h.Rect.Contains(bodyLocal)) continue;
            double now = Ui.Time;
            if (h.OnDoubleClick != null && h.Id == _lastClickId && now - _lastClickTime <= 0.32)
            {
                _lastClickId = ""; _lastClickTime = -10;
                h.OnDoubleClick(); e.Handle(); return;
            }
            _lastClickId = h.Id; _lastClickTime = now;
            h.OnClick(); e.Handle(); return;
        }
    }

    public override void OnDoubleClick(PointerEvent e)
    {
        var bodyLocal = e.Position - new Vector2(_body.Bounds.X, _body.Bounds.Y);
        foreach (var h in _hits.ToArray())
        {
            if (!h.Enabled || h.OnDoubleClick == null) continue;
            if (h.Rect.Contains(bodyLocal)) { h.OnDoubleClick(); e.Handle(); return; }
        }
    }
}

/// <summary>Add Component browser popup: search field + filtered list of components (regions <c>addcomp.row.N</c>).</summary>
internal sealed class AddComponentPopup : FreePanel
{
    private readonly InspectorPanel _owner; private readonly GameObject _go;
    private readonly TextField _search;
    private readonly List<(string path, string icon, Type type)> _all = new();
    private readonly List<(string path, string icon, Type type)> _rows = new();
    private string _query = "";

    public AddComponentPopup(InspectorPanel owner, GameObject go)
    {
        _owner = owner; _go = go; Name = "addcomp.popup"; Width = 330f;
        _search = new TextField { Name = "addcomp_search", Placeholder = "Search components…" };
        _search.Changed = v => { _query = v ?? ""; Rebuild(); InvalidateLayout(); };
        Add(_search);
        var existing = new HashSet<Type>(go.Components.Select(c => c.GetType()));
        foreach (var t in typeof(GameObject).Assembly.GetTypes())
        {
            if (t.IsAbstract || !typeof(Component).IsAssignableFrom(t) || t == typeof(Transform)) continue;
            if (existing.Contains(t)) continue;
            var attr = t.GetCustomAttribute<ComponentMenuAttribute>();
            string path = attr?.Path ?? t.Name; string icon = attr?.Icon ?? "component";
            _all.Add((path, icon, t));
        }
        _all.Sort((a, b) => string.Compare(a.path, b.path, StringComparison.OrdinalIgnoreCase));
        Rebuild();
    }

    public void FocusSearch() { _search.Focus(); }

    private void Rebuild()
    {
        _rows.Clear();
        string q = _query.Trim();
        foreach (var e in _all) if (q.Length == 0 || e.path.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) _rows.Add(e);
    }

    protected override Vector2 MeasureCore(BoxConstraints c) => new(330f, 44f + 24f + MathF.Min(8, MathF.Max(1, _rows.Count)) * 24f + 10f);

    protected override void ArrangeCore(UiRect rect)
    {
        Place(_search, 8f, 8f, MathF.Max(60f, rect.W - 16f), 28f);
        base.ArrangeCore(rect);
    }

    private int RowAt(Vector2 local)
    {
        float y = 44f;
        if (local.Y < y - 2f) return -1;
        int i = (int)((local.Y - y) / 24f);
        return i >= 0 && i < _rows.Count ? i : -1;
    }

    public override void OnClick(PointerEvent e)
    {
        var local = e.Position - new Vector2(Bounds.X, Bounds.Y);
        int ri = RowAt(local);
        if (ri >= 0) { _owner.AddComponentTo(_go, _rows[ri].type); e.Handle(); }
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        p.Shadow(new RectF(Bounds.X, Bounds.Y + 3f, Bounds.W, Bounds.H), t.CornerRadius + 1f, 16f, 0.55f);
        p.FillRect(Bounds, t.PopupBg, t.CornerRadius + 1f);
        p.StrokeRect(Bounds, t.BorderStrong, 1f, t.CornerRadius + 1f);
        float ox = Bounds.X, oy = Bounds.Y;
        var pointer = Ui.PointerPosition;
        int hover = RowAt(pointer - new Vector2(ox, oy));
        float y = oy + 44f;
        float fs = MathF.Max(11f, t.BaseFontSize - 2f);
        for (int i = 0; i < _rows.Count && i < 12; i++)
        {
            var row = new RectF(ox + 4f, y, Bounds.W - 8f, 24f);
            if (i == hover) p.FillRect(row, t.Hover, 4f);
            var (path, icon, _) = _rows[i];
            p.DrawIcon(icon, row.X + 6f, row.Y + 5f, 14f, t.TextDim);
            p.Label(path, row.X + 26f, CY(row.Y + 12f, fs), row.W - 30f, t.Text, fs);
            PublishRegion("addcomp.row." + i, row);
            y += 24f;
        }
    }

    private float CY(float cy, float fs, bool bold = false, bool mono = false)
    {
        var f = Ui?.Painter; if (f == null) return cy - fs * 0.65f;
        return f.TextCenterY(cy, fs, bold, mono);
    }
}
