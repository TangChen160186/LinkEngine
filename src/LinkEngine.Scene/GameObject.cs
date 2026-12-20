using System.Numerics;
using System.Text.Json.Serialization;
using LinkEngine.Core;

namespace LinkEngine.Scene;

[AttributeUsage(AttributeTargets.Class)]
public sealed class ComponentMenuAttribute : Attribute
{
    public string Path { get; }
    public string Icon { get; }
    public string Description { get; }
    public ComponentMenuAttribute(string path, string icon = "component", string description = "") { Path = path; Icon = icon; Description = description; }
}

/// <summary>Base class of all scene components. Serialized polymorphically via $type discriminator.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(Transform), "Transform")]
[JsonDerivedType(typeof(MeshFilter), "MeshFilter")]
[JsonDerivedType(typeof(MeshRenderer), "MeshRenderer")]
[JsonDerivedType(typeof(SkinnedMeshRenderer), "SkinnedMeshRenderer")]
[JsonDerivedType(typeof(Camera), "Camera")]
[JsonDerivedType(typeof(Light), "Light")]
[JsonDerivedType(typeof(AnimatorComponent), "Animator")]
[JsonDerivedType(typeof(RigidbodyComponent), "Rigidbody")]
[JsonDerivedType(typeof(BoxCollider), "BoxCollider")]
[JsonDerivedType(typeof(SphereCollider), "SphereCollider")]
[JsonDerivedType(typeof(CapsuleCollider), "CapsuleCollider")]
[JsonDerivedType(typeof(PlayerController), "PlayerController")]
[JsonDerivedType(typeof(FirstPersonController), "FirstPersonController")]
[JsonDerivedType(typeof(TargetDummy), "TargetDummy")]
[JsonDerivedType(typeof(CameraFollow), "CameraFollow")]
[JsonDerivedType(typeof(RotatorBehaviour), "Rotator")]
public abstract class Component
{
    public bool Enabled { get; set; } = true;
    [JsonIgnore] public GameObject GameObject { get; internal set; }
    [JsonIgnore] public Transform Transform => GameObject?.Transform;
    public virtual void OnAttach() { }
    public virtual void OnDetach() { }
    internal void Attach(GameObject go) { GameObject = go; OnAttach(); }
}

/// <summary>Unity-style scene node: name, active state, hierarchy and a list of components. Always owns a Transform.</summary>
public sealed class GameObject
{
    private static int s_nextId = 1;
    public int InstanceId { get; set; }
    public string Name { get; set; } = "GameObject";
    public bool ActiveSelf { get; set; } = true;
    public string Tag { get; set; } = "Untagged";
    public int Layer { get; set; }
    public List<GameObject> Children { get; set; } = new();
    public List<Component> Components { get; set; } = new();

    [JsonIgnore] public Scene Scene { get; internal set; }
    [JsonIgnore] public GameObject Parent { get; internal set; }
    [JsonIgnore] public bool ActiveInHierarchy => ActiveSelf && (Parent == null || Parent.ActiveInHierarchy);
    [JsonIgnore] public Transform Transform => (Transform)Components[0];
    [JsonIgnore] public Matrix4x4 WorldMatrix => Transform.WorldMatrix;
    [JsonIgnore] public Vector3 Position { get => Transform.Position; set => Transform.Position = value; }
    [JsonIgnore] public Quaternion Rotation { get => Transform.Rotation; set => Transform.Rotation = value; }
    [JsonIgnore] public Vector3 LocalPosition { get => Transform.LocalPosition; set => Transform.LocalPosition = value; }
    [JsonIgnore] public Vector3 LocalScale { get => Transform.LocalScale; set => Transform.LocalScale = value; }
    [JsonIgnore] public GameObject Root { get { var g = this; while (g.Parent != null) g = g.Parent; return g; } }

    public GameObject()
    {
        InstanceId = Interlocked.Increment(ref s_nextId);
        var t = new Transform();
        // Attach immediately: without a GameObject back-reference the default Transform treated every new object as
        // a hierarchy root, ignoring parents until the scene was serialized and reloaded (FixupAfterLoad).
        t.Attach(this);
        Components.Add(t);
    }

    public T AddComponent<T>() where T : Component, new()
    {
        var c = new T();
        AddComponentInternal(c);
        return c;
    }

    public Component AddComponent(Type type)
    {
        if (type == null || type == typeof(Transform) || !typeof(Component).IsAssignableFrom(type)) return null;
        var c = (Component)Activator.CreateInstance(type);
        AddComponentInternal(c);
        return c;
    }

    private void AddComponentInternal(Component c)
    {
        c.Attach(this);
        Components.Add(c);
        Scene?.NotifyHierarchyChanged();
    }

    public T GetComponent<T>() where T : Component
    {
        foreach (var c in Components) if (c is T t) return t;
        return null;
    }

    public bool TryGetComponent<T>(out T component) where T : Component { component = GetComponent<T>(); return component != null; }
    public IEnumerable<T> GetComponents<T>() where T : Component { foreach (var c in Components) if (c is T t) yield return t; }
    public bool HasComponent<T>() where T : Component => GetComponent<T>() != null;

    public bool RemoveComponent(Component c)
    {
        if (c == null || c is Transform) return false;
        if (Components.Remove(c)) { c.GameObject = null; c.OnDetach(); Scene?.NotifyHierarchyChanged(); return true; }
        return false;
    }

    public void SetActive(bool active) { if (ActiveSelf != active) { ActiveSelf = active; Scene?.NotifyHierarchyChanged(); } }

    /// <summary>Moves this object to <paramref name="index"/> among its current siblings (parent's children, or the scene root list).</summary>
    public void SetSiblingIndex(int index)
    {
        var list = Parent != null ? Parent.Children : Scene?.RootObjects;
        if (list == null) return;
        int old = list.IndexOf(this);
        if (old < 0) return;
        int target = Math.Clamp(index, 0, list.Count - 1);
        if (old == target) return;
        list.RemoveAt(old);
        list.Insert(target, this);
        Scene?.NotifyHierarchyChanged();
    }

    /// <summary>Places this object next to <paramref name="anchor"/> (same parent), before or after it, keeping its world transform.</summary>
    public void SetSiblingRelativeTo(GameObject anchor, bool before)
    {
        if (anchor == null || anchor == this) return;
        var scene = Scene ?? anchor.Scene;
        var parent = anchor.Parent;
        // The new parent must not be this object or one of its descendants (that would create a cycle). Anchoring next
        // to an ancestor is legal and is how a child is dragged out of its parent (drop above/below the parent row).
        if (parent == this || (parent != null && parent.IsDescendantOf(this))) return;
        if (Parent != parent) SetParent(parent, true);
        var list = parent != null ? parent.Children : scene?.RootObjects;
        if (list == null) return;
        list.Remove(this);
        int idx = list.IndexOf(anchor);
        if (idx < 0) idx = list.Count; else if (!before) idx++;
        list.Insert(Math.Clamp(idx, 0, list.Count), this);
        Transform.NotifyParentChanged();
        scene?.NotifyHierarchyChanged();
    }

    public void SetParent(GameObject newParent, bool keepWorld = true)
    {
        if (newParent == this) return;
        for (var p = newParent; p != null; p = p.Parent) if (p == this) return;
        var scene = Scene ?? newParent?.Scene;
        var world = Transform.WorldMatrix;
        Parent?.Children.Remove(this);
        var oldParent = Parent;
        // If moving to another scene or root, remove from old scene roots.
        if (Parent == null && scene != null) scene.RootObjects.Remove(this);
        Parent = newParent;
        if (newParent != null) { newParent.Children.Add(this); scene = newParent.Scene; SetSceneRecursive(scene); if (keepWorld) Transform.SetWorldMatrix(world); }
        else
        {
            if (scene != null) { scene.RootObjects.Add(this); SetSceneRecursive(scene); }
            if (keepWorld) Transform.SetWorldMatrix(world);
        }
        if (oldParent != null && oldParent.Scene != null && oldParent.Scene != scene) { }
        Transform.NotifyParentChanged();
        scene?.NotifyHierarchyChanged();
    }

    internal void SetSceneRecursive(Scene scene)
    {
        Scene = scene;
        foreach (var c in Components) if (c.GameObject != this) c.Attach(this);
        foreach (var ch in Children) ch.SetSceneRecursive(scene);
    }

    public void FixupAfterLoad(Scene scene, GameObject parent)
    {
        Scene = scene; Parent = parent;
        if (Components.Count == 0 || Components[0] is not LinkEngine.Scene.Transform)
        {
            var t = Components.OfType<Transform>().FirstOrDefault() ?? new Transform();
            Components.Remove(t); Components.Insert(0, t);
        }
        foreach (var c in Components) c.GameObject = this;
        Transform.ResetCache();
        foreach (var ch in Children) ch.FixupAfterLoad(scene, this);
    }

    public IEnumerable<GameObject> Descendants() { foreach (var c in Children) { yield return c; foreach (var d in c.Descendants()) yield return d; } }
    public bool IsDescendantOf(GameObject other) { for (var p = Parent; p != null; p = p.Parent) if (p == other) return true; return false; }

    /// <summary>
    /// Resolves a slash-separated object path relative to this object ("root/_rootJoint/b_Hip_01"), Unity's
    /// transform.Find semantics. An empty path resolves to this object; missing segments return null.
    /// </summary>
    public GameObject FindInHierarchy(string path)
    {
        if (path == null) return null;
        if (path.Length == 0) return this;
        var cur = this;
        int start = 0;
        while (start <= path.Length)
        {
            int slash = path.IndexOf('/', start);
            string seg = slash < 0 ? path[start..] : path[start..slash];
            if (seg.Length > 0)
            {
                GameObject next = null;
                foreach (var c in cur.Children) if (string.Equals(c.Name, seg, StringComparison.Ordinal)) { next = c; break; }
                if (next == null) return null;
                cur = next;
            }
            if (slash < 0) break;
            start = slash + 1;
        }
        return cur;
    }
    public Transform FindTransformByPath(string path) => FindInHierarchy(path)?.Transform;

    /// <summary>Axis aligned bounds of this object's own mesh (if any) transformed to world space.</summary>
    public bool TryGetLocalRenderBounds(out Bounds3 localBounds)
    {
        localBounds = new Bounds3(new Vector3(-0.5f), new Vector3(0.5f));
        var mr = GetComponent<MeshRenderer>(); var mf = GetComponent<MeshFilter>();
        var smr = GetComponent<SkinnedMeshRenderer>();
        if (mf == null && smr == null) return mr != null;
        if (mf != null && !mf.Enabled) return false; // a disabled MeshFilter draws nothing
        if (mr != null && !mr.Enabled) return false;
        if (smr != null && !smr.Enabled) return false;
        var mesh = mf?.LoadMesh() ?? smr?.LoadMesh();
        if (mesh != null) { localBounds = mesh.Bounds; return true; }
        return mr != null || smr != null;
    }
}

public sealed class Scene
{
    public string Name { get; set; } = "Untitled";
    [JsonIgnore] public string FilePath { get; set; } = "";
    public List<GameObject> RootObjects { get; set; } = new();
    [JsonIgnore] public bool IsDirty { get; set; }
    [JsonIgnore] public bool IsPlaying { get; set; }
    public event Action OnHierarchyChanged;

    public Scene() { }
    public Scene(string name) { Name = name; }

    public void NotifyHierarchyChanged() { IsDirty = true; OnHierarchyChanged?.Invoke(); }

    public GameObject CreateGameObject(string name = "GameObject", GameObject parent = null)
    {
        var go = new GameObject { Name = name, Scene = this };
        if (parent != null) { go.Parent = parent; parent.Children.Add(go); }
        else RootObjects.Add(go);
        NotifyHierarchyChanged();
        return go;
    }

    public void DestroyGameObject(GameObject go)
    {
        if (go == null) return;
        if (go.Scene != this) return;
        go.Parent?.Children.Remove(go);
        RootObjects.Remove(go);
        DetachRecursive(go);
        NotifyHierarchyChanged();
    }

    private void DetachRecursive(GameObject go)
    {
        foreach (var ch in go.Children.ToList()) DetachRecursive(ch);
        foreach (var c in go.Components) c.OnDetach();
        go.Scene = null;
    }

    public IEnumerable<GameObject> AllObjects()
    {
        foreach (var r in RootObjects) { yield return r; foreach (var d in r.Descendants()) yield return d; }
    }

    public GameObject FindByName(string name)
    {
        foreach (var go in AllObjects()) if (string.Equals(go.Name, name, StringComparison.OrdinalIgnoreCase)) return go;
        return null;
    }

    public GameObject FindByInstanceId(int id) => AllObjects().FirstOrDefault(g => g.InstanceId == id);

    public IEnumerable<T> FindComponents<T>() where T : Component
    {
        foreach (var go in AllObjects()) if (go.ActiveInHierarchy) foreach (var c in go.Components) if (c is T t && t.Enabled) yield return t;
    }

    /// <summary>Returns the active camera with the highest depth; falls back to any active camera.</summary>
    public Camera GetMainCamera()
    {
        Camera best = null;
        foreach (var cam in FindComponents<Camera>())
        {
            if (best == null || cam.Depth > best.Depth || (cam.IsMainCamera && !best.IsMainCamera && cam.Depth >= best.Depth)) best = cam;
        }
        return best;
    }

    /// <summary>Bounding box enclosing all active renderable meshes in the scene (used by cameras and tools).</summary>
    public Bounds3 CalculateRenderBounds()
    {
        var b = Bounds3.Empty;
        foreach (var mr in FindComponents<MeshRenderer>())
        {
            var go = mr.GameObject; if (!go.TryGetLocalRenderBounds(out var lb)) continue;
            var wb = Bounds3.Transform(lb, go.WorldMatrix); b.Encapsulate(wb);
        }
        return b.IsValid ? b : new Bounds3(new Vector3(-1), new Vector3(1));
    }
}
