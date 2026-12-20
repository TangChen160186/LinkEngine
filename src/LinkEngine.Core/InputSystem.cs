using System.Numerics;

namespace LinkEngine.Core;

/// <summary>Platform-independent key identifiers. Window backends translate native key codes into these.</summary>
public enum Key
{
    Unknown = 0,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    Escape, Enter, Tab, Backspace, Delete, Insert, Home, End, PageUp, PageDown,
    Left, Right, Up, Down, Space, Minus, Equal, LeftBracket, RightBracket, Backslash, Semicolon, Apostrophe, Grave, Comma, Period, Slash,
    LeftShift, RightShift, LeftControl, RightControl, LeftAlt, RightAlt,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Keypad0, Keypad1, Keypad2, Keypad3, Keypad4, Keypad5, Keypad6, Keypad7, Keypad8, Keypad9, KeypadAdd, KeypadSubtract, KeypadDecimal,
    Count
}

public enum MouseButton { Left = 0, Right = 1, Middle = 2 }

/// <summary>Per-frame input snapshot shared by editor UI and runtime gameplay behaviours.</summary>
public static class InputState
{
    private static readonly bool[] s_down = new bool[(int)Key.Count];
    private static readonly bool[] s_pressedAccum = new bool[(int)Key.Count];
    private static readonly bool[] s_releasedAccum = new bool[(int)Key.Count];
    private static readonly bool[] s_pressedFrame = new bool[(int)Key.Count];
    private static readonly bool[] s_releasedFrame = new bool[(int)Key.Count];
    private static readonly bool[] s_mouseDown = new bool[3];
    private static readonly bool[] s_mousePressedAccum = new bool[3];
    private static readonly bool[] s_mouseReleasedAccum = new bool[3];
    private static readonly bool[] s_mousePressedFrame = new bool[3];
    private static readonly bool[] s_mouseReleasedFrame = new bool[3];
    private static Vector2 s_lastSampledMouse;
    private static Vector2 s_scrollAccum;
    public static Vector2 MousePosition { get; private set; }
    public static Vector2 PrevMousePosition { get; private set; }
    public static Vector2 MouseDelta => MousePosition - PrevMousePosition;
    public static Vector2 ScrollDelta { get; private set; }
    public static bool MouseCaptured { get; set; }
    public static bool Enabled { get; set; } = true;

    // Edge events are latched when they arrive (between frames) and promoted into per-frame flags by NewFrame.
    // The previous implementation copied the live key/mouse state in NewFrame, which made IsKeyPressed/Released
    // always false and also discarded mouse delta and wheel events raised before the update tick.
    public static void OnKeyDown(Key key, bool repeat = false)
    {
        if (key < 0 || key >= Key.Count) return;
        int i = (int)key;
        if (!s_down[i]) s_pressedAccum[i] = true;
        s_down[i] = true;
    }
    public static void OnKeyUp(Key key)
    {
        if (key < 0 || key >= Key.Count) return;
        int i = (int)key;
        if (s_down[i]) s_releasedAccum[i] = true;
        s_down[i] = false;
    }
    public static void OnMouseMove(float x, float y) { MousePosition = new Vector2(x, y); }
    public static void OnMouseDown(MouseButton b)
    {
        int i = (int)b; if (i < 0 || i >= 3) return;
        if (!s_mouseDown[i]) s_mousePressedAccum[i] = true;
        s_mouseDown[i] = true;
    }
    public static void OnMouseUp(MouseButton b)
    {
        int i = (int)b; if (i < 0 || i >= 3) return;
        if (s_mouseDown[i]) s_mouseReleasedAccum[i] = true;
        s_mouseDown[i] = false;
    }
    public static void OnScroll(float dx, float dy) { s_scrollAccum += new Vector2(dx, dy); }

    public static bool IsKeyDown(Key k) => Enabled && k >= 0 && k < Key.Count && s_down[(int)k];
    public static bool IsKeyPressed(Key k) => Enabled && k >= 0 && k < Key.Count && s_pressedFrame[(int)k];
    public static bool IsKeyReleased(Key k) => Enabled && k >= 0 && k < Key.Count && s_releasedFrame[(int)k];
    public static bool IsMouseDown(MouseButton b) => Enabled && (int)b >= 0 && (int)b < 3 && s_mouseDown[(int)b];
    public static bool IsMousePressed(MouseButton b) => Enabled && (int)b >= 0 && (int)b < 3 && s_mousePressedFrame[(int)b];
    public static bool IsMouseReleased(MouseButton b) => Enabled && (int)b >= 0 && (int)b < 3 && s_mouseReleasedFrame[(int)b];
    public static Vector2 Scroll => ScrollDelta;

    public static void NewFrame()
    {
        // Works for both input models: hosts that forward mouse-move events before NewFrame (editor) and hosts
        // that sample the OS cursor after NewFrame (Player). MouseDelta is always current minus last frame.
        PrevMousePosition = s_lastSampledMouse;
        s_lastSampledMouse = MousePosition;

        Array.Copy(s_pressedAccum, s_pressedFrame, s_pressedAccum.Length); Array.Clear(s_pressedAccum);
        Array.Copy(s_releasedAccum, s_releasedFrame, s_releasedAccum.Length); Array.Clear(s_releasedAccum);
        Array.Copy(s_mousePressedAccum, s_mousePressedFrame, s_mousePressedAccum.Length); Array.Clear(s_mousePressedAccum);
        Array.Copy(s_mouseReleasedAccum, s_mouseReleasedFrame, s_mouseReleasedAccum.Length); Array.Clear(s_mouseReleasedAccum);

        ScrollDelta = s_scrollAccum; s_scrollAccum = Vector2.Zero;
    }

    public static void Reset()
    {
        Array.Clear(s_down); Array.Clear(s_pressedAccum); Array.Clear(s_releasedAccum); Array.Clear(s_pressedFrame); Array.Clear(s_releasedFrame);
        Array.Clear(s_mouseDown); Array.Clear(s_mousePressedAccum); Array.Clear(s_mouseReleasedAccum); Array.Clear(s_mousePressedFrame); Array.Clear(s_mouseReleasedFrame);
        ScrollDelta = Vector2.Zero; s_scrollAccum = Vector2.Zero;
        MousePosition = Vector2.Zero; PrevMousePosition = Vector2.Zero; s_lastSampledMouse = Vector2.Zero;
        MouseCaptured = false;
    }
}

/// <summary>Global engine clock, updated once per frame by the host application.</summary>
public static class EngineTime
{
    public static float DeltaTime { get; private set; }
    public static float UnscaledDeltaTime { get; private set; }
    public static float TotalTime { get; private set; }
    public static long FrameCount { get; private set; }
    public static float TimeScale { get; set; } = 1f;
    public static float FixedDeltaTime { get; set; } = 1f / 60f;

    public static void Advance(double rawDelta)
    {
        UnscaledDeltaTime = (float)Math.Min(rawDelta, 0.25);
        DeltaTime = UnscaledDeltaTime * TimeScale;
        TotalTime += DeltaTime;
        FrameCount++;
    }
    public static void Reset() { DeltaTime = UnscaledDeltaTime = TotalTime = 0; FrameCount = 0; }
}
