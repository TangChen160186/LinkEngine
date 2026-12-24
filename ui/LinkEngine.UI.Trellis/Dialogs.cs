using System.Numerics;
using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

/// <summary>Modal dialog content: title, word-wrapped message and a right-aligned button row. Laid out by <see cref="Dialogs"/>.</summary>
public sealed class DialogPanel : FreePanel
{
    private readonly string _title, _message;
    private readonly List<string> _lines = new();
    private readonly List<Button> _buttons = new();
    private float _lineHeight;
    private const float PadX = 20f, PadTop = 16f, PadBottom = 16f, ButtonH = 28f, ButtonGap = 8f, MessageGap = 12f;

    public DialogPanel(string title, string message, float width)
    {
        _title = title ?? ""; _message = message ?? "";
        Name = "dialog.panel";
        Width = Length.Px(width);
        CornerRadius = 8f;
    }

    public void AddButton(string label, Action action, string name, ButtonVariant variant = ButtonVariant.Default)
    {
        var b = new Button(label, () => action?.Invoke(), variant) { Name = name, Focusable = true };
        _buttons.Add(b);
        Add(b);
    }

    private void Wrap(IFontProvider fonts, float fs)
    {
        _lines.Clear();
        var f = fonts.Get(fs);
        _lineHeight = f.LineHeight;
        float maxW = Width.Value - PadX * 2f;
        foreach (var raw in (_message ?? "").Split('\n'))
        {
            var words = raw.Split(' ');
            string cur = "";
            foreach (var word in words)
            {
                string cand = cur.Length == 0 ? word : cur + " " + word;
                if (f.Measure(cand) <= maxW) { cur = cand; continue; }
                if (cur.Length > 0) { _lines.Add(cur); cur = ""; }
                if (f.Measure(word) > maxW)
                {
                    string part = "";
                    foreach (char ch in word) { if (part.Length > 0 && f.Measure(part + ch) > maxW) { _lines.Add(part); part = ""; } part += ch; }
                    cur = part;
                }
                else cur = word;
            }
            _lines.Add(cur);
        }
    }

    private float TitleLineH => Runtime?.Painter.LineHeight(Ui.Theme.BaseFontSize + 1f, true) ?? (_lineHeight + 4f);

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        float msgFs = MathF.Max(12f, t.BaseFontSize - 1f);
        if (Runtime != null) Wrap(Runtime.Fonts, msgFs);
        float titleH = TitleLineH;
        float msgH = _lines.Count * _lineHeight;
        float h = PadTop + (_title.Length > 0 ? titleH + 6f : 0f) + msgH + MessageGap + ButtonH + PadBottom;
        return new Vector2(Width.Value, MathF.Ceiling(h));
    }

    protected override void ArrangeCore(UiRect rect)
    {
        float msgFs = MathF.Max(12f, (Ui?.Theme.BaseFontSize ?? 16f) - 1f);
        float titleH = TitleLineH;
        float msgH = _lines.Count * _lineHeight;
        float y = rect.Y + PadTop + (PadTop > 0 ? 0 : 0);
        float buttonsBottom = MeasureContentHeight();
        float bwTotal = 0f;
        foreach (var b in _buttons)
        {
            var m = b.Measure(BoxConstraints.Tight(0, ButtonH));
            b.Measure(BoxConstraints.Loose(400, ButtonH));
            float bw = MathF.Max(84f, MathF.Min(160f, b.DesiredSize.X));
            bwTotal += bw + ButtonGap;
        }
        bwTotal = MathF.Max(0f, bwTotal - ButtonGap);
        float bx = rect.Right - PadX - bwTotal;
        float by = rect.Y + buttonsBottom - ButtonH - PadBottom;
        foreach (var b in _buttons)
        {
            b.Measure(BoxConstraints.Loose(400, ButtonH));
            float bw = MathF.Max(84f, MathF.Min(160f, b.DesiredSize.X));
            b.Measure(BoxConstraints.Tight(bw, ButtonH));
            b.Arrange(new UiRect(bx, by, bw, ButtonH));
            bx += bw + ButtonGap;
        }
    }

    private float MeasureContentHeight()
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        float msgFs = MathF.Max(12f, t.BaseFontSize - 1f);
        if (Runtime != null) Wrap(Runtime.Fonts, msgFs);
        float titleH = TitleLineH;
        float msgH = _lines.Count * _lineHeight;
        return PadTop + (_title.Length > 0 ? titleH + 6f : 0f) + msgH + MessageGap + ButtonH + PadBottom;
    }

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        float r = 8f;
        p.Shadow(new UiRect(Bounds.X, Bounds.Y + 6f, Bounds.W, Bounds.H), r, 24f, 0.55f);
        p.FillRect(Bounds, t.PopupBg, r);
        p.StrokeRect(Bounds, t.BorderStrong, 1f, r);
        float x = Bounds.X + PadX, w = Bounds.W - PadX * 2f, y = Bounds.Y + PadTop;
        if (_title.Length > 0)
        {
            float titleFs = t.BaseFontSize + 1f;
            p.Label(_title, x, y + (TitleLineH - p.LineHeight(titleFs, true)) * 0.5f, w, t.Text, titleFs, true);
            y += TitleLineH + 6f;
        }
        float msgFs = MathF.Max(12f, t.BaseFontSize - 1f);
        foreach (var line in _lines) { p.Label(line, x, y, w, t.TextDim, msgFs); y += _lineHeight; }
    }
}

/// <summary>Modal dialog factories built on the overlay service (centered, scrim, Esc/outside = cancel, focus scope).</summary>
public static class Dialogs
{
    public static OverlayHandle Confirm(UiRuntime ui, string title, string message, string confirmText, string cancelText, Action onConfirm, Action onCancel = null, float width = 400f, string confirmName = "dialog.confirm", string cancelName = "dialog.cancel")
    {
        var panel = new DialogPanel(title, message, width);
        OverlayHandle handle = null;
        bool confirmed = false;
        panel.AddButton(cancelText, () => { handle?.Close(); onCancel?.Invoke(); }, cancelName);
        panel.AddButton(confirmText, () => { confirmed = true; handle?.Close(); onConfirm?.Invoke(); }, confirmName, ButtonVariant.Primary);
        handle = ui.Overlay.Show(panel, new OverlayOptions
        {
            Kind = OverlayKind.Modal, Centered = true, Dim = 0.35f, CloseOnEscape = true, CloseOnOutsidePress = true,
            Closed = () => { if (!confirmed) onCancel?.Invoke(); }
        });
        return handle;
    }

    public static OverlayHandle Alert(UiRuntime ui, string title, string message, string okText = "OK", float width = 400f, Action onClose = null)
    {
        var panel = new DialogPanel(title, message, width);
        OverlayHandle handle = null;
        panel.AddButton(okText, () => handle?.Close(), "dialog.ok", ButtonVariant.Primary);
        handle = ui.Overlay.Show(panel, new OverlayOptions
        {
            Kind = OverlayKind.Modal, Centered = true, Dim = 0.35f, CloseOnEscape = true, CloseOnOutsidePress = true,
            Closed = () => onClose?.Invoke()
        });
        return handle;
    }
}
