#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ResoPonManualBakeSmoke
{
    public static void RunWithTemporaryAssets()
    {
        var original = Selection.activeGameObject;
        var source = UnityEngine.Object.Instantiate(original);
        var skin = source.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .First(s => s.sharedMesh && s.sharedMaterial);
        var mesh = UnityEngine.Object.Instantiate(skin.sharedMesh);
        var material = new Material(Shader.Find("Standard"));
        var texture = new Texture2D(2, 2);
        material.mainTexture = texture;
        skin.sharedMesh = mesh;
        skin.sharedMaterial = material;
        try
        {
            Selection.activeGameObject = source;
            Run();
            if (!mesh || !material || !texture || skin.sharedMesh != mesh || skin.sharedMaterial != material ||
                material.mainTexture != texture || EditorUtility.IsPersistent(mesh) ||
                EditorUtility.IsPersistent(material) || EditorUtility.IsPersistent(texture))
                throw new Exception("Bake took ownership of temporary scene assets.");
        }
        finally
        {
            Selection.activeGameObject = original;
            UnityEngine.Object.DestroyImmediate(source);
            foreach (var asset in new UnityEngine.Object[] { mesh, material, texture })
                if (asset && !EditorUtility.IsPersistent(asset)) UnityEngine.Object.DestroyImmediate(asset);
        }
    }

    [MenuItem("Tools/ResoPon/Tests/Manual Bake")]
    public static void Run()
    {
        var source = Selection.activeGameObject;
        if (!source || EditorUtility.IsPersistent(source))
            throw new InvalidOperationException("Select a scene avatar root.");
        var active = SceneManager.GetActiveScene();
        bool dirty = active.isDirty;
        int previews = EditorSceneManager.previewSceneCount;
        string before = EditorJsonUtility.ToJson(source.transform);
        string folder = null;
        int calls = 0;
        const string marker = "ResoPonManualBakeSmokeMarker";
        const string fault = "ResoPon simulated bake failure";

        void OnBake(GameObject baked, INDMFPlatformProvider platform)
        {
            calls++;
            if (baked == source || !EditorSceneManager.IsPreviewScene(baked.scene))
                throw new Exception("Bake ran outside the isolated scene.");
            folder = "Assets/ZZZ_GeneratedAssets/" + baked.name;
            if (calls == 2) throw new Exception(fault);
            new GameObject(marker).transform.SetParent(baked.transform, false);
        }

        void CheckCleanup()
        {
            if (AssetDatabase.IsValidFolder(folder) || EditorSceneManager.previewSceneCount != previews ||
                active != SceneManager.GetActiveScene() || active.isDirty != dirty ||
                !source || source.transform.Find(marker) || before != EditorJsonUtility.ToJson(source.transform))
                throw new Exception("Bake left temporary objects, assets or scene changes.");
        }

        var directory = Directory.CreateDirectory(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        AvatarProcessor.OnManualProcessAvatar += OnBake;
        try
        {
            using (var exporter = new ResoPonAvatarExporter(directory.FullName))
            {
                var input = exporter.Export(source.name, source);
                if (calls != 1 || !AssetDatabase.IsValidFolder(folder) ||
                    !input.Nodes.Any(o => o.Name == marker))
                    throw new Exception("Expected exactly one bake and its generated data.");
            }
            CheckCleanup();
            try
            {
                using var exporter = new ResoPonAvatarExporter(directory.FullName);
                exporter.Export(source.name, source);
                throw new Exception("Failed bake was accepted.");
            }
            catch (InvalidOperationException ex) when (ex.InnerException?.Message == fault) { }
            CheckCleanup();
            Debug.Log("ResoPon Manual Bake smoke passed.");
        }
        finally
        {
            AvatarProcessor.OnManualProcessAvatar -= OnBake;
            directory.Delete(true);
        }
    }
}
#endif
