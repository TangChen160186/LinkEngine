using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>Extra selectable entry appended to an asset picker list (e.g. built-in primitives grouped under "Built-in").</summary>
internal sealed class AssetPickerEntry
{
    public string Label { get; set; } = "";
    public string Icon { get; set; }
    public string Group { get; set; }
    public bool Selected { get; set; }
    public Action OnPick { get; set; }
}

/// <summary>Paper versions of the reusable inspector widgets (axis vector rows, colour field + picker popup, asset object field + picker popup).</summary>
internal static class PaperInspectorWidgets
{
    public static UiColor AxisColor(int axis) => axis == 0 ? UiColor.FromHex("#F2645A") : axis == 1 ? UiColor.FromHex("#63D471") : UiColor.FromHex("#4F9BFF");

    public static string IconForType(AssetType type) => type switch
    {
        AssetType.Texture => "texture", AssetType.Model => "mesh", AssetType.Mesh => "mesh", AssetType.Material => "material", AssetType.ShaderGraph => "shader",
        AssetType.AnimatorController => "animator", AssetType.AnimationClip => "animator", AssetType.Scene => "scene", _ => "component"
    };

    /// <summary>Unity-style vector row: optional label column + three Paper numeric fields carrying coloured X/Y/Z prefixes.</summary>
    public static void AxisVec3(PaperUi ui, string id, float x, float y, float w, string label, Vector3 value, float speed, Action<Vector3> onChanged,
        string format = "0.###", bool showLabel = true, float labelW = 96f)
    {
        var t = ui.Theme; float lw = showLabel ? labelW : 0f;
        if (showLabel) ui.TextAt(id + "_label", label, x, ui.CenterY(y + 13.5f), MathF.Max(10f, lw - 6f), t.TextDim);
        float cellsW = w - lw; float cellW = (cellsW - 8f) / 3f;
        string[] names = { "X", "Y", "Z" };
        for (int a = 0; a < 3; a++)
        {
            int axis = a;
            float cx = x + lw + a * (cellW + 4f);
            float v = a == 0 ? value.X : (a == 1 ? value.Y : value.Z);
            ui.NumericField(id + "_" + names[a], () => axis == 0 ? value.X : (axis == 1 ? value.Y : value.Z), nv =>
            {
                var result = value;
                if (axis == 0) result.X = nv; else if (axis == 1) result.Y = nv; else result.Z = nv;
                onChanged(result);
            }, speed, -1e9f, 1e9f, format, true, names[a], AxisColor(a))
                .Position(cx, y).Size(cellW, 27f);
        }
    }

    public static void CardBox(PaperUi ui, string id, float x, float y, float w, float h, UiColor? bg = null, float radius = -1f)
    {
        var t = ui.Theme; float rad = radius < 0 ? t.CornerRadius : radius;
        ui.Box(id).Position(x, y).Size(w, h).BackgroundColor(bg ?? t.PanelAlt).Border(t.BorderSoft, 1f).Rounded(rad).IsNotInteractable();
    }

    public static void KeyValue(PaperUi ui, string id, float x, float y, float w, string key, string value)
    {
        var t = ui.Theme;
        ui.TextAt(id + ".k", key, x, y + 2f, 104f, t.TextDim, t.SmallFontSize + 1);
        ui.TextAt(id + ".v", value, x + 104f, y + 2f, MathF.Max(10f, w - 104f), t.Text, t.SmallFontSize + 1, false, true);
    }
}

/// <summary>Visual + click-test support for an inspector colour field; pair with a <see cref="PaperColorPickerPopup"/> for the picker.</summary>
internal static class PaperColorField
{
    /// <summary>Builds the field element and returns true when the pointer pressed on it this frame (caller opens the picker).</summary>
    public static bool Build(PaperUi ui, string id, RectF rect, UiColor color, bool hover)
    {
        var t = ui.Theme;
        var b = ui.Box(id).Position(rect.X, rect.Y).Size(rect.W, rect.H).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(t.InputBg).BorderColor(hover ? t.BorderStrong : t.InputBorder).BorderWidth(1f).Clip()
            .Draw((dl, r) =>
            {
                dl.PushClip(r);
                float sw = r.H - 8f;
                Canvas.Rect(dl, r.X + 4f, r.Y + 4f, sw, sw, color.WithAlpha(1f), 4f);
                if (color.A < 0.999f) Canvas.Rect(dl, r.X + 4f + sw * 0.5f, r.Y + 4f, sw * 0.5f, sw, t.InputBg.WithAlpha(0.55f), 0f);
                Canvas.Stroke(dl, r.X + 4.5f, r.Y + 4.5f, sw - 1f, sw - 1f, new UiColor(1, 1, 1, 0.25f), 1f, 4f);
                Canvas.Label(ui, "#" + color.ToHex(), r.X + sw + 14f, Canvas.CenterY(ui, r.Center.Y), r.W - sw - 24f, t.Text, t.BaseFontSize, false, true);
                ui.DrawIcon("chevron-down", r.Right - 20f, r.Center.Y - 6f, 12f, t.TextDim);
                dl.PopClip();
            });
        return hover && ui.LeftPressed;
    }
}

/// <summary>Declarative colour-picker overlay (preview, RGBA sliders, preset swatches) driven by the Inspector's open-field state.</summary>
internal sealed class PaperColorPickerPopup
{
    private UiColor _cur; private Action<UiColor> _onChange; private int _openFrame = -1;

    public bool IsOpen => _onChange != null;
    public string FieldId { get; private set; } = "";

    public void Open(string fieldId, UiColor cur, Action<UiColor> onChange, int frame = -1) { FieldId = fieldId; _cur = cur; _onChange = onChange; _openFrame = frame; }
    public void Close() { _onChange = null; }

    public void Build(PaperUi ui, RectF anchorWorld)
    {
        // defer the overlay until the next frame so the press that opened it does not dismiss its backdrop in the same frame
        if (_onChange == null || ui.FrameIndex <= _openFrame) return;
        var t = ui.Theme;
        const float w = 270f, h = 236f;
        float x = Math.Clamp(anchorWorld.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = anchorWorld.Bottom + 3f;
        if (y + h > ui.Height - 4f) y = MathF.Max(4f, anchorWorld.Y - 3f - h);
        var change = _onChange; string id = FieldId;
        ui.Backdrop("color.backdrop", Close);
        using (ui.PopupPanel("color.popup", x, y, w).Name("popup.root").Height(h).Enter())
        {
            float px = 12f, pw = w - 24f, py = 10f;
            var preview = ui.Box("color.preview").Position(px, py).Size(pw, 30f).Rounded(5f).BackgroundColor(t.InputBg)
                .Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    Canvas.Rect(dl, r.X + 3f, r.Y + 3f, r.W - 6f, r.H - 6f, _cur.WithAlpha(1f), 3f);
                    if (_cur.A < 0.999f) Canvas.Rect(dl, r.X + 3f + (r.W - 6f) * 0.5f, r.Y + 3f, (r.W - 6f) * 0.5f, r.H - 6f, _cur, 3f);
                    UiColor ink = _cur.A > 0.55f && (_cur.R + _cur.G + _cur.B) > 1.5f ? new UiColor(0, 0, 0, 1) : UiColor.White;
                    Canvas.Label(ui, "#" + _cur.ToHex() + $"   A {_cur.A:F2}", r.X + 10f, r.Y + 6f, r.W - 20f, ink, t.BaseFontSize, true, true);
                    dl.PopClip();
                });
            py += 38f;
            void Channel(string name, Func<float> get, Action<float> set)
            {
                string cid = "clr_" + id + "_" + name;
                ui.Slider(cid, get, v =>
                {
                    set(MathUtil.Clamp01(v));
                    _cur.R = MathUtil.Clamp01(_cur.R); _cur.G = MathUtil.Clamp01(_cur.G); _cur.B = MathUtil.Clamp01(_cur.B); _cur.A = MathUtil.Clamp01(_cur.A);
                    change(_cur);
                }, 0f, 1f, "0.00", name, true, 18f).Position(px, py).Size(pw, 26f);
                py += 31f;
            }
            Channel("R", () => _cur.R, v => _cur.R = v);
            Channel("G", () => _cur.G, v => _cur.G = v);
            Channel("B", () => _cur.B, v => _cur.B = v);
            Channel("A", () => _cur.A, v => _cur.A = v);
            string[] presets = { "#FFFFFF", "#B8C0CC", "#6B7686", "#1B1F26", "#F2645A", "#F08C3A", "#F2C14E", "#63D471", "#2EC4B6", "#4F9BFF", "#8C6CFF", "#E36FB4" };
            float sx = px, sy = py + 4f;
            for (int i = 0; i < presets.Length; i++)
            {
                var c = UiColor.FromHex(presets[i]);
                ui.Box("color.swatch", i).Position(sx, sy).Size(17f, 17f).Rounded(4f).BackgroundColor(c).Border(t.BorderSoft, 1f)
                    .OnClick(() => { _cur = new UiColor(c.R, c.G, c.B, _cur.A); change(_cur); });
                sx += 19.5f;
            }
        }
    }
}

/// <summary>Visual support for the inspector's Unity-style asset object field: returns true when a press lands on it.</summary>
internal static class PaperAssetField
{
    public static bool Build(PaperUi ui, EditorApplication app, string id, RectF rect, AssetRef current, AssetType acceptType,
        string labelOverride, string iconOverride, bool hover)
    {
        var db = app.Db; var t = ui.Theme;
        var info = db.GetInfo(current);
        float iconSize = MathF.Min(18f, rect.H - 8f);
        int thumb = info != null && string.IsNullOrEmpty(iconOverride) ? app.Textures.Get(info.ThumbnailPath) : 0;
        string label = labelOverride ?? (info == null ? "" : info.DisplayName + (info.IsSubAsset ? "  · " + info.Type : ""));
        var b = ui.Box(id).Position(rect.X, rect.Y).Size(rect.W, rect.H).Rounded(MathF.Max(2f, t.CornerRadius - 1f))
            .BackgroundColor(t.InputBg).BorderColor(hover ? t.BorderStrong : t.InputBorder).BorderWidth(1f).Clip()
            .Draw((dl, r) =>
            {
                dl.PushClip(r);
                var ir = new RectF(r.X + 5f, r.Center.Y - iconSize * 0.5f, iconSize, iconSize);
                if (thumb != 0) dl.DrawTexture(thumb, ir, null, 3f);
                else ui.DrawIcon(iconOverride ?? PaperInspectorWidgets.IconForType(info?.Type ?? acceptType), ir.X, ir.Y, iconSize, info == null && labelOverride == null ? t.TextDisabled : t.TextDim);
                float textX = ir.Right + 7f;
                string shown = string.IsNullOrEmpty(label) ? (labelOverride == null && info == null ? "None" : label) : label;
                Canvas.Label(ui, shown, textX, Canvas.CenterY(ui, r.Center.Y), MathF.Max(10f, r.Right - 22f - textX), info == null && labelOverride == null ? t.TextDisabled : t.Text, t.BaseFontSize);
                ui.DrawIcon("chevron-down", r.Right - 19f, r.Center.Y - 6f, 12f, t.TextDim);
                dl.PopClip();
            });
        if (info != null && hover) b.Tooltip("Click to select · double-click to locate in the Project panel");
        return hover && ui.LeftPressed;
    }
}

/// <summary>Declarative searchable asset picker dropdown (search field + scrollable rows + footer), owned by the Inspector state.</summary>
internal sealed class PaperAssetPickerPopup
{
    private EditorApplication _app;
    private string _fieldId; private RectF _anchor; private AssetRef _current; private AssetType _type; private Action<AssetRef> _onPick;
    private bool _allowNone; private string _noneLabel = "None"; private IReadOnlyList<AssetPickerEntry> _extra;
    private string _search = ""; private float _scroll;
    private int _rowCounter; private int _openFrame = -1;

    public bool IsOpen => _onPick != null || _app != null;
    public string FieldId => _fieldId ?? "";
    public bool IsOpenFor(string id) => _app != null && _fieldId == id;

    public void Open(EditorApplication app, string fieldId, RectF anchorWorld, AssetRef current, AssetType acceptType, Action<AssetRef> onPick,
        bool allowNone, string noneLabel, IReadOnlyList<AssetPickerEntry> extraEntries, int frame = -1)
    {
        _app = app; _fieldId = fieldId; _anchor = anchorWorld; _current = current; _type = acceptType; _onPick = onPick;
        _allowNone = allowNone; _noneLabel = noneLabel ?? "None"; _extra = extraEntries; _search = ""; _scroll = 0f; _openFrame = frame;
    }

    public void Close() { _app = null; _onPick = null; _extra = null; _search = ""; _scroll = 0f; }

    public void Build(PaperUi ui)
    {
        // defer the overlay until the next frame so the press that opened it does not dismiss its backdrop in the same frame
        if (_app == null || ui.FrameIndex <= _openFrame) return;
        var app = _app; var db = app.Db; var t = ui.Theme;
        string id = _fieldId;
        bool wantSubAssets = _type is AssetType.Mesh;
        var candidates = db.AllAssets.Where(a => a.Type == _type && a.IsSubAsset == wantSubAssets)
            .OrderBy(a => a.IsSubAsset ? 1 : 0).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        const float rowH = 40f, groupH = 20f, footerH = 20f;
        float w = MathF.Max(_anchor.W + 40f, 300f);
        const float maxH = 360f;
        float RowsHeight(List<AssetInfo> filtered)
        {
            float h = (_allowNone ? 1 : 0) * rowH;
            if (_extra != null)
            {
                string group = null;
                foreach (var e in _extra)
                {
                    if (_search.Length > 0 && e.Label.IndexOf(_search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!string.IsNullOrEmpty(e.Group) && e.Group != group) { group = e.Group; h += groupH; }
                    h += rowH;
                }
            }
            return h + filtered.Count * rowH + 6f;
        }
        var allFiltered = candidates.Where(a => _search.Length == 0 || a.DisplayName.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0 || a.RelativePath.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        float h = MathF.Min(maxH, 44f + RowsHeight(allFiltered) + footerH);
        float x = Math.Clamp(_anchor.X, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = _anchor.Bottom + 3f;
        if (y + h > ui.Height - 4f) y = MathF.Max(4f, _anchor.Y - 3f - h);

        ui.Backdrop("af.backdrop." + id, Close);
        using (ui.PopupPanel("af.popup." + id, x, y, w).Name("popup.root").Height(h).Enter())
        {
            ui.TextField("af_search_" + id, () => _search, v => _search = v, "Search " + _type + " assets…").Position(8f, 7f).Size(w - 16f, 28f);
            const float listX = 4f, listY = 40f;
            float listW = w - 8f, listH = MathF.Max(10f, h - 44f - footerH);
            var filtered = allFiltered;
            float contentH = RowsHeight(filtered);
            _scroll = Math.Clamp(_scroll, 0f, MathF.Max(0f, contentH - listH));
            _rowCounter = 0;
            var list = ui.Column("af.list").Position(listX, listY).Size(listW, listH).Clip().Scrollable(() => _scroll, v => _scroll = v, 46f);
            using (list.Enter())
            {
                ui.Box("af.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                float cy = 2f;
                void Row(string rowLabel, string sub, string icon, int tex, bool selected, Action pick, bool dim)
                {
                    if (cy + rowH >= _scroll - 1f && cy <= _scroll + listH + 1f)
                    {
                        int idx = _rowCounter;
                        var row = ui.Box("af.row", idx).Position(2f, cy).Size(MathF.Max(20f, listW - 8f), rowH - 2f).Rounded(5f)
                            .BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                        if (selected) row.BackgroundColor(t.Selection);
                        var capturedPick = pick;
                        row.OnClick(() => { Close(); capturedPick?.Invoke(); });
                        var capLabel = rowLabel; var capSub = sub; var capIcon = icon; int capTex = tex; bool capDim = dim;
                        row.Draw((dl, r) =>
                        {
                            dl.PushClip(r);
                            var tr2 = new RectF(r.X + 5f, r.Y + 4f, r.H - 8f, r.H - 8f);
                            if (capTex != 0) dl.DrawTexture(capTex, tr2, null, 4f); else ui.DrawIcon(capIcon, tr2.X + 4f, tr2.Y + 4f, tr2.W - 8f, t.TextDim);
                            float fs = MathF.Max(1f, t.BaseFontSize - 1f);
                            Canvas.Label(ui, capLabel, r.X + r.H + 8f, r.Y + 3f, r.W - r.H - 70f, capDim ? t.TextDim : t.Text, fs);
                            if (!string.IsNullOrEmpty(capSub)) Canvas.Label(ui, capSub, r.X + r.H + 8f, r.Y + 21f, r.W - r.H - 16f, t.TextDim, 11.5f);
                            dl.PopClip();
                        });
                    }
                    _rowCounter++;
                    cy += rowH;
                }
                if (_allowNone)
                {
                    var captured = new AssetRef(); var pick = _onPick;
                    Row(_noneLabel, "", "close", 0, _current.IsEmpty, () => pick?.Invoke(captured), true);
                }
                if (_extra != null)
                {
                    string group = null; int gi = 0;
                    foreach (var e in _extra)
                    {
                        if (_search.Length > 0 && e.Label.IndexOf(_search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (!string.IsNullOrEmpty(e.Group) && e.Group != group)
                        {
                            group = e.Group;
                            if (cy + groupH >= _scroll - 1f && cy <= _scroll + listH + 1f)
                                ui.TextAt("af.group." + gi, group, 10f, cy + 2f, listW - 20f, t.TextDisabled, t.SmallFontSize, true);
                            gi++;
                            cy += groupH;
                        }
                        Row(e.Label, "built-in", e.Icon, 0, e.Selected, e.OnPick, false);
                    }
                }
                foreach (var a in filtered)
                {
                    var aref = new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null);
                    bool sel = _current == aref;
                    string sub = a.IsSubAsset ? a.ParentGuid[..Math.Min(8, a.ParentGuid.Length)] + "… / " + a.Type : a.RelativeFolder;
                    var pick = _onPick;
                    Row(a.DisplayName, sub, PaperInspectorWidgets.IconForType(a.Type), app.Textures.Get(a.ThumbnailPath), sel, () => pick?.Invoke(aref), false);
                }
                if (filtered.Count == 0 && (_extra == null || _extra.Count == 0) && !_allowNone)
                    ui.TextAt("af.empty", "No matching assets", 12f, 14f, 0f, t.TextDim);
            }
            ui.TextAt("af.footer", "Click to select · double-click the field to locate in the Project panel", 10f, h - footerH + 2f, w - 20f, t.TextDisabled, 11f);
        }
    }
}
