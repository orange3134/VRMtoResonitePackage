using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using SkyFrost.Base;
using System.Security.Cryptography;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

/// <summary>
/// Boots a headless FrooxEngine using the user's Resonite installation, imports each VRM
/// through Resonite's own model importer, performs the avatar setup and writes the result
/// out as a .resonitepackage.
/// </summary>
internal static class Converter
{
    public static async Task<int> Run(CliOptions options, string resonitePath)
    {
        ConversionRunResult result = await RunDetailed(options, resonitePath).ConfigureAwait(false);
        return result.ExitCode;
    }

    public static async Task<ConversionRunResult> RunDetailed(CliOptions options, string resonitePath)
    {
        string appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ResoPon");
        string logPath = ConversionRunResult.NewLogPath(Path.Combine(AppContext.BaseDirectory, "Logs"), "convert");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath));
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
        originalOut.WriteLine(ConversionRunResult.LogPrefix + logPath);

        using var runProfile = ConversionProfile.Start("run");

        // Written straight to the log file (not the console) so every log starts with the build
        // version for bug reports, without duplicating the console header printed by Program.Main.
        logWriter.WriteLine($"ResoPonバージョン: {AppVersion.Display}");
        logWriter.WriteLine($"Resoniteバージョン: {Engine.CurrentVersion}");
        logWriter.WriteLine(DescribeResoniteBinary(resonitePath));
        Console.WriteLine($"ログ: {logPath}");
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
        var packages = new PackageOutput(Environment.GetEnvironmentVariable(PackageOutput.BatchFileVariable));
        try
        {
            foreach (string inputFile in options.InputFiles)
            {
                Console.WriteLine();
                Console.WriteLine($"=== 変換中: {Path.GetFileName(inputFile)} ===");
                try
                {
                    bool isUnityPackage = string.Equals(Path.GetExtension(inputFile), ".prefab", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.GetExtension(inputFile), ".unitypackage", StringComparison.OrdinalIgnoreCase);
                    string output = isUnityPackage
                        ? await ConvertVrchat(world, inputFile, options, packages).ConfigureAwait(false)
                        : await ConvertOne(world, inputFile, options, packages).ConfigureAwait(false);
                    outputs.Add(output);
                    Console.WriteLine(ConversionRunResult.OutputPrefix + output);
                    Console.WriteLine($"=== 完了: {output} ===");
                }
                catch (Exception ex)
                {
                    failures++;
                    Console.Error.WriteLine($"=== 失敗: {Path.GetFileName(inputFile)} ===");
                    Console.Error.WriteLine(ex.ToString());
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
        return new ConversionRunResult(failures == 0 ? 0 : 1, outputs, logPath, failures);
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

    private static async Task<string> ConvertOne(World world, string vrmPath, CliOptions options, PackageOutput packages)
    {
        VrmModel vrm = VrmParser.Parse(vrmPath);
        string displayName = !string.IsNullOrWhiteSpace(vrm.Title)
            ? vrm.Title
            : Path.GetFileNameWithoutExtension(vrmPath);
        Console.WriteLine($"VRM {(vrm.SpecVersionMajor == 0 ? "0.x" : "1.0")} | タイトル: {displayName}" +
                          (string.IsNullOrWhiteSpace(vrm.Author) ? "" : $" | 作者: {vrm.Author}"));
        Console.WriteLine($"ヒューマノイドボーン: {vrm.HumanBones.Count}, 表情: {vrm.Expressions.Count}, " +
                          $"揺れもの: {vrm.SpringChains.Count}チェーン");

        string outputDirectory = options.OutputDirectory ?? Path.GetDirectoryName(vrmPath);
        Directory.CreateDirectory(outputDirectory);
        string outputPath = Path.Combine(outputDirectory,
            SanitizeFileName(Path.GetFileNameWithoutExtension(vrmPath)) + ".resonitepackage");

        // Resonite's importer keys its behavior off the file extension; a VRM is a GLB container.
        // The preprocessor also fixes morph target naming quirks of older exporters.
        string workDirectory = Path.Combine(Path.GetTempPath(), "ResoPon", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDirectory);
        try
        {
            string glbPath = Path.Combine(workDirectory, SanitizeFileName(Path.GetFileNameWithoutExtension(vrmPath)) + ".glb");
            // Records whether the VRM0 orientation was baked to +Z (or a proper-handed VRM1 was
            // X-mirrored) so collider offset conversion can pick the matching coordinate transform.
            string markerPrefix = "ResoPon-node-" + Path.GetFileName(workDirectory) + "-";
            var nodeMarkers = vrm.MeshToNodes.Values.SelectMany(nodes => nodes)
                .Concat(vrm.HumanBones.Values).Append(vrm.FirstPersonBoneIndex).Concat(vrm.SkinImportAliases.Keys)
                .Concat(vrm.SpringChains.SelectMany(chain => chain.RootNodes.Concat(chain.JointNodes)))
                .Concat(vrm.SpringColliders.Select(collider => collider.NodeIndex))
                .Where(node => node >= 0 && node < vrm.NodeNames.Count).Distinct()
                .ToDictionary(node => node, node => markerPrefix + node);
            vrm.OrientationBaked = GlbPreprocessor.CreateImportableGlb(vrmPath, glbPath, out bool mirroredX,
                nodeMarkers, vrm.SkinImportAliases);
            vrm.OrientationMirroredX = mirroredX;

            await world.Coroutines.StartTask(async () =>
            {
                await default(ToWorld);
                Slot root = world.AddSlot(displayName);
                // Match Resonite's "Place Assets On Object" import option so meshes,
                // textures, and materials are packaged under the imported object.
                Slot assetsSlot = root.AddSlot("Assets");

                ModelImportSettings settings = ModelImportSettings.XiexeToon(
                    generateColliders: false,
                    importBones: true,
                    importAnimations: false);
                settings.SetupIK = false; // we build the rig from VRM's exact humanoid map instead
                settings.ForceTpose = false; // VRM rest pose is T-pose by spec
                settings.CalculateTextureAlpha = true;
                settings.ImportVertexColors = false;
                settings.GenerateSkeletonBones = true;

                Console.WriteLine("モデルをインポート中...");
                // A crashed import coroutine never completes its task (engine logs the
                // exception and goes silent), so guard with a timeout to keep batch
                // conversion moving.
                Task importTask = ModelImporter.ImportModelAsync(glbPath, root, settings, assetsSlot);
                Task winner = await Task.WhenAny(importTask, Task.Delay(TimeSpan.FromSeconds(options.ImportTimeoutSeconds)));
                await default(ToWorld);
                if (winner != importTask)
                {
                    throw new TimeoutException(
                        $"モデルのインポートが {options.ImportTimeoutSeconds} 秒以内に完了しませんでした。" +
                        "インポート中の例外が原因の可能性があります（ログを確認してください）。");
                }
                await importTask;
                var nodeSlots = new Dictionary<int, Slot>();
                if (nodeMarkers.Count > 0)
                {
                    var slots = root.GetAllChildren().ToLookup(slot => slot.Name);
                    foreach (var (node, marker) in nodeMarkers)
                    {
                        var leaves = slots[marker].ToArray();
                        nodeSlots[node] = leaves.Length == 1 ? leaves[0].Parent : null;
                        foreach (Slot leaf in leaves) leaf.Destroy();
                    }
                    foreach (int node in vrm.SkinImportAliases.Keys)
                        if (nodeSlots[node] is {} slot) slot.Name = vrm.GetNodeName(node);
                }

                Console.WriteLine("アセットの読み込みを待機中...");
                await WaitForAssets(assetsSlot);

                if (await Vrchat.VrchatBlendShapeRepair.ApplyVrm(root, vrm, nodeSlots) > 0)
                    await WaitForAssets(assetsSlot);

                if (options.NoAvatar)
                {
                    await MaterialTuner.Apply(root, assetsSlot, vrm, vrmPath,
                        options.TransparentCutoutMaterials);
                }
                else
                {
                    Console.WriteLine("アバターをセットアップ中...");
                    var setupOptions = new AvatarSetupOptions
                    {
                        FaceTracking = options.FaceTracking,
                        Protect = !options.NoProtection,
                        DefaultUserScale = options.DefaultUserScale,
                        ViewForward = options.ViewForward,
                        ViewUp = options.ViewUp,
                    };
                    if (options.NearClip.HasValue)
                    {
                        setupOptions.NearClip = options.NearClip.Value;
                    }
                    var expressionResolver = new BlendshapeResolver(root, vrm, nodeSlots);
                    AvatarSetup.Build(root, assetsSlot, vrm, setupOptions, expressionResolver, nodeSlots);
                    await MaterialTuner.Apply(root, assetsSlot, vrm, vrmPath,
                        options.TransparentCutoutMaterials);
                    await AvatarSetup.ApplyFirstPersonAutoAsync(root, assetsSlot, vrm, nodeSlots);
                    await Expressions.VrmExpressionAdapter.BuildAsync(root, vrm, expressionResolver, !options.NoExpressionMenu);
                }

                SpringBoneSetup.Apply(root, vrm, nodeSlots);
                VrmMetadataSetup.Apply(root, vrm);
                await SetupThumbnail(root, assetsSlot, vrm, vrmPath);

                await MeshLoadingSetup.Apply(root);

                // Let deferred import tasks (alpha detection, normal map detection, ...) settle.
                for (int i = 0; i < 30; i++)
                {
                    await default(NextUpdate);
                }

                root.Name = displayName;
                Console.WriteLine("パッケージを書き出し中...");
                outputPath = await ExportPackage(world, root, assetsSlot, outputPath, packages);
            }).ConfigureAwait(false);
        }
        finally
        {
            if (!options.KeepWorkingFiles)
            {
                try
                {
                    Directory.Delete(workDirectory, recursive: true);
                }
                catch
                {
                    // Temp cleanup is best-effort.
                }
            }
            else
            {
                Console.WriteLine($"作業ファイル: {workDirectory}");
            }
        }

        if (!File.Exists(outputPath))
        {
            throw new IOException($"パッケージが出力されませんでした: {outputPath}");
        }
        return outputPath;
    }

    /// <summary>
    /// Converts a VRChat avatar packaged as a .unitypackage: extracts it, parses the primary
    /// avatar (VRCAvatarDescriptor + PhysBones + liltoon material assignments), imports the FBX
    /// through Resonite's importer, then reuses the same rig/viseme/blink/spring setup as VRM via
    /// an adapter, and builds liltoon-derived XiexeToon materials.
    /// </summary>
    private static async Task<string> ConvertVrchat(World world, string packagePath, CliOptions options, PackageOutput packages)
    {
        using var profile = ConversionProfile.Start("vrchat");
        using Unity.UnityPackage package = Unity.UnityPackage.Open(packagePath);
        profile?.Mark("package-open");
        Vrchat.VrchatDiagnostics.LogPackageSummary(package, packagePath);
        Vrchat.VrchatAvatar avatar = null;
        try
        {
            avatar = Vrchat.VrchatAvatarParser.Parse(package, options.AvatarName);
            profile?.Mark("avatar-parse");
            Vrchat.VrchatDiagnostics.LogAvatarSummary(package, avatar, "parsed");
        }
        catch (Exception ex)
        {
            Vrchat.VrchatDiagnostics.LogFailureDiagnostics(package, avatar, ex);
            throw;
        }
        VrmModel model = Vrchat.VrchatModelAdapter.ToVrmModel(avatar);

        string displayName = !string.IsNullOrWhiteSpace(avatar.Name)
            ? avatar.Name
            : Path.GetFileNameWithoutExtension(packagePath);
        Console.WriteLine($"VRChatアバター: {displayName}");
        Console.WriteLine($"Prefab: {Path.GetFileName(avatar.PrefabPath)}");
        Console.WriteLine($"ヒューマノイドボーン: {avatar.HumanBones.Count}, ビセーム: {avatar.Visemes.Count}, " +
                          $"瞬き: {(avatar.Blink != null ? "あり" : "なし")}, PhysBone: {avatar.PhysBones.Count}");

        string outputDirectory = options.OutputDirectory ?? Path.GetDirectoryName(packagePath);
        Directory.CreateDirectory(outputDirectory);
        string prefabName = Path.GetFileNameWithoutExtension(avatar.PrefabPath);
        if (string.IsNullOrWhiteSpace(prefabName))
        {
            prefabName = displayName;
        }
        string outputPath = Path.Combine(outputDirectory,
            SanitizeFileName(prefabName) + ".resonitepackage");

        // The extracted FBX content file is named "asset"; Resonite's importer keys off the
        // extension, so copy it to a real .fbx path.
        string workDirectory = Path.Combine(Path.GetTempPath(), "ResoPon", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDirectory);
        try
        {
            string fbxPath = Path.Combine(workDirectory, SanitizeFileName(displayName) + ".fbx");
            File.Copy(avatar.FbxPath, fbxPath, overwrite: true);
            var additionalFbxPaths = new List<(string Path, Vrchat.VrchatFbxAsset Asset)>();
            for (int i = 0; i < avatar.AdditionalFbxs.Count; i++)
            {
                Vrchat.VrchatFbxAsset additional = avatar.AdditionalFbxs[i];
                string path = Path.Combine(workDirectory,
                    $"{SanitizeFileName(displayName)}_additional_{i + 1}.fbx");
                File.Copy(additional.Path, path, overwrite: true);
                additionalFbxPaths.Add((path, additional));
            }

            // ModelImporter always welds vertices using base attributes. Retain distinct
            // control points where morph deltas differ, before handing it the temporary FBX.
            string PrepareModel(string path, string guid) => Unity.UnityFbxMorphSeams.Prepare(path,
                !avatar.ModelsWithoutBlendShapes.Contains(guid), shapeGeometryNames: avatar.ShapeGeometryNamesByModel.GetValueOrDefault(guid),
                matchUnityPolygons: true, skinWeights: avatar.ModelSkinWeights.GetValueOrDefault(guid, Unity.UnitySkinWeights.Standard));
            fbxPath = PrepareModel(fbxPath, avatar.FbxGuid);
            for (int i = 0; i < additionalFbxPaths.Count; i++)
            {
                var (path, asset) = additionalFbxPaths[i];
                additionalFbxPaths[i] = (PrepareModel(path, asset.Guid), asset);
            }
            profile?.Mark("prepare-fbx");
            await world.Coroutines.StartTask(async () =>
            {
                await default(ToWorld);
                Slot root = world.AddSlot(displayName);
                Slot assetsSlot = root.AddSlot("Assets");

                ModelImportSettings settings = ModelImportSettings.XiexeToon(
                    generateColliders: false,
                    importBones: true,
                    importAnimations: false);
                settings.SetupIK = false;
                settings.ForceTpose = false;
                settings.CalculateTextureAlpha = true;
                settings.ImportVertexColors = false;
                settings.GenerateSkeletonBones = true;
                // Apply Unity's ModelImporter unit scale to the imported hierarchy instead.
                // FrooxEngine's Scale setting scales mesh data but leaves FBX node translations
                // (including the skeleton) in source units, which produces mismatched giant rigs.
                settings.Scale = 1f;

                Slot importRoot = root.AddSlot("FBX Import Alignment");
                var importedFbxRoots = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);
                Slot primaryFbxRoot = importRoot.AddSlot(avatar.FbxInstanceName
                    ?? Path.GetFileNameWithoutExtension(avatar.PrefabPath));
                importedFbxRoots[avatar.FbxGuid] = primaryFbxRoot;

                Console.WriteLine("FBXをインポート中...");
                Task importTask = ModelImporter.ImportModelAsync(fbxPath, primaryFbxRoot, settings, assetsSlot);
                Task winner = await Task.WhenAny(importTask, Task.Delay(TimeSpan.FromSeconds(options.ImportTimeoutSeconds)));
                await default(ToWorld);
                if (winner != importTask)
                {
                    throw new TimeoutException(
                        $"FBXのインポートが {options.ImportTimeoutSeconds} 秒以内に完了しませんでした。");
                }
                await importTask;
                profile?.Mark("import-primary-fbx");

                for (int i = 0; i < additionalFbxPaths.Count; i++)
                {
                    (string path, Vrchat.VrchatFbxAsset additional) = additionalFbxPaths[i];
                    ModelImportSettings additionalSettings = ModelImportSettings.XiexeToon(
                        generateColliders: false,
                        importBones: true,
                        importAnimations: false);
                    additionalSettings.SetupIK = false;
                    additionalSettings.ForceTpose = false;
                    additionalSettings.CalculateTextureAlpha = true;
                    additionalSettings.ImportVertexColors = false;
                    additionalSettings.GenerateSkeletonBones = true;
                    additionalSettings.Scale = 1f;
                    Slot additionalRoot = importRoot.AddSlot(additional.InstanceName ?? $"Additional FBX {i + 1}");
                    importedFbxRoots[additional.Guid] = additionalRoot;

                    Console.WriteLine($"追加FBXをインポート中... ({i + 1}/{additionalFbxPaths.Count})");
                    Task additionalImport = ModelImporter.ImportModelAsync(path, additionalRoot, additionalSettings, assetsSlot);
                    winner = await Task.WhenAny(additionalImport,
                        Task.Delay(TimeSpan.FromSeconds(options.ImportTimeoutSeconds)));
                    await default(ToWorld);
                    if (winner != additionalImport)
                    {
                        throw new TimeoutException(
                            $"追加FBXのインポートが {options.ImportTimeoutSeconds} 秒以内に完了しませんでした。");
                    }
                    await additionalImport;
                    profile?.Mark($"import-additional-fbx-{i + 1}");
                }

                // Capture model identity before wrappers are collapsed or moved. Instance names
                // are not unique (different clothing models may both be named "armature.1").
                var importedMeshSources = Vrchat.VrchatSceneSetup.CaptureImportedObjects(importedFbxRoots);
                var importedNodePaths = Vrchat.VrchatSceneSetup.CaptureImportedPaths(importedFbxRoots);
                await Vrchat.VrchatGeneratedMeshes.AddTemplates(importRoot, assetsSlot, avatar, importedMeshSources, importedNodePaths);

                var replacedTemplateSlots = new HashSet<Slot>();
                var (descriptorRoot, skins) = ApplyVrchatPrefabHierarchy(importRoot, avatar, importedFbxRoots,
                    importedMeshSources, importedNodePaths, out var authoredObjects, out var prefabSlots,
                    replacedTemplateSlots);
                var alignmentNodes = model.HumanBones.Values.Distinct().Where(model.NodeTargets.ContainsKey)
                    .ToDictionary(index => index, index => Vrchat.VrchatSceneSetup.ResolveImportedTarget(
                        model.NodeTargets[index], importedMeshSources, importedNodePaths, prefabSlots));
                // Saved Unity skeleton poses already use Unity's world axes. Inferring
                // up from hips/head would straighten an intentionally authored lean.
                bool authoredPrimaryPose = avatar.HasUnpackedRootPlacement && avatar.AuthoredBoneTransforms.Keys.Any(
                    target => target.FbxGuid == avatar.FbxGuid &&
                        !Unity.UnityModelPath.Normalize(target.Path).Contains('/'));
                if (!authoredPrimaryPose)
                    AlignVrchatImportUp(importRoot, model, alignmentNodes);
                // Resolve the descriptor origin after model alignment, adding the SDK's
                // already-Unity-axis offset before its wrapper is collapsed.
                float3? viewPosition = Vrchat.VrchatSceneSetup.ResolveViewPosition(avatar, descriptorRoot);
                CollapsePrimaryFbxWrapper(importRoot, avatar, importedFbxRoots, importedMeshSources, importedNodePaths);
                RemoveImportAlignment(importRoot, root, importedFbxRoots, importedMeshSources, importedNodePaths);
                profile?.Mark("prefab-hierarchy");

                Console.WriteLine("アセットの読み込みを待機中...");
                await WaitForAssets(assetsSlot);
                profile?.Mark("import-assets-ready");

                // Unity may fold the model root while Assimp retains an extra node. Keep this
                // animation basis separate from descriptor placement and physical transforms.
                Slot expressionRoot = avatar.ExpressionRootTarget == null ? descriptorRoot :
                    Vrchat.VrchatSceneSetup.ResolveImportedTarget(avatar.ExpressionRootTarget,
                        importedMeshSources, importedNodePaths, prefabSlots) ?? descriptorRoot;
                expressionRoot = Vrchat.VrchatSceneSetup.ExpressionBindingRoot(avatar, expressionRoot);
                int repairedBlendshapeMeshes = await Vrchat.VrchatBlendShapeRepair.Apply(root, avatar,
                    importedMeshSources, authoredObjects, importedNodePaths, expressionRoot, prefabSlots);
                profile?.Mark("blendshape-repair");
                if (repairedBlendshapeMeshes > 0)
                {
                    await WaitForAssets(assetsSlot);
                }
                profile?.Mark("repaired-assets-ready");
                await Vrchat.VrchatBlendShapeNormals.Apply(root, assetsSlot, avatar, package,
                    importedMeshSources, authoredObjects);
                profile?.Mark("blendshape-normals");
                Vrchat.VrchatSceneSetup.ApplyInitialBlendShapes(root, avatar, importedMeshSources, authoredObjects, importedNodePaths);

                // Drop meshes the selected prefab deleted from the shared FBX, before any setup runs.
                // Finish asset reloads first: deleting their last renderer can unload providers.
                Vrchat.VrchatSceneSetup.RemoveEditorOnlyObjects(avatar, importedMeshSources, importedNodePaths);
                Vrchat.VrchatSceneSetup.RemoveDeletedMeshes(root, avatar, importedMeshSources, authoredObjects,
                    importedNodePaths, replacedTemplateSlots);
                // Merge Armature matches effective Unity names (including prefix/suffix
                // overrides), while import filtering and identity resolution use source paths.
                Vrchat.VrchatSceneSetup.ApplyModelObjectNames(avatar, importedMeshSources, importedNodePaths);
                var physicsNodes = model.NodeTargets.ToDictionary(entry => entry.Key, entry =>
                    Vrchat.VrchatSceneSetup.ResolveImportedTarget(entry.Value, importedMeshSources, importedNodePaths, prefabSlots));
                if (expressionRoot is { IsDestroyed: false })
                {
                    var parts = new Stack<string>();
                    for (Slot slot = expressionRoot; slot != null && slot != root; slot = slot.Parent) parts.Push(slot.Name);
                    model.MeshBindingRootPath = string.Join("/", parts);
                }
                // Retain authored paths before Merge Armature or eye pivots move renderers.
                var faceResolver = new BlendshapeResolver(root, model, physicsNodes);
                var faceInitialValues = faceResolver.ApplyBaseExpressionDefaults(avatar.BaseExpressionInitialValues);
                foreach (var entry in avatar.BlinkInitialValues) faceInitialValues[entry.Key] = entry.Value;
                faceResolver.ApplyInitialOverrides(avatar.BlinkInitialValues, updateBaseline: true);
                await Vrchat.VrchatSceneSetup.ApplyModularAvatar(root, avatar, physicsNodes,
                    target => Vrchat.VrchatSceneSetup.ResolveImportedTarget(target, importedMeshSources,
                        importedNodePaths, prefabSlots), descriptorRoot is { IsDestroyed: false } ? descriptorRoot : root, skins);
                profile?.Mark("scene-and-modular-avatar");

                if (options.NoAvatar)
                {
                    await Vrchat.VrchatMaterialBuilder.Apply(root, assetsSlot, avatar, package, importedMeshSources, authoredObjects, importedNodePaths,
                        options.TransparentCutoutMaterials);
                    profile?.Mark("materials");
                    SpringBoneSetup.Apply(root, model, physicsNodes);
                }
                else
                {
                    Console.WriteLine("アバターをセットアップ中...");
                    var setupOptions = new AvatarSetupOptions
                    {
                        FaceTracking = options.FaceTracking,
                        Protect = !options.NoProtection,
                        DefaultUserScale = options.DefaultUserScale,
                        ViewForward = options.ViewForward,
                        ViewUp = options.ViewUp,
                    };
                    if (options.NearClip.HasValue)
                    {
                        setupOptions.NearClip = options.NearClip.Value;
                    }
                    setupOptions.ViewPosition = viewPosition;
                    setupOptions.RigViewpoint = avatar.RigViewpoint;
                    AvatarSetup.Build(root, assetsSlot, model, setupOptions, faceResolver, physicsNodes);
                    profile?.Mark("avatar-setup");
                    await Vrchat.VrchatMaterialBuilder.Apply(root, assetsSlot, avatar, package, importedMeshSources, authoredObjects, importedNodePaths,
                        options.TransparentCutoutMaterials);
                    profile?.Mark("materials");
                    await AvatarSetup.ApplyFirstPersonAutoAsync(root, assetsSlot, model, physicsNodes);
                    profile?.Mark("first-person");
                    SpringBoneSetup.Apply(root, model, physicsNodes);
                }

                // Reflect prefab-authored scene state (inactive GameObjects, initial blendshape weights).
                Vrchat.VrchatSceneSetup.Apply(root, avatar, importedMeshSources, authoredObjects, importedNodePaths, prefabSlots, importedFbxRoots);
                faceResolver.ApplyInitialOverrides(faceInitialValues);
                profile?.Mark("physics-and-scene-state");

                if (!options.NoAvatar)
                {
                    Vrchat.VrchatExpressionDetection.FilterFaceCurves(avatar.Expressions,
                        faceResolver.ExpressionFaceValues(avatar.Expressions.Clips.SelectMany(c => c.Curves).Select(c => c.Binding)));
                    await Expressions.ExpressionSystemSetup.BuildAsync(root, avatar.Expressions, faceResolver.ResolveExpression,
                        !options.NoExpressionMenu, faceResolver.InitialWeight);
                }
                profile?.Mark("expressions");

                var retainedAuthoredSlots = prefabSlots.Values.Concat(authoredObjects.Values).Concat(physicsNodes.Values).Append(descriptorRoot)
                        .Concat(avatar.AuthoredImportedBones.Select(target => Vrchat.VrchatSceneSetup.ResolveImportedTarget(
                            target, importedMeshSources, importedNodePaths, prefabSlots))).ToArray();
                Vrchat.VrchatSceneSetup.RemoveUnusedSkeletonTemplateNodes(root, avatar, importedMeshSources, retainedAuthoredSlots);
                Vrchat.VrchatSceneSetup.RemoveEmptyMeshTemplates(root, replacedTemplateSlots, retainedAuthoredSlots);
                Vrchat.VrchatSceneSetup.RemoveUnusedMeshTemplateModels(root,
                    avatar.AdditionalFbxs.Where(model => model.IsMeshTemplate && model.Guid != avatar.FbxGuid &&
                            importedFbxRoots.ContainsKey(model.Guid))
                        .ToDictionary(model => model.Guid, model => importedFbxRoots[model.Guid]),
                    importedMeshSources, importedNodePaths,
                    retainedAuthoredSlots);

                await MeshLoadingSetup.Apply(root);
                profile?.Mark("cleanup-and-loading-setup");

                for (int i = 0; i < 30; i++)
                {
                    await default(NextUpdate);
                }

                root.Name = displayName;
                Console.WriteLine("パッケージを書き出し中...");
                Vrchat.VrchatSceneSetup.ApplyHierarchyOrder(avatar, importedMeshSources, importedNodePaths, prefabSlots, importedFbxRoots);
                Vrchat.VrchatHierarchyCleanup.CollapseUnpackedWrappers(root, avatar, descriptorRoot,
                    importedFbxRoots.GetValueOrDefault(avatar.FbxGuid), importedMeshSources, importedNodePaths);
                profile?.Mark("settle-updates");
                outputPath = await ExportPackage(world, root, assetsSlot, outputPath, packages);
                profile?.Mark("export-package");
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Vrchat.VrchatDiagnostics.LogFailureDiagnostics(package, avatar, ex);
            throw;
        }
        finally
        {
            if (!options.KeepWorkingFiles)
            {
                try
                {
                    Directory.Delete(workDirectory, recursive: true);
                }
                catch
                {
                    // Temp cleanup is best-effort.
                }
            }
            else
            {
                Console.WriteLine($"作業ファイル: {workDirectory}");
            }
        }

        if (!File.Exists(outputPath))
        {
            throw new IOException($"パッケージが出力されませんでした: {outputPath}");
        }
        return outputPath;
    }

    private static (Slot DescriptorRoot, Vrchat.VrchatSkinRetargeter Skins) ApplyVrchatPrefabHierarchy(Slot importRoot, Vrchat.VrchatAvatar avatar,
        Dictionary<string, Slot> importedFbxRoots, Dictionary<Slot, string> importedMeshSources,
        Dictionary<Slot, string> importedNodePaths, out Dictionary<string, Slot> authoredObjects,
        out Dictionary<string, Slot> prefabSlots, HashSet<Slot> replacedTemplateSlots = null)
    {
        var slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        prefabSlots = slots;
        float ImportUnits(string guid) => guid == null ? 1f : guid == avatar.FbxGuid ? avatar.FbxImportScale :
            avatar.AdditionalFbxs.FirstOrDefault(model => model.Guid == guid)?.ImportScale ?? 1f;
        ApplyPrimaryFbxPlacement(importRoot, avatar, importedFbxRoots, slots);

        foreach (Vrchat.VrchatFbxAsset additional in avatar.AdditionalFbxs)
        {
            if (!importedFbxRoots.TryGetValue(additional.Guid, out Slot instanceRoot))
            {
                continue;
            }
            Slot parent = ResolvePrefabParent(importRoot, additional.ParentFbxGuid,
                additional.ParentNodeName, additional.ParentTransforms, importedFbxRoots, slots,
                importedMeshSources, importedNodePaths, ImportUnits(additional.ParentFbxGuid));
            instanceRoot.Parent = parent;
            float3 position = new(
                additional.LocalPosition.X, additional.LocalPosition.Y, additional.LocalPosition.Z);
            floatQ rotation = new(
                additional.LocalRotation.X, additional.LocalRotation.Y,
                additional.LocalRotation.Z, additional.LocalRotation.W);
            float3 scale = new(
                additional.LocalScale.X, additional.LocalScale.Y, additional.LocalScale.Z);
            // Unity-authored placement is in meters, while an imported parent FBX still
            // uses its original local units. Cross that unit boundary once, without
            // cancelling authored scales on the parent hierarchy.
            float parentUnits = additional.ParentFbxGuid == avatar.FbxGuid ? avatar.FbxImportScale :
                avatar.AdditionalFbxs.FirstOrDefault(model => model.Guid == additional.ParentFbxGuid)?.ImportScale ?? 1f;
            position /= parentUnits;
            scale *= additional.ImportScale / parentUnits;
            instanceRoot.LocalPosition = position;
            instanceRoot.LocalRotation = rotation;
            instanceRoot.LocalScale = scale;

            Slot sourceRootNode = !string.IsNullOrEmpty(additional.TransformNodeName)
                ? SlotIndex.Build(instanceRoot).GetValueOrDefault(additional.TransformNodeName)
                : null;
            if (sourceRootNode != null)
            {
                UniLog.Log($"prefab source root candidate: {sourceRootNode.Name} local={sourceRootNode.LocalPosition}, " +
                           $"instanceGlobal={instanceRoot.GlobalPosition}, distance=" +
                           $"{MathX.Distance(sourceRootNode.LocalPosition, instanceRoot.GlobalPosition):G6}");
            }
            if (sourceRootNode != null && IsUnityRootNode(additional.TransformNodeName))
            {
                instanceRoot.LocalPosition = float3.Zero;
                instanceRoot.LocalRotation = floatQ.Identity;
                instanceRoot.LocalScale = float3.One;
                sourceRootNode.LocalPosition = position;
                sourceRootNode.LocalRotation = rotation;
                sourceRootNode.LocalScale = scale;
                Vrchat.VrchatSceneSetup.RemapImportedRoot(instanceRoot, sourceRootNode, importedFbxRoots,
                    importedMeshSources, importedNodePaths);
                CollapseAdditionalFbxWrapper(instanceRoot, sourceRootNode, parent, additional.InstanceName,
                    resetSinglePayloadTransform: true);
                continue;
            }
            if (sourceRootNode != null &&
                MathX.Distance(sourceRootNode.LocalPosition, instanceRoot.GlobalPosition) < 0.001f)
            {
                instanceRoot.LocalPosition = float3.Zero;
                instanceRoot.LocalRotation = floatQ.Identity;
                instanceRoot.LocalScale = float3.One;
                sourceRootNode.LocalPosition = position;
                sourceRootNode.LocalRotation = rotation;
                sourceRootNode.LocalScale = scale;
                UniLog.Log($"prefab root transform overrideを内部ノードへ適用: {sourceRootNode.Name}");
            }
            UniLog.Log($"prefab階層を適用: {instanceRoot.Name} -> {parent.Name}");
        }
        var meshBuild = Vrchat.VrchatSceneSetup.InstantiateMeshCopies(avatar, importedMeshSources, copy =>
            ResolvePrefabParent(importRoot, copy.ParentFbxGuid, copy.ParentName, copy.ParentTransforms,
                importedFbxRoots, slots, importedMeshSources, importedNodePaths, ImportUnits(copy.ParentFbxGuid)), importedNodePaths, slots, replacedTemplateSlots);
        authoredObjects = meshBuild.AuthoredObjects;
        foreach (var placement in avatar.PhysicsPlacements)
            ResolvePrefabParent(importRoot, placement.ParentFbxGuid, placement.ParentName, placement.Transforms,
                importedFbxRoots, slots, importedMeshSources, importedNodePaths, ImportUnits(placement.ParentFbxGuid));
        var skins = meshBuild.Bind();
        // Placement may reset an additional model's single payload. Override only
        // afterward, with Assimp helpers folded but primary placement/unit factors
        // still on its wrapper. A later override would erase those folded factors.
        CollapseAssimpFbxTransformBones(importRoot);
        Vrchat.VrchatSceneSetup.ApplyModelObjectScales(avatar, importedMeshSources, importedNodePaths);
        Vrchat.VrchatSceneSetup.ApplyAuthoredBoneTransforms(avatar, importedMeshSources, importedNodePaths);
        Slot descriptorRoot = authoredObjects.GetValueOrDefault(avatar.DescriptorRootKey ?? "") ??
            avatar.MeshCopies.SelectMany(copy => copy.ParentTransforms).Where(t => t.GameObjectKey == avatar.DescriptorRootKey)
                .Select(t => slots.GetValueOrDefault(t.Key)).FirstOrDefault(slot => slot != null) ??
            Vrchat.VrchatSceneSetup.ResolveImportedTarget(avatar.DescriptorRootTarget, importedMeshSources, importedNodePaths, slots);
        return (descriptorRoot, skins);
    }

    private static bool IsUnityRootNode(string nodeName)
        => string.Equals(nodeName, "RootNode", StringComparison.Ordinal) ||
           string.Equals(nodeName, "//RootNode", StringComparison.Ordinal);

    private static Slot ResolvePrefabParent(Slot importRoot, string parentFbxGuid,
        string parentNodeName, IReadOnlyList<Vrchat.VrchatPrefabTransform> parentTransforms,
        Dictionary<string, Slot> importedFbxRoots, Dictionary<string, Slot> prefabSlots,
        IReadOnlyDictionary<Slot, string> importedSources = null, IReadOnlyDictionary<Slot, string> importedPaths = null,
        float parentUnits = 1f)
    {
        Slot parent = importRoot;
        if (!string.IsNullOrEmpty(parentFbxGuid) &&
            !string.IsNullOrEmpty(parentNodeName) &&
            importedFbxRoots.TryGetValue(parentFbxGuid, out Slot parentFbxRoot))
        {
            // After collapsing an FBX wrapper its synthetic root can be renamed.
            // A nested model may still have a slot called RootNode of its own.
            parent = IsUnityRootNode(parentNodeName) && importedSources is { Count: > 0 } && importedPaths is { Count: > 0 }
                ? Vrchat.VrchatSceneSetup.ResolveImportedTarget(new(parentFbxGuid, "RootNode", ""),
                    importedSources, importedPaths) ?? parentFbxRoot
                : SlotIndex.Build(parentFbxRoot).GetValueOrDefault(parentNodeName) ?? parentFbxRoot;
        }

        foreach (Vrchat.VrchatPrefabTransform transform in parentTransforms)
        {
            if (transform.ImportedBone != null && importedSources != null && importedPaths != null)
            {
                parent = Vrchat.VrchatSceneSetup.ResolveImportedTarget(transform.ImportedBone,
                    importedSources, importedPaths) ?? throw new InvalidDataException(
                        $"Cannot resolve unpacked skeleton parent: {transform.ImportedBone.Path}");
                parent.ActiveSelf = transform.Active;
                if (!string.IsNullOrEmpty(transform.Key)) prefabSlots[transform.Key] = parent;
                continue;
            }
            if (!string.IsNullOrEmpty(transform.Key) &&
                prefabSlots.TryGetValue(transform.Key, out Slot existing))
            {
                parent = existing;
                continue;
            }
            Slot slot = parent.AddSlot(transform.Name ?? "GameObject");
            slot.ActiveSelf = transform.Active;
            // New bones below a reused FBX bone share its source-unit basis and
            // bind poses. Convert each authored meter translation, keeping scales
            // dimensionless so inserted parents do not shrink the whole skin.
            slot.LocalPosition = new float3(
                transform.LocalPosition.X, transform.LocalPosition.Y, transform.LocalPosition.Z) / parentUnits;
            slot.LocalRotation = new floatQ(
                transform.LocalRotation.X, transform.LocalRotation.Y,
                transform.LocalRotation.Z, transform.LocalRotation.W);
            slot.LocalScale = new float3(
                transform.LocalScale.X, transform.LocalScale.Y, transform.LocalScale.Z);
            if (!string.IsNullOrEmpty(transform.Key))
            {
                prefabSlots[transform.Key] = slot;
            }
            parent = slot;
        }
        return parent;
    }

    private static void CollapseAdditionalFbxWrapper(Slot wrapper, Slot rootNode, Slot parent, string instanceName,
        bool resetSinglePayloadTransform)
    {
        float3 position = rootNode.GlobalPosition;
        floatQ rotation = rootNode.GlobalRotation;
        float3 scale = rootNode.GlobalScale;
        rootNode.Parent = parent;
        rootNode.GlobalPosition = position;
        rootNode.GlobalRotation = rotation;
        rootNode.GlobalScale = scale;
        if (!string.IsNullOrEmpty(instanceName))
        {
            rootNode.Name = instanceName;
        }
        if (resetSinglePayloadTransform)
        {
            ResetSinglePayloadTransform(rootNode);
        }
        wrapper.Destroy();
        UniLog.Log($"additional FBX wrapper collapsed: {rootNode.Name}");
    }

    private static void ResetSinglePayloadTransform(Slot rootNode)
    {
        List<Slot> children = rootNode.Children.ToList();
        if (children.Count != 1)
        {
            return;
        }
        Slot payload = children[0];
        payload.LocalPosition = float3.Zero;
        payload.LocalRotation = floatQ.Identity;
        payload.LocalScale = float3.One;
        UniLog.Log($"additional FBX single payload transform reset: {rootNode.Name}/{payload.Name}");
    }

    private static void ApplyPrimaryFbxPlacement(Slot importRoot, Vrchat.VrchatAvatar avatar,
        Dictionary<string, Slot> importedFbxRoots, Dictionary<string, Slot> prefabSlots)
    {
        if (!importedFbxRoots.TryGetValue(avatar.FbxGuid, out Slot instanceRoot))
        {
            return;
        }
        if (!string.IsNullOrEmpty(avatar.FbxInstanceName))
        {
            instanceRoot.Name = avatar.FbxInstanceName;
        }

        Slot parent = ResolvePrefabParent(importRoot, avatar.FbxParentFbxGuid,
            avatar.FbxParentNodeName, avatar.FbxParentTransforms, importedFbxRoots, prefabSlots);
        instanceRoot.Parent = parent;

        float3 position = new(avatar.FbxLocalPosition.X, avatar.FbxLocalPosition.Y, avatar.FbxLocalPosition.Z);
        floatQ rotation = new(
            avatar.FbxLocalRotation.X, avatar.FbxLocalRotation.Y,
            avatar.FbxLocalRotation.Z, avatar.FbxLocalRotation.W);
        float3 scale = new(avatar.FbxLocalScale.X, avatar.FbxLocalScale.Y, avatar.FbxLocalScale.Z);
        scale *= avatar.FbxImportScale;
        instanceRoot.LocalPosition = position;
        instanceRoot.LocalRotation = rotation;
        instanceRoot.LocalScale = scale;

        Slot sourceRootNode = !string.IsNullOrEmpty(avatar.FbxTransformNodeName)
            ? SlotIndex.Build(instanceRoot).GetValueOrDefault(avatar.FbxTransformNodeName)
            : null;
        if (sourceRootNode != null && IsUnityRootNode(avatar.FbxTransformNodeName))
        {
            instanceRoot.LocalPosition = float3.Zero;
            instanceRoot.LocalRotation = floatQ.Identity;
            instanceRoot.LocalScale = float3.One;
            sourceRootNode.LocalPosition = position;
            sourceRootNode.LocalRotation = rotation;
            sourceRootNode.LocalScale = scale;
            UniLog.Log($"primary FBX root transform override applied to Unity RootNode: {sourceRootNode.Name}");
        }
        else if (sourceRootNode != null &&
            MathX.Distance(sourceRootNode.LocalPosition, instanceRoot.GlobalPosition) < 0.001f)
        {
            instanceRoot.LocalPosition = float3.Zero;
            instanceRoot.LocalRotation = floatQ.Identity;
            instanceRoot.LocalScale = float3.One;
            sourceRootNode.LocalPosition = position;
            sourceRootNode.LocalRotation = rotation;
            sourceRootNode.LocalScale = scale;
            UniLog.Log($"primary FBX root transform override applied to source node: {sourceRootNode.Name}");
        }
        UniLog.Log($"primary FBX prefab hierarchy applied: {instanceRoot.Name} -> {parent.Name}");
    }

    private static void CollapsePrimaryFbxWrapper(Slot importRoot, Vrchat.VrchatAvatar avatar,
        Dictionary<string, Slot> importedFbxRoots, Dictionary<Slot, string> sources,
        Dictionary<Slot, string> paths)
    {
        if (!importedFbxRoots.TryGetValue(avatar.FbxGuid, out Slot primaryRoot) ||
            primaryRoot == importRoot ||
            primaryRoot.Parent != importRoot)
        {
            return;
        }

        // An inactive model instance needs its own slot. Moving its override to the
        // avatar root would also deactivate sibling models and avatar components.
        if (avatar.HierarchyActiveStates.Any(entry => !entry.Value && entry.Key.PrefabGuid == null &&
                entry.Key.Path == "" && entry.Key.FbxGuid == avatar.FbxGuid))
            return;

        foreach (Slot child in primaryRoot.Children.ToList())
        {
            float3 position = child.GlobalPosition;
            floatQ rotation = child.GlobalRotation;
            float3 scale = child.GlobalScale;
            child.Parent = importRoot;
            child.GlobalPosition = position;
            child.GlobalRotation = rotation;
            child.GlobalScale = scale;
        }
        UniLog.Log($"primary FBX wrapper collapsed: {primaryRoot.Name}");
        Vrchat.VrchatSceneSetup.RemapImportedRoot(primaryRoot, importRoot, importedFbxRoots, sources, paths);
        primaryRoot.Destroy();
    }

    private static void AlignVrchatImportUp(Slot importRoot, VrmModel model,
        IReadOnlyDictionary<int, Slot> nodeSlots = null)
    {
        if (!model.HumanBones.TryGetValue("hips", out int hipsIndex) ||
            !model.HumanBones.TryGetValue("head", out int headIndex))
        {
            return;
        }

        Dictionary<string, Slot> slots = SlotIndex.Build(importRoot);
        Slot hips = AvatarSetup.ResolveModelNode(model, hipsIndex, slots, nodeSlots);
        Slot head = AvatarSetup.ResolveModelNode(model, headIndex, slots, nodeSlots);
        if (hips == null || head == null)
        {
            return;
        }

        float3 importedUp = (head.GlobalPosition - hips.GlobalPosition).Normalized;
        var from = new System.Numerics.Vector3(importedUp.x, importedUp.y, importedUp.z);
        var to = System.Numerics.Vector3.UnitY;
        float dot = Math.Clamp(System.Numerics.Vector3.Dot(from, to), -1f, 1f);
        if (dot > 0.9999f)
        {
            return;
        }

        System.Numerics.Vector3 axis = System.Numerics.Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-8f)
        {
            axis = System.Numerics.Vector3.UnitX;
        }
        else
        {
            axis = System.Numerics.Vector3.Normalize(axis);
        }

        float angle = MathF.Acos(dot);
        System.Numerics.Quaternion q = System.Numerics.Quaternion.CreateFromAxisAngle(axis, angle);
        importRoot.GlobalRotation = new floatQ(q.X, q.Y, q.Z, q.W) * importRoot.GlobalRotation;
        UniLog.Log($"FBX import up alignment: rotated {angle * 180f / MathF.PI:F1} degrees " +
                   $"from ({from.X:F3}, {from.Y:F3}, {from.Z:F3}) to Y+");
    }

    private static void RemoveImportAlignment(Slot importRoot, Slot root, Dictionary<string, Slot> modelRoots,
        Dictionary<Slot, string> sources, Dictionary<Slot, string> paths)
    {
        foreach (Slot child in importRoot.Children.ToList())
        {
            float3 position = child.GlobalPosition;
            floatQ rotation = child.GlobalRotation;
            float3 scale = child.GlobalScale;
            child.Parent = root;
            child.GlobalPosition = position;
            child.GlobalRotation = rotation;
            child.GlobalScale = scale;
        }
        Vrchat.VrchatSceneSetup.RemapImportedRoot(importRoot, root, modelRoots, sources, paths);
        importRoot.Destroy();
    }

    private static void CollapseAssimpFbxTransformBones(Slot root)
    {
        int collapsed = 0;
        bool changed;
        do
        {
            changed = false;
            foreach (Slot slot in EnumerateSlots(root).ToList())
            {
                if (slot == root || slot.IsDestroyed || !IsAssimpFbxTransformBone(slot.Name))
                {
                    continue;
                }
                List<Slot> children = slot.Children.ToList();
                if (children.Count != 1 || slot.Parent == null)
                {
                    continue;
                }

                Slot child = children[0];
                float3 position = child.GlobalPosition;
                floatQ rotation = child.GlobalRotation;
                float3 scale = child.GlobalScale;
                child.Parent = slot.Parent;
                child.GlobalPosition = position;
                child.GlobalRotation = rotation;
                child.GlobalScale = scale;
                slot.Destroy();
                collapsed++;
                changed = true;
            }
        } while (changed);

        if (collapsed > 0)
        {
            UniLog.Log($"Assimp FBX transform bones collapsed: {collapsed}");
        }
    }

    private static bool IsAssimpFbxTransformBone(string name)
        => name != null && name.Contains("_$AssimpFbx$_", StringComparison.Ordinal);

    private static IEnumerable<Slot> EnumerateSlots(Slot root)
    {
        yield return root;
        foreach (Slot child in root.Children)
        {
            foreach (Slot descendant in EnumerateSlots(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>
    /// Extracts the VRM's embedded thumbnail image, imports it as a Resonite texture asset and
    /// attaches an <see cref="ItemTextureThumbnailSource"/> to the package root so it shows up as
    /// the inventory/item thumbnail. A missing or unextractable thumbnail is non-fatal.
    /// </summary>
    private static async Task SetupThumbnail(Slot root, Slot assetsSlot, VrmModel vrm, string vrmPath)
    {
        if (!vrm.ThumbnailImageIndex.HasValue)
        {
            UniLog.Log("サムネイル: VRMにサムネイル画像が含まれていません。スキップします。");
            return;
        }

        int imageIndex = vrm.ThumbnailImageIndex.Value;
        Engine engine = root.Engine;
        Uri uri = null;
        string extension = null;
        try
        {
            await default(ToBackground);
            (byte[] data, string ext) = VrmParser.ExtractImage(vrmPath, imageIndex);
            extension = ext;
            string tempFile = engine.LocalDB.GetTempFilePath(ext);
            await File.WriteAllBytesAsync(tempFile, data);
            uri = await engine.LocalDB.ImportLocalAssetAsync(tempFile, LocalDB.ImportLocation.Move);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"サムネイル: 画像 {imageIndex} の抽出/取り込みに失敗しました: {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null)
        {
            return;
        }

        Slot thumbnailSlot = assetsSlot.AddSlot("Thumbnail");
        StaticTexture2D texture = thumbnailSlot.AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;

        ItemTextureThumbnailSource source = root.AttachComponent<ItemTextureThumbnailSource>();
        source.Texture.Target = texture;

        UniLog.Log($"サムネイル: 画像 {imageIndex} ({extension}) をアイテムサムネイルに設定しました。");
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

    private static async Task<string> ExportPackage(World world, Slot root, Slot assetsSlot, string outputPath, PackageOutput packages)
    {
        OrganizeAssets(root, assetsSlot);
        var avatarRootVariable = root.GetComponents<DynamicReferenceVariable<Slot>>()
            .FirstOrDefault(v => v.VariableName.Value == "modular_avatar/AvatarRoot");
        if (avatarRootVariable != null)
            UniLog.Log($"Export AvatarRoot reference: linked={avatarRootVariable.Reference.Target == root}");
        SavedGraph graph = root.SaveObject(DependencyHandling.CollectAssets);
        string ownerId = world.LocalUser.UserID ?? world.LocalUser.MachineID;
        SkyFrost.Base.Record record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(root.Name, ownerId, null);
        await default(ToBackground);
        string savedPath = await packages.WriteAsync(outputPath, stream =>
            PackageCreator.BuildPackage(world.Engine, record, graph, stream, includeVariants: false));
        await default(ToWorld);
        return savedPath;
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

internal sealed class TeeTextWriter : TextWriter
{
    private readonly TextWriter _primary;
    private TextWriter _secondary;
    private readonly object _gate = new();

    public TeeTextWriter(TextWriter primary, TextWriter secondary)
    {
        _primary = primary;
        _secondary = secondary;
    }

    public override System.Text.Encoding Encoding => _primary.Encoding;

    public override void Write(char value)
    {
        lock (_gate)
        {
            _primary.Write(value);
            _secondary?.Write(value);
        }
    }

    public override void Write(string value)
    {
        lock (_gate)
        {
            _primary.Write(value);
            _secondary?.Write(value);
        }
    }

    public override void WriteLine(string value)
    {
        lock (_gate)
        {
            _primary.WriteLine(value);
            _secondary?.WriteLine(value);
        }
    }

    public override void Flush()
    {
        lock (_gate)
        {
            _primary.Flush();
            _secondary?.Flush();
        }
    }

    protected override void Dispose(bool disposing)
    {
        // Console callers may still hold a reference to this tee after Console.SetOut.
        // Keep forwarding to the original console, but never touch the closed log again.
        lock (_gate) _secondary = null;
        base.Dispose(disposing);
    }
}
