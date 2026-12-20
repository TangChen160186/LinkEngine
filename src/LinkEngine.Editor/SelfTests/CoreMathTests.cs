using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Scene;
using Xunit;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Tests;

public class CoreMathTests
{
    private static void Near(float expected, float actual, float eps = 1e-3f) => Assert.InRange(MathF.Abs(expected - actual), 0f, eps);
    private static void Near(Vector3 e, Vector3 a, float eps = 1e-3f) { Near(e.X, a.X, eps); Near(e.Y, a.Y, eps); Near(e.Z, a.Z, eps); }

    [Fact]
    public void Compose_Decompose_RoundTrips()
    {
        var pos = new Vector3(1.5f, -2f, 3.25f);
        var rot = MathUtil.EulerToQuaternion(new Vector3(25f, -40f, 12f));
        var scale = new Vector3(1.5f, 2f, 0.5f);
        var m = MathUtil.Compose(pos, rot, scale);
        MathUtil.Decompose(m, out var p2, out var r2, out var s2);
        Near(pos, p2); Near(scale, s2);
        Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(rot), Quaternion.Normalize(r2))) > 0.9999f);
    }

    [Fact]
    public void Euler_Quaternion_RoundTrips()
    {
        foreach (var euler in new[] { new Vector3(20f, -35f, 12f), new Vector3(-15f, 70f, 40f), new Vector3(30f, 20f, -10f), new Vector3(-60f, -40f, 80f), new Vector3(0f, 0f, 0f) })
        {
            var q = MathUtil.EulerToQuaternion(euler);
            var back = MathUtil.QuaternionToEuler(q);
            Near(euler, back, 0.05f);
            // The reconstructed rotation must produce the same orientation (angles are equivalent modulo 360).
            var q2 = MathUtil.EulerToQuaternion(back);
            Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(q), Quaternion.Normalize(q2))) > 0.9999f);
        }
        // Even near gimbal-ish yaw the reconstructed orientation must match, even if the angle triple differs.
        foreach (var euler in new[] { new Vector3(5f, 170f, -25f), new Vector3(-80f, 120f, 100f) })
        {
            var q = MathUtil.EulerToQuaternion(euler); var back = MathUtil.QuaternionToEuler(q); var q2 = MathUtil.EulerToQuaternion(back);
            Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(q), Quaternion.Normalize(q2))) > 0.9999f);
        }
    }

    [Fact]
    public void LookRotation_Aligns_PlusZ_With_Forward()
    {
        var forward = Vector3.Normalize(new Vector3(0.3f, -0.4f, -0.8f));
        var q = MathUtil.LookRotation(forward, Vector3.UnitY);
        var m = Matrix4x4.CreateFromQuaternion(q);
        Near(forward, Vector3.TransformNormal(Vector3.UnitZ, m), 2e-3f);
        var up = Vector3.TransformNormal(Vector3.UnitY, m);
        Near(0f, Vector3.Dot(up, forward), 2e-3f);
        var right = Vector3.TransformNormal(Vector3.UnitX, m);
        Near(0f, Vector3.Dot(right, Vector3.UnitY), 2e-3f);
    }

    [Fact]
    public void ComposeRotation_Applies_Local_First_Then_Parent()
    {
        var local = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.2f);
        var parent = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f);
        var composed = MathUtil.ComposeRotation(local, parent);
        var v = new Vector3(0.2f, 0.5f, -0.9f);
        var expected = Vector3.Transform(Vector3.Transform(v, local), parent);
        Near(expected, Vector3.Transform(v, composed), 2e-3f);
    }

    [Fact]
    public void WorldToLocalRotation_And_ApplyLocalDelta_Are_Consistent()
    {
        var parent = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.9f);
        var local = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.4f);
        var world = MathUtil.ComposeRotation(local, parent);
        var back = MathUtil.WorldToLocalRotation(parent, world);
        Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(local), Quaternion.Normalize(back))) > 0.9999f);

        var baseline = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);
        var delta = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.25f);
        var withDelta = MathUtil.ApplyLocalDelta(baseline, delta); // base * delta: delta is applied first, then base
        Near(Vector3.Transform(Vector3.Transform(Vector3.UnitZ, delta), baseline), Vector3.Transform(Vector3.UnitZ, withDelta), 2e-3f);
    }

    [Fact]
    public void Perspective_Maps_Near_To_Zero_And_Far_To_One()
    {
        var proj = MathUtil.Perspective(60f * MathUtil.Deg2Rad, 16f / 9f, 0.1f, 100f);
        Vector4 Clip(Vector3 v) { var c = Vector4.Transform(new Vector4(v, 1f), proj); return c / c.W; }
        Near(0f, Clip(new Vector3(0, 0, -0.1f)).Z, 1e-4f);
        Near(1f, Clip(new Vector3(0, 0, -100f)).Z, 1e-4f);
        var center = Clip(new Vector3(0, 0, -5f));
        Near(0f, center.X); Near(0f, center.Y);
        Assert.True(center.Z > 0f && center.Z < 1f);
    }

    [Fact]
    public void Bounds3_Ray_And_Triangle_Intersection()
    {
        var box = new Bounds3(new Vector3(-1), new Vector3(1));
        Assert.True(box.IntersectRay(new Vector3(-5, 0, 0), Vector3.UnitX, out float tmin));
        Near(4f, tmin, 1e-4f);
        Assert.False(box.IntersectRay(new Vector3(-5, 3, 0), Vector3.UnitX, out _));

        var v0 = new Vector3(-1, 0, -1); var v1 = new Vector3(1, 0, -1); var v2 = new Vector3(0, 0, 1);
        Assert.True(Intersect.RayTriangle(new Vector3(0, 2, 0), -Vector3.UnitY, v0, v1, v2, out float t, out float u, out float v));
        Near(2f, t); Assert.True(u >= 0 && v >= 0 && u + v <= 1f);
        // Barycentric reconstruction: v0 + u*(v1-v0) + v*(v2-v0) must equal the ray hit point (0,0,0).
        Near(Vector3.Zero, v0 + u * (v1 - v0) + v * (v2 - v0), 1e-4f);
        Assert.False(Intersect.RayTriangle(new Vector3(3, 2, 0), -Vector3.UnitY, v0, v1, v2, out _, out _, out _));
    }

    [Fact]
    public void Transform_Hierarchy_Uses_RowVector_World_Local_Parent()
    {
        var scene = new LScene("T");
        var parent = scene.CreateGameObject("Parent");
        parent.LocalPosition = new Vector3(0, 2, 0);
        parent.Transform.LocalRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f);
        parent.LocalScale = new Vector3(2, 2, 2);
        var child = scene.CreateGameObject("Child");
        child.SetParent(parent, false);
        child.LocalPosition = new Vector3(1, 0, 0);

        // Parent scales (1,0,0) to (2,0,0), rotates +90 deg around Y: +X -> -Z, then translates up by 2.
        Near(new Vector3(0, 2, -2), child.Position, 2e-3f);
        child.Position = new Vector3(0, 2, -4);
        Near(new Vector3(2, 0, 0), child.LocalPosition, 2e-3f);
    }

    [Fact]
    public void New_GameObject_Created_With_Parent_Resolves_Hierarchy_Immediately()
    {
        var scene = new LScene("T");
        var parent = scene.CreateGameObject("Parent");
        parent.LocalPosition = new Vector3(0, 2, 0);
        parent.Transform.LocalRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f);
        parent.LocalScale = new Vector3(2, 2, 2);
        // Regression: this overload used to leave Transform.GameObject null until a save/reload, so the child behaved
        // like a root object and ignored its parent transform.
        var child = scene.CreateGameObject("Child", parent);
        Assert.Same(parent, child.Parent);
        Assert.Same(parent, child.Transform.ParentTransform.GameObject);
        child.LocalPosition = new Vector3(1, 0, 0);
        Near(new Vector3(0, 2, -2), child.Position, 2e-3f);
        child.Position = new Vector3(0, 2, -4);
        Near(new Vector3(2, 0, 0), child.LocalPosition, 2e-3f);
    }

    [Fact]
    public void Color4_Hex_And_Linear_RoundTrip()
    {
        var c = Color4.FromHex("#4C9AFF");
        Near(0x4C / 255f, c.R, 2e-3f); Near(0x9A / 255f, c.G, 2e-3f); Near(1f, c.B, 2e-3f);
        Assert.Equal("4C9AFF", c.ToHex());
        var lin = c.ToLinear(); // returns linear-space (Vector3)
        Assert.True(lin.X < c.R && lin.Y < c.G && lin.Z <= c.B + 1e-4f);
    }
}
