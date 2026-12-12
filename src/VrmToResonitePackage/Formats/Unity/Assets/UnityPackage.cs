using System.Formats.Tar;
using System.IO.Compression;

namespace VrmToResonitePackage.Unity;

/// <summary>
/// Extracts a .unitypackage (a gzip-compressed tar of <c>&lt;guid&gt;/{asset, asset.meta, pathname}</c>
/// entries) to a temporary directory and exposes the contained assets by GUID, extension and path.
/// Disposing removes the temporary directory.
/// </summary>
public sealed partial class UnityPackage : IDisposable
{
    private readonly string _root;
    private readonly Dictionary<string, UnityAsset> _byGuid;
    private readonly Dictionary<string, string> _textByGuid = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UnityScene> _sceneByGuid = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<UnityScene, (IReadOnlySet<string> RootAnimators, IReadOnlySet<string> All)> _sceneFbxReferences = new();
    // Only source model data is shared across views; composed scenes and occurrence IDs stay local.
    private readonly Dictionary<(string Path, string Meta), UnityModelFileIdResolver> _modelIds;

    internal UnityPrefabGraph PrefabGraph { get; private set; }
    private UnityObjectResolver _objectIds;
    internal UnityObjectResolver ObjectIds => _objectIds ??= new(this, guid =>
        ByGuid(guid)?.Extension is ".prefab" or ".unity" ? ReadScene(ByGuid(guid)) : null);

    internal void ResolvePrefabGraph(string rootGuid)
        => PrefabGraph = UnityPrefabGraph.Resolve(this, rootGuid);

    private UnityPackage(string root, Dictionary<string, UnityAsset> byGuid,
        Dictionary<(string Path, string Meta), UnityModelFileIdResolver> modelIds = null)
    {
        _root = root;
        _byGuid = byGuid;
        _modelIds = modelIds ?? new();
    }

    public IReadOnlyDictionary<string, UnityAsset> Assets => _byGuid;

    /// <summary>When reading a project, only this prefab is an avatar input.</summary>
    public UnityAsset InputPrefab { get; private set; }

    public IEnumerable<UnityAsset> AvatarSources => InputPrefab != null
        ? new[] { InputPrefab }
        : ByExtension(".prefab").Concat(ByExtension(".unity")).Where(asset => !asset.IsReferenceOnly);

    public static UnityPackage Open(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".prefab" => OpenProjectPrefab(path),
        ".resoponinput" => OpenEditorInput(path),
        _ => Extract(path),
    };

    private sealed record EditorAsset(string Guid, string LogicalPath, string DiskPath);
    private sealed record EditorInput(int Version, string PrefabGuid, EditorAsset[] Assets, EditorSceneObject[] SceneObjects);

    private static UnityPackage OpenEditorInput(string path)
    {
        using var stream = File.OpenRead(path);
        var input = System.Text.Json.JsonSerializer.Deserialize<EditorInput>(stream);
        if (input is not { Version: 1 or 2, Assets: not null })
            throw new InvalidDataException("Unityから受け取った変換データの形式を確認してください。");

        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in input.Assets)
        {
            if (entry == null || !Guid.TryParseExact(entry.Guid, "N", out _) || string.IsNullOrWhiteSpace(entry.LogicalPath)
                || string.IsNullOrEmpty(entry.DiskPath) || !Path.IsPathFullyQualified(entry.DiskPath) || !File.Exists(entry.DiskPath))
                throw new InvalidDataException($"Unityの参照アセットを読み込めません: {entry?.LogicalPath}");
            assets.Add(entry.Guid, new UnityAsset { Guid = entry.Guid, LogicalPath = entry.LogicalPath,
                DiskPath = entry.DiskPath, MetaPath = entry.DiskPath + ".meta" });
        }
        if (input.Version == 2)
        {
            var scene = ReadEditorScene(input.SceneObjects);
            var root = scene.RootGameObjects().Single();
            string name = scene.GameObjectName(root.FileId) ?? "Avatar";
            var source = new UnityAsset
            {
                Guid = Guid.NewGuid().ToString("N"), LogicalPath = name.Replace('/', '_').Replace('\\', '_') + ".unity",
                DiskPath = Path.GetFullPath(path), EditorScene = scene,
            };
            assets.Add(source.Guid, source);
            return new UnityPackage(null, assets) { InputPrefab = source };
        }
        if (!Guid.TryParseExact(input.PrefabGuid, "N", out _) ||
            !assets.TryGetValue(input.PrefabGuid, out var prefab) || prefab.Extension != ".prefab")
            throw new InvalidDataException("Unityの変換データに対象Prefabがありません。");
        return new UnityPackage(null, assets) { InputPrefab = prefab };
    }

    private static UnityPackage OpenProjectPrefab(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("Prefabが見つかりません。", path);
        DirectoryInfo project = new FileInfo(path).Directory;
        while (project != null && !(Directory.Exists(Path.Combine(project.FullName, "Assets")) &&
                                   Directory.Exists(Path.Combine(project.FullName, "ProjectSettings"))))
            project = project.Parent;
        if (project == null)
            throw new InvalidDataException("Unityプロジェクト内のPrefabを指定してください（AssetsとProjectSettingsが必要です）。");

        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        var cacheDirectories = UnityPackageCache.Select(project.FullName);
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        // Assets plus embedded and resolved registry packages. Project files are read-only;
        // _root stays null so Dispose never deletes any of them.
        foreach (string folder in new[] { "Assets", "Packages", "Library/PackageCache" })
        {
            string directory = Path.Combine(project.FullName, folder);
            if (!Directory.Exists(directory)) continue;
            var directories = folder == "Library/PackageCache"
                ? cacheDirectories.Select(name => Path.Combine(directory, name)) : new[] { directory };
            foreach (string meta in directories.SelectMany(d => Directory.EnumerateFiles(d, "*.meta", enumeration)))
            {
                string diskPath = meta[..^5];
                if (!File.Exists(diskPath)) continue;
                string guid = File.ReadLines(meta).FirstOrDefault(line => line.StartsWith("guid: ", StringComparison.Ordinal))?[6..].Trim();
                if (guid == null || guid.Length != 32 || !guid.All(Uri.IsHexDigit)) continue;
                string logicalPath = Path.GetRelativePath(project.FullName, diskPath).Replace('\\', '/');
                if (folder == "Library/PackageCache")
                {
                    string relative = Path.GetRelativePath(directory, diskPath).Replace('\\', '/');
                    int slash = relative.IndexOf('/');
                    string packageName = slash < 0 ? relative : relative[..slash];
                    int version = packageName.IndexOf('@');
                    if (version >= 0) packageName = packageName[..version];
                    logicalPath = "Packages/" + packageName + (slash < 0 ? "" : relative[slash..]);
                }
                var asset = new UnityAsset { Guid = guid, LogicalPath = logicalPath, DiskPath = diskPath, MetaPath = meta };
                if (!assets.TryAdd(guid, asset))
                    throw new InvalidDataException($"GUIDが重複しています: {assets[guid].LogicalPath}, {logicalPath}");
            }
        }
        UnityAsset input = assets.Values.FirstOrDefault(asset =>
            string.Equals(asset.DiskPath, path, StringComparison.OrdinalIgnoreCase));
        if (input == null)
            throw new InvalidDataException("Prefabの.metaが存在しないか、有効なGUIDがありません。");
        return new UnityPackage(null, assets) { InputPrefab = input };
    }

    public UnityAsset ByGuid(string guid)
        => guid != null && _byGuid.TryGetValue(guid, out UnityAsset a) ? a : ResolveSubAsset(guid);

    internal UnityModelFileIdResolver ModelFileIds(string guid)
    {
        UnityAsset asset = ByGuid(guid);
        // Do not cache absence: a view may install an occurrence after an unsuccessful lookup.
        if (asset?.HasContent != true) return new UnityModelFileIdResolver(asset);
        var key = (Path.GetFullPath(asset.DiskPath).ToUpperInvariant(),
            asset.MetaPath == null ? null : Path.GetFullPath(asset.MetaPath).ToUpperInvariant());
        if (!_modelIds.TryGetValue(key, out var resolver))
            _modelIds.Add(key, resolver = new UnityModelFileIdResolver(asset));
        return resolver;
    }

    // A non-owning parsing view. Source files and the caller's cached scenes stay unchanged.
    internal UnityPackage CreateView(string sourceGuid)
        => new(null, new Dictionary<string, UnityAsset>(_byGuid, StringComparer.OrdinalIgnoreCase), _modelIds)
        { InputPrefab = ByGuid(sourceGuid) };

    internal void SetViewAsset(UnityAsset asset, UnityScene scene = null)
    {
        _byGuid[asset.Guid] = asset;
        if (scene != null) _sceneByGuid[asset.Guid] = scene;
        _sceneFbxReferences.Clear();
    }

    internal (IReadOnlySet<string> RootAnimators, IReadOnlySet<string> All) SceneFbxReferences(UnityScene scene)
    {
        if (_sceneFbxReferences.TryGetValue(scene, out var cached)) return cached;
        var animators = scene.RootGameObjects().SelectMany(scene.ComponentsOf)
            .Where(component => component.ClassId == 95)
            .Select(component => component.Root?["m_Avatar"]?.Guid)
            .Where(guid => ByGuid(guid)?.Extension == ".fbx").ToHashSet(StringComparer.Ordinal);
        var models = scene.MeshRenderers.Select(renderer => scene.RendererMesh(renderer)?.Guid)
            .Where(guid => ByGuid(guid)?.Extension == ".fbx").ToHashSet(StringComparer.Ordinal);
        models.UnionWith(animators);
        return _sceneFbxReferences[scene] = (animators, models);
    }

    public IEnumerable<UnityAsset> ByExtension(string extensionWithDot)
        => _byGuid.Values.Where(a => a.Extension == extensionWithDot.ToLowerInvariant()).ToArray();

    public string ReadText(UnityAsset asset)
    {
        if (asset?.HasContent != true)
        {
            return null;
        }
        if (!_textByGuid.TryGetValue(asset.Guid, out string text))
        {
            text = File.ReadAllText(asset.DiskPath);
            _textByGuid.Add(asset.Guid, text);
        }
        return text;
    }

    /// <summary>
    /// Parses and caches a prefab/scene for the lifetime of this extracted package. Prefab variants
    /// repeatedly reference the same bases, so reparsing by traversal path can otherwise become
    /// prohibitively expensive for packages with many color/costume variants.
    /// </summary>
    public UnityScene ReadScene(UnityAsset asset)
    {
        if (asset?.HasContent != true)
        {
            return null;
        }
        if (PrefabGraph?.Scene(asset.Guid) is {} resolved) return resolved;
        if (!_sceneByGuid.TryGetValue(asset.Guid, out UnityScene scene))
        {
            scene = ReadAssetScene(asset);
            _sceneByGuid.Add(asset.Guid, scene);
        }
        return scene;
    }

    public static UnityPackage Extract(string packagePath)
    {
        string root = Path.Combine(Path.GetTempPath(), "ResoPon", "upkg_" + Guid.NewGuid().ToString("N"));
        string staging = Path.Combine(root, "staging");
        Directory.CreateDirectory(staging);

        // Pass 1: extract the raw <guid>/{asset,pathname,...} tree.
        using (FileStream file = File.OpenRead(packagePath))
        using (var gzip = new GZipStream(file, CompressionMode.Decompress))
        using (var tar = new TarReader(gzip))
        {
            TarEntry entry;
            while ((entry = tar.GetNextEntry()) != null)
            {
                string name = entry.Name.Replace('\\', '/').TrimStart('.', '/');
                if (string.IsNullOrEmpty(name) || entry.EntryType is TarEntryType.Directory)
                {
                    continue;
                }
                string destination = Path.Combine(staging, name);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                entry.ExtractToFile(destination, overwrite: true);
            }
        }

        // Pass 2: map each guid folder to its logical path + content file.
        var byGuid = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (string guidDir in Directory.EnumerateDirectories(staging))
        {
            string guid = Path.GetFileName(guidDir);
            string pathnameFile = Path.Combine(guidDir, "pathname");
            if (!File.Exists(pathnameFile))
            {
                continue;
            }
            // "pathname" may contain a trailing "00" marker line; the first line is the path.
            string logicalPath = File.ReadAllLines(pathnameFile).FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(logicalPath))
            {
                continue;
            }
            string assetFile = Path.Combine(guidDir, "asset");
            string metaFile = Path.Combine(guidDir, "asset.meta");
            byGuid[guid] = new UnityAsset
            {
                Guid = guid,
                LogicalPath = logicalPath,
                DiskPath = File.Exists(assetFile) ? assetFile : null,
                MetaPath = File.Exists(metaFile) ? metaFile : null,
            };
        }
        return new UnityPackage(root, byGuid);
    }

    public void Dispose()
    {
        foreach (var file in _serializedFiles.Values) file?.Dispose();
        try
        {
            if (_nativeAssetDirectory != null && Directory.Exists(_nativeAssetDirectory))
                Directory.Delete(_nativeAssetDirectory, recursive: true);
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // Temp cleanup is best-effort.
        }
    }
}
