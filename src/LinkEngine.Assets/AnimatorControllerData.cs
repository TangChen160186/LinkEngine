using LinkEngine.Core;

namespace LinkEngine.Assets;

public enum AnimatorParameterType { Float, Int, Bool, Trigger }
public enum AnimatorConditionMode { If, IfNot, Greater, Less, Equals, NotEqual }
public enum AnimatorLayerBlendMode { Override, Additive }

public sealed class AnimatorParameterData
{
    public string Name { get; set; } = "Parameter";
    public AnimatorParameterType Type { get; set; } = AnimatorParameterType.Float;
    public float FloatDefault { get; set; }
    public int IntDefault { get; set; }
    public bool BoolDefault { get; set; }
}

public sealed class AnimatorConditionData
{
    public AnimatorConditionMode Mode { get; set; } = AnimatorConditionMode.If;
    public string Parameter { get; set; } = "";
    public float Threshold { get; set; }
    public AnimatorConditionData Clone() => (AnimatorConditionData)MemberwiseClone();
}

public sealed class AnimatorTransitionData
{
    public int Id { get; set; }
    /// <summary>State id, or "Any" for Any State transitions. Entry transitions are represented by a layer's DefaultStateId.</summary>
    public string FromStateId { get; set; } = "";
    public string ToStateId { get; set; } = "";
    public bool HasExitTime { get; set; }
    public float ExitTime { get; set; } = 1f;
    public bool HasFixedDuration { get; set; } = true;
    /// <summary>Transition duration in seconds (HasFixedDuration) or normalized source duration.</summary>
    public float TransitionDuration { get; set; } = 0.25f;
    public float TransitionOffset { get; set; }
    public List<AnimatorConditionData> Conditions { get; set; } = new();
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    public int Priority { get; set; }
    public AnimatorTransitionData Clone() => new()
    {
        Id = Id, FromStateId = FromStateId, ToStateId = ToStateId, HasExitTime = HasExitTime, ExitTime = ExitTime,
        HasFixedDuration = HasFixedDuration, TransitionDuration = TransitionDuration, TransitionOffset = TransitionOffset,
        Conditions = Conditions.Select(c => c.Clone()).ToList(), Mute = Mute, Solo = Solo, Priority = Priority
    };
}

public sealed class AnimatorStateData
{
    public int Id { get; set; }
    public string Name { get; set; } = "New State";
    /// <summary>AssetRef key of an AnimationClip asset (GUID of the standalone .anim asset extracted from a model).</summary>
    public string Clip { get; set; } = "";
    public float Speed { get; set; } = 1f;
    public float CycleOffset { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public bool WriteDefaultValues { get; set; } = true;
    public AnimatorStateData Clone() => (AnimatorStateData)MemberwiseClone();
}

public sealed class AnimatorLayerData
{
    public string Name { get; set; } = "Base Layer";
    public float Weight { get; set; } = 1f;
    public AnimatorLayerBlendMode BlendMode { get; set; } = AnimatorLayerBlendMode.Override;
    public int DefaultStateId { get; set; } = -1;
    public List<AnimatorStateData> States { get; set; } = new();
    public List<AnimatorTransitionData> Transitions { get; set; } = new();
    public float EntryX { get; set; } = 60; public float EntryY { get; set; } = 160;
    public float AnyX { get; set; } = 60; public float AnyY { get; set; } = 320;
    public float ExitX { get; set; } = 760; public float ExitY { get; set; } = 60;
    public AnimatorStateData FindState(int id) => States.FirstOrDefault(s => s.Id == id);
    public AnimatorStateData FindStateByName(string name) => States.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    public int NextStateId() => States.Count == 0 ? 1 : States.Max(s => s.Id) + 1;
}

/// <summary>Serializable Unity-style animator controller asset (.controller).</summary>
public sealed class AnimatorControllerData
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "New Animator Controller";
    public List<AnimatorParameterData> Parameters { get; set; } = new();
    public List<AnimatorLayerData> Layers { get; set; } = new();
    public float GraphPanX { get; set; }
    public float GraphPanY { get; set; }
    public float GraphZoom { get; set; } = 1f;

    public AnimatorLayerData BaseLayer
    {
        get
        {
            if (Layers.Count == 0) Layers.Add(new AnimatorLayerData());
            return Layers[0];
        }
    }

    public int NextTransitionId() => Layers.SelectMany(l => l.Transitions).Select(t => t.Id).DefaultIfEmpty(0).Max() + 1;
    public AnimatorParameterData FindParameter(string name) => Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public AnimatorStateData AddState(string name, string clipKey, float x, float y, AnimatorLayerData layer = null)
    {
        layer ??= BaseLayer;
        var s = new AnimatorStateData { Id = layer.NextStateId(), Name = name, Clip = clipKey ?? "", X = x, Y = y };
        layer.States.Add(s);
        if (layer.DefaultStateId < 0) layer.DefaultStateId = s.Id;
        return s;
    }

    public AnimatorTransitionData AddTransition(AnimatorLayerData layer, string from, string to)
    {
        var t = new AnimatorTransitionData { Id = NextTransitionId(), FromStateId = from, ToStateId = to };
        layer.Transitions.Add(t); return t;
    }

    public void EnsureValid()
    {
        if (Layers.Count == 0) Layers.Add(new AnimatorLayerData());
        foreach (var l in Layers)
        {
            if (l.States.Count > 0 && l.FindState(l.DefaultStateId) == null) l.DefaultStateId = l.States[0].Id;
        }
    }
}
