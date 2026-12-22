using System.Diagnostics;
using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Assets;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;
using OpenTK.Graphics.OpenGL4;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

// Paper editor UI: the whole window (title row, menu overlays, dock workspace, panels, status bar) is declared with
// PaperUi builders and rendered from PaperUi.DrawList. Input arrives through the same InputRouter, which forwards
// raw events to the framework's own input device.
public sealed partial class EditorApplication
{
    private PaperUi _paper;
    public PaperUi Paper => _paper;

    private readonly EditorMenu _pMenu = new() { PopupId = "menu.popup", BackdropId = "menu.backdrop" };
    private bool _pPrevEditing, _pPrevBackdrop; // editing/backdrop flags from the last built frame (shortcuts run before panel Build resets them)
    private string _pOpenMenuTitle = "";
    private readonly Dictionary<string, RectF> _pMenuAnchors = new();

    private PaperHierarchyPanel _pHierarchyPanel;
    private PaperScenePanel _pScenePanel;
    private PaperInspectorPanel _pInspectorPanel;
    private PaperProjectPanel _pProjectPanel;
    private PaperConsolePanel _pConsolePanel;
    private PaperRenderingPanel _pRenderingPanel;
    private PaperAnimatorPanel _pAnimatorPanel;
    private PaperAnimationPanel _pAnimationPanel;
    internal PaperAnimationPanel PaperAnimationPanel => _pAnimationPanel;
    private PaperShaderGraphPanel _pShaderGraphPanel;
    private PaperPreferencesPanel _pPreferencesPanel;
    private PaperTagsPanel _pTagsPanel;

    private void InitPaperUi()
    {
        _paper = new PaperUi(Fonts, State.PaperTheme, BuiltInIcons.EnsureDefault());
        _paper.SetClipboardHandler(
            () => { try { return System.Windows.Forms.Clipboard.GetText() ?? ""; } catch { return ""; } },
            s => { try { System.Windows.Forms.Clipboard.SetText(s ?? ""); } catch { } });
        RegisterPaperPanels();
        BuildPaperDefaultLayout();
    }

    private void RegisterPaperPanels()
    {
        _pHierarchyPanel = new PaperHierarchyPanel(this);
        _pScenePanel = new PaperScenePanel(this);
        _pInspectorPanel = new PaperInspectorPanel(this);
        _pProjectPanel = new PaperProjectPanel(this);
        _pConsolePanel = new PaperConsolePanel(this);
        _pRenderingPanel = new PaperRenderingPanel(this);
        _pAnimatorPanel = new PaperAnimatorPanel(this);
        _pAnimationPanel = new PaperAnimationPanel(this);
        _pShaderGraphPanel = new PaperShaderGraphPanel(this);
        _pPreferencesPanel = new PaperPreferencesPanel(this);
        _pTagsPanel = new PaperTagsPanel(this);
        var ws = State.PaperWorkspace;
        ws.RegisterPanel(new PaperDockPanel { Id = "hierarchy", Title = "Hierarchy", Icon = "hierarchy", Closable = true, Build = ui => _pHierarchyPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "scene", Title = "Scene", Icon = "scene", Closable = false, Build = ui => _pScenePanel.BuildScene(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "game", Title = "Game", Icon = "gamepad", Closable = false, Build = ui => _pScenePanel.BuildGame(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "inspector", Title = "Inspector", Icon = "inspector", Closable = true, Build = ui => _pInspectorPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "project", Title = "Project", Icon = "folder-open", Closable = true, Build = ui => _pProjectPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "console", Title = "Console", Icon = "console", Closable = true, Build = ui => _pConsolePanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "rendering", Title = "Rendering", Icon = "rendering", Closable = true, Build = ui => _pRenderingPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "animator", Title = "Animator", Icon = "animator", Closable = true, Build = ui => _pAnimatorPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "animation", Title = "Animation", Icon = "animator", Closable = true, Build = ui => _pAnimationPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "shadergraph", Title = "Shader Graph", Icon = "shadergraph", Closable = true, Build = ui => _pShaderGraphPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "preferences", Title = "Preferences", Icon = "settings", Closable = true, Build = ui => _pPreferencesPanel.Build(ui) });
        ws.RegisterPanel(new PaperDockPanel { Id = "tags", Title = "Tags and Layers", Icon = "tag", Closable = true, Build = ui => _pTagsPanel.Build(ui) });
    }

    /// <summary>Default workspace: Hierarchy+Console | Scene/Game+Project | Inspector+Rendering on the Paper dock workspace.</summary>
    public void BuildPaperDefaultLayout()
    {
        var ws = State.PaperWorkspace;
        ws.DefaultDockLeafId = "center";
        var leftTop = PaperDockWorkspace.Leaf("leftTop", "hierarchy");
        var leftBottom = PaperDockWorkspace.Leaf("leftBottom", "console");
        var center = PaperDockWorkspace.Leaf("center", "scene", "game");
        var centerBottom = PaperDockWorkspace.Leaf("centerBottom", "project");
        var rightTop = PaperDockWorkspace.Leaf("rightTop", "inspector");
        var rightBottom = PaperDockWorkspace.Leaf("rightBottom", "rendering");
        var left = PaperDockWorkspace.Split(false, (leftTop, 0.56f), (leftBottom, 0.44f));
        var mid = PaperDockWorkspace.Split(false, (center, 0.68f), (centerBottom, 0.32f));
        var right = PaperDockWorkspace.Split(false, (rightTop, 0.64f), (rightBottom, 0.36f));
        ws.SetLayout(PaperDockWorkspace.Split(true, (left, 0.24f), (mid, 0.52f), (right, 0.24f)));
    }

    // ---- workspace helpers used by shared editor operations
    private void WsOpenPanel(string id, string leaf, bool activate = true)
    {
        State.PaperWorkspace.OpenPanel(id, leaf);
        if (activate) State.PaperWorkspace.ActivatePanel(id);
    }
    private void WsActivatePanel(string id) => State.PaperWorkspace.ActivatePanel(id);
    private void WsClosePanel(string id) => State.PaperWorkspace.ClosePanel(id);
    private bool WsIsPanelOpen(string id) => State.PaperWorkspace.IsPanelOpen(id);
    private void WsOpenPanelFloating(string id, RectF rect) => State.PaperWorkspace.OpenPanelFloating(id, rect);

    private void RefreshWorkspacePanels()
    {
        // panels with asset-specific state load their first asset when opened without an explicit asset
        if (_pAnimatorPanel.CurrentController.IsEmpty) _pAnimatorPanel.OpenFirstAvailable();
        if (_pAnimationPanel.CurrentClip.IsEmpty) _pAnimationPanel.OpenFirstAvailable();
        if (_pShaderGraphPanel.CurrentGraph.IsEmpty) _pShaderGraphPanel.OpenFirstAvailable();
    }

    // ================================================================ frame rendering (Paper path)
    private void RenderEditorFramePaper()
    {
        var fb = FramebufferSize; var client = ClientSize;
        if (fb.X <= 0 || fb.Y <= 0 || client.X <= 0 || client.Y <= 0) return;
        float logicalW = client.X, logicalH = client.Y;
        float pixelRatio = fb.X / logicalW;
        RenderViewports(fb.X, fb.Y, pixelRatio);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, fb.X, fb.Y);
        var bg = State.PaperTheme.WindowBg;
        GL.ClearColor(bg.R, bg.G, bg.B, 1f); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        var uiSurface = new UiSurfaceInfo((int)logicalW, (int)logicalH, fb.X, fb.Y);
        _paper.Theme = State.PaperTheme;
        _paper.SetResolution(logicalW, logicalH, pixelRatio);
        _paper.BeginFrame(FrameDelta);
        BuildPaperFrame(logicalW, logicalH);
        _paper.EndFrame();
        UiRenderer.Render(_paper.DrawList, uiSurface);

        _renderSceneRect = State.SceneViewRect; _renderSceneVisible = State.SceneViewVisible;
        _renderGameRect = State.GameViewRect; _renderGameVisible = State.GameViewVisible;
        if (TryGetRect("hier_list", out var hlRect)) _lastHierListRect = hlRect; else _lastHierListRect = default;
        if (TryGetRect("inspector", out var insRect)) _lastInspectorRect = insRect; else _lastInspectorRect = default;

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

    private void BuildPaperFrame(float w, float h)
    {
        var ui = _paper; var st = State;
        ui.SeedBackdrop(_pPrevBackdrop);
        HandlePaperShortcuts(ui);
        State.SceneViewVisible = false; State.GameViewVisible = false; State.SceneViewActiveTab = false; State.GameViewActiveTab = false;
        using (ui.Box("chrome.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(st.PaperTheme.WindowBg).Enter())
        {
            BuildPaperMenuBar(ui, w, h);
            using (ui.Box("chrome.workspace").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Clip().Enter())
            {
                st.PaperWorkspace.Build(ui);
            }
            BuildPaperStatusBar(ui, w, h);
        }
        _pMenu.Build(ui);
        if (ShowIconSheet) BuildPaperIconSheet(ui, w, h);
        _pPrevEditing = ui.IsEditing;
        _pPrevBackdrop = ui.BackdropDeclared;
    }

    private bool PaperKeyPressed(Key key) => _paper != null && _paper.IsKeyPressed(InputRouter.ToUiKey(key));

    private void HandlePaperShortcuts(PaperUi ui)
    {
        // panels set IsEditing/HasBackdrop during Build (after this runs), so gate on the previous frame's flags
        if (ui.IsEditing || _pPrevEditing) return;
        if (ui.CtrlDown && PaperKeyPressed(Key.S)) SaveScene(ui.ShiftDown);
        if (PaperKeyPressed(Key.F5)) TogglePlay();
        if (!ui.HasBackdrop && !_pPrevBackdrop && PointerOverScenePanels())
        {
            if (ui.CtrlDown && PaperKeyPressed(Key.D)) DuplicateSelection();
            else if (ui.CtrlDown && PaperKeyPressed(Key.C)) CopySelection();
            else if (ui.CtrlDown && PaperKeyPressed(Key.X)) CutSelection();
            else if (ui.CtrlDown && PaperKeyPressed(Key.V)) PasteClipboard();
            else if (ui.CtrlDown && PaperKeyPressed(Key.A)) SelectAllObjects();
            else if (PaperKeyPressed(Key.Delete)) DeleteSelection();
        }
    }

    // ================================================================ top-level chrome
    private void BuildPaperMenuBar(PaperUi ui, float w, float h)
    {
        var t = ui.Theme; float mh = MenuBarH;
        var bar = ui.Box("chrome.menubar").Height(mh).Width(UnitValue.Stretch()).BackgroundColor(t.ToolbarBg)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1, r.W, 1, t.Border));
        using (bar.Enter())
        {
            float bx = 12f;
            for (int i = 0; i < _menus.Length; i++)
            {
                string title = _menus[i]; float tw = ui.TextWidth(title, 14.5f) + 20f;
                bool open = _pOpenMenuTitle == title;
                float tx = bx;
                var mb = ui.Box("menubar." + title).Position(tx, 2f).Size(tw, mh - 4f).Rounded(5).Text(title).FontSize(14.5f).TextColor(t.Text)
                    .Alignment(UiTextAlignment.Center).BackgroundColor(UiColor.Transparent)
                    .Hovered.BackgroundColor(t.Hover).End()
                    .If(open).BackgroundColor(t.Hover).End();
                mb.OnClick(() => OpenPaperMenu(title));
                mb.OnPostLayout(r => _pMenuAnchors[title] = r);
                bx += tw + 1f;
            }
            // play / pause / step / stop group centred inside the title row
            const float groupW = 158f, groupH = 24f;
            float gx = MathF.Round((w - groupW) * 0.5f), gy = (mh - groupH) * 0.5f;
            var pg = ui.Box("chrome.playgroup").Position(gx, gy).Size(groupW, groupH).BackgroundColor(t.InputBg).Border(t.Border, 1).Rounded(7);
            using (pg.Enter())
            {
                bool playActive = State.PlayState == PlayState.Playing;
                Eui.IconButtonAt(ui, "tb_play", new RectF(8, 2, 32, 20), "play", TogglePlay, playActive, true, playActive ? t.Success : t.Text, 14f, State.IsPlaying ? "Stop playing (F5)" : "Play (F5)");
                Eui.IconButtonAt(ui, "tb_pause", new RectF(44, 2, 32, 20), "pause", TogglePause, State.PlayState == PlayState.Paused, State.PlayState != PlayState.Stopped, State.PlayState == PlayState.Paused ? t.Warning : t.Text, 13f, "Pause / Resume");
                Eui.IconButtonAt(ui, "tb_step", new RectF(80, 2, 32, 20), "step", StepPlay, false, State.PlayState == PlayState.Paused, t.Text, 13f, "Step one frame");
                Eui.IconButtonAt(ui, "tb_stop", new RectF(116, 2, 32, 20), "stop", StopPlay, false, State.PlayState != PlayState.Stopped, t.Danger, 12f, "Stop");
            }
            // scene name + dirty marker, right-aligned at the far right of the title row
            string sceneText = (State.Scene?.Name ?? "No Scene") + (State.Scene?.IsDirty == true ? " *" : "") + (State.IsPlaying ? "   [PLAY MODE]" : "");
            ui.Box("chrome.scene_title").Position(w - 372f, 0f).Size(360f, mh).Text(sceneText).FontSize(14f)
                .TextColor(State.IsPlaying ? t.Success : t.TextDim).Bold(State.IsPlaying).TextTruncate()
                .Alignment(UiTextAlignment.CenterRight).IsNotInteractable();
        }
    }

    private void OpenPaperMenu(string title)
    {
        var anchor = _pMenuAnchors.TryGetValue(title, out var r) ? r : new RectF(12f, 0f, 60f, MenuBarH);
        var items = BuildPaperMenuItems(title);
        if (items.Count == 0) { _pOpenMenuTitle = ""; _pMenu.Close(); return; }
        _pMenu.Open(anchor.X, MenuBarH, items, 260f);
        _pOpenMenuTitle = title;
    }

    private List<MenuItemDef> BuildPaperMenuItems(string title)
    {
        var items = new List<MenuItemDef>();
        switch (title)
        {
            case "File":
                items.Add(new("New Scene", () => NewScene()) { Icon = "scene", Shortcut = "Ctrl+N" });
                items.Add(new("Save Scene", () => SaveScene(false)) { Icon = "save", Shortcut = "Ctrl+S" });
                items.Add(new("Save Scene As…", () => SaveScene(true)) { Icon = "save" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Open Project Folder", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", State.ProjectRoot) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Exit", Close) { Icon = "close", Shortcut = "Alt+F4" });
                break;
            case "Edit":
                items.Add(new("Cut", CutSelection) { Icon = "cut", Shortcut = "Ctrl+X", Enabled = State.Selection.Count > 0 });
                items.Add(new("Copy", CopySelection) { Icon = "copy", Shortcut = "Ctrl+C", Enabled = State.Selection.Count > 0 });
                items.Add(new("Paste", PasteClipboard) { Icon = "paste", Shortcut = "Ctrl+V", Enabled = ClipboardHasObjects });
                items.Add(new("Duplicate", DuplicateSelection) { Icon = "duplicate", Shortcut = "Ctrl+D", Enabled = State.Selection.Count > 0 });
                items.Add(new("Delete", DeleteSelection) { Icon = "trash", Shortcut = "Del", Enabled = State.Selection.Count > 0 });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Select All", SelectAllObjects) { Icon = "check", Shortcut = "Ctrl+A", Enabled = State.Scene?.RootObjects.Count > 0 });
                items.Add(new("Select None", () => { State.ClearSelection(); State.SelectedAsset = AssetRef.None; }) { Icon = "close", Enabled = State.Selection.Count > 0 });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Preferences…", () => OpenFloatingPanel("preferences")) { Icon = "settings", Shortcut = "Ctrl+," });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Tags and Layers…", () => OpenFloatingPanel("tags")) { Icon = "tag" });
                break;
            case "Assets":
                items.Add(new("Create Material", CreateMaterialAsset) { Icon = "material" });
                items.Add(new("Create Shader Graph", CreateShaderGraphAsset) { Icon = "shader" });
                items.Add(new("Create Animation Clip", CreateAnimationClipAsset) { Icon = "animator" });
                items.Add(new("Create Animator Controller", CreateAnimatorAsset) { Icon = "animator" });
                items.Add(new("Create Folder", CreateFolderAsset) { Icon = "folder-plus" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Refresh Assets", () => { Db.Scan(); State.Hint("Assets rescanned"); }) { Icon = "refresh", Shortcut = "Ctrl+R" });
                items.Add(new("Reimport All", () => { Db.Scan(true); State.Hint("All assets reimported"); }) { Icon = "refresh" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Open Project in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", Path.Combine(State.ProjectRoot, "Assets")) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" });
                break;
            case "GameObject":
                items.Add(new("Create Empty", () => CreateEmptyObject()) { Icon = "plus" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("3D Object/Cube", () => CreatePrimitive(BuiltinMesh.Cube, "Cube")) { Icon = "cube" });
                items.Add(new("3D Object/Sphere", () => CreatePrimitive(BuiltinMesh.Sphere, "Sphere")) { Icon = "sphere" });
                items.Add(new("3D Object/Plane", () => CreatePrimitive(BuiltinMesh.Plane, "Plane")) { Icon = "grid" });
                items.Add(new("3D Object/Cylinder", () => CreatePrimitive(BuiltinMesh.Cylinder, "Cylinder")) { Icon = "cube" });
                items.Add(new("3D Object/Cone", () => CreatePrimitive(BuiltinMesh.Cone, "Cone")) { Icon = "cube" });
                items.Add(new("3D Object/Torus", () => CreatePrimitive(BuiltinMesh.Torus, "Torus")) { Icon = "sphere" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Light/Directional Light", () => CreateLight(LightType.Directional)) { Icon = "sun" });
                items.Add(new("Light/Point Light", () => CreateLight(LightType.Point)) { Icon = "light" });
                items.Add(new("Light/Spot Light", () => CreateLight(LightType.Spot)) { Icon = "light" });
                items.Add(new("Camera", () => CreateCameraObject()) { Icon = "camera" });
                break;
            case "Animation":
                items.Add(new("Animation Panel", () => OpenPanelById("animation")) { Icon = "animator" });
                items.Add(new("Animator Panel", () => OpenPanelById("animator")) { Icon = "animator" });
                items.Add(MenuItemDef.Sep());
                items.Add(new("Create Animation Clip", CreateAnimationClipAsset) { Icon = "animator" });
                items.Add(new("Create Animator Controller", CreateAnimatorAsset) { Icon = "animator" });
                break;
            case "Window":
                foreach (var p in State.PaperWorkspace.Panels)
                {
                    if (p.Id is "scene" or "game") continue;
                    var pid = p.Id;
                    items.Add(new(p.Title, () => { if (WsIsPanelOpen(pid)) WsClosePanel(pid); else OpenPanelById(pid); }) { Icon = p.Icon, Checked = () => WsIsPanelOpen(pid) });
                }
                items.Add(MenuItemDef.Sep());
                items.Add(new("Reset Layout", BuildDefaultLayout) { Icon = "refresh" });
                break;
            case "Help":
                items.Add(new("About LinkEngine", () => { WsOpenPanel("console", "leftBottom"); Logger.Info("LinkEngine — pure C# game engine. Forward+ OpenGL 4.5 renderer, BEPU physics, shader graph and Unity-style animator.", "Editor"); }) { Icon = "info" });
                items.Add(new("Controls Cheat Sheet", () => { WsOpenPanel("console", "leftBottom"); Logger.Info("Scene: RMB look + WASD/QE fly, Alt+LMB orbit, MMB pan, wheel zoom, F focus, W/E/R/Q tools. Graphs: RMB menu, Space+LMB/Alt+LMB pan, wheel zoom, F fit, Del delete.", "Editor"); }) { Icon = "info" });
                break;
        }
        return items;
    }

    private void BuildPaperStatusBar(PaperUi ui, float w, float h)
    {
        var t = ui.Theme;
        var sb = ui.Box("chrome.statusbar").Height(StatusBarH).Width(UnitValue.Stretch()).BackgroundColor(t.ToolbarBg)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, r.W, 1, t.Border));
        using (sb.Enter())
        {
            ui.Box("status.selection").Position(12, 0).Width(300).Height(StatusBarH).Text(State.GetSelectionTitle()).FontSize(13f).TextColor(t.TextDim).TextTruncate().Alignment(UiTextAlignment.CenterLeft).IsNotInteractable();
            ui.Box("status.message").Position(330, 0).Width(MathF.Max(60f, w - 760f)).Height(StatusBarH).Text(State.StatusMessage).FontSize(13f).TextColor(t.TextDim).TextTruncate().Alignment(UiTextAlignment.CenterLeft).IsNotInteractable();
            var sr = State.SceneResult?.Stats;
            string info = State.PlayState switch { PlayState.Playing => "● Playing", PlayState.Paused => "❚❚ Paused", _ => "Edit Mode" };
            ui.Box("status.mode").Position(w - 730, 0).Width(100).Height(StatusBarH).Text(info).FontSize(13f)
                .TextColor(State.PlayState == PlayState.Playing ? t.Success : (State.PlayState == PlayState.Paused ? t.Warning : t.TextDim)).Bold(State.IsPlaying)
                .Alignment(UiTextAlignment.CenterLeft).IsNotInteractable();
            if (sr != null)
            {
                string stats = $"Calls {sr.DrawCalls}   Tris {sr.Triangles:N0}   Lights {sr.LocalLights}   GPU {sr.GpuTotalMs:F2} ms   {sr.InternalWidth}×{sr.InternalHeight}";
                ui.Box("status.stats").Position(w - 610, 0).Width(596).Height(StatusBarH).Text(stats).FontSize(13f).TextColor(t.TextDim).Mono().TextTruncate()
                    .Alignment(UiTextAlignment.CenterRight).IsNotInteractable();
            }
        }
    }

    /// <summary>Overlay card previewing the whole built-in icon family (used by --demo-ui 20).</summary>
    private void BuildPaperIconSheet(PaperUi ui, float w, float h)
    {
        var t = ui.Theme; var names = BuiltInIcons.Names;
        const int cols = 10; const float cellW = 100f, cellH = 76f, pad = 26f, headerH = 74f;
        int rows = (names.Length + cols - 1) / cols;
        float cardW = MathF.Min(w - 40f, cols * cellW + pad * 2f), cardH = MathF.Min(h - 40f, headerH + rows * cellH + pad);
        float cx0 = MathF.Round((w - cardW) * 0.5f), cy0 = MathF.Round((h - cardH) * 0.5f);
        ui.Backdrop("iconsheet.backdrop", null, 0f);
        using (ui.PopupPanel("iconsheet.panel", cx0, cy0, cardW).Height(cardH).Padding(pad, 16).Enter())
        {
            ui.Box("iconsheet.title").Text("Icon set").FontSize(16f).Bold().TextColor(t.Text).IsNotInteractable();
            ui.Box("iconsheet.subtitle").MarginTop(4).Text("LE Line · 24-grid · 2 px round stroke · every glyph centred on its 24×24 box").FontSize(11.5f).TextColor(t.TextDim).Mono().IsNotInteractable();
            float gx0 = (cardW - cols * cellW) * 0.5f - pad, gy0 = headerH - 16f;
            ui.Box("iconsheet.grid").Width(UnitValue.Stretch()).Height(rows * cellH);
        }
        // icons + names drawn straight into the display list over the card
        ui.Box("iconsheet.icons").MoveToRoot().Layer(PaperUi.LayerOverlay).Position(cx0, cy0).Size(cardW, cardH).IsNotInteractable()
            .Draw((dl, r) =>
            {
                dl.PushClip(r);
                float gx0 = r.X + (cardW - cols * cellW) * 0.5f, gy0 = r.Y + headerH;
                for (int i = 0; i < names.Length; i++)
                {
                    int c = i % cols, row = i / cols;
                    float cellX = gx0 + c * cellW, cellY = gy0 + row * cellH;
                    if (cellY + cellH > r.Y + cardH) break;
                    ui.DrawIcon(names[i], cellX + cellW * 0.5f - 14f, cellY + 12f, 28f, t.Text);
                    Canvas.Label(ui, names[i], cellX, cellY + 48f, cellW, t.TextDim, 10.5f, false, true, 1, false);
                }
                dl.PopClip();
            });
    }
}
