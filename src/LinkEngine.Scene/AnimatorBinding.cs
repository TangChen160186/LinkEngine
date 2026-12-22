using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;

namespace LinkEngine.Scene;

/// <summary>
/// Builds an AnimatorRuntime for a scene object the Unity way: every (object path, property) pair referenced by the
/// controller's clips is bound to the Transform found at that path below the Animator's GameObject; the runtime then
/// writes sampled values straight back into those Transform properties.
/// </summary>
public static class AnimatorBinding
{
    public static AnimatorRuntime CreateRuntime(AnimatorComponent animator, AssetDatabase db)
    {
        if (animator == null || animator.GameObject == null || db == null) return null;
        var data = db.LoadController(animator.ControllerRef);
        if (data == null) return null;
        data.EnsureValid();
        var go = animator.GameObject;
        var targets = new List<AnimPropertyTarget>();
        var seen = new HashSet<(string Path, AnimPropertyKind Kind)>();
        foreach (var layer in data.Layers)
        foreach (var state in layer.States)
        {
            var clip = ResolveClipRef(db, state.Clip);
            if (clip == null) continue;
            foreach (var track in clip.Tracks)
            {
                var kind = AnimPropertyTarget.PropertyToKind(track.Property);
                if (kind == null) continue;
                // an empty path addresses the Animator's own GameObject (Unity semantics)
                string path = track.Path ?? "";
                if (!seen.Add((path, kind.Value))) continue;
                targets.Add(CreateTarget(go, path, kind.Value));
            }
        }

        var rootBone = ResolveRootBone(go, db);
        Func<Matrix4x4> rootProvider = null;
        if (rootBone != null)
        {
            rootProvider = () =>
            {
                var boneWorld = rootBone.WorldMatrix;
                return Matrix4x4.Invert(go.WorldMatrix, out var inv) ? boneWorld * inv : boneWorld;
            };
        }
        return new AnimatorRuntime(data, targets, clipRef => AnimatorComponent.ResolveClip(db, clipRef), rootProvider);
    }

    private static AnimationClipData ResolveClipRef(AssetDatabase db, string clip)
    {
        if (string.IsNullOrEmpty(clip)) return null;
        try { return db.LoadClip(clip); } catch { return null; }
    }

    private static AnimPropertyTarget CreateTarget(GameObject root, string path, AnimPropertyKind kind)
    {
        var transform = root.FindTransformByPath(path);
        var target = new AnimPropertyTarget { Path = path, Kind = kind };
        if (transform == null)
        {
            Logger.Warn($"Animator on '{root.Name}': no object at path '{path}' for {AnimPropertyTarget.KindToProperty(kind)}; binding skipped.", "Animation");
            return target;
        }
        switch (kind)
        {
            case AnimPropertyKind.LocalPosition:
                target.DefaultVector = transform.LocalPosition;
                target.SetVector = v => transform.SetLocalPositionAnimated(v);
                break;
            case AnimPropertyKind.LocalRotation:
                target.DefaultRotation = transform.LocalRotation;
                target.SetRotation = q => transform.SetLocalRotationAnimated(q);
                break;
            default:
                target.DefaultVector = transform.LocalScale;
                target.SetVector = v => transform.SetLocalScaleAnimated(v);
                break;
        }
        return target;
    }

    /// <summary>
    /// Root-motion source: the skeleton's root bone when a SkinnedMeshRenderer on the Animator object (or a descendant)
    /// is bound to the model skeleton. Root motion uses the bone's motion relative to the Animator's GameObject.
    /// </summary>
    public static Transform ResolveRootBone(GameObject go, AssetDatabase db)
    {
        if (go == null) return null;
        var smr = go.GetComponent<SkinnedMeshRenderer>();
        if (smr == null) foreach (var d in go.Descendants()) { smr = d.GetComponent<SkinnedMeshRenderer>(); if (smr != null) break; }
        if (smr == null) return null;
        var model = db?.LoadModel(smr.ModelGuid);
        if (model?.Skeleton == null) return null;
        return smr.ResolveBone(model.Skeleton.RootBone) ?? smr.ResolveRootBone();
    }
}
