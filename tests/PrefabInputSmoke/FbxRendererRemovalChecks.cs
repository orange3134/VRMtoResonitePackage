using System.Reflection;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class FbxRendererRemovalChecks
{
    public static void Run(Func<string, string, string, string> asset, string sourcePrefab, string modelGuid)
    {
        const string wrapperGuid = "ae120000000000000000000000000001";
        const string outerGuid = "ae120000000000000000000000000002";
        const string ownerPath = "RootNode/Left/Shared/Body";
        long Id(string type, string path) => (long)typeof(UnityModelFileIdResolver)
            .GetMethod("Compute", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { type, "//" + path + "/" + type, 0 })!;
        string Instance(long id, string guid, string modifications = "") =>
            $"--- !u!1001 &{id}\nPrefabInstance:\n  m_SourcePrefab: {{guid: {guid}}}\n  m_Modification:\n" + modifications;
        string Override(long id, string guid, string material) =>
            $"    - target: {{fileID: {id}, guid: {guid}}}\n      propertyPath: m_Materials.Array.data[0]\n      objectReference: {{guid: {material}}}\n";
        VrchatAvatar Read(string path)
        {
            using var package = UnityPackage.Open(path);
            var avatar = new VrchatAvatar();
            typeof(VrchatAvatarParser).GetMethod("ParseRenderers", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { package, outerGuid, avatar });
            return avatar;
        }

        long rendererId = Id("MeshRenderer", ownerPath);
        string MaterialChange(string path, string value, string reference = "{fileID: 0}") =>
            $"    - target: {{fileID: {rendererId}, guid: {modelGuid}}}\n      propertyPath: m_Materials.Array.{path}\n      value: {value}\n      objectReference: {reference}\n";
        string sparse = asset("Assets/FbxRemovalOuter.prefab", outerGuid,
            Instance(200, modelGuid, "    m_Modifications:\n" + MaterialChange("data[1]", "")));
        var slots = Read(sparse).RendererMaterials.Single();
        if (slots.HasMaterialSlotCount || slots.MaterialGuids.Count != 2 || !slots.ClearedMaterialSlots.SetEquals([1]))
            throw new Exception("A sparse null material override must preserve inherited slots and size.");

        asset("Assets/FbxRemovalWrapper.prefab", wrapperGuid,
            Instance(100, modelGuid, "    m_Modifications:\n" + MaterialChange("size", "1")));
        string regrown = asset("Assets/FbxRemovalOuter.prefab", outerGuid,
            Instance(200, wrapperGuid, "    m_Modifications:\n" + MaterialChange("size", "4") +
                MaterialChange("data[2]", "", "{fileID: 2100000, guid: replacement}")));
        slots = Read(regrown).RendererMaterials.Single();
        if (!slots.HasMaterialSlotCount || !slots.MaterialGuids.SequenceEqual(new string[] { null, null, "replacement", null }) ||
            !slots.ClearedMaterialSlots.SetEquals([1, 3]))
            throw new Exception("Regrowing a variant material array must preserve the prefix and clear newly added slots.");
        Console.WriteLine("PASS: FBX material overrides preserve inherited slots through sparse clears and nested array resizing");

        const string localMaterial = "--- !u!21 &-21\nMaterial:\n  m_Name: Local\n";
        asset("Assets/FbxRemovalWrapper.prefab", wrapperGuid,
            Instance(100, modelGuid, "    m_Modifications:\n" + MaterialChange("data[0]", "", "{fileID: -21}")) + localMaterial);
        string localOverrides = asset("Assets/FbxRemovalOuter.prefab", outerGuid,
            Instance(200, wrapperGuid, "    m_Modifications:\n" + MaterialChange("data[1]", "", "{fileID: -21}")) +
            Instance(201, wrapperGuid) + localMaterial);
        var localSlots = Read(localOverrides).RendererMaterials.OrderBy(r => r.MaterialGuids.Count).ToArray();
        if (localSlots.Length != 2 || !localSlots[0].MaterialGuids.SequenceEqual(new[] { wrapperGuid + "@-21" }) ||
            !localSlots[1].MaterialGuids.SequenceEqual(new[] { wrapperGuid + "@-21", outerGuid + "@-21" }))
            throw new Exception("Each FBX override must resolve the material fileID in its declaring prefab.");
        Console.WriteLine("PASS: Repeated FBX instances share the embedded material and keep the outer override on its own slot");

        long skinId = Id("SkinnedMeshRenderer", ownerPath);
        string WeightChange(string element, int value) =>
            $"    - target: {{fileID: {skinId}, guid: {modelGuid}}}\n      propertyPath: m_BlendShapeWeights.Array.{element}\n      value: {value}\n";
        asset("Assets/FbxRemovalWrapper.prefab", wrapperGuid,
            Instance(100, modelGuid, "    m_Modifications:\n" + WeightChange("data[1]", 99) + WeightChange("size", 1)));
        var weightsAvatar = Read(asset("Assets/FbxRemovalOuter.prefab", outerGuid,
            Instance(200, wrapperGuid, "    m_Modifications:\n" + WeightChange("size", 3) + WeightChange("data[2]", 55))));
        var weighted = weightsAvatar.RendererMaterials.Single();
        weightsAvatar.FbxBlendShapeDefaultWeights[new(weighted.FbxGuid, ownerPath)] = new float[] { 20, 30, 40, 60 };
        typeof(VrchatAvatarParser).GetMethod("ApplyFbxDefaultBlendShapeWeights", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { weightsAvatar });
        if (!weighted.InitialBlendShapes.OrderBy(w => w.Index).SequenceEqual(new[] { (0, 20f), (1, 0f), (2, 55f), (3, 0f) }))
            throw new Exception("FBX blendshape array regrowth revived truncated overrides or source default weights.");
        Console.WriteLine("PASS: FBX weight array shrink and regrowth preserve only the inherited prefix and later overrides");

        foreach (var (type, classId) in new[] { ("MeshRenderer", 23), ("SkinnedMeshRenderer", 137), ("MeshFilter", 33) })
        foreach (string alias in new[] { "direct", "omitted", "explicit" })
        {
            long removedId = Id(type, ownerPath);
            string wrapper = Instance(100, modelGuid);
            if (alias == "explicit") wrapper += $"--- !u!{classId} &900 stripped\n{type}:\n  m_CorrespondingSourceObject: {{guid: {modelGuid}, fileID: {removedId}}}\n  m_PrefabInstance: {{fileID: 100}}\n";
            asset("Assets/FbxRemovalWrapper.prefab", wrapperGuid, wrapper);
            string targetGuid = alias == "direct" ? modelGuid : wrapperGuid;
            long targetId = alias == "direct" ? removedId : alias == "omitted" ? removedId ^ 100 : 900;
            string rendererType = type == "MeshFilter" ? "MeshRenderer" : type;
            string outer = asset("Assets/FbxRemovalOuter.prefab", outerGuid,
                Instance(200, wrapperGuid, $"    m_RemovedComponents:\n    - {{guid: {targetGuid}, fileID: {targetId}}}\n" +
                    "    m_Modifications:\n" + Override(Id(rendererType, ownerPath), modelGuid, "removedMaterial") +
                    Override(Id(rendererType, "RootNode/Right/Shared/Body"), modelGuid, "survivingMaterial")) +
                Instance(201, wrapperGuid));
            var avatar = Read(outer);
            if (!avatar.RemovedModelRenderers.SetEquals(new[] { new VrchatModelRendererReference(modelGuid, ownerPath) }) ||
                avatar.RendererMaterials.Count != 1 || avatar.RendererMaterials[0].SourcePath != "RootNode/Right/Shared/Body")
                throw new Exception($"FBX {type} removal via {alias} must exclude exactly one occurrence/path and its overrides.");
            Console.WriteLine($"PASS: Direct FBX {type} removal via {alias} preserves other branches and occurrences");
        }

        foreach (string type in new[] { "Transform", "Mesh", "Animator" })
        {
            string outer = asset("Assets/FbxRemovalOuter.prefab", outerGuid,
                Instance(200, modelGuid, $"    m_RemovedComponents:\n    - {{guid: {modelGuid}, fileID: {Id(type, ownerPath)}}}\n"));
            if (Read(outer).RemovedModelRenderers.Count != 0)
                throw new Exception($"A removed {type} is not a renderer component removal.");
            Console.WriteLine($"PASS: FBX {type} identity is not treated as a removed renderer");
        }

        using var source = UnityPackage.Open(sourcePrefab);
        const string metaGuid = "ae120000000000000000000000000003";
        string fbx = asset("Assets/MetaRendererRemoval.fbx", metaGuid,
            File.ReadAllText(source.ByGuid(modelGuid).DiskPath).Replace("Model: 5, \"Model::Body\"", "Model: 5, \"Model::Unique\""));
        File.AppendAllText(fbx + ".meta", "\nModelImporter:\n  internalIDToNameTable:\n  - first:\n      23: 1234567\n    second: Unique\n  - first:\n      95: 9876543\n    second: Unique\n  fileIDToRecycleName:\n    3300000: Unique\n");
        foreach (long id in new[] { 1234567L, 3300000L, 9876543L })
        {
            string outer = asset("Assets/FbxRemovalOuter.prefab", outerGuid,
                Instance(200, metaGuid, $"    m_RemovedComponents:\n    - {{guid: {metaGuid}, fileID: {id}}}\n"));
            var avatar = Read(outer);
            bool renderer = id != 9876543;
            if (renderer ? !avatar.RemovedModelRenderers.SetEquals(new[] { new VrchatModelRendererReference(metaGuid, "RootNode/Left/Shared/Unique") }) :
                avatar.RemovedModelRenderers.Count != 0)
                throw new Exception("FBX metadata must retain component class and unique owner path.");
            Console.WriteLine($"PASS: FBX metadata component {id} respects its type and unique owner path");
        }
    }
}
