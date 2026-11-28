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
