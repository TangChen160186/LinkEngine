namespace LinkEngine.Editor;

/// <summary>Parsed command line. Every mode of the engine (editor, player, tests, screenshots, demos) is selected here.</summary>
public sealed class CliOptions
{
    public string ProjectRoot = "";
    public string Scene = "";
    public string CapturePath = "";
    public int Frames = 28;
    public int DemoUi = 0;
    public string TestModule = "";
    public bool SelfTest, Help, Verbose, PlayerMode;
    public List<string> OpenPanels = new();
    public List<string> OpenAssets = new();
    public string SelectObject = "";
    public bool StartPlay, StartPaused, Prefs;
    // player mode
    public int Width = 1280, Height = 720;
    public bool Fullscreen, NoVsync, Stats;
    public string Error = "";

    public static readonly string[] Modules = { "ui", "input", "player" };

    public static CliOptions Parse(string[] args)
    {
        var o = new CliOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (a)
            {
                case "--project": o.ProjectRoot = Next(); break;
                case "--scene": o.Scene = Next(); break;
                case "--capture": case "--screenshot": o.CapturePath = Next(); break;
                case "--frames": if (!int.TryParse(Next(), out o.Frames)) o.Error = "--frames expects a number"; break;
                case "--demo-ui": if (!int.TryParse(Next(), out o.DemoUi)) o.Error = "--demo-ui expects a number"; break;
                case "--open": o.OpenPanels.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries)); break;
                case "--open-asset": o.OpenAssets.Add(Next()); break;
                case "--open-graph": o.OpenAssets.Add("graph:" + Next()); break;
                case "--open-animator": o.OpenAssets.Add("animator:" + Next()); break;
                case "--open-animation": o.OpenAssets.Add("animation:" + Next()); break;
                case "--asset": o.OpenAssets.Add("asset:" + Next()); break;
                case "--select": o.SelectObject = Next(); break;
                case "--play": o.StartPlay = true; break;
                case "--paused": o.StartPaused = true; break;
                case "--prefs": o.Prefs = true; break;
                case "--selftest": o.SelfTest = true; break;
                case "--player": o.PlayerMode = true; break;
                case "--width": if (!int.TryParse(Next(), out o.Width)) o.Error = "--width expects a number"; break;
                case "--height": if (!int.TryParse(Next(), out o.Height)) o.Error = "--height expects a number"; break;
                case "--fullscreen": o.Fullscreen = true; break;
                case "--no-vsync": o.NoVsync = true; break;
                case "--stats": o.Stats = true; break;
                case "--verbose": case "-v": o.Verbose = true; break;
                case "--help": case "-h": case "/?": o.Help = true; break;
                default:
                    if (a.StartsWith("--") && a.EndsWith("-test"))
                    {
                        string mod = a[2..^5].ToLowerInvariant();
                        if (mod == "self") { o.SelfTest = true; break; }
                        if (Array.IndexOf(Modules, mod) < 0) { o.Error = $"unknown test module '--{mod}-test' (known: --selftest, {string.Join(", ", Modules.Select(m => $"--{m}-test"))})"; break; }
                        o.TestModule = mod; break;
                    }
                    o.Error = $"unknown argument '{a}'";
                    break;
            }
        }
        return o;
    }

    public static string HelpText => """
LinkEngine — single executable (editor + player + tests + capture)

USAGE
  LinkEngine [options]

MODES
  (no mode switch)            Interactive editor (window visible)
  --player                    Standalone runtime player (absorbed into this executable)
  --selftest                  Headless logic self-tests, then exit (exit code 0/1)
  --ui-test                   Interactive UI regression, frame-driven, injected input
  --input-test                Input state-machine regression (edge latching, same-frame clicks)
  --player-test               Runtime gameplay regression (FPS scene: capture, fire, reload, move)
  --demo-ui <N>               Jump straight to demo UI state N (see list below)
  --help                      This text

CAPTURE
  --capture <png>             Render --frames N frames, save the framebuffer, exit
  --frames <n>                Frame count for --capture (default 28) / settle frames for demos
  --project <dir>             Project root containing Assets/ (auto-detected when omitted)
  --scene <path|name>         Startup scene (relative path, absolute path or asset name)

EDITOR STARTUP
  --open <a,b>                Open panels: hierarchy, inspector, console, rendering, animator, shadergraph, preferences
  --open-graph <name>         Open a shader graph asset by name
  --open-animator <name>      Open an animator controller by name
  --open-animation <name>     Open an animation clip (.anim) in the Animation panel
  --asset <name>              Inspect an asset in the Project panel
  --select <object>           Select a GameObject by name
  --play / --paused           Start in play mode (optionally paused)
  --prefs                     Open the floating Preferences window

PLAYER MODE
  --width/--height <px>       Window size (default 1280x720)
  --fullscreen / --no-vsync   Window options
  --stats                     Print render/runtime statistics

DEMO UI STATES (--demo-ui N)
  1  Default workspace on the startup scene
  2  Cube created from the toolbar, Inspector showing its components
  3  File menu open
  4  Rendering panel with the Preset dropdown open
  5  Preferences floating window
  6  Animator panel
  7  Shader Graph panel
  8  FPSRange play mode with HUD
  9  Console with log lines
 10  Inspector numeric field in keyboard-edit mode
 11  Scene view: Move gizmo on the selected object (floating tools + Statistics overlay)
 12  Scene view: Rotate gizmo on the selected object
 13  Scene view: Scale gizmo on the selected object
 14  Scene view: Transform gizmo (move + rotate + scale) with snapping on
 15  Scene view: selected light with its range gizmo (unselected actor icons stay visible)
 16  Scene view: Unity-style docked toolbar + top HUD + Statistics overlay (Transform tool, snapping on)
 17  Hierarchy multi-selection: Copy + Paste two objects (pasted copies selected in Hierarchy and Scene)
 18  Scene toolbar: snap increment settings popup open (Move / Rotate / Scale increments)
 19  Scene toolbar: hover tooltip on the Move tool
 20  Icon set reference sheet (LE Line 24-grid icon family)
 21  Tags and Layers project settings (add / delete tags and layers)
 22  Inspector: Mesh object field dropdown open on a model object
 23  Inspector: Skinned Mesh Renderer component on a model object
 24  Inspector: double-click a material slot -> material located and shown in the Inspector
 25  Inspector: double-click the Mesh field -> model located, sub-asset row highlighted
  26  Preferences: Fonts page
  27  Preferences: Light theme preview (in-memory, not saved)
  28  Animation panel: property rows, selected key and live preview
  29  Animation panel: Curves tab with value curves and key points

EXIT CODES
  0 success · 1 test failure · 2 bad arguments

CONVENTIONS (see docs/Automation.md)
  * All tests and demos are per-frame state machines (frameScript(frame)); no sleeps, no wall clock.
  * Input is injected through InputRouter (SetMouse/MouseDown/MouseUp/Scroll/KeyDown/KeyUp) and follows the same
    hit-testing, focus and callback path as real window events.
  * Trellis widgets and custom-drawn regions publish their layout rect (Name / PublishRegion); tests locate them with TryGetRect(id) instead of pixel coordinates.
  * Every new feature/panel/interaction ships with a regression case in one of the --*-test modules and a --demo-ui N.
""";
}
