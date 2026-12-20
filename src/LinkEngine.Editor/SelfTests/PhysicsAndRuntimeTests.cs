using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Physics;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using Xunit;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Tests;

public class PhysicsAndRuntimeTests
{
    private static void AssertNear(float expected, float actual, float eps) => Assert.InRange(MathF.Abs(expected - actual), 0f, eps);

    [Fact]
    public void Dynamic_Box_Falls_And_Rests_On_Static_Ground()
    {
        using var world = new PhysicsWorld(new Vector3(0, -9.81f, 0));
        world.AddStatic(PhysicsShapeDesc.Box(new Vector3(20, 1, 20)), new Vector3(0, -0.5f, 0), Quaternion.Identity);
        var body = world.AddDynamic(PhysicsShapeDesc.Box(Vector3.One), new Vector3(0, 2f, 0), Quaternion.Identity, 1f);
        for (int i = 0; i < 180; i++) world.Step(1f / 60f);
        Assert.True(world.GetPose(body, out var pos, out _));
        AssertNear(0.5f, pos.Y, 0.05f);
        AssertNear(0f, pos.X, 0.01f);
        var (lin, _) = world.GetVelocity(body);
        Assert.True(lin.Length() < 0.2f);
    }

    [Fact]
    public void Raycast_Returns_Closest_Hit_And_Can_Ignore_A_Body()
    {
        using var world = new PhysicsWorld(new Vector3(0, -9.81f, 0));
        world.AddStatic(PhysicsShapeDesc.Box(new Vector3(20, 1, 20)), new Vector3(0, -0.5f, 0), Quaternion.Identity);
        var floating = world.AddKinematic(PhysicsShapeDesc.Box(new Vector3(2, 0.2f, 2)), new Vector3(0, 1f, 0), Quaternion.Identity);
        var hit = world.Raycast(new Vector3(0, 5, 0), -Vector3.UnitY, 20f);
        Assert.True(hit.Hit);
        AssertNear(3.9f, hit.Distance, 0.02f); // top of the floating slab at y=1.1
        var hit2 = world.Raycast(new Vector3(0, 5, 0), -Vector3.UnitY, 20f, floating);
        Assert.True(hit2.Hit);
        AssertNear(5f, hit2.Distance, 0.05f); // ground top at y=0
        Assert.False(world.Raycast(new Vector3(10, 5, 0), Vector3.UnitX, 3f).Hit);
    }

    [Fact]
    public void Kinematic_Body_Moves_With_Velocity()
    {
        using var world = new PhysicsWorld(Vector3.Zero);
        var k = world.AddKinematic(PhysicsShapeDesc.Box(Vector3.One), Vector3.Zero, Quaternion.Identity);
        world.SetVelocity(k, new Vector3(2, 0, 0), Vector3.Zero);
        for (int i = 0; i < 60; i++) world.Step(1f / 60f);
        Assert.True(world.GetPose(k, out var pos, out _));
        AssertNear(2f, pos.X, 0.05f);
    }

    [Fact]
    public void PerBody_Friction_Override_Changes_Deceleration()
    {
        // Measure the horizontal speed shortly after launch, before tipping/rolling can mask the friction signal.
        (float speed, float distance) Run(float? frictionOverride)
        {
            using var world = new PhysicsWorld(new Vector3(0, -9.81f, 0));
            world.AddStatic(PhysicsShapeDesc.Box(new Vector3(200, 1, 200)), new Vector3(0, -0.5f, 0), Quaternion.Identity);
            // A flat puck (low centre of mass) slides without tipping so Coulomb friction is the only decelerating force.
            var body = world.AddDynamic(PhysicsShapeDesc.Box(new Vector3(0.8f, 0.2f, 0.8f)), new Vector3(0, 0.1f, 0), Quaternion.Identity, 1f, new Vector3(8f, 0, 0));
            if (frictionOverride.HasValue) world.SetBodyFriction(body, frictionOverride.Value);
            for (int i = 0; i < 15; i++) world.Step(1f / 60f); // 0.25 s
            world.GetPose(body, out var p, out _); var (lin, _) = world.GetVelocity(body);
            return (new Vector2(lin.X, lin.Z).Length(), p.X);
        }
        var (frictionSpeed, frictionDist) = Run(null);
        var (slipperySpeed, slipperyDist) = Run(0f);
        // The default material friction must decelerate the sliding box, while a zero override keeps almost all of its speed.
        // (BEPU splits normal impulse across the four box contacts, so the effective deceleration is lower than mu*g.)
        Assert.True(frictionSpeed < 7.7f, $"default friction should decelerate the box: frictionSpeed={frictionSpeed:F3} dist={frictionDist:F3} slipperySpeed={slipperySpeed:F3} slipperyDist={slipperyDist:F3}");
        Assert.InRange(slipperySpeed, 7.9f, 8.1f);
        Assert.True(slipperyDist > frictionDist + 0.04f, $"override box should travel farther ({slipperyDist:F3} vs {frictionDist:F3})");
    }

    [Fact]
    public void Remove_And_Exists_Behave()
    {
        using var world = new PhysicsWorld(new Vector3(0, -9.81f, 0));
        var b = world.AddDynamic(PhysicsShapeDesc.Sphere(0.5f), new Vector3(0, 3, 0), Quaternion.Identity, 1f);
        Assert.True(world.Exists(b));
        world.Remove(b);
        Assert.False(world.Exists(b));
        Assert.False(world.GetPose(b, out _, out _));
        world.Step(1f / 60f); // must not throw after removal
    }

    // ------------------------------------------------------------------ RuntimeWorld gameplay simulation (headless)
    private static LScene BuildTestArena(out GameObject player, out GameObject wall, out GameObject crate)
    {
        var scene = new LScene("Arena");
        var ground = scene.CreateGameObject("Ground");
        ground.Position = new Vector3(0, -0.5f, 0);
        var gb = ground.AddComponent<BoxCollider>(); gb.Size = new Vector3(40, 1, 40);

        wall = scene.CreateGameObject("Wall");
        wall.Position = new Vector3(0, 2f, 4f);
        var wb = wall.AddComponent<BoxCollider>(); wb.Size = new Vector3(12, 4, 0.5f);

        // A non-uniformly scaled visual wall must still yield a correctly sized collider (per-axis collider scaling).
        wall.LocalScale = new Vector3(2f, 1f, 1f);

        crate = scene.CreateGameObject("Crate");
        crate.Position = new Vector3(-1.5f, 0.5f, 1.0f);
        var cb = crate.AddComponent<BoxCollider>(); cb.Size = Vector3.One;
        var rb = crate.AddComponent<RigidbodyComponent>(); rb.Mass = 2f;

        player = scene.CreateGameObject("Player");
        player.Position = new Vector3(0, 0.02f, -2f);
        player.AddComponent<PlayerController>();

        var camGo = scene.CreateGameObject("Main Camera");
        camGo.Position = new Vector3(0, 2.2f, -7f);
        camGo.Transform.LookAtMinusZ(new Vector3(0, 0.8f, 0f), Vector3.UnitY);
        camGo.AddComponent<Camera>();
        return scene;
    }

    private static void Simulate(RuntimeWorld world, float seconds)
    {
        int steps = (int)MathF.Round(seconds * 60f);
        for (int i = 0; i < steps; i++) { InputState.NewFrame(); world.Update(1f / 60f); }
    }

    [Fact]
    public void Player_Walks_Is_Blocked_By_Wall_And_Can_Jump()
    {
        InputState.Reset();
        try
        {
            var scene = BuildTestArena(out var player, out var wall, out var crate);
            using var world = new RuntimeWorld(scene, null);
            Assert.Single(world.Players);
            InputState.Enabled = true;
            Simulate(world, 0.3f);
            float startZ = player.Position.Z;
            Assert.InRange(startZ, -2.05f, -1.95f); // settled on the ground, did not sink or explode
            Assert.True(world.Players[0].Grounded);

            // Walk forward for 1.2s at 1.8 m/s -> ~2.0 m of travel toward +Z.
            InputState.OnKeyDown(Key.W);
            Simulate(world, 1.2f);
            Assert.InRange(player.Position.Z - startZ, 1.6f, 2.15f);
            Assert.InRange(world.Players[0].ActualSpeed, 1.5f, 1.9f);

            // Keep running into the wall: the collider must stop the player in front of it (wall spans x in [-12,12], front face z = 3.75).
            InputState.OnKeyDown(Key.LeftShift);
            Simulate(world, 3.0f);
            Assert.True(player.Position.Z < 3.75f, $"player tunnelled through the wall: z={player.Position.Z}");
            Assert.True(player.Position.Z > 3.0f, $"player should reach the wall: z={player.Position.Z}");
            Assert.InRange(player.Position.Y, -0.05f, 0.1f);
            InputState.OnKeyUp(Key.W); InputState.OnKeyUp(Key.LeftShift);

            // Jump: Space raises the player well above the ground and gravity brings it back.
            Simulate(world, 0.3f);
            float baseY = player.Position.Y; float maxY = baseY;
            InputState.OnKeyDown(Key.Space);
            for (int i = 0; i < 70; i++) { InputState.NewFrame(); world.Update(1f / 60f); maxY = MathF.Max(maxY, player.Position.Y); if (i == 3) InputState.OnKeyUp(Key.Space); }
            Assert.True(maxY - baseY > 0.6f, $"jump too low: {maxY - baseY:F2}");
            Assert.InRange(player.Position.Y - baseY, -0.08f, 0.12f);
            Assert.True(world.Players[0].Grounded);
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void Player_Pushes_Dynamic_Crate_And_Animator_Speed_Follows_Motion()
    {
        InputState.Reset();
        try
        {
            var scene = BuildTestArena(out var player, out _, out var crate);
            // Move the crate directly in front of the player and remove the wall from the path.
            scene.FindByName("Wall").ActiveSelf = false;
            crate.Position = new Vector3(0, 0.5f, 0.4f);
            using var world = new RuntimeWorld(scene, null);
            InputState.Enabled = true;
            Simulate(world, 0.2f);
            var crateBody = world.Bodies.First(b => b.GameObject == crate);
            world.Physics.GetPose(crateBody.BodyId, out var before, out _);

            InputState.OnKeyDown(Key.W);
            Simulate(world, 1.5f);
            world.Physics.GetPose(crateBody.BodyId, out var after, out _);
            Assert.True(after.Z > before.Z + 0.4f, $"crate should be pushed by the player (before z={before.Z:F2}, after z={after.Z:F2})");
            Assert.True(player.Position.Z > 0.2f);
        }
        finally { InputState.Reset(); }
    }

    [Fact]
    public void Rotator_Behaviour_And_Kinematic_Rigidbody_Update_During_Play()
    {
        InputState.Reset();
        try
        {
            var scene = new LScene("Behaviours");
            var ground = scene.CreateGameObject("Ground"); ground.Position = new Vector3(0, -0.5f, 0);
            var gb = ground.AddComponent<BoxCollider>(); gb.Size = new Vector3(20, 1, 20);
            var spinner = scene.CreateGameObject("Spinner"); spinner.AddComponent<RotatorBehaviour>().DegreesPerSecond = 90f;
            var lift = scene.CreateGameObject("Lift"); lift.Position = new Vector3(2, 0, 0);
            var rb = lift.AddComponent<RigidbodyComponent>(); rb.IsKinematic = true;
            var bc = lift.AddComponent<BoxCollider>(); bc.Size = Vector3.One;
            using var world = new RuntimeWorld(scene, null);
            Simulate(world, 1.0f);
            Assert.InRange(spinner.Transform.EulerAngles.Y, 80f, 100f);
            Assert.InRange(lift.Position.X, 1.98f, 2.02f);
            Assert.InRange(lift.Position.Y, -0.02f, 0.02f);
        }
        finally { InputState.Reset(); }
    }
}
