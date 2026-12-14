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
            if (File.Exists(path)) throw new Exception("Opening and validating the window must not write settings");
            if (!defaults.TrySave(out var error) || !File.Exists(path)) throw new Exception("Create settings: " + error);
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
            File.WriteAllText(path, "{\"Language\":\"ja\",\"OutputDirectory\":\"出力先\",\"ResonitePath\":null," +
                "\"NoAvatar\":true,\"FaceTracking\":false,\"NoExpressionMenu\":false,\"DefaultUserScale\":false," +
                "\"KeepWorkingFiles\":true,\"CheckForUpdates\":false,\"NoProtection\":true," +
                "\"ImportTimeoutSeconds\":130,\"FutureOption\":{\"nested\":[42]}}");
            options.Query<TextField>().ToList()[1].value = "0.005";
            if (!options.TrySave(out error)) throw new Exception("Save options: " + error);
            string saved = File.ReadAllText(path);
            var restored = new ResoPonConversionOptions(path);
            if (saved.Contains("NoProtection") || !saved.Contains("出力先") || !saved.Contains("nested") ||
                !saved.Contains("NoAvatar") || !saved.Contains("ResonitePath") || !saved.Contains("KeepWorkingFiles") ||
                !saved.Contains("CheckForUpdates") || !saved.Contains("Language") ||
                !restored.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                    "--import-timeout", "130", "--face-tracking", "--no-expression-menu",
                    "--default-user-scale", "--view-forward", "-0.012", "--view-up", "0.005", "--near-clip", "0" }))
                throw new Exception("Save the six visible options without overwriting other current settings or disabling protection");
            options.Query<TextField>().ToList()[1].value = "";
            foreach (var toggle in options.Query<Toggle>().ToList().Where(t => !string.IsNullOrEmpty(t.label)))
                toggle.value = !toggle.value;
            options.Q<TextField>().value = "";
            if (!options.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                "--resonite-path", "D:/My Games/Resonite", "--import-timeout", "120", "--near-clip", "0" }))
                throw new Exception("User edits must override saved switches and allow automatic offsets");
            if (!options.TrySave(out error) || !new ResoPonConversionOptions(path).TryGetArguments(out args, out _) ||
                !args.SequenceEqual(new[] { "--import-timeout", "130", "--near-clip", "0" }))
                throw new Exception("Switches and automatic offsets must be reset on disk");
            File.WriteAllText(path, "{}");
            var reopened = new ResoPonConversionOptions(path);
            if (reopened.Q<Toggle>("no-protection").value || !reopened.TryGetArguments(out args, out _) ||
                !args.SequenceEqual(new[] { "--near-clip", "0.075" }))
                throw new Exception("Reopening must reload the settings and restore protection");
            File.WriteAllText(path, "{");
            var broken = new ResoPonConversionOptions(path);
            if (!broken.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] { "--near-clip", "0.075" }))
                throw new Exception("Unreadable settings must fall back to protected defaults");
            if (broken.TrySave(out error) || string.IsNullOrEmpty(error) || File.ReadAllText(path) != "{")
                throw new Exception("An unreadable settings file must remain intact");
            Debug.Log("PASS: ResoPon saves conversion options and preserves other settings");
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
