using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>Trellis "Tags and Layers" panel: tag registry and the 32 layer slots, persisted to ProjectSettings/TagManager.json.</summary>
public sealed class TagsPanel : EditorPanel
{
    private readonly ScrollView _scroll;
    private readonly Body _body;
    private readonly TextField _newTagField, _newLayerField;
    private readonly Button _addTagButton, _addLayerButton;
    private readonly TextField[] _layerFields = new TextField[TagManager.LayerCount];
    private string _newTag = "", _newLayer = "", _status = "";
    private float _scrollY;
    private UiRect _size, _bodySize;
    private readonly List<(int tagIndex, UiRect local)> _tagDeleteHits = new();
    private readonly List<(int layerIndex, UiRect local)> _layerClearHits = new();
    private const float RowH = 26f, Pad = 14f;

    private sealed class Body : SlotWidget
    {
        private readonly TagsPanel _p;
        public float ContentHeight;
        public Body(TagsPanel p) { _p = p; ClipChildren = false; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, _p.ComputeContentHeight());
        protected override void ArrangeCore(UiRect rect) { _p.BodyLayout(this, rect); ArrangeSlotChildren(rect); }
        protected override void OnPaint(UiPainter p) => _p.BodyPaint(this, p);
    }

    public TagsPanel(EditorApplication app) : base(app)
    {
        Name = "panel.tags";
        _body = new Body(this) { Name = "tags.body" };
        _scroll = new ScrollView(_body) { Name = "tags_scroll" };
        _scroll.ScrollChanged = v => _scrollY = v;
        Add(_scroll);
        _newTagField = new TextField { Name = "tag_new", Placeholder = "New tag name" }; _newTagField.Submitted = AddTag;
        _addTagButton = new Button("Add", () => AddTag(_newTag), ButtonVariant.Primary, "plus") { Name = "tag_add" };
        _newLayerField = new TextField { Name = "layer_new", Placeholder = "Next free layer slot" }; _newLayerField.Submitted = AddLayer;
        _addLayerButton = new Button("Add", () => AddLayer(_newLayer), ButtonVariant.Primary, "plus") { Name = "layer_add" };
        _body.AddRange(_newTagField, _addTagButton, _newLayerField, _addLayerButton);
        for (int i = 0; i < _layerFields.Length; i++)
        {
            int idx = i; bool builtin = TagManager.IsBuiltinLayer(i);
            var f = new TextField { Name = "layer_name_" + i, Placeholder = builtin ? "" : "unnamed", IsEnabled = !builtin };
            f.Submitted = s => CommitLayer(idx, s);
            f.Changed = s => { if (!builtin) { } };
            _layerFields[i] = f; _body.Add(f);
        }
    }

    protected override void OnLayout(UiRect s) { _size = s; Place(_scroll, 0, BodyTop, s.W, BodyH); }
    public void SyncScroll() => _scroll.ScrollY = _scrollY;

    private float HeaderH => LH(T.HeaderFontSize);
    private float SmallH => LH(T.SmallFontSize);
    private float BodyTop => 18f + HeaderH + SmallH + 8f;
    private float BodyH => MathF.Max(40f, _size.H - BodyTop - 26f);

    private float LeftW => Math.Clamp((_size.W - Pad * 2f) * 0.36f, 150f, 280f);
    private float ColGap => 18f;
    private float LX => Pad;
    private float RX => Pad + LeftW + ColGap;
    private float RightW => MathF.Max(60f, _size.W - Pad - RX);

    private float ComputeContentHeight()
    {
        float tagsH = St.Tags.Tags.Count * RowH + 74f;
        float layersH = TagManager.LayerCount * RowH + 74f;
        return MathF.Max(tagsH, layersH) + 12f;
    }

    private void BodyLayout(Body body, UiRect rect)
    {
        _bodySize = new UiRect(0, 0, rect.W, rect.H);
        var st = St; var tags = st.Tags; var t = T;
        const float rowH = RowH;
        _tagDeleteHits.Clear(); _layerClearHits.Clear();
        float leftW = LeftW, lx = LX, rx = RX, rightW = RightW;
        // tags column
        float ty = 6f + 28f;
        for (int i = 0; i < tags.Tags.Count; i++)
        {
            string tag = tags.Tags[i]; bool builtin = tags.IsBuiltinTag(tag);
            if (!builtin) { _tagDeleteHits.Add((i, new UiRect(lx + leftW - 24f, ty + (rowH - 2f) * 0.5f - 10f, 20f, 20f))); }
            ty += rowH;
        }
        ty += 6f;
        body.Place(_newTagField, lx, ty, leftW - 62f, 26f);
        body.Place(_addTagButton, lx + leftW - 56f, ty, 56f, 26f);
        // layers column
        float ly = 6f + 28f;
        for (int i = 0; i < TagManager.LayerCount; i++)
        {
            string current = tags.LayerName(i);
            bool builtin = TagManager.IsBuiltinLayer(i);
            var f = _layerFields[i];
            if (!f.IsFocused) f.Text = current;
            body.Place(f, rx + 34f, ly + 1f, rightW - 34f - 28f, rowH - 2f);
            if (builtin) f.IsEnabled = false; else f.IsEnabled = true;
            if (!builtin && !string.IsNullOrEmpty(current)) _layerClearHits.Add((i, new UiRect(rx + rightW - 24f, ly + (rowH - 2f) * 0.5f - 10f, 20f, 20f)));
            ly += rowH;
        }
        ly += 6f;
        body.Place(_newLayerField, rx, ly, rightW - 62f, 26f);
        body.Place(_addLayerButton, rx + rightW - 56f, ly, 56f, 26f);
    }

    private void BodyPaint(Body body, UiPainter p)
    {
        var st = St; var tags = St.Tags; var t = T;
        float ox = body.Bounds.X, oy = body.Bounds.Y;
        float leftW = LeftW, lx = LX, rx = RX, rightW = RightW;
        float small = t.SmallFontSize, baseFs = t.BaseFontSize;
        // column headers
        Text(p, "TAGS", ox + lx, oy + 6f, leftW, t.TextDim, small, true);
        p.FillRect(new UiRect(ox + lx, oy + 26f, leftW, 1f), t.Border);
        Text(p, "LAYERS", ox + rx, oy + 6f, rightW, t.TextDim, small, true);
        p.FillRect(new UiRect(ox + rx, oy + 26f, rightW, 1f), t.Border);
        // tag rows
        float ty = 6f + 28f; var lm = LocalMouse - new Vector2(ox, oy);
        for (int i = 0; i < tags.Tags.Count; i++)
        {
            string tag = tags.Tags[i]; bool builtin = tags.IsBuiltinTag(tag);
            var row = new UiRect(lx, ty, leftW, RowH - 2f);
            if (row.Contains(lm) && !Ui.HasBlockingOverlay) p.FillRect(new UiRect(ox + row.X, oy + row.Y, row.W, row.H), t.Hover, 4f);
            p.DrawIcon("tag", ox + lx + 4f, oy + ty + (RowH - 2f) * 0.5f - 7f, 14f, builtin ? t.TextDisabled : t.Accent);
            p.Label(tag, ox + lx + 24f, CY(oy + ty + (RowH - 2f) * 0.5f, baseFs), leftW - 52f, builtin ? t.TextDim : t.Text, baseFs);
            if (builtin) p.Label("built-in", ox + lx + leftW - 62f, CY(oy + ty + (RowH - 2f) * 0.5f, small), 58f, t.TextDisabled, small, false, false, 2);
            else
            {
                var dr = new UiRect(ox + lx + leftW - 24f, oy + ty + (RowH - 2f) * 0.5f - 10f, 20f, 20f);
                bool hov = dr.Contains(Ui.PointerPosition);
                p.DrawIcon("trash", dr.X + 3.5f, dr.Y + 3.5f, 13f, hov ? t.Text : t.TextDim);
                PublishRegion("tag_del_" + tag, dr);
                PublishRegion("tag_row." + i, new UiRect(ox + lx, oy + ty, leftW, RowH - 2f));
            }
            ty += RowH;
        }
        // layer rows: index + clear + builtin label
        float ly = 6f + 28f;
        for (int i = 0; i < TagManager.LayerCount; i++)
        {
            string current = tags.LayerName(i); bool builtin = TagManager.IsBuiltinLayer(i);
            var row = new UiRect(rx, ly, rightW, RowH - 2f);
            if (row.Contains(lm) && !Ui.HasBlockingOverlay) p.FillRect(new UiRect(ox + row.X, oy + row.Y, row.W, row.H), t.Hover, 4f);
            p.Label(i.ToString(), ox + rx + 2f, CY(oy + ly + (RowH - 2f) * 0.5f, small), 26f, t.TextDisabled, small, false, true, 2);
            if (builtin) p.Label("built-in", ox + rx + rightW - 66f, CY(oy + ly + (RowH - 2f) * 0.5f, small), 62f, t.TextDisabled, small, false, false, 2);
            else if (!string.IsNullOrEmpty(current))
            {
                var cr = new UiRect(ox + rx + rightW - 24f, oy + ly + (RowH - 2f) * 0.5f - 10f, 20f, 20f);
                bool hov = cr.Contains(Ui.PointerPosition);
                p.DrawIcon("trash", cr.X + 3.5f, cr.Y + 3.5f, 13f, hov ? t.Text : t.TextDim);
            }
            ly += RowH;
        }
        // publish per-row regions for automation
        if (!string.IsNullOrEmpty(body.Name)) body.PublishRegion("tags.body", body.Bounds);
    }

    protected override void OnPaintPanel(UiPainter p)
    {
        var t = T; float W = _size.W, H = _size.H, pad = Pad;
        float w = W - pad * 2f;
        Text(p, "Tags and Layers", Bounds.X + pad, Bounds.Y + 10f, w, t.Text, t.HeaderFontSize, true);
        Text(p, "Stored in ProjectSettings/TagManager.json · Untagged and the Default layer are built in and cannot be removed.", Bounds.X + pad, Bounds.Y + 10f + HeaderH + 2f, w, t.TextDim, t.SmallFontSize);
        // footer status strip
        var tags = St.Tags; var foot = new UiRect(Bounds.X, Bounds.Y + H - 24f, W, 24f);
        p.FillRect(foot, t.PanelAlt);
        p.FillRect(new UiRect(foot.X, foot.Y, foot.W, 1f), t.Border);
        string info = _status.Length > 0 ? _status : $"{tags.Tags.Count} tag(s) · {CountNamed(tags)} named layer(s) of {TagManager.LayerCount}";
        p.Label(info, foot.X + 10f, CY(foot.Center.Y, t.SmallFontSize), MathF.Max(40f, W - 20f), t.TextDim, t.SmallFontSize);
        PublishRegion("tags.footer", foot);
    }

    private static int CountNamed(TagManager tags) { int n = 0; foreach (var _ in tags.NamedLayers()) n++; return n; }

    public override void OnClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        // translate the click into body content coordinates (the scroll view scrolls the body)
        var bodyLocal = e.Position - new Vector2(_body.Bounds.X, _body.Bounds.Y);
        foreach (var (idx, rect) in _tagDeleteHits)
        {
            if (!rect.Contains(bodyLocal)) continue;
            var tags = St.Tags; if (idx >= 0 && idx < tags.Tags.Count)
            {
                string name = tags.Tags[idx];
                if (tags.RemoveTag(name, St.Scene)) { St.Scene?.NotifyHierarchyChanged(); _status = $"Deleted tag '{name}'"; InvalidateLayout(); }
            }
            e.Handle(); return;
        }
        foreach (var (idx, rect) in _layerClearHits)
        {
            if (!rect.Contains(bodyLocal)) continue;
            if (St.Tags.ClearLayer(idx, St.Scene)) { St.Scene?.NotifyHierarchyChanged(); _layerFields[idx].Text = ""; _status = $"Cleared layer {idx}"; }
            e.Handle(); return;
        }
        if (_scroll.Bounds.Contains(e.Position) && _size.W > 0 && e.Position.Y - Bounds.Y > BodyTop + BodyH) e.Handle();
    }

    private void AddTag(string name)
    {
        var st = St;
        name = (name ?? "").Trim();
        if (name.Length == 0) { _status = "Enter a tag name first"; return; }
        if (st.Tags.AddTag(name)) { _status = $"Added tag '{name}'"; _newTag = ""; _newTagField.Text = ""; InvalidateLayout(); }
        else _status = $"Tag '{name}' already exists";
    }

    private void CommitLayer(int index, string name)
    {
        var st = St;
        if (TagManager.IsBuiltinLayer(index)) return;
        string trimmed = (name ?? "").Trim();
        if (st.Tags.SetLayerName(index, trimmed)) { _status = trimmed.Length == 0 ? $"Cleared layer {index}" : $"Layer {index} = '{trimmed}'"; }
        else { _layerFields[index].Text = st.Tags.LayerName(index); _status = $"Layer name '{trimmed}' is already used"; }
        if (st.Scene != null) st.Scene.NotifyHierarchyChanged();
    }

    private void AddLayer(string name)
    {
        var st = St;
        name = (name ?? "").Trim();
        if (name.Length == 0) { _status = "Enter a layer name first"; return; }
        int slot = st.Tags.FirstFreeLayer();
        if (slot < 0) { _status = "All 32 layer slots are named"; return; }
        if (st.Tags.SetLayerName(slot, name)) { _status = $"Layer {slot} = '{name}'"; _newLayer = ""; _newLayerField.Text = ""; if (slot < _layerFields.Length && !_layerFields[slot].IsFocused) _layerFields[slot].Text = name; }
        else _status = $"Layer name '{name}' is already used";
    }
}
