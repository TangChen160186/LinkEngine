using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Physics;
using LinkEngine.Runtime;
using LinkEngine.UI;

namespace LinkEngine.Editor.Automation;

/// <summary>
/// Runtime gameplay regression (--player-test). Runs the editor in play mode on the FPSRange scene and drives the
/// first-person controller exclusively through injected input: capture, fire, reload, look, walk, release, stop.
/// </summary>
public static class PlayerTestSuite
{
    public static void Build(EditorApplication app, FrameScript script, TestReporter report)
    {
        var robot = new UiRobot(app, script, report, startFrame: 24);

        RuntimeWorld Rt() => app.State.Runtime;
        FirstPersonBinding Fp() => Rt()?.FirstPersonPlayers.Count > 0 ? Rt().FirstPersonPlayers[0] : null;
        bool Captured() => InputState.MouseCaptured;

        // ---------------------------------------------------------------- play mode is live before any input
        robot.Check("playmode.starts-playing-with-fps-runtime", () => app.State.PlayState == PlayState.Playing && Rt() != null && Rt().HasFirstPerson && Fp() != null);
        robot.Check("playmode.game-tab-is-active", () => app.State.GameViewActiveTab && app.TryGetRect("viewport.game", out var r) && r.W > 100);

        // ---------------------------------------------------------------- click the viewport to capture the pointer
        robot.Click("viewport.game", "capture.click-game-view-locks-pointer", () => Captured(), settle: 8);
        robot.Check("capture.capture-click-does-not-fire", () => Rt().Hud.ShotsFired == 0, delay: 4);
        robot.Check("capture.hud-reports-pointer-locked", () => Rt().Hud.PointerCaptured && Rt().Hud.Active, delay: 1);

        // ---------------------------------------------------------------- fire two single shots at the centre target
        int shots0 = 0;
        robot.Do("fire.first-press-hold", () => shots0 = Rt().Hud.ShotsFired);
        robot.At(1, "fire.first-press-hold", () => app.Input.MouseDown(MouseButton.Left));
        robot.At(4, "fire.first-press-hold", () => app.Input.MouseUp(MouseButton.Left));
        robot.Check("fire.single-shot-consumes-one-round", () => Rt().Hud.ShotsFired == shots0 + 1 && Fp().Ammo == 11, delay: 6);

        robot.At(0, "fire.second-press-hold", () => app.Input.MouseDown(MouseButton.Left));
        robot.At(3, "fire.second-press-hold", () => app.Input.MouseUp(MouseButton.Left));
        robot.Check("fire.second-shot-kills-centre-target", () => Rt().Hud.ShotsFired == 2 && Rt().Hud.Score >= 100, delay: 8);
        robot.Check("fire.ammo-and-targets-reported-by-hud", () => Rt().Hud.Ammo == 10 && Rt().Hud.TargetsAlive < Rt().Hud.TargetsTotal, delay: 1);

        // ---------------------------------------------------------------- reload with R
        robot.KeyTap(Key.R, "reload.r-starts-reload");
        robot.Check("reload.r-key-starts-reload", () => Rt().Hud.Reloading && Fp().Reloading, delay: 3);
        robot.Check("reload.completes-and-refills-magazine", () => !Rt().Hud.Reloading && Fp().Ammo == Rt().Hud.MagazineSize, delay: 80);

        // ---------------------------------------------------------------- mouse look (injected pointer delta)
        float yaw0 = 0f, pitch0 = 0f;
        robot.Do("look.record-baseline", () => { yaw0 = Fp().Yaw; pitch0 = Fp().Pitch; });
        robot.At(1, "look.mouse-delta-turns-view", () =>
        {
            var p = app.Input.MousePosition;
            app.Input.SetMouse(p.X + 120f, p.Y - 40f);
        });
        robot.Check("look.mouse-delta-turns-view", () => MathF.Abs(Fp().Yaw - yaw0) > 5f && MathF.Abs(Fp().Pitch - pitch0) > 1.5f, delay: 4);

        // ---------------------------------------------------------------- walk forward with W
        float z0 = 0f;
        robot.Do("move.record-baseline", () => z0 = Fp().GameObject.Position.Length());
        robot.At(1, "move.w-key-walks-forward", () => app.Input.KeyDown(Key.W));
        robot.Check("move.w-key-walks-forward", () => Fp().ActualSpeed > 2f, delay: 30);
        robot.At(0, "move.w-key-release", () => app.Input.KeyUp(Key.W));
        robot.Check("move.player-displacement", () => MathF.Abs(Fp().GameObject.Position.Length() - z0) > 0.5f, delay: 6);

        // ---------------------------------------------------------------- Esc releases the pointer, play stays on
        robot.KeyTap(Key.Escape, "capture.escape-releases-pointer");
        robot.Check("capture.escape-releases-pointer", () => !Captured(), delay: 4);
        robot.Check("capture.escape-keeps-play-mode", () => app.State.PlayState == PlayState.Playing && Rt() != null, delay: 1);
        robot.Check("capture.hud-shows-unlocked", () => !Rt().Hud.PointerCaptured, delay: 1);

        // ---------------------------------------------------------------- Scene/Inspector edits during Play reach the physics simulation
        // (1) static collider (Cover_Left has no Rigidbody): moving its Transform moves the static body + its collision
        Vector3 coverStart = default, crateStart = default;
        var coverMove = new Vector3(2f, 0f, 0f); var crateMove = new Vector3(2.5f, 1.2f, 0f);
        robot.Do("runtime.edit-static-collider-move", () =>
        {
            var go = app.State.Scene.FindByName("Cover_Left");
            if (go != null) { coverStart = go.Transform.Position; go.Transform.Position = coverStart + coverMove; }
        });
        robot.Check("runtime.edit-static-collider-follows-transform", () =>
        {
            var go = app.State.Scene.FindByName("Cover_Left");
            var b = Rt()?.Bodies.FirstOrDefault(x => x.GameObject == go);
            if (go == null || b == null) return false;
            var rot = go.Transform.Rotation;
            var expected = go.Transform.Position + Vector3.Transform(b.CenterLocal, rot);
            bool poseOk = Rt().Physics.GetPose(b.BodyId, out var pose, out _) && (pose - expected).Length() < 0.01f;
            var hitNew = Rt().Physics.Raycast(expected + new Vector3(0f, 4f, 0f), -Vector3.UnitY, 12f);
            var oldCenter = coverStart + Vector3.Transform(b.CenterLocal, rot);
            var hitOld = Rt().Physics.Raycast(oldCenter + new Vector3(0f, 4f, 0f), -Vector3.UnitY, 12f);
            return poseOk && hitNew.Hit && hitNew.Body == b.BodyId && (!hitOld.Hit || hitOld.Body != b.BodyId);
        }, delay: 4);

        // (2) dynamic rigidbody (Crate_A): editing its Transform in the Scene teleports the body instead of snapping back
        robot.Do("runtime.edit-dynamic-rigidbody-move", () =>
        {
            var go = app.State.Scene.FindByName("Crate_A");
            if (go != null) { crateStart = go.Transform.Position; go.Transform.Position = crateStart + crateMove; }
        });
        robot.Check("runtime.edit-dynamic-rigidbody-follows-edited-pose", () =>
        {
            var go = app.State.Scene.FindByName("Crate_A");
            var b = Rt()?.Bodies.FirstOrDefault(x => x.GameObject == go);
            if (go == null || b == null) return false;
            var delta = go.Transform.Position - (crateStart + crateMove);
            // gravity may pull it down a few millimetres while settling, but it must stay at the edited spot (not snap back)
            return MathF.Abs(delta.X) < 0.05f && MathF.Abs(delta.Z) < 0.05f && delta.Y < 0.02f && delta.Y > -0.12f && (go.Transform.Position - crateStart).Length() > 2f;
        }, delay: 4);

        // ---------------------------------------------------------------- stop via toolbar restores edit state
        robot.Click("tb_stop", "playmode.stop-restores-edit-mode", () => app.State.PlayState == PlayState.Stopped && app.State.Runtime == null, settle: 8);

        robot.Finish();
    }
}
