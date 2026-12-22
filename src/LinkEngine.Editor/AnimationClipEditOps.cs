using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;

namespace LinkEngine.Editor;

/// <summary>
/// Pure editing operations on <see cref="AnimationClipData"/> used by the Animation panel (and covered by headless
/// self-tests). A clip is a list of property tracks (object path + localPosition/localRotation/localScale) whose keys
/// are sorted by time; vectors interpolate linearly and rotations use quaternion slerp.
/// </summary>
public static class AnimationClipEditOps
{
    public static float ClampTime(AnimationClipData clip, float time) => MathUtil.Clamp(time, 0f, MathF.Max(0f, clip?.Duration ?? 0f));

    /// <summary>Wraps a playback time into [0, Duration) for looping clips, otherwise clamps it.</summary>
    public static float WrapOrClampTime(AnimationClipData clip, float time)
    {
        float d = clip?.Duration ?? 0f; if (d <= 1e-5f) return 0f;
        if (clip.Loop) { float t = time % d; return t < 0f ? t + d : t; }
        return MathUtil.Clamp(time, 0f, d);
    }

    // ---------------- frame helpers (Unity's dope sheet is frame based: keys/playhead snap to 1 / FrameRate)
    public static float Fps(AnimationClipData clip) => MathF.Max(1f, clip?.FrameRate ?? 30f);

    /// <summary>Snaps a time to the nearest frame boundary of the clip (clamped to [0, Duration]).</summary>
    public static float SnapToFrame(AnimationClipData clip, float time)
    {
        float fps = Fps(clip); float d = MathF.Max(0f, clip?.Duration ?? 0f);
        return MathUtil.Clamp(MathF.Round(time * fps) / fps, 0f, d);
    }

    public static int FrameOf(AnimationClipData clip, float time) => (int)MathF.Round(MathF.Max(0f, time) * Fps(clip));
    public static float FrameTime(AnimationClipData clip, int frame) => MathUtil.Clamp(frame / Fps(clip), 0f, MathF.Max(0f, clip?.Duration ?? 0f));
    public static int TotalFrames(AnimationClipData clip) => (int)MathF.Round(MathF.Max(0f, clip?.Duration ?? 0f) * Fps(clip));

    /// <summary>Index of the key closest to <paramref name="time"/> within <paramref name="tolerance"/>, or -1.</summary>
    public static int FindKeyNear(AnimPropertyTrackData track, float time, float tolerance)
    {
        int best = -1; float bestD = tolerance;
        for (int i = 0; i < KeyCount(track); i++) { float d = MathF.Abs(KeyTime(track, i) - time); if (d <= bestD) { bestD = d; best = i; } }
        return best;
    }

    /// <summary>Stable reference to a key object (Vector3Key / QuaternionKey) so selection survives re-sorting.</summary>
    public static object KeyRef(AnimPropertyTrackData track, int keyIndex)
    {
        if (track == null || keyIndex < 0 || keyIndex >= KeyCount(track)) return null;
        return IsRotationTrack(track) ? track.RotationKeys[keyIndex] : track.VectorKeys[keyIndex];
    }
    public static float KeyRefTime(object keyRef) => keyRef is Vector3Key v ? v.Time : keyRef is QuaternionKey q ? q.Time : 0f;
    public static void SetKeyRefTime(object keyRef, float time) { if (keyRef is Vector3Key v) v.Time = time; else if (keyRef is QuaternionKey q) q.Time = time; }
    public static int IndexOfKeyRef(AnimPropertyTrackData track, object keyRef)
    {
        if (track == null || keyRef == null) return -1;
        if (IsRotationTrack(track)) return track.RotationKeys.FindIndex(k => ReferenceEquals(k, keyRef));
        return track.VectorKeys.FindIndex(k => ReferenceEquals(k, keyRef));
    }
    public static void SortKeys(AnimPropertyTrackData track)
    {
        if (track == null) return;
        if (track.RotationKeys.Count > 1) track.RotationKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
        if (track.VectorKeys.Count > 1) track.VectorKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    public static bool IsRotationTrack(AnimPropertyTrackData track) => track != null && track.Property == AnimProperties.LocalRotation;
    public static AnimPropertyKind? KindOf(AnimPropertyTrackData track) => track == null ? null : AnimPropertyTarget.PropertyToKind(track.Property);
    public static int KeyCount(AnimPropertyTrackData track) => track == null ? 0 : IsRotationTrack(track) ? track.RotationKeys.Count : track.VectorKeys.Count;

    public static float KeyTime(AnimPropertyTrackData track, int keyIndex)
    {
        if (track == null || keyIndex < 0) return 0f;
        if (IsRotationTrack(track)) return keyIndex < track.RotationKeys.Count ? track.RotationKeys[keyIndex].Time : 0f;
        return keyIndex < track.VectorKeys.Count ? track.VectorKeys[keyIndex].Time : 0f;
    }

    public static AnimValue KeyValue(AnimPropertyTrackData track, int keyIndex)
    {
        if (track == null || keyIndex < 0 || keyIndex >= KeyCount(track)) return default;
        if (IsRotationTrack(track)) return new AnimValue { Rotation = track.RotationKeys[keyIndex].Value };
        return new AnimValue { Vector = track.VectorKeys[keyIndex].Value };
    }

    public static void SetKeyValue(AnimPropertyTrackData track, int keyIndex, AnimValue value)
    {
        if (track == null || keyIndex < 0 || keyIndex >= KeyCount(track)) return;
        if (IsRotationTrack(track))
        {
            var q = value.Rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(value.Rotation) : Quaternion.Identity;
            track.RotationKeys[keyIndex].Value = q;
        }
        else track.VectorKeys[keyIndex].Value = value.Vector;
    }

    public static int FindTrack(AnimationClipData clip, string path, AnimPropertyKind kind)
    {
        if (clip == null) return -1;
        string property = AnimPropertyTarget.KindToProperty(kind); string p = path ?? "";
        for (int i = 0; i < clip.Tracks.Count; i++)
        {
            var tr = clip.Tracks[i];
            if (string.Equals(tr.Path ?? "", p, StringComparison.Ordinal) && string.Equals(tr.Property, property, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    /// <summary>
    /// Finds the (path, property) track, or creates it with a first key at <paramref name="time"/> holding the given
    /// default value (the object's current transform value). Returns the track index (-1 when the property is unknown).
    /// </summary>
    public static int EnsureTrack(AnimationClipData clip, string path, AnimPropertyKind kind, float time, Vector3 defaultVector, Quaternion defaultRotation)
    {
        if (clip == null) return -1;
        int existing = FindTrack(clip, path, kind); if (existing >= 0) return existing;
        var track = new AnimPropertyTrackData { Path = path ?? "", Property = AnimPropertyTarget.KindToProperty(kind) };
        clip.Tracks.Add(track);
        AddOrReplaceKey(track, time, new AnimValue { Vector = defaultVector, Rotation = defaultRotation }, clip.Duration);
        return clip.Tracks.Count - 1;
    }

    /// <summary>
    /// Samples a track at <paramref name="time"/> (clamped to the key range like PoseSampler). Properties without keys
    /// keep their fallback (the bound transform's rest value).
    /// </summary>
    public static AnimValue Sample(AnimPropertyTrackData track, float time, Vector3 fallbackVector, Quaternion fallbackRotation)
    {
        if (track == null || !track.Enabled) return new AnimValue { Vector = fallbackVector, Rotation = fallbackRotation };
        if (IsRotationTrack(track))
            return new AnimValue { Rotation = track.RotationKeys.Count > 0 ? PoseSampler.SampleQuaternion(track.RotationKeys, MathF.Max(0f, time), fallbackRotation) : fallbackRotation };
        return new AnimValue { Vector = track.VectorKeys.Count > 0 ? PoseSampler.SampleVector(track.VectorKeys, MathF.Max(0f, time), fallbackVector) : fallbackVector };
    }

    /// <summary>Inserts a key (sorted by time), or replaces the value of an existing key at the same time. Returns its index.</summary>
    public static int AddOrReplaceKey(AnimPropertyTrackData track, float time, AnimValue value, float duration)
    {
        if (track == null) return -1;
        time = MathUtil.Clamp(time, 0f, MathF.Max(0f, duration));
        if (IsRotationTrack(track))
        {
            var q = value.Rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(value.Rotation) : Quaternion.Identity;
            int existing = track.RotationKeys.FindIndex(k => MathF.Abs(k.Time - time) < 1e-3f);
            if (existing >= 0) { track.RotationKeys[existing].Time = time; track.RotationKeys[existing].Value = q; return SortRotationKeys(track.RotationKeys, track.RotationKeys[existing]); }
            var key = new QuaternionKey { Time = time, Value = q };
            track.RotationKeys.Add(key);
            return SortRotationKeys(track.RotationKeys, key);
        }
        else
        {
            int existing = track.VectorKeys.FindIndex(k => MathF.Abs(k.Time - time) < 1e-3f);
            if (existing >= 0) { track.VectorKeys[existing].Time = time; track.VectorKeys[existing].Value = value.Vector; return SortVectorKeys(track.VectorKeys, track.VectorKeys[existing]); }
            var key = new Vector3Key { Time = time, Value = value.Vector };
            track.VectorKeys.Add(key);
            return SortVectorKeys(track.VectorKeys, key);
        }
    }

    /// <summary>Moves a key to a new time (clamped to [0, duration] and rounded to milliseconds), keeping keys sorted. Returns the new index.</summary>
    public static int MoveKey(AnimPropertyTrackData track, int keyIndex, float newTime, float duration)
    {
        if (track == null || keyIndex < 0 || keyIndex >= KeyCount(track)) return -1;
        newTime = MathF.Round(MathUtil.Clamp(newTime, 0f, MathF.Max(0f, duration)) * 1000f) / 1000f;
        if (IsRotationTrack(track))
        {
            var key = track.RotationKeys[keyIndex]; key.Time = newTime;
            return SortRotationKeys(track.RotationKeys, key);
        }
        else
        {
            var key = track.VectorKeys[keyIndex]; key.Time = newTime;
            return SortVectorKeys(track.VectorKeys, key);
        }
    }

    public static bool DeleteKey(AnimPropertyTrackData track, int keyIndex)
    {
        if (track == null || keyIndex < 0 || keyIndex >= KeyCount(track)) return false;
        if (IsRotationTrack(track)) track.RotationKeys.RemoveAt(keyIndex); else track.VectorKeys.RemoveAt(keyIndex);
        return true;
    }

    public static bool DeleteTrack(AnimationClipData clip, int trackIndex)
    {
        if (clip == null || trackIndex < 0 || trackIndex >= clip.Tracks.Count) return false;
        clip.Tracks.RemoveAt(trackIndex); return true;
    }

    /// <summary>Clamps every key time into [0, Duration] (used after the clip duration was shortened).</summary>
    public static void ClampKeys(AnimationClipData clip)
    {
        if (clip == null) return;
        float d = MathF.Max(0f, clip.Duration);
        foreach (var tr in clip.Tracks)
        {
            foreach (var k in tr.RotationKeys) k.Time = MathUtil.Clamp(k.Time, 0f, d);
            foreach (var k in tr.VectorKeys) k.Time = MathUtil.Clamp(k.Time, 0f, d);
            if (tr.RotationKeys.Count > 1) tr.RotationKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (tr.VectorKeys.Count > 1) tr.VectorKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
    }

    public static int TotalKeyCount(AnimationClipData clip) => clip?.Tracks == null ? 0 : clip.Tracks.Sum(KeyCount);

    /// <summary>Short label for a track's animated property ("Position" / "Rotation" / "Scale").</summary>
    public static string PropertyLabel(string property) => property switch
    {
        AnimProperties.LocalPosition => "Position", AnimProperties.LocalRotation => "Rotation", AnimProperties.LocalScale => "Scale",
        _ => property ?? ""
    };

    private static int SortVectorKeys(List<Vector3Key> keys, Vector3Key moved)
    {
        keys.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : 0);
        return keys.FindIndex(k => ReferenceEquals(k, moved));
    }
    private static int SortRotationKeys(List<QuaternionKey> keys, QuaternionKey moved)
    {
        keys.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : 0);
        return keys.FindIndex(k => ReferenceEquals(k, moved));
    }
}
