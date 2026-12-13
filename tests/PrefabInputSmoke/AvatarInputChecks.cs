using System.Numerics;
using ResoPon.Contracts;
using VrmToResonitePackage;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class AvatarInputChecks
{
    public static void Run(Func<string, string, string, string> asset)
    {
        const string model = "75bbcec914844fd289fe651a949f1054";
        const string prefab = "67bbcec914844fd289fe651a949f1054";
        var fbx = asset("Assets/SharedInput.fbx", model, "");
        File.AppendAllText(fbx + ".meta",
            "ModelImporter:\n  humanDescription:\n    human:\n    - humanName: Left Thumb Proximal\n      boneName: Thumb\n");
        var path = asset("Assets/SharedInput.prefab", prefab, $$"""
            --- !u!1 &1
            GameObject:
              m_Name: Root
            --- !u!4 &2
            Transform:
              m_GameObject: {fileID: 1}
              m_Father: {fileID: 0}
              m_Children:
              - {fileID: 11}
            --- !u!114 &3
            MonoBehaviour:
              m_GameObject: {fileID: 1}
              m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442}
              ViewPosition: {x: 0, y: 1.5, z: 0}
              lipSync: 3
              VisemeSkinnedMesh: {fileID: 12}
              VisemeBlendShapes:
              - sil
            --- !u!1 &10
            GameObject:
              m_Name: Thumb
            --- !u!4 &11
            Transform:
              m_GameObject: {fileID: 10}
              m_Father: {fileID: 2}
            --- !u!137 &12
            SkinnedMeshRenderer:
              m_GameObject: {fileID: 10}
              m_Mesh: {fileID: 4300000, guid: {{model}}}
            --- !u!114 &13
            MonoBehaviour:
              m_GameObject: {fileID: 1}
              m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
              rootTransform: {fileID: 11}
              colliders:
              - {fileID: 14}
              - {fileID: 14}
            --- !u!114 &14
            MonoBehaviour:
              m_GameObject: {fileID: 10}
              shapeType: 1
              radius: 0.125
              height: 1
            """);
        var editor = new AvatarInput
        {
            Nodes = [new() { Name = "Root", Parent = -1 }, new() { Name = "Thumb", Parent = 0 }],
            HumanBones = [new() { Name = "LeftThumbProximal", Node = 1 }],
            Descriptor = new() { ViewPosition = [0, 1.5f, 0], LipSync = 3, VisemeNode = 1, Visemes = ["sil"] },
            Physics = new()
            {
                Bones = [new()
                {
                    Enabled = true, Owner = 0, Root = 1, Colliders = [0, 0], IgnoreTransforms = [],
                    RadiusCurve = [], EndpointPosition = [0, 0, 0], LimitRotation = [0, 0, 0], KeyedCurves = []
                }],
                Colliders = [new()
                {
                    Enabled = true, Owner = 1, ShapeType = 1, Radius = .125f, Height = 1,
                    Position = [0, 0, 0], Rotation = [0, 0, 0, 1]
                }]
            }
        };

        using var package = UnityPackage.Open(path);
        using var saved = VrchatAvatarParser.Extract(package, null, null);
        using var live = EditorAvatar.Extract(editor, Path.GetDirectoryName(path),
            new Dictionary<int, string[]> { [1] = ["sil"] });
        foreach (var source in new[] { saved, live })
        {
            var raw = source.Physics.Single();
            if (source.Scene.HumanBones.Count != 0 || source.Scene.Visemes.Count != 0 || source.Scene.PhysBones.Count != 0 ||
                !ReferenceEquals(raw.Colliders[0], raw.Colliders[1]))
                throw new Exception("Extraction applied components early or lost a shared collider reference.");
            var avatar = VrchatAvatarParser.Parse(source);
            var bone = avatar.PhysBones.Single();
            if (avatar.HumanBones["leftThumbMetacarpal"] != "Thumb" || avatar.ViewPosition != new Vector3(0, 1.5f, 0) ||
                avatar.Visemes.Single().BlendShapeName != "sil" || bone.ComponentOwner != raw.Owner ||
                bone.RootBoneTarget != raw.Root || bone.Colliders[0].AttachBoneTarget != raw.Colliders[0].Owner ||
                bone.Colliders[0].Tail == null || bone.Colliders[0].Radius != .125f)
                throw new Exception("Shared component interpretation lost a binding, role, or capsule.");
        }
        if (saved.Physics.Single().Root is not { PrefabGuid: prefab, TransformFileId: 11 } ||
            live.Physics.Single().Root.NodeIndex != 1)
            throw new Exception("Resolved prefab and Editor node identities must survive interpretation.");
        Console.WriteLine("PASS: prefab and Editor inputs share humanoid, face and PhysBone interpretation");
    }
}
