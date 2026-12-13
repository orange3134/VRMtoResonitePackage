#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal sealed class ResoPonAvatarExporter : IDisposable
{
    // Keep NDMF optional for projects that only have the VRChat SDK.
    private static readonly Type Processor = Type.GetType("nadena.dev.ndmf.AvatarProcessor, nadena.dev.ndmf");
    internal static bool HasNdmf => Processor != null;
    private string bakeName;

    internal AvatarInput Export(string path, GameObject sceneRoot)
    {
        if (sceneRoot && !HasNdmf) return ExportScene(sceneRoot);
        var scene = EditorSceneManager.NewPreviewScene();
        Action restore = null;
        try
        {
            if (HasNdmf) restore = RedirectNewObjects(scene);
            GameObject root;
            if (sceneRoot)
            {
                root = Object.Instantiate(sceneRoot);
                root.name = sceneRoot.name;
                // Preserve local coordinates when the selected avatar has a parent outside the export.
                root.transform.SetLocalPositionAndRotation(sceneRoot.transform.localPosition, sceneRoot.transform.localRotation);
                root.transform.localScale = sceneRoot.transform.localScale;
            }
            else
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                root.name = Path.GetFileNameWithoutExtension(path);
            }
            return HasNdmf ? BakeAndExport(root) : ExportScene(root);
        }
        finally
        {
            try { restore?.Invoke(); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }

    // ManualProcessAvatar instantiates a second copy. A preview scene cannot be the
    // active scene, so scope Unity's editor-only creation target to the synchronous bake.
    private static Action RedirectNewObjects(Scene scene)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var manager = typeof(EditorSceneManager);
        var get = manager.GetMethod("GetTargetSceneForNewGameObjects", flags);
        var set = manager.GetMethod("SetTargetSceneForNewGameObjects", flags, null, new[] { typeof(Scene) }, null);
        var clear = manager.GetMethod("ClearTargetSceneForNewGameObjects", flags);
        if (get == null || set == null || clear == null)
            throw new InvalidOperationException("この Unity では NDMF Manual Bake 用のシーンを分離できません。");
        var previous = (Scene)get.Invoke(null, null);
        set.Invoke(null, new object[] { scene });
        return () =>
        {
            if (previous.IsValid()) set.Invoke(null, new object[] { previous });
            else clear.Invoke(null, null);
        };
    }

    private AvatarInput BakeAndExport(GameObject root)
    {
        // Manual Bake replaces an existing asset folder named after the avatar.
        // Only rename our preview copy, never the user's object.
        string name = root.name;
        bakeName = "ResoPon_" + Guid.NewGuid().ToString("N");
        root.name = bakeName;
        GameObject baked = null;
        try
        {
            var method = Processor.GetMethod("ManualProcessAvatar", BindingFlags.Static | BindingFlags.Public)
                ?? Processor.GetMethod("ProcessAvatarUI", new[] { typeof(GameObject) });
            if (method == null)
                throw new InvalidOperationException("この NDMF の Manual Bake を呼び出せません。NDMF を更新してください。");
            var args = method.GetParameters().Length == 1 ? new object[] { root } : new object[] { root, Type.Missing };
            baked = (GameObject)method.Invoke(null, args);
            if (!baked || HasBuildError())
                throw new InvalidOperationException("NDMF Manual Bake に失敗しました。NDMF のエラーレポートを確認してください。");

            // Manual Bake adds a clone suffix and moves the clone forward for viewing.
            baked.name = name;
            baked.transform.localPosition = root.transform.localPosition;
            return ExportScene(baked);
        }
        catch (TargetInvocationException ex)
        {
            throw new InvalidOperationException("NDMF Manual Bake に失敗しました。\n" + ex.InnerException?.Message, ex.InnerException);
        }
        finally
        {
            if (baked) Object.DestroyImmediate(baked);
        }
    }

    // NDMF can return a clone even when a plugin reported a blocking error.
    private bool HasBuildError()
    {
        var reportType = Processor.Assembly.GetType("nadena.dev.ndmf.ErrorReport");
        var reports = reportType?.GetField("Reports", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (reports?.GetValue(null) is not System.Collections.IEnumerable list) return false;
        var severity = Processor.Assembly.GetType("nadena.dev.ndmf.IError")?.GetProperty("Severity");
        foreach (var report in list)
        {
            var avatar = reportType.GetProperty("AvatarName")?.GetValue(report) as string;
            if (avatar != bakeName && avatar != bakeName + "(Clone)") continue;
            if (reportType.GetProperty("Errors")?.GetValue(report) is not System.Collections.IEnumerable errors) continue;
            foreach (var entry in errors)
            {
                var error = entry.GetType().GetField("TheError")?.GetValue(entry);
                if (error != null && severity?.GetValue(error)?.ToString() is "Error" or "InternalError") return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        // Generated assets are still referenced by avatar.json until ResoPon exits.
        if (bakeName == null) return;
        foreach (string suffix in new[] { "(Clone)", "" })
        {
            string folder = "Assets/ZZZ_GeneratedAssets/" + bakeName + suffix;
            if (AssetDatabase.IsValidFolder(folder) && !AssetDatabase.DeleteAsset(folder))
                Debug.LogWarning("ResoPon の一時アセットを削除できませんでした: " + folder);
        }
    }

    private static AvatarInput ExportScene(GameObject root)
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
