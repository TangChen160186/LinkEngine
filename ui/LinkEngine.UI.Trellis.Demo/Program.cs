using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;
using LinkEngine.UI.Trellis.Apps;

namespace LinkEngine.UI.Trellis.Demo;

/// <summary>Standalone entry point for the "Trellis Assets" sample application.</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--help") >= 0)
        {
            Console.WriteLine("LinkEngine.UI.Trellis.Demo — \"Trellis Assets\" sample app for the Trellis UI framework");
            Console.WriteLine("  --state default|menu|delete|about|light   initial demo state (default: default)");
            Console.WriteLine("  --width N --height N                      window / capture size (default 1360x860)");
            Console.WriteLine("  --capture out.png --frames N              render N frames in a hidden window and save a PNG");
            return 0;
        }
        var opt = HostArgs.Parse(args, 1360, 860);
        string state = (opt.State ?? "default").ToLowerInvariant();
        UiTheme theme = state == "light" ? UiTheme.Light() : UiTheme.Graphite();
        DemoApp app = null;
        using var window = new UiAppWindow("LinkEngine.UI.Trellis.Demo — Trellis Assets", opt,
            fonts => { var ui = new UiRuntime(fonts, theme, BuiltInIcons.EnsureDefault()); app = new DemoApp(ui, state); app.Build(); return ui; },
            (w, ui) => { },
            () => app?.Theme ?? theme);
        window.Run();
        return 0;
    }
}
