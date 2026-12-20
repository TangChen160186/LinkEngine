using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;
using LinkEngine.Core;

namespace LinkEngine.Physics;

public enum PhysicsShapeType { Box, Sphere, Capsule }

public struct PhysicsShapeDesc
{
    public PhysicsShapeType Type;
    public Vector3 Size; // Box: full extents. Sphere: X = diameter. Capsule: X = radius, Y = full height.
    public static PhysicsShapeDesc Box(Vector3 size) => new() { Type = PhysicsShapeType.Box, Size = size };
    public static PhysicsShapeDesc Sphere(float radius) => new() { Type = PhysicsShapeType.Sphere, Size = new Vector3(radius * 2f, 0, 0) };
    public static PhysicsShapeDesc Capsule(float radius, float height) => new() { Type = PhysicsShapeType.Capsule, Size = new Vector3(radius, height, 0) };
}

public readonly struct PhysicsBodyId : IEquatable<PhysicsBodyId>
{
    public int Id { get; }
    public bool IsStatic { get; }
    public PhysicsBodyId(int id, bool isStatic) { Id = id; IsStatic = isStatic; }
    public bool IsValid => Id > 0;
    public bool Equals(PhysicsBodyId other) => Id == other.Id && IsStatic == other.IsStatic;
    public override bool Equals(object obj) => obj is PhysicsBodyId o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(Id, IsStatic);
    public static bool operator ==(PhysicsBodyId a, PhysicsBodyId b) => a.Equals(b);
    public static bool operator !=(PhysicsBodyId a, PhysicsBodyId b) => !a.Equals(b);
}

public struct RayHit
{
    public bool Hit;
    public float Distance;
    public Vector3 Point;
    public Vector3 Normal;
    public PhysicsBodyId Body;
}

/// <summary>BEPU v2 narrow-phase callbacks with configurable friction and spring settings.</summary>
public struct LinkNarrowPhaseCallbacks : INarrowPhaseCallbacks
{
    public float Friction;
    public SpringSettings Spring;
    public float MaximumRecoveryVelocity;
    /// <summary>Identifies the owning PhysicsWorld so body handles of different simulations never collide in the override map.</summary>
    public int WorldId;

    public LinkNarrowPhaseCallbacks(float friction = 0.8f)
    {
        Friction = friction;
        Spring = new SpringSettings(30f, 1f);
        MaximumRecoveryVelocity = 2f;
    }

    /// <summary>Optional per-body friction override keyed by (worldId &lt;&lt; 32 | bodyHandle), e.g. low-friction character bodies.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<long, float> BodyFrictionOverrides = new();
    public static long FrictionKey(int worldId, int handle) => ((long)worldId << 32) | (uint)handle;

    public void Initialize(Simulation simulation) { }

    public bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin) => true;

    public bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB) => true;

    public bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties pairMaterial)
        where TManifold : unmanaged, IContactManifold<TManifold>
    {
        float friction = Friction;
        if (friction > 0f && BodyFrictionOverrides.Count > 0)
        {
            if (pair.A.Mobility == CollidableMobility.Dynamic && BodyFrictionOverrides.TryGetValue(FrictionKey(WorldId, pair.A.BodyHandle.Value), out float fa)) friction = MathF.Min(friction, fa);
            if (pair.B.Mobility == CollidableMobility.Dynamic && BodyFrictionOverrides.TryGetValue(FrictionKey(WorldId, pair.B.BodyHandle.Value), out float fb)) friction = MathF.Min(friction, fb);
        }
        pairMaterial.FrictionCoefficient = friction;
        pairMaterial.MaximumRecoveryVelocity = MaximumRecoveryVelocity;
        pairMaterial.SpringSettings = Spring;
        return true;
    }

    public bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB, ref ConvexContactManifold manifold) => true;

    public void Dispose() { }
}

/// <summary>Applies constant gravity to dynamic bodies during integration.</summary>
public struct LinkPoseIntegratorCallbacks : IPoseIntegratorCallbacks
{
    public Vector3 Gravity;
    private Vector3Wide _gravityDt;

    public LinkPoseIntegratorCallbacks(Vector3 gravity) { Gravity = gravity; _gravityDt = default; }

    public AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
    public bool AllowSubstepsForUnconstrainedBodies => false;
    public bool IntegrateVelocityForKinematics => false;

    public void Initialize(Simulation simulation) { }

    public void PrepareForIntegration(float dt)
    {
        Vector3Wide.Broadcast(Gravity * dt, out _gravityDt);
    }

    public void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia, Vector<int> integrationMask, int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
    {
        Vector3Wide.Add(velocity.Linear, _gravityDt, out velocity.Linear);
    }
}

/// <summary>Managed wrapper around a BEPU v2 simulation for LinkEngine gameplay and tools.</summary>
public sealed class PhysicsWorld : IDisposable
{
    private readonly BufferPool _pool;
    private Simulation _simulation;
    private readonly Dictionary<int, BodyHandle> _bodies = new();
    private readonly Dictionary<int, StaticHandle> _statics = new();
    private readonly Dictionary<int, (PhysicsShapeType type, Vector3 size)> _shapes = new();
    private int _nextId = 1;
    public Vector3 Gravity { get; }
    public Simulation Simulation => _simulation;
    public int BodyCount => _bodies.Count;
    public int StaticCount => _statics.Count;

    private static int s_nextWorldId;
    private readonly int _worldId;

    public PhysicsWorld(Vector3 gravity, float friction = 0.85f)
    {
        Gravity = gravity;
        _worldId = Interlocked.Increment(ref s_nextWorldId);
        _pool = new BufferPool();
        var callbacks = new LinkNarrowPhaseCallbacks(friction) { WorldId = _worldId };
        _simulation = Simulation.Create(_pool, callbacks, new LinkPoseIntegratorCallbacks(gravity), new SolveDescription(8, 1));
    }

    private TypedIndex AddShape(PhysicsShapeDesc desc, out float massScale)
    {
        massScale = 1f;
        switch (desc.Type)
        {
            case PhysicsShapeType.Sphere:
                { float r = MathF.Max(0.001f, desc.Size.X * 0.5f); return _simulation.Shapes.Add(new Sphere(r)); }
            case PhysicsShapeType.Capsule:
                {
                    float r = MathF.Max(0.001f, desc.Size.X);
                    float height = MathF.Max(desc.Size.Y, r * 2f + 0.002f);
                    return _simulation.Shapes.Add(new Capsule(r, MathF.Max(0.001f, height - r * 2f)));
                }
            default:
                {
                    var s = new Vector3(MathF.Max(0.001f, desc.Size.X), MathF.Max(0.001f, desc.Size.Y), MathF.Max(0.001f, desc.Size.Z));
                    return _simulation.Shapes.Add(new Box(s.X, s.Y, s.Z));
                }
        }
    }

    private BodyInertia ComputeInertia(PhysicsShapeDesc desc, float mass)
    {
        switch (desc.Type)
        {
            case PhysicsShapeType.Sphere:
                { var s = new Sphere(MathF.Max(0.001f, desc.Size.X * 0.5f)); return s.ComputeInertia(MathF.Max(0.001f, mass)); }
            case PhysicsShapeType.Capsule:
                {
                    float r = MathF.Max(0.001f, desc.Size.X); float height = MathF.Max(desc.Size.Y, r * 2f + 0.002f);
                    var c = new Capsule(r, MathF.Max(0.001f, height - r * 2f)); return c.ComputeInertia(MathF.Max(0.001f, mass));
                }
            default:
                {
                    var s = new Vector3(MathF.Max(0.001f, desc.Size.X), MathF.Max(0.001f, desc.Size.Y), MathF.Max(0.001f, desc.Size.Z));
                    return new Box(s.X, s.Y, s.Z).ComputeInertia(MathF.Max(0.001f, mass));
                }
        }
    }

    public PhysicsBodyId AddStatic(PhysicsShapeDesc desc, Vector3 position, Quaternion rotation)
    {
        var shape = AddShape(desc, out _);
        var handle = _simulation.Statics.Add(new StaticDescription(position, rotation, shape));
        int id = _nextId++;
        _statics[id] = handle; _shapes[id] = (desc.Type, desc.Size);
        return new PhysicsBodyId(id, true);
    }

    public PhysicsBodyId AddDynamic(PhysicsShapeDesc desc, Vector3 position, Quaternion rotation, float mass, Vector3 linearVelocity = default)
    {
        var shape = AddShape(desc, out _);
        var inertia = ComputeInertia(desc, mass);
        var body = BodyDescription.CreateDynamic(new RigidPose(position, rotation), new BodyVelocity(linearVelocity), inertia, new CollidableDescription(shape, 0.1f, 10f), new BodyActivityDescription(0.01f));
        var handle = _simulation.Bodies.Add(body);
        int id = _nextId++;
        _bodies[id] = handle; _shapes[id] = (desc.Type, desc.Size);
        return new PhysicsBodyId(id, false);
    }

    public PhysicsBodyId AddKinematic(PhysicsShapeDesc desc, Vector3 position, Quaternion rotation)
    {
        var shape = AddShape(desc, out _);
        var body = BodyDescription.CreateKinematic(new RigidPose(position, rotation), new CollidableDescription(shape, 0.1f, 10f), new BodyActivityDescription(0.01f));
        var handle = _simulation.Bodies.Add(body);
        int id = _nextId++;
        _bodies[id] = handle; _shapes[id] = (desc.Type, desc.Size);
        return new PhysicsBodyId(id, false);
    }

    public bool Exists(PhysicsBodyId id)
    {
        if (id.IsStatic) return _statics.ContainsKey(id.Id);
        if (!_bodies.TryGetValue(id.Id, out var h)) return false;
        return _simulation.Bodies.BodyExists(h);
    }

    public bool GetPose(PhysicsBodyId id, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.Zero; rotation = Quaternion.Identity;
        if (id.IsStatic) { if (_statics.TryGetValue(id.Id, out var sh)) { var s = _simulation.Statics.GetStaticReference(sh); position = s.Pose.Position; rotation = s.Pose.Orientation; return true; } return false; }
        if (!_bodies.TryGetValue(id.Id, out var h) || !_simulation.Bodies.BodyExists(h)) return false;
        var b = _simulation.Bodies.GetBodyReference(h); position = b.Pose.Position; rotation = b.Pose.Orientation; return true;
    }

    public void SetPose(PhysicsBodyId id, Vector3 position, Quaternion rotation)
    {
        if (id.IsStatic) { if (_statics.TryGetValue(id.Id, out var sh)) { var s = _simulation.Statics.GetStaticReference(sh); s.Pose.Position = position; s.Pose.Orientation = rotation; _simulation.Statics.UpdateBounds(sh); } return; }
        if (_bodies.TryGetValue(id.Id, out var h) && _simulation.Bodies.BodyExists(h)) { var b = _simulation.Bodies.GetBodyReference(h); b.Pose.Position = position; b.Pose.Orientation = rotation; b.Awake = true; }
    }

    public void SetVelocity(PhysicsBodyId id, Vector3 linear, Vector3 angular)
    {
        if (id.IsStatic || !_bodies.TryGetValue(id.Id, out var h) || !_simulation.Bodies.BodyExists(h)) return;
        var b = _simulation.Bodies.GetBodyReference(h); b.Velocity.Linear = linear; b.Velocity.Angular = angular; b.Awake = true;
    }

    public (Vector3 linear, Vector3 angular) GetVelocity(PhysicsBodyId id)
    {
        if (id.IsStatic || !_bodies.TryGetValue(id.Id, out var h) || !_simulation.Bodies.BodyExists(h)) return (Vector3.Zero, Vector3.Zero);
        var b = _simulation.Bodies.GetBodyReference(h); return (b.Velocity.Linear, b.Velocity.Angular);
    }

    public void ApplyImpulse(PhysicsBodyId id, Vector3 impulse)
    {
        if (id.IsStatic || !_bodies.TryGetValue(id.Id, out var h) || !_simulation.Bodies.BodyExists(h)) return;
        var b = _simulation.Bodies.GetBodyReference(h);
        float invMass = b.LocalInertia.InverseMass; if (invMass <= 0) return;
        b.Velocity.Linear += impulse * invMass; b.Awake = true;
    }

    /// <summary>Overrides the friction used in contacts involving this body (0 = frictionless, useful for character controllers).</summary>
    public void SetBodyFriction(PhysicsBodyId id, float friction)
    {
        if (id.IsStatic || !_bodies.TryGetValue(id.Id, out var h)) return;
        LinkNarrowPhaseCallbacks.BodyFrictionOverrides[LinkNarrowPhaseCallbacks.FrictionKey(_worldId, h.Value)] = MathF.Max(0f, friction);
    }

    public void Remove(PhysicsBodyId id)
    {
        if (id.IsStatic) { if (_statics.Remove(id.Id, out var sh)) { _simulation.Statics.Remove(sh); _shapes.Remove(id.Id); } return; }
        if (_bodies.Remove(id.Id, out var h))
        {
            LinkNarrowPhaseCallbacks.BodyFrictionOverrides.TryRemove(LinkNarrowPhaseCallbacks.FrictionKey(_worldId, h.Value), out _);
            if (_simulation.Bodies.BodyExists(h)) _simulation.Bodies.Remove(h);
        }
        _shapes.Remove(id.Id);
    }

    public void Step(float dt)
    {
        if (dt <= 0f) return;
        _simulation.Timestep(dt, null);
    }

    public RayHit Raycast(Vector3 origin, Vector3 direction, float maxDistance, PhysicsBodyId ignore = default)
    {
        direction = MathUtil.SafeNormalize(direction);
        var handler = new ClosestRayHitHandler(this, ignore);
        _simulation.RayCast(origin, direction, maxDistance, ref handler, 0);
        if (!handler.Hit) return default;
        return new RayHit { Hit = true, Distance = handler.T, Point = origin + direction * handler.T, Normal = handler.Normal, Body = handler.BodyId };
    }

    private BodyHandle? GetHandle(PhysicsBodyId id) => _bodies.TryGetValue(id.Id, out var h) ? h : null;
    private int FindBodyId(BodyHandle handle) { foreach (var kv in _bodies) if (kv.Value == handle) return kv.Key; return 0; }
    private int FindStaticId(StaticHandle handle) { foreach (var kv in _statics) if (kv.Value == handle) return kv.Key; return 0; }

    private struct ClosestRayHitHandler : IRayHitHandler
    {
        private readonly PhysicsWorld _world;
        private readonly PhysicsBodyId _ignore;
        public bool Hit; public float T; public Vector3 Normal; public PhysicsBodyId BodyId;
        public ClosestRayHitHandler(PhysicsWorld world, PhysicsBodyId ignore) { _world = world; _ignore = ignore; Hit = false; T = float.MaxValue; Normal = Vector3.Zero; BodyId = default; }
        public bool AllowTest(CollidableReference collidable)
        {
            if (_ignore.IsValid && collidable.Mobility != CollidableMobility.Static)
            {
                if (_ignore.IsStatic) return true;
                return collidable.BodyHandle.Value != _world.GetHandle(_ignore)?.Value;
            }
            return true;
        }
        public bool AllowTest(CollidableReference collidable, int childIndex) => true;
        public void OnRayHit(in RayData ray, ref float maximumT, float t, in Vector3 normal, CollidableReference collidable, int childIndex)
        {
            if (t >= maximumT) return;
            maximumT = t; Hit = true; T = t; Normal = normal;
            if (collidable.Mobility == CollidableMobility.Static) BodyId = new PhysicsBodyId(_world.FindStaticId(collidable.StaticHandle), true);
            else BodyId = new PhysicsBodyId(_world.FindBodyId(collidable.BodyHandle), false);
        }
    }

    public void Dispose()
    {
        try { _simulation.Dispose(); _pool.Clear(); } catch { }
        foreach (var key in LinkNarrowPhaseCallbacks.BodyFrictionOverrides.Keys)
            if ((int)(key >> 32) == _worldId) LinkNarrowPhaseCallbacks.BodyFrictionOverrides.TryRemove(key, out _);
        _bodies.Clear(); _statics.Clear(); _shapes.Clear();
    }
}
