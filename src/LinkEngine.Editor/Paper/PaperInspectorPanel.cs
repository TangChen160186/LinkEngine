using System.Numerics;
using System.Reflection;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Paper Unity-style Inspector: GameObject header (active checkbox, type icon, name, Tag, Layer), collapsible component
/// cards with a label/value field grid, an Add Component browser, material property editors and asset inspectors.
/// All controls are Paper elements with stable ids; popups (tag/layer lists, colour picker, asset picker, component
/// browser) are declarative overlays driven by panel state.
/// </summary>
public sealed class PaperInspectorPanel
{
    private readonly EditorApplication _app;
    private float _scrollY, _contentH = 1200;
    private readonly Dictionary<string, bool> _compExpanded = new();
    private string _loadedAssetKey = "";
    private RectF _rect;
    private const float RowH = 27f, RowStep = 31f;

    // overlays
    private readonly PaperColorPickerPopup _colorPicker = new();
    private RectF _colorAnchorWorld;
    private readonly PaperAssetPickerPopup _assetPicker = new();
    private GameObject _tagPopupGo, _layerPopupGo;
    private int _tagPopupFrame = -1, _layerPopupFrame = -1;
    private RectF _tagAnchor, _layerAnchor; private float _tagWidth;
    private float _layerScroll;
    private GameObject _addCompGo; private RectF _addCompAnchor; private string _addCompFilter = ""; private float _addCompScroll;
    private readonly Dictionary<string, int> _previewCache = new(); private readonly List<int> _previewOld = new();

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

    public PaperInspectorPanel(EditorApplication app) { _app = app; }

    private Vector2 LocalMouse(PaperUi ui) => new(ui.PointerPosition.X - _rect.X, ui.PointerPosition.Y - _rect.Y);
    private bool Over(Vector2 local, RectF r) => local.X >= r.X && local.X <= r.Right && local.Y >= r.Y && local.Y <= r.Bottom;
    private RectF ToWorld(RectF local) => new(_rect.X + local.X, _rect.Y + local.Y, local.W, local.H);

    public void Build(PaperUi ui)
    {
        var st = _app.State; var t = ui.Theme;
        var root = ui.Box("inspector.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W >= 1f && H >= 1f)
            {
                var assetInfo = _app.Db.GetInfo(st.SelectedAsset);
                if (st.Selection.Count == 0 && assetInfo != null) BuildAssetInspector(ui, W, H, assetInfo);
                else if (st.Selection.Count == 0) BuildNothingSelected(ui, W, H);
                else if (st.Selection.Count > 1) BuildMultiSelection(ui, W, H);
                else BuildGameObjectInspector(ui, W, H, st.SelectedObject);
            }
        }
        BuildTagLayerPopups(ui);
        BuildAddComponentPopup(ui);
        _assetPicker.Build(ui);
        _colorPicker.Build(ui, _colorAnchorWorld);
    }

    // ================================================================ nothing / multi selection
    private void BuildNothingSelected(PaperUi ui, float W, float H)
    {
        var t = ui.Theme;
        float cy = H * 0.36f;
        ui.IconAt("insp.empty.icon", "settings", W * 0.5f - 22f, cy - 22f, 44f, t.TextDisabled.WithAlpha(0.6f));
        ui.TextAt("insp.empty.title", "Nothing selected", 0f, cy + 30f, W, t.TextDim, t.HeaderFontSize, true, false, 1);
        ui.Box("insp.empty.hint").Position(24f, cy + 64f).Width(MathF.Max(20f, W - 48f)).Text("Select a GameObject in the Hierarchy or Scene, or an asset in the Project panel.")
            .FontSize(t.SmallFontSize + 1f).TextColor(t.TextDisabled).Alignment(UiTextAlignment.TopCenter).IsNotInteractable();
    }

    private void BuildMultiSelection(PaperUi ui, float W, float H)
    {
        var st = _app.State; var t = ui.Theme; var objs = st.Selection;
        float x = 12f, w = W - 24f, y = 12f;
        ui.TextAt("multi.title", $"{objs.Count} GameObjects selected", x, y, w, t.Text, t.HeaderFontSize, true); y += 30f;
        bool activeAll = objs.All(g => g.ActiveSelf);
        ui.Checkbox("multi_active", () => activeAll, v => { foreach (var g in objs) g.ActiveSelf = v; st.Scene.NotifyHierarchyChanged(); }, "Active", true).Position(x, y).Height(24f);
        y += 30f;
        float boxH = MathF.Min(150f, objs.Count * 24f + 12f);
        PaperInspectorWidgets.CardBox(ui, "multi.card", x, y, w, boxH);
        float ly = y + 7f;
        for (int i = 0; i < objs.Count && i < 6; i++)
        {
            using (ui.PushId(i))
            {
                ui.IconAt("multi.icon", "component", x + 8f, ly, 14f, t.TextDim);
                ui.TextAt("multi.name", objs[i].Name, x + 28f, ly - 2f, MathF.Max(10f, w - 36f), t.Text, t.SmallFontSize + 1);
            }
            ly += 23f;
        }
        if (objs.Count > 6) ui.TextAt("multi.more", $"… and {objs.Count - 6} more", x + 28f, ly - 2f, MathF.Max(10f, w - 36f), t.TextDim, t.SmallFontSize + 1);
        y += boxH + 10f;
        float bw = (w - 6f) / 2f;
        Eui.ButtonAt(ui, "multi_dup", new RectF(x, y, bw, 30f), "Duplicate", () => _app.DuplicateSelection(), ButtonVariant.Default, "duplicate");
        Eui.ButtonAt(ui, "multi_del", new RectF(x + bw + 6f, y, bw, 30f), "Delete", () => _app.DeleteSelection(), ButtonVariant.Default, "trash");
        y += 44f;
        ui.TextAt("multi.shared", "Shared components (edit the primary selection in single-select mode)", x, y, w, t.TextDim, t.SmallFontSize + 1); y += 24f;
        foreach (var c in objs[0].Components)
        {
            bool shared = objs.All(g => g.Components.Any(o => o.GetType() == c.GetType()));
            if (!shared) continue;
            using (ui.PushId(c.GetType().Name))
            {
                PaperInspectorWidgets.CardBox(ui, "multi.comp.card", x, y, w, 28f, t.PanelAlt);
                ui.IconAt("multi.comp.icon", ComponentIcon(c), x + 8f, y + 6f, 16f, t.Accent);
                ui.TextAt("multi.comp.name", ComponentTitle(c), x + 32f, y + 4f, MathF.Max(10f, w - 42f), t.Text, t.SmallFontSize + 1);
            }
            y += 32f;
        }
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
    private void BuildGameObjectInspector(PaperUi ui, float W, float H, GameObject go)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        if (go == null) return;
        float x = 10f, w = W - 28f;
        float labelW = LabelColumn(w);
        var localMouse = LocalMouse(ui);

        var sc = ui.Column("insp_scroll").Name("inspector").Position(0, 0).Size(W, H).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
        float finalY = 8f;
        using (sc.Enter())
        {
            // ---------------- header: active checkbox + type icon + name (icon only)
            float y = 8f;
            var iconRect = new RectF(x, y + 1f, 30f, 30f);
            ui.Box("insp_icon").Name("insp_icon").Position(iconRect.X, iconRect.Y).Size(30f, 30f).BackgroundColor(t.InputBg).Border(t.Border, 1f).Rounded(6f)
                .Icon(ObjectIcon(go), 18f, t.Accent).IsNotInteractable();
            ui.Checkbox("insp_active", () => go.ActiveSelf, v => { go.ActiveSelf = v; st.Scene.NotifyHierarchyChanged(); }, null, true).Position(x + 38f, y + 7f).Height(24f);
            ui.TextField("insp_name", () => go.Name, v => { go.Name = v; st.Scene.NotifyHierarchyChanged(); }, "GameObject name").Position(x + 64f, y + 2f).Size(MathF.Max(60f, w - 64f), 28f);
            y += 40f;

            // ---------------- Tag / Layer rows
            TagField(ui, "insp_tag", Row(ui, "insp_tag_row", x, y, w, "Tag", labelW), go, localMouse); y += RowStep;
            LayerField(ui, "insp_layer", Row(ui, "insp_layer_row", x, y, w, "Layer", labelW), go, localMouse); y += RowStep + 4f;

            // ---------------- components
            var comps = go.Components.ToList();
            foreach (var comp in comps)
            {
                if (comp == null) continue;
                string cid = $"{go.InstanceId}:{go.Components.ToList().IndexOf(comp)}:{comp.GetType().Name}";
                if (!_compExpanded.TryGetValue(cid, out bool open)) { open = true; _compExpanded[cid] = true; }
                var bar = new RectF(x, y, w, 30f);
                bool hoverBar = !ui.HasBackdrop && Over(localMouse, bar);
                string title = ComponentTitle(comp);
                float titleW = ui.TextWidth(title, t.BaseFontSize, true);
                float cbW = 24f;
                var checkRect = new RectF(MathF.Min(bar.X + 47f + titleW + 9f, bar.Right - 58f), bar.Center.Y - 12f, cbW, cbW);
                var delRect = new RectF(bar.Right - 28f, bar.Center.Y - 11f, 22f, 22f);
                bool onCheck = Over(localMouse, checkRect);
                bool delHover = hoverBar && Over(localMouse, delRect);
                var capturedComp = comp;
                var barEl = ui.Box("comp_bar", cid.GetHashCode()).Name("comp.bar." + cid).Position(bar.X, bar.Y).Size(bar.W, bar.H)
                    .Rounded(t.CornerRadius).BackgroundColor(t.PanelAlt).Border(t.BorderSoft, 1f).Clip();
                barEl.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    ui.DrawIcon(open ? "chevron-down" : "chevron-right", r.X + 8f, r.Center.Y - 6f, 12f, t.TextDim);
                    ui.DrawIcon(ComponentIcon(capturedComp), r.X + 24f, r.Center.Y - 8f, 16f, t.Accent);
                    Canvas.Label(ui, title, r.X + 47f, Canvas.CenterY(ui, r.Center.Y), r.W - 100f, t.Text, t.BaseFontSize, true);
                    if (delHover) Canvas.Rect(dl, delRect.X, delRect.Y, delRect.W, delRect.H, t.Danger.WithAlpha(0.25f), 4f);
                    dl.PopClip();
                });
                if (comp is not Transform)
                {
                    ui.Checkbox("en_" + cid, () => capturedComp.Enabled, v => { capturedComp.Enabled = v; st.Scene.NotifyHierarchyChanged(); }, null, true)
                        .Position(checkRect.X, checkRect.Y).Size(cbW, cbW);
                    Eui.IconButtonAt(ui, "del_" + cid, delRect, "close", () =>
                    {
                        go.RemoveComponent(capturedComp); st.Scene.NotifyHierarchyChanged();
                        if (capturedComp is AnimatorComponent) RuntimeWorld.EnsurePreviewAnimators(st.Scene, app.Db);
                    }, false, true, delHover ? t.Danger : t.TextDim, 12f, "Remove component");
                }
                if (hoverBar && ui.LeftPressed && !onCheck && !Over(localMouse, delRect)) { open = !open; _compExpanded[cid] = open; }
                // if the component was removed during this frame's interaction it is no longer in go.Components; bail out
                if (!go.Components.Contains(comp)) break;
                y += 34f;
                if (open)
                {
                    using (ui.PushId(cid))
                    {
                        float bodyStart = y;
                        DrawComponentBody(ui, go, comp, x + 10f, ref y, w - 20f, cid, labelW - 10f, localMouse);
                        if (y > bodyStart) y += 2f;
                    }
                }
                y += 8f;
            }

            // ---------------- add component
            var addRect = new RectF(x, y, w, 32f);
            Eui.ButtonAt(ui, "add_component", addRect, "Add Component", () =>
            {
                _addCompGo = go; _addCompAnchor = ToWorld(addRect); _addCompFilter = ""; _addCompScroll = 0f;
            }, ButtonVariant.Default, "plus");
            y += 44f;
            finalY = y;
            _contentH = MathF.Max(H + 10f, y - 8f + 30f);
            ui.Box("insp.extent").Position(0, 0).Size(1f, _contentH).IsNotInteractable();
        }
        _ = finalY;
    }

    private static float LabelColumn(float w) => Math.Clamp(w * 0.40f, 92f, 132f);

    /// <summary>Draws the label column of a field row and returns the local value rect.</summary>
    private static RectF Row(PaperUi ui, string id, float x, float y, float w, string label, float labelW, float rowH = RowH)
    {
        ui.TextAt(id + "_lbl", label, x, ui.CenterY(y + rowH * 0.5f), MathF.Max(10f, labelW - 6f), ui.Theme.TextDim);
        return new RectF(x + labelW, y, MathF.Max(20f, w - labelW), rowH);
    }

    // ================================================================ tag / layer fields + popups
    private void TagField(PaperUi ui, string id, RectF rect, GameObject go, Vector2 localMouse)
    {
        var st = _app.State; var t = ui.Theme; var tags = st.Tags;
        bool hover = !ui.HasBackdrop && Over(localMouse, rect);
        string current = string.IsNullOrEmpty(go.Tag) ? TagManager.Untagged : go.Tag;
        bool pressed = hover && ui.LeftPressed;
        var b = ui.Box(id).Name(id).Position(rect.X, rect.Y).Size(rect.W, rect.H).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(t.InputBg).BorderColor(hover ? t.BorderStrong : t.InputBorder).BorderWidth(1f).Clip()
            .Draw((dl, r) =>
            {
                dl.PushClip(r);
                ui.DrawIcon("tag", r.X + 6f, r.Center.Y - 7f, 14f, t.TextDim);
                Canvas.Label(ui, current, r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 48f, t.Text, t.BaseFontSize);
                ui.DrawIcon("chevron-down", r.Right - 20f, r.Center.Y - 6f, 12f, t.TextDim);
                dl.PopClip();
            });
        if (hover) b.Tooltip("Tag — click to choose, add or remove tags");
        if (pressed) { _tagPopupGo = go; _tagAnchor = ToWorld(rect); _tagWidth = rect.W; _tagPopupFrame = ui.FrameIndex; _layerPopupGo = null; }
    }

    private void LayerField(PaperUi ui, string id, RectF rect, GameObject go, Vector2 localMouse)
    {
        var st = _app.State; var t = ui.Theme; var tags = st.Tags;
        bool hover = !ui.HasBackdrop && Over(localMouse, rect);
        string current = tags.LayerName(go.Layer);
        if (string.IsNullOrEmpty(current)) current = "Layer " + go.Layer + " (unnamed)";
        bool pressed = hover && ui.LeftPressed;
        var b = ui.Box(id).Name(id).Position(rect.X, rect.Y).Size(rect.W, rect.H).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(t.InputBg).BorderColor(hover ? t.BorderStrong : t.InputBorder).BorderWidth(1f).Clip()
            .Draw((dl, r) =>
            {
                dl.PushClip(r);
                ui.DrawIcon("layers", r.X + 6f, r.Center.Y - 7f, 14f, t.TextDim);
                Canvas.Label(ui, current, r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 48f, t.Text, t.BaseFontSize);
                ui.DrawIcon("chevron-down", r.Right - 20f, r.Center.Y - 6f, 12f, t.TextDim);
                dl.PopClip();
            });
        if (hover) b.Tooltip("Layer — click to choose, add or remove layers");
        if (pressed) { _layerPopupGo = go; _layerAnchor = ToWorld(rect); _layerScroll = 0f; _layerPopupFrame = ui.FrameIndex; _tagPopupGo = null; }
    }

    private void CloseTagPopup() { _tagPopupGo = null; }
    private void CloseLayerPopup() { _layerPopupGo = null; }

    private void BuildTagLayerPopups(PaperUi ui)
    {
        var t = ui.Theme;
        // defer by one frame: the press that opened the popup must not dismiss its own backdrop
        if (_tagPopupGo != null && ui.FrameIndex > _tagPopupFrame)
        {
            var go = _tagPopupGo; var st = _app.State; var tags = st.Tags;
            const float rowH = 26f;
            float h = tags.Tags.Count * rowH + 12f + rowH + 10f;
            float w = MathF.Max(_tagWidth, 220f);
            float px = Math.Clamp(_tagAnchor.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
            float py = _tagAnchor.Bottom + 3f; if (py + h > ui.Height - 4f) py = MathF.Max(4f, _tagAnchor.Y - 3f - h);
            string current = string.IsNullOrEmpty(go.Tag) ? TagManager.Untagged : go.Tag;
            ui.Backdrop("insp.tag.backdrop", CloseTagPopup);
            using (ui.PopupPanel("insp.tag.popup", px, py, w).Name("popup.root").Height(h).Enter())
            {
                for (int i = 0; i < tags.Tags.Count; i++)
                {
                    string tag = tags.Tags[i]; bool sel = string.Equals(tag, current, StringComparison.OrdinalIgnoreCase);
                    var row = ui.Box("tag.row", i).Position(4f, 5f + i * rowH).Size(w - 8f, rowH - 2f).Rounded(4f)
                        .BackgroundColor(sel ? t.SelectionSoft : UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                    var capturedTag = tag;
                    row.OnClick(() => { CloseTagPopup(); go.Tag = capturedTag; st.Scene.NotifyHierarchyChanged(); });
                    row.Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        if (sel) ui.DrawIcon("check", r.X + 6f, r.Center.Y - 7f, 14f, t.Accent);
                        Canvas.Label(ui, capturedTag, r.X + 28f, Canvas.CenterY(ui, r.Center.Y), r.W - 36f, t.Text, t.BaseFontSize);
                        dl.PopClip();
                    });
                }
                float cy = 5f + tags.Tags.Count * rowH;
                ui.Box("insp.tag.sep").Position(8f, cy + 3f).Size(MathF.Max(4f, w - 16f), 1f).BackgroundColor(t.Border).IsNotInteractable();
                var manage = ui.Box("insp.tag.manage").Position(4f, cy + 8f).Size(w - 8f, rowH - 2f).Rounded(4f).BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End()
                    .OnClick(() => { CloseTagPopup(); _app.OpenFloatingPanel("tags"); });
                manage.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    ui.DrawIcon("plus", r.X + 6f, r.Center.Y - 7f, 14f, t.Accent);
                    Canvas.Label(ui, "Add / Remove Tags…", r.X + 28f, Canvas.CenterY(ui, r.Center.Y), r.W - 36f, t.Text, t.BaseFontSize);
                    dl.PopClip();
                });
            }
        }
        if (_layerPopupGo != null && ui.FrameIndex > _layerPopupFrame)
        {
            var go = _layerPopupGo; var st = _app.State; var tags = st.Tags;
            var named = tags.NamedLayers().ToList();
            const float rowH = 26f, footerH = 32f;
            float h = MathF.Min(named.Count * rowH + 12f + rowH + 10f, 420f);
            float w = MathF.Max(_layerAnchor.W, 220f);
            float px = Math.Clamp(_layerAnchor.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
            float py = _layerAnchor.Bottom + 3f; if (py + h > ui.Height - 4f) py = MathF.Max(4f, _layerAnchor.Y - 3f - h);
            ui.Backdrop("insp.layer.backdrop", CloseLayerPopup);
            using (ui.PopupPanel("insp.layer.popup", px, py, w).Name("popup.root").Height(h).Enter())
            {
                float listH = MathF.Max(10f, h - footerH - 8f);
                var list = ui.Column("insp.layer.list").Position(0f, 4f).Size(w, listH).Clip().Scrollable(() => _layerScroll, v => _layerScroll = v, rowH);
                using (list.Enter())
                {
                    float contentH = named.Count * rowH + 8f;
                    ui.Box("insp.layer.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                    for (int i = 0; i < named.Count; i++)
                    {
                        var (index, name) = named[i]; bool sel = index == go.Layer;
                        var row = ui.Box("layer.row", i).Position(4f, 2f + i * rowH).Size(w - 8f, rowH - 2f).Rounded(4f)
                            .BackgroundColor(sel ? t.SelectionSoft : UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                        int capturedIdx = index; string capturedName = name;
                        row.OnClick(() => { CloseLayerPopup(); go.Layer = capturedIdx; st.Scene.NotifyHierarchyChanged(); });
                        row.Draw((dl, r) =>
                        {
                            dl.PushClip(r);
                            if (sel) ui.DrawIcon("check", r.X + 6f, r.Center.Y - 7f, 14f, t.Accent);
                            Canvas.Label(ui, capturedName, r.X + 28f, Canvas.CenterY(ui, r.Center.Y), r.W - 70f, t.Text, t.BaseFontSize);
                            Canvas.Label(ui, capturedIdx.ToString(), r.Right - 40f, Canvas.CenterY(ui, r.Center.Y), 32f, t.TextDisabled, t.SmallFontSize, false, true, 2);
                            dl.PopClip();
                        });
                    }
                }
                float fy = h - rowH - 6f;
                ui.Box("insp.layer.sep").Position(8f, fy - 4f).Size(MathF.Max(4f, w - 16f), 1f).BackgroundColor(t.Border).IsNotInteractable();
                var manage = ui.Box("insp.layer.manage").Position(4f, fy).Size(w - 8f, rowH - 2f).Rounded(4f).BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End()
                    .OnClick(() => { CloseLayerPopup(); _app.OpenFloatingPanel("tags"); });
                manage.Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    ui.DrawIcon("plus", r.X + 6f, r.Center.Y - 7f, 14f, t.Accent);
                    Canvas.Label(ui, "Add / Remove Layers…", r.X + 28f, Canvas.CenterY(ui, r.Center.Y), r.W - 36f, t.Text, t.BaseFontSize);
                    dl.PopClip();
                });
            }
        }
    }

    // ================================================================ small widget helpers
    private static void SliderAt(PaperUi ui, string id, RectF r, string label, float value, float min, float max, string format, Action<float> set)
        => ui.Slider(id, () => value, set, min, max, format, string.IsNullOrEmpty(label) ? null : label, true, label == "" ? 0f : 88f).Position(r.X, r.Y).Size(r.W, 26f);

    private static void NumAt(PaperUi ui, string id, RectF r, float value, float speed, float min, float max, string format, Action<float> set)
        => ui.NumericField(id, () => value, set, speed, min, max, format).Position(r.X, r.Y).Size(r.W, r.H);

    private static void CheckAt(PaperUi ui, string id, float x, float y, string label, bool value, Action<bool> set, bool enabled = true)
        => ui.Checkbox(id, () => value, set, string.IsNullOrEmpty(label) ? null : label, enabled).Position(x, y).Height(24f);

    private void ColorFieldAt(PaperUi ui, string id, RectF rect, UiColor color, Action<UiColor> onChange, Vector2 localMouse)
    {
        bool hover = !ui.HasBackdrop && Over(localMouse, rect);
        bool pressed = PaperColorField.Build(ui, id, rect, color, hover);
        if (!pressed) return;
        if (_colorPicker.IsOpen && _colorPicker.FieldId == id) _colorPicker.Close();
        else { _colorAnchorWorld = ToWorld(rect); _colorPicker.Open(id, color, onChange, ui.FrameIndex); }
    }

    private void AssetFieldAt(PaperUi ui, string id, RectF rect, AssetRef current, AssetType acceptType, Action<AssetRef> onPick,
        bool allowNone = true, string noneLabel = "None", string labelOverride = null, string iconOverride = null, IReadOnlyList<AssetPickerEntry> extraEntries = null, Vector2? mouse = null)
    {
        var app = _app; var lm = mouse ?? LocalMouse(ui);
        bool rawOver = Over(lm, rect);
        bool hover = rawOver && !ui.HasBackdrop;
        PaperAssetField.Build(ui, app, id, rect, current, acceptType, labelOverride, iconOverride, hover);
        if (!(rawOver && ui.LeftPressed)) return;
        var info = app.Db.GetInfo(current);
        if (ui.DoubleClick && info != null)
        {
            _assetPicker.Close();
            app.LocateAssetInProject(current);
            return;
        }
        if (_assetPicker.IsOpenFor(id)) { _assetPicker.Close(); return; }
        _assetPicker.Open(app, id, ToWorld(rect), current, acceptType, onPick, allowNone, noneLabel, extraEntries, ui.FrameIndex);
    }

    // ================================================================ component bodies
    private void DrawComponentBody(PaperUi ui, GameObject go, Component comp, float x, ref float y, float w, string cid, float labelW, Vector2 localMouse)
    {
        var app = _app; var st = app.State; var db = app.Db; var t = ui.Theme;
        switch (comp)
        {
            case Transform tr:
            {
                int n = st.Selection.Count;
                var lpos = tr.LocalPosition;
                PaperInspectorWidgets.AxisVec3(ui, "pos", x, y, w, "Position", lpos, 0.02f, np => { foreach (var g in st.Selection) if (g != null) g.Transform.LocalPosition = np; st.Scene.NotifyHierarchyChanged(); }, "0.###", true, labelW);
                y += RowStep;
                var leul = tr.LocalEulerAngles;
                PaperInspectorWidgets.AxisVec3(ui, "rot", x, y, w, "Rotation", leul, 0.25f, ne => { foreach (var g in st.Selection) if (g != null) g.Transform.LocalEulerAngles = ne; st.Scene.NotifyHierarchyChanged(); }, "0.##", true, labelW);
                y += RowStep;
                var lsc = tr.LocalScale;
                PaperInspectorWidgets.AxisVec3(ui, "scale", x, y, w, "Scale", lsc, 0.01f, ns => { foreach (var g in st.Selection) if (g != null) g.Transform.LocalScale = ns; st.Scene.NotifyHierarchyChanged(); }, "0.###", true, labelW);
                y += RowStep;
                if (n > 1) { ui.TextAt("tr_multi_note", $"Editing {n} selected objects (absolute local values applied to all).", x, y, w, t.TextDim, t.SmallFontSize); y += 20f; }
                break;
            }
            case MeshFilter mf:
            {
                MeshField(ui, "mf_mesh", Row(ui, "mf_mesh_row", x, y, w, "Mesh", labelW), mf.IsBuiltin ? AssetRef.None : new AssetRef(mf.ModelGuid, mf.MeshSubKey),
                    mf.IsBuiltin ? PrimitiveMeshFactory.DisplayName(mf.BuiltinMesh) + "  ·  built-in" : null,
                    mf.IsBuiltin ? PrimitiveIcon(mf.BuiltinMesh) : null,
                    includeBuiltins: true, mf.IsBuiltin ? mf.BuiltinMesh : null,
                    r => { if (r.IsEmpty) mf.SetBuiltin(BuiltinMesh.Cube); else mf.SetModel(r, r); RuntimeWorld.EnsurePreviewAnimators(st.Scene, db); st.Scene.NotifyHierarchyChanged(); },
                    b => { mf.SetBuiltin(b); st.Scene.NotifyHierarchyChanged(); }, localMouse);
                y += RowStep + 2f;
                break;
            }
            case MeshRenderer mr:
            {
                int slots = go.GetComponent<MeshFilter>()?.LoadMesh(db)?.SubMeshes.Count ?? 0;
                DrawRendererBody(ui, mr, "mr_", x, ref y, w, labelW, slots, localMouse);
                break;
            }
            case SkinnedMeshRenderer smr:
            {
                MeshField(ui, "smr_mesh", Row(ui, "smr_mesh_row", x, y, w, "Mesh", labelW), smr.MeshRef, null, null,
                    includeBuiltins: false, null,
                    r => { smr.SetMesh(r); st.Scene.NotifyHierarchyChanged(); },
                    null, localMouse, allowNone: true);
                y += RowStep;
                var boneList = smr.Bones ?? new List<string>();
                var names = new List<string> { "(None)" }; names.AddRange(boneList);
                int cur = string.IsNullOrEmpty(smr.RootBone) ? 0 : Math.Max(0, names.IndexOf(smr.RootBone));
                var rootRow = Row(ui, "smr_root_row", x, y, w, "Root Bone", labelW);
                ui.Dropdown("smr_root", () => cur, i => { smr.RootBone = i <= 0 ? "" : names[i]; st.Scene.NotifyHierarchyChanged(); }, names).Position(rootRow.X, rootRow.Y).Size(rootRow.W, rootRow.H);
                y += RowStep;
                int bound = 0; for (int i = 0; i < boneList.Count; i++) if (smr.ResolveBone(i) != null) bound++;
                PaperInspectorWidgets.KeyValue(ui, "smr_bones_kv", x, y, w, "Bones", boneList.Count == 0 ? "none (bind pose)" : $"{bound}/{boneList.Count} transform(s) bound");
                y += 22f;
                int slots = smr.LoadMesh(db)?.SubMeshes.Count ?? 0;
                DrawRendererBody(ui, smr, "smr_", x, ref y, w, labelW, slots, localMouse);
                break;
            }
            case Camera cam:
            {
                float fov = cam.FieldOfView; var r0 = Row(ui, "cam_fov_row", x, y, w, "Field of View", labelW, 26f);
                SliderAt(ui, "cam_fov", r0, "", fov, 15f, 120f, "0.0", v => { float nf = MathF.Round(v * 10f) / 10f; if (MathF.Abs(nf - cam.FieldOfView) > 0.01f) { cam.FieldOfView = nf; st.Scene.NotifyHierarchyChanged(); } });
                y += 30f;
                var clip = Row(ui, "cam_clip_row", x, y, w, "Clipping Planes", labelW);
                float near = cam.NearClip; float far = cam.FarClip;
                NumAt(ui, "cam_near", new RectF(clip.X, clip.Y, (clip.W - 6f) / 2f, RowH), near, 0.005f, 0.001f, 100f, "0.###", v => { cam.NearClip = MathF.Max(0.001f, v); cam.FarClip = MathF.Max(cam.FarClip, cam.NearClip + 1f); });
                NumAt(ui, "cam_far", new RectF(clip.X + (clip.W - 6f) / 2f + 6f, clip.Y, (clip.W - 6f) / 2f, RowH), far, 0.5f, 1f, 20000f, "0.#", v => { cam.FarClip = MathF.Max(cam.NearClip + 0.1f, v); });
                y += RowStep;
                ColorFieldAt(ui, "cam_bg", Row(ui, "cam_bg_row", x, y, w, "Background", labelW), cam.BackgroundColor.ToUi(), c => cam.BackgroundColor = c.ToEngine(), localMouse);
                y += RowStep;
                var depth = Row(ui, "cam_depth_row", x, y, w, "Depth", labelW);
                NumAt(ui, "cam_depth", new RectF(depth.X, depth.Y, 90f, RowH), cam.Depth, 0.01f, -100f, 100f, "0.##", v => cam.Depth = v);
                y += RowStep;
                CheckAt(ui, "cam_main", x, y + 4f, "Main Camera", cam.IsMainCamera, v => { cam.IsMainCamera = v; st.Scene.NotifyHierarchyChanged(); });
                CheckAt(ui, "cam_hdr", x + 150f, y + 4f, "HDR", cam.HDR, v => cam.HDR = v);
                y += 30f;
                Eui.ButtonAt(ui, "cam_align", new RectF(x, y, 170f, 26f), "Align to Scene View", () =>
                {
                    cam.Transform.Position = st.SceneCamera.Position; cam.Transform.Rotation = st.SceneCamera.GetRotation(); st.Scene.NotifyHierarchyChanged();
                }, ButtonVariant.Default, "camera");
                y += 32f;
                break;
            }
            case Light light:
            {
                var names = Enum.GetNames<LightType>();
                var r0 = Row(ui, "light_type_row", x, y, w, "Type", labelW);
                ui.Dropdown("light_type", () => (int)light.Type, i => { light.Type = (LightType)Math.Clamp(i, 0, 2); st.Scene.NotifyHierarchyChanged(); }, names).Position(r0.X, r0.Y).Size(r0.W, r0.H);
                y += RowStep;
                ColorFieldAt(ui, "light_color", Row(ui, "light_color_row", x, y, w, "Color", labelW), light.Color.ToUi(), c => { light.Color = c.ToEngine(); st.Scene.NotifyHierarchyChanged(); }, localMouse);
                y += RowStep;
                float inten = light.Intensity; var ri = Row(ui, "light_int_row", x, y, w, "Intensity", labelW, 26f);
                SliderAt(ui, "light_int", ri, "", inten, 0f, 12f, "0.00", v => { if (MathF.Abs(v - light.Intensity) > 0.001f) { light.Intensity = MathF.Round(v * 100f) / 100f; st.Scene.NotifyHierarchyChanged(); } });
                y += 30f;
                if (light.Type != LightType.Directional)
                {
                    float range = light.Range; var rr = Row(ui, "light_range_row", x, y, w, "Range", labelW, 26f);
                    SliderAt(ui, "light_range", rr, "", range, 0.5f, 60f, "0.0", v => { if (MathF.Abs(v - light.Range) > 0.005f) { light.Range = MathF.Round(v * 10f) / 10f; st.Scene.NotifyHierarchyChanged(); } });
                    y += 30f;
                }
                if (light.Type == LightType.Spot)
                {
                    float sa = light.SpotAngle; var rsa = Row(ui, "light_spot_row", x, y, w, "Spot Angle", labelW, 26f);
                    SliderAt(ui, "light_spot", rsa, "", sa, 2f, 170f, "0", v => { if (MathF.Abs(v - light.SpotAngle) > 0.05f) { light.SpotAngle = MathF.Round(v); light.InnerSpotAngle = MathF.Min(light.InnerSpotAngle, light.SpotAngle - 1f); st.Scene.NotifyHierarchyChanged(); } });
                    y += 30f;
                    float ia = light.InnerSpotAngle; var ria = Row(ui, "light_inner_row", x, y, w, "Inner Angle", labelW, 26f);
                    SliderAt(ui, "light_inner", ria, "", ia, 1f, MathF.Max(2f, light.SpotAngle - 1f), "0", v => { if (MathF.Abs(v - light.InnerSpotAngle) > 0.05f) { light.InnerSpotAngle = MathF.Round(v); st.Scene.NotifyHierarchyChanged(); } });
                    y += 30f;
                }
                CheckAt(ui, "light_shadows", x, y + 4f, "Cast Shadows", light.CastShadows, v => { light.CastShadows = v; st.Scene.NotifyHierarchyChanged(); }, light.Type == LightType.Directional);
                y += 30f;
                if (light.Type == LightType.Directional)
                {
                    float ss = light.ShadowStrength; var rss = Row(ui, "light_shadowstr_row", x, y, w, "Shadow Strength", labelW, 26f);
                    SliderAt(ui, "light_shadowstr", rss, "", ss, 0f, 1f, "0.00", v => { if (MathF.Abs(v - light.ShadowStrength) > 0.002f) light.ShadowStrength = v; });
                    y += 30f;
                }
                break;
            }
            case AnimatorComponent ac:
            {
                AssetFieldAt(ui, "anim_ctrl", Row(ui, "anim_ctrl_row", x, y, w, "Controller", labelW), ac.ControllerRef, AssetType.AnimatorController, r =>
                { ac.ControllerGuid = r.Guid; ac.PreviewRuntime = null; ac.Runtime = null; RuntimeWorld.EnsurePreviewAnimators(st.Scene, db); st.Scene.NotifyHierarchyChanged(); }, true, "None", null, null, null, localMouse);
                y += RowStep + 2f;
                float sp = ac.Speed; var rsp = Row(ui, "anim_speed_row", x, y, w, "Speed", labelW, 26f);
                SliderAt(ui, "anim_speed", rsp, "", sp, 0f, 3f, "0.00", v => { if (MathF.Abs(v - ac.Speed) > 0.002f) ac.Speed = MathF.Round(v * 100f) / 100f; });
                y += 30f;
                CheckAt(ui, "anim_root", x, y + 4f, "Apply Root Motion", ac.ApplyRootMotion, v => ac.ApplyRootMotion = v);
                y += 30f;
                var rt = ac.ActiveRuntime;
                if (rt != null)
                {
                    var d = rt.GetBaseLayerDebug();
                    PaperInspectorWidgets.CardBox(ui, "anim_dbg_card", x, y, w, 76f, t.InputBg.WithAlpha(0.6f));
                    ui.TextAt("anim_dbg_ctrl", rt.ControllerName + "  ·  Base Layer", x + 10f, y + 6f, MathF.Max(10f, w - 20f), t.TextDim, t.SmallFontSize);
                    ui.TextAt("anim_dbg_state", $"State: {d.CurrentStateName}", x + 10f, y + 24f, MathF.Max(10f, w - 20f), t.Text, 0f, true);
                    if (d.InTransition)
                    {
                        ui.TextAt("anim_dbg_trans", $"→ {d.ToStateName}  ({d.TransitionAlpha * 100f:F0}%)", x + 10f, y + 46f, 160f, t.Warning, t.SmallFontSize + 1f, true);
                        ui.ProgressBar("anim_dbg_prog", d.TransitionAlpha, t.Warning, 6f).Position(x + 160f, y + 52f).Width(MathF.Max(20f, w - 172f));
                    }
                    else
                    {
                        ui.TextAt("anim_dbg_norm", $"normalized time {d.NormalizedTime:F2}", x + 10f, y + 48f, MathF.Max(10f, w - 20f), t.TextDim, t.SmallFontSize, false, true);
                        ui.ProgressBar("anim_dbg_prog", d.NormalizedTime, t.Accent, 4f).Position(x + 10f, y + 64f).Width(MathF.Max(20f, w - 20f));
                    }
                    y += 82f;
                    if (rt.ParameterCount > 0)
                    {
                        ui.TextAt("anim_dbg_params_title", "Parameters", x, y, w, t.TextDim, t.SmallFontSize, true); y += 20f;
                        foreach (var p in rt.Controller.Parameters.Take(6))
                        {
                            string val = p.Type switch { AnimatorParameterType.Float => rt.GetFloat(p.Name).ToString("F2"), AnimatorParameterType.Int => rt.GetInt(p.Name).ToString(), _ => rt.GetBool(p.Name).ToString() };
                            using (ui.PushId(p.Name))
                            {
                                ui.TextAt("anim_dbg_pn", p.Name, x, y, w * 0.5f, t.Text, t.SmallFontSize + 1f, false, true);
                                ui.TextAt("anim_dbg_pv", val, x + w * 0.5f, y, w * 0.5f, t.Accent, t.SmallFontSize + 1f, true, true, 2);
                            }
                            y += 19f;
                        }
                    }
                }
                else ui.TextAt("anim_dbg_none", "No controller assigned.", x, y, w, t.TextDisabled, t.SmallFontSize + 1f);
                break;
            }
            case RigidbodyComponent rb:
            {
                var mass = Row(ui, "rb_mass_row", x, y, w, "Mass", labelW);
                NumAt(ui, "rb_mass", new RectF(mass.X, mass.Y, 110f, RowH), rb.Mass, 0.05f, 0.01f, 10000f, "0.###", v => rb.Mass = v);
                y += RowStep;
                CheckAt(ui, "rb_grav", x, y + 4f, "Use Gravity", rb.UseGravity, v => rb.UseGravity = v);
                CheckAt(ui, "rb_kin", x + 150f, y + 4f, "Is Kinematic", rb.IsKinematic, v => rb.IsKinematic = v);
                y += 30f;
                CheckAt(ui, "rb_freeze", x, y + 4f, "Freeze Rotation", rb.FreezeRotation, v => rb.FreezeRotation = v);
                y += 30f;
                float ld = rb.LinearDamping; var rld = Row(ui, "rb_ld_row", x, y, w, "Drag", labelW, 26f);
                SliderAt(ui, "rb_ld", rld, "", ld, 0f, 0.5f, "0.000", v => { if (MathF.Abs(v - rb.LinearDamping) > 0.0002f) rb.LinearDamping = v; }); y += 30f;
                float ad = rb.AngularDamping; var rad = Row(ui, "rb_ad_row", x, y, w, "Angular Drag", labelW, 26f);
                SliderAt(ui, "rb_ad", rad, "", ad, 0f, 0.5f, "0.000", v => { if (MathF.Abs(v - rb.AngularDamping) > 0.0002f) rb.AngularDamping = v; }); y += 30f;
                var iv = rb.InitialVelocity;
                PaperInspectorWidgets.AxisVec3(ui, "rb_vel", x, y, w, "Initial Velocity", iv, 0.02f, niv => rb.InitialVelocity = niv, "0.###", true, labelW);
                y += RowStep;
                break;
            }
            case Collider col:
            {
                var c = col.Center;
                PaperInspectorWidgets.AxisVec3(ui, "col_center", x, y, w, "Center", c, 0.01f, nc => col.Center = nc, "0.###", true, labelW);
                y += RowStep;
                switch (col)
                {
                    case BoxCollider box:
                    {
                        var s = box.Size;
                        PaperInspectorWidgets.AxisVec3(ui, "col_size", x, y, w, "Size", s, 0.01f, ns => box.Size = new Vector3(MathF.Max(0.01f, ns.X), MathF.Max(0.01f, ns.Y), MathF.Max(0.01f, ns.Z)), "0.###", true, labelW);
                        y += RowStep; break;
                    }
                    case SphereCollider sph:
                    {
                        var rr = Row(ui, "col_radius_row", x, y, w, "Radius", labelW);
                        NumAt(ui, "col_radius", new RectF(rr.X, rr.Y, 110f, RowH), sph.Radius, 0.01f, 0.01f, 1000f, "0.###", v => sph.Radius = MathF.Max(0.01f, v)); y += RowStep; break;
                    }
                    case CapsuleCollider cap:
                    {
                        var rr = Row(ui, "col_crad_row", x, y, w, "Radius", labelW);
                        NumAt(ui, "col_crad", new RectF(rr.X, rr.Y, 110f, RowH), cap.Radius, 0.01f, 0.01f, 1000f, "0.###", v => { cap.Radius = MathF.Max(0.01f, v); cap.Height = MathF.Max(cap.Height, cap.Radius * 2f); });
                        y += RowStep;
                        var hr = Row(ui, "col_cheight_row", x, y, w, "Height", labelW);
                        NumAt(ui, "col_cheight", new RectF(hr.X, hr.Y, 110f, RowH), cap.Height, 0.01f, 0.02f, 1000f, "0.###", v => cap.Height = MathF.Max(v, cap.Radius * 2f)); y += RowStep; break;
                    }
                }
                CheckAt(ui, "col_trig", x, y + 4f, "Is Trigger", col.IsTrigger, v => col.IsTrigger = v); y += 30f;
                break;
            }
            case PlayerController pc:
            {
                FloatRow(ui, "pc_walk", x, ref y, w, labelW, "Walk Speed", pc.WalkSpeed, 0.02f, 0.1f, 20f, "0.##", v => pc.WalkSpeed = v);
                FloatRow(ui, "pc_run", x, ref y, w, labelW, "Run Speed", pc.RunSpeed, 0.02f, 0.1f, 20f, "0.##", v => pc.RunSpeed = v);
                FloatRow(ui, "pc_jump", x, ref y, w, labelW, "Jump Speed", pc.JumpSpeed, 0.02f, 0f, 30f, "0.##", v => pc.JumpSpeed = v);
                FloatRow(ui, "pc_grav", x, ref y, w, labelW, "Gravity", pc.Gravity, 0.05f, 0f, 60f, "0.##", v => pc.Gravity = v);
                var pr = Row(ui, "pc_param_row", x, y, w, "Speed Parameter", labelW);
                ui.TextField("pc_param", () => pc.SpeedParameter, v => pc.SpeedParameter = v, "Animator float parameter").Position(pr.X, pr.Y).Size(pr.W, pr.H); y += RowStep;
                CheckAt(ui, "pc_face", x, y + 4f, "Model Faces +Z (forward)", pc.FacePlusZ, v => pc.FacePlusZ = v); y += 30f;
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
                float fv = fp.BaseFov; var rf = Row(ui, "fp_fov_row", x, y, w, "Field of View", labelW, 26f);
                SliderAt(ui, "fp_fov", rf, "", fv, 50f, 120f, "0", v => { if (MathF.Abs(v - fp.BaseFov) > 0.05f) fp.BaseFov = MathF.Round(v); }); y += 30f;
                FloatRow(ui, "fp_mag", x, ref y, w, labelW, "Magazine Size", fp.MagazineSize, 0.2f, 1f, 99f, "0", v => fp.MagazineSize = Math.Clamp((int)MathF.Round(v), 1, 99));
                FloatRow(ui, "fp_rate", x, ref y, w, labelW, "Fire Rate", fp.FireRate, 0.05f, 0.5f, 30f, "0.##", v => fp.FireRate = v);
                FloatRow(ui, "fp_dmg", x, ref y, w, labelW, "Damage", fp.Damage, 0.2f, 1f, 1000f, "0.##", v => fp.Damage = v);
                FloatRow(ui, "fp_reload", x, ref y, w, labelW, "Reload Time", fp.ReloadTime, 0.01f, 0.1f, 5f, "0.##", v => fp.ReloadTime = v);
                FloatRow(ui, "fp_range", x, ref y, w, labelW, "Range", fp.Range, 0.2f, 1f, 500f, "0.#", v => fp.Range = v);
                FloatRow(ui, "fp_recoil", x, ref y, w, labelW, "Recoil Pitch", fp.RecoilPitch, 0.02f, 0f, 10f, "0.##", v => fp.RecoilPitch = v);
                var camRow = Row(ui, "fp_cam_row", x, y, w, "Camera", labelW);
                ui.TextField("fp_cam", () => fp.CameraName, v => fp.CameraName = v, "First child camera").Position(camRow.X, camRow.Y).Size(camRow.W, camRow.H); y += RowStep;
                var rigRow = Row(ui, "fp_rig_row", x, y, w, "Weapon Rig", labelW);
                ui.TextField("fp_rig", () => fp.WeaponRigName, v => fp.WeaponRigName = v, "Optional child").Position(rigRow.X, rigRow.Y).Size(rigRow.W, rigRow.H); y += RowStep;
                var mzRow = Row(ui, "fp_muzzle_row", x, y, w, "Muzzle Flash", labelW);
                ui.TextField("fp_muzzle", () => fp.MuzzleFlashName, v => fp.MuzzleFlashName = v, "Optional child").Position(mzRow.X, mzRow.Y).Size(mzRow.W, mzRow.H); y += RowStep;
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
                var tr = Row(ui, "cf_target_row", x, y, w, "Target", labelW);
                ui.TextField("cf_target", () => cf.TargetName, v => cf.TargetName = v, "Object name").Position(tr.X, tr.Y).Size(tr.W, tr.H); y += RowStep;
                float dist = cf.Distance; var rd = Row(ui, "cf_dist_row", x, y, w, "Distance", labelW, 26f);
                SliderAt(ui, "cf_dist", rd, "", dist, 2f, 18f, "0.0", v => { if (MathF.Abs(v - cf.Distance) > 0.005f) cf.Distance = MathF.Round(v * 10f) / 10f; }); y += 30f;
                float yaw = cf.Yaw; var ry = Row(ui, "cf_yaw_row", x, y, w, "Yaw", labelW, 26f);
                SliderAt(ui, "cf_yaw", ry, "", yaw, -180f, 180f, "0", v => { if (MathF.Abs(v - cf.Yaw) > 0.05f) cf.Yaw = MathF.Round(v); }); y += 30f;
                float pitch = cf.Pitch; var rp = Row(ui, "cf_pitch_row", x, y, w, "Pitch", labelW, 26f);
                SliderAt(ui, "cf_pitch", rp, "", pitch, -25f, 70f, "0", v => { if (MathF.Abs(v - cf.Pitch) > 0.05f) cf.Pitch = MathF.Round(v); }); y += 30f;
                float h = cf.Height; var rh = Row(ui, "cf_h_row", x, y, w, "Height", labelW, 26f);
                SliderAt(ui, "cf_h", rh, "", h, 0.2f, 8f, "0.0", v => { if (MathF.Abs(v - cf.Height) > 0.005f) cf.Height = MathF.Round(v * 10f) / 10f; }); y += 30f;
                CheckAt(ui, "cf_orbit", x, y + 4f, "Allow Mouse Orbit (RMB)", cf.AllowMouseOrbit, v => cf.AllowMouseOrbit = v); y += 30f;
                break;
            }
            case RotatorBehaviour rot:
            {
                var ax = rot.Axis;
                PaperInspectorWidgets.AxisVec3(ui, "rot_axis", x, y, w, "Axis", ax, 0.01f, nax => rot.Axis = nax, "0.###", true, labelW);
                y += RowStep;
                float dps = rot.DegreesPerSecond; var rd = Row(ui, "rot_dps_row", x, y, w, "Degrees / Sec", labelW, 26f);
                SliderAt(ui, "rot_dps", rd, "", dps, -360f, 360f, "0", v => { if (MathF.Abs(v - rot.DegreesPerSecond) > 0.1f) rot.DegreesPerSecond = MathF.Round(v); }); y += 30f;
                break;
            }
        }
    }

    private static void FloatRow(PaperUi ui, string id, float x, ref float y, float w, float labelW, string label, float value, float speed, float min, float max, string format, Action<float> set)
    {
        var r = Row(ui, id + "_row", x, y, w, label, labelW);
        NumAt(ui, id, new RectF(r.X, r.Y, MathF.Min(140f, r.W), RowH), value, speed, min, max, format, set);
        y += RowStep;
    }

    // ================================================================ mesh object field
    private void MeshField(PaperUi ui, string id, RectF rect, AssetRef current, string labelOverride, string iconOverride,
        bool includeBuiltins, BuiltinMesh? builtinSelected, Action<AssetRef> onPickAsset, Action<BuiltinMesh> onPickBuiltin, Vector2 localMouse, bool allowNone = false)
    {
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
        AssetFieldAt(ui, id, rect, current, AssetType.Mesh, onPickAsset, allowNone, allowNone ? "None (no mesh)" : "None", labelOverride, iconOverride, extra, localMouse);
    }

    // ================================================================ renderer body
    private void DrawRendererBody(PaperUi ui, Renderer renderer, string idPrefix, float x, ref float y, float w, float labelW, int meshSlots, Vector2 localMouse)
    {
        var app = _app; var st = app.State; var t = ui.Theme;
        int slots = renderer.Materials.Count;
        y = SectionDivider(ui, idPrefix + "div_mat", x, y, w, "Materials", slots == 1 ? "1 slot" : slots + " slots");
        var sizeRect = Row(ui, idPrefix + "mat_size_row", x, y, w, "Size", labelW);
        int size = renderer.Materials.Count;
        NumAt(ui, idPrefix + "mat_size", new RectF(sizeRect.X, sizeRect.Y, 90f, RowH), size, 1f, 0, 32, "0", v => { int nsize = (int)MathF.Round(v); if (nsize != renderer.Materials.Count) { renderer.SetMaterialCount(nsize); st.Scene.NotifyHierarchyChanged(); } });
        y += RowStep;
        for (int i = 0; i < renderer.Materials.Count; i++)
        {
            int slot = i;
            var r = Row(ui, idPrefix + "mat_" + i + "_row", x, y, w, "Element " + i, labelW);
            AssetFieldAt(ui, idPrefix + "mat_" + i, r, renderer.GetMaterialOverride(i), AssetType.Material,
                mr => { renderer.SetMaterialOverride(slot, mr); st.Scene.NotifyHierarchyChanged(); }, true, "None (mesh material)", null, null, null, localMouse);
            y += RowStep + 2f;
        }
        if (meshSlots > 0 && renderer.Materials.Count != meshSlots)
        {
            ui.TextAt(idPrefix + "mesh_slots_hint", $"Mesh uses {meshSlots} sub-mesh slot(s); empty slots fall back to the mesh's own material.", x, y, w, t.TextDisabled, t.SmallFontSize);
            y += 20f;
        }
        y += 4f;
        y = SectionDivider(ui, idPrefix + "div_light", x, y, w, "Lighting");
        CheckAt(ui, idPrefix + "cast", x, y + 4f, "Cast Shadows", renderer.CastShadows, v => { renderer.CastShadows = v; st.Scene.NotifyHierarchyChanged(); });
        y += 28f;
        CheckAt(ui, idPrefix + "recv", x, y + 4f, "Receive Shadows", renderer.ReceiveShadows, v => { renderer.ReceiveShadows = v; st.Scene.NotifyHierarchyChanged(); });
        y += 30f;
        y += 4f;
        y = SectionDivider(ui, idPrefix + "div_adv", x, y, w, "Advanced");
        var so = Row(ui, idPrefix + "sort_row", x, y, w, "Sorting Order", labelW);
        int order = renderer.SortingOrder;
        NumAt(ui, idPrefix + "sort", new RectF(so.X, so.Y, 90f, RowH), order, 0.2f, -100, 100, "0", v => { int norder = (int)MathF.Round(v); if (norder != renderer.SortingOrder) renderer.SortingOrder = norder; });
        y += RowStep;
    }

    private static float SectionDivider(PaperUi ui, string id, float x, float y, float w, string title, string info = null)
    {
        var t = ui.Theme; float fs = t.SmallFontSize;
        string text = string.IsNullOrEmpty(info) ? title : title + "  ·  " + info;
        float tw = ui.TextWidth(text, fs, true);
        float cy = y + 10f, gap = 10f;
        float half = MathF.Min((w - tw) * 0.5f - gap, w * 0.5f - 10f);
        if (half > 6f)
        {
            ui.Box(id + ".line.l").Position(x, cy).Size(half, 1f).BackgroundColor(t.Border).IsNotInteractable();
            ui.Box(id + ".line.r").Position(x + w - half, cy).Size(half, 1f).BackgroundColor(t.Border).IsNotInteractable();
        }
        ui.TextAt(id + ".text", text, x, cy - ui.FontLineHeight(fs) * 0.5f + 1f, w, t.TextDim, fs, true, false, 1);
        return y + 24f;
    }

    // ================================================================ add component browser
    private void BuildAddComponentPopup(PaperUi ui)
    {
        if (_addCompGo == null) return;
        var go = _addCompGo; var app = _app; var t = ui.Theme;
        const float w = 300f, h = 340f;
        float x = Math.Clamp(_addCompAnchor.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = _addCompAnchor.Bottom + 3f; if (y + h > ui.Height - 4f) y = MathF.Max(4f, _addCompAnchor.Y - 3f - h);
        var items = Catalog.Where(c => c.path.IndexOf(_addCompFilter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        ui.Backdrop("addcomp.backdrop", () => _addCompGo = null);
        using (ui.PopupPanel("addcomp.popup", x, y, w).Name("popup.root").Height(h).Enter())
        {
            ui.TextField("addcomp_search", () => _addCompFilter, v => _addCompFilter = v, "Search components…").Position(8f, 7f).Size(w - 16f, 28f);
            const float listX = 4f, listY = 40f, rowH = 32f;
            float listW = w - 8f, listH = h - 44f;
            float contentH = MathF.Max(listH, items.Count * rowH + 6f);
            _addCompScroll = Math.Clamp(_addCompScroll, 0f, MathF.Max(0f, contentH - listH));
            var list = ui.Column("addcomp.list").Position(listX, listY).Size(listW, listH).Clip().Scrollable(() => _addCompScroll, v => _addCompScroll = v, 40f);
            using (list.Enter())
            {
                ui.Box("addcomp.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                for (int ri = 0; ri < items.Count; ri++)
                {
                    float cy = 2f + ri * rowH;
                    if (cy + rowH < _addCompScroll - 1f || cy > _addCompScroll + listH + 1f) continue;
                    var (type, path, icon) = items[ri];
                    var row = ui.Box("addcomp.row", ri).Name("addcomp.row." + ri).Position(2f, cy).Size(MathF.Max(20f, listW - 8f), rowH - 2f).Rounded(5f)
                        .BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                    row.OnClick(() =>
                    {
                        _addCompGo = null;
                        var comp = go.AddComponent(type);
                        app.State.Scene.NotifyHierarchyChanged();
                        if (comp is AnimatorComponent) RuntimeWorld.EnsurePreviewAnimators(app.State.Scene, app.Db);
                        app.State.Hint($"Added {path}");
                    });
                    row.Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        ui.DrawIcon(icon, r.X + 7f, r.Center.Y - 8f, 16f, t.Accent);
                        Canvas.Label(ui, path, r.X + 31f, Canvas.CenterY(ui, r.Center.Y), r.W - 38f, t.Text, t.BaseFontSize);
                        dl.PopClip();
                    });
                }
                if (items.Count == 0) ui.TextAt("addcomp.empty", "No components match", 12f, 12f, 0f, t.TextDim);
            }
        }
    }

    // ================================================================ material property grid
    private float DrawMaterialProperties(PaperUi ui, float x, float y, float w, string guid, MaterialAsset mat, ShaderGraphData graph, string idPrefix, Vector2? mouse = null)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; bool changed = false;
        var lm = mouse ?? LocalMouse(ui);
        foreach (var p in graph.Properties)
        {
            ui.TextAt(idPrefix + "lbl_" + p.Name, p.DisplayName, x, y + 5f, 118f, t.TextDim, 0f);
            switch (p.Type)
            {
                case ShaderPropertyType.Float:
                {
                    float v = mat.GetFloat(p.Name, p.FloatDefault);
                    string propName = p.Name;
                    if (p.Name.Equals("normalStrength") || p.Name.Equals("occlusionStrength") || p.Name.Equals("emissionStrength") || p.Name == "metallic" || p.Name == "roughness")
                    {
                        SliderAt(ui, idPrefix + "f_" + p.Name, new RectF(x + 120f, y, w - 120f, 26f), "", v, 0f, p.Name == "emissionStrength" ? 20f : 1.5f, "0.00", nv => { mat.SetFloat(propName, MathF.Round(nv * 1000f) / 1000f); changed = true; });
                        y += 30f;
                    }
                    else
                    {
                        NumAt(ui, idPrefix + "f_" + p.Name, new RectF(x + 120f, y, MathF.Min(120f, w - 120f), 27f), v, 0.01f, -1000f, 1000f, "0.###", nv => { mat.SetFloat(propName, nv); changed = true; });
                        y += 32f;
                    }
                    break;
                }
                case ShaderPropertyType.Color:
                {
                    var c = mat.GetColor(p.Name, p.ColorDefault).ToUi(); string propName = p.Name;
                    ColorFieldAt(ui, idPrefix + "c_" + p.Name, new RectF(x + 120f, y, w - 120f, 27f), c, nc => { var m2 = db.LoadMaterial(new AssetRef(guid)); if (m2 == null) return; m2.SetColor(propName, nc.ToEngine()); db.SaveMaterial(guid, m2); }, lm);
                    y += 32f; break;
                }
                case ShaderPropertyType.Vector2:
                {
                    var v = mat.Vector2s.TryGetValue(p.Name, out var vv) ? vv : p.Vector2Default; string propName = p.Name;
                    float half = (w - 124f) / 2f;
                    NumAt(ui, idPrefix + "v2x_" + p.Name, new RectF(x + 120f, y, half, 27f), v.X, 0.01f, -1e9f, 1e9f, "0.###", nx => { var cur = mat.Vector2s.TryGetValue(propName, out var cv) ? cv : p.Vector2Default; mat.Vector2s[propName] = new Vector2(nx, cur.Y); changed = true; });
                    NumAt(ui, idPrefix + "v2y_" + p.Name, new RectF(x + 124f + half, y, half, 27f), v.Y, 0.01f, -1e9f, 1e9f, "0.###", ny => { var cur = mat.Vector2s.TryGetValue(propName, out var cv) ? cv : p.Vector2Default; mat.Vector2s[propName] = new Vector2(cur.X, ny); changed = true; });
                    y += 32f; break;
                }
                case ShaderPropertyType.Vector3:
                {
                    var v = mat.Vector3s.TryGetValue(p.Name, out var vv) ? vv : p.Vector3Default; string propName = p.Name;
                    PaperInspectorWidgets.AxisVec3(ui, idPrefix + "v3_" + p.Name, x + 120f, y, w - 120f, "", v, 0.01f, nv => { mat.Vector3s[propName] = nv; changed = true; }, "0.###", false);
                    y += 32f; break;
                }
                case ShaderPropertyType.Texture2D:
                {
                    var tref = mat.GetTexture(p.Name); string propName = p.Name;
                    AssetFieldAt(ui, idPrefix + "t_" + p.Name, new RectF(x + 120f, y, w - 120f, 30f), tref, AssetType.Texture, nr => { var m2 = db.LoadMaterial(new AssetRef(guid)); if (m2 == null) return; m2.SetTexture(propName, nr); db.SaveMaterial(guid, m2); }, true, "(Default)", null, null, null, lm);
                    y += 36f; break;
                }
            }
        }
        if (changed) db.SaveMaterial(guid, mat);
        return y;
    }

    // ================================================================ asset inspector
    private void BuildAssetInspector(PaperUi ui, float W, float H, AssetInfo info)
    {
        var app = _app; var db = app.Db; var st = app.State; var t = ui.Theme;
        if (_loadedAssetKey != info.Key) { _loadedAssetKey = info.Key; _scrollY = 0; }
        var lm = LocalMouse(ui);
        // header
        const float hdrH = 120f;
        ui.Box("asset.hdr").Position(0, 0).Size(W, hdrH).BackgroundColor(t.PanelAlt).DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1, r.W, 1, t.Border)).IsNotInteractable();
        var tr = new RectF(14f, 12f, 96f, 96f); int thumb = app.Textures.Get(info.ThumbnailPath);
        ui.Box("ai_thumb").Position(tr.X, tr.Y).Size(tr.W, tr.H).BackgroundColor(t.InputBg).Border(t.BorderStrong, 1f).Rounded(8f).Clip()
            .Icon(thumb == 0 ? PaperInspectorWidgets.IconForType(info.Type) : null, 40f, t.TextDim)
            .Draw((dl, r) => { if (thumb != 0) dl.DrawTexture(thumb, r, null, 8f); });
        float tx = tr.Right + 14f, tw = MathF.Max(80f, W - tx - 12f);
        ui.TextAt("ai_name", info.DisplayName, tx, 14f, tw, t.Text, t.HeaderFontSize, true);
        ui.TextAt("ai_type", info.Type + (info.IsSubAsset ? "  ·  sub-asset" : "") + "  ·  imported artifact", tx, 42f, tw, t.Accent, t.SmallFontSize + 1f, true);
        ui.TextAt("ai_path", info.RelativePath + (info.IsSubAsset ? " : " + info.SubKey : ""), tx, 62f, tw, t.TextDim, 11.5f, false, true);
        float btx = tx; float bty = hdrH - 38f;
        Eui.ButtonAt(ui, "ai_locate", new RectF(btx, bty, 148f, 28f), "Locate in Project", () => app.LocateAssetInProject(st.SelectedAsset), ButtonVariant.Default, "locate");
        btx += 156f;
        switch (info.Type)
        {
            case AssetType.Scene: Eui.ButtonAt(ui, "ai_open_scene", new RectF(btx, bty, 96f, 28f), "Open", () => app.OpenScene(info.FullPath), ButtonVariant.Primary, "scene"); break;
            case AssetType.ShaderGraph: Eui.ButtonAt(ui, "ai_open_graph", new RectF(btx, bty, 140f, 28f), "Open Graph", () => app.OpenAsset(new AssetRef(info.Guid)), ButtonVariant.Primary, "shader"); break;
            case AssetType.AnimatorController: Eui.ButtonAt(ui, "ai_open_anim", new RectF(btx, bty, 160f, 28f), "Open Animator", () => app.OpenAsset(new AssetRef(info.Guid)), ButtonVariant.Primary, "animator"); break;
            case AssetType.Material:
                Eui.ButtonAt(ui, "ai_open_mat", new RectF(btx, bty, 150f, 28f), "Find in Scene", () =>
                {
                    var mi = st.Scene?.AllObjects().FirstOrDefault(g => g.GetComponents<Renderer>().Any(r => r.Materials.Any(m => AssetRef.Parse(m) == st.SelectedAsset)));
                    if (mi != null) { st.SelectSingle(mi); st.SelectedAsset = AssetRef.None; } else st.Hint("No object in the scene uses this material yet.");
                }, ButtonVariant.Default, "material");
                break;
        }
        // body
        float bodyH = MathF.Max(10f, H - hdrH);
        float x = 14f, w = W - 38f;
        var body = ui.Column("asset_insp_scroll").Name("asset_insp").Position(0, hdrH).Size(W, bodyH).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
        using (body.Enter())
        {
            float y = 12f;
            try
            {
                switch (info.Type)
                {
                    case AssetType.Texture: y = DrawTextureAsset(ui, info, x, y, w, lm); break;
                    case AssetType.Model: y = DrawModelAsset(ui, info, x, y, w, lm); break;
                    case AssetType.Material: y = DrawMaterialAsset(ui, info, x, y, w, lm); break;
                    case AssetType.ShaderGraph: y = DrawShaderGraphAsset(ui, info, x, y, w); break;
                    case AssetType.AnimatorController: y = DrawControllerAsset(ui, info, x, y, w); break;
                    case AssetType.Mesh: y = DrawSubAsset(ui, info, x, y, w); break;
                    case AssetType.AnimationClip: y = DrawClipAsset(ui, info, x, y, w); break;
                    case AssetType.Scene: y = DrawSceneAsset(ui, info, x, y, w); break;
                    default: ui.TextAt("ai_none", "No custom inspector for this asset type.", x, y, w, t.TextDim); y += 24f; break;
                }
            }
            catch (Exception ex) { ui.TextAt("ai_error", "Asset inspector error: " + ex.Message, x, y, w, t.Danger, t.SmallFontSize + 1f); y += 24f; }
            _contentH = MathF.Max(bodyH + 10f, y - 12f + 44f);
            ui.Box("asset.extent").Position(0, 0).Size(1f, _contentH).IsNotInteractable();
        }
    }

    private static float DrawSectionLabel(PaperUi ui, string id, float x, float y, float w, string text)
    {
        var t = ui.Theme; ui.TextAt(id + ".title", text, x, y, w, t.TextDim, t.SmallFontSize, true); y += 22f;
        ui.Box(id + ".line").Position(x, y).Size(w, 1f).BackgroundColor(t.Border).IsNotInteractable(); return y + 10f;
    }

    private float DrawTextureAsset(PaperUi ui, AssetInfo info, float x, float y, float w, Vector2 mouse)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; var meta = db.GetMeta(info.Guid); if (meta == null) return y;
        var s = meta.Settings as TextureImportSettings ?? new TextureImportSettings();
        var art = db.LoadTextureArtifact(info.Guid);
        bool changed = false;
        y = DrawSectionLabel(ui, "tex_sec_import", x, y, w, "IMPORT SETTINGS");
        ui.TextAt("tex_l_max", "Max Size", x, y + 5f, 110f, t.TextDim, 0f);
        int[] sizes = { 64, 128, 256, 512, 1024, 2048, 4096, 0 }; string[] names = { "64", "128", "256", "512", "1024", "2048", "4096", "Unlimited" };
        int si = Math.Max(0, Array.IndexOf(sizes, s.MaxSize));
        ui.Dropdown("tex_max", () => Math.Max(0, Array.IndexOf(sizes, s.MaxSize)), i => { s.MaxSize = sizes[Math.Clamp(i, 0, sizes.Length - 1)]; changed = true; }, names).Position(x + 112f, y).Size(w - 112f, 27f); y += 32f;
        ui.TextAt("tex_l_comp", "Compression", x, y + 5f, 110f, t.TextDim, 0f);
        var compNames = new[] { "None (RGBA8)", "BC1 (DXT1, RGB)", "BC3 (DXT5, RGBA)", "BC5 (RGTC2, RG)" };
        var compVals = new[] { TextureCompression.None, TextureCompression.BC1, TextureCompression.BC3, TextureCompression.BC5 };
        ui.Dropdown("tex_comp", () => Math.Max(0, Array.IndexOf(compVals, s.Compression)), i => { s.Compression = compVals[Math.Clamp(i, 0, compVals.Length - 1)]; changed = true; }, compNames).Position(x + 112f, y).Size(w - 112f, 27f); y += 34f;
        float half = (w - 8f) / 2f;
        ui.TextAt("tex_l_wrap", "Wrap", x, y + 5f, 54f, t.TextDim, 0f);
        var wrapNames = Enum.GetNames<TextureWrap>();
        ui.Dropdown("tex_wrap", () => (int)s.Wrap, i => { s.Wrap = (TextureWrap)i; changed = true; }, wrapNames).Position(x + 56f, y).Size(half - 56f, 27f);
        ui.TextAt("tex_l_filter", "Filter", x + half + 8f, y + 5f, 46f, t.TextDim, 0f);
        var filtNames = Enum.GetNames<TextureFilter>();
        ui.Dropdown("tex_filter", () => (int)s.Filter, i => { s.Filter = (TextureFilter)i; changed = true; }, filtNames).Position(x + half + 56f, y).Size(half - 56f, 27f); y += 34f;
        CheckAt(ui, "tex_mips", x, y, "Generate Mipmaps", s.GenerateMipmaps, v => { s.GenerateMipmaps = v; changed = true; });
        CheckAt(ui, "tex_srgb", x + half + 4f, y, "sRGB", s.SRGB, v => { s.SRGB = v; changed = true; }); y += 28f;
        CheckAt(ui, "tex_flip", x, y, "Flip Y", s.FlipY, v => { s.FlipY = v; changed = true; }); y += 28f;
        float an = s.AnisoLevel;
        SliderAt(ui, "tex_aniso", new RectF(x, y, w, 26f), "Aniso Level", an, 1f, 16f, "0", v => { if (MathF.Abs(v - s.AnisoLevel) > 0.05f) { s.AnisoLevel = MathF.Round(v); changed = true; } }); y += 32f;
        if (changed) { meta.Settings = s; db.ApplyImportSettings(info.Guid); app.State.Hint($"Reimported texture '{info.Name}' ({s.Compression}, max {s.MaxSize})"); return y + 6f; }
        PaperInspectorWidgets.CardBox(ui, "tex_note_card", x, y, w, 46f, t.AccentSoft.WithAlpha(0.35f));
        ui.TextAt("tex_note", "Thumbnail & GPU artifact follow these settings. Changing compression, resolution or filter reimports the texture immediately.", x + 10f, y + 8f, w - 20f, t.Text, t.SmallFontSize); y += 54f;
        y = DrawSectionLabel(ui, "tex_sec_art", x, y, w, "IMPORTED ARTIFACT");
        if (art != null)
        {
            var m = art.Meta; int kv = 0;
            PaperInspectorWidgets.KeyValue(ui, "tex_kv" + kv++, x, y, w, "Format", $"{m.Format}  ·  {(m.IsCompressed ? "block compressed" : "uncompressed")}  ·  {(m.SRGB ? "sRGB" : "linear")}"); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "tex_kv" + kv++, x, y, w, "Resolution", $"{m.Width} × {m.Height}  (source {m.SourceWidth} × {m.SourceHeight})"); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "tex_kv" + kv++, x, y, w, "Mip Levels", $"{m.Levels.Count}  ·  {m.Levels.Count(l => l.Width > 0)}" + (m.Levels.Count > 1 ? $"  (min {m.Levels[^1].Width}×{m.Levels[^1].Height})" : "")); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "tex_kv" + kv++, x, y, w, "Data Size", $"{m.DataSize / 1024f:F1} KB (raw RGBA: {(m.SourceWidth * m.SourceHeight * 4) / 1024f:F1} KB)"); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "tex_kv" + kv++, x, y, w, "Mips", string.Join(", ", m.Levels.Take(8).Select(l => $"{l.Width}×{l.Height}:{l.Size}B")) + (m.Levels.Count > 8 ? " …" : "")); y += 24f;
        }
        y = DrawSectionLabel(ui, "tex_sec_prev", x, y, w, "IMPORTED PREVIEW (decoded from artifact)");
        try
        {
            if (art != null)
            {
                var raw = BcCodec.Decode(art.Data, art.Meta.Width, art.Meta.Height, ThumbnailGenerator.ParseCompression(art.Meta.Format));
                if (art.Meta.Format == "BC5") BcCodec.ReconstructNormalBlue(raw);
                var key = "preview:" + info.Guid + ":" + File.GetLastWriteTimeUtc(db.TextureDataPath(info.Guid)).Ticks;
                if (!_previewCache.TryGetValue(key, out int pid)) { foreach (var old in _previewCache.Where(kv => kv.Key.StartsWith("preview:" + info.Guid + ":"))) _previewOld.Add(old.Value); _previewCache[key] = GpuTexture.FromRaw(raw, false, true, TextureWrap.Clamp).Id; pid = _previewCache[key]; }
                float ps = MathF.Min(w, 240f);
                ui.Box("tex_preview").Position(x + (w - ps) * 0.5f, y).Size(ps, ps).BackgroundColor(UiColor.FromHex("#1A2029")).Border(t.Border, 1f).Rounded(6f)
                    .Draw((dl, r) => dl.DrawTexture(pid, r, null, 6f)).IsNotInteractable();
                y += ps + 12f;
            }
        }
        catch { }
        return y;
    }

    private float DrawModelAsset(PaperUi ui, AssetInfo info, float x, float y, float w, Vector2 mouse)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; var meta = db.GetMeta(info.Guid); if (meta == null) return y;
        var s = meta.Settings as ModelImportSettings ?? new ModelImportSettings(); var model = db.LoadModel(info.Guid);
        y = DrawSectionLabel(ui, "model_sec_import", x, y, w, "IMPORT SETTINGS");
        ui.TextAt("model_l_scale", "Scale", x, y + 5f, 110f, t.TextDim, 0f);
        NumAt(ui, "model_scale", new RectF(x + 112f, y, 120f, 27f), s.Scale, 0.001f, 0.0001f, 1000f, "0.####", v => s.Scale = v); y += 32f;
        float half = (w - 8f) / 2f + 4f;
        CheckAt(ui, "model_gn", x, y, "Recalculate Normals", s.GenerateNormals, v => s.GenerateNormals = v);
        CheckAt(ui, "model_gt", x + half, y, "Recalculate Tangents", s.GenerateTangents, v => s.GenerateTangents = v); y += 28f;
        CheckAt(ui, "model_anim", x, y, "Import Animations", s.ImportAnimations, v => s.ImportAnimations = v);
        CheckAt(ui, "model_loop", x + half, y, "Loop Clips", s.LoopAnimations, v => s.LoopAnimations = v, s.ImportAnimations); y += 28f;
        CheckAt(ui, "model_mats", x, y, "Import Materials", s.ImportMaterials, v => s.ImportMaterials = v);
        CheckAt(ui, "model_col", x + half, y, "Add Collider Hint", s.AddCollider, v => s.AddCollider = v); y += 30f;
        ui.TextAt("model_l_yawpitch", "Thumbnail Yaw/Pitch", x, y + 5f, 140f, t.TextDim, 0f);
        ui.TextField("model_yawpitch", () => s.ThumbnailYawPitch, v => s.ThumbnailYawPitch = v, "35,20", true, false).Position(x + 142f, y).Size(100f, 27f); y += 32f;
        Eui.ButtonAt(ui, "model_apply", new RectF(x, y, 190f, 30f), "Apply Import Settings", () =>
        {
            meta.Settings = s; db.ApplyImportSettings(info.Guid); app.State.Hint($"Reimported model '{info.Name}'");
        }, ButtonVariant.Primary, "refresh");
        ui.TextAt("model_apply_note", "Edits apply on Apply (scale affects geometry, rig and animation).", x + 200f, y + 7f, MathF.Max(10f, w - 200f), t.TextDisabled, t.SmallFontSize);
        y += 36f + 8f;
        if (model != null)
        {
            y = DrawSectionLabel(ui, "model_sec_summary", x, y, w, "IMPORT SUMMARY");
            int kv = 0;
            PaperInspectorWidgets.KeyValue(ui, "model_kv" + kv++, x, y, w, "Geometry", $"{model.Meshes.Count} mesh(es) · {model.TotalVertexCount:N0} verts · {model.TotalTriangleCount:N0} tris"); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "model_kv" + kv++, x, y, w, "Materials", $"{model.Materials.Count}  ·  {model.Textures.Count} embedded texture(s)"); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "model_kv" + kv++, x, y, w, "Skeleton", model.Skeleton != null ? $"{model.Skeleton.Bones.Count} bones  ·  post scale {model.Skeleton.SkinPostScale:F1}" : "none (static mesh)"); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "model_kv" + kv++, x, y, w, "Animations", model.Animations.Count > 0 ? string.Join(", ", model.Animations.Select(a => $"{a.Name} ({a.Duration:F2}s)")) : "none"); y += 22f;
            var clipAssets = db.MainAssets.Where(a => a.Type == AssetType.AnimationClip && a.RelativeFolder.Equals(info.RelativeFolder + "/" + info.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (clipAssets.Count > 0) { PaperInspectorWidgets.KeyValue(ui, "model_kv" + kv++, x, y, w, "Clip Assets", $"{clipAssets.Count} .anim asset(s) in {clipAssets[0].RelativeFolder}"); y += 22f; }
            y += 4f;
            y = DrawSectionLabel(ui, "model_sec_sub", x, y, w, "SUB-ASSETS");
            foreach (var sub in db.GetSubAssets(info.Guid))
            {
                var r = new RectF(x, y, w, 44f); bool sel = app.State.SelectedAsset == new AssetRef(sub.Guid, sub.SubKey);
                using (ui.PushId(sub.SubKey + ":" + sub.Guid))
                {
                    PaperInspectorWidgets.CardBox(ui, "model_sub_card", x, y, w, 44f, sel ? t.Selection : t.PanelAlt);
                    int stx = app.Textures.Get(sub.ThumbnailPath); var tr = new RectF(x + 6f, y + 5f, 34f, 34f);
                    ui.Box("model_sub_thumb").Position(tr.X, tr.Y).Size(tr.W, tr.H).Rounded(5f).BackgroundColor(t.InputBg)
                        .Icon(stx == 0 ? PaperInspectorWidgets.IconForType(sub.Type) : null, 20f, t.TextDim)
                        .Draw((dl, rr) => { if (stx != 0) dl.DrawTexture(stx, rr, null, 5f); }).IsNotInteractable();
                    ui.TextAt("model_sub_name", sub.DisplayName, x + 48f, y + 6f, MathF.Max(10f, w - 130f), t.Text, 0f, sel);
                    ui.TextAt("model_sub_type", sub.Type + "  ·  " + sub.SubKey, x + 48f, y + 24f, MathF.Max(10f, w - 130f), t.TextDim, 11.5f);
                    Eui.ButtonAt(ui, "sub_open_" + sub.SubKey, new RectF(r.Right - 78f, y + 9f, 72f, 26f), "Inspect", () => { app.State.SelectedAsset = new AssetRef(sub.Guid, sub.SubKey); app.State.ClearSelection(); }, ButtonVariant.Primary);
                }
                if (!ui.HasBackdrop && Over(mouse, new RectF(x, y, w - 80f, 44f)) && ui.LeftPressed) { app.State.SelectedAsset = new AssetRef(sub.Guid, sub.SubKey); app.State.ClearSelection(); }
                y += 48f;
            }
        }
        return y;
    }

    private float DrawMaterialAsset(PaperUi ui, AssetInfo info, float x, float y, float w, Vector2 mouse)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; var mat = db.LoadMaterial(new AssetRef(info.Guid)); if (mat == null) { ui.TextAt("mat_err", "Material failed to load.", x, y, w, t.Danger); return y + 24f; }
        var graph = db.LoadShaderGraphByGuid(mat.ShaderGuid) ?? ShaderGraphTemplates.CreateStandardPBR("StandardPBR");
        y = DrawSectionLabel(ui, "mat_sec_graph", x, y, w, "SHADER GRAPH");
        ui.TextAt("mat_l_shader", "Shader", x, y + 5f, 70f, t.TextDim, 0f);
        AssetFieldAt(ui, "mat_graph", new RectF(x + 72f, y, w - 72f, 30f), new AssetRef(mat.ShaderGuid), AssetType.ShaderGraph, r =>
        {
            if (r.IsEmpty) return; var newGraph = db.LoadShaderGraph(r); var m2 = db.LoadMaterial(new AssetRef(info.Guid)); if (m2 == null || newGraph == null) return;
            m2.ShaderGuid = r.Guid; m2.ApplyDefaults(newGraph); db.SaveMaterial(info.Guid, m2);
        }, false, "None", null, null, null, mouse);
        y += 38f;
        ui.TextAt("mat_domain", $"Domain: {graph.SurfaceNode?.Domain}  ·  {graph.Properties.Count} properties  ·  {graph.Nodes.Count} nodes", x, y, w, t.TextDim, t.SmallFontSize + 0.5f); y += 24f;
        y = DrawSectionLabel(ui, "mat_sec_props", x, y, w, "MATERIAL PROPERTIES");
        y = DrawMaterialProperties(ui, x, y, w, info.Guid, mat, graph, "mat_", mouse) + 6f;
        Eui.ButtonAt(ui, "mat_open_graph", new RectF(x, y, 170f, 30f), "Open Shader Graph", () => app.OpenAsset(new AssetRef(mat.ShaderGuid)), ButtonVariant.Default, "shader");
        y += 38f;
        return y;
    }

    private float DrawShaderGraphAsset(PaperUi ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; var g = db.LoadShaderGraph(new AssetRef(info.Guid)); if (g == null) return y;
        var surf = g.SurfaceNode; var c = ShaderGraphCompiler.Compile(g, ShaderPassKind.Surface);
        y = DrawSectionLabel(ui, "sg_sec_summary", x, y, w, "GRAPH SUMMARY");
        int kv = 0;
        PaperInspectorWidgets.KeyValue(ui, "sg_kv" + kv++, x, y, w, "Domain", surf?.Domain.ToString() ?? "missing"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "sg_kv" + kv++, x, y, w, "Passes", surf != null ? string.Join(" · ", Enum.GetValues<ShaderPassFlags>().Where(f => f != ShaderPassFlags.None && f != ShaderPassFlags.All && surf.Passes.HasFlag(f))) : "—"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "sg_kv" + kv++, x, y, w, "Alpha Clip", surf?.UseAlphaClip == true ? $"On (cutoff {surf.AlphaCutoff:F2})" : "Off"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "sg_kv" + kv++, x, y, w, "Cull Mode", surf?.CullMode.ToString() ?? "Back"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "sg_kv" + kv++, x, y, w, "Contents", $"{g.Properties.Count} properties  ·  {g.Nodes.Count} nodes  ·  {g.Links.Count} links"); y += 22f;
        string compile = c.Success ? "GLSL codegen OK" : string.Join("; ", c.Errors);
        ui.TextAt("sg_compile", "Compile: " + compile, x, y, w, c.Success ? t.Success : t.Danger, t.SmallFontSize + 1f); y += 24f;
        Eui.ButtonAt(ui, "sg_open", new RectF(x, y, 170f, 30f), "Open Shader Graph", () => app.OpenAsset(new AssetRef(info.Guid)), ButtonVariant.Primary, "shader");
        y += 38f;
        y = DrawSectionLabel(ui, "sg_sec_props", x, y, w, "PROPERTIES");
        int pi = 0;
        foreach (var p in g.Properties)
        {
            ui.TextAt("sg_prop_name" + pi, $"{p.DisplayName}  ({p.Name})", x, y, MathF.Max(10f, w - 110f), t.Text, t.SmallFontSize + 1f);
            ui.TextAt("sg_prop_type" + pi, p.Type.ToString(), x, y, w, t.TextDim, t.SmallFontSize, false, true, 2); y += 20f; pi++;
        }
        return y;
    }

    private float DrawControllerAsset(PaperUi ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = ui.Theme; var c = db.LoadController(new AssetRef(info.Guid)); if (c == null) return y;
        y = DrawSectionLabel(ui, "ctrl_sec_summary", x, y, w, "CONTROLLER SUMMARY");
        int kv = 0;
        PaperInspectorWidgets.KeyValue(ui, "ctrl_kv" + kv++, x, y, w, "Layers", $"{c.Layers.Count}  ·  {c.Layers[0].States.Count} base-layer states"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "ctrl_kv" + kv++, x, y, w, "Parameters", c.Parameters.Count > 0 ? string.Join(", ", c.Parameters.Select(p => $"{p.Name}:{p.Type}")) : "none"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "ctrl_kv" + kv++, x, y, w, "Transitions", $"{c.Layers.Sum(l => l.Transitions.Count)}  (Any State included)"); y += 22f;
        Eui.ButtonAt(ui, "ctrl_open", new RectF(x, y, 150f, 30f), "Open Animator", () => app.OpenAsset(new AssetRef(info.Guid)), ButtonVariant.Primary, "animator");
        y += 38f;
        y = DrawSectionLabel(ui, "ctrl_sec_states", x, y, w, "STATES");
        int si = 0;
        foreach (var s in c.BaseLayer.States)
        {
            string clipName = db.LoadClip(s.Clip)?.Name ?? (s.Clip.Length > 0 ? "(missing clip)" : "(no clip)");
            ui.TextAt("ctrl_state_name" + si, (s.Id == c.BaseLayer.DefaultStateId ? "▶ " : "   ") + s.Name, x, y, MathF.Max(10f, w - 120f), t.Text, 0f);
            ui.TextAt("ctrl_state_clip" + si, clipName, x, y, w, t.TextDim, t.SmallFontSize, false, true, 2); y += 22f; si++;
        }
        return y;
    }

    private float DrawSubAsset(PaperUi ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = ui.Theme;
        y = DrawSectionLabel(ui, "sub_sec", x, y, w, "SUB-ASSET");
        int kv = 0;
        PaperInspectorWidgets.KeyValue(ui, "sub_kv" + kv++, x, y, w, "Parent Model", db.GetMainInfo(info.Guid)?.RelativePath ?? info.Guid); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "sub_kv" + kv++, x, y, w, "Sub Key", info.SubKey); y += 22f;
        Eui.ButtonAt(ui, "sub_parent_locate", new RectF(x, y, 160f, 30f), "Locate Parent Model", () => app.LocateAssetInProject(new AssetRef(info.Guid)), ButtonVariant.Default, "locate");
        y += 38f;
        var model = db.LoadModel(info.Guid);
        if (model != null && info.Type == AssetType.Mesh && info.SubKey.StartsWith("mesh:"))
        {
            int idx = int.TryParse(info.SubKey[5..], out int mi) ? mi : 0;
            if (idx >= 0 && idx < model.Meshes.Count)
            {
                var m = model.Meshes[idx];
                PaperInspectorWidgets.KeyValue(ui, "sub_kv" + kv++, x, y, w, "Vertices", m.VertexCount.ToString("N0")); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "sub_kv" + kv++, x, y, w, "Triangles", m.TriangleCount.ToString("N0")); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "sub_kv" + kv++, x, y, w, "Sub-meshes", string.Join(", ", m.SubMeshes.Select(s => s.Name))); y += 22f;
                PaperInspectorWidgets.KeyValue(ui, "sub_kv" + kv++, x, y, w, "Skinned", m.Skinned ? "yes" : "no"); y += 22f;
            }
        }
        return y;
    }

    private float DrawClipAsset(PaperUi ui, AssetInfo info, float x, float y, float w)
    {
        var app = _app; var db = app.Db; var t = ui.Theme;
        var clip = db.LoadClip(new AssetRef(info.Guid));
        if (clip == null) { ui.TextAt("clip_err", "Animation clip failed to load.", x, y, w, t.Danger); return y + 24f; }
        y = DrawSectionLabel(ui, "clip_sec", x, y, w, "ANIMATION CLIP");
        int kv = 0;
        PaperInspectorWidgets.KeyValue(ui, "clip_kv" + kv++, x, y, w, "Duration", $"{clip.Duration:F3}s"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "clip_kv" + kv++, x, y, w, "Loop", clip.Loop ? "on" : "off"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "clip_kv" + kv++, x, y, w, "Frame Rate", $"{clip.FrameRate:F0} fps"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "clip_kv" + kv++, x, y, w, "Tracks", $"{clip.Tracks.Count} properties  ·  {clip.Tracks.Sum(tr => tr.KeyCount)} keys"); y += 22f;
        PaperInspectorWidgets.KeyValue(ui, "clip_kv" + kv++, x, y, w, "Asset GUID", info.Guid); y += 26f;
        Eui.ButtonAt(ui, "clip_open", new RectF(x, y, 170f, 28f), "Open Animation", () => app.OpenAsset(new AssetRef(info.Guid)), ButtonVariant.Primary, "animator");
        y += 36f;
        y = DrawSectionLabel(ui, "clip_sec_props", x, y, w, "PROPERTIES");
        int shown = 0, ti = 0;
        foreach (var tr in clip.Tracks)
        {
            if (shown >= 12) { ui.TextAt("clip_more", $"… {clip.Tracks.Count - shown} more property track(s)", x, y, w, t.TextDim, t.SmallFontSize); y += 20f; break; }
            string shortPath = tr.Path.Contains('/') ? "…/" + tr.Path[(tr.Path.LastIndexOf('/') + 1)..] : tr.Path;
            ui.TextAt("clip_track_path" + ti, shortPath, x, y, MathF.Max(10f, w - 130f), t.Text, t.SmallFontSize + 1f, false, true);
            ui.TextAt("clip_track_info" + ti, $"{tr.Property}  ·  {tr.KeyCount} keys", x, y, w, t.TextDim, t.SmallFontSize, false, false, 2); y += 20f; shown++; ti++;
        }
        var asset = db.LoadClipAsset(info.Guid);
        if (asset != null && !string.IsNullOrEmpty(asset.SourceGuid))
        {
            y += 4f; y = DrawSectionLabel(ui, "clip_sec_src", x, y, w, "EXTRACTED FROM");
            var mi = db.GetMainInfo(asset.SourceGuid);
            PaperInspectorWidgets.KeyValue(ui, "clip_src_model", x, y, w, "Model", mi?.RelativePath ?? asset.SourceGuid); y += 22f;
            PaperInspectorWidgets.KeyValue(ui, "clip_src_clip", x, y, w, "Source Clip", asset.SourceClip); y += 22f;
            if (mi != null) { Eui.ButtonAt(ui, "clip_src_locate", new RectF(x, y, 150f, 28f), "Locate Model", () => app.LocateAssetInProject(new AssetRef(asset.SourceGuid)), ButtonVariant.Default, "locate"); y += 34f; }
        }
        ui.TextAt("clip_note", "Reimporting the source model refreshes this clip in place (the asset GUID is kept).", x, y, w, t.TextDisabled, t.SmallFontSize);
        y += 22f;
        return y;
    }

    private float DrawSceneAsset(PaperUi ui, AssetInfo info, float x, float y, float w)
    {
        var t = ui.Theme;
        y = DrawSectionLabel(ui, "scene_sec", x, y, w, "SCENE");
        PaperInspectorWidgets.KeyValue(ui, "scene_kv0", x, y, w, "File", info.RelativePath); y += 22f;
        try { var sc = SceneSerializer.Load(info.FullPath); PaperInspectorWidgets.KeyValue(ui, "scene_kv1", x, y, w, "Contents", $"{sc.AllObjects().Count()} objects  ·  {sc.RootObjects.Count} root(s)"); y += 22f; } catch { }
        ui.TextAt("scene_note", "Thumbnails are generated isometrically at import time and refresh when the scene is saved.", x, y, w, t.TextDim, t.SmallFontSize); y += 24f;
        return y;
    }
}
