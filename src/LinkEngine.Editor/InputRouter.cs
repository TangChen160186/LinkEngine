using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Single input entry point of the editor. The OS window backend (EditorApplication.OnMouse*/OnKey*) and automation
/// scripts both dispatch through this class, so an injected event travels the exact same path as a real one:
/// latched into the engine input state and forwarded to the Paper UI input device, then resolved by the framework's
/// hit-testing, focus and callback logic on the next frame. Engine key/mouse enums are translated to the UI layer's
/// own enums here — the engine core and the UI layer share no input types.
/// </summary>
public sealed class InputRouter
{
    private readonly EditorApplication _app;
    private bool _shift, _ctrl, _alt;
    private static readonly Dictionary<Key, UiKey> KeyMap = BuildKeyMap();

    internal InputRouter(EditorApplication app) { _app = app; }

    private PaperUi Paper => _app.Paper;

    private static Dictionary<Key, UiKey> BuildKeyMap()
    {
        var map = new Dictionary<Key, UiKey>();
        foreach (Key k in Enum.GetValues(typeof(Key)))
            if (Enum.TryParse<UiKey>(k.ToString(), out var uk)) map[k] = uk;
        return map;
    }

    internal static UiKey ToUiKey(Key k) => KeyMap.TryGetValue(k, out var uk) ? uk : UiKey.Unknown;
    private static UiMouseButton ToUiButton(MouseButton b) => b switch { MouseButton.Right => UiMouseButton.Right, MouseButton.Middle => UiMouseButton.Middle, _ => UiMouseButton.Left };

    /// <summary>Moves the pointer to a logical client-space position.</summary>
    public void SetMouse(Vector2 pos)
    {
        Paper?.SetPointerPosition(pos.X, pos.Y);
        InputState.OnMouseMove(pos.X, pos.Y);
    }

    public void SetMouse(float x, float y) => SetMouse(new Vector2(x, y));

    public void MouseDown(MouseButton btn)
    {
        Paper?.SetPointerButton(ToUiButton(btn), true);
        InputState.OnMouseDown(btn);
    }

    public void MouseUp(MouseButton btn)
    {
        Paper?.SetPointerButton(ToUiButton(btn), false);
        InputState.OnMouseUp(btn);
    }

    /// <summary>Wheel delta; positive dy scrolls content up (wheel away from the user). dx is the horizontal wheel.</summary>
    public void Scroll(float dy, float dx = 0f)
    {
        Paper?.SetPointerWheel(dy, dx);
        InputState.OnScroll(dx, dy);
    }

    public void KeyDown(Key key)
    {
        if (key == Key.Unknown) return;
        UpdateModifiers(key, true);
        var uk = ToUiKey(key);
        if (uk != UiKey.Unknown) Paper?.SetKey(uk, true);
        InputState.OnKeyDown(key);
    }

    public void KeyUp(Key key)
    {
        if (key == Key.Unknown) return;
        UpdateModifiers(key, false);
        var uk = ToUiKey(key);
        if (uk != UiKey.Unknown) Paper?.SetKey(uk, false);
        InputState.OnKeyUp(key);
    }

    /// <summary>Types text into the focused text field (equivalent to WM_CHAR / GLFW char input).</summary>
    public void Text(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        Paper?.AddInputCharacter(text);
    }

    public void SetModifiers(bool shift, bool ctrl, bool alt)
    {
        _shift = shift; _ctrl = ctrl; _alt = alt;
        Paper?.SetModifiers(_shift, _ctrl, _alt);
    }

    public Vector2 MousePosition => Paper != null ? Paper.PointerPosition : Vector2.Zero;

    private void UpdateModifiers(Key key, bool down)
    {
        switch (key)
        {
            case Key.LeftShift: case Key.RightShift: _shift = down; break;
            case Key.LeftControl: case Key.RightControl: _ctrl = down; break;
            case Key.LeftAlt: case Key.RightAlt: _alt = down; break;
            default: return;
        }
        Paper?.SetModifiers(_shift, _ctrl, _alt);
    }
}
