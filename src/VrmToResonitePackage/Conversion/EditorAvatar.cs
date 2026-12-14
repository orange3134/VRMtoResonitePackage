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
        using var source = Extract(input, directory, channels);
        return VrchatAvatarParser.Parse(source);
    }

    internal static VrchatAvatarInput Extract(AvatarInput input, string directory, IReadOnlyDictionary<int, string[]> channels)
    {
        var nodes = new VrchatBoneTarget[input.Nodes.Count];
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = input.Nodes[i];
            string path = i == 0 ? "" : node.Parent == 0 ? node.Name : nodes[node.Parent].Path + "/" + node.Name;
            nodes[i] = new VrchatBoneTarget(null, node.Name, path) { NodeIndex = i };
        }

        var face = input.Descriptor;
        FaceRendererInput Renderer(int node, bool eyelids)
        {
            if (node < 0 || !channels.TryGetValue(node, out var shapes)) return null;
            var target = nodes[node];
            string animationPath = eyelids && !face.EnableEyeLook ? null : target.Path;
            return new(new(target, eyelids ? null : target.Name, target.Path), animationPath, shapes);
        }

        var scene = new VrchatAvatar { Name = nodes[0].Name, IndexedNodes = nodes };
        // A motionless FX entry state inherits the renderer's current shape weights.
        foreach (var renderer in input.Renderers.Where(r => r.Skinned))
        {
            var target = nodes[renderer.Node];
            var source = new VrchatRendererMaterials
            {
                RendererGameObjectName = target.Name, SourcePath = target.Path, HasAuthoredWeightArray = true
            };
            scene.RendererMaterials.Add(source);
            if (!channels.TryGetValue(renderer.Node, out var shapes)) continue;
            scene.ModelBlendShapeNamesByPath[new(null, target.Path)] = shapes;
            for (int i = 0; i < renderer.Weights.Length; i++)
                source.InitialBlendShapes.Add((i, renderer.Weights[i]));
        }
        var humanoid = input.HumanBones.Select(b => new HumanBoneInput(b.Name, nodes[b.Node])).ToArray();
        var descriptor = new DescriptorInput(new System.Numerics.Vector3(face.ViewPosition),
            new(face.LipSync, face.Visemes), Renderer(face.VisemeNode, false), Renderer(face.EyelidNode, true),
            face.LeftEye >= 0 ? nodes[face.LeftEye] : null, face.RightEye >= 0 ? nodes[face.RightEye] : null,
            face.BlinkIndex);
        var fx = new FxInput(face.Fx.Select(c => new FxController(c.Guid, c.FileId)).ToArray(), face.Parameters);
        return new(scene, humanoid, descriptor, fx, EditorPhysics.Read(input.Physics, nodes), OpenAnimations(face, directory));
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
