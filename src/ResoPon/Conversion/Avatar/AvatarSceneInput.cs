using Elements.Core;
using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal sealed class AvatarSceneInput
{
    private readonly List<Node> nodes = new();
    private readonly List<Surface> surfaces = new();
    private readonly List<AvatarMeshAsset> meshes = new();
    private readonly Dictionary<int, int> modelNodes = new();

    private readonly record struct Node(int Parent, string Name, AvatarPose Pose, Slot Imported, bool? Active);
    private readonly record struct Surface(int Node, int Mesh, int[] Bones, bool Skinned, bool Enabled,
        IReadOnlyList<(int Index, float Weight)> Weights, MeshRenderer Imported = null);

    internal static AvatarSceneInput FromEditor(AvatarInput input, AvatarMeshAsset[] meshes)
    {
        var scene = new AvatarSceneInput();
        scene.meshes.AddRange(meshes);
        foreach (var node in input.Nodes)
        {
            int id = scene.nodes.Count;
            scene.nodes.Add(new(node.Parent, node.Name, AvatarPose.FromEditor(node), null, id == 0 ? null : node.Active));
            scene.modelNodes.Add(id, id);
        }
        foreach (var r in input.Renderers)
            scene.surfaces.Add(new(r.Node, r.Mesh, r.Bones, r.Skinned, r.Enabled,
                r.Weights.Select((weight, i) => (i, weight)).ToArray()));
        return scene;
    }

    internal static AvatarSceneInput FromImport(Slot root, AvatarModel model,
        Func<VrchatBoneTarget, Slot> resolve,
        IReadOnlyDictionary<SkinnedMeshRenderer, IReadOnlyList<(int Index, float Weight)>> weights)
    {
        var scene = new AvatarSceneInput();
        var ids = new Dictionary<Slot, int>();
        int Index(Slot slot)
        {
            if (slot == null || slot.IsDestroyed) return -1;
            if (ids.TryGetValue(slot, out int id)) return id;
            int parent = slot == root ? -1 : Index(slot.Parent);
            id = scene.nodes.Count;
            ids.Add(slot, id);
            scene.nodes.Add(new(parent, slot.Name, default, slot, null));
            return id;
        }

        Index(root);
        foreach (var (id, target) in model.NodeTargets) scene.modelNodes.Add(id, Index(resolve(target)));
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            var skin = renderer as SkinnedMeshRenderer;
            scene.surfaces.Add(new(Index(renderer.Slot), -1, skin == null ? [] : skin.Bones.Select(Index).ToArray(),
                skin != null, renderer.Enabled, skin == null ? [] : weights.GetValueOrDefault(skin) ?? [], renderer));
        }
        return scene;
    }

    internal async Task<Bindings> Build(Slot root, Slot assets,
        double importTimeoutSeconds = ConversionOptions.DefaultImportTimeoutSeconds)
    {
        var slots = new Slot[nodes.Count];
        Slot Resolve(int id) => id < 0 ? null : slots[id];
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            slots[i] = node.Imported ?? node.Pose.Place(Resolve(node.Parent), node.Name, i == 0 ? root : null);
        }

        var providers = meshes.Select(mesh => mesh.Attach(assets)).ToArray();
        var renderers = new MeshRenderer[surfaces.Count];
        for (int i = 0; i < surfaces.Count; i++)
        {
            var source = surfaces[i];
            var mesh = source.Imported == null ? providers[source.Mesh] : source.Imported.Mesh.Target;
            var binding = new RendererInput(source.Skinned, source.Enabled, mesh, source.Bones.Select(Resolve).ToArray(), source.Weights);
            renderers[i] = binding.Bind(slots[source.Node], source.Imported);
        }
        var deadline = DateTime.UtcNow.AddSeconds(importTimeoutSeconds);
        while (providers.Any(p => !p.IsAssetAvailable || p.Asset?.Data == null))
        {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("Unity meshes did not finish loading.");
            await default(NextUpdate);
        }
        return new(modelNodes.ToDictionary(p => p.Key, p => Resolve(p.Value)), renderers, ApplyActiveStates);

        void ApplyActiveStates()
        {
            for (int i = 1; i < nodes.Count; i++)
                if (nodes[i].Active is bool active) slots[i].ActiveSelf = active;
        }
    }

    internal sealed record Bindings(Dictionary<int, Slot> Nodes, MeshRenderer[] Renderers, Action ApplyActiveStates);
}
