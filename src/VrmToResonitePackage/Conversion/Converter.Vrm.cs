using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

public static partial class Converter
{
    private static async Task<string> ConvertVrm(World world, string vrmPath, ConversionOptions options, PackageOutput packages)
    {
        VrmModel vrm = VrmParser.Parse(vrmPath);
        string displayName = !string.IsNullOrWhiteSpace(vrm.Title)
            ? vrm.Title
            : Path.GetFileNameWithoutExtension(vrmPath);
        Console.WriteLine($"VRM {(vrm.SpecVersionMajor == 0 ? "0.x" : "1.0")} | タイトル: {displayName}" +
                          (string.IsNullOrWhiteSpace(vrm.Author) ? "" : $" | 作者: {vrm.Author}"));
        Console.WriteLine($"ヒューマノイドボーン: {vrm.HumanBones.Count}, 表情: {vrm.Expressions.Count}, " +
                          $"揺れもの: {vrm.SpringChains.Count}チェーン");

        string outputDirectory = options.OutputDirectory ?? Path.GetDirectoryName(vrmPath);
        Directory.CreateDirectory(outputDirectory);
        string outputPath = Path.Combine(outputDirectory,
            SanitizeFileName(Path.GetFileNameWithoutExtension(vrmPath)) + ".resonitepackage");

        // Resonite's importer keys its behavior off the file extension; a VRM is a GLB container.
        // The preprocessor also fixes morph target naming quirks of older exporters.
        await WithWorkingDirectory(options, async workDirectory =>
        {
            string glbPath = Path.Combine(workDirectory, SanitizeFileName(Path.GetFileNameWithoutExtension(vrmPath)) + ".glb");
            // Records whether the VRM0 orientation was baked to +Z (or a proper-handed VRM1 was
            // X-mirrored) so collider offset conversion can pick the matching coordinate transform.
            string markerPrefix = "ResoPon-node-" + Path.GetFileName(workDirectory) + "-";
            var nodeMarkers = vrm.MeshToNodes.Values.SelectMany(nodes => nodes)
                .Concat(vrm.HumanBones.Values).Append(vrm.FirstPersonBoneIndex).Concat(vrm.SkinImportAliases.Keys)
                .Concat(vrm.SpringChains.SelectMany(chain => chain.RootNodes.Concat(chain.JointNodes)))
                .Concat(vrm.SpringColliders.Select(collider => collider.NodeIndex))
                .Where(node => node >= 0 && node < vrm.NodeNames.Count).Distinct()
                .ToDictionary(node => node, node => markerPrefix + node);
            vrm.OrientationBaked = GlbPreprocessor.CreateImportableGlb(vrmPath, glbPath, out bool mirroredX,
                nodeMarkers, vrm.SkinImportAliases);
            vrm.OrientationMirroredX = mirroredX;

            await WithAvatarRoot(world, displayName, async root =>
            {
                // Match Resonite's "Place Assets On Object" import option so meshes,
                // textures, and materials are packaged under the imported object.
                Slot assetsSlot = root.AddSlot("Assets");

                Console.WriteLine("モデルをインポート中...");
                await ImportModel(glbPath, root, assetsSlot, options.ImportTimeoutSeconds, unityFbx: false);
                await default(ToWorld);
                var nodeSlots = new Dictionary<int, Slot>();
                if (nodeMarkers.Count > 0)
                {
                    var slots = root.GetAllChildren().ToLookup(slot => slot.Name);
                    foreach (var (node, marker) in nodeMarkers)
                    {
                        var leaves = slots[marker].ToArray();
                        nodeSlots[node] = leaves.Length == 1 ? leaves[0].Parent : null;
                        foreach (Slot leaf in leaves) leaf.Destroy();
                    }
                    foreach (int node in vrm.SkinImportAliases.Keys)
                        if (nodeSlots[node] is {} slot) slot.Name = vrm.GetNodeName(node);
                }

                Console.WriteLine("アセットの読み込みを待機中...");
                await WaitForAssets(assetsSlot);

                if (await Vrchat.VrchatBlendShapeRepair.ApplyVrm(root, vrm, nodeSlots) > 0)
                    await WaitForAssets(assetsSlot);

                if (options.NoAvatar)
                {
                    await MaterialTuner.Apply(root, assetsSlot, vrm, vrmPath,
                        options.TransparentCutoutMaterials);
                }
                else
                {
                    Console.WriteLine("アバターをセットアップ中...");
                    var setupOptions = new AvatarSetupOptions
                    {
                        FaceTracking = options.FaceTracking,
                        Protect = !options.NoProtection,
                        DefaultUserScale = options.DefaultUserScale,
                        ViewForward = options.ViewForward,
                        ViewUp = options.ViewUp,
                    };
                    if (options.NearClip.HasValue)
                    {
                        setupOptions.NearClip = options.NearClip.Value;
                    }
                    var expressionResolver = new BlendshapeResolver(root, vrm, nodeSlots);
                    AvatarSetup.Build(root, assetsSlot, vrm, setupOptions, expressionResolver, nodeSlots);
                    await MaterialTuner.Apply(root, assetsSlot, vrm, vrmPath,
                        options.TransparentCutoutMaterials);
                    await AvatarSetup.ApplyFirstPersonAutoAsync(root, assetsSlot, vrm, nodeSlots);
                    await Expressions.VrmExpressionAdapter.BuildAsync(root, vrm, expressionResolver, !options.NoExpressionMenu);
                }

                SpringBoneSetup.Apply(root, vrm, nodeSlots);
                VrmMetadataSetup.Apply(root, vrm);
                await SetupThumbnail(root, assetsSlot, vrm, vrmPath);

                await MeshLoadingSetup.Apply(root);

                // Let deferred import tasks (alpha detection, normal map detection, ...) settle.
                for (int i = 0; i < 30; i++)
                {
                    await default(NextUpdate);
                }

                root.Name = displayName;
                Console.WriteLine("パッケージを書き出し中...");
                outputPath = await ExportPackage(world, root, assetsSlot, outputPath, packages);
            }).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (!File.Exists(outputPath))
        {
            throw new IOException($"パッケージが出力されませんでした: {outputPath}");
        }
        return outputPath;
    }

    /// <summary>
    /// Extracts the VRM's embedded thumbnail image, imports it as a Resonite texture asset and
    /// attaches an <see cref="ItemTextureThumbnailSource"/> to the package root so it shows up as
    /// the inventory/item thumbnail. A missing or unextractable thumbnail is non-fatal.
    /// </summary>
    private static async Task SetupThumbnail(Slot root, Slot assetsSlot, VrmModel vrm, string vrmPath)
    {
        if (!vrm.ThumbnailImageIndex.HasValue)
        {
            UniLog.Log("サムネイル: VRMにサムネイル画像が含まれていません。スキップします。");
            return;
        }

        int imageIndex = vrm.ThumbnailImageIndex.Value;
        Engine engine = root.Engine;
        Uri uri = null;
        string extension = null;
        try
        {
            await default(ToBackground);
            (byte[] data, string ext) = VrmParser.ExtractImage(vrmPath, imageIndex);
            extension = ext;
            string tempFile = engine.LocalDB.GetTempFilePath(ext);
            await File.WriteAllBytesAsync(tempFile, data);
            uri = await engine.LocalDB.ImportLocalAssetAsync(tempFile, LocalDB.ImportLocation.Move);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"サムネイル: 画像 {imageIndex} の抽出/取り込みに失敗しました: {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null)
        {
            return;
        }

        Slot thumbnailSlot = assetsSlot.AddSlot("Thumbnail");
        StaticTexture2D texture = thumbnailSlot.AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;

        ItemTextureThumbnailSource source = root.AttachComponent<ItemTextureThumbnailSource>();
        source.Texture.Target = texture;

        UniLog.Log($"サムネイル: 画像 {imageIndex} ({extension}) をアイテムサムネイルに設定しました。");
    }
}
