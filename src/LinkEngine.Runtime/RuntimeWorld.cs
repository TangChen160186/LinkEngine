using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Physics;
using LinkEngine.Rendering;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Runtime;

public sealed class PhysicsBodyBinding
{
    public GameObject GameObject;
    public Collider Collider;
    public RigidbodyComponent Rigidbody;
    public PhysicsBodyId BodyId;
    public Vector3 CenterLocal;
    public bool IsKinematic;
    public Matrix4x4 InitialWorld;
    public Quaternion InitialRotation;
    public PhysicsShapeDesc Shape;
    public Vector3 WorldCenter;
    /// <summary>Last transform pose known to the simulation (written by physics for dynamic bodies, read for static/kinematic).</summary>
    public Vector3 SyncedPosition;
    public Quaternion SyncedRotation = Quaternion.Identity;

    /// <summary>Stores the object's current world pose as the last pose synchronized with the physics body.</summary>
    public void CaptureTransform()
    {
        if (GameObject == null) return;
        var t = GameObject.Transform; SyncedPosition = t.Position; SyncedRotation = t.Rotation;
    }

    /// <summary>True when the Transform was changed outside the physics step (Scene gizmo, Inspector or gameplay code).</summary>
    public bool TransformEdited()
    {
        if (GameObject == null) return false;
        var t = GameObject.Transform;
        if ((t.Position - SyncedPosition).LengthSquared() > 1e-10f) return true;
        return MathF.Abs(Quaternion.Dot(Quaternion.Normalize(t.Rotation), SyncedRotation)) < 0.999999f;
    }
}

public sealed class PlayerBinding
{
    public GameObject GameObject;
    public PlayerController Controller;
    public AnimatorComponent Animator;
    public PhysicsBodyId Body;
    public Vector3 CenterLocal;
    public float HalfHeight;
    public Vector3 PlanarVelocity;
    public float VerticalVelocity;
    public bool Grounded;
    public float LastGroundY;
    public bool HasGround;
    public float ActualSpeed;
}

public sealed class AnimatorBinding
{
    public AnimatorComponent Component;
    public AnimatorRuntime Runtime;
    public bool ApplyRootMotion;
}

public sealed class FirstPersonBinding
{
    public GameObject GameObject;
    public FirstPersonController Controller;
    public PhysicsBodyId Body;
    public Camera Camera;
    public Transform WeaponRig;
    public GameObject MuzzleFlashObject;
    public Vector3 CenterLocal;
    public Vector3 SpawnBodyCenter;
    public float HalfHeight;
    public float EyeHeight;
    public float Yaw;
    public float Pitch;
    public Vector3 PlanarVelocity;
    public float VerticalVelocity;
    public bool Grounded;
    public bool Sprinting;
    public float ActualSpeed;
    public float FireCooldown;
    public int Ammo;
    public float ReloadRemaining;
    public bool Reloading;
    public float WeaponKick;
    public float HitMarkerTime;
    public float KillMarkerTime;
    public float ViewBobPhase;
    public float MuzzleTimer;
    public float CurrentFov;
    public float JumpBuffer;
    public Vector3 WeaponRestPos;
    public Quaternion WeaponRestRot = Quaternion.Identity;
    public bool WasCaptured;
    public bool SuppressFire;
}

public sealed class TargetBinding
{
    public GameObject GameObject;
    public TargetDummy Target;
    public Collider Collider;
    public PhysicsBodyBinding PhysicsBinding;
    public PhysicsShapeDesc Shape;
    public Vector3 WorldCenter;
    public Quaternion WorldRotation;
    public Vector3 CenterLocal;
    public Matrix4x4 InitialWorld;
    public Vector3 HomeLocalPosition;
    public Quaternion HomeLocalRotation;
    public Vector3 BaseLocalScale;
    public float Health;
    public bool Alive;
    public float RespawnRemaining;
    public float Pulse;
}

/// <summary>
/// Runs a scene: BEPU physics, animator controllers, built-in gameplay behaviours and third-person camera.
/// Used identically by the editor Play mode and the standalone Player executable.
/// </summary>
public sealed class RuntimeWorld : IDisposable
{
    public LScene Scene { get; }
    public AssetDatabase Database { get; }
    public PhysicsWorld Physics { get; }
    public float FixedDeltaTime { get; set; } = 1f / 60f;
    public bool Paused { get; set; }
    public int FixedStepsLastFrame { get; private set; }
    public float Time { get; private set; }
    public IReadOnlyList<PhysicsBodyBinding> Bodies => _bodies;
    public IReadOnlyList<PlayerBinding> Players => _players;
    public IReadOnlyList<FirstPersonBinding> FirstPersonPlayers => _firstPersons;
    public IReadOnlyList<TargetBinding> Targets => _targets;
    public IReadOnlyList<AnimatorBinding> Animators => _animators;
    public bool HasFirstPerson => _firstPersons.Count > 0;
    public FpsHudState Hud { get; } = new();
    public Vector3 Gravity { get; } = new(0f, -9.81f, 0f);

    private readonly List<PhysicsBodyBinding> _bodies = new();
    private readonly List<PlayerBinding> _players = new();
    private readonly List<FirstPersonBinding> _firstPersons = new();
    private readonly List<TargetBinding> _targets = new();
    private readonly List<AnimatorBinding> _animators = new();
    private readonly List<CameraFollowState> _follows = new();
    private readonly List<RotatorBehaviour> _rotators = new();
    private readonly HashSet<GameObject> _playerObjects = new();
    private readonly Random _rng = new(1337);
    private float _accumulator;
    private int _score, _shotsFired, _shotsHit;
    private bool _rangeCleared;
    private string _announcement = "";
    private float _announcementTimer, _announcementDuration;

    private sealed class CameraFollowState
    {
        public CameraFollow Follow; public Camera Camera; public GameObject Target; public bool Initialized;
    }

    public RuntimeWorld(LScene scene, AssetDatabase db)
    {
        Scene = scene; Database = db;
        Physics = new PhysicsWorld(Gravity);
        BuildPhysicsBindings();
        BuildPlayers();
        BuildFirstPersonPlayers();
        BuildAnimators();
        BuildTargets();
        BuildBehaviours();
        foreach (var p in _players) SyncPlayerTransform(p, Physics.GetPose(p.Body, out var pos, out var rot) ? (pos, rot) : (Vector3.Zero, Quaternion.Identity));
        foreach (var p in _firstPersons)
        {
            if (Physics.GetPose(p.Body, out var pos, out _)) SyncFirstPersonTransform(p, pos);
            ApplyFirstPersonCamera(p);
            UpdateWeaponRig(p);
        }
        UpdateAnimators(0f);
        UpdateBehaviours(0f, true);
        if (_firstPersons.Count > 0) UpdateHudFor(_firstPersons[0]);
    }

    private static float UniformScale(GameObject go)
    {
        var s = go.Transform.LossyScale; return (MathF.Abs(s.X) + MathF.Abs(s.Y) + MathF.Abs(s.Z)) / 3f;
    }

    private void BuildPhysicsBindings()
    {
        foreach (var go in Scene.AllObjects().ToList())
        {
            if (!go.ActiveInHierarchy) continue;
            var rb = go.GetComponent<RigidbodyComponent>();
            var collider = go.GetComponents<Collider>().FirstOrDefault(c => c.Enabled && !c.IsTrigger);
            if (go.GetComponent<PlayerController>() is { Enabled: true } || go.GetComponent<FirstPersonController>() is { Enabled: true })
            {
                _playerObjects.Add(go);
                continue; // player characters use their own dynamic bodies created in BuildPlayers / BuildFirstPersonPlayers
            }
            if (collider == null) continue;
            var world = go.WorldMatrix;
            Quaternion rot = go.Rotation;
            Vector3 lossy = go.Transform.LossyScale;
            var shape = collider.ToShape(lossy);
            Vector3 centerLocal = collider.Center * lossy;
            Vector3 worldCenter = go.Transform.Position + Vector3.Transform(centerLocal, rot);
            if (rb != null && rb.Enabled)
            {
                if (rb.IsKinematic)
                {
                    var id = Physics.AddKinematic(shape, worldCenter, rot);
                    var binding = new PhysicsBodyBinding { GameObject = go, Collider = collider, Rigidbody = rb, BodyId = id, CenterLocal = centerLocal, IsKinematic = true, InitialWorld = world, InitialRotation = rot, Shape = shape, WorldCenter = worldCenter };
                    binding.CaptureTransform(); _bodies.Add(binding);
                }
                else
                {
                    var id = Physics.AddDynamic(shape, worldCenter, rot, MathF.Max(0.01f, rb.Mass), Vector3.Transform(rb.InitialVelocity, go.Rotation));
                    var binding = new PhysicsBodyBinding { GameObject = go, Collider = collider, Rigidbody = rb, BodyId = id, CenterLocal = centerLocal, IsKinematic = false, InitialWorld = world, InitialRotation = rot, Shape = shape, WorldCenter = worldCenter };
                    binding.CaptureTransform(); _bodies.Add(binding);
                }
            }
            else
            {
                var id = Physics.AddStatic(shape, worldCenter, rot);
                var binding = new PhysicsBodyBinding { GameObject = go, Collider = collider, Rigidbody = null, BodyId = id, CenterLocal = centerLocal, IsKinematic = true, InitialWorld = world, InitialRotation = rot, Shape = shape, WorldCenter = worldCenter };
                binding.CaptureTransform(); _bodies.Add(binding);
            }
        }
    }

    private void BuildPlayers()
    {
        foreach (var go in Scene.AllObjects().ToList())
        {
            if (!go.ActiveInHierarchy) continue;
            var pc = go.GetComponent<PlayerController>(); if (pc == null || !pc.Enabled) continue;
            if (go.GetComponent<FirstPersonController>() is { Enabled: true }) continue; // first-person controller owns this object
            // Dynamic capsule body driven by velocities: collides with walls/props and can push rigidbodies.
            var size = Vector3.Max(pc.ColliderSize, new Vector3(0.1f));
            float radius = MathF.Max(0.12f, MathF.Min(size.X, size.Z) * 0.5f);
            float height = MathF.Max(size.Y, radius * 2f + 0.02f);
            var shape = PhysicsShapeDesc.Capsule(radius, height);
            Vector3 worldCenter = go.Transform.Position + pc.ColliderCenter;
            var body = Physics.AddDynamic(shape, worldCenter, go.Rotation, 75f);
            Physics.SetBodyFriction(body, 0.01f); // character control drives velocity directly; keep ground friction from fighting input
            var pb = new PlayerBinding
            {
                GameObject = go, Controller = pc, Animator = go.GetComponent<AnimatorComponent>(), Body = body,
                CenterLocal = pc.ColliderCenter, HalfHeight = height * 0.5f
            };
            _players.Add(pb);
        }
    }

    private void BuildAnimators()
    {
        // Every active Animator plays its controller on the transform hierarchy below its GameObject (Unity semantics):
        // property targets are resolved by object path relative to the Animator, not through a renderer.
        foreach (var go in Scene.AllObjects().ToList())
        {
            if (!go.ActiveInHierarchy) continue;
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null || !ac.Enabled) continue;
            var rt = ac.CreateRuntime(Database);
            if (rt == null) { Logger.Warn($"Animator on '{go.Name}' has no valid controller.", "Runtime"); continue; }
            ac.Runtime = rt;
            _animators.Add(new AnimatorBinding { Component = ac, Runtime = rt, ApplyRootMotion = ac.ApplyRootMotion && go.GetComponent<PlayerController>() == null && go.GetComponent<FirstPersonController>() == null });
        }
    }

    private static GameObject FindDescendant(GameObject root, string name)
    {
        if (root == null || string.IsNullOrWhiteSpace(name)) return null;
        foreach (var d in root.Descendants()) if (string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) return d;
        return null;
    }

    private static Camera FindFirstPersonCamera(GameObject go, FirstPersonController c)
    {
        Camera first = null;
        foreach (var d in go.Descendants())
        {
            var cam = d.GetComponent<Camera>(); if (cam == null || !cam.Enabled) continue;
            if (!string.IsNullOrWhiteSpace(c.CameraName) && d.Name.Equals(c.CameraName, StringComparison.OrdinalIgnoreCase)) return cam;
            first ??= cam;
        }
        if (first != null) return first;
        if (!string.IsNullOrWhiteSpace(c.CameraName))
        {
            var named = go.Scene?.FindByName(c.CameraName)?.GetComponent<Camera>();
            if (named != null && named.Enabled) return named;
        }
        return go.Scene?.GetMainCamera();
    }

    private void BuildFirstPersonPlayers()
    {
        foreach (var go in Scene.AllObjects().ToList())
        {
            if (!go.ActiveInHierarchy) continue;
            var c = go.GetComponent<FirstPersonController>(); if (c == null || !c.Enabled) continue;
            if (go.GetComponent<PlayerController>() is { Enabled: true }) Logger.Warn($"'{go.Name}' has both PlayerController and FirstPersonController; using first-person control.", "Runtime");
            var camera = FindFirstPersonCamera(go, c);
            if (camera == null) { Logger.Warn($"FirstPersonController on '{go.Name}': no camera found (set Camera Name or add a child camera).", "Runtime"); continue; }
            var size = Vector3.Max(c.ColliderSize, new Vector3(0.1f));
            float radius = MathF.Max(0.12f, MathF.Min(size.X, size.Z) * 0.5f);
            float height = MathF.Max(size.Y, radius * 2f + 0.02f);
            var shape = PhysicsShapeDesc.Capsule(radius, height);
            float yaw = MathUtil.QuaternionToEuler(go.Rotation).Y;
            var yawRot = MathUtil.EulerToQuaternion(new Vector3(0f, yaw, 0f));
            Vector3 centerLocal = c.ColliderCenter;
            Vector3 worldCenter = go.Transform.Position + Vector3.Transform(centerLocal, yawRot);
            var body = Physics.AddDynamic(shape, worldCenter, yawRot, 75f);
            Physics.SetBodyFriction(body, 0.01f);
            var p = new FirstPersonBinding
            {
                GameObject = go, Controller = c, Camera = camera, Body = body,
                CenterLocal = centerLocal, SpawnBodyCenter = worldCenter, HalfHeight = height * 0.5f, EyeHeight = c.EyeHeight,
                Yaw = yaw, Pitch = MathUtil.Clamp(c.StartPitch, MathF.Min(c.MinPitch, c.MaxPitch), MathF.Max(c.MinPitch, c.MaxPitch)),
                Ammo = Math.Max(1, c.MagazineSize), CurrentFov = c.BaseFov
            };
            var rigGo = FindDescendant(camera.GameObject, c.WeaponRigName) ?? FindDescendant(go, c.WeaponRigName);
            if (rigGo != null)
            {
                p.WeaponRig = rigGo.Transform; p.WeaponRestPos = rigGo.Transform.LocalPosition; p.WeaponRestRot = rigGo.Transform.LocalRotation;
            }
            p.MuzzleFlashObject = FindDescendant(rigGo ?? camera.GameObject, c.MuzzleFlashName) ?? FindDescendant(go, c.MuzzleFlashName);
            if (p.MuzzleFlashObject != null) p.MuzzleFlashObject.ActiveSelf = false;
            _firstPersons.Add(p);
        }
    }

    private void BuildTargets()
    {
        foreach (var go in Scene.AllObjects().ToList())
        {
            if (!go.ActiveInHierarchy) continue;
            var td = go.GetComponent<TargetDummy>(); if (td == null || !td.Enabled) continue;
            var col = go.GetComponents<Collider>().FirstOrDefault(c => c.Enabled && !c.IsTrigger);
            var binding = col != null ? _bodies.FirstOrDefault(b => b.GameObject == go && b.Collider == col) : null;
            if (binding == null) { Logger.Warn($"TargetDummy on '{go.Name}' needs an enabled non-trigger collider.", "Runtime"); continue; }
            _targets.Add(new TargetBinding
            {
                GameObject = go, Target = td, Collider = col, PhysicsBinding = binding, Shape = binding.Shape,
                WorldCenter = binding.WorldCenter, WorldRotation = binding.InitialRotation, CenterLocal = binding.CenterLocal, InitialWorld = binding.InitialWorld,
                HomeLocalPosition = go.Transform.LocalPosition, HomeLocalRotation = go.Transform.LocalRotation, BaseLocalScale = go.Transform.LocalScale,
                Health = td.Health, Alive = true
            });
        }
    }

    private void BuildBehaviours()
    {
        var mainCam = Scene.GetMainCamera();
        foreach (var go in Scene.AllObjects().ToList())
        {
            if (!go.ActiveInHierarchy) continue;
            var rot = go.GetComponent<RotatorBehaviour>(); if (rot != null && rot.Enabled) _rotators.Add(rot);
            var cf = go.GetComponent<CameraFollow>(); if (cf != null && cf.Enabled)
            {
                var cam = go.GetComponent<Camera>(); if (cam == null || !cam.Enabled) continue;
                var target = string.IsNullOrEmpty(cf.TargetName) ? null : Scene.FindByName(cf.TargetName);
                if (target == null) { Logger.Warn($"CameraFollow on '{go.Name}': target '{cf.TargetName}' not found.", "Runtime"); continue; }
                _follows.Add(new CameraFollowState { Follow = cf, Camera = cam, Target = target, Initialized = false });
            }
        }
    }

    private void SyncPlayerTransform(PlayerBinding p, (Vector3 pos, Quaternion rot) pose)
    {
        var t = p.GameObject.Transform;
        t.Rotation = pose.rot;
        t.Position = pose.pos - Vector3.Transform(p.CenterLocal, pose.rot);
    }

    private void FixedStep(float dt)
    {
        Time += dt;
        // Push editor-driven Transform edits into the simulation before stepping:
        //  - static colliders (walls, cover, props without a Rigidbody) and kinematic rigidbodies follow their Transform;
        //  - dynamic rigidbodies are owned by physics, but when the editor (Scene gizmo / Inspector during Play) moves
        //    their Transform the body is teleported to the new pose (velocity cleared) and keeps simulating from there,
        //    instead of being snapped back to its old physics pose on the next step.
        foreach (var b in _bodies)
        {
            if (b.GameObject == null || !b.GameObject.ActiveInHierarchy) continue;
            if (!b.TransformEdited()) continue;
            var t = b.GameObject.Transform;
            Quaternion rot = t.Rotation;
            Vector3 center = t.Position + Vector3.Transform(b.CenterLocal, rot);
            Physics.SetPose(b.BodyId, center, rot);
            b.WorldCenter = center;
            if (b.Rigidbody != null) Physics.SetVelocity(b.BodyId, Vector3.Zero, Vector3.Zero);
            b.CaptureTransform();
        }
        // Player controllers: compute desired velocities
        foreach (var p in _players) UpdatePlayerInput(p, dt);
        foreach (var p in _firstPersons) UpdateFirstPersonMovement(p, dt);
        // Counter gravity for bodies that disable it, and freeze rotation locks before solving.
        foreach (var b in _bodies)
        {
            if (b.IsKinematic || b.Rigidbody == null) continue;
            var (lin, ang) = Physics.GetVelocity(b.BodyId);
            if (!b.Rigidbody.UseGravity) lin -= Gravity * dt;
            if (b.Rigidbody.FreezeRotation) ang = Vector3.Zero;
            Physics.SetVelocity(b.BodyId, lin, ang);
        }
        Physics.Step(dt);
        // Post-solve adjustments and transform sync
        foreach (var b in _bodies)
        {
            if (b.IsKinematic || b.Rigidbody == null || !b.Rigidbody.Enabled) continue;
            if (!Physics.GetPose(b.BodyId, out var pos, out var rot)) continue;
            var rb = b.Rigidbody;
            if (rb.FreezeRotation)
            {
                rot = b.InitialRotation;
                var (lin, _) = Physics.GetVelocity(b.BodyId);
                Physics.SetPose(b.BodyId, pos, rot); Physics.SetVelocity(b.BodyId, lin, Vector3.Zero);
            }
            if (rb.LinearDamping > 0 || rb.AngularDamping > 0)
            {
                var (lin, ang) = Physics.GetVelocity(b.BodyId);
                float ld = 1f / (1f + rb.LinearDamping * dt * 8f), ad = 1f / (1f + rb.AngularDamping * dt * 8f);
                Physics.SetVelocity(b.BodyId, lin * ld, ang * ad);
            }
            // Resolve object origin from collider center; remember the written pose as the physics-owned transform.
            var t = b.GameObject.Transform;
            if (pos.Y < -200f)
            {
                var initPos = b.InitialWorld.Translation; var initRot = b.InitialRotation;
                Physics.SetPose(b.BodyId, initPos, initRot);
                t.Rotation = initRot; t.Position = initPos - Vector3.Transform(b.CenterLocal, initRot);
            }
            else
            {
                t.Rotation = rot; t.Position = pos - Vector3.Transform(b.CenterLocal, rot);
            }
            b.SyncedPosition = t.Position; b.SyncedRotation = t.Rotation;
        }
        foreach (var p in _players) FinishPlayerStep(p);
        foreach (var p in _firstPersons) FinishFirstPersonStep(p);
    }

    private void UpdatePlayerInput(PlayerBinding p, float dt)
    {
        var c = p.Controller;
        if (!Physics.GetPose(p.Body, out var pos, out var rot)) return;
        // camera-relative move basis
        Vector3 fwd = Vector3.UnitZ, right = Vector3.UnitX;
        var cam = Scene.GetMainCamera();
        if (cam != null)
        {
            var f = cam.Forward; f.Y = 0f;
            if (f.LengthSquared() > 1e-5f) { fwd = Vector3.Normalize(f); right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, fwd)); }
        }
        Vector3 input = Vector3.Zero;
        if (InputState.IsKeyDown(Key.W)) input += fwd;
        if (InputState.IsKeyDown(Key.S)) input -= fwd;
        if (InputState.IsKeyDown(Key.D)) input += right;
        if (InputState.IsKeyDown(Key.A)) input -= right;
        if (input.LengthSquared() > 1f) input = Vector3.Normalize(input);
        bool run = InputState.IsKeyDown(Key.LeftShift) || InputState.IsKeyDown(Key.RightShift);
        float targetSpeed = run ? c.RunSpeed : c.WalkSpeed;
        Vector3 targetVel = input * targetSpeed; targetVel.Y = 0f;
        float blend = 1f - MathF.Exp(-c.Acceleration * dt);
        p.PlanarVelocity = Vector3.Lerp(p.PlanarVelocity, targetVel, blend);
        if (p.PlanarVelocity.LengthSquared() < 0.0004f && input.LengthSquared() < 1e-4f) p.PlanarVelocity = Vector3.Zero;

        // Ground probe from the body centre (ignoring our own body). Capsule bottom tip sits HalfHeight below the centre.
        var hit = Physics.Raycast(pos, -Vector3.UnitY, p.HalfHeight + 0.5f, p.Body);
        bool foundGround = hit.Hit && hit.Distance <= p.HalfHeight + 0.38f;
        if (foundGround) { p.LastGroundY = hit.Point.Y; p.HasGround = true; }
        if (p.VerticalVelocity <= 0.05f)
        {
            if (foundGround) { p.Grounded = true; p.VerticalVelocity = -0.35f; }
            else p.Grounded = false;
        }
        else p.Grounded = false;
        if (p.Grounded && InputState.IsKeyDown(Key.Space)) { p.VerticalVelocity = c.JumpSpeed; p.Grounded = false; }
        if (!p.Grounded) p.VerticalVelocity -= c.Gravity * dt;

        // Face movement direction (+Z forward by default)
        if (p.PlanarVelocity.LengthSquared() > 0.02f)
        {
            Vector3 dir = Vector3.Normalize(p.PlanarVelocity);
            float yaw = MathF.Atan2(dir.X, dir.Z) + (c.FacePlusZ ? 0f : MathF.PI);
            var targetRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            float maxRad = c.TurnSpeed * MathUtil.Deg2Rad * dt;
            rot = RotateTowards(rot, targetRot, maxRad);
        }
        Physics.SetPose(p.Body, pos, rot);
        Physics.SetVelocity(p.Body, new Vector3(p.PlanarVelocity.X, p.VerticalVelocity, p.PlanarVelocity.Z), Vector3.Zero);
    }

    private static Quaternion RotateTowards(Quaternion current, Quaternion target, float maxRadians)
    {
        current = Quaternion.Normalize(current); target = Quaternion.Normalize(target);
        float dot = Quaternion.Dot(current, target);
        if (dot < 0) { target = new Quaternion(-target.X, -target.Y, -target.Z, -target.W); dot = -dot; }
        dot = MathUtil.Clamp(dot, -1f, 1f);
        float angle = 2f * MathF.Acos(dot);
        if (angle < 1e-5f) return target;
        float t = MathF.Min(1f, maxRadians / angle);
        return Quaternion.Normalize(Quaternion.Slerp(current, target, t));
    }

    private void FinishPlayerStep(PlayerBinding p)
    {
        if (!Physics.GetPose(p.Body, out var pos, out var rot)) return;
        var (lin, _) = Physics.GetVelocity(p.Body);
        // Post-solve horizontal velocity is the true motion (blocked by walls/contacts, pushing rigidbodies).
        p.ActualSpeed = new Vector2(lin.X, lin.Z).Length();
        p.PlanarVelocity = new Vector3(lin.X, 0f, lin.Z);
        if (pos.Y < -50f)
        {
            pos = new Vector3(0, p.Controller.ColliderCenter.Y + 2f, 0); p.VerticalVelocity = 0f; p.Grounded = false;
            Physics.SetPose(p.Body, pos, rot); Physics.SetVelocity(p.Body, Vector3.Zero, Vector3.Zero);
        }
        SyncPlayerTransform(p, (pos, rot));
        if (p.Animator?.Runtime != null) p.Animator.Runtime.SetFloat(p.Controller.SpeedParameter, p.ActualSpeed);
    }

    // ================================================================ first-person controller + FPS range
    private static float WrapAngle(float degrees)
    {
        degrees %= 360f;
        if (degrees > 180f) degrees -= 360f;
        if (degrees < -180f) degrees += 360f;
        return degrees;
    }

    private static void SyncFirstPersonTransform(FirstPersonBinding p, Vector3 bodyCenter)
    {
        var t = p.GameObject.Transform;
        var yawRot = MathUtil.EulerToQuaternion(new Vector3(0f, p.Yaw, 0f));
        t.Rotation = yawRot;
        t.Position = bodyCenter - Vector3.Transform(p.CenterLocal, yawRot);
    }

    private void UpdateFirstPersonLook()
    {
        if (_firstPersons.Count == 0) return;
        bool captured = InputState.MouseCaptured;
        // Latch jump presses per rendered frame: fixed steps may run zero or several times in one frame.
        bool jumpPressed = InputState.Enabled && InputState.IsKeyPressed(Key.Space);
        foreach (var p in _firstPersons)
        {
            var c = p.Controller;
            if (jumpPressed) p.JumpBuffer = 0.12f;
            if (captured && p.WasCaptured)
            {
                // Mouse deltas are per rendered frame: process them exactly once, never once per physics substep.
                var d = InputState.MouseDelta;
                d.X = Math.Clamp(d.X, -220f, 220f); d.Y = Math.Clamp(d.Y, -220f, 220f);
                if (d.LengthSquared() > 1e-6f)
                {
                    p.Yaw = WrapAngle(p.Yaw - d.X * c.MouseSensitivity);
                    float lo = MathF.Min(c.MinPitch, c.MaxPitch), hi = MathF.Max(c.MinPitch, c.MaxPitch);
                    p.Pitch = MathUtil.Clamp(p.Pitch - d.Y * c.MouseSensitivity, lo, hi);
                }
            }
            else if (captured && !p.WasCaptured)
            {
                // A click that locks the cursor must not fire, even if the button is held for several frames:
                // suppress firing until it is released, then require a fresh press. Also avoids a warp-delta camera snap.
                p.SuppressFire = InputState.IsMouseDown(MouseButton.Left);
            }
            else if (!captured) p.SuppressFire = false;
            var yawRot = MathUtil.EulerToQuaternion(new Vector3(0f, p.Yaw, 0f));
            p.GameObject.Transform.Rotation = yawRot;
            if (Physics.GetPose(p.Body, out var pos, out _)) Physics.SetPose(p.Body, pos, yawRot);
            p.WasCaptured = captured;
        }
    }

    private void UpdateFirstPersonMovement(FirstPersonBinding p, float dt)
    {
        var c = p.Controller;
        if (!Physics.GetPose(p.Body, out var pos, out var rot)) return;
        float yawRad = p.Yaw * MathUtil.Deg2Rad;
        Vector3 fwd = new(-MathF.Sin(yawRad), 0f, -MathF.Cos(yawRad));
        Vector3 right = new(MathF.Cos(yawRad), 0f, -MathF.Sin(yawRad));
        Vector3 input = Vector3.Zero;
        if (InputState.IsKeyDown(Key.W)) input += fwd;
        if (InputState.IsKeyDown(Key.S)) input -= fwd;
        if (InputState.IsKeyDown(Key.D)) input += right;
        if (InputState.IsKeyDown(Key.A)) input -= right;
        if (input.LengthSquared() > 1f) input = Vector3.Normalize(input);
        bool run = InputState.IsKeyDown(Key.LeftShift) || InputState.IsKeyDown(Key.RightShift);
        float targetSpeed = run ? c.SprintSpeed : c.MoveSpeed;
        Vector3 targetVel = input * targetSpeed; targetVel.Y = 0f;
        float accel = c.Acceleration * (p.Grounded ? 1f : Math.Clamp(c.AirControl, 0.05f, 1f));
        float blend = 1f - MathF.Exp(-MathF.Max(0.01f, accel) * dt);
        p.PlanarVelocity = Vector3.Lerp(p.PlanarVelocity, targetVel, blend);
        if (p.PlanarVelocity.LengthSquared() < 0.0004f && input.LengthSquared() < 1e-4f) p.PlanarVelocity = Vector3.Zero;
        p.Sprinting = run && input.LengthSquared() > 0.01f;

        var hit = Physics.Raycast(pos, -Vector3.UnitY, p.HalfHeight + 0.5f, p.Body);
        bool foundGround = hit.Hit && hit.Distance <= p.HalfHeight + 0.38f;
        if (p.VerticalVelocity <= 0.05f)
        {
            if (foundGround) { p.Grounded = true; p.VerticalVelocity = -0.35f; }
            else p.Grounded = false;
        }
        else p.Grounded = false;
        if (p.JumpBuffer > 0f)
        {
            p.JumpBuffer = MathF.Max(0f, p.JumpBuffer - dt);
            if (p.Grounded) { p.VerticalVelocity = c.JumpSpeed; p.Grounded = false; p.Sprinting = false; p.JumpBuffer = 0f; }
        }
        if (!p.Grounded) p.VerticalVelocity -= c.Gravity * dt;

        Physics.SetPose(p.Body, pos, rot);
        Physics.SetVelocity(p.Body, new Vector3(p.PlanarVelocity.X, p.VerticalVelocity, p.PlanarVelocity.Z), Vector3.Zero);
    }

    private void FinishFirstPersonStep(FirstPersonBinding p)
    {
        if (!Physics.GetPose(p.Body, out var pos, out _)) return;
        var (lin, _) = Physics.GetVelocity(p.Body);
        p.ActualSpeed = new Vector2(lin.X, lin.Z).Length();
        p.PlanarVelocity = new Vector3(lin.X, 0f, lin.Z);
        if (pos.Y < -50f)
        {
            pos = p.SpawnBodyCenter; p.VerticalVelocity = 0f; p.Grounded = false;
            Physics.SetPose(p.Body, pos, MathUtil.EulerToQuaternion(new Vector3(0f, p.Yaw, 0f))); Physics.SetVelocity(p.Body, Vector3.Zero, Vector3.Zero);
        }
        SyncFirstPersonTransform(p, pos);
    }

    private void ApplyFirstPersonCamera(FirstPersonBinding p)
    {
        if (p.Camera == null) return;
        var t = p.Camera.Transform;
        t.Position = p.GameObject.Transform.Position + new Vector3(0f, p.EyeHeight, 0f);
        t.Rotation = MathUtil.EulerToQuaternion(new Vector3(p.Pitch, p.Yaw, 0f));
        p.Camera.FieldOfView = p.CurrentFov;
    }

    private void UpdateWeaponRig(FirstPersonBinding p)
    {
        if (p.WeaponRig == null) return;
        float speed01 = Math.Clamp(p.ActualSpeed / MathF.Max(0.01f, p.Controller.MoveSpeed), 0f, 1.4f);
        float bob = p.Grounded ? MathF.Min(1f, speed01) : 0f;
        Vector3 bobOffset = new(MathF.Sin(p.ViewBobPhase) * 0.011f * bob, -MathF.Abs(MathF.Cos(p.ViewBobPhase)) * 0.010f * bob, 0f);
        float kick = p.WeaponKick;
        p.WeaponRig.LocalPosition = p.WeaponRestPos + bobOffset + new Vector3(0f, kick * 0.012f, kick * 0.055f);
        var kickRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -kick * 5.5f * MathUtil.Deg2Rad);
        p.WeaponRig.LocalRotation = Quaternion.Normalize(p.WeaponRestRot * kickRot);
    }

    private void SetAnnouncement(string text, float seconds)
    {
        _announcement = text ?? ""; _announcementTimer = seconds; _announcementDuration = seconds;
    }

    private TargetBinding FindTargetByBody(PhysicsBodyId id)
    {
        foreach (var t in _targets) if (t.Alive && t.PhysicsBinding != null && t.PhysicsBinding.BodyId == id) return t;
        return null;
    }

    private PhysicsBodyBinding FindBodyBinding(PhysicsBodyId id)
    {
        foreach (var b in _bodies) if (b.BodyId == id) return b;
        return null;
    }

    private int CountAliveTargets()
    {
        int alive = 0; foreach (var t in _targets) if (t.Alive) alive++;
        return alive;
    }

    private void BeginReload(FirstPersonBinding p)
    {
        var c = p.Controller;
        int mag = Math.Max(1, c.MagazineSize);
        if (p.Reloading || p.Ammo >= mag) return;
        p.Reloading = true; p.ReloadRemaining = MathF.Max(0.05f, c.ReloadTime);
    }

    private void KillTarget(TargetBinding tb, FirstPersonBinding p)
    {
        tb.Health = 0f; tb.Alive = false; tb.Pulse = 0f;
        tb.RespawnRemaining = MathF.Max(0.1f, tb.Target.RespawnSeconds);
        var binding = tb.PhysicsBinding;
        if (binding != null)
        {
            if (Physics.Exists(binding.BodyId)) Physics.Remove(binding.BodyId);
            _bodies.Remove(binding);
            tb.PhysicsBinding = null;
        }
        tb.GameObject.Transform.LocalScale = tb.BaseLocalScale;
        tb.GameObject.ActiveSelf = false;
        int points = (int)MathF.Round(tb.Target.ScoreValue);
        _score += points;
        p.KillMarkerTime = 0.28f;
        if (CountAliveTargets() == 0)
        {
            if (!_rangeCleared) { _rangeCleared = true; SetAnnouncement("RANGE CLEARED!  ALL TARGETS DOWN", 2.6f); }
        }
        else SetAnnouncement($"TARGET DOWN  +{points}", 1.4f);
    }

    private void RespawnTarget(TargetBinding tb)
    {
        var go = tb.GameObject;
        go.Transform.LocalPosition = tb.HomeLocalPosition;
        go.Transform.LocalRotation = tb.HomeLocalRotation;
        go.Transform.LocalScale = tb.BaseLocalScale;
        go.ActiveSelf = true;
        var id = Physics.AddStatic(tb.Shape, tb.WorldCenter, tb.WorldRotation);
        var binding = new PhysicsBodyBinding
        {
            GameObject = go, Collider = tb.Collider, Rigidbody = null, BodyId = id, CenterLocal = tb.CenterLocal, IsKinematic = true,
            InitialWorld = tb.InitialWorld, InitialRotation = tb.WorldRotation, Shape = tb.Shape, WorldCenter = tb.WorldCenter
        };
        binding.CaptureTransform(); _bodies.Add(binding);
        tb.PhysicsBinding = binding; tb.Health = MathF.Max(1f, tb.Target.Health); tb.Alive = true; tb.Pulse = 0f; tb.RespawnRemaining = 0f;
        if (_rangeCleared) { _rangeCleared = false; SetAnnouncement("TARGETS ONLINE", 1.2f); }
    }

    private void UpdateTargets(float dt)
    {
        foreach (var tb in _targets)
        {
            if (tb.Alive)
            {
                if (tb.Pulse > 0f)
                {
                    tb.Pulse = MathF.Max(0f, tb.Pulse - dt * 6.5f);
                    float s = 1f + tb.Target.HitPulse * MathF.Sin(tb.Pulse * MathF.PI * 0.5f);
                    tb.GameObject.Transform.LocalScale = tb.BaseLocalScale * MathF.Max(0.1f, s);
                }
            }
            else
            {
                tb.RespawnRemaining -= dt;
                if (tb.RespawnRemaining <= 0f) RespawnTarget(tb);
            }
        }
        if (_announcementTimer > 0f) _announcementTimer = MathF.Max(0f, _announcementTimer - dt);
    }

    private void FireFirstPerson(FirstPersonBinding p)
    {
        var c = p.Controller;
        int mag = Math.Max(1, c.MagazineSize);
        p.Ammo = Math.Clamp(p.Ammo - 1, 0, mag);
        p.FireCooldown = 1f / MathF.Max(0.1f, c.FireRate);
        p.WeaponKick = 1f;
        p.MuzzleTimer = 0.055f;
        if (p.MuzzleFlashObject != null) p.MuzzleFlashObject.ActiveSelf = true;
        _shotsFired++;

        Vector3 origin = p.Camera.Transform.Position;
        Quaternion aimRot = MathUtil.EulerToQuaternion(new Vector3(p.Pitch, p.Yaw, 0f));
        Vector3 dir = MathUtil.SafeNormalize(Vector3.Transform(-Vector3.UnitZ, aimRot));

        // Recoil raises the view after the bullet direction has been captured.
        p.Pitch = MathUtil.Clamp(p.Pitch + c.RecoilPitch, MathF.Min(c.MinPitch, c.MaxPitch), MathF.Max(c.MinPitch, c.MaxPitch));
        p.Yaw = WrapAngle(p.Yaw + (_rng.NextSingle() * 2f - 1f) * c.RecoilYaw);

        var hit = Physics.Raycast(origin, dir, c.Range, p.Body);
        if (hit.Hit)
        {
            var tb = FindTargetByBody(hit.Body);
            if (tb != null)
            {
                _shotsHit++;
                p.HitMarkerTime = 0.18f;
                tb.Health -= MathF.Max(1f, c.Damage);
                if (tb.Health <= 0f) KillTarget(tb, p); else tb.Pulse = 1f;
            }
            else
            {
                var body = FindBodyBinding(hit.Body);
                if (body != null && !body.IsKinematic && body.Rigidbody != null && body.Rigidbody.Enabled)
                    Physics.ApplyImpulse(body.BodyId, dir * c.HitImpulse);
            }
        }
        if (p.Ammo <= 0) BeginReload(p);
    }

    private bool IsAimingAtTarget(FirstPersonBinding p)
    {
        if (p.Camera == null) return false;
        Vector3 origin = p.GameObject.Transform.Position + new Vector3(0f, p.EyeHeight, 0f);
        Vector3 dir = MathUtil.SafeNormalize(Vector3.Transform(-Vector3.UnitZ, MathUtil.EulerToQuaternion(new Vector3(p.Pitch, p.Yaw, 0f))));
        var hit = Physics.Raycast(origin, dir, p.Controller.Range, p.Body);
        return hit.Hit && FindTargetByBody(hit.Body) != null;
    }

    private void UpdateHudFor(FirstPersonBinding p)
    {
        var c = p.Controller;
        Hud.Active = true;
        Hud.PointerCaptured = InputState.MouseCaptured;
        Hud.Paused = Paused;
        Hud.Score = _score;
        Hud.TargetsAlive = CountAliveTargets();
        Hud.TargetsTotal = _targets.Count;
        Hud.Ammo = p.Ammo;
        Hud.MagazineSize = Math.Max(1, c.MagazineSize);
        Hud.Reloading = p.Reloading;
        Hud.ReloadProgress = p.Reloading ? 1f - p.ReloadRemaining / MathF.Max(0.05f, c.ReloadTime) : 1f;
        Hud.HitMarker = Math.Clamp(p.HitMarkerTime / 0.18f, 0f, 1f);
        Hud.KillMarker = Math.Clamp(p.KillMarkerTime / 0.28f, 0f, 1f);
        Hud.OnTarget = IsAimingAtTarget(p);
        Hud.CrosshairSpread = 1f + 0.55f * Math.Clamp(p.ActualSpeed / MathF.Max(0.01f, c.SprintSpeed), 0f, 1.2f) + 0.65f * p.WeaponKick;
        Hud.ShotsFired = _shotsFired; Hud.ShotsHit = _shotsHit;
        Hud.Announcement = _announcement; Hud.AnnouncementTimer = _announcementTimer; Hud.AnnouncementDuration = MathF.Max(0.01f, _announcementDuration);
    }

    private void UpdateFirstPersonPost(float dt)
    {
        if (_firstPersons.Count == 0) return;
        UpdateTargets(dt);
        bool captured = InputState.MouseCaptured;
        foreach (var p in _firstPersons)
        {
            var c = p.Controller;
            p.FireCooldown = MathF.Max(0f, p.FireCooldown - dt);
            p.HitMarkerTime = MathF.Max(0f, p.HitMarkerTime - dt);
            p.KillMarkerTime = MathF.Max(0f, p.KillMarkerTime - dt);
            p.WeaponKick = MathF.Max(0f, p.WeaponKick - dt * 5.5f);
            if (p.MuzzleTimer > 0f)
            {
                p.MuzzleTimer -= dt;
                if (p.MuzzleTimer <= 0f && p.MuzzleFlashObject != null) p.MuzzleFlashObject.ActiveSelf = false;
            }
            if (p.Reloading)
            {
                p.ReloadRemaining -= dt;
                if (p.ReloadRemaining <= 0f) { p.Reloading = false; p.ReloadRemaining = 0f; p.Ammo = Math.Max(1, c.MagazineSize); }
            }
            float targetFov = c.BaseFov + (p.Sprinting && p.ActualSpeed > c.MoveSpeed * 0.6f ? c.SprintFovBoost : 0f);
            p.CurrentFov += (targetFov - p.CurrentFov) * (1f - MathF.Exp(-8f * dt));
            if (p.Grounded && p.ActualSpeed > 0.2f) p.ViewBobPhase += dt * (4.5f + p.ActualSpeed * 1.15f);
            ApplyFirstPersonCamera(p);
            UpdateWeaponRig(p);

            if (captured && InputState.IsKeyPressed(Key.R)) BeginReload(p);
            if (!InputState.IsMouseDown(MouseButton.Left)) p.SuppressFire = false;
            bool wantsFire = captured && InputState.IsMouseDown(MouseButton.Left) && !p.SuppressFire;
            if (wantsFire && !p.Reloading && p.FireCooldown <= 0f)
            {
                if (p.Ammo > 0) FireFirstPerson(p);
                else BeginReload(p);
                ApplyFirstPersonCamera(p);
                UpdateWeaponRig(p);
            }
            UpdateHudFor(p);
        }
    }

    private void UpdateAnimators(float dt)
    {
        foreach (var a in _animators)
        {
            a.Component.Runtime.Speed = a.Component.Speed;
            a.Runtime.Update(dt);
            if (a.ApplyRootMotion)
            {
                var t = a.Component.Transform;
                var delta = a.Runtime.RootMotionDelta;
                if (delta.LengthSquared() > 1e-10f) t.Position += Vector3.Transform(delta, t.Rotation);
                if (a.Runtime.RootMotionDeltaRotation != Quaternion.Identity)
                    t.Rotation = MathUtil.ApplyLocalDelta(t.Rotation, a.Runtime.RootMotionDeltaRotation);
            }
        }
    }

    private void UpdateBehaviours(float dt, bool initial)
    {
        if (!initial)
        {
            foreach (var r in _rotators)
            {
                if (!r.GameObject.ActiveInHierarchy || !r.Enabled) continue;
                var axis = r.Axis.LengthSquared() > 1e-8f ? Vector3.Normalize(r.Axis) : Vector3.UnitY;
                var delta = Quaternion.CreateFromAxisAngle(axis, r.DegreesPerSecond * MathUtil.Deg2Rad * dt);
                r.Transform.Rotation = MathUtil.ApplyLocalDelta(r.Transform.Rotation, delta);
            }
        }
        foreach (var f in _follows)
        {
            if (!f.Camera.GameObject.ActiveInHierarchy || !f.Target.ActiveInHierarchy) continue;
            var cf = f.Follow;
            if (!initial && cf.AllowMouseOrbit && InputState.IsMouseDown(MouseButton.Right))
            {
                var md = InputState.MouseDelta;
                cf.Yaw += md.X * cf.MouseSensitivity; cf.Pitch -= md.Y * cf.MouseSensitivity;
            }
            cf.Pitch = MathUtil.Clamp(cf.Pitch, -25f, 70f); cf.Distance = MathUtil.Clamp(cf.Distance - InputState.Scroll.Y * 0.5f, 2f, 18f);
            float yaw = cf.Yaw * MathUtil.Deg2Rad, pitch = cf.Pitch * MathUtil.Deg2Rad;
            float horiz = cf.Distance * MathF.Cos(pitch);
            Vector3 targetPos = f.Target.Transform.Position + new Vector3(0, cf.LookHeight, 0);
            Vector3 desired = targetPos + new Vector3(-MathF.Sin(yaw) * horiz, cf.Height + MathF.Sin(pitch) * cf.Distance, -MathF.Cos(yaw) * horiz);
            // Keep the camera above the ground if possible.
            if (desired.Y < 0.35f) desired.Y = 0.35f;
            Vector3 pos = f.Camera.Transform.Position;
            if (initial || !f.Initialized) pos = desired;
            else pos = Vector3.Lerp(pos, desired, 1f - MathF.Exp(-cf.Smoothing * dt));
            f.Camera.Transform.Position = pos;
            f.Camera.LookAt(targetPos, Vector3.UnitY);
            f.Initialized = true;
        }
    }

    public void Update(float dt)
    {
        FixedStepsLastFrame = 0;
        if (Paused) return;
        dt = MathF.Min(dt, 0.1f);
        if (dt <= 0f) return;
        UpdateFirstPersonLook();
        _accumulator += dt;
        int steps = 0;
        while (_accumulator >= FixedDeltaTime && steps < 5)
        {
            FixedStep(FixedDeltaTime);
            _accumulator -= FixedDeltaTime; steps++;
        }
        if (steps >= 5) _accumulator = 0f;
        FixedStepsLastFrame = steps;
        UpdateAnimators(dt);
        UpdateBehaviours(dt, false);
        UpdateFirstPersonPost(dt);
    }

    // ---------------- editor edit-mode animation preview
    public static void EnsurePreviewAnimators(LScene scene, AssetDatabase db)
    {
        if (scene == null || db == null) return;
        foreach (var go in scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null) continue;
            if (ac.PreviewRuntime == null && ac.Runtime == null || (ac.PreviewRuntime != null && ac.PreviewRuntime.ControllerName != Path.GetFileNameWithoutExtension(db.GetSourcePath(ac.ControllerRef) ?? "")))
            {
                ac.PreviewRuntime = ac.CreateRuntime(db);
                ac.PreviewRuntime?.SetFloat("Speed", 0f);
            }
            ac.Runtime = null;
        }
    }

    public static void UpdatePreviewAnimators(LScene scene, float dt, Func<GameObject, bool> skip = null)
    {
        if (scene == null) return;
        foreach (var go in scene.AllObjects())
        {
            if (skip != null && skip(go)) continue; // e.g. the Animation panel is driving this hierarchy itself
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null || !go.ActiveInHierarchy) continue;
            var rt = ac.ActiveRuntime; if (rt == null) continue;
            rt.Speed = ac.Speed; rt.Update(dt);
        }
    }

    public void Dispose()
    {
        foreach (var a in _animators) if (a.Component != null) a.Component.Runtime = null;
        Physics.Dispose();
        _bodies.Clear(); _players.Clear(); _firstPersons.Clear(); _targets.Clear(); _animators.Clear(); _follows.Clear(); _rotators.Clear();
    }
}
