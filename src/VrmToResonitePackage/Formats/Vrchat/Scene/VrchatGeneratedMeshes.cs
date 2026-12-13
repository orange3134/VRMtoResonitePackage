using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal static class VrchatGeneratedMeshes
{
    public static async Task AddTemplates(Slot root, Slot assets, VrchatAvatar avatar,
        Dictionary<Slot, string> sources, Dictionary<Slot, string> paths)
    {
        var providers = new List<StaticMesh>();
        foreach (var copy in avatar.MeshCopies.Where(c => c.HasGeneratedTemplate)
                     .GroupBy(c => (c.FbxGuid, c.SourcePath)).Select(g => g.OrderByDescending(c => c.IsSkinned).First()))
        {
            if (copy.BuiltInSphere)
            {
                var sphere = assets.AddSlot("Unity Sphere").AttachComponent<SphereMesh>();
                sphere.Radius.Value = .5f;
                var template = root.AddSlot(copy.SourceName);
                new RendererInput(false, true, sphere, [], []).Bind(template);
                sources[template] = copy.FbxGuid;
                paths[template] = copy.SourcePath;
                continue;
            }
            var database = root.Engine.LocalDB;
            await default(ToBackground);
            var mesh = UnityNativeMesh.Decode(copy.GeneratedMesh);
            var asset = await AvatarMeshAsset.StoreAsync(database, "Generated Mesh: " + copy.SourceName, mesh).ConfigureAwait(false);
            await default(ToWorld);
            var provider = asset.Attach(assets);
            providers.Add(provider);
            var slot = root.AddSlot(copy.SourceName);
            new RendererInput(copy.IsSkinned, true, provider, new Slot[mesh.BoneCount],
                asset.BlendShapes.Select((_, i) => (i, 0f)).ToArray()).Bind(slot);
            sources[slot] = copy.FbxGuid;
            paths[slot] = copy.SourcePath;
            UniLog.Log($"Generated Unity mesh: {copy.SourceName}, vertices={mesh.VertexCount}, submeshes={mesh.SubmeshCount}, bones={mesh.BoneCount}, shapes={mesh.BlendShapes.Count()}");
        }
        for (int frame = 0; frame < 7200 && providers.Any(p => !p.IsAssetAvailable); frame++) await default(NextUpdate);
        if (providers.Any(p => !p.IsAssetAvailable)) throw new InvalidOperationException("Generated Unity meshes did not finish loading.");
    }
}
