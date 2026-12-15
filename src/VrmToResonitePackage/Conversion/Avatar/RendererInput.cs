using Elements.Assets;
using FrooxEngine.Store;
using FrooxEngine;

namespace VrmToResonitePackage;

internal sealed record AvatarMeshAsset(string Name, Uri Url, string[] BlendShapes)
{
    internal static async Task<AvatarMeshAsset> StoreAsync(LocalDB database, string name, MeshX mesh)
    {
        var shapes = mesh.BlendShapes.Select(shape => shape.Name).ToArray();
        var uri = await MeshAssetWriter.SaveAsync(database, mesh).ConfigureAwait(false);
        return new(name, uri ?? throw new IOException($"Could not save mesh {name}."), shapes);
    }

    internal StaticMesh Attach(Slot assets)
    {
        var provider = assets.AddSlot(Name).AttachComponent<StaticMesh>();
        provider.URL.Value = Url;
        return provider;
    }
}

internal readonly record struct RendererInput(bool Skinned, bool Enabled, IAssetProvider<Mesh> Mesh,
    IReadOnlyList<Slot> Bones, IReadOnlyList<(int Index, float Weight)> Weights)
{
    internal MeshRenderer Bind(Slot node, MeshRenderer existing = null)
    {
        var renderer = existing ?? (Skinned ? node.AttachComponent<SkinnedMeshRenderer>() : node.AttachComponent<MeshRenderer>());
        if (renderer.Enabled != Enabled) renderer.Enabled = Enabled;
        if (renderer.Mesh.Target != Mesh) renderer.Mesh.Target = Mesh;
        if (renderer is SkinnedMeshRenderer skin)
        {
            for (int i = 0; i < Bones.Count; i++)
            {
                if (i == skin.Bones.Count) skin.Bones.Add();
                if (skin.Bones[i] != Bones[i]) skin.Bones[i] = Bones[i];
            }
            foreach (var (index, weight) in Weights) SetWeight(skin, index, weight);
        }
        return renderer;
    }

    internal static void SetWeight(SkinnedMeshRenderer skin, int index, float weight)
    {
        float value = weight / 100f;
        while (skin.BlendShapeWeights.Count < index) skin.BlendShapeWeights.Add();
        if (skin.BlendShapeWeights.Count == index) skin.BlendShapeWeights.Add(value);
        else skin.SetBlendShapeWeight(index, value);
    }
}
