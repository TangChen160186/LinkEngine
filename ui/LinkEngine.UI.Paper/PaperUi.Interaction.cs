using System.Numerics;
using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

// Hit testing, hover, press/click/drag, wheel, keyboard, focus and tooltip timing.
public sealed partial class PaperUi
{
    private int FindIndex(int elementId) => _indexById.TryGetValue(elementId, out int idx) ? idx : -1;

    private bool IsSelfOrDescendant(int candidateIdx, int ancestorIdx)
    {
        for (int i = candidateIdx; i >= 0; i = _elements[i].Parent) if (i == ancestorIdx) return true;
        return false;
    }

    private int HitTest(Vector2 pointer)
    {
        // reverse paint order: highest layer, later siblings, deeper children first
        for (int i = _paintOrder.Count - 1; i >= 0; i--)
        {
            int idx = _paintOrder[i];
            var e = _elements[idx];
            if (!e.Interactable || e.Disabled) continue;
            if (!e.Rect.Contains(pointer)) continue;
            if (!e.ClipRect.Contains(pointer)) continue;
            return idx;
        }
        return -1;
    }

    private UiElementEvent MakeElementEvent(UiElementData e, Vector2 pointer) => new() { ElementId = e.Id, Rect = e.Rect, PointerPos = pointer };

    private UiClickEvent MakeClickEvent(UiElementData e, Vector2 pointer, UiMouseButton button, bool doubleClick)
        => new() { ElementId = e.Id, Rect = e.Rect, PointerPos = pointer, Button = button, DoubleClick = doubleClick };

    private readonly HashSet<int> _hoverEnterScratch = new();

    private enum ClickKind { Press = 0, Release = 1, Click = 2, DoubleClick = 3, RightClick = 4 }

    private void HandleInteractions()
    {
        Vector2 mouse = PointerPosition;
        int hitIdx = HitTest(mouse);
        int prevHovered = _hoveredId;

        // ---- hover path: target element and every ancestor. Builder state queries read this next frame.
        _hoverEnterScratch.Clear();
        for (int i = hitIdx; i >= 0; i = _elements[i].Parent) _hoverEnterScratch.Add(_elements[i].Id);

        if (_hoverPath.Count > 0)
        {
            foreach (int id in _hoverPath)
            {
                if (_hoverEnterScratch.Contains(id)) continue;
                int idx = FindIndex(id);
                if (idx >= 0) _elements[idx].OnLeave?.Invoke(MakeElementEvent(_elements[idx], mouse));
                if (_persist.TryGetValue(id, out var p)) p.HoverTime = 0f;
            }
        }
        foreach (int id in _hoverEnterScratch)
        {
            if (_hoverPath.Contains(id)) continue;
            int idx = FindIndex(id);
            if (idx >= 0) _elements[idx].OnEnter?.Invoke(MakeElementEvent(_elements[idx], mouse));
        }
        _hoverPath.Clear();
        foreach (int id in _hoverEnterScratch) _hoverPath.Add(id);
        _hoveredId = hitIdx >= 0 ? _elements[hitIdx].Id : 0;

        if (hitIdx >= 0)
        {
            var he = _elements[hitIdx];
            he.OnHover?.Invoke(MakeElementEvent(he, mouse));
            if (!string.IsNullOrEmpty(he.Tooltip))
            {
                var p = Persist(he.Id);
                if (prevHovered != he.Id && !_hoverPath.Contains(prevHovered)) p.HoverTime = 0f;
                p.HoverTime += DeltaTime;
                if (p.HoverTime >= 0.35f) { _tooltipText = he.Tooltip; _tooltipPos = mouse; }
            }
        }

        // ---- left press
        if (LeftPressed)
        {
            _activeId = hitIdx >= 0 ? _elements[hitIdx].Id : 0;
            _draggingId = 0;
            _pressPos = mouse;
            _pressWasDouble = DoubleClick;
            if (hitIdx >= 0)
            {
                var he = _elements[hitIdx];
                RaiseBubbleClick(hitIdx, MakeClickEvent(he, mouse, UiMouseButton.Left, DoubleClick), ClickKind.Press);
                if (he.Focusable) SetFocusInternal(hitIdx);
                else ClearFocusInternal();
            }
            else ClearFocusInternal();
        }

        // ---- drag / hold while the left button stays down
        if (_activeId != 0 && LeftDown)
        {
            int actIdx = FindIndex(_activeId);
            if (actIdx < 0) { _activeId = 0; _draggingId = 0; }
            else
            {
                Vector2 total = mouse - _pressPos;
                if (_draggingId == 0)
                {
                    if (total.LengthSquared() >= 16f)
                    {
                        _draggingId = _activeId;
                        var ae = _elements[actIdx];
                        RaiseDrag(actIdx, new UiDragEvent { ElementId = ae.Id, Rect = ae.Rect, StartPos = _pressPos, PointerPos = mouse, Delta = PointerDelta, TotalDelta = total, Phase = UiDragPhase.Start });
                    }
                }
                else
                {
                    var de = _elements[actIdx];
                    RaiseDrag(actIdx, new UiDragEvent { ElementId = de.Id, Rect = de.Rect, StartPos = _pressPos, PointerPos = mouse, Delta = PointerDelta, TotalDelta = total, Phase = UiDragPhase.Dragging });
                }
            }
        }

        // ---- left release: drag end or click (release over the pressed element or one of its descendants)
        if (LeftReleased && _activeId != 0)
        {
            int actIdx = FindIndex(_activeId);
            if (_draggingId != 0)
            {
                if (actIdx >= 0)
                {
                    var de = _elements[actIdx];
                    RaiseDrag(actIdx, new UiDragEvent { ElementId = de.Id, Rect = de.Rect, StartPos = _pressPos, PointerPos = mouse, Delta = PointerDelta, TotalDelta = mouse - _pressPos, Phase = UiDragPhase.End });
                }
                _draggingId = 0; _activeId = 0;
            }
            else
            {
                if (actIdx >= 0 && hitIdx >= 0 && IsSelfOrDescendant(hitIdx, actIdx))
                {
                    var ae = _elements[actIdx];
                    var ev = MakeClickEvent(ae, mouse, UiMouseButton.Left, _pressWasDouble);
                    RaiseBubbleClick(actIdx, ev, ClickKind.Release);
                    if (_indexById.ContainsKey(_activeId) && _activeId == ae.Id)
                    {
                        RaiseBubbleClick(actIdx, ev, ClickKind.Click);
                        if (_pressWasDouble) RaiseBubbleClick(actIdx, ev, ClickKind.DoubleClick);
                    }
                }
                _activeId = 0;
            }
        }
        // safety: button no longer down and no edge arrived this frame -> drop stale press state
        if (_activeId != 0 && !LeftDown && !LeftReleased && !LeftPressed) { _activeId = 0; _draggingId = 0; }

        // ---- right click
        if (RightPressed && hitIdx >= 0)
        {
            var re = _elements[hitIdx];
            RaiseBubbleClick(hitIdx, MakeClickEvent(re, mouse, UiMouseButton.Right, false), ClickKind.RightClick);
        }

        // ---- wheel: innermost handler or scroll container consumes
        if (Wheel != Vector2.Zero && hitIdx >= 0)
        {
            for (int i = hitIdx; i >= 0; i = _elements[i].Parent)
            {
                var se = _elements[i];
                if (!se.Scrollable && se.OnScroll == null) continue;
                if (se.Scrollable)
                {
                    float cur = se.ScrollGet != null ? se.ScrollGet() : GetElementStorage(se.Id, "__scroll", 0f);
                    float next = Math.Clamp(cur - Wheel.Y * (se.ScrollLine > 0f ? se.ScrollLine : 42f), 0f, se.MaxScroll);
                    if (se.ScrollSet != null) se.ScrollSet(next); else SetElementStorage(se.Id, "__scroll", next);
                }
                se.OnScroll?.Invoke(new UiScrollEvent { ElementId = se.Id, Rect = se.Rect, PointerPos = mouse, Delta = Wheel });
                break;
            }
        }

        // ---- keyboard: Tab cycles focus through focusable elements, other keys go to the focused element
        if (PressedKeys.Count > 0)
        {
            bool tab = false;
            foreach (var k in PressedKeys) if (k == UiKey.Tab) { tab = true; break; }
            if (tab) CycleFocus(ShiftDown ? -1 : 1);
            if (_focusedId != 0 && _indexById.TryGetValue(_focusedId, out int fidx))
            {
                var fe = _elements[fidx];
                if (fe.OnKeyPressed != null)
                {
                    foreach (var k in PressedKeys)
                    {
                        if (k == UiKey.Tab) continue;
                        fe.OnKeyPressed(new UiKeyEvent { ElementId = fe.Id, Key = k, Repeat = false });
                    }
                }
            }
        }

        // ---- typed text goes to the focused element
        string typed = TakeInputText();
        if (!string.IsNullOrEmpty(typed) && _focusedId != 0 && _indexById.TryGetValue(_focusedId, out int tidx))
        {
            var fe = _elements[tidx];
            fe.OnTextInput?.Invoke(new UiTextInputEvent { ElementId = fe.Id, Text = typed });
        }

        UpdateFocusWithinCache();
    }

    private void RaiseBubbleClick(int startIdx, UiClickEvent ev, ClickKind kind)
    {
        int idx = startIdx;
        while (idx >= 0)
        {
            var e = _elements[idx];
            var handler = kind switch
            {
                ClickKind.Press => e.OnPress,
                ClickKind.Release => e.OnRelease,
                ClickKind.Click => e.OnClick,
                ClickKind.DoubleClick => e.OnDoubleClick,
                _ => e.OnRightClick,
            };
            handler?.Invoke(ev);
            if (e.StopPropagation) break;
            int parent = e.Parent;
            if (parent < 0 || _elements[parent].StopPropagation) break;
            idx = parent;
        }
    }

    private void RaiseDrag(int startIdx, UiDragEvent ev)
    {
        int idx = startIdx;
        while (idx >= 0)
        {
            var e = _elements[idx];
            var handler = ev.Phase switch
            {
                UiDragPhase.Start => e.OnDragStart,
                UiDragPhase.Dragging => e.OnDragging,
                _ => e.OnDragEnd,
            };
            handler?.Invoke(ev);
            if (e.StopDragPropagation) break;
            int parent = e.Parent;
            if (parent < 0) break;
            idx = parent;
        }
    }

    // ================================================================ focus
    private void SetFocusInternal(int idx)
    {
        var e = _elements[idx];
        if (_focusedId == e.Id) return;
        ClearFocusInternal();
        _focusedId = e.Id; e.Focused = true;
        _focusWithinIds.Clear();
        for (int i = idx; i >= 0; i = _elements[i].Parent) _focusWithinIds.Add(_elements[i].Id);
        e.OnFocusChange?.Invoke(new UiFocusEvent { ElementId = e.Id, Focused = true });
    }

    private void ClearFocusInternal()
    {
        if (_focusedId == 0) return;
        int idx = FindIndex(_focusedId);
        if (idx >= 0)
        {
            var e = _elements[idx];
            e.Focused = false;
            e.OnFocusChange?.Invoke(new UiFocusEvent { ElementId = e.Id, Focused = false });
        }
        _focusedId = 0; _focusWithinIds.Clear();
    }

    private void CycleFocus(int direction)
    {
        var focusable = new List<int>();
        foreach (var e in _elements)
            if (e.Focusable && e.Interactable && !e.Disabled) focusable.Add(e.Index);
        if (focusable.Count == 0) return;
        int cur = -1;
        for (int i = 0; i < focusable.Count; i++) if (_elements[focusable[i]].Id == _focusedId) { cur = i; break; }
        int next = cur < 0 ? (direction > 0 ? 0 : focusable.Count - 1) : (cur + direction + focusable.Count) % focusable.Count;
        SetFocusInternal(focusable[next]);
    }

    private void UpdateFocusWithinCache()
    {
        _focusWithinIds.Clear();
        if (_focusedId == 0) return;
        int idx = FindIndex(_focusedId);
        for (int i = idx; i >= 0; i = _elements[i].Parent) _focusWithinIds.Add(_elements[i].Id);
    }

    /// <summary>Gives keyboard focus to a focusable element built this frame (fires OnFocusChange immediately; used for inline rename fields).</summary>
    public bool FocusElement(int id)
    {
        int idx = FindIndex(id);
        if (idx < 0) return false;
        var e = _elements[idx];
        if (!e.Focusable || e.Disabled) return false;
        SetFocusInternal(idx); UpdateFocusWithinCache(); return true;
    }

    /// <summary>Clears keyboard focus (fires OnFocusChange on the previously focused element).</summary>
    public void ClearFocus() { ClearFocusInternal(); UpdateFocusWithinCache(); }
}
