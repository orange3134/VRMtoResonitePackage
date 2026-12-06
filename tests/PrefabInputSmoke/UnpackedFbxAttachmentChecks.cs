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
        var placements = (IDictionary)typeof(VrchatAvatarParser)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == "CollectFbxPlacements" && m.GetParameters().Length == 3)
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, bodyGuid })!;
        var placement = placements[accessoryGuid]!;
        var parents = (List<VrchatPrefabTransform>)placement.GetType().GetProperty("ParentTransforms")!.GetValue(placement)!;
        if ((string)placement.GetType().GetField("ParentFbxGuid")!.GetValue(placement)! != bodyGuid ||
            parents.Count != 2 || parents[0].ImportedBone?.Path != "Left/Shared" ||
            parents[0].ImportedBone.TransformFileId != 121 || parents[1].Name != "Attachment")
            throw new Exception("An attached FBX must reuse the exact unpacked body bone and retain only new attachment ancestors.");
        if (parents[0].Active)
            throw new Exception("Attached FBX lost the authored inactive bone state.");
        Console.WriteLine("PASS: FBX instance attachment and copied skin share the unpacked skeleton identity and unit context");

        const string physicsGuid = "ba191919191919191919191919191919";
        asset("Assets/NestedCollider.prefab", physicsGuid, """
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
""");
        static string Attach(string childGuid, long parentId) => "\n" + $$"""
--- !u!1001 &500
PrefabInstance:
  m_Modification:
    m_TransformParent: {fileID: {{parentId}}}
  m_SourcePrefab: {fileID: 100100000, guid: {{childGuid}}}
""";
        // The intermediate prefab has the same path as a body bone, but contains no skeleton.
        const string mountGuid = "ba212121212121212121212121212121";
        asset("Assets/ColliderMount.prefab", mountGuid, """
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
""" + Attach(physicsGuid, 31));
        string nested = asset("Assets/UnpackedWithCollider.prefab", "ba202020202020202020202020202020", prefab + Attach(mountGuid, 151));
        using var nestedPackage = UnityPackage.Open(nested);
        var avatar = new VrchatAvatar { FbxGuid = bodyGuid };
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { nestedPackage, nestedPackage.InputPrefab.Guid, avatar });
        typeof(VrchatAvatarParser).GetMethod("ParsePhysics", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { nestedPackage, nestedPackage.InputPrefab.Guid, avatar, null });
        var collider = avatar.PhysBones.Single().Colliders.Single().AttachBoneTarget;
        var hierarchy = avatar.PhysicsPlacements.Single(p => p.Transforms.Last().Key == $"{collider.PrefabGuid}:{collider.TransformFileId}");
        if (hierarchy.ParentFbxGuid != bodyGuid || hierarchy.Transforms[0].ImportedBone?.Path != "Left/Shared" ||
            !hierarchy.Transforms.Select(t => t.Name).SequenceEqual(["Shared", "Attachment", "Mount", "Left", "Shared", "PB_Collider"]))
            throw new Exception($"Nested collider must use the unpacked FBX bone and its units, got {hierarchy.ParentFbxGuid}/" +
                string.Join("/", hierarchy.Transforms.Select(t => t.Name)));
        var mesh = avatar.MeshCopies.Single(m => m.BuiltInSphere);
        if (mesh.ParentFbxGuid != bodyGuid || mesh.ParentTransforms[0].ImportedBone != hierarchy.Transforms[0].ImportedBone ||
            !mesh.ParentTransforms.Select(t => t.Key).Append(mesh.Transform.Key).SequenceEqual(hierarchy.Transforms.Select(t => t.Key)))
            throw new Exception("Mesh and collider on the same object must share the imported parent and prefab transforms.");
        Console.WriteLine("PASS: Nested collider and mesh use the same unpacked skeleton parent and unit context");
    }
}
