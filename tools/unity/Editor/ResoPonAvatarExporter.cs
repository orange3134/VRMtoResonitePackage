#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class ResoPonAvatarExporter
{
    internal static AvatarInput ExportPrefab(string path)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            // The converter uses the root name as the output filename.
            root.name = Path.GetFileNameWithoutExtension(path);
            return ExportScene(root);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    internal static AvatarInput ExportScene(GameObject root)
    {
        var input = new AvatarInput
        {
            Assets = new List<AvatarAsset>(),
            SceneObjects = new List<SceneObject>(),
        };
        var assets = new HashSet<string>();
        foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
        {
            var go = transform.gameObject;
            input.SceneObjects.Add(new SceneObject { Id = go.GetInstanceID(), Data = EditorJsonUtility.ToJson(go) });
            foreach (var component in go.GetComponents<Component>())
            {
                if (component is not (Transform or Animator or MeshFilter or MeshRenderer or SkinnedMeshRenderer or MonoBehaviour))
                    continue;
                var item = new SceneObject
                {
                    Id = component.GetInstanceID(), Owner = go.GetInstanceID(), Data = EditorJsonUtility.ToJson(component),
                };
                if (component is Transform)
                {
                    if (go != root) item.Parent = transform.parent.GetInstanceID();
                }
                else
                {
                    if (component is MonoBehaviour behaviour)
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(MonoScript.FromMonoBehaviour(behaviour),
                            out item.ScriptGuid, out item.ScriptId);
                    CollectReferences(component, root.transform, item, assets);
                }
                input.SceneObjects.Add(item);
            }
        }
        var paths = new List<string>(assets);
        foreach (string logical in AssetDatabase.GetDependencies(paths.ToArray(), true))
            AddAsset(input, logical);
        return input;
    }

    // EditorJsonUtility omits links to scene objects, including bones and the viseme renderer.
    private static void CollectReferences(Component component, Transform root, SceneObject item, HashSet<string> assets)
    {
        using var serialized = new SerializedObject(component);
        var field = serialized.GetIterator();
        bool descend = true;
        while (field.Next(descend))
        {
            descend = field.propertyType == SerializedPropertyType.Generic;
            if (field.propertyType != SerializedPropertyType.ObjectReference ||
                field.propertyPath is "m_GameObject" or "m_CorrespondingSourceObject" or "m_PrefabInstance" or "m_PrefabAsset")
                continue;
            var target = field.objectReferenceValue;
            if (!target) continue;
            if (EditorUtility.IsPersistent(target))
            {
                assets.Add(AssetDatabase.GetAssetPath(target));
                continue;
            }
            var transform = target is GameObject go ? go.transform : (target as Component)?.transform;
            if (transform && transform.IsChildOf(root))
                item.References.Add(new SceneReference { Path = field.propertyPath, Target = target.GetInstanceID() });
            else if (target is Mesh or Material)
                throw new InvalidOperationException($"「{target.name}」をプロジェクトに保存してから変換してください。");
        }
    }

    private static void AddAsset(AvatarInput input, string logical)
    {
        if (!logical.StartsWith("Assets/", StringComparison.Ordinal)
            && !logical.StartsWith("Packages/", StringComparison.Ordinal)) return;
        if (AssetDatabase.IsValidFolder(logical)) return;
        input.Assets.Add(new AvatarAsset
        {
            Guid = AssetDatabase.AssetPathToGUID(logical), LogicalPath = logical,
            DiskPath = Path.GetFullPath(FileUtil.GetPhysicalPath(logical)),
        });
    }
}
#endif
