using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor;

/// <summary>One extra (non-asset) row offered by an asset picker popup, e.g. a built-in primitive mesh.</summary>
public sealed class AssetPickerEntry
{
    public string Label { get; set; } = "";
    public string Icon { get; set; } = "component";
    public string Group { get; set; } = "";
    public bool Selected { get; set; }
    public Action OnPick { get; set; }
}

/// <summary>Reusable inspector widgets: colour picker, asset object field, axis vector rows.</summary>
public static class InspectorWidgets
{
    public static Color4 AxisColor(int axis) => axis == 0 ? Color4.FromHex("#F2645A") : axis == 1 ? Color4.FromHex("#63D471") : Color4.FromHex("#4F9BFF");

    /// <summary>True when the pointer is over <paramref name="rect"/>, inside the current clip and not blocked by another layer.</summary>
    public static bool PointerOver(UiContext ui, RectF rect)
        => rect.Contains(ui.Input.Mouse) && ui.Renderer.CurrentClip.Contains(ui.Input.Mouse) &&
           !ui.IsPointerBlockedAt(ui.Input.Mouse, ui.CurrentLayer, ui.CurrentOwner);

    public static void ColorField(UiContext ui, string id, RectF rect, Color4 color, Action<Color4> onChange)
    {
        var t = ui.Theme; ulong uid = ui.Id(id); ui.RegisterRect(id, rect);
        bool hover = rect.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(ui.CurrentLayer, ui.CurrentOwner) && !ui.HasPopup;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.InputBg, t.CornerRadius - 1f);
        ui.Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, hover ? t.BorderStrong : t.InputBorder, 1f, t.CornerRadius - 1f);
        float sw = rect.H - 8;
        ui.Renderer.DrawRect(rect.X + 4, rect.Y + 4, sw, sw, color.WithAlpha(1f), 4f);
        if (color.A < 0.999f) ui.Renderer.DrawRect(rect.X + 4 + sw * 0.5f, rect.Y + 4, sw * 0.5f, sw, t.InputBg.WithAlpha(0.55f), 0f);
        ui.Renderer.DrawStroke(rect.X + 4.5f, rect.Y + 4.5f, sw - 1, sw - 1, new Color4(1, 1, 1, 0.25f), 1f, 4f);
        ui.Label("#" + color.ToHex(), rect.X + sw + 14, ui.TextCenterY(rect.Center.Y), rect.W - sw - 24, t.Text, 0, false, true);
        ui.DrawIcon("chevron-down", rect.Right - 20, rect.Center.Y - 6, 12, t.TextDim);
        if (hover && ui.Input.LeftPressed)
        {
            Color4 cur = new(MathUtil.Clamp01(color.R), MathUtil.Clamp01(color.G), MathUtil.Clamp01(color.B), MathUtil.Clamp01(color.A));
            ui.OpenPopupAt(uid, rect.X, rect.Bottom + 3, 270, 236, pr =>
            {
                float px = pr.X + 12, pw = pr.W - 24, py = pr.Y + 10;
                var preview = new RectF(px, py, pw, 30);
                ui.Renderer.DrawRect(preview.X, preview.Y, preview.W, preview.H, t.InputBg, 5f);
                ui.Renderer.DrawRect(preview.X + 3, preview.Y + 3, preview.W - 6, preview.H - 6, cur.WithAlpha(1f), 3f);
                if (cur.A < 0.999f) ui.Renderer.DrawRect(preview.X + 3 + (preview.W - 6) * 0.5f, preview.Y + 3, (preview.W - 6) * 0.5f, preview.H - 6, cur.WithAlpha(cur.A), 3f);
                ui.Label("#" + cur.ToHex() + $"   A {cur.A:F2}", preview.X + 10, preview.Y + 6, preview.W - 20, cur.A > 0.55f && (cur.R + cur.G + cur.B) > 1.5f ? new Color4(0, 0, 0, 1) : Color4.White, 0, true, true);
                py += 38;
                void SliderChan(string name, float val, Action<float> set)
                {
                    float nv = ui.Slider("clr_" + id + "_" + name, new RectF(px, py, pw, 26), name, val, 0f, 1f, "0.00", true);
                    if (MathF.Abs(nv - val) > 0.0005f) { set(MathUtil.Clamp01(nv)); cur.R = MathUtil.Clamp01(cur.R); cur.G = MathUtil.Clamp01(cur.G); cur.B = MathUtil.Clamp01(cur.B); cur.A = MathUtil.Clamp01(cur.A); onChange(cur); }
                    py += 31;
                }
                SliderChan("R", cur.R, v => cur.R = v); SliderChan("G", cur.G, v => cur.G = v); SliderChan("B", cur.B, v => cur.B = v); SliderChan("A", cur.A, v => cur.A = v);
                // swatches
                string[] presets = { "#FFFFFF", "#B8C0CC", "#6B7686", "#1B1F26", "#F2645A", "#F08C3A", "#F2C14E", "#63D471", "#2EC4B6", "#4F9BFF", "#8C6CFF", "#E36FB4" };
                float sx = px; float sy = py + 4;
                foreach (var hex in presets)
                {
                    var c = Color4.FromHex(hex); var sw = new RectF(sx, sy, 17, 17);
                    ui.Renderer.DrawRect(sw.X, sw.Y, sw.W, sw.H, c, 4f);
                    if (sw.Contains(ui.Input.Mouse) && ui.Input.LeftDown) { cur = new Color4(c.R, c.G, c.B, cur.A); onChange(cur); }
                    sx += 19.5f;
                }
            }, true, rect.Y);
        }
    }

    /// <summary>
    /// Unity-style object field. A single click opens the searchable picker dropdown; a double click pings the asset in
    /// the Project panel (no separate locate button). <paramref name="extraEntries"/> adds non-asset rows (built-in
    /// primitives) above the asset list, <paramref name="labelOverride"/>/<paramref name="iconOverride"/> describe a
    /// value that is not backed by an asset.
    /// </summary>
    public static void AssetField(EditorApplication app, UiContext ui, string id, RectF rect, AssetRef current, AssetType acceptType, Action<AssetRef> onPick,
        bool allowNone = true, string noneLabel = "None", string labelOverride = null, string iconOverride = null, IReadOnlyList<AssetPickerEntry> extraEntries = null)
    {
        var db = app.Db; var t = ui.Theme; ulong uid = ui.Id(id); ui.RegisterRect(id, rect);
        var info = db.GetInfo(current);
        bool hover = PointerOver(ui, rect) && !ui.HasPopup;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.InputBg, t.CornerRadius - 1f);
        ui.Renderer.DrawStroke(rect.X + 0.5f, rect.Y + 0.5f, rect.W - 1, rect.H - 1, hover ? t.BorderStrong : t.InputBorder, 1f, t.CornerRadius - 1f);

        // ---- icon + name
        float iconSize = MathF.Min(18f, rect.H - 8f);
        var iconRect = new RectF(rect.X + 5, rect.Center.Y - iconSize * 0.5f, iconSize, iconSize);
        int thumb = info != null && string.IsNullOrEmpty(iconOverride) ? app.Textures.Get(info.ThumbnailPath) : 0;
        if (thumb != 0) ui.Texture(thumb, iconRect, false, null, 3f);
        else ui.DrawIcon(iconOverride ?? IconForType(info?.Type ?? acceptType), iconRect.X, iconRect.Y, iconSize, info == null && labelOverride == null ? t.TextDisabled : t.TextDim);

        string label = labelOverride ?? (info == null ? noneLabel : info.DisplayName + (info.IsSubAsset ? "  · " + info.Type : ""));
        float textX = iconRect.Right + 7f;
        ui.Label(label, textX, ui.TextCenterY(rect.Center.Y), MathF.Max(10f, rect.Right - 22f - textX), info == null && labelOverride == null ? t.TextDisabled : t.Text, 0);
        ui.DrawIcon("chevron-down", rect.Right - 19, rect.Center.Y - 6, 12, t.TextDim);
        if (hover) ui.Tooltip(info != null ? "Click to select · double-click to locate in the Project panel" : "Click to select");

        // ---- double click: locate the referenced asset in the Project panel (Unity "ping"). Works while the
        // picker opened by the first click is still showing, so the field must not depend on !HasPopup here.
        bool overField = PointerOver(ui, rect);
        if (id == "smr_mesh" && rect.Contains(ui.Input.Mouse) && (ui.Input.LeftPressed || ui.Input.LeftDown || ui.Input.LeftReleased))
        if (overField && ui.Input.DoubleClick && info != null)
        {
            ui.ClosePopup();
            app.LocateAssetInProject(current);
            return;
        }
        if (!(overField && ui.Input.LeftPressed)) return;
        if (ui.PopupId == uid) { ui.ClosePopup(); return; }

        // ---- single click: picker dropdown
        // Mesh stays a model sub-asset; AnimationClips are standalone .anim assets extracted from models (Unity-style)
        bool wantSubAssets = acceptType is AssetType.Mesh;
        var candidates = db.AllAssets
            .Where(a => a.Type == acceptType && a.IsSubAsset == wantSubAssets)
            .OrderBy(a => a.IsSubAsset ? 1 : 0).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        float rowH = 40f, w = MathF.Max(rect.W + 40, 300); float maxH = 360f;
        string search = ""; float scroll = 0f;
        const float groupH = 20f, footerH = 20f;
        float RowsHeight(List<AssetInfo> filtered)
        {
            float h = (allowNone ? 1 : 0) * rowH;
            if (extraEntries != null)
            {
                string group = null;
                foreach (var e in extraEntries)
                {
                    if (search.Length > 0 && e.Label.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!string.IsNullOrEmpty(e.Group) && e.Group != group) { group = e.Group; h += groupH; }
                    h += rowH;
                }
            }
            return h + filtered.Count * rowH + 6f;
        }
        ui.OpenPopupAt(uid, rect.X, rect.Bottom + 3, w, MathF.Min(maxH, 44f + RowsHeight(candidates) + footerH), pr =>
        {
            var filtered = candidates.Where(a => search.Length == 0 || a.DisplayName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 || a.RelativePath.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            ui.SearchField("af_search_" + id, new RectF(pr.X + 8, pr.Y + 7, pr.W - 16, 28), ref search, "Search " + acceptType + " assets…");
            var listRect = new RectF(pr.X + 4, pr.Y + 40, pr.W - 8, pr.H - 44 - footerH);
            float contentH = RowsHeight(filtered);
            scroll = Math.Clamp(scroll, 0, MathF.Max(0, contentH - listRect.H));
            if (pr.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0) scroll = Math.Clamp(scroll - ui.Input.Scroll.Y * 46f, 0, MathF.Max(0, contentH - listRect.H));
            ui.Renderer.PushClip(listRect);
            float y = listRect.Y + 2 - scroll;

            void DrawRow(RectF row, string rowLabel, string sub, string icon, int tex, bool selected, Action pick, bool dim)
            {
                bool rh = row.Contains(ui.Input.Mouse) && pr.Contains(ui.Input.Mouse) && !IsPopupScrollbarHit(pr, ui, ui.Input.Mouse);
                if (rh) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 5f);
                else if (selected) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Selection, 5f);
                var tr2 = new RectF(row.X + 5, row.Y + 4, row.H - 8, row.H - 8);
                if (tex != 0) ui.Texture(tex, tr2, false, null, 4f); else ui.DrawIcon(icon, tr2.X + 4, tr2.Y + 4, tr2.W - 8, t.TextDim);
                float fa = ui.Fonts.Get(t.BaseFontSize - 1).LineHeight;
                ui.Label(rowLabel, row.X + row.H + 8, row.Y + 3, row.W - row.H - 70, dim ? t.TextDim : t.Text, t.BaseFontSize - 1);
                if (!string.IsNullOrEmpty(sub)) ui.Label(sub, row.X + row.H + 8, row.Y + 21, row.W - row.H - 16, t.TextDim, 11.5f);
                if (rh && ui.Input.LeftPressed) { ui.ClosePopup(); pick(); }
            }

            if (allowNone)
            {
                DrawRow(new RectF(listRect.X + 2, y, listRect.W - 8, rowH - 2), noneLabel, "", "close", 0, current.IsEmpty && labelOverride == null, () => onPick(AssetRef.None), true);
                y += rowH;
            }
            if (extraEntries != null)
            {
                string group = null;
                foreach (var e in extraEntries)
                {
                    if (search.Length > 0 && e.Label.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!string.IsNullOrEmpty(e.Group) && e.Group != group)
                    {
                        group = e.Group;
                        if (y + groupH >= listRect.Y && y <= listRect.Bottom) ui.Label(group, listRect.X + 10, y + 2, listRect.W - 20, t.TextDisabled, t.SmallFontSize, true);
                        y += groupH;
                    }
                    var row = new RectF(listRect.X + 2, y, listRect.W - 8, rowH - 2);
                    if (row.Bottom >= listRect.Y && row.Y <= listRect.Bottom) DrawRow(row, e.Label, "built-in", e.Icon, 0, e.Selected, e.OnPick, false);
                    y += rowH;
                }
            }
            foreach (var a in filtered)
            {
                var row = new RectF(listRect.X + 2, y, listRect.W - 8, rowH - 2);
                if (row.Bottom >= listRect.Y && row.Y <= listRect.Bottom)
                {
                    bool sel = current == new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null);
                    string sub = a.IsSubAsset ? a.ParentGuid[..Math.Min(8, a.ParentGuid.Length)] + "… / " + a.Type : a.RelativeFolder;
                    DrawRow(row, a.DisplayName, sub, IconForType(a.Type), app.Textures.Get(a.ThumbnailPath), sel, () => onPick(new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null)), false);
                }
                y += rowH;
            }
            if (filtered.Count == 0 && (extraEntries == null || extraEntries.Count == 0) && !allowNone) ui.Label("No matching assets", listRect.X + 12, listRect.Y + 14, 0, t.TextDim, 0);
            ui.Renderer.PopClip();
            if (contentH > listRect.H + 1)
            {
                float th = MathF.Max(26, listRect.H * listRect.H / contentH); float ty = listRect.Y + (listRect.H - th) * (scroll / MathF.Max(1, contentH - listRect.H));
                ui.Renderer.DrawRect(pr.Right - 6, ty, 3.5f, th, t.ScrollThumb, 1.75f);
            }
            ui.Label("Click to select · double-click the field to locate in the Project panel", pr.X + 10, pr.Bottom - footerH + 2, pr.W - 20, t.TextDisabled, 11f);
        }, true, rect.Y);
    }

    private static bool IsPopupScrollbarHit(RectF pr, UiContext ui, Vector2 mouse) => mouse.X > pr.Right - 10;

    public static string IconForType(AssetType type) => type switch
    {
        AssetType.Texture => "texture", AssetType.Model => "mesh", AssetType.Mesh => "mesh", AssetType.Material => "material", AssetType.ShaderGraph => "shader",
        AssetType.AnimatorController => "animator", AssetType.AnimationClip => "animator", AssetType.Scene => "scene", _ => "component"
    };

    /// <summary>
    /// Unity-style Vector3 row: label column, then three numeric fields that carry their coloured X / Y / Z letter
    /// inside the field box, optically centred on the row.
    /// </summary>
    public static Vector3 AxisVec3(UiContext ui, string id, float x, float y, float w, string label, Vector3 value, float speed, string format = "0.###", bool showLabel = true, float labelW = 96f)
    {
        var t = ui.Theme; float lw = showLabel ? labelW : 0f;
        if (showLabel) ui.Label(label, x, ui.TextCenterY(y + 13.5f), lw - 6, t.TextDim, 0);
        float cellsW = w - lw; float cellW = (cellsW - 8f) / 3f;
        Vector3 result = value; string[] names = { "X", "Y", "Z" };
        for (int a = 0; a < 3; a++)
        {
            float cx = x + lw + a * (cellW + 4f);
            var fr = new RectF(cx, y, cellW, 27);
            float v = a == 0 ? value.X : (a == 1 ? value.Y : value.Z);
            float nv = ui.DragFloat(id + "_" + names[a], fr, v, speed, -1e9f, 1e9f, format, true, names[a], AxisColor(a));
            if (MathF.Abs(nv - v) > 1e-9f) { if (a == 0) result.X = nv; else if (a == 1) result.Y = nv; else result.Z = nv; }
        }
        return result;
    }

    public static void KeyValue(UiContext ui, float x, float y, float w, string key, string value)
    {
        var t = ui.Theme; ui.Label(key, x, y + 2, 104, t.TextDim, t.SmallFontSize + 1); ui.Label(value, x + 104, y + 2, w - 104, t.Text, t.SmallFontSize + 1, false, true);
    }

    public static void CardBackground(UiContext ui, RectF r, Color4? bg = null, float radius = -1f)
    {
        var t = ui.Theme; float rad = radius < 0 ? t.CornerRadius : radius;
        ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, bg ?? t.PanelAlt, rad);
        ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, t.BorderSoft, 1f, rad);
    }
}
