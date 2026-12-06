using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Unity;
using Assimp;

internal static class SkinBoneIndexChecks
{
    public static void Run()
    {
        Check(new[] { "Hips", "Eye", "Shoulder", "Skirt" }, new[] { "Hips", "Shoulder", "Skirt" }, new[] { 0, 2, 3 });
        Check(new[] { "Hips", "Eye", "Shoulder", "Skirt" }, new[] { "Skirt", "Shoulder", "Hips" }, new[] { 3, 2, 0 });
        Check(new[] { "Shared", "Shared", "Tip" }, new[] { "Shared", "Shared", "Tip" }, new[] { 0, 1, 2 });
        Check(new[] { "Shared", "Shared", "Tip" }, new[] { "Tip" }, new[] { 2 });
        foreach (var imported in new[] { new[] { "Shared" }, new[] { "Missing" } })
        {
            try { VrchatSceneSetup.MapSourceBoneIndices(new[] { "Shared", "Shared", "Tip" }, imported); }
            catch (InvalidDataException) { continue; }
            throw new Exception("Ambiguous or missing original bone index must not silently bind another bone");
        }
        // Overrides remain indexed by the original table, including a renamed target
        // and an explicit null. Matching the target name would lose both overrides.
        var copy = new VrchatMeshCopy("model", "Clothes", "Clothes", true, true);
        copy.BoneTargets[2] = new VrchatBoneTarget("model", "RenamedShoulder");
        copy.BoneTargets[3] = new VrchatBoneTarget(null, null);
        var indices = VrchatSceneSetup.MapSourceBoneIndices(
            new[] { "Hips", "Eye", "Shoulder", "Skirt" }, new[] { "Shoulder", "Skirt" });
        if (copy.BoneTargets[indices[0]].Name != "RenamedShoulder" || copy.BoneTargets[indices[1]].Name != null)
            throw new Exception("Compacted skin must preserve original-index prefab overrides");
        Console.WriteLine("PASS: Compacted/reordered skin tables retain prefab indices, duplicates and explicit overrides");
    }

    private static void Check(string[] source, string[] imported, int[] expected)
    {
        if (!VrchatSceneSetup.MapSourceBoneIndices(source, imported).SequenceEqual(expected))
            throw new Exception("Incorrect original bone indices after mesh import");
    }

    internal static void CheckWeightImport(string directory)
    {
        var scene = new Scene { RootNode = new Node("Root") };
        scene.Materials.Add(new Material { Name = "Material" });
        var body = new Node("Body", scene.RootNode);
        scene.RootNode.Children.Add(body);
        body.MeshIndices.Add(0);
        var mesh = new Mesh("Body", PrimitiveType.Triangle);
        scene.Meshes.Add(mesh);
        for (int i = 0; i < 6; i++) mesh.Vertices.Add(new Vector3D(i, i % 3 == 2 ? 1 : 0, 0));
        mesh.Faces.Add(new Face([0, 1, 2]));
        mesh.Faces.Add(new Face([3, 4, 5]));
        float[][] weights = [[.95f, .05f], [.8f, .2f], [.01f, .04f], [1.2f, .1f, .0008f],
                              [.25f, .20f, .20f, .20f, .15f], [1.2f, .001f, .0008f]];
        for (int i = 0; i < 5; i++)
        {
            string name = ((char)('A' + i)).ToString();
            scene.RootNode.Children.Add(new Node(name, scene.RootNode));
            var bone = new Bone { Name = name, OffsetMatrix = Matrix4x4.Identity };
            for (int v = 0; v < weights.Length; v++)
                if (i < weights[v].Length) bone.VertexWeights.Add(new VertexWeight(v, weights[v][i]));
            mesh.Bones.Add(bone);
        }
        using var context = new AssimpContext();
        foreach (string format in new[] { "fbxa", "fbx" })
        {
            string path = Path.Combine(directory, $"weights-{format}.fbx");
            if (!context.ExportFile(scene, path, format)) throw new Exception("FBX weight fixture export failed");
            byte[] original = File.ReadAllBytes(path);
            var asset = new UnityAsset { DiskPath = path, LogicalPath = "Assets/Body.fbx", MetaPath = path + ".meta" };
            FbxImportScaleChecks.Run(asset, format == "fbxa");
            foreach (var (custom, limit) in new[] { (false, 1), (true, 4), (true, 1), (true, 8) })
            {
                File.WriteAllText(asset.MetaPath, $"ModelImporter:\n  meshes:\n    skinWeightsMode: {(custom ? 1 : 0)}\n    minBoneWeight: 0.1\n    maxBonesPerVertex: {limit}\n");
                var resolver = new UnityModelFileIdResolver(asset);
                var settings = resolver.SkinWeights;
                string prepared = UnityFbxMorphSeams.Prepare(path, skinWeights: settings, importBlendShapes: !custom);
                var imported = context.ImportFile(prepared, PostProcessSteps.None).Meshes.Single();
                var palette = resolver.MeshBoneNamesByPath.Single();
                var used = resolver.MeshWeightedBonesByPath[palette.Key];
                var importedNames = imported.Bones.Where(b => b.VertexWeights.Any(w => w.Weight > 0)).Select(b => b.Name);
                if (!palette.Value.Where((_, index) => used[index]).ToHashSet().SetEquals(importedNames))
                    throw new Exception($"Parser and imported FBX disagree on surviving skin weights: {format}, limit={limit}");
                if (imported.VertexCount != weights.Length) throw new Exception("FBX weight fixture lost vertices");
                foreach (int v in Enumerable.Range(0, imported.VertexCount))
                {
                    int vertex = (int)imported.Vertices[v].X;
                    var observed = imported.Bones.SelectMany(b => b.VertexWeights.Where(w => w.VertexID == v && w.Weight > 0)
                        .Select(w => (b.Name, w.Weight))).ToDictionary(p => p.Name, p => p.Weight);
                    int[] expectedBones = (custom, limit, vertex) switch
                    {
                        (true, _, 2) => [1],
                        (true, 1, _) or (true, _, 0 or 5) => [0],
                        (_, _, 4) => [0, 1, 2, 3],
                        _ => [0, 1]
                    };
                    float sum = expectedBones.Sum(i => weights[vertex][i]);
                    // Assimp returns untouched raw weights when no correction was required.
                    // ModelImporter normalizes them as it builds the MeshX.
                    float observedSum = observed.Values.Sum();
                    if (observed.Count != expectedBones.Length || expectedBones.Any(i =>
                        !observed.TryGetValue(((char)('A' + i)).ToString(), out float w) ||
                        Math.Abs(w / observedSum - weights[vertex][i] / sum) > 1e-6f))
                        throw new Exception($"FBX skin mismatch: {format}, custom={custom}, limit={limit}, vertex={vertex}");
                }
                if (!original.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("Modified input FBX");
            }
        }
        Console.WriteLine("PASS: FBX weights filtered per control point before normalization in ASCII and binary models");
        var accessory = new Node("Accessory", scene.RootNode);
        scene.RootNode.Children.Add(accessory);
        accessory.Children.Add(new Node("A", accessory));
        string duplicatePath = Path.Combine(directory, "NamesakeBone.fbx");
        using var exporter = new AssimpContext();
        if (!exporter.ExportFile(scene, duplicatePath, "fbx")) throw new Exception("FBX namesake fixture export failed");
        var namesake = new UnityModelFileIdResolver(new UnityAsset { LogicalPath = "Assets/NamesakeBone.fbx", DiskPath = duplicatePath });
        var connected = namesake.SourceSkinBonePaths.Values.Single();
        var candidates = namesake.Hierarchy.Where(node => node.Name == "A").ToArray();
        if (candidates.Length != 2 || candidates.Count(node => connected.Contains(node.Path)) != 1)
            throw new Exception("The FBX fixture must contain two nodes named A and one skin connection to A.");
        if (candidates.Any(node => namesake.IsUnpackedSkeletonNode(node.Path, false) != connected.Contains(node.Path)))
            throw new Exception("Only the connected FBX joint can supply an unpacked bone's pose.");
    }
}
