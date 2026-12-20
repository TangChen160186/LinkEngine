using System.Numerics;
using System.Text.Json.Serialization;
using LinkEngine.Core;

namespace LinkEngine.Scene;

/// <summary>Unity-style transform hierarchy. Row-vector convention: world = local * parent.</summary>
[ComponentMenu("Transform", "transform")]
public sealed class Transform : Component
{
    private Vector3 _localPosition = Vector3.Zero;
    private Quaternion _localRotation = Quaternion.Identity;
    private Vector3 _localScale = Vector3.One;
    [JsonIgnore] private Matrix4x4 _localMatrix = Matrix4x4.Identity;
    [JsonIgnore] private bool _localDirty = true;

    public Vector3 LocalPosition { get => _localPosition; set { if (_localPosition != value) { _localPosition = value; _localDirty = true; Scene?.NotifyHierarchyChanged(); } } }
    public Quaternion LocalRotation { get => _localRotation; set { var q = value.LengthSquared() > 1e-12f ? Quaternion.Normalize(value) : Quaternion.Identity; if (_localRotation != q) { _localRotation = q; _localDirty = true; Scene?.NotifyHierarchyChanged(); } } }
    public Vector3 LocalScale { get => _localScale; set { if (_localScale != value) { _localScale = value; _localDirty = true; Scene?.NotifyHierarchyChanged(); } } }

    // ---------------- animation write-back (Unity's animated properties do not mark the scene dirty or raise events)
    /// <summary>Sets the local position without marking the scene dirty (used by the animation system every frame).</summary>
    public void SetLocalPositionAnimated(Vector3 value) { if (_localPosition != value) { _localPosition = value; _localDirty = true; } }
    /// <summary>Sets the local rotation without marking the scene dirty (used by the animation system every frame).</summary>
    public void SetLocalRotationAnimated(Quaternion value)
    {
        var q = value.LengthSquared() > 1e-12f ? Quaternion.Normalize(value) : Quaternion.Identity;
        if (_localRotation != q) { _localRotation = q; _localDirty = true; }
    }
    /// <summary>Sets the local scale without marking the scene dirty (used by the animation system every frame).</summary>
    public void SetLocalScaleAnimated(Vector3 value) { if (_localScale != value) { _localScale = value; _localDirty = true; } }

    [JsonIgnore] public Vector3 LocalEulerAngles { get => MathUtil.QuaternionToEuler(_localRotation); set => LocalRotation = MathUtil.EulerToQuaternion(value); }

    [JsonIgnore] public Matrix4x4 LocalMatrix { get { if (_localDirty) { _localMatrix = MathUtil.Compose(_localPosition, _localRotation, _localScale); _localDirty = false; } return _localMatrix; } }
    [JsonIgnore] public Matrix4x4 WorldMatrix
    {
        get
        {
            var p = GameObject?.Parent;
            return p != null ? LocalMatrix * p.Transform.WorldMatrix : LocalMatrix;
        }
    }
    [JsonIgnore] public Vector3 Position
    {
        get => WorldMatrix.Translation;
        set
        {
            var p = GameObject?.Parent?.Transform;
            if (p == null) LocalPosition = value;
            else
            {
                var pw = p.WorldMatrix; LocalPosition = Matrix4x4.Invert(pw, out var inv) ? Vector3.Transform(value, inv) : value;
            }
        }
    }
    [JsonIgnore] public Quaternion Rotation
    {
        get { Matrix4x4.Decompose(WorldMatrix, out _, out var r, out _); return Quaternion.Normalize(r); }
        set
        {
            var p = GameObject?.Parent?.Transform;
            if (p == null) LocalRotation = value;
            else
            {
                Matrix4x4.Decompose(p.WorldMatrix, out _, out var pr, out _);
                LocalRotation = MathUtil.WorldToLocalRotation(Quaternion.Normalize(pr), Quaternion.Normalize(value));
            }
        }
    }
    [JsonIgnore] public Vector3 EulerAngles { get => MathUtil.QuaternionToEuler(Rotation); set => Rotation = MathUtil.EulerToQuaternion(value); }
    [JsonIgnore] public Vector3 LossyScale
    {
        get
        {
            var m = WorldMatrix;
            return new Vector3(new Vector3(m.M11, m.M12, m.M13).Length(), new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()) * new Vector3(MathF.Sign(m.M11 == 0 ? 1 : 1), 1, 1);
        }
    }
    [JsonIgnore] public Vector3 Forward => MathUtil.SafeNormalize(Vector3.TransformNormal(Vector3.UnitZ, WorldMatrix));
    [JsonIgnore] public Vector3 Back => -Forward;
    [JsonIgnore] public Vector3 Right => MathUtil.SafeNormalize(Vector3.TransformNormal(Vector3.UnitX, WorldMatrix));
    [JsonIgnore] public Vector3 Up => MathUtil.SafeNormalize(Vector3.TransformNormal(Vector3.UnitY, WorldMatrix));

    private Scene Scene => GameObject?.Scene;

    /// <summary>Sets world matrix preserving hierarchy semantics (decomposes into local TRS).</summary>
    [JsonIgnore] public Matrix4x4 WorldMatrixSet
    {
        set
        {
            var p = GameObject?.Parent?.Transform;
            var local = p != null && Matrix4x4.Invert(p.WorldMatrix, out var inv) ? value * inv : value;
            MathUtil.Decompose(local, out var pos, out var rot, out var scale);
            _localPosition = pos; _localRotation = rot; _localScale = scale; _localDirty = true; Scene?.NotifyHierarchyChanged();
        }
    }

    public void SetWorldMatrix(Matrix4x4 world) { WorldMatrixSet = world; }

    public void LookAt(Vector3 target, Vector3 up)
    {
        var dir = target - Position; if (dir.LengthSquared() < 1e-10f) return;
        // Transform.Forward is +Z, so align +Z with the target direction.
        Rotation = MathUtil.LookRotation(MathUtil.SafeNormalize(dir), up);
    }

    /// <summary>Camera-style look at aligning -Z with target.</summary>
    public void LookAtMinusZ(Vector3 target, Vector3 up)
    {
        var dir = target - Position; if (dir.LengthSquared() < 1e-10f) return;
        Rotation = MathUtil.LookRotation(-MathUtil.SafeNormalize(dir), up);
    }

    public void Translate(Vector3 deltaWorld) => Position += deltaWorld;
    public void RotateAround(Vector3 point, Quaternion deltaWorldRot)
    {
        var p = Position; var offset = p - point;
        // Apply rotation around point. M(deltaWorldRot) applied to offset.
        var rotated = Vector3.Transform(offset, deltaWorldRot);
        Position = point + rotated;
        Rotation = MathUtil.ApplyLocalDelta(Rotation, deltaWorldRot);
    }

    [JsonIgnore] public Transform ParentTransform => GameObject?.Parent?.Transform;
    public Transform GetChild(int index) => index >= 0 && index < (GameObject?.Children.Count ?? 0) ? GameObject.Children[index].Transform : null;
    public int ChildCount => GameObject?.Children.Count ?? 0;

    internal void NotifyParentChanged() { _localDirty = true; }
    internal void ResetCache() { _localDirty = true; }
    public override string ToString() => $"Transform({Position})";
}
