using Elements.Core;
using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.ProtoFlux;
using FrooxEngine.Store;
using Renderite.Shared;
using SkyFrost.Base;
using VrmToResonitePackage;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

internal static class GeneratedAvatarChecks
{
    public static async Task Run(Slot parent, string artifacts)
    {
        await CheckBothViewHands(parent);
        var settingsOnly = parent.AddSlot("Settings only");
        try
        {
            var authored = settingsOnly.AddSlot("<color=#00ffff>Avatar Settings</color>");
            authored.Tag = "User settings";
            var settings = AvatarSetup.EnsureAvatarSettingsRoot(settingsOnly);
            settings.Name = "Renamed settings";
            Check(settings != authored && authored.Tag == "User settings" && string.IsNullOrEmpty(settings.Tag) &&
                AvatarSetup.EnsureAvatarSettingsRoot(settingsOnly) == settings, "settings survive renaming alongside an authored namesake");
            settings.AddSlot("Eye Swing");
            await Frames(30);
            var space = settingsOnly.GetComponents<DynamicVariableSpace>().Single();
            Check(space.SpaceName.Value == "Avatar" && space.TryReadValue<Slot>("Settings", out var target) &&
                target == settings, "Avatar/Settings points to the renamed settings folder");
            Converter.SaveAvatar(settingsOnly);
            Converter.SaveAvatar(settingsOnly);
            var tag = settingsOnly.GetComponentsInChildren<AI_GeneratedContent>().Single();
            Check(tag.Slot == settingsOnly && tag.TagScope.Value == AI_GeneratedContent.Scope.ChildHierarchy &&
                tag.Source.Value == "ResoPon: AI-designed avatar hierarchy", "saving twice keeps a single root disclosure");
            var detail = tag.UsageDetails.Single();
            Check(detail.SceneUsage.HighestUsageLevel.Value == AI_UsageLevel.Generation &&
                detail.CodeUsage.HighestUsageLevel.Value == AI_UsageLevel.None &&
                !detail.Description.Value.Contains("ProtoFlux"), "settings alone disclose only the added hierarchy");
        }
        finally { settingsOnly.Destroy(); }

        var generic = parent.AddSlot("Existing general disclosure");
        try
        {
            var existing = generic.AttachComponent<AI_GeneratedContent>();
            existing.Source.Value = "Original source";
            AvatarSetup.EnsureAvatarRootIdentification(generic);
            Converter.SaveAvatar(generic);
            var tag = generic.GetComponentsInChildren<AI_GeneratedContent>().Single();
            Check(tag.Source.Value == "Original source" && tag.UsageDetails.Count == 0,
                "adding details would hide the original general disclosure");
        }
        finally { generic.Destroy(); }

        await CheckVisemeDisclosure(parent, shared: false);
        await CheckVisemeDisclosure(parent, shared: true);

        foreach (var (source, expectedSwing) in new[]
            { (ModelSource.Vrm0, 4f), (ModelSource.Vrm1, 4f), (ModelSource.VrchatFbx, 10f) })
            await RunCase(parent, artifacts, source, expectedSwing);
    }

    private static async Task CheckVisemeDisclosure(Slot parent, bool shared)
    {
        var avatar = parent.AddSlot("Visemes without expressions");
        try
        {
            var face = await ExpressionMeshDriverChecks.Mesh(avatar, ["A", "I", "O"]);
            var source = new VrchatAvatar();
            source.Visemes.Add(new VrchatViseme { MeshGameObjectPath = "Face", ResonitePreset = "sil", BlendShapeName = "A" });
            source.Visemes.Add(new VrchatViseme { MeshGameObjectPath = "Face", ResonitePreset = "aa", BlendShapeName = "A" });
            source.Visemes.Add(new VrchatViseme { MeshGameObjectPath = "Face", ResonitePreset = "ih", BlendShapeName = shared ? "A" : "I" });
            source.Visemes.Add(new VrchatViseme { MeshGameObjectPath = "Face", ResonitePreset = "oh", BlendShapeName = "O" });
            var model = VrchatModelAdapter.ToAvatarModel(source);
            AvatarSetup.SetupVisemesFromVrm(avatar, model, new BlendshapeResolver(avatar, model));
            await Frames(30);
            Check(face.GetBlendShape("A").IsDriven && face.GetBlendShape("I").IsDriven == !shared &&
                face.GetBlendShape("O").IsDriven, "the phonemes drive the expected mouth shapes");
            Check(!avatar.GetComponentsInChildren<ProtoFluxNode>().Any(), "native visemes need no ProtoFlux");
            var direct = face.Slot.GetComponent<DirectVisemeDriver>();
            var dynamicDriver = face.Slot.GetComponent<DynamicVisemeDriver>();
            if (shared)
            {
                Check(direct == null && dynamicDriver?.Source.Target != null && dynamicDriver.Drivers.Count == 2,
                    "a single dynamic driver handles both shared and unique targets on the mesh");
                var a = dynamicDriver.Drivers.Single(d => d.Target.Target == face.GetBlendShape("A"));
                var o = dynamicDriver.Drivers.Single(d => d.Target.Target == face.GetBlendShape("O"));
                Check(a.Sources.Select(s => s.Viseme.Value).SequenceEqual([Viseme.aa, Viseme.ih]) &&
                    a.Sources.All(s => s.Influence.Value == 1f) && o.Sources.Single().Viseme.Value == Viseme.oh,
                    "shared vowel inputs have full influence and exclude aliased silence");
            }
            else
                Check(dynamicDriver == null && direct?.Source.Target != null && direct.Silence.Target == null,
                    "removing aliased silence leaves a direct driver for unique mouth shapes");
            AvatarSetup.EnsureAvatarRootIdentification(avatar);
            Converter.SaveAvatar(avatar);
            var tag = avatar.GetComponentsInChildren<AI_GeneratedContent>().Single();
            var detail = tag.UsageDetails.Single();
            Check(tag.Slot == avatar && tag.TagScope.Value == AI_GeneratedContent.Scope.ChildHierarchy &&
                detail.CodeUsage.HighestUsageLevel.Value == AI_UsageLevel.Modifications &&
                !tag.Source.Value.Contains("AI-generated ProtoFlux") &&
                !detail.Description.Value.Contains("viseme mixing") && !detail.Description.Value.Contains("口形合成"),
                $"native visemes add no generated code disclosure (shared={shared})");
        }
        finally { avatar.Destroy(); }
    }

    private static void CheckThrowsMissingSystem(Slot avatar)
    {
        try { avatar.AvatarSystem(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("An authored folder cannot replace Avatar/Systems");
    }

    private static async Task RunCase(Slot parent, string artifacts, ModelSource source, float expectedSwing)
    {
        var avatar = parent.AddSlot("Generated avatar helpers");
        Slot restored = null;
        try
        {
            Check(!typeof(AvatarSetup).Assembly.GetManifestResourceNames().Any(n => n.EndsWith(".resonitepackage")),
                "converter embeds no avatar helper packages");
            const string systemName = "<color=#00ffff>Avatar System</color>";
            var authored = avatar.AddSlot(systemName);
            authored.AddSlot("Expressions");
            authored.AddSlot("Avatar Loading Display");
            CheckThrowsMissingSystem(avatar);
            Converter.SaveAvatar(avatar);
            Check(avatar.GetComponentsInChildren<AI_GeneratedContent>().Count == 0,
                "authored objects with matching names do not imply AI usage");
            var authoredDv = avatar.AddSlot("<color=#00ffff>DV</color>");
            authoredDv.AddSlot("Authored");
            if (source != ModelSource.VrchatFbx)
                VrmMetadataSetup.Apply(avatar, new AvatarModel { MetaJson = "{\"test\":true}" });
            var settings = AvatarSetup.EnsureAvatarSettingsRoot(avatar);
            settings.Name = "Custom Settings";
            AvatarSetup.EnsureAvatarRootIdentification(avatar);
            AvatarSetup.EnsureAvatarRootIdentification(avatar);
            var system = avatar.AvatarSystem();
            Check(system != authored && system.Name == systemName && authored.ChildrenCount == 2,
                "generated system has its own folder alongside a same-named authored object");
            Check(system.Children.Count(s => s.Name == "Avatar Root Identification") == 1, "identification is idempotent");
            AvatarSetup.SetupEyeSwing(avatar, avatar.AddSlot("Eye Manager").AttachComponent<EyeRotationDriver>(), source);
            var rig = avatar.AttachComponent<BipedRig>();
            foreach (BodyNode bone in new[] { BodyNode.Hips, BodyNode.Spine, BodyNode.Head,
                BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.LeftHand,
                BodyNode.RightUpperArm, BodyNode.RightLowerArm, BodyNode.RightHand,
                BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot,
                BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, BodyNode.RightFoot })
                rig[bone] = avatar.AddSlot(bone.ToString());
            foreach (BodyNode node in new[] { BodyNode.LeftHand, BodyNode.RightHand })
            {
                var hand = rig[node];
                var box = hand.AddSlot("Collider").AttachComponent<BoxCollider>();
                box.Size.Value = new float3(.04f, .08f, .226f);
                box.Offset.Value = new float3(0, 0, .113f);
                var tool = hand.AddSlot("Tool Anchor");
                tool.LocalPosition = new float3(0, 0, .078f);
                tool.AttachComponent<AvatarToolAnchor>().AnchorPoint.Value = AvatarToolAnchor.Point.Tool;
                AvatarSetup.SetupHandColliderRaycasts(hand);
                AvatarSetup.SetupHandColliderRaycasts(hand);
                Check(box.Slot.GetComponents<DynamicValueVariableDriver<bool>>().Count() == 1,
                    "hand raycast setup does not duplicate drivers");
            }
            avatar.AddSlot("Unrelated Collider").AttachComponent<BoxCollider>();
            rig[BodyNode.Head].GlobalPosition = new float3(0, 1.6f, 0);
            var head = avatar.AddSlot("Head pose");
            head.LocalPosition = new float3(0, 1.6f, 0);
            head.AttachComponent<AvatarPoseNode>().Node.Value = BodyNode.Head;
            var meshSlot = avatar.AddSlot("Body mesh");
            var renderer = meshSlot.AttachComponent<MeshRenderer>();
            var pendingMesh = meshSlot.AttachComponent<StaticMesh>();
            renderer.Mesh.Target = pendingMesh;
            await MeshLoadingSetup.Apply(avatar);
            await Frames(60);
            var standIn = avatar.AvatarSystem()
                .FindChild("Avatar Loading Display").FindChild("LoadingStandin");
            Check(!renderer.Enabled && standIn.ActiveSelf, "pending mesh shows stand-in and hides avatar renderer");
            var loadCheck = avatar.AvatarSystem().FindChild("Mesh loaded check");
            Check(loadCheck?.GetComponent<MeshRendererLoadStatus>()?.Renderers.Count == 1,
                "stand-in renderer is excluded from the mesh loading gate");
            CheckLayout(avatar, source);
            var standard = avatar.GetComponents<DynamicVariableSpace>().Single(s => s.SpaceName.Value == "Avatar");
            Check(standard.TryReadValue<bool>("MeshNotLoaded", out var loading) && !loading,
                "MeshNotLoaded publishes false while loading");
            if (source == ModelSource.Vrm1) RemoveCompatibility(avatar);
            await Verify(avatar, standIn, parent, expectedSwing);
            renderer.Mesh.Target = meshSlot.AttachComponent<QuadMesh>();
            pendingMesh.Destroy();
            for (int i = 0; i < 1200 && !renderer.Enabled; i++) await default(NextUpdate);
            Check(renderer.Enabled && !standIn.ActiveSelf, "loaded mesh hides stand-in and enables avatar renderer");
            Check(!standard.TryReadValue<bool>("MeshNotLoaded", out _), "loading flag clears on completion");

            // Save while dequipped: no synthetic wearer references should escape into the package.
            var graph = Converter.SaveAvatar(avatar);
            var record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(avatar.Name, avatar.World.LocalUser.MachineID, null);
            string package = Path.Combine(artifacts, $"GeneratedAvatar-{source}.resonitepackage");
            var engine = avatar.Engine;
            await default(ToBackground);
            using (var stream = File.Create(package))
                await PackageCreator.BuildPackage(engine, record, graph, stream, includeVariants: false);
            await default(ToWorld);
            Check(PackageInspector.Inspect(package, verbose: false) == 0, "generated helper package inspection succeeds");
            restored = parent.AddSlot("Restored generated avatar");
            await PackageImporter.ImportPackage(package, restored);
            await default(ToWorld);
            await Frames(120);
            var tag = restored.GetComponentsInChildren<AI_GeneratedContent>().Single();
            var detail = tag.UsageDetails.Single();
            Check(tag.Slot == restored && tag.TagScope.Value == AI_GeneratedContent.Scope.ChildHierarchy &&
                tag.Source.Value == "ResoPon: AI-designed avatar hierarchy, AI-edited ProtoFlux" &&
                detail.SceneUsage.HighestUsageLevel.Value == AI_UsageLevel.Generation &&
                detail.CodeUsage.HighestUsageLevel.Value == AI_UsageLevel.Modifications &&
                detail.TextUsage.HighestUsageLevel.Value == AI_UsageLevel.None &&
                detail.ImageUsage.HighestUsageLevel.Value == AI_UsageLevel.None,
                "helpers alone disclose partial edits to human-authored code and the generated hierarchy");
            Check(detail.Description.Value.Contains("AI modified parts of the wearer detection ProtoFlux.") &&
                detail.Description.Value.Contains("AI modified parts of the loading display ProtoFlux.") &&
                detail.Description.Value.Contains("装着者判定") && detail.Description.Value.Contains("読み込み表示") &&
                !detail.Description.Value.Contains("表情制御"),
                "helper descriptions cover both modified graphs without claiming expression generation");
            var restoredSpace = restored.GetComponents<DynamicVariableSpace>().Single(s => s.SpaceName.Value == "Avatar");
            Check(restoredSpace.TryReadValue<Slot>("Settings", out var savedSettings) &&
                savedSettings?.Parent == restored && savedSettings == restored.FindChild("Custom Settings") &&
                restoredSpace.TryReadValue<Slot>("Systems", out var savedSystem) && savedSystem?.Parent == restored &&
                savedSystem.FindChild("Avatar Root Identification") != null, "saved Avatar folder references resolve");
            var restoredStandIn = restored.AvatarSystem()
                .FindChild("Avatar Loading Display").FindChild("LoadingStandin");
            // Exercise the hidden thumbnail graph as if a fresh client was still loading meshes.
            var activeDriver = restoredStandIn.ActiveSelf_Field.ActiveLink as ISyncRef;
            if (activeDriver != null) activeDriver.Target = null;
            restoredStandIn.ActiveSelf = true;
            await Frames(30);
            if (source != ModelSource.Vrm1)
            {
                CheckLayout(restored, source);
                RemoveCompatibility(restored);
                await Frames(20);
            }
            await Verify(restored, restoredStandIn, parent, expectedSwing);
        }
        finally { restored?.Destroy(); avatar.Destroy(); }
    }

    private static Slot Dv(Slot avatar) => avatar.GetComponentsInChildren<DynamicReferenceVariable<Slot>>()
        .Single(v => v.VariableName.Value == "Avatar/Systems").Slot.Parent.Parent;

    private static DynamicVariableSpace Legacy(Slot avatar) =>
        avatar.GetComponents<DynamicVariableSpace>().Single(s => s.SpaceName.Value == "modular_avatar");

    private static void CheckLayout(Slot avatar, ModelSource source)
    {
        var dv = Dv(avatar);
        Check(string.IsNullOrEmpty(dv.Tag) && string.IsNullOrEmpty(avatar.AvatarSystem().Tag) &&
            dv.Name == "<color=#00ffff>DV</color>" &&
            avatar.Children.Single(s => s.Name == dv.Name && s != dv).FindChild("Authored") != null,
            "generated DV folder does not absorb an authored namesake");
        var paths = new List<string> { "Avatar/Root", "Avatar/Systems", "Avatar/Settings",
            "Avatar/HasUser", "Avatar/HasLocalUser", "Avatar/EyeSwing",
            "Avatar/Proxy.Head", "Avatar/HumanBonePose.head", "Avatar/MeshNotLoaded",
            "modular_avatar/AvatarRoot", "modular_avatar/EyeSwing" };
        if (source != ModelSource.VrchatFbx) paths.Add("vrm/meta");
        var spaces = avatar.GetComponents<DynamicVariableSpace>().ToDictionary(s => s.SpaceName.Value);
        Check(spaces.Values.All(s => s.OnlyDirectBinding.Value) && spaces.Count == dv.ChildrenCount &&
            dv.Children.Sum(s => s.ChildrenCount) == paths.Count, "each root space and variable has a folder");
        foreach (var path in paths)
        {
            var parts = path.Split('/');
            var slot = dv.Children.Single(s => s.Name == parts[0]).Children.Single(s => s.Name == parts[1]);
            Check(spaces.ContainsKey(parts[0]) && slot.GetComponents<Component>().OfType<IDynamicVariable>()
                .Any(v => v.VariableName == path || (parts[1] == "MeshNotLoaded" && string.IsNullOrEmpty(v.VariableName))),
                "variable in its own slot: " + path);
        }
        var standard = spaces["Avatar"];
        Check(standard.TryReadValue<Slot>("Root", out var avatarRoot) && avatarRoot == avatar &&
            standard.TryReadValue<Slot>("Proxy.Head", out var proxy) && proxy == avatar.FindChild("Head pose") &&
            standard.TryReadValue<float4x4>("HumanBonePose.head", out _), "root and loading references resolve");
        var legacy = spaces["modular_avatar"];
        var rootVariable = dv.FindChild("Avatar").FindChild("Root").GetComponent<DynamicReferenceVariable<Slot>>();
        var alias = dv.FindChild("modular_avatar").FindChild("AvatarRoot").GetComponents<DynamicReference<Slot>>().Single();
        Check(alias.TargetReference.Target == rootVariable.Reference &&
            legacy.TryReadValue<Slot>("AvatarRoot", out var root) && root == avatar, "legacy AvatarRoot shares Avatar/Root");
        Check(legacy.TryReadValue<float>("EyeSwing", out var swing) &&
            swing == avatar.GetComponentInChildren<EyeRotationDriver>().MaxSwing.Value, "legacy eye swing resolves");
        if (source != ModelSource.VrchatFbx)
            Check(spaces["vrm"].TryReadValue<string>("meta", out var meta) && meta == "{\"test\":true}",
                "VRM metadata remains published");
    }

    private static void RemoveCompatibility(Slot avatar)
    {
        foreach (var slot in Dv(avatar).Children.Where(s => s.Name != "Avatar").ToArray()) slot.Destroy();
    }

    private static async Task VerifyEyeSwing(Slot avatar, float expectedSwing)
    {
        var rotation = avatar.GetComponentInChildren<EyeRotationDriver>();
        var variable = avatar.GetComponentsInChildren<DynamicValueVariable<float>>()
            .Single(v => v.VariableName.Value == "Avatar/EyeSwing");
        Check(variable.Slot == Dv(avatar).FindChild("Avatar").FindChild("EyeSwing"), "eye setting in DV/Avatar");
        var binding = variable.Slot.GetComponent<DynamicField<float>>();
        Check(binding?.TargetField.Target == rotation.MaxSwing &&
            binding.VariableName.Value == "Avatar/EyeSwing" && !binding.OverrideOnLink.Value &&
            rotation.Slot.GetComponent<DynamicValueVariableDriver<float>>() == null,
            "eye swing uses DynamicField instead of a value driver after reload");
        Check(variable.Value.Value == expectedSwing && rotation.MaxSwing.Value == expectedSwing,
            $"eye swing defaults to {expectedSwing} after reload");
        variable.Value.Value = 6f;
        await Frames(20);
        Check(rotation.MaxSwing.Value == 6f, "editing EyeSwing changes the rotation limit");
        if (Dv(avatar).FindChild("modular_avatar") != null)
        {
            var legacy = Legacy(avatar);
            Check(legacy.TryReadValue<float>("EyeSwing", out var swing) && swing == 6f, "legacy eye swing follows edits");
            Check(legacy.TryWriteValue("EyeSwing", 9f) == DynamicVariableWriteResult.Success, "legacy eye swing accepts edits");
            await Frames(20);
            Check(rotation.MaxSwing.Value == 9f && variable.Value.Value == 9f, "legacy edits reach the avatar");
        }
        rotation.MaxSwing.Value = 8f;
        await Frames(20);
        Check(variable.Value.Value == 8f, "editing MaxSwing updates the EyeSwing setting");
        variable.Value.Value = expectedSwing;
        await Frames(20);
    }

    private static async Task Verify(Slot avatar, Slot standIn, Slot parent, float expectedSwing)
    {
        await VerifyEyeSwing(avatar, expectedSwing);
        Check(avatar.GetComponentsInChildren<ProtoFluxNode>().All(n => n.Group?.IsValid == true), "generated Flux groups are valid");
        var visual = standIn.FindChild("Visual");
        var head = avatar.FindChild("Head pose");
        var virtualParent = standIn.GetComponent<VirtualParent>();
        Check(virtualParent.OverrideParent.Target == head && virtualParent.VirtualChild == standIn,
            "thumbnail follows Proxy.Head");
        Check(Math.Abs(visual.LocalScale.x - 0.4f) < 0.001f, "thumbnail size is one quarter of saved head height");
        var transform = visual.GetComponent<RenderTransformOverride>();
        var renderer = visual.GetComponent<MeshRenderer>();
        var material = (UnlitMaterial)renderer.Materials[0];
        Check(renderer.Mesh.Target is QuadMesh && material.BlendMode.Value == BlendMode.Alpha &&
            material.Sidedness.Value == Sidedness.Double, "thumbnail retains its quad and transparent double-sided material");
        var texture = standIn.FindChild("UserIconTex").GetComponent<StaticTexture2D>();
        var fallback = standIn.GetComponentsInChildren<FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes.ValueObjectInput<Uri>>().Single();
        Check((fallback.Value.Value?.Scheme is "local" or "resdb") && texture.URL.Value == fallback.Value.Value,
            "offline profile uses an imported fallback texture");
        var assigner = avatar.AvatarSystem().FindChild("Avatar Root Identification").GetComponent<AvatarUserReferenceAssigner>();
        Check(assigner.References.Count == 1, "one wearer reference is assigned by avatar equip events");
        assigner.OnDequip(null); await Frames(20);
        Check(!Value(avatar, "HasUser") && !Value(avatar, "HasLocalUser") && transform.ScaleOverride.Value == null,
            "unassigned avatar stays unworn even beneath UserRoot");
        CheckHandRaycasts(avatar, false);
        var equipSlot = avatar.AttachComponent<AvatarObjectSlot>();
        assigner.OnEquip(equipSlot); await Frames(30);
        Check(Value(avatar, "HasUser") && Value(avatar, "HasLocalUser") && transform.ScaleOverride.Value == float3.Zero,
            "local equip publishes worn flags and hides thumbnail only in UserView");
        CheckHandRaycasts(avatar, true);
        var handDrivers = avatar.GetComponent<BipedRig>()[BodyNode.LeftHand]
            .GetComponentsInChildren<DynamicValueVariableDriver<bool>>().ToArray();
        foreach (var driver in handDrivers) driver.VariableName.Value = "Avatar/MissingWornFlag";
        await Frames(20);
        Check(!avatar.GetComponent<BipedRig>()[BodyNode.LeftHand].GetComponentInChildren<BoxCollider>().IgnoreRaycasts.Value,
            "unresolved wear flag restores hand raycasts");
        foreach (var driver in handDrivers) driver.VariableName.Value = "Avatar/HasLocalUser";
        await Frames(20);
        CheckHandRaycasts(avatar, true);
        Check(transform.Context.Value == RenderingContext.UserView, "mirror and third-person rendering remain visible");
        avatar.SetParent(avatar.World.RootSlot, false); await Frames(30);
        Check(!Value(avatar, "HasUser") && !Value(avatar, "HasLocalUser"),
            "stale assigned user does not mark a detached avatar as worn");
        CheckHandRaycasts(avatar, false);
        avatar.SetParent(parent, false); await Frames(30);
        Check(Value(avatar, "HasLocalUser"), "reattachment restores wearer detection");
        CheckHandRaycasts(avatar, true);
        assigner.OnDequip(equipSlot); await Frames(30);
        Check(!Value(avatar, "HasUser") && transform.ScaleOverride.Value == null, "dequip clears flags and first-person override");
        CheckHandRaycasts(avatar, false);
        equipSlot.Destroy();
        float3 previousHeadPosition = head.LocalPosition;
        head.LocalPosition += new float3(0.2f, 0.1f, 0);
        await Frames(20);
        Check((standIn.GlobalPosition - head.LocalPointToGlobal(virtualParent.LocalPosition.Value)).Magnitude < 0.001f,
            "thumbnail follows head motion");
        head.LocalPosition = previousHeadPosition;
    }

    private static async Task CheckBothViewHands(Slot parent)
    {
        var avatar = parent.AddSlot("VRM without expressions");
        var model = new AvatarModel { Source = ModelSource.Vrm1, SpecVersionMajor = 1 };
        var nodes = new Dictionary<int, Slot>();
        Slot Bone(Slot owner, string name, float x, float y)
        {
            var bone = owner.AddSlot(name);
            bone.LocalPosition = new float3(x, y, 0);
            model.HumanBones[name] = nodes.Count;
            nodes.Add(nodes.Count, bone);
            model.NodeNames.Add(name);
            model.NodeMeshIndices.Add(-1);
            return bone;
        }

        var hips = Bone(avatar, "hips", 0, 1f);
        var chest = Bone(Bone(hips, "spine", 0, .15f), "chest", 0, .2f);
        Bone(Bone(chest, "neck", 0, .1f), "head", 0, .1f);
        foreach (var (side, sign) in new[] { ("left", -1), ("right", 1) })
        {
            var arm = Bone(chest, side + "UpperArm", sign * .2f, .05f);
            var elbow = Bone(arm, side + "LowerArm", sign * .25f, 0);
            Bone(elbow, side + "Hand", sign * .25f, 0);
            var leg = Bone(hips, side + "UpperLeg", sign * .1f, -.1f);
            var knee = Bone(leg, side + "LowerLeg", 0, -.4f);
            Bone(knee, side + "Foot", 0, -.4f);
        }
        var body = avatar.AddSlot("Body");
        int index = nodes.Count;
        nodes.Add(index, body);
        model.NodeNames.Add(body.Name);
        model.NodeMeshIndices.Add(0);
        model.MeshToNodes[0] = [index];
        model.FirstPersonMeshAnnotations.Add(new VrmFirstPersonMeshAnnotation
            { NodeIndex = index, MeshIndex = 0, Flag = VrmFirstPersonFlag.Both });
        body.AttachComponent<MeshRenderer>().Mesh.Target = body.AttachComponent<QuadMesh>();
        var assets = avatar.AddSlot("Assets");
        AvatarSetup.Build(avatar, assets, model, new AvatarSetupOptions(), null, nodes);
        await AvatarSetup.ApplyFirstPersonAutoAsync(avatar, assets, model, nodes);
        await Frames(30);
        var equip = avatar.AttachComponent<AvatarObjectSlot>();
        foreach (var assigner in avatar.GetComponentsInChildren<AvatarUserReferenceAssigner>())
            assigner.OnEquip(equip);
        await Frames(30);
        var hands = avatar.GetComponentsInChildren<BoxCollider>();
        Check(hands.Count == 2 && hands.All(box => box.IgnoreRaycasts.Value),
            "equipping a VRM with only Both meshes and no expressions disables both hand raycasts");
        Check(Value(avatar, "HasLocalUser"), "Both meshes still publish the local wearer");
        avatar.Destroy();
    }

    private static void CheckHandRaycasts(Slot avatar, bool ignored)
    {
        var rig = avatar.GetComponent<BipedRig>();
        foreach (BodyNode node in new[] { BodyNode.LeftHand, BodyNode.RightHand })
        {
            var hand = rig[node];
            var box = hand.GetComponentInChildren<BoxCollider>();
            var driver = box.Slot.GetComponent<DynamicValueVariableDriver<bool>>();
            Check(driver.VariableName.Value == "Avatar/HasLocalUser" &&
                driver.Target.Target == box.IgnoreRaycasts && !driver.DefaultValue.Value &&
                box.IgnoreRaycasts.Value == ignored, $"{node} raycasts follow local wear state: {ignored}");
            Check(hand.FindChild("Tool Anchor").LocalPosition == new float3(0, 0, .078f) &&
                box.Size.Value == new float3(.04f, .08f, .226f) &&
                box.Offset.Value == new float3(0, 0, .113f), "tool position and hand collider geometry are unchanged");
        }
        Check(!avatar.FindChild("Unrelated Collider").GetComponent<BoxCollider>().IgnoreRaycasts.Value,
            "unrelated colliders retain raycasts");
    }

    private static bool Value(Slot root, string name)
    {
        var space = root.GetComponents<DynamicVariableSpace>().Single(s => s.SpaceName.Value == "Avatar");
        Check(space.TryReadValue<bool>(name, out var value), "worn variable exists: " + name);
        return value;
    }
    private static async Task Frames(int count) { for (int i = 0; i < count; i++) await default(NextUpdate); }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }
}
