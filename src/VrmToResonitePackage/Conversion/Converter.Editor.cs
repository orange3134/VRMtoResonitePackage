using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Vrchat;
using ResoPon.Contracts;

namespace VrmToResonitePackage;

public static partial class Converter
{
    private static async Task<string> ConvertEditorAvatar(World world, string path, ConversionOptions options,
        PackageOutput packages)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var input = EditorAvatar.Read(path);
        var title = input.Nodes[0].Name;
        string output = PackagePath(options.OutputDirectory ?? directory, title);
        Console.WriteLine($"Unity アバター: {title}");
        Report(ConversionStage.LoadingMeshes);
        Console.WriteLine("Unity のメッシュを読み込み中...");
        var meshes = await EditorMeshes.ReadAsync(directory, input.Renderers, world.Engine.LocalDB).ConfigureAwait(false);
        var channels = new Dictionary<int, string[]>();
        foreach (var renderer in input.Renderers)
            if (renderer.Skinned) channels[renderer.Node] = meshes[renderer.Mesh].BlendShapes;

        var avatar = EditorAvatar.Parse(input, directory, channels);
        var model = VrchatModelAdapter.ToAvatarModel(avatar);
        await WithAvatarRoot(world, title, async root =>
        {
            var nodes = new Slot[input.Nodes.Count];
            for (int i = 0; i < nodes.Length; i++)
            {
                var node = input.Nodes[i];
                var slot = nodes[i] = i == 0 ? root : nodes[node.Parent].AddSlot(node.Name);
                slot.LocalPosition = Vector(node.Position);
                slot.LocalRotation = new floatQ(node.Rotation[0], node.Rotation[1], node.Rotation[2], node.Rotation[3]);
                slot.LocalScale = Vector(node.Scale);
            }
            var resolved = nodes.Select((slot, id) => (slot, id)).ToDictionary(n => n.id, n => n.slot);
            var assets = root.AddSlot("Assets");
            var renderers = await EditorMeshes.Build(meshes, input.Renderers, nodes, assets);
            var builder = new VrchatAvatarBuilder(root, assets, model, resolved, VrchatSceneSetup.ResolveViewPosition(avatar, root));
            await builder.BuildAsync(options, ApplyMaterials, ApplySceneState);

            Task ApplyMaterials()
            {
                Console.WriteLine("Unity のマテリアルを変換中...");
                return EditorMaterials.Apply(directory, input.Materials, input.Renderers.Select(r => r.Materials).ToList(),
                    renderers, assets, options);
            }

            void ApplySceneState()
            {
                for (int i = 1; i < nodes.Length; i++) nodes[i].ActiveSelf = input.Nodes[i].Active;
            }

            output = await ExportPackage(world, root, assets, title, output, packages);
        }).ConfigureAwait(false);
        return output;

        static float3 Vector(float[] v) => new(v[0], v[1], v[2]);
    }
}
