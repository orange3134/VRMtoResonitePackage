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
        var pb = new VrmModel { Source = ModelSource.VrchatFbx };
        pb.NodeNames.AddRange(["Physics", "Ignored"]);
        pb.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, ExcludedRootNodes = { 1 }, IgnoreMultiChild = true });
        SpringBoneSetup.Apply(avatar, pb);
        Expect(root, root, keep);

        var skirt = Child(avatar, "Skirt");
        var left = Child(skirt, "Left");
        var tipLeft = Child(left, "Tip left");
        var right = Child(skirt, "Right");
        var curve = new VrmToResonitePackage.Expressions.ExpressionCurve();
        curve.Keys.Add(new(0f, 0f, 1f, 1f));
        curve.Keys.Add(new(1f, 1f, 1f, 1f));
        var physBone = new VrmModel { Source = ModelSource.VrchatFbx };
        physBone.NodeNames.AddRange(["Skirt", "Left"]);
        physBone.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, IgnoreMultiChild = true,
            HitRadius = .02f, RadiusCurve = curve, ColliderIndices = { 0 } });
        physBone.SpringColliders.Add(new VrmSpringCollider { NodeIndex = 1, Radius = .025f,
            Offset = new(.03f, 0, 0), CapsuleAxis = new(0, .1f, 0) });
        var attach = SpringBoneSetup.Prepare(avatar, physBone, metersPerUnit: _ => .01f);
        Child(left, "Generated anchor");
        var pivot = left.AddSlot("Generated pivot");
        tipLeft.SetParent(pivot, true);
        attach();
        var skirtChain = Expect(skirt, left, tipLeft, right);
        if (skirtChain.BaseBoneRadius.Value != 2f || skirtChain.Damping.Value != 50f ||
            skirtChain.Elasticity.Value != 600f ||
            !skirtChain.Bones.Select(b => b.RadiusModifier.Value).SequenceEqual([.5f, 1f, .5f]))
            throw new Exception("Incorrect skirt motion or FBX-unit PhysBone radii");
        var spheres = skirtChain.StaticColliders.Cast<DynamicBoneSphereCollider>().ToArray();
        if (spheres.Length != 4 || spheres.Any(c => c.Radius.Value != 2.5f || c.Slot.LocalPosition.x != 3f) ||
            !spheres.Select(c => c.Slot.LocalPosition.y).SequenceEqual([0f, -2.5f, 0f, 2.5f]))
            throw new Exception("Incorrect PhysBone capsule sphere positions or radii");

        var decoy = Child(avatar, "Accessory");
        Child(decoy, "Collider");
        var spring = Child(avatar, "Accessory");
        var collider = Child(spring, "Collider");
        var spacer = Child(spring, "Helper");
        var tip = Child(spacer, "Tip");
        Child(tip, "Fixed child");
        var model = new VrmModel { Source = ModelSource.Vrm1 };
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
        var legacy = new VrmModel { Source = ModelSource.Vrm0 };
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
        if (skirtTemplate.Damping.Value != 50f || skirtTemplate.Elasticity.Value != 600f ||
            skirtChain.Damping.Value != 50f || skirtChain.Elasticity.Value != 600f ||
            hair.Damping.Value != 7f || secondChain.Damping.Value != 7f)
            throw new Exception("Linking template names changed the VRChat skirt or VRM hair preset");
        await CheckTemplateCopy(hair, firstChain, secondChain);
        avatar.Destroy();
        await CheckProxyUnits(parent);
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
        var model = new VrmModel { Source = ModelSource.VrchatFbx };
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

    internal static async Task CheckTemplateCopy(DynamicBoneChain original, DynamicBoneChain selected, DynamicBoneChain other)
    {
        float oldDamping = original.Damping.Value;
        var copy = original.Slot.Duplicate(original.Slot.Parent);
        copy.Name = "bangs";
        var selection = selected.Slot.GetComponent<ValueField<string>>().Value;
        selection.Value = copy.Name;
        await Settle();
        var variables = copy.GetComponents<Component>().OfType<IDynamicVariable>();
        var expected = selected.Slot.Children
            .Select(s => "modular_avatar/dynamic_bone_template.bangs." + s.Name).ToHashSet();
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
        selection.Value = original.Slot.Name;
        await Settle();
        if (selected.Damping.Value != oldDamping)
            throw new Exception("Reselecting the original template did not restore its settings");
        copy.Destroy();
    }

    private static async Task Settle()
    {
        for (int i = 0; i < 12; i++) await default(NextUpdate);
    }

    private static DynamicBoneChain Expect(Slot root, params Slot[] expected)
    {
        var controller = root.Children.Single(s => s.Tag == "modular_avatar/dynamic_bone_controller");
        var chain = controller.GetComponent<DynamicBoneChain>();
        if (controller.Name != "Dynamic Bone" ||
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
