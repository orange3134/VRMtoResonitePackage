using Assimp;
using VrmToResonitePackage.Unity;

internal sealed record FbxSkinVertices(AssetReference mesh, string[] names, List<FbxSkinVertices.Influence[]> vertices)
{
    internal sealed record Influence(int bone, float weight, float[] point);

    public static FbxSkinVertices Read(UnityAsset asset, AssetReference reference,
        UnityModelFileIdResolver resolver, string path, int boneCount)
    {
        if (path == null || boneCount == 0 || !resolver.MeshWeightedBonesByPath.TryGetValue(path, out var weighted))
            return null;
        bool missingWeightedBone = weighted.Skip(boneCount).Any(b => b);
        if (!missingWeightedBone) return null;

        using var context = new AssimpContext();
        context.SetConfig(new Assimp.Configs.FBXImportMaterialsConfig(false));
        using var file = File.OpenRead(asset.DiskPath);
        var scene = context.ImportFileFromStream(file, PostProcessSteps.None, "fbx");
        var matches = Find(scene.RootNode, "").ToArray();
        if (matches.Length != 1 || matches[0].MeshCount != 1) return null;
        var mesh = scene.Meshes[matches[0].MeshIndices[0]];
        var names = mesh.Bones.Select(b => b.Name).ToArray();
        if (!names.SequenceEqual(resolver.MeshBoneNamesByPath[path]) || names.Distinct().Count() != names.Length)
            return null;
        var entries = new List<Influence>[mesh.VertexCount];
        for (int index = 0; index < mesh.BoneCount; index++)
        {
            var bone = mesh.Bones[index];
            foreach (var binding in bone.VertexWeights)
            {
                if (binding.Weight == 0) continue;
                var point = bone.OffsetMatrix * mesh.Vertices[binding.VertexID];
                // The FBX offset maps mesh-local points into bone-local coordinates.
                // Unity mirrors X, and the captured Transform translations are in metres.
                var p = point * resolver.ImportScale;
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) ||
                    !float.IsFinite(binding.Weight) || binding.Weight < 0) return null;
                (entries[binding.VertexID] ??= new()).Add(new(index, binding.Weight, [-p.X, p.Y, p.Z]));
            }
        }
        var vertices = new List<Influence[]>();
        foreach (var vertex in entries)
            if (vertex != null)
                vertices.Add(resolver.SkinWeights.SelectInfluences(vertex, entry => entry.weight).ToArray());
        return new(reference, names, vertices);

        IEnumerable<Node> Find(Node node, string parent)
        {
            string name = node.Name == "//RootNode" ? "RootNode" : node.Name;
            string current = parent.Length == 0 ? name : parent + "/" + name;
            if (current == path) yield return node;
            foreach (var child in node.Children)
                foreach (var match in Find(child, current)) yield return match;
        }
    }
}
