using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

/// <summary>
/// Per-frame description of one element. Elements are rebuilt every frame by the immediate builder; identity (and
/// persistent style / storage / interaction state) lives in <see cref="PaperUi"/> keyed by <see cref="Id"/>.
/// </summary>
internal sealed class UiElementData
{
    public int Index;
    public int Id;
    public int Parent = -1;
    public string StringId = "";
    public int IntId;
    public int Line;
    public readonly List<int> Children = new();

    public UiLayoutStyle Layout = UiLayoutStyle.Default;
    public UiLayoutNode LayoutNode;
    public UiStyleDecl Decl = new();

    // content
    public string Text;
    public UiTextLayout TextLayout;
    public string IconName;
    public float IconSize;
    public UiColor? IconColor;
    /// <summary>Explicit public name for element lookup (overrides the string id when set).</summary>
    public string Name;

    // behaviour flags
    public bool Interactable = true;
    public bool Focusable;
    public bool Disabled;
    public bool HookToParent;
    public bool StopPropagation;
    public bool StopDragPropagation;
    public bool ClipChildren;
    public bool Scrollable;
    public bool VisuallyHidden;
    public float ScrollLine = 42f;
    public Func<float> ScrollGet;
    public Action<float> ScrollSet;
    public float ScrollOffset, MaxScroll, ContentExtent;
    public string Tooltip;
    public Func<float, float, (float W, float H)?> ContentSizer;

    // resolved layout output
    public bool LaidOut;
    public UiRect Rect, ContentRect, ClipRect;
    public int EffectiveLayer, Layer;
    public UiElementStyle Style;
    public float EffectiveOpacity = 1f;
    public float ParentOpacity = 1f;

    // interaction state for this frame
    public bool Hovered, Active, Focused, Dragging, FocusWithin;

    // callbacks (one per kind, later registration wins — same as Paper)
    public Action<UiClickEvent> OnClick, OnDoubleClick, OnRightClick, OnPress, OnRelease, OnDoubleClickRaw;
    public Action<UiDragEvent> OnDragStart, OnDragging, OnDragEnd;
    public Action<UiElementEvent> OnHover, OnEnter, OnLeave;
    public Action<UiScrollEvent> OnScroll;
    public Action<UiKeyEvent> OnKeyPressed;
    public Action<UiTextInputEvent> OnTextInput;
    public Action<UiFocusEvent> OnFocusChange;
    public Action<UiRect> OnPostLayout;
    public Action<UiDrawList, UiRect> Draw, DrawForeground;
}

/// <summary>Persistent data stored per element id across frames (rect cache, hover timer, arbitrary user storage).</summary>
internal sealed class UiElementPersist
{
    public UiRect LastRect;
    public bool HasLastRect;
    public float HoverTime;
    public Dictionary<string, object> Storage;
}

/// <summary>One line produced by the text layout helper.</summary>
public sealed class UiTextLine
{
    public string Text = "";
    public float Width;
}
