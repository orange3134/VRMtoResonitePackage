using System.Text;
using System.Text.Json;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.ProtoFlux;
using FrooxEngine.Store;
using SkyFrost.Base;
using VrmToResonitePackage;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;
using static ExpressionTestFields;

internal static class VrmExpressionChecks
{
    private static readonly string[] Shapes = { "Rest", "Smile", "Anger", "Sadness", "Relax", "Surprise", "Blink", "Custom", "TrackingOnly" };
    private static readonly string[] Presets = { "neutral", "happy", "angry", "sad", "relaxed", "surprised" };

    public static async Task Run(Slot parent, string artifacts)
    {
        var joints = WriteFixture(Path.Combine(artifacts, "duplicate-skin-nodes.vrm"), """
            {"nodes":[{"name":"Head"},{"name":"Head"},{"name":"Head"},{"name":"Head_node_0"}],
             "skins":[{"joints":[1,2]}],"extensions":{"VRM":{}}}
            """);
        var importNames = joints.NodeNames.Select((name, i) => joints.SkinImportAliases.GetValueOrDefault(i, name)).ToArray();
        Check(importNames[1] == "Head" && importNames[3] == "Head_node_0" && importNames.Distinct().Count() == 4,
            "Skin joints have distinct import names even with an earlier namesake and an authored alias collision");
        await CheckUnnamedMorphs(parent, artifacts);
        foreach (var (version, sparse) in new[] { (0, false), (0, true), (1, false), (1, true) })
        {
            string name = $"VRM{version}-{(sparse ? "missing" : "full")}";
            var vrm = Fixture(Path.Combine(artifacts, name + ".vrm"), version, sparse);
            Check(vrm.FindPreset("blinkLeft") == null && vrm.FindPreset("blink") is { IsCustom: false },
                "only the declared blink preset supplies tracking");
            Check(sparse ? vrm.FindPreset("sad") == null : vrm.FindPreset("sad") is { IsCustom: false },
                "a custom expression cannot shadow or replace the standard preset");
            var avatar = parent.AddSlot(name);
            Slot restored = null;
            try
            {
                var mesh = new MeshX();
                mesh.AddVertex(new float3(0, 0, 0)); mesh.AddVertex(new float3(1, 0, 0)); mesh.AddVertex(new float3(0, 1, 0));
                mesh.AddSubmesh<TriangleSubmesh>().AddTriangle(0, 1, 2);
                foreach (string shape in Shapes) mesh.AddDenseBlendShape(shape).AddFrame(1).SetPositionDelta(0, new float3(0, 0, 0.1f));
                var provider = avatar.AttachComponent<StaticMesh>();
                provider.URL.Value = await avatar.Engine.LocalDB.SaveAssetAsync(mesh); await default(ToWorld);
                var face = avatar.AddSlot("Face").AttachComponent<SkinnedMeshRenderer>(); face.Mesh.Target = provider;
                for (int i = 0; i < 7200 && face.BlendShapeWeights.Count != Shapes.Length; i++) await default(NextUpdate);
                Check(face.BlendShapeWeights.Count == Shapes.Length, "VRM fixture mesh loaded");
                if (version == 1)
                {
                    var aa = vrm.Expressions.Single(e => e.Preset == "aa").Binds.Single();
                    var ih = vrm.Expressions.Single(e => e.Preset == "ih").Binds.Single();
                    Check(new BlendshapeResolver(avatar, vrm).Resolve(aa) == null, "missing bound node cannot drive its mesh sibling");
                    var second = avatar.AddSlot("SecondFace").AttachComponent<SkinnedMeshRenderer>();
                    second.Mesh.Target = provider;
                    for (int i = 0; i < 7200 && second.BlendShapeWeights.Count != Shapes.Length; i++) await default(NextUpdate);
                    Check(second.BlendShapeWeights.Count == Shapes.Length, "second renderer weights are ready");
                    second.Slot.Name = face.Slot.Name;
                    var nodes = new Dictionary<int, Slot> { [0] = face.Slot, [1] = second.Slot };
                    var shared = new BlendshapeResolver(avatar, vrm, nodes);
                    Check(shared.Resolve(aa) == second.GetBlendShape("TrackingOnly") && shared.Resolve(ih) == face.GetBlendShape("TrackingOnly"),
                        "VRM1 vowels address the declared nodes even when their renderer names coincide");
                    var annotations = new[] {
                        new VrmFirstPersonMeshAnnotation { NodeIndex = 0, MeshIndex = 0, Flag = VrmFirstPersonFlag.ThirdPersonOnly },
                        new VrmFirstPersonMeshAnnotation { NodeIndex = 1, MeshIndex = 0, Flag = VrmFirstPersonFlag.FirstPersonOnly }
                    };
                    second.Slot.SetParent(face.Slot, false);
                    var assigned = AvatarSetup.ResolveAnnotatedRenderers(avatar, vrm, annotations, nodes).ToArray();
                    Check(assigned.Length == 2 && assigned[0] == (face, VrmFirstPersonFlag.ThirdPersonOnly) &&
                        assigned[1] == (second, VrmFirstPersonFlag.FirstPersonOnly), "nested namesakes retain their own FirstPerson flags");
                    var meshWide = new VrmFirstPersonMeshAnnotation { MeshIndex = 0, Flag = VrmFirstPersonFlag.Auto };
                    Check(AvatarSetup.ResolveAnnotatedRenderers(avatar, vrm, [meshWide], nodes).Count() == 2,
                        "mesh-wide annotation reaches both instances");
                    nodes[1] = null;
                    Check(!AvatarSetup.ResolveAnnotatedRenderers(avatar, vrm, [annotations[1]], nodes).Any(),
                        "an unresolved node cannot apply its annotation to the other mesh instance");
                    second.Slot.SetParent(avatar, false);
                    second.Slot.Name = "SecondFace";
                }
                face.GetBlendShape("Rest").Value = 0.12f;
                var resolver = new BlendshapeResolver(avatar, vrm);
                var eyes = avatar.AttachComponent<EyeManager>();
                eyes.MinBlinkInterval.Value = eyes.MaxBlinkInterval.Value = 1000000;
                eyes.LeftEyeCloseOverride.Value = 0;
                var driver = avatar.AttachComponent<EyeLinearDriver>(); driver.EyeManager.Target = eyes;
                var eye = driver.Eyes.Add(); eye.Side.Value = EyeSide.Left;
                eye.OpenCloseTarget.Target = face.GetBlendShape("Blink");
                if (sparse)
                {
                    var existing = avatar.AttachComponent<AI_GeneratedContent>();
                    existing.Source.Value = "Original source";
                    var original = existing.UsageDetails.Add();
                    original.ToolName.Value = "Original tool";
                    original.ImageUsage.HighestUsageLevel.Value = AI_UsageLevel.Modifications;
                }
                var root = await VrmExpressionAdapter.BuildAsync(avatar, vrm, resolver, menu: true);
                await Frames(30);
                await Verify(avatar, vrm, version, sparse);
                string snapshot = ExpressionPackageSnapshot.Capture(root, Path.Combine(artifacts, name + "-before"));
                var graph = Converter.SaveAvatar(avatar);
                var record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(avatar.Name, avatar.World.LocalUser.MachineID, null);
                string package = Path.Combine(artifacts, name + ".resonitepackage");
                await default(ToBackground);
                using (var stream = File.Create(package)) await PackageCreator.BuildPackage(parent.Engine, record, graph, stream, includeVariants: false);
                Check(PackageInspector.Inspect(package, verbose: false) == 0, "VRM expression package inspect succeeds");
                await default(ToWorld);
                restored = parent.AddSlot(name + " restored");
                await PackageImporter.ImportPackage(package, restored); await default(ToWorld); await Frames(120);
                CheckDisclosure(restored, sparse);
                await Verify(restored, vrm, version, sparse);
                Check(snapshot == ExpressionPackageSnapshot.Capture(restored.FindExpressionRoot(), Path.Combine(artifacts, name + "-after")),
                    "VRM catalog, poses, outputs and all 64 mappings survive package reload");
            }
            finally { restored?.Destroy(); avatar.Destroy(); }
        }
        Console.WriteLine("VRM EXPRESSIONS: VRM0/1 presets, missing/custom presets, all 64 cells, outputs, blink, menus and package reload passed");
    }

    private static void CheckDisclosure(Slot avatar, bool hasOriginal)
    {
        var expressions = avatar.FindExpressionRoot();
        var tag = avatar.GetComponentsInChildren<AI_GeneratedContent>().Single();
        Check(tag.Slot == avatar && tag.TagScope.Value == AI_GeneratedContent.Scope.ChildHierarchy &&
            expressions.GetComponentsInChildren<ProtoFluxNode>().Count > 0,
            "one root disclosure covers the avatar and its expression graph");
        Check(tag.UsageDetails.Count == (hasOriginal ? 2 : 1), "package retains one detail per source");
        if (hasOriginal)
        {
            var original = tag.UsageDetails.Single(d => d.ToolName.Value == "Original tool");
            Check(tag.Source.Value == "Original source" &&
                original.ImageUsage.HighestUsageLevel.Value == AI_UsageLevel.Modifications,
                "the source disclosure survives expression setup and reload");
        }
        else
        {
            Check(tag.Source.Value == "ResoPon: AI-designed avatar hierarchy, AI-generated ProtoFlux, AI-edited ProtoFlux, AI-generated menu labels",
                "the root source summarizes the generated and edited content");
        }
        var detail = tag.UsageDetails.Single(d => d.ToolName.Value == "ResoPon");
        Check(detail.CodeUsage.HighestUsageLevel.Value == AI_UsageLevel.Generation &&
            detail.SceneUsage.HighestUsageLevel.Value == AI_UsageLevel.Generation &&
            detail.TextUsage.HighestUsageLevel.Value == AI_UsageLevel.Generation &&
            !detail.Translation.Value && !detail.LiveInteraction.Value &&
            detail.ModelUsage.HighestUsageLevel.Value == AI_UsageLevel.None &&
            detail.ImageUsage.HighestUsageLevel.Value == AI_UsageLevel.None,
            "ResoPon discloses its own hierarchy and code separately from source assets");
        Check(detail.Description.Value == "AI designed the avatar hierarchy added by ResoPon. AI generated the expression control ProtoFlux. " +
                "AI wrote the fixed expression menu labels. AI modified parts of the wearer detection ProtoFlux.\n" +
                "ResoPon が追加したアバター階層は生成 AI が設計しました。表情制御の ProtoFlux は生成 AI が作成しました。" +
                "表情メニューの固定文言は生成 AI が作成しました。装着者判定の ProtoFlux は生成 AI が一部修正しました。",
            "the disclosure distinguishes generated logic from partial edits in English and Japanese");
    }

    private static async Task Verify(Slot avatar, AvatarModel source, int version, bool sparse)
    {
        var root = avatar.FindExpressionRoot();
        var face = avatar.FindChild("Face").GetComponent<SkinnedMeshRenderer>();
        var second = avatar.FindChild("SecondFace")?.GetComponent<SkinnedMeshRenderer>();
        for (int i = 0; i < 7200 && face.BlendShapeWeights.Count != Shapes.Length; i++) await default(NextUpdate);
        Check(face.BlendShapeWeights.Count == Shapes.Length, "saved VRM mesh loaded");
        Check(root.WriteDynamicVariable("ExpressionSystem/Config.SmoothingSpeed", 1000f) == DynamicVariableWriteResult.Success, "set fixture speed");
        var table = root.FindChild("DV").FindChild("GestureTable");
        var clips = root.FindChild("Clips");
        var api = root.FindChild("API");
        // Like a grabbed avatar, this fixture is under the local UserRoot before equip.
        var menu = root.GetComponentInChildren<RootContextMenuItem>();
        Check(avatar.World.LocalUser.Root.GetRegisteredComponents<RootContextMenuItem>().Contains(menu),
            "an unworn avatar under the local UserRoot registers its expression menu");
        var buttons = ExpressionMenuGroupChecks.CheckMenu(root);
        var happy = Reference<Slot>(table, "L0R4");
        var happyButton = buttons.Single(b => b.PressedData.Reference.Target == happy);
        happyButton.Pressed(null, default); await Frames(12);
        Check(ContextMenuSelected(root) && Reference<Slot>(root, "State.CurrentExpression") == happy,
            "the unworn menu selects and holds a pose");
        ExpressionGraphChecks.CheckMenuColors(root);
        Near(face.GetBlendShapeWeight("Smile"), 0.3f, "unworn menu applies the smile");
        Near(face.GetBlendShapeWeight("Blink"), 0.3f, "unworn menu applies the tracked eyelids");
        happyButton.Pressed(null, default); await Frames(12);
        Check(!ContextMenuSelected(root) && Reference<Slot>(root, "State.CurrentExpression") == null,
            "pressing the same unworn menu button releases the pose");
        ExpressionGraphChecks.CheckMenuColors(root);
        Near(face.GetBlendShapeWeight("Smile"), 0, "unworn menu restores the smile baseline");
        Near(face.GetBlendShapeWeight("Blink"), 0, "unworn menu restores live eyelids");
        EquipAvatar(avatar); await Frames(30);
        Check(table.Children.Count == 64 && table.FindChild("L7R7") != null && table.FindChild("L8R8") == null,
            "VRM exports exactly 0..7 on each hand");
        Check(clips.Children.Any(c => c.Name == "blinkLeft"), "a custom tracking namesake remains selectable after export");
        Check(clips.Children.Count == (version == 0 ? sparse ? 5 : 9 : sparse ? 6 : 8), "only resolved emotional/custom clips, without neutral or tracking presets");
        var customSurprised = clips.Children.SingleOrDefault(c => c.Name == "Surprised");
        if (customSurprised != null)
        {
            var surpriseSprite = customSurprised.GetComponent<ContextMenuItemSource>().Sprite.Target;
            Check((surpriseSprite != null) == (version == 0), "custom Surprised gets an icon only for VRM0 compatibility");
            var surpriseButton = root.FindChild("Inputs").FindChild("ContextMenu").FindChild("Select expression")
                .GetComponentsInChildren<ContextMenuItemSource>().Single(c => c.Label.Value == "Surprised");
            Check(surpriseButton.Sprite.Target == surpriseSprite, "visible Surprised button retains the clip icon after reload");
        }
        void Gesture(string hand, int value) => ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api,
            hand == "Left" ? ExpressionSystemSetup.SetGestureLeftTag : ExpressionSystemSetup.SetGestureRightTag, true, value);
        for (int left = 0; left < 8; left++)
        for (int right = 0; right < 8; right++)
        {
            // Independent oracle from XWear's Point/Peace/RockNRoll/Gun/Thumbs up states.
            int PresetFor(int gesture) => gesture switch { 3 => 3, 4 => 1, 5 => 2, 6 => 5, 7 => 4, _ => 0 };
            bool Available(int preset) => preset > 0 && !(sparse && preset is 3 or 5);
            int selected = Available(PresetFor(right)) ? PresetFor(right) : Available(PresetFor(left)) ? PresetFor(left) : 0;
            bool assigned = selected > 0;
            var target = Reference<Slot>(table, $"L{left}R{right}");
            Check(assigned ? target != null : target == null, $"VRM mapping availability {left},{right}");
            if (assigned)
                Check(target.Name == (version == 0 && selected == 5 ? "Surprised" :
                    source.Expressions.Single(e => !e.IsCustom && e.Preset == Presets[selected]).Name),
                    "normalized preset, independent of display name and source order");
            Gesture("Left", left); Gesture("Right", right); await Frames(12);
            Check(Reference<Slot>(root, "State.CurrentExpression") == target, "VRM gesture selects table target");
            for (int shape = 0; shape < Shapes.Length; shape++)
            {
                float expected = shape == 0 ? 0.45f : assigned && shape == selected ? 0.2f + selected * 0.1f :
                    assigned && selected == 1 && shape == 6 ? 0.3f : 0;
                Near(face.GetBlendShapeWeight(Shapes[shape]), expected, $"VRM pair {left},{right}: {Shapes[shape]}");
            }
            if (version == 1)
                Near(second.GetBlendShapeWeight("Smile"), selected == 1 ? .8f : 0f, "shared-mesh expression has independent outputs");
        }
        Gesture("Left", 0); Gesture("Right", 4); await Frames(12);
        var eyes = avatar.GetComponent<EyeManager>();
        eyes.LeftEyeCloseOverride.Value = 0.8f; await Frames(6);
        Near(face.GetBlendShapeWeight("Blink"), 0.8f, "native blink composes with the VRM happy preset");
        eyes.LeftEyeCloseOverride.Value = 0; await Frames(6);
        Near(face.GetBlendShapeWeight("Blink"), 0.3f, "blink reopening preserves the VRM happy eyelid pose");
        ExpressionGraphChecks.CheckMenuColors(root);
        foreach (var button in buttons)
        {
            var target = button.Slot.GetComponent<BooleanReferenceDriver<Slot>>().FalseTarget.Target;
            button.Pressed(null, default); await Frames(12);
            Check(ContextMenuSelected(root) && Reference<Slot>(root, "State.CurrentExpression") == target, "VRM menu selects every clip");
            ExpressionGraphChecks.CheckMenuColors(root);
            Gesture("Left", 7); Gesture("Right", 7);
            Check(Reference<Slot>(root, "State.CurrentExpression") == target, "menu hold rejects VRM gesture overwrite");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulse(api, ExpressionSystemSetup.ResetTag, true);
        }
        await Frames(12);
        Near(face.GetBlendShapeWeight("Rest"), 0.45f, "reset uses both-hands neutral instead of the original mesh weight");
        Check(Reference<Slot>(root, "State.CurrentExpression") == null && !ContextMenuSelected(root), "VRM reset clears menu and expression");
        ExpressionGraphChecks.CheckMenuColors(root);
        var custom = clips.Children.Single(c => c.ExpressionVariables<DynamicValueVariable<float>>().Any(v => Math.Abs(v.Value.Value - 0.9f) < 0.0001f));
        Check(table.WriteDynamicVariable("ExpressionSystem/GestureTable.L1R1", custom) == DynamicVariableWriteResult.Success,
            "unassigned L1R1 can be assigned to a custom expression");
        Gesture("Left", 1); Gesture("Right", 1); await Frames(12);
        Check(Reference<Slot>(root, "State.CurrentExpression") == custom, "edited pair selects custom expression");
        Near(face.GetBlendShapeWeight("Custom"), 0.9f, "edited pair writes custom shape");
        Check(table.WriteDynamicVariable<Slot>("ExpressionSystem/GestureTable.L1R1", null) == DynamicVariableWriteResult.Success,
            "restore default spare cell");
        ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulse(api, ExpressionSystemSetup.ResetTag, true);
        await Frames(12);
    }

    // Exercise the real parser for VRM0 percentage weights/aliases and VRM1 node binds.
    private static AvatarModel Fixture(string path, int version, bool sparse)
    {
        var preset = new Dictionary<string, object>();
        var custom = new Dictionary<string, object>();
        var groups = new List<object>();
        void Add(string key, string v0Key, int index, float weight, bool isCustom = false)
        {
            var binds = new[] { new { node = version == 1 && key == "aa" ? 1 : 0, index, weight } }.ToList();
            if (key == "happy") binds.Add(new { node = 0, index = 6, weight = 0.3f });
            if (version == 1 && key == "happy") binds.Add(new { node = 1, index, weight = .8f });
            (isCustom ? custom : preset).Add(key, new { morphTargetBinds = binds });
            groups.Add(new { name = isCustom ? key : "Display " + v0Key, presetName = isCustom ? "unknown" : v0Key,
                binds = binds.Select(b => new { mesh = 0, b.index, weight = b.weight * 100 }).ToArray() });
        }
        // Put a custom namesake before standard groups to catch name-based assignment.
        Add("sad", "unknown", 7, 0.9f, isCustom: true);
        Add("blinkLeft", "unknown", 7, 0.65f, isCustom: true);
        // Exercise grouped selection at nine clips while the full VRM1 menu stays flat at eight.
        if (version == 0 && !sparse)
        {
            Add("Grin", "unknown", 1, 0.8f, isCustom: true);
            Add("Frown", "unknown", 3, 0.6f, isCustom: true);
        }
        if (version != 0 || !sparse) Add("Surprised", "unknown", 5, 0.7f, isCustom: true);
        string[] v0 = { "neutral", "joy", "angry", "sorrow", "fun", "unknown" };
        for (int i = 5; i >= 0; i--)
        {
            if (version == 0 && i == 5 || sparse && i == 3) continue;
            Add(Presets[i], v0[i], sparse && i == 5 ? 999 : i, i == 0 ? 0.45f : 0.2f + i * 0.1f);
        }
        Add("aa", "a", 8, 1); Add("blink", "blink", 8, 1); Add("lookUp", "lookup", 8, 1);
        if (version == 1) Add("ih", "i", 8, 1);
        var extension = version == 0 ? (object)new { blendShapeMaster = new { blendShapeGroups = groups } } :
            new { expressions = new { preset, custom } };
        var json = JsonSerializer.Serialize(new {
            asset = new { version = "2.0" }, nodes = (version == 1 ? new[] { "Face", "SecondFace" } : new[] { "Face" })
                .Select(name => new { name, mesh = 0 }),
            meshes = new[] { new { extras = new { targetNames = Shapes } } },
            extensions = new Dictionary<string, object> { [version == 0 ? "VRM" : "VRMC_vrm"] = extension }
        });
        return WriteFixture(path, json);
    }

    private static AvatarModel WriteFixture(string path, string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) / 4 * 4));
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(0x46546C67u); writer.Write(2u); writer.Write((uint)(20 + bytes.Length));
            writer.Write((uint)bytes.Length); writer.Write(0x4E4F534Au); writer.Write(bytes);
        }
        return VrmParser.Parse(path);
    }

    private static async Task CheckUnnamedMorphs(Slot parent, string artifacts)
    {
        var vrm = WriteFixture(Path.Combine(artifacts, "unnamed-shapes.vrm"), """
            {"nodes":[{"name":"Mesh","mesh":0}],"meshes":[
              {"primitives":[{"targets":[{},{},{}]}]},
              {"primitives":[{"targets":[{},{},{},{}],"extras":{"targetNames":["","morph_0"]}},{"targets":[{},{},{}]}]}
            ],"extensions":{"VRM":{"blendShapeMaster":{"blendShapeGroups":[
              {"name":"Smile","presetName":"joy","binds":[{"mesh":0,"index":1,"weight":100}]},
              {"name":"A","presetName":"a","binds":[{"mesh":0,"index":0,"weight":100}]}
            ]}}}}
            """);
        Check(vrm.MeshTargetNames[1].SequenceEqual(new[] { "morph_0", "morph_0_", "morph_2" }),
            "partial primitive names are filled and disambiguated within the merged target count");
        var root = parent.AddSlot("Unnamed VRM morphs");
        try
        {
            var mesh = new MeshX();
            mesh.AddVertex(new float3(0, 0, 0));
            mesh.AddVertex(new float3(1, 0, 0));
            mesh.AddVertex(new float3(0, 1, 0));
            mesh.AddSubmesh<TriangleSubmesh>().AddTriangle(0, 1, 2);
            // ModelImporter removed the empty first channel.
            foreach (string name in new[] { "morph_1", "morph_2" })
                mesh.AddDenseBlendShape(name).AddFrame(1).SetPositionDelta(0, new float3(0, 0, .1f));
            var provider = root.AddSlot("Assets").AddSlot("Meshes").AddSlot("Mesh").AttachComponent<StaticMesh>();
            provider.URL.Value = await root.Engine.LocalDB.SaveAssetAsync(mesh);
            await default(ToWorld);
            var other = root.AddSlot("Mesh").AttachComponent<SkinnedMeshRenderer>();
            other.Mesh.Target = provider;
            var face = root.AddSlot("Mesh").AttachComponent<SkinnedMeshRenderer>();
            face.Mesh.Target = provider;
            for (int i = 0; i < 7200 && (face.BlendShapeWeights.Count != 2 || other.BlendShapeWeights.Count != 2); i++)
                await default(NextUpdate);
            Check(face.BlendShapeWeights.Count == 2 && other.BlendShapeWeights.Count == 2, "both imported renderer weights are ready");
            Check(await VrchatBlendShapeRepair.ApplyVrm(root, vrm) == 0, "two same-named renderers stay ambiguous");
            other.Slot.Name = "Other";
            var vowel = vrm.Expressions.Single(e => e.Preset == "aa").Binds.Single();
            Check(new BlendshapeResolver(root, vrm).Resolve(vowel) == null, "missing named channel cannot drive a shifted index");
            Check(await VrchatBlendShapeRepair.ApplyVrm(root, vrm) == 1, "restore the empty morph despite a same-named asset slot");
            for (int i = 0; i < 7200 && face.MeshBlendshapeCount != 3; i++) await default(NextUpdate);
            Check(face.Mesh.Asset.Data.BlendShapes.Select(s => s.Name).SequenceEqual(new[] { "morph_0", "morph_1", "morph_2" }),
                "restored unnamed morphs retain source order");
            var resolver = new BlendshapeResolver(root, vrm);
            Check(resolver.Resolve(new VrmExpressionBind { MeshIndex = 1, MorphIndex = 0 }) == null,
                "an uninstantiated mesh must not drive its namesake shape on another mesh");
            Check(resolver.Resolve(vowel) == face.GetBlendShape("morph_0"), "vowel drives the restored first channel");
            Check(resolver.Resolve(vrm.Expressions.Single(e => e.Preset == "happy").Binds.Single()) == face.GetBlendShape("morph_1"),
                "second morph drives the authored renderer even when another mesh has the same channel");
        }
        finally { root.Destroy(); }
    }

    private static async Task Frames(int count) { for (int i = 0; i < count; i++) await default(NextUpdate); }
    private static void Near(float actual, float expected, string message) => Check(Math.Abs(actual - expected) < 0.005f, $"{message}: {actual} ~= {expected}");
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
