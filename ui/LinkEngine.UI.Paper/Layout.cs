using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

public enum UiLayoutType { Column = 0, Row = 1, Overlay = 2, Grid = 3 }
public enum UiAlign { Start, Center, End, Stretch }
public enum UiJustify { Start, Center, End, SpaceBetween, SpaceAround, SpaceEvenly }
public enum UiPositionType { Flow, SelfDirected }

/// <summary>Four box edges that each carry a full <see cref="UnitValue"/> (pixels, percent, grow...).</summary>
public readonly record struct UiEdgeLengths(UnitValue Left, UnitValue Top, UnitValue Right, UnitValue Bottom)
{
    public UiEdgeLengths(UnitValue all) : this(all, all, all, all) { }
    public UiEdgeLengths(UnitValue horizontal, UnitValue vertical) : this(horizontal, vertical, horizontal, vertical) { }
    public static UiEdgeLengths Zero => new(UnitValue.Zero);
}

/// <summary>
/// Immutable layout half of an element's style. Sizes are border-box (padding included). Min/Max bounds take pixels
/// and percentages; a zero Max means unbounded. Auto is the natural default for both axes.
/// </summary>
public readonly record struct UiLayoutStyle
{
    public UnitValue Width { get; init; }
    public UnitValue Height { get; init; }
    public UnitValue MinWidth { get; init; }
    public UnitValue MaxWidth { get; init; }
    public UnitValue MinHeight { get; init; }
    public UnitValue MaxHeight { get; init; }
    public UiEdgeLengths Padding { get; init; }
    public UiEdgeLengths Margin { get; init; }
    public UiLayoutType Layout { get; init; }
    public UiAlign AlignItems { get; init; }
    public UiAlign? AlignSelf { get; init; }
    public UiJustify Justify { get; init; }
    public float Gap { get; init; }
    public float LineGap { get; init; }
    public bool Wrap { get; init; }
    public bool Reverse { get; init; }
    public bool Hidden { get; init; }
    public UiPositionType Position { get; init; }
    /// <summary>Offsets of a SelfDirected element from its parent's content box. Null leaves the edge free.</summary>
    public UnitValue? Left { get; init; }
    public UnitValue? Top { get; init; }
    public UnitValue? Right { get; init; }
    public UnitValue? Bottom { get; init; }
    /// <summary>Width / height. Derives the auto axis from the definite one. Zero disables.</summary>
    public float AspectRatio { get; init; }
    /// <summary>Equal-width columns for <see cref="UiLayoutType.Grid"/>.</summary>
    public int Columns { get; init; }

    public static UiLayoutStyle Default => new()
    {
        Width = UnitValue.Auto, Height = UnitValue.Auto,
        Padding = UiEdgeLengths.Zero, Margin = UiEdgeLengths.Zero,
        Layout = UiLayoutType.Column, AlignItems = UiAlign.Stretch, Justify = UiJustify.Start,
        Columns = 1,
    };
}

/// <summary>
/// A node of the one-shot layout tree. The tree does not retain per-frame state: rebuild it, call
/// <see cref="UiLayoutTree.Layout"/>, then read <see cref="Rect"/> / <see cref="ContentRect"/>.
/// </summary>
public sealed class UiLayoutNode
{
    public UiLayoutStyle Style;
    public object Tag;
    public UiLayoutNode Parent;
    public readonly List<UiLayoutNode> Children = new();
    /// <summary>Optional intrinsic content measurement: receives available inner width/height, returns preferred content size.</summary>
    public Func<float, float, (float W, float H)?> ContentSizer;

    /// <summary>World rectangle (logical pixels, top-left origin) after layout; zero when hidden.</summary>
    public UiRect Rect;
    /// <summary>Inner content box (rectangle minus padding) in world coordinates.</summary>
    public UiRect ContentRect;
    /// <summary>Extent of children's world rectangles beyond the content origin (can exceed the content box).</summary>
    public float ContentWidth, ContentHeight;

    public UiLayoutNode() { }
    public UiLayoutNode(UiLayoutStyle style, object tag = null) { Style = style; Tag = tag; }
    public UiLayoutNode Add(UiLayoutNode child) { child.Parent = this; Children.Add(child); return child; }
}

/// <summary>
/// Scaffold-style layout pass: flex Row/Column with grow, shrink and wrapping, equal-column Grid, Overlay, and
/// SelfDirected (absolute) children with edge anchors. Every call lays out a fresh tree in one pass pair
/// (measure + arrange) into world-space rectangles.
/// </summary>
public static class UiLayoutTree
{
    private const float Eps = 0.0001f;

    public static void Layout(UiLayoutNode root, float viewportWidth, float viewportHeight)
    {
        if (root == null) return;
        root.Style = root.Style with
        {
            Position = UiPositionType.SelfDirected,
            Left = 0, Top = 0, Right = null, Bottom = null,
            Width = UnitValue.Pixels(MathF.Max(0f, Finite(viewportWidth))),
            Height = UnitValue.Pixels(MathF.Max(0f, Finite(viewportHeight))),
        };
        // The root ignores its own alignment / hidden flag and is arranged directly into the viewport.
        UiLayoutStyle st = root.Style;
        root.Style = st with { Hidden = false, Layout = st.Layout, AlignItems = st.AlignItems };
        ArrangeNode(root, 0f, 0f, MathF.Max(0f, Finite(viewportWidth)), MathF.Max(0f, Finite(viewportHeight)));
    }

    // ================================================================ helpers
    private readonly struct Insets
    {
        public readonly float L, T, R, B;
        public Insets(float l, float t, float r, float b) { L = l; T = t; R = r; B = b; }
        public float H => L + R;
        public float V => T + B;
    }

    private static float Finite(float v) => float.IsNaN(v) ? 0f : (float.IsInfinity(v) ? MathF.Sign(v) * 1e9f : v);
    private static float Pos(float v) => v > 0f ? v : 0f;
    private static float Clamp(float v, float min, float max) => max < min ? min : MathF.Min(max, MathF.Max(min, v));

    private static float ResolveMin(UnitValue v, float axis) => Pos(Finite(v.Floor(axis)));
    private static float ResolveMax(UnitValue v, float axis) => v.IsZero ? float.PositiveInfinity : MathF.Max(0f, Finite(v.Floor(axis)));

    private static Insets Pad(in UiLayoutStyle s, float w, float h) => new(
        Pos(Finite(s.Padding.Left.Floor(w))), Pos(Finite(s.Padding.Top.Floor(h))),
        Pos(Finite(s.Padding.Right.Floor(w))), Pos(Finite(s.Padding.Bottom.Floor(h))));

    private static Insets Mar(in UiLayoutStyle s, float w, float h) => new(
        Finite(s.Margin.Left.Floor(w)), Finite(s.Margin.Top.Floor(h)),
        Finite(s.Margin.Right.Floor(w)), Finite(s.Margin.Bottom.Floor(h)));

    private static float AlignOffset(UiAlign align, float free) => align switch
    {
        UiAlign.Center => free * 0.5f,
        UiAlign.End => free,
        _ => 0f,
    };

    private static bool IsFlow(UiLayoutNode n) => n.Style.Position == UiPositionType.Flow && !n.Style.Hidden;

    // ================================================================ measure
    private static (float W, float H) MeasureNode(UiLayoutNode node, float availW, float availH, float forcedW = -1f, float forcedH = -1f)
    {
        UiLayoutStyle st = node.Style;
        if (st.Hidden) return (0f, 0f);
        availW = MathF.Max(0f, Finite(availW)); availH = MathF.Max(0f, Finite(availH));

        Insets pad = Pad(in st, availW, availH);
        float innerAvailW = Pos(availW - pad.H), innerAvailH = Pos(availH - pad.V);
        float minW = ResolveMin(st.MinWidth, availW), maxW = ResolveMax(st.MaxWidth, availW);
        float minH = ResolveMin(st.MinHeight, availH), maxH = ResolveMax(st.MaxHeight, availH);

        float w = forcedW >= 0f ? forcedW : (st.Width.HasAuto ? -1f : Finite(st.Width.Resolve(availW, 0f)));
        float h = forcedH >= 0f ? forcedH : (st.Height.HasAuto ? -1f : Finite(st.Height.Resolve(availH, 0f)));
        if (w >= 0f) w = Clamp(w, minW, maxW);
        if (h >= 0f) h = Clamp(h, minH, maxH);

        float contentW = 0f, contentH = 0f;
        if (node.ContentSizer != null)
        {
            var c = node.ContentSizer(w >= 0f ? Pos(w - pad.H) : innerAvailW, h >= 0f ? Pos(h - pad.V) : innerAvailH);
            if (c.HasValue) { contentW = Pos(Finite(c.Value.W)); contentH = Pos(Finite(c.Value.H)); }
        }

        bool definiteW = w >= 0f, definiteH = h >= 0f;
        if (!definiteW || !definiteH)
        {
            var cc = MeasureChildren(node, in st, innerAvailW, innerAvailH, definiteW, definiteH);
            if (cc.W > contentW) contentW = cc.W;
            if (cc.H > contentH) contentH = cc.H;
        }

        if (!definiteW) w = Clamp(Finite(st.Width.Resolve(availW, contentW + pad.H)), minW, maxW);
        if (!definiteH) h = Clamp(Finite(st.Height.Resolve(availH, contentH + pad.V)), minH, maxH);

        if (st.AspectRatio > 0f)
        {
            if (definiteW && !definiteH && st.Height.HasAuto) h = Clamp(w / st.AspectRatio, minH, maxH);
            else if (definiteH && !definiteW && st.Width.HasAuto) w = Clamp(h * st.AspectRatio, minW, maxW);
        }
        return (Pos(w), Pos(h));
    }

    private static (float W, float H) MeasureChildren(UiLayoutNode parent, in UiLayoutStyle st, float innerW, float innerH, bool definiteW, bool definiteH)
    {
        switch (st.Layout)
        {
            case UiLayoutType.Row:
                return MeasureFlow(parent, in st, innerW, innerH, row: true, definiteMain: definiteW, definiteCross: definiteH);
            case UiLayoutType.Column:
                return MeasureFlow(parent, in st, innerW, innerH, row: false, definiteMain: definiteH, definiteCross: definiteW);
            case UiLayoutType.Overlay:
            {
                float maxW = 0f, maxH = 0f;
                foreach (var child in parent.Children)
                {
                    if (!IsFlow(child)) continue;
                    UiLayoutStyle cs = child.Style;
                    Insets cm = Mar(in cs, innerW, innerH);
                    UiAlign align = cs.AlignSelf ?? st.AlignItems;
                    float fw = (definiteW && (align == UiAlign.Stretch || cs.Width.HasGrow) && (cs.Width.HasAuto || cs.Width.HasGrow)) ? Pos(innerW - cm.H) : -1f;
                    float fh = (definiteH && (align == UiAlign.Stretch || cs.Height.HasGrow) && (cs.Height.HasAuto || cs.Height.HasGrow)) ? Pos(innerH - cm.V) : -1f;
                    var sz = MeasureNode(child, innerW, innerH, fw, fh);
                    maxW = MathF.Max(maxW, sz.W + cm.H);
                    maxH = MathF.Max(maxH, sz.H + cm.V);
                }
                return (maxW, maxH);
            }
            case UiLayoutType.Grid:
            {
                int cols = Math.Max(1, st.Columns);
                float colW = Pos((innerW - st.Gap * (cols - 1)) / cols);
                float totalH = 0f, rowH = 0f;
                int col = 0, rows = 0;
                foreach (var child in parent.Children)
                {
                    if (!IsFlow(child)) continue;
                    Insets cm = Mar(in child.Style, innerW, innerH);
                    var sz = MeasureNode(child, innerW, innerH, Pos(colW - cm.H), -1f);
                    rowH = MathF.Max(rowH, sz.H + cm.V);
                    col++;
                    if (col == cols) { totalH += rowH + (rows++ > 0 ? st.LineGap : 0f); col = 0; rowH = 0f; }
                }
                if (col > 0) totalH += rowH + (rows > 0 ? st.LineGap : 0f);
                return (colW * cols + st.Gap * (cols - 1), totalH);
            }
            default:
                return (0f, 0f);
        }
    }

    private static (float W, float H) MeasureFlow(UiLayoutNode parent, in UiLayoutStyle st, float innerW, float innerH, bool row, bool definiteMain, bool definiteCross)
    {
        float mainAvail = row ? innerW : innerH;
        float crossAvail = row ? innerH : innerW;
        float lineUsed = 0f, maxMain = 0f, curCross = 0f, totalCross = 0f;
        int inLine = 0, lines = 0;

        foreach (var child in parent.Children)
        {
            if (!IsFlow(child)) continue;
            UiLayoutStyle cs = child.Style;
            Insets cm = Mar(in cs, innerW, innerH);
            float mainMargin = row ? cm.H : cm.V;
            float crossMargin = row ? cm.V : cm.H;

            UnitValue mainU = row ? cs.Width : cs.Height;
            float childMainAvail = mainAvailOf(row, innerW, innerH);
            float baseMain;
            if (mainU.HasAuto)
                baseMain = row ? MeasureNode(child, innerW, innerH).W : MeasureNode(child, innerW, innerH).H;
            else
                baseMain = Pos(Finite(mainU.Resolve(childMainAvail, 0f)));
            baseMain = Clamp(baseMain, ResolveMin(row ? cs.MinWidth : cs.MinHeight, mainAvailOf(row, innerW, innerH)), ResolveMax(row ? cs.MaxWidth : cs.MaxHeight, mainAvailOf(row, innerW, innerH)));

            // cross contribution for this parent's intrinsic measurement
            UiAlign align = cs.AlignSelf ?? st.AlignItems;
            UnitValue crossU = row ? cs.Height : cs.Width;
            float crossOuter;
            if (definiteCross && !st.Wrap && align == UiAlign.Stretch && crossU.HasAuto)
                crossOuter = crossAvail; // stretching child resolves against the definite container cross
            else
            {
                var sz = row ? MeasureNode(child, innerW, innerH, baseMain, -1f) : MeasureNode(child, innerW, innerH, -1f, baseMain);
                crossOuter = (row ? sz.H : sz.W) + crossMargin;
            }

            float outerMain = baseMain + mainMargin;
            if (st.Wrap && inLine > 0 && lineUsed + st.Gap + outerMain > mainAvail + 0.01f)
            {
                totalCross += curCross + (lines > 0 ? st.LineGap : 0f);
                lines++;
                maxMain = MathF.Max(maxMain, lineUsed);
                lineUsed = 0f; curCross = 0f; inLine = 0;
            }
            lineUsed += (inLine > 0 ? st.Gap : 0f) + outerMain;
            if (crossOuter > curCross) curCross = crossOuter;
            inLine++;
        }
        if (inLine > 0)
        {
            totalCross += curCross + (lines > 0 ? st.LineGap : 0f);
            maxMain = MathF.Max(maxMain, lineUsed);
        }
        return row ? (maxMain, totalCross) : (totalCross, maxMain);
    }

    private static float mainAvailOf(bool row, float innerW, float innerH) => row ? innerW : innerH;

    // ================================================================ arrange
    private static void ArrangeNode(UiLayoutNode node, float x, float y, float w, float h)
    {
        UiLayoutStyle st = node.Style;
        if (st.Hidden) { node.Rect = default; node.ContentRect = default; node.ContentWidth = node.ContentHeight = 0f; return; }

        w = Pos(w); h = Pos(h);
        node.Rect = new UiRect(x, y, w, h);
        Insets pad = Pad(in st, w, h);
        float innerW = Pos(w - pad.H), innerH = Pos(h - pad.V);
        float cx = x + pad.L, cy = y + pad.T;
        node.ContentRect = new UiRect(cx, cy, innerW, innerH);

        switch (st.Layout)
        {
            case UiLayoutType.Row:
                ArrangeFlow(node, in st, cx, cy, innerW, innerH, row: true);
                break;
            case UiLayoutType.Column:
                ArrangeFlow(node, in st, cx, cy, innerW, innerH, row: false);
                break;
            case UiLayoutType.Overlay:
                ArrangeOverlay(node, in st, cx, cy, innerW, innerH);
                break;
            case UiLayoutType.Grid:
                ArrangeGrid(node, in st, cx, cy, innerW, innerH);
                break;
        }

        // SelfDirected (absolute) children are laid out against the content box, after the flow children.
        foreach (var child in node.Children)
        {
            if (child.Style.Position != UiPositionType.SelfDirected || child.Style.Hidden) continue;
            ArrangeAbsolute(child, cx, cy, innerW, innerH);
        }

        // Child extents relative to the content origin (used by scroll containers).
        float maxR = 0f, maxB = 0f;
        foreach (var child in node.Children)
        {
            if (child.Style.Hidden) continue;
            maxR = MathF.Max(maxR, child.Rect.Right - cx);
            maxB = MathF.Max(maxB, child.Rect.Bottom - cy);
        }
        node.ContentWidth = Pos(maxR); node.ContentHeight = Pos(maxB);
    }

    private struct FlowItem
    {
        public UiLayoutNode Node; public UiLayoutStyle St; public Insets Mar;
        public float MainMargin, CrossMargin, MainStart, CrossStart;
        public float BaseMain, FinalMain, Grow, Shrink, MinMain, MaxMain, CrossSize;
        public bool CrossIsAuto;
        public UiAlign Align;
        public bool Frozen;
    }

    private static float BaseMainOf(UiLayoutNode child, in UiLayoutStyle cs, bool row, float innerW, float innerH)
    {
        float mainAvail = row ? innerW : innerH;
        UnitValue u = row ? cs.Width : cs.Height;
        float min = ResolveMin(row ? cs.MinWidth : cs.MinHeight, mainAvail);
        float max = ResolveMax(row ? cs.MaxWidth : cs.MaxHeight, mainAvail);
        float v;
        if (u.HasAuto) v = row ? MeasureNode(child, innerW, innerH).W : MeasureNode(child, innerW, innerH).H;
        else v = Finite(u.Resolve(mainAvail, 0f)); // pure Stretch resolves to 0; Stretch + floor keeps its floor
        return Pos(Clamp(v, min, max));
    }

    private static void ArrangeFlow(UiLayoutNode parent, in UiLayoutStyle st, float cx, float cy, float innerW, float innerH, bool row)
    {
        float mainAvail = row ? innerW : innerH;
        float crossAvail = row ? innerH : innerW;
        var flow = new List<UiLayoutNode>();
        foreach (var child in parent.Children) if (IsFlow(child)) flow.Add(child);
        if (flow.Count == 0) return;
        if (st.Reverse) flow.Reverse();

        // build items
        var items = new FlowItem[flow.Count];
        for (int i = 0; i < flow.Count; i++)
        {
            var child = flow[i];
            UiLayoutStyle cs = child.Style;
            Insets cm = Mar(in cs, innerW, innerH);
            UnitValue mainU = row ? cs.Width : cs.Height;
            float mainMargin = row ? cm.H : cm.V;
            float crossMargin = row ? cm.V : cm.H;
            float minM = ResolveMin(row ? cs.MinWidth : cs.MinHeight, mainAvail);
            float maxM = ResolveMax(row ? cs.MaxWidth : cs.MaxHeight, mainAvail);
            float baseMain = BaseMainOf(child, in cs, row, innerW, innerH);
            items[i] = new FlowItem
            {
                Node = child, St = cs, Mar = cm, MainMargin = mainMargin, CrossMargin = crossMargin,
                MainStart = row ? cm.L : cm.T, CrossStart = row ? cm.T : cm.L,
                BaseMain = baseMain, FinalMain = baseMain, Grow = mainU.Grow, Shrink = mainU.Shrink,
                MinMain = minM, MaxMain = maxM, Align = cs.AlignSelf ?? st.AlignItems,
            };
        }

        // split lines (wrap)
        var lines = new List<(int start, int end)>();
        if (st.Wrap)
        {
            int start = 0; float used = 0f; int inLine = 0;
            for (int i = 0; i < items.Length; i++)
            {
                float outer = items[i].BaseMain + items[i].MainMargin;
                if (inLine > 0 && used + st.Gap + outer > mainAvail + 0.01f)
                {
                    lines.Add((start, i)); start = i; used = 0f; inLine = 0;
                }
                used += (inLine > 0 ? st.Gap : 0f) + outer; inLine++;
            }
            lines.Add((start, items.Length));
        }
        else lines.Add((0, items.Length));

        float crossCursor = row ? cy : cx;

        foreach (var (start, end) in lines)
        {
            int n = end - start;
            float gapsTotal = st.Gap * (n - 1);
            float totalBase = 0f;
            for (int i = start; i < end; i++) totalBase += items[i].BaseMain + items[i].MainMargin;
            float space = mainAvail - gapsTotal;
            float totalGrow = 0f;
            for (int i = start; i < end; i++) { items[i].Frozen = false; totalGrow += items[i].Grow; }

            if (space > totalBase + Eps)
            {
                float remaining = space - totalBase;
                for (int iter = 0; iter < n && remaining > Eps && totalGrow > 0f; iter++)
                {
                    double weight = 0;
                    for (int i = start; i < end; i++) if (!items[i].Frozen && items[i].Grow > 0f) weight += items[i].Grow;
                    if (weight <= 0) break;
                    float used = 0f; bool anyFrozen = false;
                    for (int i = start; i < end; i++)
                    {
                        ref FlowItem it = ref items[i];
                        if (it.Frozen || it.Grow <= 0f) continue;
                        float add = (float)(remaining * it.Grow / weight);
                        float nv = Clamp(it.FinalMain + add, it.MinMain, it.MaxMain);
                        used += nv - it.FinalMain;
                        if (MathF.Abs(nv - (it.FinalMain + add)) > Eps) { it.Frozen = true; anyFrozen = true; }
                        it.FinalMain = nv;
                    }
                    remaining -= used;
                    if (!anyFrozen) break;
                }
            }
            else if (space < totalBase - Eps)
            {
                float deficit = totalBase - space;
                double weight = 0;
                for (int i = start; i < end; i++) if (items[i].Shrink > 0f) weight += (double)items[i].Shrink * items[i].BaseMain;
                if (weight > 0)
                {
                    for (int i = start; i < end; i++)
                    {
                        ref FlowItem it = ref items[i];
                        if (it.Shrink <= 0f) continue;
                        float give = (float)(deficit * (it.Shrink * it.BaseMain) / weight);
                        it.FinalMain = Pos(Clamp(it.BaseMain - give, it.MinMain, it.MaxMain));
                    }
                }
            }

            float usedMain = 0f;
            for (int i = start; i < end; i++) usedMain += items[i].FinalMain + items[i].MainMargin;

            // cross sizing
            float lineCross;
            bool singleLine = lines.Count == 1 && !st.Wrap;
            if (singleLine) lineCross = crossAvail;
            else
            {
                lineCross = 0f;
                for (int i = start; i < end; i++)
                {
                    ref FlowItem it = ref items[i];
                    UnitValue crossU = row ? it.St.Height : it.St.Width;
                    float crossMargin = row ? it.Mar.V : it.Mar.H;
                    float natural;
                    if (it.CrossIsAuto = crossU.HasAuto)
                    {
                        var sz = row ? MeasureNode(it.Node, innerW, innerH, it.FinalMain, -1f) : MeasureNode(it.Node, innerW, innerH, -1f, it.FinalMain);
                        natural = row ? sz.H : sz.W;
                    }
                    else
                    {
                        float cAvail = row ? innerH : innerW;
                        natural = crossU.HasGrow ? 0f : Clamp(Finite(crossU.Resolve(cAvail, 0f)), ResolveMin(row ? it.St.MinHeight : it.St.MinWidth, cAvail), ResolveMax(row ? it.St.MaxHeight : it.St.MaxWidth, cAvail));
                    }
                    it.CrossSize = Pos(natural);
                    items[i] = it;
                    lineCross = MathF.Max(lineCross, it.CrossSize + crossMargin);
                }
            }

            for (int i = start; i < end; i++)
            {
                ref FlowItem it = ref items[i];
                UnitValue crossU = row ? it.St.Height : it.St.Width;
                float cAvail = row ? innerH : innerW;
                bool crossAuto = crossU.HasAuto;
                bool crossFill = crossU.HasGrow;
                float crossSize;
                if ((it.Align == UiAlign.Stretch && crossAuto) || crossFill)
                    crossSize = Pos(lineCross - it.CrossMargin);
                else
                {
                    var sz = row ? MeasureNode(it.Node, innerW, innerH, it.FinalMain, -1f) : MeasureNode(it.Node, innerW, innerH, -1f, it.FinalMain);
                    crossSize = Pos(row ? sz.H : sz.W);
                }
                crossSize = Clamp(crossSize, ResolveMin(row ? it.St.MinHeight : it.St.MinWidth, cAvail), ResolveMax(row ? it.St.MaxHeight : it.St.MaxWidth, cAvail));
                it.CrossSize = Pos(crossSize);
            }

            // justify leftover space when nobody grows
            float leftover = mainAvail - gapsTotal - usedMain;
            float lead = 0f, extraGap = 0f;
            if (totalGrow <= 0f && leftover > 0f)
            {
                switch (st.Justify)
                {
                    case UiJustify.Center: lead = leftover * 0.5f; break;
                    case UiJustify.End: lead = leftover; break;
                    case UiJustify.SpaceBetween: extraGap = n > 1 ? leftover / (n - 1) : 0f; break;
                    case UiJustify.SpaceAround: extraGap = leftover / n; lead = extraGap * 0.5f; break;
                    case UiJustify.SpaceEvenly: extraGap = leftover / (n + 1); lead = extraGap; break;
                }
            }

            float mainCursor = lead;
            for (int i = start; i < end; i++)
            {
                ref FlowItem it = ref items[i];
                float mainPos = mainCursor + it.MainStart;
                mainCursor += it.FinalMain + it.MainMargin + st.Gap + extraGap;
                float free = lineCross - it.CrossMargin - it.CrossSize;
                float crossPos = it.CrossStart + AlignOffset(it.Align, free);
                if (row) ArrangeNode(it.Node, cx + mainPos, crossCursor + crossPos, it.FinalMain, it.CrossSize);
                else ArrangeNode(it.Node, crossCursor + crossPos, cy + mainPos, it.CrossSize, it.FinalMain);
            }
            crossCursor += lineCross + st.LineGap;
        }
    }

    private static void ArrangeGrid(UiLayoutNode parent, in UiLayoutStyle st, float cx, float cy, float innerW, float innerH)
    {
        int cols = Math.Max(1, st.Columns);
        float colW = Pos((innerW - st.Gap * (cols - 1)) / cols);
        var flow = new List<UiLayoutNode>();
        foreach (var child in parent.Children) if (IsFlow(child)) flow.Add(child);
        if (st.Reverse) flow.Reverse();
        float rowY = 0f; int index = 0; bool firstRow = true;
        while (index < flow.Count)
        {
            int count = Math.Min(cols, flow.Count - index);
            var widths = new float[count];
            var heights = new float[count];
            float rowH = 0f;
            for (int c = 0; c < count; c++)
            {
                var child = flow[index + c];
                Insets cm = Mar(in child.Style, innerW, innerH);
                float cw = Pos(colW - cm.H);
                var sz = MeasureNode(child, innerW, innerH, cw, -1f);
                widths[c] = cw; heights[c] = sz.H;
                rowH = MathF.Max(rowH, sz.H + cm.V);
            }
            if (!firstRow) rowY += st.LineGap;
            firstRow = false;
            for (int c = 0; c < count; c++)
            {
                var child = flow[index + c];
                UiLayoutStyle cs = child.Style;
                Insets cm = Mar(in cs, innerW, innerH);
                UiAlign align = cs.AlignSelf ?? st.AlignItems;
                UnitValue heightU = cs.Height;
                float h;
                if (cs.Height.HasGrow || (align == UiAlign.Stretch && heightU.HasAuto)) h = Pos(rowH - cm.V);
                else h = heights[c];
                float x = cx + c * (colW + st.Gap) + cm.L;
                float y = cy + rowY + cm.T + AlignOffset(align, rowH - cm.V - h);
                ArrangeNode(child, x, y, widths[c], h);
            }
            rowY += rowH;
            index += count;
        }
    }

    private static void ArrangeOverlay(UiLayoutNode parent, in UiLayoutStyle st, float cx, float cy, float innerW, float innerH)
    {
        var ordered = new List<UiLayoutNode>();
        foreach (var child in parent.Children) if (IsFlow(child)) ordered.Add(child);
        if (st.Reverse) ordered.Reverse();
        foreach (var child in ordered)
        {
            UiLayoutStyle cs = child.Style;
            Insets cm = Mar(in cs, innerW, innerH);
            UiAlign align = cs.AlignSelf ?? st.AlignItems;
            bool fillW = cs.Width.HasGrow || (align == UiAlign.Stretch && cs.Width.HasAuto);
            bool fillH = cs.Height.HasGrow || (align == UiAlign.Stretch && cs.Height.HasAuto);
            float fw = fillW ? Pos(innerW - cm.H) : -1f;
            float fh = fillH ? Pos(innerH - cm.V) : -1f;
            var sz = MeasureNode(child, innerW, innerH, fw, fh);
            float w = sz.W, h = sz.H;
            float x = cx + cm.L + AlignOffset(align, innerW - cm.H - w);
            float y = cy + cm.T + AlignOffset(align, innerH - cm.V - h);
            ArrangeNode(child, x, y, w, h);
        }
    }

    private static void ArrangeAbsolute(UiLayoutNode child, float cx, float cy, float innerW, float innerH)
    {
        UiLayoutStyle cs = child.Style;
        Insets cm = Mar(in cs, innerW, innerH);
        float? left = cs.Left.HasValue ? Finite(cs.Left.Value.Floor(innerW)) : null;
        float? right = cs.Right.HasValue ? Finite(cs.Right.Value.Floor(innerW)) : null;
        float? top = cs.Top.HasValue ? Finite(cs.Top.Value.Floor(innerH)) : null;
        float? bottom = cs.Bottom.HasValue ? Finite(cs.Bottom.Value.Floor(innerH)) : null;

        float fw = -1f, fh = -1f;
        if (left.HasValue && right.HasValue && cs.Width.HasAuto) fw = Pos(innerW - left.Value - right.Value - cm.H);
        else if (cs.Width.HasGrow) fw = Pos(innerW - cm.H);
        if (top.HasValue && bottom.HasValue && cs.Height.HasAuto) fh = Pos(innerH - top.Value - bottom.Value - cm.V);
        else if (cs.Height.HasGrow) fh = Pos(innerH - cm.V);

        var sz = MeasureNode(child, innerW, innerH, fw, fh);
        float w = sz.W, h = sz.H;
        UiAlign align = cs.AlignSelf ?? UiAlign.Start;
        float x, y;
        if (left.HasValue) x = cx + left.Value + cm.L;
        else if (right.HasValue) x = cx + innerW - right.Value - cm.R - w;
        else x = cx + cm.L + AlignOffset(align, innerW - cm.H - w);
        if (top.HasValue) y = cy + top.Value + cm.T;
        else if (bottom.HasValue) y = cy + innerH - bottom.Value - cm.B - h;
        else y = cy + cm.T + AlignOffset(align, innerH - cm.V - h);
        ArrangeNode(child, x, y, w, h);
    }
}
