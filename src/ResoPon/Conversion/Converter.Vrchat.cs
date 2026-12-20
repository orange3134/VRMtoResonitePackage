using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

public static partial class Converter
{
    private static async Task<string> ConvertVrchat(World world, string path, ConversionOptions options, PackageOutput packages)
    {
        using var profile = ConversionProfile.Start("vrchat");
        string directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var editor = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? EditorAvatar.Read(path) : null;
        using var package = editor == null ? Unity.UnityPackage.Open(path) : null;
        VrchatAvatar avatar = null;
        try
        {
            AvatarMeshAsset[] meshes = null;
            VrchatAvatarInput input;
            if (editor != null)
            {
                Console.WriteLine($"Unity アバター: {editor.Nodes[0].Name}");
                Report(ConversionStage.LoadingMeshes);
                Console.WriteLine("Unity のメッシュを読み込み中...");
                meshes = await EditorMeshes.ReadAsync(directory, editor.Renderers, world.Engine.LocalDB).ConfigureAwait(false);
                var channels = new Dictionary<int, string[]>();
                foreach (var renderer in editor.Renderers)
                    if (renderer.Skinned) channels[renderer.Node] = meshes[renderer.Mesh].BlendShapes;
                input = EditorAvatar.Extract(editor, directory, channels);
            }
            else
            {
                profile?.Mark("package-open");
                VrchatDiagnostics.LogPackageSummary(package, path);
                input = VrchatAvatarParser.Extract(package, options.AvatarName, options.AvatarId);
            }

            using (input) avatar = VrchatAvatarParser.Parse(input);
            profile?.Mark("avatar-parse");
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            string displayName = string.IsNullOrWhiteSpace(avatar.Name) ? Path.GetFileNameWithoutExtension(path) : avatar.Name;
            string prefabName = Path.GetFileNameWithoutExtension(avatar.PrefabPath);
            string output = PackagePath(options.OutputDirectory ?? directory,
                string.IsNullOrWhiteSpace(prefabName) ? displayName : prefabName);

            if (package != null)
            {
                VrchatDiagnostics.LogAvatarSummary(package, avatar, "parsed");
                Console.WriteLine($"VRChatアバター: {displayName}");
                Console.WriteLine($"Prefab: {Path.GetFileName(avatar.PrefabPath)}");
                Console.WriteLine($"ヒューマノイドボーン: {avatar.HumanBones.Count}, ビセーム: {avatar.Visemes.Count}, " +
                                  $"瞬き: {(avatar.Blink != null ? "あり" : "なし")}, PhysBone: {avatar.PhysBones.Count}");
                await WithWorkingDirectory(options, work =>
                {
                    var files = PrepareFbx(avatar, displayName, work);
                    profile?.Mark("prepare-fbx");
                    return Build(files);
                }).ConfigureAwait(false);
            }
            else
                await Build(null).ConfigureAwait(false);
            return output;

            Task Build(PreparedFbx files) => WithAvatarRoot(world, displayName, async root =>
            {
                Slot assets = root.AddSlot("Assets");
                var prefab = files == null ? null : new PrefabImport(root, avatar, package);
                var scene = prefab == null ? AvatarSceneInput.FromEditor(editor, meshes)
                    : await prefab.Load(files, assets, model, options, profile);
                var bindings = await scene.Build(root, assets, options.ImportTimeoutSeconds);
                var view = prefab == null ? VrchatSceneSetup.ResolveViewPosition(avatar, root) : prefab.ViewPosition;

                var resolver = new BlendshapeResolver(root, model, bindings.Nodes);
                var builder = new VrchatAvatarBuilder(root, assets, model, bindings.Nodes, view, resolver);
                if (prefab != null)
                    await prefab.ApplyModularAvatar(bindings.Nodes, model.SpringChains.Count > 0);
                profile?.Mark("scene-and-modular-avatar");
                await builder.BuildAsync(options, ProjectMaterials, prefab == null ? bindings.ApplyActiveStates : prefab.ApplyState,
                    prefab?.MetersPerUnit, prefab?.PhysicsOrder, profile);
                prefab?.RemoveTemplates(bindings.Nodes);
                output = await ExportPackage(world, root, assets, displayName, output, packages,
                    prefab == null ? null : prefab.FinalizeHierarchy, profile);
                prefab?.MergeTrace?.Write(root, output);
                profile?.Mark("export-package");

                MaterialInput ProjectMaterials()
                {
                    if (prefab != null) return prefab.ProjectMaterials();
                    Console.WriteLine("Unity のマテリアルを変換中...");
                    return EditorMaterials.Project(directory, editor.Materials, editor.Renderers.Select(r => r.Materials).ToList(),
                        bindings.Renderers);
                }
            });
        }
        catch (Exception ex) when (package != null)
        {
            VrchatDiagnostics.LogFailureDiagnostics(package, avatar, ex);
            throw;
        }
    }
}
