using System.Diagnostics;
using System.IO.Compression;
using LinkEngine.UI.Core;
using LinkEngine.UI.OpenGL;
using LinkEngine.UI.Text;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace LinkEngine.UI.Paper.Apps;

/// <summary>Command-line options shared by the standalone Paper apps (gallery / demo).</summary>
public sealed class HostOptions
{
    public int Width = 1360, Height = 860;
    public string CapturePath;
    public int CaptureFrames = 40;
    public float FixedDelta = 1f / 60f;
    public bool Automation => CapturePath != null;
}

/// <summary>
/// Minimal standalone window host for the Paper sample apps: OpenGL 4.5 window (OpenTK), UiRenderer backend,
/// FontManager text provider with system fonts, and direct forwarding of raw input events into PaperUi's own input
/// device. It knows nothing about the engine. Supports hidden-window capture:
/// <c>--capture out.png --frames N</c> renders a fixed-step frame sequence off-screen and writes a PNG.
/// </summary>
public sealed class PaperAppWindow : GameWindow
{
    private readonly HostOptions _opt;
    private readonly Func<IUiFontProvider, PaperUi> _createUi;
    private readonly Action<PaperUi, float> _build;
    private readonly Func<PaperTheme> _theme;
    private UiRenderer _renderer;
    private FontManager _fonts;
    private PaperUi _ui;
    private int _frame;
    private string _clipboard = "";
    private readonly Stopwatch _clock = new();

    public PaperAppWindow(string title, HostOptions options, Func<IUiFontProvider, PaperUi> createUi, Action<PaperUi, float> build, Func<PaperTheme> theme)
        : base(new GameWindowSettings { UpdateFrequency = 0.0 }, new NativeWindowSettings
        {
            ClientSize = new Vector2i(options.Width, options.Height),
            Location = new Vector2i(80, 50),
            Title = title,
            API = ContextAPI.OpenGL, APIVersion = new Version(4, 5), Profile = ContextProfile.Core, Flags = ContextFlags.ForwardCompatible,
            Vsync = options.Automation ? VSyncMode.Off : VSyncMode.On,
            StartFocused = !options.Automation,
            StartVisible = !options.Automation,
            WindowBorder = WindowBorder.Resizable,
        })
    {
        _opt = options; _createUi = createUi; _build = build; _theme = theme;
    }

    protected override void OnLoad()
    {
        base.OnLoad();
        _renderer = new UiRenderer();
        string regular = FontManager.FallbackFont(false), bold = FontManager.FallbackFont(true);
        string mono = File.Exists(@"C:\Windows\Fonts\consola.ttf") ? @"C:\Windows\Fonts\consola.ttf" : regular;
        string monoBold = File.Exists(@"C:\Windows\Fonts\consolab.ttf") ? @"C:\Windows\Fonts\consolab.ttf" : bold;
        _fonts = new FontManager(_renderer, regular, bold, mono, monoBold);
        _ui = _createUi(_fonts);
        _ui.SetClipboardHandler(() => _clipboard, s => _clipboard = s ?? "");
        _clock.Start();
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        if (_ui == null) return;
        float dt = _opt.Automation ? _opt.FixedDelta : (float)Math.Min(0.1, Math.Max(0.0001, _clock.Elapsed.TotalSeconds));
        _clock.Restart();
        var fb = FramebufferSize; var client = ClientSize;
        if (fb.X <= 0 || fb.Y <= 0 || client.X <= 0 || client.Y <= 0) return;
        float lw = client.X, lh = client.Y, pixelRatio = fb.X / lw;

        _ui.SetResolution(lw, lh, pixelRatio);
        _ui.BeginFrame(dt);
        _build(_ui, dt);
        _ui.EndFrame();
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        if (_ui == null) return;
        var fb = FramebufferSize; var client = ClientSize;
        if (fb.X <= 0 || fb.Y <= 0 || client.X <= 0 || client.Y <= 0) return;

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, fb.X, fb.Y);
        var bg = _theme().WindowBg;
        GL.ClearColor(bg.R, bg.G, bg.B, 1f);
        GL.Clear(ClearBufferMask.ColorBufferBit);
        var surface = new UiSurfaceInfo(client.X, client.Y, fb.X, fb.Y);
        _renderer.Render(_ui.DrawList, surface);

        _frame++;
        if (_opt.CapturePath != null && _frame >= Math.Max(2, _opt.CaptureFrames))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_opt.CapturePath))!);
                SaveFramebuffer(_opt.CapturePath, fb.X, fb.Y);
                Console.WriteLine($"CAPTURE_SAVED {_opt.CapturePath} ({fb.X}x{fb.Y}) frame={_frame} elements={_ui.ElementCount} ms={_ui.MillisecondsSpent:0.00}");
            }
            catch (Exception ex) { Console.Error.WriteLine("Capture failed: " + ex); }
            Close();
        }
        // Present the frame: OpenTK's GameWindow loop does not swap buffers for us (the editor host swaps explicitly too).
        SwapBuffers();
    }

    protected override void OnUnload()
    {
        _fonts?.Dispose();
        _renderer?.Dispose();
        base.OnUnload();
    }

    // ---- raw input → PaperUi input device (the framework latches edges per frame)
    protected override void OnMouseMove(MouseMoveEventArgs e) { base.OnMouseMove(e); _ui?.SetPointerPosition(e.Position.X, e.Position.Y); }
    protected override void OnMouseDown(MouseButtonEventArgs e) { base.OnMouseDown(e); _ui?.SetPointerButton(MapButton(e.Button), true); }
    protected override void OnMouseUp(MouseButtonEventArgs e) { base.OnMouseUp(e); _ui?.SetPointerButton(MapButton(e.Button), false); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { base.OnMouseWheel(e); _ui?.SetPointerWheel(e.Offset.Y, e.Offset.X); }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_ui == null) return;
        _ui.SetModifiers(e.Modifiers.HasFlag(KeyModifiers.Shift), e.Modifiers.HasFlag(KeyModifiers.Control), e.Modifiers.HasFlag(KeyModifiers.Alt));
        if (Enum.TryParse<UiKey>(e.Key.ToString(), out var key)) _ui.SetKey(key, true);
    }

    protected override void OnKeyUp(KeyboardKeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (_ui != null && Enum.TryParse<UiKey>(e.Key.ToString(), out var key)) _ui.SetKey(key, false);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_ui == null || e.Unicode < 32 || e.Unicode == 127) return;
        try { _ui.AddInputCharacter(char.ConvertFromUtf32((int)e.Unicode)); } catch { }
    }

    private static UiMouseButton MapButton(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton b)
        => b == OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Right ? UiMouseButton.Right
         : b == OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Middle ? UiMouseButton.Middle : UiMouseButton.Left;

    // ---- PNG capture (no engine dependency)
    private static void SaveFramebuffer(string path, int w, int h)
    {
        var pixels = new byte[w * h * 4];
        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        GL.ReadPixels(0, 0, w, h, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        using var row = new MemoryStream(w * 4 + 1);
        using var raw = new MemoryStream();
        for (int y = h - 1; y >= 0; y--)
        {
            raw.WriteByte(0); // filter: none
            raw.Write(pixels, y * w * 4, w * 4);
        }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(z);
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> ihdr = stackalloc byte[13];
        WriteBe(ihdr[..4], w); WriteBe(ihdr[4..8], h);
        ihdr[8] = 8; ihdr[9] = 6; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        WriteChunk(fs, "IHDR", ihdr.ToArray());
        WriteChunk(fs, "IDAT", compressed.ToArray());
        WriteChunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void WriteBe(Span<byte> dst, int value) { dst[0] = (byte)(value >> 24); dst[1] = (byte)(value >> 16); dst[2] = (byte)(value >> 8); dst[3] = (byte)value; }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4]; WriteBe(len, data.Length); s.Write(len);
        var typeBytes = new byte[4]; for (int i = 0; i < 4; i++) typeBytes[i] = (byte)type[i];
        s.Write(typeBytes); s.Write(data);
        uint crc = Crc32(typeBytes, 0xFFFFFFFFu); crc = Crc32(data, crc) ^ 0xFFFFFFFFu;
        Span<byte> c = stackalloc byte[4]; WriteBe(c, unchecked((int)crc)); s.Write(c);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();
    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }
    private static uint Crc32(byte[] data, uint crc)
    {
        for (int i = 0; i < data.Length; i++) crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}

/// <summary>Shared command-line helpers for the sample apps.</summary>
public static class HostArgs
{
    public static HostOptions Parse(string[] args, int defaultWidth = 1360, int defaultHeight = 860)
    {
        var o = new HostOptions { Width = defaultWidth, Height = defaultHeight };
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (a)
            {
                case "--capture": o.CapturePath = Next(); break;
                case "--frames": if (int.TryParse(Next(), out int f)) o.CaptureFrames = f; break;
                case "--width": if (int.TryParse(Next(), out int w)) o.Width = Math.Clamp(w, 320, 3840); break;
                case "--height": if (int.TryParse(Next(), out int h)) o.Height = Math.Clamp(h, 240, 2160); break;
            }
        }
        return o;
    }
}
