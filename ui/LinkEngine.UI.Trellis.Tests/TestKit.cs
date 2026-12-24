using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.UI.Trellis.Tests;

/// <summary>Deterministic stub font for headless tests: fixed advance per character, no bitmap glyphs.</summary>
public sealed class StubFont : IUiFont
{
    private readonly float _size;
    public StubFont(float size) { _size = size; LogicalSize = size; LineHeight = MathF.Ceiling(size * 1.3f); Ascent = size; Descent = -size * 0.25f; }
    public float LogicalSize { get; }
    public float Ascent { get; }
    public float Descent { get; }
    public float LineHeight { get; }
    public int AtlasTexture => 0;
    public UiGlyph GetGlyph(int codepoint) => new UiGlyph { Codepoint = codepoint, HasBitmap = false, Advance = _size * 0.55f };
    public float GetKerning(int a, int b) => 0f;
    public float Measure(string text, int start = 0, int count = -1) => string.IsNullOrEmpty(text) ? 0f : Math.Min(count < 0 ? text.Length - start : count, text.Length - start) * _size * 0.55f;
}

public sealed class StubFonts : IFontProvider
{
    private readonly Dictionary<(float, bool, bool), StubFont> _cache = new();
    public void SetPixelRatio(float ratio) { }
    public IUiFont Get(float logicalSize, bool bold = false, bool mono = false)
    {
        var key = (logicalSize, bold, mono);
        if (!_cache.TryGetValue(key, out var f)) { f = new StubFont(logicalSize); _cache[key] = f; }
        return f;
    }
}

public static class Test
{
    public static int Passed, Failed;
    public static void Check(string name, bool ok)
    {
        if (ok) { Passed++; return; }
        Failed++;
        Console.WriteLine("XXX FAIL: " + name);
    }
    public static void Section(string name) => Console.WriteLine("-- " + name);
}

/// <summary>Drives a UiRuntime one frame at a time, mirroring how a real host queues window input.</summary>
public sealed class Host
{
    public readonly UiRuntime Ui;
    public string Clipboard = "";

    public Host(UiTheme theme = null)
    {
        Ui = new UiRuntime(new StubFonts(), theme ?? UiTheme.Graphite(), BuiltInIcons.EnsureDefault());
        Ui.SetViewport(800, 600, 1f);
        Ui.SetClipboard(() => Clipboard, s => Clipboard = s);
    }

    public void Frame(float dt = 1f / 60f) => Ui.RunFrame(dt);

    public void Move(float x, float y) { Ui.SetPointerPosition(x, y); Frame(); }
    public void MoveTo(Widget w) { var c = w.Bounds.Center; Move(c.X, c.Y); }

    public void Press(float x, float y, UiMouseButton b = UiMouseButton.Left) { Ui.SetPointerPosition(x, y); Ui.SetPointerButton(b, true); Frame(); }
    public void Release(float x, float y, UiMouseButton b = UiMouseButton.Left) { Ui.SetPointerPosition(x, y); Ui.SetPointerButton(b, false); Frame(); }

    public void Click(float x, float y)
    {
        Ui.SetPointerPosition(x, y); Frame();
        Ui.SetPointerButton(UiMouseButton.Left, true); Frame();
        Ui.SetPointerButton(UiMouseButton.Left, false); Frame();
    }

    public void ClickWidget(Widget w) { var c = w.Bounds.Center; Click(c.X, c.Y); }

    public void RightClickWidget(Widget w)
    {
        var c = w.Bounds.Center;
        Ui.SetPointerPosition(c.X, c.Y); Frame();
        Ui.SetPointerButton(UiMouseButton.Right, true); Frame();
        Ui.SetPointerButton(UiMouseButton.Right, false); Frame();
    }

    public void Key(UiKey key, bool shift = false, bool ctrl = false, bool alt = false)
    {
        Ui.SetModifiers(shift, ctrl, alt);
        Ui.SetKey(key, true); Frame();
        Ui.SetKey(key, false); Frame();
        Ui.SetModifiers(false, false, false);
    }

    public void Type(string text) { Ui.AddInputCharacter(text); Frame(); }

    public void Wheel(float dy) { Ui.SetPointerWheel(dy); Frame(); }

    public bool Has(string name) => Ui.Find(name).Found;
    public UiRect Rect(string name) => Ui.Find(name).Bounds;
}
