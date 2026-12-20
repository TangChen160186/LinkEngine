using LinkEngine.Core;
using System.Numerics;

namespace LinkEngine.Assets;

[Flags]
public enum ShaderPassFlags
{
    None = 0,
    Opaque = 1,
    Transparent = 2,
    ShadowCaster = 4,
    DepthPrepass = 8,
    All = Opaque | Transparent | ShadowCaster | DepthPrepass
}

public enum ShaderDomain { Opaque, Transparent, Unlit }
public enum CullMode { Back, Front, Off }

public enum ShaderPropertyType { Float, Color, Vector2, Vector3, Texture2D }

public sealed class ShaderProperty
{
    public string Name { get; set; } = "property";
    public string DisplayName { get; set; } = "Property";
    public ShaderPropertyType Type { get; set; } = ShaderPropertyType.Float;
    public float FloatDefault { get; set; }
    public Color4 ColorDefault { get; set; } = Color4.White;
    public Vector2 Vector2Default { get; set; }
    public Vector3 Vector3Default { get; set; }
    public string TextureDefault { get; set; } = "";
    public bool SRGB { get; set; } = true;
}

/// <summary>A node instance in a shader graph. Unused fields are ignored depending on Type.</summary>
public sealed class ShaderNode
{
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float FloatValue { get; set; }
    public Vector2 Vector2Value { get; set; }
    public Vector3 Vector3Value { get; set; }
    public Color4 ColorValue { get; set; } = Color4.White;
    public string PropertyName { get; set; } = "";
    public ShaderDomain Domain { get; set; } = ShaderDomain.Opaque;
    public CullMode CullMode { get; set; } = CullMode.Back;
    public bool UseAlphaClip { get; set; }
    public float AlphaCutoff { get; set; } = 0.5f;
    public ShaderPassFlags Passes { get; set; } = ShaderPassFlags.Opaque | ShaderPassFlags.ShadowCaster | ShaderPassFlags.DepthPrepass;
}

public sealed class ShaderLink
{
    public int FromNode { get; set; }
    public string FromPort { get; set; } = "Out";
    public int ToNode { get; set; }
    public string ToPort { get; set; } = "A";
}

/// <summary>Serializable data of a .lgraph asset (Godot-style visual shader restricted to ShaderGraph).</summary>
public sealed class ShaderGraphData
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "New Shader Graph";
    public string Description { get; set; } = "";
    public List<ShaderProperty> Properties { get; set; } = new();
    public List<ShaderNode> Nodes { get; set; } = new();
    public List<ShaderLink> Links { get; set; } = new();
    public float GraphPanX { get; set; }
    public float GraphPanY { get; set; }
    public float GraphZoom { get; set; } = 1f;

    public ShaderNode SurfaceNode => Nodes.FirstOrDefault(n => n.Type == "Master.Surface");
    public ShaderNode VertexNode => Nodes.FirstOrDefault(n => n.Type == "Master.Vertex");
    public ShaderNode FindNode(int id) => Nodes.FirstOrDefault(n => n.Id == id);
    public ShaderProperty FindProperty(string name) => Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public int NextNodeId() => Nodes.Count == 0 ? 1 : Nodes.Max(n => n.Id) + 1;

    public ShaderNode AddNode(string type, float x, float y)
    {
        var n = new ShaderNode { Id = NextNodeId(), Type = type, X = x, Y = y };
        Nodes.Add(n); return n;
    }

    public ShaderLink Connect(int fromNode, string fromPort, int toNode, string toPort)
    {
        // One incoming link per input port.
        Links.RemoveAll(l => l.ToNode == toNode && l.ToPort == toPort);
        var link = new ShaderLink { FromNode = fromNode, FromPort = fromPort, ToNode = toNode, ToPort = toPort };
        Links.Add(link); return link;
    }

    public void EnsureSurfaceDefaults()
    {
        var s = SurfaceNode;
        if (s == null) return;
        s.Passes |= s.Domain == ShaderDomain.Transparent ? ShaderPassFlags.Transparent : ShaderPassFlags.Opaque;
    }
}

public enum ShaderPortType { Any, Float, Vec2, Vec3, Vec4, Texture2D }

public sealed class ShaderPortDef
{
    public string Name { get; }
    public ShaderPortType Type { get; }
    public float[] Default { get; }
    public ShaderPortDef(string name, ShaderPortType type, params float[] defaults) { Name = name; Type = type; Default = defaults; }
    public bool IsNumeric => Type is ShaderPortType.Any or ShaderPortType.Float or ShaderPortType.Vec2 or ShaderPortType.Vec3 or ShaderPortType.Vec4;
}

public sealed class ShaderNodeDef
{
    public string Type { get; init; }
    public string Title { get; init; }
    public string Category { get; init; }
    public uint ColorHex { get; init; } = 0x4A90D9;
    public ShaderPortDef[] Inputs { get; init; } = Array.Empty<ShaderPortDef>();
    public ShaderPortDef[] Outputs { get; init; } = Array.Empty<ShaderPortDef>();
    public bool IsMaster => Type.StartsWith("Master.");
    public bool IsInput => Type.StartsWith("Input.");
    public bool IsProperty => Type.StartsWith("Property.");
    public bool IsConstant => Type.StartsWith("Const.");
    public bool Deletable => Type != "Master.Surface";
}

/// <summary>Registry of all node types supported by the shader graph compiler.</summary>
public static class ShaderNodeRegistry
{
    private static readonly Dictionary<string, ShaderNodeDef> s_defs = new();
    private static readonly List<ShaderNodeDef> s_ordered = new();
    public static IReadOnlyList<ShaderNodeDef> All => s_ordered;

    static ShaderNodeRegistry()
    {
        // ---- Inputs
        Add("Input.UV", "UV", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("UV", ShaderPortType.Vec2) });
        Add("Input.PositionOS", "Object Position", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.NormalOS", "Object Normal", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.PositionWS", "World Position", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.NormalWS", "World Normal", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.TangentWS", "World Tangent", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.BitangentWS", "World Bitangent", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.ViewDirWS", "View Direction", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Input.VertexColor", "Vertex Color", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec4) });
        Add("Input.Time", "Time", "Input", 0x4A90D9, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Float) });

        // ---- Properties (uniforms)
        Add("Property.Float", "Float Property", "Properties", 0x3BA55D, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Float) });
        Add("Property.Color", "Color Property", "Properties", 0x3BA55D, outputs: new[] { new ShaderPortDef("Color", ShaderPortType.Vec4) });
        Add("Property.Vector2", "Vector2 Property", "Properties", 0x3BA55D, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec2) });
        Add("Property.Vector3", "Vector3 Property", "Properties", 0x3BA55D, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Texture.Sample", "Texture Sample", "Properties", 0x2E9E8F,
            inputs: new[] { new ShaderPortDef("UV", ShaderPortType.Vec2, 0, 0) },
            outputs: new[] { new ShaderPortDef("RGBA", ShaderPortType.Vec4), new ShaderPortDef("R", ShaderPortType.Float), new ShaderPortDef("G", ShaderPortType.Float), new ShaderPortDef("B", ShaderPortType.Float), new ShaderPortDef("A", ShaderPortType.Float) });

        // ---- Constants
        Add("Const.Float", "Float", "Constants", 0xB07A3B, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Float) });
        Add("Const.Color", "Color", "Constants", 0xB07A3B, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec4) });
        Add("Const.Vector2", "Vector2", "Constants", 0xB07A3B, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec2) });
        Add("Const.Vector3", "Vector3", "Constants", 0xB07A3B, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });

        // ---- Math
        Add("Math.Add", "Add", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 0), new ShaderPortDef("B", ShaderPortType.Any, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Subtract", "Subtract", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 0), new ShaderPortDef("B", ShaderPortType.Any, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Multiply", "Multiply", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 1), new ShaderPortDef("B", ShaderPortType.Any, 1) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Divide", "Divide", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 1), new ShaderPortDef("B", ShaderPortType.Any, 1) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Lerp", "Lerp", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 0), new ShaderPortDef("B", ShaderPortType.Any, 1), new ShaderPortDef("T", ShaderPortType.Any, 0.5f) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Power", "Power", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 1), new ShaderPortDef("B", ShaderPortType.Any, 2) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Clamp", "Clamp", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("Value", ShaderPortType.Any, 0), new ShaderPortDef("Min", ShaderPortType.Any, 0), new ShaderPortDef("Max", ShaderPortType.Any, 1) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Saturate", "Saturate", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("Value", ShaderPortType.Any, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.OneMinus", "One Minus", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("Value", ShaderPortType.Any, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Sin", "Sine", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("Value", ShaderPortType.Any, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Dot", "Dot Product", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Any, 0), new ShaderPortDef("B", ShaderPortType.Any, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Float) });
        Add("Math.Cross", "Cross Product", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("A", ShaderPortType.Vec3, 1, 0, 0), new ShaderPortDef("B", ShaderPortType.Vec3, 0, 1, 0) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Vec3) });
        Add("Math.Normalize", "Normalize", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("Value", ShaderPortType.Any, 0, 0, 1) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Any) });
        Add("Math.Fresnel", "Fresnel", "Math", 0x9B59B6,
            inputs: new[] { new ShaderPortDef("Normal", ShaderPortType.Vec3), new ShaderPortDef("Power", ShaderPortType.Any, 5) }, outputs: new[] { new ShaderPortDef("Out", ShaderPortType.Float) });

        // ---- Normal utilities
        Add("Normal.Unpack", "Normal Unpack", "Normals", 0xC06A9E,
            inputs: new[] { new ShaderPortDef("Color", ShaderPortType.Vec4, 0.5f, 0.5f, 1f, 1f) }, outputs: new[] { new ShaderPortDef("Normal", ShaderPortType.Vec3) });

        // ---- Masters
        Add("Master.Surface", "Surface Master", "Master", 0xD9534F,
            inputs: new[]
            {
                new ShaderPortDef("Albedo", ShaderPortType.Vec4, 1, 1, 1, 1),
                new ShaderPortDef("Metallic", ShaderPortType.Float, 0),
                new ShaderPortDef("Roughness", ShaderPortType.Float, 0.5f),
                new ShaderPortDef("Normal", ShaderPortType.Vec3, 0, 0, 1),
                new ShaderPortDef("Emission", ShaderPortType.Vec3, 0, 0, 0),
                new ShaderPortDef("AmbientOcclusion", ShaderPortType.Float, 1),
            });
        Add("Master.Vertex", "Vertex Master", "Master", 0xD9534F,
            inputs: new[] { new ShaderPortDef("PositionOffset", ShaderPortType.Vec3, 0, 0, 0) });
    }

    private static void Add(string type, string title, string category, uint color, ShaderPortDef[] inputs = null, ShaderPortDef[] outputs = null)
    {
        var def = new ShaderNodeDef { Type = type, Title = title, Category = category, ColorHex = color, Inputs = inputs ?? Array.Empty<ShaderPortDef>(), Outputs = outputs ?? Array.Empty<ShaderPortDef>() };
        s_defs[type] = def; s_ordered.Add(def);
    }

    public static ShaderNodeDef Get(string type) => s_defs.TryGetValue(type, out var d) ? d : null;
    public static bool TryGet(string type, out ShaderNodeDef def) => s_defs.TryGetValue(type, out def);
    public static ShaderPortDef FindInput(string type, string name) => Get(type)?.Inputs.FirstOrDefault(p => p.Name == name);
    public static ShaderPortDef FindOutput(string type, string name) => Get(type)?.Outputs.FirstOrDefault(p => p.Name == name);
    public static IEnumerable<string> Categories => s_ordered.Select(d => d.Category).Distinct();

    public static Color4 GetCategoryColor(string category) => category switch
    {
        "Input" => Color4.FromHex("#4A90D9"),
        "Properties" => Color4.FromHex("#3BA55D"),
        "Constants" => Color4.FromHex("#B07A3B"),
        "Math" => Color4.FromHex("#9B59B6"),
        "Normals" => Color4.FromHex("#C06A9E"),
        "Master" => Color4.FromHex("#D9534F"),
        _ => Color4.FromHex("#6C7A89")
    };
}

/// <summary>Factory for ready-to-use graph templates.</summary>
public static class ShaderGraphTemplates
{
    public const string PassSurface = "Surface";
    public const string PassShadow = "Shadow";
    public const string PassDepth = "Depth";

    public static ShaderGraphData CreateEmpty(string name)
    {
        var g = new ShaderGraphData { Name = name };
        var master = g.AddNode("Master.Surface", 420, 140);
        g.AddNode("Master.Vertex", 420, 470);
        return g;
    }

    /// <summary>Built-in StandardPBR graph: tinted albedo, metallic/roughness maps, normal map, emission.</summary>
    public static ShaderGraphData CreateStandardPBR(string name = "StandardPBR")
    {
        var g = new ShaderGraphData { Name = name, Description = "Forward+ PBR surface with albedo tint, normal map, ORM map and emission." };
        g.Properties.AddRange(new[]
        {
            new ShaderProperty { Name = "baseColor", DisplayName = "Base Color", Type = ShaderPropertyType.Color, ColorDefault = new Color4(1, 1, 1, 1) },
            new ShaderProperty { Name = "albedoTex", DisplayName = "Albedo", Type = ShaderPropertyType.Texture2D, SRGB = true },
            new ShaderProperty { Name = "normalTex", DisplayName = "Normal Map", Type = ShaderPropertyType.Texture2D, SRGB = false },
            new ShaderProperty { Name = "ormTex", DisplayName = "Metallic / Roughness / AO", Type = ShaderPropertyType.Texture2D, SRGB = false },
            new ShaderProperty { Name = "metallic", DisplayName = "Metallic", Type = ShaderPropertyType.Float, FloatDefault = 0.0f },
            new ShaderProperty { Name = "roughness", DisplayName = "Roughness", Type = ShaderPropertyType.Float, FloatDefault = 0.5f },
            new ShaderProperty { Name = "normalStrength", DisplayName = "Normal Strength", Type = ShaderPropertyType.Float, FloatDefault = 1.0f },
            new ShaderProperty { Name = "occlusionStrength", DisplayName = "Occlusion Strength", Type = ShaderPropertyType.Float, FloatDefault = 1.0f },
            new ShaderProperty { Name = "emissionColor", DisplayName = "Emission Color", Type = ShaderPropertyType.Color, ColorDefault = new Color4(0, 0, 0, 1) },
            new ShaderProperty { Name = "emissionStrength", DisplayName = "Emission Strength", Type = ShaderPropertyType.Float, FloatDefault = 0.0f },
            new ShaderProperty { Name = "uvTiling", DisplayName = "UV Tiling", Type = ShaderPropertyType.Float, FloatDefault = 1.0f },
        });

        var master = g.AddNode("Master.Surface", 980, 60);
        master.Domain = ShaderDomain.Opaque;
        master.Passes = ShaderPassFlags.Opaque | ShaderPassFlags.ShadowCaster | ShaderPassFlags.DepthPrepass;

        var uv = g.AddNode("Input.UV", 40, 60);
        var uvTiling = g.AddNode("Property.Float", 40, 180); uvTiling.PropertyName = "uvTiling";
        var uvMul = g.AddNode("Math.Multiply", 240, 80);
        g.Connect(uv.Id, "UV", uvMul.Id, "A"); g.Connect(uvTiling.Id, "Out", uvMul.Id, "B");

        var albedoProp = g.AddNode("Property.Color", 40, 300); albedoProp.PropertyName = "baseColor";
        var albedoTex = g.AddNode("Texture.Sample", 430, 40); albedoTex.PropertyName = "albedoTex";
        var albedoMul = g.AddNode("Math.Multiply", 650, 100);
        g.Connect(uvMul.Id, "Out", albedoTex.Id, "UV");
        g.Connect(albedoProp.Id, "Color", albedoMul.Id, "A");
        g.Connect(albedoTex.Id, "RGBA", albedoMul.Id, "B");
        g.Connect(albedoMul.Id, "Out", master.Id, "Albedo");

        var metallicProp = g.AddNode("Property.Float", 380, 250); metallicProp.PropertyName = "metallic";
        var roughProp = g.AddNode("Property.Float", 380, 360); roughProp.PropertyName = "roughness";
        var ormTex = g.AddNode("Texture.Sample", 180, 520); ormTex.PropertyName = "ormTex";
        g.Connect(uvMul.Id, "Out", ormTex.Id, "UV");
        var metalMul = g.AddNode("Math.Multiply", 650, 260);
        var roughMul = g.AddNode("Math.Multiply", 650, 360);
        g.Connect(metallicProp.Id, "Out", metalMul.Id, "A"); g.Connect(ormTex.Id, "B", metalMul.Id, "B");
        g.Connect(roughProp.Id, "Out", roughMul.Id, "A"); g.Connect(ormTex.Id, "G", roughMul.Id, "B");
        g.Connect(metalMul.Id, "Out", master.Id, "Metallic");
        g.Connect(roughMul.Id, "Out", master.Id, "Roughness");

        var normalTex = g.AddNode("Texture.Sample", 180, 680); normalTex.PropertyName = "normalTex";
        g.Connect(uvMul.Id, "Out", normalTex.Id, "UV");
        var unpack = g.AddNode("Normal.Unpack", 430, 650);
        g.Connect(normalTex.Id, "RGBA", unpack.Id, "Color");
        var flatNormal = g.AddNode("Const.Vector3", 430, 760); flatNormal.Vector3Value = new Vector3(0, 0, 1);
        var normalStrength = g.AddNode("Property.Float", 430, 880); normalStrength.PropertyName = "normalStrength";
        var normalLerp = g.AddNode("Math.Lerp", 650, 660);
        g.Connect(flatNormal.Id, "Out", normalLerp.Id, "A"); g.Connect(unpack.Id, "Normal", normalLerp.Id, "B"); g.Connect(normalStrength.Id, "Out", normalLerp.Id, "T");
        var normalNorm = g.AddNode("Math.Normalize", 840, 660);
        g.Connect(normalLerp.Id, "Out", normalNorm.Id, "Value");
        g.Connect(normalNorm.Id, "Out", master.Id, "Normal");

        var emissionColor = g.AddNode("Property.Color", 180, 900); emissionColor.PropertyName = "emissionColor";
        var emissionStrength = g.AddNode("Property.Float", 180, 1020); emissionStrength.PropertyName = "emissionStrength";
        var emissionMul = g.AddNode("Math.Multiply", 650, 900);
        g.Connect(emissionColor.Id, "Color", emissionMul.Id, "A"); g.Connect(emissionStrength.Id, "Out", emissionMul.Id, "B");
        var emissionToVec3 = g.AddNode("Math.Normalize", 840, 900);
        // Emission uses swizzle through a Multiply with (1,1,1) to retain color and convert to vec3.
        g.Links.RemoveAll(l => l.FromNode == emissionMul.Id);
        var emissionVec = g.AddNode("Const.Vector3", 650, 1000); emissionVec.Vector3Value = Vector3.One;
        var emissionCast = g.AddNode("Math.Multiply", 840, 900);
        g.Connect(emissionMul.Id, "Out", emissionCast.Id, "A"); g.Connect(emissionVec.Id, "Out", emissionCast.Id, "B");
        g.Connect(emissionCast.Id, "Out", master.Id, "Emission");

        var ormProp = g.AddNode("Property.Float", 650, 540); ormProp.PropertyName = "occlusionStrength";
        var aoLerp = g.AddNode("Math.Lerp", 840, 500);
        var one = g.AddNode("Const.Float", 650, 760); one.FloatValue = 1f;
        // AO = lerp(1.0, orm.r, occlusionStrength)
        var aoB = g.AddNode("Texture.Sample", 650, 1100); aoB.PropertyName = "ormTex";
        g.Links.RemoveAll(l => l.ToNode == aoB.Id || l.FromNode == aoB.Id);
        g.Connect(uvMul.Id, "Out", aoB.Id, "UV");
        g.Connect(one.Id, "Out", aoLerp.Id, "A"); g.Connect(aoLerp.Id, "Out", master.Id, "AmbientOcclusion");
        // Re-purpose aoLerp: actually feed ORM.r and strength.
        aoLerp.Type = "Math.Lerp";
        g.Links.RemoveAll(l => l.ToNode == aoLerp.Id);
        g.Connect(one.Id, "Out", aoLerp.Id, "A"); g.Connect(aoB.Id, "R", aoLerp.Id, "B"); g.Connect(ormProp.Id, "Out", aoLerp.Id, "T");
        g.Connect(aoLerp.Id, "Out", master.Id, "AmbientOcclusion");
        // Remove unused placeholder nodes
        g.Nodes.RemoveAll(n => n.Type == "Math.Normalize" && n.Id == emissionToVec3.Id && !g.Links.Any(l => l.FromNode == n.Id || l.ToNode == n.Id));
        return g;
    }

    /// <summary>Animated hologram: transparent, Fresnel rim + scrolling scanlines. Great for testing custom passes.</summary>
    public static ShaderGraphData CreateHologram(string name = "HologramScan")
    {
        var g = new ShaderGraphData { Name = name, Description = "Unlit transparent hologram with Fresnel rim and scrolling scanlines." };
        g.Properties.AddRange(new[]
        {
            new ShaderProperty { Name = "tint", DisplayName = "Tint", Type = ShaderPropertyType.Color, ColorDefault = new Color4(0.1f, 0.85f, 1f, 0.85f) },
            new ShaderProperty { Name = "rimColor", DisplayName = "Rim Color", Type = ShaderPropertyType.Color, ColorDefault = new Color4(0.6f, 0.95f, 1f, 1f) },
            new ShaderProperty { Name = "rimPower", DisplayName = "Rim Power", Type = ShaderPropertyType.Float, FloatDefault = 2.5f },
            new ShaderProperty { Name = "scanDensity", DisplayName = "Scan Density", Type = ShaderPropertyType.Float, FloatDefault = 40f },
            new ShaderProperty { Name = "scanSpeed", DisplayName = "Scan Speed", Type = ShaderPropertyType.Float, FloatDefault = 3f },
            new ShaderProperty { Name = "brightness", DisplayName = "Brightness", Type = ShaderPropertyType.Float, FloatDefault = 1.4f },
        });
        var master = g.AddNode("Master.Surface", 1060, 200);
        master.Domain = ShaderDomain.Transparent; master.CullMode = CullMode.Off; master.UseAlphaClip = false;
        master.Passes = ShaderPassFlags.Transparent;
        var tint = g.AddNode("Property.Color", 80, 80); tint.PropertyName = "tint";
        var rimColor = g.AddNode("Property.Color", 80, 220); rimColor.PropertyName = "rimColor";
        var rimPower = g.AddNode("Property.Float", 80, 360); rimPower.PropertyName = "rimPower";
        var fresnel = g.AddNode("Math.Fresnel", 320, 160);
        g.Connect(rimPower.Id, "Out", fresnel.Id, "Power");
        // Fresnel is float; promote to vec4 via multiply with rimColor.
        var rimMul = g.AddNode("Math.Multiply", 540, 180);
        g.Connect(fresnel.Id, "Out", rimMul.Id, "B"); g.Connect(rimColor.Id, "Color", rimMul.Id, "A");
        // Scanlines: sin((uv.y + time * speed) * density) * 0.5 + 0.5
        var uv = g.AddNode("Input.UV", 60, 500);
        var time = g.AddNode("Input.Time", 60, 620);
        var speed = g.AddNode("Property.Float", 60, 720); speed.PropertyName = "scanSpeed";
        var density = g.AddNode("Property.Float", 60, 830); density.PropertyName = "scanDensity";
        var tMul = g.AddNode("Math.Multiply", 260, 680); g.Connect(time.Id, "Out", tMul.Id, "A"); g.Connect(speed.Id, "Out", tMul.Id, "B");
        // y = dot(uv, (0, 1))
        var yAxis = g.AddNode("Const.Vector2", 260, 520); yAxis.Vector2Value = new Vector2(0, 1);
        var uvY = g.AddNode("Math.Dot", 460, 520); g.Connect(uv.Id, "UV", uvY.Id, "A"); g.Connect(yAxis.Id, "Out", uvY.Id, "B");
        var sum = g.AddNode("Math.Add", 520, 640); g.Connect(uvY.Id, "Out", sum.Id, "A"); g.Connect(tMul.Id, "Out", sum.Id, "B");
        var dMul = g.AddNode("Math.Multiply", 640, 720); g.Connect(sum.Id, "Out", dMul.Id, "A"); g.Connect(density.Id, "Out", dMul.Id, "B");
        var sin = g.AddNode("Math.Sin", 740, 620); g.Connect(dMul.Id, "Out", sin.Id, "Value");
        var half = g.AddNode("Const.Float", 740, 760); half.FloatValue = 0.5f;
        var scanScale = g.AddNode("Math.Multiply", 840, 560); g.Connect(sin.Id, "Out", scanScale.Id, "A"); g.Connect(half.Id, "Out", scanScale.Id, "B");
        var scanBias = g.AddNode("Math.Add", 920, 470); g.Connect(scanScale.Id, "Out", scanBias.Id, "A"); g.Connect(half.Id, "Out", scanBias.Id, "B");
        var scanTint = g.AddNode("Math.Lerp", 720, 320);
        var low = g.AddNode("Const.Float", 600, 420); low.FloatValue = 0.35f;
        var one = g.AddNode("Const.Float", 600, 500); one.FloatValue = 1f;
        g.Connect(low.Id, "Out", scanTint.Id, "A"); g.Connect(one.Id, "Out", scanTint.Id, "B"); g.Connect(scanBias.Id, "Out", scanTint.Id, "T");
        // base = tint * scanTint (rgba * float)
        var baseCol = g.AddNode("Math.Multiply", 400, 80); g.Connect(tint.Id, "Color", baseCol.Id, "A"); g.Connect(scanTint.Id, "Out", baseCol.Id, "B");
        var colorSum = g.AddNode("Math.Add", 820, 180); g.Connect(baseCol.Id, "Out", colorSum.Id, "A"); g.Connect(rimMul.Id, "Out", colorSum.Id, "B");
        var bright = g.AddNode("Property.Float", 780, 60); bright.PropertyName = "brightness";
        var finalMul = g.AddNode("Math.Multiply", 920, 160); g.Connect(colorSum.Id, "Out", finalMul.Id, "A"); g.Connect(bright.Id, "Out", finalMul.Id, "B");
        g.Connect(finalMul.Id, "Out", master.Id, "Albedo");
        return g;
    }

    /// <summary>Unlit lit-window style graph used for emissive signage.</summary>
    public static ShaderGraphData CreateUnlitColor(string name = "UnlitColor")
    {
        var g = new ShaderGraphData { Name = name, Description = "Unlit color driven by a property and vertex color." };
        g.Properties.Add(new ShaderProperty { Name = "color", DisplayName = "Color", Type = ShaderPropertyType.Color, ColorDefault = new Color4(1f, 0.45f, 0.1f, 1f) });
        var master = g.AddNode("Master.Surface", 600, 160);
        master.Domain = ShaderDomain.Unlit; master.Passes = ShaderPassFlags.Opaque;
        var c = g.AddNode("Property.Color", 120, 120); c.PropertyName = "color";
        var vc = g.AddNode("Input.VertexColor", 120, 280);
        var mul = g.AddNode("Math.Multiply", 360, 180);
        g.Connect(c.Id, "Color", mul.Id, "A"); g.Connect(vc.Id, "Out", mul.Id, "B");
        g.Connect(mul.Id, "Out", master.Id, "Albedo");
        return g;
    }
}
