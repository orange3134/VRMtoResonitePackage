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
            var assets = root.AddSlot("Assets");
            var scene = AvatarSceneInput.FromEditor(input, meshes);
            var bindings = await scene.Build(root, assets);
            var builder = new VrchatAvatarBuilder(root, assets, model, bindings.Nodes, VrchatSceneSetup.ResolveViewPosition(avatar, root));
            await builder.BuildAsync(options, ProjectMaterials, bindings.ApplyActiveStates);

            MaterialInput ProjectMaterials()
            {
                Console.WriteLine("Unity のマテリアルを変換中...");
                return EditorMaterials.Project(directory, input.Materials, input.Renderers.Select(r => r.Materials).ToList(),
                    bindings.Renderers);
            }

            output = await ExportPackage(world, root, assets, title, output, packages);
        }).ConfigureAwait(false);
        return output;
    }
}
