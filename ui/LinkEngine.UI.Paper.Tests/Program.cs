using System.Numerics;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.UI.Paper.Tests;

/// <summary>Deterministic fixed-advance font: advance = 0.5 * size, line height = ceil(1.3 * size), glyphs emit real quads.</summary>
internal sealed class TestFont : IUiFont
{
    private readonly float _adv;
    public TestFont(float size) { LogicalSize = size; _adv = size * 0.5f; LineHeight = MathF.Ceiling(size * 1.3f); }
    public float LogicalSize { get; }
    public float Ascent => LogicalSize * 0.8f;
    public float Descent => -LogicalSize * 0.2f;
    public float LineHeight { get; }
    public float Size => LineHeight;
    public int AtlasTexture => 7;
    public UiGlyph GetGlyph(int codepoint) => new() { Codepoint = codepoint, HasBitmap = codepoint != ' ', X0 = 0f, Y0 = 0f, X1 = _adv, Y1 = _adv, U0 = 0f, V0 = 0f, U1 = 0.1f, V1 = 0.1f, Advance = _adv };
    public float GetKerning(int a, int b) => 0f;
    public float Measure(string text, int start = 0, int count = -1)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (count < 0) count = Math.Max(0, text.Length - start);
        return Math.Max(0, count) * _adv;
    }
}

internal sealed class TestFonts : IUiFontProvider
{
    public static readonly TestFonts Instance = new();
    private readonly Dictionary<float, TestFont> _fonts = new();
    public void SetPixelRatio(float ratio) { }
    public IUiFont Get(float logicalSize, bool bold = false, bool mono = false)
    {
        float key = MathF.Round(logicalSize * 4f) / 4f;
        if (!_fonts.TryGetValue(key, out var f)) { f = new TestFont(key); _fonts[key] = f; }
        return f;
    }
}

/// <summary>Headless frame driver: feeds the framework's own input device on a <see cref="PaperUi"/> and replays the same builder every frame.</summary>
internal sealed class Sim
{
    public readonly PaperUi Ui;
    public readonly int W, H;
    public float Dt = 1f / 60f;
    public string Clipboard = "";

    public Sim(int w = 800, int h = 600, PaperTheme theme = null)
    {
        W = w; H = h;
        Ui = new PaperUi(TestFonts.Instance, theme ?? PaperTheme.Dark());
        Ui.SetResolution(w, h, 1f);
        Ui.SetClipboardHandler(() => Clipboard ?? "", s => Clipboard = s);
    }

    public void Frame(Action build, float? dt = null)
    {
        Ui.BeginFrame(dt ?? Dt);
        build?.Invoke();
        Ui.EndFrame();
    }
    public void Frames(int n, Action build, float? dt = null) { for (int i = 0; i < n; i++) Frame(build, dt); }

    /// <summary>Bounds of a named element published by the last finished frame.</summary>
    public UiRect Rect(string name) { var e = Ui.Find(name); if (!e.Found) throw new InvalidOperationException("element not found: " + name); return e.Bounds; }
    public bool HasRect(string name) => Ui.Find(name).Found;
    public Vector2 Center(string name) => Rect(name).Center;

    // ---- input helpers feed the framework's own device API
    public void MoveTo(Vector2 p) => Ui.SetPointerPosition(p.X, p.Y);
    public void MoveTo(float x, float y) => Ui.SetPointerPosition(x, y);
    public void MoveTo(string name) => MoveTo(Center(name));
    public void MoveBy(float dx, float dy) { var m = Ui.PointerPosition; Ui.SetPointerPosition(m.X + dx, m.Y + dy); }
    public void Down() => Ui.SetPointerButton(UiMouseButton.Left, true);
    public void Up() => Ui.SetPointerButton(UiMouseButton.Left, false);
    public void RightDown() => Ui.SetPointerButton(UiMouseButton.Right, true);
    public void RightUp() => Ui.SetPointerButton(UiMouseButton.Right, false);
    public void KeyDown(UiKey k) => Ui.SetKey(k, true);
    public void KeyUp(UiKey k) => Ui.SetKey(k, false);
    public void Scroll(float dy, float dx = 0f) => Ui.SetPointerWheel(dy, dx);
    public void Text(string text) => Ui.AddInputCharacter(text);
    public void SetModifiers(bool shift, bool ctrl, bool alt = false) => Ui.SetModifiers(shift, ctrl, alt);
    public void KeyTap(Action build, UiKey key) { KeyDown(key); Frame(build); KeyUp(key); Frame(build); }
    public void Type(Action build, string text) { Text(text); Frame(build); }

    /// <summary>Move over a widget, let hover settle, press, release (two frames each), then one settle frame.</summary>
    public void Click(Action build, string name)
    {
        MoveTo(name); Frames(2, build);
        Down(); Frame(build);
        Up(); Frame(build);
    }
    public void ClickAt(Action build, float x, float y)
    {
        MoveTo(new Vector2(x, y)); Frames(2, build);
        Down(); Frame(build);
        Up(); Frame(build);
    }
}

internal static partial class Program
{
    private static int _pass, _fail;

    private static void Check(string name, bool cond, string detail = null)
    {
        if (cond) _pass++;
        else { _fail++; Console.WriteLine($"PAPER FAIL: {name}" + (detail != null ? $" — {detail}" : "")); }
    }

    private static bool Near(float a, float b, float eps = 0.02f) => MathF.Abs(a - b) <= eps;
    private static bool RectNear(UiRect r, float x, float y, float w, float h, float eps = 0.05f) => Near(r.X, x, eps) && Near(r.Y, y, eps) && Near(r.W, w, eps) && Near(r.H, h, eps);
    private static string Fmt(UiRect r) => $"({r.X:0.##},{r.Y:0.##} {r.W:0.##}x{r.H:0.##})";
    private static string Fmt(UiColor c) => $"#{c.ToHexRgba()}";

    private static int Main()
    {
        TestUnits();
        TestLayout();
        TestRuntime();
        TestEvents();
        TestWidgets();
        TestTextAndTheme();
        TestDock();

        Console.WriteLine(_fail == 0 ? $"RESULT: PASS ({_pass} checks)" : $"RESULT: FAIL ({_fail} failed / {_pass + _fail})");
        return _fail == 0 ? 0 : 1;
    }

    // ================================================================ UnitValue
    private static void TestUnits()
    {
        Check("unit auto", UnitValue.Auto.IsAuto && UnitValue.Auto.HasAuto && !UnitValue.Auto.HasGrow);
        Check("unit stretch", UnitValue.Stretch(2f).IsStretch && UnitValue.Stretch(2f).Grow == 2f);
        Check("unit percent floor", Near(UnitValue.Percentage(50f, -8f).Floor(200f), 92f));
        Check("unit arithmetic", Near((UnitValue.Stretch(1f) + 10f).Px, 10f) && Near((UnitValue.Percentage(50f) - 8f).Floor(100f), 42f));
        Check("unit scale", Near((UnitValue.Pixels(30f) * 0.5f).Px, 15f));
        Check("unit shrinkable", UnitValue.Pixels(200f).Shrinkable(0.5f) is { Px: 200f, Shrink: 0.5f, HasShrink: true });
        Check("unit implicit", ((UnitValue)12).IsPixels && ((UnitValue)12f).Px == 12f);
        Check("unit lerp", Near(UnitValue.Lerp(UnitValue.Pixels(10f), UnitValue.Pixels(20f), 0.25f).Px, 12.5f));
        Check("unit resolve", Near(UnitValue.Percentage(50f, 4f).Resolve(200f, 30f), 104f) && Near((UnitValue.Auto + 5f).Resolve(200f, 30f), 35f));
        Check("unit equality", UnitValue.Pixels(10f) == new UnitValue(10f) && UnitValue.Auto != UnitValue.Pixels(0f));
    }

    // ================================================================ layout engine
    private static UiLayoutStyle RowS(UnitValue w, UnitValue h, float gap = 0f, UiAlign align = UiAlign.Stretch, UiJustify justify = UiJustify.Start)
        => UiLayoutStyle.Default with { Layout = UiLayoutType.Row, Width = w, Height = h, Gap = gap, AlignItems = align, Justify = justify };
    private static UiLayoutStyle ColS(UnitValue w, UnitValue h, float gap = 0f, UiAlign align = UiAlign.Stretch)
        => UiLayoutStyle.Default with { Layout = UiLayoutType.Column, Width = w, Height = h, Gap = gap, AlignItems = align };
    private static UiLayoutStyle Fix(UnitValue w, UnitValue h) => UiLayoutStyle.Default with { Width = w, Height = h };
    private static UiLayoutStyle GrowW(UnitValue w) => UiLayoutStyle.Default with { Width = w };

    private static void TestLayout()
    {
        // ---- grow distribution
        {
            var root = new UiLayoutNode(RowS(300f, 100f));
            var a = root.Add(new UiLayoutNode(Fix(60f, UnitValue.Auto)));
            var b = root.Add(new UiLayoutNode(GrowW(UnitValue.Stretch(1f))));
            var c = root.Add(new UiLayoutNode(GrowW(UnitValue.Stretch(2f))));
            UiLayoutTree.Layout(root, 300f, 100f);
            Check("layout grow widths", Near(a.Rect.W, 60f) && Near(b.Rect.W, 80f) && Near(c.Rect.W, 160f), $"{Fmt(a.Rect)} {Fmt(b.Rect)} {Fmt(c.Rect)}");
            Check("layout grow positions", Near(a.Rect.X, 0f) && Near(b.Rect.X, 60f) && Near(c.Rect.X, 140f), $"{a.Rect.X} {b.Rect.X} {c.Rect.X}");
            Check("layout row stretch height", Near(a.Rect.H, 100f) && Near(c.Rect.H, 100f));
        }
        // ---- max clamp during grow
        {
            var root = new UiLayoutNode(RowS(300f, 100f));
            var a = root.Add(new UiLayoutNode(UiLayoutStyle.Default with { Width = UnitValue.Stretch(1f), MaxWidth = 80f }));
            var b = root.Add(new UiLayoutNode(GrowW(UnitValue.Stretch(1f))));
            UiLayoutTree.Layout(root, 300f, 100f);
            Check("layout grow max clamp", Near(a.Rect.W, 80f) && Near(b.Rect.W, 220f), $"{a.Rect.W} {b.Rect.W}");
        }
        // ---- shrink
        {
            var root = new UiLayoutNode(RowS(200f, 100f));
            var a = root.Add(new UiLayoutNode(Fix(UnitValue.Pixels(150f).Shrinkable(), UnitValue.Auto)));
            var b = root.Add(new UiLayoutNode(Fix(UnitValue.Pixels(100f).Shrinkable(), UnitValue.Auto)));
            UiLayoutTree.Layout(root, 200f, 100f);
            Check("layout shrink proportional", Near(a.Rect.W, 120f) && Near(b.Rect.W, 80f), $"{a.Rect.W} {b.Rect.W}");
            Check("layout shrink positions", Near(a.Rect.X, 0f) && Near(b.Rect.X, 120f));

            var root2 = new UiLayoutNode(RowS(200f, 100f));
            var c = root2.Add(new UiLayoutNode(Fix(150f, UnitValue.Auto)));
            var d = root2.Add(new UiLayoutNode(Fix(100f, UnitValue.Auto)));
            UiLayoutTree.Layout(root2, 200f, 100f);
            Check("layout non-shrinkable overflows", Near(c.Rect.W, 150f) && Near(d.Rect.W, 100f) && Near(d.Rect.X, 150f));
        }
        // ---- padding + gap + grow
        {
            var root = new UiLayoutNode(RowS(300f, 100f, 10f) with { Padding = new UiEdgeLengths(10f) });
            var a = root.Add(new UiLayoutNode(GrowW(UnitValue.Stretch(1f))));
            var b = root.Add(new UiLayoutNode(GrowW(UnitValue.Stretch(1f))));
            UiLayoutTree.Layout(root, 300f, 100f);
            Check("layout padding gap grow", RectNear(a.Rect, 10f, 10f, 135f, 80f) && RectNear(b.Rect, 155f, 10f, 135f, 80f), $"{Fmt(a.Rect)} {Fmt(b.Rect)}");
            Check("layout content rect", RectNear(root.ContentRect, 10f, 10f, 280f, 80f));
        }
        // ---- column with spacer
        {
            var root = new UiLayoutNode(ColS(200f, 100f));
            var top = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 30f)));
            var spacer = root.Add(new UiLayoutNode(UiLayoutStyle.Default with { Height = UnitValue.Stretch(1f) }));
            var bottom = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 20f)));
            UiLayoutTree.Layout(root, 200f, 100f);
            Check("layout column spacer", Near(top.Rect.Y, 0f) && Near(top.Rect.H, 30f) && Near(spacer.Rect.Y, 30f) && Near(spacer.Rect.H, 50f) && Near(bottom.Rect.Y, 80f) && Near(bottom.Rect.H, 20f), $"{Fmt(top.Rect)} {Fmt(spacer.Rect)} {Fmt(bottom.Rect)}");
            Check("layout column cross stretch", Near(top.Rect.W, 200f) && Near(bottom.Rect.W, 200f));
        }
        // ---- justify + align
        {
            double sumCenter = 0, sumEnd = 0, sumBetween = 0;
            foreach (var (justify, expectFirst) in new[] { (UiJustify.Center, 100f), (UiJustify.End, 200f), (UiJustify.SpaceBetween, 0f), (UiJustify.SpaceAround, 50f) })
            {
                var root = new UiLayoutNode(RowS(300f, 50f, 0f, UiAlign.Center, justify));
                var a = root.Add(new UiLayoutNode(Fix(50f, 20f)));
                var b = root.Add(new UiLayoutNode(Fix(50f, 20f)));
                UiLayoutTree.Layout(root, 300f, 50f);
                float exp = expectFirst;
                Check("layout justify " + justify, Near(a.Rect.X, exp) && Near(a.Rect.Y, 15f) && Near(a.Rect.H, 20f), $"first={Fmt(a.Rect)} second={Fmt(b.Rect)}");
                if (justify == UiJustify.Center) sumCenter = b.Rect.X;
                if (justify == UiJustify.End) sumEnd = b.Rect.X;
                if (justify == UiJustify.SpaceBetween) sumBetween = b.Rect.X;
            }
            Check("layout justify center second", Near((float)sumCenter, 150f));
            Check("layout justify end second", Near((float)sumEnd, 250f));
            Check("layout justify between second", Near((float)sumBetween, 250f));
        }
        // ---- align items center/end
        {
            var root = new UiLayoutNode(RowS(200f, 100f, 0f, UiAlign.Center));
            var a = root.Add(new UiLayoutNode(Fix(40f, 30f)));
            var b = root.Add(new UiLayoutNode(Fix(40f, 30f) with { AlignSelf = UiAlign.End }));
            UiLayoutTree.Layout(root, 200f, 100f);
            Check("layout align center/end", Near(a.Rect.Y, 35f) && Near(b.Rect.Y, 70f), $"{a.Rect.Y} {b.Rect.Y}");
        }
        // ---- wrap
        {
            var outer = new UiLayoutNode(ColS(100f, 300f));
            var root = outer.Add(new UiLayoutNode(RowS(100f, UnitValue.Auto, 10f) with { Wrap = true, LineGap = 4f }));
            var a = root.Add(new UiLayoutNode(Fix(40f, 20f)));
            var b = root.Add(new UiLayoutNode(Fix(40f, 20f)));
            var c = root.Add(new UiLayoutNode(Fix(40f, 20f)));
            UiLayoutTree.Layout(outer, 100f, 300f);
            Check("layout wrap positions", Near(a.Rect.X, 0f) && Near(a.Rect.Y, 0f) && Near(b.Rect.X, 50f) && Near(b.Rect.Y, 0f) && Near(c.Rect.X, 0f) && Near(c.Rect.Y, 24f), $"{Fmt(a.Rect)} {Fmt(b.Rect)} {Fmt(c.Rect)}");
            Check("layout wrap auto height", Near(root.Rect.H, 44f), $"h={root.Rect.H}");
        }
        // ---- grid
        {
            var outer = new UiLayoutNode(ColS(300f, 300f));
            var st = UiLayoutStyle.Default with { Layout = UiLayoutType.Grid, Columns = 3, Width = 300f, Height = UnitValue.Auto, Gap = 10f, LineGap = 5f };
            var root = outer.Add(new UiLayoutNode(st));
            var a = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 20f)));
            var b = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 40f)));
            var c = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 30f)));
            var d = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 25f)));
            UiLayoutTree.Layout(outer, 300f, 300f);
            float colW = (300f - 20f) / 3f;
            Check("layout grid cells", Near(a.Rect.W, colW) && Near(b.Rect.X, colW + 10f) && Near(c.Rect.X, 2 * (colW + 10f)) && Near(a.Rect.H, 20f) && Near(b.Rect.H, 40f) && Near(c.Rect.Y, 0f), $"{Fmt(a.Rect)} {Fmt(b.Rect)} {Fmt(c.Rect)}");
            Check("layout grid rows", Near(d.Rect.X, 0f) && Near(d.Rect.Y, 45f) && Near(d.Rect.W, colW) && Near(root.Rect.H, 70f), $"{Fmt(d.Rect)} rootH={root.Rect.H}");
        }
        // ---- overlay
        {
            var root = new UiLayoutNode(UiLayoutStyle.Default with { Layout = UiLayoutType.Overlay, Width = 200f, Height = 100f });
            var a = root.Add(new UiLayoutNode(UiLayoutStyle.Default));
            var b = root.Add(new UiLayoutNode(Fix(40f, 20f) with { AlignSelf = UiAlign.Center }));
            UiLayoutTree.Layout(root, 200f, 100f);
            Check("layout overlay stretch", RectNear(a.Rect, 0f, 0f, 200f, 100f));
            Check("layout overlay center", RectNear(b.Rect, 80f, 40f, 40f, 20f), Fmt(b.Rect));
        }
        // ---- absolute / self-directed with anchors
        {
            var root = new UiLayoutNode(ColS(200f, 100f) with { Padding = new UiEdgeLengths(10f) });
            var a = root.Add(new UiLayoutNode(Fix(50f, 20f) with { Position = UiPositionType.SelfDirected, Left = 20f, Top = 30f }));
            var b = root.Add(new UiLayoutNode(Fix(50f, 20f) with { Position = UiPositionType.SelfDirected, Right = 10f, Bottom = 10f }));
            var c = root.Add(new UiLayoutNode(UiLayoutStyle.Default with { Position = UiPositionType.SelfDirected, Left = 10f, Right = 20f, Top = 5f, Height = 10f }));
            var flow = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 15f)));
            UiLayoutTree.Layout(root, 200f, 100f);
            Check("layout absolute left/top", RectNear(a.Rect, 30f, 40f, 50f, 20f), Fmt(a.Rect));
            Check("layout absolute right/bottom", RectNear(b.Rect, 130f, 60f, 50f, 20f), Fmt(b.Rect));
            Check("layout absolute both anchors stretch", RectNear(c.Rect, 20f, 15f, 150f, 10f), Fmt(c.Rect));
            Check("layout flow ignores absolute", RectNear(flow.Rect, 10f, 10f, 180f, 15f), Fmt(flow.Rect));
        }
        // ---- aspect ratio
        {
            var root = new UiLayoutNode(ColS(200f, 200f));
            var a = root.Add(new UiLayoutNode(Fix(100f, UnitValue.Auto) with { AspectRatio = 2f }));
            UiLayoutTree.Layout(root, 200f, 200f);
            Check("layout aspect ratio", Near(a.Rect.W, 100f) && Near(a.Rect.H, 50f), Fmt(a.Rect));
        }
        // ---- percentages + min/max
        {
            var root = new UiLayoutNode(RowS(200f, 50f));
            var a = root.Add(new UiLayoutNode(Fix(UnitValue.Percentage(50f), 20f)));
            var b = root.Add(new UiLayoutNode(Fix(UnitValue.Percentage(50f, 10f), 20f)));
            var c = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, 20f) with { Width = UnitValue.Percentage(10f), MinWidth = 40f }));
            UiLayoutTree.Layout(root, 200f, 50f);
            Check("layout percentage widths", Near(a.Rect.W, 100f) && Near(b.Rect.W, 110f) && Near(c.Rect.W, 40f), $"{a.Rect.W} {b.Rect.W} {c.Rect.W}");

            var root3 = new UiLayoutNode(RowS(300f, 50f));
            var d = root3.Add(new UiLayoutNode(Fix(UnitValue.Pixels(200f), 20f) with { MaxWidth = UnitValue.Percentage(50f) }));
            UiLayoutTree.Layout(root3, 300f, 50f);
            Check("layout max percent", Near(d.Rect.W, 150f), $"w={d.Rect.W}");
        }
        // ---- intrinsic sizing (auto size from children) + content sizer
        {
            var outer = new UiLayoutNode(ColS(400f, 400f));
            var root = outer.Add(new UiLayoutNode(ColS(UnitValue.Auto, UnitValue.Auto, 5f) with { AlignSelf = UiAlign.Start }));
            var a = root.Add(new UiLayoutNode(Fix(50f, 20f)) { ContentSizer = (_, _) => (50f, 20f) });
            var b = root.Add(new UiLayoutNode(Fix(UnitValue.Auto, UnitValue.Auto)) { ContentSizer = (_, _) => (80f, 30f) });
            UiLayoutTree.Layout(outer, 400f, 400f);
            Check("layout intrinsic auto size", Near(root.Rect.W, 80f) && Near(root.Rect.H, 55f), Fmt(root.Rect));
            Check("layout intrinsic children stretch", Near(a.Rect.W, 50f) && Near(a.Rect.H, 20f) && Near(b.Rect.W, 80f) && Near(b.Rect.H, 30f), $"{Fmt(a.Rect)} {Fmt(b.Rect)}");
        }
        {
            var outer = new UiLayoutNode(ColS(400f, 400f));
            var root = outer.Add(new UiLayoutNode(Fix(UnitValue.Auto, UnitValue.Auto) with { Padding = new UiEdgeLengths(4f), AlignSelf = UiAlign.Start }) { ContentSizer = (aw, ah) => (30f, 12f) });
            UiLayoutTree.Layout(outer, 400f, 400f);
            Check("layout content sizer + padding", Near(root.Rect.W, 38f) && Near(root.Rect.H, 20f), Fmt(root.Rect));
        }
        // ---- hidden elements take no space
        {
            var root = new UiLayoutNode(RowS(200f, 40f, 10f));
            var a = root.Add(new UiLayoutNode(Fix(50f, 20f)));
            root.Add(new UiLayoutNode(Fix(50f, 20f) with { Hidden = true }));
            var c = root.Add(new UiLayoutNode(Fix(50f, 20f)));
            UiLayoutTree.Layout(root, 200f, 40f);
            Check("layout hidden skipped", Near(c.Rect.X, 60f), Fmt(c.Rect));
        }
        // ---- nesting + reverse
        {
            var page = new UiLayoutNode(ColS(300f, 200f, 8f) with { Padding = new UiEdgeLengths(10f) });
            var header = page.Add(new UiLayoutNode(RowS(UnitValue.Stretch(1f), 24f, 6f)));
            var h1 = header.Add(new UiLayoutNode(GrowW(UnitValue.Stretch(1f))));
            var h2 = header.Add(new UiLayoutNode(Fix(40f, 24f)));
            var body = page.Add(new UiLayoutNode(UiLayoutStyle.Default with { Height = UnitValue.Stretch(1f) }));
            UiLayoutTree.Layout(page, 300f, 200f);
            Check("layout nested header", RectNear(h1.Rect, 10f, 10f, 234f, 24f) && RectNear(h2.Rect, 250f, 10f, 40f, 24f), $"{Fmt(h1.Rect)} {Fmt(h2.Rect)}");
            Check("layout nested body fills remainder", RectNear(body.Rect, 10f, 42f, 280f, 148f), Fmt(body.Rect));

            var rroot = new UiLayoutNode(RowS(200f, 20f) with { Reverse = true });
            var r1 = rroot.Add(new UiLayoutNode(Fix(30f, 20f)));
            var r2 = rroot.Add(new UiLayoutNode(Fix(50f, 20f)));
            UiLayoutTree.Layout(rroot, 200f, 20f);
            Check("layout reverse order", Near(r2.Rect.X, 0f) && Near(r1.Rect.X, 50f), $"{Fmt(r1.Rect)} {Fmt(r2.Rect)}");
        }
    }
}
