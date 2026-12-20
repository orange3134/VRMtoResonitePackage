namespace VrmToResonitePackage.Unity;

/// <summary>An object in one occurrence of a prefab or model, independent of its display name.</summary>
internal readonly record struct UnityObjectId
{
    public string Occurrence { get; }
    public long FileId { get; }
    public UnityObjectId(string occurrence, long fileId)
    {
        Occurrence = occurrence?.ToLowerInvariant();
        FileId = fileId;
    }
    public bool IsNull => Occurrence == null || FileId == 0;
}

/// <summary>
/// One selected prefab graph. Resolves aliases and folds properties once, base before variant.
/// Source documents remain available for import provenance and deleted-model subtree filtering;
/// conversion enumerates only the effective scenes. No Unity Editor or component scripts run.
/// </summary>
internal sealed class UnityPrefabGraph
{
    internal sealed record SceneEntry(string Guid, UnityScene Scene);
    internal sealed record Modification(string DeclaringGuid, UnityObjectId Target, YamlNode Value);
    internal sealed record PrefabMount(string SceneGuid, YamlNode TransformParent);
    private readonly UnityPackage _package;
    private readonly Dictionary<string, UnityScene> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UnityScene> _resolved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UnityScene> _unfiltered = new(StringComparer.OrdinalIgnoreCase);
    private readonly UnityObjectResolver _identities;
    private sealed class Exclusions
    {
        public readonly HashSet<UnityObjectId> Objects = new();
        public readonly HashSet<string> Models = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, HashSet<string>> ModelPaths = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly Exclusions _removed = new();
    private readonly List<string> _order = new();
    private readonly List<Modification> _modifications = new();
    private readonly HashSet<string> _rootPrefabs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PrefabMount> _mounts = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<UnityObjectId> _skinBonesAndAncestors;
    public IReadOnlyList<Modification> Modifications => _modifications;
    public IEnumerable<SceneEntry> Scenes => _order.Select(guid => new SceneEntry(guid, _resolved[guid]));
    // A removed renderer can still supply the mesh template used to preserve its live
    // GameObject/children in the current importer. It must never supply a component.
    public IEnumerable<SceneEntry> RendererTemplateScenes => _order.Select(guid => new SceneEntry(guid,
        UnityScene.FromDocuments(_unfiltered[guid].Documents.Values.Where(document =>
            !IsRemoved(guid, document.FileId) ||
            (document.ClassId is 23 or 33 or 137 &&
             !IsRemoved(guid, document.Root?["m_GameObject"]?.FileID ?? 0))))));
    public IReadOnlySet<UnityObjectId> Removed => _removed.Objects;
    public IReadOnlySet<string> RemovedModels => _removed.Models;
    public IReadOnlyList<UnityObjectId> RemovedGameObjects => _removedRoots;
    private readonly List<UnityObjectId> _removedRoots = new();

    private UnityPrefabGraph(UnityPackage package)
    {
        _package = package;
        _identities = new(package, guid => _sources.GetValueOrDefault(guid));
    }

    public static UnityPrefabGraph Resolve(UnityPackage package, string rootGuid)
    {
        var graph = new UnityPrefabGraph(package);
        graph.Visit(rootGuid, new(StringComparer.OrdinalIgnoreCase));
        graph.Compose();
        graph.IndexPrefabMounts(rootGuid);
        return graph;
    }

    internal bool CanUseAvatarSkeleton(UnityObjectId transform)
        => _rootPrefabs.Contains(transform.Occurrence) ||
           (_skinBonesAndAncestors ??= CollectSkinBonesAndAncestors()).Contains(transform);

    internal PrefabMount MountOf(string occurrence) => occurrence == null ? null : _mounts.GetValueOrDefault(occurrence);

    private void IndexPrefabMounts(string rootGuid)
    {
        _rootPrefabs.Add(rootGuid);
        // Composition orders base before variant. Visit enclosing instances first
        // so a variant at the avatar root passes that identity to its base only.
        foreach (string guid in _order.AsEnumerable().Reverse())
        {
            foreach (var instance in _resolved[guid].Documents.Values.Where(d => d.ClassId == 1001))
            {
                if (instance.Root?["m_SourcePrefab"]?.Guid is not string child || !_resolved.ContainsKey(child)) continue;
                var parent = instance.Root["m_Modification"]?["m_TransformParent"];
                _mounts.Add(child, new(guid, parent));
                if (_rootPrefabs.Contains(guid) && (parent?.FileID ?? 0) == 0) _rootPrefabs.Add(child);
            }
        }
    }

    private HashSet<UnityObjectId> CollectSkinBonesAndAncestors()
    {
        var result = new HashSet<UnityObjectId>();
        foreach (var (guid, scene) in _resolved)
            foreach (var skin in scene.MeshRenderers.Where(r => r.ClassId == 137))
            {
                if (skin.Root?["m_Bones"]?.Seq is not { } bones) continue;
                foreach (var reference in bones)
                {
                    if (_package.ByGuid(reference.Guid)?.Extension == ".fbx") continue;
                    var bone = Identity(reference.Guid ?? guid, reference.FileID ?? 0);
                    while (!bone.IsNull && _resolved.TryGetValue(bone.Occurrence, out var owner) &&
                           owner.Doc(bone.FileId) is { ClassId: 4 } transform && result.Add(bone))
                    {
                        var parent = transform.Root?["m_Father"];
                        bone = Identity(parent?.Guid ?? bone.Occurrence, parent?.FileID ?? 0);
                    }
                }
            }
        return result;
    }

    public UnityScene Scene(string guid) => guid == null ? null : _resolved.GetValueOrDefault(guid);
    public UnityScene UnfilteredScene(string guid) => guid == null ? null : _unfiltered.GetValueOrDefault(guid);
    public bool IsRemoved(string guid, long id) => IsExcluded(_removed, guid, id);
    public bool IsRemovedModelPath(string guid, string path)
        => _removed.ModelPaths.TryGetValue(guid, out var paths) && paths.Contains(path);

    private bool IsExcluded(Exclusions excluded, string guid, long id)
    {
        var identity = Identity(guid, id);
        if (identity.IsNull) return false;
        return excluded.Objects.Contains(identity) || excluded.Models.Contains(identity.Occurrence) ||
            (excluded.ModelPaths.TryGetValue(identity.Occurrence, out var paths) &&
             paths.Contains(_package.ModelFileIds(identity.Occurrence).ResolveNodePath(identity.FileId) ?? ""));
    }

    public UnityObjectId Identity(string guid, long id) => _identities.Resolve(guid, id);

    // AnimationClip paths start at the descriptor's GameObject, including when
    // that object is below the scene root or the renderer is in a nested prefab.
    internal string RendererAnimationPath(UnityObjectId root, UnityObjectId renderer)
    {
        if (root.IsNull || renderer.IsNull || IsRemoved(renderer.Occurrence, renderer.FileId)) return null;
        if (root.Occurrence == renderer.Occurrence && _package.ByGuid(root.Occurrence)?.Extension == ".fbx")
        {
            // The FBX resolver sees the imported hierarchy before prefab overrides.
            if (Modifications.Any(m => m.Target.Occurrence == root.Occurrence && m.Target != root &&
                m.Value["propertyPath"]?.AsString() is "m_Name" or "m_Father")) return null;
            var resolver = _package.ModelFileIds(root.Occurrence);
            var path = resolver.ResolveRendererComponentPath(renderer.FileId);
            // Unity can fold a model container into the avatar root. Accept a suffix
            // only if both the root and the full renderer path reproduce Unity's IDs.
            while (path != null)
            {
                if (resolver.ResolveAnimationRootPath(root.FileId, renderer.FileId, path) != null) return path;
                if (path.Length == 0) break;
                int slash = path.IndexOf('/');
                path = slash < 0 ? "" : path[(slash + 1)..];
            }
            return null;
        }
        var scene = Scene(renderer.Occurrence);
        var component = scene?.Doc(renderer.FileId);
        if (component?.ClassId != 137) return null;
        var reference = component.Root["m_GameObject"];
        var gameObject = Identity(reference?.Guid ?? renderer.Occurrence, reference?.FileID ?? 0);
        var transform = Scene(gameObject.Occurrence)?.TransformOfGameObject(gameObject.FileId);
        var current = Identity(gameObject.Occurrence, transform?.FileId ?? 0);
        var names = new Stack<string>();
        var visited = new HashSet<UnityObjectId>();
        while (!current.IsNull && visited.Add(current))
        {
            scene = Scene(current.Occurrence);
            transform = scene?.Doc(current.FileId);
            var owner = transform?.Root?["m_GameObject"];
            if (owner?.FileID is not long id || id == 0) return null;
            var go = Identity(owner.Guid ?? current.Occurrence, id);
            if (go == root) return string.Join("/", names);
            var name = Scene(go.Occurrence)?.GameObjectName(go.FileId);
            if (string.IsNullOrEmpty(name) || name.Contains('/')) return null;
            names.Push(name);
            var father = transform.Root["m_Father"];
            string occurrence = current.Occurrence;
            // A nested prefab root keeps m_Father=0 in its own asset. Its
            // PrefabInstance supplies the placement parent in the owning scene.
            while (father?.FileID == 0)
            {
                var mount = MountOf(occurrence);
                if (mount == null) return null;
                occurrence = mount.SceneGuid;
                father = mount.TransformParent;
            }
            current = Identity(father?.Guid ?? occurrence, father?.FileID ?? 0);
        }
        return null;
    }

    private void Visit(string guid, HashSet<string> ancestors)
    {
        if (_package.ByGuid(guid)?.Extension is not (".prefab" or ".unity")) return;
        if (!ancestors.Add(guid)) throw new InvalidDataException("Cyclic prefab inheritance.");
        if (_sources.ContainsKey(guid)) throw new InvalidDataException("Prefab occurrences must have distinct identities.");
        var scene = _package.ReadScene(_package.ByGuid(guid));
        _sources.Add(guid, scene);
        foreach (var instance in scene.Documents.Values.Where(d => d.ClassId == 1001))
            Visit(instance.Root?["m_SourcePrefab"]?.Guid, ancestors);
        _order.Add(guid);
        ancestors.Remove(guid);
    }

    private void Compose()
    {
        var documents = _sources.ToDictionary(entry => entry.Key,
            entry => entry.Value.Documents.Values.ToDictionary(d => d.FileId, UnityPropertyOverrides.Clone),
            StringComparer.OrdinalIgnoreCase);
        foreach (string guid in _order)
            foreach (var instance in _sources[guid].Documents.Values.Where(d => d.ClassId == 1001))
            {
                string childGuid = instance.Root?["m_SourcePrefab"]?.Guid;
                var modifications = instance.Root?["m_Modification"];
                foreach (var modification in modifications?["m_Modifications"]?.Seq ?? new())
                {
                    var target = modification["target"];
                    var identity = Identity(target?.Guid ?? childGuid, target?.FileID ?? 0);
                    if (identity.IsNull) continue;
                    _modifications.Add(new(guid, identity, modification));
                    if (documents.TryGetValue(identity.Occurrence, out var owned) && owned.TryGetValue(identity.FileId, out var document))
                        UnityPropertyOverrides.Apply(document, modification, guid);
                }
                foreach (var removed in modifications?["m_RemovedComponents"]?.Seq ?? new())
                {
                    var identity = Identity(removed.Guid ?? childGuid, removed.FileID ?? 0);
                    if (!identity.IsNull) _removed.Objects.Add(identity);
                }
                foreach (var removed in modifications?["m_RemovedGameObjects"]?.Seq ?? new())
                {
                    var target = removed["asset"] ?? removed;
                    var identity = Identity(target.Guid ?? childGuid, target.FileID ?? 0);
                    if (!identity.IsNull) _removedRoots.Add(identity);
                }
            }
        foreach (var entry in documents) _unfiltered.Add(entry.Key, UnityScene.FromDocuments(entry.Value.Values));
        ExpandExclusions(_removed, _removedRoots);
        foreach (var entry in documents)
            _resolved.Add(entry.Key, UnityScene.FromDocuments(entry.Value.Values.Where(document =>
                !IsRemoved(entry.Key, document.FileId))));
    }

    // Report owner IDs as recorded by each scene, including stripped and implicit
    // aliases. EditorOnly uses the same hierarchy as removal, with separate state.
    internal IEnumerable<UnityObjectId> ExcludedOwners(IEnumerable<UnityObjectId> roots)
    {
        var excluded = new Exclusions();
        ExpandExclusions(excluded, roots);
        if (excluded.Objects.Count == 0) yield break;
        foreach (var (guid, scene) in _resolved)
        {
            var owners = scene.Documents.Values.Select(doc => doc.ClassId == 1 ? doc.FileId :
                doc.Root?["m_GameObject"]?.FileID ?? 0).Where(id => id != 0).Distinct();
            foreach (long id in owners)
                if (IsExcluded(excluded, guid, id)) yield return new(guid, id);
        }
    }

    private void ExpandExclusions(Exclusions excluded, IEnumerable<UnityObjectId> roots)
    {
        foreach (var root in roots) AddExclusionRoot(excluded, root);
        if (excluded.Objects.Count == 0) return;
        // Added components and children may be serialized in an outer scene while their
        // owner/parent belongs to a nested occurrence. Propagate exclusions through canonical
        // references across all scenes, not just through one file's child list.
        var excludedOccurrences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool changed;
        do
        {
            int before = excluded.Objects.Count + excluded.Models.Count;
            foreach (var entry in _unfiltered)
                foreach (var document in entry.Value.Documents.Values)
                {
                    var owner = document.Root?["m_GameObject"];
                    var parent = document.ClassId == 1001 ? document.Root?["m_Modification"]?["m_TransformParent"]
                        : document.ClassId == 4 || document.TypeName == "RectTransform" ? document.Root?["m_Father"] : null;
                    if (!IsExcluded(excluded, entry.Key, document.FileId) &&
                        !IsExcluded(excluded, owner?.Guid ?? entry.Key, owner?.FileID ?? 0) &&
                        !IsExcluded(excluded, parent?.Guid ?? entry.Key, parent?.FileID ?? 0)) continue;
                    excluded.Objects.Add(Identity(entry.Key, document.FileId));
                    if (document.ClassId == 4 || document.TypeName == "RectTransform")
                        excluded.Objects.Add(Identity(owner?.Guid ?? entry.Key, owner?.FileID ?? 0));
                    if (document.ClassId == 1001)
                        ExcludeOccurrence(excluded, document.Root?["m_SourcePrefab"]?.Guid, excludedOccurrences);
                }
            changed = before != excluded.Objects.Count + excluded.Models.Count;
        } while (changed);
    }

    private void AddExclusionRoot(Exclusions excluded, UnityObjectId root)
    {
        if (root.IsNull) return;
        excluded.Objects.Add(root);
        // Imported model descendants are identified by FBX paths. Authored
        // descendants are reached via their owner and parent in ExpandExclusions.
        if (!_unfiltered.TryGetValue(root.Occurrence, out var scene))
        {
            if (_package.ByGuid(root.Occurrence)?.Extension == ".fbx")
            {
                var model = _package.ModelFileIds(root.Occurrence);
                if (model.IsRootFileId(root.FileId)) excluded.Models.Add(root.Occurrence);
                if (!excluded.ModelPaths.TryGetValue(root.Occurrence, out var paths))
                    excluded.ModelPaths[root.Occurrence] = paths = new(StringComparer.Ordinal);
                paths.UnionWith(model.NodePathsUnder(root.FileId));
            }
            return;
        }
        var document = scene.Doc(root.FileId);
        var owner = document?.Root?["m_GameObject"];
        if (owner?.FileID is long id && id != 0)
            excluded.Objects.Add(Identity(owner.Guid ?? root.Occurrence, id));
    }

    private void ExcludeOccurrence(Exclusions excluded, string guid, HashSet<string> visited)
    {
        if (guid == null || !visited.Add(guid)) return;
        if (_package.ByGuid(guid)?.Extension == ".fbx")
        {
            excluded.Models.Add(guid);
            return;
        }
        if (!_unfiltered.TryGetValue(guid, out var scene)) return;
        foreach (var document in scene.Documents.Values) excluded.Objects.Add(Identity(guid, document.FileId));
        foreach (var instance in scene.Documents.Values.Where(d => d.ClassId == 1001))
            ExcludeOccurrence(excluded, instance.Root?["m_SourcePrefab"]?.Guid, visited);
    }
}
