using System.Diagnostics;
using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using LScene = LinkEngine.Scene.Scene;
using SaveFileDialog = System.Windows.Forms.SaveFileDialog;
using DialogResult = System.Windows.Forms.DialogResult;
using Keys = OpenTK.Windowing.GraphicsLibraryFramework.Keys;

namespace LinkEngine.Editor;

public sealed class EditorOptions
{
    public string ProjectRoot = "";
    public string StartupScene = "";
    public string CapturePath = "";          // --capture <png> (alias: --screenshot)
    public int CaptureFrames = 28;           // --frames N
    public List<string> OpenPanels = new();
    public List<string> OpenAssets = new(); // "graph:Name" or "animator:Name"
    public string SelectObject = "";
    public bool StartPlay;
    public bool StartPaused;
    public bool OpenPreferences;
    public bool AutoQuit;
    // ---- automation: one executable, everything driven from the command line
    public bool Automation;                  // hidden window, fixed timestep, no OS cursor capture
    public float FixedDelta;                 // >0 forces a deterministic frame delta (seconds)
    public int DemoUi;                       // --demo-ui N: jump to demo state N
    public string TestModule = "";           // --<module>-test  (ui / input / player)
    public Action<int> FrameScript;          // frameScript(frame): invoked once per rendered frame
}

/// <summary>Main editor window: OpenGL 4.5 context, offscreen Forward+ viewports, self-drawn UI, docking workspace and panels.</summary>
public sealed partial class EditorApplication : GameWindow
{
    public const float MenuBarH = 30f, StatusBarH = 25f;
    public EditorState State { get; }
    public AssetDatabase Db => State.Db;
    public RenderResourceManager Resources { get; private set; }
    public RenderPipeline ScenePipeline { get; private set; }
    public RenderPipeline GamePipeline { get; private set; }
    public UiRenderer UiRenderer { get; private set; }
    public FontManager Fonts { get; private set; }
    public UiContext Ui { get; private set; }
    public TextureCache Textures { get; private set; }
    public EditorOptions Options { get; }
    public int FrameIndex { get; private set; }
    public readonly List<float> FrameTimeHistory = new();
    public float Fps { get; private set; }
    public float FrameDelta { get; private set; }

    private readonly UiInputState _uiInput = new();
    private RectF _renderSceneRect, _renderGameRect;
    private bool _renderSceneVisible, _renderGameVisible;
    private int _screenshotFrame = -1;
    private string _sceneSnapshot; private bool _snapshotValid;
    private readonly Stopwatch _clock = new();
    private double _fpsAccum; private int _fpsFrames;
    private bool _firstFrameDone;
    private readonly string[] _menus = { "File", "Edit", "Assets", "GameObject", "Animation", "Window", "Help" };
    private string _openMenuTitle = "";
    // Last-frame panel rects used by global keyboard shortcuts (UiContext clears its layout registry at BeginFrame)
    private RectF _lastHierListRect, _lastInspectorRect;
    // GameObject clipboard: detached snapshot templates (JSON-cloned at Copy/Cut time) instantiated with fresh ids on Paste
    private readonly List<GameObject> _objectClipboard = new();
    public int ClipboardObjectCount => _objectClipboard.Count;
    public bool ClipboardHasObjects => _objectClipboard.Count > 0;

    // panel controller objects
    private HierarchyPanel _hierarchyPanel;
    private ScenePanel _scenePanel;
    private InspectorPanel _inspectorPanel;
    private ProjectPanel _projectPanel;
    private ConsolePanel _consolePanel;
    private RenderingPanel _renderingPanel;
    private AnimatorPanel _animatorPanel;
    private ShaderGraphPanel _shaderGraphPanel;
    private PreferencesPanel _preferencesPanel;
    private TagsAndLayersPanel _tagsPanel;

    public EditorApplication(EditorOptions options)
        : base(new GameWindowSettings { UpdateFrequency = 0.0 }, new NativeWindowSettings
        {
            ClientSize = new OpenTK.Mathematics.Vector2i(1680, 1000),
            Location = new OpenTK.Mathematics.Vector2i(90, 40),
            Title = "LinkEngine",
            API = ContextAPI.OpenGL, APIVersion = new Version(4, 5), Profile = ContextProfile.Core, Flags = ContextFlags.ForwardCompatible,
            Vsync = options.CapturePath.Length > 0 || options.Automation ? VSyncMode.Off : VSyncMode.On,
            StartFocused = options.CapturePath.Length == 0 && !options.Automation,
            StartVisible = !options.Automation,
            WindowBorder = WindowBorder.Resizable
        })
    {
        Options = options;
        State = new EditorState { ProjectRoot = options.ProjectRoot };
        Input = new InputRouter(this);
        Logger.OnLog += OnEngineLog;
    }

    /// <summary>Engine input entry point shared by the OS window backend and automation scripts.</summary>
    public InputRouter Input { get; }
    internal UiInputState UiInput => _uiInput;

    /// <summary>Looks up a widget/panel rectangle recorded during the last rendered frame (see UiContext.RegisterRect).</summary>
    public bool TryGetRect(string id, out RectF rect)
    {
        if (Ui != null) return Ui.TryGetRect(id, out rect);
        rect = default; return false;
    }

    private void OnEngineLog(LogEntry e)
    {
        if (e.Level == LogLevel.Error) Console.Error.WriteLine($"[{e.Level}] {e.Message}");
    }

    // ================================================================ lifecycle
    protected override void OnLoad()
    {
        base.OnLoad();
        Logger.Info($"OpenGL {GL.GetString(StringName.Version)} | {GL.GetString(StringName.Renderer)}", "Editor");
        State.Db = AssetDatabase.Open(State.ProjectRoot, scan: false);
        State.LoadSettings();
        // register scene thumbnails with the asset database before scanning
        State.Db.RegisterThumbnailGenerator(AssetType.Scene, path => SceneThumbnails.Generate(path));
        State.Db.RegisterThumbnailGenerator(AssetType.Prefab, path => SceneThumbnails.Generate(path));
        State.Db.Scan();
        Resources = new RenderResourceManager(State.Db);
        ScenePipeline = new RenderPipeline(Resources);
        GamePipeline = new RenderPipeline(Resources);
        Textures = new TextureCache();
        UiRenderer = new UiRenderer();
        Fonts = new FontManager(State.StyleConfig.RegularFont, State.StyleConfig.BoldFont, State.StyleConfig.MonoFont, State.StyleConfig.MonoBoldFont);
        Ui = new UiContext(UiRenderer, Fonts, State.Theme) { };
        _uiInput.GetClipboard = () => { try { return System.Windows.Forms.Clipboard.GetText() ?? ""; } catch { return ""; } };
        _uiInput.SetClipboard = s => { try { System.Windows.Forms.Clipboard.SetText(s ?? ""); } catch { } };
        if (Resources.Shaders.LastInitError.Length > 0) State.Hint("Built-in shader error, see Console");
        RegisterPanels();
        State.FocusObjectRequested = FocusObject;
        InitializeSceneAfterLoad();
        ApplyStartupOptions();
        _clock.Start();
        _screenshotFrame = Options.CapturePath.Length > 0 ? Math.Max(2, Options.CaptureFrames) : -1;
        UpdateWindowTitle();
    }

    // clipboard bridge (WinForms clipboard is wired directly in OnLoad through _uiInput.SetClipboard/GetClipboard)

    private void RegisterPanels()
    {
        _hierarchyPanel = new HierarchyPanel(this);
        _scenePanel = new ScenePanel(this);
        _inspectorPanel = new InspectorPanel(this);
        _projectPanel = new ProjectPanel(this);
        _consolePanel = new ConsolePanel(this);
        _renderingPanel = new RenderingPanel(this);
        _animatorPanel = new AnimatorPanel(this);
        _shaderGraphPanel = new ShaderGraphPanel(this);
        _preferencesPanel = new PreferencesPanel(this);
        _tagsPanel = new TagsAndLayersPanel(this);
        State.Workspace.RegisterPanel(new DockPanel { Id = "hierarchy", Title = "Hierarchy", Icon = "hierarchy", Closable = true, Draw = r => _hierarchyPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "scene", Title = "Scene", Icon = "scene", Closable = false, Draw = r => _scenePanel.DrawScene(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "game", Title = "Game", Icon = "gamepad", Closable = false, Draw = r => _scenePanel.DrawGame(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "inspector", Title = "Inspector", Icon = "inspector", Closable = true, Draw = r => _inspectorPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "project", Title = "Project", Icon = "folder-open", Closable = true, Draw = r => _projectPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "console", Title = "Console", Icon = "console", Closable = true, Draw = r => _consolePanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "rendering", Title = "Rendering", Icon = "rendering", Closable = true, Draw = r => _renderingPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "animator", Title = "Animator", Icon = "animator", Closable = true, Draw = r => _animatorPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "shadergraph", Title = "Shader Graph", Icon = "shadergraph", Closable = true, Draw = r => _shaderGraphPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "preferences", Title = "Preferences", Icon = "settings", Closable = true, Draw = r => _preferencesPanel.Draw(Ui, r) });
        State.Workspace.RegisterPanel(new DockPanel { Id = "tags", Title = "Tags and Layers", Icon = "tag", Closable = true, Draw = r => _tagsPanel.Draw(Ui, r) });
        BuildDefaultLayout();
    }

    /// <summary>Default workspace: Hierarchy+Console | Scene/Game+Project | Inspector+Rendering.</summary>
    public void BuildDefaultLayout()
    {
        var ws = State.Workspace;
        ws.DefaultDockLeafId = "center";
        var left = DockWorkspace.Split(false, (DockWorkspace.Leaf("leftTop", "hierarchy"), 0.56f), (DockWorkspace.Leaf("leftBottom", "console"), 0.44f));
        var center = DockWorkspace.Split(false, (DockWorkspace.Leaf("center", "scene", "game"), 0.68f), (DockWorkspace.Leaf("centerBottom", "project"), 0.32f));
        var right = DockWorkspace.Split(false, (DockWorkspace.Leaf("rightTop", "inspector"), 0.64f), (DockWorkspace.Leaf("rightBottom", "rendering"), 0.36f));
        // symmetric side docks: the Scene/Game column lands on the exact window centre, so the title-bar play group
        // and the main viewport share one vertical centre line
        var root = DockWorkspace.Split(true, (left, 0.24f), (center, 0.52f), (right, 0.24f));
        ws.SetLayout(root);
        _ = ws.OpenPanel("hierarchy", "leftTop"); _ = ws.OpenPanel("console", "leftBottom");
        _ = ws.OpenPanel("scene", "center"); _ = ws.OpenPanel("project", "centerBottom");
        _ = ws.OpenPanel("inspector", "rightTop"); _ = ws.OpenPanel("rendering", "rightBottom");
    }

    private void InitializeSceneAfterLoad()
    {
        string sceneFull = "";
        if (!string.IsNullOrEmpty(Options.StartupScene))
        {
            // Resolve --scene like the standalone Player: absolute/relative file path first, then scene asset name.
            var candidates = new List<string>();
            if (Path.IsPathRooted(Options.StartupScene)) candidates.Add(Options.StartupScene);
            else
            {
                candidates.Add(Path.Combine(State.ProjectRoot, Options.StartupScene));
                candidates.Add(Path.GetFullPath(Options.StartupScene));
                candidates.Add(Path.Combine(State.ProjectRoot, "Assets", "Scenes", Options.StartupScene));
                if (!Options.StartupScene.EndsWith(".lescene", StringComparison.OrdinalIgnoreCase)) candidates.Add(Path.Combine(State.ProjectRoot, "Assets", "Scenes", Options.StartupScene + ".lescene"));
            }
            sceneFull = candidates.FirstOrDefault(File.Exists) ?? "";
            if (sceneFull == "") sceneFull = candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists) ?? "";
            if (sceneFull != "") sceneFull = Path.GetFullPath(sceneFull);
            else
            {
                string wanted = Path.GetFileNameWithoutExtension(Options.StartupScene);
                var byName = Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Scene && (a.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) || string.Equals(a.RelativePath, Options.StartupScene.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)));
                if (byName != null) sceneFull = byName.FullPath;
            }
        }
        if (sceneFull == "" || !File.Exists(sceneFull))
        {
            var info = Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Scene && a.Name.Equals("Main", StringComparison.OrdinalIgnoreCase)) ?? Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Scene);
            if (info != null) sceneFull = info.FullPath;
        }
        if (File.Exists(sceneFull)) OpenScene(sceneFull, false);
        else NewScene(false);
    }

    private void ApplyStartupOptions()
    {
        foreach (var panel in Options.OpenPanels)
        {
            var id = panel.ToLowerInvariant();
            if (id == "preferences") { OpenFloatingPanel("preferences"); continue; }
            if (id == "animator" && _animatorPanel.CurrentController.IsEmpty) _animatorPanel.OpenFirstAvailable();
            if (id == "shadergraph" && _shaderGraphPanel.CurrentGraph.IsEmpty) _shaderGraphPanel.OpenFirstAvailable();
            State.Workspace.OpenPanel(id, "center");
        }
        foreach (var spec in Options.OpenAssets) OpenAssetSpec(spec);
        if (Options.OpenPreferences) OpenFloatingPanel("preferences");
        if (!string.IsNullOrEmpty(Options.SelectObject))
        {
            var go = State.Scene?.FindByName(Options.SelectObject);
            if (go != null) { State.SelectSingle(go); State.FocusObjectRequested?.Invoke(go); }
        }
        if (Options.StartPlay) StartPlay();
        if (Options.StartPaused && State.PlayState == PlayState.Playing) TogglePause();
    }

    public void OpenAssetSpec(string spec)
    {
        int c = spec.IndexOf(':');
        string kind = c > 0 ? spec[..c].ToLowerInvariant() : "panel"; string name = c > 0 ? spec[(c + 1)..] : spec;
        if (kind == "panel") { State.Workspace.OpenPanel(name.ToLowerInvariant(), "center"); return; }
        if (kind == "graph") { var a = Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.ShaderGraph && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (a != null) _shaderGraphPanel.OpenGraph(new AssetRef(a.Guid)); else State.Hint($"Shader graph '{name}' not found"); return; }
        if (kind == "animator") { var a = Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimatorController && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (a != null) _animatorPanel.OpenController(new AssetRef(a.Guid)); else State.Hint($"Animator controller '{name}' not found"); return; }
        if (kind == "asset")
        {
            var a = Db.MainAssets.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Db.AllAssets.FirstOrDefault(x => x.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (a != null) { State.ClearSelection(); State.SelectedAsset = new AssetRef(a.Guid, a.SubKey ?? ""); LocateAssetInProject(State.SelectedAsset); State.Hint($"Inspecting asset '{a.DisplayName}'"); }
            else State.Hint($"Asset '{name}' not found");
            return;
        }
    }

    protected override void OnUnload()
    {
        try { StopPlayInternal(false); } catch { }
        Resources?.Dispose(); ScenePipeline?.Dispose(); GamePipeline?.Dispose(); UiRenderer?.Dispose(); Fonts?.Dispose(); Textures?.Dispose();
        _clock.Stop();
        base.OnUnload();
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        if (Options.FixedDelta > 0f)
        {
            FrameDelta = Options.FixedDelta;
            _clock.Restart();
        }
        else
        {
            FrameDelta = (float)Math.Min(0.1, Math.Max(0.0001, _clock.Elapsed.TotalSeconds));
            _clock.Restart();
        }
        FrameTimeHistory.Add(FrameDelta); if (FrameTimeHistory.Count > 180) FrameTimeHistory.RemoveAt(0);
        EngineTime.Advance(FrameDelta);
        InputState.NewFrame();
        if (!_firstFrameDone) { _firstFrameDone = true; return; }
        _fpsAccum += FrameDelta; _fpsFrames++;
        if (_fpsAccum >= 0.25) { Fps = (float)(_fpsFrames / _fpsAccum); _fpsAccum = 0; _fpsFrames = 0; }
        // Gameplay input is only live while the Game tab is active and playing. Set it before cursor-capture edge checks
        // so a click or Esc arriving between frames is visible to IsMousePressed/IsKeyPressed on this update.
        bool gameInput = State.GameViewActiveTab && !Ui.IsEditing && State.PlayState == PlayState.Playing;
        InputState.Enabled = gameInput;
        // First-person cursor capture: click the active Game view to lock the pointer, Esc releases it.
        UpdateGameMouseCapture();
        // simulation
        if (State.PlayState != PlayState.Stopped && State.Runtime != null)
        {
            State.Runtime.Paused = State.PlayState == PlayState.Paused;
            State.Runtime.Update(FrameDelta);
        }
        else
        {
            InputState.Enabled = false;
            if (State.Scene != null) RuntimeWorld.UpdatePreviewAnimators(State.Scene, FrameDelta);
        }
        State.PruneSelection();
    }

    private void UpdateGameMouseCapture()
    {
        var runtime = State.Runtime;
        bool fpsPlay = State.PlayState == PlayState.Playing && runtime != null && runtime.HasFirstPerson && State.GameViewActiveTab && !Ui.IsEditing && !Ui.HasPopup;
        if (InputState.MouseCaptured)
        {
            // Esc only releases the pointer; it never closes the editor or stops play mode on the same press.
            if (!fpsPlay || State.PlayState != PlayState.Playing || InputState.IsKeyPressed(Key.Escape))
                SetGameMouseCapture(false);
        }
        else if (fpsPlay && State.GameViewRect.W > 8 && State.GameViewRect.Contains(_uiInput.Mouse) && InputState.IsMousePressed(Core.MouseButton.Left))
        {
            SetGameMouseCapture(true);
        }
    }

    private void SetGameMouseCapture(bool capture)
    {
        if (capture)
        {
            if (InputState.MouseCaptured) return;
            InputState.MouseCaptured = true;
            if (!Options.Automation) CursorState = CursorState.Grabbed;
        }
        else
        {
            if (!InputState.MouseCaptured && (Options.Automation || CursorState == CursorState.Normal)) return;
            InputState.MouseCaptured = false;
            if (!Options.Automation) CursorState = CursorState.Normal;
            // After the virtual cursor moved during capture, re-seed both input layers at the Game view centre.
            if (State.GameViewRect.W > 8)
            {
                var p = State.GameViewRect.Center;
                _uiInput.OnMouseMove(p.X, p.Y); InputState.OnMouseMove(p.X, p.Y);
            }
        }
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        RenderEditorFrame();
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
    }

    // ================================================================ input events
    // The window backend never touches the input state directly: every event is forwarded to the same InputRouter
    // that automation uses, so injected events run through the identical hit-testing, focus and callback path.
    protected override void OnMouseMove(MouseMoveEventArgs e)
    {
        base.OnMouseMove(e);
        Input.SetMouse(e.Position.X, e.Position.Y);
    }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Input.MouseDown(ConvertButton(e.Button));
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        Input.MouseUp(ConvertButton(e.Button));
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Input.Scroll(e.Offset.Y, e.Offset.X);
    }
    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        Input.SetModifiers(e.Modifiers.HasFlag(KeyModifiers.Shift), e.Modifiers.HasFlag(KeyModifiers.Control), e.Modifiers.HasFlag(KeyModifiers.Alt));
        Input.KeyDown(ConvertKey(e.Key));
    }
    protected override void OnKeyUp(KeyboardKeyEventArgs e)
    {
        base.OnKeyUp(e);
        Input.KeyUp(ConvertKey(e.Key));
    }
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Unicode < 32 || e.Unicode == 127) return;
        try { Input.Text(char.ConvertFromUtf32((int)e.Unicode)); } catch { }
    }
    private static Core.MouseButton ConvertButton(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton b) => b switch { OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Right => Core.MouseButton.Right, OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Middle => Core.MouseButton.Middle, _ => Core.MouseButton.Left };

    public static Key ConvertKey(Keys k) => k switch
    {
        Keys.A => Key.A, Keys.B => Key.B, Keys.C => Key.C, Keys.D => Key.D, Keys.E => Key.E, Keys.F => Key.F, Keys.G => Key.G, Keys.H => Key.H, Keys.I => Key.I, Keys.J => Key.J, Keys.K => Key.K, Keys.L => Key.L, Keys.M => Key.M,
        Keys.N => Key.N, Keys.O => Key.O, Keys.P => Key.P, Keys.Q => Key.Q, Keys.R => Key.R, Keys.S => Key.S, Keys.T => Key.T, Keys.U => Key.U, Keys.V => Key.V, Keys.W => Key.W, Keys.X => Key.X, Keys.Y => Key.Y, Keys.Z => Key.Z,
        Keys.D0 => Key.D0, Keys.D1 => Key.D1, Keys.D2 => Key.D2, Keys.D3 => Key.D3, Keys.D4 => Key.D4, Keys.D5 => Key.D5, Keys.D6 => Key.D6, Keys.D7 => Key.D7, Keys.D8 => Key.D8, Keys.D9 => Key.D9,
        Keys.Escape => Key.Escape, Keys.Enter => Key.Enter, Keys.Tab => Key.Tab, Keys.Backspace => Key.Backspace, Keys.Delete => Key.Delete, Keys.Insert => Key.Insert, Keys.Home => Key.Home, Keys.End => Key.End, Keys.PageUp => Key.PageUp, Keys.PageDown => Key.PageDown,
        Keys.Left => Key.Left, Keys.Right => Key.Right, Keys.Up => Key.Up, Keys.Down => Key.Down, Keys.Space => Key.Space, Keys.Minus => Key.Minus, Keys.Equal => Key.Equal, Keys.LeftBracket => Key.LeftBracket, Keys.RightBracket => Key.RightBracket,
        Keys.Backslash => Key.Backslash, Keys.Semicolon => Key.Semicolon, Keys.Apostrophe => Key.Apostrophe, Keys.GraveAccent => Key.Grave, Keys.Comma => Key.Comma, Keys.Period => Key.Period, Keys.Slash => Key.Slash,
        Keys.LeftShift => Key.LeftShift, Keys.RightShift => Key.RightShift, Keys.LeftControl => Key.LeftControl, Keys.RightControl => Key.RightControl, Keys.LeftAlt => Key.LeftAlt, Keys.RightAlt => Key.RightAlt,
        Keys.F1 => Key.F1, Keys.F2 => Key.F2, Keys.F3 => Key.F3, Keys.F4 => Key.F4, Keys.F5 => Key.F5, Keys.F6 => Key.F6, Keys.F7 => Key.F7, Keys.F8 => Key.F8, Keys.F9 => Key.F9, Keys.F10 => Key.F10, Keys.F11 => Key.F11, Keys.F12 => Key.F12,
        _ => Key.Unknown
    };

    // ================================================================ frame rendering
    private void RenderEditorFrame()
    {
        var fb = FramebufferSize; var client = ClientSize;
        if (fb.X <= 0 || fb.Y <= 0 || client.X <= 0 || client.Y <= 0) return;
        float logicalW = client.X, logicalH = client.Y;
        float pixelRatio = fb.X / logicalW;
        // ---- offscreen 3D viewports (using last frame's panel rectangles)
        RenderViewports(fb.X, fb.Y, pixelRatio);
        // ---- full window UI
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, fb.X, fb.Y);
        var bg = State.Theme.WindowBg;
        GL.ClearColor(bg.R, bg.G, bg.B, 1f); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        _uiInput.BeginFrame();
        UiRenderer.Begin((int)logicalW, (int)logicalH, fb.X, fb.Y);
        Ui.BeginFrame(_uiInput, pixelRatio);
        State.SceneViewVisible = false; State.GameViewVisible = false; State.SceneViewActiveTab = false; State.GameViewActiveTab = false;
        DrawEditorUi(logicalW, logicalH);
        Ui.EndFrame();
        UiRenderer.End();
        // remember viewport rects for next frame
        _renderSceneRect = State.SceneViewRect; _renderSceneVisible = State.SceneViewVisible;
        _renderGameRect = State.GameViewRect; _renderGameVisible = State.GameViewVisible;
        if (Ui.TryGetRect("hier_list", out var hlRect)) _lastHierListRect = hlRect;
        if (Ui.TryGetRect("inspector", out var insRect)) _lastInspectorRect = insRect;
        // ---- automated capture + per-frame test hook
        FrameIndex++;
        Options.FrameScript?.Invoke(FrameIndex);
        if (_screenshotFrame > 0 && FrameIndex >= _screenshotFrame)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(Options.CapturePath))!);
                SaveFramebuffer(Options.CapturePath, fb.X, fb.Y);
                Console.WriteLine($"CAPTURE_SAVED {Options.CapturePath} ({fb.X}x{fb.Y}) frame={FrameIndex} fps={Fps:F1}");
            }
            catch (Exception ex) { Console.Error.WriteLine("Capture failed: " + ex); }
            _screenshotFrame = -1;
            Close();
        }
        SwapBuffers();
    }

    private void RenderViewports(int fbW, int fbH, float ratio)
    {
        if (State.Scene == null || State.Db == null) return;
        if (_renderSceneVisible && _renderSceneRect.W > 8 && _renderSceneRect.H > 8)
        {
            float aspect = _renderSceneRect.W / _renderSceneRect.H;
            var camInfo = State.SceneCamera.ToInfo(aspect);
            var snapshot = SceneRenderExtractor.Extract(State.Scene, Db, aspect, camInfo);
            int rw = Math.Max(1, (int)MathF.Round(_renderSceneRect.W * ratio)), rh = Math.Max(1, (int)MathF.Round(_renderSceneRect.H * ratio));
            State.SceneResult = ScenePipeline.Render(snapshot, State.RenderSettings, rw, rh, true, (float)EngineTime.TotalTime);
        }
        if (_renderGameVisible && _renderGameRect.W > 8 && _renderGameRect.H > 8)
        {
            float aspect = _renderGameRect.W / _renderGameRect.H;
            var snapshot = SceneRenderExtractor.Extract(State.Scene, Db, aspect, null);
            int rw = Math.Max(1, (int)MathF.Round(_renderGameRect.W * ratio)), rh = Math.Max(1, (int)MathF.Round(_renderGameRect.H * ratio));
            State.GameResult = GamePipeline.Render(snapshot, State.RenderSettings, rw, rh, false, (float)EngineTime.TotalTime);
        }
    }

    private static void SaveFramebuffer(string path, int w, int h)
    {
        var data = new byte[w * h * 4];
        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        GL.ReadPixels(0, 0, w, h, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        var img = new RawImage(w, h, data); ImageUtil.FlipY(img); ImageUtil.SavePng(path, img);
    }

    // ================================================================ top-level UI chrome
    private void DrawEditorUi(float w, float h)
    {
        var ui = Ui; var t = ui.Theme;
        // global shortcuts
        if (!ui.IsEditing)
        {
            if (_uiInput.Ctrl && _uiInput.KeyPressed(Key.S)) SaveScene(_uiInput.Shift);
            if (_uiInput.KeyPressed(Key.F5)) TogglePlay();
            if (!ui.HasPopup && PointerOverScenePanels())
            {
                if (_uiInput.Ctrl && _uiInput.KeyPressed(Key.D)) DuplicateSelection();
                else if (_uiInput.Ctrl && _uiInput.KeyPressed(Key.C)) CopySelection();
                else if (_uiInput.Ctrl && _uiInput.KeyPressed(Key.X)) CutSelection();
                else if (_uiInput.Ctrl && _uiInput.KeyPressed(Key.V)) PasteClipboard();
                else if (_uiInput.Ctrl && _uiInput.KeyPressed(Key.A)) SelectAllObjects();
                else if (_uiInput.KeyPressed(Key.Delete)) DeleteSelection();
            }
        }
        ui.PushOwner("chrome", 0);
        DrawMenuBar(ui, w);
        var wsBounds = new RectF(0, MenuBarH, w, MathF.Max(50, h - MenuBarH - StatusBarH));
        State.Workspace.Draw(ui, wsBounds);
        DrawStatusBar(ui, w, h);
        if (ShowIconSheet) DrawIconSheet(ui, w, h);
        ui.PopOwner();
    }

    /// <summary>When true, an overlay card previews the whole vector icon family (used by --demo-ui 20).</summary>
    public bool ShowIconSheet { get; set; }

    private void DrawIconSheet(UiContext ui, float w, float h)
    {
        var t = ui.Theme; var names = UiContext.IconNames;
        const int cols = 10; const float cellW = 100f, cellH = 76f, pad = 26f, headerH = 74f;
        int rows = (names.Length + cols - 1) / cols;
        float cardW = MathF.Min(w - 40f, cols * cellW + pad * 2f), cardH = MathF.Min(h - 40f, headerH + rows * cellH + pad);
        float cx0 = MathF.Round((w - cardW) * 0.5f), cy0 = MathF.Round((h - cardH) * 0.5f);
        ui.Renderer.DrawRect(0, 0, w, h, new Color4(0.02f, 0.03f, 0.05f, 0.72f));
        ui.Renderer.DrawShadow(cx0, cy0, cardW, cardH, 14f, 22f, 0.9f);
        ui.Renderer.DrawRect(cx0, cy0, cardW, cardH, t.PanelBg, 14f);
        ui.Renderer.DrawStroke(cx0 + 0.5f, cy0 + 0.5f, cardW - 1, cardH - 1, t.BorderStrong, 1f, 14f);
        ui.Label("Icon set", cx0 + pad, cy0 + 16f, cardW - pad * 2, t.Text, 16f, true);
        ui.Label("LE Line · 24-grid · 2 px round stroke · every glyph centred on its 24×24 box", cx0 + pad, cy0 + 40f, cardW - pad * 2, t.TextDim, 11.5f, false, true);
        float gx0 = cx0 + (cardW - cols * cellW) * 0.5f, gy0 = cy0 + headerH;
        for (int i = 0; i < names.Length; i++)
        {
            int c = i % cols, r = i / cols;
            float cellX = gx0 + c * cellW, cellY = gy0 + r * cellH;
            if (cellY + cellH > cy0 + cardH) break;
            ui.DrawIcon(names[i], cellX + cellW * 0.5f - 14f, cellY + 12f, 28f, t.Text);
            ui.Label(names[i], cellX, cellY + 48f, cellW, t.TextDim, 10.5f, false, true, 1, false);
        }
    }

    private void DrawMenuBar(UiContext ui, float w)
    {
        var t = ui.Theme; float h = MenuBarH;
        ui.RegisterRect("chrome.menubar", new RectF(0, 0, w, h));
        ui.Renderer.DrawRect(0, 0, w, h, t.ToolbarBg);
        ui.Renderer.DrawRect(0, h - 1, w, 1, t.Border);
        // menus start at the left edge (no app title / logo), the play group is centred
        float bx = 12;
        for (int i = 0; i < _menus.Length; i++)
        {
            string title = _menus[i]; float tw = ui.TextWidth(title, 14.5f) + 20; var r = new RectF(bx, 2, tw, h - 4);
            ui.RegisterRect("menubar." + title, r);
            bool hover = r.Contains(ui.Input.Mouse) && !ui.HasPopup;
            if (hover || (_openMenuTitle == title && ui.HasPopup)) ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.Hover, 5f);
            ui.Label(title, bx + 10, r.Y + (r.H - ui.Fonts.Get(14.5f).LineHeight) * 0.5f, 0, t.Text, 14.5f);
            if (hover && ui.Input.LeftPressed) { OpenTitleMenu(title, bx, h); _openMenuTitle = title; }
            bx += tw + 1;
        }
        // play / pause / step / stop group centred in the title row
        const float groupW = 158f, groupH = 24f;
        float gx = MathF.Round((w - groupW) * 0.5f), gy = (h - groupH) * 0.5f;
        ui.RegisterRect("chrome.playgroup", new RectF(gx, gy, groupW, groupH));
        ui.Renderer.DrawRect(gx, gy, groupW, groupH, t.InputBg, 7f);
        ui.Renderer.DrawStroke(gx + 0.5f, gy + 0.5f, groupW - 1, groupH - 1, t.Border, 1f, 7f);
        float by = gy + 2f, bh = groupH - 4f;
        bool playActive = State.PlayState == PlayState.Playing;
        if (ui.IconButton("tb_play", new RectF(gx + 5, by, 34, bh), "play", playActive, true, playActive ? t.Success : t.Text, 14, State.IsPlaying ? "Stop playing (F5)" : "Play (F5)")) TogglePlay();
        if (ui.IconButton("tb_pause", new RectF(gx + 41, by, 34, bh), "pause", State.PlayState == PlayState.Paused, State.PlayState != PlayState.Stopped, State.PlayState == PlayState.Paused ? t.Warning : t.Text, 13, "Pause / Resume")) TogglePause();
        if (ui.IconButton("tb_step", new RectF(gx + 77, by, 34, bh), "step", false, State.PlayState == PlayState.Paused, t.Text, 13, "Step one frame")) StepPlay();
        if (ui.IconButton("tb_stop", new RectF(gx + 113, by, 34, bh), "stop", false, State.PlayState != PlayState.Stopped, t.Danger, 12, "Stop")) StopPlay();
        // scene name + dirty marker, right-aligned at the far right of the title row
        string sceneText = (State.Scene?.Name ?? "No Scene") + (State.Scene?.IsDirty == true ? " *" : "") + (State.IsPlaying ? "   [PLAY MODE]" : "");
        ui.Label(sceneText, w - 372, 6, 360, State.IsPlaying ? t.Success : t.TextDim, 14f, State.IsPlaying, false, 2);
    }

    private void OpenTitleMenu(string title, float x, float y)
    {
        var t = Ui.Theme; var items = new List<UiMenuItem>();
        switch (title)
        {
            case "File":
                items.Add(new("New Scene", () => NewScene()) { Icon = "scene", Shortcut = "Ctrl+N" });
                items.Add(new("Save Scene", () => SaveScene(false)) { Icon = "save", Shortcut = "Ctrl+S" });
                items.Add(new("Save Scene As…", () => SaveScene(true)) { Icon = "save" });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Open Project Folder", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", State.ProjectRoot) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Exit", Close) { Icon = "close", Shortcut = "Alt+F4" });
                break;
            case "Edit":
                items.Add(new("Cut", CutSelection) { Icon = "cut", Shortcut = "Ctrl+X", Enabled = State.Selection.Count > 0 });
                items.Add(new("Copy", CopySelection) { Icon = "copy", Shortcut = "Ctrl+C", Enabled = State.Selection.Count > 0 });
                items.Add(new("Paste", PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = ClipboardHasObjects });
                items.Add(new("Duplicate", DuplicateSelection) { Icon = "duplicate", Shortcut = "Ctrl+D", Enabled = State.Selection.Count > 0 });
                items.Add(new("Delete", DeleteSelection) { Icon = "trash", Shortcut = "Del", Enabled = State.Selection.Count > 0 });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Select All", SelectAllObjects) { Icon = "check", Shortcut = "Ctrl+A", Enabled = State.Scene?.RootObjects.Count > 0 });
                items.Add(new("Select None", () => { State.ClearSelection(); State.SelectedAsset = AssetRef.None; }) { Icon = "close", Enabled = State.Selection.Count > 0 });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Preferences…", () => OpenFloatingPanel("preferences")) { Icon = "settings", Shortcut = "Ctrl+," });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Tags and Layers…", () => OpenFloatingPanel("tags")) { Icon = "tag" });
                break;
            case "Assets":
                items.Add(new("Create Material", CreateMaterialAsset) { Icon = "material" });
                items.Add(new("Create Shader Graph", CreateShaderGraphAsset) { Icon = "shader" });
                items.Add(new("Create Animator Controller", CreateAnimatorAsset) { Icon = "animator" });
                items.Add(new("Create Folder", CreateFolderAsset) { Icon = "folder-plus" });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Refresh Assets", () => { Db.Scan(); State.Hint("Assets rescanned"); }) { Icon = "refresh", Shortcut = "Ctrl+R" });
                items.Add(new("Reimport All", () => { Db.Scan(true); State.Hint("All assets reimported"); }) { Icon = "refresh" });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Open Project in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", Path.Combine(State.ProjectRoot, "Assets")) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" });
                break;
            case "GameObject":
                items.Add(new("Create Empty", () => CreateEmptyObject()) { Icon = "plus" });
                items.Add(UiMenuItem.Sep());
                items.Add(new("3D Object/Cube", () => CreatePrimitive(BuiltinMesh.Cube, "Cube")) { Icon = "cube" });
                items.Add(new("3D Object/Sphere", () => CreatePrimitive(BuiltinMesh.Sphere, "Sphere")) { Icon = "sphere" });
                items.Add(new("3D Object/Plane", () => CreatePrimitive(BuiltinMesh.Plane, "Plane")) { Icon = "grid" });
                items.Add(new("3D Object/Cylinder", () => CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder")) { Icon = "cube" });
                items.Add(new("3D Object/Cone", () => CreatePrimitive(BuiltinMesh.Cone, "Cone")) { Icon = "cube" });
                items.Add(new("3D Object/Torus", () => CreatePrimitive(BuiltinMesh.Torus, "Torus")) { Icon = "sphere" });
                items.Add(UiMenuItem.Sep());
                items.Add(new("Light/Directional Light", () => CreateLight(LightType.Directional)) { Icon = "sun" });
                items.Add(new("Light/Point Light", () => CreateLight(LightType.Point)) { Icon = "light" });
                items.Add(new("Light/Spot Light", () => CreateLight(LightType.Spot)) { Icon = "light" });
                items.Add(new("Camera", () => CreateCameraObject()) { Icon = "camera" });
                break;
            case "Animation":
                items.Add(new("Animator Panel", () => State.Workspace.OpenPanel("animator", "center")) { Icon = "animator" });
                items.Add(new("Create Animator Controller", CreateAnimatorAsset) { Icon = "animator" });
                break;
            case "Window":
                foreach (var p in State.Workspace.Panels)
                {
                    if (p.Id is "scene" or "game") continue;
                    var pid = p.Id;
                    items.Add(new(p.Title, () => { if (State.Workspace.IsPanelOpen(pid)) State.Workspace.ClosePanel(pid); else OpenFloatingOrDock(pid); }) { Icon = p.Icon, Checked = () => State.Workspace.IsPanelOpen(pid) });
                }
                items.Add(UiMenuItem.Sep());
                items.Add(new("Reset Layout", BuildDefaultLayout) { Icon = "refresh" });
                break;
            case "Help":
                items.Add(new("About LinkEngine", () => { State.Workspace.OpenPanel("console", "leftBottom"); Logger.Info("LinkEngine — pure C# game engine. Forward+ OpenGL 4.5 renderer, BEPU physics, shader graph and Unity-style animator.", "Editor"); }) { Icon = "info" });
                items.Add(new("Controls Cheat Sheet", () => { State.Workspace.OpenPanel("console", "leftBottom"); Logger.Info("Scene: RMB look + WASD/QE fly, Alt+LMB orbit, MMB pan, wheel zoom, F focus, W/E/R/Q tools. Graphs: RMB menu, Space+LMB/Alt+LMB pan, wheel zoom, F fit, Del delete.", "Editor"); }) { Icon = "info" });
                break;
        }
        Ui.OpenMenu(x, y, items, 260);
    }

    private void OpenFloatingOrDock(string id) => OpenPanelById(id);

    /// <summary>Opens a panel by id the same way the Window menu does (animator/shadergraph load their first asset).</summary>
    public void OpenPanelById(string id)
    {
        id = id.ToLowerInvariant();
        if (id == "preferences") { OpenFloatingPanel("preferences"); return; }
        if (id == "animator" && _animatorPanel.CurrentController.IsEmpty) _animatorPanel.OpenFirstAvailable();
        if (id == "shadergraph" && _shaderGraphPanel.CurrentGraph.IsEmpty) _shaderGraphPanel.OpenFirstAvailable();
        State.Workspace.OpenPanel(id, "center");
    }

    public void OpenFloatingPanel(string id)
    {
        if (State.Workspace.IsPanelOpen(id)) { State.Workspace.ActivatePanel(id); return; }
        float w = id == "preferences" ? 760 : 640, h = id == "preferences" ? 720 : id == "tags" ? 700 : 560;
        State.Workspace.OpenPanelFloating(id, new RectF(ClientSize.X * 0.5f - w * 0.5f, ClientSize.Y * 0.5f - h * 0.5f, w, h));
    }

    private void DrawStatusBar(UiContext ui, float w, float h)
    {
        var t = ui.Theme; float y = h - StatusBarH;
        ui.RegisterRect("chrome.statusbar", new RectF(0, y, w, StatusBarH));
        ui.Renderer.DrawRect(0, y, w, StatusBarH, t.ToolbarBg); ui.Renderer.DrawRect(0, y, w, 1, t.Border);
        float textY = y + (StatusBarH - ui.Fonts.Get(13f).LineHeight) * 0.5f;
        ui.Label(State.GetSelectionTitle(), 12, textY, 300, t.TextDim, 13f);
        ui.Label(State.StatusMessage, 330, textY, w - 760, t.TextDim, 13f);
        var sr = State.SceneResult?.Stats;
        string info = State.PlayState switch { PlayState.Playing => "● Playing", PlayState.Paused => "❚❚ Paused", _ => "Edit Mode" };
        ui.Label(info, w - 730, textY, 100, State.PlayState == PlayState.Playing ? t.Success : (State.PlayState == PlayState.Paused ? t.Warning : t.TextDim), 13f, State.IsPlaying);
        if (sr != null)
        {
            string stats = $"Calls {sr.DrawCalls}   Tris {sr.Triangles:N0}   Lights {sr.LocalLights}   GPU {sr.GpuTotalMs:F2} ms   {(sr.InternalWidth)}×{sr.InternalHeight}";
            ui.Label(stats, w - 610, textY, 596, t.TextDim, 13f, false, true, 2);
        }
    }

    // ================================================================ scene / asset operations
    public void OpenScene(string fullPath, bool addHistory = true)
    {
        if (State.IsPlaying) StopPlayInternal(false);
        try
        {
            // Normalize before both loading and asset lookup: AssetDatabase paths are absolute, so a relative --scene
            // path used to leave SelectedAsset as default(AssetRef) and crash the status bar on the first frame.
            fullPath = Path.GetFullPath(fullPath);
            var scene = SceneSerializer.Load(fullPath);
            State.Scene = scene; State.ScenePath = fullPath;
            State.ClearSelection(); State.SelectedAsset = Db.FindRefByPath(fullPath);
            if (State.SelectedAsset.IsEmpty) { Db.Scan(); State.SelectedAsset = Db.FindRefByPath(fullPath); }
            RuntimeWorld.EnsurePreviewAnimators(scene, Db);
            var mainCam = scene.GetMainCamera();
            if (mainCam != null) State.SceneCamera.AlignWith(mainCam.Transform.Position, mainCam.Forward, mainCam.FieldOfView, 8f);
            State.Hint($"Opened scene '{scene.Name}'");
            UpdateWindowTitle();
            Logger.Info($"Opened scene '{Path.GetFileName(fullPath)}'", "Editor");
        }
        catch (Exception ex) { Logger.Error($"Failed to open scene: {ex.Message}", "Editor"); State.Hint("Failed to open scene: " + ex.Message); }
    }

    public void NewScene(bool markDirty = true)
    {
        if (State.IsPlaying) StopPlayInternal(false);
        var scene = new LScene("Untitled");
        State.Scene = scene; State.ScenePath = ""; State.ClearSelection(); State.SelectedAsset = AssetRef.None;
        var camGo = scene.CreateGameObject("Main Camera"); camGo.Position = new Vector3(0, 2.2f, -6.5f); camGo.Transform.LookAtMinusZ(new Vector3(0, 0.6f, 0), Vector3.UnitY);
        var cam = camGo.AddComponent<Camera>(); cam.FieldOfView = 55f;
        var sunGo = scene.CreateGameObject("Directional Light"); sunGo.Position = new Vector3(0, 6, 0); sunGo.Transform.LookAt(sunGo.Position + MathUtil.SafeNormalize(new Vector3(0.35f, -0.75f, -0.55f)), Vector3.UnitY);
        var sun = sunGo.AddComponent<Light>(); sun.Type = LightType.Directional; sun.Intensity = 1.5f;
        var cube = CreatePrimitive(BuiltinMesh.Cube, "Cube", false, null, false); cube.Position = new Vector3(0, 0.5f, 0);
        var plane = CreatePrimitive(BuiltinMesh.Plane, "Plane", false, null, false); plane.LocalScale = new Vector3(2, 1, 2);
        State.SelectSingle(cube);
        if (!markDirty) scene.IsDirty = false;
        State.SceneCamera.LookAt(new Vector3(4.5f, 3.2f, 6.5f), new Vector3(0, 0.8f, 0.5f));
        UpdateWindowTitle();
    }

    public void SaveScene(bool saveAs)
    {
        if (State.Scene == null) return;
        string path = State.ScenePath;
        if (saveAs || string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            using var dlg = new SaveFileDialog { Filter = "LinkEngine Scene (*.lescene)|*.lescene", InitialDirectory = Path.Combine(State.ProjectRoot, "Assets", "Scenes"), FileName = State.Scene.Name + ".lescene", OverwritePrompt = true };
            Directory.CreateDirectory(Path.Combine(State.ProjectRoot, "Assets", "Scenes"));
            if (dlg.ShowDialog() != DialogResult.OK) return;
            path = dlg.FileName;
        }
        try
        {
            SceneSerializer.Save(State.Scene, path);
            State.ScenePath = path; State.Scene.Name = Path.GetFileNameWithoutExtension(path);
            var before = Db.FindRefByPath(path);
            Db.Scan();
            var r = Db.FindRefByPath(path); if (!r.IsEmpty) Db.Reimport(r.Guid);
            State.SelectedAsset = Db.FindRefByPath(path);
            State.Hint($"Scene saved: {PathUtil.Relative(State.ProjectRoot, path)}");
            Logger.Success($"Scene saved '{Path.GetFileName(path)}'", "Editor");
            UpdateWindowTitle();
        }
        catch (Exception ex) { Logger.Error("Save scene failed: " + ex.Message, "Editor"); }
    }

    private void UpdateWindowTitle()
    {
        string scene = State.Scene?.Name ?? "No Scene";
        Title = $"LinkEngine — {scene} — {Path.GetFileName(State.ProjectRoot.TrimEnd('\\', '/'))}";
    }

    public void TogglePlay() { if (State.PlayState == PlayState.Stopped) StartPlay(); else StopPlay(); }
    public void StartPlay()
    {
        if (State.Scene == null) return;
        SetGameMouseCapture(false);
        _sceneSnapshot = SceneSerializer.ToJson(State.Scene); _snapshotValid = true;
        State.Runtime = new RuntimeWorld(State.Scene, Db);
        State.PlayState = PlayState.Playing;
        State.Workspace.OpenPanel("game", "center"); State.Workspace.ActivatePanel("game");
        State.Hint("Play mode started");
    }
    public void TogglePause()
    {
        if (State.PlayState == PlayState.Playing) { SetGameMouseCapture(false); State.PlayState = PlayState.Paused; State.Runtime.Paused = true; State.Hint("Paused"); }
        else if (State.PlayState == PlayState.Paused) { State.PlayState = PlayState.Playing; State.Runtime.Paused = false; State.Hint("Resumed"); }
    }
    public void StepPlay()
    {
        if (State.PlayState != PlayState.Paused || State.Runtime == null) return;
        State.Runtime.Paused = false; State.Runtime.Update(1f / 60f); State.Runtime.Paused = true;
    }
    public void StopPlay() => StopPlayInternal(true);
    private void StopPlayInternal(bool restore)
    {
        SetGameMouseCapture(false);
        if (State.Runtime != null) { State.Runtime.Dispose(); State.Runtime = null; }
        bool wasPlaying = State.PlayState != PlayState.Stopped; State.PlayState = PlayState.Stopped;
        if (restore && wasPlaying && _snapshotValid)
        {
            var scene = SceneSerializer.FromJson(_sceneSnapshot, State.ScenePath);
            State.Scene = scene;
            State.ClearSelection(); State.PruneSelection();
            RuntimeWorld.EnsurePreviewAnimators(scene, Db);
            State.Hint("Stopped play mode — scene restored");
        }
        _snapshotValid = false;
    }

    // ---------------- object creation helpers
    public AssetRef FindMaterialByName(string name)
    {
        var info = Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Material && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return info != null ? new AssetRef(info.Guid) : AssetRef.None;
    }

    public GameObject CreateGameObjectAt(string name, Vector3? pos = null, GameObject parent = null)
    {
        var go = State.Scene.CreateGameObject(name, parent);
        if (pos.HasValue) { go.Position = pos.Value; return go; }
        // a child starts at its parent's origin (local 0,0,0); root objects appear in front of the scene camera
        if (parent != null) { go.LocalPosition = Vector3.Zero; return go; }
        var fp = State.SceneCamera.FocusPoint;
        go.Position = new Vector3(MathF.Round(fp.X), 0, MathF.Round(fp.Z));
        return go;
    }

    /// <summary>Creates an empty GameObject at the scene root (the "+" / GameObject menus) or under an explicit parent (context menu).</summary>
    public GameObject CreateEmptyObject(GameObject parent = null)
    {
        var go = CreateGameObjectAt("GameObject", null, parent); State.SelectSingle(go); State.SelectedAsset = AssetRef.None; State.Scene.NotifyHierarchyChanged(); return go;
    }

    public GameObject CreatePrimitive(BuiltinMesh mesh, string name, bool select = true, string materialName = null, bool toScene = true, Vector3? position = null, GameObject parent = null)
    {
        var go = CreateGameObjectAt(name, position, parent);
        var mf = go.AddComponent<MeshFilter>(); mf.SetBuiltin(mesh);
        var mr = go.AddComponent<MeshRenderer>();
        var mat = FindMaterialByName(materialName ?? DefaultMaterialFor(mesh)); if (!mat.IsEmpty) mr.Materials.Add(mat.Key);
        if (toScene) { State.SelectSingle(go); State.SelectedAsset = AssetRef.None; State.Scene.NotifyHierarchyChanged(); }
        return go;
    }

    private static string DefaultMaterialFor(BuiltinMesh mesh) => mesh switch { BuiltinMesh.Plane => "StoneFloor", BuiltinMesh.Sphere => "MetalPolished", BuiltinMesh.Torus => "TealRubber", _ => "CrateRed" };

    /// <summary>
    /// Instantiates a model asset into the open scene (Unity's "drag a model prefab into the scene"): the model root
    /// carries the SkinnedMeshRenderer and Animator, and the imported node hierarchy (bones included) becomes child objects.
    /// </summary>
    public GameObject InstantiateModel(AssetRef modelRef)
    {
        if (State.Scene == null) { State.Hint("No scene open"); return null; }
        var model = Db.LoadModel(modelRef.Guid);
        if (model == null) { State.Hint("Failed to load model"); return null; }
        var fp = State.SceneCamera.FocusPoint;
        var go = ModelInstantiator.Instantiate(State.Scene, model, new AssetRef(modelRef.Guid), new Vector3(MathF.Round(fp.X), 0f, MathF.Round(fp.Z)));
        if (go == null) return null;
        State.SelectSingle(go); State.SelectedAsset = AssetRef.None;
        RuntimeWorld.EnsurePreviewAnimators(State.Scene, Db);
        State.Scene.NotifyHierarchyChanged();
        State.FocusObjectRequested?.Invoke(go);
        State.Hint($"Instantiated model '{model.Name}'");
        return go;
    }
    public GameObject CreateLight(LightType type, GameObject parent = null)
    {
        var go = CreateGameObjectAt(type + " Light", null, parent);
        if (parent == null) { var fp = State.SceneCamera.FocusPoint; go.Position = fp + new Vector3(0, type == LightType.Directional ? 5f : 2.2f, 0); }
        var l = go.AddComponent<Light>(); l.Type = type;
        if (type == LightType.Directional) { l.Intensity = 1.5f; go.Transform.LookAt(go.Position + MathUtil.SafeNormalize(new Vector3(0.35f, -0.75f, -0.55f)), Vector3.UnitY); }
        else if (type == LightType.Point) { l.Intensity = 1.4f; l.Range = 7f; l.Color = new Color4(1f, 0.72f, 0.4f, 1f); }
        else { l.Intensity = 1.6f; l.Range = 10f; l.SpotAngle = 42f; l.InnerSpotAngle = 24f; l.Color = new Color4(0.55f, 0.8f, 1f, 1f); go.Transform.LookAt(go.Position + Vector3.Normalize(new Vector3(0.2f, -0.8f, -0.5f)), Vector3.UnitY); }
        State.SelectSingle(go); State.SelectedAsset = AssetRef.None; State.Scene.NotifyHierarchyChanged();
        return go;
    }
    public GameObject CreateCameraObject(GameObject parent = null)
    {
        var go = CreateGameObjectAt("Camera", null, parent);
        if (parent == null) { var fp = State.SceneCamera.FocusPoint; go.Position = fp + new Vector3(0, 2.2f, -6f); go.Transform.LookAtMinusZ(fp + new Vector3(0, 0.5f, 0), Vector3.UnitY); }
        var cam = go.AddComponent<Camera>(); cam.FieldOfView = 55f; cam.IsMainCamera = false;
        State.SelectSingle(go); State.SelectedAsset = AssetRef.None; State.Scene.NotifyHierarchyChanged(); return go;
    }

    /// <summary>True while the pointer is over a panel whose content supports GameObject editing shortcuts.</summary>
    private bool PointerOverScenePanels()
    {
        var m = _uiInput.Mouse;
        if (_lastHierListRect.W > 0 && _lastHierListRect.Contains(m)) return true;
        if (_renderSceneVisible && _renderSceneRect.W > 8 && _renderSceneRect.Contains(m)) return true;
        if (_lastInspectorRect.W > 0 && _lastInspectorRect.Contains(m)) return true;
        return false;
    }

    /// <summary>Selected objects that are not children of another selected object, in scene order.</summary>
    private List<GameObject> TopMostSelection()
    {
        var list = new List<GameObject>();
        if (State.Scene == null) return list;
        foreach (var go in State.Scene.AllObjects())
        {
            if (go == null || !State.Selection.Contains(go)) continue;
            bool covered = false;
            for (var p = go.Parent; p != null; p = p.Parent) if (State.Selection.Contains(p)) { covered = true; break; }
            if (!covered) list.Add(go);
        }
        return list;
    }

    public void DuplicateSelection()
    {
        if (State.Scene == null || State.Selection.Count == 0) return;
        var top = TopMostSelection(); if (top.Count == 0) return;
        var clones = new List<GameObject>();
        foreach (var go in top)
        {
            var c = SceneSerializer.CloneInto(go, State.Scene, go.Parent);
            c.Name = go.Name + " (1)"; c.Position += new Vector3(0.6f, 0, 0); clones.Add(c);
        }
        State.Selection.Clear(); foreach (var c in clones) State.Selection.Add(c);
        State.SelectedAsset = AssetRef.None;
        State.Hint($"Duplicated {clones.Count} object(s)"); State.Scene.NotifyHierarchyChanged();
    }

    public void DeleteSelection()
    {
        if (State.Scene == null || State.Selection.Count == 0) return;
        var top = TopMostSelection(); if (top.Count == 0) return;
        foreach (var go in top) State.Scene.DestroyGameObject(go);
        State.Selection.Clear(); State.Hint($"Deleted {top.Count} object(s)");
    }

    /// <summary>Copies the selected objects (with their children and components) to the internal GameObject clipboard.</summary>
    public void CopySelection()
    {
        if (State.Scene == null || State.Selection.Count == 0) return;
        var top = TopMostSelection(); if (top.Count == 0) return;
        _objectClipboard.Clear();
        foreach (var go in top) _objectClipboard.Add(SceneSerializer.CloneObject(go));
        State.Hint($"Copied {_objectClipboard.Count} object(s)");
    }

    /// <summary>Copies the selected objects to the clipboard, then removes them from the scene.</summary>
    public void CutSelection()
    {
        if (State.Scene == null || State.Selection.Count == 0) return;
        var top = TopMostSelection(); if (top.Count == 0) return;
        _objectClipboard.Clear();
        foreach (var go in top) _objectClipboard.Add(SceneSerializer.CloneObject(go));
        foreach (var go in top) State.Scene.DestroyGameObject(go);
        State.Selection.Clear(); State.Hint($"Cut {_objectClipboard.Count} object(s)");
    }

    /// <summary>
    /// Pastes clipboard objects as children of the single selected object (Unity behaviour), or at the scene root
    /// otherwise. Each paste creates fresh instance ids and selects the newly pasted objects.
    /// </summary>
    public void PasteClipboard()
    {
        if (State.Scene == null) return;
        if (_objectClipboard.Count == 0) { State.Hint("Clipboard is empty"); return; }
        GameObject parent = State.Selection.Count == 1 && State.SelectedObject?.Scene == State.Scene ? State.SelectedObject : null;
        var pasted = new List<GameObject>();
        foreach (var template in _objectClipboard)
        {
            if (template == null) continue;
            var clone = SceneSerializer.CloneInto(template, State.Scene, parent);
            if (clone != null) pasted.Add(clone);
        }
        State.Selection.Clear(); foreach (var c in pasted) State.Selection.Add(c);
        State.SelectedAsset = AssetRef.None;
        State.Hint(parent != null ? $"Pasted {pasted.Count} object(s) under '{parent.Name}'" : $"Pasted {pasted.Count} object(s)");
        State.Scene.NotifyHierarchyChanged();
    }

    /// <summary>Selects every root object of the current scene (multiple selection for transforms / clipboard actions).</summary>
    public void SelectAllObjects()
    {
        if (State.Scene == null) return;
        State.Selection.Clear();
        foreach (var r in State.Scene.RootObjects) if (r != null) State.Selection.Add(r);
        State.SelectedAsset = AssetRef.None;
        State.Hint($"Selected {State.Selection.Count} root object(s)");
    }

    // ---------------- asset creation helpers
    public string CurrentProjectFolder()
    {
        var info = Db.GetInfo(State.SelectedAsset); if (info != null && info.RelativeFolder.StartsWith("Assets")) return info.RelativeFolder;
        return _projectPanel?.CurrentFolder ?? "Assets";
    }
    public void CreateMaterialAsset()
    {
        var graph = Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.ShaderGraph && a.Name.Equals("StandardPBR", StringComparison.OrdinalIgnoreCase)) ?? Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.ShaderGraph);
        if (graph == null) { State.Hint("Create a Shader Graph first"); return; }
        var g = Db.LoadShaderGraph(new AssetRef(graph.Guid)); var r = Db.CreateMaterial(CurrentProjectFolder(), "NewMaterial", g, graph.Guid);
        State.SelectedAsset = r; State.Hint("Material created"); RefreshProjectAndInspector();
    }
    public void CreateShaderGraphAsset()
    {
        var g = ShaderGraphTemplates.CreateEmpty("NewShaderGraph"); var r = Db.CreateShaderGraph(CurrentProjectFolder(), "NewShaderGraph", g);
        State.SelectedAsset = r; State.Hint("Shader Graph created"); RefreshProjectAndInspector(); _shaderGraphPanel.OpenGraph(r);
    }
    public void CreateAnimatorAsset()
    {
        var r = Db.CreateAnimatorController(CurrentProjectFolder(), "NewAnimatorController"); State.SelectedAsset = r; State.Hint("Animator Controller created"); RefreshProjectAndInspector(); _animatorPanel.OpenController(r);
    }
    public void CreateFolderAsset()
    {
        string folder = CurrentProjectFolder(); string name = folder == "Assets" ? "NewFolder" : Path.GetFileName(folder) + "_New";
        var rel = Db.CreateFolder(folder, "New Folder"); State.Hint("Folder created: " + rel); RefreshProjectAndInspector();
    }
    public void RefreshProjectAndInspector() { _projectPanel?.Invalidate(); }

    /// <summary>
    /// Pings an asset in the Project panel: reveals its folder and highlights the card. The Inspector is deliberately
    /// left untouched — only clicking / double-clicking an asset in the Project panel shows it in the Inspector.
    /// </summary>
    public void LocateAssetInProject(AssetRef r)
    {
        _projectPanel?.Locate(r);
        State.Workspace.OpenPanel("project", "centerBottom"); State.Workspace.ActivatePanel("project");
    }

    public void FocusObject(GameObject go)
    {
        if (go == null || State.Scene == null) return;
        var b = Bounds3.Empty;
        void Acc(GameObject g)
        {
            if (!g.ActiveInHierarchy) return;
            if (g.TryGetLocalRenderBounds(out var lb) && (g.GetComponent<MeshRenderer>() != null || g.GetComponent<SkinnedMeshRenderer>() != null)) b.Encapsulate(Bounds3.Transform(lb, g.WorldMatrix));
            foreach (var c in g.Children) Acc(c);
        }
        Acc(go);
        if (!b.IsValid) { b.Encapsulate(go.Position - new Vector3(0.8f)); b.Encapsulate(go.Position + new Vector3(0.8f)); }
        State.SceneCamera.FocusBounds(b);
        State.Workspace.ActivatePanel("scene");
    }

    public void OpenAsset(AssetRef r, string locateInPanelOnly = null)
    {
        var info = Db.GetInfo(r); if (info == null) return;
        State.SelectedAsset = r;
        switch (info.Type)
        {
            case AssetType.Scene: OpenScene(info.FullPath); break;
            case AssetType.ShaderGraph: _shaderGraphPanel.OpenGraph(new AssetRef(info.Guid)); break;
            case AssetType.AnimatorController: _animatorPanel.OpenController(new AssetRef(info.Guid)); break;
            case AssetType.Material: case AssetType.Model: case AssetType.Texture: case AssetType.AnimationClip: case AssetType.Mesh: break;
        }
    }
}
