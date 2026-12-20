using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

internal static class SkeletonModelRendererChecks
{
    public static void Run(Slot parent)
    {
        CheckUnusedSkinBones();
        var root = parent.AddSlot("Skeleton-only FBX renderers");
        var model = root.AddSlot("Skeleton template");
        var body = model.AddSlot("Body");
        var importedRenderer = body.AttachComponent<SkinnedMeshRenderer>();
        var bone = body.AddSlot("Head");
        var field = body.AttachComponent<ValueField<float>>();
        var importedAccessory = bone.AddSlot("Imported accessory").AttachComponent<MeshRenderer>();
        var authored = root.AddSlot("Body");
        var authoredRenderer = authored.AttachComponent<SkinnedMeshRenderer>();
        authoredRenderer.Bones.Add(bone);
        var attached = bone.AddSlot("Authored attachment").AttachComponent<MeshRenderer>();
        var realInstance = root.AddSlot("Real FBX instance");
        var realRenderer = realInstance.AddSlot("Body").AttachComponent<SkinnedMeshRenderer>();
        var unused = model.AddSlot("Unused imported renderer");
        unused.AttachComponent<MeshRenderer>();
        var referenced = model.AddSlot("Referenced imported renderer");
        referenced.AttachComponent<MeshRenderer>();
        root.AttachComponent<ReferenceField<Slot>>().Reference.Target = referenced;
        var removedComponent = realInstance.AddSlot("Keep authored transform");
        removedComponent.AttachComponent<MeshRenderer>();
        var sources = VrchatSceneSetup.CaptureImportedObjects(new Dictionary<string, Slot>
            { ["skeleton-only"] = model, ["real-instance"] = realInstance });
        var paths = VrchatSceneSetup.CaptureImportedPaths(new Dictionary<string, Slot>
            { ["skeleton-only"] = model, ["real-instance"] = realInstance });
        // Capture happens before authored geometry is added in production. Exclude
        // the attachment from this synthetic capture and retain its exact identity.
        sources.Remove(attached.Slot);
        sources[authored] = "skeleton-only";
        var avatar = new VrchatAvatar();
        avatar.UninstantiatedFbxGuids.Add("skeleton-only");
        // The old name fallback incorrectly kept both copies of Body.
        avatar.PrefabRendererStates[new(null, "Body")] = true;
        avatar.PrefabRendererStates[new(null, "Imported accessory")] = true;
        avatar.PrefabRendererStates[new("real-instance", "Body")] = true;
        avatar.RemovedModelRenderers.Add(new("real-instance", paths[removedComponent]));
        var candidates = new HashSet<Slot>();
        VrchatSceneSetup.RemoveDeletedMeshes(root, avatar, sources,
            new Dictionary<string, Slot> { ["body"] = authored, ["attachment"] = attached.Slot }, paths, candidates);
        Require(importedRenderer.IsDestroyed && importedAccessory.IsDestroyed,
            "skeleton-only FBX must not render a second avatar or unplaced accessory");
        Require(!body.IsDestroyed && !bone.IsDestroyed && !field.IsDestroyed && authoredRenderer.Bones[0] == bone,
            "skeleton-only cleanup must retain bones, owners and fields");
        Require(!authoredRenderer.IsDestroyed && !attached.IsDestroyed && !realRenderer.IsDestroyed,
            "authored geometry and a real instance of the model must survive");
        VrchatSceneSetup.RemoveEmptyMeshTemplates(root, candidates, new[] { authored, attached.Slot });
        Require(unused.IsDestroyed && !referenced.IsDestroyed && !removedComponent.IsDestroyed,
            "only unreferenced template owners are pruned; referenced slots and authored component removals survive");
        Require(!body.IsDestroyed && !bone.IsDestroyed && !field.IsDestroyed && authoredRenderer.Bones[0] == bone,
            "template cleanup preserves the skin's skeleton, fields and parents");
        Console.WriteLine("PASS: skeleton-only model renderer removal preserves authored meshes, skeleton references and real instances");
        CheckUnusedBranches(parent);
        CheckTemplatePhysics(parent);
        CheckHierarchyOrder(parent);
        CheckHierarchyActiveState(parent);
    }

    private static void CheckHierarchyActiveState(Slot parent)
    {
        var root = parent.AddSlot("Active state identity");
        var first = root.AddSlot("Renamed");
        var second = root.AddSlot("Same");
        var other = root.AddSlot("Same");
        var authored = root.AddSlot("Same");
        second.ActiveSelf = false;
        first.LocalPosition = new Elements.Core.float3(1, 2, 3);
        var skin = root.AttachComponent<SkinnedMeshRenderer>();
        skin.Bones.Add(first); skin.Bones.Add(second);
        var sources = new Dictionary<Slot, string> { [first] = "model", [second] = "model", [other] = "other" };
        var paths = new Dictionary<Slot, string> { [first] = "RootNode/Left/Same", [second] = "RootNode/Right/Same", [other] = "RootNode/Left/Same" };
        var avatar = new VrchatAvatar();
        avatar.HierarchyActiveStates[new("model", "Same", "Left/Same")] = true;
        avatar.HierarchyActiveStates[new("model", "Same", "Right/Same")] = true;
        avatar.HierarchyActiveStates[new("model", "Same", "Left/Same", "prefab", 10)] = false;
        avatar.HierarchyActiveStates[new(null, "Same", null, "prefab", 20)] = false;
        VrchatSceneSetup.ApplyHierarchyActiveStates(avatar, sources, paths,
            new Dictionary<string, Slot> { ["prefab:20"] = authored });
        Require(!first.ActiveSelf && second.ActiveSelf && other.ActiveSelf && !authored.ActiveSelf,
            "active state must resolve original paths, restore true, retain occurrence isolation and prefer authored identity");
        Require(first.LocalPosition == new Elements.Core.float3(1, 2, 3) && skin.Bones.SequenceEqual(new[] { first, second }),
            "active state must not modify skin indices or transforms");
        var instance = root.AddSlot("Placed accessory");
        var internalRoot = instance.AddSlot("RootNode");
        sources[instance] = sources[internalRoot] = "accessory";
        paths[instance] = ""; paths[internalRoot] = "RootNode";
        avatar.HierarchyActiveStates[new("accessory", "RootNode", "")] = false;
        var roots = new Dictionary<string, Slot> { ["accessory"] = instance };
        VrchatSceneSetup.ApplyHierarchyActiveStates(avatar, sources, paths,
            new Dictionary<string, Slot> { ["prefab:20"] = authored }, roots);
        Require(!instance.ActiveSelf && internalRoot.ActiveSelf,
            "model root state must affect the whole placed accessory, not its internal Assimp node");
        avatar.HierarchyOrders.Add(new(new(null, null, null, "prefab", 30),
            new[] { new VrchatBoneTarget("accessory", "RootNode", ""), new("model", "Same", "Right/Same") }));
        VrchatSceneSetup.ApplyHierarchyOrder(avatar, sources, paths,
            new Dictionary<string, Slot> { ["prefab:30"] = root }, roots);
        Require(root.Children[0] == instance && root.Children[1] == second,
            "a model occurrence participates in its authored parent's child order as a whole branch");
        Console.WriteLine("PASS: hierarchy active state preserves renamed nodes, authored identity and isolated same-named objects");
    }

    private static void CheckHierarchyOrder(Slot parent)
    {
        var root = parent.AddSlot("Unity child order");
        var generated = root.AddSlot("Generated first");
        var second = root.AddSlot("Same name");
        var wrapper = root.AddSlot("Eye pivot");
        var third = wrapper.AddSlot("Eye");
        var first = root.AddSlot("Same name");
        var support = root.AddSlot("Generated second");
        first.LocalPosition = new Elements.Core.float3(1, 2, 3);
        var skin = root.AttachComponent<SkinnedMeshRenderer>();
        skin.Bones.Add(second); skin.Bones.Add(first); skin.Bones.Add(third);
        VrchatBoneTarget Target(long id) => new(null, null, null, "prefab", id);
        var avatar = new VrchatAvatar();
        avatar.HierarchyOrders.Add(new(Target(1), new[] { Target(2), Target(3), Target(4), Target(99) }));
        var slots = new Dictionary<string, Slot> { ["prefab:1"] = root, ["prefab:2"] = first,
            ["prefab:3"] = second, ["prefab:4"] = third };
        var empty = new Dictionary<Slot, string>();
        VrchatSceneSetup.ApplyHierarchyOrder(avatar, empty, empty, slots);
        var wanted = new[] { first, second, wrapper, generated, support };
        Require(root.Children.SequenceEqual(wanted), "source siblings must follow Unity order, with stable generated siblings afterward");
        Require(third.Parent == wrapper && first.LocalPosition == new Elements.Core.float3(1, 2, 3) &&
            skin.Bones.SequenceEqual(new[] { second, first, third }), "reordering must preserve hierarchy, transforms and skin indices");
        VrchatSceneSetup.ApplyHierarchyOrder(avatar, empty, empty, slots);
        Require(root.Children.SequenceEqual(wanted), "ordering must be idempotent");
        var another = wrapper.AddSlot("Merged source sibling");
        slots["prefab:5"] = another;
        avatar.HierarchyOrders.Clear();
        avatar.HierarchyOrders.Add(new(Target(1), new[] { Target(4), Target(5), Target(2) }));
        VrchatSceneSetup.ApplyHierarchyOrder(avatar, empty, empty, slots);
        Require(root.Children.SequenceEqual(wanted), "merged sibling branches must remain explicitly unresolved rather than arbitrarily ordered");
        Console.WriteLine("PASS: Unity sibling order preserves skin indices, duplicate-name identities, helper branches and generated order");
    }

    private static void CheckUnusedSkinBones()
    {
        var mesh = new MeshX { HasBoneBindings = true };
        mesh.AddBone("First");
        mesh.AddBone("Unused");
        mesh.AddBone("Last");
        mesh.AddVertex(float3.Zero);
        mesh.RawBoneBindings[0] = new BoneBinding { boneIndex0 = 0, weight0 = 1, boneIndex3 = 2, weight3 = .0001f };
        Require(VrchatSceneSetup.UnusedSkinBones(mesh, 3).SequenceEqual(new[] { false, true, false }),
            "even a tiny fourth influence must keep its bone");
        Require(VrchatSceneSetup.UnusedSkinBones(mesh, 2) == null &&
            VrchatSceneSetup.UnusedSkinBones(null, 3) == null, "unknown binding data must preserve the original palette");
        mesh.RawBoneBindings[0] = new BoneBinding { boneIndex0 = 3, weight0 = 1 };
        Require(VrchatSceneSetup.UnusedSkinBones(mesh, 3) == null, "out-of-range influences must block pruning");
        Console.WriteLine("PASS: skin usage checks all influences and preserves uncertain bindings");
    }

    private static void CheckUnusedBranches(Slot parent)
    {
        var root = parent.AddSlot("Unused skeleton branches");
        var model = root.AddSlot("Template");
        var obsolete = model.AddSlot("Old parent");
        var obsoleteEnd = obsolete.AddSlot("End");
        var used = model.AddSlot("Skin bone");
        var authored = model.AddSlot("Authored unweighted end");
        var fieldTarget = model.AddSlot("Referenced field owner");
        root.AttachComponent<ReferenceField<IField>>().Reference.Target = fieldTarget.ActiveSelf_Field;
        root.AttachComponent<SkinnedMeshRenderer>().Bones.Add(used);
        var humanoid = model.AddSlot("Humanoid bone");
        root.AttachComponent<BipedRig>()[Renderite.Shared.BodyNode.Head] = humanoid;
        var rig = model.AttachComponent<Rig>();
        foreach (var bone in new[] { obsolete, obsoleteEnd, used, authored, fieldTarget, humanoid }) rig.Bones.Add(bone);
        var consumedRig = root.AddSlot("Consumed rig").AttachComponent<Rig>();
        var consumedBone = model.AddSlot("Consumer bone");
        consumedRig.Bones.Add(consumedBone);
        root.AttachComponent<ReferenceField<Rig>>().Reference.Target = consumedRig;
        var real = root.AddSlot("Real instance");
        var realEnd = real.AddSlot("Unweighted end");
        var sources = VrchatSceneSetup.CaptureImportedObjects(new Dictionary<string, Slot>
            { ["template"] = model, ["real"] = real });
        var avatar = new VrchatAvatar();
        avatar.UninstantiatedFbxGuids.Add("template");
        VrchatSceneSetup.RemoveUnusedSkeletonTemplateNodes(root, avatar, sources, new[] { authored });
        Require(obsolete.IsDestroyed && obsoleteEnd.IsDestroyed && rig.Bones.Count == 4,
            "unused branches must be pruned bottom-up and removed from the import registry");
        Require(new[] { used, authored, fieldTarget, humanoid, consumedBone, realEnd }.All(slot => !slot.IsDestroyed),
            "skin, humanoid, field, authored, consumed Rig and real-instance nodes must survive");
        Require(rig.Bones.All(bone => bone != null && !bone.IsDestroyed), "registry must not retain destroyed references");
        Console.WriteLine("PASS: unused skeleton templates are pruned while authored and consumed references survive");
    }

    private static void CheckTemplatePhysics(Slot parent)
    {
        var root = parent.AddSlot("Template physics");
        var bone = root.AddSlot("Earring");
        var old = bone.AddSlot("Old parent");
        var obsolete = old.AddSlot("Pendant");
        var obsoleteTip = obsolete.AddSlot("Tip");
        var late = bone.AddSlot("Late reference");
        var imports = VrchatSceneSetup.CaptureImportedObjects(new Dictionary<string, Slot> { ["template"] = bone });
        var pendant = bone.AddSlot("Pendant");
        var tip = pendant.AddSlot("Tip");
        foreach (Slot slot in new[] { old, obsolete, obsoleteTip, late, pendant, tip })
            slot.LocalPosition = new float3(0, .1f, 0);
        var rig = root.AttachComponent<Rig>();
        foreach (Slot slot in imports.Keys) rig.Bones.Add(slot);
        var avatar = new VrchatAvatar();
        avatar.UninstantiatedFbxGuids.Add("template");
        Slot[] authored = [bone, pendant, tip];
        var order = new Dictionary<Slot, IReadOnlyList<Slot>> { [bone] = [old, pendant, late] };
        VrchatSceneSetup.ExcludeUnusedSkeletonFromPhysics(root, avatar, imports, authored, order);
        Require(order[bone].SequenceEqual([pendant]) && !old.IsDestroyed,
            "physics traversal excludes unused imported branches without deleting them during setup");
        var model = new AvatarModel { Source = ModelSource.VrchatFbx };
        model.NodeNames.Add(bone.Name);
        model.SpringChains.Add(new VrmSpringChain { RootNodes = { 0 }, IgnoreMultiChild = true });
        SpringBoneSetup.Prepare(root, model, childOrder: order)();
        var chain = bone.GetComponentInChildren<DynamicBoneChain>();
        Require(chain != null && chain.Bones.Select(b => b.BoneSlot.Target).SequenceEqual([bone, pendant, tip]),
            "obsolete siblings must not affect multi-child filtering or enter the generated chain");
        root.AttachComponent<ReferenceField<Slot>>().Reference.Target = late;
        VrchatSceneSetup.RemoveUnusedSkeletonTemplateNodes(root, avatar, imports, authored);
        Require(old.IsDestroyed && obsolete.IsDestroyed && obsoleteTip.IsDestroyed &&
            !late.IsDestroyed && !tip.IsDestroyed && rig.Bones.SequenceEqual([bone, late]),
            "final cleanup must remove the old branch and honor references added during setup");
        Console.WriteLine("PASS: physics excludes obsolete template branches and cleanup rechecks late references");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
