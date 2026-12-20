using LinkEngine.Core;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

/// <summary>Serialized form of ProjectSettings/TagManager.json.</summary>
public sealed class TagManagerData
{
    public List<string> Tags { get; set; } = new();
    /// <summary>32 layer slots; an empty entry is an unnamed (unused) layer.</summary>
    public List<string> Layers { get; set; } = new();
}

/// <summary>
/// Unity-style project tag and layer registry (ProjectSettings/TagManager.json). Tags are a free list where
/// "Untagged" is built in and cannot be removed; layers are 32 fixed slots where slot 0 ("Default") is built in and
/// the remaining slots can be named or cleared. Renaming or clearing a slot never shifts indices, so existing scene
/// data keeps its meaning.
/// </summary>
public sealed class TagManager
{
    public const int LayerCount = 32;
    public const string Untagged = "Untagged";
    private static readonly string[] DefaultTags = { Untagged, "Player", "MainCamera", "Environment", "Enemy", "Pickup", "Decor" };
    private static readonly string[] DefaultLayers = { "Default", "Player", "Environment", "Props", "UI", "Water" };

    private readonly string _path;
    private readonly List<string> _tags = new();
    private readonly string[] _layers = new string[LayerCount];

    public TagManager(string projectRoot)
    {
        _path = Path.Combine(projectRoot, "ProjectSettings", "TagManager.json");
        ResetToDefaults();
        Load();
    }

    public string FilePath => _path;
    public IReadOnlyList<string> Tags => _tags;
    public IReadOnlyList<string> Layers => _layers;

    private void ResetToDefaults()
    {
        _tags.Clear();
        foreach (var t in DefaultTags) _tags.Add(t);
        for (int i = 0; i < LayerCount; i++) _layers[i] = i < DefaultLayers.Length ? DefaultLayers[i] : "";
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) { Save(); return; }
            var data = JsonUtil.LoadFile<TagManagerData>(_path);
            if (data == null) return;
            if (data.Tags is { Count: > 0 })
            {
                _tags.Clear();
                foreach (var t in data.Tags) if (!string.IsNullOrWhiteSpace(t) && !Contains(_tags, t)) _tags.Add(t.Trim());
                if (!Contains(_tags, Untagged)) _tags.Insert(0, Untagged);
            }
            if (data.Layers is { Count: > 0 })
            {
                for (int i = 0; i < LayerCount; i++) _layers[i] = i < data.Layers.Count ? (data.Layers[i] ?? "").Trim() : "";
                if (string.IsNullOrEmpty(_layers[0])) _layers[0] = "Default";
            }
        }
        catch (Exception ex) { Logger.Warn($"Tag manager could not be read: {ex.Message}", "Editor"); }
    }

    public void Save()
    {
        try
        {
            var data = new TagManagerData { Tags = new List<string>(_tags), Layers = new List<string>(_layers) };
            JsonUtil.SaveFile(_path, data);
        }
        catch (Exception ex) { Logger.Error($"Failed to save tag manager: {ex.Message}", "Editor"); }
    }

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        foreach (var v in list) if (string.Equals(v, value, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ---------------------------------------------------------------- tags
    public bool IsBuiltinTag(string tag) => string.Equals(tag, Untagged, StringComparison.OrdinalIgnoreCase);
    public int FindTag(string tag)
    {
        for (int i = 0; i < _tags.Count; i++) if (string.Equals(_tags[i], tag, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
    public bool AddTag(string tag)
    {
        tag = (tag ?? "").Trim();
        if (tag.Length == 0 || Contains(_tags, tag)) return false;
        _tags.Add(tag); Save(); return true;
    }
    /// <summary>Removes a tag and resets every object using it to <see cref="Untagged"/>.</summary>
    public bool RemoveTag(string tag, LScene scene = null)
    {
        if (IsBuiltinTag(tag)) return false;
        int idx = FindTag(tag); if (idx < 0) return false;
        string removed = _tags[idx];
        _tags.RemoveAt(idx);
        if (scene != null)
            foreach (var go in scene.AllObjects())
                if (string.Equals(go.Tag, removed, StringComparison.OrdinalIgnoreCase)) go.Tag = Untagged;
        Save(); return true;
    }

    // ---------------------------------------------------------------- layers
    public static bool IsBuiltinLayer(int index) => index == 0;
    public string LayerName(int index) => index >= 0 && index < LayerCount ? _layers[index] : "";
    public int FindLayer(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1;
        for (int i = 0; i < LayerCount; i++) if (string.Equals(_layers[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
    /// <summary>Names a layer slot. Empty names clear the slot; the built-in Default layer cannot be renamed.</summary>
    public bool SetLayerName(int index, string name)
    {
        if (index <= 0 || index >= LayerCount) return false;
        name = (name ?? "").Trim();
        if (name.Length > 0 && FindLayer(name) is int other && other != index) return false;
        _layers[index] = name; Save(); return true;
    }
    public bool ClearLayer(int index, LScene scene = null)
    {
        if (index <= 0 || index >= LayerCount) return false;
        _layers[index] = "";
        if (scene != null) foreach (var go in scene.AllObjects()) if (go.Layer == index) go.Layer = 0;
        Save(); return true;
    }
    /// <summary>First free layer slot, or -1 when all 32 are named.</summary>
    public int FirstFreeLayer()
    {
        for (int i = 1; i < LayerCount; i++) if (string.IsNullOrEmpty(_layers[i])) return i;
        return -1;
    }
    public IEnumerable<(int index, string name)> NamedLayers()
    {
        for (int i = 0; i < LayerCount; i++) if (!string.IsNullOrEmpty(_layers[i])) yield return (i, _layers[i]);
    }
}
