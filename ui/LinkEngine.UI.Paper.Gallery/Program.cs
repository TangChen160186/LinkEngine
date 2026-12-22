using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;
using LinkEngine.UI.Paper.Apps;

namespace LinkEngine.UI.Paper.Gallery;

/// <summary>
/// Standalone entry point of the Paper UI component gallery. It runs entirely on the new framework: OpenGL window via
/// the shared app host, PaperUi for the whole window, and no dependency on LinkEngine.Editor or the legacy UI toolkit.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--help") >= 0)
        {
            Console.WriteLine("LinkEngine.UI.Paper.Gallery — component gallery for the Paper UI framework");
            Console.WriteLine("  --state default|menu|dialog|light   initial demo state (default: default)");
            Console.WriteLine("  --width N --height N                window / capture size (default 1360x860)");
            Console.WriteLine("  --capture out.png --frames N        render N frames in a hidden window and save a PNG");
            return 0;
        }
        var opt = HostArgs.Parse(args, 1360, 860);
        string state = "default";
        for (int i = 0; i < args.Length; i++) if (args[i] == "--state" && i + 1 < args.Length) state = args[++i].ToLowerInvariant();
        var app = new GalleryApp(state);
        using var window = new PaperAppWindow("LinkEngine.UI.Paper — Gallery", opt, app.CreateUi, app.Build, () => app.Theme);
        window.Run();
        return 0;
    }
}
