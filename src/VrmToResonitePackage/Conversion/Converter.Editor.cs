using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

public static partial class Converter
{
    private static async Task<string> ConvertEditorAvatar(World world, string path, ConversionOptions options,
        PackageOutput packages)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var input = EditorAvatar.Read(path);
        var model = EditorAvatar.Model(input);
        string output = Path.Combine(options.OutputDirectory ?? directory, SanitizeFileName(model.Title) + ".resonitepackage");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        Console.WriteLine($"Unity アバター: {model.Title}");
        await WithAvatarRoot(world, model.Title, async root =>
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
            Console.WriteLine("Unity のメッシュを読み込み中...");
            var renderers = await EditorMeshes.Build(directory, input.Renderers, nodes, assets);
            var channels = new Dictionary<int, string[]>();
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] is SkinnedMeshRenderer skin)
                    channels[input.Renderers[i].Node] = skin.Mesh.Asset.Data.BlendShapes.Select(s => s.Name).ToArray();

            var avatar = EditorAvatar.ReadFace(input, directory, model, channels);
            EditorPhysics.Apply(input.Physics, model, nodes);
            var resolver = new BlendshapeResolver(root, model, resolved);
            var initial = resolver.ApplyBaseExpressionDefaults(avatar.BaseExpressionInitialValues);
            foreach (var entry in avatar.BlinkInitialValues) initial[entry.Key] = entry.Value;
            resolver.ApplyInitialOverrides(avatar.BlinkInitialValues, updateBaseline: true);
            var attach = SpringBoneSetup.Prepare(root, model, resolved);
            if (!options.NoAvatar)
            {
                Console.WriteLine("アバターをセットアップ中...");
                var setup = AvatarSetupOptions.From(options);
                setup.ViewPosition = root.GlobalPosition + Vector(input.Descriptor.ViewPosition);
                AvatarSetup.Build(root, assets, model, setup, resolver, resolved);
            }

            Console.WriteLine("Unity のマテリアルを変換中...");
            await EditorMaterials.Apply(directory, input.Materials, input.Renderers.Select(r => r.Materials).ToList(),
                renderers, assets, options);
            if (!options.NoAvatar) await AvatarSetup.ApplyFirstPersonAutoAsync(root, assets, model, resolved);
            for (int i = 1; i < nodes.Length; i++) nodes[i].ActiveSelf = input.Nodes[i].Active;
            attach();
            resolver.ApplyInitialOverrides(initial);
            if (!options.NoAvatar)
                await BuildVrchatExpressions(root, avatar, resolver, options);

            await MeshLoadingSetup.Apply(root);
            for (int i = 0; i < 30; i++) await default(NextUpdate);
            root.Name = model.Title;
            Console.WriteLine("パッケージを書き出し中...");
            output = await ExportPackage(world, root, assets, output, packages);
        }).ConfigureAwait(false);
        return output;

        static float3 Vector(float[] v) => new(v[0], v[1], v[2]);
    }
}
