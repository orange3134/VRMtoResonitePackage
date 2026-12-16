#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using System.Xml;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

public sealed class ResoPonPrefabConverter : EditorWindow
{
    private const string Menu = "Assets/ResoPon";
    private const string SceneMenu = "GameObject/ResoPon";
    private const string PackageExe = "Packages/jp.pipipigiken.resopon/Tools~/ResoPon.exe";
    private const string ManualExe = "UserSettings/ResoPon/ResoPon.exe";
    private const string PlacementInitialized = "ResoPon.ConversionWindow.PlacementInitialized";

    [SerializeField] private GameObject target;
    private ObjectField targetField;
    private string targetName;
    private string stage;
    private string outputFile;
    private string failure;
    private string logFile;
    private string workingDirectory;
    private string settingsWarning;
    private bool setupSkipped;
    private double started;
    private double finished;
    private bool IsConverting => started != 0 && finished == 0;
    private Vector2 scroll;
    private Texture2D logo;
    private bool english;
    internal string ExecutablePath { get; private set; }
    internal string SettingsPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ResoPon", "settings.json");

    private string Local(string ja, string en) => english ? en : ja;

    private void OnEnable()
    {
        titleContent = new GUIContent("ResoPon");
        minSize = new Vector2(380, 250);
        string scriptPath = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
        string relativeExe = scriptPath.StartsWith("Assets/", StringComparison.Ordinal) ? ManualExe : PackageExe;
        ExecutablePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", relativeExe));
        string folder = Path.GetDirectoryName(scriptPath);
        if (!string.IsNullOrEmpty(folder))
            logo = AssetDatabase.LoadAssetAtPath<Texture2D>(folder.Replace('\\', '/') + "/ResoPonLogo.png");
    }

    private void OnInspectorUpdate()
    {
        if (IsConverting) Repaint();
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
        if (started != 0)
        {
            if (finished != 0) AddBackButton();
            return;
        }
        progress.style.display = DisplayStyle.None;

        var form = new VisualElement { style = { flexGrow = 1 } };
        view.Add(form);
        targetField = new ObjectField("GameObject") { objectType = typeof(GameObject), allowSceneObjects = true, value = target };
        var options = new ResoPonConversionOptions(SettingsPath);
        var language = new DropdownField(new List<string> { "日本語", "English" }, options.English ? 1 : 0)
        {
            name = "language",
            tooltip = "言語 / Language",
            style = { width = 96 }
        };
        var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
        targetField.style.flexGrow = 1;
        targetField.style.flexBasis = 0;
        targetField.labelElement.style.minWidth = 78;
        row.Add(targetField);
        row.Add(language);
        form.Add(row);
        var scrollView = new ScrollView();
        scrollView.style.flexBasis = 0;
        scrollView.style.flexGrow = 1;
        form.Add(scrollView);
        options.SetSceneTarget(IsSceneObject(target));
        options.style.marginTop = 6;
        scrollView.Add(options);

        var warning = new HelpBox("", HelpBoxMessageType.Warning) { name = "validation-warning" };
        form.Add(warning);
        var start = new Button { name = "start-conversion" };
        start.style.height = 30;
        start.style.marginTop = 6;
        form.Add(start);

        bool Validate(out List<string> arguments)
        {
            options.TryGetArguments(out arguments, out string message);
            if (!IsSceneObject(target) && !IsPrefab(target))
                message = Local("シーンの GameObject または Assets 内の Prefab を指定してください。", "Select a scene GameObject or a Prefab in Assets.");
            warning.text = message ?? "";
            warning.style.display = message == null ? DisplayStyle.None : DisplayStyle.Flex;
            start.SetEnabled(message == null);
            return message == null;
        }

        void ApplyLanguage()
        {
            english = options.English;
            start.text = Local("変換開始", "Start Conversion");
            Validate(out _);
        }
        language.RegisterValueChangedCallback(e =>
        {
            bool saved = options.ChangeLanguage(e.newValue == "English", out var error);
            ApplyLanguage();
            if (!saved) EditorUtility.DisplayDialog("ResoPon", error, "OK");
        });
        targetField.RegisterValueChangedCallback(e =>
        {
            target = e.newValue as GameObject;
            options.SetSceneTarget(IsSceneObject(target));
            Validate(out _);
        });
        options.RegisterCallback<ChangeEvent<string>>(e => Validate(out _));
        options.RegisterCallback<ChangeEvent<bool>>(e => Validate(out _));
        start.clicked += () =>
        {
            if (IsConverting || !Validate(out var arguments)) return;
            if (!File.Exists(ExecutablePath))
            {
                EditorUtility.DisplayDialog("ResoPon", Local(
                    "ResoPon.exe が見つかりません。拡張を再インストールしてください。",
                    "ResoPon.exe was not found. Reinstall the extension.") + "\n" + ExecutablePath, "OK");
                return;
            }
            if (!options.TrySave(out settingsWarning)) Debug.LogWarning(settingsWarning);
            form.RemoveFromHierarchy();
            targetField = null;
            progress.style.display = DisplayStyle.Flex;
            StartConversion(arguments, options.OutputDirectory, options.KeepWorkingFiles);
        };
        ApplyLanguage();
    }

    private void AddBackButton()
    {
        rootVisualElement.Add(new Button(ReturnToForm)
        {
            name = "back-to-form",
            text = Local("変換設定に戻る", "Back to conversion settings"),
            style = { height = 30, marginTop = 6 }
        });
    }

    private void ReturnToForm()
    {
        stage = outputFile = failure = logFile = workingDirectory = settingsWarning = null;
        setupSkipped = false;
        started = finished = 0;
        scroll = Vector2.zero;
        rootVisualElement.Clear();
        CreateGUI();
    }

    private void DrawProgress()
    {
        EditorGUILayout.LabelField(targetName, EditorStyles.boldLabel);
        var elapsed = TimeSpan.FromSeconds((finished == 0 ? EditorApplication.timeSinceStartup : finished) - started);
        EditorGUILayout.LabelField(Local("経過時間", "Elapsed time"), $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}");
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (!string.IsNullOrEmpty(settingsWarning))
            EditorGUILayout.HelpBox(settingsWarning, MessageType.Warning);
        if (!string.IsNullOrEmpty(failure))
        {
            EditorGUILayout.HelpBox(Local("変換に失敗しました", "Conversion failed"), MessageType.Error);
            GUILayout.Label(failure, EditorStyles.wordWrappedLabel);
            if (File.Exists(logFile) && GUILayout.Button(Local("ログを開く", "Open log"))) EditorUtility.OpenWithDefaultApp(logFile);
        }
        else if (!string.IsNullOrEmpty(outputFile))
        {
            if (setupSkipped)
                EditorGUILayout.HelpBox(Local(
                    "必須のヒューマノイドボーンが不足しています。アバターのセットアップと保護を省略してパッケージを保存しました。",
                    "Required humanoid bones are missing. The package was saved without avatar setup or protection."), MessageType.Warning);
            else
                EditorGUILayout.HelpBox(Local("変換が完了しました", "Conversion complete"), MessageType.Info);
            GUILayout.Label(outputFile, EditorStyles.wordWrappedLabel);
            if (GUILayout.Button(Local("クリップボードにコピー", "Copy path to clipboard"))) GUIUtility.systemCopyBuffer = outputFile;
            if (GUILayout.Button(Local("エクスプローラーで表示", "Show in Explorer"))) EditorUtility.RevealInFinder(outputFile);
        }
        else
        {
            EditorGUILayout.HelpBox(stage ?? Local("変換を準備中…", "Preparing conversion…"), MessageType.Info);
        }
        if (finished != 0 && Directory.Exists(workingDirectory) && GUILayout.Button(Local("Unity 作業フォルダを開く", "Open Unity working folder")))
            EditorUtility.OpenWithDefaultApp(workingDirectory);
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

    [MenuItem("Tools/ResoPon")]
    private static void OpenFromTools()
    {
        var selected = Selection.objects.Length == 1 ? Selection.activeGameObject : null;
        Open(IsSceneObject(selected) || IsPrefab(selected) ? selected : null);
    }

    private static void Open(GameObject selected)
    {
        var window = GetWindow<ResoPonPrefabConverter>();
        if (!window.docked && !EditorPrefs.GetBool(PlacementInitialized))
        {
            var size = new Vector2(600, 300);
            var center = EditorGUIUtility.GetMainWindowPosition().center;
            window.position = new Rect(center - size / 2, size);
            EditorPrefs.SetBool(PlacementInitialized, true);
        }
        if (!selected || window.IsConverting) return;
        window.target = selected;
        if (window.finished != 0) window.ReturnToForm();
        else if (window.targetField != null) window.targetField.value = selected;
    }

    internal ProcessStartInfo CreateConverterStartInfo(string input, string output, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(ExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            RedirectStandardError = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        start.ArgumentList.Add(input);
        start.ArgumentList.Add("-o");
        start.ArgumentList.Add(output);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.EnvironmentVariables["RESOPON_NOPAUSE"] = "1";
        start.EnvironmentVariables[ConversionMessage.UnityLogDirectoryVariable] =
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings/ResoPon/Logs"));
        return start;
    }

    private async void StartConversion(List<string> arguments,
        string output, bool keepWorkingFiles)
    {
        bool fromScene = IsSceneObject(target);
        GameObject sceneRoot = fromScene ? target : null;
        string path = fromScene ? target.name : AssetDatabase.GetAssetPath(target);
        string work = Path.GetFullPath(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        var window = this;
        targetName = fromScene ? path : Path.GetFileName(path);
        started = EditorApplication.timeSinceStartup;
        stage = fromScene
            ? Local("Unity で GameObject と依存アセットを取得中…", "Reading GameObject and dependencies in Unity…")
            : Local("Unity で Prefab と依存アセットを準備中…", "Preparing Prefab and dependencies in Unity…");
        EditorApplication.LockReloadAssemblies();
        try
        {
            await Task.Yield();
            Directory.CreateDirectory(work);
            if (ResoPonAvatarExporter.HasNdmf)
            {
                if (window) window.stage = Local("NDMF Manual Bake を実行中…", "Running NDMF Manual Bake…");
                await Task.Yield();
            }
            if (fromScene && !sceneRoot)
                throw new InvalidOperationException(Local("変換対象の GameObject が見つかりません。", "The selected GameObject is no longer available."));
            string input = Path.Combine(work, "avatar.json");
            using (var exporter = new ResoPonAvatarExporter(work, english))
            {
                var avatar = exporter.Export(path, sceneRoot);
                File.WriteAllText(input, JsonUtility.ToJson(avatar, prettyPrint: true));
            }
            bool prompt = arguments.Contains("--prompt-editor-materials");
            if (window) window.stage = prompt
                ? Local("ResoPon で半透明マテリアルを確認中…", "Checking transparent materials in ResoPon…")
                : Local("ResoPon を起動中…", "Starting ResoPon…");
            output ??= fromScene ? Path.GetFullPath("ResoPon") : Path.GetDirectoryName(Path.GetFullPath(path));
            using (var process = Process.Start(CreateConverterStartInfo(input, output, arguments)))
            {
                Debug.Log(Local($"ResoPon で変換中: {path}", $"Converting in ResoPon: {path}"));
                var progress = new Progress<ConversionStage>(step =>
                {
                    if (window && window.IsConverting) window.stage = step switch
                    {
                        ConversionStage.InitializingEngine => Local("Resonite を起動中…", "Starting Resonite…"),
                        ConversionStage.LoadingAvatar => Local("アバターを解析中…", "Reading avatar…"),
                        ConversionStage.LoadingMeshes => Local("メッシュを読み込み中…", "Loading meshes…"),
                        ConversionStage.BuildingRig => Local("リグを設定中…", "Setting up rig…"),
                        ConversionStage.ConvertingMaterials => Local("マテリアルを変換中…", "Converting materials…"),
                        ConversionStage.BuildingPhysics => Local("揺れものを設定中…", "Setting up physics…"),
                        ConversionStage.BuildingExpressions => Local("表情を設定中…", "Setting up expressions…"),
                        ConversionStage.ExportingPackage => Local("パッケージを書き出し中…", "Saving package…"),
                        _ => window.stage
                    };
                });
                var errors = process.StandardError.ReadToEndAsync();
                var (package, log, skipped) = await Task.Run(() => ReadConversionOutput(process, progress));
                if (window) window.setupSkipped = skipped;
                if (window) window.logFile = log;
                string error = await errors;
                if (prompt && process.ExitCode == 4)
                {
                    if (window) window.stage = Local("変換をキャンセルしました", "Conversion canceled");
                    return;
                }
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(Local($"ResoPon 終了コード {process.ExitCode}",
                        $"ResoPon exited with code {process.ExitCode}") + "\n" + error);
                if (!File.Exists(package))
                    throw new IOException((Local("ResoPon の出力ファイルを確認できません。\n", "Could not find the ResoPon output file.\n") + error).TrimEnd());
                if (Path.GetFullPath(package).StartsWith(Path.GetFullPath(Application.dataPath) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) AssetDatabase.Refresh();
                if (window) window.outputFile = Path.GetFullPath(package);
                Debug.Log(Local($"ResoPon 変換完了: {package}", $"ResoPon conversion complete: {package}"));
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
                window.AddBackButton();
                window.Repaint();
            }
            EditorApplication.UnlockReloadAssemblies();
            if (Directory.Exists(work))
            {
                if (keepWorkingFiles)
                {
                    if (window) window.workingDirectory = work;
                    Debug.Log(Local($"ResoPon Unity 作業フォルダ: {work}", $"ResoPon Unity working folder: {work}"));
                }
                else Directory.Delete(work, true);
            }
        }
    }

    private static (string package, string log, bool skipped) ReadConversionOutput(Process process, IProgress<ConversionStage> progress)
    {
        string package = null;
        string log = null;
        bool skipped = false;
        while (process.StandardOutput.ReadLine() is string line)
        {
            if (ConversionMessage.TryReadStage(line, out var step)) progress.Report(step);
            else if (line == ConversionMessage.SetupSkipped) skipped = true;
            else if (line.StartsWith(ConversionMessage.OutputPrefix, StringComparison.Ordinal))
                package = line.Substring(ConversionMessage.OutputPrefix.Length);
            else if (line.StartsWith(ConversionMessage.LogPrefix, StringComparison.Ordinal))
                log = line.Substring(ConversionMessage.LogPrefix.Length);
        }
        process.WaitForExit();
        return (package, log, skipped);
    }
}

internal sealed class ResoPonConversionOptions : Foldout
{
    [DataContract]
    private sealed class SavedSettings
    {
        [DataMember] public string Language { get; set; }
        [DataMember] public string OutputDirectory { get; set; }
        [DataMember] public string ResonitePath { get; set; }
        [DataMember] public bool KeepWorkingFiles { get; set; }
        [DataMember] public bool PromptMtoonTransparentBlendMode { get; set; }
        [DataMember] public bool FaceTracking { get; set; }
        [DataMember] public bool NoExpressionMenu { get; set; }
        [DataMember] public bool DefaultUserScale { get; set; }
        [DataMember] public float? ViewForward { get; set; }
        [DataMember] public float? ViewUp { get; set; }
        [DataMember] public float? NearClip { get; set; }
        [DataMember] public int ImportTimeoutSeconds { get; set; }
    }

    internal bool English { get; private set; }
    private string Local(string ja, string en) => English ? en : ja;
    internal string OutputDirectory => settings.OutputDirectory;
    internal bool KeepWorkingFiles => settings.KeepWorkingFiles;

    private readonly TextField output = new TextField { name = "output-directory" };
    private readonly Label outputHint;
    private readonly Label resoniteHint, forwardHint, upHint;
    private readonly Label guidance, saveHint;
    private readonly HelpBox skipWarning;
    private readonly List<Button> browseButtons = new();
    private bool sceneTarget;
    private readonly TextField resonite = new TextField { name = "resonite-path" };
    private readonly Toggle prompt = new Toggle { name = "prompt-materials" };
    private readonly Toggle keep = new Toggle { name = "keep-working-files" };
    private readonly Toggle noAvatar = new Toggle { name = "no-avatar" };
    private readonly TextField timeout = new TextField { name = "import-timeout" };
    private readonly Toggle face = new Toggle { name = "face-tracking" };
    private readonly Toggle menu = new Toggle { name = "expression-menu" };
    private readonly Toggle scale = new Toggle { name = "default-user-scale" };
    private readonly Toggle noProtection = new Toggle { name = "no-protection" };
    private readonly TextField forward = new TextField { name = "view-forward" };
    private readonly TextField up = new TextField { name = "view-up" };
    private readonly TextField near = new TextField("Near Clip (m)") { name = "near-clip" };
    private readonly SavedSettings settings;
    private readonly string settingsPath;

    internal ResoPonConversionOptions(string path)
    {
        value = false;
        settingsPath = path;
        English = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ja";
        settings = Load(path);
        if (!string.IsNullOrWhiteSpace(settings.Language))
            English = !string.Equals(settings.Language.Trim().Split('-', '_')[0], "ja", StringComparison.OrdinalIgnoreCase);
        output.value = settings.OutputDirectory ?? "";
        resonite.value = settings.ResonitePath ?? "";
        prompt.value = settings.PromptMtoonTransparentBlendMode;
        keep.value = settings.KeepWorkingFiles;
        timeout.value = settings.ImportTimeoutSeconds is > 0 and <= 4294967
            ? settings.ImportTimeoutSeconds.ToString(CultureInfo.InvariantCulture) : "300";
        face.value = settings.FaceTracking;
        menu.value = !settings.NoExpressionMenu;
        scale.value = settings.DefaultUserScale;
        forward.value = settings.ViewForward?.ToString("R", CultureInfo.InvariantCulture) ?? "";
        up.value = settings.ViewUp?.ToString("R", CultureInfo.InvariantCulture) ?? "";
        near.value = (settings.NearClip ?? 0.075f).ToString("R", CultureInfo.InvariantCulture);
        outputHint = AddPlaceholder(output, "");
        resoniteHint = AddPlaceholder(resonite, "");
        forwardHint = AddPlaceholder(forward, "");
        upHint = AddPlaceholder(up, "");
        AddPlaceholder(near, "0.075");
        AddFolder(output);
        AddFolder(resonite);
        Add(prompt);
        guidance = new Label
        {
            name = "material-guidance",
            style = { whiteSpace = WhiteSpace.Normal, display = prompt.value ? DisplayStyle.Flex : DisplayStyle.None }
        };
        Add(guidance);
        prompt.RegisterValueChangedCallback(e => guidance.style.display = e.newValue ? DisplayStyle.Flex : DisplayStyle.None);
        Add(keep);
        Add(timeout);
        Add(noAvatar);
        skipWarning = new HelpBox("", HelpBoxMessageType.Warning);
        skipWarning.style.display = DisplayStyle.None;
        Add(skipWarning);
        var avatar = new VisualElement();
        Add(avatar);
        avatar.Add(face);
        avatar.Add(menu);
        avatar.Add(scale);
        avatar.Add(noProtection);
        avatar.Add(forward);
        avatar.Add(up);
        avatar.Add(near);
        noAvatar.RegisterValueChangedCallback(e =>
        {
            avatar.SetEnabled(!e.newValue);
            skipWarning.style.display = e.newValue ? DisplayStyle.Flex : DisplayStyle.None;
        });
        saveHint = new Label { style = { whiteSpace = WhiteSpace.Normal } };
        Add(saveHint);
        ApplyLanguage();
    }

    internal bool ChangeLanguage(bool english, out string error)
    {
        English = english;
        ApplyLanguage();
        return WriteSettings(languageOnly: true, out error);
    }

    private void ApplyLanguage()
    {
        text = Local("変換オプション", "Conversion Options");
        output.label = Local("出力先", "Output folder");
        resonite.label = Local("Resonite フォルダ", "Resonite folder");
        prompt.label = Local("半透明マテリアルの変換先を手動で選ぶ", "Choose how to convert transparent materials");
        keep.label = Local("作業ファイルを残す", "Keep working files");
        noAvatar.label = Local("アバターセットアップを省略", "Skip avatar setup");
        timeout.label = Local("読み込みタイムアウト (秒)", "Import timeout (seconds)");
        face.label = Local("フェイストラッキング", "Face tracking");
        menu.label = Local("表情メニュー", "Expression menu");
        scale.label = Local("原寸維持", "Keep original scale");
        noProtection.label = Local("アバター保護を無効化", "Disable avatar protection");
        forward.label = Local("視点の前後 (m)", "View offset, forward (m)");
        up.label = Local("視点の上下 (m)", "View offset, up (m)");
        near.tooltip = Local("0 で無効", "Set to 0 to disable");
        resoniteHint.text = Local("自動検出", "Auto-detect");
        forwardHint.text = upHint.text = Local("自動", "Auto");
        foreach (var button in browseButtons) button.text = Local("参照…", "Browse…");
        guidance.text = Local("変換開始後、対象の材質があれば ResoPon の別画面で材質ごとに Alpha または Cutout を選べます。",
            "After conversion starts, ResoPon opens a separate window to choose Alpha or Cutout for each eligible material.");
        skipWarning.text = Local("セットアップを省略するとアバター保護や表情も付きません。",
            "Skipping setup also skips avatar protection and expressions.");
        saveHint.text = Local("変換開始時に設定を保存します。保護の無効化とセットアップの省略は今回限りです。",
            "Options are saved when conversion starts. Disabling protection and skipping setup apply only to this conversion.");
        SetSceneTarget(sceneTarget);
    }

    internal void SetSceneTarget(bool fromScene)
    {
        sceneTarget = fromScene;
        outputHint.text = fromScene ? Local("プロジェクト直下の ResoPon", "Project root/ResoPon")
            : Local("入力ファイルと同じフォルダ", "Same folder as input");
    }

    private static Label AddPlaceholder(TextField field, string text)
    {
        var hint = new Label(text)
        {
            name = "placeholder",
            pickingMode = PickingMode.Ignore,
            style =
            {
                position = Position.Absolute, left = 2, right = 0, top = 0, bottom = 0,
                unityTextAlign = TextAnchor.MiddleLeft, opacity = 0.6f, overflow = Overflow.Hidden
            }
        };
        field.Q(className: TextField.inputUssClassName).Add(hint);
        void UpdateHint() => hint.style.display = string.IsNullOrEmpty(field.value) ? DisplayStyle.Flex : DisplayStyle.None;
        UpdateHint();
        field.RegisterValueChangedCallback(_ => UpdateHint());
        return hint;
    }

    private void AddFolder(TextField field)
    {
        var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
        field.labelElement.style.minWidth = 116;
        field.style.flexGrow = 1;
        field.style.flexBasis = 0;
        row.Add(field);
        var browse = new Button(() =>
        {
            string path = EditorUtility.OpenFolderPanel(field.label, field.value, "");
            if (!string.IsNullOrEmpty(path)) field.value = path;
        }) { text = Local("参照…", "Browse…") };
        browseButtons.Add(browse);
        row.Add(browse);
        Add(row);
    }

    private SavedSettings Load(string path)
    {
        if (!File.Exists(path)) return new SavedSettings();
        try
        {
            using var stream = File.OpenRead(path);
            var serializer = new DataContractJsonSerializer(typeof(SavedSettings));
            return (SavedSettings)serializer.ReadObject(stream) ?? new SavedSettings();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SerializationException)
        {
            Debug.LogWarning(Local("ResoPon の設定を読み込めないため、初期値を使います。", "Could not read ResoPon settings. Using defaults. ") + e.Message);
            return new SavedSettings();
        }
    }

    internal bool TrySave(out string error)
    {
        return TryReadForm(out error) && WriteSettings(languageOnly: false, out error);
    }

    private bool WriteSettings(bool languageOnly, out string error)
    {
        error = null;
        try
        {
            bool exists = File.Exists(settingsPath);
            var json = new XmlDocument { PreserveWhitespace = true };
            if (exists)
            {
                using var stream = File.OpenRead(settingsPath);
                using var reader = JsonReaderWriterFactory.CreateJsonReader(stream, XmlDictionaryReaderQuotas.Max);
                json.Load(reader);
                if (json.DocumentElement?.GetAttribute("type") != "object")
                    throw new SerializationException(Local("設定の形式が不正です。", "Invalid settings format."));
            }
            else
            {
                var root = json.CreateElement("root");
                root.SetAttribute("type", "object");
                json.AppendChild(root);
            }
            var data = json.DocumentElement;
            void Set(string key, object value)
            {
                var element = json.CreateElement(key);
                element.SetAttribute("type", value switch
                {
                    null => "null", bool => "boolean", string => "string", _ => "number"
                });
                if (value != null)
                    element.InnerText = value is bool flag ? XmlConvert.ToString(flag)
                        : value is float number ? XmlConvert.ToString(number)
                        : Convert.ToString(value, CultureInfo.InvariantCulture);
                if (data[key] is XmlElement previous) data.ReplaceChild(element, previous);
                else data.AppendChild(element);
            }
            if (languageOnly)
            {
                Set(nameof(settings.Language), English ? "en" : "ja");
            }
            else
            {
                Set(nameof(settings.OutputDirectory), settings.OutputDirectory);
                Set(nameof(settings.ResonitePath), settings.ResonitePath);
                Set(nameof(settings.PromptMtoonTransparentBlendMode), settings.PromptMtoonTransparentBlendMode);
                Set(nameof(settings.KeepWorkingFiles), settings.KeepWorkingFiles);
                Set(nameof(settings.ImportTimeoutSeconds), settings.ImportTimeoutSeconds);
                Set(nameof(settings.FaceTracking), settings.FaceTracking);
                Set(nameof(settings.NoExpressionMenu), settings.NoExpressionMenu);
                Set(nameof(settings.DefaultUserScale), settings.DefaultUserScale);
                Set(nameof(settings.ViewForward), settings.ViewForward);
                Set(nameof(settings.ViewUp), settings.ViewUp);
                Set(nameof(settings.NearClip), settings.NearClip);
                if (data["NoProtection"] is XmlElement protection) data.RemoveChild(protection);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            string temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, System.Text.Encoding.UTF8, false, true))
                    data.WriteTo(writer);
                if (exists) File.Replace(temporary, settingsPath, null);
                else File.Move(temporary, settingsPath);
            }
            finally
            {
                File.Delete(temporary);
            }
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SerializationException || e is XmlException)
        {
            error = (languageOnly
                ? Local("言語を保存できませんでした。このウィンドウだけに反映します。", "Could not save the language. It will apply only to this window.")
                : Local("変換設定を保存できませんでした。今回の変換には入力した値を使います。",
                    "Could not save conversion options. This conversion will use the values you entered.")) + "\n" + e.Message;
            return false;
        }
    }

    private bool TryReadForm(out string error)
    {
        if (TryReadNumber(forward, out var viewForward, out error) &&
            TryReadNumber(up, out var viewUp, out error) &&
            TryReadNumber(near, out var nearClip, out error))
        {
            settings.ViewForward = viewForward;
            settings.ViewUp = viewUp;
            settings.NearClip = nearClip;
        }
        else if (!noAvatar.value) return false;
        error = null;
        if (!int.TryParse(timeout.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds)
            || seconds < 1 || seconds > 4294967)
        {
            error = Local("読み込みタイムアウトは 1 ～ 4294967 秒の整数で指定してください。",
                "Enter a whole number from 1 to 4294967 for the import timeout in seconds.");
            return false;
        }
        try
        {
            settings.OutputDirectory = string.IsNullOrWhiteSpace(output.value) ? null : Path.GetFullPath(output.value.Trim());
            settings.ResonitePath = string.IsNullOrWhiteSpace(resonite.value) ? null : Path.GetFullPath(resonite.value.Trim());
        }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException)
        {
            error = Local("フォルダのパスを確認してください。", "Check the folder paths.");
            return false;
        }
        settings.ImportTimeoutSeconds = seconds;
        settings.PromptMtoonTransparentBlendMode = prompt.value;
        settings.KeepWorkingFiles = keep.value;
        settings.FaceTracking = face.value;
        settings.NoExpressionMenu = !menu.value;
        settings.DefaultUserScale = scale.value;
        return true;
    }

    private bool TryReadNumber(TextField input, out float? number, out string error)
    {
        number = null;
        error = null;
        if (string.IsNullOrWhiteSpace(input.value)) return true;
        if (!float.TryParse(input.value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            || float.IsNaN(value) || float.IsInfinity(value))
        {
            error = Local(input.label + " に数値を入力してください。小数点には . を使います。",
                $"Enter a number for {input.label}. Use a period as the decimal separator.");
            return false;
        }
        number = value;
        return true;
    }

    internal bool TryGetArguments(out List<string> args, out string error)
    {
        args = new List<string>();
        if (!TryReadForm(out error)) return false;
        if (!string.IsNullOrWhiteSpace(settings.ResonitePath))
        {
            args.Add("--resonite-path");
            args.Add(settings.ResonitePath);
        }
        args.Add("--import-timeout");
        args.Add(settings.ImportTimeoutSeconds.ToString(CultureInfo.InvariantCulture));
        if (settings.KeepWorkingFiles) args.Add("--keep-working-files");
        if (settings.PromptMtoonTransparentBlendMode) args.Add("--prompt-editor-materials");
        if (noAvatar.value)
        {
            args.Add("--no-avatar");
            return true;
        }
        if (settings.FaceTracking) args.Add("--face-tracking");
        if (settings.NoExpressionMenu) args.Add("--no-expression-menu");
        if (settings.DefaultUserScale) args.Add("--default-user-scale");
        if (noProtection.value) args.Add("--no-protection");
        foreach (var (number, flag) in new[] { (settings.ViewForward, "--view-forward"),
            (settings.ViewUp, "--view-up"), (settings.NearClip, "--near-clip") })
        {
            if (!number.HasValue) continue;
            args.Add(flag);
            args.Add(number.Value.ToString("R", CultureInfo.InvariantCulture));
        }
        return true;
    }
}
#endif
