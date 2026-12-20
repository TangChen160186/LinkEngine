using System.Text;
using LinkEngine.Core;

namespace LinkEngine.Scene;

/// <summary>Scene (.lescene) serialization/deserialization and deep-clone helpers.</summary>
public static class SceneSerializer
{
    public static string ToJson(Scene scene, bool indented = true) => JsonUtil.Serialize(scene, indented);
    public static Scene FromJson(string json, string filePath = null)
    {
        var scene = JsonUtil.Deserialize<Scene>(json) ?? new Scene();
        scene.RootObjects ??= new List<GameObject>();
        foreach (var r in scene.RootObjects) { r.FixupAfterLoad(scene, null); }
        ReassignInstanceIds(scene);
        scene.FilePath = filePath ?? "";
        scene.IsDirty = false;
        return scene;
    }

    public static void Save(Scene scene, string fullPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, ToJson(scene, true), new UTF8Encoding(false));
        scene.FilePath = fullPath; scene.IsDirty = false;
    }

    public static Scene Load(string fullPath)
    {
        if (!File.Exists(fullPath)) throw new FileNotFoundException("Scene file not found.", fullPath);
        var scene = FromJson(File.ReadAllText(fullPath), fullPath);
        scene.Name = Path.GetFileNameWithoutExtension(fullPath);
        return scene;
    }

    public static void ReassignInstanceIds(Scene scene)
    {
        // Reassigning using GameObject's own generator avoids collisions when the same scene is loaded twice.
        foreach (var go in scene.AllObjects())
        {
            var fresh = new GameObject();
            go.InstanceId = fresh.InstanceId;
        }
    }

    public static GameObject CloneObject(GameObject go)
    {
        var json = JsonUtil.Serialize(go, true);
        var clone = JsonUtil.Deserialize<GameObject>(json) ?? new GameObject();
        clone.FixupAfterLoad(null, null);
        AssignFreshIds(clone);
        return clone;
    }

    private static void AssignFreshIds(GameObject go)
    {
        go.InstanceId = new GameObject().InstanceId;
        foreach (var c in go.Children) AssignFreshIds(c);
    }

    public static GameObject CloneInto(GameObject source, Scene scene, GameObject parent = null)
    {
        var clone = CloneObject(source);
        if (parent != null) { parent.Children.Add(clone); clone.FixupAfterLoad(scene, parent); }
        else { scene.RootObjects.Add(clone); clone.FixupAfterLoad(scene, null); }
        scene.NotifyHierarchyChanged();
        return clone;
    }
}
