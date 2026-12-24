using System.Numerics;
using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

/// <summary>Plain data describing one menu entry.</summary>
public sealed class MenuItemModel
{
    public string Text = "";
    public string Icon;
    public string Shortcut;
    public Action Action;
    public bool Separator;
    public bool Enabled = true;
    public Func<bool> Checked;
    /// <summary>Explicit automation region name (overrides prefix + index).</summary>
    public string Name;

    public MenuItemModel() { }
    public MenuItemModel(string text, Action action = null) { Text = text; Action = action; }
    public static MenuItemModel Sep() => new() { Separator = true };
}

/// <summary>
/// Dropdown / context menu content. Rows are hover-highlighted and clicked through the overlay stack; every
/// non-separator item publishes a named region (<c>prefix + index</c>) for automation. Up/Down/Enter work while the
/// menu holds focus.
/// </summary>
public class MenuList : Widget
{
    private const float Pad = 5f;
    private const float SepH = 9f;

    private readonly List<MenuItemModel> _items;
    private readonly float _width;
    private readonly float _itemHeight;
    private readonly string _namePrefix;
    private int _hoverItem = -1;

    public IReadOnlyList<MenuItemModel> Items => _items;
    public float FontSize { get; set; }

    public MenuList(IEnumerable<MenuItemModel> items, float width = 236f, string itemNamePrefix = "menuitem.", float itemHeight = 28f)
    {
        _items = items?.Where(i => i != null).ToList() ?? new List<MenuItemModel>();
        _width = width; _namePrefix = itemNamePrefix ?? ""; _itemHeight = itemHeight;
        Focusable = true; Name = "menu.list";
    }

    private float Size => ControlMetrics.TextSize(this, FontSize);

    private int ItemNumber(int visualRow)
    {
        int n = 0;
        for (int i = 0; i < visualRow && i < _items.Count; i++) if (!_items[i].Separator) n++;
        return n;
    }

    private float RowHeight(int i) => _items[i].Separator ? SepH : _itemHeight;

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var p = Runtime?.Painter; var t = Ui?.Theme ?? UiTheme.Graphite();
        float fs = Size; float w = _width;
        if (p != null)
        {
            foreach (var it in _items)
            {
                if (it.Separator) continue;
                float tw = p.TextWidth(it.Text ?? "", fs);
                float iw = 26f;
                float sw = string.IsNullOrEmpty(it.Shortcut) ? 0f : p.TextWidth(it.Shortcut, MathF.Max(10f, fs - 2f), false, true) + 24f;
                w = MathF.Max(w, 10f + iw + tw + sw + 12f);
            }
        }
        float h = Pad * 2f; foreach (var it in _items) h += RowHeight(_items.IndexOf(it));
        return new Vector2(w, h);
    }

    private int ItemAt(Vector2 pos)
    {
        if (!Bounds.Contains(pos)) return -1;
        float y = Bounds.Y + Pad;
        for (int i = 0; i < _items.Count; i++)
        {
            float rh = RowHeight(i);
            if (pos.Y >= y && pos.Y < y + rh) return _items[i].Separator || !_items[i].Enabled ? -1 : i;
            y += rh;
        }
        return -1;
    }

    public override void OnPointerMove(PointerEvent e)
    {
        int h = ItemAt(e.Position);
        if (h != _hoverItem) _hoverItem = h;
    }

    public override void OnPointerEnter() { _hoverItem = -1; }

    private void Invoke(int itemIndex)
    {
        if (itemIndex < 0 || itemIndex >= _items.Count) return;
        var item = _items[itemIndex];
        if (item.Separator || !item.Enabled) return;
        var handle = Ui?.Overlay.HandleFor(this);
        handle?.Close();
        item.Action?.Invoke();
    }

    public override void OnClick(PointerEvent e)
    {
        int idx = ItemAt(e.Position);
        if (idx >= 0) { e.Handle(); Invoke(idx); }
    }

    private int NextEnabled(int from, int dir)
    {
        int n = _items.Count; if (n == 0) return -1;
        for (int step = 1; step <= n; step++)
        {
            int i = ((from + dir * step) % n + n) % n;
            if (!_items[i].Separator && _items[i].Enabled) return i;
        }
        return -1;
    }

    public override void OnKeyDown(KeyEvent e)
    {
        if (!IsFocused) return;
        if (e.Key == UiKey.Down) { _hoverItem = NextEnabled(_hoverItem < 0 ? -1 : _hoverItem, 1); e.Handle(); }
        else if (e.Key == UiKey.Up) { _hoverItem = NextEnabled(_hoverItem < 0 ? 0 : _hoverItem, -1); e.Handle(); }
        else if (e.Key == UiKey.Enter && _hoverItem >= 0) { e.Handle(); Invoke(_hoverItem); }
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        float r = t.CornerRadius + 1f;
        p.Shadow(new UiRect(Bounds.X, Bounds.Y + 3f, Bounds.W, Bounds.H), r, 16f, 0.55f);
        p.FillRect(Bounds, t.MenuBg, r);
        p.StrokeRect(Bounds, t.BorderStrong, 1f, r);
        float fs = Size;
        float smallFs = MathF.Max(10f, fs - 2f);
        float y = Bounds.Y + Pad;
        int number = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            float rh = RowHeight(i);
            var row = new UiRect(Bounds.X + 4f, y, Bounds.W - 8f, rh);
            if (it.Separator)
            {
                p.FillRect(new UiRect(row.X + 6f, y + SepH * 0.5f, row.W - 12f, 1f), t.Border);
                y += rh; continue;
            }
            bool hover = i == _hoverItem && it.Enabled;
            if (hover) p.FillRect(row, t.Hover, MathF.Max(2f, t.CornerRadius - 1f));
            var fg = it.Enabled ? t.Text : t.TextDisabled;
            float cy = row.Center.Y;
            bool isChecked = it.Checked != null && it.Checked();
            if (isChecked) p.DrawIcon("check", row.X + 7f, cy - 7f, 14f, t.Accent);
            else if (!string.IsNullOrEmpty(it.Icon)) p.DrawIcon(it.Icon, row.X + 7f, cy - 8f, 16f, it.Enabled ? t.TextDim : t.TextDisabled);
            string text = it.Text ?? "";
            float shortcutW = string.IsNullOrEmpty(it.Shortcut) ? 0f : p.TextWidth(it.Shortcut, smallFs, false, true) + 18f;
            p.Label(text, row.X + 30f, p.TextCenterY(cy, fs), MathF.Max(0f, row.W - 34f - shortcutW), fg, fs);
            if (!string.IsNullOrEmpty(it.Shortcut)) p.Label(it.Shortcut, row.Right - shortcutW, p.TextCenterY(cy, smallFs), shortcutW - 8f, t.TextDim, smallFs, false, true, 2);
            if (!string.IsNullOrEmpty(it.Name)) PublishRegion(it.Name, row);
            else if (!string.IsNullOrEmpty(_namePrefix)) PublishRegion(_namePrefix + number, row);
            number++;
            y += rh;
        }
    }
}

/// <summary>Convenience openers for menu overlays.</summary>
public static class MenuPopup
{
    public static OverlayHandle Show(UiRuntime ui, UiRect anchorRect, IEnumerable<MenuItemModel> items, float width = 236f, string itemNamePrefix = "menuitem.", bool flip = false, float gap = 0f)
    {
        var list = new MenuList(items, width, itemNamePrefix) { Name = "popup.root" };
        return ui.Overlay.Show(list, new OverlayOptions
        {
            Kind = OverlayKind.Dismissable, AnchorRect = anchorRect, Gap = gap, Flip = flip, ClampToViewport = true, AutoFocus = true, CloseOnOutsidePress = true,
            Closed = () => { if (ui.Focused == list) ui.FocusWidget(null); }
        });
    }

    public static OverlayHandle ShowAtPointer(UiRuntime ui, IEnumerable<MenuItemModel> items, float width = 220f, string itemNamePrefix = "menuitem.")
    {
        var list = new MenuList(items, width, itemNamePrefix) { Name = "popup.root" };
        return ui.Overlay.Show(list, new OverlayOptions
        {
            Kind = OverlayKind.Dismissable, AtPointer = true, Gap = 0f, Flip = true, ClampToViewport = true, AutoFocus = true, CloseOnOutsidePress = true,
            Closed = () => { if (ui.Focused == list) ui.FocusWidget(null); }
        });
    }
}
