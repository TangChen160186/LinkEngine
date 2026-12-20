using LinkEngine.Core;
using System.Numerics;

namespace LinkEngine.Assets;

/// <summary>Serializable material asset (.mat). Property names match the referenced shader graph's properties.</summary>
public sealed class MaterialAsset
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "New Material";
    public string ShaderGuid { get; set; } = "";
    public Dictionary<string, Color4> Colors { get; set; } = new();
    public Dictionary<string, float> Floats { get; set; } = new();
    public Dictionary<string, Vector2> Vector2s { get; set; } = new();
    public Dictionary<string, Vector3> Vector3s { get; set; } = new();
    /// <summary>Texture property name -> AssetRef key (guid or guid:subasset).</summary>
    public Dictionary<string, string> Textures { get; set; } = new();

    public Color4 GetColor(string name, Color4 fallback) => Colors.TryGetValue(name, out var v) ? v : fallback;
    public float GetFloat(string name, float fallback) => Floats.TryGetValue(name, out var v) ? v : fallback;
    public Vector2 GetVector2(string name, Vector2 fallback) => Vector2s.TryGetValue(name, out var v) ? v : fallback;
    public Vector3 GetVector3(string name, Vector3 fallback) => Vector3s.TryGetValue(name, out var v) ? v : fallback;
    public AssetRef GetTexture(string name) => Textures.TryGetValue(name, out var key) ? AssetRef.Parse(key) : AssetRef.None;

    public void SetColor(string name, Color4 v) => Colors[name] = v;
    public void SetFloat(string name, float v) => Floats[name] = v;
    public void SetTexture(string name, AssetRef r) { if (r.IsEmpty) Textures.Remove(name); else Textures[name] = r.Key; }

    public static MaterialAsset CreateDefault(string name, string shaderGuid, ShaderGraphData graph)
    {
        var m = new MaterialAsset { Name = name, ShaderGuid = shaderGuid };
        if (graph != null) m.ApplyDefaults(graph);
        return m;
    }

    public void ApplyDefaults(ShaderGraphData graph)
    {
        if (graph == null) return;
        foreach (var p in graph.Properties)
        {
            switch (p.Type)
            {
                case ShaderPropertyType.Float: if (!Floats.ContainsKey(p.Name)) Floats[p.Name] = p.FloatDefault; break;
                case ShaderPropertyType.Color: if (!Colors.ContainsKey(p.Name)) Colors[p.Name] = p.ColorDefault; break;
                case ShaderPropertyType.Vector2: if (!Vector2s.ContainsKey(p.Name)) Vector2s[p.Name] = p.Vector2Default; break;
                case ShaderPropertyType.Vector3: if (!Vector3s.ContainsKey(p.Name)) Vector3s[p.Name] = p.Vector3Default; break;
                case ShaderPropertyType.Texture2D: if (!Textures.ContainsKey(p.Name) && !string.IsNullOrEmpty(p.TextureDefault)) Textures[p.Name] = p.TextureDefault; break;
            }
        }
    }

    public MaterialAsset Clone() => JsonUtil.Deserialize<MaterialAsset>(JsonUtil.Serialize(this));
}
