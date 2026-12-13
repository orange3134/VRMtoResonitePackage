using System.Numerics;
using ResoPon.Contracts;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

// The scene carries the already resolved model and node identities. Parsing fills in
// its VRChat components once, while the selected view or animation assets are open.
internal sealed record VrchatAvatarInput(
    VrchatAvatar Scene, IReadOnlyList<HumanBoneInput> Humanoid, DescriptorInput Descriptor,
    FxInput Fx, IReadOnlyList<PhysBoneInput> Physics, UnityPackage Assets,
    PrefabContext Prefab = null) : IDisposable
{
    public void Dispose() => Assets.Dispose();
}

internal sealed record PrefabContext(string SourceGuid, (string Guid, long Id) DescriptorRoot,
    IReadOnlyDictionary<string, HashSet<long>> IncludedObjects);

internal sealed record HumanBoneInput(string Role, VrchatBoneTarget Target, bool Inferred = false);

internal sealed record DescriptorInput(Vector3? ViewPosition, VrchatLipSync LipSync,
    FaceRendererInput Mouth, FaceRendererInput Eyelids, VrchatBoneTarget LeftEye,
    VrchatBoneTarget RightEye, int BlinkIndex, UnityObjectId? UnresolvedBlinkRenderer = null);

internal sealed record FaceRendererInput(AuthoredFaceRenderer Renderer, string AnimationPath,
    IReadOnlyList<string> Channels, (string Guid, long Id)? Identity = null);

internal sealed record FxInput(FxController[] Controllers, IReadOnlyList<ExpressionParameter> Parameters,
    IReadOnlyList<YamlNode> ModularComponents = null);

internal sealed class PhysBoneInput
{
    public VrchatBoneTarget Owner;
    public VrchatBoneTarget Root;
    public bool Enabled;
    public float Pull = .2f, Spring = .2f, Stiffness = .2f;
    public float Gravity, GravityFalloff, Immobile, Radius;
    public int MultiChildType;
    public PhysBoneCurveKey[] RadiusCurve;
    public Vector3 Endpoint, LimitRotation;
    public int LimitType;
    public float MaxAngleX;
    public bool HasOtherCurves;
    public List<VrchatBoneTarget> Ignored { get; } = new();
    public List<ColliderInput> Colliders { get; } = new();
}

internal sealed record ColliderInput(VrchatBoneTarget Owner, VrchatBoneTarget Root,
    bool Enabled, bool InsideBounds, int ShapeType, float Radius, float Height,
    Vector3 Position, Quaternion Rotation);
