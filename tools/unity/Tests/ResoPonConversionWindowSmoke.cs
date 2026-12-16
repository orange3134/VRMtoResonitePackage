#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public static class ResoPonConversionWindowSmoke
{
    private const string ReloadWindowId = "ResoPonConversionWindowSmoke.ReloadWindowId";
    private static string ExpectedLogDirectory => Path.GetFullPath("UserSettings/ResoPon/Logs");

    public static void Run()
    {
        CheckOptions();
        var original = Selection.activeObject;
        var root = new GameObject("Window smoke");
        var path = AssetDatabase.GenerateUniqueAssetPath("Assets/WindowSmoke.prefab");
        try
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Check("Assets/ResoPon", prefab, root);
            Check("GameObject/ResoPon", root, prefab);
            Check("Tools/ResoPon", prefab, root);
            Check("Tools/ResoPon", root, prefab);
            Check("Tools/ResoPon", null, root);
            CheckTabReuse(root, prefab);
            CheckLanguage(root);
            Debug.Log("PASS: ResoPon conversion window waits for explicit start via Assets, GameObject and Tools");
        }
        finally
        {
            Selection.activeObject = original;
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.DeleteAsset(path);
        }
    }

    public static void RunReload()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("RunReload requires batch mode");
        Selection.activeObject = null;
        if (!EditorApplication.ExecuteMenuItem("Tools/ResoPon")) throw new Exception("Cannot open ResoPon");
        var window = Resources.FindObjectsOfTypeAll<ResoPonPrefabConverter>().Single();
        SessionState.SetInt(ReloadWindowId, window.GetInstanceID());
        EditorUtility.RequestScriptReload();
    }

    [InitializeOnLoadMethod]
    private static void CheckAfterReload()
    {
        int id = SessionState.GetInt(ReloadWindowId, 0);
        if (id == 0) return;
        SessionState.EraseInt(ReloadWindowId);
        EditorApplication.delayCall += () =>
        {
            try
            {
                var root = new GameObject("After reload");
                Selection.activeObject = root;
                if (!EditorApplication.ExecuteMenuItem("GameObject/ResoPon")) throw new Exception("Cannot reopen ResoPon");
                var window = Resources.FindObjectsOfTypeAll<ResoPonPrefabConverter>().Single();
                var view = window.rootVisualElement;
                if (window.GetInstanceID() != id || view.Q<ObjectField>()?.value != root ||
                    view.Q<Button>("start-conversion")?.enabledInHierarchy != true)
                    throw new Exception("Expected the existing tab to accept a new target after script reload");
                window.Close();
                UnityEngine.Object.DestroyImmediate(root);
                Debug.Log("PASS: ResoPon tab accepts a new target after script reload");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        };
    }

    public static void RunConversion()
    {
        Run();
        var work = Directory.CreateDirectory(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var window = ScriptableObject.CreateInstance<ResoPonPrefabConverter>();
        try
        {
            string input = Path.Combine(work.FullName, "avatar.json");
            using (var exporter = new ResoPonAvatarExporter(work.FullName))
            {
                var avatar = exporter.ExportScene(cube, includeDescriptor: false);
                avatar.Descriptor = new AvatarDescriptor { ViewPosition = new float[3], Visemes = Array.Empty<string>() };
                File.WriteAllText(input, JsonUtility.ToJson(avatar));
            }

            var start = window.CreateConverterStartInfo(input, work.FullName, new[] { "--no-avatar" });
            using var process = System.Diagnostics.Process.Start(start);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000))
            {
                process.Kill();
                throw new TimeoutException("ResoPon did not finish the cube conversion");
            }
            if (process.ExitCode != 0) throw new Exception($"ResoPon exited with {process.ExitCode}: {stderr.Result}");
            var lines = stdout.Result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string ReportedPath(string prefix) =>
                lines.Single(line => line.StartsWith(prefix, StringComparison.Ordinal)).Substring(prefix.Length);
            string log = ReportedPath(ConversionMessage.LogPrefix);
            string package = ReportedPath(ConversionMessage.OutputPrefix);
            if (!File.Exists(log) || Path.GetDirectoryName(log) != ExpectedLogDirectory)
                throw new Exception($"Expected a conversion log in {ExpectedLogDirectory}, got {log}");
            if (!File.Exists(package) || Path.GetDirectoryName(package) != work.FullName)
                throw new Exception($"Expected a package in {work.FullName}, got {package}");
            Debug.Log($"PASS: {start.FileName} converted the cube and wrote {log}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(window);
            UnityEngine.Object.DestroyImmediate(cube);
            work.Delete(true);
        }
    }

    private static void CheckOptions()
    {
        string path = Path.Combine("Library", Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var defaults = new ResoPonConversionOptions(path);
            var defaultArgs = new[] { "--import-timeout", "300", "--near-clip", "0.075" };
            if (!defaults.TryGetArguments(out var args, out _) || !args.SequenceEqual(defaultArgs) || defaults.OutputDirectory != null)
                throw new Exception("Missing settings must use automatic offsets and enable protection");
            if (File.Exists(path)) throw new Exception("Opening and validating the window must not write settings");
            if (!defaults.TrySave(out var error) || !File.Exists(path)) throw new Exception("Create settings: " + error);
            File.WriteAllText(path, "{\"FaceTracking\":true,\"NoExpressionMenu\":true,\"DefaultUserScale\":true," +
                "\"ViewForward\":-0.012,\"ViewUp\":null,\"NearClip\":0,\"NoProtection\":true," +
                "\"ResonitePath\":\"D:/My Games/Resonite\",\"ImportTimeoutSeconds\":120,\"OutputDirectory\":\"D:/Out\"}");
            var options = new ResoPonConversionOptions(path);
            string installation = Path.GetFullPath("D:/My Games/Resonite");
            var protection = options.Q<Toggle>("no-protection");
            if (protection.value || options.Q<PopupField<string>>() != null ||
                options.Q<TextField>("view-forward").value != "-0.012" || options.Q<TextField>("view-up").value != "" ||
                options.Q<TextField>("near-clip").value != "0" || options.Q<TextField>("output-directory").value != "D:/Out")
                throw new Exception("Expected explicit values, automatic vertical offset and protection enabled");
            File.WriteAllText(path, "{}");
            protection.value = true;
            if (!options.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                "--resonite-path", installation, "--import-timeout", "120", "--face-tracking", "--no-expression-menu",
                "--default-user-scale", "--no-protection", "--view-forward", "-0.012", "--near-clip", "0" }))
                throw new Exception("Use the values shown when the window opened and honor the protection checkbox");
            File.WriteAllText(path, "{\"Language\":\"ja\",\"OutputDirectory\":\"出力先\",\"ResonitePath\":null," +
                "\"NoAvatar\":true,\"FaceTracking\":false,\"NoExpressionMenu\":false,\"DefaultUserScale\":false," +
                "\"KeepWorkingFiles\":true,\"CheckForUpdates\":false,\"NoProtection\":true," +
                "\"ImportTimeoutSeconds\":130,\"FutureOption\":{\"nested\":[42]}}");
            options.Q<TextField>("view-up").value = "0.005";
            options.Q<TextField>("output-directory").value = "D:/変換 出力先";
            options.Q<TextField>("import-timeout").value = "240";
            options.Q<Toggle>("keep-working-files").value = true;
            options.Q<Toggle>("prompt-materials").value = true;
            options.Q<Toggle>("no-avatar").value = true;
            if (!options.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                "--resonite-path", installation, "--import-timeout", "240", "--keep-working-files",
                "--prompt-editor-materials", "--no-avatar" }))
                throw new Exception("Skipping setup must keep material and file options only");
            if (!options.TrySave(out error)) throw new Exception("Save options: " + error);
            string saved = File.ReadAllText(path);
            var restored = new ResoPonConversionOptions(path);
            if (saved.Contains("NoProtection") || !saved.Contains("出力先") || !saved.Contains("nested") ||
                !saved.Contains("NoAvatar") || !saved.Contains("ResonitePath") || !saved.Contains("KeepWorkingFiles") ||
                !saved.Contains("CheckForUpdates") || !saved.Contains("Language") ||
                !restored.TryGetArguments(out args, out _) || restored.OutputDirectory != Path.GetFullPath("D:/変換 出力先") ||
                !restored.KeepWorkingFiles || !args.SequenceEqual(new[] {
                    "--resonite-path", installation, "--import-timeout", "240", "--keep-working-files",
                    "--prompt-editor-materials", "--face-tracking", "--no-expression-menu",
                    "--default-user-scale", "--view-forward", "-0.012", "--view-up", "0.005", "--near-clip", "0" }))
                throw new Exception("Save the shared options without overwriting unrelated settings or skipping protection");
            options.Q<TextField>("view-up").value = "";
            foreach (var toggle in options.Query<Toggle>().ToList().Where(t => !string.IsNullOrEmpty(t.name) && !string.IsNullOrEmpty(t.label)))
                toggle.value = !toggle.value;
            options.Q<TextField>("view-forward").value = "";
            options.Q<TextField>("output-directory").value = "";
            options.Q<TextField>("resonite-path").value = "";
            if (!options.TryGetArguments(out args, out _) || !args.SequenceEqual(new[] {
                "--import-timeout", "240", "--near-clip", "0" }) || options.OutputDirectory != null)
                throw new Exception("User edits must override saved switches and allow automatic offsets");
            if (!options.TrySave(out error) || !new ResoPonConversionOptions(path).TryGetArguments(out args, out _) ||
                !args.SequenceEqual(new[] { "--import-timeout", "240", "--near-clip", "0" }))
                throw new Exception("Switches and automatic offsets must be reset on disk");
            File.WriteAllText(path, "{}");
            var reopened = new ResoPonConversionOptions(path);
            if (reopened.Q<Toggle>("no-protection").value || !reopened.TryGetArguments(out args, out _) ||
                !args.SequenceEqual(defaultArgs))
                throw new Exception("Reopening must reload the settings and restore protection");
            File.WriteAllText(path, "{");
            var broken = new ResoPonConversionOptions(path);
            if (!broken.TryGetArguments(out args, out _) || !args.SequenceEqual(defaultArgs))
                throw new Exception("Unreadable settings must fall back to protected defaults");
            if (broken.TrySave(out error) || string.IsNullOrEmpty(error) ||
                broken.ChangeLanguage(true, out error) || string.IsNullOrEmpty(error) || File.ReadAllText(path) != "{")
                throw new Exception("An unreadable settings file must remain intact");
            Debug.Log("PASS: ResoPon saves conversion options and preserves other settings");
            Debug.Log("PASS: ResoPon loads initial values once and disables protection only on request");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void CheckTabReuse(GameObject root, GameObject prefab)
    {
        Selection.activeObject = root;
        if (!EditorApplication.ExecuteMenuItem("GameObject/ResoPon")) throw new Exception("Cannot open ResoPon");
        var window = Resources.FindObjectsOfTypeAll<ResoPonPrefabConverter>().Single();
        try
        {
            var view = window.rootVisualElement;
            var options = view.Q<ResoPonConversionOptions>();
            options.value = true;
            options.Q<TextField>("import-timeout").value = "123";
            void Reopen(string menu, GameObject selection, GameObject expected)
            {
                Selection.activeObject = selection;
                if (!EditorApplication.ExecuteMenuItem(menu) ||
                    Resources.FindObjectsOfTypeAll<ResoPonPrefabConverter>().Single() != window ||
                    window.titleContent.text != "ResoPon" || view.Q<ObjectField>().value != expected ||
                    !view.Q<ResoPonConversionOptions>().value || view.Q<TextField>("import-timeout").value != "123" ||
                    !view.Q<Button>("start-conversion").enabledInHierarchy)
                    throw new Exception("Expected the same ResoPon tab with pending edits via " + menu);
            }
            Reopen("Assets/ResoPon", prefab, prefab);
            Reopen("Tools/ResoPon", null, prefab);
            Reopen("Tools/ResoPon", root, root);
            Debug.Log("PASS: ResoPon reuses one tab and preserves pending edits");
        }
        finally
        {
            window.Close();
        }
    }

    private static void CheckLanguage(GameObject root)
    {
        string path = Path.Combine("Library", Guid.NewGuid().ToString("N") + ".json");
        var window = ScriptableObject.CreateInstance<ResoPonPrefabConverter>();
        try
        {
            File.WriteAllText(path, "{\"Language\":\"ja-JP\",\"ImportTimeoutSeconds\":120,\"CheckForUpdates\":false,\"FutureOption\":123}");
            window.SettingsPath = path;
            window.Show();
            var view = window.rootVisualElement;
            var field = view.Q<ObjectField>();
            var language = view.Q<DropdownField>("language");
            var options = view.Q<ResoPonConversionOptions>();
            var start = view.Q<Button>("start-conversion");
            var timeout = options.Q<TextField>("import-timeout");
            if (language.value != "日本語" || start.text != "変換開始" || timeout.value != "120")
                throw new Exception("Expected the saved language and timeout");
            field.value = root;
            options.value = true;
            timeout.value = "invalid";
            language.value = "English";
            if (field.value != root || !options.value || timeout.value != "invalid" || start.enabledInHierarchy ||
                window.titleContent.text != "ResoPon" || start.text != "Start Conversion" ||
                options.text != "Conversion Options" || !view.Q<HelpBox>("validation-warning").text.Contains("timeout") ||
                options.Q<TextField>("output-directory").Q<Label>("placeholder").text != "Project root/ResoPon")
                throw new Exception("Switching language must refresh the form and keep the target and pending edits");
            var restored = new ResoPonConversionOptions(path);
            string saved = File.ReadAllText(path);
            if (!restored.English || restored.Q<TextField>("import-timeout").value != "120" ||
                !saved.Contains("FutureOption") || !saved.Contains("CheckForUpdates"))
                throw new Exception("Only the language should be saved when switching");
            timeout.value = "240";
            language.value = "日本語";
            if (start.text != "変換開始" || !start.enabledInHierarchy || timeout.value != "240" ||
                options.text != "変換オプション" || new ResoPonConversionOptions(path).English)
                throw new Exception("Cannot return to Japanese with the pending edits");
            Debug.Log("PASS: ResoPon switches languages and saves only the language");
        }
        finally
        {
            window.Close();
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
            var options = view.Q<ResoPonConversionOptions>();
            var start = view.Q<Button>(name: "start-conversion");
            if (field == null || field.value != selected || options == null || options.value ||
                start == null || start.enabledInHierarchy != (selected != null))
                throw new Exception("Unexpected target, options or start button state for " + menu);
            options.value = true;
            if (view.Q<TextField>("converter-exe") != null)
                throw new Exception("Executable selection must not be available");
            string script = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(window));
            string expected = script.StartsWith("Packages/", StringComparison.Ordinal)
                ? "Packages/jp.pipipigiken.resopon/Tools~/ResoPon.exe"
                : "UserSettings/ResoPon/ResoPon.exe";
            var launch = window.CreateConverterStartInfo("avatar.json", "output", Array.Empty<string>());
            if (launch.FileName != Path.GetFullPath(expected))
                throw new Exception($"Expected {expected} in this project, got {launch.FileName}");
            string logs = launch.EnvironmentVariables["RESOPON_UNITY_LOG_DIRECTORY"];
            if (logs != ExpectedLogDirectory)
                throw new Exception($"Expected logs in {ExpectedLogDirectory}, got {logs}");
            var output = options.Q<TextField>("output-directory");
            string sceneHint = options.English ? "Project root/ResoPon" : "プロジェクト直下の ResoPon";
            string fileHint = options.English ? "Same folder as input" : "入力ファイルと同じフォルダ";
            CheckPlaceholder(output, selected && selected.scene.isLoaded ? sceneHint : fileHint);
            field.value = null;
            if (start.enabledInHierarchy) throw new Exception("Start requires an object");
            field.value = replacement;
            if (!start.enabledInHierarchy) throw new Exception("Cannot change conversion target");
            CheckPlaceholder(output, replacement.scene.isLoaded ? sceneHint : fileHint);
            CheckPlaceholder(options.Q<TextField>("resonite-path"), options.English ? "Auto-detect" : "自動検出");
            CheckPlaceholder(options.Q<TextField>("view-forward"), options.English ? "Auto" : "自動");
            CheckPlaceholder(options.Q<TextField>("view-up"), options.English ? "Auto" : "自動");
            CheckPlaceholder(options.Q<TextField>("near-clip"), "0.075");
            var prompt = options.Q<Toggle>("prompt-materials");
            var guidance = options.Q<Label>("material-guidance");
            prompt.value = true;
            if (guidance == null || guidance.style.display.value != DisplayStyle.Flex)
                throw new Exception("Material selection guidance is missing");
            prompt.value = false;
            if (guidance.style.display.value != DisplayStyle.None) throw new Exception("Unexpected material guidance");
            var timeout = options.Q<TextField>("import-timeout");
            foreach (string invalid in new[] { "", "0", "-1", "0.5", "4294968" })
            {
                timeout.value = invalid;
                if (start.enabledInHierarchy) throw new Exception("Invalid mesh timeout accepted: " + invalid);
            }
            timeout.value = "4294967";
            if (!start.enabledInHierarchy) throw new Exception("Valid timeout rejected");
            var offset = options.Q<TextField>("view-forward");
            offset.value = "NaN";
            if (start.enabledInHierarchy) throw new Exception("Non-finite offsets cannot be passed to ResoPon");
            var skip = options.Q<Toggle>("no-avatar");
            skip.value = true;
            if (!start.enabledInHierarchy || offset.enabledInHierarchy) throw new Exception("Ignored offsets cannot block model conversion");
            skip.value = false;
            if (start.enabledInHierarchy || !offset.enabledInHierarchy) throw new Exception("Resuming setup must validate offsets");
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

    private static void CheckPlaceholder(TextField field, string expected)
    {
        var hint = field.Q<Label>("placeholder");
        field.value = "";
        if (hint == null || hint.text != expected || hint.style.display.value != DisplayStyle.Flex ||
            hint.pickingMode != PickingMode.Ignore || field.value != "")
            throw new Exception($"Expected {field.name} hint '{expected}', got '{hint?.text}' ({hint?.style.display.value})");
        field.value = "0";
        if (hint.style.display.value != DisplayStyle.None || field.value != "0")
            throw new Exception("Placeholder obscures an explicit zero: " + field.name);
        field.value = "";
        if (hint.style.display.value != DisplayStyle.Flex) throw new Exception("Clearing must restore the placeholder");
    }
}
#endif
