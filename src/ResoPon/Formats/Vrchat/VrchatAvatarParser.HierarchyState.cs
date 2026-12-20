using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

public static partial class VrchatAvatarParser
{
    private static void ParseModelHierarchyState(UnityPackage package, VrchatAvatar avatar,
        IReadOnlyDictionary<string, HashSet<long>> includedByScene)
    {
        var additions = ModelChildAdditions(package)
            .ToLookup(a => (a.Parent.FbxGuid, UnityModelPath.Normalize(a.Parent.Path)));
        bool IsExcluded(VrchatBoneTarget child)
        {
            if (child.PrefabGuid == null) return avatar.EditorOnlyFbxGuids.Contains(child.FbxGuid);
            var transform = package.PrefabGraph.Scene(child.PrefabGuid).Doc(child.TransformFileId);
            return !includedByScene[child.PrefabGuid].Contains(transform.Root["m_GameObject"]?.FileID ?? 0);
        }
        // Prefab Transform documents cover unpacked nodes, but imported model nodes
        // live in the FBX. Preserve the importer's source order policy before applying
        // explicit prefab child arrays. Use original paths even when objects are renamed.
        foreach (string guid in new[] { avatar.FbxGuid }.Concat(avatar.AdditionalFbxs.Select(f => f.Guid)).Distinct())
        {
            var asset = package.ByGuid(guid);
            if (asset?.Extension != ".fbx") continue;
            var resolver = package.ModelFileIds(guid);
            var hierarchy = resolver.Hierarchy ?? [];
            var importer = asset.MetaPath == null ? null :
                UnityYaml.ParseFlatDocument(File.ReadAllText(asset.MetaPath))?["ModelImporter"];
            bool sortNames = importer?["meshes"]?["sortHierarchyByName"]?.AsBool(true) ?? true;
            var unique = hierarchy.GroupBy(n => n.Path).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
            VrchatBoneTarget Target(UnityModelNode node) => new(guid, node.Name, node.Path);
            var childrenByParent = UnityModelNode.ChildrenByParent(hierarchy.Where(n => unique.ContainsKey(n.Path)), sortNames);
            foreach (var (parentPath, parent) in unique)
            {
                var children = childrenByParent.GetValueOrDefault(parentPath) ?? [];
                var pending = additions[(guid, UnityModelPath.Normalize(parentPath))];
                if (children.Length < 2 && !pending.Any()) continue;
                var ordered = children.Where(child => !package.PrefabGraph.IsRemovedModelPath(guid, child.Path))
                    .Select(Target).ToList();
                foreach (var addition in pending)
                {
                    int index = addition.Index;
                    ordered.Insert(index < 0 ? ordered.Count : Math.Min(index, ordered.Count), addition.Child);
                }
                ordered.RemoveAll(IsExcluded);
                if (ordered.Count > 1) avatar.HierarchyOrders.Add(new(Target(parent), ordered));
            }
            foreach (var modification in package.PrefabGraph.Modifications.Where(m => m.Target.Occurrence == guid &&
                         m.Value["propertyPath"]?.AsString() == "m_IsActive"))
            {
                var target = ResolveModelNodeTarget(package, guid, modification.Target.FileId);
                if (target == null) continue;
                if (target.Path != "")
                {
                    if (target.Path != null && unique.TryGetValue(target.Path, out var node)) target = Target(node);
                    else if (hierarchy.Count == 0 && target.Name != null) target = new(guid, target.Name);
                    else continue;
                }
                avatar.HierarchyActiveStates[target] = modification.Value["value"]?.AsBool(true) ?? true;
            }
        }
    }

    private sealed record ModelChild(VrchatBoneTarget Parent, VrchatBoneTarget Child, int Index);

    private static IEnumerable<ModelChild> ModelChildAdditions(UnityPackage package)
    {
        var graph = package.PrefabGraph;
        VrchatBoneTarget Target(UnityObjectId id)
        {
            if (id.IsNull || graph.IsRemoved(id.Occurrence, id.FileId)) return null;
            if (package.ByGuid(id.Occurrence)?.Extension == ".fbx")
                return ResolveModelNodeTarget(package, id.Occurrence, id.FileId);
            var scene = graph.Scene(id.Occurrence);
            var transform = scene?.Doc(id.FileId);
            if (transform?.ClassId == 1) transform = scene.TransformOfGameObject(id.FileId);
            if (transform?.ClassId is not (4 or 224)) return null;
            return new(null, null, null, id.Occurrence, transform.FileId);
        }

        var added = new Dictionary<VrchatBoneTarget, ModelChild>();
        foreach (var (guid, scene) in graph.Scenes)
        foreach (var instance in scene.Documents.Values.Where(d => d.ClassId == ClassPrefabInstance))
        foreach (var item in instance.Root["m_Modification"]?["m_AddedGameObjects"]?.Items ?? [])
        {
            var source = item["targetCorrespondingSourceObject"];
            var obj = item["addedObject"];
            var parent = Target(graph.Identity(source?.Guid ?? instance.Root["m_SourcePrefab"]?.Guid, source?.FileID ?? 0));
            if (parent?.FbxGuid == null || parent.Path == null) continue;
            var child = Target(graph.Identity(obj?.Guid ?? guid, obj?.FileID ?? 0));
            if (child != null) added.TryAdd(child, new(parent, child, item["insertIndex"]?.AsInt(-1) ?? -1));
        }

        // Older prefabs serialize the insertion position on the child itself.
        var legacy = new List<ModelChild>();
        foreach (var (guid, scene) in graph.Scenes)
        foreach (var doc in scene.Documents.Values.Where(d => d.ClassId is 4 or 224 && !d.Stripped))
        {
            if (doc.Root["m_RootOrder"]?.AsInt(-1) is not int index || index < 0) continue;
            var father = doc.Root["m_Father"];
            var id = graph.Identity(father?.Guid ?? guid, father?.FileID ?? 0);
            if (id.IsNull || package.ByGuid(id.Occurrence)?.Extension != ".fbx") continue;
            var parent = Target(id);
            var child = Target(new(guid, doc.FileId));
            if (parent?.Path != null && child != null && !added.ContainsKey(child))
                legacy.Add(new(parent, child, index));
        }
        return legacy.OrderBy(a => a.Index).Concat(added.Values);
    }
}
