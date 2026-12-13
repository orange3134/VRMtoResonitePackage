#if UNITY_EDITOR_WIN
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

public sealed class ResoPonPrefabConverter : EditorWindow
{
    private const string Menu = "Assets/ResonitePackageへ変換";
    private const string SceneMenu = "GameObject/ResonitePackageへ変換";
    private const string ExePreference = "ResoPon.ConverterExecutable";
    private const string PlacementInitialized = "ResoPon.ConversionWindow.PlacementInitialized";

    private string targetName;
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
        EditorGUILayout.LabelField(targetName, EditorStyles.boldLabel);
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

    [MenuItem(Menu, true)]
    private static bool CanConvert()
    {
        var path = AssetDatabase.GetAssetPath(Selection.activeObject);
        return Selection.objects.Length == 1 && Selection.activeObject is GameObject
            && path.StartsWith("Assets/", StringComparison.Ordinal)
            && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
    }

    [MenuItem(Menu)]
    private static void Convert() => StartConversion(AssetDatabase.GetAssetPath(Selection.activeObject), null);

    [MenuItem(SceneMenu, true)]
    private static bool CanConvertScene(MenuCommand command)
    {
        var root = command.context as GameObject ?? Selection.activeGameObject;
        return Selection.gameObjects.Length == 1 && root && root.scene.isLoaded && !EditorUtility.IsPersistent(root);
    }

    [MenuItem(SceneMenu, false, 49)]
    private static void ConvertScene(MenuCommand command)
    {
        var root = command.context as GameObject ?? Selection.activeGameObject;
        StartConversion(root.name, root);
    }

    private static async void StartConversion(string path, GameObject sceneRoot)
    {
        bool fromScene = sceneRoot;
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
        window.targetName = fromScene ? path : Path.GetFileName(path);
        window.started = EditorApplication.timeSinceStartup;
        window.stage = fromScene ? "Unity で GameObject と依存アセットを取得中…" : "Unity で Prefab と依存アセットを準備中…";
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
            using var exporter = new ResoPonAvatarExporter();
            if (ResoPonAvatarExporter.HasNdmf)
            {
                if (window) window.stage = "NDMF Manual Bake を実行中…";
                await Task.Yield();
            }
            if (fromScene && !sceneRoot)
                throw new InvalidOperationException("変換対象の GameObject が見つかりません。");
            var avatar = exporter.Export(path, sceneRoot);
            string input = Path.Combine(work, "avatar.json");
            File.WriteAllText(input, JsonUtility.ToJson(avatar, prettyPrint: true));
            if (window) window.stage = "ResoPon を起動中…";
            string output = fromScene ? Path.GetFullPath("ResoPon") : Path.GetDirectoryName(Path.GetFullPath(path));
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
                string package = await Task.Run(() => ReadConversionOutput(process, progress, fromScene));
                string error = await errors;
                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"ResoPon 終了コード {process.ExitCode}\n{error}");
                if (!File.Exists(package))
                    throw new IOException(("ResoPon の出力ファイルを確認できません。\n" + error).TrimEnd());
                if (chooseExecutable) EditorPrefs.SetString(ExePreference, exe);
                if (!fromScene) AssetDatabase.Refresh();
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

    private static string ReadConversionOutput(Process process, IProgress<string> progress, bool fromScene)
    {
        string package = null;
        const string prefix = "RESOPON_OUTPUT:";
        while (process.StandardOutput.ReadLine() is string line)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal)) package = line.Substring(prefix.Length).Trim();
            else if (line.StartsWith("FrooxEngineをヘッドレスで起動", StringComparison.Ordinal))
                progress.Report("Resonite エンジンを起動中…");
            else if (line.StartsWith("=== 変換中:", StringComparison.Ordinal))
                progress.Report(fromScene ? "GameObject を解析中…" : "Prefab を解析中…");
            else if (line == "FBXをインポート中..." || line.StartsWith("追加FBXをインポート中...", StringComparison.Ordinal)
                || line == "アセットの読み込みを待機中..." || line == "アバターをセットアップ中..."
                || line == "パッケージを書き出し中...") progress.Report(line);
        }
        process.WaitForExit();
        return package;
    }
}
#endif
