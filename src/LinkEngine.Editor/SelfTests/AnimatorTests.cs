using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using Xunit;

namespace LinkEngine.Tests;

public class AnimatorTests
{
    /// <summary>Stand-in for a scene Transform: the runtime only sees property targets (path + property + setters).</summary>
    private sealed class FakeNode
    {
        public string Path = "";
        public Vector3 LocalPosition; public Quaternion LocalRotation = Quaternion.Identity; public Vector3 LocalScale = Vector3.One;
    }

    private sealed class FakeScene
    {
        public readonly Dictionary<string, FakeNode> Nodes = new();
        public FakeNode Add(string path, Vector3? pos = null, Quaternion? rot = null, Vector3? scale = null)
        {
            var n = new FakeNode { Path = path, LocalPosition = pos ?? Vector3.Zero, LocalRotation = rot ?? Quaternion.Identity, LocalScale = scale ?? Vector3.One };
            Nodes[path] = n; return n;
        }
        public AnimPropertyTarget Position(string path) { var n = Nodes[path]; return new AnimPropertyTarget { Path = path, Kind = AnimPropertyKind.LocalPosition, DefaultVector = n.LocalPosition, SetVector = v => n.LocalPosition = v }; }
        public AnimPropertyTarget Rotation(string path) { var n = Nodes[path]; return new AnimPropertyTarget { Path = path, Kind = AnimPropertyKind.LocalRotation, DefaultRotation = n.LocalRotation, SetRotation = q => n.LocalRotation = q }; }
        public AnimPropertyTarget Scale(string path) { var n = Nodes[path]; return new AnimPropertyTarget { Path = path, Kind = AnimPropertyKind.LocalScale, DefaultVector = n.LocalScale, SetVector = v => n.LocalScale = v }; }
    }

    private static FakeScene TwoNodeScene()
    {
        var s = new FakeScene();
        s.Add("root");
        s.Add("root/child", pos: new Vector3(0, 1, 0));
        return s;
    }

    private static AnimationClipData Clip(string name, float duration, float moveX)
    {
        var clip = new AnimationClipData { Name = name, Duration = duration, Loop = true };
        clip.Tracks.Add(new AnimPropertyTrackData
        {
            Path = "root/child", Property = AnimProperties.LocalPosition,
            VectorKeys = { new Vector3Key { Time = 0f, Value = new Vector3(0, 1, 0) }, new Vector3Key { Time = duration, Value = new Vector3(moveX, 1, 0) } }
        });
        return clip;
    }

    private static AnimatorControllerData BuildFoxLikeController()
    {
        var ctrl = new AnimatorControllerData { Name = "TestController" };
        ctrl.Parameters.Add(new AnimatorParameterData { Name = "Speed", Type = AnimatorParameterType.Float });
        ctrl.Parameters.Add(new AnimatorParameterData { Name = "Jump", Type = AnimatorParameterType.Trigger });
        var sSurvey = ctrl.AddState("Survey", "clip:Survey", 600, 60);
        var sWalk = ctrl.AddState("Walk", "clip:Walk", 300, 220);
        var sRun = ctrl.AddState("Run", "clip:Run", 600, 380);
        ctrl.BaseLayer.DefaultStateId = sSurvey.Id;

        void Tr(int from, int to, AnimatorConditionMode mode, string param, float threshold, float dur)
        {
            var t = ctrl.AddTransition(ctrl.BaseLayer, from.ToString(), to.ToString());
            t.Conditions.Add(new AnimatorConditionData { Mode = mode, Parameter = param, Threshold = threshold });
            t.HasExitTime = false; t.TransitionDuration = dur;
        }
        Tr(sSurvey.Id, sWalk.Id, AnimatorConditionMode.Greater, "Speed", 0.1f, 0.2f);
        Tr(sWalk.Id, sRun.Id, AnimatorConditionMode.Greater, "Speed", 2.6f, 0.2f);
        Tr(sRun.Id, sWalk.Id, AnimatorConditionMode.Less, "Speed", 2.6f, 0.2f);
        Tr(sWalk.Id, sSurvey.Id, AnimatorConditionMode.Less, "Speed", 0.1f, 0.2f);
        Tr(sRun.Id, sSurvey.Id, AnimatorConditionMode.Less, "Speed", 0.1f, 0.2f);
        return ctrl;
    }

    private static Dictionary<string, AnimationClipData> FoxClips() => new()
    {
        ["clip:Survey"] = Clip("Survey", 1.0f, 2f),
        ["clip:Walk"] = Clip("Walk", 0.8f, 3f),
        ["clip:Run"] = Clip("Run", 0.6f, 4f),
    };

    private static AnimatorRuntime CreateRuntime(AnimatorControllerData ctrl, out FakeScene scene)
    {
        var clips = FoxClips();
        scene = TwoNodeScene();
        return new AnimatorRuntime(ctrl, new[] { scene.Position("root/child") }, r => clips.TryGetValue(r.Key, out var c) ? c : null);
    }

    private static void Advance(AnimatorRuntime rt, float seconds, float dt = 1f / 60f)
    {
        int steps = (int)MathF.Round(seconds / dt);
        for (int i = 0; i < steps; i++) rt.Update(dt);
    }

    [Fact]
    public void Starts_In_Default_State_And_Transitions_By_Parameter()
    {
        var rt = CreateRuntime(BuildFoxLikeController(), out _);
        Assert.Equal("Survey", rt.CurrentStateName);
        Assert.False(rt.IsTransitioning);
        var dbg0 = rt.GetBaseLayerDebug();
        Assert.Equal("Survey", dbg0.CurrentStateName);

        // Speed above threshold starts a crossfade Survey -> Walk, then completes.
        rt.SetFloat("Speed", 1.5f);
        rt.Update(1f / 60f);
        Assert.True(rt.IsTransitioning);
        Assert.Equal("Walk", rt.TransitionTargetName);
        Assert.InRange(rt.TransitionProgress, 0f, 1f);
        var mid = rt.GetBaseLayerDebug();
        Assert.True(mid.InTransition); Assert.Equal("Survey", mid.FromStateName); Assert.Equal("Walk", mid.ToStateName);
        Assert.True(mid.FromStateId >= 0 && mid.ToStateId >= 0);

        Advance(rt, 0.35f);
        Assert.False(rt.IsTransitioning);
        Assert.Equal("Walk", rt.CurrentStateName);
        Assert.Equal("Walk", rt.GetBaseLayerDebug().CurrentStateName);

        // Walk -> Run
        rt.SetFloat("Speed", 4.0f);
        Advance(rt, 0.35f);
        Assert.Equal("Run", rt.CurrentStateName);

        // Speed drops to zero: Run -> Walk is the first matching transition, then Walk -> Survey chains right after.
        rt.SetFloat("Speed", 0f);
        Advance(rt, 0.85f);
        Assert.Equal("Survey", rt.CurrentStateName);
    }

    [Fact]
    public void State_Time_Advances_And_Loops_With_Clip_Duration()
    {
        var rt = CreateRuntime(BuildFoxLikeController(), out _);
        // Survey clip is 1.0s: after 0.5s the wrapped normalized time is ~0.5.
        Advance(rt, 0.5f);
        Assert.Equal("Survey", rt.CurrentStateName);
        Assert.InRange(rt.CurrentNormalizedTime, 0.45f, 0.55f);
        Advance(rt, 0.7f); // total 1.2s -> wrapped 0.2
        Assert.InRange(rt.GetBaseLayerDebug().NormalizedTime, 0.15f, 0.25f);
        Assert.InRange(rt.CurrentNormalizedTime, 1.15f, 1.25f);
    }

    [Fact]
    public void Pose_Sampling_Writes_Animated_Transform_Property()
    {
        var rt = CreateRuntime(BuildFoxLikeController(), out var scene);
        // Survey track moves root/child.localPosition from x=0 to x=2 over 1s.
        rt.SetNormalizedTime(0.5f);
        rt.Update(0f);
        var local = scene.Nodes["root/child"].LocalPosition;
        Assert.InRange(local.X, 0.6f, 1.4f);
        Assert.InRange(local.Y, 0.99f, 1.01f);
        // world = local * parent (root identity here): the sampled property is the transform's local value itself
        var world = MathUtil.Compose(local, scene.Nodes["root/child"].LocalRotation, scene.Nodes["root/child"].LocalScale);
        Assert.InRange(MathF.Abs(world.M41 - local.X), 0f, 1e-4f);
    }

    [Fact]
    public void Properties_Not_Animated_By_The_Clip_Keep_Their_Default_Values()
    {
        var scene = TwoNodeScene();
        scene.Add("root/child/leaf", pos: new Vector3(0, 2, 0), rot: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f), scale: new Vector3(2, 2, 2));
        var clips = new Dictionary<string, AnimationClipData> { ["clip:Move"] = Clip("Move", 1f, 4f) };
        var ctrl = new AnimatorControllerData { Name = "Defaults" };
        var st = ctrl.AddState("Move", "clip:Move", 0, 0);
        ctrl.BaseLayer.DefaultStateId = st.Id;
        // root/child gets a rotation target and an unanimated leaf gets position/rotation/scale targets
        scene.Nodes["root/child"].LocalRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);
        var targets = new[] { scene.Position("root/child"), scene.Rotation("root/child"), scene.Position("root/child/leaf"), scene.Rotation("root/child/leaf"), scene.Scale("root/child/leaf") };
        var rt = new AnimatorRuntime(ctrl, targets, r => clips.TryGetValue(r.Key, out var c) ? c : null);
        Advance(rt, 0.5f);
        // animated property follows the curve
        Assert.InRange(scene.Nodes["root/child"].LocalPosition.X, 1.5f, 2.5f);
        // the rotation target of root/child is not in the clip: it keeps the default value captured at bind time
        Assert.True(MathF.Abs(MathF.Abs(Quaternion.Dot(scene.Nodes["root/child"].LocalRotation, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f))) - 1f) < 1e-4f);
        // untouched leaf keeps its rest transform
        Assert.Equal(new Vector3(0, 2, 0), scene.Nodes["root/child/leaf"].LocalPosition);
        Assert.Equal(new Vector3(2, 2, 2), scene.Nodes["root/child/leaf"].LocalScale);
    }

    [Fact]
    public void Unbound_Or_Unknown_Tracks_Are_Ignored_Safely()
    {
        var ctrl = new AnimatorControllerData { Name = "MissingPath" };
        var clip = new AnimationClipData { Name = "Clip", Duration = 1f, Loop = true };
        clip.Tracks.Add(new AnimPropertyTrackData { Path = "does/not/exist", Property = AnimProperties.LocalPosition, VectorKeys = { new Vector3Key { Time = 0f, Value = Vector3.Zero }, new Vector3Key { Time = 1f, Value = Vector3.One } } });
        clip.Tracks.Add(new AnimPropertyTrackData { Path = "root/child", Property = "customProperty", VectorKeys = { new Vector3Key { Time = 0f, Value = Vector3.Zero } } });
        var st = ctrl.AddState("Play", "clip:Clip", 0, 0); ctrl.BaseLayer.DefaultStateId = st.Id;
        var scene = TwoNodeScene();
        // only root/child.localPosition is bound; the unknown path/property simply have no target
        var target = scene.Position("root/child");
        var rt = new AnimatorRuntime(ctrl, new[] { target }, r => clip);
        rt.Update(0.5f);
        Assert.Equal(new Vector3(0, 1, 0), scene.Nodes["root/child"].LocalPosition);
        Assert.Equal(1, rt.TargetCount);
    }

    [Fact]
    public void Additive_Layer_Adds_Delta_Onto_Base_Layer_Values()
    {
        var scene = TwoNodeScene();
        var clips = new Dictionary<string, AnimationClipData>
        {
            ["clip:Base"] = Clip("Base", 1f, 4f),
            ["clip:Lean"] = Clip("Lean", 1f, 2f),
        };
        var ctrl = new AnimatorControllerData { Name = "Layers" };
        ctrl.AddState("Base", "clip:Base", 0, 0);
        var additive = new AnimatorLayerData { Name = "Additive", Weight = 1f, BlendMode = AnimatorLayerBlendMode.Additive };
        ctrl.Layers.Add(additive);
        ctrl.AddState("Lean", "clip:Lean", 0, 0, additive);
        var rt = new AnimatorRuntime(ctrl, new[] { scene.Position("root/child") }, r => clips.TryGetValue(r.Key, out var c) ? c : null);
        // after 0.5s both layers are at normalized time 0.5: base x=2, additive delta +1 (relative to the default x=0) -> x=3
        rt.Update(0.5f);
        Assert.InRange(scene.Nodes["root/child"].LocalPosition.X, 2.9f, 3.1f);
    }

    [Fact]
    public void Trigger_Transitions_Fire_Once_And_Are_Consumed()
    {
        var ctrl = new AnimatorControllerData { Name = "TriggerCtrl" };
        ctrl.Parameters.Add(new AnimatorParameterData { Name = "Jump", Type = AnimatorParameterType.Trigger });
        var idle = ctrl.AddState("Idle", "clip:Survey", 0, 0);
        var jump = ctrl.AddState("Jump", "clip:Run", 300, 0);
        ctrl.BaseLayer.DefaultStateId = idle.Id;
        var t = ctrl.AddTransition(ctrl.BaseLayer, idle.Id.ToString(), jump.Id.ToString());
        t.HasExitTime = false; t.TransitionDuration = 0.1f;
        t.Conditions.Add(new AnimatorConditionData { Mode = AnimatorConditionMode.If, Parameter = "Jump" });
        // Jump returns to Idle automatically through Any State when the trigger is set again (checked back in Idle).
        var back = ctrl.AddTransition(ctrl.BaseLayer, "Any", idle.Id.ToString());
        back.HasExitTime = false; back.TransitionDuration = 0.1f;
        back.Conditions.Add(new AnimatorConditionData { Mode = AnimatorConditionMode.If, Parameter = "Jump" });

        var clips = new Dictionary<string, AnimationClipData> { ["clip:Survey"] = Clip("Survey", 1f, 0), ["clip:Run"] = Clip("Run", 1f, 0) };
        var scene = TwoNodeScene();
        var rt = new AnimatorRuntime(ctrl, new[] { scene.Position("root/child") }, r => clips.TryGetValue(r.Key, out var c) ? c : null);
        rt.Update(0.05f);
        Assert.Equal("Idle", rt.CurrentStateName);

        rt.SetTrigger("Jump");
        Advance(rt, 0.2f);
        Assert.Equal("Jump", rt.CurrentStateName);
        Assert.False(rt.GetBool("Jump")); // consumed once the transition was taken
        Advance(rt, 1.0f);
        Assert.Equal("Jump", rt.CurrentStateName); // does not re-trigger while in Jump

        rt.SetTrigger("Jump");
        Advance(rt, 0.2f);
        Assert.Equal("Idle", rt.CurrentStateName);
    }

    [Fact]
    public void Muted_Transitions_Are_Ignored_And_CrossFade_Overrides_State()
    {
        var ctrl = BuildFoxLikeController();
        var rt = CreateRuntime(ctrl, out _);
        foreach (var tr in ctrl.BaseLayer.Transitions) tr.Mute = true;
        rt.SetFloat("Speed", 4f);
        Advance(rt, 0.5f);
        Assert.Equal("Survey", rt.CurrentStateName);

        var runId = ctrl.BaseLayer.FindStateByName("Run").Id;
        rt.CrossFade(runId, 0f, 0.05f);
        Advance(rt, 0.2f);
        Assert.Equal("Run", rt.CurrentStateName);
    }

    [Fact]
    public void RootMotion_Delta_Is_Computed_From_Root_Transform_Movement()
    {
        var ctrl = new AnimatorControllerData { Name = "RootMotion" };
        var clip = new AnimationClipData { Name = "Walk", Duration = 1f, Loop = true };
        clip.Tracks.Add(new AnimPropertyTrackData
        {
            Path = "root", Property = AnimProperties.LocalPosition,
            VectorKeys = { new Vector3Key { Time = 0f, Value = Vector3.Zero }, new Vector3Key { Time = 1f, Value = new Vector3(0, 0, 2f) } }
        });
        var s = ctrl.AddState("Walk", "clip:Root", 0, 0);
        ctrl.BaseLayer.DefaultStateId = s.Id;
        var scene = TwoNodeScene();
        var rootWorld = () => Matrix4x4.CreateTranslation(scene.Nodes["root"].LocalPosition);
        var rt = new AnimatorRuntime(ctrl, new[] { scene.Position("root") }, r => clip, rootWorld) { ApplyRootMotion = true };
        rt.Update(0.1f); // one update advancing 0.1s: the root moves 2 m/s * 0.1 s
        var d = rt.RootMotionDelta;
        Assert.InRange(d.Z, 0.16f, 0.24f);
        Assert.InRange(MathF.Abs(d.X), 0f, 1e-3f);
        rt.Update(0.05f); // RootMotionDelta is the delta of the most recent update only
        Assert.InRange(rt.RootMotionDelta.Z, 0.08f, 0.12f);
    }

    [Fact]
    public void Empty_Override_Layer_Does_Not_Override_The_Base_Pose()
    {
        // controllers edited in the graph panel can carry an empty extra layer (weight 1, Override): Unity ignores it
        var ctrl = BuildFoxLikeController();
        ctrl.Layers.Add(new AnimatorLayerData { Name = "Layer 1", Weight = 1f, BlendMode = AnimatorLayerBlendMode.Override });
        var rt = CreateRuntime(ctrl, out var scene);
        rt.Update(0.25f);
        // Survey clip: root/child.localPosition x moves 0 -> 2 over 1s, so x = 0.5 at t = 0.25
        Assert.InRange(scene.Nodes["root/child"].LocalPosition.X, 0.4f, 0.6f);
    }

    [Fact]
    public void Blend_And_Additive_Pose_Samplers_Work()
    {
        var scene = new FakeScene();
        scene.Add("bone", pos: new Vector3(0, 1, 0));
        var targets = new[] { scene.Position("bone"), scene.Rotation("bone") };
        var a = new AnimPose(targets); var b = new AnimPose(targets); var o = new AnimPose(targets);
        a.Values[0].Vector = new Vector3(0, 1, 0);
        b.Values[0].Vector = new Vector3(4, 1, 0);
        PoseSampler.Blend(a, b, 0.25f, o);
        Assert.InRange(o.Values[0].Vector.X, 0.99f, 1.01f);

        // Additive: delta of the bone rotated 90 deg around Y applied on top of a pose rotated 90 deg around X.
        var baseline = new AnimPose(targets); baseline.Values[1].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f);
        var delta = new AnimPose(targets); delta.Values[1].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f);
        var addOut = new AnimPose(targets);
        PoseSampler.Additive(baseline, delta, 1f, addOut);
        var expected = MathUtil.ApplyLocalDelta(baseline.Values[1].Rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f));
        Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(expected), Quaternion.Normalize(addOut.Values[1].Rotation))) > 0.999f);
    }
}
