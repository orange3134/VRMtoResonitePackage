using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

internal static class SpringBoneChecks
{
    internal static async Task Run(Slot parent)
    {
        var avatar = parent.AddSlot("Spring fixtures");
        Slot Child(Slot slot, string name)
        {
            var child = slot.AddSlot(name);
            child.LocalPosition = new float3(0, .1f, 0);
            return child;
        }
        var root = Child(avatar, "Physics");
        var keep = Child(root, "Dynamic Bone");
        var ignored = Child(root, "Ignored");
        Child(ignored, "Ignored tip");
        var pb = new AvatarModel { Source = ModelSource.VrchatFbx };
        pb.NodeNames.AddRange(["Physics", "Ignored", avatar.Name]);
        // The ignored branch is inside the chain. The avatar itself is above the
        // PhysBone root and must not exclude the root or its other child.
        pb.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, ExcludedRootNodes = { 1, 2 }, IgnoreMultiChild = true });
        pb.SpringChains.Add(new VrmSpringChain { RootNodes = { 1 }, ExcludedRootNodes = { 1 } });
        SpringBoneSetup.Apply(avatar, pb);
        Expect(root, root, keep);
        if (ignored.GetComponentInChildren<DynamicBoneChain>() != null)
            throw new Exception("A PhysBone that ignores its own root must omit the whole chain");

        var skirt = Child(avatar, "Skirt");
        var left = Child(skirt, "Left");
        var tipLeft = Child(left, "Tip left");
        // These authored bones have zero length, so FrooxEngine skips them during setup.
        tipLeft.AddSlot("Coincident end").AddSlot("Coincident tip");
        var right = Child(skirt, "Right");
        var curve = new VrmToResonitePackage.Expressions.ExpressionCurve();
        curve.Keys.Add(new(0f, 0f, 1f, 1f));
        curve.Keys.Add(new(1f, 1f, 1f, 1f));
        var source = new VrchatAvatar();
        var pbSkirt = new VrchatPhysBone { RootBoneName = skirt.Name, IgnoreMultiChild = true, Radius = .02f,
            BuildRadiusCurve = levels => levels == 5 ? curve : throw new Exception("Incorrect authored level count") };
        source.PhysBones.Add(pbSkirt);
        const float radius = 1f / 2048;
        var capsule = new VrchatPhysBoneCollider { AttachBoneName = left.Name, Radius = radius };
        var center = new System.Numerics.Vector3(.03f, 0, 0);
        var direction = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY,
            new System.Numerics.Quaternion(0, 0, .06975647f, .9975641f)); // 8 degrees around Z
        capsule.SetCapsule(center, direction, 4 * radius);
        pbSkirt.Colliders.Add(capsule);
        var physBone = VrchatModelAdapter.ToAvatarModel(source);
        var order = new Dictionary<Slot, IReadOnlyList<Slot>> { [skirt] = new[] { right, left } };
        var attach = SpringBoneSetup.Prepare(avatar, physBone, metersPerUnit: _ => .01f, childOrder: order);
        Child(left, "Generated anchor");
        var pivot = left.AddSlot("Generated pivot");
        tipLeft.SetParent(pivot, true);
        attach();
        var skirtChain = Expect(skirt, right, left, tipLeft);
        if (skirtChain.Damping.Value != 50f || skirtChain.Elasticity.Value != 600f)
            throw new Exception("Incorrect skirt motion");
        var modifiers = skirtChain.Bones.Select(b => b.RadiusModifier.Value).ToArray();
        if (skirtChain.BaseBoneRadius.Value != 2f || !modifiers.SequenceEqual([.25f, .25f, .5f]))
            throw new Exception($"Incorrect PhysBone radii with omitted tips: base {skirtChain.BaseBoneRadius.Value}, modifiers {string.Join(", ", modifiers)}");
        var spheres = skirtChain.StaticColliders.Cast<DynamicBoneSphereCollider>().ToArray();
        float[] offsets = [0f, -radius, 0f, radius];
        if (spheres.Length != offsets.Length)
            throw new Exception($"Expected four spheres for the rotated PhysBone capsule, found {spheres.Length}");
        for (int i = 0; i < spheres.Length; i++)
        {
            var expected = (float3)((center + direction * offsets[i]) / .01f);
            if (spheres[i].Radius.Value != radius / .01f || MathX.Distance(spheres[i].Slot.LocalPosition, expected) > .0001f)
                throw new Exception("Incorrect PhysBone capsule sphere position or radius");
        }

        var decoy = Child(avatar, "Accessory");
        Child(decoy, "Collider");
        var spring = Child(avatar, "Accessory");
        var collider = Child(spring, "Collider");
        var spacer = Child(spring, "Helper");
        var tip = Child(spacer, "Tip");
        Child(tip, "Fixed child");
        var model = new AvatarModel { Source = ModelSource.Vrm1 };
        model.NodeNames.AddRange(["Accessory", "Tip", "Collider"]);
        model.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, JointNodes = { 0, 1 }, ColliderIndices = { 0 } });
        model.SpringColliders.Add(new VrmSpringCollider { NodeIndex = 2, Radius = .01f });
        SpringBoneSetup.Apply(avatar, model, new Dictionary<int, Slot> { [0] = spring, [1] = tip, [2] = collider });
        Expect(spring, spring, tip);
        if (decoy.GetComponentInChildren<DynamicBoneSphereCollider>() != null ||
            collider.GetComponentInChildren<DynamicBoneSphereCollider>() == null)
            throw new Exception("Spring collider attached to the wrong namesake");

        var first = Child(avatar, "Hair A");
        var second = Child(avatar, "Hair B");
        var end = Child(second, "Hair end");
        var legacy = new AvatarModel { Source = ModelSource.Vrm0 };
        legacy.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, ColliderIndices = { 0 } });
        legacy.SpringChains.Add(new VrmSpringChain { RootNodes = { 1 } });
        legacy.SpringColliders.Add(new VrmSpringCollider { NodeIndex = 1, Radius = .01f,
            Offset = new System.Numerics.Vector3(0, .04f, 0) });
        SpringBoneSetup.Apply(avatar, legacy, new Dictionary<int, Slot> { [0] = first, [1] = second });
        var firstChain = Expect(first, first);
        var secondChain = Expect(second, second, end);
        if (firstChain.StaticColliders.Count != 1 ||
            second.GetComponentInChildren<DynamicBoneSphereCollider>() == null)
            throw new Exception("Missing cross-chain collider");
        var hair = avatar.GetComponentsInChildren<DynamicBoneChain>().Single(c => c.Slot.Name == "hair");
        await Settle();
        var skirtTemplate = avatar.GetComponentsInChildren<DynamicBoneChain>().Single(c => c.Slot.Name == "skirt");
        if (skirtChain.Bones.Any(b => !b.IsValid))
            throw new Exception("Reordering the skirt chain disconnected a simulated bone");
        if (skirtTemplate.Damping.Value != 50f || skirtTemplate.Elasticity.Value != 600f ||
            skirtChain.Damping.Value != 50f || skirtChain.Elasticity.Value != 600f ||
            hair.Damping.Value != 7f || secondChain.Damping.Value != 7f)
            throw new Exception("Linking template names changed the VRChat skirt or VRM hair preset");
        var dv = avatar.FindChild("<color=#00ffff>DV</color>");
        var legacySpace = avatar.GetComponents<DynamicVariableSpace>().Single(s => s.SpaceName.Value == "modular_avatar");
        var legacyGroups = dv.FindChild("modular_avatar").FindChild("dynamic_bone_template");
        if (legacyGroups == null || legacyGroups.GetComponentsInChildren<ValueCopy<string>>().Any())
            throw new Exception("Expected legacy template groups without name copies");
        var space = dv.FindChild("Avatar");
        var groups = space.Children.Single(s => s.Name == "dynamic_bone_template");
        if (space.Children.Any(s => s.Name.StartsWith("dynamic_bone_template.")) ||
            !groups.Children.Select(s => s.Name).Order().SequenceEqual(["generic", "hair", "skirt"]))
            throw new Exception("Expected one DV slot per template group");
        if (groups.GetComponentsInChildren<ValueCopy<string>>().Any())
            throw new Exception("DV template groups must not copy names from the settings slots");
        foreach (var group in groups.Children)
        {
            if (group.ChildrenCount != 21 || group.GetComponents<Component>().OfType<IDynamicVariable>().Any() ||
                !group.Children.Select(s => s.Name).ToHashSet().SetEquals(firstChain.Slot.Children.Select(s => s.Name)))
                throw new Exception("Expected one DV slot per parameter under " + group.Name);
            foreach (var parameter in group.Children)
            {
                var variable = parameter.GetComponents<Component>().OfType<IDynamicVariable>().Single();
                var alias = legacyGroups.FindChild(group.Name).FindChild(parameter.Name)
                    .GetComponents<Component>().OfType<IDynamicVariable>().Single();
                if (alias.VariableName != $"modular_avatar/dynamic_bone_template.{group.Name}.{parameter.Name}")
                    throw new Exception("Incorrect legacy variable on " + parameter.Name);
                if (variable.VariableName != $"Avatar/dynamic_bone_template.{group.Name}.{parameter.Name}")
                    throw new Exception("Incorrect template variable on " + parameter.Name);
            }
        }
        var hairGroup = groups.FindChild("hair");
        var damping = hairGroup.FindChild("Damping").GetComponent<DynamicValueVariable<float>>();
        hairGroup.Name = "Hair settings";
        damping.Value.Value = 8f;
        await Settle();
        if (firstChain.Damping.Value != 8f || secondChain.Damping.Value != 8f || hair.Damping.Value != 8f)
            throw new Exception("Editing the DV value did not reach the hair template and chains");
        const string oldDamping = "dynamic_bone_template.hair.Damping";
        if (!legacySpace.TryReadValue<float>(oldDamping, out var oldValue) || oldValue != 8f ||
            legacySpace.TryWriteValue(oldDamping, 6f) != DynamicVariableWriteResult.Success)
            throw new Exception("Legacy hair damping did not share the Avatar setting");
        await Settle();
        if (damping.Value.Value != 6f || firstChain.Damping.Value != 6f || hair.Damping.Value != 6f)
            throw new Exception("Legacy damping edit did not reach the selected chains");
        hair.Damping.Value = 7f;
        await Settle();
        if (damping.Value.Value != 7f) throw new Exception("Template edits did not update DV/Avatar");
        bool fullUpdates = avatar.World.ForceFullUpdateCycle;
        avatar.World.ForceFullUpdateCycle = true;
        await CheckTemplateCopy(hair, firstChain, secondChain, legacySpace);
        hair.Slot.Name = "fringe";
        firstChain.Slot.GetComponent<ValueField<string>>().Value.Value = "fringe";
        await Settle();
        if (hairGroup.Name != "Hair settings" || damping.Slot.Name != "Damping" || damping.Slot.Parent != hairGroup ||
            damping.VariableName.Value != "Avatar/dynamic_bone_template.fringe.Damping")
            throw new Exception("Renaming the template should change only the variable name, not the DV slots");
        if (legacySpace.TryReadValue<float>(oldDamping, out _) ||
            !legacySpace.TryReadValue<float>("dynamic_bone_template.fringe.Damping", out var renamed) || renamed != 7f)
            throw new Exception("Legacy variable did not follow the renamed template");
        dv.FindChild("modular_avatar").Destroy();
        await Settle();
        if (legacySpace.TryReadValue<float>("dynamic_bone_template.fringe.Damping", out _) ||
            legacySpace.TryReadValue<float>("dynamic_bone_template.bangs.Damping", out _))
            throw new Exception("Deleting the compatibility folder left the legacy template published");
        damping.Value.Value = 9f;
        await Settle();
        if (firstChain.Damping.Value != 9f || hair.Damping.Value != 9f)
            throw new Exception("Renaming the template broke the selected chain");
        var avatarSpace = avatar.GetComponents<DynamicVariableSpace>().Single(s => s.SpaceName.Value == "Avatar");
        if (!avatarSpace.TryReadValue<float>("dynamic_bone_template.bangs.Damping", out var copied) || copied != 10f)
            throw new Exception("Deleting the compatibility folder lost the copied Avatar setting");
        avatar.World.ForceFullUpdateCycle = fullUpdates;
        avatar.Destroy();
        await CheckSharedPhysBoneRoot(parent);
        CheckBranchedRadiusUnits(parent);
        await CheckProxyUnits(parent);
        await CheckAngleLimitedEndpoint(parent);
    }

    private static async Task CheckAngleLimitedEndpoint(Slot parent)
    {
        var arm = parent.AddSlot("Angle limit fixture");
        arm.LocalScale = float3.One * .01f;
        var joint = arm.AddSlot("Cuff");
        joint.LocalPosition = new float3(0, 2, 0);
        var rest = joint.LocalRotation = floatQ.Euler(15f, 25f, 5f);
        var ribbon = joint.AddSlot("Ribbon");
        ribbon.LocalPosition = float3.Forward;
        var input = new VrchatAvatar();
        input.PhysBones.Add(new VrchatPhysBone
        {
            RootBoneName = joint.Name,
            IgnoreBoneNames = { ribbon.Name },
            AngleSegment = new(new(.08f, 0, 0), 6f, .5f)
        });
        var fixedJoint = arm.AddSlot("Fixed cuff");
        var wideParent = arm.AddSlot("Wide cuff parent");
        wideParent.LocalPosition = new float3(0, 150, 0);
        var wideJoint = wideParent.AddSlot("Wide cuff");
        var linkedJoint = arm.AddSlot("Two joints");
        var linkedChild = linkedJoint.AddSlot("Second joint");
        linkedChild.LocalPosition = float3.Up;
        foreach (var (slot, angle) in new[] { (fixedJoint, 0f), (wideJoint, 90f), (linkedJoint, 6f) })
            input.PhysBones.Add(new() { RootBoneName = slot.Name, AngleSegment = new(new(0, .05f, 0), angle, -.25f) });
        SpringBoneSetup.Apply(arm, VrchatModelAdapter.ToAvatarModel(input), metersPerUnit: _ => .01f);
        var chain = joint.GetComponentInChildren<DynamicBoneChain>();
        var fixedChain = fixedJoint.GetComponentInChildren<DynamicBoneChain>();
        var wideChain = wideJoint.GetComponentInChildren<DynamicBoneChain>();
        var linkedChain = linkedJoint.GetComponentInChildren<DynamicBoneChain>();
        if (fixedChain.Stiffness.Value != 1f || Math.Abs(wideChain.Stiffness.Value - .500076f) > .00001f ||
            wideChain.Gravity.Value != new float3(0, .25f, 0) ||
            linkedChain.Bones.Count != 2 || linkedChain.Bones[1].BoneSlot.Target != linkedChild)
            throw new Exception("Angle endpoints must use their own limits and leave multi-joint chains intact.");
        if (chain.Bones.Count != 2 || chain.Bones[0].BoneSlot.Target != joint ||
            chain.Bones[1].BoneSlot.Target.Parent != joint || !string.IsNullOrEmpty(chain.Bones[1].BoneSlot.Target.Tag) ||
            chain.Bones.Any(b => b.BoneSlot.Target == ribbon) ||
            MathX.Distance(chain.Bones[1].OrigPosition.Value, 8f * float3.Right) > .0001f)
            throw new Exception("A single segment must use the authored endpoint in the imported bone's units.");
        if (arm.GetComponentsInChildren<FrooxEngine.ProtoFlux.ProtoFluxNode>().Any() ||
            chain.SimulateTerminalBones.Value || Math.Abs(chain.Stiffness.Value - .947736f) > .00001f ||
            chain.Gravity.Value != new float3(0, -.5f, 0))
            throw new Exception("The native chain must retain the authored gravity, stiffness and explicit endpoint.");

        bool fullUpdates = arm.World.ForceFullUpdateCycle;
        arm.World.ForceFullUpdateCycle = true;
        try
        {
            float peak = 0f;
            for (int frame = 0; frame < 80; frame++)
            {
                if (frame == 15) wideParent.LocalRotation = new floatQ(0f, 0f, 1f, 0f);
                if (frame == 30) arm.LocalRotation = floatQ.Euler(0f, 0f, 60f);
                await default(NextUpdate);
                peak = Math.Max(peak, MathX.Angle(rest, joint.LocalRotation));
                if (frame >= 15 && frame < 30)
                {
                    var tip = wideChain.Bones[1].BoneSlot.Target;
                    float length = MathX.Distance(wideJoint.GlobalPosition, tip.GlobalPosition);
                    float angle = MathX.Angle(floatQ.Identity, wideJoint.LocalRotation);
                    if (!(Math.Abs(length - .05f) < .0001f && angle <= 90.05f))
                        throw new Exception($"The 90 degree cuff reversed or collapsed: length={length}, angle={angle}.");
                }
            }
            if (!(peak > .1f && peak <= 6.05f))
                throw new Exception($"Expected secondary motion within 6 degrees of the parent's rest pose, observed {peak}.");
        }
        finally
        {
            arm.World.ForceFullUpdateCycle = fullUpdates;
            arm.Destroy();
        }
    }

    private static void CheckBranchedRadiusUnits(Slot parent)
    {
        var avatar = parent.AddSlot("Mixed unit branches");
        var root = avatar.AddSlot("Branch root");
        var deep = root.AddSlot("Deep branch");
        foreach (string name in new[] { "Left fork", "Right fork" })
        {
            var fork = deep.AddSlot(name);
            fork.AddSlot("First leaf").LocalPosition = float3.Up;
            fork.AddSlot("Second leaf").LocalPosition = float3.Right;
        }
        var shallow = root.AddSlot("Shallow branch");
        shallow.LocalScale = float3.One * .01f;
        shallow.AddSlot("First leaf").LocalPosition = float3.Up;
        shallow.AddSlot("Second leaf").LocalPosition = float3.Right;
        var source = new VrchatAvatar();
        source.PhysBones.Add(new() { RootBoneName = root.Name, Radius = .02f, IgnoreMultiChild = true });
        SpringBoneSetup.Apply(avatar, VrchatModelAdapter.ToAvatarModel(source), metersPerUnit: slot => slot.Parent == shallow ? .01f : 1f);
        var chain = root.GetComponentInChildren<DynamicBoneChain>();
        if (chain.Bones.Count != 6 || chain.Bones[0].BoneSlot.Target.Parent == shallow || Math.Abs(chain.BaseBoneRadius.Value - 2f) > .0001f)
            throw new Exception("Branched PhysBone radius must use the shallow simulation root's units");
        avatar.Destroy();
    }

    private static async Task CheckSharedPhysBoneRoot(Slot parent)
    {
        var avatar = parent.AddSlot("Shared root fixture");
        var root = avatar.AddSlot("Joint");
        foreach (string name in new[] { "A1", "A2", "B1", "B2", "Shared" })
            root.AddSlot(name).LocalPosition = new float3(.1f, 0, 0);
        var skirt = avatar.AddSlot("Skirt controls").AddSlot("Settings");
        var hair = avatar.AddSlot("Hair controls").AddSlot("Settings");
        skirt.Parent.ActiveSelf = false;
        var ear = avatar.AddSlot("Ear");
        var ribbon = avatar.AddSlot("Ribbon");
        var overlappingRoot = avatar.AddSlot("Overlapping roots");
        var source = new VrchatAvatar();
        var skirtOwner = new VrchatBoneTarget(null, skirt.Name, PrefabGuid: "fixture", TransformFileId: 1);
        var hairOwner = skirtOwner with { TransformFileId = 2 };
        source.PhysBones.Add(new() { RootBoneName = root.Name, ComponentOwner = skirtOwner, Enabled = false,
            IgnoreMultiChild = true, IgnoreBoneNames = { "B1", "B2" } });
        source.PhysBones.Add(new() { RootBoneName = root.Name, ComponentOwner = hairOwner,
            IgnoreMultiChild = true, IgnoreBoneNames = { "A1", "A2" } });
        source.PhysBones.Add(new() { RootBoneName = ear.Name, ComponentOwner = skirtOwner });
        source.PhysBones.Add(new() { RootBoneName = ribbon.Name, ComponentOwner = skirtOwner with { TransformFileId = 3 },
            ComponentOwnerTemplate = "tail" });
        source.PhysBones.Add(new() { RootBoneName = overlappingRoot.Name, ComponentOwner = skirtOwner });
        source.PhysBones.Add(new() { RootBoneName = overlappingRoot.Name, ComponentOwner = hairOwner });
        var model = VrchatModelAdapter.ToAvatarModel(source);
        var owners = model.NodeTargets.Where(pair => pair.Value == skirtOwner || pair.Value == hairOwner)
            .ToDictionary(pair => pair.Key, pair => pair.Value == skirtOwner ? skirt : hair);
        SpringBoneSetup.Apply(avatar, model, owners);
        await Settle();
        var chains = root.Children.Select(s => s.GetComponent<DynamicBoneChain>()).Where(c => c != null)
            .ToDictionary(c => c.Slot.GetComponent<ValueField<string>>().Value.Value);
        if (chains.Count != 2 || chains["skirt"].Enabled || !chains["hair"].Enabled ||
            chains["skirt"].Damping.Value != 50f || chains["hair"].Damping.Value != 16.2f ||
            !chains["skirt"].Bones.Select(b => b.BoneSlot.Target.Name).ToHashSet().SetEquals(["A1", "A2"]) ||
            !chains["hair"].Bones.Select(b => b.BoneSlot.Target.Name).ToHashSet().SetEquals(["B1", "B2", "Shared"]) ||
            Expect(ear, ear).Slot.GetComponent<ValueField<string>>().Value.Value != "ear" ||
            Expect(ribbon, ribbon).Slot.GetComponent<ValueField<string>>().Value.Value != "tail")
            throw new Exception("Incorrect template or branches for PhysBones with separate component owners");
        var earChain = Expect(ear, ear);
        if (Expect(overlappingRoot, overlappingRoot).Slot.GetComponent<ValueField<string>>().Value.Value != "hair")
            throw new Exception("An inactive owner claimed bones needed by an initially active PhysBone.");
        if (earChain.Enabled || !earChain.Slot.IsActive || !chains["skirt"].Slot.IsActive)
            throw new Exception("An inactive owner ancestor must disable the chain and keep its controller slot active.");
        skirt.Parent.ActiveSelf = true;
        await Settle();
        if (!earChain.Enabled || chains["skirt"].Enabled)
            throw new Exception("Reactivating the owner must enable only PhysBones enabled in the source.");
        skirt.ActiveSelf = false;
        await Settle();
        if (earChain.Enabled || !earChain.Slot.IsActive || !chains["hair"].Enabled)
            throw new Exception("Turning off the owner must disable only its chains and keep their slots active.");
        avatar.Destroy();
    }

    private static async Task CheckProxyUnits(Slot parent)
    {
        var root = parent.AddSlot("Physics units");
        var avatar = new VrchatAvatar { FbxGuid = "cm", FbxImportScale = .01f };
        var target = root.AddSlot("Centimeter rig");
        target.LocalScale = float3.One * .01f;
        var mesh = root.AddSlot("Static copy");
        mesh.LocalScale = float3.One * .01f;
        var attachment = mesh.AddSlot("Compensated child");
        attachment.LocalScale = float3.One * 100f;
        avatar.MeshCopies.Add(new VrchatMeshCopy("cm", mesh.Name, mesh.Name, true, true)
            { IsSkinned = false, Transform = new VrchatPrefabTransform { GameObjectKey = "mesh" } });
        var skin = root.AddSlot("Skinned copy");
        avatar.MeshCopies.Add(new VrchatMeshCopy("cm", skin.Name, skin.Name, true, true)
            { Transform = new VrchatPrefabTransform { GameObjectKey = "skin" } });
        var sources = new Dictionary<Slot, string> { [root] = "cm", [target] = "cm", [mesh] = "cm", [skin] = "cm" };
        var model = new AvatarModel { Source = ModelSource.VrchatFbx };
        var nodes = new Dictionary<int, Slot>();
        foreach (bool matchScale in new[] { false, true })
        {
            var proxy = root.AddSlot("Proxy " + matchScale);
            proxy.LocalScale = float3.One * 2f;
            var owner = proxy.AddSlot("Collider owner");
            int index = nodes.Count;
            nodes.Add(index, owner);
            model.NodeTargets.Add(index, new VrchatBoneTarget(null, owner.Name, PrefabGuid: "fixture", TransformFileId: index + 1));
            avatar.ModularBoneProxies.Add(new() { SourceName = proxy.Name, TargetName = target.Name, MatchScale = matchScale });
            model.SpringChains.Add(new() { RootNodes = { index }, HitRadius = .05f, ColliderIndices = { index } });
            model.SpringColliders.Add(new() { NodeIndex = index, Radius = .03f, Offset = new(.04f, 0, 0) });
        }
        var copies = new Dictionary<string, Slot> { ["mesh"] = mesh, ["skin"] = skin };
        var units = VrchatSceneSetup.CaptureTransformUnits(root, avatar, sources, copies);
        if (units(mesh) != .01f || units(attachment) != 1f || units(skin) != 1f)
            throw new Exception("Incorrect coordinate units on a prefab mesh copy or its attachment");
        await VrchatSceneSetup.ApplyModularAvatar(root, avatar, metersPerUnit: units);
        SpringBoneSetup.Apply(root, model, nodes, units);
        foreach (var (index, owner) in nodes)
        {
            float scale = index == 0 ? 2f : 1f;
            var chain = Expect(owner, owner);
            var sphere = chain.StaticColliders.Cast<DynamicBoneSphereCollider>().Single();
            if (owner.Parent.Parent != target || Math.Abs(owner.GlobalScale.x - scale) > .0001f ||
                Math.Abs(chain.BaseBoneRadius.Value * owner.GlobalScale.x - .05f * scale) > .0001f ||
                Math.Abs(sphere.Radius.Value * sphere.Slot.GlobalScale.x - .03f * scale) > .0001f ||
                Math.Abs(MathX.Distance(sphere.Slot.GlobalPosition, owner.GlobalPosition) - .04f * scale) > .0001f)
                throw new Exception("Bone Proxy changed meter-based physics dimensions, matchScale=" + (index == 1));
        }
        root.Destroy();
    }

    private static async Task CheckTemplateCopy(DynamicBoneChain original, DynamicBoneChain selected,
        DynamicBoneChain other, DynamicVariableSpace legacySpace)
    {
        float oldDamping = original.Damping.Value;
        var copy = original.Slot.Duplicate(original.Slot.Parent);
        copy.Name = "bangs";
        var selection = selected.Slot.GetComponent<ValueField<string>>().Value;
        selection.Value = copy.Name;
        await Settle();
        var variables = copy.GetComponents<Component>().OfType<IDynamicVariable>();
        var expected = selected.Slot.Children
            .Select(s => "Avatar/dynamic_bone_template.bangs." + s.Name).ToHashSet();
        if (expected.Count == 0 || !expected.IsSubsetOf(variables.Select(v => v.VariableName)))
            throw new Exception("Copied template did not generate the DV names from its new slot name");

        var copiedChain = copy.GetComponent<DynamicBoneChain>();
        if (copiedChain.Damping.Value != oldDamping || selected.Damping.Value != oldDamping)
            throw new Exception("A renamed template lost its damping while linking");
        copiedChain.Damping.Value = oldDamping + 2f;
        await Settle();
        if (selected.Damping.Value != oldDamping + 2f || other.Damping.Value != oldDamping ||
            original.Damping.Value != oldDamping)
            throw new Exception("Editing a renamed template did not isolate the selected chain");
        const string legacyKey = "dynamic_bone_template.bangs.Damping";
        if (!legacySpace.TryReadValue<float>(legacyKey, out var damping) || damping != oldDamping + 2f ||
            legacySpace.TryWriteValue(legacyKey, oldDamping + 3f) != DynamicVariableWriteResult.Success)
            throw new Exception("The copied template is unavailable under its legacy name");
        await Settle();
        if (copiedChain.Damping.Value != oldDamping + 3f || selected.Damping.Value != oldDamping + 3f ||
            original.Damping.Value != oldDamping || other.Damping.Value != oldDamping)
            throw new Exception("A legacy edit did not isolate the copied template and its selected chain");
        selection.Value = original.Slot.Name;
        await Settle();
        if (selected.Damping.Value != oldDamping)
            throw new Exception("Reselecting the original template did not restore its settings");
    }

    private static async Task Settle()
    {
        for (int i = 0; i < 12; i++) await default(NextUpdate);
    }

    private static DynamicBoneChain Expect(Slot root, params Slot[] expected)
    {
        var controller = root.Children.Single(s => s.GetComponent<DynamicBoneChain>() != null);
        var chain = controller.GetComponent<DynamicBoneChain>();
        if (controller.Name != "Dynamic Bone" || !string.IsNullOrEmpty(controller.Tag) ||
            controller.Components.ToArray() is not [ValueField<string>, DynamicBoneChain, ..] ||
            root.GetComponent<DynamicBoneChain>() != null || controller.Children.Count != 21 ||
            controller.Children.Any(s => !s.GetComponents<Component>().OfType<IDynamicVariable>().Any()))
            throw new Exception("Unexpected Dynamic Bone controller layout on " + root.Name);
        if (chain == null || !chain.Bones.Select(b => b.BoneSlot.Target).SequenceEqual(expected))
            throw new Exception("Unexpected dynamic bones on " + root.Name + ": " +
                string.Join(", ", chain?.Bones.Select(b => b.BoneSlot.Target?.Name) ?? []));
        return chain;
    }
}
