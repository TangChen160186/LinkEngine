using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Scene;

namespace LinkEngine.Editor.Automation;

/// <summary>
/// Interactive UI regression (--ui-test). Drives the real editor through <see cref="InputRouter"/> and locates every
/// target through the layout rect registry, so it exercises hit-testing, focus dispatch and callbacks end to end.
/// Each case is a per-frame state machine step schedule; nothing sleeps and nothing reads the wall clock.
/// </summary>
public static class UiTestSuite
{
    public static void Build(EditorApplication app, FrameScript script, TestReporter report)
    {
        var robot = new UiRobot(app, script, report, startFrame: 14);

        int CountInScene(string name) => app.State.Scene?.RootObjects.Count(o => o.Name == name) ?? -1;
        GameObject Selected() => app.State.SelectedObject;
        bool RectExists(string id) => app.TryGetRect(id, out _);
        float Width(string id) => app.TryGetRect(id, out var r) ? r.W : -1f;

        var scene = app.State.Scene;
        var env = scene.RootObjects[0];           // Environment (27 children)
        var ground = env.Children[0];             // Ground
        var foxScout = scene.FindByName("Fox_Scout");
        var foxElder = scene.FindByName("Fox_Elder");
        var mainCam = scene.FindByName("Main Camera");
        var lighting = scene.FindByName("Lighting");
        var player = scene.FindByName("Player");
        GameObject createdCube = null, childCube = null, childEmpty = null, rootCube = null;

        // ---------------------------------------------------------------- title row: menu bar + centred play group, no extra toolbar row
        // group pinned to the far right of the menu bar
        robot.Check("titlebar.no-extra-toolbar-row", () => !RectExists("chrome.toolbar"));
        robot.Check("titlebar.play-group-centered-on-title-row", () =>
            app.TryGetRect("chrome.playgroup", out var pg) && app.TryGetRect("tb_play", out var play) && app.TryGetRect("tb_stop", out var stop) &&
            pg.Y >= 0 && pg.Bottom <= EditorApplication.MenuBarH && MathF.Abs(pg.Center.X - app.ClientSize.X * 0.5f) <= 2f &&
            play.X >= pg.X && stop.Right <= pg.Right);
        robot.Check("titlebar.menus-start-at-left-edge", () => app.TryGetRect("menubar.File", out var file) && file.X <= 34f);
        // symmetric side docks keep the Scene/Game column (and the play group above it) on the window's centre line
        robot.Check("layout.center-column-symmetric-and-centered", () =>
        {
            if (!app.TryGetRect("dock.leftTop", out var ll) || !app.TryGetRect("dock.rightTop", out var rt) || !app.TryGetRect("dock.center", out var dc) ||
                !app.TryGetRect("chrome.playgroup", out var pg) || !app.TryGetRect("sc_toolbar", out var tb)) return false;
            float w = app.ClientSize.X;
            return MathF.Abs(ll.W - rt.W) <= 1.5f && MathF.Abs(dc.Center.X - w * 0.5f) <= 1.5f &&
                   MathF.Abs(tb.Center.X - w * 0.5f) <= 1.5f && MathF.Abs(pg.Center.X - tb.Center.X) <= 1.5f;
        }, delay: 2);

        // ---------------------------------------------------------------- hierarchy "+" create menu (Clicked(): press
        // and release on separate frames). These were dead when the active widget was cleared before the release.
        robot.Click("hier_add", "hierarchy.add-button-opens-create-menu", () => app.Paper.HasBackdrop && RectExists("menuitem.1"), settle: 4);
        robot.Click("menuitem.1", "hierarchy.create-menu-cube-creates-object", () => CountInScene("Cube") == 1 && Selected()?.Name == "Cube", settle: 6);
        robot.Do("hierarchy.create-menu-capture-cube", () => createdCube = Selected());
        robot.Check("hierarchy.create-menu-fires-once", () => CountInScene("Cube") == 1);

        // Press and release inside a single frame (fast click / slow frame) must also produce exactly one click.
        robot.QuickClick("hier_add", "hierarchy.quick-click-opens-menu", () => app.Paper.HasBackdrop && RectExists("menuitem.0"), settle: 4);
        robot.Click("chrome.menubar", "popup.outside-click-closes", () => !app.Paper.HasBackdrop, settle: 4);

        // ---------------------------------------------------------------- scene panel toolbar toggles
        robot.Click("sc_space", "scene-toolbar.local-space-toggle", () => app.State.LocalSpace);
        robot.Click("sc_space", "scene-toolbar.local-space-toggle-restore", () => !app.State.LocalSpace);
        robot.Click("sc_tool_Rotate", "scene-toolbar.rotate-tool-selects", () => app.State.Tool == TransformTool.Rotate);
        robot.Click("sc_tool_Move", "scene-toolbar.move-tool-selects", () => app.State.Tool == TransformTool.Move);

        // ---------------------------------------------------------------- inspector checkbox + text editing
        robot.Click("insp_active", "inspector.active-checkbox-toggles", () => Selected() != null && !Selected().ActiveSelf);
        robot.Click("insp_active", "inspector.active-checkbox-restores", () => Selected() != null && Selected().ActiveSelf);

        // Single click on a text field enters edit mode; Ctrl+A + typing + Enter commits the new name.
        robot.Click("insp_name", "inspector.name-field-click-enters-edit", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("Renamed");
        robot.Check("inspector.name-field-receives-typed-text", () => Selected() != null && Selected().Name == "Renamed", delay: 2);
        robot.KeyTap(Key.Enter);
        robot.Check("inspector.name-field-commits-on-enter", () => !app.Paper.IsEditing && Selected() != null && Selected().Name == "Renamed", delay: 3);

        // Numeric field: a click without drag enters keyboard editing (used to be cleared before the release frame).
        robot.Click("pos_X", "inspector.numeric-click-enters-edit", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("7");
        robot.KeyTap(Key.Enter);
        robot.Check("inspector.numeric-typed-value-commits", () => Selected() != null && MathF.Abs(Selected().Transform.LocalPosition.X - 7f) < 0.01f, delay: 3);

        // ---------------------------------------------------------------- Unity-style Inspector: icon-only header,
        // Tag / Layer popups with add + remove, one Mesh object field (click = dropdown, double click = locate),
        // material slots only on renderers, and Skinned Mesh Renderer in the Add Component browser
        robot.Check("inspector.header-is-icon-checkbox-name", () =>
        {
            if (!app.TryGetRect("insp_icon", out var icon) || !app.TryGetRect("insp_active", out var act) || !app.TryGetRect("insp_name", out var name)) return false;
            return icon.Right <= act.X + 1f && act.Right <= name.X + 1f && MathF.Abs(icon.Center.Y - name.Center.Y) < 6f &&
                   icon.W <= 40f && icon.H <= 40f; // an icon, never a material / preview thumbnail
        });
        // the component enabled checkbox sits right after the component name (not at the far left of the header)
        robot.Check("inspector.component-enabled-checkbox-after-title", () =>
        {
            if (Selected() == null || !app.TryGetRect("insp_icon", out var icon)) return false;
            string id = "en_" + Selected().InstanceId + ":2:MeshRenderer";
            return app.TryGetRect(id, out var box) && box.X > icon.X + 60f;
        });

        string tagBefore = null; int layerBefore = 0;
        robot.Do("inspector.capture-tag-layer", () => { var g = Selected(); tagBefore = g.Tag; layerBefore = g.Layer; });
        robot.Click("insp_tag", "inspector.tag-popup-opens", () => app.Paper.HasBackdrop, settle: 4);
        robot.ClickOn("popup.root", r => new Vector2(r.X + 70, r.Y + 44), "inspector.tag-popup-selects-second-tag",
            () => Selected() != null && Selected().Tag == app.State.Tags.Tags[1], settle: 4);
        robot.Do("inspector.restore-tag", () => { if (Selected() != null) { Selected().Tag = tagBefore; app.State.Scene.NotifyHierarchyChanged(); } });

        robot.Click("insp_layer", "inspector.layer-popup-opens", () => app.Paper.HasBackdrop, settle: 4);
        robot.ClickOn("popup.root", r => new Vector2(r.X + 70, r.Y + 45), "inspector.layer-popup-selects-second-layer",
            () => Selected() != null && Selected().Layer == 1, settle: 4);
        robot.Do("inspector.restore-layer", () => { if (Selected() != null) { Selected().Layer = layerBefore; app.State.Scene.NotifyHierarchyChanged(); } });

        // Edit > Tags and Layers… opens the registry panel; a tag is added and deleted through it
        robot.Click("menubar.Edit", "tagsmenu.edit-menu-opens", () => app.Paper.HasBackdrop && RectExists("menuitem.8"), settle: 4);
        robot.Click("menuitem.8", "tagsmenu.tags-and-layers-opens-panel", () => app.State.PaperWorkspace.IsPanelOpen("tags") && RectExists("window.tags"), settle: 6);
        robot.Click("tag_new", "tags.new-tag-field-focus", null, settle: 3);
        robot.Type("UiTestTag");
        robot.KeyTap(Key.Enter);
        robot.Check("tags.add-tag-adds-to-registry", () => app.State.Tags.FindTag("UiTestTag") >= 0, delay: 4);
        robot.Click("tag_del_UiTestTag", "tags.delete-tag-removes-from-registry", () => app.State.Tags.FindTag("UiTestTag") < 0, settle: 5);
        robot.Click("window.tags.close", "tags.close-button-closes-window", () => !app.State.PaperWorkspace.IsPanelOpen("tags"), settle: 6);

        // Skinned Mesh Renderer is the mesh object field on an animated model object (Unity-style: models with a skin use
        // Skinned Mesh Renderer, not Mesh Filter + Mesh Renderer): click opens the dropdown, double click locates
        robot.Do("inspector.select-model-object", () => { app.State.SelectSingle(foxScout); app.State.SelectedAsset = AssetRef.None; });
        robot.Wait(24);
        robot.Check("inspector.skinned-renderer-has-mesh-field", () => RectExists("smr_mesh") && RectExists("smr_root") && !RectExists("mf_mesh"));
        robot.Click("smr_mesh", "inspector.mesh-field-click-opens-dropdown", () => app.Paper.HasBackdrop, settle: 4);
        robot.Click("chrome.menubar", "inspector.mesh-dropdown-closes-on-outside-click", () => !app.Paper.HasBackdrop, settle: 4);
        const string dbl = "inspector.mesh-field-double-click-locates-asset";
        robot.At(2, dbl, () => { if (app.TryGetRect("smr_mesh", out var r)) app.Input.SetMouse(r.Center); });
        robot.At(2, dbl, () => app.Input.MouseDown(MouseButton.Left));
        robot.At(2, dbl, () => app.Input.MouseUp(MouseButton.Left));
        robot.At(2, dbl, () => app.Input.MouseDown(MouseButton.Left));
        robot.At(2, dbl, () => app.Input.MouseUp(MouseButton.Left));
        robot.Check(dbl, () => !app.State.LocatedAsset.IsEmpty && app.State.LocatedAsset.SubAsset == "mesh:0" &&
            app.State.SelectedAsset.IsEmpty && app.State.Selection.Contains(foxScout), delay: 5);
        // locating only pings the asset in the Project panel: the Inspector keeps showing the GameObject
        robot.Check("inspector.locate-keeps-inspector-on-object", () => RectExists("smr_mesh") && !RectExists("ai_locate") && !RectExists("model_apply"), delay: 3);

        // Skinned Mesh Renderer shows material slots only — material properties belong to the material asset
        robot.Do("inspector.reselect-model-object", () => { app.State.SelectSingle(foxScout); app.State.SelectedAsset = AssetRef.None; });
        robot.Check("inspector.renderer-shows-material-slots-only", () =>
            RectExists("smr_mat_size") && !RectExists("smr_0_f_metallic") && !RectExists("smr_0_c_baseColor") && !RectExists("smr_0_t_baseColorTexture"));
        // renderer groups are divider captions, not collapsible headers: every row is visible straight away
        robot.Check("inspector.renderer-sections-always-visible", () =>
            RectExists("smr_cast") && RectExists("smr_recv") && RectExists("smr_sort") && !RectExists("smr_materials") && !RectExists("smr_advanced"));

        // animation clips are standalone .anim assets extracted next to the model (not model sub-assets / not referenced through the glb)
        robot.Check("assets.animation-clips-are-standalone", () =>
        {
            var foxModel = app.Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Model && a.Name == "Fox");
            var walk = app.Db.MainAssets.FirstOrDefault(a => a.Type == AssetType.AnimationClip && a.Name == "Walk");
            if (foxModel == null || walk == null) return false;
            var controller = app.Db.MainAssets.Where(a => a.Type == AssetType.AnimatorController).Select(a => app.Db.LoadController(new AssetRef(a.Guid))).FirstOrDefault(c => c?.BaseLayer.FindStateByName("Walk") != null);
            string walkRef = controller?.BaseLayer.FindStateByName("Walk")?.Clip ?? "";
            return walk.RelativePath == "Assets/Models/Fox/Walk.anim" && File.Exists(walk.FullPath) && app.Db.GetSubAssets(foxModel.Guid).All(sub => sub.Type != AssetType.AnimationClip) &&
                   walkRef == walk.Guid && app.Db.LoadClip(walkRef)?.Name == "Walk";
        });

        // Add Component browser: search "Skinned" and add the Skinned Mesh Renderer component
        robot.Do("inspector.select-simple-object", () => { app.State.SelectSingle(createdCube); app.State.SelectedAsset = AssetRef.None; });
        robot.Scroll("inspector", -6f, 3); // the button sits below the fold of the scroll view
        robot.Click("add_component", "inspector.add-component-opens-browser", () => app.Paper.HasBackdrop && RectExists("addcomp_search"), settle: 4);
        robot.Click("addcomp_search", "inspector.add-component-search-focus", null, settle: 3);
        robot.Type("Skinned");
        robot.Check("inspector.add-component-search-filters", () => RectExists("addcomp.row.0") && !RectExists("addcomp.row.1"), delay: 4);
        robot.Click("addcomp.row.0", "inspector.add-component-adds-skinned-mesh-renderer",
            () => Selected() != null && Selected().GetComponent<SkinnedMeshRenderer>() != null, settle: 5);
        robot.Do("inspector.remove-skinned-mesh-renderer", () =>
        {
            var g = Selected(); var c = g?.GetComponent<SkinnedMeshRenderer>();
            if (c != null) { g.RemoveComponent(c); app.State.Scene.NotifyHierarchyChanged(); }
        });
        robot.Do("inspector.restore-selection", () => { app.State.SelectSingle(createdCube); app.State.SelectedAsset = AssetRef.None; });

        // ---------------------------------------------------------------- animation clip editor (Animation panel):
        // Unity-style Animation window: temporary .anim asset, Add Property browser, property rows with enable/remove,
        // key editor popup, frame transport / frame field, ruler scrub, box select, group retime, Record, clip settings,
        // Dopesheet/Curves tabs and floating-window interactivity; temp asset removed afterwards.
        AssetRef tempClip = AssetRef.None;
        void DoubleClickKey(string id, string caseName)
        {
            robot.At(2, caseName, () => { if (app.TryGetRect(id, out var r)) app.Input.SetMouse(r.Center); });
            robot.At(2, caseName, () => app.Input.MouseDown(MouseButton.Left));
            robot.At(1, caseName, () => app.Input.MouseUp(MouseButton.Left));
            robot.At(3, caseName, () => app.Input.MouseDown(MouseButton.Left));
            robot.At(1, caseName, () => app.Input.MouseUp(MouseButton.Left));
        }
        robot.Do("animation.clip-create-and-open", () =>
        {
            tempClip = app.Db.CreateAnimationClip("Animation", "UiTempClip");
            app.State.SelectSingle(createdCube); app.State.SelectedAsset = AssetRef.None;
            app.OpenAsset(tempClip);
        });
        robot.Check("animation.panel-opens-with-unity-layout", () => RectExists("anim_sheet") && RectExists("anim_add_track") && RectExists("anim_clip_dropdown")
            && RectExists("anim_preview") && RectExists("anim_record") && RectExists("anim_first_frame") && RectExists("anim_prev_frame")
            && RectExists("anim_next_frame") && RectExists("anim_last_frame") && RectExists("anim_frame") && RectExists("anim_ruler")
            && RectExists("anim_tab_dopesheet") && RectExists("anim_tab_curves"), delay: 6);
        robot.Click("anim_add_track", "animation.add-property-popup-opens", () => app.Paper.HasBackdrop && RectExists("at_search") && RectExists("at_pos"), settle: 4);
        robot.Click("at_search", "animation.add-property-search-focus", () => app.Paper.IsEditing, settle: 3);
        robot.Type("rot");
        robot.Check("animation.add-property-search-filters", () => RectExists("at_rot") && !RectExists("at_pos"), delay: 4);
        robot.Chord(Key.LeftControl, Key.A);
        robot.KeyTap(Key.Backspace);
        robot.Check("animation.add-property-search-clears", () => RectExists("at_pos") && RectExists("at_rot"), delay: 4);
        robot.Click("at_pos", "animation.add-property-creates-track", () => !app.Paper.HasBackdrop && RectExists("trk_row.0") && RectExists("trk_enabled.0") && RectExists("trk_remove.0") && RectExists("key.0.0"), settle: 6);
        DoubleClickKey("key.0.0", "animation.key-double-click-opens-editor");
        robot.Check("animation.key-double-click-opens-editor", () => RectExists("key_time") && RectExists("key_vx") && RectExists("anim_del_key2"), delay: 5);
        robot.Click("key_vx", "animation.key-value-field-edits", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("3.5");
        robot.KeyTap(Key.Enter);
        robot.Check("animation.key-value-commit-updates-preview", () => MathF.Abs(createdCube.Transform.LocalPosition.X - 3.5f) < 0.01f, delay: 12);
        robot.KeyTap(Key.Escape);
        robot.Check("animation.key-popup-escape-closes", () => !app.Paper.HasBackdrop, delay: 3);
        // ruler scrub + frame transport + frame field + preview / play toggles
        robot.Click("anim_ruler", "animation.ruler-scrub-snaps-to-frame", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 0.5f) < 0.02f, settle: 4);
        robot.Click("anim_prev_frame", "animation.previous-frame-steps-back", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 14f / 30f) < 0.02f, settle: 4);
        robot.Click("anim_next_frame", "animation.next-frame-steps-forward", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 0.5f) < 0.02f, settle: 4);
        robot.Click("anim_first_frame", "animation.first-frame-jumps-to-zero", () => app.PaperAnimationPanel.PlayheadTime < 1e-4f, settle: 4);
        robot.Click("anim_last_frame", "animation.last-frame-jumps-to-end", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 1f) < 0.02f, settle: 4);
        robot.Click("anim_ruler", "animation.ruler-scrub-back-to-middle", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 0.5f) < 0.02f, settle: 4);
        robot.Click("anim_frame", "animation.frame-field-edits", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("24");
        robot.KeyTap(Key.Enter);
        robot.Check("animation.frame-field-sets-playhead", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 0.8f) < 0.02f, delay: 5);
        robot.Click("anim_ruler", "animation.ruler-scrub-reset-middle", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 0.5f) < 0.02f, settle: 4);
        robot.Click("anim_preview", "animation.preview-toggle-off", () => !app.PaperAnimationPanel.IsPreviewEnabled, settle: 3);
        robot.Click("anim_preview", "animation.preview-toggle-on", () => app.PaperAnimationPanel.IsPreviewEnabled, settle: 3);
        double playT0 = 0;
        robot.Click("anim_play", "animation.play-button-starts-preview", () => app.PaperAnimationPanel.IsPlayingPreview, settle: 3);
        robot.Do("animation.play-capture-time", () => { playT0 = app.PaperAnimationPanel.PlayheadTime; });
        robot.Wait(12);
        robot.Check("animation.play-advances-playhead", () => app.PaperAnimationPanel.PlayheadTime > playT0 + 0.08f, delay: 2);
        robot.Click("anim_play", "animation.play-button-pauses-preview", () => !app.PaperAnimationPanel.IsPlayingPreview, settle: 3);
        robot.Click("anim_ruler", "animation.ruler-scrub-before-add", () => MathF.Abs(app.PaperAnimationPanel.PlayheadTime - 0.5f) < 0.02f, settle: 4);
        // add key at playhead via row-2 diamond button, box select, then group retime
        robot.Click("anim_add_key", "animation.add-key-at-playhead", () => RectExists("key.0.1") && app.PaperAnimationPanel.SelectedKeyCount == 1, settle: 5);
        robot.DragPoints(
            () => app.TryGetRect("key.0.1", out var r) ? r.Center + new Vector2(20f, 0f) : (Vector2?)null,
            () => app.TryGetRect("key.0.0", out var r) ? r.Center : (Vector2?)null,
            "animation.box-select-selects-keys", () => app.PaperAnimationPanel.SelectedKeyCount == 2 && RectExists("key.0.1"), steps: 8, settle: 6);
        robot.DragPoints(
            () => app.TryGetRect("key.0.1", out var r) ? r.Center : (Vector2?)null,
            () => app.TryGetRect("key.0.1", out var r) ? r.Center + new Vector2(30f, 0f) : (Vector2?)null,
            "animation.group-drag-retimes-selection", () => RectExists("key.0.1") && app.PaperAnimationPanel.SelectedKeyCount == 2, steps: 6, settle: 4);
        robot.Wait(40);
        robot.Check("animation.group-drag-keys-shifted-together", () =>
        {
            var disk = app.Db.LoadClip(tempClip);
            if (disk == null || disk.Tracks.Count == 0) return false;
            var keys = disk.Tracks[0].VectorKeys;
            if (keys.Count != 2) return false;
            float t0 = keys[0].Time, t1 = keys[1].Time, fps = disk.FrameRate;
            return t0 > 0.01f && MathF.Abs((t1 - t0) - 0.5f) < 1e-3f &&
                   MathF.Abs(t0 * fps - MathF.Round(t0 * fps)) < 0.01f && MathF.Abs(t1 * fps - MathF.Round(t1 * fps)) < 0.01f &&
                   MathF.Abs(keys[0].Value.X - 3.5f) < 0.01f;
        }, delay: 3);
        // Record mode: transform edits under the preview target are auto-keyed at the playhead (existing track gets a
        // key at the playhead, a previously un-animated property creates a new track with the old value at frame 0)
        robot.Click("anim_record", "animation.record-toggle-on", () => app.PaperAnimationPanel.IsRecording, settle: 4);
        robot.Do("animation.record-transform-edit", () =>
        {
            createdCube.Transform.LocalPosition = new Vector3(3.5f, 2.25f, 0f);
            createdCube.Transform.LocalRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f);
        });
        robot.Check("animation.record-keys-edit-at-playhead", () =>
        {
            var disk = app.Db.LoadClip(tempClip);
            if (disk == null) return false;
            var pos = disk.Tracks.FirstOrDefault(t => t.Property == AnimProperties.LocalPosition);
            return pos != null && pos.VectorKeys.Any(k => MathF.Abs(k.Time - 0.5f) < 1e-3f && MathF.Abs(k.Value.Y - 2.25f) < 0.01f);
        }, delay: 30);
        robot.Click("anim_record", "animation.record-toggle-off", () => !app.PaperAnimationPanel.IsRecording, settle: 4);
        robot.Wait(40);
        robot.Check("animation.record-creates-new-track", () =>
        {
            var disk = app.Db.LoadClip(tempClip);
            if (disk == null) return false;
            var pos = disk.Tracks.FirstOrDefault(t => t.Property == AnimProperties.LocalPosition);
            var rot = disk.Tracks.FirstOrDefault(t => t.Property == AnimProperties.LocalRotation);
            if (pos == null || rot == null) return false;
            var rk = rot.RotationKeys.FirstOrDefault(k => MathF.Abs(k.Time - 0.5f) < 1e-3f);
            return pos.VectorKeys.Count == 3 && rot.RotationKeys.Count == 2 &&
                   rk != null && MathF.Abs(rk.Value.Y - MathF.Sin(0.5f)) < 0.02f && MathF.Abs(rk.Value.W - MathF.Cos(0.5f)) < 0.02f &&
                   createdCube.Transform.LocalRotation != Quaternion.Identity;
        }, delay: 4);
        // property enable checkbox + remove button
        robot.Click("trk_enabled.1", "animation.property-enable-checkbox-toggles");
        robot.Wait(40);
        robot.Check("animation.property-checkbox-disables-track", () =>
        {
            var info = app.Db.GetMainInfo(tempClip.Guid);
            string json = info != null && File.Exists(info.FullPath) ? File.ReadAllText(info.FullPath) : "";
            var disk = app.Db.LoadClip(tempClip);
            return json.Contains("\"Enabled\": false") && disk != null && disk.Tracks.Count == 2 && !disk.Tracks[1].Enabled;
        }, delay: 3);
        robot.Click("trk_remove.1", "animation.property-remove-button-deletes-track", () => !RectExists("trk_row.1") && RectExists("trk_row.0"), settle: 5);
        // clip dropdown menu -> Clip Settings popup (loop / name / target)
        robot.Click("anim_clip_dropdown", "animation.clip-menu-opens", () => app.Paper.HasBackdrop && RectExists("clipitem.0") && RectExists("clip_settings"), settle: 4);
        robot.Click("clip_settings", "animation.clip-settings-opens", () => RectExists("anim_name") && RectExists("anim_duration") && RectExists("anim_loop") && RectExists("anim_fps") && RectExists("anim_target"), settle: 4);
        robot.Click("anim_loop", "animation.loop-checkbox-toggles");
        robot.Click("anim_name", "animation.clip-name-field-edits", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("UiTempClipRenamed");
        robot.KeyTap(Key.Enter);
        robot.KeyTap(Key.Escape);
        robot.Check("animation.clip-settings-popup-closes", () => !app.Paper.HasBackdrop, delay: 3);
        robot.Wait(40);
        robot.Check("animation.clip-settings-autosave", () =>
        {
            var info = app.Db.GetMainInfo(tempClip.Guid);
            string json = info != null && File.Exists(info.FullPath) ? File.ReadAllText(info.FullPath) : "";
            var disk = app.Db.LoadClip(tempClip);
            return json.Contains("\"Loop\": false") && json.Contains("UiTempClipRenamed") && json.Split("\"Property\"").Length - 1 == 1
                   && disk != null && disk.Tracks.Count == 1 && !disk.Loop && disk.Name == "UiTempClipRenamed";
        }, delay: 4);
        robot.Click("anim_clip_dropdown", "animation.clip-menu-reopens", () => RectExists("clip_settings"), settle: 4);
        robot.Click("clip_settings", "animation.clip-settings-reopens", () => RectExists("anim_target"), settle: 4);
        robot.Click("anim_target", "animation.preview-target-dropdown-opens", () => app.Paper.HasBackdrop && RectExists("anim_target.item.0"), settle: 4);
        robot.Click("anim_target.item.0", "animation.preview-target-dropdown-selects", () => !app.Paper.HasBackdrop, settle: 4);
        // double-click row adds a key; double-click key opens editor; Delete Key button removes it
        robot.At(2, "animation.double-click-row-adds-key", () =>
        {
            if (app.TryGetRect("key.0.1", out var r)) app.Input.SetMouse(new Vector2(r.Center.X + 24f, r.Center.Y));
        });
        robot.At(2, "animation.double-click-row-adds-key", () => app.Input.MouseDown(MouseButton.Left));
        robot.At(1, "animation.double-click-row-adds-key", () => app.Input.MouseUp(MouseButton.Left));
        robot.At(3, "animation.double-click-row-adds-key", () => app.Input.MouseDown(MouseButton.Left));
        robot.At(1, "animation.double-click-row-adds-key", () => app.Input.MouseUp(MouseButton.Left));
        robot.Check("animation.double-click-row-adds-key", () => RectExists("key.0.3") && app.PaperAnimationPanel.SelectedKeyCount == 1, delay: 5);
        DoubleClickKey("key.0.1", "animation.key-popup-opens-for-delete");
        robot.Check("animation.key-popup-opens-for-delete", () => RectExists("key_time") && RectExists("anim_del_key2"), delay: 5);
        robot.Click("anim_del_key2", "animation.key-popup-delete-removes-key", () => !app.Paper.HasBackdrop && !RectExists("key.0.3") && app.PaperAnimationPanel.SelectedKeyCount == 0, settle: 5);
        // bottom tabs: Curves view shows the curve chart, Dopesheet returns to keys
        robot.Click("anim_tab_curves", "animation.curves-tab-shows-curves", () => app.PaperAnimationPanel.IsCurvesView && RectExists("anim_curves") && RectExists("anim_sheet"), settle: 4);
        robot.Click("anim_tab_dopesheet", "animation.dopesheet-tab-restores-keys", () => !app.PaperAnimationPanel.IsCurvesView && RectExists("key.0.0"), settle: 4);
        // ---- floating panel: custom-drawn sheet controls must stay interactive at layer 1 (not just docked at layer 0)
        robot.RightClick("tab.animation", "animation.tab-context-menu-opens", () => app.Paper.HasBackdrop && RectExists("dock.menu.float"), settle: 4);
        robot.Click("dock.menu.float", "animation.panel-floats-in-window", () => RectExists("window.animation") && !RectExists("tab.animation"), settle: 6);
        robot.Click("key.0.0", "animation.floating-key-click-selects", () => app.PaperAnimationPanel.SelectedKeyCount == 1 && app.PaperAnimationPanel.SelectedTrackIndex == 0, settle: 5);
        robot.Click("trk_row.0", "animation.floating-property-row-click-works", () => app.PaperAnimationPanel.SelectedKeyCount == 0, settle: 5);
        robot.ClickOn("anim_ruler", r => new Vector2(r.X + 10f, r.Center.Y), "animation.floating-ruler-scrub-works", () => app.PaperAnimationPanel.PlayheadTime < 0.12f, settle: 4);
        robot.Click("window.animation.dock", "animation.floating-panel-docks-back", () => RectExists("tab.animation") && !RectExists("window.animation"), settle: 6);
        robot.Do("animation.cleanup-temp-clip", () =>
        {
            if (!tempClip.IsEmpty) app.Db.DeleteAsset(tempClip.Guid);
            if (app.State.PaperWorkspace.IsPanelOpen("animation")) app.State.PaperWorkspace.ClosePanel("animation");
            app.State.SelectedAsset = AssetRef.None; app.State.SelectSingle(createdCube);
        });

        // ---------------------------------------------------------------- dropdown popup (opened from a press edge)
        robot.Click("rs_quality", "dropdown.opens-from-press", () => app.Paper.HasBackdrop && RectExists("rs_quality.item.0"), settle: 4);
        robot.Click("rs_quality.item.0", "dropdown.item-selection-applies", () => app.State.RenderSettings.Quality == LinkEngine.Rendering.RenderQualityPreset.Low && !app.Paper.HasBackdrop, settle: 6);
        robot.Click("rs_quality", "dropdown.reopens");
        robot.Click("rs_quality.item.2", "dropdown.preset-restored", () => app.State.RenderSettings.Quality == LinkEngine.Rendering.RenderQualityPreset.High, settle: 6);

        // ---------------------------------------------------------------- menu bar + menu item callback
        robot.Click("menubar.Edit", "menubar.edit-menu-opens", () =>
            app.Paper.HasBackdrop && RectExists("menuitem.0") && RectExists("menuitem.1") && RectExists("menuitem.2") && RectExists("menuitem.6") && RectExists("menuitem.7"), settle: 4);
        robot.Click("menuitem.6", "menubar.select-none-clears-selection", () => app.State.Selection.Count == 0 && !app.Paper.HasBackdrop, settle: 5);

        // Dismissing a popup with an outside click.
        robot.Click("menubar.File", "menubar.file-menu-opens", () => app.Paper.HasBackdrop, settle: 4);
        robot.Click("chrome.menubar", "menubar.outside-click-closes-popup", () => !app.Paper.HasBackdrop, settle: 4);

        // ---------------------------------------------------------------- dock tabs
        robot.Click("tab.game", "dock.game-tab-activates", () => app.State.GameViewActiveTab && RectExists("viewport.game"), settle: 4);
        robot.Click("tab.scene", "dock.scene-tab-activates", () => app.State.SceneViewActiveTab && RectExists("viewport.scene"), settle: 4);

        // ---------------------------------------------------------------- splitter drag
        float beforeW = 0f;
        robot.Do("dock.splitter-drag-resizes-columns", () => { beforeW = Width("dock.leftTop"); });
        robot.DragAnchor("dock.leftTop", r => new Vector2(r.Right + 2f, r.Center.Y), 60f, 0f, "dock.splitter-drag-resizes-columns",
            () => Width("dock.leftTop") > beforeW + 30f);

        // ---------------------------------------------------------------- rendering panel checkbox
        robot.Click("rs_hdr", "checkbox.rendering-hdr-toggles", () => !app.State.RenderSettings.HDR);
        robot.Click("rs_hdr", "checkbox.rendering-hdr-restores", () => app.State.RenderSettings.HDR);
        robot.Click("rs_locallights", "checkbox.local-lights-toggles", () => !app.State.RenderSettings.LocalLights);
        robot.Click("rs_locallights", "checkbox.local-lights-restores", () => app.State.RenderSettings.LocalLights);

        // ---------------------------------------------------------------- hierarchy (Unity-style tree behaviour)
        // Creating the Cube auto-scrolled the tree to the new object (Unity behaviour); wheel back to the top.
        // The model objects contribute their (expanded) bone hierarchies, so the tree is ~50 rows taller than the root list.
        robot.Scroll("hier_list", 8f, 6);
        robot.Check("hierarchy.wheel-scrolls-list-to-top", () => RectExists("hier.row.0") && RectExists("hier.row.1"), delay: 3);
        // rows: [0] Environment, [1] Ground (first child) ... — a click selects that object
        robot.Click("hier.row.1", "hierarchy.row-click-selects", () => Selected() == ground, settle: 4);
        robot.Check("hierarchy.row-selection-has-inspector", () => RectExists("insp_active"));
        // per-row Active checkbox on the right edge toggles the object without changing the selection
        robot.Click("hier_active.1", "hierarchy.active-toggle-deactivates-row", () => !ground.ActiveSelf && Selected() == ground, settle: 4);
        robot.Click("hier_active.1", "hierarchy.active-toggle-reactivates-row", () => ground.ActiveSelf, settle: 4);

        // foldout arrow collapses the row; the next row becomes the following root object. Collapsing the three big
        // groups leaves the short root list the remaining hierarchy cases work on.
        robot.ClickOn("hier.row.0", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.arrow-click-collapses-row");
        // model objects carry their bone hierarchy as real child Transforms (Unity-style): fold both foxes so the
        // remaining root rows match the original short list
        robot.ClickOn("hier.row.1", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.collapse-bone-hierarchy-of-first-model");
        robot.ClickOn("hier.row.2", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.collapse-bone-hierarchy-of-second-model");
        robot.Check("hierarchy.model-objects-have-bone-children", () => foxScout.Children.Count > 0 && foxElder.Children.Count > 0 && foxScout.GetComponent<SkinnedMeshRenderer>()?.Bones.Count > 0);
        robot.Click("hier.row.1", "hierarchy.collapsed-row-shows-next-root", () => Selected() == foxScout, settle: 4);
        robot.ClickOn("hier.row.3", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.arrow-collapses-physics-props");
        robot.Click("hier.row.3", "hierarchy.collapsed-root-list-order", () => Selected() == scene.RootObjects[3], settle: 3);
        robot.ClickOn("hier.row.4", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.arrow-collapses-lighting");
        robot.ClickOn("hier.row.5", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.arrow-collapses-player");
        robot.Click("hier.row.6", "hierarchy.collapsed-list-exposes-main-camera", () => Selected() == mainCam, settle: 3);

        // keyboard: Up/Down walk visible rows, Right expands, Left jumps to parent or collapses
        robot.Click("hier.row.0", "hierarchy.click-selects-root", () => Selected() == env, settle: 3);
        robot.KeyTap(Key.Down);
        robot.Check("hierarchy.down-key-moves-to-next-row", () => Selected() == foxScout, delay: 3);
        robot.KeyTap(Key.Up);
        robot.Check("hierarchy.up-key-moves-to-previous-row", () => Selected() == env, delay: 3);
        robot.KeyTap(Key.Right);
        robot.KeyTap(Key.Down);
        robot.Check("hierarchy.right-key-expands-row", () => Selected() == ground, delay: 3);
        robot.KeyTap(Key.Left);
        robot.Check("hierarchy.left-key-jumps-to-parent", () => Selected() == env, delay: 3);
        robot.KeyTap(Key.Left);
        robot.Click("hier.row.1", "hierarchy.left-key-collapses-row", () => Selected() == foxScout, settle: 4);

        // search filters the tree to matching objects and their ancestors; the clear button restores it
        robot.Click("hier_search", "hierarchy.search-focus", null, settle: 3);
        robot.Type("Ground");
        robot.Check("hierarchy.search-filters-to-matches", () => RectExists("hier.row.1") && !RectExists("hier.row.2"), delay: 4);
        robot.KeyTap(Key.Escape);
        robot.Click("hier_search_clear", "hierarchy.search-clear-button-restores-tree", () => RectExists("hier.row.2"), settle: 4);

        // Unity rename flow: clicking the already-selected row again opens inline rename
        robot.Click("hier.row.1", "hierarchy.click-selects-for-rename", () => Selected() == foxScout, settle: 3);
        robot.Wait(24); // leave the double-click window (> 0.35 s of engine time)
        robot.Click("hier.row.1", "hierarchy.click-again-enters-inline-rename", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("Fox_Alpha");
        robot.KeyTap(Key.Enter);
        robot.Check("hierarchy.inline-rename-commits", () => foxScout.Name == "Fox_Alpha" && !app.Paper.IsEditing, delay: 3);

        // drag & drop: dropping on the top edge of a row inserts before it (reorder siblings at the scene root)
        robot.DragTo("hier.row.2", r => r.Center, "hier.row.1", r => new Vector2(r.X + 70, r.Y + r.H * 0.12f),
            "hierarchy.drag-reorders-siblings", () => scene.RootObjects.IndexOf(foxElder) == scene.RootObjects.IndexOf(foxScout) - 1);
        // dropping on the middle of a row parents the dragged object under it and expands the new parent
        robot.DragTo("hier.row.6", r => r.Center, "hier.row.0", r => r.Center,
            "hierarchy.drop-into-row-reparents", () => mainCam.Parent == env);
        robot.Scroll("hier_list", 8f, 3);
        robot.Click("hier.row.1", "hierarchy.drop-into-row-expands-parent", () => Selected() == ground, settle: 4);

        // drag a child back OUT of its parent: drop it on the top edge of the parent row (insert before the parent)
        robot.Wait(24);
        robot.DragTo("hier.row.1", r => r.Center, "hier.row.0", r => new Vector2(r.X + 70, r.Y + r.H * 0.12f),
            "hierarchy.drag-out-above-parent-moves-to-root", () => ground.Parent == null && scene.RootObjects[0] == ground);
        robot.ClickOn("hier.row.1", r => new Vector2(r.X + 13, r.Center.Y), "hierarchy.collapse-environment-again");
        robot.Click("hier.row.0", "hierarchy.drag-out-row0-is-ground", () => Selected() == ground, settle: 3);
        robot.Click("hier.row.1", "hierarchy.drag-out-row1-is-environment", () => Selected() == env, settle: 3);

        // multi-selection (Ctrl-click) drags as one group into a target row
        robot.Click("hier.row.5", "hierarchy.multi-select-first-row", () => Selected() == lighting, settle: 3);
        robot.CtrlClick("hier.row.6", "hierarchy.multi-select-ctrl-adds-row", () => app.State.Selection.Count == 2 && app.State.Selection.Contains(player));
        robot.CtrlClick("hier.row.7", "hierarchy.multi-select-ctrl-adds-third", () => app.State.Selection.Count == 3 && app.State.Selection.Contains(createdCube));
        robot.Wait(24);
        robot.DragTo("hier.row.6", r => r.Center, "hier.row.0", r => r.Center,
            "hierarchy.multi-select-drag-into-row-parents-group", () => lighting.Parent == ground && player.Parent == ground && createdCube.Parent == ground);
        robot.Check("hierarchy.multi-select-keeps-group-selected", () => app.State.Selection.Count == 3);

        // dropping on the empty area below the rows moves the object to the scene root
        robot.Wait(24);
        robot.DragTo("hier.row.3", r => r.Center, "hier_list", r => new Vector2(r.X + 90, r.Bottom - 14f),
            "hierarchy.drag-to-empty-area-moves-to-root", () => createdCube.Parent == null && scene.RootObjects[^1] == createdCube);

        // ---------------- Unity flow: the "+" / GameObject menus always create at the scene root, even with a selection;
        // creating under a specific object is done from its right-click context menu ("Create ... Child")
        robot.Click("hier.row.1", "hierarchy.select-env-before-root-create", () => Selected() == env, settle: 3);
        robot.Wait(24);
        robot.Click("hier_add", "hierarchy.plus-menu-with-selection-opens", () => app.Paper.HasBackdrop && RectExists("menuitem.1"), settle: 3);
        robot.Click("menuitem.1", "hierarchy.plus-menu-creates-at-root-with-selection", null, settle: 6);
        robot.Do("hierarchy.plus-menu-cube-capture", () => rootCube = Selected());
        robot.Check("hierarchy.plus-menu-creates-at-root-with-selection", () => rootCube != null && rootCube.Parent == null && scene.RootObjects[^1] == rootCube);

        // right-click an object -> "Create Cube Child" parents the new cube under it (parent expands, child is selected)
        robot.Wait(24);
        robot.RightClick("hier.row.1", "hierarchy.context-menu-opens-on-row", () =>
            app.Paper.HasBackdrop && RectExists("menuitem.0") && RectExists("menuitem.1") && RectExists("menuitem.2") && RectExists("menuitem.7"), settle: 4);
        robot.Click("menuitem.7", "hierarchy.context-create-cube-child", null, settle: 6);
        robot.Do("hierarchy.context-cube-capture", () => childCube = Selected());
        robot.Check("hierarchy.context-create-cube-child", () => childCube != null && childCube.Parent == env && env.Children[^1] == childCube && childCube.LocalPosition.Length() < 0.001f);
        robot.Scroll("hier_list", 8f, 3);
        robot.Click("hier.row.2", "hierarchy.context-create-expands-parent", () => Selected() == env.Children[0], settle: 4);

        // right-click an object -> "Create Empty Child"
        robot.Wait(24);
        robot.RightClick("hier.row.2", "hierarchy.context-menu-opens-on-child", () => app.Paper.HasBackdrop && RectExists("menuitem.6"), settle: 4);
        robot.Click("menuitem.6", "hierarchy.context-create-empty-child", null, settle: 6);
        robot.Do("hierarchy.context-empty-capture", () => childEmpty = Selected());
        robot.Check("hierarchy.context-create-empty-child", () => childEmpty != null && childEmpty.Name == "GameObject" && childEmpty.Parent == env.Children[0]);

        // ---------------------------------------------------------------- scene view (Unity-style): click picking,
        // silhouette selection, Move / Rotate / Scale / Transform gizmos, snapping, selected-only actor gizmos
        var glow = scene.FindByName("GlowCube_B");
        var daisLight = scene.FindByName("DaisGlow");
        Vector3 moveStart = default, axisStart = default, scaleStart = default, scalePosStart = default, actorStart = default;
        Quaternion rotStart = default;

        bool SceneCam(out RenderCameraInfo cam, out RectF vp)
        {
            if (app.TryGetRect("viewport.scene", out vp) && vp.W >= 16f && vp.H >= 16f)
            {
                cam = app.State.SceneCamera.ToInfo(vp.W / vp.H);
                return true;
            }
            cam = null; return false;
        }
        Vector2? VpPoint(Vector3 world)
        {
            if (!SceneCam(out var cam, out var vp)) return null;
            return cam.WorldToViewport(world, vp.W, vp.H, out var local, out _) ? new Vector2(vp.X + local.X, vp.Y + local.Y) : (Vector2?)null;
        }
        Vector2? RectCenter(string id) => app.TryGetRect(id, out var r) ? r.Center : (Vector2?)null;
        Vector2? ExtendAxis(string originId, string handleId, float pixels)
        {
            if (!app.TryGetRect(originId, out var o) || !app.TryGetRect(handleId, out var h)) return null;
            var d = h.Center - o.Center; float len = d.Length();
            if (len < 1e-3f) return null;
            return h.Center + d / len * pixels;
        }
        Vector2? RingPoint(Vector3 origin, Vector3 axis, float radiusFactor, float angleDeg)
        {
            if (!SceneCam(out var cam, out var vp)) return null;
            float dist = MathF.Max(0.5f, Vector3.Dot(origin - cam.Position, cam.ForwardWorld));
            float wpp = 2f * dist * MathF.Tan(cam.FieldOfView * 0.5f * MathUtil.Deg2Rad) / MathF.Max(1f, vp.H);
            float r = wpp * 86f * radiusFactor;
            var helper = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            var u = Vector3.Normalize(Vector3.Cross(axis, helper)); var v = Vector3.Cross(axis, u);
            float a = angleDeg * MathUtil.Deg2Rad;
            var p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r;
            return cam.WorldToViewport(p, vp.W, vp.H, out var local, out _) ? new Vector2(vp.X + local.X, vp.Y + local.Y) : (Vector2?)null;
        }
        float AngleBetweenDeg(Quaternion a, Quaternion b)
        {
            float d = MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)));
            return 2f * MathF.Acos(Math.Clamp(d, 0f, 1f)) * MathUtil.Rad2Deg;
        }
        // a point in the open sky band above the horizon, away from overlays (floating palette / Statistics) and actor icons
        Vector2? EmptySkyPoint()
        {
            if (!SceneCam(out _, out var vp)) return null;
            var blockers = new List<RectF>();
            if (app.TryGetRect("sc_stats", out var stRect)) blockers.Add(stRect);
            if (app.TryGetRect("scene.hud.axes", out var axesHud)) blockers.Add(axesHud);
            var icons = new List<Vector2>();
            foreach (var go in app.State.Scene.AllObjects())
            {
                if (!go.ActiveInHierarchy) continue;
                if (go.GetComponent<Camera>() == null && go.GetComponent<Light>() == null) continue;
                var sp = VpPoint(go.Transform.Position);
                if (sp != null) icons.Add(sp.Value);
            }
            // the horizon sits at ~11% from the top in the default view, so 3.5..7.5% is open sky
            for (int iy = 0; iy < 3; iy++)
                for (int ix = 0; ix < 16; ix++)
                {
                    var p = new Vector2(vp.X + vp.W * (0.04f + ix * 0.06f), vp.Y + vp.H * (0.035f + iy * 0.02f));
                    bool ok = true;
                    foreach (var b in blockers) if (p.X >= b.X - 6 && p.X <= b.Right + 6 && p.Y >= b.Y - 6 && p.Y <= b.Bottom + 6) { ok = false; break; }
                    if (!ok) continue;
                    foreach (var q in icons) if (Vector2.Distance(p, q) < 30f) { ok = false; break; }
                    if (ok) return p;
                }
            return null;
        }

        // frame the target with an empty selection: actor icons stay visible, but no gizmo / range / collider is drawn
        robot.Do("scene.focus-target-clear-selection", () =>
        {
            app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None;
            app.State.FocusObjectRequested?.Invoke(glow);
        });
        robot.Check("scene.actor-icons-visible-without-selection", () =>
            RectExists("scene.icon.light.DaisGlow") && RectExists("scene.icon.light.WarmLamp_NW") &&
            !RectExists("gizmo.light.DaisGlow") && !RectExists("gizmo.camera.Main Camera") &&
            !RectExists("gizmo.collider.GlowCube_B") && !RectExists("gizmo.origin") && !RectExists("gizmo.move.X"), delay: 4);

        // left click on the mesh picks it (Unity-style) and reveals its Move gizmo + selected-only collider wireframe
        robot.ClickAt(() => VpPoint(glow.Transform.Position), "scene.click-mesh-selects-object",
            () => Selected() == glow && RectExists("gizmo.origin") && RectExists("gizmo.move.X") && RectExists("gizmo.move.Y") && RectExists("gizmo.move.Z") &&
                  RectExists("gizmo.collider.GlowCube_B") && !RectExists("gizmo.light.DaisGlow") && !RectExists("gizmo.camera.Main Camera"), settle: 5);

        // clicking the empty sky clears the selection and removes the gizmo + collider wireframe
        robot.ClickAt(EmptySkyPoint, "scene.click-empty-space-clears-selection", () => app.State.Selection.Count == 0 && !RectExists("gizmo.origin") && !RectExists("gizmo.collider.GlowCube_B"), settle: 5);

        // click the mesh again for the gizmo cases
        robot.ClickAt(() => VpPoint(glow.Transform.Position), "scene.click-mesh-reselects-object", () => Selected() == glow, settle: 4);

        // tool buttons: View shows none, Rotate only rings, Scale only scale handles, Transform combines all
        robot.Click("sc_tool_View", "scene.view-tool-hides-gizmo",
            () => app.State.Tool == TransformTool.View && !RectExists("gizmo.origin") && !RectExists("gizmo.move.X") && !RectExists("gizmo.ring.X") && !RectExists("gizmo.scale.X"), settle: 4);
        robot.Click("sc_tool_Rotate", "scene.rotate-tool-shows-rings-only",
            () => app.State.Tool == TransformTool.Rotate && RectExists("gizmo.origin") && RectExists("gizmo.ring.X") && RectExists("gizmo.ring.Y") && RectExists("gizmo.ring.Z") && RectExists("gizmo.ring.view") && !RectExists("gizmo.move.X") && !RectExists("gizmo.scale.X"), settle: 4);
        robot.Click("sc_tool_Scale", "scene.scale-tool-shows-scale-handles-only",
            () => app.State.Tool == TransformTool.Scale && RectExists("gizmo.scale.X") && RectExists("gizmo.scale.Y") && RectExists("gizmo.scale.Z") && RectExists("gizmo.scale.center") && !RectExists("gizmo.move.X") && !RectExists("gizmo.ring.X"), settle: 4);
        robot.Click("sc_tool_Transform", "scene.transform-tool-shows-combined-gizmo",
            () => app.State.Tool == TransformTool.Transform && RectExists("gizmo.origin") && RectExists("gizmo.move.X") && RectExists("gizmo.move.Y") && RectExists("gizmo.move.Z") &&
                  RectExists("gizmo.ring.X") && RectExists("gizmo.ring.Y") && RectExists("gizmo.ring.Z") && RectExists("gizmo.ring.view") &&
                  RectExists("gizmo.scale.X") && RectExists("gizmo.scale.Y") && RectExists("gizmo.scale.Z") && RectExists("gizmo.scale.center"), settle: 4);

        // Unity hotkeys while hovering the viewport: W Move / E Rotate / R Scale / Y Transform
        robot.Do("scene.hover-viewport-for-hotkeys", () => { if (app.TryGetRect("viewport.scene", out var vp)) app.Input.SetMouse(new Vector2(vp.X + vp.W * 0.5f, vp.Y + vp.H * 0.72f)); });
        robot.KeyTap(Key.E);
        robot.Check("scene.hotkey-e-selects-rotate", () => app.State.Tool == TransformTool.Rotate, delay: 3);
        robot.KeyTap(Key.R);
        robot.Check("scene.hotkey-r-selects-scale", () => app.State.Tool == TransformTool.Scale, delay: 3);
        robot.KeyTap(Key.Y);
        robot.Check("scene.hotkey-y-selects-transform", () => app.State.Tool == TransformTool.Transform, delay: 3);
        robot.KeyTap(Key.W);
        robot.Check("scene.hotkey-w-selects-move", () => app.State.Tool == TransformTool.Move, delay: 3);

        // Move tool: dragging the X arrow translates along world X only (refocus keeps the handle inside the viewport)
        robot.Do("scene.move-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.move-record-start", () => moveStart = glow.Transform.Position);
        robot.DragPoints(() => RectCenter("gizmo.move.X"), () => ExtendAxis("gizmo.origin", "gizmo.move.X", 110f),
            "scene.move-gizmo-drag-translates-along-x",
            () => { var p = glow.Transform.Position; return p.X > moveStart.X + 0.05f && MathF.Abs(p.Y - moveStart.Y) < 1e-3f && MathF.Abs(p.Z - moveStart.Z) < 1e-3f; },
            steps: 8, settle: 5);

        // Snap toggle (0.25 m for move): the same drag now lands on a multiple of MoveSnap
        robot.Click("sc_snap", "scene.snap-toggle-enables-move-snap", () => app.State.SnapEnabled, settle: 3);
        robot.Do("scene.snap-move-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.snap-move-record-start", () => moveStart = glow.Transform.Position);
        robot.DragPoints(() => RectCenter("gizmo.move.X"), () => ExtendAxis("gizmo.origin", "gizmo.move.X", 120f),
            "scene.move-gizmo-snap-quantizes-to-0.25",
            () => { float d = glow.Transform.Position.X - moveStart.X; return MathF.Abs(d) > 0.01f && MathF.Abs(d - MathF.Round(d / 0.25f) * 0.25f) < 1e-3f && MathF.Abs(glow.Transform.Position.Y - moveStart.Y) < 1e-3f && MathF.Abs(glow.Transform.Position.Z - moveStart.Z) < 1e-3f; },
            steps: 8, settle: 5);
        robot.Click("sc_snap", "scene.snap-toggle-off-for-rotate", () => !app.State.SnapEnabled, settle: 3);

        // Rotate tool: dragging the Y ring from 30 deg to 95 deg rotates the object by ~65 deg about Y
        robot.Click("sc_tool_Rotate", "scene.rotate-tool-selects-for-drag", () => app.State.Tool == TransformTool.Rotate, settle: 3);
        robot.Do("scene.rotate-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.rotate-record-start", () => rotStart = glow.Transform.Rotation);
        robot.DragPoints(() => RingPoint(glow.Transform.Position, Vector3.UnitY, 1f, 30f), () => RingPoint(glow.Transform.Position, Vector3.UnitY, 1f, 95f),
            "scene.rotate-gizmo-drag-rotates-about-y",
            () => MathF.Abs(AngleBetweenDeg(rotStart, glow.Transform.Rotation) - 65f) < 2.5f,
            steps: 10, settle: 5);

        // Rotate snapping (15 deg): 30 -> 100 deg (raw 70) snaps to 75 deg
        robot.Click("sc_snap", "scene.snap-toggle-enables-rotate-snap", () => app.State.SnapEnabled, settle: 3);
        robot.Do("scene.snap-rotate-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.snap-rotate-record-start", () => rotStart = glow.Transform.Rotation);
        robot.DragPoints(() => RingPoint(glow.Transform.Position, Vector3.UnitY, 1f, 30f), () => RingPoint(glow.Transform.Position, Vector3.UnitY, 1f, 100f),
            "scene.rotate-gizmo-snap-quantizes-to-15deg",
            () => MathF.Abs(AngleBetweenDeg(rotStart, glow.Transform.Rotation) - 75f) < 0.75f,
            steps: 10, settle: 5);
        robot.Click("sc_snap", "scene.snap-toggle-off-for-scale", () => !app.State.SnapEnabled, settle: 3);

        // Local space: after two Y rotations the local X arrow no longer matches world X; a Local drag follows the object's own Right axis
        robot.Click("sc_space", "scene.local-space-toggle-on-for-local-drag", () => app.State.LocalSpace, settle: 3);
        robot.Click("sc_tool_Move", "scene.move-tool-selects-for-local-drag", () => app.State.Tool == TransformTool.Move, settle: 3);
        robot.Do("scene.local-move-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.local-move-record-start", () => { moveStart = glow.Transform.Position; axisStart = glow.Transform.Right; });
        robot.DragPoints(() => RectCenter("gizmo.move.X"), () => ExtendAxis("gizmo.origin", "gizmo.move.X", 90f),
            "scene.local-move-drag-follows-object-axis",
            () => { var delta = glow.Transform.Position - moveStart; float len = delta.Length(); if (len < 0.05f || MathF.Abs(axisStart.X) > 0.95f) return false; return Vector3.Dot(delta / len, axisStart) > 0.995f; },
            steps: 8, settle: 5);
        robot.Click("sc_space", "scene.local-space-toggle-off-restores-global", () => !app.State.LocalSpace, settle: 3);

        // Scale tool: dragging the X cube scales local X only
        robot.Click("sc_tool_Scale", "scene.scale-tool-selects-for-drag", () => app.State.Tool == TransformTool.Scale, settle: 3);
        robot.Do("scene.scale-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.scale-record-start", () => scaleStart = glow.Transform.LocalScale);
        robot.DragPoints(() => RectCenter("gizmo.scale.X"), () => ExtendAxis("gizmo.origin", "gizmo.scale.X", 50f),
            "scene.scale-gizmo-drag-scales-x-axis",
            () => { var s = glow.Transform.LocalScale; return s.X > scaleStart.X * 1.1f && MathF.Abs(s.Y - scaleStart.Y) < 1e-3f && MathF.Abs(s.Z - scaleStart.Z) < 1e-3f; },
            steps: 8, settle: 5);

        // Transform tool: the centre square is the uniform-scale handle (takes priority over the axis shafts that also start there)
        robot.Click("sc_tool_Transform", "scene.transform-tool-selects-for-uniform-scale", () => app.State.Tool == TransformTool.Transform, settle: 3);
        robot.Do("scene.uniform-scale-refocus", () => app.State.FocusObjectRequested?.Invoke(glow));
        robot.Do("scene.uniform-scale-record-start", () => { scaleStart = glow.Transform.LocalScale; scalePosStart = glow.Transform.Position; });
        robot.DragPoints(() => RectCenter("gizmo.scale.center"), () =>
            {
                var c = RectCenter("gizmo.scale.center");
                return c == null ? (Vector2?)null : c.Value + new Vector2(10f, -7f);
            },
            "scene.transform-center-drag-uniform-scales",
            () => { var s = glow.Transform.LocalScale; float fx = s.X / scaleStart.X, fy = s.Y / scaleStart.Y, fz = s.Z / scaleStart.Z; return fx > 1.2f && MathF.Abs(fy - fx) < 1e-3f && MathF.Abs(fz - fx) < 1e-3f && (glow.Transform.Position - scalePosStart).Length() < 1e-3f; },
            steps: 8, settle: 5);

        // actor icons stay visible even when unselected; ranges / frustums only appear once the actor is selected
        robot.Do("scene.focus-light-clear-selection", () => { app.State.ClearSelection(); app.State.FocusObjectRequested?.Invoke(daisLight); });
        robot.Check("scene.unselected-light-icon-visible-without-range", () =>
            VpPoint(daisLight.Transform.Position) is Vector2 lp && app.TryGetRect("viewport.scene", out var lvp) && lvp.Contains(lp) &&
            RectExists("scene.icon.light.DaisGlow") && !RectExists("gizmo.light.DaisGlow"), delay: 4);
        robot.ClickAt(() => VpPoint(daisLight.Transform.Position), "scene.click-light-icon-selects-light",
            () => Selected() == daisLight && RectExists("scene.icon.light.DaisGlow") && RectExists("gizmo.light.DaisGlow") && RectExists("gizmo.origin") &&
                  !RectExists("gizmo.camera.Main Camera") && !RectExists("gizmo.light.Sun"), settle: 5);

        // a selected light is editable in the Scene: its Move gizmo translates the light (Light.Position follows Transform)
        robot.Click("sc_tool_Move", "scene.move-tool-selects-for-light-edit", () => app.State.Tool == TransformTool.Move, settle: 3);
        robot.Do("scene.light-edit-refocus", () => app.State.FocusObjectRequested?.Invoke(daisLight));
        robot.Do("scene.light-edit-record-start", () => actorStart = daisLight.Transform.Position);
        robot.DragPoints(() => RectCenter("gizmo.move.X"), () => ExtendAxis("gizmo.origin", "gizmo.move.X", 80f),
            "scene.light-gizmo-drag-edits-light-position",
            () => { var p = daisLight.Transform.Position; return p.X > actorStart.X + 0.1f && MathF.Abs(p.Y - actorStart.Y) < 1e-3f && MathF.Abs(p.Z - actorStart.Z) < 1e-3f && (daisLight.Position - p).Length() < 1e-4f; },
            steps: 8, settle: 5);

        robot.Do("scene.focus-camera-clear-selection", () => { app.State.ClearSelection(); app.State.FocusObjectRequested?.Invoke(mainCam); });
        robot.Check("scene.unselected-camera-icon-visible-without-frustum", () =>
            VpPoint(mainCam.Transform.Position) is Vector2 cp && app.TryGetRect("viewport.scene", out var cvp) && cvp.Contains(cp) &&
            RectExists("scene.icon.camera.Main Camera") && !RectExists("gizmo.camera.Main Camera"), delay: 4);
        robot.ClickAt(() => VpPoint(mainCam.Transform.Position), "scene.click-camera-icon-selects-camera",
            () => Selected() == mainCam && RectExists("scene.icon.camera.Main Camera") && RectExists("gizmo.camera.Main Camera") && RectExists("gizmo.origin") &&
                  !RectExists("gizmo.light.DaisGlow"), settle: 5);

        // a selected camera is editable in the Scene as well
        robot.Do("scene.camera-edit-refocus", () => app.State.FocusObjectRequested?.Invoke(mainCam));
        robot.Do("scene.camera-edit-record-start", () => actorStart = mainCam.Transform.Position);
        robot.DragPoints(() => RectCenter("gizmo.move.X"), () => ExtendAxis("gizmo.origin", "gizmo.move.X", 70f),
            "scene.camera-gizmo-drag-edits-camera-position",
            () => { var p = mainCam.Transform.Position; return p.X > actorStart.X + 0.1f && MathF.Abs(p.Y - actorStart.Y) < 1e-3f && MathF.Abs(p.Z - actorStart.Z) < 1e-3f; },
            steps: 8, settle: 5);

        // Unity-style Scene panel: docked toolbar row above the viewport (never floating inside the scene) + in-viewport HUD
        robot.Check("scene.toolbar-docked-above-viewport", () =>
            app.TryGetRect("dock.center.content", out var dc) && app.TryGetRect("sc_toolbar", out var bar) && app.TryGetRect("viewport.scene", out var vp) &&
            MathF.Abs(bar.X - dc.X) <= 1.5f && MathF.Abs(bar.W - dc.W) <= 1.5f && MathF.Abs(bar.Y - dc.Y) <= 1.5f && bar.H >= 30f &&
            MathF.Abs(vp.Y - bar.Bottom) <= 1.5f && MathF.Abs(vp.Bottom - dc.Bottom) <= 1.5f && !RectExists("sc_toolbar.grip"), delay: 2);
        robot.Check("scene.toolbar-has-all-scene-controls", () =>
        {
            if (!app.TryGetRect("sc_toolbar", out var bar)) return false;
            foreach (var id in new[] { "sc_tool_View", "sc_tool_Move", "sc_tool_Rotate", "sc_tool_Scale", "sc_tool_Transform", "sc_space", "sc_snap", "sc_snap_settings", "sc_gizmos", "sc_grid", "sc_tiles", "sc_stats_toggle", "scene.cam_info" })
                if (!app.TryGetRect(id, out var r) || !bar.Contains(r.Center)) return false;
            return true;
        }, delay: 2);
        robot.Check("scene.toolbar-controls-laid-out-left-to-right", () =>
        {
            if (!app.TryGetRect("sc_toolbar", out var bar) || !app.TryGetRect("sc_stats_toggle", out var statsBtn) || !app.TryGetRect("scene.cam_info", out var camInfo)) return false;
            var ids = new[] { "sc_tool_View", "sc_tool_Move", "sc_tool_Rotate", "sc_tool_Scale", "sc_tool_Transform", "sc_space", "sc_snap", "sc_snap_settings", "sc_gizmos", "sc_grid", "sc_tiles" };
            float prev = float.NegativeInfinity;
            foreach (var id in ids)
            {
                if (!app.TryGetRect(id, out var r) || r.X < prev) return false;
                prev = r.X;
            }
            return prev < camInfo.X && camInfo.Right <= statsBtn.X && statsBtn.Right <= bar.Right - 4f &&
                   MathF.Abs(statsBtn.Center.Y - bar.Center.Y) < 1.5f && MathF.Abs(camInfo.Center.Y - bar.Center.Y) < 1.5f;
        }, delay: 2);
        // camera info (FOV / position) lives inside the toolbar row, just left of the Stats toggle (not floating over the viewport)
        robot.Check("scene.toolbar-camera-info-in-toolbar", () =>
            app.TryGetRect("sc_toolbar", out var bar) && app.TryGetRect("scene.cam_info", out var camInfo) && app.TryGetRect("sc_stats_toggle", out var statsBtn) &&
            app.TryGetRect("viewport.scene", out var vp) && bar.Contains(camInfo.Center) && camInfo.Right <= statsBtn.X + 0.5f &&
            MathF.Abs(camInfo.Center.Y - bar.Center.Y) < 1.5f && camInfo.W > 70f && !RectExists("scene.hud.cam") && !vp.Contains(camInfo.Center), delay: 2);
        // HUD inside the viewport: orientation gizmo top-right, Statistics panel on the far left
        robot.Check("scene.hud-orientation-gizmo-at-top", () =>
            app.TryGetRect("viewport.scene", out var vp) && app.TryGetRect("scene.hud.axes", out var axesHud) &&
            axesHud.Center.Y < vp.Y + vp.H * 0.3f && axesHud.Right > vp.Right - 100f && vp.Contains(axesHud.Center), delay: 2);
        robot.Check("scene.stats-overlay-aligned-far-left", () =>
            app.TryGetRect("viewport.scene", out var vp) && app.TryGetRect("sc_stats", out var statsHud) && app.TryGetRect("scene.hud.axes", out var axesHud) &&
            MathF.Abs(statsHud.X - (vp.X + 12f)) <= 1.5f && MathF.Abs(statsHud.Y - (vp.Y + 12f)) <= 1.5f &&
            statsHud.Center.X < vp.X + vp.W * 0.5f && statsHud.Right < axesHud.X && vp.Contains(statsHud.Center), delay: 2);
        robot.Check("scene.stats-overlay-default-on-inside-viewport", () =>
            app.TryGetRect("viewport.scene", out var vp) && app.TryGetRect("sc_stats", out var stats) && vp.Contains(stats.Center) && stats.W < 300f, delay: 2);
        robot.Click("sc_stats_toggle", "scene.stats-toggle-hides-overlay", () => !RectExists("sc_stats") && app.State.SceneViewActiveTab, settle: 4);
        robot.Click("sc_stats_toggle", "scene.stats-toggle-shows-overlay", () => RectExists("sc_stats"), settle: 4);
        robot.Do("scene.reset-tool-state", () => { app.State.Tool = TransformTool.Move; app.State.SnapEnabled = false; app.State.LocalSpace = false; });

        // ---------------------------------------------------------------- snap increment read-out + settings popup (toolbar)
        robot.Check("scene.snap-settings-readout-visible", () =>
        {
            if (!app.TryGetRect("sc_snap_settings", out var sr) || !app.TryGetRect("sc_toolbar", out var tbar) || !app.TryGetRect("sc_snap", out var snapBtn)) return false;
            return tbar.Contains(sr.Center) && sr.X >= snapBtn.Right - 0.5f && MathF.Abs(sr.Center.Y - tbar.Center.Y) < 1.5f && sr.W >= 80f &&
                   MathF.Abs(app.State.MoveSnap - 0.25f) < 1e-4f && MathF.Abs(app.State.RotateSnap - 15f) < 1e-4f && MathF.Abs(app.State.ScaleSnap - 0.1f) < 1e-4f;
        }, delay: 2);
        robot.Click("sc_snap_settings", "scene.snap-settings-click-opens-popup", () =>
            app.Paper.HasBackdrop && app.TryGetRect("popup.root", out var pr) &&
            app.TryGetRect("snap_move", out var sm) && pr.Contains(sm.Center) &&
            app.TryGetRect("snap_rotate", out var sro) && pr.Contains(sro.Center) &&
            app.TryGetRect("snap_scale", out var ssc) && pr.Contains(ssc.Center), settle: 4);
        robot.Click("snap_move", "scene.snap-move-field-click-enters-edit", () => app.Paper.IsEditing && app.Paper.HasBackdrop, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("0.35");
        robot.KeyTap(Key.Enter);
        robot.Check("scene.snap-move-field-commits-new-increment", () => !app.Paper.IsEditing && MathF.Abs(app.State.MoveSnap - 0.35f) < 1e-4f && app.Paper.HasBackdrop, delay: 4);
        robot.Click("sc_tool_Move", "scene.snap-settings-popup-closes-on-outside-click", () => !app.Paper.HasBackdrop && app.State.Tool == TransformTool.Move, settle: 4);

        // the edited increment is what the Move gizmo now snaps to (0.35 m instead of 0.25 m)
        robot.Click("sc_snap", "scene.snap-custom-toggle-on", () => app.State.SnapEnabled, settle: 3);
        robot.Do("scene.snap-custom-refocus", () => { app.State.ClearSelection(); app.State.Selection.Add(glow); app.State.FocusObjectRequested?.Invoke(glow); });
        robot.Do("scene.snap-custom-record-start", () => moveStart = glow.Transform.Position);
        robot.DragPoints(() => RectCenter("gizmo.move.X"), () => ExtendAxis("gizmo.origin", "gizmo.move.X", 120f),
            "scene.snap-move-uses-edited-0.35-increment",
            () => { float d = glow.Transform.Position.X - moveStart.X; return MathF.Abs(d) > 0.01f && MathF.Abs(d - MathF.Round(d / 0.35f) * 0.35f) < 2e-3f && MathF.Abs(d - MathF.Round(d / 0.25f) * 0.25f) > 2e-3f && MathF.Abs(glow.Transform.Position.Y - moveStart.Y) < 1e-3f && MathF.Abs(glow.Transform.Position.Z - moveStart.Z) < 1e-3f; },
            steps: 8, settle: 5);
        robot.Click("sc_snap", "scene.snap-custom-toggle-off", () => !app.State.SnapEnabled, settle: 3);

        // restore the default increment through the same popup
        robot.Click("sc_snap_settings", "scene.snap-settings-reopen-popup", () => app.Paper.HasBackdrop && RectExists("snap_move"), settle: 4);
        robot.Click("snap_move", "scene.snap-move-field-reedit", () => app.Paper.IsEditing, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("0.25");
        robot.KeyTap(Key.Enter);
        robot.Check("scene.snap-move-field-restores-default", () => !app.Paper.IsEditing && MathF.Abs(app.State.MoveSnap - 0.25f) < 1e-4f, delay: 4);
        robot.Click("sc_tool_Move", "scene.snap-settings-popup-closed", () => !app.Paper.HasBackdrop, settle: 4);

        // ---------------------------------------------------------------- tooltips (hover delay, framework-wide)
        robot.Do("tooltip.park-pointer-over-move-tool", () => { if (app.TryGetRect("sc_tool_Move", out var mr)) app.Input.SetMouse(mr.Center); });
        robot.Check("tooltip.not-shown-before-delay", () => !RectExists("tooltip") && app.Paper.TooltipText.Length == 0, delay: 4);
        robot.Check("tooltip.shown-after-hover-delay", () =>
            RectExists("tooltip") && app.TryGetRect("tooltip", out var tr) && tr.W > 24f && tr.H > 12f &&
            app.Paper.TooltipText.Contains("Move tool"), delay: 28);
        robot.Do("tooltip.move-away-from-controls", () => { if (app.TryGetRect("viewport.scene", out var tvp)) app.Input.SetMouse(new Vector2(tvp.X + tvp.W * 0.45f, tvp.Y + tvp.H * 0.78f)); });
        robot.Check("tooltip.hides-when-pointer-leaves", () => !RectExists("tooltip") && app.Paper.TooltipText.Length == 0, delay: 4);
        robot.Do("tooltip.park-pointer-over-snap-settings", () => { if (app.TryGetRect("sc_snap_settings", out var sr)) app.Input.SetMouse(sr.Center); });
        robot.Check("tooltip.snap-settings-shows-current-increments", () => RectExists("tooltip") && app.Paper.TooltipText.Contains("Snap increments") && app.Paper.TooltipText.Contains("0.25"), delay: 28);
        robot.Do("tooltip.park-pointer-over-camera-info", () => { if (app.TryGetRect("scene.cam_info", out var cr)) app.Input.SetMouse(cr.Center); });
        robot.Check("tooltip.camera-info-shows-camera-help", () => RectExists("tooltip") && app.Paper.TooltipText.Contains("Scene camera"), delay: 28);
        robot.Do("tooltip.park-pointer-over-stats-button", () => { if (app.TryGetRect("sc_stats_toggle", out var br)) app.Input.SetMouse(br.Center); });
        robot.Check("tooltip.button-shows-stats-description", () => RectExists("tooltip") && app.Paper.TooltipText.Contains("Statistics panel"), delay: 28);
        robot.Do("tooltip.park-pointer-away", () => { if (app.TryGetRect("viewport.scene", out var tvp)) app.Input.SetMouse(new Vector2(tvp.X + tvp.W * 0.45f, tvp.Y + tvp.H * 0.78f)); });

        // ---------------------------------------------------------------- Scene multi-selection: Ctrl+click adds objects to the selection
        robot.Do("scene.multi-select-setup", () =>
        {
            app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None;
            rootCube.Transform.Position = new Vector3(-1f, 20f, 2f);
            createdCube.Transform.Position = new Vector3(1f, 20f, 2f);
            app.State.SceneCamera.LookAt(new Vector3(0f, 20f, 8f), new Vector3(0f, 20f, 0f));
        });
        robot.Wait(2);
        const string msCase = "scene.ctrl-click-multi-select";
        robot.At(2, msCase, () => { if (VpPoint(new Vector3(-1f, 20f, 2f)) is Vector2 p) app.Input.SetMouse(p); });
        robot.At(2, msCase, () => app.Input.MouseDown(MouseButton.Left));
        robot.At(2, msCase, () => app.Input.MouseUp(MouseButton.Left));
        robot.At(2, msCase, () => { if (VpPoint(new Vector3(1f, 20f, 2f)) is Vector2 p) app.Input.SetMouse(p); });
        robot.At(2, msCase, () => app.Input.KeyDown(Key.LeftControl));
        robot.At(1, msCase, () => app.Input.MouseDown(MouseButton.Left));
        robot.At(2, msCase, () => app.Input.MouseUp(MouseButton.Left));
        robot.At(2, msCase, () => app.Input.KeyUp(Key.LeftControl));
        robot.Check("scene.ctrl-click-multi-select", () =>
        {
            var vp = app.State;
            return vp.Selection.Count == 2 && vp.Selection.Contains(rootCube) && vp.Selection.Contains(createdCube);
        }, delay: 5);

        // ---------------------------------------------------------------- clipboard: Copy / Cut / Paste / Duplicate / Delete / Select All (multi-selection)
        int rootsBefore = 0, rootsBeforeDup = 0;
        GameObject pasteRenamed = null, pasteCube = null, childPaste = null;
        void MouseOverHierarchy()
        {
            if (app.TryGetRect("hier_list", out var hl)) app.Input.SetMouse(hl.Center);
        }
        robot.Do("clipboard.setup-multi-selection", () =>
        {
            app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None;
            app.State.Selection.Add(rootCube); app.State.Selection.Add(createdCube);
            MouseOverHierarchy();
            rootsBefore = scene.RootObjects.Count;
        });
        robot.Chord(Key.LeftControl, Key.C);
        robot.Check("clipboard.copy-multiple-objects", () => app.ClipboardObjectCount == 2 && app.State.StatusMessage.Contains("Copied 2"), delay: 4);

        robot.Chord(Key.LeftControl, Key.V);
        robot.Do("clipboard.capture-pasted-multi", () =>
        {
            pasteRenamed = app.State.Selection.FirstOrDefault(x => x.Name == "Renamed");
            pasteCube = app.State.Selection.FirstOrDefault(x => x.Name == "Cube");
        });
        robot.Check("clipboard.paste-multiple-objects-at-root", () =>
            app.State.Selection.Count == 2 && scene.RootObjects.Count == rootsBefore + 2 &&
            pasteRenamed != null && pasteCube != null && pasteRenamed != createdCube && pasteCube != rootCube &&
            scene.RootObjects.Contains(pasteRenamed) && scene.RootObjects.Contains(pasteCube) &&
            (pasteRenamed.Position - createdCube.Position).Length() < 1e-4f && (pasteCube.Position - rootCube.Position).Length() < 1e-4f &&
            pasteCube.GetComponent<LinkEngine.Scene.MeshFilter>() != null && app.State.StatusMessage.Contains("Pasted 2"), delay: 4);

        robot.Chord(Key.LeftControl, Key.X);
        robot.Check("clipboard.cut-multiple-objects-removes-originals", () =>
            app.State.Selection.Count == 0 && scene.RootObjects.Count == rootsBefore && app.ClipboardObjectCount == 2 && app.State.StatusMessage.Contains("Cut 2"), delay: 4);

        robot.Chord(Key.LeftControl, Key.V);
        robot.Check("clipboard.paste-after-cut-restores-objects", () => app.State.Selection.Count == 2 && scene.RootObjects.Count == rootsBefore + 2, delay: 4);
        robot.KeyTap(Key.Delete);
        robot.Check("clipboard.delete-key-removes-multi-selection", () => app.State.Selection.Count == 0 && scene.RootObjects.Count == rootsBefore, delay: 4);

        // copy a single object, select a parent, paste -> pasted object becomes a child of the selected object
        robot.Do("clipboard.setup-single-copy", () =>
        {
            app.State.ClearSelection(); app.State.Selection.Add(rootCube); app.State.SelectedAsset = AssetRef.None; MouseOverHierarchy();
        });
        robot.Chord(Key.LeftControl, Key.C);
        robot.Check("clipboard.copy-single-object", () => app.ClipboardObjectCount == 1, delay: 4);
        robot.Do("clipboard.select-parent-for-paste", () =>
        {
            app.State.SelectSingle(env); app.State.SelectedAsset = AssetRef.None; MouseOverHierarchy();
        });
        robot.Chord(Key.LeftControl, Key.V);
        robot.Do("clipboard.capture-child-paste", () => childPaste = app.State.SelectedObject);
        robot.Check("clipboard.paste-under-single-selection-creates-child", () =>
            childPaste != null && childPaste != rootCube && childPaste.Parent == env && env.Children.Contains(childPaste) &&
            childPaste.Name == rootCube.Name && app.State.Selection.Count == 1 && app.State.StatusMessage.Contains("under"), delay: 5);
        robot.KeyTap(Key.Delete);
        robot.Check("clipboard.delete-pasted-child", () => childPaste != null && !env.Children.Contains(childPaste) && app.State.Selection.Count == 0, delay: 4);

        // multi-selection Duplicate (Ctrl+D) duplicates all selected objects
        robot.Do("clipboard.setup-duplicate-multi", () =>
        {
            app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None;
            app.State.Selection.Add(rootCube); app.State.Selection.Add(createdCube); MouseOverHierarchy();
            rootsBeforeDup = scene.RootObjects.Count;
        });
        robot.Chord(Key.LeftControl, Key.D);
        robot.Check("clipboard.duplicate-multiple-objects", () =>
            app.State.Selection.Count == 2 && scene.RootObjects.Count == rootsBeforeDup + 2 &&
            app.State.Selection.All(x => x.Name.EndsWith(" (1)")), delay: 4);
        robot.KeyTap(Key.Delete);
        robot.Check("clipboard.duplicate-multiple-cleanup", () => scene.RootObjects.Count == rootsBeforeDup && app.State.Selection.Count == 0, delay: 4);

        // Select All (Ctrl+A) selects every root object -> multiple selection
        robot.Do("clipboard.setup-select-all", () =>
        {
            app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None; MouseOverHierarchy();
        });
        robot.Chord(Key.LeftControl, Key.A);
        robot.Check("clipboard.select-all-selects-multiple-roots", () =>
            scene.RootObjects.Count > 1 && app.State.Selection.Count == scene.RootObjects.Count &&
            scene.RootObjects.All(r => app.State.Selection.Contains(r)), delay: 4);
        robot.Do("clipboard.clear-selection", () => { app.State.ClearSelection(); app.State.SelectedAsset = AssetRef.None; });

        // Edit menu entries: Cut / Copy / Paste / Duplicate / Delete / Select All / Select None / Preferences
        robot.Do("editmenu.setup", () => { app.State.SelectSingle(rootCube); app.State.SelectedAsset = AssetRef.None; MouseOverHierarchy(); });
        robot.Click("menubar.Edit", "edit-menu.shows-edit-and-clipboard-items", () =>
            app.Paper.HasBackdrop && RectExists("menuitem.0") && RectExists("menuitem.1") && RectExists("menuitem.2") && RectExists("menuitem.3") &&
            RectExists("menuitem.4") && RectExists("menuitem.6") && RectExists("menuitem.7"), settle: 4);
        robot.Click("menuitem.1", "edit-menu.copy-item-copies-selection", () => app.ClipboardObjectCount == 1 && !app.Paper.HasBackdrop, settle: 4);
        robot.Click("menubar.Edit", "edit-menu.reopens-for-paste", () => app.Paper.HasBackdrop && RectExists("menuitem.2"), settle: 4);
        robot.Click("menuitem.2", "edit-menu.paste-item-creates-child-of-selected", () =>
            app.State.Selection.Count == 1 && app.State.SelectedObject != null && app.State.SelectedObject != rootCube &&
            app.State.SelectedObject.Parent == rootCube, settle: 5);
        robot.Do("editmenu.capture-child", () => childPaste = app.State.SelectedObject);
        robot.Do("editmenu.focus-for-delete", MouseOverHierarchy);
        robot.KeyTap(Key.Delete);
        robot.Check("edit-menu.paste-child-cleanup", () => childPaste != null && app.State.Selection.Count == 0 && rootCube.Children.Count == 0, delay: 4);

        // ---------------------------------------------------------------- project panel
        robot.Click("proj.tree.Assets/Materials", "project.tree-click-navigates", () => RectExists("crumb_1"), settle: 5);
        robot.Click("proj_refresh", "project.refresh-button-hints", () => app.State.StatusMessage == "Assets refreshed", settle: 5);

        // ---------------------------------------------------------------- console
        robot.Click("con_clear", "console.clear-button-clears-log", () => Logger.History.Count == 0, settle: 4);

        // ---------------------------------------------------------------- preferences floating window (Edit menu entry;
        // the toolbar gear was removed). The page is laid out on a left category rail + scrollable page and every
        // control applies immediately (presets, accent swatches, hex field, reset, fonts page).
        robot.Click("menubar.Edit", "preferences.edit-menu-opens", () => app.Paper.HasBackdrop && RectExists("menuitem.7"), settle: 4);
        robot.Click("menuitem.7", "preferences.menu-opens-floating-window", () => app.State.PaperWorkspace.IsPanelOpen("preferences") && RectExists("window.preferences"), settle: 6);
        robot.Check("preferences.style-page-has-controls", () =>
            RectExists("prefs_page_style") && RectExists("prefs_page_fonts") && RectExists("pref_preset_Graphite") && RectExists("pref_preset_Light") &&
            RectExists("pref_preset_HighContrast") && RectExists("pref_accent_0") && RectExists("pref_hex") && RectExists("pref_fs") && RectExists("pref_reset") &&
            RectExists("pref_prev_text") && RectExists("pref_prev_check") && RectExists("pref_prev_slider"), delay: 2);
        robot.Click("pref_preset_Light", "preferences.preset-light-applies-palette-and-accent",
            () => app.State.PaperTheme.IsLight && app.State.StyleConfig.Preset == "Light" && app.State.StyleConfig.AccentHex.Equals("#2F7DE1", StringComparison.OrdinalIgnoreCase), settle: 5);
        robot.Click("pref_preset_HighContrast", "preferences.preset-high-contrast-applies",
            () => !app.State.PaperTheme.IsLight && app.State.StyleConfig.Preset == "HighContrast" && app.State.StyleConfig.AccentHex.Equals("#FFC83D", StringComparison.OrdinalIgnoreCase) &&
                  app.State.PaperTheme.WindowBg.ToHex().Equals(PaperTheme.Preset("HighContrast").WindowBg.ToHex(), StringComparison.OrdinalIgnoreCase), settle: 5);
        robot.Click("pref_preset_Graphite", "preferences.preset-graphite-restores",
            () => !app.State.PaperTheme.IsLight && app.State.StyleConfig.Preset == "Graphite" && app.State.StyleConfig.AccentHex.Equals("#4C9AFF", StringComparison.OrdinalIgnoreCase), settle: 5);
        robot.Click("pref_accent_1", "preferences.accent-swatch-applies",
            () => app.State.StyleConfig.AccentHex.Equals("#6C8CFF", StringComparison.OrdinalIgnoreCase) && app.State.PaperTheme.Accent.ToHex().Equals("6C8CFF", StringComparison.OrdinalIgnoreCase), settle: 4);
        robot.Click("pref_hex", "preferences.hex-field-focus", null, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("#43C59E");
        robot.KeyTap(Key.Enter);
        robot.Check("preferences.hex-field-applies-on-submit", () => app.State.StyleConfig.AccentHex.Equals("#43C59E", StringComparison.OrdinalIgnoreCase), delay: 4);
        robot.Click("pref_accent_0", "preferences.accent-swatch-restores", () => app.State.StyleConfig.AccentHex.Equals("#4C9AFF", StringComparison.OrdinalIgnoreCase), settle: 4);

        string presetBefore = "Graphite"; float fsBefore = 0, crBefore = 0, dnBefore = 0;
        robot.Do("preferences.capture-style", () => { var c = app.State.StyleConfig; presetBefore = c.Preset; fsBefore = c.FontSize; crBefore = c.CornerRadius; dnBefore = c.Density; });
        robot.Scroll("prefs_scroll", -4f, 2);
        robot.Click("pref_reset", "preferences.reset-restores-defaults", () =>
        {
            var c = app.State.StyleConfig;
            return MathF.Abs(c.FontSize - 16f) < 0.01f && MathF.Abs(c.CornerRadius - 6f) < 0.01f && MathF.Abs(c.Density - 1f) < 0.01f &&
                   c.Preset == "Graphite" && c.AccentHex.Equals("#4C9AFF", StringComparison.OrdinalIgnoreCase);
        }, settle: 5);
        robot.Do("preferences.restore-style", () =>
        {
            var st = app.State; var c = st.StyleConfig;
            c.Preset = presetBefore; c.FontSize = fsBefore; c.CornerRadius = crBefore; c.Density = dnBefore; c.AccentHex = "#4C9AFF";
            st.ApplyStyleConfig(c);
        });

        // fonts page: four font slots, committing a missing path falls back cleanly, reset restores the default
        robot.Click("prefs_page_fonts", "preferences.fonts-page-opens", () =>
            RectExists("pref_font_regular") && RectExists("pref_font_bold") && RectExists("pref_font_mono") && RectExists("pref_font_monobold") &&
            RectExists("pref_fonts_reset_all") && !RectExists("pref_preset_Light"), settle: 5);
        string defaultMono = new EditorStyleConfig().MonoFont;
        robot.Click("pref_font_mono", "preferences.font-field-focus", null, settle: 3);
        robot.Chord(Key.LeftControl, Key.A);
        robot.Type("C:\\nope\\missing.ttf");
        robot.KeyTap(Key.Enter);
        robot.Check("preferences.font-field-commits-path", () => app.State.StyleConfig.MonoFont == "C:\\nope\\missing.ttf", delay: 4);
        robot.Click("pref_font_mono_reset", "preferences.font-reset-restores-default", () => app.State.StyleConfig.MonoFont == defaultMono, settle: 5);
        robot.Click("prefs_page_style", "preferences.back-to-style-page", () => RectExists("pref_preset_Light") && !RectExists("pref_font_regular"), settle: 5);
        robot.Click("window.preferences.close", "preferences.close-button-closes-window", () => !app.State.PaperWorkspace.IsPanelOpen("preferences"), settle: 6);

        // ---------------------------------------------------------------- play / stop group on the title row
        robot.Click("tb_play", "playmode.play-button-starts-play", () => app.State.PlayState == PlayState.Playing, settle: 6);
        robot.Click("tb_pause", "playmode.pause-button-pauses", () => app.State.PlayState == PlayState.Paused, settle: 5);
        robot.Click("tb_pause", "playmode.pause-button-resumes", () => app.State.PlayState == PlayState.Playing, settle: 5);
        robot.Click("tb_stop", "playmode.stop-button-stops", () => app.State.PlayState == PlayState.Stopped, settle: 6);

        // ---------------------------------------------------------------- docking: detach to float, 5-way guide
        // 1) drag the Inspector tab out onto the status bar: the panel becomes a floating window
        robot.Wait(24);
        robot.DragTo("tab.inspector", r => r.Center, "chrome.statusbar", r => new Vector2(r.X + r.W * 0.5f, r.Center.Y),
            "dock.detach-tab-by-dragging-out-leaves-floating", () => app.State.PaperWorkspace.IsPanelOpen("inspector") && RectExists("window.inspector") && !RectExists("tab.inspector"), steps: 8, settle: 5);

        // 2) drag the floating window over the Scene panel: the VS-style 5-way guide appears; drop on its right button
        float centerW0 = 0f; bool guideSeen = false; Vector2 guideRight = default;
        robot.Do("dock.record-center-width", () => centerW0 = Width("dock.center"));
        robot.At(2, "dock.drag-over-leaf-shows-five-way-guide", () =>
        {
            if (app.TryGetRect("window.inspector.title", out var t)) app.Input.SetMouse(new Vector2(t.X + 60, t.Center.Y));
        });
        robot.At(1, "dock.drag-over-leaf-shows-five-way-guide", () => app.Input.MouseDown(MouseButton.Left));
        robot.At(3, "dock.drag-over-leaf-shows-five-way-guide", () =>
        {
            if (app.TryGetRect("dock.center", out var v)) app.Input.SetMouse(new Vector2(v.X + 150, v.Y + 120));
        });
        robot.At(5, "dock.drag-over-leaf-shows-five-way-guide", () =>
        {
            guideSeen = RectExists("dock.drop.center") && RectExists("dock.drop.left") && RectExists("dock.drop.right") && RectExists("dock.drop.top") && RectExists("dock.drop.bottom");
            if (app.TryGetRect("dock.drop.right", out var g)) guideRight = g.Center;
        });
        robot.Check("dock.drag-over-leaf-shows-five-way-guide", () => guideSeen, delay: 1);
        robot.At(1, "dock.drop-on-guide-right-docks-panel", () => { if (guideSeen) app.Input.SetMouse(guideRight); });
        robot.At(3, "dock.drop-on-guide-right-docks-panel", () => app.Input.MouseUp(MouseButton.Left));
        robot.Check("dock.drop-on-guide-right-docks-panel", () => app.State.PaperWorkspace.IsPanelOpen("inspector") && RectExists("tab.inspector") && !RectExists("window.inspector") && Width("dock.center") < centerW0 * 0.8f, delay: 6);

        // 3) tab context menu: "Float in New Window" detaches a panel without dragging
        robot.Wait(24);
        robot.RightClick("tab.rendering", "dock.tab-context-menu-opens", () => app.Paper.HasBackdrop && RectExists("dock.menu.float"), settle: 4);
        robot.Click("dock.menu.float", "dock.context-menu-float-creates-window", () => RectExists("window.rendering") && !RectExists("tab.rendering"), settle: 6);

        // 4) dragging a floating window over a panel and releasing away from the guide keeps it floating
        robot.Wait(24); // leave the double-click window (double-clicking a title docks it back)
        bool guideSeen2 = false;
        robot.At(2, "dock.release-away-from-guide-keeps-floating", () =>
        {
            if (app.TryGetRect("window.rendering.title", out var t)) app.Input.SetMouse(new Vector2(t.X + 60, t.Center.Y));
        });
        robot.At(1, "dock.release-away-from-guide-keeps-floating", () => app.Input.MouseDown(MouseButton.Left));
        robot.At(3, "dock.release-away-from-guide-keeps-floating", () =>
        {
            if (app.TryGetRect("dock.center", out var v)) app.Input.SetMouse(new Vector2(v.X + 150, v.Y + 120));
        });
        robot.At(4, "dock.release-away-from-guide-keeps-floating", () => { guideSeen2 = RectExists("dock.drop.center"); });
        robot.At(1, "dock.release-away-from-guide-keeps-floating", () =>
        {
            // away from the 5-way cross, which is centred on the panel
            if (app.TryGetRect("dock.center", out var v)) app.Input.SetMouse(new Vector2(v.X + 110, v.Y + 120));
        });
        robot.At(2, "dock.release-away-from-guide-keeps-floating", () => app.Input.MouseUp(MouseButton.Left));
        robot.Check("dock.release-away-from-guide-keeps-floating", () => guideSeen2 && RectExists("window.rendering") && !RectExists("tab.rendering") && !RectExists("dock.drop.center"), delay: 6);

        robot.Finish();
    }

}
