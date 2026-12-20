using System.Text;
using LinkEngine.Core;
using LinkEngine.Editor.Automation;
using LinkEngine.Editor.SelfTests;
using LinkEngine.Player;
using Xunit;

namespace LinkEngine.Editor;

/// <summary>
/// The single entry point of the engine executable: editor, player, logic self-tests, interactive regression modules,
/// screenshots and demo states are all selected from here (App.Run(args) &lt;- Program.Main(args)).
/// </summary>
public static class App
{
    public static int Run(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        var cli = CliOptions.Parse(args);
        if (cli.Help) { Console.WriteLine(CliOptions.HelpText); return 0; }
        if (cli.Error.Length > 0)
        {
            Console.Error.WriteLine("error: " + cli.Error);
            Console.Error.WriteLine("run with --help for the full option list");
            return 2;
        }
        if (cli.SelfTest) return SelfTestRunner.Run(cli.Verbose);
        if (cli.PlayerMode) return PlayerHost.Run(cli);

        ResolveProject(cli);
        Directory.CreateDirectory(Path.Combine(cli.ProjectRoot, "Assets"));
        if (cli.TestModule.Length > 0) return RunModuleTest(cli);
        return RunEditor(cli);
    }

    private static void ResolveProject(CliOptions cli)
    {
        if (!string.IsNullOrEmpty(cli.ProjectRoot)) return;
        string cwd = Directory.GetCurrentDirectory();
        string[] candidates = { cwd, Path.Combine(cwd, "samples", "StarterProject"), Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples", "StarterProject"), @"E:/LinkEngine/samples/StarterProject" };
        foreach (var c in candidates)
            if (Directory.Exists(Path.Combine(c, "Assets"))) { cli.ProjectRoot = Path.GetFullPath(c); return; }
        cli.ProjectRoot = Path.Combine(cwd, "StarterProject");
    }

    private static EditorOptions BuildOptions(CliOptions cli, bool automation)
    {
        var o = new EditorOptions
        {
            ProjectRoot = cli.ProjectRoot,
            StartupScene = cli.Scene,
            CapturePath = cli.CapturePath,
            CaptureFrames = cli.Frames,
            SelectObject = cli.SelectObject,
            StartPlay = cli.StartPlay,
            StartPaused = cli.StartPaused,
            OpenPreferences = cli.Prefs,
            Automation = automation,
            FixedDelta = automation ? 1f / 60f : 0f,
            DemoUi = cli.DemoUi,
        };
        o.OpenPanels.AddRange(cli.OpenPanels);
        o.OpenAssets.AddRange(cli.OpenAssets);
        return o;
    }

    // ---------------------------------------------------------------- interactive editor / capture / demo
    private static int RunEditor(CliOptions cli)
    {
        bool automation = cli.CapturePath.Length > 0; // demos alone still open a visible window; capture is headless
        var opts = BuildOptions(cli, automation);
        if (cli.DemoUi > 0 && !DemoUi.IsValid(cli.DemoUi))
        {
            Console.Error.WriteLine($"error: --demo-ui {cli.DemoUi} is not a known state (1..{DemoUi.States.Length})");
            return 2;
        }
        Logger.Info($"Launching LinkEngine — project '{Path.GetFullPath(cli.ProjectRoot)}'", "Editor");
        using var app = new EditorApplication(opts);
        if (cli.DemoUi > 0) DemoUi.Apply(app, cli.DemoUi);
        app.Run();
        return 0;
    }

    // ---------------------------------------------------------------- module regression (--<module>-test)
    private static int RunModuleTest(CliOptions cli)
    {
        if (cli.TestModule == "input") return InputTestSuite.Run(cli.Verbose);

        string module = cli.TestModule;
        var report = new TestReporter(module);
        var script = new FrameScript();
        script.OnStepError = (name, ex) => report.Fail(name, ex is AssertException ? ex.Message : ex.GetType().Name + ": " + ex.Message);

        var opts = BuildOptions(cli, automation: true);
        if (string.IsNullOrEmpty(opts.StartupScene)) opts.StartupScene = module == "player" ? "FPSRange" : "Playground";
        if (module == "player") opts.StartPlay = true;
        if (cli.Frames != 28) opts.CaptureFrames = cli.Frames;
        opts.FrameScript = script.Invoke;

        Logger.Info($"Launching LinkEngine {module}-test — project '{Path.GetFullPath(cli.ProjectRoot)}'", "Test");
        using var app = new EditorApplication(opts);
        if (module != "ui" && module != "player") { Console.Error.WriteLine($"error: no suite registered for module '{module}'"); return 2; }

        // The suites resolve scene objects, so they are built on the first rendered frame (after the scene is loaded).
        // Watchdog: a script that stops advancing must fail the run instead of hanging the process.
        script.At(1, "setup", () =>
        {
            if (module == "ui") UiTestSuite.Build(app, script, report); else PlayerTestSuite.Build(app, script, report);
            script.At(Math.Max(script.LastFrame, 120) + 600, "watchdog", () => { report.Fail("watchdog", "script did not finish in time"); app.Close(); });
        });

        // Regression runs must never leave the project modified (render settings / editor style are written on change).
        var snapshot = new ProjectSnapshot(cli.ProjectRoot);
        app.Run();
        snapshot.Restore();
        return report.Finish() ? 0 : 1;
    }
}
