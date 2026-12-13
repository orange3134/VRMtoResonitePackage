namespace VrmToResonitePackage.Unity;

public sealed partial class UnityPackage
{
    private readonly Dictionary<string, UnitySerializedAssets> _serializedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UnityScene> _yamlByPath = new(StringComparer.OrdinalIgnoreCase);
    private string _nativeAssetDirectory;

    private static bool IsNativeContainer(UnityAsset asset) =>
        asset?.Extension is ".asset" or ".mat" or ".anim" or ".controller" or ".prefab" or ".unity";

    private UnitySerializedAssets SerializedFile(UnityAsset asset)
    {
        if (!IsNativeContainer(asset) || !asset.HasContent) return null;
        if (_serializedFiles.TryGetValue(asset.DiskPath, out var file)) return file;
        using var stream = File.OpenRead(asset.DiskPath);
        // SerializedFile headers begin with a big endian metadata size (zero in v22).
        file = stream.ReadByte() == 0 ? new UnitySerializedAssets(asset) : null;
        _serializedFiles.Add(asset.DiskPath, file);
        return file;
    }

    internal YamlDocument ReadAssetDocument(string guid, long id)
    {
        var asset = ByGuid(guid);
        var binary = SerializedFile(asset);
        return binary != null ? binary.Read(id) : asset?.HasContent == true ? ReadYamlScene(asset).Doc(id) : null;
    }

    internal UnityScene ReadController(YamlNode reference)
        => ReadController(reference?.Guid, reference?.FileID);

    internal UnityScene ReadController(string guid, long? fileId)
    {
        var asset = ByGuid(guid);
        if (asset?.HasContent != true || asset.Extension is not (".controller" or ".asset")) return null;
        var scene = ReadScene(asset);
        long id = fileId ?? (asset.Extension == ".controller" && scene.Documents.Values.Count(d => d.ClassId == 91) == 1
            ? scene.Documents.Values.Single(d => d.ClassId == 91).FileId : 0);
        if (scene.Doc(id)?.ClassId != 91) return null;
        return UnityScene.FromDocuments(scene.Documents.Values.Where(d => d.ClassId != 91 || d.FileId == id));
    }

    private UnityScene ReadAssetScene(UnityAsset asset)
    {
        UnityScene scene;
        if (asset.SubAssetId is long id)
            scene = UnityScene.FromDocuments([ReadAssetDocument(asset.SourceGuid, id)]);
        else if (SerializedFile(asset) is {} binary)
            scene = UnityScene.FromDocuments(binary.SceneIds.Select(binary.Read));
        else
            scene = ReadYamlScene(asset);
        foreach (var document in scene.Documents.Values)
            NormalizeAssetReferences(document.Root, asset.SourceGuid ?? asset.Guid, document.ClassId == 21);
        return scene;
    }

    private UnityScene ReadYamlScene(UnityAsset asset)
    {
        if (asset.EditorScene != null) return asset.EditorScene;
        if (!_yamlByPath.TryGetValue(asset.DiskPath, out var scene))
            _yamlByPath.Add(asset.DiskPath, scene = UnityScene.Parse(ReadText(asset)));
        return scene;
    }

    private int NativeClassId(UnityAsset asset, long id) => SerializedFile(asset)?.ClassId(id) ??
        ReadYamlScene(asset).Doc(id)?.ClassId ?? 0;

    internal string MaterialGuid(YamlNode reference, string owner = null)
    {
        if (reference?.FileID is not long id) return reference?.Guid;
        if (id == 0) return null;
        string guid = reference.Guid ?? owner;
        var asset = ByGuid(guid);
        if (asset?.SubAssetId is long subId)
            return subId == id && asset.Extension == ".mat" ? guid : null;
        if (!IsNativeContainer(asset) || !asset.HasContent) return guid;
        if (NativeClassId(asset, id) != 21) return null;
        // Keep the ordinary .mat path usable in material selections; only subassets need a composite key.
        return asset.Extension == ".mat" && id == 2100000 ? guid : $"{asset.SourceGuid ?? guid}@{id}";
    }

    // Existing material/texture caches use string keys. Include fileID for native subassets;
    // keep scene/animation references in their containing file's identity space.
    private void NormalizeAssetReferences(YamlNode node, string owner, bool material, bool textureReference = false)
    {
        if (node?.Map != null)
        {
            if (node.FileID is long id && id != 0)
            {
                var source = ByGuid(node.Guid ?? owner);
                if (IsNativeContainer(source) && (textureReference || source.Extension == ".asset") && source.HasContent)
                {
                    int type = NativeClassId(source, id);
                    if (textureReference && type is not (28 or 84))
                    {
                        Console.WriteLine($"Skipping native texture reference {source.LogicalPath} fileID {id} (class {type}).");
                        node.Map.Remove("guid");
                        node.Map["fileID"] = new() { ScalarValue = "0" };
                    }
                    else if (type is 21 or 28 || (textureReference && type == 84))
                        node.Map["guid"] = new() { ScalarValue = $"{source.Guid}@{id}" };
                    else if (type == 74 && node.Guid == null)
                        // YAML stores same-file clips as local PPtrs; clip readers need the
                        // containing asset just like binary references. Graph nodes stay local.
                        node.Map["guid"] = new() { ScalarValue = source.Guid };
                }
                return;
            }
            foreach (var (name, child) in node.Map)
                NormalizeAssetReferences(child, owner, material, textureReference: material && name == "m_Texture");
        }
        if (node?.Seq != null)
            foreach (var child in node.Seq) NormalizeAssetReferences(child, owner, material);
    }

    private UnityAsset ResolveSubAsset(string key)
    {
        if (key == null) return null;
        int split = key.LastIndexOf('@');
        if (split < 0 || !long.TryParse(key.AsSpan(split + 1), out long id)) return null;
        var source = ByGuid(key[..split]);
        if (source == null) return null;
        var doc = ReadAssetDocument(source.Guid, id);
        if (doc == null) throw new InvalidDataException($"Unity subasset missing: {key}");
        var alias = new UnityAsset { Guid = key, SourceGuid = source.Guid, SubAssetId = id,
            DiskPath = source.DiskPath, MetaPath = source.MetaPath,
            LogicalPath = source.LogicalPath + "/" + id + (doc.ClassId switch
            {
                21 => ".mat", 28 => ".png", 84 => ".renderTexture", _ => ".asset"
            }) };
        if (doc.ClassId == 28)
        {
            _nativeAssetDirectory ??= Path.Combine(Path.GetTempPath(), "ResoPon", "native_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_nativeAssetDirectory);
            alias.DiskPath = Path.Combine(_nativeAssetDirectory, source.Guid + "_" + id + ".png");
            alias.MetaPath = alias.DiskPath + ".meta";
            try
            {
                UnityNativeTexture.WritePng(doc.Root, alias.DiskPath);
            }
            catch (Exception ex) when (ex is InvalidDataException or FormatException or OverflowException)
            {
                Console.WriteLine($"Could not extract Texture2D {key} from {source.LogicalPath}: {ex.Message}");
                alias.DiskPath = alias.MetaPath = null;
                _byGuid.Add(key, alias);
                return alias;
            }
            var settings = doc.Root["m_TextureSettings"];
            int wrap = settings?["m_WrapMode"]?.AsInt() ?? 0;
            int wrapU = settings?["m_WrapU"]?.AsInt() ?? wrap;
            int wrapV = settings?["m_WrapV"]?.AsInt() ?? wrap;
            File.WriteAllText(alias.MetaPath, $"TextureImporter:\n  mipmaps:\n    sRGBTexture: {doc.Root["m_ColorSpace"]?.AsInt(1) ?? 1}\n  textureSettings:\n    filterMode: {settings?["m_FilterMode"]?.AsInt(1) ?? 1}\n    wrapU: {wrapU}\n    wrapV: {wrapV}\n");
        }
        _byGuid.Add(key, alias);
        return alias;
    }
}
