using LinkEngine.Assets;
using LinkEngine.Core;

namespace LinkEngine.Editor.Automation;

/// <summary>
/// Named UI states reachable with --demo-ui N so every panel/interaction can be captured with --capture without manual
/// navigation. Demos that depend on interaction drive it through the same injected-input robot as the tests.
/// </summary>
public static class DemoUi
{
    public static readonly (int n, string title)[] States =
    {
        (1, "Default workspace"),
        (2, "Toolbar Cube created, Inspector showing components"),
        (3, "File menu open"),
        (4, "Rendering panel Preset dropdown open"),
        (5, "Preferences floating window"),
        (6, "Animator panel"),
        (7, "Shader Graph panel"),
        (8, "FPSRange play mode with HUD"),
        (9, "Console with log lines"),
        (10, "Inspector numeric field in edit mode"),
        (11, "Scene view: Move gizmo on selected object"),
        (12, "Scene view: Rotate gizmo on selected object"),
        (13, "Scene view: Scale gizmo on selected object"),
        (14, "Scene view: Transform (move+rotate+scale) gizmo with snapping"),
        (15, "Scene view: selected light gizmo"),
        (16, "Scene view: Unity-style docked toolbar + top HUD + Statistics overlay"),
        (17, "Hierarchy multi-selection: Copy + Paste (two pasted objects selected)"),
        (18, "Scene toolbar: snap increment settings popup open"),
        (19, "Scene toolbar: hover tooltip on the Move tool"),
        (20, "Icon set reference sheet (LE Line, 24-grid)"),
        (21, "Tags and Layers project settings (add / delete tags and layers)"),
        (22, "Inspector: Mesh object field dropdown open on a model object"),
        (23, "Inspector: Skinned Mesh Renderer component on a model object"),
        (24, "Inspector: double-click a material slot locates the material and shows its properties"),
        (25, "Inspector: double-click the Mesh field locates the model and highlights the sub-asset row"),
        (26, "Preferences: Fonts page (font paths, status and live preview)"),
        (27, "Preferences: Light theme preview (in-memory preset, not saved)"),
        (28, "Animation panel (Unity layout): PropAnim.anim property rows, selected key and live preview on Props"),
        (29, "Animation panel (Curves tab): PropAnim.anim value curves with key points"),
    };

    public static bool IsValid(int n) => n >= 1 && n <= States.Length;

    public static void Apply(EditorApplication app, int n)
    {
        if (!IsValid(n)) return;
        var script = new FrameScript();
        var report = new TestReporter("DEMO") { Quiet = true };
        var robot = new UiRobot(app, script, report, startFrame: 2);

        switch (n)
        {
            case 1:
                script.At(2, "demo", () => Logger.Info("demo-ui 1: default workspace", "Demo"));
                break;
            case 2:
                robot.Click("hier_add", "demo", settle: 3);
                robot.Click("menuitem.1", "demo", settle: 4);
                break;
            case 3:
                robot.Click("menubar.File", "demo", settle: 4);
                break;
            case 4:
                robot.Click("rs_quality", "demo", settle: 4);
                break;
            case 5:
                robot.Click("menubar.Edit", "demo", settle: 3);
                robot.Click("menuitem.7", "demo", settle: 4);
                break;
            case 6:
                script.At(2, "demo", () => app.OpenPanelById("animator"));
                break;
            case 7:
                script.At(2, "demo", () => app.OpenPanelById("shadergraph"));
                break;
            case 8:
                script.At(2, "demo", () =>
                {
                    var info = app.Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Scene && a.Name.Equals("FPSRange", StringComparison.OrdinalIgnoreCase));
                    if (info != null) { app.OpenScene(info.FullPath, false); app.StartPlay(); }
                });
                break;
            case 9:
                script.At(2, "demo", () =>
                {
                    Logger.Info("LinkEngine — pure C# game engine. Forward+ OpenGL 4.5 renderer, BEPU physics, shader graph and Unity-style animator.", "Editor");
                    Logger.Info("Scene: RMB look + WASD/QE fly, Alt+LMB orbit, MMB pan, wheel zoom, F focus, W/E/R/Q tools.", "Editor");
                    Logger.Info("Console filter chips: click the counts to toggle info / warning / error rows.", "Editor");
                    Logger.Success("All UI controls now register their layout rectangles (TryGetRect) for automation.", "UI");
                });
                break;
            case 10:
                robot.Click("hier.row.0", "demo", settle: 3);
                robot.Click("pos_X", "demo", settle: 4);
                break;
            case 11: DemoSelect(script, app, "GlowCube_B", TransformTool.Move); break;
            case 12: DemoSelect(script, app, "GlowCube_B", TransformTool.Rotate); break;
            case 13: DemoSelect(script, app, "GlowCube_B", TransformTool.Scale); break;
            case 14: DemoSelect(script, app, "GlowCube_B", TransformTool.Transform, snap: true); break;
            case 15: DemoSelect(script, app, "DaisGlow", TransformTool.Move); break;
            case 16:
                DemoSelect(script, app, "GlowCube_B", TransformTool.Transform, snap: true);
                break;
            case 17:
                script.At(2, "demo", () =>
                {
                    if (app.State.Scene == null) return;
                    app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None;
                    foreach (var n in new[] { "Fox_Scout", "Fox_Elder" }) { var g = app.State.Scene.FindByName(n); if (g != null) app.State.Selection.Add(g); }
                });
                robot.At(2, "demo", () => { if (app.TryGetRect("hier_list", out var hl)) app.Input.SetMouse(hl.Center); });
                robot.Chord(Key.LeftControl, Key.C);
                robot.Chord(Key.LeftControl, Key.V);
                break;
            case 18:
                DemoSelect(script, app, "GlowCube_B", TransformTool.Transform, snap: true);
                robot.Click("sc_snap_settings", "demo", settle: 4);
                break;
            case 19:
                DemoSelect(script, app, "GlowCube_B", TransformTool.Move);
                script.At(5, "demo", () => { if (app.TryGetRect("sc_tool_Move", out var mr)) app.Input.SetMouse(mr.Center); });
                break;
            case 20:
                script.At(2, "demo", () => app.ShowIconSheet = true);
                break;
            case 21:
                script.At(2, "demo", () => app.OpenFloatingPanel("tags"));
                break;
            case 22:
                script.At(3, "demo", () =>
                {
                    var go = app.State.Scene?.FindByName("Fox_Scout");
                    if (go != null) { app.State.SelectSingle(go); app.State.SelectedAsset = AssetRef.None; }
                });
                robot.Click("smr_mesh", "demo", settle: 4);
                break;
            case 23:
                script.At(3, "demo", () =>
                {
                    var scene = app.State.Scene; if (scene == null) return;
                    var model = app.Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Model);
                    if (model == null) return;
                    var fox = scene.FindByName("Fox_Scout");
                    var pos = fox != null ? fox.Transform.Position + new System.Numerics.Vector3(1.6f, 0f, 0f) : new System.Numerics.Vector3(0f, 0f, 3f);
                    var rot = fox != null ? fox.Transform.Rotation : System.Numerics.Quaternion.Identity;
                    var go = LinkEngine.Runtime.ModelInstantiator.Instantiate(scene, app.Db.LoadModel(model.Guid), new AssetRef(model.Guid), pos, rot);
                    if (go == null) return;
                    if (fox != null) go.Transform.LocalScale = fox.Transform.LocalScale;
                    // drive the freshly instantiated hierarchy with the same controller as the neighbours (edit-mode preview)
                    var ac = go.GetComponent<LinkEngine.Scene.AnimatorComponent>();
                    var src = fox?.GetComponent<LinkEngine.Scene.AnimatorComponent>();
                    if (ac != null && src != null && !string.IsNullOrEmpty(src.ControllerGuid)) ac.ControllerGuid = src.ControllerGuid;
                    LinkEngine.Runtime.RuntimeWorld.EnsurePreviewAnimators(scene, app.Db);
                    app.State.SelectSingle(go); app.State.SelectedAsset = AssetRef.None;
                    app.State.FocusObjectRequested?.Invoke(go);
                });
                break;
            case 24:
                script.At(3, "demo", () =>
                {
                    var go = app.State.Scene?.FindByName("GlowCube_B") ?? app.State.Scene?.AllObjects().FirstOrDefault(g => g.GetComponent<LinkEngine.Scene.MeshRenderer>()?.Materials.Count > 0);
                    if (go != null) { app.State.SelectSingle(go); app.State.SelectedAsset = AssetRef.None; }
                });
                void MoveToSlot()
                {
                    if (app.TryGetRect("mr_mat_0", out var r)) app.Input.SetMouse(r.Center);
                }
                script.At(8, "demo", MoveToSlot);
                script.At(10, "demo", () => app.Input.MouseDown(MouseButton.Left));
                script.At(11, "demo", () => app.Input.MouseUp(MouseButton.Left));
                script.At(12, "demo", MoveToSlot);
                script.At(13, "demo", () => app.Input.MouseDown(MouseButton.Left));
                script.At(14, "demo", () => app.Input.MouseUp(MouseButton.Left));
                break;
            case 25:
                script.At(3, "demo", () =>
                {
                    var go = app.State.Scene?.FindByName("Fox_Scout");
                    if (go != null) { app.State.SelectSingle(go); app.State.SelectedAsset = AssetRef.None; }
                });
                void MoveToMesh()
                {
                    if (app.TryGetRect("smr_mesh", out var r)) app.Input.SetMouse(r.Center);
                }
                script.At(8, "demo", MoveToMesh);
                script.At(10, "demo", () => app.Input.MouseDown(MouseButton.Left));
                script.At(11, "demo", () => app.Input.MouseUp(MouseButton.Left));
                script.At(12, "demo", MoveToMesh);
                script.At(13, "demo", () => app.Input.MouseDown(MouseButton.Left));
                script.At(14, "demo", () => app.Input.MouseUp(MouseButton.Left));
                break;
            case 26:
                script.At(2, "demo", () => app.OpenFloatingPanel("preferences"));
                robot.Click("prefs_page_fonts", "demo", settle: 4);
                break;
            case 27:
                // preview only: the light palette is applied in memory so the sample project's EditorStyle.json stays untouched
                script.At(2, "demo", () =>
                {
                    var st = app.State;
                    st.StyleConfig.Preset = "Light"; st.StyleConfig.AccentHex = "2F7DE1".Insert(0, "#");
                    st.PaperTheme = EditorPaperTheme.Create(st.StyleConfig);
                });
                script.At(3, "demo", () => app.OpenFloatingPanel("preferences"));
                break;
            case 28:
                script.At(3, "demo", () =>
                {
                    var clip = app.Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.AnimationClip && a.Name == "PropAnim");
                    if (clip != null) app.OpenAsset(new AssetRef(clip.Guid));
                });
                script.At(8, "demo", () => app.PaperAnimationPanel.SetPreviewState(0, 1, 1.2f));
                break;
            case 29:
                script.At(3, "demo", () =>
                {
                    var clip = app.Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.AnimationClip && a.Name == "PropAnim");
                    if (clip != null) app.OpenAsset(new AssetRef(clip.Guid));
                });
                script.At(8, "demo", () => { app.PaperAnimationPanel.SetPreviewState(0, 1, 1.2f); app.PaperAnimationPanel.SetCurvesView(true); });
                break;
        }

        app.Options.FrameScript += script.Invoke;
    }

    private static void DemoSelect(FrameScript script, EditorApplication app, string objectName, TransformTool tool, bool snap = false)
    {
        script.At(3, "demo", () =>
        {
            var go = app.State.Scene?.FindByName(objectName);
            if (go != null) { app.State.SelectSingle(go); app.State.SelectedAsset = AssetRef.None; app.State.FocusObjectRequested?.Invoke(go); }
            app.State.Tool = tool; app.State.SnapEnabled = snap;
        });
    }
}
