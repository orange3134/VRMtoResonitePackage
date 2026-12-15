using AssetsTools.NET;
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
              pull: 0.12
              spring: 0.34
              stiffness: 0.56
              gravity: -0.7
              gravityFalloff: 0.89
              immobile: 0.91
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
                    Pull = .12f, Spring = .34f, Stiffness = .56f, Gravity = -.7f, GravityFalloff = .89f, Immobile = .91f,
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
        const string mask = "4cfcb43deaea4bab877ca3f427523be3";
        editor.Descriptor.Animations.Add(new AnimationAsset { Guid = mask, Path = "Assets/Eyes.mask" });
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(path), mask + ".mask"),
            "--- !u!319 &31900000\nAvatarMask:\n  m_Elements: []\n");
        using var live = EditorAvatar.Extract(editor, Path.GetDirectoryName(path),
            new Dictionary<int, string[]> { [1] = ["sil"] });
        if (live.Assets.ReadAssetDocument(mask, 31900000)?.Root["m_Elements"]?.Seq?.Count != 0)
            throw new Exception("Editor FX mask was not available to the blink parser.");
        foreach (var source in new[] { saved, live })
        {
            var raw = source.Physics.Single();
            if (source.Scene.HumanBones.Count != 0 || source.Scene.Visemes.Count != 0 || source.Scene.PhysBones.Count != 0 ||
                !ReferenceEquals(raw.Colliders[0], raw.Colliders[1]))
                throw new Exception("Extraction applied components early or lost a shared collider reference.");
            var avatar = VrchatAvatarParser.Parse(source);
            var bone = avatar.PhysBones.Single();
            if (bone.Pull != .12f || bone.Spring != .34f || bone.Stiffness != .56f ||
                bone.Gravity != -.7f || bone.GravityFalloff != .89f || bone.Immobile != .91f)
                throw new Exception("PhysBone parameters changed during input extraction.");
            if (avatar.HumanBones["leftThumbMetacarpal"] != "Thumb" || avatar.ViewPosition != new Vector3(0, 1.5f, 0) ||
                avatar.Visemes.Single().BlendShapeName != "sil" || bone.ComponentOwner != raw.Owner ||
                bone.RootBoneTarget != raw.Root || bone.Colliders[0].AttachBoneTarget != raw.Colliders[0].Owner ||
                bone.Colliders[0].Tail == null || bone.Colliders[0].Radius != .125f)
                throw new Exception("Shared component interpretation lost a binding, role, or capsule.");
        }
        if (saved.Physics.Single().Root is not { PrefabGuid: prefab, TransformFileId: 11 } ||
            live.Physics.Single().Root.NodeIndex != 1)
            throw new Exception("Resolved prefab and Editor node identities must survive interpretation.");
        CheckUnusedParameters(asset, File.ReadAllText(path));
        Console.WriteLine("PASS: prefab and Editor inputs share humanoid, face and PhysBone interpretation");
    }

    private static void CheckUnusedParameters(Func<string, string, string, string> asset, string prefab)
    {
        const string guid = "cf129abf68fb4996b4f04ec79a2ab381";
        string path = asset("Assets/UnusedParameters.asset", guid, "");
        var file = new AssetsFile
        {
            Header = new() { Version = 22, Endianness = false },
            Metadata = new()
            {
                UnityVersion = "2022.3.22f1", TargetPlatform = 19, TypeTreeEnabled = false, TypeTreeTypes = new(),
                AssetInfos = new List<AssetFileInfo>(), ScriptTypes = new(), Externals = new(), RefTypes = new(), UserInformation = ""
            }
        };
        using (var output = new AssetsFileWriter(path)) file.Write(output);

        VrchatAvatar Parse(string name, string id, bool enabled, bool blink)
        {
            string settings = $$"""
                  customExpressions: 1
                  expressionParameters: {fileID: 11400000, guid: {{guid}}}
                  customizeAnimationLayers: {{(enabled ? 1 : 0)}}
                  baseAnimationLayers:
                  - type: 5
                    isDefault: 0
                    animatorController: {fileID: 9100000, guid: 847b61e418d64344af311d0e95fcbc30}
                  enableEyeLook: {{(blink ? 1 : 0)}}
                  customEyeLookSettings:
                    eyelidType: 2
                    eyelidsSkinnedMesh: {fileID: 12}
                    eyelidsBlendshapes: 00000000
                """;
            var source = asset($"Assets/{name}.prefab", id, prefab.Replace("  lipSync: 3", settings + "\n  lipSync: 3"));
            using var package = UnityPackage.Open(source);
            return VrchatAvatarParser.Parse(package);
        }

        try
        {
            Parse("NeedsParameters", "c47b8a9b94784eee9ef693520a16f329", true, false);
            throw new Exception("The active FX layer did not read the test parameter asset.");
        }
        catch (InvalidDataException e) when (e.Message.Contains("no embedded type tree")) { }
        Parse("DisabledFx", "579c1e12d5904928930bc042630bbcb1", false, false);
        if (Parse("DescriptorBlink", "07db62f1b56443dcba0ad5a2a65e8cc2", true, true).Blink == null)
            throw new Exception("Expected an explicit descriptor blink.");
        Console.WriteLine("PASS: Disabled FX and explicit blinks skip unreadable expression parameters");
    }
}
