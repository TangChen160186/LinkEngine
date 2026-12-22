using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

/// <summary>
/// Fluent per-element builder. Layout / visual / text / behaviour setters mutate the element declared for this frame.
/// Call <see cref="Enter"/> (e.g. <c>using (ui.Row("toolbar").Height(30).Enter()) { … }</c>) to make this element the
/// parent of elements created inside the block. Without <c>Enter</c> (or <c>using</c>) the builder is a leaf statement.
/// </summary>
public sealed class UiBuilder : IDisposable
{
    private readonly PaperUi _ui;
    private readonly int _index;
    private bool _entered;
    private bool _disposed;

    internal UiBuilder(PaperUi ui, int index) { _ui = ui; _index = index; }

    internal UiElementData D => _ui.Data(_index);
    public int ElementId => D.Id;
    /// <summary>Public name of this element (string id, or the explicit <see cref="Name"/> override).</summary>
    public string ElementName => !string.IsNullOrEmpty(D.Name) ? D.Name : D.StringId;
    public UiRect Rect => D.Rect;
    /// <summary>Rectangle this element had at the end of the previous finished frame.</summary>
    public UiRect LastBounds => _ui.Find(D.Id).Bounds;
    public bool IsHovered => _ui.IsElementHovered(D.Id);
    public bool IsActive => _ui.IsElementActive(D.Id);
    public bool IsFocused => _ui.IsElementFocused(D.Id);
    public bool IsDragging => _ui.IsElementDragging(D.Id);
    public bool IsDisabled => D.Disabled;

    // ================================================================ scope
    /// <summary>Makes this element the current parent until the returned scope is disposed.</summary>
    public IDisposable Enter() { if (!_entered) { _entered = true; _ui.PushElement(_index); } return this; }
    void IDisposable.Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_entered) { _entered = false; _ui.PopElement(_index); }
    }

    // ================================================================ layout
    public UiBuilder LayoutType(UiLayoutType layout) { D.Layout = D.Layout with { Layout = layout }; return this; }
    public UiBuilder Rows() => LayoutType(UiLayoutType.Row);
    public UiBuilder Columns() => LayoutType(UiLayoutType.Column);
    public UiBuilder Overlay() => LayoutType(UiLayoutType.Overlay);
    public UiBuilder Grid(int columns = 2) { D.Layout = D.Layout with { Layout = UiLayoutType.Grid, Columns = Math.Max(1, columns) }; return this; }
    public UiBuilder Columns(int columns) { D.Layout = D.Layout with { Columns = Math.Max(1, columns) }; return this; }
    public UiBuilder AlignItems(UiAlign align) { D.Layout = D.Layout with { AlignItems = align }; return this; }
    public UiBuilder AlignSelf(UiAlign align) { D.Layout = D.Layout with { AlignSelf = align }; return this; }
    public UiBuilder JustifyContent(UiJustify justify) { D.Layout = D.Layout with { Justify = justify }; return this; }
    public UiBuilder ReverseLayout(bool reverse = true) { D.Layout = D.Layout with { Reverse = reverse }; return this; }
    public UiBuilder Wrap(bool wrap = true) { D.Layout = D.Layout with { Wrap = wrap }; return this; }
    public UiBuilder Gap(float gap) { D.Layout = D.Layout with { Gap = MathF.Max(0f, gap) }; return this; }
    public UiBuilder LineGap(float gap) { D.Layout = D.Layout with { LineGap = MathF.Max(0f, gap), Wrap = true }; return this; }

    public UiBuilder Width(UnitValue width) { D.Layout = D.Layout with { Width = width }; return this; }
    public UiBuilder Height(UnitValue height) { D.Layout = D.Layout with { Height = height }; return this; }
    public UiBuilder Size(UnitValue width, UnitValue height) { D.Layout = D.Layout with { Width = width, Height = height }; return this; }
    public UiBuilder Size(UnitValue both) => Size(both, both);
    public UiBuilder MinWidth(UnitValue v) { D.Layout = D.Layout with { MinWidth = v }; return this; }
    public UiBuilder MaxWidth(UnitValue v) { D.Layout = D.Layout with { MaxWidth = v }; return this; }
    public UiBuilder MinHeight(UnitValue v) { D.Layout = D.Layout with { MinHeight = v }; return this; }
    public UiBuilder MaxHeight(UnitValue v) { D.Layout = D.Layout with { MaxHeight = v }; return this; }
    public UiBuilder AspectRatio(float ratio) { D.Layout = D.Layout with { AspectRatio = ratio }; return this; }

    public UiBuilder Padding(UnitValue all) { D.Layout = D.Layout with { Padding = new UiEdgeLengths(all) }; return this; }
    public UiBuilder Padding(UnitValue horizontal, UnitValue vertical) { D.Layout = D.Layout with { Padding = new UiEdgeLengths(horizontal, vertical) }; return this; }
    public UiBuilder Padding(UnitValue left, UnitValue top, UnitValue right, UnitValue bottom) { D.Layout = D.Layout with { Padding = new UiEdgeLengths(left, top, right, bottom) }; return this; }
    public UiBuilder PaddingLeft(UnitValue v) { var p = D.Layout.Padding; D.Layout = D.Layout with { Padding = p with { Left = v } }; return this; }
    public UiBuilder PaddingTop(UnitValue v) { var p = D.Layout.Padding; D.Layout = D.Layout with { Padding = p with { Top = v } }; return this; }
    public UiBuilder PaddingRight(UnitValue v) { var p = D.Layout.Padding; D.Layout = D.Layout with { Padding = p with { Right = v } }; return this; }
    public UiBuilder PaddingBottom(UnitValue v) { var p = D.Layout.Padding; D.Layout = D.Layout with { Padding = p with { Bottom = v } }; return this; }

    public UiBuilder Margin(UnitValue all) { D.Layout = D.Layout with { Margin = new UiEdgeLengths(all) }; return this; }
    public UiBuilder Margin(UnitValue horizontal, UnitValue vertical) { D.Layout = D.Layout with { Margin = new UiEdgeLengths(horizontal, vertical) }; return this; }
    public UiBuilder Margin(UnitValue left, UnitValue top, UnitValue right, UnitValue bottom) { D.Layout = D.Layout with { Margin = new UiEdgeLengths(left, top, right, bottom) }; return this; }
    public UiBuilder MarginLeft(UnitValue v) { var m = D.Layout.Margin; D.Layout = D.Layout with { Margin = m with { Left = v } }; return this; }
    public UiBuilder MarginTop(UnitValue v) { var m = D.Layout.Margin; D.Layout = D.Layout with { Margin = m with { Top = v } }; return this; }
    public UiBuilder MarginRight(UnitValue v) { var m = D.Layout.Margin; D.Layout = D.Layout with { Margin = m with { Right = v } }; return this; }
    public UiBuilder MarginBottom(UnitValue v) { var m = D.Layout.Margin; D.Layout = D.Layout with { Margin = m with { Bottom = v } }; return this; }

    public UiBuilder PositionType(UiPositionType type) { D.Layout = D.Layout with { Position = type }; return this; }
    /// <summary>Places a SelfDirected element at (x, y) relative to its parent's content box.</summary>
    public UiBuilder Position(UnitValue x, UnitValue y) { D.Layout = D.Layout with { Position = UiPositionType.SelfDirected, Left = x, Top = y }; return this; }
    public UiBuilder Left(UnitValue v) { D.Layout = D.Layout with { Position = UiPositionType.SelfDirected, Left = v }; return this; }
    public UiBuilder Top(UnitValue v) { D.Layout = D.Layout with { Position = UiPositionType.SelfDirected, Top = v }; return this; }
    public UiBuilder Right(UnitValue v) { D.Layout = D.Layout with { Position = UiPositionType.SelfDirected, Right = v }; return this; }
    public UiBuilder Bottom(UnitValue v) { D.Layout = D.Layout with { Position = UiPositionType.SelfDirected, Bottom = v }; return this; }
    public UiBuilder Visible(bool visible = true) { D.Layout = D.Layout with { Hidden = !visible }; return this; }
    public UiBuilder Clip() { D.ClipChildren = true; return this; }
    public UiBuilder Layer(int layer) { D.Layer = layer; return this; }
    public UiBuilder ContentSizer(Func<float, float, (float W, float H)?> sizer) { D.ContentSizer = sizer; return this; }
    public UiBuilder ContentSizer(float width, float height) { D.ContentSizer = (_, _) => (width, height); return this; }
    /// <summary>Enables vertical wheel scrolling with an external binding; content overflowing the element is clipped and shifted.</summary>
    public UiBuilder Scrollable(Func<float> get, Action<float> set, float line = 42f)
    {
        D.Scrollable = true; D.ClipChildren = true; D.ScrollGet = get; D.ScrollSet = set; D.ScrollLine = line > 0f ? line : 42f;
        return this;
    }
    /// <summary>Enables vertical wheel scrolling with scroll state stored on the element (read with <see cref="PaperUi.GetScrollOffset"/>).</summary>
    public UiBuilder Scrollable(float line = 42f)
    {
        D.Scrollable = true; D.ClipChildren = true; D.ScrollLine = line > 0f ? line : 42f;
        return this;
    }

    // ================================================================ visuals
    public UiBuilder BackgroundColor(UiColor color) { D.Decl.BackgroundColor = color; return this; }
    public UiBuilder Background(UiColor color) => BackgroundColor(color);
    public UiBuilder BorderColor(UiColor color) { D.Decl.BorderColor = color; return this; }
    public UiBuilder BorderWidth(float width) { D.Decl.BorderWidth = MathF.Max(0f, width); return this; }
    public UiBuilder Border(UiColor color, float width = 1f) { D.Decl.BorderColor = color; D.Decl.BorderWidth = width; return this; }
    public UiBuilder Rounded(float radius) { D.Decl.Rounded = MathF.Max(0f, radius); return this; }
    /// <summary>Drop shadow behind the element; <paramref name="color"/>'s alpha is the shadow opacity.</summary>
    public UiBuilder BoxShadow(UiColor color, float blur, float offsetX = 0f, float offsetY = 0f)
    {
        D.Decl.ShadowColor = color; D.Decl.ShadowBlur = MathF.Max(0f, blur); D.Decl.ShadowX = offsetX; D.Decl.ShadowY = offsetY; D.Decl.ShadowOpacity = color.A;
        return this;
    }
    public UiBuilder Opacity(float opacity) { D.Decl.Opacity = Math.Clamp(opacity, 0f, 1f); return this; }
    public UiBuilder Translate(float x, float y) { D.Decl.TranslateX = x; D.Decl.TranslateY = y; return this; }
    public UiBuilder TranslateX(float x) { D.Decl.TranslateX = x; return this; }
    public UiBuilder TranslateY(float y) { D.Decl.TranslateY = y; return this; }
    public UiBuilder Scale(float scale) { D.Decl.Scale = scale; return this; }
    public UiBuilder Transition(UiProp prop, float duration, UiEasing easing = UiEasing.CubicOut)
    {
        D.Decl.SetTransition(prop, duration, t => UiEasingFunctions.Evaluate(easing, t));
        return this;
    }
    public UiBuilder Transition(UiProp prop, float duration, Func<float, float> easing)
    {
        D.Decl.SetTransition(prop, duration, easing ?? (t => t));
        return this;
    }

    // ================================================================ text & icon
    public UiBuilder Text(string text) { D.Text = text; return this; }
    public UiBuilder FontSize(float size) { D.Decl.FontSize = MathF.Max(1f, size); return this; }
    public UiBuilder TextColor(UiColor color) { D.Decl.TextColor = color; return this; }
    public UiBuilder Bold(bool bold = true) { D.Decl.Bold = bold; return this; }
    public UiBuilder Mono(bool mono = true) { D.Decl.Mono = mono; return this; }
    public UiBuilder Font(bool bold, bool mono = false) { D.Decl.Bold = bold; D.Decl.Mono = mono; return this; }
    public UiBuilder Alignment(UiTextAlignment alignment) { D.Decl.TextAlignment = alignment; return this; }
    public UiBuilder TextCenter() => Alignment(UiTextAlignment.Center);
    public UiBuilder TextWrap(bool wrap = true) { D.Decl.TextWrap = wrap; return this; }
    public UiBuilder TextTruncate(bool truncate = true) { D.Decl.TextTruncate = truncate; return this; }
    public UiBuilder Icon(string name, float size = 16f, UiColor? color = null) { D.IconName = name; D.IconSize = size > 0f ? size : 16f; D.IconColor = color; return this; }

    // ================================================================ behaviour
    /// <summary>Overrides the public lookup name of this element (<see cref="PaperUi.Find(string)"/>).</summary>
    public UiBuilder Name(string name) { D.Name = name; return this; }
    /// <summary>Reparents this element to the root so it lays out in screen coordinates; pair with <c>Layer(LayerOverlay)</c> for overlays.</summary>
    public UiBuilder MoveToRoot() { _ui.MoveElementToRoot(_index); return this; }
    public UiBuilder Tooltip(string text) { D.Tooltip = text; return this; }
    public UiBuilder Disabled(bool disabled = true) { D.Disabled = disabled; return this; }
    public UiBuilder Enabled(bool enabled = true) { D.Disabled = !enabled; return this; }
    public UiBuilder Focusable(bool focusable = true) { D.Focusable = focusable; return this; }
    public UiBuilder TabIndex(int index) { D.Focusable = index >= 0; return this; }
    public UiBuilder IsNotInteractable() { D.Interactable = false; return this; }
    public UiBuilder HookToParent() { D.HookToParent = true; return this; }
    public UiBuilder StopPropagation() { D.StopPropagation = true; return this; }
    public UiBuilder StopDragPropagation() { D.StopDragPropagation = true; return this; }
    /// <summary>Custom painting of this element's foreground/background, invoked with the settled rectangle before children draw.</summary>
    public UiBuilder Draw(Action<UiDrawList, UiRect> draw) { D.Draw = draw; return this; }
    /// <summary>Custom painting invoked after this element's children draw.</summary>
    public UiBuilder DrawForeground(Action<UiDrawList, UiRect> draw) { D.DrawForeground = draw; return this; }

    // ================================================================ events
    public UiBuilder OnPress(Action handler) { D.OnPress = _ => handler(); return this; }
    public UiBuilder OnPress(Action<UiClickEvent> handler) { D.OnPress = handler; return this; }
    public UiBuilder OnRelease(Action handler) { D.OnRelease = _ => handler(); return this; }
    public UiBuilder OnRelease(Action<UiClickEvent> handler) { D.OnRelease = handler; return this; }
    public UiBuilder OnClick(Action handler) { D.OnClick = _ => handler(); return this; }
    public UiBuilder OnClick(Action<UiClickEvent> handler) { D.OnClick = handler; return this; }
    public UiBuilder OnDoubleClick(Action handler) { D.OnDoubleClick = _ => handler(); return this; }
    public UiBuilder OnDoubleClick(Action<UiClickEvent> handler) { D.OnDoubleClick = handler; return this; }
    public UiBuilder OnRightClick(Action handler) { D.OnRightClick = _ => handler(); return this; }
    public UiBuilder OnRightClick(Action<UiClickEvent> handler) { D.OnRightClick = handler; return this; }
    public UiBuilder OnDragStart(Action handler) { D.OnDragStart = _ => handler(); return this; }
    public UiBuilder OnDragStart(Action<UiDragEvent> handler) { D.OnDragStart = handler; return this; }
    public UiBuilder OnDragging(Action handler) { D.OnDragging = _ => handler(); return this; }
    public UiBuilder OnDragging(Action<UiDragEvent> handler) { D.OnDragging = handler; return this; }
    public UiBuilder OnDragEnd(Action handler) { D.OnDragEnd = _ => handler(); return this; }
    public UiBuilder OnDragEnd(Action<UiDragEvent> handler) { D.OnDragEnd = handler; return this; }
    public UiBuilder OnHover(Action handler) { D.OnHover = _ => handler(); return this; }
    public UiBuilder OnHover(Action<UiElementEvent> handler) { D.OnHover = handler; return this; }
    public UiBuilder OnEnter(Action handler) { D.OnEnter = _ => handler(); return this; }
    public UiBuilder OnEnter(Action<UiElementEvent> handler) { D.OnEnter = handler; return this; }
    public UiBuilder OnLeave(Action handler) { D.OnLeave = _ => handler(); return this; }
    public UiBuilder OnLeave(Action<UiElementEvent> handler) { D.OnLeave = handler; return this; }
    public UiBuilder OnScroll(Action handler) { D.OnScroll = _ => handler(); return this; }
    public UiBuilder OnScroll(Action<UiScrollEvent> handler) { D.OnScroll = handler; return this; }
    public UiBuilder OnKeyPressed(Action<UiKeyEvent> handler) { D.OnKeyPressed = handler; return this; }
    public UiBuilder OnKeyPressed(Action<UiKey> handler) { D.OnKeyPressed = e => handler(e.Key); return this; }
    public UiBuilder OnTextInput(Action<string> handler) { D.OnTextInput = e => handler(e.Text); return this; }
    public UiBuilder OnTextInput(Action<UiTextInputEvent> handler) { D.OnTextInput = handler; return this; }
    public UiBuilder OnFocusChange(Action<bool> handler) { D.OnFocusChange = e => handler(e.Focused); return this; }
    public UiBuilder OnFocusChange(Action<UiFocusEvent> handler) { D.OnFocusChange = handler; return this; }
    /// <summary>Invoked after layout with the element's settled rectangle (before input routing and painting).</summary>
    public UiBuilder OnPostLayout(Action<UiRect> handler) { D.OnPostLayout = handler; return this; }

    // ================================================================ state-driven styles
    public UiStateStyle Normal => new(_ui, _index, true);
    public UiStateStyle Hovered => new(_ui, _index, _ui.IsElementHovered(D.Id));
    public UiStateStyle Active => new(_ui, _index, _ui.IsElementActive(D.Id));
    public UiStateStyle Focused => new(_ui, _index, _ui.IsElementFocused(D.Id));
    public UiStateStyle If(bool condition) => new(_ui, _index, condition);
}

/// <summary>
/// Conditional style chain created from <see cref="UiBuilder.Hovered"/>, <c>Active</c>, <c>Focused</c>, <c>If</c> or
/// <c>Normal</c>. Setters only write to the element when the condition was true at call time, so the last declaration
/// in the chain wins. Call <see cref="End"/> to continue with the element builder.
/// </summary>
public sealed class UiStateStyle
{
    private readonly PaperUi _ui;
    private readonly int _index;
    private readonly bool _active;
    private UiElementData D => _ui.Data(_index);

    internal UiStateStyle(PaperUi ui, int index, bool active) { _ui = ui; _index = index; _active = active; }

    public UiBuilder End() => new(_ui, _index);
    public bool IsApplied => _active;

    public UiStateStyle BackgroundColor(UiColor color) { if (_active) D.Decl.BackgroundColor = color; return this; }
    public UiStateStyle BorderColor(UiColor color) { if (_active) D.Decl.BorderColor = color; return this; }
    public UiStateStyle BorderWidth(float width) { if (_active) D.Decl.BorderWidth = MathF.Max(0f, width); return this; }
    public UiStateStyle Border(UiColor color, float width = 1f) { if (_active) { D.Decl.BorderColor = color; D.Decl.BorderWidth = width; } return this; }
    public UiStateStyle Rounded(float radius) { if (_active) D.Decl.Rounded = MathF.Max(0f, radius); return this; }
    public UiStateStyle BoxShadow(UiColor color, float blur, float offsetX = 0f, float offsetY = 0f)
    {
        if (_active) { D.Decl.ShadowColor = color; D.Decl.ShadowBlur = MathF.Max(0f, blur); D.Decl.ShadowX = offsetX; D.Decl.ShadowY = offsetY; D.Decl.ShadowOpacity = color.A; }
        return this;
    }
    public UiStateStyle Opacity(float opacity) { if (_active) D.Decl.Opacity = Math.Clamp(opacity, 0f, 1f); return this; }
    public UiStateStyle TextColor(UiColor color) { if (_active) D.Decl.TextColor = color; return this; }
    public UiStateStyle FontSize(float size) { if (_active) D.Decl.FontSize = MathF.Max(1f, size); return this; }
    public UiStateStyle Bold(bool bold = true) { if (_active) D.Decl.Bold = bold; return this; }
    public UiStateStyle Mono(bool mono = true) { if (_active) D.Decl.Mono = mono; return this; }
    public UiStateStyle Translate(float x, float y) { if (_active) { D.Decl.TranslateX = x; D.Decl.TranslateY = y; } return this; }
    public UiStateStyle Scale(float scale) { if (_active) D.Decl.Scale = scale; return this; }
    public UiStateStyle Transition(UiProp prop, float duration, UiEasing easing = UiEasing.CubicOut)
    {
        if (_active) D.Decl.SetTransition(prop, duration, t => UiEasingFunctions.Evaluate(easing, t));
        return this;
    }
}
