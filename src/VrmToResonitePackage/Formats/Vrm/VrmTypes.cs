namespace VrmToResonitePackage.Vrm;

/// <summary>Where the avatar data originated; selects coordinate-system handling downstream.</summary>
public enum ModelSource
{
    Vrm0,
    Vrm1,
    VrchatFbx,
}

public enum VrmFirstPersonFlag
{
    Auto,
    Both,
    ThirdPersonOnly,
    FirstPersonOnly,
}

public sealed class VrmFirstPersonMeshAnnotation
{
    /// <summary>glTF mesh index for VRM 0.x annotations, or resolved from the node for VRM 1.0.</summary>
    public int MeshIndex { get; set; } = -1;

    /// <summary>glTF node index for VRM 1.0 annotations, or -1 for mesh-wide VRM 0.x annotations.</summary>
    public int NodeIndex { get; set; } = -1;

    public VrmFirstPersonFlag Flag { get; set; }
}

public sealed class VrmExpression
{
    /// <summary>Custom names must not acquire the gesture mapping of a namesake preset.</summary>
    public bool IsCustom { get; set; }

    /// <summary>Normalized preset name (VRM1 style): aa, ih, ou, ee, oh, blink, blinkLeft, blinkRight,
    /// happy, angry, sad, relaxed, surprised, neutral, lookUp, lookDown, lookLeft, lookRight — or custom name.</summary>
    public string Preset { get; set; }

    /// <summary>Original display name from the file.</summary>
    public string Name { get; set; }

    public bool IsBinary { get; set; }

    public List<VrmExpressionBind> Binds { get; } = new();
}

public abstract record MorphTarget
{
    private MorphTarget() { }
    public sealed record Named(string Name) : MorphTarget;
    public sealed record Indexed(int Index) : MorphTarget;
}

public sealed class VrmExpressionBind
{
    /// <summary>glTF renderer node for a VRM 1.0 bind. Mesh-wide binds have no node.</summary>
    public int NodeIndex { get; set; } = -1;
    /// <summary>Exact renderer name for an explicit VRChat connection lacking a resolved transform identity.</summary>
    public string RequiredRendererName { get; set; }
    /// <summary>glTF mesh index the morph target lives on (resolved for both VRM versions).</summary>
    public int MeshIndex { get; set; }

    public MorphTarget Target { get; set; } = new MorphTarget.Indexed(0);

    /// <summary>Authored mesh channel, or -1 for a name-only binding.</summary>
    public int MorphIndex
    {
        get => Target is MorphTarget.Indexed channel ? channel.Index : -1;
        set => Target = new MorphTarget.Indexed(value);
    }

    /// <summary>Normalized weight 0..1.</summary>
    public float Weight { get; set; }
}

public sealed class VrmSpringChain
{
    internal bool Enabled { get; set; } = true;
    public string Name { get; set; }

    /// <summary>Node indices that are roots of the chain (VRM0) or the explicit joint list (VRM1).</summary>
    public List<int> RootNodes { get; } = new();

    /// <summary>Explicit joint chain (VRM1). Empty for VRM0.</summary>
    public List<int> JointNodes { get; } = new();

    /// <summary>
    /// Roots of child subtrees that must not participate in this chain. VRChat PhysBone's
    /// ignoreTransforms are stored here; VRM spring chains leave this empty.
    /// </summary>
    public List<int> ExcludedRootNodes { get; } = new();

    public float Stiffness { get; set; } = 1f;
    public float GravityPower { get; set; }
    public System.Numerics.Vector3 GravityDir { get; set; } = new(0f, -1f, 0f);
    public float DragForce { get; set; } = 0.4f;
    public float HitRadius { get; set; } = 0.02f;
    internal Func<int, Expressions.ExpressionCurve> BuildRadiusCurve { get; set; }
    internal int? ComponentOwnerNode { get; set; }
    internal string ComponentOwnerTemplate { get; set; }
    internal bool IgnoreMultiChild { get; set; }
    internal VrmSpringAngleSegment? AngleSegment { get; set; }

    /// <summary>Indices into AvatarModel.SpringColliders (already flattened from collider groups).</summary>
    public List<int> ColliderIndices { get; } = new();
}

internal readonly record struct VrmSpringAngleSegment(System.Numerics.Vector3 EndpointPosition, float LimitDegrees,
    float Gravity);

public sealed class VrmSpringCollider
{
    public int NodeIndex { get; set; }
    public System.Numerics.Vector3 Offset { get; set; }
    public float Radius { get; set; }

    /// <summary>Capsule tail offset (VRM1 only); null for spheres.</summary>
    public System.Numerics.Vector3? Tail { get; set; }
    internal System.Numerics.Vector3 CapsuleDirection { get; set; }
    internal float CapsuleHeight { get; set; } // Full authored PhysBone height, independent of rotation.
}

public sealed class VrmMaterialInfo
{
    public string Name { get; set; }
    public bool IsMToon { get; set; }
    /// <summary>opaque / mask / blend.</summary>
    public string AlphaMode { get; set; } = "opaque";
    public float AlphaCutoff { get; set; } = 0.5f;
    public bool DoubleSided { get; set; }

    /// <summary>MToon "transparent with ZWrite" flag (VRM0: _ZWrite on a blend material).</summary>
    public bool TransparentWithZWrite { get; set; }

    /// <summary>Explicit Unity render queue (VRM0 stores it directly).</summary>
    public int? RenderQueue { get; set; }

    /// <summary>VRM1 renderQueueOffsetNumber.</summary>
    public int RenderQueueOffset { get; set; }

    /// <summary>Outline width normalized to meters (MToon 0.x stores centimeters).</summary>
    public float OutlineWidth { get; set; }

    /// <summary>none / world / screen.</summary>
    public string OutlineWidthMode { get; set; } = "none";

    /// <summary>glTF image index of the outline width multiply texture, if any.</summary>
    public int? OutlineWidthImageIndex { get; set; }

    /// <summary>VRM1 stores outline width in the G channel of the shared MToon parameter texture.</summary>
    public bool OutlineWidthImageUsesGreenChannel { get; set; }

    /// <summary>VRM0 screen-coordinate outlines are damped when approximated as object-space outlines.</summary>
    public bool OutlineWidthUsesLegacyScreenDamping { get; set; }

    /// <summary>MToon10 outlineLightingMixFactor (VRM0: 0 when color mode is Fixed).</summary>
    public float OutlineLightingMix { get; set; }

    public System.Numerics.Vector4? OutlineColor { get; set; }
    public System.Numerics.Vector4? ShadeColor { get; set; }
    public System.Numerics.Vector4? BaseColor { get; set; }
    public System.Numerics.Vector4? EmissionColor { get; set; }

    /// <summary>Shading parameters normalized to MToon 1.0 semantics.</summary>
    public float ShadingToony { get; set; } = 0.9f;
    public float ShadingShift { get; set; }
    public int? ShadingShiftImageIndex { get; set; }
    public float ShadingShiftTextureScale { get; set; } = 1f;

    public System.Numerics.Vector4 RimColor { get; set; }
    public float RimLightingMix { get; set; }
    public float RimFresnelPower { get; set; } = 5f;
    public float RimLift { get; set; }

    public int? MatcapImageIndex { get; set; }
    public System.Numerics.Vector4 MatcapColor { get; set; } = new(1f, 1f, 1f, 1f);
}
