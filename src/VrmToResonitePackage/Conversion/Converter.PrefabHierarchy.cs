using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

internal static partial class Converter
{
    private static (Slot DescriptorRoot, Vrchat.VrchatSkinRetargeter Skins) ApplyVrchatPrefabHierarchy(Slot importRoot, Vrchat.VrchatAvatar avatar,
        Dictionary<string, Slot> importedFbxRoots, Dictionary<Slot, string> importedMeshSources,
        Dictionary<Slot, string> importedNodePaths, out Dictionary<string, Slot> authoredObjects,
        out Dictionary<string, Slot> prefabSlots, HashSet<Slot> replacedTemplateSlots = null)
    {
        var slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        prefabSlots = slots;
        if (importedMeshSources.Count == 0)
            importedMeshSources = Vrchat.VrchatSceneSetup.CaptureImportedObjects(importedFbxRoots);
        if (importedNodePaths.Count == 0)
            importedNodePaths = Vrchat.VrchatSceneSetup.CaptureImportedPaths(importedFbxRoots);
        foreach (var model in avatar.ModelsInPlacementOrder())
        {
            if (model.Guid == null || !importedFbxRoots.TryGetValue(model.Guid, out var instanceRoot)) continue;
            float parentUnits = avatar.ImportScaleFor(model.ParentFbxGuid);
            Slot parent = ResolvePrefabParent(importRoot, new(model.ParentFbxGuid, model.ParentNodeName, model.ParentNodePath),
                model.ParentTransforms, importedFbxRoots, slots, importedMeshSources, importedNodePaths, parentUnits);
            instanceRoot.Parent = parent;
            if (!string.IsNullOrEmpty(model.InstanceName)) instanceRoot.Name = model.InstanceName;

            // Convert the authored translation and model units at the parent FBX boundary.
            float3 position = new float3(model.LocalPosition.X, model.LocalPosition.Y, model.LocalPosition.Z) / parentUnits;
            floatQ rotation = new(model.LocalRotation.X, model.LocalRotation.Y, model.LocalRotation.Z, model.LocalRotation.W);
            float3 scale = new float3(model.LocalScale.X, model.LocalScale.Y, model.LocalScale.Z) * (model.ImportScale / parentUnits);
            instanceRoot.LocalPosition = position;
            instanceRoot.LocalRotation = rotation;
            instanceRoot.LocalScale = scale;

            bool unityRoot = IsUnityRootNode(model.TransformNodeName);
            // Search the imported model below the wrapper. The prefab can name the wrapper RootNode too.
            Slot sourceNode = null;
            if (unityRoot) sourceNode = instanceRoot.Children.FirstOrDefault(child => IsUnityRootNode(child.Name));
            else if (!string.IsNullOrEmpty(model.TransformNodeName))
                sourceNode = instanceRoot.FindChild(model.TransformNodeName, matchSubstring: false, ignoreCase: false);
            if (sourceNode != null &&
                (unityRoot || MathX.Distance(sourceNode.LocalPosition, instanceRoot.GlobalPosition) < 0.001f))
            {
                instanceRoot.LocalPosition = float3.Zero;
                instanceRoot.LocalRotation = floatQ.Identity;
                instanceRoot.LocalScale = float3.One;
                sourceNode.LocalPosition = position;
                sourceNode.LocalRotation = rotation;
                sourceNode.LocalScale = scale;
                if (unityRoot && model != avatar.PrimaryFbx)
                {
                    Vrchat.VrchatSceneSetup.RemapImportedRoot(instanceRoot, sourceNode, importedFbxRoots,
                        importedMeshSources, importedNodePaths);
                    CollapseAdditionalFbxWrapper(instanceRoot, sourceNode, parent, model.InstanceName);
                }
            }
            UniLog.Log($"prefab階層を適用: {model.InstanceName ?? model.Guid} -> {parent.Name}");
        }
        var meshBuild = Vrchat.VrchatSceneSetup.InstantiateMeshCopies(avatar, importedMeshSources, copy =>
            ResolvePrefabParent(importRoot, new(copy.ParentFbxGuid, copy.ParentName, copy.ParentNodePath), copy.ParentTransforms,
                importedFbxRoots, slots, importedMeshSources, importedNodePaths, avatar.ImportScaleFor(copy.ParentFbxGuid)), importedNodePaths, slots, replacedTemplateSlots);
        authoredObjects = meshBuild.AuthoredObjects;
        foreach (var placement in avatar.PhysicsPlacements)
            ResolvePrefabParent(importRoot, new(placement.ParentFbxGuid, placement.ParentName, placement.ParentNodePath), placement.Transforms,
                importedFbxRoots, slots, importedMeshSources, importedNodePaths, avatar.ImportScaleFor(placement.ParentFbxGuid));
        var skins = meshBuild.Bind();
        // Placement may reset an additional model's single payload. Override only
        // afterward, with Assimp helpers folded but primary placement/unit factors
        // still on its wrapper. A later override would erase those folded factors.
        CollapseAssimpFbxTransformBones(importRoot);
        Vrchat.VrchatSceneSetup.ApplyModelObjectTransforms(avatar, importedMeshSources, importedNodePaths);
        Vrchat.VrchatSceneSetup.ApplyAuthoredBoneTransforms(avatar, importedMeshSources, importedNodePaths, slots);
        Slot descriptorRoot = authoredObjects.GetValueOrDefault(avatar.DescriptorRootKey ?? "") ??
            avatar.MeshCopies.SelectMany(copy => copy.ParentTransforms).Where(t => t.GameObjectKey == avatar.DescriptorRootKey)
                .Select(t => slots.GetValueOrDefault(t.Key)).FirstOrDefault(slot => slot != null) ??
            Vrchat.VrchatSceneSetup.ResolveImportedTarget(avatar.DescriptorRootTarget, importedMeshSources, importedNodePaths, slots);
        return (descriptorRoot, skins);
    }

    private static bool IsUnityRootNode(string nodeName)
        => string.Equals(nodeName, "RootNode", StringComparison.Ordinal) ||
           string.Equals(nodeName, "//RootNode", StringComparison.Ordinal);

    private static Slot ResolvePrefabParent(Slot importRoot, Vrchat.VrchatBoneTarget target,
        IReadOnlyList<Vrchat.VrchatPrefabTransform> parentTransforms,
        Dictionary<string, Slot> importedFbxRoots, Dictionary<string, Slot> prefabSlots,
        IReadOnlyDictionary<Slot, string> importedSources, IReadOnlyDictionary<Slot, string> importedPaths,
        float parentUnits = 1f)
    {
        Slot parent = importRoot;
        if (target?.FbxGuid != null && importedFbxRoots.TryGetValue(target.FbxGuid, out Slot parentFbxRoot))
        {
            // Older importer metadata can supply only a name. Resolve it within the
            // captured FBX occurrence, even after other models have been parented beneath it.
            string path = target.Path ?? (IsUnityRootNode(target.Name) ? "" : null);
            if (path != null || target.Name != null)
            {
                parent = Vrchat.VrchatSceneSetup.ResolveImportedTarget(target with { Path = path }, importedSources, importedPaths);
                if (parent == null && (path == null || Unity.UnityModelPath.Normalize(path) != ""))
                    throw new InvalidDataException($"Cannot uniquely resolve FBX placement parent: {target.FbxGuid}/{path ?? target.Name}");
                parent ??= parentFbxRoot;
            }
        }

        foreach (Vrchat.VrchatPrefabTransform transform in parentTransforms)
        {
            if (transform.ImportedBone != null)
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

    private static void CollapseAdditionalFbxWrapper(Slot wrapper, Slot rootNode, Slot parent, string instanceName)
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
        ResetSinglePayloadTransform(rootNode);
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
}
