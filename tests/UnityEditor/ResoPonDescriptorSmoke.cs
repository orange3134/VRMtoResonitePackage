#if UNITY_EDITOR_WIN && VRC_SDK_VRCSDK3
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

public static class ResoPonDescriptorSmoke
{
    public static void Run()
    {
        var directory = Directory.CreateDirectory(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var root = new GameObject("Avatar");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            var face = new GameObject("Face", typeof(SkinnedMeshRenderer));
            face.transform.SetParent(root.transform, false);
            using var data = new SerializedObject(root.AddComponent<VRCAvatarDescriptor>());
            const string eye = "customEyeLookSettings.";
            data.FindProperty(eye + "eyelidType").intValue = 2;
            data.FindProperty(eye + "eyelidsSkinnedMesh").objectReferenceValue = face.GetComponent<SkinnedMeshRenderer>();
            data.FindProperty(eye + "leftEye").objectReferenceValue = face.transform;
            var indices = data.FindProperty(eye + "eyelidsBlendshapes");
            indices.arraySize = 3;
            indices.GetArrayElementAtIndex(0).intValue = 7;
            using var exporter = new ResoPonAvatarExporter(directory.FullName);
            foreach (bool enabled in new[] { false, true })
            {
                data.FindProperty("enableEyeLook").boolValue = enabled;
                data.ApplyModifiedPropertiesWithoutUndo();
                var input = exporter.ExportScene(root);
                var descriptor = input.Descriptor;
                int node = input.Nodes.FindIndex(n => n.Name == "Face");
                if (node < 0 || descriptor.EyelidNode != node || descriptor.EnableEyeLook != enabled ||
                    descriptor.LeftEye != (enabled ? node : -1) || descriptor.BlinkIndex != (enabled ? 7 : -1))
                    throw new Exception($"Invalid expression mesh or eye tracking data with enableEyeLook={enabled}.");
            }
            CheckFx(data, root, exporter, directory.FullName);
            CheckShader(directory.FullName);
            Debug.Log("ResoPon descriptor smoke passed.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            directory.Delete(true);
        }
    }

    private static void CheckShader(string output)
    {
        string path = AssetDatabase.GenerateUniqueAssetPath("Assets/ResoPonGlitter.shader");
        const string source = "Shader \"ResoPonTest/Glitter\" { SubShader { Tags { \"Queue\"=\"Transparent\" } " +
            "Pass { Blend One One ZWrite Off Cull Off } } }";
        try
        {
            File.WriteAllText(path, source);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            var exporter = new ResoPonMaterialExporter(output);
            for (int i = 0; i < 2; i++)
            {
                var material = new Material(shader);
                try { exporter.Add(material); }
                finally { UnityEngine.Object.DestroyImmediate(material); }
            }
            string file = exporter.Materials[0].ShaderFile;
            if (string.IsNullOrEmpty(file) || exporter.Materials[1].ShaderFile != file ||
                File.ReadAllText(Path.Combine(output, file)) != source)
                throw new Exception("Materials must share the exported ShaderLab source.");
        }
        finally { AssetDatabase.DeleteAsset(path); }
    }

    private static void CheckFx(SerializedObject data, GameObject root, ResoPonAvatarExporter exporter, string output)
    {
        string folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "ResoPonFx_" + Guid.NewGuid().ToString("N")));
        if (string.IsNullOrEmpty(folder)) throw new IOException("Failed to create the FX test folder.");
        try
        {
            var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/Base.controller");
            string maskPath = folder + "/Eyes.mask";
            var mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, maskPath);
            var fx = controller.layers;
            fx[0].avatarMask = mask;
            controller.layers = fx;
            string clipPath = folder + "/Smile.anim";
            var clip = new AnimationClip();
            AssetDatabase.CreateAsset(clip, clipPath);
            var binding = EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile");
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(0, 1, 25));
            var state = controller.AddMotion(clip);
            AssetDatabase.SaveAssetIfDirty(controller);
            AssetDatabase.SaveAssetIfDirty(clip);
            var replacement = new AnimatorOverrideController(controller);
            AssetDatabase.CreateAsset(replacement, folder + "/Override.overrideController");
            data.FindProperty("customizeAnimationLayers").boolValue = true;
            var layers = data.FindProperty("baseAnimationLayers");
            layers.arraySize = 2;
            for (int i = 0; i < layers.arraySize; i++)
            {
                var layer = layers.GetArrayElementAtIndex(i);
                layer.FindPropertyRelative("type").intValue = 5;
                layer.FindPropertyRelative("isDefault").boolValue = false;
                layer.FindPropertyRelative("animatorController").objectReferenceValue = i == 0 ? replacement : controller;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            byte[] saved = File.ReadAllBytes(clipPath);
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(0, 1, 75));
            EditorUtility.SetDirty(clip);
            void ExpectUnsaved(Action export, string path)
            {
                try { export(); }
                catch (InvalidOperationException e) when (e.Message.Contains(path)) { return; }
                throw new Exception("Export accepted unsaved changes to " + path);
            }
            ExpectUnsaved(() => exporter.ExportScene(root), clipPath);
            if (ResoPonAvatarExporter.HasNdmf)
                ExpectUnsaved(() => exporter.Export(null, root, _ => throw new Exception("Reached bake with unsaved FX.")), clipPath);
            if (!EditorUtility.IsDirty(clip) || !saved.SequenceEqual(File.ReadAllBytes(clipPath)))
                throw new Exception("Export saved the user's changes.");
            AssetDatabase.SaveAssetIfDirty(clip);
            state.speed = 2;
            EditorUtility.SetDirty(state);
            ExpectUnsaved(() => exporter.ExportScene(root), folder + "/Base.controller");
            AssetDatabase.SaveAssetIfDirty(state);
            var descriptor = exporter.ExportScene(root).Descriptor;
            foreach (string path in new[] { maskPath, clipPath })
            {
                string id = AssetDatabase.AssetPathToGUID(path);
                var copy = Path.Combine(output, id + Path.GetExtension(path));
                if (!descriptor.Animations.Exists(a => a.Guid == id && a.Path == path) ||
                    !File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(copy)))
                    throw new Exception("Missing or stale FX dependency: " + path);
            }
            string guid = AssetDatabase.AssetPathToGUID(folder + "/Base.controller");
            if (descriptor.Fx.Count != 1 || descriptor.Fx[0].Guid != guid || !descriptor.Animations.Exists(a => a.Guid == guid))
                throw new Exception("Expected only the supported FX controller and its asset.");
        }
        finally { AssetDatabase.DeleteAsset(folder); }
    }
}
#endif
