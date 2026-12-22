using System.Numerics;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>Menu entry definition for the editor's Paper overlay menus (plain data; separators do not consume an index).</summary>
internal sealed class MenuItemDef
{
    public string Text { get; set; } = "";
    public string Icon { get; set; }
    public string Shortcut { get; set; }
    public Action Action { get; set; }
    public bool Separator { get; set; }
    public bool Enabled { get; set; } = true;
    public Func<bool> Checked { get; set; }

    public MenuItemDef() { }
    public MenuItemDef(string text, Action action = null, string shortcut = null, string icon = null) { Text = text; Action = action; Shortcut = shortcut; Icon = icon; }
    public static MenuItemDef Sep() => new() { Separator = true };
}

/// <summary>
/// Declarative dropdown/context menu built from Paper overlay elements: a <c>Backdrop</c> shield (closes on outside
/// press) + <c>PopupPanel</c> + <c>MenuItem</c> rows. The owner decides when the menu is open by calling
/// <see cref="Open"/> and calls <see cref="Build"/> every frame; rows are published as <c>menuitem.0..N</c> for automation
/// (separators are not numbered, matching the menu item order).
/// </summary>
internal sealed class EditorMenu
{
    private List<MenuItemDef> _items;
    private float _x, _y, _width;

    public bool IsOpen => _items != null;
    public string PopupId { get; set; } = "menu.popup";
    public string BackdropId { get; set; } = "menu.backdrop";
    public Vector2 Anchor => new(_x, _y);

    public void Open(float x, float y, IList<MenuItemDef> items, float width = 236f)
    {
        _x = x; _y = y; _width = width;
        _items = items != null ? new List<MenuItemDef>(items) : new List<MenuItemDef>();
    }

    public void Close() { _items = null; }

    public void Build(PaperUi ui)
    {
        if (_items == null) return;
        var t = ui.Theme;
        const float pad = 6f, itemH = 28f;
        float h = pad * 2f;
        foreach (var it in _items) h += it.Separator ? 9f : itemH;
        float x = Math.Clamp(_x, 4f, MathF.Max(4f, ui.Width - _width - 4f));
        float y = _y;
        if (y + h > ui.Height - 4f) y = MathF.Max(4f, ui.Height - h - 4f);
        ui.Backdrop(BackdropId, Close);
        using (ui.PopupPanel(PopupId, x, y, _width).Name("popup.root").Padding(4, pad).Gap(0).Enter())
        {
            int itemIndex = 0, elementIndex = 0;
            foreach (var it in _items)
            {
                if (it.Separator)
                {
                    ui.Box("menu.sep", elementIndex++).Height(9f).Width(UnitValue.Stretch()).IsNotInteractable()
                        .DrawForeground((dl, r) => dl.DrawRect(r.X + 4f, r.Y + 4f, r.W - 8f, 1f, t.Border));
                    continue;
                }
                var captured = it;
                int idx = itemIndex++;
                elementIndex++;
                var row = ui.MenuItem("menu.item", idx, captured.Text, () => { Close(); captured.Action?.Invoke(); },
                    captured.Shortcut, captured.Icon, captured.Enabled, captured.Checked?.Invoke() ?? false, itemH);
                row.Height(itemH).Name("menuitem." + idx);
            }
        }
    }
}

/// <summary>Paper authoring helpers shared by editor panels: absolute placement with label/icon semantics plus canvas paint helpers.</summary>
internal static class Eui
{
    /// <summary>Single-line label at local (x, y) with optional width (ellipsis when clipped) and 0=left / 1=center / 2=right alignment.</summary>
    public static UiBuilder TextAt(this PaperUi ui, string id, string text, float x, float y, float width, UiColor? color = null, float fontSize = 0f, bool bold = false, bool mono = false, int align = 0, bool clip = true)
    {
        var t = ui.Theme;
        var b = ui.Box(id).Position(x, y).Text(text ?? "").FontSize(fontSize <= 0f ? t.BaseFontSize : fontSize).TextColor(color ?? t.Text).Bold(bold).Mono(mono).IsNotInteractable();
        if (width > 0f) { b.Width(width); if (clip) b.TextTruncate(); }
        if (align == 1) b.Alignment(UiTextAlignment.TopCenter);
        else if (align == 2) b.Alignment(UiTextAlignment.TopRight);
        return b;
    }

    /// <summary>Absolute icon element at local (x, y).</summary>
    public static UiBuilder IconAt(this PaperUi ui, string id, string icon, float x, float y, float size, UiColor color)
        => ui.Box(id).Position(x, y).Size(size).Icon(icon, size, color).IsNotInteractable();

    /// <summary>Top y that vertically centres a single line of text around <paramref name="cy"/>.</summary>
    public static float CenterY(this PaperUi ui, float cy, float fontSize = 0f, bool bold = false, bool mono = false)
        => UiTextDrawing.TextCenterY(ui.Fonts, cy, fontSize <= 0f ? ui.Theme.BaseFontSize : fontSize, bold, mono);

    /// <summary>Button placed at a rectangle (uses Paper's Button widget with all of its states/transition/tooltip).</summary>
    public static UiBuilder ButtonAt(this PaperUi ui, string id, RectF r, string label, Action onClick, ButtonVariant variant = ButtonVariant.Default, string icon = null, string tooltip = null, bool enabled = true)
        => ui.Button(id, label, onClick, variant, icon, tooltip, enabled).Position(r.X, r.Y).Size(r.W, r.H);

    /// <summary>Icon button placed at a rectangle (square glyph in a custom-sized hit box).</summary>
    public static UiBuilder IconButtonAt(this PaperUi ui, string id, RectF r, string icon, Action onClick, bool toggled = false, bool enabled = true, UiColor? tint = null, float iconSize = 15f, string tooltip = null)
    {
        var t = ui.Theme;
        UiColor fg = toggled ? t.Accent : (tint ?? t.Text);
        var b = ui.Box(id).Position(r.X, r.Y).Size(r.W, r.H).Rounded(MathF.Max(2f, t.CornerRadius - 2f)).Icon(icon, iconSize, fg)
            .BackgroundColor(toggled ? t.AccentSoft : UiColor.Transparent).TextColor(fg).Transition(UiProp.BackgroundColor, 0.09f);
        b.Hovered.BackgroundColor(t.Hover).End();
        b.Active.BackgroundColor(t.Pressed).End();
        if (toggled) b.Border(t.Accent, 1f);
        if (!enabled) { b.Disabled().Opacity(0.45f).IsNotInteractable(); }
        else if (onClick != null) b.OnClick(onClick);
        if (tooltip != null) b.Tooltip(tooltip);
        return b;
    }

    /// <summary>Hoverable custom-painted box: borderless element with hover/active background states and a click handler.</summary>
    public static UiBuilder RowButtonAt(this PaperUi ui, string id, RectF r, UiColor normal, UiColor hover, Action onClick, float radius = 4f, bool selected = false)
    {
        var t = ui.Theme;
        var b = ui.Box(id).Position(r.X, r.Y).Size(r.W, r.H).Rounded(radius).BackgroundColor(selected ? t.Selection : normal);
        if (!selected) b.Hovered.BackgroundColor(hover).End();
        if (onClick != null) b.OnClick(onClick);
        return b;
    }
}

/// <summary>Read-only view of the Paper input device for raw-polled canvas panels (same frame states as PaperUi).</summary>
internal readonly struct CanvasInput
{
    private readonly PaperUi _ui;
    public CanvasInput(PaperUi ui) { _ui = ui; }
    public Vector2 Mouse => _ui.PointerPosition;
    public Vector2 Scroll => _ui.Wheel;
    public bool LeftDown => _ui.LeftDown;
    public bool LeftPressed => _ui.LeftPressed;
    public bool LeftReleased => _ui.LeftReleased;
    public bool RightDown => _ui.RightDown;
    public bool RightPressed => _ui.RightPressed;
    public bool MiddleDown => _ui.MiddleDown;
    public bool MiddlePressed => _ui.MiddlePressed;
    public bool DoubleClick => _ui.DoubleClick;
    public bool Shift => _ui.ShiftDown;
    public bool Ctrl => _ui.CtrlDown;
    public bool Alt => _ui.AltDown;
    public bool KeyPressed(LinkEngine.Core.Key key) => _ui.IsKeyPressed(InputRouter.ToUiKey(key));
    public bool KeyDown(LinkEngine.Core.Key key) => _ui.IsKeyDown(InputRouter.ToUiKey(key));
}

/// <summary>
/// Paint helpers for Paper <c>Draw</c> callbacks. Canvas-style editor areas (scene viewport, trees, timelines, node
/// graphs) emit their immediate-mode visuals straight into the Paper display list (<see cref="PaperUi.DrawList"/>)
/// while the surrounding controls stay regular Paper elements. Callers push/pop their clip rect inside the callback.
/// </summary>
internal static class Canvas
{
    public static void Rect(UiDrawList dl, float x, float y, float w, float h, UiColor color, float radius = 0f) => dl.DrawRect(x, y, w, h, color, radius);
    public static void Stroke(UiDrawList dl, float x, float y, float w, float h, UiColor color, float thickness = 1f, float radius = 0f) => dl.DrawStroke(x, y, w, h, color, thickness, radius);
    public static void Shadow(UiDrawList dl, float x, float y, float w, float h, float radius, float blur, float opacity = 1f) => dl.DrawShadow(x, y, w, h, radius, blur, opacity);
    public static void Line(UiDrawList dl, float x0, float y0, float x1, float y1, UiColor color, float thickness = 1.5f) => dl.DrawLine(x0, y0, x1, y1, color, thickness);
    public static void Circle(UiDrawList dl, float cx, float cy, float r, UiColor color) => dl.DrawCircle(cx, cy, r, color);
    public static void RotRect(UiDrawList dl, float cx, float cy, float len, float thick, float angleRad, UiColor color) => dl.DrawRotatedRect(cx, cy, len, thick, angleRad, color);
    public static void Triangle(UiDrawList dl, Vector2 a, Vector2 b, Vector2 c, UiColor color) => dl.DrawTriangle(a, b, c, color);
    public static void Texture(UiDrawList dl, int texture, float x, float y, float w, float h, bool flipY = false, UiColor? tint = null, float radius = 0f, bool shadow = false, float u0 = 0f, float v0 = 0f, float u1 = 1f, float v1 = 1f)
    {
        if (shadow) dl.DrawShadow(x, y, w, h, radius, 8f, 0.8f);
        dl.DrawTexture(texture, x, y, w, h, tint, radius, flipY, u0, v0, u1, v1);
    }

    /// <summary>Single-line text with width/ellipsis/alignment (0 left, 1 center, 2 right). Mirrors label semantics on a raw draw list.</summary>
    public static float Label(PaperUi ui, string text, float x, float y, float width, UiColor color, float fontSize = 0f, bool bold = false, bool mono = false, int align = 0, bool clip = true)
    {
        text ??= "";
        var t = ui.Theme;
        float size = fontSize <= 0f ? t.BaseFontSize : fontSize;
        if (width > 0f && clip) text = UiTextDrawing.Ellipsis(ui.Fonts, text, width, size, bold, mono);
        var font = ui.Fonts.Get(size, bold, mono);
        float tw = font.Measure(text);
        float dx = x;
        if (width > 0f) { if (align == 1) dx = x + (width - tw) * 0.5f; else if (align == 2) dx = x + width - tw; }
        UiTextDrawing.DrawText(ui.DrawList, font, text, dx, y, color);
        return tw;
    }

    /// <summary>Plain text without width/ellipsis.</summary>
    public static float Text(PaperUi ui, string text, float x, float y, UiColor color, float fontSize = 0f, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float size = fontSize <= 0f ? ui.Theme.BaseFontSize : fontSize;
        var font = ui.Fonts.Get(size, bold, mono);
        UiTextDrawing.DrawText(ui.DrawList, font, text, x, y, color);
        return font.Measure(text);
    }

    public static float TextWidth(PaperUi ui, string text, float fontSize = 0f, bool bold = false, bool mono = false)
        => string.IsNullOrEmpty(text) ? 0f : ui.Fonts.Get(fontSize <= 0f ? ui.Theme.BaseFontSize : fontSize, bold, mono).Measure(text);

    public static string Ellipsis(PaperUi ui, string text, float maxWidth, float fontSize = 0f, bool bold = false, bool mono = false)
        => UiTextDrawing.Ellipsis(ui.Fonts, text, maxWidth, fontSize <= 0f ? ui.Theme.BaseFontSize : fontSize, bold, mono);

    public static float CenterY(PaperUi ui, float cy, float fontSize = 0f, bool bold = false, bool mono = false)
        => UiTextDrawing.TextCenterY(ui.Fonts, cy, fontSize <= 0f ? ui.Theme.BaseFontSize : fontSize, bold, mono);
}
