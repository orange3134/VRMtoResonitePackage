using System.Text.Json;
using System.Text.Json.Serialization;
using ResoPon.Contracts;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal static class EditorAvatar
{
    private static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    internal static AvatarInput Read(string path)
    {
        using var stream = File.OpenRead(path);
        var input = JsonSerializer.Deserialize<AvatarInput>(stream, Json);
        if (input is not { Nodes.Count: > 0, Renderers: not null, Materials: not null, HumanBones: not null,
                Descriptor: { ViewPosition.Length: 3, Visemes: not null, Animations: not null, Fx: not null, Parameters: not null } face,
                Physics: { Bones: not null, Colliders: not null } physics })
            throw new InvalidDataException("Unity のアバター情報が不足しています。拡張と ResoPon を同じ版に更新してください。");
        for (int i = 0; i < input.Nodes.Count; i++)
        {
            var n = input.Nodes[i];
            if (n is not { Name: not null, Position.Length: 3, Rotation.Length: 4, Scale.Length: 3 } ||
                (i == 0 ? n.Parent != -1 : (uint)n.Parent >= i))
                throw new InvalidDataException($"Unity の階層情報が不正です (node {i})。");
        }
        bool Missing(int id) => (uint)id >= input.Nodes.Count;
        bool Invalid(int id) => id != -1 && Missing(id);
        if (input.HumanBones.Any(b => Missing(b.Node) || string.IsNullOrEmpty(b.Name)) ||
            Invalid(face.LeftEye) || Invalid(face.RightEye) || Invalid(face.VisemeNode) || Invalid(face.EyelidNode) ||
            input.Renderers.Any(r => r == null || Missing(r.Node) || r.Bones == null || r.Bones.Any(Invalid) || r.Weights == null) ||
            input.Materials.Any(m => m is not { Numbers: not null, Vectors: not null, Textures: not null, Keywords: not null }) ||
            physics.Colliders.Any(c => c is not { Position.Length: 3, Rotation.Length: 4 } || Missing(c.Owner) || Invalid(c.Root)) ||
            physics.Bones.Any(b => b is not { EndpointPosition.Length: 3, LimitRotation.Length: 3, KeyedCurves: not null,
                    RadiusCurve: not null, IgnoreTransforms: not null, Colliders: not null } ||
                Missing(b.Owner) || Invalid(b.Root) || b.IgnoreTransforms.Any(Missing) ||
                b.Colliders.Any(c => (uint)c >= physics.Colliders.Count)))
            throw new InvalidDataException("Unity のアバター情報に無効な参照があります。");
        return input;
    }

    internal static VrchatAvatar Parse(AvatarInput input, string directory, IReadOnlyDictionary<int, string[]> channels)
    {
        var nodes = new VrchatBoneTarget[input.Nodes.Count];
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = input.Nodes[i];
            string path = i == 0 ? "" : node.Parent == 0 ? node.Name : nodes[node.Parent].Path + "/" + node.Name;
            nodes[i] = new VrchatBoneTarget(null, node.Name, path) { NodeIndex = i };
        }

        var face = input.Descriptor;
        var avatar = new VrchatAvatar
        {
            Name = nodes[0].Name,
            IndexedNodes = nodes,
            ViewPosition = new System.Numerics.Vector3(face.ViewPosition),
        };
        foreach (var bone in input.HumanBones)
        {
            var name = VrchatConstants.NormalizeHumanName(bone.Name);
            avatar.HumanBones[name] = nodes[bone.Node].Name;
            avatar.HumanBoneTargets[name] = nodes[bone.Node];
        }
        if (face.LeftEye >= 0)
        {
            avatar.LeftEyeBoneTarget = nodes[face.LeftEye];
            avatar.LeftEyeBoneName = avatar.LeftEyeBoneTarget.Name;
        }
        if (face.RightEye >= 0)
        {
            avatar.RightEyeBoneTarget = nodes[face.RightEye];
            avatar.RightEyeBoneName = avatar.RightEyeBoneTarget.Name;
        }
        EditorPhysics.Read(input.Physics, avatar);

        string FacePath(int node)
        {
            if (node < 0 || !channels.TryGetValue(node, out string[] shapes)) return null;
            string path = nodes[node].Path;
            if (!avatar.DescriptorFaceChannels.TryAdd(path, shapes))
                avatar.DescriptorFaceChannels[path] = avatar.DescriptorFaceChannels[path].Union(shapes).ToArray();
            return path;
        }
        avatar.VisemeRendererPath = FacePath(face.VisemeNode);
        avatar.EyelidRendererPath = FacePath(face.EyelidNode);
        bool useMouth = face.LipSync == 3 && avatar.VisemeRendererPath != null;
        avatar.ExpressionFaceTarget = useMouth ? nodes[face.VisemeNode] :
            avatar.EyelidRendererPath != null ? nodes[face.EyelidNode] : null;
        avatar.ExpressionFacePath = avatar.ExpressionFaceTarget?.Path ?? "Body";
        if (avatar.VisemeRendererPath != null)
        {
            avatar.VisemeRendererName = input.Nodes[face.VisemeNode].Name;
            if (useMouth || face.VisemeNode == face.EyelidNode)
                avatar.ExpressionVisemeNames.UnionWith(face.Visemes);
            if (face.LipSync is 3 or 4)
            {
                foreach (var (preset, index) in VrchatConstants.VisemeToVrcSlot())
                {
                    var shape = face.Visemes.ElementAtOrDefault(index);
                    if (string.IsNullOrEmpty(shape) || shape == "-none-") continue;
                    avatar.Visemes.Add(new VrchatViseme { ResonitePreset = preset, BlendShapeName = shape,
                        MeshGameObjectName = avatar.VisemeRendererName, MeshGameObjectPath = avatar.VisemeRendererPath });
                }
            }
        }
        if (avatar.EyelidRendererPath != null && (uint)face.BlinkIndex < channels[face.EyelidNode].Length)
            avatar.Blink = new VrchatBlink { MeshGameObjectPath = avatar.EyelidRendererPath,
                BlendShapeIndex = face.BlinkIndex, BlendShapeName = channels[face.EyelidNode][face.BlinkIndex] };

        using var package = OpenAnimations(face, directory);
        var fx = face.Fx.Select(c => new FxController(c.Guid, c.FileId)).ToArray();
        var defaults = new Dictionary<string, (int Type, float Value)>(StringComparer.Ordinal);
        foreach (var p in face.Parameters.GroupBy(p => p.Name).Where(g => g.Count() == 1).Select(g => g.Single()))
            VrchatAnimatorDefaults.AddParameter(defaults, p.Name, p.Type, p.Value);
        VrchatAnimatorFaceParser.ApplyFx(package, avatar, fx, face.LipSync == 4, face.Visemes, defaults);
        avatar.Expressions = VrchatExpressionParser.ParseFx(package, fx);
        VrchatExpressionDefaults.KeepImportedBindings(avatar);

        var mouth = avatar.VisemeRendererPath == null ? null : nodes[face.VisemeNode];
        var eyelids = avatar.EyelidRendererPath == null ? null : nodes[face.EyelidNode];
        foreach (var viseme in avatar.Visemes)
            viseme.MeshTarget = Target(viseme.MeshGameObjectPath, mouth, eyelids);
        foreach (var blink in avatar.AdditionalBlinks.Prepend(avatar.Blink))
            if (blink != null) blink.MeshTarget = Target(blink.MeshGameObjectPath, eyelids, mouth);
        return avatar;

        static VrchatBoneTarget Target(string path, VrchatBoneTarget primary, VrchatBoneTarget fallback) =>
            path != null && path == primary?.Path ? primary : path == fallback?.Path ? fallback : null;
    }

    private static UnityPackage OpenAnimations(AvatarDescriptor descriptor, string directory)
    {
        var assets = new Dictionary<string, UnityAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in descriptor.Animations)
        {
            string extension = Path.GetExtension(item.Path);
            if (!Guid.TryParseExact(item.Guid, "N", out _) ||
                extension.ToLowerInvariant() is not (".asset" or ".anim" or ".controller"))
                throw new InvalidDataException("Unity のアニメーション参照が不正です。");
            string file = Path.Combine(directory, item.Guid + extension);
            if (!File.Exists(file)) throw new FileNotFoundException("Unity のアニメーションがありません。", file);
            assets.Add(item.Guid, new UnityAsset { Guid = item.Guid, DiskPath = file, LogicalPath = item.Path });
        }
        if (descriptor.Fx.Any(c => string.IsNullOrEmpty(c.Guid) || !assets.ContainsKey(c.Guid)))
            throw new InvalidDataException("Unity の FX Controller が見つかりません。");
        return UnityPackage.FromAssets(assets);
    }
}
