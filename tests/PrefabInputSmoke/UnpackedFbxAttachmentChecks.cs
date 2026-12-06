using System.Collections;
using System.Reflection;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class UnpackedFbxAttachmentChecks
{
    public static void Run(Func<string, string, string, string> asset, string fbx, string prefab, string bodyGuid)
    {
        const string accessoryGuid = "ba171717171717171717171717171717";
        asset("Assets/AttachedModel.fbx", accessoryGuid, fbx);
        string input = asset("Assets/AttachedModel.prefab", "ba181818181818181818181818181818", prefab + $$"""

--- !u!1001 &500
PrefabInstance:
  m_Modification:
    m_TransformParent: {fileID: 151}
    m_Modifications: []
  m_SourcePrefab: {fileID: 100100000, guid: {{accessoryGuid}}}
""");
        using var package = UnityPackage.Open(input);
        var (parentGuid, parents) = AccessoryParent(package);
        if (parentGuid != bodyGuid ||
            parents.Count != 2 || parents[0].ImportedBone?.Path != "Left/Shared" ||
            parents[0].ImportedBone.TransformFileId != 121 || parents[1].Name != "Attachment")
            throw new Exception("An attached FBX must reuse the exact unpacked body bone and retain only new attachment ancestors.");
        if (parents[0].Active)
            throw new Exception("Attached FBX lost the authored inactive bone state.");
        Console.WriteLine("PASS: FBX instance attachment and copied skin share the unpacked skeleton identity and unit context");

        const string physicsGuid = "ba191919191919191919191919191919";
        const string physics = """
--- !u!1 &1
GameObject:
  m_Name: PB_Collider
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
  m_LocalPosition: {x: 0, y: 0.02, z: 0}
--- !u!114 &3
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  colliders:
  - {fileID: 4}
--- !u!114 &4
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: -1631200402, guid: 2a2c05204084d904aa4945ccff20d8e5}
  radius: 0.01
--- !u!33 &5
MeshFilter:
  m_GameObject: {fileID: 1}
  m_Mesh: {fileID: 10207, guid: 0000000000000000e000000000000000}
--- !u!23 &6
MeshRenderer:
  m_GameObject: {fileID: 1}
""";
        asset("Assets/NestedCollider.prefab", physicsGuid, physics);
        static string Attach(string childGuid, long parentId, long instanceId = 500) => "\n" + $$"""
--- !u!1001 &{{instanceId}}
PrefabInstance:
  m_Modification:
    m_TransformParent: {fileID: {{parentId}}}
  m_SourcePrefab: {fileID: 100100000, guid: {{childGuid}}}
""";
        // The intermediate prefab has the same path as a body bone, but contains no skeleton.
        const string mountGuid = "ba212121212121212121212121212121";
        const string mount = """
--- !u!1 &10
GameObject:
  m_Name: Mount
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 0}
--- !u!1 &20
GameObject:
  m_Name: Left
--- !u!4 &21
Transform:
  m_GameObject: {fileID: 20}
  m_Father: {fileID: 11}
--- !u!1 &30
GameObject:
  m_Name: Shared
--- !u!4 &31
Transform:
  m_GameObject: {fileID: 30}
  m_Father: {fileID: 21}
""";
        const string outerGuid = "ba202020202020202020202020202020";
        string nested = asset("Assets/UnpackedWithCollider.prefab", outerGuid, prefab + Attach(mountGuid, 151));
        string[] attachedPath = ["Shared", "Attachment", "Mount", "Left", "Shared", "PB_Collider"];
        asset("Assets/ColliderMount.prefab", mountGuid, mount + Attach(physicsGuid, 31) + Attach(accessoryGuid, 31, 700));
        CheckMount(nested, outerGuid, attachedPath, withModel: true);
        asset("Assets/ColliderMount.prefab", mountGuid, mount + "\n" + physics.Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 31}"));
        CheckMount(nested, outerGuid, attachedPath);

        // A renderer in another prefab can explicitly bind the nested Transform
        // through a stripped alias. That bone still belongs to the imported skeleton.
        string bound = asset("Assets/BoundNestedBones.prefab", "ba222222222222222222222222222222",
            prefab.Replace("- {fileID: 121}", "- {fileID: 501}") + Attach(mountGuid, 101) + $$"""

--- !u!4 &501 stripped
Transform:
  m_CorrespondingSourceObject: {fileID: 31, guid: {{mountGuid}}}
  m_PrefabInstance: {fileID: 500}
""");
        CheckMount(bound, mountGuid, ["Shared", "PB_Collider"]);
        Console.WriteLine("PASS: Nested and unpacked collider prefabs share their mesh attachment and respect explicit skin bones");

        (string Guid, List<VrchatPrefabTransform> Transforms) AccessoryParent(UnityPackage source)
        {
            var placements = (IDictionary)typeof(VrchatAvatarParser)
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Single(m => m.Name == "CollectFbxPlacements" && m.GetParameters().Length == 3)
                .Invoke(null, new object[] { source, source.InputPrefab.Guid, bodyGuid })!;
            var placement = placements[accessoryGuid]!;
            if (placement.GetType().GetField("ParentNodeName")!.GetValue(placement) != null)
                throw new Exception("A local prefab attachment must not be looked up by name inside the imported FBX.");
            return ((string)placement.GetType().GetField("ParentFbxGuid")!.GetValue(placement)!,
                (List<VrchatPrefabTransform>)placement.GetType().GetProperty("ParentTransforms")!.GetValue(placement)!);
        }

        void CheckMount(string path, string boneOwner, string[] expectedPath, bool withModel = false)
        {
            using var source = UnityPackage.Open(path);
            using var nestedPackage = UnityPrefabInstances.CreateView(source, source.InputPrefab.Guid, null);
            var avatar = new VrchatAvatar { FbxGuid = bodyGuid };
            typeof(VrchatAvatarParser).GetMethod("ParseRenderers", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { nestedPackage, nestedPackage.InputPrefab.Guid, avatar });
            typeof(VrchatAvatarParser).GetMethod("ParsePhysics", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { nestedPackage, nestedPackage.InputPrefab.Guid, avatar, null });
            var collider = avatar.PhysBones.Single().Colliders.Single().AttachBoneTarget;
            var hierarchy = avatar.PhysicsPlacements.Single(p => p.Transforms.Last().Key == $"{collider.PrefabGuid}:{collider.TransformFileId}");
            var bone = hierarchy.Transforms[0].ImportedBone;
            if (hierarchy.ParentFbxGuid != bodyGuid || bone?.Path != "Left/Shared" || bone.PrefabGuid != boneOwner ||
                !hierarchy.Transforms.Select(t => t.Name).SequenceEqual(expectedPath))
                throw new Exception($"Nested collider must use the unpacked FBX bone and its units, got {hierarchy.ParentFbxGuid}/" +
                    string.Join("/", hierarchy.Transforms.Select(t => t.Name)));
            var mesh = avatar.MeshCopies.Single(m => m.BuiltInSphere);
            if (mesh.ParentFbxGuid != bodyGuid || mesh.ParentTransforms[0].ImportedBone != bone ||
                !mesh.ParentTransforms.Select(t => t.Key).Append(mesh.Transform.Key).SequenceEqual(hierarchy.Transforms.Select(t => t.Key)))
                throw new Exception("Mesh and collider on the same object must share the imported parent and prefab transforms.");
            if (withModel)
            {
                var model = AccessoryParent(nestedPackage);
                if (model.Guid != bodyGuid || !model.Transforms.Select(t => t.Key).SequenceEqual(mesh.ParentTransforms.Select(t => t.Key)))
                    throw new Exception("An FBX beside the collider lost their common enclosing prefab or skeleton parent.");
            }
        }
    }
}
