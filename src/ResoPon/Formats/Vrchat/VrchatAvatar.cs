using Vec3 = System.Numerics.Vector3;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage.Vrchat;

/// <summary>
/// VRChat avatar data that <see cref="VrchatModelAdapter"/> maps to the shared <see cref="AvatarModel"/>.
/// Model paths and authored object identities distinguish objects with the same name.
/// Display names support diagnostics and legacy input.
/// </summary>
public sealed class VrchatAvatar
{
    internal IReadOnlyList<VrchatBoneTarget> IndexedNodes { get; init; } = [];
    internal VrchatFbxAsset PrimaryFbx { get; } = new();
    public Expressions.ExpressionModel Expressions { get; set; } = new();
    public VrchatBoneTarget ExpressionFaceTarget { get; set; }
    public VrchatBoneTarget ExpressionRootTarget { get; set; }
    // A regular prefab's retained FBX can have synthetic ancestors absent from Unity paths.
    public bool HasUnpackedRootPlacement { get; set; }
    public string ExpressionFacePath { get; set; }
    public HashSet<string> ExpressionVisemeNames { get; } = new(StringComparer.Ordinal);
    public string VisemeRendererName { get; set; }
    public string VisemeRendererPath { get; set; }
    public string EyelidRendererPath { get; set; }
    internal Dictionary<string, IReadOnlyList<string>> DescriptorFaceChannels { get; } = new(StringComparer.Ordinal);
    public List<VrchatPhysicsPlacement> PhysicsPlacements { get; } = new();
    /// <summary>Root prefab GameObject name (also the avatar/display name).</summary>
    public string Name { get; set; }

    public string PrefabPath { get; set; }
    public string DescriptorRootKey { get; set; }
    public VrchatBoneTarget DescriptorRootTarget { get; set; }

    /// <summary>Disk path of the humanoid FBX to import.</summary>
    public string FbxPath { get => PrimaryFbx.Path; set => PrimaryFbx.Path = value; }

    public string FbxGuid { get => PrimaryFbx.Guid; set => PrimaryFbx.Guid = value; }
    internal HashSet<string> ModelsWithoutBlendShapes { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, IReadOnlyDictionary<long, string>> ShapeGeometryNamesByModel { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Scale baked during Assimp import to reproduce Unity ModelImporter file-unit conversion.</summary>
    public float FbxImportScale { get => PrimaryFbx.ImportScale; set => PrimaryFbx.ImportScale = value; }

    public string FbxUpAxis { get; set; } = "unknown";

    /// <summary>Prefab-authored placement for the primary humanoid FBX instance.</summary>
    public string FbxInstanceName { get => PrimaryFbx.InstanceName; set => PrimaryFbx.InstanceName = value; }
    public string FbxParentFbxGuid { get => PrimaryFbx.ParentFbxGuid; set => PrimaryFbx.ParentFbxGuid = value; }
    public string FbxParentNodeName { get => PrimaryFbx.ParentNodeName; set => PrimaryFbx.ParentNodeName = value; }
    public string FbxTransformNodeName { get => PrimaryFbx.TransformNodeName; set => PrimaryFbx.TransformNodeName = value; }
    public Vec3 FbxLocalPosition { get => PrimaryFbx.LocalPosition; set => PrimaryFbx.LocalPosition = value; }
    public System.Numerics.Quaternion FbxLocalRotation { get => PrimaryFbx.LocalRotation; set => PrimaryFbx.LocalRotation = value; }
    public Vec3 FbxLocalScale { get => PrimaryFbx.LocalScale; set => PrimaryFbx.LocalScale = value; }
    public List<VrchatPrefabTransform> FbxParentTransforms => PrimaryFbx.ParentTransforms;

    /// <summary>Additional FBXs composed into the selected prefab, such as separate hair/accessory models.</summary>
    public List<VrchatFbxAsset> AdditionalFbxs { get; } = new();

    internal VrchatFbxAsset FindFbx(string guid)
    {
        if (guid == null) return null;
        if (string.Equals(guid, FbxGuid, StringComparison.OrdinalIgnoreCase)) return PrimaryFbx;
        return AdditionalFbxs.FirstOrDefault(model => string.Equals(model.Guid, guid, StringComparison.OrdinalIgnoreCase));
    }

    internal float ImportScaleFor(string guid) => FindFbx(guid)?.ImportScale ?? 1f;

    internal IReadOnlyList<VrchatFbxAsset> ModelsInPlacementOrder()
    {
        var ordered = new List<VrchatFbxAsset>();
        var placed = new HashSet<VrchatFbxAsset>();
        var visiting = new HashSet<VrchatFbxAsset>();
        Visit(PrimaryFbx);
        foreach (var model in AdditionalFbxs) Visit(model);
        return ordered;

        void Visit(VrchatFbxAsset model)
        {
            if (placed.Contains(model)) return;
            if (!visiting.Add(model)) throw new InvalidDataException($"Cyclic FBX placement: {model.Guid}");
            if (FindFbx(model.ParentFbxGuid) is { } parent) Visit(parent);
            visiting.Remove(model);
            placed.Add(model);
            ordered.Add(model);
        }
    }

    public List<VrchatMeshCopy> MeshCopies { get; } = new();

    /// <summary>VRM-style humanoid bone name (camelCase) -> bone GameObject/transform name.</summary>
    public Dictionary<string, string> HumanBones { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Humanoid references scoped to the selected body model and its original node paths.</summary>
    public Dictionary<string, VrchatBoneTarget> HumanBoneTargets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>VRChat ViewPosition: unscaled Unity-world-axis offset from the descriptor origin, in meters.</summary>
    public Vec3? ViewPosition { get; set; }
    internal VrchatViewpoint RigViewpoint { get; set; }

    public string LeftEyeBoneName { get; set; }
    public string RightEyeBoneName { get; set; }
    public VrchatBoneTarget LeftEyeBoneTarget { get; set; }
    public VrchatBoneTarget RightEyeBoneTarget { get; set; }

    public List<VrchatViseme> Visemes { get; } = new();

    /// <summary>Blink shape, resolved by blendshape index on a named mesh (VRChat stores an index).</summary>
    public VrchatBlink Blink { get; set; }
    internal string BlinkFallbackSource { get; set; }
    internal UnityObjectId? UnresolvedBlinkRenderer { get; set; }
    internal bool HasMissingAnimatorBlinkChannel { get; set; }
    public List<VrchatBlink> AdditionalBlinks { get; } = new();
    // Authored eyelid startup values and native blink resets are applied after prefab weights.
    public Dictionary<Expressions.ExpressionBinding, float> BlinkInitialValues { get; } = new();
    // FX's base layer supplies the neutral stream below gesture expressions.
    public Dictionary<Expressions.ExpressionBinding, float> BaseExpressionInitialValues { get; } = new();

    public List<VrchatPhysBone> PhysBones { get; } = new();

    /// <summary>Per-renderer material assignment (GameObject name -> ordered liltoon .mat guids).</summary>
    public List<VrchatRendererMaterials> RendererMaterials { get; } = new();

    /// <summary>
    /// Original FBX blendshape order by renderer name, before Resonite strips sub-threshold shapes.
    /// </summary>
    public Dictionary<string, IReadOnlyList<string>> FbxBlendShapeNames { get; } =
        new(StringComparer.Ordinal);
    public Dictionary<VrchatGameObjectReference, IReadOnlyList<string>> ModelBlendShapeNames { get; } = new();
    public Dictionary<VrchatModelRendererReference, IReadOnlyList<string>> ModelBlendShapeNamesByPath { get; } = new();
    internal Dictionary<string, UnitySkinWeights> ModelSkinWeights { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<VrchatModelRendererReference, IReadOnlyDictionary<string, string>> ModelBlendShapeAliasesByPath { get; } = new();

    public IReadOnlyList<string> BlendShapeNamesFor(string fbxGuid, string rendererName, string objectKey = null,
        string rendererPath = null)
    {
        if (objectKey != null)
        {
            var copy = MeshCopies.FirstOrDefault(c => c.Transform?.GameObjectKey == objectKey);
            if (copy != null) return copy.BlendShapeNames;
        }
        if (rendererPath != null)
            return ModelBlendShapeNamesByPath.GetValueOrDefault(new(fbxGuid, rendererPath));
        return fbxGuid != null
            ? ModelBlendShapeNames.GetValueOrDefault(new VrchatGameObjectReference(fbxGuid, rendererName))
            : FbxBlendShapeNames.GetValueOrDefault(rendererName);
    }
    public Dictionary<VrchatModelRendererReference, IReadOnlyList<float>> FbxBlendShapeDefaultWeights { get; } = new();

    /// <summary>
    /// FBX embedded material name -> Unity .mat guid, from ModelImporter.externalObjects or
    /// deterministic ModelImporter material search metadata.
    /// Used when a prefab variant keeps the FBX renderer hierarchy as stripped objects.
    /// </summary>
    public Dictionary<string, string> FbxMaterialGuids { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Legacy name filters for inactive prefab templates without an authored placement.
    /// Model overrides and placed objects carry their identity in HierarchyActiveStates.
    /// </summary>
    public List<VrchatGameObjectReference> InactiveGameObjects { get; } = new();

    /// <summary>Effective FBX GameObject names, keyed by occurrence and original model path.</summary>
    public Dictionary<VrchatBoneTarget, string> ModelObjectNames { get; } = new();

    /// <summary>Authored local scale axes on internal model nodes; unset axes retain imported values.</summary>
    public Dictionary<VrchatBoneTarget, VrchatModelScaleOverride> ModelObjectScales { get; } = new();
    internal Dictionary<VrchatBoneTarget, VrchatModelPoseOverride> ModelObjectPoses { get; } = new();

    /// <summary>Saved local poses of unpacked model bones, including unweighted skeleton ancestors.</summary>
    public Dictionary<VrchatBoneTarget, VrchatAuthoredBoneTransform> AuthoredBoneTransforms { get; } = new();

    /// <summary>Imported skeleton nodes verified to exist in the authored prefab, even without pose overrides.</summary>
    public HashSet<VrchatBoneTarget> AuthoredImportedBones { get; } = new();

    /// <summary>Effective Unity child order, identified by prefab occurrence rather than names.</summary>
    public List<VrchatHierarchyOrder> HierarchyOrders { get; } = new();

    /// <summary>Effective activeSelf values, scoped by model path or authored prefab occurrence.</summary>
    public Dictionary<VrchatBoneTarget, bool> HierarchyActiveStates { get; } = new();

    /// <summary>
    /// All GameObject names present in the selected prefab's hierarchy. Used to drop imported FBX
    /// meshes that the prefab deleted (avatars built by removing mesh objects from a shared FBX).
    /// </summary>
    public HashSet<string> PrefabGameObjectNames { get; } = new(StringComparer.Ordinal);

    /// <summary>Variant renderer inclusion, scoped by source model so clothing cannot delete a
    /// same-named renderer in the avatar's body model. False entries retain explicit exclusions.</summary>
    public Dictionary<VrchatGameObjectReference, bool> PrefabRendererStates { get; } = new();
    /// <summary>Removed FBX renderer/MeshFilter components. Preserve their objects and children.</summary>
    public HashSet<VrchatModelRendererReference> RemovedModelRenderers { get; } = new();
    /// <summary>Models imported for skeleton/mesh templates, without an authored FBX instance.
    /// Keep their bones and objects, but remove their original renderer components after copying.</summary>
    public HashSet<string> UninstantiatedFbxGuids { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Whole excluded models; never import their geometry or skeletons.</summary>
    public HashSet<string> EditorOnlyFbxGuids { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Excluded model nodes, including bones and non-rendering objects.</summary>
    public HashSet<VrchatGameObjectReference> EditorOnlyModelObjects { get; } = new();
    /// <summary>Excluded model paths, preserving identity when different branches share node names.</summary>
    public Dictionary<string, HashSet<string>> EditorOnlyModelPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Excluded authored/stripped GameObject IDs for filtering component conversion.</summary>
    public Dictionary<string, HashSet<long>> EditorOnlyPrefabObjects { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool ShouldKeepRenderer(string fbxGuid, string name)
    {
        if (PrefabRendererStates.Count == 0)
            return PrefabGameObjectNames.Count == 0 || PrefabGameObjectNames.Contains(name);
        return PrefabRendererStates.TryGetValue(new VrchatGameObjectReference(fbxGuid, name), out bool keep)
            ? keep
            : PrefabRendererStates.GetValueOrDefault(new VrchatGameObjectReference(null, name));
    }

    /// <summary>Subset of Modular Avatar build operations that affect imported hierarchy/bone bindings.</summary>
    public List<VrchatModularMergeArmature> ModularMergeArmatures { get; } = new();
    public List<VrchatModularBoneProxy> ModularBoneProxies { get; } = new();
}

public sealed class VrchatFbxAsset
{
    internal string OriginalGuid { get; set; }
    public string Path { get; set; }
    public string Guid { get; set; }
    public bool IsMeshTemplate { get; set; }
    public float ImportScale { get; set; } = 1f;
    public string InstanceName { get; set; }
    public string ParentFbxGuid { get; set; }
    public string ParentNodeName { get; set; }
    internal string ParentNodePath { get; set; }
    public string TransformNodeName { get; set; }
    public Vec3 LocalPosition { get; set; }
    public System.Numerics.Quaternion LocalRotation { get; set; } = System.Numerics.Quaternion.Identity;
    public Vec3 LocalScale { get; set; } = Vec3.One;
    public List<VrchatPrefabTransform> ParentTransforms { get; } = new();
    public Dictionary<string, string> MaterialGuids { get; } = new(StringComparer.Ordinal);
}

/// <summary>An ordinary GameObject authored in a prefab between imported FBX hierarchies.</summary>
public sealed class VrchatPrefabTransform
{
    public VrchatBoneTarget ImportedBone { get; set; }
    public string Key { get; set; }
    public string GameObjectKey { get; set; }
    public string Name { get; set; }
    public bool Active { get; set; } = true;
    public Vec3 LocalPosition { get; set; }
    public System.Numerics.Quaternion LocalRotation { get; set; } = System.Numerics.Quaternion.Identity;
    public Vec3 LocalScale { get; set; } = Vec3.One;
}

public sealed class VrchatPhysicsPlacement
{
    public string ParentFbxGuid { get; set; }
    public string ParentName { get; set; }
    internal string ParentNodePath { get; set; }
    public List<VrchatPrefabTransform> Transforms { get; } = new();
}

public sealed record VrchatGameObjectReference(string FbxGuid, string Name);

public sealed record VrchatHierarchyOrder(VrchatBoneTarget Parent, IReadOnlyList<VrchatBoneTarget> Children);

public readonly record struct VrchatModelScaleOverride(float? X = null, float? Y = null, float? Z = null);

internal sealed class VrchatModelPoseOverride
{
    public Dictionary<int, float> Position { get; } = new();
    public Dictionary<int, float> Rotation { get; } = new();
}

public sealed record VrchatAuthoredBoneTransform(Vec3? Position, System.Numerics.Quaternion? Rotation, Vec3? Scale);

/// <summary>A renderer in one imported model occurrence, using its full source path.</summary>
public sealed record VrchatModelRendererReference
{
    public string FbxGuid { get; }
    public string Path { get; }
    public VrchatModelRendererReference(string fbxGuid, string path)
    {
        FbxGuid = fbxGuid?.ToLowerInvariant();
        path = path?.TrimStart('/');
        Path = path == null || path == "RootNode" || path.StartsWith("RootNode/", StringComparison.Ordinal)
            ? path : path.Length == 0 ? "RootNode" : "RootNode/" + path;
    }
}

public sealed record VrchatMeshCopy(string FbxGuid, string SourceName, string Name, bool Active, bool Enabled)
{
    internal Unity.YamlNode GeneratedMesh { get; init; }
    internal bool BuiltInSphere { get; init; }
    internal bool HasGeneratedTemplate => GeneratedMesh != null || BuiltInSphere;
    public IReadOnlyList<string> BlendShapeNames { get; set; } = Array.Empty<string>();
    public bool IsSkinned { get; init; } = true;
    public string SourcePath { get; init; }
    public string PrefabGuid { get; init; }
    public long RendererFileId { get; init; }
    public long GameObjectFileId { get; init; }
    public bool ReplaceSourceRenderer { get; init; }
    /// <summary>Keep the authored object/children, but omit a removed renderer or MeshFilter.</summary>
    public bool RendererRemoved { get; set; }
    public VrchatPrefabTransform Transform { get; set; }
    public string ParentFbxGuid { get; set; }
    public string ParentName { get; set; }
    internal string ParentNodePath { get; set; }
    public List<VrchatPrefabTransform> ParentTransforms { get; } = new();
    public Dictionary<int, VrchatBoneTarget> BoneTargets { get; } = new();
    internal HashSet<int> EditorOnlyBoneIndices { get; } = new();
    public List<string> SourceBoneNames { get; } = new();
}

/// <summary>A serialized bone reference, scoped to its model and complete transform path.</summary>
public sealed record VrchatBoneTarget(string FbxGuid, string Name, string Path = null,
    string PrefabGuid = null, long TransformFileId = 0)
{
    internal int? NodeIndex { get; init; }
}

public sealed class VrchatModularMergeArmature
{
    public string SourceName { get; set; }
    public string TargetName { get; set; }
    public VrchatBoneTarget SourceBoneTarget { get; set; }
    public VrchatBoneTarget TargetBoneTarget { get; set; }
    public string TargetPath { get; set; }
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public bool MangleNames { get; set; } = true;
}

public sealed class VrchatModularBoneProxy
{
    public string SourceName { get; set; }
    public string TargetName { get; set; }
    public VrchatBoneTarget SourceBoneTarget { get; set; }
    public VrchatBoneTarget TargetBoneTarget { get; set; }
    /// <summary>Path relative to TargetBoneTarget, or the descriptor root when it is null.</summary>
    public string TargetPath { get; set; }
    public int AttachmentMode { get; set; }
    public bool MatchScale { get; set; }
}

/// <summary>One avatar prefab a package offers for conversion.</summary>
public sealed record VrchatAvatarChoice(
    string Name,
    string SourcePath,
    int Size,
    bool HasOwnDescriptor,
    bool IsPrefabVariant,
    bool IsComposedPrefab)
{
    public AvatarCandidateId Id { get; init; }
}

public sealed record AvatarCandidateId(string SourceGuid, long DescriptorId)
{
    public override string ToString() => FormattableString.Invariant($"{SourceGuid}:{DescriptorId}");

    public static AvatarCandidateId Parse(string text)
    {
        var parts = text.Split(':');
        if (parts.Length != 2 || !Guid.TryParseExact(parts[0], "N", out var guid) ||
            !long.TryParse(parts[1], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long descriptor))
            throw new ArgumentException($"Invalid avatar candidate ID: {text}");
        return new(guid.ToString("N"), descriptor);
    }
}

public sealed class VrchatViseme
{
    public bool RequireNamedRenderer { get; set; }
    public VrchatBoneTarget MeshTarget { get; set; }
    public string MeshGameObjectPath { get; set; }
    public string ResonitePreset { get; set; } // aa / ih / ou / ee / oh
    public string BlendShapeName { get; set; }
    public string MeshGameObjectName { get; set; }
}

public sealed class VrchatBlink
{
    public string Preset { get; set; } = "blink";
    public VrchatBoneTarget MeshTarget { get; set; }
    public string MeshGameObjectPath { get; set; }
    public string BlendShapeName { get; set; }
    public string MeshGameObjectName { get; set; }
    public int BlendShapeIndex { get; set; }
}

public sealed class VrchatPhysBone
{
    public bool Enabled { get; set; } = true;
    public string RootBoneName { get; set; }
    public VrchatBoneTarget RootBoneTarget { get; set; }
    internal VrchatBoneTarget ComponentOwner { get; set; }
    internal string ComponentOwnerTemplate { get; set; }
    public List<string> IgnoreBoneNames { get; } = new();
    public List<VrchatBoneTarget> IgnoreBoneTargets { get; } = new();

    public float Pull { get; set; } = 0.2f;
    public float Spring { get; set; } = 0.2f;
    public float Stiffness { get; set; } = 0.2f;
    public float Gravity { get; set; }
    public float GravityFalloff { get; set; }
    public float Immobile { get; set; }
    public float Radius { get; set; }
    internal Func<int, Expressions.ExpressionCurve> BuildRadiusCurve { get; set; }
    internal bool IgnoreMultiChild { get; set; }
    internal VrmSpringAngleSegment? AngleSegment { get; set; }

    public List<VrchatPhysBoneCollider> Colliders { get; } = new();
    internal IEnumerable<VrchatPhysBoneCollider> EnabledColliders => Colliders.Where(collider => collider.Enabled);
}

public sealed class VrchatPhysBoneCollider
{
    public bool Enabled { get; set; } = true;
    private (Vec3 Center, Vec3 Direction, float Height, Vec3 Start, Vec3? End, float Radius)? authoredCapsule;
    /// <summary>The explicit rootTransform or the collider's own transform.</summary>
    public string AttachBoneName { get; set; }
    public VrchatBoneTarget AttachBoneTarget { get; set; }

    /// <summary>Sphere centre or first capsule endpoint in the attach bone's local space.</summary>
    public Vec3 Offset { get; set; }

    /// <summary>Second capsule endpoint, or null for a sphere.</summary>
    public Vec3? Tail { get; set; }

    /// <summary>Authored radius in meters. Use 1 mm when the input has no usable radius.</summary>
    public float Radius { get; set => field = float.IsFinite(value) && value > 0f ? value : 0.001f; } = 0.001f;

    internal void SetCapsule(Vec3 center, Vec3 direction, float height)
    {
        // Keep the public endpoint representation. For conversion use the authored
        // height directly, including short capsules and offsets subject to rounding.
        float halfSpan = Math.Max(0f, height * .5f - Radius);
        Offset = center - direction * halfSpan;
        Tail = halfSpan > 0 ? center + direction * halfSpan : null;
        authoredCapsule = (center, direction, height, Offset, Tail, Radius);
    }

    internal (Vec3 Center, Vec3 Direction, float Height) Geometry()
    {
        if (authoredCapsule is { Height: > 0f } shape && (Offset, Tail, Radius) == (shape.Start, shape.End, shape.Radius))
            return (shape.Center, shape.Direction, shape.Height);
        if (Tail is not { } end || end == Offset) return (Offset, Vec3.Zero, 0f);
        Vec3 span = end - Offset;
        return (Offset + span * .5f, Vec3.Normalize(span), span.Length() + 2f * Radius);
    }
}

public sealed class VrchatRendererMaterials
{
    public string PrefabObjectKey { get; set; }
    /// <summary>Original imported renderer path; authored copies resolve by PrefabObjectKey first.</summary>
    public string SourcePath { get; set; }
    /// <summary>
    /// FBX that owns this renderer. Null keeps name-only matching for prefab-authored renderers
    /// that cannot be traced back to a model asset.
    /// </summary>
    public string FbxGuid { get; set; }
    public string RendererGameObjectName { get; set; }
    public List<string> MaterialGuids { get; } = new();
    internal bool HasMaterialSlotCount { get; private set; }
    internal HashSet<int> ClearedMaterialSlots { get; } = new();

    internal void ResizeMaterialSlots(int count)
    {
        if (count < 0 || count > UnityPropertyOverrides.MaxArrayLength)
            throw new InvalidDataException($"Invalid prefab material slot count: {count}");
        if (count < MaterialGuids.Count)
        {
            MaterialGuids.RemoveRange(count, MaterialGuids.Count - count);
            ClearedMaterialSlots.RemoveWhere(i => i >= count);
        }
        while (MaterialGuids.Count < count)
        {
            // If a variant already truncated the base array, regrowth must not revive those materials.
            if (HasMaterialSlotCount) ClearedMaterialSlots.Add(MaterialGuids.Count);
            MaterialGuids.Add(null);
        }
        HasMaterialSlotCount = true;
    }

    internal void SetMaterialSlot(int index, YamlNode reference, UnityPackage package, string declaringGuid)
    {
        if ((uint)index >= UnityPropertyOverrides.MaxArrayLength)
            throw new InvalidDataException($"Invalid prefab material slot index: {index}");
        if (HasMaterialSlotCount && index >= MaterialGuids.Count) ResizeMaterialSlots(index + 1);
        while (MaterialGuids.Count <= index) MaterialGuids.Add(null);
        string guid = package.MaterialGuid(reference, declaringGuid);
        bool cleared = guid == null && (reference?.FileID is null or 0 || reference.Guid != null);
        MaterialGuids[index] = guid;
        if (cleared) ClearedMaterialSlots.Add(index);
        else ClearedMaterialSlots.Remove(index);
    }

    /// <summary>A standalone prefab renderer owns its weight array, including its implicit zero tail.</summary>
    public bool HasAuthoredWeightArray { get; set; }

    /// <summary>Initial blendshape weights, including explicit zero overrides (index, Unity 0-100 weight).</summary>
    public List<(int Index, float Weight)> InitialBlendShapes { get; } = new();

    // Source FBX defaults are merged after prefab overrides. A later resize can grow
    // the array, but cannot restore source channels discarded by an earlier resize.
    private int _inheritedWeightCount = int.MaxValue;

    internal void SetBlendShapeWeight(int index, float weight)
    {
        int existing = InitialBlendShapes.FindIndex(entry => entry.Index == index);
        if (existing >= 0) InitialBlendShapes[existing] = (index, weight);
        else InitialBlendShapes.Add((index, weight));
    }

    internal void ResizeBlendShapeWeights(int count)
    {
        _inheritedWeightCount = Math.Min(_inheritedWeightCount, count);
        InitialBlendShapes.RemoveAll(entry => entry.Index >= count);
    }

    internal void ApplyDefaultWeights(IReadOnlyList<float> weights)
    {
        var overridden = InitialBlendShapes.Select(entry => entry.Index).ToHashSet();
        for (int index = 0; index < weights.Count; index++)
        {
            float weight = weights[index];
            if (MathF.Abs(weight) <= 0.001f || overridden.Contains(index)) continue;
            InitialBlendShapes.Add((index, HasAuthoredWeightArray || index >= _inheritedWeightCount ? 0f : weight));
        }
    }
}
