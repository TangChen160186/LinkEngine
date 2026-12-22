using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

// Styles, layout integration, scrolling and per-frame bookkeeping.
public sealed partial class PaperUi
{
    private readonly List<int> _pruneScratch = new();

    private UiElementPersist Persist(int id)
    {
        if (!_persist.TryGetValue(id, out var p)) { p = new UiElementPersist(); _persist[id] = p; }
        return p;
    }

    // ================================================================ styles
    private void UpdateStyles(float dt)
    {
        foreach (var e in _elements)
        {
            if (!_styles.TryGetValue(e.Id, out var st)) { st = new UiElementStyle(); _styles[e.Id] = st; }
            st.Apply(e.Decl, dt, Theme.BaseFontSize, Theme.Text);
            e.Style = st;
        }
    }

    // ================================================================ layout
    private void BuildLayout()
    {
        var rootNode = CreateLayoutNode(0);
        UiLayoutTree.Layout(rootNode, Width, Height);
        CopyLayout(0);
    }

    private UiLayoutNode CreateLayoutNode(int index)
    {
        var e = _elements[index];
        var node = new UiLayoutNode(e.Layout, index);
        e.LayoutNode = node;
        if (e.ContentSizer != null) node.ContentSizer = e.ContentSizer;
        else if (!string.IsNullOrEmpty(e.Text)) node.ContentSizer = MakeTextSizer(e);
        else if (!string.IsNullOrEmpty(e.IconName))
        {
            float s = e.IconSize > 0f ? e.IconSize : 16f;
            node.ContentSizer = (_, _) => (s, s);
        }
        for (int i = 0; i < e.Children.Count; i++) node.Add(CreateLayoutNode(e.Children[i]));
        return node;
    }

    private Func<float, float, (float, float)?> MakeTextSizer(UiElementData e)
    {
        string text = e.Text;
        return (aw, ah) =>
        {
            var st = e.Style;
            if (st == null) return (0f, 0f);
            int wrapKey = 0;
            if (st.TextWrap && aw > 0f && !float.IsInfinity(aw) && aw < 1e8f) wrapKey = (int)MathF.Round(aw * 4f);
            var key = (text, st.FontSize, st.Bold, st.Mono, wrapKey);
            if (_textSizeCache.TryGetValue(key, out var cached)) return cached;
            var font = Fonts.Get(MathF.Max(1f, st.FontSize), st.Bold, st.Mono);
            var layout = UiTextLayoutEngine.Layout(font, text, wrapKey > 0 ? aw : 0f, st.TextWrap);
            var size = (layout.Width, layout.Height);
            _textSizeCache[key] = size;
            return size;
        };
    }

    private void CopyLayout(int index)
    {
        var e = _elements[index];
        var n = e.LayoutNode;
        e.Rect = n.Rect; e.ContentRect = n.ContentRect; e.LaidOut = true;
        for (int i = 0; i < e.Children.Count; i++) CopyLayout(e.Children[i]);
    }

    // ================================================================ scrolling
    private void ApplyScrollOffsets()
    {
        foreach (var e in _elements)
        {
            if (!e.Scrollable) continue;
            float padBottom = MathF.Max(0f, e.Rect.Bottom - e.ContentRect.Bottom);
            float extent = MathF.Max(0f, (e.LayoutNode?.ContentHeight ?? 0f) + padBottom);
            e.ContentExtent = extent;
            float maxScroll = MathF.Max(0f, extent - e.Rect.H);
            e.MaxScroll = maxScroll;
            float s = e.ScrollGet != null ? e.ScrollGet() : GetElementStorage(e.Id, "__scroll", 0f);
            if (float.IsNaN(s) || float.IsInfinity(s)) s = 0f;
            s = Math.Clamp(s, 0f, maxScroll);
            if (e.ScrollSet != null) e.ScrollSet(s);
            else SetElementStorage(e.Id, "__scroll", s);
            e.ScrollOffset = s;
            if (s > 0.001f) ShiftSubtree(e, -s);
        }
    }

    private void ShiftSubtree(UiElementData e, float dy)
    {
        foreach (int ci in e.Children)
        {
            var c = _elements[ci];
            c.Rect = c.Rect.Offset(0f, dy);
            c.ContentRect = c.ContentRect.Offset(0f, dy);
            ShiftSubtree(c, dy);
        }
    }

    /// <summary>Current vertical scroll offset of a <see cref="UiBuilder.Scrollable(float)"/> container.</summary>
    public float GetScrollOffset(int elementId) => GetElementStorage(elementId, "__scroll", 0f);

    /// <summary>
    /// Publishes a named rectangle for the current frame (for custom <c>Draw</c>-callback canvases that place items
    /// dynamically, e.g. gizmo handles / projected icons); resolvable through <see cref="Find(string)"/> like element names.
    /// </summary>
    public void PublishNamedRect(string name, UiRect bounds)
    {
        if (!string.IsNullOrEmpty(name)) _named[name] = new PaperElement(0, name, bounds);
    }

    // ================================================================ publish: layers, clips, rects, post-layout
    private void PublishRectsAndClips()
    {
        _paintOrder.Clear();
        ComputeEffective(0, 0, 1f);
        // stable sort by effective layer so parents paint before children within a layer and higher layers paint later
        if (_paintOrder.Count > 1)
        {
            var sorted = _paintOrder.OrderBy(i => _elements[i].EffectiveLayer).ToArray();
            _paintOrder.Clear(); _paintOrder.AddRange(sorted);
        }

        _named.Clear();
        // auto names (string ids) first: first element wins; explicit Name overrides resolve afterwards
        foreach (var e in _elements)
        {
            if (e.Index == 0) continue;
            var p = Persist(e.Id);
            p.LastRect = e.Rect; p.HasLastRect = true;
            if (!string.IsNullOrEmpty(e.StringId) && !_named.ContainsKey(e.StringId)) _named[e.StringId] = new PaperElement(e.Id, e.StringId, e.Rect);
        }
        foreach (var e in _elements)
        {
            if (e.Index != 0 && !string.IsNullOrEmpty(e.Name)) _named[e.Name] = new PaperElement(e.Id, e.Name, e.Rect);
        }

        ComputeClips(0, new UiRect(0f, 0f, Width, Height));

        // final text layouts (wrap against the settled content width)
        foreach (var e in _elements)
        {
            if (string.IsNullOrEmpty(e.Text) || e.Style == null) { e.TextLayout = null; continue; }
            var st = e.Style;
            var font = Fonts.Get(MathF.Max(1f, st.FontSize), st.Bold, st.Mono);
            e.TextLayout = UiTextLayoutEngine.Layout(font, e.Text, st.TextWrap ? e.ContentRect.W : 0f, st.TextWrap);
        }

        foreach (var e in _elements) e.OnPostLayout?.Invoke(e.Rect);
    }

    private void ComputeEffective(int index, int parentLayer, float parentOpacity)
    {
        var e = _elements[index];
        e.ParentOpacity = parentOpacity;
        e.EffectiveLayer = Math.Max(parentLayer, e.Layer);
        float own = e.Style != null ? Math.Clamp(e.Style.Opacity, 0f, 1f) : 1f;
        e.EffectiveOpacity = parentOpacity * own;
        _paintOrder.Add(index);
        for (int i = 0; i < e.Children.Count; i++) ComputeEffective(e.Children[i], e.EffectiveLayer, e.EffectiveOpacity);
    }

    private void ComputeClips(int index, UiRect clip)
    {
        var e = _elements[index];
        e.ClipRect = clip;
        UiRect childClip = (e.ClipChildren || e.Scrollable) ? clip.Clip(e.Rect) : clip;
        for (int i = 0; i < e.Children.Count; i++) ComputeClips(e.Children[i], childClip);
    }

    // ================================================================ cleanup
    private void CleanupFrame()
    {
        // active/focus/drag targets that disappeared this frame are dropped
        if (_activeId != 0 && !_indexById.ContainsKey(_activeId)) { _activeId = 0; _draggingId = 0; }
        if (_draggingId != 0 && !_indexById.ContainsKey(_draggingId)) _draggingId = 0;
        if (_focusedId != 0 && !_indexById.ContainsKey(_focusedId)) { _focusedId = 0; _focusWithinIds.Clear(); }

        _pruneScratch.Clear();
        foreach (var kv in _styles) if (!_createdIds.Contains(kv.Key)) _pruneScratch.Add(kv.Key);
        for (int i = 0; i < _pruneScratch.Count; i++) _styles.Remove(_pruneScratch[i]);

        _pruneScratch.Clear();
        foreach (var kv in _persist) if (!_createdIds.Contains(kv.Key)) _pruneScratch.Add(kv.Key);
        for (int i = 0; i < _pruneScratch.Count; i++) _persist.Remove(_pruneScratch[i]);

        if (_anims.Count > 0)
        {
            _pruneScratch.Clear();
            // animation slots are keyed by tuple; collect ids through the touched set instead
            if (_animsTouched.Count == 0) _anims.Clear();
            else
            {
                var dead = new List<(int, string, int)>();
                foreach (var kv in _anims) if (!_createdIds.Contains(kv.Key.id) || !_animsTouched.Contains(kv.Key)) dead.Add(kv.Key);
                foreach (var k in dead) _anims.Remove(k);
            }
        }
    }
}
