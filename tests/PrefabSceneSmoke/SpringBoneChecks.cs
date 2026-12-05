using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage;
using VrmToResonitePackage.Vrm;

internal static class SpringBoneChecks
{
    internal static void Run(Slot parent)
    {
        var avatar = parent.AddSlot("Spring fixtures");
        Slot Child(Slot slot, string name)
        {
            var child = slot.AddSlot(name);
            child.LocalPosition = new float3(0, .1f, 0);
            return child;
        }
        var root = Child(avatar, "Physics");
        var keep = Child(root, "Keep");
        var ignored = Child(root, "Ignored");
        Child(ignored, "Ignored tip");
        var pb = new VrmModel { Source = ModelSource.VrchatFbx };
        pb.NodeNames.AddRange(["Physics", "Ignored"]);
        pb.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, ExcludedRootNodes = { 1 } });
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
        SpringBoneSetup.Apply(avatar, physBone, metersPerUnit: _ => .01f);
        Expect(skirt, left, tipLeft, right);
        var skirtChain = skirt.GetComponent<DynamicBoneChain>();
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
        Expect(second, second, end);
        if (first.GetComponent<DynamicBoneChain>().StaticColliders.Count != 1 ||
            second.GetComponentInChildren<DynamicBoneSphereCollider>() == null)
            throw new Exception("Missing cross-chain collider");
        avatar.Destroy();
    }

    private static void Expect(Slot root, params Slot[] expected)
    {
        var chain = root.GetComponent<DynamicBoneChain>();
        if (chain == null || !chain.Bones.Select(b => b.BoneSlot.Target).SequenceEqual(expected))
            throw new Exception("Unexpected dynamic bones on " + root.Name + ": " +
                string.Join(", ", chain?.Bones.Select(b => b.BoneSlot.Target?.Name) ?? []));
    }
}
