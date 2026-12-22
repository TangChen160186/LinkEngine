using LinkEngine.UI.Paper.Apps;

namespace LinkEngine.UI.Paper.Demo;

/// <summary>
/// Standalone entry point of the Paper UI demo application ("Paper Assets"): a small asset library written entirely
/// with LinkEngine.UI.Paper, hosted by the shared OpenGL app host without LinkEngine.Editor or the legacy UI toolkit.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--help") >= 0)
        {
            Console.WriteLine("LinkEngine.UI.Paper.Demo — Paper Assets: a complete mini application built with PaperUi");
            Console.WriteLine("  --state default|menu|delete|about|light   initial state (default: default)");
            Console.WriteLine("  --width N --height N                     window / capture size (default 1360x860)");
            Console.WriteLine("  --capture out.png --frames N             render N frames in a hidden window and save a PNG");
            Console.WriteLine("  shortcuts: Ctrl+N new · Ctrl+D duplicate · Delete remove · Esc close overlay · click menus/cards");
            return 0;
        }
        var opt = HostArgs.Parse(args, 1360, 860);
        string state = "default";
        for (int i = 0; i < args.Length; i++) if (args[i] == "--state" && i + 1 < args.Length) state = args[++i].ToLowerInvariant();
        var app = new DemoApp(state);
        using var window = new PaperAppWindow("LinkEngine.UI.Paper — Paper Assets (demo)", opt, app.CreateUi, app.Build, () => app.Theme);
        window.Run();
        return 0;
    }
}
