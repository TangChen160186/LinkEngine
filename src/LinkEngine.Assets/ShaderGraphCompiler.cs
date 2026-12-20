using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LinkEngine.Core;

namespace LinkEngine.Assets;

public enum ShaderPassKind { Surface, Shadow, Depth }

public sealed class ShaderTextureBinding
{
    public string PropertyName { get; set; } = "";
    public string UniformName { get; set; } = "";
    public int Binding { get; set; }
}

public sealed class CompiledShader
{
    public ShaderPassKind PassKind { get; set; }
    public string VertexSource { get; set; } = "";
    public string FragmentSource { get; set; } = "";
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<ShaderTextureBinding> TextureBindings { get; set; } = new();
    public string Hash { get; set; } = "";
    public bool Success => Errors.Count == 0;
    public string HashKey => Hash + "_" + PassKind;
}

/// <summary>
/// Compiles a ShaderGraphData into GLSL 4.50 sources for the Forward+ pipeline passes:
/// Surface (Opaque/Transparent/Unlit), ShadowCaster and DepthPrepass.
/// </summary>
public static class ShaderGraphCompiler
{
    public static string ComputeHash(ShaderGraphData graph, ShaderPassKind pass)
    {
        var json = JsonUtil.Serialize(graph, false) + "|" + pass + "|v3";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    public static CompiledShader Compile(ShaderGraphData graph, ShaderPassKind passKind)
    {
        var result = new CompiledShader { PassKind = passKind, Hash = ComputeHash(graph, passKind) };
        if (graph == null) { result.Errors.Add("Shader graph is null."); return result; }
        var errors = new List<string>();
        var warnings = new List<string>();
        var surface = graph.SurfaceNode;
        if (surface == null) errors.Add("Missing required 'Surface Master' node.");

        // ----- properties / uniform declarations
        var propDecls = new StringBuilder();
        var uniforms = new List<(ShaderProperty prop, string name, int binding)>();
        var usedNames = new HashSet<string>();
        for (int i = 0; i < graph.Properties.Count; i++)
        {
            var p = graph.Properties[i];
            if (string.IsNullOrWhiteSpace(p.Name)) { errors.Add($"Property #{i} has an empty name."); continue; }
            if (!usedNames.Add(p.Name)) { errors.Add($"Duplicate property name '{p.Name}'."); continue; }
            var un = "uProp_" + PathUtil.SanitizeIdentifier(p.Name);
            int binding = 8 + i;
            string glslType = p.Type switch
            {
                ShaderPropertyType.Float => "float",
                ShaderPropertyType.Color => "vec4",
                ShaderPropertyType.Vector2 => "vec2",
                ShaderPropertyType.Vector3 => "vec3",
                _ => "sampler2D"
            };
            propDecls.AppendLine(p.Type == ShaderPropertyType.Texture2D
                ? $"layout(binding = {binding}) uniform sampler2D {un};"
                : $"uniform {glslType} {un};");
            uniforms.Add((p, un, binding));
            if (p.Type == ShaderPropertyType.Texture2D) result.TextureBindings.Add(new ShaderTextureBinding { PropertyName = p.Name, UniformName = un, Binding = binding });
        }
        if (graph.Properties.Count > 24) warnings.Add("More than 24 texture properties exceed reserved texture units (8+).");

        // ----- vertex graph function
        var vctx = new CodeGen(graph, errors, uniforms, isVertexStage: true);
        string vertexOffset = "vec3(0.0)";
        var vMaster = graph.VertexNode;
        if (vMaster != null && graph.Links.Any(l => l.ToNode == vMaster.Id && l.ToPort == "PositionOffset"))
        {
            var off = vctx.GetInput(vMaster, "PositionOffset", ShaderPortType.Vec3);
            vertexOffset = off.Code;
        }
        string vertexFunc = $"vec3 EvaluateVertexOffset(VertexIn s)\n{{\n{vctx.Body}    return {vertexOffset};\n}}\n";

        // ----- fragment surface function
        var fctx = new CodeGen(graph, errors, uniforms, isVertexStage: false);
        string surfaceFunc = "SurfaceOut EvaluateSurface(SurfaceIn s)\n{\n    SurfaceOut o;\n";
        if (surface != null)
        {
            var albedo = fctx.GetInput(surface, "Albedo", ShaderPortType.Vec4);
            var metallic = fctx.GetInput(surface, "Metallic", ShaderPortType.Float);
            var roughness = fctx.GetInput(surface, "Roughness", ShaderPortType.Float);
            var normal = fctx.GetInput(surface, "Normal", ShaderPortType.Vec3);
            var emission = fctx.GetInput(surface, "Emission", ShaderPortType.Vec3);
            var ao = fctx.GetInput(surface, "AmbientOcclusion", ShaderPortType.Float);
            surfaceFunc += fctx.Body;
            surfaceFunc += $"    o.Albedo = {albedo.Code};\n    o.Metallic = {metallic.Code};\n    o.Roughness = {roughness.Code};\n";
            surfaceFunc += $"    o.NormalTS = {normal.Code};\n    o.Emission = {emission.Code};\n    o.AmbientOcclusion = {ao.Code};\n";
        }
        else
        {
            surfaceFunc += "    o.Albedo = vec4(1.0, 0.0, 1.0, 1.0); o.Metallic = 0.0; o.Roughness = 0.5; o.NormalTS = vec3(0.0,0.0,1.0); o.Emission = vec3(0.0); o.AmbientOcclusion = 1.0;\n";
        }
        surfaceFunc += "    return o;\n}\n";

        // Deduplicate errors
        errors = errors.Distinct().ToList();
        result.Errors.AddRange(errors);
        result.Warnings.AddRange(warnings.Distinct());

        string clipVP = passKind == ShaderPassKind.Shadow ? "uFrame.uSunViewProj" : "uFrame.uViewProj";
        result.VertexSource = BuildVertexShader(propDecls.ToString(), vertexFunc, clipVP);
        result.FragmentSource = BuildFragmentShader(propDecls.ToString(), surfaceFunc, passKind == ShaderPassKind.Surface);
        if (passKind == ShaderPassKind.Surface && surface != null)
        {
            result.FragmentSource = result.FragmentSource
                .Replace("/*DOMAIN*/", ((int)surface.Domain).ToString())
                .Replace("/*ALPHACLIP*/", surface.UseAlphaClip ? "1" : "0")
                .Replace("/*ALPHACUTOFF*/", F(surface.AlphaCutoff));
        }
        return result;
    }

    public static string BuildComputeCullerSource() => GlslTemplates.LightCullingCompute;
    public static string BuildSkyVertexSource() => GlslTemplates.SkyVertex;
    public static string BuildSkyFragmentSource() => GlslTemplates.SkyFragment;
    public static string BuildTonemapVertexSource() => GlslTemplates.FullscreenVertex;
    public static string BuildTonemapFragmentSource() => GlslTemplates.TonemapFragment;
    public static string BuildLineVertexSource() => GlslTemplates.LineVertex;
    public static string BuildLineFragmentSource() => GlslTemplates.LineFragment;

    public static string F(float v)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) return "0.0";
        var s = v.ToString("0.0#########", CultureInfo.InvariantCulture);
        return s;
    }

    // =====================================================================
    private sealed class CodeGen
    {
        public readonly StringBuilder Body = new();
        private readonly ShaderGraphData _g;
        private readonly List<string> _errors;
        private readonly Dictionary<string, (ShaderProperty prop, string name, int binding)> _props = new(StringComparer.OrdinalIgnoreCase);
        private readonly bool _vertex;
        private readonly Dictionary<(int, string), Expr> _memo = new();
        private readonly HashSet<int> _visiting = new();
        private readonly Dictionary<(int, string), ShaderLink> _links = new();

        public CodeGen(ShaderGraphData g, List<string> errors, List<(ShaderProperty, string, int)> uniforms, bool isVertexStage)
        {
            _g = g; _errors = errors; _vertex = isVertexStage;
            foreach (var u in uniforms) _props[u.Item1.Name] = u;
            // last link wins for an input; validation removes duplicates via Connect()
            foreach (var l in g.Links) _links[(l.ToNode, l.ToPort)] = l;
        }

        public struct Expr { public string Code; public ShaderPortType Type; public Expr(string code, ShaderPortType type) { Code = code; Type = type; } }

        private static int Rank(ShaderPortType t) => t switch { ShaderPortType.Any => 1, ShaderPortType.Float => 1, ShaderPortType.Vec2 => 2, ShaderPortType.Vec3 => 3, ShaderPortType.Vec4 => 4, _ => 0 };
        private static ShaderPortType Widen(ShaderPortType a, ShaderPortType b)
        {
            int ra = Rank(a), rb = Rank(b);
            if (ra == 0) return b; if (rb == 0) return a;
            return ra >= rb ? Normalize(a) : Normalize(b);
        }
        private static ShaderPortType Normalize(ShaderPortType t) => t == ShaderPortType.Any ? ShaderPortType.Float : t;
        public static bool IsNumeric(ShaderPortType t) => t is ShaderPortType.Any or ShaderPortType.Float or ShaderPortType.Vec2 or ShaderPortType.Vec3 or ShaderPortType.Vec4;

        private static string TypeName(ShaderPortType t) => t switch { ShaderPortType.Float => "float", ShaderPortType.Vec2 => "vec2", ShaderPortType.Vec3 => "vec3", ShaderPortType.Vec4 => "vec4", _ => "float" };

        public static Expr Convert(Expr e, ShaderPortType target)
        {
            if (target == ShaderPortType.Any) return e;
            var from = Normalize(e.Type);
            if (from == target) return e;
            if (!IsNumeric(from) || !IsNumeric(target)) return e;
            string c = e.Code;
            return (from, target) switch
            {
                (ShaderPortType.Float, ShaderPortType.Vec2) => new($"vec2({c})", target),
                (ShaderPortType.Float, ShaderPortType.Vec3) => new($"vec3({c})", target),
                (ShaderPortType.Float, ShaderPortType.Vec4) => new($"vec4({c})", target),
                (ShaderPortType.Vec2, ShaderPortType.Float) => new($"({c}).x", target),
                (ShaderPortType.Vec2, ShaderPortType.Vec3) => new($"vec3({c}, 0.0)", target),
                (ShaderPortType.Vec2, ShaderPortType.Vec4) => new($"vec4({c}, 0.0, 1.0)", target),
                (ShaderPortType.Vec3, ShaderPortType.Float) => new($"({c}).x", target),
                (ShaderPortType.Vec3, ShaderPortType.Vec2) => new($"({c}).xy", target),
                (ShaderPortType.Vec3, ShaderPortType.Vec4) => new($"vec4({c}, 1.0)", target),
                (ShaderPortType.Vec4, ShaderPortType.Float) => new($"({c}).x", target),
                (ShaderPortType.Vec4, ShaderPortType.Vec2) => new($"({c}).xy", target),
                (ShaderPortType.Vec4, ShaderPortType.Vec3) => new($"({c}).xyz", target),
                _ => e
            };
        }

        private string Literal(ShaderPortDef port)
        {
            float[] d = port.Default ?? Array.Empty<float>();
            float At(int i, float def = 0f) => i < d.Length ? d[i] : def;
            switch (port.Type)
            {
                case ShaderPortType.Vec2: return $"vec2({F(At(0))}, {F(At(1))})";
                case ShaderPortType.Vec3: return $"vec3({F(At(0))}, {F(At(1))}, {F(At(2))})";
                case ShaderPortType.Vec4: return $"vec4({F(At(0, 1))}, {F(At(1, 1))}, {F(At(2, 1))}, {F(At(3, 1))})";
                default: return F(At(0));
            }
        }

        public Expr GetInput(ShaderNode node, string portName, ShaderPortType desired = ShaderPortType.Any)
        {
            var def = ShaderNodeRegistry.FindInput(node.Type, portName) ?? new ShaderPortDef(portName, ShaderPortType.Float, 0);
            if (_links.TryGetValue((node.Id, portName), out var link))
            {
                var src = EvalPort(link.FromNode, link.FromPort);
                if (desired == ShaderPortType.Any) return src;
                return Convert(src, desired);
            }
            var lit = new Expr(Literal(def), def.Type == ShaderPortType.Any ? ShaderPortType.Float : def.Type);
            if (desired == ShaderPortType.Any) return lit;
            return Convert(lit, desired);
        }

        public bool HasLink(ShaderNode node, string portName) => _links.ContainsKey((node.Id, portName));

        public Expr EvalPort(int nodeId, string portName)
        {
            if (_memo.TryGetValue((nodeId, portName), out var cached)) return cached;
            var node = _g.FindNode(nodeId);
            if (node == null) { Error($"Link references missing node #{nodeId}."); return new Expr("0.0", ShaderPortType.Float); }
            if (_visiting.Contains(nodeId)) { Error($"Cycle detected in shader graph at node '{node.Type}' (#{nodeId})."); return new Expr("0.0", ShaderPortType.Float); }
            var def = ShaderNodeRegistry.Get(node.Type);
            if (def == null) { Error($"Unknown node type '{node.Type}'."); return new Expr("0.0", ShaderPortType.Float); }
            var outDef = def.Outputs.FirstOrDefault(p => p.Name == portName);
            if (outDef == null) { Error($"Node '{def.Title}' has no output port '{portName}'."); return new Expr("0.0", ShaderPortType.Float); }
            _visiting.Add(nodeId);
            try
            {
                var outputs = EvaluateNode(node, def);
                foreach (var kv in outputs) _memo[(nodeId, kv.Key)] = kv.Value;
            }
            finally { _visiting.Remove(nodeId); }
            if (_memo.TryGetValue((nodeId, portName), out var r)) return r;
            return new Expr("0.0", ShaderPortType.Float);
        }

        private void Error(string msg) { if (!_errors.Contains(msg)) _errors.Add(msg); }

        private string Temp(ShaderPortType type, string expr)
        {
            string name = $"n{_memo.Count}_{Body.Length}";
            // deterministic name based on current line index
            name = $"t{_lineCounter++}";
            Body.AppendLine($"    {TypeName(Normalize(type))} {name} = {expr};");
            return name;
        }
        private int _lineCounter = 0;

        private Dictionary<string, Expr> EvaluateNode(ShaderNode node, ShaderNodeDef def)
        {
            var res = new Dictionary<string, Expr>();
            switch (node.Type)
            {
                case "Input.UV": res["UV"] = new("s.UV", ShaderPortType.Vec2); return res;
                case "Input.PositionOS": res["Out"] = new("s.PositionOS", ShaderPortType.Vec3); return res;
                case "Input.NormalOS": res["Out"] = new("s.NormalOS", ShaderPortType.Vec3); return res;
                case "Input.PositionWS": res["Out"] = new("s.PositionWS", ShaderPortType.Vec3); return res;
                case "Input.NormalWS": res["Out"] = new("s.NormalWS", ShaderPortType.Vec3); return res;
                case "Input.TangentWS": res["Out"] = new("s.TangentWS", ShaderPortType.Vec3); return res;
                case "Input.BitangentWS": res["Out"] = new("s.BitangentWS", ShaderPortType.Vec3); return res;
                case "Input.ViewDirWS": res["Out"] = new("s.ViewDirWS", ShaderPortType.Vec3); return res;
                case "Input.VertexColor": res["Out"] = new("s.Color", ShaderPortType.Vec4); return res;
                case "Input.Time": res["Out"] = new("s.Time", ShaderPortType.Float); return res;
            }

            if (node.Type.StartsWith("Property."))
            {
                if (string.IsNullOrEmpty(node.PropertyName) || !_props.TryGetValue(node.PropertyName, out var p))
                {
                    Error($"Node '{def.Title}' (#{node.Id}) references missing property '{node.PropertyName}'.");
                    res[def.Outputs[0].Name] = new Expr(Literal(def.Outputs[0]), Normalize(def.Outputs[0].Type)); return res;
                }
                bool ok = def.Type switch
                {
                    "Property.Float" => p.prop.Type == ShaderPropertyType.Float,
                    "Property.Color" => p.prop.Type == ShaderPropertyType.Color,
                    "Property.Vector2" => p.prop.Type == ShaderPropertyType.Vector2,
                    "Property.Vector3" => p.prop.Type == ShaderPropertyType.Vector3,
                    _ => false
                };
                if (!ok) { Error($"Property '{node.PropertyName}' has type {p.prop.Type}, incompatible with {def.Title} (#{node.Id})."); }
                res[def.Outputs[0].Name] = new Expr(p.name, Normalize(def.Outputs[0].Type)); return res;
            }
            if (node.Type == "Texture.Sample")
            {
                if (string.IsNullOrEmpty(node.PropertyName) || !_props.TryGetValue(node.PropertyName, out var p) || p.prop.Type != ShaderPropertyType.Texture2D)
                {
                    Error($"Texture Sample node (#{node.Id}) references missing Texture2D property '{node.PropertyName}'.");
                    foreach (var o in def.Outputs) res[o.Name] = new Expr(Literal(new ShaderPortDef("", o.Type, 0, 0, 0, 1)), Normalize(o.Type));
                    return res;
                }
                var uv = GetInput(node, "UV", ShaderPortType.Vec2);
                string tmp = $"t{_lineCounter++}";
                Body.AppendLine($"    vec4 {tmp} = texture({p.name}, {uv.Code});");
                res["RGBA"] = new(tmp, ShaderPortType.Vec4);
                res["R"] = new($"({tmp}).r", ShaderPortType.Float);
                res["G"] = new($"({tmp}).g", ShaderPortType.Float);
                res["B"] = new($"({tmp}).b", ShaderPortType.Float);
                res["A"] = new($"({tmp}).a", ShaderPortType.Float);
                return res;
            }

            switch (node.Type)
            {
                case "Const.Float": res["Out"] = new(F(node.FloatValue), ShaderPortType.Float); return res;
                case "Const.Vector2": res["Out"] = new($"vec2({F(node.Vector2Value.X)}, {F(node.Vector2Value.Y)})", ShaderPortType.Vec2); return res;
                case "Const.Vector3": res["Out"] = new($"vec3({F(node.Vector3Value.X)}, {F(node.Vector3Value.Y)}, {F(node.Vector3Value.Z)})", ShaderPortType.Vec3); return res;
                case "Const.Color": res["Out"] = new($"vec4({F(node.ColorValue.R)}, {F(node.ColorValue.G)}, {F(node.ColorValue.B)}, {F(node.ColorValue.A)})", ShaderPortType.Vec4); return res;
            }

            switch (node.Type)
            {
                case "Math.Add": case "Math.Subtract": case "Math.Multiply": case "Math.Divide":
                {
                    var a = GetInput(node, "A", ShaderPortType.Any); var b = GetInput(node, "B", ShaderPortType.Any);
                    var t = Widen(a.Type, b.Type); a = Convert(a, t); b = Convert(b, t);
                    string op = node.Type switch { "Math.Add" => "+", "Math.Subtract" => "-", "Math.Multiply" => "*", _ => "/" };
                    string tmp = Temp(t, $"({a.Code}) {op} ({b.Code})");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Lerp":
                {
                    var a = GetInput(node, "A", ShaderPortType.Any); var b = GetInput(node, "B", ShaderPortType.Any);
                    var t = Widen(a.Type, b.Type); a = Convert(a, t); b = Convert(b, t);
                    var f = GetInput(node, "T", ShaderPortType.Float);
                    string tmp = Temp(t, $"mix({a.Code}, {b.Code}, {f.Code})");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Power":
                {
                    var a = GetInput(node, "A", ShaderPortType.Any); var b = GetInput(node, "B", ShaderPortType.Any);
                    var t = Widen(a.Type, b.Type); a = Convert(a, t); b = Convert(b, t);
                    string tmp = Temp(t, $"pow(max({a.Code}, {TypeName(t)}(0.0)), {b.Code})");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Clamp":
                {
                    var v = GetInput(node, "Value", ShaderPortType.Any);
                    var t = Normalize(v.Type);
                    var mn = GetInput(node, "Min", t); var mx = GetInput(node, "Max", t);
                    string tmp = Temp(t, $"clamp({v.Code}, {mn.Code}, {mx.Code})");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Saturate":
                {
                    var v = GetInput(node, "Value", ShaderPortType.Any); var t = Normalize(v.Type);
                    string tmp = Temp(t, $"clamp({v.Code}, {TypeName(t)}(0.0), {TypeName(t)}(1.0))");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.OneMinus":
                {
                    var v = GetInput(node, "Value", ShaderPortType.Any); var t = Normalize(v.Type);
                    string tmp = Temp(t, $"{TypeName(t)}(1.0) - ({v.Code})");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Sin":
                {
                    var v = GetInput(node, "Value", ShaderPortType.Any); var t = Normalize(v.Type);
                    string tmp = Temp(t, $"sin({v.Code})");
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Dot":
                {
                    var a = GetInput(node, "A", ShaderPortType.Any); var b = GetInput(node, "B", ShaderPortType.Any);
                    var t = Widen(a.Type, b.Type); a = Convert(a, t); b = Convert(b, t);
                    string expr = Rank(t) <= 1 ? $"({a.Code}) * ({b.Code})" : $"dot({a.Code}, {b.Code})";
                    string tmp = Temp(ShaderPortType.Float, expr);
                    res["Out"] = new(tmp, ShaderPortType.Float); return res;
                }
                case "Math.Cross":
                {
                    var a = GetInput(node, "A", ShaderPortType.Vec3); var b = GetInput(node, "B", ShaderPortType.Vec3);
                    string tmp = Temp(ShaderPortType.Vec3, $"cross({a.Code}, {b.Code})");
                    res["Out"] = new(tmp, ShaderPortType.Vec3); return res;
                }
                case "Math.Normalize":
                {
                    var v = GetInput(node, "Value", ShaderPortType.Any); var t = Normalize(v.Type);
                    string expr = Rank(t) <= 1 ? $"({v.Code})" : $"normalize({v.Code})";
                    string tmp = Temp(t, expr);
                    res["Out"] = new(tmp, t); return res;
                }
                case "Math.Fresnel":
                {
                    string nrm = HasLink(node, "Normal") ? GetInput(node, "Normal", ShaderPortType.Vec3).Code : "s.NormalWS";
                    var p = GetInput(node, "Power", ShaderPortType.Float);
                    string tmp = Temp(ShaderPortType.Float, $"pow(1.0 - clamp(dot(normalize({nrm}), s.ViewDirWS), 0.0, 1.0), max({p.Code}, 0.001))");
                    res["Out"] = new(tmp, ShaderPortType.Float); return res;
                }
                case "Normal.Unpack":
                {
                    // Reconstruct Z from XY so two-channel (BC5 / RGTC2) normal maps work as well as full RGBA maps.
                    var c = GetInput(node, "Color", ShaderPortType.Vec4);
                    string tmp = Temp(ShaderPortType.Vec3, $"NormalUnpack({c.Code})");
                    res["Normal"] = new(tmp, ShaderPortType.Vec3); return res;
                }
            }
            Error($"Unsupported shader node type '{node.Type}' (#{node.Id}).");
            foreach (var o in def.Outputs) res[o.Name] = new Expr(Literal(o), Normalize(o.Type));
            return res;
        }
    }

    // =====================================================================
    private static string BuildVertexShader(string propDecls, string vertexFunc, string clipVP) => $$"""
#version 450 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec4 aTangent;
layout(location = 3) in vec2 aTexCoord;
layout(location = 4) in vec4 aColor;
layout(location = 5) in vec4 aBones;
layout(location = 6) in vec4 aWeights;

{{GlslTemplates.FrameBlock}}
layout(std140, binding = 1) uniform BonePalette { mat4 uBones[128]; };
{{propDecls}}
uniform mat4 uModel;
uniform int uSkinned;

out VSOut
{
    vec3 PositionWS;
    vec3 NormalWS;
    vec4 TangentWS;
    vec2 UV;
    vec4 Color;
    vec3 PositionOS;
    vec3 NormalOS;
} vOut;

struct VertexIn
{
    vec3 PositionOS; vec3 NormalOS; vec3 PositionWS; vec3 NormalWS; vec3 TangentWS; vec3 BitangentWS;
    vec2 UV; vec4 Color; vec3 ViewDirWS; float Time;
};

{{vertexFunc}}

void main()
{
    vec3 localPos = aPosition;
    vec3 localNormal = aNormal;
    vec4 localTangent = aTangent;
    if (uSkinned != 0)
    {
        int bi0 = int(aBones.x + 0.5); int bi1 = int(aBones.y + 0.5); int bi2 = int(aBones.z + 0.5); int bi3 = int(aBones.w + 0.5);
        mat4 skin = uBones[bi0] * aWeights.x + uBones[bi1] * aWeights.y + uBones[bi2] * aWeights.z + uBones[bi3] * aWeights.w;
        localPos = (skin * vec4(localPos, 1.0)).xyz;
        localNormal = mat3(skin) * localNormal;
        localTangent.xyz = mat3(skin) * localTangent.xyz;
    }
    vec3 baseWorldPos = (uModel * vec4(localPos, 1.0)).xyz;
    vec3 worldNormalBase = normalize(mat3(uModel) * localNormal);
    vec3 worldTangentBase = normalize(mat3(uModel) * localTangent.xyz);
    vec3 worldBitangentBase = cross(worldNormalBase, worldTangentBase) * (localTangent.w < 0.0 ? -1.0 : 1.0);
    VertexIn vin;
    vin.PositionOS = localPos; vin.NormalOS = localNormal; vin.UV = aTexCoord; vin.Color = aColor;
    vin.PositionWS = baseWorldPos; vin.NormalWS = worldNormalBase; vin.TangentWS = worldTangentBase; vin.BitangentWS = worldBitangentBase;
    vin.ViewDirWS = normalize(uFrame.uCameraPos.xyz - baseWorldPos); vin.Time = uFrame.uSceneParams.x;
    vec3 offset = EvaluateVertexOffset(vin);
    vec3 displacedPos = localPos + offset;
    vec4 worldPos = uModel * vec4(displacedPos, 1.0);
    vOut.PositionWS = worldPos.xyz;
    vOut.NormalWS = worldNormalBase;
    vOut.TangentWS = vec4(worldTangentBase, localTangent.w);
    vOut.UV = aTexCoord;
    vOut.Color = aColor;
    vOut.PositionOS = localPos;
    vOut.NormalOS = localNormal;
    gl_Position = {{clipVP}} * worldPos;
}
""";

    private static string BuildFragmentShader(string propDecls, string surfaceFunc, bool withLighting) => $$"""
#version 450 core
{{GlslTemplates.FrameBlock}}
{{GlslTemplates.LightBuffers}}
layout(binding = 5) uniform sampler2D uShadowMap;
layout(binding = 6) uniform sampler2D uSceneDepth;
{{propDecls}}
in VSOut
{
    vec3 PositionWS;
    vec3 NormalWS;
    vec4 TangentWS;
    vec2 UV;
    vec4 Color;
    vec3 PositionOS;
    vec3 NormalOS;
} vOut;

struct SurfaceIn
{
    vec3 PositionOS; vec3 NormalOS; vec3 PositionWS; vec3 NormalWS; vec3 TangentWS; vec3 BitangentWS;
    vec2 UV; vec4 Color; vec3 ViewDirWS; float Time;
};
struct SurfaceOut
{
    vec4 Albedo; float Metallic; float Roughness; vec3 NormalTS; vec3 Emission; float AmbientOcclusion;
};

// Reconstructs tangent-space Z from XY so two-channel (BC5 / RGTC2) normal maps sample correctly.
vec3 NormalUnpack(vec4 c)
{
    vec2 xy = c.xy * 2.0 - 1.0;
    float z = sqrt(max(0.0, 1.0 - dot(xy, xy)));
    return normalize(vec3(xy, z));
}

{{surfaceFunc}}

out vec4 FragColor;

{{(withLighting ? GlslTemplates.SurfaceLighting : "uniform int uUseAlphaClip; uniform float uAlphaCutoff;")}}

SurfaceIn BuildSurfaceIn()
{
    SurfaceIn s;
    vec3 Ng = normalize(vOut.NormalWS);
    vec3 T = normalize(vOut.TangentWS.xyz - Ng * dot(Ng, vOut.TangentWS.xyz));
    float hand = vOut.TangentWS.w < 0.0 ? -1.0 : 1.0;
    s.PositionOS = vOut.PositionOS; s.NormalOS = vOut.NormalOS; s.PositionWS = vOut.PositionWS; s.NormalWS = Ng;
    s.TangentWS = T; s.BitangentWS = cross(Ng, T) * hand;
    s.UV = vOut.UV; s.Color = vOut.Color; s.ViewDirWS = normalize(uFrame.uCameraPos.xyz - vOut.PositionWS); s.Time = uFrame.uSceneParams.x;
    return s;
}

void main()
{
    SurfaceIn s = BuildSurfaceIn();
    SurfaceOut surf = EvaluateSurface(s);
{{(withLighting ? "    ShadeForwardPlus(s, surf);" : "    if (uUseAlphaClip != 0 && surf.Albedo.a < uAlphaCutoff) discard;\n    FragColor = vec4(1.0);")}}
}
""";
}

/// <summary>Static GLSL 4.50 snippets used by the Forward+ pipeline and the shader graph templates.</summary>
public static class GlslTemplates
{
    public const string FrameBlock = """
layout(std140, binding = 0) uniform FrameData
{
    mat4 uView;
    mat4 uProj;
    mat4 uViewProj;
    mat4 uSunViewProj;
    mat4 uInvProj;
    mat4 uInvView;
    vec4 uCameraPos;
    vec4 uSunDir;
    vec4 uSunColor;
    vec4 uAmbientSky;
    vec4 uAmbientGround;
    vec4 uFogColor;
    vec4 uSceneParams; // x=time, y=exposure, z=shadowEnabled, w=lightCullingEnabled
    uvec4 uTileParams; // x=tileSize, y=tilesX, z=tilesY, w=maxLightsPerTile
} uFrame;
""";

    public const string LightBuffers = """
struct GpuLight { vec4 posRange; vec4 colorIntensity; vec4 dirCos; vec4 params; };
layout(std430, binding = 2) readonly buffer LightBuffer { GpuLight uLights[]; };
layout(std430, binding = 3) readonly buffer TileGrid { uvec2 uTileGrid[]; };
layout(std430, binding = 4) readonly buffer LightIndices { uint uLightIndices[]; };
""";

    public const string SurfaceLighting = """
uniform int uSurfaceDomain;   // 0 = Opaque, 1 = Transparent, 2 = Unlit
uniform int uUseAlphaClip;
uniform float uAlphaCutoff;

const float LE_PI = 3.14159265359;

float D_GGX(float NoH, float a)
{
    float a2 = a * a;
    float d = NoH * NoH * (a2 - 1.0) + 1.0;
    return a2 / (LE_PI * d * d + 1e-7);
}

float V_SmithGGXCorrelated(float NoV, float NoL, float a)
{
    float a2 = a * a;
    float gv = NoL * sqrt(NoV * NoV * (1.0 - a2) + a2);
    float gl = NoV * sqrt(NoL * NoL * (1.0 - a2) + a2);
    return 0.5 / (gv + gl + 1e-5);
}

vec3 F_Schlick(float u, vec3 f0)
{
    return f0 + (vec3(1.0) - f0) * pow(clamp(1.0 - u, 0.0, 1.0), 5.0);
}

vec3 EvaluateBRDF(vec3 N, vec3 V, vec3 L, vec3 albedo, float metallic, float roughness, vec3 f0)
{
    float NoL = max(dot(N, L), 0.0);
    if (NoL <= 0.0) return vec3(0.0);
    float NoV = max(dot(N, V), 1e-4);
    vec3 H = normalize(V + L);
    float NoH = max(dot(N, H), 0.0);
    float VoH = max(dot(V, H), 0.0);
    float a = roughness * roughness;
    float D = D_GGX(NoH, a);
    float Vis = V_SmithGGXCorrelated(NoV, NoL, a);
    vec3 F = F_Schlick(VoH, f0);
    vec3 spec = D * Vis * F;
    vec3 diff = (vec3(1.0) - F) * (1.0 - metallic) * albedo / LE_PI;
    return (diff + spec) * NoL;
}

float SampleShadow(vec3 worldPos, vec3 Ng, vec3 L)
{
    if (uFrame.uSceneParams.z < 0.5) return 1.0;
    vec4 sc = uFrame.uSunViewProj * vec4(worldPos + Ng * 0.035 + L * 0.02, 1.0);
    vec3 p = sc.xyz / sc.w;
    vec3 uvz = vec3(p.xy * 0.5 + 0.5, p.z);
    if (uvz.x < 0.0 || uvz.x > 1.0 || uvz.y < 0.0 || uvz.y > 1.0 || uvz.z > 1.0) return 1.0;
    vec2 texel = 1.0 / vec2(textureSize(uShadowMap, 0));
    float bias = 0.0012;
    float sum = 0.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float d = texture(uShadowMap, uvz.xy + vec2(x, y) * texel).r;
            sum += (uvz.z - bias <= d) ? 1.0 : 0.0;
        }
    return sum / 9.0;
}

void ShadeForwardPlus(SurfaceIn s, SurfaceOut surf)
{
    vec4 albedo = surf.Albedo;
    vec3 albedoRGB = max(albedo.rgb, vec3(0.0));
    float metallic = clamp(surf.Metallic, 0.0, 1.0);
    float roughness = clamp(surf.Roughness, 0.045, 1.0);
    if (uSurfaceDomain == 0 && uUseAlphaClip != 0 && albedo.a < uAlphaCutoff) discard;

    vec3 Ng = normalize(s.NormalWS);
    vec3 T = s.TangentWS;
    vec3 B = s.BitangentWS;
    vec3 normalTS = normalize(surf.NormalTS);
    vec3 N = normalize(T * normalTS.x + B * normalTS.y + Ng * normalTS.z);
    vec3 V = normalize(uFrame.uCameraPos.xyz - s.PositionWS);

    vec3 color = vec3(0.0);
    if (uSurfaceDomain == 2)
    {
        color = albedoRGB + surf.Emission;
    }
    else
    {
        vec3 f0 = mix(vec3(0.04), albedoRGB, metallic);
        vec3 Lo = vec3(0.0);

        // Directional sun with shadow map
        vec3 Ls = -normalize(uFrame.uSunDir.xyz);
        if (dot(N, Ls) > 0.0)
        {
            float shadow = SampleShadow(s.PositionWS, Ng, Ls);
            Lo += EvaluateBRDF(N, V, Ls, albedoRGB, metallic, roughness, f0) * uFrame.uSunColor.rgb * shadow;
        }

        // Forward+ local lights from the per-tile light list
        ivec2 frag = ivec2(gl_FragCoord.xy);
        ivec2 tile = frag / ivec2(uFrame.uTileParams.x);
        uint tileIndex = uint(tile.y) * uFrame.uTileParams.y + uint(tile.x);
        uvec2 entry = uTileGrid[tileIndex];
        uint start = entry.x;
        uint count = entry.y;
        for (uint i = 0u; i < count; i++)
        {
            uint li = uLightIndices[start + i];
            GpuLight light = uLights[li];
            vec3 toL = light.posRange.xyz - s.PositionWS;
            float dist = length(toL);
            float range = light.posRange.w;
            if (dist >= range) continue;
            vec3 L = toL / max(dist, 1e-5);
            float ratio = dist / range;
            float att = clamp(1.0 - ratio * ratio * ratio * ratio, 0.0, 1.0);
            att = att * att / (dist * dist + 0.6);
            if (light.colorIntensity.a > 0.5)
            {
                float cd = dot(-L, normalize(light.dirCos.xyz));
                float cosOuter = light.dirCos.w;
                float cosInner = light.params.x;
                float t = clamp((cd - cosOuter) / max(cosInner - cosOuter, 1e-4), 0.0, 1.0);
                att *= t * t;
            }
            if (att > 0.0)
                Lo += EvaluateBRDF(N, V, L, albedoRGB, metallic, roughness, f0) * light.colorIntensity.rgb * att;
        }

        // Hemisphere ambient + broad environment specular approximation
        float hemi = N.y * 0.5 + 0.5;
        vec3 ambient = mix(uFrame.uAmbientGround.rgb, uFrame.uAmbientSky.rgb, hemi);
        float NoV = max(dot(N, V), 0.0);
        vec3 F_env = f0 + (max(vec3(1.0 - roughness), f0) - f0) * pow(1.0 - NoV, 5.0);
        vec3 diffuseColor = albedoRGB * (1.0 - metallic);
        float ao = clamp(surf.AmbientOcclusion, 0.0, 1.0);
        color = Lo + diffuseColor * ambient * ao + ambient * F_env * (1.0 - roughness * 0.65) * ao;
        color += surf.Emission;
    }

    if (uSurfaceDomain == 1)
        FragColor = vec4(color, clamp(albedo.a, 0.0, 1.0));
    else
        FragColor = vec4(color, 1.0);
}
""";

    public const string LightCullingCompute = """
#version 450 core
layout(local_size_x = 16, local_size_y = 16, local_size_z = 1) in;

layout(std140, binding = 0) uniform FrameData
{
    mat4 uView;
    mat4 uProj;
    mat4 uViewProj;
    mat4 uSunViewProj;
    mat4 uInvProj;
    mat4 uInvView;
    vec4 uCameraPos;
    vec4 uSunDir;
    vec4 uSunColor;
    vec4 uAmbientSky;
    vec4 uAmbientGround;
    vec4 uFogColor;
    vec4 uSceneParams; 
    uvec4 uTileParams;
} uFrame;

struct GpuLight { vec4 posRange; vec4 colorIntensity; vec4 dirCos; vec4 params; };
layout(std430, binding = 2) readonly buffer LightBuffer { GpuLight uLights[]; };
layout(std430, binding = 3) writeonly buffer TileGrid { uvec2 uTileGrid[]; };
layout(std430, binding = 4) writeonly buffer LightIndices { uint uLightIndices[]; };
layout(binding = 6) uniform sampler2D uSceneDepth;

uniform int uLightCount;
uniform int uViewportWidth;
uniform int uViewportHeight;

shared uint sMinDepth;
shared uint sMaxDepth;
shared float sMinZ;
shared float sMaxZ;
shared uint sCount;
shared uint sBase;

float LinearDepth(vec2 uv, float depth)
{
    vec4 clip = vec4(uv * 2.0 - 1.0, depth, 1.0);
    vec4 view = uFrame.uInvProj * clip;
    return -(view.z / view.w); // positive distance in front of the camera
}

bool SphereIntersectsTile(vec3 center, float radius, vec3 tileMin, vec3 tileMax)
{
    vec3 closest = clamp(center, tileMin, tileMax);
    vec3 d = center - closest;
    return dot(d, d) <= radius * radius;
}

void main()
{
    ivec2 tileCoord = ivec2(gl_WorkGroupID.xy);
    uvec2 tileSize = uvec2(uFrame.uTileParams.x);
    ivec2 pixel = ivec2(tileCoord) * ivec2(tileSize) + ivec2(gl_LocalInvocationID.xy);
    if (gl_LocalInvocationIndex == 0u) { sMinDepth = 0xFFFFFFFFu; sMaxDepth = 0u; sCount = 0u; sBase = 0u; }
    barrier();

    uint packed = 0u;
    if (pixel.x < uViewportWidth && pixel.y < uViewportHeight)
    {
        float d = texelFetch(uSceneDepth, pixel, 0).r;
        packed = floatBitsToUint(d);
        atomicMin(sMinDepth, packed);
        atomicMax(sMaxDepth, packed);
    }
    barrier();

    if (gl_LocalInvocationIndex == 0u)
    {
        float dMin = uintBitsToFloat(sMinDepth);
        float dMax = uintBitsToFloat(sMaxDepth);
        vec2 tileMinUV = (vec2(tileCoord) * vec2(tileSize)) / vec2(uViewportWidth, uViewportHeight);
        vec2 tileMaxUV = (vec2(tileCoord + ivec2(1)) * vec2(tileSize)) / vec2(uViewportWidth, uViewportHeight);
        tileMinUV = clamp(tileMinUV, vec2(0.0), vec2(1.0));
        tileMaxUV = clamp(tileMaxUV, vec2(0.0), vec2(1.0));
        // Reconstruct a conservative view-space AABB from the 4 tile corners at the tile's min/max depth.
        // With glClipControl(ZERO_TO_ONE) depth is already in [0,1] and matches the projection output directly.
        vec3 mn = vec3(1e30);
        vec3 mx = vec3(-1e30);
        vec2 uvs[4] = vec2[4](tileMinUV, vec2(tileMaxUV.x, tileMinUV.y), tileMaxUV, vec2(tileMinUV.x, tileMaxUV.y));
        for (int c = 0; c < 4; c++)
        {
            vec2 ndc = uvs[c] * 2.0 - 1.0;
            vec4 vMin = uFrame.uInvProj * vec4(ndc, dMin, 1.0);
            vec4 vMax = uFrame.uInvProj * vec4(ndc, dMax, 1.0);
            vec3 pMin = vMin.xyz / vMin.w;
            vec3 pMax = vMax.xyz / vMax.w;
            mn = min(mn, min(pMin, pMax));
            mx = max(mx, max(pMin, pMax));
        }
        // Inflate slightly to cover depth discontinuities on tile borders.
        mn -= vec3(0.1); mx += vec3(0.1);

        uint baseIndex = (uint(tileCoord.y) * uFrame.uTileParams.y + uint(tileCoord.x)) * uFrame.uTileParams.w;
        uint count = 0u;
        uint maxLights = uFrame.uTileParams.w;
        for (int i = 0; i < uLightCount; i++)
        {
            GpuLight light = uLights[i];
            vec3 center = (uFrame.uView * vec4(light.posRange.xyz, 1.0)).xyz;
            float radius = light.posRange.w;
            bool intersects = SphereIntersectsTile(center, radius, mn, mx);
            if (intersects && light.colorIntensity.a > 0.5)
            {
                // Cone culling against the tile AABB center (conservative)
                vec3 tileCenter = (mn + mx) * 0.5;
                vec3 tileHalf = (mx - mn) * 0.5;
                float angularRadius = asin(clamp(radius / max(length(center - tileCenter), radius + 1e-4), 0.0, 1.0));
                vec3 axis = normalize(light.dirCos.xyz);
                vec3 toCenter = normalize(tileCenter - center);
                float cosAngle = dot(axis, toCenter);
                float outerAngle = acos(clamp(light.dirCos.w, -1.0, 1.0));
                intersects = acos(clamp(cosAngle, -1.0, 1.0)) <= outerAngle + angularRadius + 0.08;
            }
            if (intersects)
            {
                if (count < maxLights)
                {
                    uLightIndices[baseIndex + count] = uint(i);
                    count++;
                }
            }
        }
        uint tileIndex = uint(tileCoord.y) * uFrame.uTileParams.y + uint(tileCoord.x);
        uTileGrid[tileIndex] = uvec2(baseIndex, count);
    }
}
""";
    // Note: light indices are stored in a fixed-capacity region (tileIndex * maxLightsPerTile) so the
    // compute shader needs no global atomics and results are deterministic.

    public const string SkyVertex = """
#version 450 core
out vec2 vUV;
void main()
{
    vec2 pos = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
    vUV = pos;
    gl_Position = vec4(pos * 2.0 - 1.0, 1.0, 1.0);
}
""";

    public const string SkyFragment = """
#version 450 core
in vec2 vUV;
layout(std140, binding = 0) uniform FrameData
{
    mat4 uView;
    mat4 uProj;
    mat4 uViewProj;
    mat4 uSunViewProj;
    mat4 uInvProj;
    mat4 uInvView;
    vec4 uCameraPos;
    vec4 uSunDir;
    vec4 uSunColor;
    vec4 uAmbientSky;
    vec4 uAmbientGround;
    vec4 uFogColor;
    vec4 uSceneParams; 
    uvec4 uTileParams;
} uFrame;
out vec4 FragColor;

float Hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123); }
float Noise(vec2 p)
{
    vec2 i = floor(p); vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(Hash(i), Hash(i + vec2(1.0, 0.0)), u.x), mix(Hash(i + vec2(0.0, 1.0)), Hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
float Fbm(vec2 p)
{
    float v = 0.0; float a = 0.5;
    for (int i = 0; i < 5; i++) { v += a * Noise(p); p = p * 2.03 + vec2(17.1, 9.2); a *= 0.5; }
    return v;
}

void main()
{
    vec2 ndc = vUV * 2.0 - 1.0;
    vec4 view = uFrame.uInvProj * vec4(ndc, 1.0, 1.0);
    vec3 dir = normalize((uFrame.uInvView * vec4(normalize(view.xyz / view.w), 0.0)).xyz);
    float h = clamp(dir.y, -1.0, 1.0);
    vec3 zenith = uFrame.uAmbientSky.rgb * 1.25;
    vec3 horizon = mix(uFrame.uAmbientSky.rgb, vec3(0.72, 0.78, 0.86) * 1.15, 0.55);
    vec3 ground = uFrame.uAmbientGround.rgb;
    vec3 col = mix(horizon, zenith, pow(clamp(h, 0.0, 1.0), 0.55));
    if (h < 0.0) col = mix(horizon, ground, clamp(-h * 5.0, 0.0, 1.0));

    vec3 sunDir = normalize(uFrame.uSunDir.xyz); // from sun towards scene, so sun disc is at -sunDir
    float sunAmount = max(dot(dir, -sunDir), 0.0);
    vec3 sunTint = normalize(uFrame.uSunColor.rgb + vec3(1e-4)) * 3.0;
    col += sunTint * pow(sunAmount, 900.0) * 12.0;
    col += sunTint * pow(sunAmount, 12.0) * 0.35;

    // Soft procedural clouds on the upper hemisphere
    if (dir.y > -0.02)
    {
        vec2 cuv = dir.xz / (dir.y + 0.22) * 1.15 + vec2(uFrame.uSceneParams.x * 0.004, 0.0);
        float c = Fbm(cuv * 1.4);
        c = smoothstep(0.48, 0.82, c) * smoothstep(-0.02, 0.16, dir.y);
        float sunSide = pow(max(dot(dir, -sunDir), 0.0), 3.0);
        vec3 cloudCol = mix(vec3(0.62, 0.68, 0.78), vec3(1.15, 1.02, 0.88), sunSide * 0.75 + 0.15);
        col = mix(col, cloudCol, c * 0.72);
    }

    // Horizon haze
    col = mix(col, horizon, exp(-abs(h) * 14.0) * 0.35);
    FragColor = vec4(col, 1.0);
}
""";

    public const string FullscreenVertex = """
#version 450 core
out vec2 vUV;
void main()
{
    vec2 pos = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
    vUV = pos;
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}
""";

    public const string TonemapFragment = """
#version 450 core
in vec2 vUV;
layout(binding = 0) uniform sampler2D uSourceTex;
uniform float uExposure;
uniform int uTonemapMode; // 0 = None, 1 = ACES, 2 = Reinhard
out vec4 FragColor;

vec3 ACESFilm(vec3 x)
{
    const float a = 2.51; const float b = 0.03; const float c = 2.43; const float d = 0.59; const float e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
}

void main()
{
    vec3 c = texture(uSourceTex, vUV).rgb * uExposure;
    if (uTonemapMode == 1) c = ACESFilm(c);
    else if (uTonemapMode == 2) c = c / (vec3(1.0) + c);
    c = pow(max(c, vec3(0.0)), vec3(1.0 / 2.2));
    // tiny dither to hide 8-bit banding in sky gradients
    float dither = (fract(sin(dot(gl_FragCoord.xy, vec2(12.9898, 78.233))) * 43758.5453) - 0.5) / 255.0;
    FragColor = vec4(c + dither, 1.0);
}
""";

    public const string LineVertex = """
#version 450 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec4 aColor;
layout(std140, binding = 0) uniform FrameData
{
    mat4 uView;
    mat4 uProj;
    mat4 uViewProj;
    mat4 uSunViewProj;
    mat4 uInvProj;
    mat4 uInvView;
    vec4 uCameraPos;
    vec4 uSunDir;
    vec4 uSunColor;
    vec4 uAmbientSky;
    vec4 uAmbientGround;
    vec4 uFogColor;
    vec4 uSceneParams; 
    uvec4 uTileParams;
} uFrame;
out vec4 vColor;
void main()
{
    vColor = aColor;
    gl_Position = uFrame.uViewProj * vec4(aPosition, 1.0);
}
""";

    public const string LineFragment = """
#version 450 core
in vec4 vColor;
out vec4 FragColor;
void main() { FragColor = vColor; }
""";
}
