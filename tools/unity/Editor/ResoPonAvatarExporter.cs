#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal sealed class ResoPonAvatarExporter : IDisposable
{
    private static readonly Type Processor = Type.GetType("nadena.dev.ndmf.AvatarProcessor, nadena.dev.ndmf");
    internal static bool HasNdmf => Processor != null;
    private string bakeName;
    private readonly string directory;
    private readonly Dictionary<Object, Object> temporaryCopies = new();

    private readonly bool english;
    private string Local(string ja, string en) => english ? en : ja;

    internal ResoPonAvatarExporter(string directory, bool english = false)
    {
        this.english = english;
        this.directory = directory;
    }

    internal AvatarInput Export(string path, GameObject sceneRoot, Action<GameObject> beforeBake = null)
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
                root.transform.SetLocalPositionAndRotation(sceneRoot.transform.localPosition, sceneRoot.transform.localRotation);
                root.transform.localScale = sceneRoot.transform.localScale;
            }
            else
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                root.name = Path.GetFileNameWithoutExtension(path);
            }
            if (!HasNdmf) return ExportScene(root);
            IsolateTemporaryAssets(root);
            beforeBake?.Invoke(root);
            return BakeAndExport(root);
        }
        finally
        {
            try { restore?.Invoke(); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }

    // Instantiate shares meshes and materials. NDMF saves nonpersistent dependencies
    // in its generated folder, which we delete after the converter has finished.
    private void IsolateTemporaryAssets(GameObject root)
    {
        bool Temporary(Object asset) => asset && asset is not (GameObject or Component or MonoScript) &&
            !EditorUtility.IsPersistent(asset);

        void Remap(Object owner)
        {
            using var serialized = new SerializedObject(owner);
            using var property = serialized.GetIterator();
            bool children = true;
            while (property.Next(children))
            {
                children = property.propertyType == SerializedPropertyType.Generic;
                if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                var asset = property.objectReferenceValue;
                if (!Temporary(asset) || asset is not (Mesh or Material or Texture2D)) continue;
                if (!temporaryCopies.TryGetValue(asset, out var copy))
                {
                    copy = Object.Instantiate(asset);
                    copy.name = asset.name;
                    temporaryCopies.Add(asset, copy);
                    if (copy is Material) Remap(copy);
                }
                property.objectReferenceValue = copy;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        foreach (var component in root.GetComponentsInChildren<Component>(true))
            if (component && component is not Transform) Remap(component);
        var copies = new HashSet<Object>(temporaryCopies.Values);
        foreach (var asset in EditorUtility.CollectDependencies(new Object[] { root }))
        {
            if (Temporary(asset) && !copies.Contains(asset))
                throw new InvalidOperationException(Local($"NDMF の実行前に未保存の {asset.GetType().Name}「{asset.name}」をアセットとして保存してください。",
                    $"Save the {asset.GetType().Name} '{asset.name}' as an asset before running NDMF."));
            if (asset && EditorUtility.IsPersistent(asset)) RequireSavedAnimation(asset);
        }
    }

    private void RequireSavedAnimation(Object asset)
    {
        if (asset is not (Motion or AvatarMask or RuntimeAnimatorController or StateMachineBehaviour or
            AnimatorState or AnimatorStateMachine or AnimatorTransitionBase) || !EditorUtility.IsDirty(asset)) return;
        var path = AssetDatabase.GetAssetPath(asset);
        throw new InvalidOperationException(Local($"アニメーションに未保存の変更があります。保存してから再度変換してください。\n{path}",
            $"Save the changes to this animation asset before converting again.\n{path}"));
    }

    // ManualProcessAvatar instantiates a second copy. A preview scene cannot be the
    // active scene, so scope Unity's editor-only creation target to the synchronous bake.
    private Action RedirectNewObjects(Scene scene)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var manager = typeof(EditorSceneManager);
        var get = manager.GetMethod("GetTargetSceneForNewGameObjects", flags);
        var set = manager.GetMethod("SetTargetSceneForNewGameObjects", flags, null, new[] { typeof(Scene) }, null);
        var clear = manager.GetMethod("ClearTargetSceneForNewGameObjects", flags);
        if (get == null || set == null || clear == null)
            throw new InvalidOperationException(Local("この Unity では NDMF Manual Bake 用のシーンを分離できません。",
                "This version of Unity cannot isolate the NDMF Manual Bake scene."));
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
                throw new InvalidOperationException(Local("この NDMF の Manual Bake を呼び出せません。NDMF を更新してください。",
                    "Manual Bake is unavailable. Update NDMF and try again."));
            var args = method.GetParameters().Length == 1 ? new object[] { root } : new object[] { root, Type.Missing };
            baked = (GameObject)method.Invoke(null, args);
            if (!baked || HasBuildError())
                throw new InvalidOperationException(Local("NDMF Manual Bake に失敗しました。NDMF のエラーレポートを確認してください。",
                    "NDMF Manual Bake failed. Check the NDMF error report."));

            // Manual Bake adds a clone suffix and moves the clone forward for viewing.
            baked.name = name;
            baked.transform.localPosition = root.transform.localPosition;
            return ExportScene(baked);
        }
        catch (TargetInvocationException ex)
        {
            throw new InvalidOperationException(Local("NDMF Manual Bake に失敗しました。\n",
                "NDMF Manual Bake failed.\n") + ex.InnerException?.Message, ex.InnerException);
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
        foreach (var copy in temporaryCopies.Values)
            if (copy && !EditorUtility.IsPersistent(copy)) Object.DestroyImmediate(copy);
        temporaryCopies.Clear();
        if (bakeName == null) return;
        foreach (string suffix in new[] { "(Clone)", "" })
        {
            string folder = "Assets/ZZZ_GeneratedAssets/" + bakeName + suffix;
            if (AssetDatabase.IsValidFolder(folder) && !AssetDatabase.DeleteAsset(folder))
                Debug.LogWarning(Local("ResoPon の一時アセットを削除できませんでした: ", "Could not remove temporary ResoPon assets: ") + folder);
        }
    }

    internal static AvatarInput ReadHierarchy(GameObject root, out List<Transform> transforms, out Func<Transform, int> node)
    {
        var input = new AvatarInput();
        transforms = new List<Transform>();
        var ids = new Dictionary<Transform, int>();
        int Node(Transform t) => t && ids.TryGetValue(t, out int id) ? id : -1;
        node = Node;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            int parent = Node(t.parent);
            if (t != root.transform && (parent < 0 || t.CompareTag("EditorOnly"))) continue;
            ids.Add(t, transforms.Count);
            transforms.Add(t);
            Quaternion q = t.localRotation;
            input.Nodes.Add(new AvatarNode
            {
                Name = t.name, Parent = parent, Active = t.gameObject.activeSelf,
                Position = Vector(t.localPosition), Rotation = new[] { q.x, q.y, q.z, q.w }, Scale = Vector(t.localScale),
            });
        }

        var animator = root.GetComponent<Animator>();
        if (animator && animator.avatar && animator.avatar.isHuman)
        {
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
            {
                int id = Node(animator.GetBoneTransform(bone));
                if (id >= 0) input.HumanBones.Add(new ResoPon.Contracts.HumanBone { Name = bone.ToString(), Node = id });
            }
        }
        return input;
    }

    internal AvatarInput ExportScene(GameObject root, bool includeDescriptor = true)
    {
        var input = ReadHierarchy(root, out var transforms, out var node);
        if (includeDescriptor) input.Descriptor = ReadDescriptor(root, node);
        input.Physics = ResoPonPhysicsExporter.Export(root, node);
        using var meshes = new ResoPonMeshExporter(directory);
        var materials = new ResoPonMaterialExporter(directory);
        foreach (var t in transforms)
        {
            foreach (var renderer in t.GetComponents<Renderer>())
            {
                if (renderer is not (MeshRenderer or SkinnedMeshRenderer)) continue;
                var item = meshes.Add(renderer, node(t), node);
                if (item == null) continue;
                item.Materials = materials.Add(renderer);
                input.Renderers.Add(item);
            }
        }
        input.Materials = materials.Materials;
        return input;
    }

    private static float[] Vector(Vector3 value) => new[] { value.x, value.y, value.z };

    private AvatarDescriptor ReadDescriptor(GameObject root, Func<Transform, int> node)
    {
        var component = root.GetComponents<MonoBehaviour>().FirstOrDefault(c =>
            c && c.GetType().FullName == "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor");
        if (!component)
            throw new InvalidOperationException(Local("VRCAvatarDescriptor のあるアバターのルートを選択してください。",
                "Select the avatar root with a VRCAvatarDescriptor."));

        using var data = new SerializedObject(component);
        int Target(string field) => node((data.FindProperty(field)?.objectReferenceValue as Component)?.transform);
        var descriptor = new AvatarDescriptor
        {
            ViewPosition = Vector(data.FindProperty("ViewPosition").vector3Value),
            LipSync = data.FindProperty("lipSync").intValue,
            VisemeNode = Target("VisemeSkinnedMesh"),
        };
        var shapes = data.FindProperty("VisemeBlendShapes");
        descriptor.Visemes = Enumerable.Range(0, shapes?.arraySize ?? 0)
            .Select(i => shapes.GetArrayElementAtIndex(i).stringValue).ToArray();
        const string eye = "customEyeLookSettings.";
        if (data.FindProperty(eye + "eyelidType")?.intValue == 2)
            descriptor.EyelidNode = Target(eye + "eyelidsSkinnedMesh");
        descriptor.EnableEyeLook = data.FindProperty("enableEyeLook")?.boolValue == true;
        if (descriptor.EnableEyeLook)
        {
            descriptor.LeftEye = Target(eye + "leftEye");
            descriptor.RightEye = Target(eye + "rightEye");
            if (descriptor.EyelidNode >= 0)
            {
                var indices = data.FindProperty(eye + "eyelidsBlendshapes");
                if (indices?.arraySize > 0) descriptor.BlinkIndex = indices.GetArrayElementAtIndex(0).intValue;
            }
        }
        if (data.FindProperty("customizeAnimationLayers")?.boolValue == false) return descriptor;
        if (data.FindProperty("customExpressions")?.boolValue == true &&
            data.FindProperty("expressionParameters")?.objectReferenceValue is Object parameters)
        {
            using var serialized = new SerializedObject(parameters);
            var items = serialized.FindProperty("parameters");
            for (int i = 0; i < items?.arraySize; i++)
            {
                var parameter = items.GetArrayElementAtIndex(i);
                descriptor.Parameters.Add(new ExpressionParameter
                {
                    Name = parameter.FindPropertyRelative("name").stringValue,
                    Type = parameter.FindPropertyRelative("valueType").intValue,
                    Value = parameter.FindPropertyRelative("defaultValue").floatValue,
                });
            }
        }

        var paths = new HashSet<string>();
        var layers = data.FindProperty("baseAnimationLayers");
        for (int i = 0; i < layers?.arraySize; i++)
        {
            var layer = layers.GetArrayElementAtIndex(i);
            if (layer.FindPropertyRelative("type").intValue != 5 || layer.FindPropertyRelative("isDefault").boolValue) continue;
            var controller = layer.FindPropertyRelative("animatorController").objectReferenceValue;
            if (!controller) continue;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(controller, out string guid, out long fileId))
                throw new InvalidOperationException(Local("FX Controller をプロジェクトに保存してください。",
                    "Save the FX Controller in the project."));
            string path = AssetDatabase.GetAssetPath(controller);
            if (controller is AnimatorOverrideController || Path.GetExtension(path).ToLowerInvariant() is not (".controller" or ".asset"))
            {
                Debug.LogWarning(Local($"ResoPon はこの FX Controller に対応していないため、表情の取得をスキップします: {path}",
                    $"ResoPon skipped expressions from this unsupported FX Controller: {path}"), controller);
                continue;
            }
            descriptor.Fx.Add(new ControllerReference { Guid = guid, FileId = fileId });
            paths.Add(path);
        }
        if (paths.Count == 0) return descriptor;
        var dependencies = AssetDatabase.GetDependencies(paths.ToArray(), true)
            .Where(path => AnimationAsset.IsSupportedExtension(Path.GetExtension(path))).ToArray();
        foreach (var path in dependencies)
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset) RequireSavedAnimation(asset);
        foreach (var path in dependencies)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            string file = guid + Path.GetExtension(path);
            File.Copy(Path.GetFullPath(FileUtil.GetPhysicalPath(path)), Path.Combine(directory, file));
            descriptor.Animations.Add(new AnimationAsset { Guid = guid, Path = path });
        }
        return descriptor;
    }
}
#endif
