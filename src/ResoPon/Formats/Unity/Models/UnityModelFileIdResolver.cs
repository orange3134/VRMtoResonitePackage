using System.Text;
using Assimp;

namespace VrmToResonitePackage.Unity;

/// <summary>
/// Resolves Unity's stable 64-bit local file IDs for objects imported from a model asset.
/// ModelImporter fileIdsGeneration=1 hashes the object type and object name, while generation 2
/// hashes the object type and hierarchy path. Both use xxHash64.
/// </summary>
public sealed class UnityModelFileIdResolver
{
    private readonly Dictionary<long, string> _names = new();
    private readonly HashSet<long> _metadataRootIds = new();
    internal bool ImportBlendShapes { get; private set; } = true;
    internal IReadOnlyDictionary<long, string> ShapeGeometryNames { get; private set; }
    private bool _importBlendShapeDeformPercent = true;
    private readonly Dictionary<long, int> _classes = new();
    internal int ClassId(long fileId) => _classes.GetValueOrDefault(fileId);
    internal IReadOnlyList<UnityModelNode> Hierarchy { get; private set; }
    private ILookup<string, UnityModelNode> _nodesByUnityPath;
    private HashSet<string> _skinBonePaths;
    internal IReadOnlyDictionary<string, string[]> SourceSkinBonePaths { get; private set; }
    private string _authoredRootPath;
    private string _unpackedRootPath;
    private readonly Dictionary<long, HashSet<string>> _nodePathsById = new();
    private readonly HashSet<long> _rendererComponentIds = new();
    private readonly Dictionary<string, HashSet<string>> _pathsByName = new(StringComparer.Ordinal);
    public Dictionary<string, string[]> MeshBoneNames { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string[]> MeshBoneNamesByPath { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, bool[]> MeshWeightedBonesByPath { get; } = new(StringComparer.Ordinal);
    internal UnitySkinWeights SkinWeights { get; private set; } = UnitySkinWeights.Standard;
    internal float GlobalScale { get; private set; } = 1f;
    internal bool UseFileScale { get; private set; } = true;
    internal float FileScale { get; private set; } = 1f;
    internal float ImportScale => GlobalScale * (UseFileScale ? FileScale : 1f);
    internal string UpAxis { get; private set; } = "unknown";
    private readonly Dictionary<string, IReadOnlyList<string>> _blendShapeNames =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _blendShapeAliasesByPath = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> BlendShapeAliasesByPath => _blendShapeAliasesByPath;
    private readonly Dictionary<string, IReadOnlyList<string>> _blendShapeNamesByPath =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<float>> _blendShapeDefaultWeightsByPath =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> _rendererNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _subtreeRenderers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _subtreeNodes = new(StringComparer.Ordinal);
    private readonly List<ModelMaterial> _materials = new();
    private IReadOnlyList<UnityFbxBlendShapeDefaults.Channel> _defaultWeightChannels =
        Array.Empty<UnityFbxBlendShapeDefaults.Channel>();

    public UnityModelFileIdResolver(UnityAsset model)
    {
        using var profile = ConversionProfile.Start($"fbx-fileids:{model?.LogicalPath}");
        if (model?.HasContent != true)
        {
            return;
        }

        AddMetaMappings(model);
        if (model.Extension == ".fbx")
        {
            // Capture explicit metadata before adding inferred names from FBX hashes.
            long[] authoredRootNodeIds = _names.Where(entry => entry.Value == "RootNode" &&
                    ClassId(entry.Key) is 1 or 4 && !_metadataRootIds.Contains(entry.Key))
                .Select(entry => entry.Key).ToArray();
            AddFbxMappings(model.DiskPath);
            IndexAuthoredRootNodePaths(authoredRootNodeIds);
        }
    }

    public string ResolveName(long fileId)
        => fileId == 0 ? null : IsRootFileId(fileId) ? "RootNode" :
           _names.TryGetValue(fileId, out string name) ? name : null;

    internal IReadOnlySet<string> PossibleBlendShapeNames { get; private set; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> BlendShapeNames => _blendShapeNames;
    public IReadOnlyDictionary<string, IReadOnlyList<string>> BlendShapeNamesByPath => _blendShapeNamesByPath;
    public IReadOnlyDictionary<string, IReadOnlyList<float>> BlendShapeDefaultWeightsByPath =>
        _blendShapeDefaultWeightsByPath;
    public IReadOnlyCollection<string> RendererNames => _rendererNames;
    public IEnumerable<string> RendererNamesUnder(string nodeName)
        => UniquePath(nodeName) is string path && _subtreeRenderers.TryGetValue(path, out var paths)
            ? paths.Select(NodeName) : Array.Empty<string>();
    public IEnumerable<string> RendererNamesUnder(long fileId)
    {
        // Unity can fold the model into a synthetic root which Assimp names after a child
        // armature. Identify that root by its ID, not the heuristic display-name mapping.
        if (IsRootFileId(fileId))
            return RendererNames;
        return RendererPathsUnder(fileId).Select(NodeName);
    }
    private static bool IsLowercaseRootId(long fileId)
        => fileId == Compute("GameObject", "//RootNode/root", 0) ||
           fileId == Compute("Transform", "//RootNode/root/Transform", 0);

    public bool IsRootFileId(long fileId)
        => fileId == 0 || _metadataRootIds.Contains(fileId) || fileId == Compute("GameObject", "//RootNode", 0) ||
           fileId == Compute("Transform", "//RootNode/Transform", 0) ||
           (_authoredRootPath == null && IsLowercaseRootId(fileId));

    public IEnumerable<string> NodeNamesUnder(long fileId)
        => NodePathsUnder(fileId).Select(NodeName);
    public IEnumerable<string> NodePathsUnder(long fileId)
        => IsRootFileId(fileId) ? _subtreeNodes.Keys :
           ResolveNodePath(fileId) is string path && _subtreeNodes.TryGetValue(path, out var nodes)
               ? nodes : Array.Empty<string>();
    public IEnumerable<string> RendererPathsUnder(long fileId)
        => IsRootFileId(fileId) ? _subtreeRenderers.Values.SelectMany(paths => paths).Distinct() :
           ResolveNodePath(fileId) is string path && _subtreeRenderers.TryGetValue(path, out var nodes)
               ? nodes : Array.Empty<string>();
    public string ResolveNodePath(long fileId)
        => _metadataRootIds.Contains(fileId) ? Hierarchy?.FirstOrDefault()?.Path :
           _authoredRootPath != null && IsLowercaseRootId(fileId) ? _authoredRootPath :
           _nodePathsById.TryGetValue(fileId, out var paths)
            ? paths.Count == 1 ? paths.Single() : null
            : UniquePath(ResolveName(fileId));
    public bool IsUniqueNodeName(string name) => UniquePath(name) != null;
    // Assimp's palette can differ from FBX cluster order. Keep all candidates for
    // each palette entry so callers can distinguish membership from a unique joint.
    internal IEnumerable<IEnumerable<string>> MeshBonePathCandidates(string meshPath)
    {
        if (!MeshBoneNamesByPath.TryGetValue(meshPath, out var names)) yield break;
        var connected = SourceSkinBonePaths?.GetValueOrDefault(meshPath)?
            .Distinct(StringComparer.Ordinal).ToLookup(NodeName, StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (connected?.Contains(name) == true) yield return connected[name];
            else yield return _pathsByName.GetValueOrDefault(NormalizeName(name)) ?? Enumerable.Empty<string>();
        }
    }

    // Unity can replace a sole identity model container with the prefab root when
    // unpacking. Preserve the complete imported path; never match arbitrary suffixes.
    internal string ResolveUnpackedRootChild(string name)
    {
        if (NodePathsUnder(0).Count(candidate => UnityModelPath.Normalize(candidate) == name) == 1) return name;
        string path = _unpackedRootPath == null ? name : _unpackedRootPath + "/" + name;
        return NodePathsUnder(0).Count(candidate => UnityModelPath.Normalize(candidate) == path) == 1 ? path : null;
    }

    internal IEnumerable<UnityModelNode> NodesAtPath(string path)
    {
        if (Hierarchy == null) return [];
        _nodesByUnityPath ??= Hierarchy.ToLookup(node => UnityModelPath.Normalize(node.Path), StringComparer.Ordinal);
        return _nodesByUnityPath[UnityModelPath.Normalize(path)];
    }

    internal bool IsUnpackedSkeletonNode(string path, bool includeAncestors)
    {
        var matches = NodesAtPath(path);
        if (matches.Count() != 1) return false;
        var node = matches.First();
        if (node.ParentPath.Length == 0) return false;

        _skinBonePaths ??= CollectSkinBonePaths();
        if (_skinBonePaths.Contains(node.Path) || includeAncestors && _subtreeNodes[node.Path].Overlaps(_skinBonePaths))
            return true;
        // Unweighted ends/helpers below a skin bone belong to the imported skeleton too.
        if (node.HasMesh) return false;
        for (int separator = node.Path.LastIndexOf('/'); separator > 0; separator = node.Path.LastIndexOf('/', separator - 1))
            if (_skinBonePaths.Contains(node.Path[..separator])) return true;
        return false;
    }

    private HashSet<string> CollectSkinBonePaths()
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (string meshPath in MeshBoneNamesByPath.Keys)
            foreach (var candidates in MeshBonePathCandidates(meshPath))
                paths.UnionWith(candidates);
        paths.Remove(Hierarchy[0].Path);
        return paths;
    }

    /// <summary>Owner path for a renderer or MeshFilter component; never a whole subtree.</summary>
    public string ResolveRendererComponentPath(long fileId)
        => _rendererComponentIds.Contains(fileId) ? ResolveNodePath(fileId) : null;

    /// <summary>Recovers a folded model's animation root from an actual root/renderer reference pair.</summary>
    internal string ResolveAnimationRootPath(long rootFileId, long rendererFileId, string animationPath)
    {
        if (animationPath == null || (animationPath.Length > 0 &&
            animationPath.Split('/').Any(p => p.Length == 0 || p is "." or ".."))) return null;
        string rendererPath = ResolveRendererComponentPath(rendererFileId);
        if (rendererPath == null) return null;
        foreach (string unityRoot in new[] { "//RootNode", "//RootNode/root" })
        {
            if (rootFileId != Compute("GameObject", unityRoot, 0) &&
                rootFileId != Compute("Transform", unityRoot + "/Transform", 0)) continue;
            string relative = animationPath.Length == 0 ? "" : "/" + animationPath;
            // Matching a real component ID proves the complete Unity path. A matching leaf
            // name alone must never authorize bypassing an authored parent or sibling.
            if (rendererFileId != Compute("SkinnedMeshRenderer", unityRoot + relative + "/SkinnedMeshRenderer", 0)) continue;
            if (relative.Length == 0) return rendererPath;
            if (!rendererPath.EndsWith(relative, StringComparison.Ordinal)) return null;
            string root = rendererPath[..^relative.Length];
            return _subtreeNodes.ContainsKey(root) ? root : null;
        }
        return null;
    }
    private string UniquePath(string name)
        => name != null && _pathsByName.TryGetValue(name, out var paths) && paths.Count == 1 ? paths.Single() : null;
    private static string NodeName(string path) => path[(path.LastIndexOf('/') + 1)..];
    public IReadOnlyList<ModelMaterial> Materials => _materials;

    public readonly record struct ModelMaterial(string Name, string MainTexturePath);


    private void AddMetaMappings(UnityAsset model)
    {
        if (model.MetaPath == null || !File.Exists(model.MetaPath))
        {
            return;
        }
        YamlNode importer = UnityYaml.ParseFlatDocument(File.ReadAllText(model.MetaPath))?["ModelImporter"];
        var meshes = importer?["meshes"];
        GlobalScale = meshes?["globalScale"]?.AsFloat(1f) ?? 1f;
        UseFileScale = (meshes?["useFileScale"] ?? meshes?["useFileUnits"])?.AsBool(true) ?? true;
        if (meshes?["skinWeightsMode"]?.AsInt() == 1)
            SkinWeights = new(meshes["minBoneWeight"]?.AsFloat(.001f) ?? .001f,
                Math.Clamp(meshes["maxBonesPerVertex"]?.AsInt(4) ?? 4, 1, 4));
        ImportBlendShapes = importer?["meshes"]?["importBlendShapes"]?.AsBool(true) ?? true;
        _importBlendShapeDeformPercent = importer?["importBlendShapeDeformPercent"]?.AsBool(true) ?? true;
        YamlNode table = importer?["internalIDToNameTable"];
        if (table?.Seq != null)
        {
            foreach (YamlNode entry in table.Seq)
            {
                long fileId = entry?["first"]?.Map?.Values.Select(v => v.AsLong()).FirstOrDefault() ?? 0;
                string name = entry?["second"]?.AsString();
                if (fileId != 0 && !string.IsNullOrEmpty(name))
                {
                    _names[fileId] = NormalizeName(name);
                    if (int.TryParse(entry["first"].Map.Keys.FirstOrDefault(), out int classId) &&
                        classId is 23 or 33 or 137)
                        _rendererComponentIds.Add(fileId);
                    if (int.TryParse(entry["first"].Map.Keys.FirstOrDefault(), out classId)) _classes[fileId] = classId;
                    if (classId is 1 or 4 && name == "//RootNode") _metadataRootIds.Add(fileId);
                }
            }
        }

        YamlNode recycleNames = importer?["fileIDToRecycleName"];
        if (recycleNames?.Map != null)
        {
            foreach ((string key, YamlNode value) in recycleNames.Map)
            {
                if (long.TryParse(key, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out long fileId))
                {
                    _names[fileId] = NormalizeName(value.AsString());
                    _classes[fileId] = (int)(fileId / 100000);
                    if (_classes[fileId] is 1 or 4 && value.AsString() == "//RootNode") _metadataRootIds.Add(fileId);
                    // Legacy imported file IDs encode the class in their leading digits.
                    if (fileId / 100000 is 23 or 33 or 137) _rendererComponentIds.Add(fileId);
                }
            }
        }
    }

    private void IndexAuthoredRootNodePaths(long[] rootNodeIds)
    {
        if (rootNodeIds.Length == 0 || Hierarchy is not { Count: > 0 }) return;
        var authoredPaths = Hierarchy.Skip(1).Where(node => node.Name == "RootNode").Select(node => node.Path).ToArray();
        foreach (long id in rootNodeIds)
        {
            // A plain RootNode names an authored node. A path-based ID can distinguish
            // two such nodes, while a legacy name alone cannot.
            var matches = _nodePathsById.TryGetValue(id, out var candidates)
                ? authoredPaths.Where(candidates.Contains).ToArray() : authoredPaths;
            _nodePathsById[id] = matches.Length == 1 ? [matches[0]] : [];
        }
    }

    private void AddFbxMappings(string path)
    {
        string importPath = path;
        string temporaryPath = null;
        string morphPath = null;
        try
        {
            if (!string.Equals(Path.GetExtension(path), ".fbx", StringComparison.OrdinalIgnoreCase))
            {
                temporaryPath = Path.Combine(Path.GetTempPath(), $"ResoPon_fileid_{Guid.NewGuid():N}.fbx");
                File.Copy(path, temporaryPath);
                importPath = temporaryPath;
            }
            using var context = new AssimpContext();
            _defaultWeightChannels = UnityFbxBlendShapeDefaults.Read(importPath, out var sourceSkinPaths, out var sourceTransforms,
                out bool hasEmbeddedShapes);
            if (ImportBlendShapes)
                ShapeGeometryNames = UnityFbxBlendShapeDefaults.ChannelNamesForImport(_defaultWeightChannels);
            if (ImportBlendShapes && (hasEmbeddedShapes || ShapeGeometryNames.Count > 0))
            {
                morphPath = Path.Combine(Path.GetTempPath(), $"ResoPon_morph_{Guid.NewGuid():N}.fbx");
                importPath = UnityFbxMorphSeams.Prepare(importPath, outputPath: morphPath, shapeGeometryNames: ShapeGeometryNames);
                if (hasEmbeddedShapes) _defaultWeightChannels = UnityFbxBlendShapeDefaults.Read(importPath);
            }
            SourceSkinBonePaths = sourceSkinPaths;
            Scene scene = context.ImportFile(importPath, PostProcessSteps.None);
            if (scene?.RootNode == null)
            {
                return;
            }
            // Assimp resolves the active GlobalSettings properties for ASCII and binary FBX,
            // including the FBX default of one centimetre per unit when UnitScaleFactor is absent.
            float centimeters = scene.Metadata.TryGetValue("UnitScaleFactor", out var units)
                ? Convert.ToSingle(units.Data) : 1f;
            if (float.IsFinite(centimeters) && centimeters > 0) FileScale = centimeters / 100f;
            int axis = scene.Metadata.TryGetValue("UpAxis", out var up) ? Convert.ToInt32(up.Data) : -1;
            if (axis is >= 0 and <= 2)
            {
                bool negative = scene.Metadata.TryGetValue("UpAxisSign", out var sign) && Convert.ToInt32(sign.Data) == -1;
                UpAxis = "XYZ"[axis] + (negative ? "-" : "+");
            }
            foreach (Material material in scene.Materials)
            {
                string texturePath = material.HasTextureDiffuse
                    ? material.TextureDiffuse.FilePath
                    : null;
                _materials.Add(new ModelMaterial(material.Name, texturePath));
            }

            var roots = new List<(Node Node, List<string> Path)>();
            CollectNodes(scene.RootNode, new List<string>(), roots);
            if (scene.RootNode.ChildCount == 1)
            {
                var container = scene.RootNode.Children[0];
                if (container.MeshCount == 0 && container.Transform == Matrix4x4.Identity &&
                    !scene.Meshes.SelectMany(mesh => mesh.Bones).Any(bone => bone.Name == container.Name) &&
                    !UnityModelPath.IsTransformHelper(container.Name))
                    _unpackedRootPath = NormalizeName(container.Name);
            }
            // An actual top-level "root" owns this generation-2 path. Other top-level
            // nodes must not claim it through the synthetic-root path variants.
            var authoredRoot = roots.FirstOrDefault(entry =>
                entry.Path.Count == 2 && entry.Node.Name == "root");
            if (authoredRoot.Node != null)
            {
                _authoredRootPath = string.Join("/", authoredRoot.Path.Select(NormalizeName));
                _names[Compute("GameObject", "//RootNode/root", 0)] = "root";
                _names[Compute("Transform", "//RootNode/root/Transform", 0)] = "root";
            }
            // Material splitting repeats (and can omit unused) clusters in each submesh.
            // Read the unsplit geometry to recover the original skin index table, including
            // distinct clusters whose bones have identical names and bind poses.
            var unsplitMeshes = new Dictionary<string, Mesh[]>(StringComparer.Ordinal);
            if (roots.Any(entry => entry.Node.MeshCount > 1 &&
                entry.Node.MeshIndices.Any(i => scene.Meshes[i].HasBones)))
            {
                using var skinContext = new AssimpContext();
                skinContext.SetConfig(new Assimp.Configs.FBXImportMaterialsConfig(false));
                Scene skinScene = skinContext.ImportFile(importPath, PostProcessSteps.None);
                var skinNodes = new List<(Node Node, List<string> Path)>();
                CollectNodes(skinScene.RootNode, new List<string>(), skinNodes);
                foreach (var entry in skinNodes.Where(entry => entry.Node.MeshCount > 0))
                    unsplitMeshes[string.Join("/", entry.Path.Select(NormalizeName))] =
                        entry.Node.MeshIndices.Select(i => skinScene.Meshes[i]).ToArray();
            }
            foreach ((Node node, List<string> nodePath) in roots)
            {
                string pathKey = string.Join("/", nodePath.Select(NormalizeName));
                string nodeName = NormalizeName(node.Name);
                if (!_pathsByName.TryGetValue(nodeName, out var namedPaths))
                    _pathsByName[nodeName] = namedPaths = new HashSet<string>(StringComparer.Ordinal);
                namedPaths.Add(pathKey);
                for (int depth = 1; depth <= nodePath.Count; depth++)
                {
                    string ancestor = string.Join("/", nodePath.Take(depth).Select(NormalizeName));
                    if (!_subtreeNodes.TryGetValue(ancestor, out var names))
                        _subtreeNodes[ancestor] = names = new HashSet<string>(StringComparer.Ordinal);
                    names.Add(pathKey);
                }
            }
            foreach ((Node node, List<string> nodePath) in roots.Where(entry => entry.Node.MeshCount > 0))
            {
                string meshPath = string.Join("/", nodePath.Select(NormalizeName));
                for (int depth = 1; depth <= nodePath.Count; depth++)
                {
                    string ancestor = string.Join("/", nodePath.Take(depth).Select(NormalizeName));
                    if (!_subtreeRenderers.TryGetValue(ancestor, out var names))
                        _subtreeRenderers[ancestor] = names = new HashSet<string>(StringComparer.Ordinal);
                    names.Add(meshPath);
                }
            }
            foreach ((Node node, List<string> nodePath) in roots)
            {
                AddPathVariants("GameObject", nodePath, node.Name);
                AddPathVariants("Transform", nodePath, node.Name);

                bool skinned = node.MeshIndices.Any(index =>
                    index >= 0 && index < scene.MeshCount && scene.Meshes[index].HasBones);
                if (node.MeshCount > 0)
                {
                    _rendererNames.Add(node.Name);
                    string meshPath = string.Join("/", nodePath.Select(NormalizeName));
                    var meshes = unsplitMeshes.GetValueOrDefault(meshPath)
                        ?? node.MeshIndices.Select(i => scene.Meshes[i]).ToArray();
                    MeshBoneNames[node.Name] = meshes.SelectMany(mesh => mesh.Bones).Select(b => b.Name).ToArray();
                    MeshBoneNamesByPath[meshPath] = MeshBoneNames[node.Name];
                    MeshWeightedBonesByPath[meshPath] = meshes.SelectMany(SkinWeights.UsedBones).ToArray();
                    AddPathVariants("Mesh", nodePath, node.Name);
                    // Unity's FBX importer can classify a mesh differently from Assimp when skin
                    // data is optimized or stripped. Stable fileID resolution is exact, so include
                    // both possible renderer component types as candidates.
                    AddPathVariants("SkinnedMeshRenderer", nodePath, node.Name);
                    AddPathVariants("MeshRenderer", nodePath, node.Name);
                    // A morph-only mesh is also a SkinnedMeshRenderer in Unity even
                    // when it has no skin clusters. Its channels must remain visible.
                    AddBlendShapeNames(scene, node, string.Join("/", nodePath.Select(NormalizeName)));
                    if (!skinned)
                    {
                        AddPathVariants("MeshFilter", nodePath, node.Name);
                    }
                }
            }
            // A conservative superset across every mesh/submesh and source channel. Publish only
            // after successful import so callers can prove that an animation target is absent.
            PossibleBlendShapeNames = ImportBlendShapes ? scene.Meshes.SelectMany(mesh => mesh.MeshAnimationAttachments)
                .SelectMany(shape => new[] { shape.Name, BlendShapeNameNormalizer.CollapseRepeatedName(shape.Name ?? "") })
                .Concat(_defaultWeightChannels.SelectMany(channel => new[] { channel.Name, channel.ShapeName }))
                .Concat(_blendShapeNamesByPath.Values.SelectMany(names => names))
                .Where(name => !string.IsNullOrEmpty(name)).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
            Hierarchy = UnityModelNode.Capture(scene, ImportBlendShapes, sourceTransforms);
        }
        catch (Exception ex)
        {
            // Some FBX variants are unsupported by Assimp. Explicit meta mappings still remain usable.
            Elements.Core.UniLog.Warning($"FBX fileID map generation failed ({Path.GetFileName(path)}): {ex.Message}");
        }
        finally
        {
            if (morphPath != null)
            {
                try { File.Delete(morphPath); } catch { }
            }
            if (temporaryPath != null)
            {
                try { File.Delete(temporaryPath); } catch { }
            }
        }
    }

    private void AddBlendShapeNames(Scene scene, Node node, string path)
    {
        if (!ImportBlendShapes) return;
        Mesh mesh = node.MeshIndices
            .Where(index => index >= 0 && index < scene.MeshCount)
            .Select(index => scene.Meshes[index])
            .FirstOrDefault(candidate => candidate.MeshAnimationAttachmentCount > 0);
        if (mesh == null)
        {
            return;
        }

        var names = new List<string>(mesh.MeshAnimationAttachmentCount);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (MeshAnimationAttachment attachment in mesh.MeshAnimationAttachments)
        {
            string name = BlendShapeNameNormalizer.CollapseRepeatedName(attachment.Name ?? "");
            while (!used.Add(name))
            {
                name += "_";
            }
            names.Add(name);
        }
        var aliases = BlendShapeNameNormalizer.ChannelAliases(names,
            _defaultWeightChannels.Where(c => c.RendererPath == path).Select(c => (c.Name, c.ShapeName)));
        for (int i = 0; i < names.Count; i++) names[i] = aliases.GetValueOrDefault(names[i], names[i]);
        if (aliases.Count > 0) _blendShapeAliasesByPath[path] = aliases;
        _blendShapeNames.TryAdd(node.Name, names);
        _blendShapeNamesByPath[path] = names;
        var defaults = new float[names.Count];
        for (int i = 0; _importBlendShapeDeformPercent && i < names.Count; i++)
        {
            string attachmentName = names[i];
            var channels = _defaultWeightChannels.Where(channel => channel.RendererPath == path &&
                (string.Equals(attachmentName, string.IsNullOrEmpty(channel.Name) ? channel.ShapeName : channel.Name, StringComparison.Ordinal) ||
                 string.Equals(attachmentName, $"{channel.Name}.{channel.Name}", StringComparison.Ordinal))).ToArray();
            // A channel belongs to a connected model object, not to the next same-named
            // attachment visited by Assimp. Ambiguous ownership must not select a neighbor.
            if (channels.Length == 1) defaults[i] = channels[0].Weight;
        }
        if (defaults.Any(weight => MathF.Abs(weight) > 0.001f))
        {
            _blendShapeDefaultWeightsByPath[path] = defaults;
        }
    }

    private static void CollectNodes(Node node, List<string> parentPath,
        List<(Node Node, List<string> Path)> result)
    {
        // These nodes are generated by Assimp for FBX pivots and pre/post rotations.
        // Unity file IDs and prefab paths address the authored nodes beneath them.
        if (UnityModelPath.IsTransformHelper(node.Name))
        {
            foreach (Node child in node.Children) CollectNodes(child, parentPath, result);
            return;
        }
        var path = new List<string>(parentPath);
        if (!string.IsNullOrEmpty(node.Name))
        {
            path.Add(node.Name);
        }
        result.Add((node, path));
        foreach (Node child in node.Children)
        {
            CollectNodes(child, path, result);
        }
    }

    private void AddPathVariants(string type, List<string> rawPath, string name)
    {
        // Generation 1 uses only the imported object name. This is still emitted for objects whose
        // old recycle ID cannot be reused (for example when an FBX node was renamed).
        for (int duplicateIndex = 0; duplicateIndex < 16; duplicateIndex++)
        {
            AddHashCandidate(type, name, duplicateIndex.ToString(
                System.Globalization.CultureInfo.InvariantCulture), name, Encoding.UTF8, rawPath);
        }

        // Assimp can expose an artificial FBX root, while Unity always starts the imported path at
        // //RootNode and may fold a single model root. Try the equivalent path forms; only a hash
        // that appears in YAML will be queried, so the extra candidates are harmless.
        for (int skip = 0; skip <= Math.Min(2, rawPath.Count); skip++)
        {
            var parts = new List<string> { "//RootNode" };
            parts.AddRange(rawPath.Skip(skip));
            string nodePath = string.Join("/", parts);
            string rootedNodePath = nodePath == "//RootNode"
                ? "//RootNode/root"
                : nodePath.Replace("//RootNode/", "//RootNode/root/");
            var nodePaths = new List<string> { nodePath };
            // A sole imported mesh node can be folded into Unity's synthetic "root". Do not let
            // Assimp's artificial root claim that path first; it belongs to the real child node.
            if (nodePath != "//RootNode" || (rawPath.Count > 1 && skip > 0))
            {
                nodePaths.Add(rootedNodePath);
            }
            IEnumerable<string> objectPaths = type == "GameObject"
                ? nodePaths
                : nodePaths.Select(path => $"{path}/{type}");
            foreach (string objectPath in objectPaths)
            {
                // Unity increments the suffix when imported objects collide on type/path.
                // Generate a small candidate range so prefab overrides can resolve those stable
                // IDs even though Assimp doesn't expose Unity's chosen duplicate index.
                for (int duplicateIndex = 0; duplicateIndex < 16; duplicateIndex++)
                {
                    AddHashCandidate(type, objectPath, duplicateIndex.ToString(
                        System.Globalization.CultureInfo.InvariantCulture), name, Encoding.UTF8, rawPath);
                }
            }
        }
    }

    private void AddHashCandidate(string type, string objectPath, string suffix, string name, Encoding encoding, List<string> rawPath)
    {
        byte[] bytes = encoding.GetBytes($"Type:{type}->{objectPath}{suffix}");
        long fileId = unchecked((long)XxHash64(bytes));
        _classes.TryAdd(fileId, type switch { "GameObject" => 1, "Transform" => 4, "MeshRenderer" => 23,
            "MeshFilter" => 33, "Mesh" => 43, "SkinnedMeshRenderer" => 137, _ => 0 });
        if (type is "MeshRenderer" or "SkinnedMeshRenderer" or "MeshFilter")
            _rendererComponentIds.Add(fileId);
        _names.TryAdd(fileId, NormalizeName(name));
        if (!_nodePathsById.TryGetValue(fileId, out var paths))
            _nodePathsById[fileId] = paths = new HashSet<string>(StringComparer.Ordinal);
        paths.Add(string.Join("/", rawPath.Select(NormalizeName)));
    }

    private static string NormalizeName(string name)
        => name == "//RootNode" ? "RootNode" : name;

    internal static long Compute(string type, string objectPath, int duplicateIndex)
    {
        byte[] bytes = Encoding.UTF8.GetBytes($"Type:{type}->{objectPath}{duplicateIndex}");
        return unchecked((long)XxHash64(bytes));
    }

    private static ulong XxHash64(ReadOnlySpan<byte> data)
    {
        const ulong p1 = 11400714785074694791UL;
        const ulong p2 = 14029467366897019727UL;
        const ulong p3 = 1609587929392839161UL;
        const ulong p4 = 9650029242287828579UL;
        const ulong p5 = 2870177450012600261UL;

        static ulong Round(ulong acc, ulong input)
        {
            const ulong p1 = 11400714785074694791UL;
            const ulong p2 = 14029467366897019727UL;
            acc += input * p2;
            acc = System.Numerics.BitOperations.RotateLeft(acc, 31);
            return acc * p1;
        }

        static ulong MergeRound(ulong acc, ulong value)
        {
            const ulong p1 = 11400714785074694791UL;
            const ulong p4 = 9650029242287828579UL;
            acc ^= Round(0, value);
            return acc * p1 + p4;
        }

        int offset = 0;
        ulong hash;
        if (data.Length >= 32)
        {
            ulong v1 = unchecked(p1 + p2);
            ulong v2 = p2;
            ulong v3 = 0;
            ulong v4 = unchecked(0UL - p1);
            int limit = data.Length - 32;
            do
            {
                v1 = Round(v1, System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
                offset += 8;
                v2 = Round(v2, System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
                offset += 8;
                v3 = Round(v3, System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
                offset += 8;
                v4 = Round(v4, System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
                offset += 8;
            } while (offset <= limit);
            hash = System.Numerics.BitOperations.RotateLeft(v1, 1)
                   + System.Numerics.BitOperations.RotateLeft(v2, 7)
                   + System.Numerics.BitOperations.RotateLeft(v3, 12)
                   + System.Numerics.BitOperations.RotateLeft(v4, 18);
            hash = MergeRound(hash, v1);
            hash = MergeRound(hash, v2);
            hash = MergeRound(hash, v3);
            hash = MergeRound(hash, v4);
        }
        else
        {
            hash = p5;
        }

        hash += (ulong)data.Length;
        while (offset <= data.Length - 8)
        {
            ulong lane = Round(0, System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
            hash ^= lane;
            hash = System.Numerics.BitOperations.RotateLeft(hash, 27) * p1 + p4;
            offset += 8;
        }
        if (offset <= data.Length - 4)
        {
            ulong lane = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
            hash ^= lane * p1;
            hash = System.Numerics.BitOperations.RotateLeft(hash, 23) * p2 + p3;
            offset += 4;
        }
        while (offset < data.Length)
        {
            hash ^= data[offset] * p5;
            hash = System.Numerics.BitOperations.RotateLeft(hash, 11) * p1;
            offset++;
        }
        hash ^= hash >> 33;
        hash *= p2;
        hash ^= hash >> 29;
        hash *= p3;
        hash ^= hash >> 32;
        return hash;
    }
}
