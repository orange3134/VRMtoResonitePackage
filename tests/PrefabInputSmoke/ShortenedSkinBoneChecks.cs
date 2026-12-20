using Assimp;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class ShortenedSkinBoneChecks
{
    public static void Run(Func<string, string, string, string> asset)
    {
        const string modelGuid = "ad130000000000000000000000000071";
        const string otherGuid = "ad130000000000000000000000000072";
        const string prefabGuid = "ad130000000000000000000000000073";
        string model = asset("Assets/ShortenedSkin.fbx", modelGuid, Model());
        byte[] modelBytes = File.ReadAllBytes(model);
        string[] expectedPalette = ["Hips", "Unused", "Tail"];
        asset("Assets/OtherShortenedSkin.fbx", otherGuid, Model());
        long Bone(string name) => UnityModelFileIdResolver.Compute("Transform", "//RootNode/" + name + "/Transform", 0);
        string Ref(string name, string guid = modelGuid) => $"{{fileID: {Bone(name)}, guid: {guid}}}";
        string hips = Ref("Hips"), tail = Ref("Tail"), unused = Ref("Unused");

        VrchatMeshCopy Read(string[] references, bool stripped = false, bool local = false)
        {
            string text = $$"""
--- !u!1 &1
GameObject:
  m_Name: TailCopy
--- !u!137 &2
SkinnedMeshRenderer:
  m_GameObject: {fileID: 1}
  m_Mesh: {fileID: {{UnityModelFileIdResolver.Compute("Mesh", "//RootNode/TailMesh/Mesh", 0)}}, guid: {{modelGuid}}}
  m_Bones:
""" + "\n";
            for (int i = 0; i < references.Length; i++)
                text += "  - " + (stripped || local ? $"{{fileID: {100 + i}}}" : references[i]) + "\n";
            if (stripped)
            {
                text += $"--- !u!1001 &90\nPrefabInstance:\n  m_SourcePrefab: {{fileID: 100100000, guid: {modelGuid}}}\n";
                for (int i = 0; i < references.Length; i++)
                    text += $"--- !u!4 &{100 + i} stripped\nTransform:\n  m_CorrespondingSourceObject: {references[i]}\n  m_PrefabInstance: {{fileID: 90}}\n";
            }
            if (local)
                for (int i = 0; i < references.Length; i++)
                    text += $"--- !u!1 &{200 + i}\nGameObject:\n  m_Name: {(i == 0 ? "Hips" : "Tail")}\n" +
                            $"--- !u!4 &{100 + i}\nTransform:\n  m_GameObject: {{fileID: {200 + i}}}\n";
            string path = asset("Assets/ShortenedSkin.prefab", prefabGuid, text);
            using var package = UnityPackage.Open(path);
            using var view = UnityPrefabInstances.CreateView(package, prefabGuid, null);
            var scene = view.PrefabGraph.Scene(prefabGuid);
            var avatar = new VrchatAvatar { FbxGuid = scene.Doc(2).Root["m_Mesh"].Guid };
            if (local) avatar.EditorOnlyPrefabObjects[prefabGuid] = new() { 201 };
            var resolver = view.ModelFileIds(avatar.FbxGuid);
            if (!resolver.MeshBoneNames["TailMesh"].SequenceEqual(expectedPalette) ||
                !resolver.MeshWeightedBonesByPath["RootNode/TailMesh"].SequenceEqual(expectedPalette.Select(name => name != "Unused")))
                throw new Exception("Unexpected fixture palette or weighted bones");
            VrchatAvatarParser.CollectAuthoredMeshCopy(view, prefabGuid, scene, scene.Doc(2), avatar);
            if (File.ReadAllText(path) != text || !File.ReadAllBytes(model).SequenceEqual(modelBytes))
                throw new Exception("Bone table recovery must not change input assets");
            return avatar.MeshCopies.Single();
        }

        var localCopy = Read(new[] { hips, unused, tail }, local: true);
        // Two unused joints inserted before a weighted tail. Earlier unused
        // joints may be reordered independently of the affected run.
        var shifted = VrchatAvatarParser.RecoverSkinIndices([1, 0, 4, 5, 6, 7],
            [false, false, false, false, true, true, true, true]);
        if (shifted.Count != 4 || Enumerable.Range(4, 4).Any(i => shifted[i] != i - 2))
            throw new Exception("Recover the entire shifted weighted run, including in-range references");
        var retargeted = VrchatAvatarParser.RecoverSkinIndices([0, 3, 2, 4], [true, false, true, true, true]);
        if (retargeted.Count != 1 || retargeted[4] != 3)
            throw new Exception("An explicitly reordered run must retain authored in-range targets");
        if (!localCopy.EditorOnlyBoneIndices.SetEquals(new[] { 1 }))
            throw new Exception("Only the excluded prefab owner can mark its skin index, even with a same-named sibling");

        foreach (bool stripped in new[] { false, true })
        foreach (var references in new[] { new[] { hips, tail }, new[] { tail, hips } })
        {
            var copy = Read(references, stripped);
            if (copy.SourceBoneNames.Count != 3 || copy.BoneTargets.Count != 3 ||
                copy.BoneTargets[0].Name != (references[0] == hips ? "Hips" : "Tail") ||
                copy.BoneTargets[1].Name != (references[1] == hips ? "Hips" : "Tail") ||
                copy.BoneTargets[2].Name != "Tail")
                throw new Exception("Short skins must retain authored slots and recover only absent indices by FBX identity");
        }
        void Reject(string[] references, bool local = false)
        {
            try { Read(references, local: local); }
            catch (InvalidDataException) { return; }
            throw new Exception("Unproven shortened bone arrays must not be accepted");
        }
        Reject(new[] { hips, unused }); // Tail has vertex weights.
        Reject(new[] { hips, "{fileID: 0}" });
        Reject(new[] { hips, Ref("Tail", otherGuid) });
        Reject(new[] { hips, hips });
        Reject(new[] { hips, tail }, local: true);
        Reject(new[] { hips, unused, tail, tail });
        var overridden = Read(new[] { tail, "{fileID: 0}", hips });
        if (overridden.BoneTargets[0].Name != "Tail" || overridden.BoneTargets[1].Name != null ||
            overridden.BoneTargets[2].Name != "Hips") throw new Exception("Full arrays must retain authored indexed overrides");
        // The accessory has a Hips of its own. Only the joint linked to TailMesh
        // can prove which original palette entry the prefab reference denotes.
        using var assimp = new AssimpContext();
        var modelScene = assimp.ImportFile(model, PostProcessSteps.None);
        var accessory = new Node("Accessory", modelScene.RootNode);
        modelScene.RootNode.Children.Add(accessory);
        var armature = new Node("Armature", accessory);
        accessory.Children.Add(armature);
        armature.Children.Add(new Node("Hips", armature));
        if (!assimp.ExportFile(modelScene, model, "fbx")) throw new Exception("Failed to export namesake skin fixture");
        modelBytes = File.ReadAllBytes(model);
        expectedPalette = ["Hips", "Tail", "Unused"];
        var binary = new UnityModelFileIdResolver(new UnityAsset { LogicalPath = "Assets/ShortenedSkin.fbx", DiskPath = model });
        var connected = binary.SourceSkinBonePaths.Values.Single().Single(p => p.EndsWith("/Hips", StringComparison.Ordinal));
        var unconnected = binary.Hierarchy.Single(n => n.Name == "Hips" && n.Path != connected).Path;
        string RefPath(string path) => Ref(path["RootNode/".Length..]);
        foreach (var path in new[] { connected, unconnected, "RootNode/Tail" })
            if (binary.ResolveNodePath(Bone(path["RootNode/".Length..])) != path)
                throw new Exception("Fixture file ID does not identify " + path);
        var recovered = Read([RefPath(connected), tail]);
        if (recovered.BoneTargets[0].Path != connected || recovered.BoneTargets[1].Name != "Tail")
            throw new Exception("Shortened skin lost its connected joint or recovered the wrong palette index");
        Reject([RefPath(unconnected), tail]);
        Console.WriteLine("PASS: Shortened skins retain authored indices and distinguish joints by their FBX skin connections");
    }

    private static string Model()
    {
        string text = """
; FBX 7.4.0 project file
FBXHeaderExtension: {
    FBXHeaderVersion: 1003
    FBXVersion: 7400
}
Objects: {
    Model: 5, "Model::TailMesh", "Mesh" { }
    Geometry: 7, "Geometry::Triangle", "Mesh" {
        Vertices: *9 { a: 0,0,0,1,0,0,0,1,0 }
        PolygonVertexIndex: *3 { a: 0,1,-3 }
    }
    Deformer: 10, "Deformer::Skin", "Skin" { }
""" + "\n";
        string[] names = { "Hips", "Unused", "Tail" };
        for (int i = 0; i < names.Length; i++)
            text += $$"""
    Model: {{i + 1}}, "Model::{{names[i]}}", "LimbNode" { }
    Deformer: {{11 + i}}, "SubDeformer::{{names[i]}}", "Cluster" {
        Indexes: *1 { a: {{(i == 1 ? 0 : i)}} }
        Weights: *1 { a: {{(i == 1 ? "0.0005" : "1")}} }
        Transform: *16 { a: 1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1 }
        TransformLink: *16 { a: 1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1 }
    }
""" + "\n";
        text += "}\nConnections: {\n    C: \"OO\",5,0\n    C: \"OO\",7,5\n    C: \"OO\",10,7\n";
        for (int i = 0; i < names.Length; i++)
            text += $"    C: \"OO\",{i + 1},0\n    C: \"OO\",{11 + i},10\n    C: \"OO\",{i + 1},{11 + i}\n";
        return text + "}\n";
    }
}
