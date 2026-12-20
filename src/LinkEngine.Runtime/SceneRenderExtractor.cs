using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Runtime;

/// <summary>Bridges the high-level Scene/Component world to the scene-agnostic Rendering layer snapshot.</summary>
public static class SceneRenderExtractor
{
    public static RenderSceneSnapshot Extract(LScene scene, AssetDatabase db, float aspect, RenderCameraInfo cameraOverride = null)
    {
        var snapshot = new RenderSceneSnapshot();
        if (scene == null) return snapshot;
        // ---- lights
        foreach (var light in scene.FindComponents<Light>())
        {
            if (!light.GameObject.ActiveInHierarchy) continue;
            var lin = light.Color.ToLinear();
            snapshot.Lights.Add(new RenderLightInstance
            {
                Kind = light.Type switch { LightType.Directional => RenderLightKind.Directional, LightType.Spot => RenderLightKind.Spot, _ => RenderLightKind.Point },
                Position = light.Position, Direction = MathUtil.SafeNormalize(light.Direction),
                Color = new Vector3(lin.X, lin.Y, lin.Z), Intensity = light.Intensity, Range = light.Range,
                SpotAngle = light.SpotAngle, InnerSpotAngle = light.InnerSpotAngle, CastShadows = light.CastShadows
            });
        }
        // ---- renderables
        foreach (var go in scene.AllObjects())
        {
            if (!go.ActiveInHierarchy) continue;

            // Mesh Renderer + Mesh Filter: static mesh path. Like Unity, bone weights are never evaluated here — a
            // skinned mesh asset assigned to a Mesh Filter is drawn as a plain mesh without deformation.
            var mr = go.GetComponent<MeshRenderer>();
            var mf = go.GetComponent<MeshFilter>();
            if (mr != null && mr.Enabled && mf != null && mf.Enabled)
            {
                var inst = new RenderableInstance { ModelMatrix = go.WorldMatrix, CastShadows = mr.CastShadows, MaterialOverrides = ReadOverrides(mr) };
                if (mf.IsBuiltin) { inst.IsBuiltin = true; inst.BuiltinMesh = mf.BuiltinMesh; }
                else { inst.ModelGuid = mf.ModelGuid; inst.MeshIndex = mf.MeshIndex; }
                snapshot.Renderables.Add(inst);
            }

            // Skinned Mesh Renderer: the only skinned path. Deformation comes from the scene Transforms it references
            // as bones (an Animator simply animates those Transforms; the renderer does not depend on any Animator).
            var smr = go.GetComponent<SkinnedMeshRenderer>();
            if (smr != null && smr.Enabled && smr.HasMesh)
            {
                var model = db?.LoadModel(smr.ModelGuid);
                if (model != null && model.Meshes.Count > 0)
                {
                    int index = Math.Clamp(smr.MeshIndex, 0, model.Meshes.Count - 1);
                    var inst = new RenderableInstance { ModelGuid = smr.ModelGuid, MeshIndex = index, ModelMatrix = go.WorldMatrix, CastShadows = smr.CastShadows, MaterialOverrides = ReadOverrides(smr) };
                    var palette = ComputeSkinMatrices(smr, db);
                    if (palette != null) { inst.Skinned = true; inst.SkinMatrices = palette; }
                    snapshot.Renderables.Add(inst);
                }
            }
        }
        // ---- camera
        if (cameraOverride != null) snapshot.Camera = cameraOverride;
        else
        {
            var cam = scene.GetMainCamera();
            if (cam != null)
                snapshot.Camera = RenderCameraInfo.FromPositionRotation(cam.Transform.Position, cam.Transform.Rotation, cam.FieldOfView, MathF.Max(0.01f, aspect), cam.NearClip, cam.FarClip, cam.GameObject?.Name ?? "Main Camera");
        }
        return snapshot;
    }

    private static AssetRef[] ReadOverrides(Renderer renderer)
    {
        var list = renderer.Materials;
        var overrides = new AssetRef[list?.Count ?? 0];
        for (int i = 0; i < overrides.Length; i++) overrides[i] = string.IsNullOrEmpty(list[i]) ? AssetRef.None : AssetRef.Parse(list[i]);
        return overrides;
    }

    /// <summary>
    /// Unity-style skin palette for a Skinned Mesh Renderer, computed from the scene bone Transforms:
    /// skin[i] = postScale(inverseBind[i] * boneWorld[i] * inverse(rendererWorld)), where inverseBind maps model-space
    /// vertices into bind space and the post scale folds the import scale into the linear rows. Returns null when the
    /// mesh is not skinned or any joint transform is unassigned — the mesh then draws in its bind pose.
    /// </summary>
    public static Matrix4x4[] ComputeSkinMatrices(SkinnedMeshRenderer smr, AssetDatabase db = null)
    {
        if (smr == null || smr.GameObject == null || !smr.HasMesh) return null;
        db ??= AssetDatabase.Current;
        var model = db?.LoadModel(smr.ModelGuid);
        var mesh = model != null && model.Meshes.Count > 0 ? model.Meshes[Math.Clamp(smr.MeshIndex, 0, model.Meshes.Count - 1)] : null;
        var skeleton = model?.Skeleton;
        if (mesh == null || !mesh.Skinned || skeleton == null || skeleton.Bones.Count == 0) return null;
        int count = skeleton.Bones.Count;
        var boneWorld = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
        {
            var bone = smr.ResolveBone(i);
            if (bone == null) return null;
            boneWorld[i] = bone.WorldMatrix;
        }
        if (!Matrix4x4.Invert(smr.GameObject.WorldMatrix, out var invRenderer)) invRenderer = Matrix4x4.Identity;
        float post = skeleton.SkinPostScale;
        var palette = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
        {
            var m = skeleton.Bones[i].InverseBindRow * boneWorld[i] * invRenderer;
            if (post != 1f)
            {
                m.M11 *= post; m.M12 *= post; m.M13 *= post; m.M14 *= post;
                m.M21 *= post; m.M22 *= post; m.M23 *= post; m.M24 *= post;
                m.M31 *= post; m.M32 *= post; m.M33 *= post; m.M34 *= post;
            }
            palette[i] = m;
        }
        return palette;
    }
}
