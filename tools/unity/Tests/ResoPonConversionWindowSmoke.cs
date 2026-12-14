#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public static class ResoPonConversionWindowSmoke
{
    public static void Run()
    {
        CheckOptions();
        var original = Selection.activeObject;
        var root = new GameObject("Window smoke");
        var path = AssetDatabase.GenerateUniqueAssetPath("Assets/WindowSmoke.prefab");
        try
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Check("Assets/ResoPonで変換", prefab, root);
            Check("GameObject/ResoPonで変換", root, prefab);
            Debug.Log("PASS: ResoPon conversion window waits for explicit start for Prefab and GameObject");
        }
        finally
        {
            Selection.activeObject = original;
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.DeleteAsset(path);
        }
    }

    private static void CheckOptions()
    {
        string path = Path.Combine("Library", Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var defaults = new ResoPonConversionOptions(path);
            if (!defaults.TryGetArguments(out var args, out _) || !args.SequenceEqual(new[] { "--near-clip", "0.075" }))
                throw new Exception("Missing settings must use automatic offsets and enable protection");
            File.WriteAllText(path, "{\"FaceTracking\":true,\"NoExpressionMenu\":true,\"DefaultUserScale\":true," +
                "\"ViewForward\":-0.012,\"ViewUp\":null,\"NearClip\":0,\"NoProtection\":true," +
                "\"ResonitePath\":\"D:/My Games/Resonite\",\"ImportTimeoutSeconds\":120}");
            var options = new ResoPonConversionOptions(path);
            var protection = options.Q<Toggle>("no-protection");
            if (protection.value || options.Q<PopupField<string>>() != null ||
                !options.Query<TextField>().ToList().Select(t => t.value).SequenceEqual(new[] { "-0.012", "", "0" }))
                throw new Exception("Expected explicit values, automatic vertical offset and protection enabled");
            File.WriteAllText(path, "{}");
            protection.value = true;
            if (!options.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                "--resonite-path", "D:/My Games/Resonite", "--import-timeout", "120", "--face-tracking", "--no-expression-menu",
                "--default-user-scale", "--no-protection", "--view-forward", "-0.012", "--near-clip", "0" }))
                throw new Exception("Use the values shown when the window opened and honor the protection checkbox");
            foreach (var toggle in options.Query<Toggle>().ToList().Where(t => !string.IsNullOrEmpty(t.label)))
                toggle.value = !toggle.value;
            options.Q<TextField>().value = "";
            if (!options.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                "--resonite-path", "D:/My Games/Resonite", "--import-timeout", "120", "--near-clip", "0" }))
                throw new Exception("User edits must override saved switches and allow automatic offsets");
            var reopened = new ResoPonConversionOptions(path);
            if (reopened.Q<Toggle>("no-protection").value || !reopened.TryGetArguments(out args, out _) ||
                !args.SequenceEqual(new[] { "--near-clip", "0.075" }))
                throw new Exception("Reopening must reload the settings and restore protection");
            File.WriteAllText(path, "{");
            var broken = new ResoPonConversionOptions(path);
            if (!broken.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] { "--near-clip", "0.075" }))
                throw new Exception("Unreadable settings must fall back to protected defaults");
            Debug.Log("PASS: ResoPon loads initial values once and disables protection only on request");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void Check(string menu, GameObject selected, GameObject replacement)
    {
        Selection.activeObject = selected;
        if (!EditorApplication.ExecuteMenuItem(menu)) throw new Exception(menu);
        var windows = Resources.FindObjectsOfTypeAll<ResoPonPrefabConverter>();
        if (windows.Length != 1) throw new Exception("Expected one conversion window");
        var window = windows[0];
        try
        {
            var view = window.rootVisualElement;
            var field = view.Q<ObjectField>();
            var options = view.Q<Foldout>();
            var start = view.Q<Button>(name: "start-conversion");
            if (field == null || field.value != selected || options == null || options.value ||
                start == null || !start.enabledInHierarchy)
                throw new Exception("Expected selection, collapsed options and enabled start button for " + menu);
            field.value = null;
            if (start.enabledInHierarchy) throw new Exception("Start requires an object");
            field.value = replacement;
            if (!start.enabledInHierarchy) throw new Exception("Cannot change conversion target");
            options.value = true;
            var offset = options.Q<TextField>();
            offset.value = "NaN";
            if (start.enabledInHierarchy) throw new Exception("Non-finite offsets cannot be passed to ResoPon");
            offset.value = "-0.02";
            options.value = false;
            if (!start.enabledInHierarchy || offset.value != "-0.02")
                throw new Exception("Collapsing options lost the edited offset");
        }
        finally
        {
            window.Close();
        }
    }
}
#endif
