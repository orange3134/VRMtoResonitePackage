using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using SkyFrost.Base;
using System.Security.Cryptography;
using ResoPon.Contracts;

namespace VrmToResonitePackage;

/// <summary>
/// Boots a headless FrooxEngine using the user's Resonite installation, imports each VRM
/// through Resonite's own model importer, performs the avatar setup and writes the result
/// out as a .resonitepackage.
/// </summary>
public static partial class Converter
{
    internal static void Report(ConversionStage stage) => Console.WriteLine(ConversionMessage.ProgressPrefix + stage);

    /// <summary>Run once in a worker process with the Resonite assembly resolver installed.</summary>
    public static async Task<ConversionRunResult> RunAsync(ConversionOptions options, string resonitePath,
        string applicationVersion, string logPath, Action<string> packageSaved = null)
    {
        string appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ResoPon");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logPath)));
        using var logWriter = new StreamWriter(logPath) { AutoFlush = true };
        TextWriter synchronizedLog = TextWriter.Synchronized(logWriter);
        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        using var teeOut = new TeeTextWriter(originalOut, synchronizedLog);
        using var teeError = new TeeTextWriter(originalError, synchronizedLog);
        Console.SetOut(teeOut);
        Console.SetError(teeError);
        Action unhookLogging = HookLogging(synchronizedLog);
        try
        {
        using var runProfile = ConversionProfile.Start("run");

        // Written straight to the log file (not the console) so every log starts with the build
        // version for bug reports, without duplicating the console header printed by Program.Main.
        logWriter.WriteLine($"ResoPonバージョン: {applicationVersion}");
        logWriter.WriteLine($"Resoniteバージョン: {Engine.CurrentVersion}");
        logWriter.WriteLine(DescribeResoniteBinary(resonitePath));
        Console.WriteLine($"ログ: {logPath}");
        Report(ConversionStage.InitializingEngine);
        Console.WriteLine("FrooxEngineをヘッドレスで起動しています（初回はしばらくかかります）...");

        var runner = new StandaloneFrooxEngineRunner();
        // Per-run data directory: the engine's LocalDB is single-process, and parallel
        // converter instances (GUI children, CLI) sharing one directory corrupt it.
        using var runLock = LocalDbMaintenance.CurrentUser.CreateRunDataDirectory(out string dataDirectory);
        var launchOptions = new LaunchOptions
        {
            DataDirectory = dataDirectory,
            CacheDirectory = Path.Combine(appData, "Cache"),
            LogsDirectory = Path.Combine(AppContext.BaseDirectory, "Logs"),
            DoNotAutoLoadHome = true,
            StartInvisible = true,
            NeverSaveSettings = true,
            NeverSaveDash = true,
            DisablePlatformInterfaces = true,
        };

        await runner.Initialize(launchOptions).ConfigureAwait(false);
        runProfile?.Mark("engine-initialize");
        Console.WriteLine("エンジン起動完了。変換を開始します。");

        // One shared world for all conversions. Userspace.ExitWorld is intentionally
        // avoided: with no home world to hand focus back to, it never completes headless.
        World world = await Userspace.OpenWorld(new WorldStartSettings
        {
            AutoFocus = true,
            CreateLoadIndicator = false,
            InitWorld = delegate
            {
            },
        }).ConfigureAwait(false);
        if (world == null)
        {
            throw new InvalidOperationException("変換用ワールドの作成に失敗しました。");
        }

        runProfile?.Mark("world-open");

        int failures = 0;
        var outputs = new List<string>();
        var packages = new PackageOutput(options.PreviousOutputsFile);
        try
        {
            for (int i = 0; i < options.InputFiles.Count; i++)
            {
                string inputFile = options.InputFiles[i];
                Console.WriteLine();
                Console.WriteLine($"=== 変換中: {Path.GetFileName(inputFile)} ===");
                try
                {
                    Report(ConversionStage.LoadingAvatar);
                    var conversion = Path.GetExtension(inputFile).ToLowerInvariant() switch
                    {
                        ".json" or ".prefab" or ".unitypackage" => ConvertVrchat(world, inputFile, options, packages),
                        _ => ConvertVrm(world, inputFile, options, packages),
                    };
                    string output = await conversion.ConfigureAwait(false);
                    if (!File.Exists(output)) throw new IOException($"パッケージが出力されませんでした: {output}");
                    outputs.Add(output);
                    packageSaved?.Invoke(output);
                    Console.WriteLine($"=== 完了: {output} ===");
                }
                catch (Exception ex)
                {
                    failures++;
                    Console.Error.WriteLine($"=== 失敗: {Path.GetFileName(inputFile)} ===");
                    Console.Error.WriteLine(ex.ToString());
                    if (ex is UnfinishedImportException) break;
                }
            }
        }
        finally
        {
            Console.WriteLine();
            // The CLI (also used by the GUI child) owns this engine for its entire lifetime.
            // Shutdown disposes WorkProcessor while async asset jobs can still schedule work,
            // causing an unhandled ThrowAsync exception on a thread-pool thread. All exports
            // above have completed; Program exits the process after flushing the result/log.
            // Keep the live DB locked and let the next run sweep it after this process exits.
            Console.WriteLine("変換処理を終了します。");
            LocalDbMaintenance.CurrentUser.PreserveRunIdentity(dataDirectory);
        }
        int exitCode = outputs.Count + failures < options.InputFiles.Count
            ? ConversionRunResult.RestartAfterTimeout : failures == 0 ? 0 : 1;
        return new ConversionRunResult(exitCode, outputs, logPath, failures);
        }
        catch (Exception error)
        {
            // Main reports fatal errors to stderr after the conversion log has closed.
            synchronizedLog.WriteLine(error);
            throw;
        }
        finally
        {
            unhookLogging();
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static string DescribeResoniteBinary(string resonitePath)
    {
        string path = Path.Combine(resonitePath, "FrooxEngine.dll");
        try
        {
            var info = new FileInfo(path);
            using FileStream stream = File.OpenRead(path);
            string sha256 = Convert.ToHexString(SHA256.HashData(stream));
            return $"FrooxEngine.dll: {info.Length} bytes, " +
                   $"更新日時(UTC): {info.LastWriteTimeUtc:O}, SHA-256: {sha256}";
        }
        catch (Exception ex)
        {
            return $"FrooxEngine.dll情報: 取得失敗 ({ex.GetType().Name}: {ex.Message})";
        }
    }

    private static Action HookLogging(TextWriter writer)
    {
        object gate = new();
        bool active = true;
        void WriteLine(string prefix, object message, bool toConsole)
        {
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] {prefix}{message}";
            lock (gate)
            {
                if (!active) return;
                writer.WriteLine(line);
                if (toConsole)
                {
                    Console.WriteLine(line);
                }
            }
        }
        Action<object> log = message => WriteLine("", message, toConsole: false);
        Action<object> warning = message => WriteLine("WARN: ", message, toConsole: true);
        Action<object> error = message => WriteLine("ERROR: ", message, toConsole: true);
        UniLog.OnLog += log;
        UniLog.OnWarning += warning;
        UniLog.OnError += error;
        return () =>
        {
            // An event invocation may already have captured the delegates. Drain it before
            // disposing the log, and make any later captured invocation a no-op.
            lock (gate) active = false;
            UniLog.OnLog -= log;
            UniLog.OnWarning -= warning;
            UniLog.OnError -= error;
        };
    }

    private sealed class UnfinishedImportException(string message, Exception cause) : TimeoutException(message, cause);

    private static Task WithAvatarRoot(World world, string name, Func<Slot, Task> convert)
        => world.Coroutines.StartTask(async () =>
        {
            await default(ToWorld);
            var root = world.AddSlot(name);
            try
            {
                await convert(root);
            }
            catch (UnfinishedImportException)
            {
                // The engine may still be writing here. Its worker will exit before the next input.
                root = null;
                throw;
            }
            finally
            {
                if (root != null)
                {
                    await default(ToWorld);
                    if (!root.IsDestroyed) root.Destroy();
                }
            }
        });

    private static async Task ImportModel(string path, Slot root, Slot assets, double timeoutSeconds, bool unityFbx)
    {
        var settings = ModelImportSettings.XiexeToon(generateColliders: false, importBones: true, importAnimations: false);
        settings.SetupIK = false; // The converter sets up the authored humanoid rig after import.
        settings.ForceTpose = false;
        settings.CalculateTextureAlpha = true;
        settings.ImportVertexColors = false;
        settings.GenerateSkeletonBones = true;
        // Unity unit conversion applies to the whole hierarchy. FrooxEngine's Scale changes mesh data only.
        if (unityFbx) settings.Scale = 1f;

        Task import = ModelImporter.ImportModelAsync(path, root, settings, assets);
        try
        {
            // Some engine coroutine failures leave the task pending. Release the timer when the import finishes.
            await import.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));
        }
        catch (TimeoutException ex) when (!import.IsFaulted)
        {
            throw new UnfinishedImportException(
                $"{Path.GetFileName(path)} のインポートが {timeoutSeconds} 秒以内に完了しませんでした。エンジンのログを確認してください。", ex);
        }
    }

    private static async Task WithWorkingDirectory(ConversionOptions options, Func<string, Task> convert)
    {
        string parent = options.WorkingDirectory != null && !options.KeepWorkingFiles
            ? options.WorkingDirectory : Path.Combine(Path.GetTempPath(), "ResoPon");
        string directory = Directory.CreateDirectory(Path.Combine(parent, Guid.NewGuid().ToString("N"))).FullName;
        bool pendingImport = false;
        try { await convert(directory).ConfigureAwait(false); }
        catch (UnfinishedImportException) { pendingImport = true; throw; }
        finally
        {
            if (options.KeepWorkingFiles) Console.WriteLine($"作業ファイル: {directory}");
            else if (!pendingImport)
            {
                // On timeout the controller removes the importer's files after the worker has exited.
                try { Directory.Delete(directory, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>
    /// Waits (on the world thread) until every asset provider created by the import has its
    /// asset loaded, so post-load detection logic has correct data to work with.
    /// </summary>
    private static async Task WaitForAssets(Slot assetsSlot)
    {
        const int timeoutFrames = 60 * 120; // ~2 minutes at 60 ticks
        for (int frame = 0; frame < timeoutFrames; frame++)
        {
            bool allReady = true;
            foreach (IAssetProvider provider in assetsSlot.GetComponentsInChildren<IAssetProvider>())
            {
                if (!provider.IsAssetAvailable)
                {
                    allReady = false;
                    break;
                }
            }
            if (allReady)
            {
                return;
            }
            await default(NextUpdate);
        }
        UniLog.Warning("一部のアセットの読み込みが完了しませんでした。そのまま続行します。");
    }

    private static void OrganizeAssets(Slot root, Slot assetsSlot)
    {
        // Rig setup can move the original asset container under CenteredRoot.
        assetsSlot.Parent = root;
        var assetSlots = assetsSlot.Children.ToArray();
        Slot meshes = assetsSlot.AddSlot("Meshes");
        Slot materials = assetsSlot.AddSlot("Materials");
        Slot textures = assetsSlot.AddSlot("Textures");
        foreach (Slot asset in assetSlots)
        {
            if (asset.GetComponent<IAssetProvider<Mesh>>() != null)
                asset.Parent = meshes;
            else if (asset.GetComponent<IAssetProvider<Material>>() != null)
                asset.Parent = materials;
            else if (asset.GetComponent<ITextureProvider>() != null)
                asset.Parent = textures;
        }
    }

    private static string PackagePath(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, SanitizeFileName(name) + ".resonitepackage");
    }

    private static async Task<string> ExportPackage(World world, Slot root, Slot assetsSlot, string displayName,
        string outputPath, PackageOutput packages, Action finalizeHierarchy = null, ConversionProfile profile = null)
    {
        Report(ConversionStage.ExportingPackage);
        await MeshLoadingSetup.Apply(root);
        profile?.Mark("cleanup-and-loading-setup");
        for (int i = 0; i < 30; i++) await default(NextUpdate);
        root.Name = displayName;
        Console.WriteLine("パッケージを書き出し中...");
        finalizeHierarchy?.Invoke();
        profile?.Mark("settle-updates");

        OrganizeAssets(root, assetsSlot);
        var avatarRootVariable = root.GetComponents<DynamicReferenceVariable<Slot>>()
            .FirstOrDefault(v => v.VariableName.Value == "modular_avatar/AvatarRoot");
        if (avatarRootVariable != null)
            UniLog.Log($"Export AvatarRoot reference: linked={avatarRootVariable.Reference.Target == root}");
        SavedGraph graph = SaveAvatar(root);
        string ownerId = world.LocalUser.UserID ?? world.LocalUser.MachineID;
        SkyFrost.Base.Record record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(root.Name, ownerId, null);
        await default(ToBackground);
        string savedPath = await packages.WriteAsync(outputPath, stream =>
            PackageCreator.BuildPackage(world.Engine, record, graph, stream, includeVariants: false));
        await default(ToWorld);
        return savedPath;
    }

    internal static SavedGraph SaveAvatar(Slot root)
    {
        AddAiDisclosure(root);
        return root.SaveObject(DependencyHandling.CollectAssets);
    }

    private static void AddAiDisclosure(Slot root)
    {
        Slot system = root.Children.FirstOrDefault(slot => slot.Tag == AvatarSetup.AvatarSystemTag);
        if (system == null && !root.Children.Any(slot =>
            slot.GetComponents<DynamicReferenceVariable<Slot>>().Any(v =>
                v.VariableName.Value == "modular_avatar/AvatarSettingsRoot" && v.Reference.Target == slot)))
            return;

        Slot expressions = system?.FindChild("Expressions");
        bool visemes = system != null && system.Children.Any(slot => slot.Name.StartsWith("Visemes ", StringComparison.Ordinal));
        bool wearer = system?.FindChild("Avatar Root Identification") != null;
        bool loading = system?.FindChild("Avatar Loading Display") != null;
        bool menu = expressions?.GetComponentInChildren<RootContextMenuItem>() != null;
        bool generatedCode = expressions != null || visemes;
        bool editedCode = wearer || loading;

        var disclosure = root.GetComponent<AI_GeneratedContent>();
        bool keepGeneral = disclosure != null && disclosure.UsageDetails.Count == 0;
        disclosure ??= root.AttachComponent<AI_GeneratedContent>();
        disclosure.TagScope.Value = AI_GeneratedContent.Scope.ChildHierarchy;
        if (string.IsNullOrWhiteSpace(disclosure.Source.Value))
            disclosure.Source.Value = "ResoPon: AI-designed avatar hierarchy" +
                (generatedCode ? ", AI-generated ProtoFlux" : "") +
                (editedCode ? ", AI-edited ProtoFlux" : "") +
                (menu ? ", AI-generated menu labels" : "");
        if (keepGeneral) return;

        var descriptions = new List<(string English, string Japanese)>
        {
            ("AI designed the avatar hierarchy added by ResoPon.", "ResoPon が追加したアバター階層は生成 AI が設計しました。")
        };
        if (expressions != null)
            descriptions.Add(("AI generated the expression control ProtoFlux.", "表情制御の ProtoFlux は生成 AI が作成しました。"));
        if (menu)
            descriptions.Add(("AI wrote the fixed expression menu labels.", "表情メニューの固定文言は生成 AI が作成しました。"));
        if (visemes)
            descriptions.Add(("AI generated the viseme mixing ProtoFlux.", "口形合成の ProtoFlux は生成 AI が作成しました。"));
        if (wearer)
            descriptions.Add(("AI modified parts of the wearer detection ProtoFlux.", "装着者判定の ProtoFlux は生成 AI が一部修正しました。"));
        if (loading)
            descriptions.Add(("AI modified parts of the loading display ProtoFlux.", "読み込み表示の ProtoFlux は生成 AI が一部修正しました。"));
        string description = string.Join(" ", descriptions.Select(d => d.English)) + "\n" +
            string.Concat(descriptions.Select(d => d.Japanese));
        if (disclosure.UsageDetails.Any(d => d.ToolName.Value == "ResoPon" && d.Description.Value == description)) return;

        var detail = disclosure.UsageDetails.Add();
        detail.ToolName.Value = "ResoPon";
        detail.Description.Value = description;
        detail.SceneUsage.HighestUsageLevel.Value = AI_UsageLevel.Generation;
        detail.TextUsage.HighestUsageLevel.Value = menu ? AI_UsageLevel.Generation : AI_UsageLevel.None;
        detail.CodeUsage.HighestUsageLevel.Value = generatedCode ? AI_UsageLevel.Generation :
            editedCode ? AI_UsageLevel.Modifications : AI_UsageLevel.None;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }
        return name;
    }
}
