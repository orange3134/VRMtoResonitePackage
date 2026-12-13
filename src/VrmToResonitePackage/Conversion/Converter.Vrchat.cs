using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

public static partial class Converter
{
    private static AvatarSetupOptions VrchatSetupOptions(ConversionOptions options)
    {
        var setup = new AvatarSetupOptions
        {
            FaceTracking = options.FaceTracking,
            Protect = !options.NoProtection,
            DefaultUserScale = options.DefaultUserScale,
            ViewForward = options.ViewForward,
            ViewUp = options.ViewUp,
        };
        if (options.NearClip.HasValue) setup.NearClip = options.NearClip.Value;
        return setup;
    }

    private static async Task BuildVrchatExpressions(Slot root, Vrchat.VrchatAvatar avatar,
        BlendshapeResolver resolver, ConversionOptions options)
    {
        Vrchat.VrchatExpressionDetection.FilterFaceCurves(avatar.Expressions,
            resolver.ExpressionFaceValues(avatar.Expressions.Clips.SelectMany(c => c.Curves).Select(c => c.Binding)));
        await Expressions.ExpressionSystemSetup.BuildAsync(root, avatar.Expressions, resolver.ResolveExpression,
            !options.NoExpressionMenu, resolver.InitialWeight);
    }

    /// <summary>
    /// Converts a VRChat avatar packaged as a .unitypackage: extracts it, parses the primary
    /// avatar (VRCAvatarDescriptor + PhysBones + liltoon material assignments), imports the FBX
    /// through Resonite's importer, then reuses the same rig/viseme/blink/spring setup as VRM via
    /// an adapter, and builds liltoon-derived XiexeToon materials.
    /// </summary>
    private static async Task<string> ConvertVrchat(World world, string packagePath, ConversionOptions options, PackageOutput packages)
    {
        using var profile = ConversionProfile.Start("vrchat");
        using Unity.UnityPackage package = Unity.UnityPackage.Open(packagePath);
        profile?.Mark("package-open");
        Vrchat.VrchatDiagnostics.LogPackageSummary(package, packagePath);
        Vrchat.VrchatAvatar avatar = null;
        try
        {
            avatar = Vrchat.VrchatAvatarParser.Parse(package, options.AvatarName, options.AvatarId);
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
        try { await WithWorkingDirectory(options, ConvertModels).ConfigureAwait(false); }
        catch (Exception ex)
        {
            Vrchat.VrchatDiagnostics.LogFailureDiagnostics(package, avatar, ex);
            throw;
        }

        if (!File.Exists(outputPath))
        {
            throw new IOException($"パッケージが出力されませんでした: {outputPath}");
        }
        return outputPath;

        async Task ConvertModels(string workDirectory)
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
            await WithAvatarRoot(world, displayName, async root =>
            {
                Slot assetsSlot = root.AddSlot("Assets");

                Slot importRoot = root.AddSlot("FBX Import Alignment");
                var importedFbxRoots = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);
                Slot primaryFbxRoot = importRoot.AddSlot(avatar.FbxInstanceName
                    ?? Path.GetFileNameWithoutExtension(avatar.PrefabPath));
                importedFbxRoots[avatar.FbxGuid] = primaryFbxRoot;

                Console.WriteLine("FBXをインポート中...");
                await ImportModel(fbxPath, primaryFbxRoot, assetsSlot, options.ImportTimeoutSeconds, unityFbx: true);
                await default(ToWorld);
                profile?.Mark("import-primary-fbx");

                for (int i = 0; i < additionalFbxPaths.Count; i++)
                {
                    (string path, Vrchat.VrchatFbxAsset additional) = additionalFbxPaths[i];
                    Slot additionalRoot = importRoot.AddSlot(additional.InstanceName ?? $"Additional FBX {i + 1}");
                    importedFbxRoots[additional.Guid] = additionalRoot;

                    Console.WriteLine($"追加FBXをインポート中... ({i + 1}/{additionalFbxPaths.Count})");
                    await ImportModel(path, additionalRoot, assetsSlot, options.ImportTimeoutSeconds, unityFbx: true);
                    await default(ToWorld);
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
                var metersPerUnit = model.SpringChains.Count > 0 || avatar.ModularBoneProxies.Any(p => p.MatchScale)
                    ? Vrchat.VrchatSceneSetup.CaptureTransformUnits(root, avatar, importedMeshSources, authoredObjects) : null;
                await Vrchat.VrchatSceneSetup.ApplyModularAvatar(root, avatar, physicsNodes,
                    target => Vrchat.VrchatSceneSetup.ResolveImportedTarget(target, importedMeshSources,
                        importedNodePaths, prefabSlots), descriptorRoot is { IsDestroyed: false } ? descriptorRoot : root, skins, metersPerUnit);
                profile?.Mark("scene-and-modular-avatar");
                var physicsOrder = model.SpringChains.Count == 0 ? null : Vrchat.VrchatSceneSetup.ResolveHierarchyOrder(
                    avatar, importedMeshSources, importedNodePaths, prefabSlots, importedFbxRoots);
                var attachSpringBones = SpringBoneSetup.Prepare(root, model, physicsNodes, metersPerUnit, physicsOrder);

                if (options.NoAvatar)
                {
                    await Vrchat.VrchatMaterialBuilder.Apply(root, assetsSlot, avatar, package, importedMeshSources, authoredObjects, importedNodePaths,
                        options.TransparentCutoutMaterials);
                    profile?.Mark("materials");
                }
                else
                {
                    Console.WriteLine("アバターをセットアップ中...");
                    var setupOptions = VrchatSetupOptions(options);
                    setupOptions.ViewPosition = viewPosition;
                    setupOptions.RigViewpoint = avatar.RigViewpoint;
                    AvatarSetup.Build(root, assetsSlot, model, setupOptions, faceResolver, physicsNodes);
                    profile?.Mark("avatar-setup");
                    await Vrchat.VrchatMaterialBuilder.Apply(root, assetsSlot, avatar, package, importedMeshSources, authoredObjects, importedNodePaths,
                        options.TransparentCutoutMaterials);
                    profile?.Mark("materials");
                    await AvatarSetup.ApplyFirstPersonAutoAsync(root, assetsSlot, model, physicsNodes);
                    profile?.Mark("first-person");
                }
                // Reflect prefab-authored scene state (inactive GameObjects, initial blendshape weights).
                Vrchat.VrchatSceneSetup.Apply(root, avatar, importedMeshSources, authoredObjects, importedNodePaths, prefabSlots, importedFbxRoots);
                attachSpringBones();
                faceResolver.ApplyInitialOverrides(faceInitialValues);
                profile?.Mark("physics-and-scene-state");

                if (!options.NoAvatar)
                {
                    await BuildVrchatExpressions(root, avatar, faceResolver, options);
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
    }
}
