using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

public enum UiDragPhase { Start, Dragging, End }

/// <summary>Pointer click / press / release payload. <see cref="Rect"/> is the source element's world rectangle.</summary>
public struct UiClickEvent
{
    public int ElementId;
    public UiRect Rect;
    public Vector2 PointerPos;
    public UiMouseButton Button;
    public bool DoubleClick;
}

/// <summary>Drag payload: press position, per-frame delta, accumulated delta and phase.</summary>
public struct UiDragEvent
{
    public int ElementId;
    public UiRect Rect;
    public Vector2 StartPos;
    public Vector2 PointerPos;
    public Vector2 Delta;
    public Vector2 TotalDelta;
    public UiDragPhase Phase;
}

public struct UiElementEvent
{
    public int ElementId;
    public UiRect Rect;
    public Vector2 PointerPos;
}

public struct UiScrollEvent
{
    public int ElementId;
    public UiRect Rect;
    public Vector2 PointerPos;
    public Vector2 Delta;
}

public struct UiKeyEvent
{
    public int ElementId;
    public UiKey Key;
    public bool Repeat;
}

public struct UiTextInputEvent
{
    public int ElementId;
    public string Text;
}

public struct UiFocusEvent
{
    public int ElementId;
    public bool Focused;
}
