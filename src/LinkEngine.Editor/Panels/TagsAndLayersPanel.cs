using LinkEngine.Core;
using LinkEngine.Scene;
using LinkEngine.UI;

namespace LinkEngine.Editor;

/// <summary>
/// Unity-style "Tags and Layers" project settings panel: add / delete tags and name or clear the 32 layer slots.
/// Changes are written to ProjectSettings/TagManager.json and applied to the open scene immediately
/// (deleting a tag resets its objects to Untagged, clearing a layer resets its objects to Default).
/// </summary>
public sealed class TagsAndLayersPanel
{
    private readonly EditorApplication _app;
    private float _scrollY;
    private string _newTag = "";
    private string _newLayer = "";
    private string _status = "";
    private readonly Dictionary<int, string> _layerBuffers = new();

    public TagsAndLayersPanel(EditorApplication app) { _app = app; }

    public void Draw(UiContext ui, RectF rect)
    {
        var app = _app; var st = app.State; var tags = st.Tags; var t = ui.Theme;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        ui.RegisterRect("panel.tags", rect);

        float pad = 14f;
        float x = rect.X + pad, w = rect.W - pad * 2;
        ui.Label("Tags and Layers", x, rect.Y + 10, w, t.Text, t.HeaderFontSize, true);
        ui.Label("Stored in ProjectSettings/TagManager.json · Untagged and the Default layer are built in and cannot be removed.",
            x, rect.Y + 10 + ui.Fonts.Get(t.HeaderFontSize).LineHeight + 2, w, t.TextDim, t.SmallFontSize);

        float top = rect.Y + 18 + ui.Fonts.Get(t.HeaderFontSize).LineHeight + ui.Fonts.Get(t.SmallFontSize).LineHeight + 8;
        var body = new RectF(rect.X, top, rect.W, MathF.Max(40, rect.Bottom - top - 26));
        const float rowH = 26f;
        float tagsH = tags.Tags.Count * rowH + 74f;
        float layersH = TagManager.LayerCount * rowH + 74f;
        float contentH = MathF.Max(tagsH, layersH) + 12f;
        ui.PushScroll("tags_scroll", body, contentH, ref _scrollY);

        float colGap = 18f;
        float leftW = Math.Clamp(w * 0.36f, 150f, 280f);
        float rightW = w - leftW - colGap;
        float lx = x, rx = x + leftW + colGap;
        float y = body.Y + 6 - _scrollY;

        // ------------------------------------------------------------ tags
        ui.Label("TAGS", lx, y, leftW, t.TextDim, t.SmallFontSize, true);
        ui.Renderer.DrawRect(lx, y + 20, leftW, 1, t.Border);
        float ty = y + 28;
        for (int i = 0; i < tags.Tags.Count; i++)
        {
            string tag = tags.Tags[i];
            var row = new RectF(lx, ty, leftW, rowH - 2);
            bool builtin = tags.IsBuiltinTag(tag);
            bool hover = InspectorWidgets.PointerOver(ui, row) && !ui.HasPopup;
            if (hover) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 4f);
            ui.DrawIcon("tag", row.X + 4, row.Center.Y - 7, 14, builtin ? t.TextDisabled : t.Accent);
            ui.Label(tag, row.X + 24, row.Center.Y - ui.Fonts.Get(t.BaseFontSize).LineHeight * 0.5f, row.W - 52, builtin ? t.TextDim : t.Text, 0);
            if (builtin) ui.Label("built-in", row.Right - 62, row.Center.Y - ui.Fonts.Get(t.SmallFontSize).LineHeight * 0.5f, 58, t.TextDisabled, t.SmallFontSize, false, false, 2);
            else if (ui.IconButton("tag_del_" + tag, new RectF(row.Right - 24, row.Center.Y - 10, 20, 20), "trash", false, true, t.TextDim, 13, "Delete tag '" + tag + "'"))
            {
                if (tags.RemoveTag(tag, st.Scene)) { st.Scene?.NotifyHierarchyChanged(); _status = $"Deleted tag '{tag}'"; }
            }
            ty += rowH;
        }
        ty += 6;
        var tagField = new RectF(lx, ty, leftW - 62, 26);
        _newTag = ui.TextInput("tag_new", tagField, _newTag, "New tag name", false, true, null, s => AddTag(s));
        if (ui.Button("tag_add", new RectF(tagField.Right + 6, ty, 56, 26), "Add", "plus", true)) AddTag(_newTag);

        // ------------------------------------------------------------ layers
        ui.Label("LAYERS", rx, y, rightW, t.TextDim, t.SmallFontSize, true);
        ui.Renderer.DrawRect(rx, y + 20, rightW, 1, t.Border);
        float ly = y + 28;
        for (int i = 0; i < TagManager.LayerCount; i++)
        {
            string current = tags.LayerName(i);
            if (!_layerBuffers.TryGetValue(i, out string buffer)) buffer = current;
            var row = new RectF(rx, ly, rightW, rowH - 2);
            bool builtin = TagManager.IsBuiltinLayer(i);
            bool named = !string.IsNullOrEmpty(current);
            ui.Label(i.ToString(), row.X + 2, row.Center.Y - ui.Fonts.Get(t.SmallFontSize).LineHeight * 0.5f, 26, t.TextDisabled, t.SmallFontSize, false, true, 2);
            var field = new RectF(row.X + 34, row.Y + 1, row.W - 34 - 28, row.H - 2);
            string value = ui.TextInput("layer_name_" + i, field, buffer, "unnamed", false, !builtin, null, s => CommitLayer(i, s));
            if (value != buffer) _layerBuffers[i] = value;
            if (builtin) ui.Label("built-in", row.Right - 66, row.Center.Y - ui.Fonts.Get(t.SmallFontSize).LineHeight * 0.5f, 62, t.TextDisabled, t.SmallFontSize, false, false, 2);
            else if (named && ui.IconButton("layer_clear_" + i, new RectF(row.Right - 24, row.Center.Y - 10, 20, 20), "trash", false, true, t.TextDim, 13, "Clear layer " + i))
            {
                if (tags.ClearLayer(i, st.Scene)) { st.Scene?.NotifyHierarchyChanged(); _layerBuffers[i] = ""; _status = $"Cleared layer {i}"; }
            }
            ly += rowH;
        }
        ly += 6;
        var layerField = new RectF(rx, ly, rightW - 62, 26);
        _newLayer = ui.TextInput("layer_new", layerField, _newLayer, "Name for the next free layer slot", false, true, null, s => AddLayer(s));
        if (ui.Button("layer_add", new RectF(layerField.Right + 6, ly, 56, 26), "Add", "plus", true)) AddLayer(_newLayer);

        ui.PopScroll(ref _scrollY);

        // ------------------------------------------------------------ status bar
        var foot = new RectF(rect.X, rect.Bottom - 24, rect.W, 24);
        ui.Renderer.DrawRect(foot.X, foot.Y, foot.W, foot.H, t.PanelAlt);
        ui.Renderer.DrawRect(foot.X, foot.Y, foot.W, 1, t.Border);
        string info = _status.Length > 0 ? _status : $"{tags.Tags.Count} tag(s) · {CountNamed(tags)} named layer(s) of {TagManager.LayerCount}";
        ui.Label(info, foot.X + 10, foot.Y + (foot.H - ui.Fonts.Get(t.SmallFontSize).LineHeight) * 0.5f, foot.W - 20, t.TextDim, t.SmallFontSize);
    }

    private static int CountNamed(TagManager tags)
    {
        int n = 0; foreach (var _ in tags.NamedLayers()) n++; return n;
    }

    private void AddTag(string name)
    {
        var st = _app.State;
        if (string.IsNullOrWhiteSpace(name)) { _status = "Enter a tag name first"; return; }
        if (st.Tags.AddTag(name.Trim())) { _status = $"Added tag '{name.Trim()}'"; _newTag = ""; }
        else _status = $"Tag '{name.Trim()}' already exists";
    }

    private void CommitLayer(int index, string name)
    {
        var st = _app.State;
        if (TagManager.IsBuiltinLayer(index)) return;
        string trimmed = (name ?? "").Trim();
        if (st.Tags.SetLayerName(index, trimmed)) { _layerBuffers[index] = trimmed; _status = trimmed.Length == 0 ? $"Cleared layer {index}" : $"Layer {index} = '{trimmed}'"; }
        else { _layerBuffers[index] = st.Tags.LayerName(index); _status = $"Layer name '{trimmed}' is already used"; }
        if (st.Scene != null) st.Scene.NotifyHierarchyChanged();
    }

    private void AddLayer(string name)
    {
        var st = _app.State;
        if (string.IsNullOrWhiteSpace(name)) { _status = "Enter a layer name first"; return; }
        int slot = st.Tags.FirstFreeLayer();
        if (slot < 0) { _status = "All 32 layer slots are named"; return; }
        if (st.Tags.SetLayerName(slot, name.Trim())) { _layerBuffers[slot] = name.Trim(); _status = $"Layer {slot} = '{name.Trim()}'"; _newLayer = ""; }
        else _status = $"Layer name '{name.Trim()}' is already used";
    }
}
