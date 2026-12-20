using System.Reflection;
using System.Text.Json;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Vrchat;

internal static class MixedScaleSkinChecks
{
    public static async Task Run(Slot parent)
    {
        CheckModelPlacement(parent);
        CheckNestedTransformParent(parent);
        CheckNestedPrimaryPlacement(parent);
        CheckPrimaryScaleOverrides(parent);
        CheckAdditionalScaleOverride(parent);
        foreach (var (sourceScale, targetScale) in new[]
        {
            (float3.One, float3.One * 0.01f),
            (float3.One * 0.01f, float3.One),
            (float3.One, float3.One),
            (new float3(0.7f, 1.4f, 0.9f), new float3(0.01f, 0.02f, 0.03f)),
        })
        {
            var root = parent.AddSlot("Mixed scale regression");
            root.LocalPosition = new float3(2, 3, 4);
            var source = root.AddSlot("Source");
            source.LocalScale = sourceScale;
            source.LocalPosition = new float3(0.2f, 0.3f, -0.1f);
            source.LocalRotation = floatQ.Euler(0, 25, 0);
            var sourceHip = source.AddSlot("Hips");
            sourceHip.LocalPosition = new float3(0, 0.5f, 0);
            sourceHip.LocalScale = new float3(1f, 1.2f, .9f);
            var sourceChest = sourceHip.AddSlot("Chest");
            sourceChest.LocalPosition = new float3(0, 0.2f, 0);
            var helper = sourceChest.AddSlot("Unmatched helper");
            helper.LocalPosition = new float3(0.12f, 0.1f, 0.05f);
            var target = root.AddSlot("Target");
            target.LocalScale = targetScale;
            target.LocalRotation = floatQ.Euler(0, -15, 0);
            var targetHip = target.AddSlot("Hips");
            targetHip.LocalPosition = new float3(0, 20, 0);
            var targetChest = targetHip.AddSlot("Chest");
            targetChest.LocalPosition = new float3(0, 10, 0);
            var final = root.AddSlot("Final");
            final.LocalScale = float3.One * 0.5f;
            var finalHip = final.AddSlot("Hips");
            var finalChest = finalHip.AddSlot("Chest");
            finalChest.LocalPosition = new float3(0, 2, 0);

            var mesh = new MeshX { HasBoneBindings = true };
            var bones = new[] { sourceHip, sourceChest, helper };
            for (int i = 0; i < bones.Length; i++)
            {
                mesh.AddBone(bones[i].Name).BindPose = bones[i].GlobalToLocal * root.LocalToGlobal;
                var vertex = mesh.AddVertex(new float3(i * 0.1f, 0.4f + i * 0.2f, 0.15f));
                vertex.BoneBinding = new BoneBinding { boneIndex0 = i, weight0 = 1 };
            }
            mesh.AddSubmesh<TriangleSubmesh>().AddTriangle(0, 1, 2);
            var frame = mesh.AddDenseBlendShape("Fit").AddFrame(1);
            frame.SetPositionDelta(0, new float3(0.03f, 0.02f, 0));
            var provider = root.AttachComponent<StaticMesh>();
            provider.URL.Value = await root.Engine.LocalDB.SaveAssetAsync(mesh);
            await default(ToWorld);
            var renderer = root.AddSlot("Clothing").AttachComponent<SkinnedMeshRenderer>();
            renderer.Mesh.Target = provider;
            foreach (var bone in bones) renderer.Bones.Add(bone);
            var untouched = root.AddSlot("Shared mesh occurrence").AttachComponent<SkinnedMeshRenderer>();
            untouched.Mesh.Target = provider;
            foreach (var bone in bones)
            {
                var copy = root.AddSlot("Untouched " + bone.Name);
                copy.LocalToGlobal = bone.LocalToGlobal;
                untouched.Bones.Add(copy);
            }
            await Wait(provider);
            await default(NextUpdate);
            renderer.BlendShapeWeights[0] = 0.35f;
            float3[] unscaled = Vertices(renderer);
            var scaleAvatar = new VrchatAvatar();
            scaleAvatar.ModelObjectScales[new("clothing", "Hips", "Hips")] = new(X: 1.05f);
            scaleAvatar.ModelObjectScales[new("clothing", "Chest", "Hips/Chest")] = new(Y: .93f, Z: 1.02f);
            scaleAvatar.ModelObjectScales[new("clothing", "Hips", "Missing/Hips")] = new(X: 9f);
            var roots = new Dictionary<string, Slot> { ["clothing"] = source };
            var sources = VrchatSceneSetup.CaptureImportedObjects(roots);
            var paths = VrchatSceneSetup.CaptureImportedPaths(roots);
            VrchatSceneSetup.ApplyModelObjectTransforms(scaleAvatar, sources, paths);
            Check(sourceHip.LocalScale == new float3(1.05f, 1.2f, .9f) &&
                  sourceChest.LocalScale == new float3(1, .93f, 1.02f) &&
                  unscaled.Zip(Vertices(renderer)).Any(p => MathX.Distance(p.First, p.Second) > .00001f),
                "Authored bone scale deforms the skin, retains unspecified axes and rejects missing paths");
            await CheckPrefabBoneUnits(root, renderer, sourceHip, targetHip);
            float3[] before = Vertices(renderer);
            float3[] otherBefore = Vertices(untouched);
            float3 helperPosition = helper.GlobalPosition;
            float3 helperScale = helper.GlobalScale;
            var avatar = new VrchatAvatar();
            avatar.ModularMergeArmatures.Add(new() { SourceName = "Source", TargetName = "Target" });
            avatar.ModularMergeArmatures.Add(new() { SourceName = "Target", TargetName = "Final" });
            var trace = new VrchatMergeTrace(avatar, sources);
            await VrchatSceneSetup.ApplyModularAvatar(root, avatar, trace: trace);
            CheckMergeTrace(trace, root);
            Check(source.IsDestroyed && target.IsDestroyed && renderer.Bones[0] == finalHip &&
                  renderer.Bones[1] == finalChest && renderer.Bones[2] == helper,
                "Successive merges retain the surviving skin and helper identities");
            Check(MathX.Distance(helper.GlobalPosition, helperPosition) < 0.0001f &&
                  MathX.Distance(helper.GlobalScale, helperScale) < 0.0001f,
                $"Unmatched bones retain world pose: position {helper.GlobalPosition} vs {helperPosition}, scale {helper.GlobalScale} vs {helperScale}");
            Check(before.Zip(Vertices(renderer)).All(p => MathX.Distance(p.First, p.Second) < 0.0001f),
                $"Skinned vertices and blendshapes survive {sourceScale} -> {targetScale} -> 0.5");
            Check(untouched.Mesh.Target == provider && renderer.Mesh.Target != provider &&
                  otherBefore.Zip(Vertices(untouched)).All(p => MathX.Distance(p.First, p.Second) < 0.0001f) &&
                  MathF.Abs(renderer.BlendShapeWeights[0] - 0.35f) < 0.0001f,
                "Retargeting preserves shared source assets and initial expression weights");
            root.Destroy();
        }
    }

    private static void CheckMergeTrace(VrchatMergeTrace trace, Slot root)
    {
        string package = Path.GetTempFileName();
        string path = package + ".merges.json";
        try
        {
            trace.Write(root, package);
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var entries = json.RootElement.GetProperty("entries").EnumerateArray().ToArray();
            string Names(JsonElement entry, string key) =>
                string.Join("/", entry.GetProperty(key).EnumerateArray().Select(x => x.GetString()));
            var hip = entries.Single(x => Names(x, "sourcePath") == "Source/Hips");
            var helper = entries.Single(x => Names(x, "sourcePath") == "Source/Hips/Chest/Unmatched helper");
            Check(hip.GetProperty("action").GetString() == "merged" && Names(hip, "targetPath") == "Final/Hips" &&
                  hip.GetProperty("target").GetString() == entries.Single(x => Names(x, "sourcePath") == "Target/Hips")
                      .GetProperty("target").GetString() &&
                  helper.GetProperty("action").GetString() == "reparented" &&
                  Names(helper, "targetPath") == "Final/Hips/Chest/Unmatched helper",
                "Merge trace follows chained redirects and moved helpers to the final hierarchy");
        }
        finally
        {
            File.Delete(path);
            File.Delete(package);
        }
    }

    private static async Task CheckPrefabBoneUnits(Slot root, SkinnedMeshRenderer source, Slot sourceHip, Slot authoredHip)
    {
        var avatar = new VrchatAvatar { FbxGuid = "clothing", FbxImportScale = .01f };
        var copy = new VrchatMeshCopy("clothing", source.Slot.Name, "Copied clothing", true, true)
            { Transform = new VrchatPrefabTransform() };
        // A renamed prefab armature has an explicit identity but no matching FBX path.
        copy.BoneTargets[0] = new("clothing", authoredHip.Name, "Renamed/Hips", "prefab", 1);
        avatar.MeshCopies.Add(copy);
        var sources = new Dictionary<Slot, string> { [source.Slot] = "clothing", [sourceHip] = "clothing" };
        var slots = new Dictionary<string, Slot> { ["prefab:1"] = authoredHip };
        var build = VrchatSceneSetup.InstantiateMeshCopies(avatar, sources, _ => root,
            new Dictionary<Slot, string>(), slots);
        var skins = build.Bind();

        var renderer = root.FindChild(copy.Name).GetComponent<SkinnedMeshRenderer>();
        renderer.BlendShapeWeights[0] = source.BlendShapeWeights[0];
        await skins.SaveMeshes();
        var original = source.Mesh.Asset.Data;
        var raw = original.GetPosition(0) + original.BlendShapes.First().Frames.First().GetPositionDelta(0)
            * source.BlendShapeWeights[0];
        var expected = authoredHip.LocalPointToGlobal(original.GetBone(0).BindPose.TransformPoint3x4(raw) * .01f);
        var vertices = Vertices(renderer);
        float untouchedError = vertices.Skip(1).Zip(Vertices(source).Skip(1))
            .Max(pair => MathX.Distance(pair.First, pair.Second));
        Check(renderer.Bones[0] == authoredHip && MathX.Distance(expected, vertices[0]) < .00001f &&
              untouchedError < .00001f && renderer.BlendShapeWeights[0] == source.BlendShapeWeights[0],
            $"Prefab skin bind units: vertex={vertices[0]}, expected={expected}, untouched error={untouchedError}");
        renderer.Slot.Destroy();
    }

    private static void CheckPrimaryScaleOverrides(Slot parent)
    {
        foreach (bool retainedRoot in new[] { false, true })
        foreach (bool helpers in new[] { false, true })
        foreach (float units in new[] { .01f, 1f })
        {
            var root = parent.AddSlot("Primary scale override");
            var alignment = root.AddSlot("Import alignment");
            var wrapper = alignment.AddSlot("Primary");
            var modelRoot = retainedRoot ? wrapper.AddSlot("RootNode") : wrapper;
            var helper = helpers ? modelRoot.AddSlot("Armature_$AssimpFbx$_Scaling") : null;
            if (helper != null) helper.LocalScale = new float3(5, 6, 7);
            var armature = (helper ?? modelRoot).AddSlot("Armature");
            armature.LocalScale = new float3(2, 3, 4);
            var tip = armature.AddSlot("Tip");
            tip.LocalPosition = new float3(1, 2, 3);
            var roots = new Dictionary<string, Slot> { ["body"] = wrapper };
            var assembly = typeof(VrchatAvatar).Assembly;
            var converter = assembly.GetType("VrmToResonitePackage.Converter")!;
            var setup = assembly.GetType("VrmToResonitePackage.Vrchat.VrchatSceneSetup")!;
            var sources = setup.GetMethod("CaptureImportedObjects")!.Invoke(null, new object[] { roots });
            var paths = setup.GetMethod("CaptureImportedPaths")!.Invoke(null, new object[] { roots });
            var avatar = new VrchatAvatar { FbxGuid = "body", FbxImportScale = units,
                FbxTransformNodeName = retainedRoot ? "RootNode" : null,
                FbxLocalScale = new System.Numerics.Vector3(2, 3, 4) };
            avatar.ModelObjectScales[new("body", "Armature", retainedRoot ? "RootNode/Armature" : "Armature")] =
                new(X: 1f, Z: 1.05f);
            void Call(string name, params object[] args) => converter.GetMethod(name,
                BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args);
            Call("ApplyVrchatPrefabHierarchy", alignment, avatar, roots, sources, paths, null, null, null);
            Call("CollapsePrimaryFbxWrapper", alignment, avatar, roots, sources, paths);
            Call("RemoveImportAlignment", alignment, root, roots, sources, paths);
            // Oracle: authored node scale times prefab-root scale times FBX units.
            var expected = new float3(1, helpers ? 18 : 3, 1.05f) * new float3(2, 3, 4) * units;
            Check(MathX.Distance(armature.GlobalScale, expected) < .0001f &&
                  MathX.Distance(tip.GlobalPosition, new float3(1, 2, 3) * expected) < .0001f &&
                  (helper == null || helper.IsDestroyed),
                $"Primary scale retains units and placement: RootNode={retainedRoot}, helpers={helpers}, units={units}");
            root.Destroy();
        }
    }

    private static void CheckAdditionalScaleOverride(Slot parent)
    {
        var root = parent.AddSlot("Additional payload override");
        var wrapper = root.AddSlot("Accessory wrapper");
        var modelRoot = wrapper.AddSlot("RootNode");
        var payload = modelRoot.AddSlot("Payload");
        payload.LocalScale = new float3(2, 3, 4);
        var roots = new Dictionary<string, Slot> { ["accessory"] = wrapper };
        var assembly = typeof(VrchatAvatar).Assembly;
        var setup = assembly.GetType("VrmToResonitePackage.Vrchat.VrchatSceneSetup")!;
        var sources = setup.GetMethod("CaptureImportedObjects")!.Invoke(null, new object[] { roots });
        var paths = setup.GetMethod("CaptureImportedPaths")!.Invoke(null, new object[] { roots });
        var avatar = new VrchatAvatar { FbxGuid = "absent" };
        avatar.AdditionalFbxs.Add(new VrchatFbxAsset { Guid = "accessory", TransformNodeName = "RootNode",
            ImportScale = .01f, LocalScale = new System.Numerics.Vector3(2, 3, 4) });
        avatar.ModelObjectScales[new("accessory", "Payload", "RootNode/Payload")] = new(X: 1.05f);
        avatar.ModelObjectPoses[new("accessory", "Payload", "RootNode/Payload")] = new()
            { Position = { [0] = .37f }, Rotation = { [2] = 1f, [3] = 0f } };
        assembly.GetType("VrmToResonitePackage.Converter")!.GetMethod("ApplyVrchatPrefabHierarchy",
            BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null,
                new object[] { root, avatar, roots, sources, paths, null, null, null });
        Check(wrapper.IsDestroyed && MathX.Distance(payload.LocalScale, new float3(1.05f, 1, 1)) < .00001f &&
              MathX.Distance(payload.GlobalScale, new float3(.021f, .03f, .04f)) < .00001f,
            "Additional single-payload reset precedes authored scale overrides and preserves placement units");
        Check(Math.Abs(payload.LocalPosition.x - 37) < .0001f && Math.Abs(payload.LocalRotation.z - 1f) < .0001f &&
              Math.Abs(payload.LocalRotation.w) < .0001f,
            "Child pose overrides use the imported bone's units and local rotation");
        root.Destroy();
    }

    private static void CheckModelPlacement(Slot parent)
    {
        foreach (float bodyUnits in new[] { 0.01f, 1f, 0.5f })
        foreach (float clothingUnits in new[] { 0.01f, 1f })
        {
            var root = parent.AddSlot("Model unit boundary");
            var body = root.AddSlot("Body");
            var bodyNode = body.AddSlot("RootNode");
            bodyNode.LocalPosition = new float3(10, 20, 30);
            var clothing = root.AddSlot("Clothing");
            clothing.AddSlot("Payload");
            var avatar = new VrchatAvatar { FbxGuid = "body", FbxImportScale = bodyUnits };
            var additional = new VrchatFbxAsset
            {
                Guid = "clothing", ImportScale = clothingUnits,
                ParentFbxGuid = "body", ParentNodeName = "RootNode",
                LocalPosition = new System.Numerics.Vector3(0.1f, 0.2f, 0.3f),
                LocalScale = new System.Numerics.Vector3(0.75f),
            };
            additional.ParentTransforms.Add(new() { Key = "holder", Name = "Authored holder",
                LocalScale = new System.Numerics.Vector3(2f) });
            avatar.AdditionalFbxs.Add(additional);
            var roots = new Dictionary<string, Slot> { ["body"] = body, ["clothing"] = clothing };
            var converter = typeof(VrchatAvatar).Assembly.GetType("VrmToResonitePackage.Converter")!;
            converter.GetMethod("ApplyVrchatPrefabHierarchy", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { root, avatar, roots, new Dictionary<Slot, string>(),
                    new Dictionary<Slot, string>(), null, null, null });
            Check(MathX.Distance(clothing.GlobalScale, float3.One * (clothingUnits * 0.75f * 2f)) < 0.00001f &&
                  MathX.Distance(clothing.GlobalPosition - bodyNode.GlobalPosition, new float3(0.2f, 0.4f, 0.6f)) < 0.00001f,
                $"Model placement {clothingUnits} / {bodyUnits}: scale={clothing.GlobalScale}, offset={clothing.GlobalPosition - bodyNode.GlobalPosition}, parentScale={bodyNode.GlobalScale}");
            root.Destroy();
        }
    }

    private static void CheckNestedTransformParent(Slot parent)
    {
        var root = parent.AddSlot("FBX intermediate parent");
        var wrapper = root.AddSlot("Body");
        var model = wrapper.AddSlot("RootNode");
        model.LocalScale = float3.One * 2f;
        var armature = model.AddSlot("Armature");
        armature.LocalPosition = root.GlobalPosition;
        var avatar = new VrchatAvatar { FbxGuid = "body", FbxTransformNodeName = "Armature", FbxImportScale = .5f };
        var roots = new Dictionary<string, Slot> { ["body"] = wrapper };
        var converter = typeof(VrchatAvatar).Assembly.GetType("VrmToResonitePackage.Converter")!;
        converter.GetMethod("ApplyVrchatPrefabHierarchy", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { root, avatar, roots, new Dictionary<Slot, string>(),
                new Dictionary<Slot, string>(), null, null, null });
        Check(armature.Parent == model && MathX.Distance(armature.GlobalScale, root.GlobalScale) < .00001f &&
              MathX.Distance(armature.LocalScale, float3.One * .5f) < .00001f,
            "Applying the authored pose must retain the named transform's intermediate FBX parent");
        root.Destroy();
    }

    private static void CheckNestedPrimaryPlacement(Slot parent)
    {
        var root = parent.AddSlot("Nested primary FBX");
        var body = root.AddSlot("Body");
        var standWrapper = root.AddSlot("Stand wrapper");
        var stand = standWrapper.AddSlot("RootNode");
        var payload = stand.AddSlot("Platform");
        payload.LocalScale = float3.One * 7;
        var avatar = new VrchatAvatar { FbxGuid = "body", FbxImportScale = .5f,
            FbxParentFbxGuid = "stand", FbxParentNodeName = "RootNode",
            FbxLocalPosition = new(0, .3f, 0) };
        avatar.FbxParentTransforms.Add(new() { Key = "mount", Name = "Mount",
            LocalPosition = new(.1f, 0, 0), LocalScale = new(2) });
        // The instance and its synthetic source root may have the same display name.
        avatar.AdditionalFbxs.Add(new VrchatFbxAsset { Guid = "stand", InstanceName = "RootNode",
            TransformNodeName = "//RootNode", ImportScale = .01f });
        var roots = new Dictionary<string, Slot> { ["body"] = body, ["stand"] = standWrapper };
        var sources = VrchatSceneSetup.CaptureImportedObjects(roots);
        var paths = VrchatSceneSetup.CaptureImportedPaths(roots);
        typeof(VrchatAvatar).Assembly.GetType("VrmToResonitePackage.Converter")!
            .GetMethod("ApplyVrchatPrefabHierarchy", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { root, avatar, roots, sources, paths, null, null, null });
        Check(roots["stand"] == stand && body.Parent.Parent == stand && payload.LocalScale == float3.One &&
            MathX.Distance(root.GlobalPointToLocal(body.GlobalPosition), new float3(.1f, .6f, 0)) < .00001f &&
            MathX.Distance(body.GlobalScale / root.GlobalScale, float3.One) < .00001f,
            $"Nested primary model must use its parent's FBX units after the parent is placed: position={body.GlobalPosition}, scale={body.GlobalScale}, payload={payload.LocalScale}");
        root.Destroy();
    }

    private static float3[] Vertices(SkinnedMeshRenderer renderer)
    {
        var mesh = renderer.Mesh.Asset.Data;
        return Enumerable.Range(0, mesh.VertexCount).Select(index =>
        {
            float3 position = mesh.GetPosition(index) +
                mesh.BlendShapes.First().Frames.First().GetPositionDelta(index) * renderer.BlendShapeWeights[0];
            var binding = mesh.RawBoneBindings[index];
            float3 result = float3.Zero;
            for (int j = 0; j < 4; j++)
            {
                float weight = binding.GetWeight(j);
                if (weight == 0) continue;
                int bone = binding.GetBoneIndex(j);
                result += renderer.Bones[bone].LocalPointToGlobal(
                    mesh.GetBone(bone).BindPose.TransformPoint3x4(position)) * weight;
            }
            return result;
        }).ToArray();
    }

    private static async Task Wait(StaticMesh provider)
    {
        for (int i = 0; i < 7200; i++)
        {
            if (provider.IsAssetAvailable && provider.Asset?.Data != null) return;
            await default(NextUpdate);
        }
        throw new TimeoutException("Synthetic skin mesh did not load");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
