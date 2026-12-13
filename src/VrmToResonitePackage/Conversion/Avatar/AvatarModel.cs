using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

/// <summary>Avatar data shared by VRM, VRChat file imports and the Unity Editor conversion path.</summary>
public sealed class AvatarModel
{
    /// <summary>"0" or "1" (major spec version). For VRChat sources this stays 0 and is unused.</summary>
    public int SpecVersionMajor { get; set; }

    /// <summary>Origin of the data; selects coordinate handling for spring colliders etc.</summary>
    public ModelSource Source { get; set; } = ModelSource.Vrm0;

    /// <summary>
    /// True when <see cref="GlbPreprocessor.CreateImportableGlb"/> baked a Y180 rotation
    /// into the VRM0 glTF so the imported model faces +Z (engine space == Unity space).
    /// Only ever set for VRM0; VRM1 always leaves this false.
    /// </summary>
    public bool OrientationBaked { get; set; }

    /// <summary>
    /// True when <see cref="GlbPreprocessor.CreateImportableGlb"/> applied an X-axis mirror to
    /// a "proper-handed" VRM1 (e.g. exported by the Blender VRM add-on, anatomical left at -X)
    /// so it matches the ReverseX convention UniVRM/VRoid use and Resonite's importer expects.
    /// Without it the importer's X mirror leaves the avatar mirror-flipped and VRIK spins it
    /// 180°, leaving the body/head facing backwards. Only ever set for VRM1.
    /// </summary>
    public bool OrientationMirroredX { get; set; }

    /// <summary>Maps a source bone-local offset into the local axes of the imported bone.</summary>
    internal System.Numerics.Vector3 ToImportedBoneOffset(System.Numerics.Vector3 offset)
    {
        // ModelImporter flips glTF X. VRM0 stores Unity offsets (ReverseZ on export);
        // the optional Y180 bake cancels both flips. VRM1 stores glTF offsets and its
        // optional pre-import X mirror cancels the importer's X flip.
        return Source switch
        {
            ModelSource.Vrm0 when !OrientationBaked => new(-offset.X, offset.Y, -offset.Z),
            ModelSource.Vrm0 => offset,
            ModelSource.VrchatFbx => offset, // Unity prefab local axes match the imported bone.
            ModelSource.Vrm1 when OrientationMirroredX => offset,
            _ => new(-offset.X, offset.Y, offset.Z),
        };
    }

    public string Title { get; set; }
    public string Author { get; set; }

    /// <summary>Raw JSON text of the VRM meta block, preserved for Resonite-side metadata use.</summary>
    public string MetaJson { get; set; }

    /// <summary>glTF node index -> node name.</summary>
    public List<string> NodeNames { get; } = new();
    internal Dictionary<int, string> SkinImportAliases { get; } = new();
    public Dictionary<int, Vrchat.VrchatBoneTarget> NodeTargets { get; } = new();
    public string MeshBindingRootPath { get; set; }
    public int ExpressionFaceMeshIndex { get; set; } = -1;
    public HashSet<string> ExpressionVisemeNames { get; } = new(StringComparer.Ordinal);

    /// <summary>glTF node index -> mesh index (or -1).</summary>
    public List<int> NodeMeshIndices { get; } = new();

    /// <summary>glTF mesh index -> morph target names (may be empty).</summary>
    public List<List<string>> MeshTargetNames { get; } = new();

    /// <summary>glTF mesh index -> node indices that reference the mesh.</summary>
    public Dictionary<int, List<int>> MeshToNodes { get; } = new();

    /// <summary>Unity animation binding paths for synthetic meshes; these must not fall back to other renderers.</summary>
    public Dictionary<int, string> MeshBindingPaths { get; } = new();

    /// <summary>glTF texture index -> image index.</summary>
    public List<int> TextureToImage { get; } = new();

    /// <summary>glTF image index of the avatar thumbnail embedded in the VRM meta, if any.</summary>
    public int? ThumbnailImageIndex { get; set; }

    /// <summary>VRM humanoid bone name (normalized VRM1 style, camelCase) -> node index.</summary>
    public Dictionary<string, int> HumanBones { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>VRM 0.x first-person bone. A missing or negative index selects the humanoid head.</summary>
    public int FirstPersonBoneIndex { get; set; } = -1;

    /// <summary>VRM0 first-person bone-local offset, or VRM1 look-at offset from the head.</summary>
    public System.Numerics.Vector3? FirstPersonOffset { get; set; }

    public List<VrmFirstPersonMeshAnnotation> FirstPersonMeshAnnotations { get; } = new();

    public List<VrmExpression> Expressions { get; } = new();
    internal Vrchat.VrchatViewpoint RigViewpoint { get; init; }
    internal Expressions.ExpressionModel FxExpressions { get; init; }
    internal IReadOnlyDictionary<Expressions.ExpressionBinding, float> BaseExpressionInitialValues { get; init; }
    internal IReadOnlyDictionary<Expressions.ExpressionBinding, float> BlinkInitialValues { get; init; }

    internal VrmExpression FindPreset(string preset) => Expressions.FirstOrDefault(
        expression => !expression.IsCustom && string.Equals(expression.Preset, preset, StringComparison.OrdinalIgnoreCase));

    public List<VrmSpringChain> SpringChains { get; } = new();

    public List<VrmSpringCollider> SpringColliders { get; } = new();

    /// <summary>Material name -> MToon-ish display info.</summary>
    public Dictionary<string, VrmMaterialInfo> Materials { get; } = new();

    public string GetNodeName(int index)
    {
        if (index < 0 || index >= NodeNames.Count)
        {
            return null;
        }
        return NodeNames[index];
    }
}
