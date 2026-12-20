using Elements.Core;
using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

public static partial class Converter
{
    private sealed record PreparedFbx(string Primary, List<(string Path, VrchatFbxAsset Asset)> Additional);

    private static PreparedFbx PrepareFbx(VrchatAvatar avatar, string displayName, string workDirectory)
    {
        // Resonite selects the importer by extension. Extracted package files are named "asset".
        string fbxPath = Path.Combine(workDirectory, SanitizeFileName(displayName) + ".fbx");
        File.Copy(avatar.FbxPath, fbxPath, overwrite: true);
        var additionalFbxPaths = new List<(string Path, VrchatFbxAsset Asset)>();
        for (int i = 0; i < avatar.AdditionalFbxs.Count; i++)
        {
            VrchatFbxAsset additional = avatar.AdditionalFbxs[i];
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
        return new(fbxPath, additionalFbxPaths);
    }

    private sealed class PrefabImport(Slot root, VrchatAvatar avatar, Unity.UnityPackage package)
    {
        private readonly Dictionary<string, Slot> importedFbxRoots = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<Slot> replacedTemplateSlots = [];
        private Dictionary<Slot, string> importedMeshSources, importedNodePaths;
        private Dictionary<string, Slot> authoredObjects, prefabSlots;
        private Slot descriptorRoot;
        private VrchatSkinRetargeter skins;
        public VrchatMergeTrace MergeTrace { get; private set; }

        public float3? ViewPosition { get; private set; }
        public Func<Slot, float> MetersPerUnit { get; private set; }
        public Dictionary<Slot, IReadOnlyList<Slot>> PhysicsOrder { get; private set; }

        private Slot Resolve(VrchatBoneTarget target) =>
            VrchatSceneSetup.ResolveImportedTarget(target, importedMeshSources, importedNodePaths, prefabSlots);

        public async Task<AvatarSceneInput> Load(PreparedFbx files, Slot assetsSlot, AvatarModel model,
            ConversionOptions options, ConversionProfile profile)
        {
            var (fbxPath, additionalFbxPaths) = files;
            Slot importRoot = root.AddSlot("FBX Import Alignment");
            Slot primaryFbxRoot = importRoot.AddSlot(avatar.FbxInstanceName
                ?? Path.GetFileNameWithoutExtension(avatar.PrefabPath));
            importedFbxRoots[avatar.FbxGuid] = primaryFbxRoot;

            Report(ConversionStage.LoadingMeshes);
            Console.WriteLine("FBXをインポート中...");
            await ImportModel(fbxPath, primaryFbxRoot, assetsSlot, options.ImportTimeoutSeconds, unityFbx: true);
            await default(ToWorld);
            profile?.Mark("import-primary-fbx");

            for (int i = 0; i < additionalFbxPaths.Count; i++)
            {
                (string path, VrchatFbxAsset additional) = additionalFbxPaths[i];
                Slot additionalRoot = importRoot.AddSlot(additional.InstanceName ?? $"Additional FBX {i + 1}");
                importedFbxRoots[additional.Guid] = additionalRoot;

                Console.WriteLine($"追加FBXをインポート中... ({i + 1}/{additionalFbxPaths.Count})");
                await ImportModel(path, additionalRoot, assetsSlot, options.ImportTimeoutSeconds, unityFbx: true);
                await default(ToWorld);
                profile?.Mark($"import-additional-fbx-{i + 1}");
            }

            // Capture model identity before wrappers are collapsed or moved. Instance names
            // are not unique (different clothing models may both be named "armature.1").
            importedMeshSources = VrchatSceneSetup.CaptureImportedObjects(importedFbxRoots);
            importedNodePaths = VrchatSceneSetup.CaptureImportedPaths(importedFbxRoots);
            await VrchatGeneratedMeshes.AddTemplates(importRoot, assetsSlot, avatar, importedMeshSources, importedNodePaths);

            (descriptorRoot, skins) = ApplyVrchatPrefabHierarchy(importRoot, avatar, importedFbxRoots,
                importedMeshSources, importedNodePaths, out authoredObjects, out prefabSlots,
                replacedTemplateSlots);
            var alignmentNodes = model.HumanBones.Values.Distinct().Where(model.NodeTargets.ContainsKey)
                .ToDictionary(index => index, index => Resolve(model.NodeTargets[index]));
            // Saved Unity skeleton poses already use Unity's world axes. Inferring
            // up from hips/head would straighten an intentionally authored lean.
            bool authoredPrimaryPose = avatar.HasUnpackedRootPlacement && avatar.AuthoredBoneTransforms.Keys.Any(
                target => target.FbxGuid == avatar.FbxGuid &&
                    !Unity.UnityModelPath.Normalize(target.Path).Contains('/'));
            if (!authoredPrimaryPose)
                AlignVrchatImportUp(importRoot, model, alignmentNodes);
            // Resolve the descriptor origin after model alignment, adding the SDK's
            // already-Unity-axis offset before its wrapper is collapsed.
            ViewPosition = VrchatSceneSetup.ResolveViewPosition(avatar, descriptorRoot);
            CollapsePrimaryFbxWrapper(importRoot, avatar, importedFbxRoots, importedMeshSources, importedNodePaths);
            RemoveImportAlignment(importRoot, root, importedFbxRoots, importedMeshSources, importedNodePaths);
            profile?.Mark("prefab-hierarchy");

            Console.WriteLine("アセットの読み込みを待機中...");
            await WaitForAssets(assetsSlot);
            profile?.Mark("import-assets-ready");

            // Unity may fold the model root while Assimp retains an extra node. Keep this
            // animation basis separate from descriptor placement and physical transforms.
            Slot expressionRoot = avatar.ExpressionRootTarget == null ? descriptorRoot :
                Resolve(avatar.ExpressionRootTarget) ?? descriptorRoot;
            expressionRoot = VrchatSceneSetup.ExpressionBindingRoot(avatar, expressionRoot);
            int repairedBlendshapeMeshes = await VrchatBlendShapeRepair.Apply(root, avatar,
                importedMeshSources, authoredObjects, importedNodePaths, expressionRoot, prefabSlots);
            profile?.Mark("blendshape-repair");
            if (repairedBlendshapeMeshes > 0)
            {
                await WaitForAssets(assetsSlot);
            }
            profile?.Mark("repaired-assets-ready");
            await VrchatBlendShapeNormals.Apply(root, assetsSlot, avatar, package,
                importedMeshSources, authoredObjects);
            profile?.Mark("blendshape-normals");
            var weights = VrchatSceneSetup.InitialWeights(root, avatar, importedMeshSources, authoredObjects, importedNodePaths);

            // Drop meshes the selected prefab deleted from the shared FBX, before any setup runs.
            // Finish asset reloads first: deleting their last renderer can unload providers.
            VrchatSceneSetup.RemoveEditorOnlyObjects(avatar, importedMeshSources, importedNodePaths);
            VrchatSceneSetup.RemoveDeletedMeshes(root, avatar, importedMeshSources, authoredObjects,
                importedNodePaths, replacedTemplateSlots);
            // Merge Armature matches effective Unity names (including prefix/suffix
            // overrides), while import filtering and identity resolution use source paths.
            VrchatSceneSetup.ApplyModelObjectNames(avatar, importedMeshSources, importedNodePaths);
            if (expressionRoot is { IsDestroyed: false })
            {
                var parts = new Stack<string>();
                for (Slot slot = expressionRoot; slot != null && slot != root; slot = slot.Parent) parts.Push(slot.Name);
                model.MeshBindingRootPath = string.Join("/", parts);
            }
            return AvatarSceneInput.FromImport(root, model, Resolve, weights);
        }

        public async Task ApplyModularAvatar(Dictionary<int, Slot> physicsNodes, bool hasChains)
        {
            if (Environment.GetEnvironmentVariable("RESOPON_TRACE_MODULAR_AVATAR") == "1")
            {
                MergeTrace = new VrchatMergeTrace(avatar, importedMeshSources);
                MergeTrace.CaptureImport(root, prefabSlots, authoredObjects, importedNodePaths, importedFbxRoots);
            }
            MetersPerUnit = hasChains || avatar.ModularBoneProxies.Any(p => p.MatchScale)
                ? VrchatSceneSetup.CaptureTransformUnits(root, avatar, importedMeshSources, authoredObjects) : null;
            var sourceOrder = avatar.ModularMergeArmatures.Count == 0 ? null : VrchatSceneSetup.ResolveHierarchyOrder(
                avatar, importedMeshSources, importedNodePaths, prefabSlots, importedFbxRoots);
            await VrchatSceneSetup.ApplyModularAvatar(root, avatar, physicsNodes,
                Resolve, descriptorRoot is { IsDestroyed: false } ? descriptorRoot : root, skins, MetersPerUnit, MergeTrace,
                sourceOrder);
            PhysicsOrder = !hasChains ? null : VrchatSceneSetup.ResolveHierarchyOrder(
                avatar, importedMeshSources, importedNodePaths, prefabSlots, importedFbxRoots);
            if (hasChains)
                VrchatSceneSetup.ExcludeUnusedSkeletonFromPhysics(root, avatar, importedMeshSources,
                    RetainedSlots(physicsNodes), PhysicsOrder);
        }

        public MaterialInput ProjectMaterials() => VrchatMaterialBuilder.Project(root, avatar, package,
            importedMeshSources, authoredObjects, importedNodePaths);

        public void ApplyState() => VrchatSceneSetup.Apply(root, avatar, importedMeshSources, authoredObjects,
            importedNodePaths, prefabSlots, importedFbxRoots);

        private IEnumerable<Slot> RetainedSlots(Dictionary<int, Slot> physicsNodes) =>
            prefabSlots.Values.Concat(authoredObjects.Values).Concat(physicsNodes.Values).Append(descriptorRoot)
                .Concat(avatar.AuthoredImportedBones.Select(Resolve));

        public void RemoveTemplates(Dictionary<int, Slot> physicsNodes)
        {
            var retainedAuthoredSlots = RetainedSlots(physicsNodes).ToArray();
            VrchatSceneSetup.RemoveUnusedSkeletonTemplateNodes(root, avatar, importedMeshSources, retainedAuthoredSlots);
            VrchatSceneSetup.RemoveEmptyMeshTemplates(root, replacedTemplateSlots, retainedAuthoredSlots);
            VrchatSceneSetup.RemoveUnusedMeshTemplateModels(root,
                avatar.AdditionalFbxs.Where(model => model.IsMeshTemplate && model.Guid != avatar.FbxGuid &&
                        importedFbxRoots.ContainsKey(model.Guid))
                    .ToDictionary(model => model.Guid, model => importedFbxRoots[model.Guid]),
                importedMeshSources, importedNodePaths,
                retainedAuthoredSlots);
        }

        public void FinalizeHierarchy()
        {
            VrchatSceneSetup.ApplyHierarchyOrder(avatar, importedMeshSources, importedNodePaths, prefabSlots, importedFbxRoots);
            VrchatHierarchyCleanup.CollapseUnpackedWrappers(root, avatar, descriptorRoot,
                importedFbxRoots.GetValueOrDefault(avatar.FbxGuid), importedMeshSources, importedNodePaths);
        }
    }
}
