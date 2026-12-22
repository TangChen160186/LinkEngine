using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>Paper "Tags and Layers" panel: tag registry and the 32 layer slots, persisted to ProjectSettings/TagManager.json.</summary>
public sealed class PaperTagsPanel
{
    private readonly EditorApplication _app;
    private float _scrollY;
    private string _newTag = "";
    private string _newLayer = "";
    private string _status = "";
    private readonly Dictionary<int, string> _layerBuffers = new();
    private RectF _rect;

    public PaperTagsPanel(EditorApplication app) { _app = app; }

    public void Build(PaperUi ui)
    {
        var app = _app; var st = app.State; var tags = st.Tags; var t = ui.Theme;
        var root = ui.Box("panel.tags").Name("panel.tags").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) return;
            const float pad = 14f;
            float x = pad, w = W - pad * 2f;
            float headerH = ui.FontLineHeight(t.HeaderFontSize);
            float smallH = ui.FontLineHeight(t.SmallFontSize);
            ui.TextAt("tags.title", "Tags and Layers", x, 10, w, t.Text, t.HeaderFontSize, true);
            ui.TextAt("tags.subtitle", "Stored in ProjectSettings/TagManager.json · Untagged and the Default layer are built in and cannot be removed.", x, 10 + headerH + 2, w, t.TextDim, t.SmallFontSize);
            float top = 18 + headerH + smallH + 8;
            float bodyH = MathF.Max(40, H - top - 26);

            const float rowH = 26f;
            float tagsH = tags.Tags.Count * rowH + 74f;
            float layersH = TagManager.LayerCount * rowH + 74f;
            float contentH = MathF.Max(tagsH, layersH) + 12f;
            float colGap = 18f;
            float leftW = Math.Clamp(w * 0.36f, 150f, 280f);
            float rightW = w - leftW - colGap;
            float lx = 0f, rx = leftW + colGap;

            var body = ui.Column("tags_scroll").Name("tags_scroll").Position(0, top).Size(W, bodyH).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
            using (body.Enter())
            {
                ui.Box("tags.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                float y = 6f;
                // ------------------------------------------------------------ tags
                ui.TextAt("tags.col.tags", "TAGS", lx, y, leftW, t.TextDim, t.SmallFontSize, true);
                ui.Box("tags.rule.tags").Position(lx, y + 20).Size(leftW, 1).BackgroundColor(t.Border).IsNotInteractable();
                float ty = y + 28f;
                for (int i = 0; i < tags.Tags.Count; i++)
                {
                    string tag = tags.Tags[i];
                    bool builtin = tags.IsBuiltinTag(tag);
                    float rowW = leftW, rowHt = rowH - 2f;
                    var row = ui.Box("tag.row", i).Position(lx, ty).Size(rowW, rowHt).Rounded(4f).BackgroundColor(UiColor.Transparent)
                        .Hovered.BackgroundColor(t.Hover).End();
                    using (row.Enter())
                    {
                        ui.IconAt("ic", "tag", 4f, rowHt * 0.5f - 7f, 14f, builtin ? t.TextDisabled : t.Accent);
                        ui.TextAt("name", tag, 24f, rowHt * 0.5f - ui.FontLineHeight(t.BaseFontSize) * 0.5f, rowW - 52f, builtin ? t.TextDim : t.Text);
                        if (builtin) ui.TextAt("builtin", "built-in", rowW - 62f, rowHt * 0.5f - ui.FontLineHeight(t.SmallFontSize) * 0.5f, 58f, t.TextDisabled, t.SmallFontSize, false, false, 2);
                        else
                        {
                            string tname = tag;
                            Eui.IconButtonAt(ui, "tag_del_" + tag, new RectF(rowW - 24f, rowHt * 0.5f - 10f, 20f, 20f), "trash", () =>
                            {
                                if (tags.RemoveTag(tname, st.Scene)) { st.Scene?.NotifyHierarchyChanged(); _status = $"Deleted tag '{tname}'"; }
                            }, false, true, t.TextDim, 13f, "Delete tag '" + tag + "'");
                        }
                    }
                    ty += rowH;
                }
                ty += 6f;
                ui.TextField("tag_new", () => _newTag, v => _newTag = v, "New tag name", true, false, 0f, s => AddTag(s)).Position(lx, ty).Size(leftW - 62f, 26f);
                Eui.ButtonAt(ui, "tag_add", new RectF(lx + leftW - 56f, ty, 56f, 26f), "Add", () => AddTag(_newTag), ButtonVariant.Primary, "plus");

                // ------------------------------------------------------------ layers
                ui.TextAt("tags.col.layers", "LAYERS", rx, y, rightW, t.TextDim, t.SmallFontSize, true);
                ui.Box("tags.rule.layers").Position(rx, y + 20).Size(rightW, 1).BackgroundColor(t.Border).IsNotInteractable();
                float ly = y + 28f;
                for (int i = 0; i < TagManager.LayerCount; i++)
                {
                    int idx = i;
                    string current = tags.LayerName(i);
                    if (!_layerBuffers.TryGetValue(i, out string buffer)) { buffer = current; _layerBuffers[i] = buffer; }
                    bool builtin = TagManager.IsBuiltinLayer(i);
                    bool named = !string.IsNullOrEmpty(current);
                    float rowW = rightW, rowHt = rowH - 2f;
                    var row = ui.Box("layer.row", i).Position(rx, ly).Size(rowW, rowHt).Rounded(4f).BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover).End();
                    using (row.Enter())
                    {
                        ui.TextAt("idx", i.ToString(), 2f, rowHt * 0.5f - ui.FontLineHeight(t.SmallFontSize) * 0.5f, 26f, t.TextDisabled, t.SmallFontSize, false, true, 2);
                        ui.TextField("layer_name_" + i, () => _layerBuffers.TryGetValue(idx, out var b) ? b : "", v => _layerBuffers[idx] = v,
                            "unnamed", !builtin, false, 0f, s => CommitLayer(idx, s)).Position(34f, 1f).Size(rowW - 34f - 28f, rowHt - 2f);
                        if (builtin) ui.TextAt("builtin", "built-in", rowW - 66f, rowHt * 0.5f - ui.FontLineHeight(t.SmallFontSize) * 0.5f, 62f, t.TextDisabled, t.SmallFontSize, false, false, 2);
                        else if (named)
                        {
                            Eui.IconButtonAt(ui, "layer_clear_" + i, new RectF(rowW - 24f, rowHt * 0.5f - 10f, 20f, 20f), "trash", () =>
                            {
                                if (tags.ClearLayer(idx, st.Scene)) { st.Scene?.NotifyHierarchyChanged(); _layerBuffers[idx] = ""; _status = $"Cleared layer {idx}"; }
                            }, false, true, t.TextDim, 13f, "Clear layer " + i);
                        }
                    }
                    ly += rowH;
                }
                ly += 6f;
                ui.TextField("layer_new", () => _newLayer, v => _newLayer = v, "Name for the next free layer slot", true, false, 0f, s => AddLayer(s)).Position(rx, ly).Size(rightW - 62f, 26f);
                Eui.ButtonAt(ui, "layer_add", new RectF(rx + rightW - 56f, ly, 56f, 26f), "Add", () => AddLayer(_newLayer), ButtonVariant.Primary, "plus");
            }

            // status strip
            var foot = ui.Box("tags.footer").Position(0, H - 24f).Size(W, 24f).BackgroundColor(t.PanelAlt)
                .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, r.W, 1, t.Border));
            using (foot.Enter())
            {
                string info = _status.Length > 0 ? _status : $"{tags.Tags.Count} tag(s) · {CountNamed(tags)} named layer(s) of {TagManager.LayerCount}";
                ui.Box("tags.status").Position(10, 0).Width(MathF.Max(40f, W - 20f)).Height(24f).Text(info).FontSize(t.SmallFontSize).TextColor(t.TextDim).TextTruncate().Alignment(UiTextAlignment.CenterLeft).IsNotInteractable();
            }
        }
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
