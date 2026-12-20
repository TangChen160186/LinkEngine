using System.Numerics;
using System.Text.Json.Serialization;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Physics;

namespace LinkEngine.Scene;

// ====================================================================== Rendering components
[ComponentMenu("Mesh/Mesh Filter", "mesh", "References a mesh from an imported model or a built-in primitive.")]
public sealed class MeshFilter : Component
{
    public BuiltinMesh BuiltinMesh { get; set; } = BuiltinMesh.Cube;
    public string ModelGuid { get; set; } = "";
    public string MeshSubKey { get; set; } = "mesh:0";

    [JsonIgnore] public bool IsBuiltin => string.IsNullOrEmpty(ModelGuid);
    [JsonIgnore] public AssetRef ModelRef => string.IsNullOrEmpty(ModelGuid) ? AssetRef.None : new AssetRef(ModelGuid);
    [JsonIgnore] public int MeshIndex => int.TryParse((MeshSubKey ?? "").Replace("mesh:", ""), out int i) ? i : 0;

    public void SetBuiltin(BuiltinMesh mesh) { BuiltinMesh = mesh; ModelGuid = ""; MeshSubKey = ""; }
    public void SetModel(AssetRef modelRef, int meshIndex = 0) { ModelGuid = modelRef.Guid; MeshSubKey = "mesh:" + meshIndex; BuiltinMesh = BuiltinMesh.Plane; }
    public void SetModel(AssetRef modelRef, AssetRef meshRef) { ModelGuid = meshRef.Guid; MeshSubKey = meshRef.SubAsset; }

    public MeshData LoadMesh(AssetDatabase db = null)
    {
        if (IsBuiltin) return PrimitiveMeshFactory.Get(BuiltinMesh);
        db ??= AssetDatabase.Current;
        var model = db?.LoadModel(ModelGuid);
        if (model == null || model.Meshes.Count == 0) return null;
        int idx = Math.Clamp(MeshIndex, 0, model.Meshes.Count - 1);
        return model.Meshes[idx];
    }

    public ModelArtifact LoadModel(AssetDatabase db = null)
    {
        if (IsBuiltin) return null;
        db ??= AssetDatabase.Current;
        return db?.LoadModel(ModelGuid);
    }
}

/// <summary>
/// Unity-style renderer base: material slots plus the lighting flags shared by every renderer. Material *properties*
/// live in the material asset inspector — a renderer only references materials.
/// </summary>
public abstract class Renderer : Component
{
    /// <summary>Material slot overrides, indexed by sub-mesh. Empty entries fall back to the mesh's embedded material.</summary>
    public List<string> Materials { get; set; } = new();
    public bool CastShadows { get; set; } = true;
    public bool ReceiveShadows { get; set; } = true;
    public int SortingOrder { get; set; }

    public AssetRef GetMaterialOverride(int subMeshIndex)
    {
        if (subMeshIndex >= 0 && subMeshIndex < Materials.Count && !string.IsNullOrEmpty(Materials[subMeshIndex])) return AssetRef.Parse(Materials[subMeshIndex]);
        return AssetRef.None;
    }
    public void SetMaterialOverride(int subMeshIndex, AssetRef mat)
    {
        while (Materials.Count <= subMeshIndex) Materials.Add("");
        Materials[subMeshIndex] = mat.IsEmpty ? "" : mat.Key;
    }
    /// <summary>Resizes the slot list (Unity's Materials "Size" field). Truncated slots fall back to embedded materials.</summary>
    public void SetMaterialCount(int count)
    {
        count = Math.Clamp(count, 0, 32);
        while (Materials.Count < count) Materials.Add("");
        if (Materials.Count > count) Materials.RemoveRange(count, Materials.Count - count);
    }
}

[ComponentMenu("Mesh/Mesh Renderer", "mesh", "Renders the mesh referenced by the Mesh Filter with Forward+ PBR materials.")]
public sealed class MeshRenderer : Renderer
{
}

/// <summary>
/// Unity-style Skinned Mesh Renderer: draws a skinned mesh deformed by the scene Transforms listed in
/// <see cref="Bones"/> (in the model skeleton's joint order). This is the only component that skins a mesh; it does not
/// reference an Animator — like Unity, the bones are ordinary scene objects that an Animator (or gameplay code) moves.
/// </summary>
[ComponentMenu("Mesh/Skinned Mesh Renderer", "mesh", "Renders a skinned mesh deformed by its bone Transforms and an Animator.")]
public sealed class SkinnedMeshRenderer : Renderer
{
    public string ModelGuid { get; set; } = "";
    public string MeshSubKey { get; set; } = "mesh:0";
    /// <summary>Root bone transform path relative to this object (Unity's rootBone; informational for bounds).</summary>
    public string RootBone { get; set; } = "";
    /// <summary>
    /// One transform path (relative to this object) per skin joint in the model skeleton's order — Unity's bones[].
    /// Empty entries or missing paths leave the joint in its bind pose.
    /// </summary>
    public List<string> Bones { get; set; } = new();

    [JsonIgnore] public bool HasMesh => !string.IsNullOrEmpty(ModelGuid);
    [JsonIgnore] public AssetRef ModelRef => string.IsNullOrEmpty(ModelGuid) ? AssetRef.None : new AssetRef(ModelGuid);
    [JsonIgnore] public AssetRef MeshRef => string.IsNullOrEmpty(ModelGuid) ? AssetRef.None : new AssetRef(ModelGuid, string.IsNullOrEmpty(MeshSubKey) ? "mesh:0" : MeshSubKey);
    [JsonIgnore] public int MeshIndex => int.TryParse((MeshSubKey ?? "").Replace("mesh:", ""), out int i) ? i : 0;

    public void SetMesh(AssetRef meshRef)
    {
        if (meshRef.IsEmpty) { ModelGuid = ""; MeshSubKey = "mesh:0"; return; }
        ModelGuid = meshRef.Guid; MeshSubKey = string.IsNullOrEmpty(meshRef.SubAsset) ? "mesh:0" : meshRef.SubAsset;
    }

    /// <summary>Resolves the bone transform for joint <paramref name="index"/> from the scene hierarchy (relative to this object).</summary>
    public Transform ResolveBone(int index)
    {
        if (index < 0 || index >= Bones.Count) return null;
        return ResolveBonePath(Bones[index]);
    }

    /// <summary>Resolves a bone path relative to this object; ancestor-relative paths (e.g. the model root) are accepted too.</summary>
    public Transform ResolveBonePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        for (var o = GameObject; o != null; o = o.Parent)
        {
            var found = o.FindTransformByPath(path);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>Root bone transform resolved from the scene hierarchy (null when unassigned or missing).</summary>
    public Transform ResolveRootBone() => ResolveBonePath(RootBone);

    /// <summary>
    /// Fills <see cref="Bones"/> and <see cref="RootBone"/> with the joint node paths of a model (relative to the model
    /// root object that this renderer sits on). Used by the model instantiator.
    /// </summary>
    public void BindBonesFromModel(ModelArtifact model)
    {
        Bones = new List<string>();
        RootBone = "";
        if (model == null) return;
        int jointCount = model.Skeleton?.Bones.Count ?? 0;
        var paths = new string[jointCount];
        var nodes = model.Nodes;
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.BoneIndex < 0 || n.BoneIndex >= jointCount) continue;
            string path = n.Name; int p = n.Parent;
            while (p >= 0 && p < nodes.Count) { path = nodes[p].Name + "/" + path; p = nodes[p].Parent; }
            if (string.IsNullOrEmpty(paths[n.BoneIndex])) paths[n.BoneIndex] = path;
        }
        foreach (var pth in paths) Bones.Add(pth ?? "");
        int root = model.Skeleton?.RootBone ?? 0;
        if (root >= 0 && root < Bones.Count) RootBone = Bones[root];
    }

    public MeshData LoadMesh(AssetDatabase db = null)
    {
        if (!HasMesh) return null;
        db ??= AssetDatabase.Current;
        var model = db?.LoadModel(ModelGuid);
        if (model == null || model.Meshes.Count == 0) return null;
        return model.Meshes[Math.Clamp(MeshIndex, 0, model.Meshes.Count - 1)];
    }

    public ModelArtifact LoadModel(AssetDatabase db = null)
    {
        if (!HasMesh) return null;
        db ??= AssetDatabase.Current;
        return db?.LoadModel(ModelGuid);
    }
}

[ComponentMenu("Rendering/Camera", "camera", "Perspective camera used by the Game view and the standalone Player.")]
public sealed class Camera : Component
{
    public float FieldOfView { get; set; } = 60f;
    public float NearClip { get; set; } = 0.1f;
    public float FarClip { get; set; } = 500f;
    public bool IsMainCamera { get; set; } = true;
    public float Depth { get; set; }
    public bool HDR { get; set; } = true;
    public Color4 BackgroundColor { get; set; } = new(0.05f, 0.07f, 0.1f, 1f);

    [JsonIgnore] public Vector3 Position => Transform.Position;
    [JsonIgnore] public Vector3 Forward => MathUtil.SafeNormalize(Vector3.TransformNormal(-Vector3.UnitZ, Transform.WorldMatrix));
    [JsonIgnore] public Vector3 Up => MathUtil.SafeNormalize(Vector3.TransformNormal(Vector3.UnitY, Transform.WorldMatrix));
    [JsonIgnore] public Matrix4x4 ViewMatrix => Matrix4x4.CreateLookAt(Transform.Position, Transform.Position + Forward, Up);
    public Matrix4x4 GetProjectionMatrix(float aspect) => MathUtil.Perspective(FieldOfView * MathUtil.Deg2Rad, aspect, NearClip, FarClip);
    public Matrix4x4 GetViewProjection(float aspect) => ViewMatrix * GetProjectionMatrix(aspect);

    public void LookAt(Vector3 target, Vector3 up) => Transform.LookAtMinusZ(target, up);

    /// <summary>Builds a world-space picking ray. Screen coordinates are top-left origin (pixels).</summary>
    public Ray ScreenPointToRay(Vector2 screenPoint, float viewportWidth, float viewportHeight)
    {
        float ndcX = screenPoint.X / MathF.Max(1f, viewportWidth) * 2f - 1f;
        float ndcY = 1f - screenPoint.Y / MathF.Max(1f, viewportHeight) * 2f;
        var inv = GetViewProjection(viewportWidth / MathF.Max(1f, viewportHeight));
        if (!Matrix4x4.Invert(inv, out var invVP)) return new Ray(Position, Forward);
        var near4 = Vector4.Transform(new Vector4(ndcX, ndcY, 0f, 1f), invVP); near4 /= near4.W;
        var far4 = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), invVP); far4 /= far4.W;
        var near = new Vector3(near4.X, near4.Y, near4.Z); var far = new Vector3(far4.X, far4.Y, far4.Z);
        return new Ray(near, far - near);
    }

    /// <summary>Projects a world point into top-left-origin viewport pixels. Returns false when behind the camera.</summary>
    public bool WorldToViewport(Vector3 world, float viewportWidth, float viewportHeight, out Vector2 screen, out float ndcDepth)
    {
        screen = default; ndcDepth = 0;
        var clip = Vector4.Transform(new Vector4(world, 1f), GetViewProjection(viewportWidth / MathF.Max(1f, viewportHeight)));
        if (clip.W <= 0.0001f) return false;
        float x = clip.X / clip.W, y = clip.Y / clip.W, z = clip.Z / clip.W;
        screen = new Vector2((x * 0.5f + 0.5f) * viewportWidth, (1f - (y * 0.5f + 0.5f)) * viewportHeight);
        ndcDepth = z;
        return true;
    }

    public override string ToString() => $"Camera(FOV {FieldOfView}, Main={IsMainCamera})";
}

public enum LightType { Directional, Point, Spot }

[ComponentMenu("Rendering/Light", "light", "Forward+ local/directional light. Shadows are supported for the directional sun.")]
public sealed class Light : Component
{
    public LightType Type { get; set; } = LightType.Directional;
    public Color4 Color { get; set; } = new(1f, 0.96f, 0.9f, 1f);
    public float Intensity { get; set; } = 1.0f;
    public float Range { get; set; } = 8f;
    public float SpotAngle { get; set; } = 45f;
    public float InnerSpotAngle { get; set; } = 25f;
    public bool CastShadows { get; set; } = true;
    public float ShadowStrength { get; set; } = 1f;
    [JsonIgnore] public Vector3 Direction => Transform.Forward;
    [JsonIgnore] public Vector3 Position => Transform.Position;
}

// ====================================================================== Animation
/// <summary>
/// Unity-style Animator: plays an animator controller on the scene hierarchy below its GameObject. Clips address
/// properties by object path relative to this object (Unity paths), so bones and ordinary child objects animate the
/// same way; the component itself does not know about any renderer.
/// </summary>
[ComponentMenu("Animation/Animator", "animator", "Plays a Unity-style animator controller on this object's transform hierarchy.")]
public sealed class AnimatorComponent : Component
{
    public string ControllerGuid { get; set; } = "";
    public float Speed { get; set; } = 1f;
    public bool ApplyRootMotion { get; set; }
    [JsonIgnore] public AssetRef ControllerRef => string.IsNullOrEmpty(ControllerGuid) ? AssetRef.None : new AssetRef(ControllerGuid);
    [JsonIgnore] public AnimatorRuntime Runtime { get; set; }
    [JsonIgnore] public AnimatorRuntime PreviewRuntime { get; set; }
    [JsonIgnore] public AnimatorRuntime ActiveRuntime => Runtime ?? PreviewRuntime;

    /// <summary>Resolves a clip asset reference (GUID of a standalone .anim asset).</summary>
    public static AnimationClipData ResolveClip(AssetDatabase db, AssetRef clipRef)
        => db == null || clipRef.IsEmpty ? null : db.LoadClip(clipRef);

    /// <summary>Builds the runtime with property targets resolved against the scene hierarchy below this object.</summary>
    public AnimatorRuntime CreateRuntime(AssetDatabase db)
    {
        var rt = AnimatorBinding.CreateRuntime(this, db);
        if (rt != null) { rt.Speed = Speed; rt.ApplyRootMotion = ApplyRootMotion; }
        return rt;
    }
}

// ====================================================================== Physics
[ComponentMenu("Physics/Rigidbody", "rigidbody", "BEPU dynamic or kinematic rigid body.")]
public sealed class RigidbodyComponent : Component
{
    public float Mass { get; set; } = 1f;
    public bool UseGravity { get; set; } = true;
    public bool IsKinematic { get; set; }
    public bool FreezeRotation { get; set; }
    public float LinearDamping { get; set; } = 0.02f;
    public float AngularDamping { get; set; } = 0.05f;
    public Vector3 InitialVelocity { get; set; }
}

public abstract class Collider : Component
{
    public Vector3 Center { get; set; } = Vector3.Zero;
    public bool IsTrigger { get; set; }
    /// <summary>Builds the physics shape in world units from this collider's local size and the object's per-axis lossy scale (Unity semantics).</summary>
    public virtual PhysicsShapeDesc ToShape(Vector3 lossyScale) => PhysicsShapeDesc.Box(Vector3.One);
    protected static float MaxAxis(Vector3 s) => MathF.Max(MathF.Abs(s.X), MathF.Max(MathF.Abs(s.Y), MathF.Abs(s.Z)));
    public abstract Bounds3 GetLocalBounds();
}

[ComponentMenu("Physics/Box Collider", "boxcollider", "BEPU box collider.")]
public sealed class BoxCollider : Collider
{
    public Vector3 Size { get; set; } = Vector3.One;
    public override PhysicsShapeDesc ToShape(Vector3 lossyScale) => PhysicsShapeDesc.Box(Vector3.Max(Vector3.Abs(Size) * new Vector3(MathF.Abs(lossyScale.X), MathF.Abs(lossyScale.Y), MathF.Abs(lossyScale.Z)), new Vector3(0.001f)));
    public override Bounds3 GetLocalBounds() => new(Center - Vector3.Abs(Size) * 0.5f, Center + Vector3.Abs(Size) * 0.5f);
}

[ComponentMenu("Physics/Sphere Collider", "spherecollider", "BEPU sphere collider.")]
public sealed class SphereCollider : Collider
{
    public float Radius { get; set; } = 0.5f;
    public override PhysicsShapeDesc ToShape(Vector3 lossyScale) => PhysicsShapeDesc.Sphere(MathF.Max(0.01f, Radius * MaxAxis(lossyScale)));
    public override Bounds3 GetLocalBounds() => new(Center - new Vector3(Radius), Center + new Vector3(Radius));
}

[ComponentMenu("Physics/Capsule Collider", "capsulecollider", "BEPU capsule collider aligned with the Y axis.")]
public sealed class CapsuleCollider : Collider
{
    public float Radius { get; set; } = 0.5f;
    public float Height { get; set; } = 2f;
    public override PhysicsShapeDesc ToShape(Vector3 lossyScale)
    {
        float r = MathF.Max(0.01f, Radius * MathF.Max(MathF.Abs(lossyScale.X), MathF.Abs(lossyScale.Z)));
        float h = MathF.Max(MathF.Abs(Height * lossyScale.Y), r * 2f + 0.002f);
        return PhysicsShapeDesc.Capsule(r, h);
    }
    public override Bounds3 GetLocalBounds()
    {
        float h = MathF.Max(Height, Radius * 2f) * 0.5f;
        return new(Center - new Vector3(Radius, h, Radius), Center + new Vector3(Radius, h, Radius));
    }
}

// ====================================================================== Built-in gameplay behaviours
[ComponentMenu("Gameplay/Player Controller", "gameplay", "Built-in third-person character controller driven by WASD/Shift/Space.")]
public sealed class PlayerController : Component
{
    public float WalkSpeed { get; set; } = 1.8f;
    public float RunSpeed { get; set; } = 4.2f;
    public float Acceleration { get; set; } = 14f;
    public float TurnSpeed { get; set; } = 720f;
    public float Gravity { get; set; } = 20f;
    public float JumpSpeed { get; set; } = 6.5f;
    public Vector3 ColliderCenter { get; set; } = new(0f, 0.9f, 0f);
    public Vector3 ColliderSize { get; set; } = new(0.6f, 1.8f, 0.7f);
    public string SpeedParameter { get; set; } = "Speed";
    public bool FacePlusZ { get; set; } = true;
}

[ComponentMenu("Gameplay/First Person Controller", "gamepad", "Built-in first-person shooter controller: WASD/Shift/Space, captured mouse look, hitscan weapon, reload and recoil.")]
public sealed class FirstPersonController : Component
{
    public float MoveSpeed { get; set; } = 5.2f;
    public float SprintSpeed { get; set; } = 7.4f;
    public float Acceleration { get; set; } = 22f;
    public float AirControl { get; set; } = 0.35f;
    public float Gravity { get; set; } = 20f;
    public float JumpSpeed { get; set; } = 6.2f;
    /// <summary>Camera eye height above the character origin (feet).</summary>
    public float EyeHeight { get; set; } = 1.62f;
    public Vector3 ColliderCenter { get; set; } = new(0f, 0.9f, 0f);
    public Vector3 ColliderSize { get; set; } = new(0.6f, 1.8f, 0.6f);
    /// <summary>Child object with the Camera component. Empty = first child camera, then scene main camera.</summary>
    public string CameraName { get; set; } = "";
    public float StartPitch { get; set; }
    /// <summary>Degrees of view rotation per pixel of mouse movement.</summary>
    public float MouseSensitivity { get; set; } = 0.12f;
    public float MinPitch { get; set; } = -85f;
    public float MaxPitch { get; set; } = 85f;
    public float BaseFov { get; set; } = 80f;
    public float SprintFovBoost { get; set; } = 5f;

    public int MagazineSize { get; set; } = 12;
    /// <summary>Shots per second while the fire button is held.</summary>
    public float FireRate { get; set; } = 7.5f;
    public float ReloadTime { get; set; } = 0.85f;
    public float Damage { get; set; } = 50f;
    public float Range { get; set; } = 80f;
    public float RecoilPitch { get; set; } = 0.85f;
    public float RecoilYaw { get; set; } = 0.22f;
    /// <summary>Linear impulse applied to non-target rigidbodies hit by a shot.</summary>
    public float HitImpulse { get; set; } = 5.5f;

    /// <summary>Child visual gun rig (under the camera) animated for bob/recoil. Empty = none.</summary>
    public string WeaponRigName { get; set; } = "WeaponRig";
    /// <summary>Child object toggled while firing as a muzzle flash (mesh and/or light). Empty = none.</summary>
    public string MuzzleFlashName { get; set; } = "MuzzleFlash";
}

[ComponentMenu("Gameplay/Target Dummy", "gameplay", "Reactive FPS target: takes hitscan damage, scores points and respawns after a delay.")]
public sealed class TargetDummy : Component
{
    public float Health { get; set; } = 100f;
    public float ScoreValue { get; set; } = 100f;
    public float RespawnSeconds { get; set; } = 4f;
    /// <summary>Scale pulse applied on a non-lethal hit.</summary>
    public float HitPulse { get; set; } = 0.14f;
}

[ComponentMenu("Gameplay/Camera Follow", "camera", "Built-in third-person orbit camera. Hold Right Mouse to orbit, wheel to zoom.")]
public sealed class CameraFollow : Component
{
    public string TargetName { get; set; } = "";
    public float Distance { get; set; } = 6.5f;
    public float Height { get; set; } = 2.3f;
    public float Yaw { get; set; } = 20f;
    public float Pitch { get; set; } = 14f;
    public float LookHeight { get; set; } = 1.1f;
    public float Smoothing { get; set; } = 8f;
    public bool AllowMouseOrbit { get; set; } = true;
    public float MouseSensitivity { get; set; } = 0.22f;
}

[ComponentMenu("Gameplay/Rotator", "gameplay", "Rotates the transform continuously around an axis.")]
public sealed class RotatorBehaviour : Component
{
    public Vector3 Axis { get; set; } = Vector3.UnitY;
    public float DegreesPerSecond { get; set; } = 45f;
}
