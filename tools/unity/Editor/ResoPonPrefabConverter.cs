#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

public sealed class ResoPonPrefabConverter : EditorWindow
{
    private const string Menu = "Assets/ResoPonで変換";
    private const string SceneMenu = "GameObject/ResoPonで変換";
    private const string ExePreference = "ResoPon.ConverterExecutable";
    private const string PlacementInitialized = "ResoPon.ConversionWindow.PlacementInitialized";

    [SerializeField] private GameObject target;
    private string targetName;
    private string stage;
    private string outputFile;
    private string failure;
    private string logFile;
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
        if (stage != null && finished == 0) Repaint();
    }

    private void CreateGUI()
    {
        var view = rootVisualElement;
        view.style.paddingTop = view.style.paddingBottom = 8;
        view.style.paddingLeft = view.style.paddingRight = 10;
        if (logo)
        {
            var image = new Image { image = logo, scaleMode = ScaleMode.ScaleToFit };
            image.style.height = 44;
            image.style.marginBottom = 8;
            image.tintColor = EditorGUIUtility.isProSkin ? Color.white : Color.black;
            view.Add(image);
        }
        var progress = new IMGUIContainer(DrawProgress) { style = { flexGrow = 1 } };
        view.Add(progress);
        if (stage != null) return;
        progress.style.display = DisplayStyle.None;

        var form = new VisualElement { style = { flexGrow = 1 } };
        view.Add(form);
        var field = new ObjectField("GameObject") { objectType = typeof(GameObject), allowSceneObjects = true, value = target };
        form.Add(field);
        var scrollView = new ScrollView();
        scrollView.style.flexBasis = 0;
        scrollView.style.flexGrow = 1;
        form.Add(scrollView);
        var options = new Foldout { text = "変換オプション", value = false };
        options.style.marginTop = 6;
        scrollView.Add(options);
        var choices = new List<string> { "ResoPon の設定", "有効", "無効" };
        var face = new PopupField<string>("フェイストラッキング", choices, 0);
        var menu = new PopupField<string>("表情メニュー", choices, 0);
        var scale = new PopupField<string>("原寸維持", choices, 0);
        options.Add(face);
        options.Add(menu);
        options.Add(scale);
        options.Add(new Label("数値は空欄で ResoPon の設定を使用します。"));
        var forward = new TextField("視点の前後 (m)");
        var up = new TextField("視点の上下 (m)");
        var near = new TextField("Near Clip (m)") { tooltip = "0 で無効" };
        options.Add(forward);
        options.Add(up);
        options.Add(near);

        var warning = new HelpBox("", HelpBoxMessageType.Warning);
        form.Add(warning);
        var start = new Button { text = "変換開始", name = "start-conversion" };
        start.style.height = 30;
        start.style.marginTop = 6;
        form.Add(start);

        bool Validate(out string arguments)
        {
            string message = null;
            var args = new List<string>();
            if (!IsSceneObject(target) && !IsPrefab(target))
                message = "シーンの GameObject または Assets 内の Prefab を指定してください。";
            if (face.index != 0) args.Add(face.index == 1 ? "--face-tracking" : "--no-face-tracking");
            if (menu.index != 0) args.Add(menu.index == 1 ? "--expression-menu" : "--no-expression-menu");
            if (scale.index != 0) args.Add(scale.index == 1 ? "--default-user-scale" : "--no-default-user-scale");
            AddNumber(forward, "--view-forward");
            AddNumber(up, "--view-up");
            AddNumber(near, "--near-clip");
            arguments = string.Join(" ", args);
            warning.text = message ?? "";
            warning.style.display = message == null ? DisplayStyle.None : DisplayStyle.Flex;
            start.SetEnabled(message == null);
            return message == null;

            void AddNumber(TextField input, string flag)
            {
                if (message != null || string.IsNullOrWhiteSpace(input.value)) return;
                if (!float.TryParse(input.value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    || float.IsNaN(value) || float.IsInfinity(value))
                {
                    message = input.label + " に数値を入力してください。小数点には . を使います。";
                    return;
                }
                args.Add(flag);
                args.Add(value.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        field.RegisterValueChangedCallback(e =>
        {
            target = e.newValue as GameObject;
            Validate(out _);
        });
        options.RegisterCallback<ChangeEvent<string>>(e => Validate(out _));
        start.clicked += () =>
        {
            if (stage != null || !Validate(out string arguments)) return;
            string exe = EditorPrefs.GetString(ExePreference);
            bool chooseExecutable = !File.Exists(exe);
            if (chooseExecutable)
            {
                exe = EditorUtility.OpenFilePanel("ResoPon.exe を選択", "", "exe");
                if (string.IsNullOrEmpty(exe)) return;
            }
            form.RemoveFromHierarchy();
            progress.style.display = DisplayStyle.Flex;
            StartConversion(exe, chooseExecutable, arguments);
        };
        Validate(out _);
    }

    private void DrawProgress()
    {
        EditorGUILayout.LabelField(targetName, EditorStyles.boldLabel);
        var elapsed = TimeSpan.FromSeconds((finished == 0 ? EditorApplication.timeSinceStartup : finished) - started);
        EditorGUILayout.LabelField("経過時間", $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}");
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (!string.IsNullOrEmpty(failure))
        {
            EditorGUILayout.HelpBox("変換に失敗しました", MessageType.Error);
            GUILayout.Label(failure, EditorStyles.wordWrappedLabel);
            if (File.Exists(logFile) && GUILayout.Button("ログを開く")) EditorUtility.OpenWithDefaultApp(logFile);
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
    private static bool CanConvert() => Selection.objects.Length == 1 && IsPrefab(Selection.activeObject as GameObject);

    private static bool IsPrefab(GameObject obj)
    {
        if (!obj || !AssetDatabase.IsMainAsset(obj)) return false;
        var path = AssetDatabase.GetAssetPath(obj);
        return path.StartsWith("Assets/", StringComparison.Ordinal)
            && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSceneObject(GameObject obj) => obj && obj.scene.isLoaded && !EditorUtility.IsPersistent(obj);

    [MenuItem(Menu)]
    private static void Convert() => Open(Selection.activeObject as GameObject);

    [MenuItem(SceneMenu, true)]
    private static bool CanConvertScene(MenuCommand command)
    {
        var root = command.context as GameObject ?? Selection.activeGameObject;
        return Selection.gameObjects.Length == 1 && IsSceneObject(root);
    }

    [MenuItem(SceneMenu, false, 49)]
    private static void ConvertScene(MenuCommand command) => Open(command.context as GameObject ?? Selection.activeGameObject);

    private static void Open(GameObject selected)
    {
        var window = CreateInstance<ResoPonPrefabConverter>();
        window.titleContent = new GUIContent("ResoPon 変換");
        window.target = selected;
        window.minSize = new Vector2(380, 250);
        window.ShowUtility();
        // Unity restores utility windows itself. Replace the old top-left placement once.
        if (!EditorPrefs.GetBool(PlacementInitialized))
        {
            var size = new Vector2(600, 300);
            var center = EditorGUIUtility.GetMainWindowPosition().center;
            window.position = new Rect(center - size / 2, size);
            EditorPrefs.SetBool(PlacementInitialized, true);
        }
    }

    private async void StartConversion(string exe, bool chooseExecutable, string arguments)
    {
        bool fromScene = IsSceneObject(target);
        GameObject sceneRoot = fromScene ? target : null;
        string path = fromScene ? target.name : AssetDatabase.GetAssetPath(target);
        string work = Path.GetFullPath(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        var window = this;
        targetName = fromScene ? path : Path.GetFileName(path);
        started = EditorApplication.timeSinceStartup;
        stage = fromScene ? "Unity で GameObject と依存アセットを取得中…" : "Unity で Prefab と依存アセットを準備中…";
        EditorApplication.LockReloadAssemblies();
        try
        {
            await Task.Yield();
            Directory.CreateDirectory(work);
            if (ResoPonAvatarExporter.HasNdmf)
            {
                if (window) window.stage = "NDMF Manual Bake を実行中…";
                await Task.Yield();
            }
            if (fromScene && !sceneRoot)
                throw new InvalidOperationException("変換対象の GameObject が見つかりません。");
            string input = Path.Combine(work, "avatar.json");
            using (var exporter = new ResoPonAvatarExporter(work))
            {
                var avatar = exporter.Export(path, sceneRoot);
                File.WriteAllText(input, JsonUtility.ToJson(avatar, prettyPrint: true));
            }
            if (window) window.stage = "ResoPon を起動中…";
            string output = fromScene ? Path.GetFullPath("ResoPon") : Path.GetDirectoryName(Path.GetFullPath(path));
            var start = new ProcessStartInfo(exe, $"--use-settings \"{input}\" -o \"{output}\" {arguments}")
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
                var progress = new Progress<ConversionStage>(step =>
                {
                    if (window && window.finished == 0) window.stage = step switch
                    {
                        ConversionStage.InitializingEngine => "Resonite を起動中…",
                        ConversionStage.LoadingAvatar => "アバターを解析中…",
                        ConversionStage.LoadingMeshes => "メッシュを読み込み中…",
                        ConversionStage.BuildingRig => "リグを設定中…",
                        ConversionStage.ConvertingMaterials => "マテリアルを変換中…",
                        ConversionStage.BuildingPhysics => "揺れものを設定中…",
                        ConversionStage.BuildingExpressions => "表情を設定中…",
                        ConversionStage.ExportingPackage => "パッケージを書き出し中…",
                        _ => window.stage
                    };
                });
                var errors = process.StandardError.ReadToEndAsync();
                var (package, log) = await Task.Run(() => ReadConversionOutput(process, progress));
                if (window) window.logFile = log;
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

    private static (string package, string log) ReadConversionOutput(Process process, IProgress<ConversionStage> progress)
    {
        string package = null;
        string log = null;
        while (process.StandardOutput.ReadLine() is string line)
        {
            if (ConversionMessage.TryReadStage(line, out var step)) progress.Report(step);
            else if (line.StartsWith(ConversionMessage.OutputPrefix, StringComparison.Ordinal))
                package = line.Substring(ConversionMessage.OutputPrefix.Length);
            else if (line.StartsWith(ConversionMessage.LogPrefix, StringComparison.Ordinal))
                log = line.Substring(ConversionMessage.LogPrefix.Length);
        }
        process.WaitForExit();
        return (package, log);
    }
}
#endif
