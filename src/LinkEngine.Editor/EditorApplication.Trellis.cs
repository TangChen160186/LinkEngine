using System.Diagnostics;
using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Assets;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;
using LinkEngine.UI.Trellis.Workspace;
using OpenTK.Graphics.OpenGL4;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

// Trellis editor shell: the whole window (title row menu bar + centred play group, dock workspace, panels, status bar
// and overlay dialogs) lives in one persistent widget tree. Input arrives through InputRouter, which forwards to the
// runtime's event queue; the runtime routes input, pulls bindings, lays out and paints into a UiFrameBuffer, and the
// OpenGL IUiBackend renders that buffer in a single pass.
public sealed partial class EditorApplication
{
    private UiRuntime _ui;
    public UiRuntime Ui => _ui;
    private UiBackend _uiBackend;
    private ShellRoot _shellRoot;
    private MenuBarWidget _menuBar;
    private FreePanel _playGroup;
    private IconButton _tbPlay, _tbPause, _tbStep, _tbStop;
    private Label _sceneTitleLabel;
    private StatusBarWidget _statusBar;
    private OverlayHandle _menuHandle;
    private string _openMenuTitle = "";
    private OverlayHandle _iconSheetHandle;

    private HierarchyPanel _hierarchyPanel;
    private SceneViewPanel _sceneViewPanel;
    private GameViewPanel _gameViewPanel;
    private InspectorPanel _inspectorPanel;
    private ProjectPanel _projectPanel;
    private ConsolePanel _consolePanel;
    private RenderingPanel _renderingPanel;
    private AnimatorPanel _animatorPanel;
    private AnimationPanel _animationPanel;
    public AnimationPanel AnimationPanel => _animationPanel;
    private ShaderGraphPanel _shaderGraphPanel;
    private PreferencesPanel _preferencesPanel;
    private TagsPanel _tagsPanel;

    /// <summary>Editor dock workspace shortcut.</summary>
    private DockWorkspace Ws => State.Workspace;

    private void InitTrellisUi()
    {
        _ui = new UiRuntime(Fonts, State.Theme, BuiltInIcons.EnsureDefault());
        _ui.Theme = State.Theme;
        _ui.SetClipboard(
            () => { try { return System.Windows.Forms.Clipboard.GetText() ?? ""; } catch { return ""; } },
            s => { try { System.Windows.Forms.Clipboard.SetText(s ?? ""); } catch { } });
        RegisterTrellisPanels();
        BuildTrellisDefaultLayout();
        BuildShell();
        RegisterShortcuts();
    }

    private void RegisterTrellisPanels()
    {
        _hierarchyPanel = new HierarchyPanel(this);
        _sceneViewPanel = new SceneViewPanel(this);
        _gameViewPanel = new GameViewPanel(this);
        _inspectorPanel = new InspectorPanel(this);
        _projectPanel = new ProjectPanel(this);
        _consolePanel = new ConsolePanel(this);
        _renderingPanel = new RenderingPanel(this);
        _animatorPanel = new AnimatorPanel(this);
        _animationPanel = new AnimationPanel(this);
        _shaderGraphPanel = new ShaderGraphPanel(this);
        _preferencesPanel = new PreferencesPanel(this);
        _tagsPanel = new TagsPanel(this);
        var ws = Ws;
        ws.RegisterPanel(new DockPanelInfo { Id = "hierarchy", Title = "Hierarchy", Icon = "hierarchy", Closable = true, ContentFactory = () => _hierarchyPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "scene", Title = "Scene", Icon = "scene", Closable = false, ContentFactory = () => _sceneViewPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "game", Title = "Game", Icon = "gamepad", Closable = false, ContentFactory = () => _gameViewPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "inspector", Title = "Inspector", Icon = "inspector", Closable = true, ContentFactory = () => _inspectorPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "project", Title = "Project", Icon = "folder-open", Closable = true, ContentFactory = () => _projectPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "console", Title = "Console", Icon = "console", Closable = true, ContentFactory = () => _consolePanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "rendering", Title = "Rendering", Icon = "rendering", Closable = true, ContentFactory = () => _renderingPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "animator", Title = "Animator", Icon = "animator", Closable = true, ContentFactory = () => _animatorPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "animation", Title = "Animation", Icon = "animator", Closable = true, ContentFactory = () => _animationPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "shadergraph", Title = "Shader Graph", Icon = "shadergraph", Closable = true, ContentFactory = () => _shaderGraphPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "preferences", Title = "Preferences", Icon = "settings", Closable = true, ContentFactory = () => _preferencesPanel });
        ws.RegisterPanel(new DockPanelInfo { Id = "tags", Title = "Tags and Layers", Icon = "tag", Closable = true, ContentFactory = () => _tagsPanel });
    }

    /// <summary>Default workspace: Hierarchy+Console | Scene/Game+Project | Inspector+Rendering.</summary>
    public void BuildTrellisDefaultLayout()
    {
        var ws = Ws;
        ws.DefaultDockLeafId = "center";
        var leftTop = DockWorkspace.Leaf("leftTop", "hierarchy");
        var leftBottom = DockWorkspace.Leaf("leftBottom", "console");
        var center = DockWorkspace.Leaf("center", "scene", "game");
        var centerBottom = DockWorkspace.Leaf("centerBottom", "project");
        var rightTop = DockWorkspace.Leaf("rightTop", "inspector");
        var rightBottom = DockWorkspace.Leaf("rightBottom", "rendering");
        var left = DockWorkspace.Split(false, (leftTop, 0.56f), (leftBottom, 0.44f));
        var mid = DockWorkspace.Split(false, (center, 0.68f), (centerBottom, 0.32f));
        var right = DockWorkspace.Split(false, (rightTop, 0.64f), (rightBottom, 0.36f));
        ws.SetLayout(DockWorkspace.Split(true, (left, 0.24f), (mid, 0.52f), (right, 0.24f)));
    }

    private void BuildShell()
    {
        var t = State.Theme;
        _shellRoot = new ShellRoot(this) { Name = "chrome.root", Background = t.WindowBg };
        _menuBar = new MenuBarWidget(this) { Name = "chrome.menubar" };
        _playGroup = new FreePanel { Name = "chrome.playgroup", Background = t.InputBg, BorderColor = t.Border, BorderThickness = 1f, CornerRadius = 7f };
        _tbPlay = new IconButton("play", TogglePlay) { Name = "tb_play", IconSize = 14f, Tooltip = State.IsPlaying ? "Stop playing (F5)" : "Play (F5)" };
        _tbPlay.BindToggled(() => State.PlayState == PlayState.Playing);
        _tbPause = new IconButton("pause", TogglePause) { Name = "tb_pause", IconSize = 13f, Tooltip = "Pause / Resume" };
        _tbPause.BindToggled(() => State.PlayState == PlayState.Paused);
        _tbPause.BindEnabled(() => State.PlayState != PlayState.Stopped);
        _tbStep = new IconButton("step", StepPlay) { Name = "tb_step", IconSize = 13f, Tooltip = "Step one frame" };
        _tbStep.BindEnabled(() => State.PlayState == PlayState.Paused);
        _tbStop = new IconButton("stop", StopPlay) { Name = "tb_stop", IconSize = 12f, Tint = t.Danger, Tooltip = "Stop" };
        _tbStop.BindEnabled(() => State.PlayState != PlayState.Stopped);
        _playGroup.AddRange(_tbPlay, _tbPause, _tbStep, _tbStop);
        _sceneTitleLabel = new Label("", 14f, t.TextDim) { Name = "chrome.scene_title", Align = 2 };
        _sceneTitleLabel.AddBinding(() =>
        {
            string text = (State.Scene?.Name ?? "No Scene") + (State.Scene?.IsDirty == true ? " *" : "") + (State.IsPlaying ? "   [PLAY MODE]" : "");
            if (_sceneTitleLabel.Text != text) _sceneTitleLabel.Text = text;
            _sceneTitleLabel.Bold = State.IsPlaying;
            _sceneTitleLabel.TextColor = State.IsPlaying ? State.Theme.Success : State.Theme.TextDim;
        });
        _statusBar = new StatusBarWidget(this) { Name = "chrome.statusbar" };
        _shellRoot.AddRange(_menuBar, _workspaceWidget(), _statusBar, _playGroup, _sceneTitleLabel);
        _ui.Root.Add(_shellRoot);
    }

    private Widget _workspaceWidget() => Ws;

    private void RegisterShortcuts()
    {
        bool Free() => !_ui.IsEditing && !_ui.HasBlockingOverlay;
        bool SceneKeys() => Free() && PointerOverScenePanels();
        _ui.AddShortcut(UiKey.S, UiModifiers.Ctrl, () => SaveScene(_ui.ShiftDown), () => !_ui.IsEditing && !_ui.HasBlockingOverlay);
        _ui.AddShortcut(UiKey.F5, UiModifiers.None, () => TogglePlay(), () => Free());
        _ui.AddShortcut(UiKey.D, UiModifiers.Ctrl, DuplicateSelection, SceneKeys);
        _ui.AddShortcut(UiKey.C, UiModifiers.Ctrl, CopySelection, SceneKeys);
        _ui.AddShortcut(UiKey.X, UiModifiers.Ctrl, CutSelection, SceneKeys);
        _ui.AddShortcut(UiKey.V, UiModifiers.Ctrl, PasteClipboard, SceneKeys);
        _ui.AddShortcut(UiKey.A, UiModifiers.Ctrl, SelectAllObjects, SceneKeys);
        _ui.AddShortcut(UiKey.Delete, UiModifiers.None, DeleteSelection, SceneKeys);
        bool ViewportHotkeys() => SceneKeys() && PointerOverSceneViewport();
        _ui.AddShortcut(UiKey.W, UiModifiers.None, () => State.Tool = TransformTool.Move, ViewportHotkeys);
        _ui.AddShortcut(UiKey.E, UiModifiers.None, () => State.Tool = TransformTool.Rotate, ViewportHotkeys);
        _ui.AddShortcut(UiKey.R, UiModifiers.None, () => State.Tool = TransformTool.Scale, ViewportHotkeys);
        _ui.AddShortcut(UiKey.Q, UiModifiers.None, () => State.Tool = TransformTool.View, ViewportHotkeys);
        _ui.AddShortcut(UiKey.T, UiModifiers.None, () => State.Tool = TransformTool.Transform, ViewportHotkeys);
        _ui.AddShortcut(UiKey.Y, UiModifiers.None, () => State.Tool = TransformTool.Transform, ViewportHotkeys);
    }

    private bool PointerOverSceneViewport()
        => _ui != null && _renderSceneVisible && _renderSceneRect.W > 8 && _renderSceneRect.Contains(_ui.PointerPosition);

    private void LayoutShell(UiRect rect)
    {
        float W = rect.W, H = rect.H;
        const float groupW = 158f, groupH = 24f;
        float gx = MathF.Round((W - groupW) * 0.5f), gy = (MenuBarH - groupH) * 0.5f;
        _shellRoot.Place(_menuBar, 0, 0, W, MenuBarH);
        _shellRoot.Place(Ws, 0, MenuBarH, W, MathF.Max(1f, H - MenuBarH - StatusBarH));
        _shellRoot.Place(_statusBar, 0, H - StatusBarH, W, StatusBarH);
        _shellRoot.Place(_playGroup, gx, gy, groupW, groupH);
        _shellRoot.Place(_sceneTitleLabel, W - 372f, 0f, 360f, MenuBarH);
        _playGroup.Place(_tbPlay, 6f, 2f, 34f, 20f);
        _playGroup.Place(_tbPause, 42f, 2f, 34f, 20f);
        _playGroup.Place(_tbStep, 78f, 2f, 34f, 20f);
        _playGroup.Place(_tbStop, 114f, 2f, 34f, 20f);
    }

    private sealed class ShellRoot : FreePanel
    {
        private readonly EditorApplication _app;
        public ShellRoot(EditorApplication app) { _app = app; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void ArrangeCore(UiRect rect)
        {
            _app.LayoutShell(rect);
            base.ArrangeCore(rect);
        }
        protected override void OnPaint(UiPainter p) { p.FillRect(Bounds, _app.State.Theme.WindowBg); }
    }

    private sealed class MenuBarWidget : Widget
    {
        private readonly EditorApplication _app;
        private readonly List<(string title, UiRect local)> _items = new();
        public MenuBarWidget(EditorApplication app) { _app = app; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void OnPaint(UiPainter p)
        {
            var t = _app.Ui.Theme; var r = Bounds;
            p.FillRect(r, t.ToolbarBg);
            p.FillRect(new UiRect(r.X, r.Bottom - 1f, r.W, 1f), t.Border);
            _items.Clear();
            var pointer = _app.Ui.PointerPosition;
            bool overlayTop = _app._ui.Overlay.Top != null;
            float bx = 12f, fs = 14.5f;
            foreach (var title in _app._menus)
            {
                float tw = p.TextWidth(title, fs) + 20f;
                var local = new UiRect(bx, 2f, tw, MathF.Max(1f, r.H - 4f));
                var wr = new UiRect(r.X + local.X, r.Y + local.Y, local.W, local.H);
                bool open = _app._openMenuTitle == title;
                if (open || (!overlayTop && wr.Contains(pointer))) p.FillRect(wr, t.Hover, 5f);
                p.Label(title, wr.X, p.TextCenterY(wr.Center.Y, fs), wr.W, t.Text, fs, false, false, 1);
                PublishRegion("menubar." + title, wr);
                _items.Add((title, local));
                bx += tw + 1f;
            }
        }
        public override void OnClick(PointerEvent e)
        {
            var local = e.Position - new Vector2(Bounds.X, Bounds.Y);
            foreach (var it in _items)
            {
                if (!it.local.Contains(local)) continue;
                var anchor = new UiRect(Bounds.X + it.local.X, Bounds.Y + it.local.Y, it.local.W, it.local.H);
                _app.OpenMenuAt(it.title, anchor);
                e.Handle(); return;
            }
        }
    }

    private sealed class StatusBarWidget : Widget
    {
        private readonly EditorApplication _app;
        public StatusBarWidget(EditorApplication app) { _app = app; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void OnPaint(UiPainter p)
        {
            var app = _app; var t = app.Ui.Theme; var r = Bounds; var st = app.State;
            p.FillRect(r, t.ToolbarBg);
            p.FillRect(new UiRect(r.X, r.Y, r.W, 1f), t.Border);
            float cy = r.Center.Y; float fs = 13f;
            string sel = st.GetSelectionTitle();
            p.Label(sel, r.X + 12f, p.TextCenterY(cy, fs), 300f, t.TextDim, fs);
            PublishRegion("status.selection", new UiRect(r.X + 12f, r.Y, 300f, r.H));
            float msgW = MathF.Max(60f, r.W - 760f);
            p.Label(st.StatusMessage ?? "", r.X + 330f, p.TextCenterY(cy, fs), msgW, t.TextDim, fs);
            PublishRegion("status.message", new UiRect(r.X + 330f, r.Y, msgW, r.H));
            string info = st.PlayState switch { PlayState.Playing => "● Playing", PlayState.Paused => "❚❚ Paused", _ => "Edit Mode" };
            UiColor modeCol = st.PlayState == PlayState.Playing ? t.Success : (st.PlayState == PlayState.Paused ? t.Warning : t.TextDim);
            p.Label(info, r.X + r.W - 730f, p.TextCenterY(cy, fs), 100f, modeCol, fs, st.IsPlaying);
            PublishRegion("status.mode", new UiRect(r.X + r.W - 730f, r.Y, 100f, r.H));
            var sr = st.SceneResult?.Stats;
            if (sr != null)
            {
                string stats = $"Calls {sr.DrawCalls}   Tris {sr.Triangles:N0}   Lights {sr.LocalLights}   GPU {sr.GpuTotalMs:F2} ms   {sr.InternalWidth}×{sr.InternalHeight}";
                p.Label(stats, r.X + r.W - 610f, p.TextCenterY(cy, fs, false, true), 596f, t.TextDim, fs, false, true, 2);
                PublishRegion("status.stats", new UiRect(r.X + r.W - 610f, r.Y, 596f, r.H));
            }
        }
    }

    // ================================================================ menus
    private void OpenMenuAt(string title, UiRect anchor)
    {
        var items = BuildMenuItems(title);
        if (items.Count == 0) { _menuHandle?.Close(); _menuHandle = null; _openMenuTitle = ""; return; }
        _menuHandle?.Close();
        _openMenuTitle = title;
        _menuHandle = MenuPopup.Show(_ui, anchor, items, 260f, "menuitem.");
    }

    private void PollMenuState()
    {
        if (_menuHandle != null && !_menuHandle.IsOpen) { _menuHandle = null; _openMenuTitle = ""; }
    }

    private static MenuItemModel Item(string text, Action action, string icon = null, string shortcut = null, bool enabled = true)
        => new(text, action) { Icon = icon, Shortcut = shortcut, Enabled = enabled };

    private List<MenuItemModel> BuildMenuItems(string title)
    {
        var items = new List<MenuItemModel>();
        switch (title)
        {
            case "File":
                items.Add(Item("New Scene", () => NewScene(), "scene", "Ctrl+N"));
                items.Add(Item("Save Scene", () => SaveScene(false), "save", "Ctrl+S"));
                items.Add(Item("Save Scene As…", () => SaveScene(true), "save"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Open Project Folder", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", State.ProjectRoot) { UseShellExecute = true }); } catch { } }, "folder-open"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Exit", Close, "close", "Alt+F4"));
                break;
            case "Edit":
                items.Add(Item("Cut", CutSelection, "cut", "Ctrl+X", State.Selection.Count > 0));
                items.Add(Item("Copy", CopySelection, "copy", "Ctrl+C", State.Selection.Count > 0));
                items.Add(Item("Paste", PasteClipboard, "paste", "Ctrl+V", ClipboardHasObjects));
                items.Add(Item("Duplicate", DuplicateSelection, "duplicate", "Ctrl+D", State.Selection.Count > 0));
                items.Add(Item("Delete", DeleteSelection, "trash", "Del", State.Selection.Count > 0));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Select All", SelectAllObjects, "check", "Ctrl+A", State.Scene?.RootObjects.Count > 0));
                items.Add(Item("Select None", () => { State.ClearSelection(); State.SelectedAsset = AssetRef.None; }, "close", null, State.Selection.Count > 0));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Preferences…", () => OpenFloatingPanel("preferences"), "settings", "Ctrl+,"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Tags and Layers…", () => OpenFloatingPanel("tags"), "tag"));
                break;
            case "Assets":
                items.Add(Item("Create Material", CreateMaterialAsset, "material"));
                items.Add(Item("Create Shader Graph", CreateShaderGraphAsset, "shader"));
                items.Add(Item("Create Animation Clip", CreateAnimationClipAsset, "animator"));
                items.Add(Item("Create Animator Controller", CreateAnimatorAsset, "animator"));
                items.Add(Item("Create Folder", CreateFolderAsset, "folder-plus"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Refresh Assets", () => { Db.Scan(); State.Hint("Assets rescanned"); }, "refresh", "Ctrl+R"));
                items.Add(Item("Reimport All", () => { Db.Scan(true); State.Hint("All assets reimported"); }, "refresh"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Open Project in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", Path.Combine(State.ProjectRoot, "Assets")) { UseShellExecute = true }); } catch { } }, "folder-open"));
                break;
            case "GameObject":
                items.Add(Item("Create Empty", () => CreateEmptyObject(), "plus"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("3D Object/Cube", () => CreatePrimitive(BuiltinMesh.Cube, "Cube"), "cube"));
                items.Add(Item("3D Object/Sphere", () => CreatePrimitive(BuiltinMesh.Sphere, "Sphere"), "sphere"));
                items.Add(Item("3D Object/Plane", () => CreatePrimitive(BuiltinMesh.Plane, "Plane"), "grid"));
                items.Add(Item("3D Object/Cylinder", () => CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder"), "cube"));
                items.Add(Item("3D Object/Cone", () => CreatePrimitive(BuiltinMesh.Cone, "Cone"), "cube"));
                items.Add(Item("3D Object/Torus", () => CreatePrimitive(BuiltinMesh.Torus, "Torus"), "sphere"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Light/Directional Light", () => CreateLight(LightType.Directional), "sun"));
                items.Add(Item("Light/Point Light", () => CreateLight(LightType.Point), "light"));
                items.Add(Item("Light/Spot Light", () => CreateLight(LightType.Spot), "light"));
                items.Add(Item("Camera", () => CreateCameraObject(), "camera"));
                break;
            case "Animation":
                items.Add(Item("Animation Panel", () => OpenPanelById("animation"), "animator"));
                items.Add(Item("Animator Panel", () => OpenPanelById("animator"), "animator"));
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Create Animation Clip", CreateAnimationClipAsset, "animator"));
                items.Add(Item("Create Animator Controller", CreateAnimatorAsset, "animator"));
                break;
            case "Window":
                foreach (var p in Ws.Panels)
                {
                    if (p.Id is "scene" or "game") continue;
                    var pid = p.Id;
                    items.Add(new MenuItemModel(p.Title, () => { if (WsIsPanelOpen(pid)) WsClosePanel(pid); else OpenPanelById(pid); }) { Icon = p.Icon, Checked = () => WsIsPanelOpen(pid) });
                }
                items.Add(MenuItemModel.Sep());
                items.Add(Item("Reset Layout", BuildDefaultLayout, "refresh"));
                break;
            case "Help":
                items.Add(Item("About LinkEngine", () => { WsOpenPanel("console", "leftBottom"); Logger.Info("LinkEngine — pure C# game engine. Forward+ OpenGL 4.5 renderer, BEPU physics, shader graph and Unity-style animator.", "Editor"); }, "info"));
                items.Add(Item("Controls Cheat Sheet", () => { WsOpenPanel("console", "leftBottom"); Logger.Info("Scene: RMB look + WASD/QE fly, Alt+LMB orbit, MMB pan, wheel zoom, F focus, W/E/R/Q tools. Graphs: RMB menu, Space+LMB/Alt+LMB pan, wheel zoom, F fit, Del delete.", "Editor"); }, "info"));
                break;
        }
        return items;
    }

    // ================================================================ workspace helpers used by shared editor operations
    private void WsOpenPanel(string id, string leaf, bool activate = true)
    {
        Ws.OpenPanel(id, leaf);
        if (activate) Ws.ActivatePanel(id);
    }
    private void WsActivatePanel(string id) => Ws.ActivatePanel(id);
    private void WsClosePanel(string id) => Ws.ClosePanel(id);
    private bool WsIsPanelOpen(string id) => Ws.IsPanelOpen(id);
    private void WsOpenPanelFloating(string id, UiRect rect) => Ws.OpenPanelFloating(id, rect);

    private void RefreshWorkspacePanels()
    {
        if (!_animatorPanel.HasController) _animatorPanel.OpenFirstAvailable();
        if (!_animationPanel.HasClip) _animationPanel.OpenFirstAvailable();
        if (!_shaderGraphPanel.HasGraph) _shaderGraphPanel.OpenFirstAvailable();
    }

    // ================================================================ icon sheet overlay (--demo-ui 20)
    private sealed class IconSheetPopup : PopupPanelBase
    {
        public IconSheetPopup(EditorApplication app) : base(app)
        {
            Name = "iconsheet.panel";
            var names = BuiltInIcons.Names;
            const int cols = 10; const float cellW = 100f, cellH = 76f, pad = 26f, headerH = 74f;
            int rows = (names.Length + cols - 1) / cols;
            PanelW = MathF.Min(app.Ui.Width - 40f, cols * cellW + pad * 2f);
            PanelH = MathF.Min(app.Ui.Height - 40f, headerH + rows * cellH + pad);
        }
        protected override void PaintContent(UiPainter p)
        {
            var t = T; var names = BuiltInIcons.Names;
            const int cols = 10; const float cellW = 100f, cellH = 76f, headerH = 74f;
            float w = Bounds.W, h = Bounds.H;
            Label(p, "Icon set", 26f, 16f, w - 52f, t.Text, 16f, true);
            Label(p, "LE Line · 24-grid · 2 px round stroke · every glyph centred on its 24×24 box", 26f, 42f, w - 52f, t.TextDim, 11.5f, false, true);
            float gx0 = (w - cols * cellW) * 0.5f, gy0 = headerH;
            p.PushClip(Bounds);
            for (int i = 0; i < names.Length; i++)
            {
                int c = i % cols, row = i / cols;
                float cellX = gx0 + c * cellW, cellY = gy0 + row * cellH;
                if (cellY + cellH > h) break;
                p.DrawIcon(names[i], Bounds.X + cellX + cellW * 0.5f - 14f, Bounds.Y + cellY + 14f, 28f, t.Text);
                p.Label(names[i], Bounds.X + cellX, Bounds.Y + cellY + 50f, cellW, t.TextDim, 10.5f, false, true, 1, false);
            }
            p.PopClip();
        }
    }

    private void UpdateIconSheet()
    {
        if (ShowIconSheet && _iconSheetHandle == null)
        {
            var p = new IconSheetPopup(this);
            const float w = 1052f, h = 520f;
            _iconSheetHandle = _ui.Overlay.Show(p, new OverlayOptions { Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(MathF.Max(4f, MathF.Round((_ui.Width - w) * 0.5f)), MathF.Max(4f, MathF.Round((_ui.Height - h) * 0.5f)), w, h), ClampToViewport = false, Closed = () => { _iconSheetHandle = null; ShowIconSheet = false; } });
        }
        else if (!ShowIconSheet && _iconSheetHandle != null) { _iconSheetHandle.Close(); _iconSheetHandle = null; }
    }

    // ================================================================ frame rendering (Trellis path)
    private void RenderEditorFrameTrellis()
    {
        var fb = FramebufferSize; var client = ClientSize;
        if (fb.X <= 0 || fb.Y <= 0 || client.X <= 0 || client.Y <= 0) return;
        float logicalW = client.X, logicalH = client.Y;
        float pixelRatio = fb.X / logicalW;
        RenderViewports(fb.X, fb.Y, pixelRatio);

        State.SceneViewVisible = false; State.GameViewVisible = false; State.SceneViewActiveTab = false; State.GameViewActiveTab = false;
        _ui.Theme = State.Theme;
        Fonts.SetPixelRatio(pixelRatio);
        _ui.SetViewport(logicalW, logicalH, pixelRatio);
        PollMenuState();
        UpdateIconSheet();
        _ui.RunFrame(FrameDelta);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, fb.X, fb.Y);
        var bg = State.Theme.WindowBg;
        GL.ClearColor(bg.R, bg.G, bg.B, 1f); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        var uiSurface = new UiSurface((int)logicalW, (int)logicalH, fb.X, fb.Y);
        _uiBackend.Render(_ui.FrameBuffer, uiSurface);

        _renderSceneRect = State.SceneViewRect; _renderSceneVisible = State.SceneViewVisible;
        _renderGameRect = State.GameViewRect; _renderGameVisible = State.GameViewVisible;
        if (TryGetRect("hier_list", out var hlRect)) _lastHierListRect = hlRect; else _lastHierListRect = default;
        if (TryGetRect("inspector.root", out var insRect)) _lastInspectorRect = insRect; else _lastInspectorRect = default;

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
}
