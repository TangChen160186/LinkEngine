using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Editor;
using Xunit;

namespace LinkEngine.Tests;

public class AnimationClipEditorTests : IDisposable
{
    private readonly string _root;

    public AnimationClipEditorTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LinkEngineTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "Assets"));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void EnsureTrack_Creates_Property_Track_With_One_Key_And_Reuses_Existing()
    {
        var clip = new AnimationClipData { Name = "Test", Duration = 2f, Loop = true };
        int i = AnimationClipEditOps.EnsureTrack(clip, "DoorRig/Door", AnimPropertyKind.LocalRotation, 0f, Vector3.Zero, Quaternion.Identity);
        Assert.Equal(0, i);
        Assert.Single(clip.Tracks);
        Assert.Equal("DoorRig/Door", clip.Tracks[0].Path);
        Assert.Equal(AnimProperties.LocalRotation, clip.Tracks[0].Property);
        Assert.Equal(1, AnimationClipEditOps.KeyCount(clip.Tracks[0]));
        Assert.Equal(0f, AnimationClipEditOps.KeyTime(clip.Tracks[0], 0));

        // same (path, property) returns the existing track; another property or path creates a new track
        Assert.Equal(0, AnimationClipEditOps.EnsureTrack(clip, "DoorRig/Door", AnimPropertyKind.LocalRotation, 1f, Vector3.Zero, Quaternion.Identity));
        Assert.Single(clip.Tracks);
        Assert.Equal(1, AnimationClipEditOps.EnsureTrack(clip, "DoorRig/Door", AnimPropertyKind.LocalPosition, 0f, new Vector3(1, 2, 3), Quaternion.Identity));
        Assert.Equal(2, AnimationClipEditOps.EnsureTrack(clip, "", AnimPropertyKind.LocalScale, 0f, Vector3.One, Quaternion.Identity));
        Assert.Equal(3, clip.Tracks.Count);
        Assert.Equal(3, AnimationClipEditOps.TotalKeyCount(clip));
        Assert.Equal(new Vector3(1, 2, 3), AnimationClipEditOps.KeyValue(clip.Tracks[1], 0).Vector);
        Assert.Equal(Vector3.One, AnimationClipEditOps.KeyValue(clip.Tracks[2], 0).Vector);
        Assert.Equal("", clip.Tracks[2].Path);
    }

    [Fact]
    public void Keys_Insert_Sorted_Replace_Same_Time_Move_And_Delete()
    {
        var tr = new AnimPropertyTrackData { Path = "Lift", Property = AnimProperties.LocalPosition };
        Assert.Equal(0, AnimationClipEditOps.AddOrReplaceKey(tr, 2f, new AnimValue { Vector = new Vector3(2, 0, 0) }, 4f));
        Assert.Equal(0, AnimationClipEditOps.AddOrReplaceKey(tr, 1f, new AnimValue { Vector = new Vector3(1, 0, 0) }, 4f)); // inserted before
        Assert.Equal(2, AnimationClipEditOps.AddOrReplaceKey(tr, 3f, new AnimValue { Vector = new Vector3(3, 0, 0) }, 4f));
        Assert.Equal(3, AnimationClipEditOps.KeyCount(tr));
        Assert.Equal(1f, AnimationClipEditOps.KeyTime(tr, 0));
        Assert.Equal(2f, AnimationClipEditOps.KeyTime(tr, 1));
        Assert.Equal(3f, AnimationClipEditOps.KeyTime(tr, 2));

        // adding at an existing time replaces the value in place
        Assert.Equal(1, AnimationClipEditOps.AddOrReplaceKey(tr, 2f, new AnimValue { Vector = new Vector3(9, 9, 9) }, 4f));
        Assert.Equal(3, AnimationClipEditOps.KeyCount(tr));
        Assert.Equal(new Vector3(9, 9, 9), AnimationClipEditOps.KeyValue(tr, 1).Vector);

        // moving past the next key re-sorts and returns the new index; times clamp to [0, Duration]
        int moved = AnimationClipEditOps.MoveKey(tr, 1, 3.5f, 4f);
        Assert.Equal(2, moved);
        Assert.Equal(3.5f, AnimationClipEditOps.KeyTime(tr, 2));
        Assert.Equal(2, AnimationClipEditOps.MoveKey(tr, 2, 99f, 4f));
        Assert.Equal(4f, AnimationClipEditOps.KeyTime(tr, 2));
        Assert.Equal(0, AnimationClipEditOps.MoveKey(tr, 2, -5f, 4f));
        Assert.Equal(0f, AnimationClipEditOps.KeyTime(tr, 0));

        // rotation keys behave the same way
        var rot = new AnimPropertyTrackData { Path = "", Property = AnimProperties.LocalRotation };
        AnimationClipEditOps.AddOrReplaceKey(rot, 0f, new AnimValue { Rotation = Quaternion.Identity }, 1f);
        AnimationClipEditOps.AddOrReplaceKey(rot, 0.5f, new AnimValue { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f) }, 1f);
        Assert.Equal(2, AnimationClipEditOps.KeyCount(rot));
        Assert.True(AnimationClipEditOps.DeleteKey(rot, 0));
        Assert.Equal(1, AnimationClipEditOps.KeyCount(rot));
        Assert.Equal(0.5f, AnimationClipEditOps.KeyTime(rot, 0));
        Assert.False(AnimationClipEditOps.DeleteKey(rot, 5));
    }

    [Fact]
    public void Sampling_Interpolates_Linearly_And_ClampKeys_Fits_Shorter_Duration()
    {
        var clip = new AnimationClipData { Name = "Move", Duration = 2f, Loop = true };
        int ti = AnimationClipEditOps.EnsureTrack(clip, "Lift", AnimPropertyKind.LocalPosition, 0f, Vector3.Zero, Quaternion.Identity);
        var tr = clip.Tracks[ti];
        AnimationClipEditOps.AddOrReplaceKey(tr, 2f, new AnimValue { Vector = new Vector3(4, 0, 0) }, clip.Duration);
        var mid = AnimationClipEditOps.Sample(tr, 0.5f, Vector3.Zero, Quaternion.Identity);
        Assert.InRange(mid.Vector.X, 0.99f, 1.01f);
        Assert.InRange(mid.Vector.Y, -0.01f, 0.01f);

        // editing a key value changes the curve immediately
        AnimationClipEditOps.SetKeyValue(tr, 0, new AnimValue { Vector = new Vector3(-2, 0, 0) });
        Assert.InRange(AnimationClipEditOps.Sample(tr, 1f, Vector3.Zero, Quaternion.Identity).Vector.X, 0.99f, 1.01f);

        // extra key beyond a shortened duration is clamped and the keys stay sorted
        AnimationClipEditOps.AddOrReplaceKey(tr, 1.5f, new AnimValue { Vector = new Vector3(10, 0, 0) }, clip.Duration);
        clip.Duration = 1.25f; AnimationClipEditOps.ClampKeys(clip);
        Assert.Equal(3, AnimationClipEditOps.KeyCount(tr));
        Assert.Equal(1.25f, AnimationClipEditOps.KeyTime(tr, 1));
        Assert.Equal(1.25f, AnimationClipEditOps.KeyTime(tr, 2));
        // sampling beyond the key range clamps to the last key (PoseSampler semantics)
        float beyond = AnimationClipEditOps.Sample(tr, 99f, Vector3.Zero, Quaternion.Identity).Vector.X;
        Assert.True(MathF.Abs(beyond - 4f) < 0.01f || MathF.Abs(beyond - 10f) < 0.01f, "sampling past the last key must hold the final key value");

        Assert.True(AnimationClipEditOps.DeleteTrack(clip, 0));
        Assert.Equal(0, clip.Tracks.Count);
    }

    [Fact]
    public void Disabled_Track_Is_Skipped_When_Sampling()
    {
        var clip = new AnimationClipData { Name = "Disabled", Duration = 1f };
        var tr = new AnimPropertyTrackData { Path = "Lift", Property = AnimProperties.LocalPosition };
        clip.Tracks.Add(tr);
        AnimationClipEditOps.AddOrReplaceKey(tr, 0f, new AnimValue { Vector = new Vector3(5, 0, 0) }, clip.Duration);
        Assert.True(tr.Enabled);
        Assert.InRange(AnimationClipEditOps.Sample(tr, 0.5f, Vector3.Zero, Quaternion.Identity).Vector.X, 4.99f, 5.01f);

        tr.Enabled = false;
        Assert.InRange(AnimationClipEditOps.Sample(tr, 0.5f, Vector3.Zero, Quaternion.Identity).Vector.X, -0.01f, 0.01f);

        // the runtime sampler leaves the target default when the track is disabled (same as an un-animated property)
        var target = new AnimPropertyTarget { Path = "Lift", Kind = AnimPropertyKind.LocalPosition, DefaultVector = new Vector3(1, 2, 3) };
        var pose = new AnimPose(new[] { target });
        PoseSampler.Sample(pose, clip, 0.5f, new[] { 0 });
        Assert.InRange(pose.Values[0].Vector.X, 0.99f, 1.01f);
        Assert.InRange(pose.Values[0].Vector.Y, 1.99f, 2.01f);
        tr.Enabled = true;
        PoseSampler.Sample(pose, clip, 0.5f, new[] { 0 });
        Assert.InRange(pose.Values[0].Vector.X, 4.99f, 5.01f);
    }

    [Fact]
    public void Frame_Helpers_Snap_To_Frames_And_KeyRefs_Survive_Sorting()
    {
        var clip = new AnimationClipData { Name = "Frames", Duration = 2f, FrameRate = 10f };
        Assert.Equal(10f, AnimationClipEditOps.Fps(clip));
        Assert.Equal(20, AnimationClipEditOps.TotalFrames(clip));
        Assert.Equal(15, AnimationClipEditOps.FrameOf(clip, 1.5f));
        Assert.True(MathF.Abs(AnimationClipEditOps.FrameTime(clip, 15) - 1.5f) < 1e-5f);
        Assert.True(MathF.Abs(AnimationClipEditOps.SnapToFrame(clip, 0.27f) - 0.3f) < 1e-5f);   // 2.7 -> frame 3
        Assert.True(MathF.Abs(AnimationClipEditOps.SnapToFrame(clip, 99f) - 2f) < 1e-5f);      // clamped to Duration
        Assert.True(MathF.Abs(AnimationClipEditOps.SnapToFrame(clip, -1f)) < 1e-5f);

        var tr = new AnimPropertyTrackData { Path = "Lift", Property = AnimProperties.LocalPosition };
        AnimationClipEditOps.AddOrReplaceKey(tr, 0f, new AnimValue { Vector = new Vector3(1, 0, 0) }, clip.Duration);
        AnimationClipEditOps.AddOrReplaceKey(tr, 1f, new AnimValue { Vector = new Vector3(2, 0, 0) }, clip.Duration);
        object k0 = AnimationClipEditOps.KeyRef(tr, 0);
        // moving a key through its stable reference and re-sorting keeps the reference resolvable
        AnimationClipEditOps.SetKeyRefTime(k0, 1.5f);
        AnimationClipEditOps.SortKeys(tr);
        Assert.Equal(1, AnimationClipEditOps.IndexOfKeyRef(tr, k0));
        Assert.True(MathF.Abs(AnimationClipEditOps.KeyRefTime(k0) - 1.5f) < 1e-5f);
        Assert.Equal(1, AnimationClipEditOps.FindKeyNear(tr, 1.55f, 0.1f)); // keys are now 1.0 s (left) and 1.5 s (right)
        Assert.Equal(-1, AnimationClipEditOps.FindKeyNear(tr, 0.2f, 0.05f));
        Assert.True(AnimationClipEditOps.KeyRef(tr, 9) == null);
    }

    [Fact]
    public void Create_And_Save_AnimationClip_Roundtrips_Through_AssetDatabase()
    {
        var db = AssetDatabase.Open(_root, scan: true);
        var clipRef = db.CreateAnimationClip("Animation", "DoorSwing");
        Assert.False(clipRef.IsEmpty);
        var info = db.GetMainInfo(clipRef.Guid);
        Assert.NotNull(info);
        Assert.Equal(AssetType.AnimationClip, info.Type);
        Assert.Equal(".anim", info.Extension);
        Assert.True(File.Exists(info.FullPath));
        Assert.True(File.Exists(info.FullPath + ".meta"));
        Assert.True(File.Exists(info.ThumbnailPath));
        var clip = db.LoadClip(clipRef);
        Assert.NotNull(clip);
        Assert.Equal("DoorSwing", clip.Name);

        // edit: add a rotation track with two keys and change the duration
        int ti = AnimationClipEditOps.EnsureTrack(clip, "Door", AnimPropertyKind.LocalRotation, 0f, Vector3.Zero, Quaternion.Identity);
        AnimationClipEditOps.AddOrReplaceKey(clip.Tracks[ti], 1f, new AnimValue { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f) }, clip.Duration);
        clip.Duration = 1.5f;
        Assert.True(db.SaveAnimationClip(clipRef.Guid, clip));

        // asset identity survives the save; a fresh database scan reads the edits back
        var infoAfter = db.GetMainInfo(clipRef.Guid);
        Assert.Equal(info.FullPath, infoAfter.FullPath);
        Assert.True(File.Exists(info.ThumbnailPath));
        var db2 = AssetDatabase.Open(_root, scan: true);
        var again = db2.LoadClip(clipRef);
        Assert.NotNull(again);
        Assert.Equal(2, AnimationClipEditOps.KeyCount(again.Tracks[0]));
        Assert.InRange(again.Duration, 1.49f, 1.51f);

        // saving an extracted clip keeps its SourceGuid / SourceClip provenance
        var extracted = db2.CreateAsset(AssetType.AnimationClip, "Animation", "ModelClip", new AnimationClipAsset { SourceGuid = "source-model-guid", SourceClip = "Walk", Clip = new AnimationClipData { Name = "Walk", Duration = 1f } });
        var c2 = db2.LoadClip(extracted);
        c2.Duration = 2f;
        Assert.True(db2.SaveAnimationClip(extracted.Guid, c2));
        var wrapper = db2.LoadClipAsset(extracted.Guid);
        Assert.Equal("source-model-guid", wrapper.SourceGuid);
        Assert.Equal("Walk", wrapper.SourceClip);
        Assert.InRange(db2.LoadClip(extracted).Duration, 1.99f, 2.01f);
    }
}
