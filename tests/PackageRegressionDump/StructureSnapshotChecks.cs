using Elements.Core;
using Elements.Assets;
using System.Text.Json;
using VrmToResonitePackage;

internal static class StructureSnapshotChecks
{
    public static void Run(string output)
    {
        CheckDynamicBoneControllers();
        CheckGeneratedRoots(output);
        const string rootId = "00000000-0000-0000-0000-000000000000";
        const string firstId = "00000001-0000-0000-0000-000000000000";
        const string lastId = "00000002-0000-0000-0000-000000000000";
        const string absentId = "ffffffff-ffff-ffff-ffff-ffffffffffff";
        var root = Slot(rootId, "Avatar", true);
        var first = Slot(firstId, "Twin", false);
        var last = Slot(lastId, "Twin", true);
        root.AddOrUpdate("Children", List(first, last));
        var settingsReference = Dict(("Type", Value("[FrooxEngine]FrooxEngine.DynamicReferenceVariable<[FrooxEngine]FrooxEngine.Slot>")),
            ("Data", Dict(("VariableName", Field(Value("modular_avatar/AvatarSettingsRoot"))), ("Reference", Field(Value(lastId))))));
        root.AddOrUpdate("Components", Field(List(Dict(("Type", Value(0)), ("Data", Dict(
            ("Enabled", Field(Value(true))), ("Bones", Field(Dict(("Hips", Field(Value(lastId))))))))), settingsReference)));
        first.AddOrUpdate("Components", Field(List(Dict(("Type", Value(1)), ("Data", Dict(
            ("Enabled", Field(Value(true))), ("BlendShapeWeights", Field(List(Value(0.25f)))),
            ("Bones", Field(List(Field(Value(lastId)), Field(Value(lastId)), Field(Value(rootId)),
                                 Field(Value(null)), Field(Value(absentId)))))))))));
        DataTreeDictionary Renderer(string meshId) => Dict(("Type", Value("[FrooxEngine]FrooxEngine.MeshRenderer")),
            ("Data", Dict(("Mesh", Field(Value(meshId))))));
        DataTreeDictionary Provider(string id) => Dict(("Type", Value("[FrooxEngine]FrooxEngine.StaticMesh")),
            ("Data", Dict(("ID", Value(id)), ("URL", Field(Value("packdb:///" + id))))));
        var other = Dict(("Type", Value("UnrelatedComponent")), ("Data", Dict(("Mesh", Field(List(Value(lastId)))))));
        last.AddOrUpdate("Components", Field(List(Renderer(null), Renderer(absentId), Renderer("empty"), Renderer("triangle"), other)));
        using var archive = new MemoryStream();
        using (var writer = RecordPackage.Create(archive))
        {
            var mesh = new MeshX();
            mesh.AddVertex(float3.Zero);
            mesh.AddVertex(new float3(1, 0, 0));
            mesh.AddVertex(new float3(0, 1, 0));
            var triangles = mesh.AddSubmesh<TriangleSubmesh>();
            foreach (string id in new[] { "empty", "triangle" })
            {
                if (id == "triangle") triangles.AddTriangle(0, 1, 2);
                using var asset = new MemoryStream();
                mesh.Encode(asset, MeshX.Encoding.Plain);
                asset.Position = 0;
                writer.WriteAsset(id, asset);
            }
        }
        using var package = RecordPackage.Decode(new MemoryStream(archive.ToArray()));
        StructureSnapshot.Write(root, new[] { "[FrooxEngine]FrooxEngine.BipedRig",
            "[FrooxEngine]FrooxEngine.SkinnedMeshRenderer" }, new string('a', 64), output, package,
            List(Provider("empty"), Provider("triangle")));
        using var json = JsonDocument.Parse(File.ReadAllBytes(output));
        var slots = json.RootElement.GetProperty("slots");
        Check(json.RootElement.GetProperty("avatarSettingsRoots").EnumerateArray().Select(s => s.GetString()).SequenceEqual(["r/1"]),
            "Resolve the published settings target across slots with duplicate names");
        Check(slots.GetArrayLength() == 3, "slot count");
        Check(slots[1].GetProperty("id").GetString() == "r/0" && slots[2].GetProperty("id").GetString() == "r/1", "duplicate names");
        Check(!slots[1].GetProperty("activeInHierarchy").GetBoolean(), "inactive slot");
        Check(slots[0].GetProperty("components")[0].GetProperty("rigBones").GetProperty("Hips")
            .GetProperty("target").GetString() == "r/1", "forward rig reference");
        var skin = slots[1].GetProperty("components")[0];
        Check(slots[2].GetProperty("components").EnumerateArray().Select(c => c.GetProperty("hasGeometry").ValueKind)
            .SequenceEqual(new[] { JsonValueKind.False, JsonValueKind.Null, JsonValueKind.False, JsonValueKind.True, JsonValueKind.Null }),
            "null, unresolved, vertices without indices, and indexed triangle meshes");
        var bones = skin.GetProperty("bones");
        Check(bones.GetArrayLength() == 5 && bones[0].GetProperty("target").GetString() == "r/1" &&
            bones[1].GetProperty("target").GetString() == "r/1", "ordered repeated forward references");
        Check(bones[2].GetProperty("target").GetString() == "r", "zero GUID is a valid root, not null");
        Check(bones[3].GetProperty("status").GetString() == "null" &&
            bones[4].GetProperty("status").GetString() == "unresolved", "null versus missing reference");
        Check(skin.GetProperty("slotReferences").GetArrayLength() == 3, "incoming slot references");
        byte[] original = File.ReadAllBytes(output);
        try
        {
            StructureSnapshot.Write(root, new[] { "[FrooxEngine]FrooxEngine.BipedRig",
                "[FrooxEngine]FrooxEngine.SkinnedMeshRenderer" }, new string('a', 64), output);
            throw new Exception("Existing snapshot was overwritten.");
        }
        catch (IOException) { Check(original.SequenceEqual(File.ReadAllBytes(output)), "output preservation"); }
        Console.WriteLine("Structure snapshot checks passed.");
    }

    private static void CheckGeneratedRoots(string output)
    {
        var root = Slot("avatar", "Avatar", true);
        var authored = Slot("authored", "DV", true);
        authored.AddOrUpdate("Tag", Field(Value("ResoPon/AvatarSettings")));
        var variables = Slot("dv", "Renamed", true);
        root.AddOrUpdate("Children", List(authored, variables, Slot("settings", "Settings", true), Slot("systems", "Systems", true)));
        DataTreeDictionary Variable(string name, string path, string target)
        {
            var slot = Slot(path, name, true);
            var type = target == null ? "DynamicField<string>" : "DynamicReferenceVariable<[FrooxEngine]FrooxEngine.Slot>";
            slot.AddOrUpdate("Components", Field(List(Dict(("Type", Value("[FrooxEngine]FrooxEngine." + type)),
                ("Data", Dict(("VariableName", Field(Value(path))), ("Reference", Field(Value(target)))))))));
            return slot;
        }
        void CheckRoots(string[] generated, string[] settings)
        {
            string file = Path.Combine(Path.GetDirectoryName(output), Path.GetRandomFileName());
            StructureSnapshot.Write(root, [], new string('b', 64), file);
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllBytes(file));
                IEnumerable<string> Ids(string property) => json.RootElement.GetProperty(property)
                    .EnumerateArray().Select(s => s.GetString());
                Check(Ids("generatedRoots").SequenceEqual(generated), "Exclude only generated branches found through variables");
                Check(Ids("avatarSettingsRoots").SequenceEqual(settings), "Resolve settings without tags");
            }
            finally { File.Delete(file); }
        }
        var space = Slot("space", "Avatar", true);
        variables.AddOrUpdate("Children", List(space));
        space.AddOrUpdate("Children", List(Variable("Root", "Avatar/Root", "avatar"),
            Variable("Settings", "Avatar/Settings", "settings"), Variable("Systems", "Avatar/Systems", "systems"),
            Variable("Legacy", "modular_avatar/AvatarSettingsRoot", "authored")));
        CheckRoots(["r/1", "r/2", "r/3"], ["r/2"]);
        space.AddOrUpdate("Name", Field(Value("vrm")));
        space.AddOrUpdate("Children", List(Variable("meta", "vrm/meta", null)));
        CheckRoots(["r/1"], []);
    }

    private static void CheckDynamicBoneControllers()
    {
        DataTreeDictionary Component(string type, DataTreeDictionary data) =>
            Dict(("Type", Value("[FrooxEngine]FrooxEngine." + type)), ("Data", data));
        DataTreeDictionary Selector(string name) => Component("ValueField<string>", Dict(("Value", Field(Value(name)))));
        var binding = Slot("binding", "Damping", true);
        binding.AddOrUpdate("Components", Field(List(Component("DynamicField<float>", Dict()))));

        var controller = Slot("controller", "Renamed", true);
        controller.AddOrUpdate("Components", Field(List(Selector("hair"), Component("DynamicBoneChain", Dict()))));
        controller.AddOrUpdate("Children", List(binding));
        Check(PackageInspector.ReadDynamicBoneController(controller, [], "Renamed", "Bangs") == ("Bangs", "hair", 1),
            "Renaming a controller preserves the reported bone, template and binding count");

        var selector = Slot("selector", "Template Name", true);
        selector.AddOrUpdate("Components", Field(List(Selector("skirt"))));
        var wrapper = Slot("wrapper", "Bindings", true);
        var gravity = Slot("gravity", "Gravity", true);
        gravity.AddOrUpdate("Components", Field(List(Component("DynamicField<float3>", Dict()))));
        wrapper.AddOrUpdate("Children", List(binding, gravity, Slot("note", "Note", true)));
        var bone = Slot("bone", "Dynamic Bone", true);
        bone.AddOrUpdate("Components", Field(List(Selector("unrelated"), Component("DynamicBoneChain", Dict()))));
        var authoredField = Slot("authored-field", "Custom", true);
        authoredField.AddOrUpdate("Components", Field(List(Component("DynamicField<bool>", Dict()))));
        bone.AddOrUpdate("Children", List(authoredField, selector, wrapper));
        Check(PackageInspector.ReadDynamicBoneController(bone, [], "Dynamic Bone", "Hips") == ("Dynamic Bone", "skirt", 2),
            "A legacy bone uses its wrapped selector and counts only field bindings");

        var root = Slot("root", "Avatar", true);
        var avatarSettings = Slot("avatar-settings", "Avatar Settings", true);
        var settings = Slot("settings", "Dynamic Bone Settings", true);
        avatarSettings.AddOrUpdate("Children", List(settings));
        var unrelatedSettings = Slot("other-settings", "Dynamic Bone Settings", true);
        var unrelatedChain = Slot("other-chain", "Other", true);
        unrelatedChain.AddOrUpdate("Components", Field(List(Component("DynamicBoneChain", Dict()))));
        unrelatedSettings.AddOrUpdate("Children", List(unrelatedChain));
        root.AddOrUpdate("Children", List(unrelatedSettings, avatarSettings));
        var template = Slot("template", "skirt", true);
        template.AddOrUpdate("Components", Field(List(Component("DynamicBoneChain", Dict(("Enabled", Field(Value(false))))))));
        settings.AddOrUpdate("Children", List(template, Slot("notes", "Notes", true)));
        const string referenceType = "DynamicReferenceVariable<[FrooxEngine]FrooxEngine.Slot>";
        DataTreeDictionary Space(string name) => Component("DynamicVariableSpace", Dict(("SpaceName", Field(Value(name)))));
        DataTreeDictionary Reference(string type, string name, string target) => Component(type,
            Dict(("VariableName", Field(Value(name))), ("Reference", Field(Value(target)))));
        const string settingsName = "modular_avatar/AvatarSettingsRoot";
        var decoys = new[] { Space("Other"), Reference(referenceType, "Other/AvatarSettingsRoot", "avatar-settings"),
            Reference("DynamicReferenceVariableDriver<[FrooxEngine]FrooxEngine.Slot>", settingsName, "avatar-settings"),
            Reference(referenceType, settingsName, "missing-slot") };
        string Report(params DataTreeNode[] components)
        {
            avatarSettings.AddOrUpdate("Components", Field(List(components)));
            using var report = new StringWriter();
            PackageInspector.ReportDynamicBones(root, [], report);
            return report.ToString();
        }
        string avatarOnly = Report([.. decoys, Space("Avatar")]);
        Check(avatarOnly.Contains("DynamicVariableSpace(Avatar): あり") &&
            avatarOnly.Contains("DynamicVariableSpace(modular_avatar): なし"), "Identify the runtime space independently");
        string missing = Report(decoys);
        Check(missing.Contains("DynamicVariableSpace(modular_avatar): なし") && missing.Contains("AvatarSettingsRoot 公開: なし") &&
            missing.Contains("テンプレート (1): skirt"), "Only the named variable, space and template chains qualify");
        avatarSettings.AddOrUpdate("Name", Field(Value("Custom Settings")));
        var decoyRoot = Slot("prop", "Avatar Settings", true);
        decoyRoot.AddOrUpdate("Children", List(unrelatedSettings));
        var dv = Slot("variables", "DV", true);
        var space = Slot("space", "Avatar", true);
        var rootVariable = Slot("variable", "Root", true);
        rootVariable.AddOrUpdate("Components", Field(List(Reference(referenceType, "Avatar/Root", "root"))));
        space.AddOrUpdate("Children", List(rootVariable));
        var published = Reference(referenceType, settingsName, "avatar-settings");
        dv.AddOrUpdate("Children", List(space));
        dv.AddOrUpdate("Components", Field(List(published)));
        var rig = Slot("rig", "Rig", true);
        rig.AddOrUpdate("Children", List(Slot("bone-root", "Root", true)));
        root.AddOrUpdate("Children", List(decoyRoot, avatarSettings, dv, rig));
        string present = Report([.. decoys, Space("modular_avatar")]);
        Check(present.Contains("DynamicVariableSpace(modular_avatar): あり") && present.Contains("AvatarSettingsRoot 公開: あり") &&
            present.Contains("テンプレート (1): skirt"), "Find the published settings root after a rename");
        Check(present.Contains("Rig/Root: pos=") && !present.Contains("Avatar/Root: pos="),
            "Report the authored Root transform only");

        decoyRoot.AddOrUpdate("Tag", Field(Value("ResoPon/AvatarSettings")));
        var current = Reference(referenceType, "Avatar/Settings", "avatar-settings");
        dv.AddOrUpdate("Components", Field(List(current)));
        string referenced = Report(Space("Avatar"));
        Check(referenced.Contains("AvatarSettingsRoot 公開: なし") && referenced.Contains("テンプレート (1): skirt"),
            "The Avatar reference selects renamed settings despite a tagged namesake");
        dv.AddOrUpdate("Components", Field(List(current, Reference(referenceType, settingsName, "prop"))));
        Check(Report(Space("Avatar")).Contains("テンプレート (1): skirt"),
            "Avatar/Settings takes precedence over legacy settings");
        dv.AddOrUpdate("Components", Field(List(Reference(referenceType, "Avatar/Settings", "missing"), published)));
        Check(Report(Space("Avatar")).Contains("テンプレート (1): skirt"),
            "A dangling Avatar/Settings allows a resolved legacy reference");

        var bangs = Slot("bangs", "Bangs", true);
        bangs.AddOrUpdate("Children", List(controller));
        unrelatedChain.AddOrUpdate("Tag", Field(Value("modular_avatar/dynamic_bone_controller")));
        root.AddOrUpdate("Children", List(bangs, bone, unrelatedChain, avatarSettings, dv));
        string chains = Report(Space("Avatar"));
        Check(chains.Contains("チェーン (2)") && chains.Contains("Bangs: template=hair, bindings=1") &&
            chains.Contains("Dynamic Bone: template=skirt, bindings=2"),
            "Report current and legacy controllers without counting templates or tagged bare chains");
    }

    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static DataTreeValue Value(IConvertible value) => new(value);
    private static DataTreeDictionary Field(DataTreeNode data) => Dict(("Data", data));
    private static DataTreeDictionary Dict(params (string Key, DataTreeNode Value)[] fields)
    {
        var result = new DataTreeDictionary();
        foreach (var field in fields) result.AddOrUpdate(field.Key, field.Value);
        return result;
    }
    private static DataTreeList List(params DataTreeNode[] nodes)
    {
        var list = new DataTreeList();
        foreach (var node in nodes) list.Children.Add(node);
        return list;
    }
    private static DataTreeDictionary Slot(string id, string name, bool active) => Dict(
        ("ID", Value(id)), ("Name", Field(Value(name))), ("Tag", Field(Value(null))), ("Active", Field(Value(active))),
        ("Position", Field(List(Value(0f), Value(0f), Value(0f)))),
        ("Rotation", Field(List(Value(0f), Value(0f), Value(0f), Value(1f)))),
        ("Scale", Field(List(Value(1f), Value(1f), Value(1f)))), ("Children", List()), ("Components", Field(List())));
}
