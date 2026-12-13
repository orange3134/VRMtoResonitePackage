using System.Reflection;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

internal static class ReviewRegressionChecks
{
    public static void Run(Func<string, string, string, string> asset, string regularCopy, string branchesGuid,
        string duplicateRootGuid)
    {
        var failures = new List<string>();
        void Case(string name, Action check)
        {
            try { check(); Console.WriteLine("PASS: Review regression: " + name); }
            catch (Exception error) { failures.Add(name); Console.WriteLine("FAIL: Review regression: " + name + " / " + error.GetBaseException().Message); }
        }
        void Require(bool value) { if (!value) throw new Exception("Assertion failed"); }
        const string baseGuid = "ab120000000000000000000000000001";
        const string variantGuid = "ab120000000000000000000000000002";
        const string outerGuid = "ab120000000000000000000000000003";
        string baseText = File.ReadAllText(regularCopy);
        string baseFile = asset("Assets/ReviewBase.prefab", baseGuid, baseText);
        string variantText = $"--- !u!1001 &99\nPrefabInstance:\n  m_SourcePrefab: {{guid: {baseGuid}}}\n";
        string variantFile = asset("Assets/ReviewVariant.prefab", variantGuid, variantText);
        Case("ambiguous baked face renderers retain strict prefab identity", () =>
        {
            const string meshGuid = "ab120000000000000000000000000010";
            const string prefabGuid = "ab120000000000000000000000000011";
            asset("Assets/AmbiguousBakedMesh.asset", meshGuid, "Mesh:\n  m_Name: Body\n");
            var scene = UnityScene.Parse(baseText);
            string sourceGuid = scene.RendererMesh(scene.MeshRenderers.Single()).Guid;
            string file = asset("Assets/AmbiguousBakedFace.prefab", prefabGuid,
                baseText.Replace(sourceGuid, meshGuid).Replace("Body_Base", "Body"));
            using var package = UnityPackage.Open(file);
            Require(new UnityModelFileIdResolver(package.ByGuid(branchesGuid)).RendererPathsUnder(0)
                .Count(path => path.EndsWith("/Body")) == 2);
            var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument(
                "lipSync: 3\nVisemeSkinnedMesh: {fileID: 2}\nVisemeBlendShapes: [Blink]\n") };
            var avatar = new VrchatAvatar { FbxGuid = branchesGuid };
            Call("ParseDescriptor", package, package.ReadScene(package.InputPrefab), descriptor, avatar, prefabGuid);
            Require(avatar.Visemes.Single().MeshTarget is { FbxGuid: null, PrefabGuid: prefabGuid, TransformFileId: 31 });
        });
        Case("explicitly cleared descriptor visemes produce no adapted bindings", () =>
        {
            using var package = UnityPackage.Open(baseFile);
            var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument("lipSync: 3\nVisemeSkinnedMesh: {fileID: 0}\nVisemeBlendShapes: [Blink]\n") };
            var avatar = new VrchatAvatar();
            Call("ParseDescriptor", package, package.ReadScene(package.InputPrefab), descriptor, avatar, baseGuid);
            Require(VrchatModelAdapter.ToAvatarModel(avatar).Expressions.Count == 0);
        });
        Case("descriptor face bindings retain the second same-named object identity", () =>
        {
            const string guid = "ab120000000000000000000000000009";
            string text = "--- !u!1 &1\nGameObject:\n  m_Name: Root\n--- !u!4 &2\nTransform:\n  m_GameObject: {fileID: 1}\n  m_Father: {fileID: 0}\n";
            foreach (int id in new[] { 10, 20 })
                text += $"\n--- !u!1 &{id}\nGameObject:\n  m_Name: Body\n--- !u!4 &{id + 1}\nTransform:\n  m_GameObject: {{fileID: {id}}}\n  m_Father: {{fileID: 2}}\n--- !u!137 &{id + 2}\nSkinnedMeshRenderer:\n  m_GameObject: {{fileID: {id}}}\n";
            string file = asset("Assets/RepeatedDescriptor.prefab", guid, text);
            using var package = UnityPackage.Open(file);
            var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument($"lipSync: 3\nVisemeSkinnedMesh: {{fileID: 22, guid: {guid}}}\nVisemeBlendShapes: [Blink]\nenableEyeLook: 1\ncustomEyeLookSettings:\n  eyelidType: 2\n  eyelidsSkinnedMesh: {{fileID: 22, guid: {guid}}}\n  eyelidsBlendshapes: 00000000\n") };
            var avatar = new VrchatAvatar();
            Call("ParseDescriptor", package, package.ReadScene(package.InputPrefab), descriptor, avatar, guid);
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.Expressions.Count == 2);
            foreach (var expression in model.Expressions)
            {
                int mesh = expression.Binds.Single().MeshIndex;
                int node = model.MeshToNodes[mesh].Single();
                Require(model.NodeTargets.TryGetValue(node, out var target) &&
                    target.PrefabGuid == guid && target.TransformFileId == 21);
            }
        });
        Case("same-named source renderers retain independent blendshape tables by path", () =>
        {
            var resolver = new UnityModelFileIdResolver(null);
            var scene = new Assimp.Scene();
            foreach (string branch in new[] { "Left", "Right" })
            {
                var mesh = new Assimp.Mesh("Body", Assimp.PrimitiveType.Triangle);
                mesh.MeshAnimationAttachments.Add(new Assimp.MeshAnimationAttachment { Name = branch + "Shape" });
                var node = new Assimp.Node("Body");
                node.MeshIndices.Add(scene.MeshCount);
                scene.Meshes.Add(mesh);
                typeof(UnityModelFileIdResolver).GetMethod("AddBlendShapeNames", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(resolver, new object[] { scene, node, "RootNode/" + branch + "/Body" });
            }
            Require(resolver.BlendShapeNamesByPath["RootNode/Left/Body"].Single() == "LeftShape" &&
                resolver.BlendShapeNamesByPath["RootNode/Right/Body"].Single() == "RightShape");
        });
        Case("custom eyes retain distinct transform identities and authored placements", () =>
        {
            const string guid = "ab120000000000000000000000000012";
            string text = "--- !u!1 &1\nGameObject:\n  m_Name: Avatar\n--- !u!4 &2\nTransform:\n  m_GameObject: {fileID: 1}\n  m_Father: {fileID: 0}\n";
            foreach (int id in new[] { 10, 20, 30 })
                text += $"--- !u!1 &{id}\nGameObject:\n  m_Name: Eye\n--- !u!4 &{id + 1}\nTransform:\n  m_GameObject: {{fileID: {id}}}\n  m_Father: {{fileID: 2}}\n";
            string file = asset("Assets/RepeatedEyes.prefab", guid, text);
            using var package = UnityPackage.Open(file);
            var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument(
                "enableEyeLook: 1\ncustomEyeLookSettings:\n  leftEye: {fileID: 21}\n  rightEye: {fileID: 31}\n") };
            var avatar = new VrchatAvatar();
            Call("ParseDescriptor", package, package.ReadScene(package.InputPrefab), descriptor, avatar, guid);
            Call("ParsePhysics", package, guid, avatar, null);
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.HumanBones["leftEye"] != model.HumanBones["rightEye"] &&
                model.NodeTargets[model.HumanBones["leftEye"]] is { PrefabGuid: guid, TransformFileId: 21 } &&
                model.NodeTargets[model.HumanBones["rightEye"]] is { PrefabGuid: guid, TransformFileId: 31 });
            Require(new[] { 21, 31 }.All(id => avatar.PhysicsPlacements.SelectMany(p => p.Transforms)
                .Any(t => t.Key == $"{guid}:{id}")));
        });
        Case("custom FBX eyes and humanoid Bone Proxy retain model paths", () =>
        {
            using var package = UnityPackage.Open(baseFile);
            long Id(string branch) => (long)typeof(UnityModelFileIdResolver)
                .GetMethod("Compute", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { "Transform", $"//RootNode/{branch}/Shared/Transform", 0 })!;
            var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument(
                $"enableEyeLook: 1\ncustomEyeLookSettings:\n  leftEye: {{fileID: {Id("Left")}, guid: {branchesGuid}}}\n  rightEye: {{fileID: {Id("Right")}, guid: {branchesGuid}}}\n") };
            var avatar = new VrchatAvatar { FbxGuid = branchesGuid };
            Call("ParseDescriptor", package, package.ReadScene(package.InputPrefab), descriptor, avatar, baseGuid);
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.NodeTargets[model.HumanBones["leftEye"]] is { } left && left.FbxGuid == branchesGuid &&
                left.Path == "RootNode/Left/Shared" &&
                model.NodeTargets[model.HumanBones["rightEye"]].Path == "RootNode/Right/Shared");
            const string proxyGuid = "ab120000000000000000000000000013";
            string file = asset("Assets/HumanoidProxy.prefab", proxyGuid,
                "--- !u!1 &1\nGameObject:\n  m_Name: Accessory\n--- !u!4 &2\nTransform:\n  m_GameObject: {fileID: 1}\n  m_Father: {fileID: 0}\n" +
                "--- !u!114 &3\nMonoBehaviour:\n  m_GameObject: {fileID: 1}\n  m_Script: {guid: 42581d8044b64899834d3d515ab3a144}\n  boneReference: 10\n  subPath: Shared\n");
            using var proxyPackage = UnityPackage.Open(file);
            avatar.HumanBones["head"] = "Left";
            Call("ParseModularAvatarComponents", proxyPackage, proxyGuid, avatar, null);
            var proxy = avatar.ModularBoneProxies.Single();
            Require(proxy.TargetBoneTarget.FbxGuid == branchesGuid && proxy.TargetBoneTarget.Path == "RootNode/Left" &&
                proxy.TargetPath == "Shared");
            string proxyText = File.ReadAllText(file);
            foreach (var (bone, name) in new[] { (24, "leftThumbMetacarpal"), (53, "rightLittleDistal") })
            {
                File.WriteAllText(file, proxyText.Replace("boneReference: 10", $"boneReference: {bone}")
                    .Replace("subPath: Shared", "subPath: ' '"));
                using var fingers = UnityPackage.Open(file);
                var fingerAvatar = new VrchatAvatar { FbxGuid = branchesGuid };
                fingerAvatar.HumanBones[name] = "Left";
                Call("ParseModularAvatarComponents", fingers, proxyGuid, fingerAvatar, null);
                var fingerProxy = fingerAvatar.ModularBoneProxies.Single();
                Require(fingerProxy.TargetBoneTarget.Path == "RootNode/Left" && fingerProxy.TargetPath == "");
            }
        });
        Case("FBX default weights preserve renderer ownership through parsing", () => DefaultBlendShapeChecks.Run(asset));
        Case("implicit model owners retain default PhysBone roots and collider space", () =>
        {
            const string guid = "ab120000000000000000000000000019";
            long left = UnityModelFileIdResolver.Compute("GameObject", "//RootNode/Left/Shared", 0);
            long right = UnityModelFileIdResolver.Compute("GameObject", "//RootNode/Right/Shared", 0);
            long rightTransform = UnityModelFileIdResolver.Compute("Transform", "//RootNode/Right/Shared/Transform", 0);
            string file = asset("Assets/ImplicitModelPhysics.prefab", guid, $$"""
--- !u!1 &1
GameObject:
  m_Name: Wrapper
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
--- !u!1001 &100
PrefabInstance:
  m_SourcePrefab: {guid: {{branchesGuid}}}
  m_Modification:
    m_TransformParent: {fileID: 2}
--- !u!1 &11 stripped
GameObject:
  m_CorrespondingSourceObject: {fileID: {{left}}, guid: {{branchesGuid}}}
  m_PrefabInstance: {fileID: 100}
--- !u!1 &12 stripped
GameObject:
  m_CorrespondingSourceObject: {fileID: {{right}}, guid: {{branchesGuid}}}
  m_PrefabInstance: {fileID: 100}
--- !u!114 &20
MonoBehaviour:
  m_GameObject: {fileID: 11}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 0}
  colliders:
  - {fileID: 21}
  - {fileID: 32}
--- !u!114 &21
MonoBehaviour:
  m_GameObject: {fileID: 12}
  m_Script: {fileID: -1631200402, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 0}
  position: {x: 0, y: 0.25, z: 0}
  radius: 0.00048828125
--- !u!4 &13 stripped
Transform:
  m_CorrespondingSourceObject: {fileID: {{rightTransform}}, guid: {{branchesGuid}}}
  m_PrefabInstance: {fileID: 100}
--- !u!1 &30
GameObject:
  m_Name: PB_Collider
--- !u!4 &31
Transform:
  m_GameObject: {fileID: 30}
  m_Father: {fileID: 13}
--- !u!114 &32
MonoBehaviour:
  m_GameObject: {fileID: 30}
  m_Script: {fileID: -1631200402, guid: 2a2c05204084d904aa4945ccff20d8e5}
  radius: 0
""");
            using var package = UnityPackage.Open(file);
            var avatar = new VrchatAvatar { FbxGuid = branchesGuid };
            Call("ParsePhysics", package, guid, avatar, null);
            var bone = avatar.PhysBones.Single();
            Require(bone.RootBoneTarget.Path == "RootNode/Left/Shared");
            var collider = bone.Colliders.Single(c => c.AttachBoneName == "Shared");
            Require(collider.AttachBoneTarget.Path == "RootNode/Right/Shared" && MathF.Abs(collider.Offset.Y - .25f) < 1e-6f);
            Require(collider.Radius == 1f / 2048);
            var helperCollider = bone.Colliders.Single(c => c.AttachBoneName == "PB_Collider");
            Require(helperCollider.Radius == .001f);
            var helper = helperCollider.AttachBoneTarget;
            Require(avatar.PhysicsPlacements.Single(p => p.Transforms.Last().Key == $"{helper.PrefabGuid}:{helper.TransformFileId}")
                .ParentNodePath == "RootNode/Right/Shared");
            const string taggedGuid = "ab120000000000000000000000000036";
            string taggedFile = asset("Assets/EditorOnlyModelPhysics.prefab", taggedGuid,
                File.ReadAllText(file).Replace("    m_TransformParent: {fileID: 2}", $$"""
    m_TransformParent: {fileID: 2}
    m_Modifications:
    - target: {fileID: {{right}}, guid: {{branchesGuid}}}
      propertyPath: m_TagString
      value: EditorOnly
"""));
            using var taggedPackage = UnityPackage.Open(taggedFile);
            using var taggedView = UnityPrefabInstances.CreateView(taggedPackage, taggedGuid, null);
            var visible = new VrchatAvatar { FbxGuid = branchesGuid };
            VrchatAvatarParser.CollectPrefabVisibility(taggedView, taggedGuid, visible);
            VrchatAvatarParser.ParsePhysics(taggedView, taggedGuid, visible);
            Require(visible.EditorOnlyModelPaths[branchesGuid].Contains("RootNode/Right/Shared"));
            Require(visible.PhysBones.Single().RootBoneTarget.Path == "RootNode/Left/Shared");
            Require(visible.PhysBones.Single().Colliders.Count == 0);
            const string legacyGuid = "ab120000000000000000000000000029";
            VrchatAvatar ReadColliderCase(string modelGuid, long parentId, bool enabled = true, bool referenced = true,
                long? colliderRoot = null)
            {
                string text = File.ReadAllText(file).ReplaceLineEndings("\n")
                    .Replace(branchesGuid, modelGuid).Replace($"fileID: {rightTransform},", $"fileID: {parentId},");
                if (!enabled) text = text.Replace("--- !u!114 &32\nMonoBehaviour:", "--- !u!114 &32\nMonoBehaviour:\n  m_Enabled: 0");
                if (!referenced) text = text.Replace("  - {fileID: 32}", "");
                if (colliderRoot.HasValue)
                    text = text.Replace("  rootTransform: {fileID: 0}\n  position:",
                        $"  rootTransform: {{fileID: {colliderRoot}, guid: {modelGuid}}}\n  position:");
                string prefab = asset("Assets/LegacyPhysicsParent.prefab", legacyGuid, text);
                using var input = UnityPackage.Open(prefab);
                var model = new VrchatAvatar { FbxGuid = modelGuid };
                Call("ParsePhysics", input, legacyGuid, model, null);
                return model;
            }
            VrchatPhysicsPlacement ColliderParent(string modelGuid, long parentId)
            {
                var model = ReadColliderCase(modelGuid, parentId);
                var target = model.PhysBones.Single().Colliders.Single(c => c.AttachBoneName == "PB_Collider").AttachBoneTarget;
                Require(target.PrefabGuid == legacyGuid && target.TransformFileId == 31);
                return model.PhysicsPlacements.Single(p => p.Transforms.Last().Key == $"{legacyGuid}:31");
            }
            var legacyParent = ColliderParent(branchesGuid, 400042);
            Require(legacyParent.ParentFbxGuid == branchesGuid && legacyParent.ParentName == "Shared" && legacyParent.ParentNodePath == null);
            Require(ColliderParent(branchesGuid, 400044).ParentNodePath == "RootNode/Right/RootNode");
            Require(ColliderParent(duplicateRootGuid, 400000).ParentNodePath == "");
            try
            {
                ColliderParent(duplicateRootGuid, 400044);
                throw new Exception("An ambiguous collider parent was accepted as the model root.");
            }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException cause &&
                cause.Message.Contains("400044")) { }

            foreach (bool referenced in new[] { false, true })
            {
                var model = ReadColliderCase(duplicateRootGuid, 400044, enabled: !referenced, referenced: referenced);
                var parsed = model.PhysBones.Single();
                Require(parsed.Colliders.Count == (referenced ? 2 : 1) &&
                    VrchatModelAdapter.ToAvatarModel(model).SpringColliders.Count == 1 &&
                    !model.PhysicsPlacements.Any(p => p.Transforms.Any(t => t.Key == $"{legacyGuid}:31")));
            }
            var ambiguous = ReadColliderCase(duplicateRootGuid, 400000, referenced: false, colliderRoot: 400044);
            Require(ambiguous.PhysBones.Single().Colliders.Count == 0);
            var child = ReadColliderCase(branchesGuid, 400000, referenced: false, colliderRoot: 400044);
            Require(child.PhysBones.Single().Colliders.Single().AttachBoneTarget.Path == "RootNode/Right/RootNode");
            var root = ReadColliderCase(duplicateRootGuid, 400000, referenced: false, colliderRoot: 400000);
            Require(root.PhysBones.Single().Colliders.Single().AttachBoneTarget.Path == "");
        });
        Case("humanoid bones retain primary model identity through adaptation", () =>
        {
            using var source = UnityPackage.Open(baseFile);
            const string guid = "ab120000000000000000000000000014";
            string file = asset("Assets/HumanoidIdentity.fbx", guid, File.ReadAllText(source.ByGuid(branchesGuid).DiskPath));
            File.AppendAllText(file + ".meta", "\nModelImporter:\n  humanDescription:\n    human:\n    - boneName: Left\n      humanName: Head\n    - boneName: Shared\n      humanName: Neck\n");
            using var package = UnityPackage.Open(baseFile);
            var avatar = new VrchatAvatar { FbxGuid = guid };
            Call("ParseHumanoid", package, avatar);
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.NodeTargets[model.HumanBones["head"]] is { FbxGuid: guid, Path: "RootNode/Left" } &&
                model.NodeTargets[model.HumanBones["neck"]] is { FbxGuid: guid, Name: "Shared", Path: null });
            avatar.HumanBoneTargets.Clear();
            model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.NodeTargets[model.HumanBones["head"]] is { FbxGuid: guid, Name: "Left" });
        });
        Case("authored lowercase root excludes only its own branch", () =>
        {
            using var source = UnityPackage.Open(baseFile);
            const string guid = "ab120000000000000000000000000008";
            asset("Assets/AuthoredRoot.fbx", guid, File.ReadAllText(source.ByGuid(branchesGuid).DiskPath)
                .Replace("Model::Left", "Model::root"));
            using var package = UnityPackage.Open(baseFile);
            var resolver = new UnityModelFileIdResolver(package.ByGuid(guid));
            long Id(string type, string path) => (long)typeof(UnityModelFileIdResolver)
                .GetMethod("Compute", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { type, path, 0 })!;
            long go = Id("GameObject", "//RootNode/root");
            Require(resolver.NodePathsUnder(go).Count() == 3 &&
                resolver.RendererPathsUnder(go).Single().EndsWith("/root/Shared/Body"));
            var avatar = new VrchatAvatar();
            VrchatAvatarParser.ExcludeEditorOnlySubtree(package, guid, go, new(), new(), avatar);
            Require(!avatar.EditorOnlyFbxGuids.Contains(guid));
            var bone = VrchatAvatarParser.ResolveCopiedBoneTarget(package, guid, Id("Transform", "//RootNode/root/Transform"), guid);
            Require(bone.Path.EndsWith("/root"));
        });
        Case("copied blendshape tables cannot overwrite primary blink", () =>
        {
            using var package = UnityPackage.Open(baseFile);
            var scene = package.ReadScene(package.InputPrefab);
            var smr = scene.MeshRenderers.Single();
            string guid = scene.RendererMesh(smr).Guid;
            var resolver = package.ModelFileIds(guid);
            string sourceName = resolver.ResolveName(scene.RendererMesh(smr).FileID.Value);
            const string sourcePath = "RootNode/Clothing/Body";
            ((Dictionary<long, HashSet<string>>)typeof(UnityModelFileIdResolver)
                .GetField("_nodePathsById", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(resolver)!)
                [scene.RendererMesh(smr).FileID.Value] = new() { sourcePath };
            ((Dictionary<string, IReadOnlyList<string>>)resolver.BlendShapeNames)[sourceName] = new[] { "Shrink" };
            ((Dictionary<string, IReadOnlyList<string>>)resolver.BlendShapeNamesByPath)
                [sourcePath] = new[] { "Shrink" };
            string name = scene.ResolveGameObjectName(smr.FileId);
            var avatar = new VrchatAvatar { Blink = new VrchatBlink { MeshGameObjectName = name, BlendShapeIndex = 0 } };
            avatar.FbxBlendShapeNames[name] = new[] { "Blink" };
            VrchatAvatarParser.CollectAuthoredMeshCopy(package, baseGuid, scene, smr, avatar);
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            var bind = model.Expressions.Single(e => e.Preset == "blink").Binds.Single();
            Require(bind.Target is MorphTarget.Named("Blink"));
            var copy = avatar.MeshCopies.Single();
            Require(avatar.BlendShapeNamesFor(guid, name, copy.Transform.GameObjectKey).Single() == "Shrink");
            ((Dictionary<string, IReadOnlyList<string>>)resolver.BlendShapeNames)[sourceName] = new[] { "Other branch shape" };
            avatar.MeshCopies.Clear();
            VrchatAvatarParser.CollectAuthoredMeshCopy(package, baseGuid, scene, smr, avatar);
            Require(avatar.MeshCopies.Single().BlendShapeNames.Single() == "Shrink");
            avatar.ModelBlendShapeNames[new VrchatGameObjectReference("primary", name)] = new[] { "Blink" };
            avatar.ModelBlendShapeNames[new VrchatGameObjectReference(guid, name)] = new[] { "Shrink" };
            Require(avatar.BlendShapeNamesFor("primary", name).Single() == "Blink" &&
                avatar.BlendShapeNamesFor(guid, name).Single() == "Shrink" &&
                avatar.BlendShapeNamesFor("unresolved", name) == null);
            var reference = UnityYaml.ParseFlatDocument($"mesh: {{fileID: {smr.FileId}}}")["mesh"];
            string blink = VrchatAvatarParser.ResolveReferencedBlendShape(package, scene, reference, 0, new());
            Require(blink == "Shrink");
            avatar.Blink.BlendShapeName = blink;
            model = VrchatModelAdapter.ToAvatarModel(avatar);
            bind = model.Expressions.Single(e => e.Preset == "blink").Binds.Single();
            Require(bind.Target is MorphTarget.Named("Shrink"));
        });
        Case("selected subtree rebases local skeleton without mutating source", () =>
        {
            const string nestedGuid = "ab120000000000000000000000000007";
            string nested = asset("Assets/ReviewNested.prefab", nestedGuid,
                baseText.Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 802}") +
                "\n--- !u!1 &801\nGameObject:\n  m_Name: Container\n--- !u!4 &802\nTransform:\n  m_GameObject: {fileID: 801}\n  m_Father: {fileID: 0}\n");
            using var source = UnityPackage.Open(nested);
            var scene = source.ReadScene(source.InputPrefab);
            using var view = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
                .GetMethod("CreateView")!.Invoke(null, new object[] { source, nestedGuid,
                    scene.GameObjects.Where(go => go.FileId != 801).Select(go => go.FileId).ToHashSet() })!;
            var bone = VrchatAvatarParser.ResolveCopiedBoneTarget(view, nestedGuid, 31, branchesGuid);
            Require(bone?.Path == "Body_Base" && scene.Doc(33).Root["m_Father"].FileID == 802);
        });
        foreach (string modelGuid in new[] { branchesGuid, null })
        Case("same-path authored physics identities " + modelGuid, () =>
        {
            var avatar = new VrchatAvatar();
            foreach (long id in new[] { 31L, 41L })
                avatar.PhysBones.Add(new VrchatPhysBone { RootBoneName = "Shared",
                    RootBoneTarget = new VrchatBoneTarget(modelGuid, "Shared", "Shared", baseGuid, id) });
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.SpringChains.SelectMany(c => c.RootNodes).Distinct().Count() == 2 &&
                model.NodeTargets.Values.Select(t => t.TransformFileId).ToHashSet().SetEquals(new[] { 31L, 41L }));
        });
        VrchatAvatar Copies(string file)
        {
            using var package = UnityPackage.Open(file);
            var avatar = new VrchatAvatar();
            Call("ParseRenderers", package, package.InputPrefab.Guid, avatar);
            return avatar;
        }
        Case("unpacked variant replaces same-named template", () =>
            Require(Copies(variantFile).MeshCopies.Single().ReplaceSourceRenderer));

        Case("authored copy retains a separately instantiated FBX renderer", () =>
        {
            var scene = UnityScene.Parse(baseText);
            string modelGuid = scene.RendererMesh(scene.MeshRenderers.Single()).Guid;
            string composed = asset("Assets/ReviewOuter.prefab", outerGuid, variantText +
                $"\n--- !u!1001 &101\nPrefabInstance:\n  m_SourcePrefab: {{guid: {modelGuid}}}\n");
            using var package = UnityPackage.Open(composed);
            using var view = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
                .GetMethod("CreateView")!.Invoke(null, new object[] { package, outerGuid, null })!;
            var parsed = new VrchatAvatar();
            Call("ParseRenderers", view, outerGuid, parsed);
            var copy = parsed.MeshCopies.Single();
            string intactModel = view.ReadScene(view.InputPrefab).Doc(101).Root["m_SourcePrefab"].Guid;
            Require(copy.FbxGuid != intactModel && view.ByGuid(copy.FbxGuid).SourceGuid == modelGuid &&
                view.ByGuid(intactModel).SourceGuid == modelGuid && view.ByGuid(copy.FbxGuid).IsMeshTemplate &&
                !view.ByGuid(intactModel).IsMeshTemplate);
            Call("AddAdditionalFbx", view, parsed, copy.FbxGuid, null);
            Require(parsed.AdditionalFbxs.Single().IsMeshTemplate);
        });

        Case("scene-local copied bone reference", () =>
        {
            const string sceneGuid = "ab120000000000000000000000000004";
            asset("Assets/ReviewScene.unity", sceneGuid, baseText);
            using var package = UnityPackage.Open(baseFile);
            var bone = VrchatAvatarParser.ResolveCopiedBoneTarget(package, sceneGuid, 31, branchesGuid);
            Require(bone?.Name == "Body_Base" && bone.Path == "Body_Base");
        });

        Case("same-named copies retain separate material records", () =>
        {
            var scene = UnityScene.Parse(baseText);
            var mesh = scene.RendererMesh(scene.MeshRenderers.Single());
            string Renderer(long id, string material) => $$"""

--- !u!1 &{{id}}
GameObject:
  m_Name: Shared
  m_IsActive: {{(id == 501 ? 0 : 1)}}
--- !u!4 &{{id + 1}}
Transform:
  m_GameObject: {fileID: {{id}}}
  m_Father: {fileID: 0}
--- !u!137 &{{id + 2}}
SkinnedMeshRenderer:
  m_GameObject: {fileID: {{id}}}
  m_Mesh: {guid: {{mesh.Guid}}, fileID: {{mesh.FileID}}}
  m_Materials:
  - {guid: {{material}}}
""";
            string file = asset("Assets/ReviewMaterials.prefab", "ab120000000000000000000000000005",
                Renderer(501, "materialA") + Renderer(601, "materialB"));
            var parsed = Copies(file);
            Require(parsed.RendererMaterials.Count == 2 &&
                parsed.RendererMaterials.Select(r => r.PrefabObjectKey).Distinct().Count() == 2 &&
                parsed.RendererMaterials.SelectMany(r => r.MaterialGuids).ToHashSet().SetEquals(new[] { "materialA", "materialB" }));
            using var package = UnityPackage.Open(file);
            var authoredScene = package.ReadScene(package.InputPrefab);
            parsed.FbxGuid = mesh.Guid;
            Call("ParseInactiveGameObjects", authoredScene, authoredScene.GameObjects.Select(go => go.FileId).ToHashSet(),
                parsed, package.InputPrefab.Guid);
            Require(parsed.MeshCopies.Count(c => c.Active) == 1 && parsed.InactiveGameObjects.Count == 0);
            foreach (bool bothExcluded in new[] { false, true })
            {
                File.WriteAllText(file, Renderer(501, "materialA").Replace("m_Name: Shared", "m_Name: Shared\n  m_TagString: EditorOnly") +
                    Renderer(601, "materialB").Replace("m_Name: Shared", "m_Name: Shared\n  m_TagString: " + (bothExcluded ? "EditorOnly" : "Untagged")));
                string taggedWrapper = asset("Assets/ReviewTaggedWrapper.prefab", "ab120000000000000000000000000006", """
--- !u!1001 &100
PrefabInstance:
  m_SourcePrefab: {guid: ab120000000000000000000000000005}
  m_Modification:
    m_Modifications:
    - target: {guid: ab120000000000000000000000000005, fileID: 503}
      propertyPath: m_Materials.Array.data[0]
      objectReference: {guid: excludedOverride}
""");
                using var taggedPackage = UnityPackage.Open(taggedWrapper);
                var tagged = new VrchatAvatar();
                typeof(VrchatAvatarParser).GetMethod("CollectPrefabVisibility", BindingFlags.NonPublic | BindingFlags.Static,
                    new[] { typeof(UnityPackage), typeof(string), typeof(VrchatAvatar) })!
                    .Invoke(null, new object[] { taggedPackage, taggedPackage.InputPrefab.Guid, tagged });
                Call("ParseRenderers", taggedPackage, taggedPackage.InputPrefab.Guid, tagged);
                Require(tagged.MeshCopies.Count == (bothExcluded ? 0 : 1) &&
                    tagged.ShouldKeepRenderer(mesh.Guid, "Shared") == !bothExcluded &&
                    tagged.RendererMaterials.Count == (bothExcluded ? 0 : 1) &&
                    tagged.RendererMaterials.All(r => r.MaterialGuids.Single() == "materialB"));
            }
        });

        Case("copy retains enclosing translated and rotated attachment", () =>
        {
            string composed = asset("Assets/ReviewOuter.prefab", outerGuid, variantText.Replace(
                $"  m_SourcePrefab: {{guid: {baseGuid}}}", $"  m_SourcePrefab: {{guid: {baseGuid}}}\n  m_Modification:\n    m_TransformParent: {{fileID: 502}}") + """

--- !u!1 &501
GameObject:
  m_Name: Attachment
--- !u!4 &502
Transform:
  m_GameObject: {fileID: 501}
  m_Father: {fileID: 0}
  m_LocalPosition: {x: 7, y: 8, z: 9}
  m_LocalRotation: {x: 0, y: 0, z: 1, w: 0}
  m_LocalScale: {x: 2, y: 2, z: 2}
""");
            var parents = Copies(composed).MeshCopies.Single().ParentTransforms;
            Require(parents.Count == 2 && parents[0].Name == "Attachment" &&
                parents[0].LocalPosition.X == 7 && parents[0].LocalRotation.Z == 1 && parents[1].Name == "CopyParent");
        });

        foreach (bool explicitAlias in new[] { false, true })
        Case("outer renderer, GameObject and transform aliases " + explicitAlias, () =>
        {
            long rendererId = explicitAlias ? 900 : 2 ^ 99;
            long transformId = explicitAlias ? 901 : 31 ^ 99;
            long parentId = explicitAlias ? 902 : 32 ^ 99;
            string aliases = explicitAlias ?
                $"\n--- !u!23 &900 stripped\nMeshRenderer:\n  m_CorrespondingSourceObject: {{guid: {baseGuid}, fileID: 2}}\n  m_PrefabInstance: {{fileID: 99}}\n" +
                $"--- !u!4 &901 stripped\nTransform:\n  m_CorrespondingSourceObject: {{guid: {baseGuid}, fileID: 31}}\n  m_PrefabInstance: {{fileID: 99}}\n" +
                $"--- !u!1 &902 stripped\nGameObject:\n  m_CorrespondingSourceObject: {{guid: {baseGuid}, fileID: 32}}\n  m_PrefabInstance: {{fileID: 99}}\n" : "";
            File.WriteAllText(variantFile, variantText + aliases);
            string outer = asset("Assets/ReviewOuter.prefab", outerGuid, $$"""
--- !u!1001 &199
PrefabInstance:
  m_SourcePrefab: {guid: {{variantGuid}}}
  m_Modification:
    m_Modifications:
    - target: {guid: {{variantGuid}}, fileID: {{rendererId}}}
      propertyPath: m_Enabled
      value: 0
    - target: {guid: {{variantGuid}}, fileID: {{transformId}}}
      propertyPath: m_LocalPosition.x
      value: 42
    - target: {guid: {{variantGuid}}, fileID: {{parentId}}}
      propertyPath: m_IsActive
      value: 1
""");
            var copy = Copies(outer).MeshCopies.Single();
            Require(!copy.Enabled && copy.Transform.LocalPosition.X == 42 && copy.ParentTransforms.Single().Active);
        });

        Case("same-named model tags retain independent identities", () =>
        {
            long Id(string path) => (long)typeof(UnityModelFileIdResolver).GetMethod("Compute", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { "GameObject", path, 0 })!;
            string tags = asset("Assets/ReviewOuter.prefab", outerGuid, $$"""
--- !u!1001 &100
PrefabInstance:
  m_SourcePrefab: {guid: {{branchesGuid}}}
  m_Modification:
    m_Modifications:
    - target: {guid: {{branchesGuid}}, fileID: {{Id("//RootNode/Left/Shared")}}}
      propertyPath: m_TagString
      value: EditorOnly
    - target: {guid: {{branchesGuid}}, fileID: {{Id("//RootNode/Right/Shared")}}}
      propertyPath: m_TagString
      value: Untagged
""");
            using var package = UnityPackage.Open(tags);
            var avatar = new VrchatAvatar();
            typeof(VrchatAvatarParser).GetMethod("CollectPrefabVisibility", BindingFlags.NonPublic | BindingFlags.Static,
                new[] { typeof(UnityPackage), typeof(string), typeof(VrchatAvatar) })!.Invoke(null, new object[] { package, outerGuid, avatar });
            Require(avatar.EditorOnlyModelPaths.TryGetValue(branchesGuid, out var paths) &&
                paths.Any(p => p.EndsWith("Left/Shared")) && paths.All(p => !p.Contains("Right/Shared")));
        });

        Case("repeated prefab physics retains model identity through adaptation", () =>
        {
            File.WriteAllText(baseFile, baseText + $$"""

--- !u!114 &777
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 31}
""");
            string repeated = asset("Assets/ReviewOuter.prefab", outerGuid, variantText +
                $"\n--- !u!1001 &100\nPrefabInstance:\n  m_SourcePrefab: {{guid: {baseGuid}}}\n");
            using var source = UnityPackage.Open(repeated);
            using var view = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
                .GetMethod("CreateView")!.Invoke(null, new object[] { source, outerGuid, null })!;
            var avatar = new VrchatAvatar();
            Call("ParsePhysics", view, outerGuid, avatar, null!);
            var model = VrchatModelAdapter.ToAvatarModel(avatar);
            Require(model.SpringChains.Count == 2 && model.SpringChains.SelectMany(c => c.RootNodes).Distinct().Count() == 2);
        });
        if (failures.Count > 0) throw new Exception("Review regressions failed: " + string.Join(", ", failures));
    }

    private static object Call(string method, params object[] args) => typeof(VrchatAvatarParser)
        .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args);
}
