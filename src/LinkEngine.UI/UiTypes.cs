using System.Numerics;
using System.Text;
using LinkEngine.Core;

namespace LinkEngine.UI;

public struct RectF
{
    public float X, Y, W, H;
    public RectF(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    public float Left => X; public float Top => Y; public float Right => X + W; public float Bottom => Y + H;
    public Vector2 Center => new(X + W * 0.5f, Y + H * 0.5f);
    public Vector2 TopLeft => new(X, Y);
    public bool Contains(Vector2 p) => p.X >= X && p.Y >= Y && p.X < X + W && p.Y < Y + H;
    public bool Contains(float x, float y) => x >= X && y >= Y && x < X + W && y < Y + H;
    public RectF Inset(float d) => new(X + d, Y + d, W - 2 * d, H - 2 * d);
    public RectF Inset(float dx, float dy, float dx2, float dy2) => new(X + dx, Y + dy, W - dx - dx2, H - dy - dy2);
    public RectF Offset(float dx, float dy) => new(X + dx, Y + dy, W, H);
    public RectF Clip(RectF other)
    {
        float l = MathF.Max(X, other.X), t = MathF.Max(Y, other.Y), r = MathF.Min(Right, other.Right), b = MathF.Min(Bottom, other.Bottom);
        return new RectF(l, t, MathF.Max(0, r - l), MathF.Max(0, b - t));
    }
    public static RectF FromLTRB(float l, float t, float r, float b) => new(l, t, r - l, b - t);
}

/// <summary>Input snapshot for the UI layer, fed by the window backend.</summary>
public sealed class UiInputState
{
    public Vector2 Mouse { get; private set; }
    public Vector2 PrevMouse { get; private set; }
    public Vector2 MouseDelta => Mouse - PrevMouse;
    public Vector2 Scroll { get; private set; }
    public bool LeftDown { get; private set; }
    public bool RightDown { get; private set; }
    public bool MiddleDown { get; private set; }
    public bool LeftPressed { get; private set; }
    public bool LeftReleased { get; private set; }
    public bool RightPressed { get; private set; }
    public bool RightReleased { get; private set; }
    public bool MiddlePressed { get; private set; }
    public bool DoubleClick { get; private set; }
    public bool Shift { get; private set; }
    public bool Ctrl { get; private set; }
    public bool Alt { get; private set; }
    public readonly HashSet<Key> KeysDown = new();
    private readonly HashSet<Key> _pressed = new();
    private readonly StringBuilder _typed = new();
    private int _pendingLeftPress, _pendingLeftRelease, _pendingRightPress, _pendingRightRelease, _pendingMiddlePress;
    private float _lastClickTime, _lastClickX, _lastClickY;
    public Func<string> GetClipboard { get; set; }
    public Action<string> SetClipboard { get; set; }
    public IReadOnlyCollection<Key> PressedKeys => _pressed;

    public void OnMouseMove(float x, float y) { Mouse = new Vector2(x, y); }
    public void OnMouseDown(MouseButton b)
    {
        if (b == MouseButton.Left)
        {
            var now = (float)EngineTime.TotalTime;
            if (now - _lastClickTime < 0.35f && MathF.Abs(Mouse.X - _lastClickX) < 5f && MathF.Abs(Mouse.Y - _lastClickY) < 5f) DoubleClick = true;
            _lastClickTime = now; _lastClickX = Mouse.X; _lastClickY = Mouse.Y;
            LeftDown = true; _pendingLeftPress++;
        }
        else if (b == MouseButton.Right) { RightDown = true; _pendingRightPress++; }
        else if (b == MouseButton.Middle) { MiddleDown = true; _pendingMiddlePress++; }
    }
    public void OnMouseUp(MouseButton b)
    {
        if (b == MouseButton.Left) { LeftDown = false; _pendingLeftRelease++; }
        else if (b == MouseButton.Right) { RightDown = false; _pendingRightRelease++; }
        else if (b == MouseButton.Middle) MiddleDown = false;
    }
    public void OnScroll(float x, float y) { Scroll += new Vector2(x, y); }
    public void OnKeyDown(Key k) { if (!KeysDown.Contains(k)) _pressed.Add(k); else if (IsTypingKey(k)) { /* key repeat for text */ _pressed.Add(k); } KeysDown.Add(k); }
    public void OnKeyUp(Key k) { KeysDown.Remove(k); }
    public void OnText(string s) { _typed.Append(s); }
    private static bool IsTypingKey(Key k) => k is Key.Backspace or Key.Delete or Key.Left or Key.Right or Key.Home or Key.End;
    public void SetModifiers(bool shift, bool ctrl, bool alt) { Shift = shift; Ctrl = ctrl; Alt = alt; }
    public bool KeyDown(Key k) => KeysDown.Contains(k);
    public bool KeyPressed(Key k) => _pressed.Contains(k);

    public void BeginFrame()
    {
        LeftPressed = _pendingLeftPress > 0; _pendingLeftPress = 0;
        LeftReleased = _pendingLeftRelease > 0; _pendingLeftRelease = 0;
        RightPressed = _pendingRightPress > 0; _pendingRightPress = 0;
        RightReleased = _pendingRightRelease > 0; _pendingRightRelease = 0;
        MiddlePressed = _pendingMiddlePress > 0; _pendingMiddlePress = 0;
    }
    public void EndFrame()
    {
        PrevMouse = Mouse; _pressed.Clear(); _typed.Clear(); Scroll = Vector2.Zero; DoubleClick = false;
        LeftPressed = LeftReleased = RightPressed = RightReleased = MiddlePressed = false;
    }
    public string TakeTypedText() { if (_typed.Length == 0) return ""; var s = _typed.ToString(); _typed.Clear(); return s; }
    public string PeekTypedText() => _typed.ToString();
}

/// <summary>Serializable editor appearance configuration (Preferences panel / ProjectSettings/EditorStyle.json).</summary>
public sealed class EditorStyleConfig
{
    public string Preset { get; set; } = "Graphite";
    public string AccentHex { get; set; } = "#4C9AFF";
    public float FontSize { get; set; } = 16f;
    public float CornerRadius { get; set; } = 6f;
    public float Density { get; set; } = 1f;
    public string RegularFont { get; set; } = @"C:\Windows\Fonts\segoeui.ttf";
    public string BoldFont { get; set; } = @"C:\Windows\Fonts\segoeuib.ttf";
    public string MonoFont { get; set; } = @"C:\Windows\Fonts\consola.ttf";
    public string MonoBoldFont { get; set; } = @"C:\Windows\Fonts\consolab.ttf";
}

/// <summary>Tool-style theme with presets and configurable accent, font size, corner radius and density.</summary>
public sealed class UiTheme
{
    public string Name { get; set; } = "Graphite";
    public bool IsLight { get; set; }
    public Color4 WindowBg, PanelBg, PanelAlt, TabBarBg, TabActiveBg, TabHoverBg, ToolbarBg, MenuBg, PopupBg, FloatingBg, FloatingTitleBg;
    public Color4 Border, BorderSoft, BorderStrong, Text, TextDim, TextDisabled;
    public Color4 Accent, AccentHover, AccentSoft, Selection, SelectionSoft, Hover, Pressed;
    public Color4 InputBg, InputBorder, InputFocus, ButtonBg, ButtonHover, ButtonPressed;
    public Color4 Danger, Warning, Success, ScrollTrack, ScrollThumb, ScrollThumbHover, Splitter, SplitterHover, Shadow;
    public Color4 NodeCanvasBg, NodeGrid, LinkColor, TimelineBg;
    public float BaseFontSize = 16f, SmallFontSize = 13f, HeaderFontSize = 19f;
    public float CornerRadius = 6f, Density = 1f;
    public string RegularFont, BoldFont, MonoFont, MonoBoldFont;

    public float FontSmall => BaseFontSize - 3f;
    public float FontHeader => BaseFontSize + 3f;
    public static Color4 C(string hex) => Color4.FromHex(hex);

    public static UiTheme Create(EditorStyleConfig cfg)
    {
        cfg ??= new EditorStyleConfig();
        var t = new UiTheme
        {
            BaseFontSize = Math.Clamp(cfg.FontSize, 11f, 24f), CornerRadius = Math.Clamp(cfg.CornerRadius, 0f, 14f), Density = Math.Clamp(cfg.Density, 0.8f, 1.3f),
            RegularFont = cfg.RegularFont, BoldFont = cfg.BoldFont, MonoFont = cfg.MonoFont, MonoBoldFont = cfg.MonoBoldFont, Name = cfg.Preset
        };
        t.SmallFontSize = MathF.Max(10f, t.BaseFontSize - 3f); t.HeaderFontSize = t.BaseFontSize + 3f;
        switch (cfg.Preset)
        {
            case "Light":
                t.IsLight = true;
                t.WindowBg = C("#CFD6DF"); t.PanelBg = C("#EEF1F5"); t.PanelAlt = C("#E4E9EF"); t.TabBarBg = C("#D4DAE3"); t.TabActiveBg = C("#F4F6F9"); t.TabHoverBg = C("#E2E7EE");
                t.ToolbarBg = C("#E7EBF1"); t.MenuBg = C("#F7F9FB"); t.PopupBg = C("#FFFFFF"); t.FloatingBg = C("#EEF1F5"); t.FloatingTitleBg = C("#DDE3EB");
                t.Border = C("#C1CAD5"); t.BorderSoft = C("#D6DCE4"); t.BorderStrong = C("#A7B2C0");
                t.Text = C("#1B2430"); t.TextDim = C("#5C6979"); t.TextDisabled = C("#9AA5B2");
                t.Hover = C("#DFE5ED"); t.Pressed = C("#CFD7E2"); t.InputBg = C("#FFFFFF"); t.InputBorder = C("#BAC4D0");
                t.ButtonBg = C("#E5EAF0"); t.ButtonHover = C("#DAE1EA"); t.ButtonPressed = C("#CAD3DF");
                t.ScrollTrack = C("#DCE2E9"); t.ScrollThumb = C("#AEB9C7"); t.ScrollThumbHover = C("#8D9AAB"); t.Splitter = C("#C3CCD7"); t.Shadow = new Color4(0.05f, 0.08f, 0.12f, 0.25f);
                t.NodeCanvasBg = C("#E8ECF1"); t.NodeGrid = new Color4(0, 0, 0, 0.07f); t.TimelineBg = C("#E4E9EF"); t.LinkColor = C("#3B7DD8");
                break;
            case "Midnight":
                t.WindowBg = C("#0D0B1A"); t.PanelBg = C("#151326"); t.PanelAlt = C("#1B1830"); t.TabBarBg = C("#110F20"); t.TabActiveBg = C("#1D1A34"); t.TabHoverBg = C("#221E3B");
                t.ToolbarBg = C("#17142A"); t.MenuBg = C("#18152C"); t.PopupBg = C("#1E1A36"); t.FloatingBg = C("#17142B"); t.FloatingTitleBg = C("#1C1834");
                t.Border = C("#2E294F"); t.BorderSoft = C("#252040"); t.BorderStrong = C("#443C70");
                t.Text = C("#ECE9FF"); t.TextDim = C("#A29CC4"); t.TextDisabled = C("#68628C");
                t.Hover = C("#252044"); t.Pressed = C("#2F2953"); t.InputBg = C("#0F0D1E"); t.InputBorder = C("#342E59");
                t.ButtonBg = C("#231E40"); t.ButtonHover = C("#2C2650"); t.ButtonPressed = C("#1C1834");
                t.ScrollTrack = C("#100E1F"); t.ScrollThumb = C("#3A3363"); t.ScrollThumbHover = C("#4E4582"); t.Splitter = C("#0B0917"); t.Shadow = new Color4(0, 0, 0, 0.45f);
                t.NodeCanvasBg = C("#121022"); t.NodeGrid = new Color4(1, 1, 1, 0.055f); t.TimelineBg = C("#141126"); t.LinkColor = C("#9D8CFF");
                break;
            case "HighContrast":
                t.WindowBg = C("#050607"); t.PanelBg = C("#0C0E10"); t.PanelAlt = C("#121518"); t.TabBarBg = C("#08090B"); t.TabActiveBg = C("#16191D"); t.TabHoverBg = C("#1C2025");
                t.ToolbarBg = C("#0E1013"); t.MenuBg = C("#101215"); t.PopupBg = C("#14171B"); t.FloatingBg = C("#0E1013"); t.FloatingTitleBg = C("#14171B");
                t.Border = C("#31373F"); t.BorderSoft = C("#23282E"); t.BorderStrong = C("#5A636E");
                t.Text = C("#FFFFFF"); t.TextDim = C("#B3BCC8"); t.TextDisabled = C("#697380");
                t.Hover = C("#232930"); t.Pressed = C("#2E3640"); t.InputBg = C("#07090A"); t.InputBorder = C("#3A424C");
                t.ButtonBg = C("#1D2228"); t.ButtonHover = C("#2A313A"); t.ButtonPressed = C("#15191D");
                t.ScrollTrack = C("#07090A"); t.ScrollThumb = C("#3A424C"); t.ScrollThumbHover = C("#57626F"); t.Splitter = C("#040506"); t.Shadow = new Color4(0, 0, 0, 0.6f);
                t.NodeCanvasBg = C("#0A0C0E"); t.NodeGrid = new Color4(1, 1, 1, 0.07f); t.TimelineBg = C("#0B0D0F"); t.LinkColor = C("#6BB6FF");
                break;
            default: // Graphite
                t.WindowBg = C("#10141A"); t.PanelBg = C("#181D25"); t.PanelAlt = C("#1E242E"); t.TabBarBg = C("#131820"); t.TabActiveBg = C("#1F2631"); t.TabHoverBg = C("#232B37");
                t.ToolbarBg = C("#1A2029"); t.MenuBg = C("#1B212B"); t.PopupBg = C("#212834"); t.FloatingBg = C("#1B212B"); t.FloatingTitleBg = C("#222A36");
                t.Border = C("#2B3441"); t.BorderSoft = C("#222A35"); t.BorderStrong = C("#3D495B");
                t.Text = C("#E6EBF2"); t.TextDim = C("#96A3B5"); t.TextDisabled = C("#5B6779");
                t.Hover = C("#252E3B"); t.Pressed = C("#2F3A4A"); t.InputBg = C("#11161D"); t.InputBorder = C("#303B4A");
                t.ButtonBg = C("#252E3B"); t.ButtonHover = C("#2E3948"); t.ButtonPressed = C("#1E2632");
                t.ScrollTrack = C("#11161C"); t.ScrollThumb = C("#3A4759"); t.ScrollThumbHover = C("#4B5B72"); t.Splitter = C("#0D1117"); t.Shadow = new Color4(0, 0, 0, 0.38f);
                t.NodeCanvasBg = C("#151A21"); t.NodeGrid = new Color4(1, 1, 1, 0.055f); t.TimelineBg = C("#151A21"); t.LinkColor = C("#6FB1FF");
                break;
        }
        var accent = Color4.FromHex(string.IsNullOrWhiteSpace(cfg.AccentHex) ? "#4C9AFF" : cfg.AccentHex);
        t.Accent = accent;
        t.AccentHover = new Color4(MathF.Min(1, accent.R + 0.10f), MathF.Min(1, accent.G + 0.10f), MathF.Min(1, accent.B + 0.10f), 1f);
        t.AccentSoft = new Color4(accent.R, accent.G, accent.B, t.IsLight ? 0.16f : 0.22f);
        t.Selection = new Color4(accent.R, accent.G, accent.B, t.IsLight ? 0.24f : 0.30f);
        t.SelectionSoft = new Color4(accent.R, accent.G, accent.B, 0.14f);
        t.InputFocus = accent;
        t.Danger = C("#E5534B"); t.Warning = C("#E3A341"); t.Success = C("#4CC38A");
        if (t.IsLight) { t.Danger = C("#D1453C"); t.Warning = C("#C98A1E"); t.Success = C("#2F9E6B"); }
        return t;
    }
}
