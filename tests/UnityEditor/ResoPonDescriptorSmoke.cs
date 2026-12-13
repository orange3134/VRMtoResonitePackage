#if UNITY_EDITOR_WIN && VRC_SDK_VRCSDK3
using System;
using System.IO;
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
            CheckFx(data, root, exporter);
            Debug.Log("ResoPon descriptor smoke passed.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            directory.Delete(true);
        }
    }

    private static void CheckFx(SerializedObject data, GameObject root, ResoPonAvatarExporter exporter)
    {
        string folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "ResoPonFx_" + Guid.NewGuid().ToString("N")));
        if (string.IsNullOrEmpty(folder)) throw new IOException("Failed to create the FX test folder.");
        try
        {
            var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/Base.controller");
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
            var descriptor = exporter.ExportScene(root).Descriptor;
            string guid = AssetDatabase.AssetPathToGUID(folder + "/Base.controller");
            if (descriptor.Fx.Count != 1 || descriptor.Fx[0].Guid != guid || !descriptor.Animations.Exists(a => a.Guid == guid))
                throw new Exception("Expected only the supported FX controller and its asset.");
        }
        finally { AssetDatabase.DeleteAsset(folder); }
    }
}
#endif
