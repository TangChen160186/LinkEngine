using System.Diagnostics;
using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using Color4 = LinkEngine.UI.Core.UiColor;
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
    public TextureCache Textures { get; private set; }
    public EditorOptions Options { get; }
    public int FrameIndex { get; private set; }
    public readonly List<float> FrameTimeHistory = new();
    public float Fps { get; private set; }
    public float FrameDelta { get; private set; }

    private RectF _renderSceneRect, _renderGameRect;
    private bool _renderSceneVisible, _renderGameVisible;
    private int _screenshotFrame = -1;
    private string _sceneSnapshot; private bool _snapshotValid;
    private readonly Stopwatch _clock = new();
    private double _fpsAccum; private int _fpsFrames;
    private bool _firstFrameDone;
    private readonly string[] _menus = { "File", "Edit", "Assets", "GameObject", "Animation", "Window", "Help" };
    // Last-frame panel rects used by global keyboard shortcuts
    private RectF _lastHierListRect, _lastInspectorRect;
    // GameObject clipboard: detached snapshot templates (JSON-cloned at Copy/Cut time) instantiated with fresh ids on Paste
    private readonly List<GameObject> _objectClipboard = new();
    public int ClipboardObjectCount => _objectClipboard.Count;
    public bool ClipboardHasObjects => _objectClipboard.Count > 0;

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

    /// <summary>Looks up a widget/panel rectangle published during the last Paper frame (string id or explicit Name).</summary>
    public bool TryGetRect(string id, out RectF rect)
    {
        var e = _paper.Find(id);
        if (e.Found) { rect = e.Bounds; return true; }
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
        Fonts = new FontManager(UiRenderer, State.StyleConfig.RegularFont, State.StyleConfig.BoldFont, State.StyleConfig.MonoFont, State.StyleConfig.MonoBoldFont);
        if (Resources.Shaders.LastInitError.Length > 0) State.Hint("Built-in shader error, see Console");
        InitPaperUi();
        State.FocusObjectRequested = FocusObject;
        InitializeSceneAfterLoad();
        ApplyStartupOptions();
        _clock.Start();
        _screenshotFrame = Options.CapturePath.Length > 0 ? Math.Max(2, Options.CaptureFrames) : -1;
        UpdateWindowTitle();
    }

    /// <summary>Default workspace: Hierarchy+Console | Scene/Game+Project | Inspector+Rendering.</summary>
    public void BuildDefaultLayout() => BuildPaperDefaultLayout();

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
            OpenPanelById(id);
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
        if (kind == "panel") { WsOpenPanel(name.ToLowerInvariant(), "center"); return; }
        if (kind == "graph") { var a = Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.ShaderGraph && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (a != null) OpenGraphInPanel(new AssetRef(a.Guid)); else State.Hint($"Shader graph '{name}' not found"); return; }
        if (kind == "animator") { var a = Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimatorController && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (a != null) OpenAnimatorInPanel(new AssetRef(a.Guid)); else State.Hint($"Animator controller '{name}' not found"); return; }
        if (kind == "animation") { var a = Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimationClip && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (a != null) OpenAnimationInPanel(new AssetRef(a.Guid)); else State.Hint($"Animation clip '{name}' not found"); return; }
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
        bool gameInput = State.GameViewActiveTab && !_paper.IsEditing && State.PlayState == PlayState.Playing;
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
            if (State.Scene != null) RuntimeWorld.UpdatePreviewAnimators(State.Scene, FrameDelta, go => _pAnimationPanel.SuppressesAnimatorPreview(go));
            if (State.Scene != null) _pAnimationPanel.TickPreview(State.Scene, FrameDelta);
        }
        State.PruneSelection();
    }

    private void UpdateGameMouseCapture()
    {
        var runtime = State.Runtime;
        bool fpsPlay = State.PlayState == PlayState.Playing && runtime != null && runtime.HasFirstPerson && State.GameViewActiveTab && !_paper.IsEditing && !_paper.HasBackdrop;
        if (InputState.MouseCaptured)
        {
            // Esc only releases the pointer; it never closes the editor or stops play mode on the same press.
            if (!fpsPlay || State.PlayState != PlayState.Playing || InputState.IsKeyPressed(Key.Escape))
                SetGameMouseCapture(false);
        }
        else if (fpsPlay && State.GameViewRect.W > 8 && State.GameViewRect.Contains(_paper.PointerPosition) && InputState.IsMousePressed(Core.MouseButton.Left))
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
            // After the virtual cursor moved during capture, re-seed the pointer at the Game view centre.
            if (State.GameViewRect.W > 8)
            {
                var p = State.GameViewRect.Center;
                InputState.OnMouseMove(p.X, p.Y);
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
    private void RenderEditorFrame() => RenderEditorFramePaper();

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

    /// <summary>When true, an overlay card previews the whole vector icon family (used by --demo-ui 20).</summary>
    public bool ShowIconSheet { get; set; }

    /// <summary>Opens a panel by id the same way the Window menu does (animator/shadergraph load their first asset).</summary>
    public void OpenPanelById(string id)
    {
        id = id.ToLowerInvariant();
        if (id == "preferences") { OpenFloatingPanel("preferences"); return; }
        if (id == "animator" && _pAnimatorPanel.CurrentController.IsEmpty) _pAnimatorPanel.OpenFirstAvailable();
        if (id == "animation" && _pAnimationPanel.CurrentClip.IsEmpty) _pAnimationPanel.OpenFirstAvailable();
        if (id == "shadergraph" && _pShaderGraphPanel.CurrentGraph.IsEmpty) _pShaderGraphPanel.OpenFirstAvailable();
        WsOpenPanel(id, "center");
    }

    public void OpenFloatingPanel(string id)
    {
        if (WsIsPanelOpen(id)) { WsActivatePanel(id); return; }
        float w = id == "preferences" ? 760 : 640, h = id == "preferences" ? 720 : id == "tags" ? 700 : 560;
        WsOpenPanelFloating(id, new RectF(ClientSize.X * 0.5f - w * 0.5f, ClientSize.Y * 0.5f - h * 0.5f, w, h));
    }

    private void OpenGraphInPanel(AssetRef r) => _pShaderGraphPanel.OpenGraph(r);
    private void OpenAnimatorInPanel(AssetRef r) => _pAnimatorPanel.OpenController(r);
    private void OpenAnimationInPanel(AssetRef r) => _pAnimationPanel.OpenClip(r);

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
        WsOpenPanel("game", "center"); WsActivatePanel("game");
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
        else if (type == LightType.Point) { l.Intensity = 1.4f; l.Range = 7f; l.Color = new LinkEngine.Core.Color4(1f, 0.72f, 0.4f, 1f); }
        else { l.Intensity = 1.6f; l.Range = 10f; l.SpotAngle = 42f; l.InnerSpotAngle = 24f; l.Color = new LinkEngine.Core.Color4(0.55f, 0.8f, 1f, 1f); go.Transform.LookAt(go.Position + Vector3.Normalize(new Vector3(0.2f, -0.8f, -0.5f)), Vector3.UnitY); }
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
        var m = _paper.PointerPosition;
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
        return _pProjectPanel?.CurrentFolder ?? "Assets";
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
        State.SelectedAsset = r; State.Hint("Shader Graph created"); RefreshProjectAndInspector(); OpenGraphInPanel(r);
    }
    public void CreateAnimatorAsset()
    {
        var r = Db.CreateAnimatorController(CurrentProjectFolder(), "NewAnimatorController"); State.SelectedAsset = r; State.Hint("Animator Controller created"); RefreshProjectAndInspector(); OpenAnimatorInPanel(r);
    }
    public void CreateAnimationClipAsset()
    {
        var r = Db.CreateAnimationClip(CurrentProjectFolder(), "NewAnimationClip"); State.SelectedAsset = r; State.Hint("Animation Clip created"); RefreshProjectAndInspector(); OpenAnimationInPanel(r);
    }
    public void CreateFolderAsset()
    {
        string folder = CurrentProjectFolder(); string name = folder == "Assets" ? "NewFolder" : Path.GetFileName(folder) + "_New";
        var rel = Db.CreateFolder(folder, "New Folder"); State.Hint("Folder created: " + rel); RefreshProjectAndInspector();
    }
    public void RefreshProjectAndInspector() => _pProjectPanel?.Invalidate();

    /// <summary>
    /// Pings an asset in the Project panel: reveals its folder and highlights the card. The Inspector is deliberately
    /// left untouched — only clicking / double-clicking an asset in the Project panel shows it in the Inspector.
    /// </summary>
    public void LocateAssetInProject(AssetRef r)
    {
        _pProjectPanel?.Locate(r);
        WsOpenPanel("project", "centerBottom"); WsActivatePanel("project");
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
        WsActivatePanel("scene");
    }

    public void OpenAsset(AssetRef r, string locateInPanelOnly = null)
    {
        var info = Db.GetInfo(r); if (info == null) return;
        State.SelectedAsset = r;
        switch (info.Type)
        {
            case AssetType.Scene: OpenScene(info.FullPath); break;
            case AssetType.ShaderGraph: OpenGraphInPanel(new AssetRef(info.Guid)); break;
            case AssetType.AnimatorController: OpenAnimatorInPanel(new AssetRef(info.Guid)); break;
            case AssetType.AnimationClip: OpenAnimationInPanel(new AssetRef(info.Guid)); break;
            case AssetType.Material: case AssetType.Model: case AssetType.Texture: case AssetType.Mesh: break;
        }
    }
}
