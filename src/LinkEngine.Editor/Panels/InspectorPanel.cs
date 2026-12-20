using System.Numerics;
using System.Reflection;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI;

namespace LinkEngine.Editor;

/// <summary>
/// Unity-style Inspector. GameObject header (active checkbox, type icon, name, Tag, Layer), one collapsible header per
/// component with a label/value field grid, an "Add Component" browser and the asset inspectors. Material *properties*
/// are edited on the material asset only — a renderer just references material slots.
/// </summary>
public sealed class InspectorPanel
{
    private readonly EditorApplication _app;
    private float _scrollY, _contentH = 1200;
    private readonly Dictionary<string, bool> _compExpanded = new();
    private string _loadedAssetKey = "";
    private const float RowH = 27f, RowStep = 31f;

    /// <summary>Add Component catalogue built from the <see cref="ComponentMenuAttribute"/> of every concrete component.</summary>
    private static readonly (Type type, string path, string icon)[] Catalog = BuildCatalog();

    private static (Type type, string path, string icon)[] BuildCatalog()
    {
        var list = new List<(Type, string, string)>();
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = asm.GetTypes(); } catch { continue; }
            foreach (var ty in types)
            {
                if (ty.IsAbstract || ty == typeof(Transform) || !typeof(Component).IsAssignableFrom(ty)) continue;
                if (ty.GetCustomAttributes(typeof(ComponentMenuAttribute), false) is not { Length: > 0 } attrs) continue;
                if (attrs[0] is not ComponentMenuAttribute menu) continue;
                list.Add((ty, menu.Path, string.IsNullOrEmpty(menu.Icon) ? "component" : menu.Icon));
            }
        }
        return list.OrderBy(c => c.Item2, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public InspectorPanel(EditorApplication app) { _app = app; }

    public void Draw(UiContext ui, RectF rect)
    {
        var st = _app.State; var t = ui.Theme;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        var assetInfo = _app.Db.GetInfo(st.SelectedAsset);
        if (st.Selection.Count == 0 && assetInfo != null) { DrawAssetInspector(ui, rect, assetInfo); return; }
        if (st.Selection.Count == 0)
        {
            ui.Renderer.PushClip(rect);
            ui.DrawIcon("settings", rect.X + rect.W * 0.5f - 22, rect.Y + rect.H * 0.36f - 22, 44, t.TextDisabled.WithAlpha(0.6f));
            ui.Label("Nothing selected", rect.X, rect.Y + rect.H * 0.36f + 30, rect.W, t.TextDim, t.HeaderFontSize, true, false, 1);
            ui.Label("Select a GameObject in the Hierarchy or Scene, or an asset in the Project panel.", rect.X + 24, rect.Y + rect.H * 0.36f + 64, rect.W - 48, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
            ui.Renderer.PopClip();
            return;
        }
        if (st.Selection.Count > 1) { DrawMultiSelection(ui, rect); return; }
        DrawGameObjectInspector(ui, rect, st.SelectedObject);
    }

    // ================================================================ multi selection
    private void DrawMultiSelection(UiContext ui, RectF rect)
    {
        var st = _app.State; var t = ui.Theme; var objs = st.Selection;
        ui.Renderer.PushClip(rect);
        float x = rect.X + 12, w = rect.W - 24, y = rect.Y + 12;
        ui.Label($"{objs.Count} GameObjects selected", x, y, w, t.Text, t.HeaderFontSize, true); y += 30;
        bool activeAll = objs.All(g => g.ActiveSelf);
        bool na = ui.Checkbox("multi_active", x, y, "Active", activeAll); if (na != activeAll) { foreach (var g in objs) g.ActiveSelf = na; st.Scene.NotifyHierarchyChanged(); }
        y += 30;
        var box = new RectF(x, y, w, MathF.Min(150, objs.Count * 24 + 12));
        InspectorWidgets.CardBackground(ui, box);
        float ly = y + 7;
        foreach (var g in objs.Take(6)) { ui.DrawIcon("component", x + 8, ly, 14, t.TextDim); ui.Label(g.Name, x + 28, ly - 2, w - 36, t.Text, t.SmallFontSize + 1); ly += 23; }
        if (objs.Count > 6) ui.Label($"… and {objs.Count - 6} more", x + 28, ly - 2, w - 36, t.TextDim, t.SmallFontSize + 1);
        y += box.H + 10;
        if (ui.Button("multi_dup", new RectF(x, y, (w - 6) / 2, 30), "Duplicate", "duplicate")) _app.DuplicateSelection();
        if (ui.Button("multi_del", new RectF(x + (w - 6) / 2 + 6, y, (w - 6) / 2, 30), "Delete", "trash", false, true, false, false)) { _app.DeleteSelection(); }
        y += 44;
        ui.Label("Shared components (edit the primary selection in single-select mode)", x, y, w, t.TextDim, t.SmallFontSize + 1); y += 24;
        foreach (var c in objs[0].Components)
        {
            bool shared = objs.All(g => g.Components.Any(o => o.GetType() == c.GetType()));
            if (!shared) continue;
            InspectorWidgets.CardBackground(ui, new RectF(x, y, w, 28), t.PanelAlt);
            ui.DrawIcon(ComponentIcon(c), x + 8, y + 6, 16, t.Accent);
            ui.Label(ComponentTitle(c), x + 32, y + 4, w - 42, t.Text, t.SmallFontSize + 1); y += 32;
        }
        ui.Renderer.PopClip();
    }

    // ================================================================ component metadata
    private static string ComponentTitle(Component c) => c switch
    {
        Transform => "Transform", MeshFilter => "Mesh Filter", MeshRenderer => "Mesh Renderer", SkinnedMeshRenderer => "Skinned Mesh Renderer",
        Camera => "Camera", Light => "Light", AnimatorComponent => "Animator",
        RigidbodyComponent => "Rigidbody", BoxCollider => "Box Collider", SphereCollider => "Sphere Collider", CapsuleCollider => "Capsule Collider",
        PlayerController => "Player Controller", FirstPersonController => "First Person Controller", TargetDummy => "Target Dummy", CameraFollow => "Camera Follow", RotatorBehaviour => "Rotator", _ => c.GetType().Name
    };
    private static string ComponentIcon(Component c) => c switch
    {
        Transform => "move", MeshFilter or MeshRenderer => "mesh", SkinnedMeshRenderer => "animator", Camera or CameraFollow => "camera", Light => "light", AnimatorComponent => "animator",
        RigidbodyComponent => "rigidbody", BoxCollider => "boxcollider", SphereCollider => "spherecollider", CapsuleCollider => "capsulecollider", PlayerController or FirstPersonController => "gamepad", TargetDummy => "gameplay", RotatorBehaviour => "gameplay", _ => "component"
    };
    private static string ObjectIcon(GameObject go)
    {
        if (go.GetComponent<Light>() is { } l) return l.Type == LightType.Directional ? "sun" : "light";
        if (go.GetComponent<Camera>() != null) return "camera";
        if (go.GetComponent<SkinnedMeshRenderer>() != null) return "animator";
        if (go.GetComponent<AnimatorComponent>() != null) return "animator";
        if (go.GetComponent<FirstPersonController>() != null) return "gamepad";
        if (go.GetComponent<TargetDummy>() != null) return "gameplay";
        if (go.GetComponent<RigidbodyComponent>() != null || go.GetComponents<Collider>().Any()) return "physics";
        if (go.GetComponent<MeshFilter>() is { } mf) return mf.IsBuiltin ? PrimitiveIcon(mf.BuiltinMesh) : "mesh";
        return "component";
    }
    private static string PrimitiveIcon(BuiltinMesh mesh) => mesh switch
    {
        BuiltinMesh.Sphere => "sphere", BuiltinMesh.Torus => "sphere", BuiltinMesh.Plane or BuiltinMesh.Quad => "grid", _ => "cube"
    };

    // ================================================================ game object inspector
    private void DrawGameObjectInspector(UiContext ui, RectF rect, GameObject go)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        if (go == null) return;
        float x = rect.X + 10, w = rect.W - 28;
        ui.PushScroll("inspector", rect, _contentH, ref _scrollY);
        float y = rect.Y + 8 - _scrollY; float top = y;
        float labelW = LabelColumn(w);

        // ---- header: active checkbox + type icon + name (icon only — never a material / preview thumbnail)
        var iconRect = new RectF(x, y + 1, 30, 30);
        ui.Renderer.DrawRect(iconRect.X, iconRect.Y, iconRect.W, iconRect.H, t.InputBg, 6f);
        ui.Renderer.DrawStroke(iconRect.X + 0.5f, iconRect.Y + 0.5f, iconRect.W - 1, iconRect.H - 1, t.Border, 1f, 6f);
        ui.DrawIcon(ObjectIcon(go), iconRect.X + 6, iconRect.Y + 6, 18, t.Accent);
        ui.RegisterRect("insp_icon", iconRect);
        bool active = go.ActiveSelf;
        bool nact = ui.Checkbox("insp_active", x + 38, y + 7, "", active);
        if (nact != active) { go.ActiveSelf = nact; st.Scene.NotifyHierarchyChanged(); }
        ui.TextInput("insp_name", new RectF(x + 64, y + 2, MathF.Max(60, w - 64), 28), go.Name, "GameObject name", false, true, s => { go.Name = s; st.Scene.NotifyHierarchyChanged(); });
        y += 40;

        // ---- Tag / Layer (Unity rows; the dropdowns also offer add / remove)
        TagField(ui, "insp_tag", Row(ui, x, y, w, "Tag", labelW), go); y += RowStep;
        LayerField(ui, "insp_layer", Row(ui, x, y, w, "Layer", labelW), go); y += RowStep + 4;

        // ---- components
        var comps = go.Components.ToList();
        for (int ci = 0; ci < comps.Count; ci++)
        {
            var comp = comps[ci]; if (comp == null) continue;
            string cid = $"{go.InstanceId}:{ci}:{comp.GetType().Name}";
            if (!_compExpanded.TryGetValue(cid, out bool open)) { open = true; _compExpanded[cid] = true; }
            var bar = new RectF(x, y, w, 30);
            ui.Renderer.DrawRect(bar.X, bar.Y, bar.W, bar.H, t.PanelAlt, t.CornerRadius);
            ui.Renderer.DrawStroke(bar.X + 0.5f, bar.Y + 0.5f, bar.W - 1, bar.H - 1, t.BorderSoft, 1f, t.CornerRadius);
            bool hoverBar = bar.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
            ui.DrawIcon(open ? "chevron-down" : "chevron-right", bar.X + 8, bar.Center.Y - 6, 12, t.TextDim);
            ui.DrawIcon(ComponentIcon(comp), bar.X + 24, bar.Center.Y - 8, 16, t.Accent);
            string title = ComponentTitle(comp);
            ui.Label(title, bar.X + 47, ui.TextCenterY(bar.Center.Y), bar.W - 100, t.Text, 0, true);
            // Unity places the enabled checkbox right after the component name
            float titleW = ui.TextWidth(title, t.BaseFontSize, true);
            float cbH = MathF.Max(UiContext.CheckboxBox, ui.Fonts.Get(t.BaseFontSize).LineHeight + 2f);
            var checkRect = new RectF(MathF.Min(bar.X + 47 + titleW + 9, bar.Right - 58), bar.Center.Y - cbH * 0.5f, UiContext.CheckboxBox, cbH);
            bool onCheck = false;
            if (comp is not Transform)
            {
                bool en = comp.Enabled; bool nen = ui.Checkbox("en_" + cid, checkRect.X, checkRect.Y, "", en, true);
                if (nen != en) { comp.Enabled = nen; st.Scene.NotifyHierarchyChanged(); }
                onCheck = checkRect.Contains(ui.Input.Mouse);
                if (hoverBar && onCheck) ui.Tooltip(comp.Enabled ? "Disable component" : "Enable component");
            }
            var delRect = new RectF(bar.Right - 28, bar.Center.Y - 11, 22, 22);
            if (comp is not Transform)
            {
                bool delHover = hoverBar && delRect.Contains(ui.Input.Mouse);
                if (delHover) ui.Renderer.DrawRect(delRect.X, delRect.Y, delRect.W, delRect.H, t.Danger.WithAlpha(0.25f), 4f);
                if (ui.IconButton("del_" + cid, delRect, "close", false, true, delHover ? t.Danger : t.TextDim, 12, "Remove component"))
                {
                    go.RemoveComponent(comp); st.Scene.NotifyHierarchyChanged();
                    if (comp is AnimatorComponent) RuntimeWorld.EnsurePreviewAnimators(st.Scene, app.Db);
                    y += 40; break;
                }
            }
            if (hoverBar && ui.Input.LeftPressed && !onCheck && !delRect.Contains(ui.Input.Mouse)) { open = !open; _compExpanded[cid] = open; }
            y += 34;
            if (open)
            {
                ui.PushId(cid);
                float bodyStart = y;
                DrawComponentBody(ui, go, comp, x + 10, ref y, w - 20, cid, labelW - 10);
                if (y > bodyStart) y += 2;
                ui.PopId();
            }
            y += 8;
        }

        // ---- add component
        var addRect = new RectF(x, y, w, 32);
        if (ui.Button("add_component", addRect, "Add Component", "plus")) OpenAddComponentPopup(ui, go, addRect);
        y += 44;
        _contentH = MathF.Max(rect.H + 10, y - top + 30);
        ui.PopScroll(ref _scrollY);
    }

    private static float LabelColumn(float w) => Math.Clamp(w * 0.40f, 92f, 132f);

    /// <summary>Draws the label column of a Unity field row and returns the value rect.</summary>
    private static RectF Row(UiContext ui, float x, float y, float w, string label, float labelW, float rowH = RowH)
    {
        ui.Label(label, x, ui.TextCenterY(y + rowH * 0.5f), labelW - 6, ui.Theme.TextDim, 0);
        return new RectF(x + labelW, y, MathF.Max(20f, w - labelW), rowH);
    }

    // ================================================================ tag / layer fields
    private void TagField(UiContext ui, string id, RectF rect, GameObject go)
    {
        var st = _app.State; var t = ui.Theme; var tags = st.Tags;
        ulong uid = ui.Id(id); ui.RegisterRect(id, rect);
        bool hover = InspectorWidgets.PointerOver(ui, rect) && !ui.HasPopup;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.InputBg, t.CornerRadius - 1f);
        ui.Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, hover ? t.BorderStrong : t.InputBorder, 1f, t.CornerRadius - 1f);
        string current = string.IsNullOrEmpty(go.Tag) ? TagManager.Untagged : go.Tag;
        ui.DrawIcon("tag", rect.X + 6, rect.Center.Y - 7, 14, t.TextDim);
        ui.Label(current, rect.X + 26, ui.TextCenterY(rect.Center.Y), rect.W - 48, t.Text, 0);
        ui.DrawIcon("chevron-down", rect.Right - 20, rect.Center.Y - 6, 12, t.TextDim);
        if (hover) ui.Tooltip("Tag — click to choose, add or remove tags");
        if (!(hover && ui.Input.LeftPressed)) return;

        float rowH = 26f;
        float h = tags.Tags.Count * rowH + 12f + rowH + 10f;
        ui.OpenPopupAt(uid, rect.X, rect.Bottom + 3, MathF.Max(rect.W, 220f), h, pr =>
        {
            float cy = pr.Y + 5f;
            foreach (var tag in tags.Tags)
            {
                var row = new RectF(pr.X + 4, cy, pr.W - 8, rowH - 2);
                bool rh = row.Contains(ui.Input.Mouse);
                bool sel = string.Equals(tag, current, StringComparison.OrdinalIgnoreCase);
                if (rh) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 4f);
                else if (sel) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.SelectionSoft, 4f);
                if (sel) ui.DrawIcon("check", row.X + 6, row.Center.Y - 7, 14, t.Accent);
                ui.Label(tag, row.X + 28, ui.TextCenterY(row.Center.Y), row.W - 36, t.Text, 0);
                if (rh && ui.Input.LeftPressed) { ui.ClosePopup(); go.Tag = tag; st.Scene.NotifyHierarchyChanged(); }
                cy += rowH;
            }
            ui.Renderer.DrawRect(pr.X + 8, cy + 3, pr.W - 16, 1, t.Border); cy += 8f;
            var manage = new RectF(pr.X + 4, cy, pr.W - 8, rowH - 2);
            bool mh = manage.Contains(ui.Input.Mouse);
            if (mh) ui.Renderer.DrawRect(manage.X, manage.Y, manage.W, manage.H, t.Hover, 4f);
            ui.DrawIcon("plus", manage.X + 6, manage.Center.Y - 7, 14, t.Accent);
            ui.Label("Add / Remove Tags…", manage.X + 28, ui.TextCenterY(manage.Center.Y), manage.W - 36, t.Text, 0);
            if (mh && ui.Input.LeftPressed) { ui.ClosePopup(); _app.OpenFloatingPanel("tags"); }
        }, true, rect.Y);
    }

    private void LayerField(UiContext ui, string id, RectF rect, GameObject go)
    {
        var st = _app.State; var t = ui.Theme; var tags = st.Tags;
        ulong uid = ui.Id(id); ui.RegisterRect(id, rect);
        bool hover = InspectorWidgets.PointerOver(ui, rect) && !ui.HasPopup;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.InputBg, t.CornerRadius - 1f);
        ui.Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, hover ? t.BorderStrong : t.InputBorder, 1f, t.CornerRadius - 1f);
        string current = tags.LayerName(go.Layer);
        if (string.IsNullOrEmpty(current)) current = "Layer " + go.Layer + " (unnamed)";
        ui.DrawIcon("layers", rect.X + 6, rect.Center.Y - 7, 14, t.TextDim);
        ui.Label(current, rect.X + 26, ui.TextCenterY(rect.Center.Y), rect.W - 48, t.Text, 0);
        ui.DrawIcon("chevron-down", rect.Right - 20, rect.Center.Y - 6, 12, t.TextDim);
        if (hover) ui.Tooltip("Layer — click to choose, add or remove layers");
        if (!(hover && ui.Input.LeftPressed)) return;

        var named = tags.NamedLayers().ToList();
        float rowH = 26f;
        float h = named.Count * rowH + 12f + rowH + 10f;
        ui.OpenPopupAt(uid, rect.X, rect.Bottom + 3, MathF.Max(rect.W, 220f), MathF.Min(h, 420f), pr =>
        {
            float scroll = 0f; float contentH = named.Count * rowH + 8f;
            var list = new RectF(pr.X, pr.Y + 4, pr.W, pr.H - rowH - 14f);
            scroll = Math.Clamp(scroll, 0, MathF.Max(0, contentH - list.H));
            if (pr.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0) scroll = Math.Clamp(scroll - ui.Input.Scroll.Y * rowH, 0, MathF.Max(0, contentH - list.H));
            ui.Renderer.PushClip(list);
            float cy = list.Y + 2 - scroll;
            foreach (var (index, name) in named)
            {
                var row = new RectF(pr.X + 4, cy, pr.W - 8, rowH - 2);
                if (row.Bottom >= list.Y && row.Y <= list.Bottom)
                {
                    bool rh = row.Contains(ui.Input.Mouse);
                    bool sel = index == go.Layer;
                    if (rh) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 4f);
                    else if (sel) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.SelectionSoft, 4f);
                    if (sel) ui.DrawIcon("check", row.X + 6, row.Center.Y - 7, 14, t.Accent);
                    ui.Label(name, row.X + 28, ui.TextCenterY(row.Center.Y), row.W - 70, t.Text, 0);
                    ui.Label(index.ToString(), row.Right - 40, ui.TextCenterY(row.Center.Y), 32, t.TextDisabled, t.SmallFontSize, false, true, 2);
                    if (rh && ui.Input.LeftPressed) { ui.ClosePopup(); go.Layer = index; st.Scene.NotifyHierarchyChanged(); }
                }
                cy += rowH;
            }
            ui.Renderer.PopClip();
            float fy = pr.Bottom - rowH - 6f;
            ui.Renderer.DrawRect(pr.X + 8, fy - 4, pr.W - 16, 1, t.Border);
            var manage = new RectF(pr.X + 4, fy, pr.W - 8, rowH - 2);
            bool mh = manage.Contains(ui.Input.Mouse);
            if (mh) ui.Renderer.DrawRect(manage.X, manage.Y, manage.W, manage.H, t.Hover, 4f);
            ui.DrawIcon("plus", manage.X + 6, manage.Center.Y - 7, 14, t.Accent);
            ui.Label("Add / Remove Layers…", manage.X + 28, ui.TextCenterY(manage.Center.Y), manage.W - 36, t.Text, 0);
            if (mh && ui.Input.LeftPressed) { ui.ClosePopup(); _app.OpenFloatingPanel("tags"); }
        }, true, rect.Y);
    }

    // ================================================================ component bodies
    private void DrawComponentBody(UiContext ui, GameObject go, Component comp, float x, ref float y, float w, string cid, float labelW)
    {
        var app = _app; var st = app.State; var db = app.Db; var t = ui.Theme;
        switch (comp)
        {
            case Transform tr:
            {
                int n = st.Selection.Count;
                var lpos = tr.LocalPosition; var np = InspectorWidgets.AxisVec3(ui, "pos", x, y, w, "Position", lpos, 0.02f, "0.###", true, labelW);
                if (np != lpos) { foreach (var g in st.Selection) if (g != null) g.Transform.LocalPosition = np; st.Scene.NotifyHierarchyChanged(); }
                y += RowStep;
                var leul = tr.LocalEulerAngles; var ne = InspectorWidgets.AxisVec3(ui, "rot", x, y, w, "Rotation", leul, 0.25f, "0.##", true, labelW);
                if (ne != leul) { foreach (var g in st.Selection) if (g != null) g.Transform.LocalEulerAngles = ne; st.Scene.NotifyHierarchyChanged(); }
                y += RowStep;
                var lsc = tr.LocalScale; var ns = InspectorWidgets.AxisVec3(ui, "scale", x, y, w, "Scale", lsc, 0.01f, "0.###", true, labelW);
                if (ns != lsc) { foreach (var g in st.Selection) if (g != null) g.Transform.LocalScale = ns; st.Scene.NotifyHierarchyChanged(); }
                y += RowStep;
                if (n > 1) { ui.Label($"Editing {n} selected objects (absolute local values applied to all).", x, y, w, t.TextDim, t.SmallFontSize); y += 20; }
                break;
            }
            case MeshFilter mf:
            {
                MeshField(ui, "mf_mesh", Row(ui, x, y, w, "Mesh", labelW), mf.IsBuiltin ? AssetRef.None : new AssetRef(mf.ModelGuid, mf.MeshSubKey),
                    mf.IsBuiltin ? PrimitiveMeshFactory.DisplayName(mf.BuiltinMesh) + "  ·  built-in" : null,
                    mf.IsBuiltin ? PrimitiveIcon(mf.BuiltinMesh) : null,
                    includeBuiltins: true, mf.IsBuiltin ? mf.BuiltinMesh : null,
                    r => { if (r.IsEmpty) mf.SetBuiltin(BuiltinMesh.Cube); else mf.SetModel(r, r); RuntimeWorld.EnsurePreviewAnimators(st.Scene, db); st.Scene.NotifyHierarchyChanged(); },
                    b => { mf.SetBuiltin(b); st.Scene.NotifyHierarchyChanged(); });
                y += RowStep + 2;
                break;
            }
            case MeshRenderer mr:
            {
                int slots = go.GetComponent<MeshFilter>()?.LoadMesh(db)?.SubMeshes.Count ?? 0;
                DrawRendererBody(ui, mr, "mr_", x, ref y, w, labelW, slots);
                break;
            }
            case SkinnedMeshRenderer smr:
            {
                MeshField(ui, "smr_mesh", Row(ui, x, y, w, "Mesh", labelW), smr.MeshRef, null, null,
                    includeBuiltins: false, null,
                    r => { smr.SetMesh(r); st.Scene.NotifyHierarchyChanged(); },
                    null, allowNone: true);
                y += RowStep;
                // Root Bone: one of this renderer's bone transforms (Unity's rootBone); bones are scene objects
                var boneList = smr.Bones ?? new List<string>();
                var names = new List<string> { "(None)" }; names.AddRange(boneList);
                int cur = string.IsNullOrEmpty(smr.RootBone) ? 0 : Math.Max(0, names.IndexOf(smr.RootBone));
                ui.Dropdown("smr_root", Row(ui, x, y, w, "Root Bone", labelW), cur, names, i =>
                {
                    smr.RootBone = i <= 0 ? "" : names[i]; st.Scene.NotifyHierarchyChanged();
                });
                y += RowStep;
                int bound = 0; for (int i = 0; i < boneList.Count; i++) if (smr.ResolveBone(i) != null) bound++;
                InspectorWidgets.KeyValue(ui, x, y, w, "Bones", boneList.Count == 0 ? "none (bind pose)" : $"{bound}/{boneList.Count} transform(s) bound");
                y += 22;
                int slots = smr.LoadMesh(db)?.SubMeshes.Count ?? 0;
                DrawRendererBody(ui, smr, "smr_", x, ref y, w, labelW, slots);
                break;
            }
            case Camera cam:
            {
                float fov = cam.FieldOfView; float nf = ui.Slider("cam_fov", Row(ui, x, y, w, "Field of View", labelW, 26), "", fov, 15, 120, "0.0");
                if (MathF.Abs(nf - fov) > 0.01f) { cam.FieldOfView = MathF.Round(nf * 10) / 10f; st.Scene.NotifyHierarchyChanged(); }
                y += 30;
                var clip = Row(ui, x, y, w, "Clipping Planes", labelW);
                float near = cam.NearClip; float nnear = ui.DragFloat("cam_near", new RectF(clip.X, clip.Y, (clip.W - 6) / 2, RowH), near, 0.005f, 0.001f, 100f, "0.###");
                if (MathF.Abs(nnear - near) > 1e-7f) { cam.NearClip = MathF.Max(0.001f, nnear); cam.FarClip = MathF.Max(cam.FarClip, cam.NearClip + 1f); }
                float far = cam.FarClip; float nfar = ui.DragFloat("cam_far", new RectF(clip.X + (clip.W - 6) / 2 + 6, clip.Y, (clip.W - 6) / 2, RowH), far, 0.5f, 1f, 20000f, "0.#");
                if (MathF.Abs(nfar - far) > 1e-4f) cam.FarClip = MathF.Max(cam.NearClip + 0.1f, nfar);
                y += RowStep;
                InspectorWidgets.ColorField(ui, "cam_bg", Row(ui, x, y, w, "Background", labelW), cam.BackgroundColor, c => cam.BackgroundColor = c);
                y += RowStep;
                var depth = Row(ui, x, y, w, "Depth", labelW);
                float d = cam.Depth; float nd = ui.DragFloat("cam_depth", new RectF(depth.X, depth.Y, 90, RowH), d, 0.01f, -100, 100, "0.##");
                if (MathF.Abs(nd - d) > 1e-6f) cam.Depth = nd;
                y += RowStep;
                bool main = cam.IsMainCamera; bool nmain = ui.Checkbox("cam_main", x, y + 4, "Main Camera", main);
                if (nmain != main) { cam.IsMainCamera = nmain; st.Scene.NotifyHierarchyChanged(); }
                bool hdr = cam.HDR; bool nhdr = ui.Checkbox("cam_hdr", x + 150, y + 4, "HDR", hdr); if (nhdr != hdr) cam.HDR = nhdr;
                y += 30;
                if (ui.Button("cam_align", new RectF(x, y, 170, 26), "Align to Scene View", "camera"))
                { cam.Transform.Position = st.SceneCamera.Position; cam.Transform.Rotation = st.SceneCamera.GetRotation(); st.Scene.NotifyHierarchyChanged(); }
                y += 32;
                break;
            }
            case Light light:
            {
                var names = Enum.GetNames<LightType>();
                ui.Dropdown("light_type", Row(ui, x, y, w, "Type", labelW), (int)light.Type, names, i => { light.Type = (LightType)Math.Clamp(i, 0, 2); st.Scene.NotifyHierarchyChanged(); });
                y += RowStep;
                InspectorWidgets.ColorField(ui, "light_color", Row(ui, x, y, w, "Color", labelW), light.Color, c => { light.Color = c; st.Scene.NotifyHierarchyChanged(); });
                y += RowStep;
                float inten = light.Intensity; float ninten = ui.Slider("light_int", Row(ui, x, y, w, "Intensity", labelW, 26), "", inten, 0f, 12f, "0.00");
                if (MathF.Abs(ninten - inten) > 0.001f) { light.Intensity = MathF.Round(ninten * 100) / 100f; st.Scene.NotifyHierarchyChanged(); }
                y += 30;
                if (light.Type != LightType.Directional)
                {
                    float range = light.Range; float nrange = ui.Slider("light_range", Row(ui, x, y, w, "Range", labelW, 26), "", range, 0.5f, 60f, "0.0");
                    if (MathF.Abs(nrange - range) > 0.005f) { light.Range = MathF.Round(nrange * 10) / 10f; st.Scene.NotifyHierarchyChanged(); }
                    y += 30;
                }
                if (light.Type == LightType.Spot)
                {
                    float sa = light.SpotAngle; float nsa = ui.Slider("light_spot", Row(ui, x, y, w, "Spot Angle", labelW, 26), "", sa, 2f, 170f, "0");
                    if (MathF.Abs(nsa - sa) > 0.05f) { light.SpotAngle = MathF.Round(nsa); light.InnerSpotAngle = MathF.Min(light.InnerSpotAngle, light.SpotAngle - 1f); st.Scene.NotifyHierarchyChanged(); }
                    y += 30;
                    float ia = light.InnerSpotAngle; float nia = ui.Slider("light_inner", Row(ui, x, y, w, "Inner Angle", labelW, 26), "", ia, 1f, MathF.Max(2f, light.SpotAngle - 1f), "0");
                    if (MathF.Abs(nia - ia) > 0.05f) { light.InnerSpotAngle = MathF.Round(nia); st.Scene.NotifyHierarchyChanged(); }
                    y += 30;
                }
                bool sh = light.CastShadows; bool nsh = ui.Checkbox("light_shadows", x, y + 4, "Cast Shadows", sh, light.Type == LightType.Directional);
                if (nsh != sh) { light.CastShadows = nsh; st.Scene.NotifyHierarchyChanged(); }
                y += 30;
                if (light.Type == LightType.Directional)
                {
                    float ss = light.ShadowStrength; float nss = ui.Slider("light_shadowstr", Row(ui, x, y, w, "Shadow Strength", labelW, 26), "", ss, 0f, 1f, "0.00");
                    if (MathF.Abs(nss - ss) > 0.002f) light.ShadowStrength = nss;
                    y += 30;
                }
                break;
            }
            case AnimatorComponent ac:
            {
                InspectorWidgets.AssetField(app, ui, "anim_ctrl", Row(ui, x, y, w, "Controller", labelW), ac.ControllerRef, AssetType.AnimatorController, r =>
                { ac.ControllerGuid = r.Guid; ac.PreviewRuntime = null; ac.Runtime = null; RuntimeWorld.EnsurePreviewAnimators(st.Scene, db); st.Scene.NotifyHierarchyChanged(); });
                y += RowStep + 2;
                float sp = ac.Speed; float nsp = ui.Slider("anim_speed", Row(ui, x, y, w, "Speed", labelW, 26), "", sp, 0f, 3f, "0.00");
                if (MathF.Abs(nsp - sp) > 0.002f) ac.Speed = MathF.Round(nsp * 100) / 100f;
                y += 30;
                bool arm = ac.ApplyRootMotion; bool narm = ui.Checkbox("anim_root", x, y + 4, "Apply Root Motion", arm); if (narm != arm) ac.ApplyRootMotion = narm;
                y += 30;
                var rt = ac.ActiveRuntime;
                if (rt != null)
                {
                    var d = rt.GetBaseLayerDebug(); var dbg = new RectF(x, y, w, 76); InspectorWidgets.CardBackground(ui, dbg, t.InputBg.WithAlpha(0.6f));
                    ui.Label(rt.ControllerName + "  ·  Base Layer", x + 10, y + 6, w - 20, t.TextDim, t.SmallFontSize);
                    ui.Label($"State: {d.CurrentStateName}", x + 10, y + 24, w - 20, t.Text, 0, true);
                    if (d.InTransition) { ui.Label($"→ {d.ToStateName}  ({d.TransitionAlpha * 100:F0}%)", x + 10, y + 46, 160, t.Warning, t.SmallFontSize + 1, true); ui.ProgressBar(new RectF(x + 160, y + 52, w - 172, 6), d.TransitionAlpha, t.Warning); }
                    else { ui.Label($"normalized time {d.NormalizedTime:F2}", x + 10, y + 48, w - 20, t.TextDim, t.SmallFontSize, false, true); ui.ProgressBar(new RectF(x + 10, y + 64, w - 20, 4), d.NormalizedTime, t.Accent); }
                    y += 82;
                    if (rt.ParameterCount > 0)
                    {
                        ui.Label("Parameters", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20;
                        foreach (var p in rt.Controller.Parameters.Take(6))
                        {
                            string val = p.Type switch { AnimatorParameterType.Float => rt.GetFloat(p.Name).ToString("F2"), AnimatorParameterType.Int => rt.GetInt(p.Name).ToString(), _ => rt.GetBool(p.Name).ToString() };
                            ui.Label(p.Name, x, y, w * 0.5f, t.Text, t.SmallFontSize + 1, false, true); ui.Label(val, x + w * 0.5f, y, w * 0.5f, t.Accent, t.SmallFontSize + 1, true, true, 2); y += 19;
                        }
                    }
                }
                else ui.Label("No controller assigned.", x, y, w, t.TextDisabled, t.SmallFontSize + 1);
                break;
            }
            case RigidbodyComponent rb:
            {
                var mass = Row(ui, x, y, w, "Mass", labelW);
                float m = rb.Mass; float nm = ui.DragFloat("rb_mass", new RectF(mass.X, mass.Y, 110, RowH), m, 0.05f, 0.01f, 10000f, "0.###");
                if (MathF.Abs(nm - m) > 1e-6f) rb.Mass = nm; y += RowStep;
                bool ug = rb.UseGravity; bool nug = ui.Checkbox("rb_grav", x, y + 4, "Use Gravity", ug); if (nug != ug) rb.UseGravity = nug;
                bool kin = rb.IsKinematic; bool nkin = ui.Checkbox("rb_kin", x + 150, y + 4, "Is Kinematic", kin); if (nkin != kin) rb.IsKinematic = nkin; y += 30;
                bool fr = rb.FreezeRotation; bool nfr = ui.Checkbox("rb_freeze", x, y + 4, "Freeze Rotation", fr); if (nfr != fr) rb.FreezeRotation = nfr; y += 30;
                float ld = rb.LinearDamping; float nld = ui.Slider("rb_ld", Row(ui, x, y, w, "Drag", labelW, 26), "", ld, 0f, 0.5f, "0.000");
                if (MathF.Abs(nld - ld) > 0.0002f) rb.LinearDamping = nld; y += 30;
                float ad = rb.AngularDamping; float nad = ui.Slider("rb_ad", Row(ui, x, y, w, "Angular Drag", labelW, 26), "", ad, 0f, 0.5f, "0.000");
                if (MathF.Abs(nad - ad) > 0.0002f) rb.AngularDamping = nad; y += 30;
                var iv = rb.InitialVelocity; var niv = InspectorWidgets.AxisVec3(ui, "rb_vel", x, y, w, "Initial Velocity", iv, 0.02f, "0.###", true, labelW);
                if (niv != iv) rb.InitialVelocity = niv; y += RowStep;
                break;
            }
            case Collider col:
            {
                var c = col.Center; var nc = InspectorWidgets.AxisVec3(ui, "col_center", x, y, w, "Center", c, 0.01f, "0.###", true, labelW);
                if (nc != c) col.Center = nc; y += RowStep;
                switch (col)
                {
                    case BoxCollider box:
                    {
                        var s = box.Size; var ns = InspectorWidgets.AxisVec3(ui, "col_size", x, y, w, "Size", s, 0.01f, "0.###", true, labelW);
                        if (ns != s) box.Size = new Vector3(MathF.Max(0.01f, ns.X), MathF.Max(0.01f, ns.Y), MathF.Max(0.01f, ns.Z));
                        y += RowStep; break;
                    }
                    case SphereCollider sph:
                    {
                        var rr = Row(ui, x, y, w, "Radius", labelW);
                        float r = sph.Radius; float nr = ui.DragFloat("col_radius", new RectF(rr.X, rr.Y, 110, RowH), r, 0.01f, 0.01f, 1000f, "0.###");
                        if (MathF.Abs(nr - r) > 1e-6f) sph.Radius = MathF.Max(0.01f, nr); y += RowStep; break;
                    }
                    case CapsuleCollider cap:
                    {
                        var rr = Row(ui, x, y, w, "Radius", labelW);
                        float cr = cap.Radius; float ncr = ui.DragFloat("col_crad", new RectF(rr.X, rr.Y, 110, RowH), cr, 0.01f, 0.01f, 1000f, "0.###");
                        if (MathF.Abs(ncr - cr) > 1e-6f) { cap.Radius = MathF.Max(0.01f, ncr); cap.Height = MathF.Max(cap.Height, cap.Radius * 2f); }
                        y += RowStep;
                        var hr = Row(ui, x, y, w, "Height", labelW);
                        float ch = cap.Height; float nch = ui.DragFloat("col_cheight", new RectF(hr.X, hr.Y, 110, RowH), ch, 0.01f, 0.02f, 1000f, "0.###");
                        if (MathF.Abs(nch - ch) > 1e-6f) cap.Height = MathF.Max(nch, cap.Radius * 2f); y += RowStep; break;
                    }
                }
                bool trig = col.IsTrigger; bool ntrig = ui.Checkbox("col_trig", x, y + 4, "Is Trigger", trig); if (ntrig != trig) col.IsTrigger = ntrig; y += 30;
                break;
            }
            case PlayerController pc:
            {
                FloatRow(ui, "pc_walk", x, ref y, w, labelW, "Walk Speed", pc.WalkSpeed, 0.02f, 0.1f, 20f, "0.##", v => pc.WalkSpeed = v);
                FloatRow(ui, "pc_run", x, ref y, w, labelW, "Run Speed", pc.RunSpeed, 0.02f, 0.1f, 20f, "0.##", v => pc.RunSpeed = v);
                FloatRow(ui, "pc_jump", x, ref y, w, labelW, "Jump Speed", pc.JumpSpeed, 0.02f, 0f, 30f, "0.##", v => pc.JumpSpeed = v);
                FloatRow(ui, "pc_grav", x, ref y, w, labelW, "Gravity", pc.Gravity, 0.05f, 0f, 60f, "0.##", v => pc.Gravity = v);
                var pr = Row(ui, x, y, w, "Speed Parameter", labelW);
                pc.SpeedParameter = ui.TextInput("pc_param", pr, pc.SpeedParameter, "Animator float parameter", true); y += RowStep;
                bool fpz = pc.FacePlusZ; bool nfpz = ui.Checkbox("pc_face", x, y + 4, "Model Faces +Z (forward)", fpz); if (nfpz != fpz) pc.FacePlusZ = nfpz; y += 30;
                break;
            }
            case FirstPersonController fp:
            {
                FloatRow(ui, "fp_move", x, ref y, w, labelW, "Move Speed", fp.MoveSpeed, 0.05f, 0.5f, 20f, "0.##", v => fp.MoveSpeed = v);
                FloatRow(ui, "fp_sprint", x, ref y, w, labelW, "Sprint Speed", fp.SprintSpeed, 0.05f, 0.5f, 30f, "0.##", v => fp.SprintSpeed = v);
                FloatRow(ui, "fp_jump", x, ref y, w, labelW, "Jump Speed", fp.JumpSpeed, 0.05f, 0f, 30f, "0.##", v => fp.JumpSpeed = v);
                FloatRow(ui, "fp_grav", x, ref y, w, labelW, "Gravity", fp.Gravity, 0.05f, 0f, 80f, "0.##", v => fp.Gravity = v);
                FloatRow(ui, "fp_eye", x, ref y, w, labelW, "Eye Height", fp.EyeHeight, 0.01f, 0.2f, 10f, "0.##", v => fp.EyeHeight = v);
                FloatRow(ui, "fp_sens", x, ref y, w, labelW, "Mouse Sensitivity", fp.MouseSensitivity, 0.005f, 0.01f, 2f, "0.###", v => fp.MouseSensitivity = v);
                float fv = fp.BaseFov; float nfv = ui.Slider("fp_fov", Row(ui, x, y, w, "Field of View", labelW, 26), "", fv, 50f, 120f, "0");
                if (MathF.Abs(nfv - fv) > 0.05f) fp.BaseFov = MathF.Round(nfv); y += 30;
                FloatRow(ui, "fp_mag", x, ref y, w, labelW, "Magazine Size", fp.MagazineSize, 0.2f, 1f, 99f, "0", v => fp.MagazineSize = Math.Clamp((int)MathF.Round(v), 1, 99));
                FloatRow(ui, "fp_rate", x, ref y, w, labelW, "Fire Rate", fp.FireRate, 0.05f, 0.5f, 30f, "0.##", v => fp.FireRate = v);
                FloatRow(ui, "fp_dmg", x, ref y, w, labelW, "Damage", fp.Damage, 0.2f, 1f, 1000f, "0.##", v => fp.Damage = v);
                FloatRow(ui, "fp_reload", x, ref y, w, labelW, "Reload Time", fp.ReloadTime, 0.01f, 0.1f, 5f, "0.##", v => fp.ReloadTime = v);
                FloatRow(ui, "fp_range", x, ref y, w, labelW, "Range", fp.Range, 0.2f, 1f, 500f, "0.#", v => fp.Range = v);
                FloatRow(ui, "fp_recoil", x, ref y, w, labelW, "Recoil Pitch", fp.RecoilPitch, 0.02f, 0f, 10f, "0.##", v => fp.RecoilPitch = v);
                var camRow = Row(ui, x, y, w, "Camera", labelW);
                fp.CameraName = ui.TextInput("fp_cam", camRow, fp.CameraName, "First child camera"); y += RowStep;
                var rigRow = Row(ui, x, y, w, "Weapon Rig", labelW);
                fp.WeaponRigName = ui.TextInput("fp_rig", rigRow, fp.WeaponRigName, "Optional child"); y += RowStep;
                var mzRow = Row(ui, x, y, w, "Muzzle Flash", labelW);
                fp.MuzzleFlashName = ui.TextInput("fp_muzzle", mzRow, fp.MuzzleFlashName, "Optional child"); y += RowStep;
                break;
            }
            case TargetDummy td:
            {
                FloatRow(ui, "td_hp", x, ref y, w, labelW, "Health", td.Health, 0.5f, 1f, 10000f, "0.#", v => td.Health = v);
                FloatRow(ui, "td_score", x, ref y, w, labelW, "Score Value", td.ScoreValue, 1f, 0f, 100000f, "0", v => td.ScoreValue = v);
                FloatRow(ui, "td_resp", x, ref y, w, labelW, "Respawn Seconds", td.RespawnSeconds, 0.05f, 0.1f, 120f, "0.##", v => td.RespawnSeconds = v);
                FloatRow(ui, "td_pulse", x, ref y, w, labelW, "Hit Pulse", td.HitPulse, 0.01f, 0f, 1f, "0.##", v => td.HitPulse = v);
                break;
            }
            case CameraFollow cf:
            {
                var tr = Row(ui, x, y, w, "Target", labelW);
                cf.TargetName = ui.TextInput("cf_target", tr, cf.TargetName, "Object name"); y += RowStep;
                float dist = cf.Distance; float nd = ui.Slider("cf_dist", Row(ui, x, y, w, "Distance", labelW, 26), "", dist, 2f, 18f, "0.0");
                if (MathF.Abs(nd - dist) > 0.005f) cf.Distance = MathF.Round(nd * 10) / 10f; y += 30;
                float yaw = cf.Yaw; float nyaw = ui.Slider("cf_yaw", Row(ui, x, y, w, "Yaw", labelW, 26), "", yaw, -180f, 180f, "0");
                if (MathF.Abs(nyaw - yaw) > 0.05f) cf.Yaw = MathF.Round(nyaw); y += 30;
                float pitch = cf.Pitch; float np = ui.Slider("cf_pitch", Row(ui, x, y, w, "Pitch", labelW, 26), "", pitch, -25f, 70f, "0");
                if (MathF.Abs(np - pitch) > 0.05f) cf.Pitch = MathF.Round(np); y += 30;
                float h = cf.Height; float nh = ui.Slider("cf_h", Row(ui, x, y, w, "Height", labelW, 26), "", h, 0.2f, 8f, "0.0");
                if (MathF.Abs(nh - h) > 0.005f) cf.Height = MathF.Round(nh * 10) / 10f; y += 30;
                bool mo = cf.AllowMouseOrbit; bool nmo = ui.Checkbox("cf_orbit", x, y + 4, "Allow Mouse Orbit (RMB)", mo); if (nmo != mo) cf.AllowMouseOrbit = nmo; y += 30;
                break;
            }
            case RotatorBehaviour rot:
            {
                var ax = rot.Axis; var nax = InspectorWidgets.AxisVec3(ui, "rot_axis", x, y, w, "Axis", ax, 0.01f, "0.###", true, labelW);
                if (nax != ax) rot.Axis = nax; y += RowStep;
                float dps = rot.DegreesPerSecond; float ndps = ui.Slider("rot_dps", Row(ui, x, y, w, "Degrees / Sec", labelW, 26), "", dps, -360f, 360f, "0");
                if (MathF.Abs(ndps - dps) > 0.1f) rot.DegreesPerSecond = MathF.Round(ndps); y += 30;
                break;
            }
        }
    }

    private static void FloatRow(UiContext ui, string id, float x, ref float y, float w, float labelW, string label, float value, float speed, float min, float max, string format, Action<float> set)
    {
        var r = Row(ui, x, y, w, label, labelW);
        float nv = ui.DragFloat(id, new RectF(r.X, r.Y, MathF.Min(140f, r.W), RowH), value, speed, min, max, format);
        if (MathF.Abs(nv - value) > 1e-6f) set(nv);
        y += RowStep;
    }

    /// <summary>
    /// Unity-style Mesh object field: one dropdown listing the built-in primitives (optional) and every mesh sub-asset
    /// of the imported models. A double click pings the referenced model in the Project panel.
    /// </summary>
    private void MeshField(UiContext ui, string id, RectF rect, AssetRef current, string labelOverride, string iconOverride,
        bool includeBuiltins, BuiltinMesh? builtinSelected, Action<AssetRef> onPickAsset, Action<BuiltinMesh> onPickBuiltin, bool allowNone = false)
    {
        var app = _app; var st = _app.State;
        List<AssetPickerEntry> extra = null;
        if (includeBuiltins)
        {
            extra = new List<AssetPickerEntry>();
            foreach (var mesh in Enum.GetValues<BuiltinMesh>())
            {
                var captured = mesh;
                extra.Add(new AssetPickerEntry
                {
                    Label = PrimitiveMeshFactory.DisplayName(captured),
                    Icon = PrimitiveIcon(captured),
                    Group = "Built-in",
                    Selected = builtinSelected.HasValue && builtinSelected.Value == captured,
                    OnPick = () => onPickBuiltin?.Invoke(captured)
                });
            }
        }
        InspectorWidgets.AssetField(app, ui, id, rect, current, AssetType.Mesh, onPickAsset, allowNone, "None (no mesh)", labelOverride, iconOverride, extra);
    }

    /// <summary>
    /// Subtle horizontal rule with a centred caption (and optional info text) used to separate the groups inside a
    /// component body — always visible, no collapsible header.
    /// </summary>
    private static float SectionDivider(UiContext ui, float x, float y, float w, string title, string info = null)
    {
        var t = ui.Theme; float fs = t.SmallFontSize;
        string text = string.IsNullOrEmpty(info) ? title : title + "  ·  " + info;
        float tw = ui.TextWidth(text, fs, true);
        float cy = y + 10f, gap = 10f;
        float half = MathF.Min((w - tw) * 0.5f - gap, w * 0.5f - 10f);
        if (half > 6f)
        {
            ui.Renderer.DrawRect(x, cy, half, 1f, t.Border);
            ui.Renderer.DrawRect(x + w - half, cy, half, 1f, t.Border);
        }
        ui.Label(text, x, cy - ui.Fonts.Get(fs).LineHeight * 0.5f + 1f, w, t.TextDim, fs, true, false, 1);
        return y + 24f;
    }

    /// <summary>Shared Unity-style renderer body: divider-separated Materials (size + element slots), Lighting and Advanced.</summary>
    private void DrawRendererBody(UiContext ui, Renderer renderer, string idPrefix, float x, ref float y, float w, float labelW, int meshSlots)
    {
        var app = _app; var st = app.State; var t = ui.Theme;

        // ---------------- Materials (slots only — properties live on the material asset)
        int slots = renderer.Materials.Count;
        y = SectionDivider(ui, x, y, w, "Materials", slots == 1 ? "1 slot" : slots + " slots");
        var sizeRect = Row(ui, x, y, w, "Size", labelW);
        int size = renderer.Materials.Count;
        int nsize = ui.DragInt(idPrefix + "mat_size", new RectF(sizeRect.X, sizeRect.Y, 90, RowH), size, 1f, 0, 32);
        if (nsize != size) { renderer.SetMaterialCount(nsize); st.Scene.NotifyHierarchyChanged(); }
        y += RowStep;
        for (int i = 0; i < renderer.Materials.Count; i++)
        {
            int slot = i;
            InspectorWidgets.AssetField(app, ui, idPrefix + "mat_" + i, Row(ui, x, y, w, "Element " + i, labelW), renderer.GetMaterialOverride(i), AssetType.Material,
                r => { renderer.SetMaterialOverride(slot, r); st.Scene.NotifyHierarchyChanged(); }, true, "None (mesh material)");
            y += RowStep + 2;
        }
        if (meshSlots > 0 && renderer.Materials.Count != meshSlots)
        {
            ui.Label($"Mesh uses {meshSlots} sub-mesh slot(s); empty slots fall back to the mesh's own material.", x, y, w, t.TextDisabled, t.SmallFontSize);
            y += 20;
        }
        y += 4;

        // ---------------- Lighting
        y = SectionDivider(ui, x, y, w, "Lighting");
        bool cs = renderer.CastShadows; bool ncs = ui.Checkbox(idPrefix + "cast", x, y + 4, "Cast Shadows", cs);
        if (ncs != cs) { renderer.CastShadows = ncs; st.Scene.NotifyHierarchyChanged(); }
        y += 28;
        bool rs = renderer.ReceiveShadows; bool nrs = ui.Checkbox(idPrefix + "recv", x, y + 4, "Receive Shadows", rs);
        if (nrs != rs) { renderer.ReceiveShadows = nrs; st.Scene.NotifyHierarchyChanged(); }
        y += 30;
        y += 4;

        // ---------------- Advanced
        y = SectionDivider(ui, x, y, w, "Advanced");
        var so = Row(ui, x, y, w, "Sorting Order", labelW);
        int order = renderer.SortingOrder; int norder = ui.DragInt(idPrefix + "sort", new RectF(so.X, so.Y, 90, RowH), order, 0.2f, -100, 100);
        if (norder != order) renderer.SortingOrder = norder;
        y += RowStep;
    }

    // ================================================================ add component
    private void OpenAddComponentPopup(UiContext ui, GameObject go, RectF anchor)
    {
        string filter = ""; int scrollIdx = 0;
        ui.OpenPopupAt(ui.Id("add_comp_" + go.InstanceId), anchor.X, anchor.Bottom + 3, MathF.Max(anchor.W, 300), 340, pr =>
        {
            ui.SearchField("addcomp_search", new RectF(pr.X + 8, pr.Y + 7, pr.W - 16, 28), ref filter, "Search components…");
            var items = Catalog.Where(c => c.path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var list = new RectF(pr.X + 4, pr.Y + 40, pr.W - 8, pr.H - 44);
            float rowH = 32f; float maxScroll = MathF.Max(0, items.Count * rowH - list.H); scrollIdx = Math.Clamp(scrollIdx, 0, (int)maxScroll);
            if (pr.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0) scrollIdx = (int)Math.Clamp(scrollIdx - ui.Input.Scroll.Y * 40, 0, maxScroll);
            ui.Renderer.PushClip(list);
            float y = list.Y + 2 - scrollIdx; var t = ui.Theme;
            for (int ri = 0; ri < items.Count; ri++)
            {
                var (type, path, icon) = items[ri];
                var row = new RectF(list.X + 2, y, list.W - 8, rowH - 2);
                if (row.Bottom >= list.Y && row.Y <= list.Bottom)
                {
                    ui.RegisterRect("addcomp.row." + ri, row);
                    bool rh = row.Contains(ui.Input.Mouse) && pr.Contains(ui.Input.Mouse);
                    if (rh) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
                    ui.DrawIcon(icon, row.X + 7, row.Center.Y - 8, 16, t.Accent);
                    ui.Label(path, row.X + 31, ui.TextCenterY(row.Center.Y), row.W - 38, t.Text, 0);
                    if (rh && ui.Input.LeftPressed)
                    {
                        ui.ClosePopup();
                        var comp = go.AddComponent(type);
                        _app.State.Scene.NotifyHierarchyChanged();
                        if (comp is AnimatorComponent) RuntimeWorld.EnsurePreviewAnimators(_app.State.Scene, _app.Db);
                        _app.State.Hint($"Added {path}");
                    }
                }
                y += rowH;
            }
            if (items.Count == 0) ui.Label("No components match", list.X + 12, list.Y + 12, 0, t.TextDim, 0);
            ui.Renderer.PopClip();
        }, true, anchor.Y);
    }

    // ================================================================ material property editor (material assets only)
    private float DrawMaterialProperties(UiContext ui, float x, float y, float w, string guid, MaterialAsset mat, ShaderGraphData graph, string idPrefix, bool save = true)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; bool changed = false;
        foreach (var p in graph.Properties)
        {
            switch (p.Type)
            {
                case ShaderPropertyType.Float:
                {
                    float v = mat.GetFloat(p.Name, p.FloatDefault);
                    if (p.Name.Equals("normalStrength") || p.Name.Equals("occlusionStrength") || p.Name.Equals("emissionStrength") || p.Name == "metallic" || p.Name == "roughness")
                    {
                        ui.Label(p.DisplayName, x, y + 5, 118, t.TextDim, 0);
                        float nv = ui.Slider(idPrefix + "f_" + p.Name, new RectF(x + 120, y, w - 120, 26), "", v, 0f, p.Name == "emissionStrength" ? 20f : 1.5f, "0.00", true);
                        if (MathF.Abs(nv - v) > 0.0005f) { mat.SetFloat(p.Name, MathF.Round(nv * 1000) / 1000f); changed = true; }
                        y += 30;
                    }
                    else
                    {
                        ui.Label(p.DisplayName, x, y + 5, 118, t.TextDim, 0);
                        float nv = ui.DragFloat(idPrefix + "f_" + p.Name, new RectF(x + 120, y, MathF.Min(120, w - 120), 27), v, 0.01f, -1000f, 1000f, "0.###");
                        if (MathF.Abs(nv - v) > 1e-6f) { mat.SetFloat(p.Name, nv); changed = true; }
                        y += 32;
                    }
                    break;
                }
                case ShaderPropertyType.Color:
                {
                    var c = mat.GetColor(p.Name, p.ColorDefault); ui.Label(p.DisplayName, x, y + 5, 118, t.TextDim, 0);
                    InspectorWidgets.ColorField(ui, idPrefix + "c_" + p.Name, new RectF(x + 120, y, w - 120, 27), c, nc => { var m2 = db.LoadMaterial(new AssetRef(guid)); if (m2 == null) return; m2.SetColor(p.Name, nc); db.SaveMaterial(guid, m2); });
                    y += 32; break;
                }
                case ShaderPropertyType.Vector2:
                {
                    var v = mat.Vector2s.TryGetValue(p.Name, out var vv) ? vv : p.Vector2Default; ui.Label(p.DisplayName, x, y + 5, 118, t.TextDim, 0);
                    float nx = ui.DragFloat(idPrefix + "v2x_" + p.Name, new RectF(x + 120, y, (w - 124) / 2, 27), v.X, 0.01f); float ny = ui.DragFloat(idPrefix + "v2y_" + p.Name, new RectF(x + 124 + (w - 124) / 2, y, (w - 124) / 2, 27), v.Y, 0.01f);
                    if (MathF.Abs(nx - v.X) > 1e-6f || MathF.Abs(ny - v.Y) > 1e-6f) { mat.Vector2s[p.Name] = new Vector2(nx, ny); changed = true; } y += 32; break;
                }
                case ShaderPropertyType.Vector3:
                {
                    var v = mat.Vector3s.TryGetValue(p.Name, out var vv) ? vv : p.Vector3Default; ui.Label(p.DisplayName, x, y + 5, 118, t.TextDim, 0);
                    Vector3 nv = InspectorWidgets.AxisVec3(ui, idPrefix + "v3_" + p.Name, x + 120, y, w - 120, "", v, 0.01f, "0.###", false);
                    if (nv != v) { mat.Vector3s[p.Name] = nv; changed = true; } y += 32; break;
                }
                case ShaderPropertyType.Texture2D:
                {
                    ui.Label(p.DisplayName, x, y + 5, 118, t.TextDim, 0);
                    var tref = mat.GetTexture(p.Name);
                    InspectorWidgets.AssetField(app, ui, idPrefix + "t_" + p.Name, new RectF(x + 120, y, w - 120, 30), tref, AssetType.Texture, nr => { var m2 = db.LoadMaterial(new AssetRef(guid)); if (m2 == null) return; m2.SetTexture(p.Name, nr); db.SaveMaterial(guid, m2); }, true, "(Default)");
                    y += 36; break;
                }
            }
        }
        if (changed) db.SaveMaterial(guid, mat);
        return y;
    }

    // ================================================================ asset inspector
    private void DrawAssetInspector(UiContext ui, RectF rect, AssetInfo info)
    {
        var app = _app; var db = app.Db; var st = app.State; var t = st.Theme;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        if (_loadedAssetKey != info.Key) { _loadedAssetKey = info.Key; _scrollY = 0; }
        // ---- header
        float hdrH = 120f; var hdr = new RectF(rect.X, rect.Y, rect.W, hdrH);
        ui.Renderer.DrawRect(hdr.X, hdr.Y, hdr.W, hdr.H, t.PanelAlt); ui.Renderer.DrawRect(hdr.X, hdr.Bottom - 1, hdr.W, 1, t.Border);
        var tr = new RectF(hdr.X + 14, hdr.Y + 12, 96, 96); int thumb = app.Textures.Get(info.ThumbnailPath);
        ui.Renderer.DrawShadow(tr.X + 3, tr.Y + 4, 90, 90, 8f, 8f, 0.6f);
        ui.Renderer.DrawRect(tr.X, tr.Y, tr.W, tr.H, t.InputBg, 8f);
        if (thumb != 0) ui.Texture(thumb, tr, false, null, 8f);
        else { ui.Renderer.DrawStroke(tr.X + 0.5f, tr.Y + 0.5f, tr.W - 1, tr.H - 1, t.Border, 1f, 8f); ui.DrawIcon(InspectorWidgets.IconForType(info.Type), tr.X + 28, tr.Y + 28, 40, t.TextDim); }
        ui.Renderer.DrawStroke(tr.X + 0.5f, tr.Y + 0.5f, tr.W - 1, tr.H - 1, t.BorderStrong, 1f, 8f);
        float tx = tr.Right + 14, tw = MathF.Max(80, rect.Right - tx - 12);
        ui.Label(info.DisplayName, tx, hdr.Y + 14, tw, t.Text, t.HeaderFontSize, true);
        ui.Label(info.Type + (info.IsSubAsset ? "  ·  sub-asset" : "") + "  ·  imported artifact", tx, hdr.Y + 42, tw, t.Accent, t.SmallFontSize + 1, true);
        ui.Label(info.RelativePath + (info.IsSubAsset ? " : " + info.SubKey : ""), tx, hdr.Y + 62, tw, t.TextDim, 11.5f, false, true);
        float btx = tx; float bty = hdr.Bottom - 38;
        if (ui.Button("ai_locate", new RectF(btx, bty, 148, 28), "Locate in Project", "locate")) { app.LocateAssetInProject(st.SelectedAsset); return; }
        btx += 156;
        switch (info.Type)
        {
            case AssetType.Scene: if (ui.Button("ai_open_scene", new RectF(btx, bty, 96, 28), "Open", "scene", true)) { app.OpenScene(info.FullPath); return; } break;
            case AssetType.ShaderGraph: if (ui.Button("ai_open_graph", new RectF(btx, bty, 140, 28), "Open Graph", "shader", true)) { app.OpenAsset(new AssetRef(info.Guid)); return; } break;
            case AssetType.AnimatorController: if (ui.Button("ai_open_anim", new RectF(btx, bty, 160, 28), "Open Animator", "animator", true)) { app.OpenAsset(new AssetRef(info.Guid)); return; } break;
            case AssetType.Material:
                if (ui.Button("ai_open_mat", new RectF(btx, bty, 150, 28), "Find in Scene", "material")) { var mi = st.Scene?.AllObjects().FirstOrDefault(g => g.GetComponents<Renderer>().Any(r => r.Materials.Any(m => AssetRef.Parse(m) == st.SelectedAsset))); if (mi != null) { st.SelectSingle(mi); st.SelectedAsset = AssetRef.None; } else st.Hint("No object in the scene uses this material yet."); return; }
                break;
        }
        // ---- body
        var body = new RectF(rect.X, hdr.Bottom, rect.W, rect.H - hdrH);
        float x = body.X + 14, w = body.W - 38;
        _contentH = MathF.Max(body.H + 10, 700);
        ui.PushScroll("asset_insp", body, _contentH, ref _scrollY);
        float y = body.Y + 12 - _scrollY; float top = y;
        try
        {
            switch (info.Type)
            {
                case AssetType.Texture: y = DrawTextureAsset(ui, info, x, y, w); break;
                case AssetType.Model: y = DrawModelAsset(ui, info, x, y, w); break;
                case AssetType.Material: y = DrawMaterialAsset(ui, info, x, y, w); break;
                case AssetType.ShaderGraph: y = DrawShaderGraphAsset(ui, info, x, y, w); break;
                case AssetType.AnimatorController: y = DrawControllerAsset(ui, info, x, y, w); break;
                case AssetType.Mesh: y = DrawSubAsset(ui, info, x, y, w); break;
                case AssetType.AnimationClip: y = DrawClipAsset(ui, info, x, y, w); break;
                case AssetType.Scene: y = DrawSceneAsset(ui, info, x, y, w); break;
                default: ui.Label("No custom inspector for this asset type.", x, y, w, t.TextDim); y += 24; break;
            }
        }
        catch (Exception ex) { ui.Label("Asset inspector error: " + ex.Message, x, y, w, t.Danger, t.SmallFontSize + 1); y += 24; }
        _contentH = MathF.Max(body.H + 10, y - top + 44);
        ui.PopScroll(ref _scrollY);
    }

    private float DrawSectionLabel(UiContext ui, float x, float y, float w, string text)
    {
        var t = ui.Theme; ui.Label(text, x, y, w, t.TextDim, t.SmallFontSize, true); y += 22;
        ui.Renderer.DrawRect(x, y, w, 1, t.Border); return y + 10;
    }

    private float DrawTextureAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme; var meta = db.GetMeta(info.Guid); if (meta == null) return y;
        var s = meta.Settings as TextureImportSettings ?? new TextureImportSettings();
        var art = db.LoadTextureArtifact(info.Guid);
        bool changed = false;
        y = DrawSectionLabel(ui, x, y, w, "IMPORT SETTINGS");
        // Max Size
        ui.Label("Max Size", x, y + 5, 110, t.TextDim, 0);
        int[] sizes = { 64, 128, 256, 512, 1024, 2048, 4096, 0 }; string[] names = { "64", "128", "256", "512", "1024", "2048", "4096", "Unlimited" };
        int si = Math.Max(0, Array.IndexOf(sizes, s.MaxSize)); ui.Dropdown("tex_max", new RectF(x + 112, y, w - 112, 27), si, names, i => { s.MaxSize = sizes[Math.Clamp(i, 0, sizes.Length - 1)]; changed = true; }); y += 32;
        ui.Label("Compression", x, y + 5, 110, t.TextDim, 0);
        var compNames = new[] { "None (RGBA8)", "BC1 (DXT1, RGB)", "BC3 (DXT5, RGBA)", "BC5 (RGTC2, RG)" };
        var compVals = new[] { TextureCompression.None, TextureCompression.BC1, TextureCompression.BC3, TextureCompression.BC5 };
        ui.Dropdown("tex_comp", new RectF(x + 112, y, w - 112, 27), Math.Max(0, Array.IndexOf(compVals, s.Compression)), compNames, i => { s.Compression = compVals[Math.Clamp(i, 0, compVals.Length - 1)]; changed = true; }); y += 34;
        float half = (w - 8) / 2;
        ui.Label("Wrap", x, y + 5, 54, t.TextDim, 0); var wrapNames = Enum.GetNames<TextureWrap>(); ui.Dropdown("tex_wrap", new RectF(x + 56, y, half - 56, 27), (int)s.Wrap, wrapNames, i => { s.Wrap = (TextureWrap)i; changed = true; });
        ui.Label("Filter", x + half + 8, y + 5, 46, t.TextDim, 0); var filtNames = Enum.GetNames<TextureFilter>(); ui.Dropdown("tex_filter", new RectF(x + half + 56, y, half - 56, 27), (int)s.Filter, filtNames, i => { s.Filter = (TextureFilter)i; changed = true; }); y += 34;
        bool mip = s.GenerateMipmaps; bool nmip = ui.Checkbox("tex_mips", x, y, "Generate Mipmaps", mip); if (nmip != mip) { s.GenerateMipmaps = nmip; changed = true; }
        bool srgb = s.SRGB; bool nsrgb = ui.Checkbox("tex_srgb", x + half + 4, y, "sRGB", srgb); if (nsrgb != srgb) { s.SRGB = nsrgb; changed = true; } y += 28;
        bool flip = s.FlipY; bool nflip = ui.Checkbox("tex_flip", x, y, "Flip Y", flip); if (nflip != flip) { s.FlipY = nflip; changed = true; } y += 28;
        float an = s.AnisoLevel; float nan = ui.Slider("tex_aniso", new RectF(x, y, w, 26), "Aniso Level", an, 1f, 16f, "0"); if (MathF.Abs(nan - an) > 0.05f) { s.AnisoLevel = MathF.Round(nan); changed = true; } y += 32;
        if (changed) { meta.Settings = s; db.ApplyImportSettings(info.Guid); app.State.Hint($"Reimported texture '{info.Name}' ({s.Compression}, max {s.MaxSize})"); return y + 6; }
        // note + artifact info
        var note = new RectF(x, y, w, 46); InspectorWidgets.CardBackground(ui, note, t.AccentSoft.WithAlpha(0.35f));
        ui.Label("Thumbnail & GPU artifact follow these settings. Changing compression, resolution or filter reimports the texture immediately.", x + 10, y + 8, w - 20, t.Text, t.SmallFontSize); y += 54;
        y = DrawSectionLabel(ui, x, y, w, "IMPORTED ARTIFACT");
        if (art != null)
        {
            var m = art.Meta;
            InspectorWidgets.KeyValue(ui, x, y, w, "Format", $"{m.Format}  ·  {(m.IsCompressed ? "block compressed" : "uncompressed")}  ·  {(m.SRGB ? "sRGB" : "linear")}"); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Resolution", $"{m.Width} × {m.Height}  (source {m.SourceWidth} × {m.SourceHeight})"); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Mip Levels", $"{m.Levels.Count}  ·  {m.Levels.Count(l => l.Width > 0)}" + (m.Levels.Count > 1 ? $"  (min {m.Levels[^1].Width}×{m.Levels[^1].Height})" : "")); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Data Size", $"{m.DataSize / 1024f:F1} KB (raw RGBA: {(m.SourceWidth * m.SourceHeight * 4) / 1024f:F1} KB)"); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Mips", string.Join(", ", m.Levels.Take(8).Select(l => $"{l.Width}×{l.Height}:{l.Size}B")) + (m.Levels.Count > 8 ? " …" : "")); y += 24;
        }
        // large preview from artifact top mip
        y = DrawSectionLabel(ui, x, y, w, "IMPORTED PREVIEW (decoded from artifact)");
        try
        {
            if (art != null)
            {
                var raw = BcCodec.Decode(art.Data, art.Meta.Width, art.Meta.Height, ThumbnailGenerator.ParseCompression(art.Meta.Format));
                if (art.Meta.Format == "BC5") BcCodec.ReconstructNormalBlue(raw);
                var key = "preview:" + info.Guid + ":" + File.GetLastWriteTimeUtc(db.TextureDataPath(info.Guid)).Ticks;
                if (!_previewCache.TryGetValue(key, out int pid)) { foreach (var old in _previewCache.Where(kv => kv.Key.StartsWith("preview:" + info.Guid + ":"))) _previewOld.Add(old.Value); _previewCache[key] = LinkEngine.Rendering.GpuTexture.FromRaw(raw, false, true, TextureWrap.Clamp).Id; pid = _previewCache[key]; }
                float ps = MathF.Min(w, 240f); var pr = new RectF(x + (w - ps) * 0.5f, y, ps, ps);
                ui.Renderer.DrawRect(pr.X, pr.Y, pr.W, pr.H, Color4.FromHex("#1A2029"), 6f);
                ui.Texture(pid, pr, false, null, 6f); ui.Renderer.DrawStroke(pr.X + 0.5f, pr.Y + 0.5f, pr.W - 1, pr.H - 1, t.Border, 1f, 6f); y += ps + 12;
            }
        }
        catch { }
        return y;
    }
    private readonly Dictionary<string, int> _previewCache = new(); private readonly List<int> _previewOld = new();

    private float DrawModelAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme; var meta = db.GetMeta(info.Guid); if (meta == null) return y;
        var s = meta.Settings as ModelImportSettings ?? new ModelImportSettings(); var model = db.LoadModel(info.Guid);
        y = DrawSectionLabel(ui, x, y, w, "IMPORT SETTINGS");
        ui.Label("Scale", x, y + 5, 110, t.TextDim, 0); s.Scale = ui.DragFloat("model_scale", new RectF(x + 112, y, 120, 27), s.Scale, 0.001f, 0.0001f, 1000f, "0.####"); y += 32;
        s.GenerateNormals = ui.Checkbox("model_gn", x, y, "Recalculate Normals", s.GenerateNormals); s.GenerateTangents = ui.Checkbox("model_gt", x + (w - 8) / 2 + 4, y, "Recalculate Tangents", s.GenerateTangents); y += 28;
        s.ImportAnimations = ui.Checkbox("model_anim", x, y, "Import Animations", s.ImportAnimations); s.LoopAnimations = ui.Checkbox("model_loop", x + (w - 8) / 2 + 4, y, "Loop Clips", s.LoopAnimations, s.ImportAnimations); y += 28;
        s.ImportMaterials = ui.Checkbox("model_mats", x, y, "Import Materials", s.ImportMaterials); s.AddCollider = ui.Checkbox("model_col", x + (w - 8) / 2 + 4, y, "Add Collider Hint", s.AddCollider); y += 30;
        ui.Label("Thumbnail Yaw/Pitch", x, y + 5, 140, t.TextDim, 0); s.ThumbnailYawPitch = ui.TextInput("model_yawpitch", new RectF(x + 142, y, 100, 27), s.ThumbnailYawPitch, "35,20", true); y += 32;
        var applyR = new RectF(x, y, 190, 30);
        ui.Label("Edits apply on Apply (scale affects geometry, rig and animation).", x + 200, y + 7, w - 200, t.TextDisabled, t.SmallFontSize);
        y += 36;
        if (ui.Button("model_apply", applyR, "Apply Import Settings", "refresh", true)) { meta.Settings = s; db.ApplyImportSettings(info.Guid); app.State.Hint($"Reimported model '{info.Name}'"); return y; }
        y += 8;
        if (model != null)
        {
            y = DrawSectionLabel(ui, x, y, w, "IMPORT SUMMARY");
            InspectorWidgets.KeyValue(ui, x, y, w, "Geometry", $"{model.Meshes.Count} mesh(es) · {model.TotalVertexCount:N0} verts · {model.TotalTriangleCount:N0} tris"); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Materials", $"{model.Materials.Count}  ·  {model.Textures.Count} embedded texture(s)"); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Skeleton", model.Skeleton != null ? $"{model.Skeleton.Bones.Count} bones  ·  post scale {model.Skeleton.SkinPostScale:F1}" : "none (static mesh)"); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Animations", model.Animations.Count > 0 ? string.Join(", ", model.Animations.Select(a => $"{a.Name} ({a.Duration:F2}s)")) : "none"); y += 22;
            var clipAssets = db.MainAssets.Where(a => a.Type == AssetType.AnimationClip && a.RelativeFolder.Equals(info.RelativeFolder + "/" + info.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (clipAssets.Count > 0) { InspectorWidgets.KeyValue(ui, x, y, w, "Clip Assets", $"{clipAssets.Count} .anim asset(s) in {clipAssets[0].RelativeFolder}"); y += 22; }
            y += 4;
            y = DrawSectionLabel(ui, x, y, w, "SUB-ASSETS");
            foreach (var sub in db.GetSubAssets(info.Guid))
            {
                var r = new RectF(x, y, w, 44); bool sel = app.State.SelectedAsset == new AssetRef(sub.Guid, sub.SubKey);
                bool hover = r.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
                InspectorWidgets.CardBackground(ui, r, sel ? t.Selection : (hover ? t.Hover : t.PanelAlt));
                int stx = app.Textures.Get(sub.ThumbnailPath); var tr = new RectF(x + 6, y + 5, 34, 34);
                if (stx != 0) ui.Texture(stx, tr, false, null, 5f); else ui.DrawIcon(InspectorWidgets.IconForType(sub.Type), tr.X + 7, tr.Y + 7, 20, t.TextDim);
                ui.Label(sub.DisplayName, x + 48, y + 6, w - 130, t.Text, 0, sel);
                ui.Label(sub.Type + "  ·  " + sub.SubKey, x + 48, y + 24, w - 130, t.TextDim, 11.5f);
                if (ui.Button("sub_open_" + sub.SubKey, new RectF(r.Right - 78, y + 9, 72, 26), "Inspect", null, false, true, false, true)) { app.State.SelectedAsset = new AssetRef(sub.Guid, sub.SubKey); app.State.ClearSelection(); }
                if (hover && ui.Input.LeftPressed && !new RectF(r.Right - 80, y, 80, 44).Contains(ui.Input.Mouse)) { app.State.SelectedAsset = new AssetRef(sub.Guid, sub.SubKey); app.State.ClearSelection(); }
                y += 48;
            }
        }
        return y;
    }

    private float DrawMaterialAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme; var mat = db.LoadMaterial(new AssetRef(info.Guid)); if (mat == null) { ui.Label("Material failed to load.", x, y, w, t.Danger); return y + 24; }
        var graph = db.LoadShaderGraphByGuid(mat.ShaderGuid) ?? ShaderGraphTemplates.CreateStandardPBR("StandardPBR");
        y = DrawSectionLabel(ui, x, y, w, "SHADER GRAPH");
        ui.Label("Shader", x, y + 5, 70, t.TextDim, 0);
        InspectorWidgets.AssetField(app, ui, "mat_graph", new RectF(x + 72, y, w - 72, 30), new AssetRef(mat.ShaderGuid), AssetType.ShaderGraph, r => { if (r.IsEmpty) return; var newGraph = db.LoadShaderGraph(r); var m2 = db.LoadMaterial(new AssetRef(info.Guid)); if (m2 == null || newGraph == null) return; m2.ShaderGuid = r.Guid; m2.ApplyDefaults(newGraph); db.SaveMaterial(info.Guid, m2); }, false);
        y += 38;
        ui.Label($"Domain: {graph.SurfaceNode?.Domain}  ·  {graph.Properties.Count} properties  ·  {graph.Nodes.Count} nodes", x, y, w, t.TextDim, t.SmallFontSize + 0.5f); y += 24;
        y = DrawSectionLabel(ui, x, y, w, "MATERIAL PROPERTIES");
        y = DrawMaterialProperties(ui, x, y, w, info.Guid, mat, graph, "mat_") + 6;
        if (ui.Button("mat_open_graph", new RectF(x, y, 170, 30), "Open Shader Graph", "shader")) { app.OpenAsset(new AssetRef(mat.ShaderGuid)); }
        y += 38;
        return y;
    }

    private float DrawShaderGraphAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme; var g = db.LoadShaderGraph(new AssetRef(info.Guid)); if (g == null) return y;
        var surf = g.SurfaceNode; var c = ShaderGraphCompiler.Compile(g, ShaderPassKind.Surface);
        y = DrawSectionLabel(ui, x, y, w, "GRAPH SUMMARY");
        InspectorWidgets.KeyValue(ui, x, y, w, "Domain", surf?.Domain.ToString() ?? "missing"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Passes", surf != null ? string.Join(" · ", Enum.GetValues<ShaderPassFlags>().Where(f => f != ShaderPassFlags.None && f != ShaderPassFlags.All && surf.Passes.HasFlag(f))) : "—"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Alpha Clip", surf?.UseAlphaClip == true ? $"On (cutoff {surf.AlphaCutoff:F2})" : "Off"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Cull Mode", surf?.CullMode.ToString() ?? "Back"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Contents", $"{g.Properties.Count} properties  ·  {g.Nodes.Count} nodes  ·  {g.Links.Count} links"); y += 22;
        string compile = c.Success ? "GLSL codegen OK" : string.Join("; ", c.Errors);
        ui.Label("Compile: " + compile, x, y, w, c.Success ? t.Success : t.Danger, t.SmallFontSize + 1); y += 24;
        if (ui.Button("sg_open", new RectF(x, y, 170, 30), "Open Shader Graph", "shader", true)) app.OpenAsset(new AssetRef(info.Guid));
        y += 38;
        y = DrawSectionLabel(ui, x, y, w, "PROPERTIES");
        foreach (var p in g.Properties) { ui.Label($"{p.DisplayName}  ({p.Name})", x, y, w - 110, t.Text, t.SmallFontSize + 1); ui.Label(p.Type.ToString(), x, y, w, t.TextDim, t.SmallFontSize, false, true, 2); y += 20; }
        return y;
    }

    private float DrawControllerAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme; var c = db.LoadController(new AssetRef(info.Guid)); if (c == null) return y;
        y = DrawSectionLabel(ui, x, y, w, "CONTROLLER SUMMARY");
        InspectorWidgets.KeyValue(ui, x, y, w, "Layers", $"{c.Layers.Count}  ·  {c.Layers[0].States.Count} base-layer states"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Parameters", c.Parameters.Count > 0 ? string.Join(", ", c.Parameters.Select(p => $"{p.Name}:{p.Type}")) : "none"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Transitions", $"{c.Layers.Sum(l => l.Transitions.Count)}  (Any State included)"); y += 22;
        if (ui.Button("ctrl_open", new RectF(x, y, 150, 30), "Open Animator", "animator", true)) app.OpenAsset(new AssetRef(info.Guid));
        y += 38;
        y = DrawSectionLabel(ui, x, y, w, "STATES");
        foreach (var s in c.BaseLayer.States)
        {
            string clipName = db.LoadClip(s.Clip)?.Name ?? (s.Clip.Length > 0 ? "(missing clip)" : "(no clip)");
            ui.Label((s.Id == c.BaseLayer.DefaultStateId ? "▶ " : "   ") + s.Name, x, y, w - 120, t.Text, 0); ui.Label(clipName, x, y, w, t.TextDim, t.SmallFontSize, false, true, 2); y += 22;
        }
        return y;
    }

    private float DrawSubAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme;
        y = DrawSectionLabel(ui, x, y, w, "SUB-ASSET");
        InspectorWidgets.KeyValue(ui, x, y, w, "Parent Model", db.GetMainInfo(info.Guid)?.RelativePath ?? info.Guid); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Sub Key", info.SubKey); y += 22;
        if (ui.Button("sub_parent_locate", new RectF(x, y, 160, 30), "Locate Parent Model", "locate")) { app.LocateAssetInProject(new AssetRef(info.Guid)); return y + 38; }
        y += 38;
        var model = db.LoadModel(info.Guid);
        if (model != null && info.Type == AssetType.Mesh && info.SubKey.StartsWith("mesh:"))
        {
            int idx = int.TryParse(info.SubKey[5..], out int mi) ? mi : 0; if (idx >= 0 && idx < model.Meshes.Count) { var m = model.Meshes[idx]; InspectorWidgets.KeyValue(ui, x, y, w, "Vertices", m.VertexCount.ToString("N0")); y += 22; InspectorWidgets.KeyValue(ui, x, y, w, "Triangles", m.TriangleCount.ToString("N0")); y += 22; InspectorWidgets.KeyValue(ui, x, y, w, "Sub-meshes", string.Join(", ", m.SubMeshes.Select(s => s.Name))); y += 22; InspectorWidgets.KeyValue(ui, x, y, w, "Skinned", m.Skinned ? "yes" : "no"); y += 22; }
        }
        return y;
    }

    /// <summary>Inspector body for a standalone .anim asset (extracted from a model or hand-authored).</summary>
    private float DrawClipAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = app.State.Theme;
        var clip = db.LoadClip(new AssetRef(info.Guid));
        if (clip == null) { ui.Label("Animation clip failed to load.", x, y, w, t.Danger); return y + 24; }
        y = DrawSectionLabel(ui, x, y, w, "ANIMATION CLIP");
        InspectorWidgets.KeyValue(ui, x, y, w, "Duration", $"{clip.Duration:F3}s"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Loop", clip.Loop ? "on" : "off"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Frame Rate", $"{clip.FrameRate:F0} fps"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Tracks", $"{clip.Tracks.Count} properties  ·  {clip.Tracks.Sum(tr => tr.KeyCount)} keys"); y += 22;
        InspectorWidgets.KeyValue(ui, x, y, w, "Asset GUID", info.Guid); y += 26;
        y = DrawSectionLabel(ui, x, y, w, "PROPERTIES");
        int shown = 0;
        foreach (var tr in clip.Tracks)
        {
            if (shown >= 12) { ui.Label($"… {clip.Tracks.Count - shown} more property track(s)", x, y, w, t.TextDim, t.SmallFontSize); y += 20; break; }
            string shortPath = tr.Path.Contains('/') ? "…/" + tr.Path[(tr.Path.LastIndexOf('/') + 1)..] : tr.Path;
            ui.Label(shortPath, x, y, w - 130, t.Text, t.SmallFontSize + 1, false, true, 0);
            ui.Label($"{tr.Property}  ·  {tr.KeyCount} keys", x, y, w, t.TextDim, t.SmallFontSize, false, false, 2); y += 20; shown++;
        }
        var asset = db.LoadClipAsset(info.Guid);
        if (asset != null && !string.IsNullOrEmpty(asset.SourceGuid))
        {
            y += 4; y = DrawSectionLabel(ui, x, y, w, "EXTRACTED FROM");
            var mi = db.GetMainInfo(asset.SourceGuid);
            InspectorWidgets.KeyValue(ui, x, y, w, "Model", mi?.RelativePath ?? asset.SourceGuid); y += 22;
            InspectorWidgets.KeyValue(ui, x, y, w, "Source Clip", asset.SourceClip); y += 22;
            if (mi != null && ui.Button("clip_src_locate", new RectF(x, y, 150, 28), "Locate Model", "locate")) { app.LocateAssetInProject(new AssetRef(asset.SourceGuid)); return y + 34; }
            y += 34;
        }
        ui.Label("Reimporting the source model refreshes this clip in place (the asset GUID is kept).", x, y, w, t.TextDisabled, t.SmallFontSize);
        y += 22;
        return y;
    }

    private float DrawSceneAsset(UiContext ui, AssetInfo info, float x, float y, float w)
    {
        var db = _app.Db; var t = _app.State.Theme;
        y = DrawSectionLabel(ui, x, y, w, "SCENE");
        InspectorWidgets.KeyValue(ui, x, y, w, "File", info.RelativePath); y += 22;
        try { var sc = SceneSerializer.Load(info.FullPath); InspectorWidgets.KeyValue(ui, x, y, w, "Contents", $"{sc.AllObjects().Count()} objects  ·  {sc.RootObjects.Count} root(s)"); y += 22; } catch { }
        ui.Label("Thumbnails are generated isometrically at import time and refresh when the scene is saved.", x, y, w, t.TextDim, t.SmallFontSize); y += 24;
        return y;
    }
}
