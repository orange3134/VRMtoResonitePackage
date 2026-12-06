using Elements.Core;
using FrooxEngine;

namespace VrmToResonitePackage.Vrchat;

/// <summary>
/// Applies prefab-authored scene state that the FBX import cannot carry: GameObjects that start
/// inactive (costume swaps etc.) and SkinnedMeshRenderer blendshape weights that are non-zero by
/// default. Both are matched to the imported hierarchy by GameObject/slot name.
/// </summary>
internal static class VrchatSceneSetup
{
    internal static Slot ExpressionBindingRoot(VrchatAvatar avatar, Slot root)
    {
        if (!avatar.HasUnpackedRootPlacement || avatar.ExpressionRootTarget != null) return root;
        // Preserve the animation basis from before skeleton root placement. If authored
        // copies/physics already reproduce the descriptor, paths are strict. Otherwise
        // the descriptor exists only for this new placement and imported FBX ancestors
        // still require the existing unique-suffix matching (also for copies on bones).
        bool IsDescriptor(VrchatPrefabTransform transform) => avatar.DescriptorRootKey != null &&
            transform.GameObjectKey == avatar.DescriptorRootKey ||
            avatar.DescriptorRootTarget is { PrefabGuid: not null } target &&
            transform.Key == $"{target.PrefabGuid}:{target.TransformFileId}";
        bool authoredDescriptor = avatar.MeshCopies.Any(copy =>
            copy.Transform != null && IsDescriptor(copy.Transform) || copy.ParentTransforms.Any(IsDescriptor)) ||
            avatar.PhysicsPlacements.Any(placement => placement.Transforms.Any(IsDescriptor));
        return authoredDescriptor ? root : null;
    }

    internal static float3? ResolveViewPosition(VrchatAvatar avatar, Slot descriptorRoot)
    {
        if (avatar.ViewPosition is not { } view || descriptorRoot == null || descriptorRoot.IsDestroyed)
            return null;

        // VRC_AvatarDescriptor.OnDrawGizmosSelected uses transform.position + ViewPosition,
        // not TransformPoint: this is an unscaled Unity-world-axis offset in meters.
        // FBX alignment corrects source model axes into Unity's axes. The descriptor
        // offset is already in Unity axes, so rotating it again puts Z-up models'
        // viewpoints beside the feet. Only the origin follows imported placement.
        float3 position = descriptorRoot.GlobalPosition + new float3(view.X, view.Y, view.Z);
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) return null;
        UniLog.Log($"VRChat authored viewpoint: position={position}, descriptor={descriptorRoot.Name}, worldOffset={view}");
        return position;
    }

    internal sealed class MeshCopyBuild
    {
        private Func<VrchatSkinRetargeter> _bind;
        public Dictionary<string, Slot> AuthoredObjects { get; }
        internal MeshCopyBuild(Dictionary<string, Slot> objects, Func<VrchatSkinRetargeter> bind)
        {
            AuthoredObjects = objects;
            _bind = bind;
        }

        public VrchatSkinRetargeter Bind()
        {
            var bind = _bind ?? throw new InvalidOperationException("Mesh copies have already been bound.");
            _bind = null;
            return bind();
        }
    }

    public static MeshCopyBuild InstantiateMeshCopies(VrchatAvatar avatar, Dictionary<Slot, string> sources,
        Func<VrchatMeshCopy, Slot> resolveParent, IReadOnlyDictionary<Slot, string> importedPaths,
        Dictionary<string, Slot> prefabSlots = null,
        HashSet<Slot> replacedTemplateSlots = null)
    {
        prefabSlots ??= new(StringComparer.Ordinal);
        var importedSources = sources.ToArray();
        var authoredObjects = new Dictionary<string, Slot>();
        var copies = new List<(VrchatMeshCopy Copy, Slot Slot)>();
        var sourceBoneIndices = new Dictionary<Slot, int[]>();
        var staticScaleCorrections = new Dictionary<Slot, float>();
        var replacedRenderers = new HashSet<MeshRenderer>();
        var skins = new VrchatSkinRetargeter();
        foreach (VrchatMeshCopy copy in avatar.MeshCopies)
        {
            var matchesBySource = importedSources.Where(entry => !entry.Key.IsDestroyed && entry.Value == copy.FbxGuid &&
                entry.Key.GetComponent<MeshRenderer>() != null &&
                (!copy.IsSkinned || entry.Key.GetComponent<SkinnedMeshRenderer>() != null) &&
                (copy.SourcePath != null
                    ? importedPaths.TryGetValue(entry.Key, out string path) &&
                      ImportedPathMatches(path, copy.SourcePath)
                    : entry.Key.Name == copy.SourceName)).Select(entry => entry.Key).ToArray();
            if (matchesBySource.Length > 1)
                throw new InvalidDataException($"Ambiguous prefab mesh copy source: {copy.Name} <- {copy.SourcePath ?? copy.SourceName}");
            Slot source = matchesBySource.SingleOrDefault();
            if (source == null)
            {
                UniLog.Warning($"Prefab mesh copy source missing: {copy.Name} <- {copy.SourceName}");
                continue;
            }
            if (copy.ReplaceSourceRenderer) replacedRenderers.Add(source.GetComponent<MeshRenderer>());
            // Duplicate the renderer slot, retaining external mesh, material and skeleton references.
            Slot duplicate = source.Duplicate(source.Parent, settings: new DuplicationSettings
            {
                SlotFilter = slot => slot == source,
            });
            copies.Add((copy, duplicate));
            if (copy.IsSkinned && !copy.RendererRemoved && copy.SourceBoneNames.Count > 0)
            {
                // LimitBoneWeights can discard unused bones, and material merging can
                // reorder them. Mesh indices address the imported mesh's table, whereas
                // prefab m_Bones addresses the original, unsplit FBX table.
                var mesh = source.GetComponent<SkinnedMeshRenderer>().Mesh.Asset?.Data
                    ?? throw new InvalidDataException($"Prefab skin mesh is not loaded: {copy.Name}");
                sourceBoneIndices[duplicate] = MapSourceBoneIndices(copy.SourceBoneNames,
                    Enumerable.Range(0, mesh.BoneCount).Select(i => mesh.GetBone(i).Name).ToArray());
            }
            duplicate.Name = copy.Name;
            if (copy.Transform?.GameObjectKey != null) authoredObjects[copy.Transform.GameObjectKey] = duplicate;
            duplicate.ActiveSelf = copy.Active;
            var meshRenderer = duplicate.GetComponent<MeshRenderer>();
            if (copy.RendererRemoved)
            {
                meshRenderer.Destroy();
                // Preserve the GameObject slot for children, descriptor and attachment paths.
                continue;
            }
            if (!copy.IsSkinned && meshRenderer is SkinnedMeshRenderer)
            {
                // Unity can use an imported skinned mesh as a static mesh.
                // Reproduce the authored component type while preserving its asset references.
                var mesh = meshRenderer.Mesh.Target;
                var materials = meshRenderer.Materials.ToArray();
                meshRenderer.Destroy();
                meshRenderer = duplicate.AttachComponent<MeshRenderer>();
                meshRenderer.Mesh.Target = mesh;
                foreach (var material in materials) meshRenderer.Materials.Add().Target = material;
            }
            meshRenderer.Enabled = copy.Enabled;
            foreach (Slot slot in EnumerateSlots(duplicate)) sources[slot] = copy.FbxGuid;
            UniLog.Log($"Prefab mesh copy: {copy.Name} <- {copy.SourceName} (fbx={copy.FbxGuid})");
        }
        // Register every authored renderer before resolving parents: a renderer can live on
        // the descriptor root and own other renderer objects, regardless of document order.
        foreach (var (copy, slot) in copies)
        {
            if (copy.Transform?.Key == null) continue;
            if (prefabSlots.TryGetValue(copy.Transform.Key, out Slot placeholder) && placeholder != slot)
            {
                // The mesh template can be in an FBX instance beneath this placeholder.
                // Detach its duplicate before moving that instance under the replacement.
                slot.SetParent(placeholder.Parent, false);
                foreach (Slot child in placeholder.Children.ToArray()) child.SetParent(slot, false);
                placeholder.Destroy();
            }
            prefabSlots[copy.Transform.Key] = slot;
        }
        foreach (var (copy, slot) in copies)
        {
            if (copy.Transform is not {} transform) continue;
            slot.Parent = resolveParent(copy);
            slot.LocalPosition = new float3(transform.LocalPosition.X, transform.LocalPosition.Y, transform.LocalPosition.Z) /
                avatar.ImportScaleFor(copy.ParentFbxGuid);
            slot.LocalRotation = new floatQ(transform.LocalRotation.X, transform.LocalRotation.Y, transform.LocalRotation.Z, transform.LocalRotation.W);
            slot.LocalScale = new float3(transform.LocalScale.X, transform.LocalScale.Y, transform.LocalScale.Z);
            // Static mesh vertices use their source units (meters for native meshes and primitives).
            if (!copy.IsSkinned && !copy.RendererRemoved)
            {
                float correction = avatar.ImportScaleFor(copy.FbxGuid) / avatar.ImportScaleFor(copy.ParentFbxGuid);
                if (!float.IsFinite(correction) || correction == 0)
                    throw new InvalidDataException($"Invalid prefab mesh import scale: {copy.Name}");
                slot.LocalScale *= correction;
                staticScaleCorrections[slot] = correction;
            }
        }
        // Return the placed objects before resolving skin references. The converter creates
        // all remaining authored hierarchy, then explicitly finishes the binding phase.
        return new MeshCopyBuild(authoredObjects, Bind);

        VrchatSkinRetargeter Bind()
        {
            var capturedSources = importedSources.ToDictionary(entry => entry.Key, entry => entry.Value);
            foreach (var (copy, slot) in copies)
            {
                var renderer = slot.GetComponent<SkinnedMeshRenderer>();
                for (int i = 0; i < (renderer?.Bones.Count ?? 0); i++)
                {
                    int sourceIndex = sourceBoneIndices.TryGetValue(slot, out var indices) ? indices[i] : i;
                    if (!copy.BoneTargets.TryGetValue(sourceIndex, out var target)) continue;
                    if (target.Name == null)
                    {
                        renderer.Bones[i] = null;
                        continue;
                    }
                    Slot bone = ResolveImportedTarget(target, capturedSources, importedPaths, prefabSlots);
                    if (bone != null)
                    {
                        // Bind poses produce points in the source bone's local units.
                        // An authored bone inherits the units of its nearest imported
                        // ancestor (or meters outside a model), even when its prefab
                        // name/path differs from the original FBX skeleton.
                        if (bone != renderer.Bones[i])
                        {
                            Slot ancestor = bone;
                            while (ancestor != null && !capturedSources.ContainsKey(ancestor))
                                ancestor = ancestor.Parent;
                            float targetUnits = ancestor == null ? 1f : avatar.ImportScaleFor(capturedSources[ancestor]);
                            float ratio = avatar.ImportScaleFor(copy.FbxGuid) / targetUnits;
                            if (!float.IsFinite(ratio) || ratio <= 0)
                                throw new InvalidDataException($"Invalid prefab skin import scale: {copy.Name} / {bone.Name}");
                            if (ratio != 1f)
                                skins.CorrectBindPose(renderer, i, float4x4.Scale(float3.One * ratio));
                        }
                        renderer.Bones[i] = bone;
                        continue;
                    }
                    // Unpacking loses the FBX identity of local transforms. A renamed bone's
                    // authored path cannot identify its original imported slot. Retain the
                    // copied skin's existing binding instead of guessing by name or aborting.
                    if (target.PrefabGuid != null && target.TransformFileId != 0 && renderer.Bones[i] != null)
                    {
                        UniLog.Warning($"Prefab bone keeps imported skin binding: {copy.Name} / {target.Name}");
                        continue;
                    }
                    throw new InvalidDataException($"複製メッシュのボーン参照を特定できません: {copy.Name} / {target.Name}");
                }
            }
            // Import units correct this renderer's mesh only. Unity-authored child transforms
            // must not inherit the extra factor, including attachments created before the copy.
            foreach (var (slot, correction) in staticScaleCorrections)
                foreach (Slot child in slot.Children)
                {
                    child.LocalPosition /= correction;
                    child.LocalScale /= correction;
                }
            // Unpacked prefabs explicitly describe their renderers. Keep imported bones and
            // slots as references, but do not also render the FBX template at its old location.
            foreach (var renderer in replacedRenderers)
            {
                for (Slot slot = renderer.Slot; slot != null && importedPaths.ContainsKey(slot); slot = slot.Parent)
                    replacedTemplateSlots?.Add(slot);
                renderer.Destroy();
            }
            return skins;
        }
    }

    internal static int[] MapSourceBoneIndices(IReadOnlyList<string> source, IReadOnlyList<string> imported)
    {
        // An unchanged table preserves distinct, identically named source bones.
        if (source.SequenceEqual(imported)) return Enumerable.Range(0, source.Count).ToArray();
        var byName = source.Select((name, index) => (name, index))
            .GroupBy(entry => entry.name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.index).ToArray(), StringComparer.Ordinal);
        return imported.Select(name =>
        {
            if (!byName.TryGetValue(name, out var matches) || matches.Length != 1)
                throw new InvalidDataException($"Cannot identify original prefab skin bone after import: {name}");
            return matches[0];
        }).ToArray();
    }

    public static void RemoveEmptyMeshTemplates(Slot root, IEnumerable<Slot> candidates,
        IEnumerable<Slot> authoredSlots)
    {
        // Only prune the replaced import templates and their import ancestors. Empty
        // authored objects, physics targets, bones and fields referenced by drivers remain.
        var retained = authoredSlots.Where(slot => slot != null).ToHashSet();
        retained.Add(root);
        var references = new List<IWorldElement>();
        foreach (var component in root.GetComponentsInChildren<Component>())
            component.GetReferencedObjects(references, assetRefOnly: false, persistentOnly: false);
        foreach (var reference in references)
            for (IWorldElement element = reference; element != null; element = element.Parent)
                if (element is Slot slot)
                {
                    retained.Add(slot);
                    break;
                }
        int removed = 0;
        foreach (Slot slot in candidates.Where(slot => !slot.IsDestroyed).OrderByDescending(Depth))
            if (!slot.IsDestroyed && !retained.Contains(slot) && slot.Children.Count == 0)
            {
                // ModelImporter leaves these registries on its wrapper even after all
                // template renderers were replaced and its bones were merged elsewhere.
                foreach (var rig in slot.GetComponents<Rig>())
                {
                    var bones = rig.Bones.Where(bone => bone != null && !bone.IsDestroyed).Distinct().ToArray();
                    if (bones.Any(bone => bone != root && !IsDescendantOf(bone, root))) continue;
                    var destinations = bones.Select(bone => (Bone: bone, Rig: OwningRig(bone, rig))).ToArray();
                    if (destinations.Any(entry => entry.Rig == null)) continue;
                    // Unmatched clothing helpers move to the body during Merge Armature.
                    // Preserve their registry entries with the rig that now contains them.
                    foreach (var entry in destinations)
                        if (!entry.Rig.Bones.Contains(entry.Bone)) entry.Rig.Bones.Add(entry.Bone);
                    rig.Destroy();
                }
                foreach (var relay in slot.GetComponents<MeshRendererMaterialRelay>())
                    if (!relay.Renderers.Any(renderer => renderer != null && !renderer.IsDestroyed)) relay.Destroy();
                if (slot.ComponentCount == 0)
                {
                    slot.Destroy();
                    removed++;
                }
            }
        if (removed > 0) UniLog.Log($"Removed {removed} empty imported mesh template slot(s).");

        Rig OwningRig(Slot bone, Rig source)
        {
            for (Slot parent = bone; parent != null; parent = parent.Parent)
            {
                var rigs = parent.GetComponents<Rig>().Where(rig => rig != source).ToArray();
                if (rigs.Length > 0) return rigs.Length == 1 ? rigs[0] : null;
            }
            // The primary FBX wrapper (and its Rig) can already have been collapsed.
            // Keep the surviving clothing helpers registered on the avatar in that case.
            return root.GetComponent<Rig>() ?? root.AttachComponent<Rig>();
        }
    }

    public static void RemoveUnusedMeshTemplateModels(Slot root, IReadOnlyDictionary<string, Slot> templateRoots,
        IReadOnlyDictionary<Slot, string> importedSources, IReadOnlyDictionary<Slot, string> importedPaths,
        IEnumerable<Slot> authoredSlots)
    {
        // Template imports can leave a complete skeleton after copies bind to another
        // model. Empty-slot pruning cannot remove that self-contained hierarchy: its Rig
        // registers its own bones. Only explicitly identified mesh-template imports qualify.
        var authored = authoredSlots.Where(slot => slot != null).ToHashSet();
        foreach (var (guid, template) in templateRoots)
        {
            if (template == null || template.IsDestroyed || template == root || !IsDescendantOf(template, root)) continue;
            var slots = EnumerateSlots(template).ToHashSet();
            if (slots.Any(slot => authored.Contains(slot) || !importedPaths.ContainsKey(slot) ||
                    !importedSources.TryGetValue(slot, out string source) || source != guid)) continue;
            var components = template.GetComponentsInChildren<Component>().ToArray();
            // Live renderers and any behavior beyond import registries remain meaningful.
            if (components.Any(component => component is not (Rig or MeshRendererMaterialRelay))) continue;
            if (components.OfType<Rig>().Any(rig => rig.Bones.Any(bone =>
                    bone != null && !bone.IsDestroyed && !slots.Contains(bone))) ||
                components.OfType<MeshRendererMaterialRelay>().Any(relay => relay.Renderers.Any(renderer =>
                    renderer != null && !renderer.IsDestroyed))) continue;

            var references = new List<IWorldElement>();
            foreach (var component in root.GetComponentsInChildren<Component>())
                if (!slots.Contains(component.Slot))
                    component.GetReferencedObjects(references, assetRefOnly: false, persistentOnly: false);
            bool referenced = references.Any(reference =>
            {
                for (IWorldElement element = reference; element != null; element = element.Parent)
                    if (element is Slot slot) return slots.Contains(slot);
                return false;
            });
            if (referenced) continue;
            UniLog.Log($"Removing unused mesh-template model: {template.Name} (fbx={guid}, slots={slots.Count})");
            template.Destroy();
        }
    }

    public static void RemoveUnusedSkeletonTemplateNodes(Slot root, VrchatAvatar avatar,
        IReadOnlyDictionary<Slot, string> importedSources, IEnumerable<Slot> authoredSlots)
    {
        // An unpacked prefab can reparent/rename entire skin branches. The original
        // uninstantiated FBX is a template, not another scene instance. Its unused
        // branches must not survive solely because the import Rig registers them.
        // Never apply this to real FBX instances, or infer deletion from a bone name.
        var retained = authoredSlots.Where(slot => slot != null && !slot.IsDestroyed).ToHashSet();
        retained.Add(root);
        var components = root.GetComponentsInChildren<Component>().ToArray();
        var rigs = components.OfType<Rig>().ToArray();
        var references = new List<IWorldElement>();
        foreach (var component in components)
            if (component is not Rig)
                component.GetReferencedObjects(references, assetRefOnly: false, persistentOnly: false);
        foreach (var reference in references)
        {
            // An explicitly referenced Rig is more than an import registry. Leave
            // its table and all of its bones intact for that consumer.
            for (IWorldElement element = reference; element != null; element = element.Parent)
            {
                if (element is Rig rig)
                    foreach (Slot bone in rig.Bones) if (bone != null) retained.Add(bone);
                if (element is Slot slot) { retained.Add(slot); break; }
            }
        }
        var candidates = importedSources.Where(pair => avatar.UninstantiatedFbxGuids.Contains(pair.Value) &&
                !pair.Key.IsDestroyed).Select(pair => pair.Key).OrderByDescending(Depth).ToArray();
        int removed = 0;
        foreach (Slot slot in candidates)
        {
            if (slot.IsDestroyed || retained.Contains(slot) || slot.Children.Count != 0 || slot.ComponentCount != 0) continue;
            foreach (var rig in rigs)
                for (int index = rig.Bones.Count - 1; index >= 0; index--)
                    if (rig.Bones[index] == slot) rig.Bones.RemoveAt(index);
            slot.Destroy();
            removed++;
        }
        if (removed > 0) UniLog.Log($"Removed {removed} unused imported skeleton template slot(s).");
    }

    public static void ApplyHierarchyOrder(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> paths, IReadOnlyDictionary<string, Slot> prefabSlots,
        IReadOnlyDictionary<string, Slot> modelRoots = null)
    {
        foreach (var (parent, children) in ResolveHierarchyOrder(avatar, sources, paths, prefabSlots, modelRoots, log: true))
        {
            var ranks = children.Select((slot, index) => (slot, index)).ToDictionary(pair => pair.slot, pair => pair.index);
            parent.SortChildren((a, b) => ranks[a].CompareTo(ranks[b]));
        }
    }

    internal static Dictionary<Slot, IReadOnlyList<Slot>> ResolveHierarchyOrder(VrchatAvatar avatar,
        IReadOnlyDictionary<Slot, string> sources, IReadOnlyDictionary<Slot, string> paths,
        IReadOnlyDictionary<string, Slot> prefabSlots, IReadOnlyDictionary<string, Slot> modelRoots, bool log = false)
    {
        Slot Resolve(VrchatBoneTarget target) => target?.PrefabGuid == null && target?.Path == "" && target.FbxGuid != null &&
            modelRoots?.TryGetValue(target.FbxGuid, out Slot modelRoot) == true ? modelRoot :
            ResolveImportedTarget(target, sources, paths, prefabSlots);
        var childrenByParent = new Dictionary<Slot, IReadOnlyList<Slot>>();
        int unresolved = 0, ambiguous = 0;
        foreach (var order in avatar.HierarchyOrders)
        {
            Slot parent = Resolve(order.Parent);
            if (parent == null) { unresolved++; continue; }
            var branches = new List<Slot>();
            foreach (var target in order.Children)
            {
                Slot branch = Resolve(target);
                // Eye/hand setup can insert a wrapper between source parent and
                // child. Move that branch as a unit without changing its transform.
                while (branch != null && branch.Parent != parent && branch != parent) branch = branch.Parent;
                if (branch == null || branch == parent) { unresolved++; continue; }
                branches.Add(branch);
            }
            // Merged source siblings sharing a branch cannot be ordered independently.
            if (branches.Count != branches.Distinct().Count()) { ambiguous++; continue; }
            if (branches.Count < 2) continue;
            // Source children first; keep all remaining generated children stable.
            var current = childrenByParent.GetValueOrDefault(parent) ?? parent.Children;
            childrenByParent[parent] = branches.Concat(current.Where(child => !branches.Contains(child))).ToArray();
        }
        if (log && avatar.HierarchyOrders.Count > 0)
            UniLog.Log($"Unity hierarchy order: {childrenByParent.Count} parent(s) resolved, {unresolved} unresolved target(s), {ambiguous} merged group(s) skipped.");
        return childrenByParent;
    }

    public static Slot ResolveImportedTarget(VrchatBoneTarget target, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> paths, IReadOnlyDictionary<string, Slot> prefabSlots = null)
    {
        // Copies and authored attachments have prefab identity but no captured import path.
        if (target?.PrefabGuid != null && target.TransformFileId != 0 &&
            prefabSlots?.TryGetValue($"{target.PrefabGuid}:{target.TransformFileId}", out Slot authored) == true)
            return authored.IsDestroyed ? null : authored;
        if (target?.FbxGuid == null) return null;
        var matches = sources.Where(entry => !entry.Key.IsDestroyed && entry.Value == target.FbxGuid &&
            (target.Path != null ? paths.TryGetValue(entry.Key, out string path) && ImportedPathMatches(path, target.Path)
                : entry.Key.Name == target.Name)).Select(entry => entry.Key).ToArray();
        // The wrapper's empty path is a fallback root identity. If Assimp retained
        // RootNode, use that model node even after the wrapper identity moves to
        // the export root. Keep duplicate model nodes ambiguous.
        if (target.Path != null && ImportedPathMatches(target.Path, "") &&
            matches.Any(slot => paths[slot].TrimStart('/') == "RootNode"))
            matches = matches.Where(slot => paths[slot].TrimStart('/') == "RootNode").ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool ImportedPathMatches(string importedPath, string targetPath)
        => Unity.UnityModelPath.Normalize(importedPath) == Unity.UnityModelPath.Normalize(targetPath);

    public static void ApplyModelObjectNames(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> importedPaths)
    {
        int renamed = 0;
        foreach (var (target, name) in avatar.ModelObjectNames)
        {
            Slot slot = ResolveImportedTarget(target, sources, importedPaths);
            if (slot == null) continue;
            slot.Name = name;
            renamed++;
        }
        if (renamed > 0) UniLog.Log($"Prefab model names: {renamed} object(s) renamed.");
    }

    public static void ApplyModelObjectTransforms(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> importedPaths)
    {
        foreach (var (target, scale) in avatar.ModelObjectScales)
        {
            Slot slot = ResolveImportedTarget(target, sources, importedPaths);
            if (slot == null) continue;
            float3 imported = slot.LocalScale;
            slot.LocalScale = new float3(scale.X ?? imported.x, scale.Y ?? imported.y, scale.Z ?? imported.z);
            UniLog.Log($"Prefab model scale: {target.Path} = {slot.LocalScale} (fbx={target.FbxGuid})");
        }
        foreach (var (target, pose) in avatar.ModelObjectPoses)
        {
            Slot slot = ResolveImportedTarget(target, sources, importedPaths);
            if (slot == null) continue;
            if (pose.Position.Count > 0)
            {
                var position = (System.Numerics.Vector3)slot.LocalPosition;
                float units = avatar.ImportScaleFor(target.FbxGuid);
                foreach (var (axis, value) in pose.Position) position[axis] = value / units;
                slot.LocalPosition = position;
            }
            if (pose.Rotation.Count > 0)
            {
                var q = slot.LocalRotation;
                var rotation = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
                foreach (var (axis, value) in pose.Rotation) rotation[axis] = value;
                slot.LocalRotation = new floatQ(rotation.X, rotation.Y, rotation.Z, rotation.W);
            }
        }
    }

    public static void ApplyAuthoredBoneTransforms(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> importedPaths, IReadOnlyDictionary<string, Slot> prefabSlots = null)
    {
        int applied = 0;
        foreach (var (target, transform) in avatar.AuthoredBoneTransforms)
        {
            Slot slot = ResolveImportedTarget(target, sources, importedPaths);
            // A nested prefab's local path may also exist in the FBX. When placement
            // created a distinct authored slot, it already carries that transform's pose.
            if (target.PrefabGuid != null && prefabSlots?.TryGetValue(
                    $"{target.PrefabGuid}:{target.TransformFileId}", out Slot authored) == true && authored != slot)
                continue;
            if (slot == null) throw new InvalidDataException($"Cannot resolve authored skeleton pose: {target.Path}");
            // FBX mesh/bind poses and node translations remain in source units. The
            // wrapper applies the meter conversion; keep that basis when replacing
            // Unity's meter-valued translation. Rotation and scale are dimensionless.
            float units = avatar.ImportScaleFor(target.FbxGuid);
            if (!float.IsFinite(units) || units <= 0) throw new InvalidDataException("Invalid skeleton import scale.");
            if (transform.Position is { } position)
                slot.LocalPosition = new float3(position.X, position.Y, position.Z) / units;
            if (transform.Rotation is { } rotation)
                slot.LocalRotation = new floatQ(rotation.X, rotation.Y, rotation.Z, rotation.W);
            if (transform.Scale is { } scale)
                slot.LocalScale = new float3(scale.X, scale.Y, scale.Z);
            applied++;
        }
        if (applied > 0) UniLog.Log($"Prefab authored bone transforms: {applied} node(s) applied.");
    }

    public static Dictionary<Slot, string> CaptureImportedObjects(IReadOnlyDictionary<string, Slot> roots)
    {
        var sources = new Dictionary<Slot, string>();
        foreach ((string guid, Slot root) in roots)
            foreach (Slot slot in EnumerateSlots(root)) sources[slot] = guid;
        return sources;
    }

    public static Dictionary<Slot, string> CaptureImportedPaths(IReadOnlyDictionary<string, Slot> roots)
    {
        var paths = new Dictionary<Slot, string>();
        foreach (Slot root in roots.Values)
        {
            paths[root] = "";
            foreach (Slot child in root.Children) Visit(child, child.Name);
        }
        return paths;

        void Visit(Slot slot, string path)
        {
            paths[slot] = path;
            // Store authored paths for all consumers, including indexed blendshape lookup.
            // Keep the helper's own identity, but do not add it to its children's paths.
            string childPrefix = Unity.UnityModelPath.IsTransformHelper(slot.Name)
                ? path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : ""
                : path + "/";
            foreach (Slot child in slot.Children) Visit(child, childPrefix + child.Name);
        }
    }

    public static void RemapImportedRoot(Slot source, Slot target, Dictionary<string, Slot> modelRoots,
        Dictionary<Slot, string> sources, Dictionary<Slot, string> paths)
    {
        foreach (var guidKey in modelRoots.Where(entry => entry.Value == source).Select(entry => entry.Key).ToArray())
            modelRoots[guidKey] = target;
        if (sources.Remove(source, out string guid)) sources[target] = guid;
        if (paths.Remove(source, out string path)) paths[target] = path;
    }

    public static void RemoveEditorOnlyObjects(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> importedPaths)
    {
        foreach ((Slot slot, string guid) in sources)
        {
            if (slot.IsDestroyed) continue;
            bool excluded = avatar.EditorOnlyModelObjects.Contains(new VrchatGameObjectReference(guid, slot.Name));
            if (importedPaths.TryGetValue(slot, out string path) && avatar.EditorOnlyModelPaths.TryGetValue(guid, out var excludedPaths))
                excluded |= excludedPaths.Any(p => ImportedPathMatches(path, p));
            if (!excluded) continue;
            UniLog.Log($"Removing EditorOnly object subtree: {slot.Name} (fbx={guid})");
            slot.Destroy();
        }
    }

    public static void Apply(Slot root, VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<string, Slot> authoredObjects = null, IReadOnlyDictionary<Slot, string> importedPaths = null,
        IReadOnlyDictionary<string, Slot> prefabSlots = null, IReadOnlyDictionary<string, Slot> modelRoots = null)
    {
        ApplyInactiveStates(root, avatar, sources, importedPaths);
        ApplyHierarchyActiveStates(avatar, sources, importedPaths, prefabSlots, modelRoots);
        ApplyInitialBlendShapes(root, avatar, sources, authoredObjects, importedPaths);
    }

    internal static void ApplyHierarchyActiveStates(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> paths, IReadOnlyDictionary<string, Slot> prefabSlots,
        IReadOnlyDictionary<string, Slot> modelRoots = null)
    {
        int applied = 0, unresolved = 0;
        // Imported overrides are collected first, authored instance values last.
        // An absent model override is not permission to reset authored/template state.
        foreach (var (target, active) in avatar.HierarchyActiveStates)
        {
            Slot slot = target.PrefabGuid == null && target.Path == "" && target.FbxGuid != null &&
                modelRoots?.TryGetValue(target.FbxGuid, out Slot modelRoot) == true
                ? modelRoot : ResolveImportedTarget(target, sources, paths, prefabSlots);
            if (slot == null) { unresolved++; continue; }
            slot.ActiveSelf = active;
            applied++;
        }
        UniLog.Log($"Unity hierarchy active state: {applied} object(s) applied, {unresolved} unresolved target(s).");
    }

    /// <summary>
    /// Removes imported meshes that the selected prefab deleted. Ukon-style avatars share one FBX
    /// across several prefabs, each built by deleting mesh GameObjects in Unity; the FBX import
    /// brings them all back, so any renderer whose GameObject is not in the prefab is dropped.
    /// Must run before avatar/material setup so nothing downstream references the removed meshes.
    /// </summary>
    public static void RemoveDeletedMeshes(Slot root, VrchatAvatar avatar,
        IReadOnlyDictionary<Slot, string> importedMeshSources,
        IReadOnlyDictionary<string, Slot> authoredObjects = null,
        IReadOnlyDictionary<Slot, string> importedPaths = null,
        HashSet<Slot> replacedTemplateSlots = null)
    {
        if (avatar.PrefabGameObjectNames.Count == 0 && avatar.PrefabRendererStates.Count == 0 &&
            avatar.RemovedModelRenderers.Count == 0 && avatar.UninstantiatedFbxGuids.Count == 0)
        {
            return;
        }
        // Authored copies already passed prefab exclusions and may have variant names
        // absent from the imported renderer-name records. Retain their exact identities.
        var authoredSlots = authoredObjects?.Values.ToHashSet() ?? new HashSet<Slot>();
        int removed = 0;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            Slot slot = renderer.Slot;
            if (authoredSlots.Contains(slot) || !importedMeshSources.TryGetValue(slot, out string guid)) continue;
            string path = importedPaths?.GetValueOrDefault(slot);
            bool templateOnly = avatar.UninstantiatedFbxGuids.Contains(guid);
            if (!templateOnly && (path == null || !avatar.RemovedModelRenderers.Contains(new(guid, path)))) continue;
            // Component removal leaves the Transform, bones, attachments and child renderers alive.
            UniLog.Log(templateOnly
                ? $"Removing uninstantiated FBX renderer component: {path ?? slot.Name} (fbx={guid})"
                : $"Removing prefab-deleted renderer component: {path} (fbx={guid})");
            // An uninstantiated FBX only supplies geometry/skeleton templates. Its
            // old renderer owners are not authored Unity GameObjects. Reuse the
            // reference-aware cleanup after skin/rig/physics setup, while retaining
            // ordinary instantiated objects whose renderer component was removed.
            if (templateOnly && importedPaths != null)
                for (Slot candidate = slot; candidate != null && importedPaths.ContainsKey(candidate); candidate = candidate.Parent)
                    replacedTemplateSlots?.Add(candidate);
            renderer.Destroy();
            removed++;
        }
        string SourceGuid(Slot slot) => FbxGuidForSlot(root, slot, avatar, importedMeshSources);
        bool Keep(Slot slot) => authoredSlots.Contains(slot) || avatar.ShouldKeepRenderer(SourceGuid(slot), slot.Name);

        // Renderer slots whose GameObject name the prefab does not contain.
        var extras = new List<Slot>();
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            Slot slot = renderer.Slot;
            if (slot.Name != null && !Keep(slot))
            {
                extras.Add(slot);
            }
        }

        foreach (Slot slot in extras.Distinct())
        {
            if (slot.IsDestroyed)
            {
                continue; // already removed as a descendant of an earlier extra slot
            }
            // Don't destroy a slot that still hosts a kept mesh somewhere below it; just strip its
            // own renderer/mesh in that (rare) case.
            bool hasKeptDescendant = slot.GetComponentsInChildren<MeshRenderer>()
                .Any(r => r.Slot != slot && r.Slot.Name != null && Keep(r.Slot));
            UniLog.Log($"Removing prefab-excluded mesh: {slot.Name} (fbx={SourceGuid(slot)})");
            if (hasKeptDescendant)
            {
                foreach (MeshRenderer r in slot.GetComponents<MeshRenderer>())
                {
                    r.Destroy();
                }
            }
            else
            {
                slot.Destroy();
            }
            removed++;
        }

        // Drop the now-unreferenced mesh assets the removed renderers used, so they aren't packaged.
        var referencedMeshes = new HashSet<RefID>();
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            var mesh = renderer.Mesh.Target;
            if (mesh != null)
            {
                referencedMeshes.Add(mesh.ReferenceID);
            }
        }
        foreach (StaticMesh mesh in root.GetComponentsInChildren<StaticMesh>())
        {
            if (!referencedMeshes.Contains(mesh.ReferenceID))
            {
                mesh.Slot.Destroy();
            }
        }

        if (removed > 0)
        {
            UniLog.Log($"prefabに含まれないメッシュを {removed} 個削除しました。");
        }
        foreach (var group in root.GetComponentsInChildren<MeshRenderer>().GroupBy(r => SourceGuid(r.Slot)))
        {
            UniLog.Log($"Retained prefab meshes (fbx={group.Key}): " +
                       string.Join(", ", group.Select(r => r.Slot.Name).Distinct()));
        }
    }

    // Keep the coordinate basis assigned during import. Reparenting a helper with its
    // world transform intact does not change the units of its local collider or bones.
    internal static Func<Slot, float> CaptureTransformUnits(Slot root, VrchatAvatar avatar,
        IReadOnlyDictionary<Slot, string> sources, IReadOnlyDictionary<string, Slot> authoredObjects)
    {
        var copies = new Dictionary<Slot, VrchatMeshCopy>();
        foreach (var copy in avatar.MeshCopies)
            if (copy.Transform?.GameObjectKey is string key && authoredObjects.TryGetValue(key, out var slot))
                copies[slot] = copy;

        var units = new Dictionary<Slot, float>();
        Visit(root, 1f);
        return slot =>
        {
            // Avatar setup may insert a pivot after the snapshot.
            for (; slot != null; slot = slot.Parent)
                if (units.TryGetValue(slot, out float value))
                    return float.IsFinite(value) && value > 0 ? value :
                        throw new InvalidDataException($"Invalid FBX import scale on {slot.Name}");
            return 1f;
        };

        void Visit(Slot slot, float inherited)
        {
            float local = inherited;
            float childUnits = inherited;
            if (copies.TryGetValue(slot, out var copy))
            {
                // InstantiateMeshCopies compensates children of static meshes for
                // their parent's geometry-only scale. Skinned copies use placement units.
                childUnits = avatar.ImportScaleFor(copy.ParentFbxGuid);
                local = copy.IsSkinned || copy.RendererRemoved ? childUnits : avatar.ImportScaleFor(copy.FbxGuid);
            }
            // The export root can carry the identity of a collapsed FBX wrapper, but
            // sibling prefab objects placed directly under it are still in meters.
            else if (slot != root && sources.TryGetValue(slot, out string guid))
                local = childUnits = avatar.ImportScaleFor(guid);
            units.Add(slot, local);
            foreach (Slot child in slot.Children) Visit(child, childUnits);
        }
    }

    public static async Task ApplyModularAvatar(Slot root, VrchatAvatar avatar, IDictionary<int, Slot> physicsNodes = null,
        Func<VrchatBoneTarget, Slot> resolveTarget = null, Slot descriptorRoot = null, VrchatSkinRetargeter skins = null,
        Func<Slot, float> metersPerUnit = null)
    {
        // Capture identities before any merge destroys their original slots.
        var mergeTargets = avatar.ModularMergeArmatures
            .SelectMany(m => new[] { m.SourceBoneTarget, m.TargetBoneTarget })
            .Concat(avatar.ModularBoneProxies.SelectMany(p => new[] { p.SourceBoneTarget, p.TargetBoneTarget }))
            .Where(t => t != null).Distinct().ToDictionary(t => t, t => resolveTarget?.Invoke(t));
        skins ??= new VrchatSkinRetargeter();
        int merged = 0;
        foreach (VrchatModularMergeArmature merge in avatar.ModularMergeArmatures)
        {
            int rewritten = ApplyMergeArmature(root, merge, physicsNodes,
                t => mergeTargets.GetValueOrDefault(t), descriptorRoot, mergeTargets, skins);
            merged += rewritten;
            UniLog.Log($"Modular Avatar Merge Armature: {merge.SourceName} -> {merge.TargetName}, " +
                       $"{rewritten} bone reference(s) rewritten.");
        }

        await skins.SaveMeshes();
        int proxied = 0;
        // Resolve paths before any proxy moves a parent used by another proxy's path.
        var proxyTargets = avatar.ModularBoneProxies.Select(proxy =>
        {
            Slot source = proxy.SourceBoneTarget != null ? mergeTargets.GetValueOrDefault(proxy.SourceBoneTarget) :
                FindFirstSlot(root, proxy.SourceName);
            Slot target = proxy.TargetBoneTarget != null ? mergeTargets.GetValueOrDefault(proxy.TargetBoneTarget) :
                proxy.TargetPath != null ? descriptorRoot ?? root :
                FindFirstSlot(root, proxy.TargetName, candidate => candidate != source);
            if (target is { IsDestroyed: false } && proxy.TargetPath != null)
                target = ResolveAvatarPath(target, proxy.TargetPath);
            return (Proxy: proxy, Source: source, Target: target);
        }).ToArray();
        foreach (var (proxy, source, target) in proxyTargets)
        {
            if (ApplyBoneProxy(root, proxy, source, target, metersPerUnit))
            {
                proxied++;
            }
        }

        if (merged > 0 || proxied > 0)
        {
            UniLog.Log($"Modular Avatar applied: {merged} Merge Armature bone mapping(s), {proxied} Bone Proxy move(s).");
        }
    }

    private static int ApplyMergeArmature(Slot root, VrchatModularMergeArmature merge, IDictionary<int, Slot> physicsNodes,
        Func<VrchatBoneTarget, Slot> resolveTarget, Slot descriptorRoot, IDictionary<VrchatBoneTarget, Slot> mergeTargets,
        VrchatSkinRetargeter skins)
    {
        Slot target = merge.TargetBoneTarget != null ? resolveTarget?.Invoke(merge.TargetBoneTarget) :
            descriptorRoot != null && merge.TargetPath != null ? ResolveAvatarPath(descriptorRoot, merge.TargetPath) :
            FindFirstSlot(root, merge.TargetName);
        if (target == null)
        {
            UniLog.Warning($"Merge Armature target missing: {merge.TargetBoneTarget} ({merge.TargetPath})");
            return 0;
        }

        Slot source = null;
        var mappings = new Dictionary<Slot, Slot>();
        IEnumerable<Slot> candidates = merge.SourceBoneTarget != null
            ? new[] { resolveTarget?.Invoke(merge.SourceBoneTarget) }.Where(slot => slot != null &&
                slot != target && !IsDescendantOf(target, slot))
            : FindMergeSourceCandidates(root, merge, target);
        foreach (Slot candidate in candidates)
        {
            var candidateMappings = new Dictionary<Slot, Slot>();
            CollectBoneMappings(candidate, target, merge, candidateMappings);
            if (merge.SourceBoneTarget != null || candidateMappings.Count > mappings.Count)
            {
                source = candidate;
                mappings = candidateMappings;
            }
        }
        if (source == null)
        {
            UniLog.Warning($"Merge Armature source missing: {merge.SourceBoneTarget} ({merge.SourceName})");
            return 0;
        }

        // The component also merges its owner, including bones bound directly to the
        // armature root and unmatched helper branches immediately beneath it.
        mappings[source] = target;
        int rewritten = skins.Retarget(root, mappings);
        // Resolve identities before merging, then remap every physics role (root, ignore,
        // collider) with the same mapping as the skin. Updating each merge also handles
        // destinations that become sources of a later Merge Armature component.
        if (physicsNodes != null)
            foreach (int node in physicsNodes.Keys.ToArray())
                if (physicsNodes[node] == source)
                    physicsNodes[node] = target;
                else if (physicsNodes[node] is {} slot && mappings.TryGetValue(slot, out Slot mapped))
                    physicsNodes[node] = mapped;
        foreach (var identity in mergeTargets.Keys.ToArray())
            if (mergeTargets[identity] is {} resolved && mappings.TryGetValue(resolved, out Slot replacement))
                mergeTargets[identity] = replacement;
        foreach ((Slot src, Slot dst) in mappings.OrderByDescending(pair => Depth(pair.Key)))
        {
            MoveUnmappedChildren(src, dst, mappings);
            if (!HasRendererInSubtree(src))
            {
                src.Destroy();
            }
        }
        if (!source.IsDestroyed && !source.Children.Any() && !HasRendererInSubtree(source))
        {
            source.Destroy();
        }
        return rewritten;
    }

    private static Slot ResolveAvatarPath(Slot root, string path)
    {
        if (path == "$$AVATAR") return root;
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var children = root.Children.Where(child => child.Name == part).ToArray();
            if (children.Length != 1) return null;
            root = children[0];
        }
        return root;
    }

    private static IEnumerable<Slot> FindMergeSourceCandidates(Slot root, VrchatModularMergeArmature merge,
        Slot target)
    {
        string sourceName = merge.SourceName ?? "";
        string targetName = merge.TargetName ?? "";
        return EnumerateSlots(root).Where(slot =>
            slot != target &&
            // A composed clothing FBX can be prefab-parented under the target armature before
            // Modular Avatar merges it. Keep descendant candidates; the matching-child score
            // below distinguishes the nested source armature from unrelated same-name slots.
            !IsDescendantOf(target, slot) &&
            (string.Equals(slot.Name, sourceName, StringComparison.Ordinal) ||
             string.Equals(slot.Name, targetName, StringComparison.Ordinal) ||
             (!string.IsNullOrEmpty(sourceName) && (slot.Name ?? "").StartsWith(sourceName, StringComparison.Ordinal)) ||
             (!string.IsNullOrEmpty(targetName) && (slot.Name ?? "").StartsWith(targetName, StringComparison.Ordinal))));
    }

    private static void CollectBoneMappings(Slot source, Slot target, VrchatModularMergeArmature merge,
        Dictionary<Slot, Slot> mappings)
    {
        foreach (Slot sourceChild in source.Children.ToList())
        {
            string targetName = StripAffixes(sourceChild.Name, merge.Prefix, merge.Suffix);
            Slot targetChild = target.Children.FirstOrDefault(child =>
                string.Equals(child.Name, targetName, StringComparison.Ordinal));
            if (targetChild == null)
            {
                continue;
            }
            mappings[sourceChild] = targetChild;
            CollectBoneMappings(sourceChild, targetChild, merge, mappings);
        }
    }

    private static string StripAffixes(string name, string prefix, string suffix)
    {
        name ??= "";
        prefix ??= "";
        suffix ??= "";
        if (name.Length <= prefix.Length + suffix.Length ||
            !name.StartsWith(prefix, StringComparison.Ordinal) ||
            !name.EndsWith(suffix, StringComparison.Ordinal))
        {
            return null;
        }
        return name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length);
    }

    private static void MoveUnmappedChildren(Slot source, Slot target, Dictionary<Slot, Slot> mappings)
    {
        foreach (Slot child in source.Children.ToList())
        {
            if (mappings.ContainsKey(child))
            {
                continue;
            }
            // Like Modular Avatar, keep the authored world pose when removing an intermediate
            // bone. Source and target local units/axes can differ even for the same bone name.
            child.SetParent(target, keepGlobalTransform: true);
        }
    }

    private static bool ApplyBoneProxy(Slot root, VrchatModularBoneProxy proxy,
        Slot source, Slot target, Func<Slot, float> metersPerUnit)
    {
        if (source == null || target == null || source.IsDestroyed || target.IsDestroyed || source == root || target == source ||
            IsDescendantOf(target, source))
        {
            return false;
        }

        float3 position = source.GlobalPosition;
        floatQ rotation = source.GlobalRotation;
        source.Parent = target;

        switch (proxy.AttachmentMode)
        {
            case 2: // AsChildKeepWorldPose
                source.GlobalPosition = position;
                source.GlobalRotation = rotation;
                break;
            case 3: // AsChildKeepRotation
                source.LocalPosition = float3.Zero;
                source.GlobalRotation = rotation;
                break;
            case 4: // AsChildKeepPosition
                source.GlobalPosition = position;
                source.LocalRotation = floatQ.Identity;
                break;
            default:
                source.LocalPosition = float3.Zero;
                source.LocalRotation = floatQ.Identity;
                break;
        }
        if (proxy.MatchScale)
        {
            // A local scale of one in Unity can span different imported units.
            float ratio = metersPerUnit == null ? 1f : metersPerUnit(source) / metersPerUnit(target);
            source.LocalScale = float3.One * ratio;
        }
        return true;
    }

    private static Slot FindFirstSlot(Slot root, string name, Func<Slot, bool> predicate = null)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }
        return EnumerateSlots(root).FirstOrDefault(slot =>
            string.Equals(slot.Name, name, StringComparison.Ordinal) &&
            (predicate == null || predicate(slot)));
    }

    private static bool IsDescendantOf(Slot slot, Slot ancestor)
    {
        for (Slot current = slot?.Parent; current != null; current = current.Parent)
        {
            if (current == ancestor)
            {
                return true;
            }
        }
        return false;
    }

    private static int Depth(Slot slot)
    {
        int depth = 0;
        for (Slot current = slot; current?.Parent != null; current = current.Parent)
        {
            depth++;
        }
        return depth;
    }

    private static bool HasRendererInSubtree(Slot slot)
        => slot.GetComponentsInChildren<MeshRenderer>().Any();

    private static void ApplyInactiveStates(Slot root, VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<Slot, string> importedPaths)
    {
        if (avatar.InactiveGameObjects.Count == 0)
        {
            return;
        }
        var inactive = new HashSet<VrchatGameObjectReference>(avatar.InactiveGameObjects);
        int applied = 0;
        foreach (Slot slot in EnumerateSlots(root))
        {
            if (slot.Name == null || !slot.ActiveSelf)
            {
                continue;
            }
            string fbxGuid = FbxGuidForSlot(root, slot, avatar, sources);
            // Model active-state records use source names; authored copies use their
            // effective names and have no captured import path.
            string sourceName = importedPaths?.TryGetValue(slot, out string path) == true && !string.IsNullOrEmpty(path)
                ? path.Split('/')[^1] : slot.Name;
            if (inactive.Contains(new VrchatGameObjectReference(fbxGuid, sourceName)) ||
                inactive.Contains(new VrchatGameObjectReference(null, sourceName)))
            {
                slot.ActiveSelf = false;
                applied++;
            }
        }
        UniLog.Log($"非アクティブ状態を {applied} スロットに反映しました。");
    }

    internal static string FbxGuidForSlot(Slot root, Slot slot, VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources)
    {
        // Prefab placement and Modular Avatar can move objects into another model's hierarchy.
        if (sources.TryGetValue(slot, out string sourceGuid)) return sourceGuid;
        for (Slot current = slot; current != null && current != root; current = current.Parent)
        {
            VrchatFbxAsset additional = avatar.AdditionalFbxs.FirstOrDefault(candidate =>
                string.Equals(current.Name, candidate.InstanceName, StringComparison.Ordinal));
            if (additional != null)
            {
                return additional.Guid;
            }
        }
        return avatar.FbxGuid;
    }

    internal static bool MatchesRenderer(Slot root, Slot slot, VrchatRendererMaterials record, VrchatAvatar avatar,
        IReadOnlyDictionary<Slot, string> sources, IReadOnlyDictionary<string, Slot> authoredObjects,
        IReadOnlyDictionary<Slot, string> importedPaths)
    {
        if (record.PrefabObjectKey != null)
            return authoredObjects?.GetValueOrDefault(record.PrefabObjectKey) == slot;
        if (record.FbxGuid != null && !string.Equals(FbxGuidForSlot(root, slot, avatar, sources),
                record.FbxGuid, StringComparison.OrdinalIgnoreCase)) return false;
        if (record.SourcePath != null)
            return importedPaths?.TryGetValue(slot, out string path) == true && ImportedPathMatches(path, record.SourcePath);
        return slot.Name == record.RendererGameObjectName;
    }

    public static void ApplyInitialBlendShapes(Slot root, VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources,
        IReadOnlyDictionary<string, Slot> authoredObjects = null, IReadOnlyDictionary<Slot, string> importedPaths = null)
    {
        List<SkinnedMeshRenderer> renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>().ToList();
        var assignedRendererSlots = new HashSet<Slot>();

        int applied = 0;
        foreach (VrchatRendererMaterials rm in avatar.RendererMaterials)
        {
            SkinnedMeshRenderer renderer = renderers.FirstOrDefault(candidate =>
                !assignedRendererSlots.Contains(candidate.Slot) &&
                MatchesRenderer(root, candidate.Slot, rm, avatar, sources, authoredObjects, importedPaths));
            if (renderer == null)
            {
                continue;
            }
            assignedRendererSlots.Add(renderer.Slot);
            if (rm.InitialBlendShapes.Count == 0)
            {
                continue;
            }
            int count = renderer.MeshBlendshapeCount;
            var appliedNames = new List<string>();
            foreach ((int index, float weight) in rm.InitialBlendShapes)
            {
                if (index < 0 || index >= count)
                {
                    continue;
                }
                while (renderer.BlendShapeWeights.Count <= index)
                {
                    renderer.BlendShapeWeights.Add();
                }
                // Unity blendshape weights are 0-100; Resonite's are 0-1 (1 = full shape).
                renderer.SetBlendShapeWeight(index, weight / 100f);
                appliedNames.Add($"{index}:{renderer.BlendShapeName(index)}={weight:G6}");
                applied++;
            }
            if (appliedNames.Count > 0)
            {
                UniLog.Log($"Initial blendshapes on {rm.RendererGameObjectName}: {string.Join(", ", appliedNames)}");
            }
        }
        if (applied > 0)
        {
            UniLog.Log($"初期ブレンドシェイプ値を {applied} 件反映しました。");
        }
    }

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
