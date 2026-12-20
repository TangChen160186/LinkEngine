using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;

namespace LinkEngine.Animation;

/// <summary>
/// Unity-style animator controller runtime: parameters, layers, states, Any State, exit time, conditions and crossfade
/// transitions. Clips are property tracks addressed by object path relative to the Animator's GameObject; every update
/// evaluates the state machine and writes the blended values into the bound transform properties.
/// </summary>
public sealed class AnimatorRuntime
{
    public AnimatorControllerData Controller { get; }
    /// <summary>Property bindings, one per (object path, property) pair referenced by the controller's clips.</summary>
    public AnimPropertyTarget[] Targets { get; }
    public AnimPose FinalPose { get; }
    public float Speed { get; set; } = 1f;
    public bool ApplyRootMotion { get; set; }
    public Vector3 RootMotionDelta { get; private set; }
    public Quaternion RootMotionDeltaRotation { get; private set; } = Quaternion.Identity;
    public string ControllerName => Controller?.Name ?? "";
    /// <summary>The root-motion source transform in the Animator's local space, read after every update (null = no root).</summary>
    public Func<Matrix4x4> RootWorldProvider { get; set; }

    private readonly Dictionary<string, int> _paramIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly float[] _floats; private readonly int[] _ints; private readonly bool[] _bools; private readonly bool[] _triggers;
    private readonly List<LayerRuntime> _layers = new();
    private readonly Dictionary<(string Path, AnimPropertyKind Kind), int> _targetIndex = new();
    private readonly AnimPose _defaultPose, _blendScratch;
    private Matrix4x4 _prevRootWorld = Matrix4x4.Identity; private bool _hasPrevRoot;

    public int LayerCount => _layers.Count;
    public int ParameterCount => _paramIndex.Count;
    public int TargetCount => Targets.Length;
    public bool IsTransitioning => _layers.Count > 0 && _layers[0].InTransition;
    public string CurrentStateName => _layers.Count > 0 ? _layers[0].CurrentStateName : "";
    public string TransitionTargetName => _layers.Count > 0 && _layers[0].InTransition ? _layers[0].ToStateName : "";
    public float CurrentNormalizedTime => _layers.Count > 0 ? _layers[0].CurrentNormalizedTime : 0f;
    public float TransitionProgress => _layers.Count > 0 ? _layers[0].TransitionAlpha : 0f;

    public AnimatorRuntime(AnimatorControllerData controller, IEnumerable<AnimPropertyTarget> targets, Func<AssetRef, AnimationClipData> clipResolver, Func<Matrix4x4> rootWorldProvider = null)
    {
        Controller = controller ?? new AnimatorControllerData();
        Targets = targets?.ToArray() ?? Array.Empty<AnimPropertyTarget>();
        for (int i = 0; i < Targets.Length; i++) _targetIndex.TryAdd((Targets[i].Path ?? "", Targets[i].Kind), i);
        FinalPose = new AnimPose(Targets);
        _defaultPose = new AnimPose(Targets); _blendScratch = new AnimPose(Targets);
        RootWorldProvider = rootWorldProvider;
        int pc = Controller.Parameters.Count;
        _floats = new float[pc]; _ints = new int[pc]; _bools = new bool[pc]; _triggers = new bool[pc];
        for (int i = 0; i < pc; i++)
        {
            var p = Controller.Parameters[i]; if (string.IsNullOrWhiteSpace(p.Name)) continue;
            if (!_paramIndex.ContainsKey(p.Name)) _paramIndex[p.Name] = i;
            _floats[i] = p.FloatDefault; _ints[i] = p.IntDefault; _bools[i] = p.BoolDefault; _triggers[i] = false;
        }
        Controller.EnsureValid();
        foreach (var layer in Controller.Layers) _layers.Add(new LayerRuntime(this, layer, clipResolver));
        Update(0f);
    }

    internal int FindTarget(string path, string property)
    {
        var kind = AnimPropertyTarget.PropertyToKind(property);
        if (kind == null) return -1;
        return _targetIndex.TryGetValue((path ?? "", kind.Value), out int i) ? i : -1;
    }

    // ---------------- parameters
    private int FindParam(string name) => name != null && _paramIndex.TryGetValue(name, out int i) ? i : -1;
    public void SetFloat(string name, float v) { int i = FindParam(name); if (i >= 0 && Controller.Parameters[i].Type == AnimatorParameterType.Float) _floats[i] = v; }
    public void SetInt(string name, int v) { int i = FindParam(name); if (i >= 0 && Controller.Parameters[i].Type == AnimatorParameterType.Int) _ints[i] = v; }
    public void SetBool(string name, bool v) { int i = FindParam(name); if (i >= 0) { if (Controller.Parameters[i].Type == AnimatorParameterType.Bool) _bools[i] = v; else if (Controller.Parameters[i].Type == AnimatorParameterType.Trigger) { _triggers[i] = v; } } }
    public void SetTrigger(string name) { int i = FindParam(name); if (i >= 0 && Controller.Parameters[i].Type == AnimatorParameterType.Trigger) _triggers[i] = true; }
    public void ResetTrigger(string name) { int i = FindParam(name); if (i >= 0 && Controller.Parameters[i].Type == AnimatorParameterType.Trigger) _triggers[i] = false; }
    public float GetFloat(string name) { int i = FindParam(name); return i >= 0 ? _floats[i] : 0f; }
    public int GetInt(string name) { int i = FindParam(name); return i >= 0 ? _ints[i] : 0; }
    public bool GetBool(string name) { int i = FindParam(name); if (i < 0) return false; return Controller.Parameters[i].Type == AnimatorParameterType.Trigger ? _triggers[i] : _bools[i]; }
    internal bool GetConditionValue(string name, AnimatorParameterType expected, out float f, out int iv, out bool b)
    {
        f = 0; iv = 0; b = false; int i = FindParam(name); if (i < 0) return false;
        var p = Controller.Parameters[i]; f = _floats[i]; iv = _ints[i]; b = p.Type == AnimatorParameterType.Trigger ? _triggers[i] : _bools[i];
        return true;
    }
    internal AnimatorParameterType? GetParameterType(string name) { int i = FindParam(name); return i >= 0 ? Controller.Parameters[i].Type : null; }
    internal void ConsumeTrigger(string name) { int i = FindParam(name); if (i >= 0 && Controller.Parameters[i].Type == AnimatorParameterType.Trigger) _triggers[i] = false; }
    internal bool ConditionMet(AnimatorConditionData c, bool consume)
    {
        int i = FindParam(c.Parameter); if (i < 0) return false;
        var p = Controller.Parameters[i];
        bool result;
        switch (c.Mode)
        {
            case AnimatorConditionMode.If:
                result = p.Type switch { AnimatorParameterType.Float => _floats[i] > 0f, AnimatorParameterType.Int => _ints[i] != 0, _ => _bools[i] || _triggers[i] };
                break;
            case AnimatorConditionMode.IfNot:
                result = p.Type switch { AnimatorParameterType.Float => _floats[i] <= 0f, AnimatorParameterType.Int => _ints[i] == 0, _ => !(_bools[i] || _triggers[i]) };
                break;
            case AnimatorConditionMode.Greater: result = p.Type == AnimatorParameterType.Int ? _ints[i] > (int)c.Threshold : _floats[i] > c.Threshold; break;
            case AnimatorConditionMode.Less: result = p.Type == AnimatorParameterType.Int ? _ints[i] < (int)c.Threshold : _floats[i] < c.Threshold; break;
            case AnimatorConditionMode.Equals: result = p.Type == AnimatorParameterType.Int ? _ints[i] == (int)c.Threshold : MathF.Abs(_floats[i] - c.Threshold) < 0.0001f; break;
            case AnimatorConditionMode.NotEqual: result = p.Type == AnimatorParameterType.Int ? _ints[i] != (int)c.Threshold : MathF.Abs(_floats[i] - c.Threshold) >= 0.0001f; break;
            default: result = false; break;
        }
        if (result && consume && p.Type == AnimatorParameterType.Trigger) _triggers[i] = false;
        return result;
    }

    // ---------------- debug / tools
    public AnimatorLayerDebug GetBaseLayerDebug() => _layers.Count > 0 ? _layers[0].GetDebug() : new AnimatorLayerDebug();
    public AnimatorLayerDebug GetLayerDebug(int index) => index >= 0 && index < _layers.Count ? _layers[index].GetDebug() : new AnimatorLayerDebug();
    public LayerRuntime GetLayer(int index) => _layers[index];
    public IReadOnlyList<LayerRuntime> Layers => _layers;

    /// <summary>Jump immediately to a state (used by editor preview and debugging).</summary>
    public void CrossFade(int stateId, float normalizedTime = 0f, float duration = 0.2f, int layerIndex = 0)
    {
        if (layerIndex < 0 || layerIndex >= _layers.Count) return;
        _layers[layerIndex].CrossFadeTo(stateId, normalizedTime, duration);
    }

    public void SetNormalizedTime(float normalizedTime, int layerIndex = 0) { if (layerIndex >= 0 && layerIndex < _layers.Count) _layers[layerIndex].SetNormalizedTime(normalizedTime); }

    // ---------------- evaluation
    public void Update(float dt)
    {
        dt *= Speed;
        for (int i = 0; i < _layers.Count; i++) _layers[i].Evaluate(dt);
        if (_layers.Count == 0) FinalPose.ResetToDefaults();
        else
        {
            float baseWeight = MathUtil.Clamp01(_layers[0].Data.Weight);
            if (baseWeight >= 0.999f) FinalPose.CopyFrom(_layers[0].Output);
            else PoseSampler.Blend(_defaultPose, _layers[0].Output, baseWeight, FinalPose);
            for (int i = 1; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer.Data.States.Count == 0) continue; // an empty layer has no effect (Unity)
                float w = MathUtil.Clamp01(layer.Data.Weight); if (w <= 0.0001f) continue;
                if (layer.Data.BlendMode == AnimatorLayerBlendMode.Override) PoseSampler.Blend(FinalPose, layer.Output, w, _blendScratch);
                else PoseSampler.Additive(FinalPose, layer.Output, w, _blendScratch);
                FinalPose.CopyFrom(_blendScratch);
            }
        }
        ApplyTargets();
        UpdateRootMotion();
    }

    /// <summary>Writes the evaluated pose into the bound transform properties (Unity's animated property write-back).</summary>
    private void ApplyTargets()
    {
        for (int i = 0; i < Targets.Length; i++)
        {
            var t = Targets[i]; var v = FinalPose.Values[i];
            if (t.Kind == AnimPropertyKind.LocalRotation) t.SetRotation?.Invoke(v.Rotation);
            else t.SetVector?.Invoke(v.Vector);
        }
    }

    private void UpdateRootMotion()
    {
        if (RootWorldProvider == null) { RootMotionDelta = Vector3.Zero; RootMotionDeltaRotation = Quaternion.Identity; _hasPrevRoot = false; return; }
        var rw = RootWorldProvider();
        if (ApplyRootMotion && _hasPrevRoot && Matrix4x4.Invert(_prevRootWorld, out var inv))
        {
            var delta = inv * rw; // row-vector: previous^-1 * current
            MathUtil.Decompose(delta, out var dp, out var dr, out _);
            RootMotionDelta = dp; RootMotionDeltaRotation = dr;
        }
        else { RootMotionDelta = Vector3.Zero; RootMotionDeltaRotation = Quaternion.Identity; }
        _prevRootWorld = rw; _hasPrevRoot = true;
    }

    public sealed class LayerRuntime
    {
        private readonly AnimatorRuntime _owner;
        public AnimatorLayerData Data { get; }
        private readonly Dictionary<int, AnimationClipData> _clips = new();
        private readonly Dictionary<int, int[]> _trackTargets = new();
        private readonly AnimPose _poseA, _poseB, _output;
        public AnimPose Output => _output;
        public int CurrentStateId { get; private set; } = -1;
        public float Time { get; private set; }
        public bool InTransition { get; private set; }
        public int FromStateId { get; private set; } = -1;
        public int ToStateId { get; private set; } = -1;
        public float TransitionElapsed { get; private set; }
        public float TransitionDuration { get; private set; }
        public float TransitionAlpha { get; private set; }
        public int ActiveTransitionId { get; private set; } = -1;
        private float _fromTime, _toTime;
        public int LastFinishedTransitionId { get; private set; } = -1;
        private int _lastEvaluatedStateId = -1;

        public LayerRuntime(AnimatorRuntime owner, AnimatorLayerData data, Func<AssetRef, AnimationClipData> clipResolver)
        {
            _owner = owner; Data = data;
            _poseA = new AnimPose(owner.Targets); _poseB = new AnimPose(owner.Targets); _output = new AnimPose(owner.Targets);
            foreach (var s in data.States)
            {
                AnimationClipData clip = null;
                if (clipResolver != null && !string.IsNullOrEmpty(s.Clip)) { try { clip = clipResolver(AssetRef.Parse(s.Clip)); } catch { clip = null; } }
                if (!string.IsNullOrEmpty(s.Clip) && clip == null) Logger.Warn($"Animator '{owner.ControllerName}': clip '{s.Clip}' for state '{s.Name}' could not be resolved.", "Animation");
                _clips[s.Id] = clip;
                if (clip != null)
                {
                    var map = new int[clip.Tracks.Count];
                    for (int k = 0; k < map.Length; k++) map[k] = owner.FindTarget(clip.Tracks[k].Path, clip.Tracks[k].Property);
                    _trackTargets[s.Id] = map;
                }
            }
            CurrentStateId = data.DefaultStateId >= 0 ? data.DefaultStateId : (data.States.Count > 0 ? data.States[0].Id : -1);
            Time = 0f;
        }

        public AnimatorStateData CurrentState => Data.FindState(CurrentStateId);
        public AnimatorStateData FromState => Data.FindState(FromStateId);
        public AnimatorStateData ToState => Data.FindState(ToStateId);
        public string CurrentStateName => CurrentState?.Name ?? "<None>";
        public string ToStateName => ToState?.Name ?? "";
        public AnimationClipData CurrentClip => _clips.TryGetValue(CurrentStateId, out var c) ? c : null;
        private AnimationClipData ClipOf(int stateId) => _clips.TryGetValue(stateId, out var c) ? c : null;
        private float DurationOf(int stateId) => MathF.Max(0.01f, ClipOf(stateId)?.Duration ?? 1f);
        private bool LoopOf(int stateId) => ClipOf(stateId)?.Loop ?? true;
        /// <summary>Continuous normalized time (can exceed 1 for looping states, enabling exit times &gt; 1).</summary>
        public float CurrentNormalizedTime => Time / DurationOf(CurrentStateId);
        public float WrappedNormalizedTime { get { float n = CurrentNormalizedTime; return n - MathF.Floor(n); } }

        public void CrossFadeTo(int stateId, float normalizedTime, float duration)
        {
            var target = Data.FindState(stateId); if (target == null) return;
            float time = normalizedTime * DurationOf(stateId);
            if (duration <= 0.0001f) { CurrentStateId = stateId; Time = ClampTime(time, stateId); InTransition = false; TransitionAlpha = 0; ActiveTransitionId = -1; }
            else
            {
                FromStateId = CurrentStateId; _fromTime = Time; ToStateId = stateId; _toTime = ClampTime(time, stateId);
                TransitionDuration = duration; TransitionElapsed = 0f; TransitionAlpha = 0f; InTransition = true; ActiveTransitionId = -1;
            }
        }

        public void SetNormalizedTime(float normalizedTime)
        {
            if (InTransition) { _toTime = MathF.Max(0f, normalizedTime) * DurationOf(ToStateId); }
            else { Time = MathF.Max(0f, normalizedTime) * DurationOf(CurrentStateId); }
        }

        private float ClampTime(float time, int stateId)
        {
            float d = DurationOf(stateId);
            if (LoopOf(stateId)) return MathF.Max(0f, time);
            return MathUtil.Clamp(time, 0f, d);
        }

        private void AdvanceTime(int stateId, ref float time, float dt)
        {
            var st = Data.FindState(stateId); if (st == null) return;
            time = ClampTime(time + dt * st.Speed, stateId);
        }

        private void SampleState(int stateId, float time, AnimPose dest)
        {
            var clip = ClipOf(stateId);
            if (clip == null) { dest.ResetToDefaults(); return; }
            _trackTargets.TryGetValue(stateId, out var map);
            PoseSampler.Sample(dest, clip, time, map);
        }

        public void Evaluate(float dt)
        {
            if (Data.States.Count == 0) { _output.ResetToDefaults(); return; }
            if (Data.FindState(CurrentStateId) == null) { CurrentStateId = Data.DefaultStateId >= 0 && Data.FindState(Data.DefaultStateId) != null ? Data.DefaultStateId : Data.States[0].Id; Time = 0f; InTransition = false; }
            float safeDt = MathF.Max(0f, dt);
            if (InTransition)
            {
                var from = FromState; var to = ToState;
                if (from == null || to == null) { InTransition = false; ActiveTransitionId = -1; }
                else
                {
                    TransitionElapsed += safeDt;
                    AdvanceTime(FromStateId, ref _fromTime, safeDt);
                    AdvanceTime(ToStateId, ref _toTime, safeDt);
                    float raw = TransitionDuration > 1e-6f ? MathUtil.Clamp01(TransitionElapsed / TransitionDuration) : 1f;
                    TransitionAlpha = raw * raw * (3f - 2f * raw);
                    if (TransitionElapsed >= TransitionDuration - 1e-6f)
                    {
                        LastFinishedTransitionId = ActiveTransitionId;
                        CurrentStateId = ToStateId; Time = _toTime; InTransition = false; TransitionAlpha = 0f; ActiveTransitionId = -1;
                    }
                }
            }
            if (!InTransition)
            {
                var st = CurrentState; if (st == null) { _output.ResetToDefaults(); return; }
                float curTime = Time; AdvanceTime(CurrentStateId, ref curTime, safeDt); Time = curTime;
                float normalized = CurrentNormalizedTime;
                var chosen = PickTransition(normalized);
                if (chosen != null) BeginTransition(chosen);
            }
            if (InTransition && FromState != null && ToState != null)
            {
                SampleState(FromStateId, _fromTime, _poseA);
                SampleState(ToStateId, _toTime, _poseB);
                PoseSampler.Blend(_poseA, _poseB, TransitionAlpha, _output);
            }
            else
            {
                SampleState(CurrentStateId, Time, _output);
            }
        }

        private AnimatorTransitionData PickTransition(float normalizedTime)
        {
            // Any State transitions are evaluated first, highest priority first. They never transition into the state we are already in.
            foreach (var t in Data.Transitions.OrderByDescending(t => t.Priority))
            {
                if (!IsAny(t) || t.Mute) continue;
                if (!TryParseState(t.ToStateId, out int toAny) || Data.FindState(toAny) == null || toAny == CurrentStateId) continue;
                if (Consider(t, normalizedTime, true)) { ConsumeTriggers(t); return t; }
            }
            // Then transitions from the current state, highest priority first.
            foreach (var t in Data.Transitions.OrderByDescending(t => t.Priority))
            {
                if (IsAny(t) || t.Mute) continue;
                if (!TryParseState(t.FromStateId, out int from) || from != CurrentStateId) continue;
                if (!TryParseState(t.ToStateId, out int to) || Data.FindState(to) == null || to == CurrentStateId) continue;
                if (Consider(t, normalizedTime, false)) { ConsumeTriggers(t); return t; }
            }
            return null;
        }

        private void ConsumeTriggers(AnimatorTransitionData t) { foreach (var c in t.Conditions) _owner.ConsumeTrigger(c.Parameter); }
        private static bool IsAny(AnimatorTransitionData t) => string.Equals(t.FromStateId, "Any", StringComparison.OrdinalIgnoreCase);
        private static bool TryParseState(string s, out int id) => int.TryParse(s, out id);

        private bool Consider(AnimatorTransitionData t, float normalizedTime, bool isAny)
        {
            if (t.Mute) return false;
            if (t.Conditions.Count == 0 && !t.HasExitTime) return false;
            if (!TryParseState(t.ToStateId, out int to) || Data.FindState(to) == null) return false;
            if (!isAny && t.HasExitTime && normalizedTime + 1e-5f < t.ExitTime) return false;
            foreach (var c in t.Conditions) if (!_owner.ConditionMet(c, false)) return false;
            return true;
        }

        private void BeginTransition(AnimatorTransitionData t)
        {
            if (!TryParseState(t.ToStateId, out int to)) return;
            float targetDur = DurationOf(to);
            _toTime = ClampTime(t.TransitionOffset * targetDur, to);
            float sourceDur = DurationOf(CurrentStateId);
            float dur = t.HasFixedDuration ? t.TransitionDuration : t.TransitionDuration * sourceDur;
            if (dur <= 0.0001f)
            {
                CurrentStateId = to; Time = _toTime; InTransition = false; TransitionAlpha = 0f; ActiveTransitionId = -1; LastFinishedTransitionId = t.Id;
                return;
            }
            FromStateId = CurrentStateId; _fromTime = Time; ToStateId = to;
            TransitionDuration = dur; TransitionElapsed = 0f; TransitionAlpha = 0f; InTransition = true; ActiveTransitionId = t.Id;
        }

        public AnimatorLayerDebug GetDebug() => new()
        {
            LayerName = Data.Name, CurrentStateId = CurrentStateId, CurrentStateName = CurrentStateName,
            NormalizedTime = WrappedNormalizedTime, InTransition = InTransition, FromStateName = FromState?.Name ?? "", ToStateName = ToState?.Name ?? "",
            FromStateId = InTransition ? FromStateId : -1, ToStateId = InTransition ? ToStateId : -1,
            TransitionAlpha = TransitionAlpha, TransitionElapsed = TransitionElapsed, TransitionDuration = TransitionDuration, ActiveTransitionId = ActiveTransitionId
        };
    }
}

public sealed class AnimatorLayerDebug
{
    public string LayerName { get; set; } = "";
    public int CurrentStateId { get; set; } = -1;
    public string CurrentStateName { get; set; } = "";
    public float NormalizedTime { get; set; }
    public bool InTransition { get; set; }
    public int FromStateId { get; set; } = -1;
    public int ToStateId { get; set; } = -1;
    public string FromStateName { get; set; } = "";
    public string ToStateName { get; set; } = "";
    public float TransitionAlpha { get; set; }
    public float TransitionElapsed { get; set; }
    public float TransitionDuration { get; set; }
    public int ActiveTransitionId { get; set; } = -1;
}
