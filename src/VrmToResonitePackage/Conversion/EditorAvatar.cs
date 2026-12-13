using System.Text.Json;
using System.Text.Json.Serialization;
using ResoPon.Contracts;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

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

    internal static VrmModel Model(AvatarInput input)
    {
        var model = new VrmModel { Source = ModelSource.VrchatFbx, Title = input.Nodes[0].Name, MeshBindingRootPath = "" };
        foreach (var node in input.Nodes)
        {
            model.NodeNames.Add(node.Name);
            model.NodeMeshIndices.Add(-1);
        }
        foreach (var bone in input.HumanBones)
            model.HumanBones[VrchatConstants.NormalizeHumanName(bone.Name)] = bone.Node;
        if (input.Descriptor.LeftEye >= 0) model.HumanBones["leftEye"] = input.Descriptor.LeftEye;
        if (input.Descriptor.RightEye >= 0) model.HumanBones["rightEye"] = input.Descriptor.RightEye;
        return model;
    }

    internal static VrchatAvatar ReadFace(AvatarInput input, string directory, VrmModel model,
        IReadOnlyDictionary<int, string[]> channels)
    {
        var face = input.Descriptor;
        var paths = new string[input.Nodes.Count];
        paths[0] = "";
        for (int i = 1; i < paths.Length; i++)
        {
            var node = input.Nodes[i];
            paths[i] = node.Parent == 0 ? node.Name : paths[node.Parent] + "/" + node.Name;
        }
        var avatar = new VrchatAvatar { Name = model.Title };
        string FacePath(int node)
        {
            if (node < 0 || !channels.TryGetValue(node, out string[] shapes)) return null;
            if (!avatar.DescriptorFaceChannels.TryAdd(paths[node], shapes))
                avatar.DescriptorFaceChannels[paths[node]] = avatar.DescriptorFaceChannels[paths[node]].Union(shapes).ToArray();
            return paths[node];
        }
        avatar.VisemeRendererPath = FacePath(face.VisemeNode);
        avatar.EyelidRendererPath = FacePath(face.EyelidNode);
        bool useMouth = face.LipSync == 3 && avatar.VisemeRendererPath != null;
        avatar.ExpressionFacePath = useMouth ? avatar.VisemeRendererPath : avatar.EyelidRendererPath ?? "Body";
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

        int MeshFor(string path, int node)
        {
            int index = model.MeshToNodes.Count;
            if (path != null) model.MeshBindingPaths[index] = path;
            model.MeshToNodes[index] = node < 0 ? [] : [node];
            return index;
        }
        model.ExpressionFaceMeshIndex = MeshFor(avatar.ExpressionFacePath,
            useMouth ? face.VisemeNode : avatar.EyelidRendererPath != null ? face.EyelidNode : -1);
        VrchatModelAdapter.AddFace(avatar, model,
            v => MeshFor(v.MeshGameObjectPath, NodeFor(v.MeshGameObjectPath, mouthFirst: true)),
            b => MeshFor(b.MeshGameObjectPath, NodeFor(b.MeshGameObjectPath, mouthFirst: false)));
        return avatar;

        int NodeFor(string path, bool mouthFirst)
        {
            if (path == null) return -1;
            if (mouthFirst && path == avatar.VisemeRendererPath) return face.VisemeNode;
            if (path == avatar.EyelidRendererPath) return face.EyelidNode;
            return path == avatar.VisemeRendererPath ? face.VisemeNode : -1;
        }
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
