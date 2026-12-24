using System.Numerics;
using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

/// <summary>Linear stack (vertical by default). Fixed/Auto children keep their size; Fill children share the remaining main-axis space by weight. Cross axis stretches by default.</summary>
public class StackPanel : Panel
{
    public UiOrientation Orientation { get; set; } = UiOrientation.Vertical;
    public float Spacing { get; set; }

    public StackPanel() { }
    public StackPanel(UiOrientation orientation, float spacing = 0f) { Orientation = orientation; Spacing = spacing; }

    private static float MainOf(Vector2 v, UiOrientation o) => o == UiOrientation.Vertical ? v.Y : v.X;
    private static float CrossOf(Vector2 v, UiOrientation o) => o == UiOrientation.Vertical ? v.X : v.Y;
    private static Length MainLength(Widget c, UiOrientation o) => o == UiOrientation.Vertical ? c.Height : c.Width;
    private static UiAlign CrossAlign(Widget c, UiOrientation o) => o == UiOrientation.Vertical ? c.HAlign : c.VAlign;
    private static Length CrossLength(Widget c, UiOrientation o) => o == UiOrientation.Vertical ? c.Width : c.Height;

    protected override Vector2 MeasureCore(BoxConstraints constraints)
    {
        float maxMain = MainOf(new Vector2(constraints.MaxWidth, constraints.MaxHeight), Orientation);
        float maxCross = CrossOf(new Vector2(constraints.MaxWidth, constraints.MaxHeight), Orientation);
        float sumMain = 0f, maxChildCross = 0f; int count = 0;
        foreach (var c in Children)
        {
            if (!c.IsVisible) continue;
            var childMain = MainLength(c, Orientation);
            var crossMax = Orientation == UiOrientation.Vertical ? constraints.MaxWidth : constraints.MaxHeight;
            if (!childMain.IsFill)
            {
                var cc = Orientation == UiOrientation.Vertical
                    ? new BoxConstraints(0, constraints.MaxWidth, 0, float.PositiveInfinity)
                    : new BoxConstraints(0, float.PositiveInfinity, 0, constraints.MaxHeight);
                var d = c.Measure(cc);
                sumMain += MainOf(d, Orientation);
                maxChildCross = MathF.Max(maxChildCross, CrossOf(d, Orientation));
            }
            else
            {
                // Fill child: zero main-axis basis, but its cross-axis desire still sizes the stack
                var cc = Orientation == UiOrientation.Vertical
                    ? new BoxConstraints(0, constraints.MaxWidth, 0, 0)
                    : new BoxConstraints(0, 0, 0, constraints.MaxHeight);
                var d = c.Measure(cc);
                maxChildCross = MathF.Max(maxChildCross, CrossOf(d, Orientation));
            }
            count++;
        }
        sumMain += Spacing * Math.Max(0, count - 1);
        float desiredCross = float.IsInfinity(maxCross) ? maxChildCross : MathF.Min(maxChildCross, maxCross);
        if (float.IsInfinity(desiredCross)) desiredCross = maxChildCross;
        return Orientation == UiOrientation.Vertical ? new Vector2(desiredCross, sumMain) : new Vector2(sumMain, desiredCross);
    }

    protected override void ArrangeCore(UiRect rect)
    {
        float mainAvail = Orientation == UiOrientation.Vertical ? rect.H : rect.W;
        float crossAvail = Orientation == UiOrientation.Vertical ? rect.W : rect.H;
        var visible = new List<Widget>();
        foreach (var c in Children) if (c.IsVisible) visible.Add(c);
        if (visible.Count == 0) return;

        float fixedMain = 0f, fillWeight = 0f;
        foreach (var c in visible)
        {
            if (MainLength(c, Orientation).IsFill) { fillWeight += MathF.Max(0f, MainLength(c, Orientation).Value); continue; }
            var cc = Orientation == UiOrientation.Vertical
                ? new BoxConstraints(0, crossAvail, 0, float.PositiveInfinity)
                : new BoxConstraints(0, float.PositiveInfinity, 0, crossAvail);
            fixedMain += MainOf(c.Measure(cc), Orientation);
        }
        float spacingTotal = Spacing * (visible.Count - 1);
        float remaining = MathF.Max(0f, mainAvail - fixedMain - spacingTotal);
        float cursor = Orientation == UiOrientation.Vertical ? rect.Y : rect.X;

        foreach (var c in visible)
        {
            var mainLen = MainLength(c, Orientation);
            float childMain;
            if (mainLen.IsFill)
            {
                childMain = fillWeight > 1e-6f ? remaining * (MathF.Max(0f, mainLen.Value) / fillWeight) : 0f;
                var mc = Orientation == UiOrientation.Vertical
                    ? new BoxConstraints(0, crossAvail, childMain, childMain)
                    : new BoxConstraints(childMain, childMain, 0, crossAvail);
                c.Measure(mc);
            }
            else
            {
                childMain = MainOf(c.DesiredSize, Orientation);
            }

            // cross-axis sizing & alignment: Stretch fills only when the child's cross length is Auto
            var crossLen = CrossLength(c, Orientation);
            var crossAlign = CrossAlign(c, Orientation);
            float childCross = CrossOf(c.DesiredSize, Orientation);
            float crossPos = Orientation == UiOrientation.Vertical ? rect.X : rect.Y;
            bool stretch = crossAlign == UiAlign.Stretch && crossLen.IsAuto;
            if (crossLen.IsFill || stretch)
            {
                childCross = crossAvail;
            }
            else
            {
                if (crossAlign == UiAlign.Center) crossPos += (crossAvail - childCross) * 0.5f;
                else if (crossAlign == UiAlign.End) crossPos += crossAvail - childCross;
            }

            UiRect r = Orientation == UiOrientation.Vertical
                ? new UiRect(crossPos, cursor, childCross, childMain)
                : new UiRect(cursor, crossPos, childMain, childCross);
            c.Arrange(r);
            cursor += childMain + Spacing;
        }
    }
}

/// <summary>Wraps children horizontally into lines. Children keep their measured size.</summary>
public class WrapPanel : Panel
{
    public float Spacing { get; set; } = 8f;
    public float LineSpacing { get; set; } = 8f;

    protected override Vector2 MeasureCore(BoxConstraints constraints)
    {
        float lineW = 0f, bestLineW = 0f, totalH = 0f, lineH = 0f; int itemsInLine = 0;
        bool bounded = constraints.WidthBounded;
        foreach (var c in Children)
        {
            if (!c.IsVisible) continue;
            var d = c.Measure(BoxConstraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            if (bounded && itemsInLine > 0 && lineW + Spacing + d.X > constraints.MaxWidth)
            {
                bestLineW = MathF.Max(bestLineW, lineW);
                totalH += lineH + LineSpacing; lineW = 0; lineH = 0; itemsInLine = 0;
            }
            lineW = itemsInLine == 0 ? d.X : lineW + Spacing + d.X;
            lineH = MathF.Max(lineH, d.Y); itemsInLine++;
        }
        bestLineW = MathF.Max(bestLineW, lineW);
        totalH += lineH;
        return new Vector2(MathF.Min(bestLineW, constraints.MaxWidth), totalH);
    }

    protected override void ArrangeCore(UiRect rect)
    {
        float x = rect.X, y = rect.Y, lineH = 0f; bool anyInLine = false;
        foreach (var c in Children)
        {
            if (!c.IsVisible) continue;
            var d = c.DesiredSize;
            if (anyInLine && x + d.X > rect.Right + 0.01f)
            {
                x = rect.X; y += lineH + LineSpacing; lineH = 0; anyInLine = false;
            }
            c.Arrange(new UiRect(x, y, d.X, d.Y));
            x += d.X + Spacing; lineH = MathF.Max(lineH, d.Y); anyInLine = true;
        }
    }
}

/// <summary>
/// Simple grid: columns/rows are Pixels, Percent, Fill (weight) or Auto (content). Children are assigned a cell with
/// <see cref="Cell{T}"/>; all cells span one column and one row.
/// </summary>
public class GridPanel : Panel
{
    public readonly List<Length> Columns = new();
    public readonly List<Length> Rows = new();
    public float ColumnSpacing { get; set; }
    public float RowSpacing { get; set; }

    private readonly Dictionary<Widget, (int col, int row)> _cells = new();
    private float[] _colWidths = Array.Empty<float>();
    private float[] _rowHeights = Array.Empty<float>();

    public T Cell<T>(T child, int col, int row) where T : Widget
    {
        Add(child);
        _cells[child] = (col, row);
        InvalidateLayout();
        return child;
    }

    public void SetColumn(Widget child, int col) { _cells.TryGetValue(child, out var c); _cells[child] = (col, c.row); InvalidateLayout(); }
    public void SetRow(Widget child, int row) { _cells.TryGetValue(child, out var c); _cells[child] = (c.col, row); InvalidateLayout(); }

    private void EnsureAxes(int cols, int rows)
    {
        while (Columns.Count < cols) Columns.Add(Length.Fill());
        while (Rows.Count < rows) Rows.Add(Length.Auto);
    }

    protected override Vector2 MeasureCore(BoxConstraints constraints)
    {
        int cols = 1, rows = 1;
        foreach (var kv in _cells) { cols = Math.Max(cols, kv.Value.col + 1); rows = Math.Max(rows, kv.Value.row + 1); }
        EnsureAxes(cols, rows);
        var colW = new float[cols]; var rowH = new float[rows];
        float availW = constraints.WidthBounded ? constraints.MaxWidth : float.PositiveInfinity;
        float availH = constraints.HeightBounded ? constraints.MaxHeight : float.PositiveInfinity;
        var fillW = new float[cols]; var fillH = new float[rows];
        for (int i = 0; i < cols; i++)
        {
            if (Columns[i].Kind == LengthKind.Pixels) colW[i] = Columns[i].Value + Columns[i].Offset;
            else if (Columns[i].Kind == LengthKind.Percent && constraints.WidthBounded) colW[i] = availW * Columns[i].Value / 100f + Columns[i].Offset;
            else if (Columns[i].Kind == LengthKind.Fill) fillW[i] = MathF.Max(0f, Columns[i].Value);
        }
        for (int i = 0; i < rows; i++)
        {
            if (Rows[i].Kind == LengthKind.Pixels) rowH[i] = Rows[i].Value + Rows[i].Offset;
            else if (Rows[i].Kind == LengthKind.Percent && constraints.HeightBounded) rowH[i] = availH * Rows[i].Value / 100f + Rows[i].Offset;
            else if (Rows[i].Kind == LengthKind.Fill) fillH[i] = MathF.Max(0f, Rows[i].Value);
        }
        // Auto columns/rows from cell content
        foreach (var c in Children)
        {
            if (!c.IsVisible || !_cells.TryGetValue(c, out var cell)) continue;
            var d = c.Measure(BoxConstraints.Loose(availW, availH));
            if (Columns[cell.col].IsAuto) colW[cell.col] = MathF.Max(colW[cell.col], d.X);
            if (Rows[cell.row].IsAuto) rowH[cell.row] = MathF.Max(rowH[cell.row], d.Y);
        }
        float fixedW = 0, fixedH = 0; for (int i = 0; i < cols; i++) fixedW += colW[i]; for (int i = 0; i < rows; i++) fixedH += rowH[i];
        float spacingW = ColumnSpacing * Math.Max(0, cols - 1), spacingH = RowSpacing * Math.Max(0, rows - 1);
        float wFillSum = fillW.Sum(), hFillSum = fillH.Sum();
        if (wFillSum > 1e-6f && constraints.WidthBounded)
        {
            float rem = MathF.Max(0f, availW - fixedW - spacingW);
            for (int i = 0; i < cols; i++) if (fillW[i] > 0) colW[i] = rem * fillW[i] / wFillSum;
        }
        if (hFillSum > 1e-6f && constraints.HeightBounded)
        {
            float rem = MathF.Max(0f, availH - fixedH - spacingH);
            for (int i = 0; i < rows; i++) if (fillH[i] > 0) rowH[i] = rem * fillH[i] / hFillSum;
        }
        _colWidths = colW; _rowHeights = rowH;
        float totalW = colW.Sum() + spacingW, totalH = rowH.Sum() + spacingH;
        return new Vector2(totalW, totalH);
    }

    protected override void ArrangeCore(UiRect rect)
    {
        int cols = _colWidths.Length, rows = _rowHeights.Length;
        if (cols == 0 || rows == 0) return;
        // recompute fill columns/rows against final rect (fills should occupy remaining actual space)
        var colW = (float[])_colWidths.Clone(); var rowH = (float[])_rowHeights.Clone();
        float selfW = 0, selfH = 0; var fillW = new float[cols]; var fillH = new float[rows];
        for (int i = 0; i < Columns.Count && i < cols; i++) if (Columns[i].Kind == LengthKind.Fill) fillW[i] = MathF.Max(0f, Columns[i].Value);
        for (int i = 0; i < Rows.Count && i < rows; i++) if (Rows[i].Kind == LengthKind.Fill) fillH[i] = MathF.Max(0f, Rows[i].Value);
        float spacingW = ColumnSpacing * Math.Max(0, cols - 1), spacingH = RowSpacing * Math.Max(0, rows - 1);
        for (int i = 0; i < cols; i++) selfW += colW[i]; for (int i = 0; i < rows; i++) selfH += rowH[i];
        float wf = fillW.Sum(), hf = fillH.Sum();
        if (wf > 1e-6f)
        {
            float nonFill = 0f; for (int i = 0; i < cols; i++) if (fillW[i] <= 0) nonFill += colW[i];
            float rem = MathF.Max(0f, rect.W - nonFill - spacingW);
            for (int i = 0; i < cols; i++) if (fillW[i] > 0) colW[i] = rem * fillW[i] / wf;
        }
        if (hf > 1e-6f)
        {
            float nonFill = 0f; for (int i = 0; i < rows; i++) if (fillH[i] <= 0) nonFill += rowH[i];
            float rem = MathF.Max(0f, rect.H - nonFill - spacingH);
            for (int i = 0; i < rows; i++) if (fillH[i] > 0) rowH[i] = rem * fillH[i] / hf;
        }
        float[] xs = new float[cols]; float[] ys = new float[rows];
        float px = rect.X, py = rect.Y;
        for (int i = 0; i < cols; i++) { xs[i] = px; px += colW[i] + ColumnSpacing; }
        for (int i = 0; i < rows; i++) { ys[i] = py; py += rowH[i] + RowSpacing; }
        foreach (var c in Children)
        {
            if (!c.IsVisible || !_cells.TryGetValue(c, out var cell)) continue;
            c.Measure(BoxConstraints.Tight(colW[cell.col], rowH[cell.row]));
            c.Arrange(new UiRect(xs[cell.col], ys[cell.row], colW[cell.col], rowH[cell.row]));
        }
    }
}

/// <summary>
/// Absolute-positioning panel: fills the available space and arranges each child at its slot (set with
/// <see cref="Widget.Place(Widget, float, float, float, float)"/>), relative to this panel's content box.
/// Editor panels subclass this and call Place from their layout pass.
/// </summary>
public class FreePanel : Panel
{
    protected override Vector2 MeasureCore(BoxConstraints c)
        => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);

    protected override void ArrangeCore(UiRect rect)
    {
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            if (!TryGetSlot(child, out var slot)) continue;
            var r = new UiRect(rect.X + slot.X, rect.Y + slot.Y, slot.W, slot.H);
            child.Measure(BoxConstraints.Tight(slot.W, slot.H));
            child.Arrange(r);
        }
    }
}

/// <summary>
/// Vertical scroll container around one content widget. Clips the content, handles the mouse wheel, draws a slim
/// scrollbar and exposes ScrollY / MaxScroll / ScrollToEnd / EnsureVisible.
/// </summary>
public class ScrollView : Panel
{
    private Widget _content;
    private float _scrollY;
    private float _contentHeight;
    private bool _thumbDragging;
    private float _thumbGrabOffset;

    public float ScrollY { get => _scrollY; set { var v = ClampScroll(value); if (MathF.Abs(v - _scrollY) > 0.001f) { _scrollY = v; InvalidateLayout(); } } }
    public float LineSize { get; set; } = 42f;
    public float MaxScroll => MathF.Max(0f, _contentHeight - ContentRect.H);
    public bool ShowScrollBar { get; set; } = true;
    public Action<float> ScrollChanged { get; set; }

    public ScrollView() { ClipChildren = true; }
    public ScrollView(Widget content) : this() { Content = content; }

    public Widget Content { get => _content; set { if (_content != null) Remove(_content); _content = value; if (value != null) Add(value); } }

    private float ClampScroll(float v) => Math.Clamp(v, 0f, MaxScroll);

    public void ScrollToEnd() { ScrollY = float.MaxValue; ScrollChanged?.Invoke(_scrollY); }
    public void ScrollToTop() { ScrollY = 0f; ScrollChanged?.Invoke(_scrollY); }
    public void ScrollBy(float dy) { ScrollY = _scrollY + dy; ScrollChanged?.Invoke(_scrollY); }

    /// <summary>Scrolls the minimum amount so that a content-space rectangle (y relative to content top) is visible.</summary>
    public void EnsureVisible(float top, float height)
    {
        float vh = ContentRect.H; if (vh <= 0) return;
        if (top < _scrollY) ScrollY = top;
        else if (top + height > _scrollY + vh) ScrollY = top + height - vh;
    }

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        float maxW = c.WidthBounded ? c.MaxWidth : 0f, maxH = c.HeightBounded ? c.MaxHeight : 0f;
        _content?.Measure(new BoxConstraints(0, maxW, 0, float.PositiveInfinity));
        return new Vector2(c.WidthBounded ? maxW : (_content?.DesiredSize.X ?? 0f), c.HeightBounded ? maxH : MathF.Min(c.MaxHeight, _content?.DesiredSize.Y ?? 0f));
    }

    protected override void ArrangeCore(UiRect rect)
    {
        if (_content == null) { _contentHeight = 0; return; }
        float scrollbar = ShowScrollBar ? 0f : 0f;
        _content.Measure(new BoxConstraints(0, rect.W, 0, float.PositiveInfinity));
        _contentHeight = _content.DesiredSize.Y;
        _scrollY = ClampScroll(_scrollY);
        _content.Arrange(new UiRect(rect.X, rect.Y - _scrollY, rect.W, MathF.Max(_contentHeight, rect.H)));
    }

    public override void OnPointerWheel(WheelEvent e)
    {
        if (MaxScroll <= 0.01f) return;
        ScrollY = _scrollY - e.DeltaY * LineSize;
        ScrollChanged?.Invoke(_scrollY);
        e.Handle();
    }

    private UiRect ThumbRect()
    {
        if (!ShowScrollBar || MaxScroll <= 0.5f) return UiRect.Empty;
        float track = ContentRect.H;
        float contentH = ContentRect.H + MaxScroll;
        float thumbH = MathF.Max(24f, track * (ContentRect.H / contentH));
        float y = ContentRect.Y + (track - thumbH) * (_scrollY / MaxScroll);
        return new UiRect(ContentRect.Right - 7f, y, 5f, thumbH);
    }

    public override void OnPointerPressed(PointerEvent e)
    {
        if (e.Button == UiMouseButton.Left && MaxScroll > 0.5f && ShowScrollBar)
        {
            var thumb = ThumbRect();
            var trackRect = new UiRect(ContentRect.Right - 9f, ContentRect.Y, 9f, ContentRect.H);
            if (trackRect.Contains(e.Position))
            {
                if (thumb.Contains(e.Position)) { _thumbDragging = true; _thumbGrabOffset = e.Position.Y - thumb.Y; CapturePointer(); }
                else
                {
                    float frac = Math.Clamp((e.Position.Y - ContentRect.Y - 12f) / MathF.Max(1f, ContentRect.H - 24f), 0f, 1f);
                    ScrollY = frac * MaxScroll; ScrollChanged?.Invoke(_scrollY);
                }
                e.Handle();
            }
        }
    }

    public override void OnPointerMove(PointerEvent e)
    {
        if (_thumbDragging && MaxScroll > 0.5f)
        {
            var thumb = ThumbRect();
            float track = ContentRect.H - thumb.H;
            if (track > 0.5f) { ScrollY = Math.Clamp((e.Position.Y - _thumbGrabOffset - ContentRect.Y) / track, 0f, 1f) * MaxScroll; ScrollChanged?.Invoke(_scrollY); }
        }
    }

    public override void OnPointerReleased(PointerEvent e)
    {
        if (_thumbDragging) { _thumbDragging = false; if (e.Button == UiMouseButton.Left) ReleasePointer(); }
    }

    protected override void OnPaint(UiPainter p)
    {
        base.OnPaint(p);
        if (!ShowScrollBar || MaxScroll <= 0.5f) return;
        var thumb = ThumbRect();
        if (thumb.IsEmpty) return;
        p.FillRect(new UiRect(ContentRect.Right - 7f, ContentRect.Y, 5f, ContentRect.H), Runtime?.Theme.ScrollTrack ?? UiColor.Transparent, 2.5f);
        p.FillRect(thumb, Runtime?.Theme.ScrollThumb ?? UiColor.FromHex("#3A4759"), 2.5f);
    }
}

/// <summary>Keyed list hosted by <see cref="WrapPanel"/> (card grids): same keyed reconcile as <see cref="KeyedList{T}"/>.</summary>
public class KeyedWrap<T> : WrapPanel
{
    private readonly Func<T, object> _keySelector;
    private readonly Func<T, Widget> _viewFactory;
    private readonly List<object> _keys = new();
    private readonly List<Widget> _views = new();
    private readonly List<T> _items = new();
    private bool _reconcilePending;
    private IReadOnlyList<T> _pendingItems;

    public IReadOnlyList<Widget> Views => _views;
    public IReadOnlyList<T> Items => _items;
    public int Count => _items.Count;

    public KeyedWrap(Func<T, object> keySelector, Func<T, Widget> viewFactory) { _keySelector = keySelector; _viewFactory = viewFactory; }

    public void BindItems(Func<IReadOnlyList<T>> source) => AddBinding(() => { _pendingItems = source() ?? Array.Empty<T>(); _reconcilePending = true; Reconcile(); });

    public void SetItems(IReadOnlyList<T> items) { _pendingItems = items ?? Array.Empty<T>(); _reconcilePending = true; Reconcile(); }

    public void Reconcile()
    {
        if (!_reconcilePending) return;
        _reconcilePending = false;
        var items = _pendingItems ?? Array.Empty<T>();
        bool same = items.Count == _items.Count;
        if (same) for (int i = 0; i < items.Count; i++) if (!ReferenceEquals(items[i], _items[i]) || !Equals(_keySelector(items[i]), _keys[i])) { same = false; break; }
        if (same) return;
        var old = new Dictionary<object, (Widget view, T item)>();
        for (int i = 0; i < _keys.Count; i++) if (!old.ContainsKey(_keys[i])) old[_keys[i]] = (_views[i], _items[i]);
        var newKeys = new List<object>(items.Count); var newViews = new List<Widget>(items.Count); var newItems = new List<T>(items.Count);
        foreach (var item in items)
        {
            var key = _keySelector(item); Widget view;
            if (old.TryGetValue(key, out var entry) && ReferenceEquals(entry.item, item)) view = entry.view;
            else { view = _viewFactory(item); if (view != null && string.IsNullOrEmpty(view.Name)) view.Name = "item." + key; }
            newKeys.Add(key); newViews.Add(view); newItems.Add(item);
        }
        _keys.Clear(); _keys.AddRange(newKeys); _views.Clear(); _views.AddRange(newViews); _items.Clear(); _items.AddRange(newItems);
        Clear();
        foreach (var v in newViews) if (v != null) Add(v);
    }
}

/// <summary>
/// Keyed list: pulls items through a binding, reconciles children by key (reuse / create / remove) and keeps the
/// order and item widget instances stable across frames. Child widgets are arranged by the base StackPanel.
/// </summary>
public class KeyedList<T> : StackPanel
{
    private Func<T, object> _keySelector;
    private Func<T, Widget> _viewFactory;
    private readonly List<object> _keys = new();
    private readonly List<Widget> _views = new();
    private readonly List<T> _items = new();
    private bool _reconcilePending;
    private IReadOnlyList<T> _pendingItems;

    public IReadOnlyList<Widget> Views => _views;
    public IReadOnlyList<T> Items => _items;
    public int Count => _items.Count;

    public KeyedList(Func<T, object> keySelector, Func<T, Widget> viewFactory)
    {
        _keySelector = keySelector; _viewFactory = viewFactory;
    }

    /// <summary>Binds the list to a source evaluated once per frame. Items are pulled every frame; the keyed reconcile only runs when keys or item references change.</summary>
    public void BindItems(Func<IReadOnlyList<T>> source)
    {
        AddBinding(() => { _pendingItems = source() ?? Array.Empty<T>(); _reconcilePending = true; Reconcile(); });
    }

    public void SetItems(IReadOnlyList<T> items) { _pendingItems = items ?? Array.Empty<T>(); _reconcilePending = true; Reconcile(); }

    public void Reconcile()
    {
        if (!_reconcilePending) return;
        _reconcilePending = false;
        var items = _pendingItems ?? Array.Empty<T>();
        bool same = items.Count == _items.Count;
        if (same)
        {
            for (int i = 0; i < items.Count; i++)
                if (!ReferenceEquals(items[i], _items[i]) || !Equals(_keySelector(items[i]), _keys[i])) { same = false; break; }
        }
        if (same) return;

        var old = new Dictionary<object, (Widget view, T item)>();
        for (int i = 0; i < _keys.Count; i++) if (!old.ContainsKey(_keys[i])) old[_keys[i]] = (_views[i], _items[i]);

        var newKeys = new List<object>(items.Count);
        var newViews = new List<Widget>(items.Count);
        var newItems = new List<T>(items.Count);
        foreach (var item in items)
        {
            var key = _keySelector(item);
            Widget view;
            if (old.TryGetValue(key, out var entry) && ReferenceEquals(entry.item, item)) view = entry.view;
            else
            {
                view = _viewFactory(item);
                if (view != null && string.IsNullOrEmpty(view.Name)) view.Name = "item." + key;
            }
            newKeys.Add(key); newViews.Add(view); newItems.Add(item);
        }
        _keys.Clear(); _keys.AddRange(newKeys);
        _views.Clear(); _views.AddRange(newViews);
        _items.Clear(); _items.AddRange(newItems);
        Clear();
        foreach (var v in newViews) if (v != null) Add(v);
        OnReconciled();
    }

    protected virtual void OnReconciled() { }
}
