using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;

namespace LinkEngine.Animation;

/// <summary>The transform property a clip track animates (Unity's localPosition / localRotation / localScale).</summary>
public enum AnimPropertyKind { LocalPosition, LocalRotation, LocalScale }

/// <summary>
/// A resolved animation target: one transform property of one scene object, addressed by its object path relative to the
/// Animator's GameObject (Unity's property binding). The runtime samples clips into an <see cref="AnimPose"/> and pushes
/// the final values back through <see cref="SetVector"/> / <see cref="SetRotation"/>.
/// </summary>
public sealed class AnimPropertyTarget
{
    public string Path { get; set; } = "";
    public AnimPropertyKind Kind { get; set; }
    /// <summary>Value written when no clip curve animates this property (the object's rest/default value).</summary>
    public Vector3 DefaultVector { get; set; }
    public Quaternion DefaultRotation { get; set; } = Quaternion.Identity;
    /// <summary>True when the path resolved to a scene object; unresolved bindings still sample but write nowhere.</summary>
    public bool Resolved => SetVector != null || SetRotation != null;
    public Action<Vector3> SetVector { get; set; }
    public Action<Quaternion> SetRotation { get; set; }

    public static string KindToProperty(AnimPropertyKind kind) => kind switch
    {
        AnimPropertyKind.LocalPosition => AnimProperties.LocalPosition,
        AnimPropertyKind.LocalRotation => AnimProperties.LocalRotation,
        _ => AnimProperties.LocalScale
    };

    public static AnimPropertyKind? PropertyToKind(string property) => property switch
    {
        AnimProperties.LocalPosition => AnimPropertyKind.LocalPosition,
        AnimProperties.LocalRotation => AnimPropertyKind.LocalRotation,
        AnimProperties.LocalScale => AnimPropertyKind.LocalScale,
        _ => null
    };
}

/// <summary>One sampled value of an animation target.</summary>
public struct AnimValue
{
    public Vector3 Vector;
    public Quaternion Rotation;
}

/// <summary>Pose buffer over a fixed target list: one value per (object path, property) binding.</summary>
public sealed class AnimPose
{
    public AnimPropertyTarget[] Targets { get; }
    public AnimValue[] Values { get; }
    public int Count => Values.Length;

    public AnimPose(AnimPropertyTarget[] targets)
    {
        Targets = targets ?? Array.Empty<AnimPropertyTarget>();
        Values = new AnimValue[Targets.Length];
        ResetToDefaults();
    }

    public void ResetToDefaults()
    {
        for (int i = 0; i < Values.Length; i++)
            Values[i] = new AnimValue { Vector = Targets[i].DefaultVector, Rotation = Targets[i].DefaultRotation };
    }

    public void CopyFrom(AnimPose other) => Array.Copy(other.Values, Values, Values.Length);
}

/// <summary>High quality curve sampling and pose blending routines.</summary>
public static class PoseSampler
{
    public static float NormalizeTime(float time, float duration, bool loop)
    {
        if (duration <= 1e-6f) return 0f;
        if (loop) { float t = time % duration; if (t < 0) t += duration; return t; }
        return MathUtil.Clamp(time, 0f, duration);
    }

    public static Vector3 SampleVector(List<Vector3Key> keys, float time, Vector3 fallback)
    {
        if (keys == null || keys.Count == 0) return fallback;
        if (keys.Count == 1 || time <= keys[0].Time) return keys[0].Value;
        int last = keys.Count - 1; if (time >= keys[last].Time) return keys[last].Value;
        int lo = 0, hi = last;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (keys[mid].Time <= time) lo = mid; else hi = mid; }
        var a = keys[lo]; var b = keys[hi]; float span = b.Time - a.Time; float t = span > 1e-7f ? (time - a.Time) / span : 0f;
        return Vector3.Lerp(a.Value, b.Value, t);
    }

    public static Quaternion SampleQuaternion(List<QuaternionKey> keys, float time, Quaternion fallback)
    {
        if (keys == null || keys.Count == 0) return fallback;
        if (keys.Count == 1 || time <= keys[0].Time) return keys[0].Value;
        int last = keys.Count - 1; if (time >= keys[last].Time) return keys[last].Value;
        int lo = 0, hi = last;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (keys[mid].Time <= time) lo = mid; else hi = mid; }
        var a = keys[lo]; var b = keys[hi]; float span = b.Time - a.Time; float t = span > 1e-7f ? (time - a.Time) / span : 0f;
        return Quaternion.Normalize(Quaternion.Slerp(a.Value, b.Value, t));
    }

    /// <summary>Evaluates one track at <paramref name="time"/>; properties without keys keep the target's default value.</summary>
    public static AnimValue SampleTrack(AnimPropertyTrackData track, AnimPropertyKind kind, float time, AnimPropertyTarget target)
    {
        if (track == null || !track.Enabled)
            return new AnimValue { Vector = target.DefaultVector, Rotation = target.DefaultRotation };
        if (kind == AnimPropertyKind.LocalRotation)
            return new AnimValue { Rotation = track.RotationKeys.Count > 0 ? SampleQuaternion(track.RotationKeys, time, target.DefaultRotation) : target.DefaultRotation };
        return new AnimValue { Vector = track.VectorKeys.Count > 0 ? SampleVector(track.VectorKeys, time, target.DefaultVector) : target.DefaultVector };
    }

    /// <summary>
    /// Samples a clip into the pose's values. <paramref name="trackTargets"/> maps each clip track to its pose index
    /// (-1 skips tracks that are not bound). Properties not animated by the clip keep their default values.
    /// </summary>
    public static void Sample(AnimPose destination, AnimationClipData clip, float time, IReadOnlyList<int> trackTargets)
    {
        destination.ResetToDefaults();
        if (clip == null || trackTargets == null) return;
        float t = NormalizeTime(time, clip.Duration, clip.Loop);
        int count = Math.Min(clip.Tracks.Count, trackTargets.Count);
        for (int k = 0; k < count; k++)
        {
            int ti = trackTargets[k]; if (ti < 0 || ti >= destination.Count) continue;
            var track = clip.Tracks[k]; var target = destination.Targets[ti];
            var kind = AnimPropertyTarget.PropertyToKind(track.Property);
            if (kind == null || kind.Value != target.Kind) continue;
            destination.Values[ti] = SampleTrack(track, kind.Value, t, target);
        }
    }

    public static void Blend(AnimPose a, AnimPose b, float t, AnimPose dest)
    {
        t = MathUtil.Clamp01(t);
        for (int i = 0; i < dest.Count; i++)
        {
            if (dest.Targets[i].Kind == AnimPropertyKind.LocalRotation)
            {
                var q = Quaternion.Slerp(a.Values[i].Rotation, b.Values[i].Rotation, t);
                dest.Values[i] = new AnimValue { Rotation = q.LengthSquared() > 1e-12f ? Quaternion.Normalize(q) : Quaternion.Identity };
            }
            else dest.Values[i] = new AnimValue { Vector = Vector3.Lerp(a.Values[i].Vector, b.Values[i].Vector, t) };
        }
    }

    /// <summary>Additive layer: adds the delta of <paramref name="layer"/> relative to the targets' default values on top of the base pose.</summary>
    public static void Additive(AnimPose basePose, AnimPose layer, float weight, AnimPose dest)
    {
        weight = MathUtil.Clamp01(weight);
        for (int i = 0; i < dest.Count; i++)
        {
            var target = dest.Targets[i];
            var b = basePose.Values[i]; var l = layer.Values[i];
            if (target.Kind == AnimPropertyKind.LocalRotation)
            {
                var delta = Quaternion.Normalize(l.Rotation * Quaternion.Inverse(target.DefaultRotation));
                var scaled = Quaternion.Slerp(Quaternion.Identity, delta, weight);
                dest.Values[i] = new AnimValue { Rotation = MathUtil.ApplyLocalDelta(b.Rotation, scaled) };
            }
            else if (target.Kind == AnimPropertyKind.LocalScale)
            {
                var def = target.DefaultVector;
                var ratio = new Vector3(def.X != 0 ? l.Vector.X / def.X : 1f, def.Y != 0 ? l.Vector.Y / def.Y : 1f, def.Z != 0 ? l.Vector.Z / def.Z : 1f);
                dest.Values[i] = new AnimValue { Vector = b.Vector * Vector3.Lerp(Vector3.One, ratio, weight) };
            }
            else dest.Values[i] = new AnimValue { Vector = b.Vector + (l.Vector - target.DefaultVector) * weight };
        }
    }
}
