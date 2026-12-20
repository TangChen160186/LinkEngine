using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using Xunit;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Tests;

public class FpsRuntimeTests
{
    private static void Simulate(RuntimeWorld world, float seconds)
    {
        int steps = Math.Max(1, (int)MathF.Round(seconds * 60f));
        for (int i = 0; i < steps; i++) { InputState.NewFrame(); world.Update(1f / 60f); }
    }

    private static LScene BuildFpsScene(out GameObject player, out GameObject cameraGo, out GameObject target, bool withTarget = true, bool withCrate = false)
    {
        var scene = new LScene("FpsRange");
        var ground = scene.CreateGameObject("Ground"); ground.Position = new Vector3(0, -0.5f, 0);
        ground.AddComponent<BoxCollider>().Size = new Vector3(60, 1, 60);

        target = null;
        if (withTarget)
        {
            target = scene.CreateGameObject("Target");
            target.Position = new Vector3(0, 1.62f, 5f);
            var sc = target.AddComponent<SphereCollider>(); sc.Radius = 0.55f;
            var td = target.AddComponent<TargetDummy>(); td.Health = 100f; td.ScoreValue = 100f; td.RespawnSeconds = 0.5f;
        }
        if (withCrate)
        {
            var crate = scene.CreateGameObject("Crate"); crate.Position = new Vector3(0, 1.62f, 2f);
            var bc = crate.AddComponent<BoxCollider>(); bc.Size = Vector3.One;
            var rb = crate.AddComponent<RigidbodyComponent>(); rb.Mass = 2f; rb.UseGravity = false; rb.LinearDamping = 0f; rb.AngularDamping = 0f;
        }

        // FPS root origin is at the feet; the root's -Z axis defines yaw. Rotation (0,180,0) faces +Z.
        player = scene.CreateGameObject("Player");
        player.Position = new Vector3(0, 0.02f, -5f);
        player.Rotation = MathUtil.EulerToQuaternion(new Vector3(0, 180f, 0));
        cameraGo = scene.CreateGameObject("Main Camera", player);
        cameraGo.LocalPosition = new Vector3(0, 1.62f, 0);
        var cam = cameraGo.AddComponent<Camera>(); cam.FieldOfView = 80f; cam.NearClip = 0.03f;
        var fpc = player.AddComponent<FirstPersonController>();
        fpc.CameraName = "Main Camera"; fpc.WeaponRigName = ""; fpc.MuzzleFlashName = "";
        fpc.MoveSpeed = 5f; fpc.SprintSpeed = 7.5f; fpc.RecoilPitch = 0f; fpc.RecoilYaw = 0f; fpc.ReloadTime = 0.25f; fpc.FireRate = 10f;
        fpc.MagazineSize = 2; fpc.Damage = 50f; fpc.EyeHeight = 1.62f; fpc.MouseSensitivity = 0.12f;
        return scene;
    }

    [Fact]
    public void Input_Edges_MouseDelta_And_Scroll_Survive_NewFrame()
    {
        InputState.Reset();
        try
        {
            InputState.Enabled = true;
            InputState.OnMouseMove(10, 10);
            InputState.OnKeyDown(Key.R); InputState.OnMouseDown(MouseButton.Left); InputState.OnScroll(0, 2);
            InputState.NewFrame();
            Assert.True(InputState.IsKeyPressed(Key.R));
            Assert.True(InputState.IsMousePressed(MouseButton.Left));
            Assert.Equal(2f, InputState.Scroll.Y);
            Assert.Equal(new Vector2(10, 10), InputState.MouseDelta);

            // Same state on the next frame: still held, but no longer a fresh press, and no repeated scroll/delta.
            InputState.NewFrame();
            Assert.False(InputState.IsKeyPressed(Key.R));
            Assert.True(InputState.IsKeyDown(Key.R));
            Assert.False(InputState.IsMousePressed(MouseButton.Left));
            Assert.True(InputState.IsMouseDown(MouseButton.Left));
            Assert.Equal(0f, InputState.Scroll.Y);
            Assert.Equal(Vector2.Zero, InputState.MouseDelta);

            InputState.OnKeyUp(Key.R); InputState.OnMouseUp(MouseButton.Left);
            InputState.NewFrame();
            Assert.False(InputState.IsKeyDown(Key.R));
            Assert.True(InputState.IsKeyReleased(Key.R));
            Assert.True(InputState.IsMouseReleased(MouseButton.Left));
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void FirstPerson_Moves_Sprints_Jumps_And_Looks_Once_Per_Frame()
    {
        InputState.Reset();
        try
        {
            var scene = BuildFpsScene(out var player, out var cameraGo, out _, withTarget: false);
            using var world = new RuntimeWorld(scene, null);
            Assert.True(world.HasFirstPerson);
            Assert.Single(world.FirstPersonPlayers);
            var binding = world.FirstPersonPlayers[0];
            InputState.Enabled = true; InputState.MouseCaptured = true;
            Simulate(world, 0.35f);
            Assert.True(binding.Grounded);
            var cam = cameraGo.GetComponent<Camera>();
            Assert.True(cam.Forward.Z > 0.99f, $"camera should face +Z, got {cam.Forward}");
            Assert.InRange(cameraGo.Transform.Position.Y, 1.55f, 1.70f);

            // Walk forward (camera-relative default binding from yaw) for 1s.
            float startZ = player.Position.Z;
            InputState.OnKeyDown(Key.W);
            Simulate(world, 1.0f);
            float walked = player.Position.Z - startZ;
            Assert.InRange(walked, 4.2f, 5.2f);
            Assert.InRange(binding.ActualSpeed, 4.6f, 5.2f);

            // Sprint for 0.4s must cover more distance than the same time at walk speed.
            InputState.OnKeyDown(Key.LeftShift);
            float sprintStart = player.Position.Z;
            Simulate(world, 0.4f);
            float sprinted = player.Position.Z - sprintStart;
            Assert.True(sprinted > 2.4f, $"sprint too slow: {sprinted:F2}");
            Assert.InRange(binding.CurrentFov, 82f, 86f); // sprint FOV widens smoothly
            InputState.OnKeyUp(Key.LeftShift); InputState.OnKeyUp(Key.W);
            Simulate(world, 0.35f);
            Assert.True(binding.Grounded);

            // Jump reaches a visible apex and lands back on the ground.
            float groundY = player.Position.Y, maxY = groundY;
            InputState.OnKeyDown(Key.Space);
            for (int i = 0; i < 75; i++)
            {
                InputState.NewFrame(); world.Update(1f / 60f); maxY = MathF.Max(maxY, player.Position.Y);
            }
            // Space is still held: buffered edge-triggered jump must not auto-bounce into a second jump on landing.
            Assert.True(maxY - groundY > 0.6f, $"jump too low: {maxY - groundY:F2}");
            Assert.InRange(player.Position.Y - groundY, -0.08f, 0.12f);
            Assert.True(binding.Grounded);
            InputState.OnKeyUp(Key.Space);

            // Mouse look: park the cursor at a baseline and consume that delta first.
            InputState.OnMouseMove(100, 100); Simulate(world, 1f / 60f);
            float yaw0 = binding.Yaw, pitch0 = binding.Pitch;
            var baseForward = cam.Forward;
            // New position before NewFrame -> delta is processed once even though dt = 0.1 steps physics 5 times.
            InputState.OnMouseMove(200, 60); // dx = +100 (mouse right), dy = -40 (mouse up)
            InputState.NewFrame();
            world.Update(0.1f);
            Assert.InRange(binding.Yaw - yaw0, -12.05f, -11.95f);
            Assert.InRange(binding.Pitch - pitch0, 4.75f, 4.85f);
            Assert.Equal(5, world.FixedStepsLastFrame);
            // Facing +Z, screen-right is world -X (right-handed Y-up); moving the mouse up raises Forward.Y.
            Assert.True(cam.Forward.X < baseForward.X, $"mouse right should look screen-right: {baseForward} -> {cam.Forward}");
            Assert.True(cam.Forward.Y > baseForward.Y + 0.05f, $"mouse up should look up: {baseForward} -> {cam.Forward}");
            float yawAfter = binding.Yaw;
            Simulate(world, 0.2f);
            Assert.Equal(yawAfter, binding.Yaw, 3); // no mouse motion -> no further rotation
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void FirstPerson_Shoots_Kills_Reloads_And_Target_Respawns()
    {
        InputState.Reset();
        try
        {
            var scene = BuildFpsScene(out var player, out _, out var target);
            using var world = new RuntimeWorld(scene, null);
            InputState.Enabled = true; InputState.MouseCaptured = true;
            Simulate(world, 0.3f);
            Assert.Single(world.Targets);
            Assert.True(world.Hud.Active);
            Assert.True(world.Hud.OnTarget, "crosshair should start aimed at the centre target");
            Assert.Equal(1, world.Hud.TargetsAlive);
            Assert.Equal(2, world.Hud.Ammo);

            // Holding fire: 10 shots/sec, 50 damage, 100 HP target => two shots kill it.
            InputState.OnMouseDown(MouseButton.Left);
            Simulate(world, 1f / 60f);
            Assert.Equal(1, world.Hud.Ammo);
            Assert.Equal(1, world.Hud.ShotsFired);
            Assert.Equal(1, world.Hud.ShotsHit);
            Assert.True(world.Hud.HitMarker > 0f);
            Assert.Equal(50f, world.Targets[0].Health, 2);
            Assert.Equal(0, world.Hud.Score);
            Assert.True(target.ActiveSelf);

            int guard = 0;
            while (world.Hud.Score == 0 && guard++ < 30) Simulate(world, 1f / 60f);
            InputState.OnMouseUp(MouseButton.Left);
            Assert.Equal(100, world.Hud.Score);
            Assert.Equal(0, world.Hud.TargetsAlive);
            Assert.Equal(2, world.Hud.ShotsFired);
            Assert.Equal(2, world.Hud.ShotsHit);
            Assert.False(target.ActiveSelf);
            Assert.Null(world.Targets[0].PhysicsBinding);
            Assert.True(world.Hud.Reloading);
            Assert.Contains("RANGE CLEARED", world.Hud.Announcement);
            Assert.True(world.Hud.KillMarker > 0f);

            // Auto reload finishes and restores the magazine.
            Simulate(world, 0.3f);
            Assert.False(world.Hud.Reloading);
            Assert.Equal(2, world.Hud.Ammo);

            // Target respawns with a fresh physics collider and full health.
            Simulate(world, 0.3f);
            Assert.True(target.ActiveSelf);
            Assert.Equal(1, world.Hud.TargetsAlive);
            Assert.Equal(100f, world.Targets[0].Health, 2);
            Assert.NotNull(world.Targets[0].PhysicsBinding);
            Assert.True(world.Physics.Exists(world.Targets[0].PhysicsBinding.BodyId));

            // One tap (not a hold) + manual R reload.
            Simulate(world, 0.2f); // let the fire cooldown expire
            InputState.OnMouseDown(MouseButton.Left);
            Simulate(world, 1f / 60f);
            InputState.OnMouseUp(MouseButton.Left);
            Assert.Equal(1, world.Hud.Ammo);
            InputState.OnKeyDown(Key.R);
            Simulate(world, 1f / 60f);
            InputState.OnKeyUp(Key.R);
            Assert.True(world.Hud.Reloading);
            Simulate(world, 0.3f);
            Assert.False(world.Hud.Reloading);
            Assert.Equal(2, world.Hud.Ammo);
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void Capture_Click_Held_Down_Does_Not_Fire_Until_Released_And_Pressed_Again()
    {
        InputState.Reset();
        try
        {
            var scene = BuildFpsScene(out _, out _, out _);
            using var world = new RuntimeWorld(scene, null);
            InputState.Enabled = true;
            InputState.OnMouseDown(MouseButton.Left);
            InputState.MouseCaptured = true; // what the Player/editor host does on the capture click
            Simulate(world, 0.15f); // button stays held across many frames (high refresh rate)
            Assert.Equal(0, world.Hud.ShotsFired);
            Assert.Equal(2, world.Hud.Ammo);

            InputState.OnMouseUp(MouseButton.Left);
            Simulate(world, 0.05f);
            Assert.Equal(0, world.Hud.ShotsFired);

            InputState.OnMouseDown(MouseButton.Left);
            Simulate(world, 1f / 60f);
            Assert.Equal(1, world.Hud.ShotsFired);
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void Showcase_FPSRange_Scene_Wires_Player_Weapon_Targets_And_Assets()
    {
        string dir = AppContext.BaseDirectory;
        string project = null;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "samples", "StarterProject", "Assets"))) { project = Path.Combine(dir, "samples", "StarterProject"); break; }
            dir = Directory.GetParent(dir)?.FullName;
        }
        if (project == null) return; // sample project not available next to the test binary
        var db = AssetDatabase.Open(project);
        var scene = SceneSerializer.Load(Path.Combine(project, "Assets", "Scenes", "FPSRange.lescene"));
        InputState.Reset();
        try
        {
            using var world = new RuntimeWorld(scene, db);
            Assert.True(world.HasFirstPerson);
            Assert.Single(world.FirstPersonPlayers);
            Assert.Equal(6, world.Targets.Count);
            var p = world.FirstPersonPlayers[0];
            Assert.NotNull(p.Camera); Assert.NotNull(p.WeaponRig); Assert.NotNull(p.MuzzleFlashObject);
            Assert.False(p.MuzzleFlashObject.ActiveSelf);
            Assert.Equal(1.62f, p.EyeHeight, 3);

            InputState.Enabled = true; InputState.MouseCaptured = true;
            Simulate(world, 0.35f);
            Assert.True(p.Grounded);
            Assert.True(world.Hud.OnTarget, "the centre lane target should be under the spawn reticle");
            Assert.Equal(12, world.Hud.Ammo); Assert.Equal(6, world.Hud.TargetsAlive);
            Assert.Equal(0f, world.Hud.ShotsFired);

            // First shot: hit + muzzle flash active in the same frame.
            InputState.OnMouseDown(MouseButton.Left);
            InputState.NewFrame(); world.Update(1f / 60f);
            InputState.OnMouseUp(MouseButton.Left);
            Assert.Equal(1, world.Hud.ShotsFired);
            Assert.Equal(1, world.Hud.ShotsHit);
            Assert.Equal(11, world.Hud.Ammo);
            Assert.True(p.MuzzleFlashObject.ActiveSelf);
            Assert.True(world.Hud.HitMarker > 0f);
            Simulate(world, 0.25f); // cooldown + flash expiry + recoil settles onto target again
            Assert.False(p.MuzzleFlashObject.ActiveSelf);

            // Second hit destroys the centre target (100 HP, 50 damage/shot).
            p.Pitch = 0f; // cancel the deterministic recoil climb so the test stays focused on hit registration
            InputState.OnMouseDown(MouseButton.Left);
            InputState.NewFrame(); world.Update(1f / 60f);
            InputState.OnMouseUp(MouseButton.Left);
            Assert.Equal(100, world.Hud.Score);
            Assert.Equal(5, world.Hud.TargetsAlive);
            Assert.Equal(2, world.Hud.ShotsHit);
            Assert.False(world.Scene.FindByName("Target_03").ActiveSelf);
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void Shots_Apply_Impulse_To_Dynamic_Rigidbody()
    {
        InputState.Reset();
        try
        {
            var scene = BuildFpsScene(out _, out _, out _, withTarget: false, withCrate: true);
            using var world = new RuntimeWorld(scene, null);
            InputState.Enabled = true; InputState.MouseCaptured = true;
            Simulate(world, 0.25f);
            var crateBinding = world.Bodies.First(b => b.GameObject.Name == "Crate");
            world.Physics.GetPose(crateBinding.BodyId, out var before, out _);
            InputState.OnMouseDown(MouseButton.Left);
            Simulate(world, 1f / 60f);
            InputState.OnMouseUp(MouseButton.Left);
            Simulate(world, 0.25f);
            world.Physics.GetPose(crateBinding.BodyId, out var after, out _);
            Assert.True(after.Z > before.Z + 0.5f, $"shot should knock the crate away (+Z): before={before.Z:F2} after={after.Z:F2}");
            Assert.Equal(0, world.Hud.ShotsHit); // crates are not targets
            Assert.Equal(1, world.Hud.ShotsFired);
        }
        finally { InputState.Reset(); }
    }
}
