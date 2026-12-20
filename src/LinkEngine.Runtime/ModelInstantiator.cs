using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Runtime;

/// <summary>
/// Instantiates a model asset into a scene the way Unity instantiates a model prefab: a root object named after the
/// model carrying the SkinnedMeshRenderer (for skinned meshes) and an Animator, with the imported node hierarchy
/// rebuilt as child GameObjects. Bones are ordinary Transforms under the root, so Animator clips (object paths relative
/// to the root) move them and the SkinnedMeshRenderer skins from those Transforms.
/// </summary>
public static class ModelInstantiator
{
    public static GameObject Instantiate(LScene scene, ModelArtifact model, AssetRef modelRef, Vector3 position, Quaternion? rotation = null, GameObject parent = null)
    {
        if (scene == null || model == null || modelRef.IsEmpty) return null;
        var root = scene.CreateGameObject(string.IsNullOrEmpty(model.Name) ? "Model" : model.Name, parent);
        root.Transform.Position = position;
        if (rotation.HasValue) root.Transform.Rotation = rotation.Value;

        var nodes = model.Nodes ?? new List<ModelNodeData>();
        string guid = modelRef.Guid;
        // primary skinned mesh: rendered by the SkinnedMeshRenderer on the model root (glTF ignores the mesh node's transform)
        int primarySkinnedNode = -1;
        for (int i = 0; i < nodes.Count; i++)
            if (nodes[i].SkinnedMesh && nodes[i].MeshIndex >= 0) { primarySkinnedNode = i; break; }

        var created = new GameObject[nodes.Count];
        var paths = new string[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) paths[i] = "";

        void CreateNodes(int index, GameObject parentGo, string parentPath)
        {
            var n = nodes[index];
            if (index == primarySkinnedNode)
            {
                // the mesh node's geometry lives on the root SkinnedMeshRenderer; its children (rare) attach to the parent
                paths[index] = parentPath;
                for (int c = 0; c < nodes.Count; c++) if (nodes[c].Parent == index) CreateNodes(c, parentGo, parentPath);
                return;
            }
            string path = string.IsNullOrEmpty(parentPath) ? n.Name : parentPath + "/" + n.Name;
            paths[index] = path;
            var go = scene.CreateGameObject(n.Name, parentGo);
            go.Transform.LocalPosition = n.LocalPosition;
            go.Transform.LocalRotation = n.LocalRotation;
            go.Transform.LocalScale = n.LocalScale;
            created[index] = go;
            if (n.MeshIndex >= 0 && n.MeshIndex < model.Meshes.Count)
            {
                var meshRef = new AssetRef(guid, "mesh:" + n.MeshIndex);
                if (n.SkinnedMesh || model.Meshes[n.MeshIndex].Skinned)
                {
                    var smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.SetMesh(meshRef);
                    smr.BindBonesFromModel(model); // root-relative bone paths resolve through ancestors
                }
                else
                {
                    var mf = go.AddComponent<MeshFilter>(); mf.SetModel(meshRef, meshRef);
                    go.AddComponent<MeshRenderer>();
                }
            }
            for (int c = 0; c < nodes.Count; c++) if (nodes[c].Parent == index) CreateNodes(c, go, path);
        }
        for (int i = 0; i < nodes.Count; i++) if (nodes[i].Parent < 0) CreateNodes(i, root, "");

        if (primarySkinnedNode >= 0)
        {
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.SetMesh(new AssetRef(guid, "mesh:" + nodes[primarySkinnedNode].MeshIndex));
            smr.BindBonesFromModel(model);
            // re-point the bone paths to the paths that actually exist in the instantiated hierarchy
            int jointCount = model.Skeleton?.Bones.Count ?? 0;
            var bones = new string[jointCount];
            for (int i = 0; i < nodes.Count && i < created.Length; i++)
            {
                int bi = nodes[i].BoneIndex;
                if (bi < 0 || bi >= jointCount || created[i] == null) continue;
                if (string.IsNullOrEmpty(bones[bi]) && !string.IsNullOrEmpty(paths[i])) bones[bi] = paths[i];
            }
            for (int i = 0; i < jointCount; i++) if (!string.IsNullOrEmpty(bones[i])) smr.Bones[i] = bones[i];
            int rootBone = model.Skeleton?.RootBone ?? 0;
            if (rootBone >= 0 && rootBone < smr.Bones.Count && !string.IsNullOrEmpty(smr.Bones[rootBone])) smr.RootBone = smr.Bones[rootBone];
        }
        if (model.Animations != null && model.Animations.Count > 0) root.AddComponent<AnimatorComponent>();
        scene.NotifyHierarchyChanged();
        return root;
    }
}
