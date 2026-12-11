#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

public sealed class ResoPonPrefabConverter : EditorWindow
{
    private const string Menu = "Assets/ResonitePackageへ変換";
    private const string ExePreference = "ResoPon.ConverterExecutable";
    private const string PlacementInitialized = "ResoPon.ConversionWindow.PlacementInitialized";

    private string prefabName;
    private string stage;
    private string outputFile;
    private string failure;
    private double started;
    private double finished;
    private Vector2 scroll;
    private Texture2D logo;

    private void OnEnable()
    {
        string scriptPath = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
        string folder = Path.GetDirectoryName(scriptPath);
        if (!string.IsNullOrEmpty(folder))
            logo = AssetDatabase.LoadAssetAtPath<Texture2D>(folder.Replace('\\', '/') + "/ResoPonLogo.png");
    }

    private void OnInspectorUpdate()
    {
        if (finished == 0) Repaint();
    }

    private void OnGUI()
    {
        GUILayout.Space(8);
        if (logo)
        {
            Rect header = GUILayoutUtility.GetRect(0, 44, GUILayout.ExpandWidth(true));
            GUI.DrawTexture(header, logo, ScaleMode.ScaleToFit, true, 0, EditorStyles.label.normal.textColor, 0, 0);
        }
        EditorGUILayout.LabelField(prefabName, EditorStyles.boldLabel);
        var elapsed = TimeSpan.FromSeconds((finished == 0 ? EditorApplication.timeSinceStartup : finished) - started);
        EditorGUILayout.LabelField("経過時間", $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}");
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (!string.IsNullOrEmpty(failure))
        {
            EditorGUILayout.HelpBox("変換に失敗しました", MessageType.Error);
            GUILayout.Label(failure, EditorStyles.wordWrappedLabel);
        }
        else if (!string.IsNullOrEmpty(outputFile))
        {
            EditorGUILayout.HelpBox("変換が完了しました", MessageType.Info);
            GUILayout.Label(outputFile, EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("クリップボードにコピー")) GUIUtility.systemCopyBuffer = outputFile;
            if (GUILayout.Button("エクスプローラーで表示")) EditorUtility.RevealInFinder(outputFile);
        }
        else
        {
            EditorGUILayout.HelpBox(stage ?? "変換を準備中…", MessageType.Info);
        }
        EditorGUILayout.EndScrollView();
    }

    [Serializable]
    private class Input
    {
        public int Version = 1;
        public string PrefabGuid;
        public List<Asset> Assets = new List<Asset>();
    }

    [Serializable]
    private class Asset
    {
        public string Guid, LogicalPath, DiskPath;
    }

    [MenuItem(Menu, true)]
    private static bool CanConvert()
    {
        var path = AssetDatabase.GetAssetPath(Selection.activeObject);
        return Selection.objects.Length == 1 && Selection.activeObject is GameObject
            && path.StartsWith("Assets/", StringComparison.Ordinal)
            && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
    }

    [MenuItem(Menu)]
    private static async void Convert()
    {
        string path = AssetDatabase.GetAssetPath(Selection.activeObject);
        string exe = EditorPrefs.GetString(ExePreference);
        bool chooseExecutable = !File.Exists(exe);
        if (chooseExecutable)
        {
            exe = EditorUtility.OpenFilePanel("ResoPon.exe を選択", "", "exe");
            if (string.IsNullOrEmpty(exe)) return;
        }

        string work = Path.GetFullPath(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        var window = CreateInstance<ResoPonPrefabConverter>();
        window.titleContent = new GUIContent("ResoPon 変換");
        window.prefabName = Path.GetFileName(path);
        window.started = EditorApplication.timeSinceStartup;
        window.stage = "Unity で Prefab と依存アセットを準備中…";
        window.minSize = new Vector2(360, 205);
        window.ShowUtility();
        // Unity restores utility windows itself. Replace the old top-left placement once.
        if (!EditorPrefs.GetBool(PlacementInitialized))
        {
            var size = new Vector2(600, 300);
            var center = EditorGUIUtility.GetMainWindowPosition().center;
            window.position = new Rect(center - size / 2, size);
            EditorPrefs.SetBool(PlacementInitialized, true);
        }
        EditorApplication.LockReloadAssemblies();
        try
        {
            await Task.Yield();
            Directory.CreateDirectory(work);
            string input = ExportInput(path, work);
            if (window) window.stage = "ResoPon を起動中…";
            string output = Path.GetDirectoryName(Path.GetFullPath(path));
            var start = new ProcessStartInfo(exe, $"\"{input}\" -o \"{output}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                RedirectStandardError = true,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            start.EnvironmentVariables["RESOPON_NOPAUSE"] = "1";
            using (var process = Process.Start(start))
            {
                Debug.Log($"ResoPon で変換中: {path}");
                IProgress<string> progress = new Progress<string>(line =>
                {
                    if (window && window.finished == 0) window.stage = line;
                });
                var errors = process.StandardError.ReadToEndAsync();
                string package = await Task.Run(() => ReadConversionOutput(process, progress));
                string error = await errors;
                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"ResoPon 終了コード {process.ExitCode}\n{error}");
                if (!File.Exists(package))
                    throw new IOException(("ResoPon の出力ファイルを確認できません。\n" + error).TrimEnd());
                if (chooseExecutable) EditorPrefs.SetString(ExePreference, exe);
                AssetDatabase.Refresh();
                if (window) window.outputFile = Path.GetFullPath(package);
                Debug.Log($"ResoPon 変換完了: {package}");
            }
        }
        catch (Exception error)
        {
            if (window) window.failure = error.Message;
            Debug.LogException(error);
        }
        finally
        {
            if (window)
            {
                window.finished = EditorApplication.timeSinceStartup;
                window.Repaint();
            }
            EditorApplication.UnlockReloadAssemblies();
            if (Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    private static string ReadConversionOutput(Process process, IProgress<string> progress)
    {
        string package = null;
        const string prefix = "RESOPON_OUTPUT:";
        while (process.StandardOutput.ReadLine() is string line)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal)) package = line.Substring(prefix.Length).Trim();
            else if (line.StartsWith("FrooxEngineをヘッドレスで起動", StringComparison.Ordinal))
                progress.Report("Resonite エンジンを起動中…");
            else if (line.StartsWith("=== 変換中:", StringComparison.Ordinal))
                progress.Report("Prefab を解析中…");
            else if (line == "FBXをインポート中..." || line.StartsWith("追加FBXをインポート中...", StringComparison.Ordinal)
                || line == "アセットの読み込みを待機中..." || line == "アバターをセットアップ中..."
                || line == "パッケージを書き出し中...") progress.Report(line);
        }
        process.WaitForExit();
        return package;
    }

    private static string ExportInput(string source, string work)
    {
        string folderGuid = AssetDatabase.CreateFolder("Assets", "ResoPonExport_" + Guid.NewGuid().ToString("N"));
        string folder = AssetDatabase.GUIDToAssetPath(folderGuid);
        if (string.IsNullOrEmpty(folder)) throw new IOException("一時Prefabのフォルダを作成できません。");
        try
        {
            string staged = folder + "/" + Path.GetFileName(source);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source);
                var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                PrefabUtility.SaveAsPrefabAsset(root, staged, out bool saved);
                if (!saved) throw new IOException($"変換用Prefabを保存できません: {source}");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }

            string snapshot = Path.Combine(work, "resolved.prefab");
            File.Copy(staged, snapshot);
            File.Copy(staged + ".meta", snapshot + ".meta");
            var input = new Input { PrefabGuid = AssetDatabase.AssetPathToGUID(staged) };
            foreach (string logical in AssetDatabase.GetDependencies(staged, true))
            {
                if (!logical.StartsWith("Assets/", StringComparison.Ordinal)
                    && !logical.StartsWith("Packages/", StringComparison.Ordinal)) continue;
                if (AssetDatabase.IsValidFolder(logical)) continue;
                input.Assets.Add(new Asset
                {
                    Guid = AssetDatabase.AssetPathToGUID(logical),
                    LogicalPath = logical == staged ? source : logical,
                    DiskPath = logical == staged ? snapshot : Path.GetFullPath(FileUtil.GetPhysicalPath(logical)),
                });
            }
            string manifest = Path.Combine(work, "avatar.resoponinput");
            File.WriteAllText(manifest, JsonUtility.ToJson(input));
            return manifest;
        }
        finally
        {
            AssetDatabase.DeleteAsset(folder);
        }
    }
}
#endif
