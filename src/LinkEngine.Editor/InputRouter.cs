using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor;

/// <summary>
/// Single input entry point of the editor. The OS window backend (EditorApplication.OnMouse*/OnKey*) and automation
/// scripts both dispatch through this class, so an injected event travels the exact same path as a real one:
/// latched into the engine input state and the UI input state, then resolved by the normal hit-testing, focus and
/// callback logic on the next frame.
/// </summary>
public sealed class InputRouter
{
    private readonly EditorApplication _app;
    private bool _shift, _ctrl, _alt;

    internal InputRouter(EditorApplication app) { _app = app; }

    private UiInputState Ui => _app.UiInput;

    /// <summary>Moves the pointer to a logical client-space position.</summary>
    public void SetMouse(Vector2 pos)
    {
        Ui.OnMouseMove(pos.X, pos.Y);
        InputState.OnMouseMove(pos.X, pos.Y);
    }

    public void SetMouse(float x, float y) => SetMouse(new Vector2(x, y));

    public void MouseDown(MouseButton btn)
    {
        Ui.OnMouseDown(btn);
        InputState.OnMouseDown(btn);
    }

    public void MouseUp(MouseButton btn)
    {
        Ui.OnMouseUp(btn);
        InputState.OnMouseUp(btn);
    }

    /// <summary>Wheel delta; positive dy scrolls content up (wheel away from the user). dx is the horizontal wheel.</summary>
    public void Scroll(float dy, float dx = 0f)
    {
        Ui.OnScroll(dx, dy);
        InputState.OnScroll(dx, dy);
    }

    public void KeyDown(Key key)
    {
        if (key == Key.Unknown) return;
        if (UpdateModifiers(key, true)) { Ui.OnKeyDown(key); InputState.OnKeyDown(key); return; }
        Ui.OnKeyDown(key); InputState.OnKeyDown(key);
    }

    public void KeyUp(Key key)
    {
        if (key == Key.Unknown) return;
        UpdateModifiers(key, false);
        Ui.OnKeyUp(key); InputState.OnKeyUp(key);
    }

    /// <summary>Types text into the focused text field (equivalent to WM_CHAR / GLFW char input).</summary>
    public void Text(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (char ch in text) Ui.OnText(ch.ToString());
    }

    public void SetModifiers(bool shift, bool ctrl, bool alt)
    {
        _shift = shift; _ctrl = ctrl; _alt = alt;
        Ui.SetModifiers(_shift, _ctrl, _alt);
    }

    public Vector2 MousePosition => Ui.Mouse;

    private bool UpdateModifiers(Key key, bool down)
    {
        switch (key)
        {
            case Key.LeftShift: case Key.RightShift: _shift = down; break;
            case Key.LeftControl: case Key.RightControl: _ctrl = down; break;
            case Key.LeftAlt: case Key.RightAlt: _alt = down; break;
            default: return false;
        }
        Ui.SetModifiers(_shift, _ctrl, _alt);
        return true;
    }
}
