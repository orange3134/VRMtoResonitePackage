namespace VrmToResonitePackage.Unity;

/// <summary>One asset inside a .unitypackage, keyed by its Unity GUID.</summary>
public sealed class UnityAsset
{
    internal ResoPon.Contracts.AvatarTexture Texture { get; init; }
    internal UnityScene EditorScene { get; init; }
    internal long? SubAssetId { get; init; }
    internal bool IsReferenceOnly { get; init; }
    public string Guid { get; init; }

    /// <summary>Original asset GUID, retained when Guid identifies a parsing occurrence.</summary>
    public string SourceGuid { get; init; }
    public string OccurrencePath { get; init; }
    /// <summary>Imported solely to supply meshes authored outside a model PrefabInstance.</summary>
    public bool IsMeshTemplate { get; init; }

    /// <summary>Logical project-relative path, e.g. "Assets/Foo/Bar.prefab" (from the entry's "pathname").</summary>
    public string LogicalPath { get; init; }

    /// <summary>Path on disk where the asset's binary content ("asset" entry) was extracted, or null for folders.</summary>
    public string DiskPath { get; set; }

    /// <summary>Path on disk of the asset's ".meta" importer settings ("asset.meta" entry), or null.</summary>
    public string MetaPath { get; set; }

    public string Extension => Path.GetExtension(LogicalPath ?? "").ToLowerInvariant();
    public bool IsRenderTexture => Extension == ".rendertexture";

    public bool HasContent => DiskPath != null && File.Exists(DiskPath);
}
