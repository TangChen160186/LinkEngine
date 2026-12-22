using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using Xunit;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Tests;

/// <summary>
/// Unity-alignment checks for the animation architecture: bones are scene Transforms, SkinnedMeshRenderer is the only
/// skinned path and skins from its bone Transforms, MeshRenderer + MeshFilter never skins, and an Animator binds clip
/// curves by object path relative to its GameObject and writes the animated properties back into those Transforms.
/// </summary>
public class UnityAnimationAlignmentTests : IDisposable
{
    private readonly string _root;

    public UnityAnimationAlignmentTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LinkEngineTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "Assets"));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private static string FoxSource => @"E:\LinkEngine\samples\StarterProject\Assets\Models\Fox.glb";

    private (AssetDatabase db, ModelArtifact model, AssetRef modelRef) OpenFox()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Assets", "Models"));
        File.Copy(FoxSource, Path.Combine(_root, "Assets", "Models", "Fox.glb"), true);
        var db = AssetDatabase.Open(_root, scan: true);
        var info = db.MainAssets.First(a => a.Type == AssetType.Model);
        return (db, db.LoadModel(info.Guid), new AssetRef(info.Guid));
    }

    [Fact]
    public void FindInHierarchy_Resolves_Unity_Object_Paths()
    {
        var scene = new LScene("Paths");
        var a = scene.CreateGameObject("A");
        var b = scene.CreateGameObject("B", a);
        var c = scene.CreateGameObject("C", b);
        Assert.Same(a, a.FindInHierarchy(""));
        Assert.Same(c, a.FindInHierarchy("B/C"));
        Assert.Same(b, a.FindTransformByPath("B")?.GameObject);
        Assert.Null(a.FindInHierarchy("B/X"));
        Assert.Null(a.FindInHierarchy("C"));
    }

    [Fact]
    public void Animated_Transform_Writes_Do_Not_Mark_The_Scene_Dirty()
    {
        var scene = new LScene("SilentWrites");
        var go = scene.CreateGameObject("Bone");
        scene.IsDirty = false;
        go.Transform.SetLocalPositionAnimated(new Vector3(1, 2, 3));
        go.Transform.SetLocalRotationAnimated(Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f));
        go.Transform.SetLocalScaleAnimated(new Vector3(2, 2, 2));
        Assert.Equal(new Vector3(1, 2, 3), go.Transform.LocalPosition);
        Assert.False(scene.IsDirty); // animation write-back must not dirty the scene or fire hierarchy events each frame
        // an ordinary edit still notifies
        go.Transform.LocalPosition = Vector3.Zero;
        Assert.True(scene.IsDirty);
    }

    [Fact]
    public void Model_Instantiator_Builds_Unity_Style_Hierarchy_And_Clip_Paths_Resolve()
    {
        if (!File.Exists(FoxSource)) return;
        var (db, model, modelRef) = OpenFox();
        var scene = new LScene("Inst");
        var fox = ModelInstantiator.Instantiate(scene, model, modelRef, new Vector3(1, 0, 2));
        Assert.NotNull(fox);

        // root object: SkinnedMeshRenderer + Animator, no Mesh Filter / Mesh Renderer (Unity model-prefab layout)
        var smr = fox.GetComponent<SkinnedMeshRenderer>();
        Assert.NotNull(smr);
        Assert.Equal("mesh:0", smr.MeshSubKey);
        Assert.Equal(24, smr.Bones.Count);
        Assert.Equal("root/_rootJoint", smr.RootBone);
        for (int i = 0; i < smr.Bones.Count; i++) Assert.NotNull(smr.ResolveBone(i));
        Assert.Null(fox.GetComponent<MeshFilter>());
        Assert.Null(fox.GetComponent<MeshRenderer>());
        Assert.NotNull(fox.GetComponent<AnimatorComponent>());
        Assert.Null(fox.GetComponent<AnimatorComponent>().Runtime);

        // bones are ordinary child Transforms under the model root, mirroring the glTF node hierarchy
        var hips = fox.FindTransformByPath("root/_rootJoint/b_Root_00/b_Hip_01");
        Assert.NotNull(hips);
        Assert.True(hips.GameObject.IsDescendantOf(fox));
        Assert.Equal(23, fox.Descendants().Count(d => d.Name.StartsWith("b_"))); // 24 joints: _rootJoint + 23 b_* bones

        // every clip curve path addresses a transform below the Animator object (Unity property-path binding)
        foreach (var clip in model.Animations)
        {
            Assert.True(clip.Tracks.Count > 0);
            foreach (var tr in clip.Tracks)
            {
                Assert.True(AnimPropertyTarget.PropertyToKind(tr.Property) != null, $"unexpected property {tr.Property}");
                Assert.True(fox.FindTransformByPath(tr.Path) != null, $"missing object path '{tr.Path}' in clip '{clip.Name}'");
            }
        }
        // translation curves are imported in the same (source) units as the node rest translations — the import scale
        // lives on the scene-root node, so curves and rest pose share one space
        var walk = model.Animations.First(a => a.Name == "Walk");
        var hipPos = walk.Tracks.First(t => t.Path.EndsWith("b_Hip_01") && t.Property == AnimProperties.LocalPosition);
        var restHip = fox.FindTransformByPath(hipPos.Path).LocalPosition;
        Assert.True(MathF.Abs(hipPos.VectorKeys[0].Value.Length() - restHip.Length()) < 5f,
            "translation keys should be in the same units as the instanced bone transforms");
        // scene-root nodes carry the uniform import scale (0.02 for the Fox sample), bones keep source units
        Assert.InRange(MathF.Abs(fox.FindTransformByPath("root").LocalScale.X - model.ImportScale), 0f, 1e-5f);
        Assert.InRange(restHip.Length(), 30f, 80f);
    }

    [Fact]
    public void SkinnedMeshRenderer_Skins_From_Bone_Transforms_Without_Any_Animator()
    {
        if (!File.Exists(FoxSource)) return;
        var (db, model, modelRef) = OpenFox();
        var scene = new LScene("Skin");
        var fox = ModelInstantiator.Instantiate(scene, model, modelRef, new Vector3(1.5f, 0, -2));
        fox.Transform.LocalRotation = Quaternion.CreateFromYawPitchRoll(0.7f, 0, 0);
        var smr = fox.GetComponent<SkinnedMeshRenderer>();
        // remove the Animator entirely: skinning must not depend on one
        var ac = fox.GetComponent<AnimatorComponent>(); if (ac != null) fox.RemoveComponent(ac);

        var snap = SceneRenderExtractor.Extract(scene, db, 16f / 9f);
        var inst = Assert.Single(snap.Renderables);
        Assert.True(inst.Skinned);
        Assert.NotNull(inst.SkinMatrices);
        Assert.Equal(24, inst.SkinMatrices.Length);
        // bind pose at rest (any root placement): every joint matrix collapses to identity
        for (int i = 0; i < 24; i++)
        {
            var m = inst.SkinMatrices[i];
            Assert.InRange(MathF.Abs(m.M11 - 1f), 0f, 1e-3f); Assert.InRange(MathF.Abs(m.M22 - 1f), 0f, 1e-3f); Assert.InRange(MathF.Abs(m.M33 - 1f), 0f, 1e-3f);
            Assert.InRange(m.M41, -1e-3f, 1e-3f); Assert.InRange(m.M42, -1e-3f, 1e-3f); Assert.InRange(m.M43, -1e-3f, 1e-3f);
        }

        // rotating a bone scene Transform changes the palette immediately — no Animator involved
        int spineIdx = model.Skeleton.Bones.FindIndex(b => b.Name == "b_Spine01_02");
        Assert.True(spineIdx > 0);
        var spine = smr.ResolveBone(spineIdx);
        spine.LocalRotation = MathUtil.ApplyLocalDelta(spine.LocalRotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.6f));
        var palette = SceneRenderExtractor.ComputeSkinMatrices(smr, db);
        Assert.NotNull(palette);
        var sm = palette[spineIdx];
        float change = MathF.Abs(sm.M11 - 1f) + MathF.Abs(sm.M22 - 1f) + MathF.Abs(sm.M12) + MathF.Abs(sm.M21) + MathF.Abs(sm.M41) + MathF.Abs(sm.M42) + MathF.Abs(sm.M43);
        Assert.True(change > 1e-2f, "the skin matrix must follow the rotated bone transform");
        // ... and the extractor picks the updated palette up
        var moved = Assert.Single(SceneRenderExtractor.Extract(scene, db, 16f / 9f).Renderables);
        Assert.True(moved.Skinned && moved.SkinMatrices != null);
        Assert.True(MathF.Abs(moved.SkinMatrices[spineIdx].M41) + MathF.Abs(moved.SkinMatrices[spineIdx].M42) + MathF.Abs(moved.SkinMatrices[spineIdx].M43) + MathF.Abs(moved.SkinMatrices[spineIdx].M11 - 1f) > 1e-2f);

        // missing bone bindings fall back to the static bind pose (no skinning flag)
        smr.Bones[3] = "root/does_not_exist";
        var broken = Assert.Single(SceneRenderExtractor.Extract(scene, db, 16f / 9f).Renderables);
        Assert.False(broken.Skinned);
        Assert.Null(SceneRenderExtractor.ComputeSkinMatrices(smr, db));
    }

    [Fact]
    public void Animator_Empty_Path_Animates_The_Animator_Objects_Own_Transform()
    {
        var db = AssetDatabase.Open(_root, scan: true);
        var clip = new AnimationClipData { Name = "Spin", Duration = 1f, Loop = true };
        clip.Tracks.Add(new AnimPropertyTrackData
        {
            Path = "", Property = AnimProperties.LocalRotation,
            RotationKeys = { new QuaternionKey { Time = 0f, Value = Quaternion.Identity }, new QuaternionKey { Time = 1f, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f) } }
        });
        var clipRef = db.CreateAsset(AssetType.AnimationClip, "Animation", "Spin", new AnimationClipAsset { Clip = clip });
        var ctrl = new AnimatorControllerData { Name = "SelfCtrl" };
        var st = ctrl.AddState("Spin", clipRef.Key, 0, 0); ctrl.BaseLayer.DefaultStateId = st.Id;
        var ctrlRef = db.CreateAnimatorController("Animation", "SelfCtrl", ctrl);

        var scene = new LScene("SelfAnim");
        var spinner = scene.CreateGameObject("Spinner");
        var ac = spinner.AddComponent<AnimatorComponent>(); ac.ControllerGuid = ctrlRef.Guid;
        var rt = ac.CreateRuntime(db);
        Assert.NotNull(rt);
        Assert.Equal(1, rt.TargetCount);
        Assert.True(rt.Targets[0].Resolved);
        rt.Update(0.5f); // half of the 1s clip: half of the 90 degree turn
        var expected = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.25f);
        Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(spinner.Transform.LocalRotation), expected)) > 0.999f,
            "an empty track path must address the Animator's own Transform");
    }

    [Fact]
    public void MeshRenderer_With_A_Skinned_Mesh_Asset_Is_Never_Skinned()
    {
        if (!File.Exists(FoxSource)) return;
        var (db, model, modelRef) = OpenFox();
        var scene = new LScene("Static");
        var go = scene.CreateGameObject("StaticFox");
        var mf = go.AddComponent<MeshFilter>(); mf.SetModel(modelRef, new AssetRef(modelRef.Guid, "mesh:0"));
        go.AddComponent<MeshRenderer>();
        go.AddComponent<AnimatorComponent>(); // even with an Animator on the same object, Mesh Renderer never skins
        var inst = Assert.Single(SceneRenderExtractor.Extract(scene, db, 16f / 9f).Renderables);
        Assert.False(inst.Skinned);
        Assert.Null(inst.SkinMatrices);
        Assert.Equal("mesh:0", mf.MeshSubKey);
    }

    [Fact]
    public void Animator_Drives_Scene_Bone_Transforms_Through_Clip_Paths()
    {
        if (!File.Exists(FoxSource)) return;
        var (db, model, modelRef) = OpenFox();
        var ctrl = new AnimatorControllerData { Name = "FoxAlignment" };
        ctrl.Parameters.Add(new AnimatorParameterData { Name = "Speed", Type = AnimatorParameterType.Float });
        var walkClip = db.MainAssets.First(a => a.Type == AssetType.AnimationClip && a.Name == "Walk");
        var walk = ctrl.AddState("Walk", new AssetRef(walkClip.Guid).Key, 0, 0);
        ctrl.BaseLayer.DefaultStateId = walk.Id;
        var ctrlRef = db.CreateAnimatorController("Animation", "FoxAlignment", ctrl);

        var scene = new LScene("Anim");
        var fox = ModelInstantiator.Instantiate(scene, model, modelRef, Vector3.Zero);
        var ac = fox.GetComponent<AnimatorComponent>(); ac.ControllerGuid = ctrlRef.Guid;
        var hips = fox.FindTransformByPath("root/_rootJoint/b_Root_00/b_Hip_01");
        var restLocal = hips.LocalRotation;
        scene.IsDirty = false;

        using var world = new RuntimeWorld(scene, db);
        Assert.Single(world.Animators);
        Assert.Equal(21, world.Animators[0].Runtime.TargetCount); // Walk: 20 localRotation + 1 localPosition tracks
        Assert.Equal("Walk", world.Animators[0].Runtime.CurrentStateName);
        for (int i = 0; i < 8; i++) world.Update(1f / 60f);

        // the Animator wrote the sampled clip values into the scene bone Transform ...
        float dot = MathF.Abs(Quaternion.Dot(Quaternion.Normalize(hips.LocalRotation), Quaternion.Normalize(restLocal)));
        Assert.True(dot < 0.9999f, "Walk clip should pose the hip bone Transform");
        // ... without dirtying the scene, and the SkinnedMeshRenderer deforms from those transforms
        Assert.False(scene.IsDirty);
        var palette = SceneRenderExtractor.ComputeSkinMatrices(fox.GetComponent<SkinnedMeshRenderer>(), db);
        Assert.NotNull(palette);
        int hipIndex = model.Skeleton.Bones.FindIndex(b => b.Name == "b_Hip_01");
        Assert.True(hipIndex >= 0);
        var hm = palette[hipIndex];
        Assert.True(MathF.Abs(hm.M11 - 1f) + MathF.Abs(hm.M22 - 1f) + MathF.Abs(hm.M12) + MathF.Abs(hm.M33 - 1f) + MathF.Abs(hm.M41) + MathF.Abs(hm.M42) + MathF.Abs(hm.M43) > 1e-2f,
            "the animated bone transforms should deform the mesh");
    }
}
