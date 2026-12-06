using System.Reflection;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class ModelObjectScaleChecks
{
    public static void Run(Func<string, string, string, string> asset, string modelGuid)
    {
        const string wrapperGuid = "85858585858585858585858585858585";
        const string variantGuid = "86868686868686868686868686868686";
        long bone = UnityModelFileIdResolver.Compute("Transform", "//RootNode/Left/Shared/Transform", 0);
        long root = UnityModelFileIdResolver.Compute("Transform", "//RootNode/Transform", 0);
        string Instance(long id, string guid, string modifications = "") => $$"""

--- !u!1001 &{{id}}
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{guid}}}
  m_Modification:
    m_TransformParent: {fileID: 0}
    m_Modifications:
{{modifications}}
""";
        string Change(long id, string guid, string property, string value) => $$"""
    - target: {fileID: {{id}}, guid: {{guid}}}
      propertyPath: {{property}}
      value: {{value}}
      objectReference: {fileID: 0}
""";
        string wrapper = asset("Assets/ModelScales.prefab", wrapperGuid,
            Instance(10, modelGuid, string.Join("\n", Change(bone, modelGuid, "m_LocalScale.x", "1.05"),
                Change(bone, modelGuid, "m_LocalScale.y", "0.9"), Change(root, modelGuid, "m_LocalScale.x", "2"),
                Change(bone, modelGuid, "m_LocalPosition.z", "0.15"), Change(bone, modelGuid, "m_LocalRotation.w", "0.8"))) + $$"""

--- !u!4 &90 stripped
Transform:
  m_CorrespondingSourceObject: {fileID: {{bone}}, guid: {{modelGuid}}}
  m_PrefabInstance: {fileID: 10}
""");
        string original = File.ReadAllText(wrapper);
        string input = asset("Assets/ModelScalesVariant.prefab", variantGuid,
            Instance(20, wrapperGuid, Change(90, wrapperGuid, "m_LocalScale.x", "1") + "\n" + Change(90, wrapperGuid, "m_LocalScale.z", "-1")) +
            Instance(30, wrapperGuid));
        using var package = UnityPackage.Open(input);
        var avatar = new VrchatAvatar { FbxGuid = modelGuid };
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { package, variantGuid, avatar });
        var scales = avatar.ModelObjectScales;
        if (scales.Count != 2 || scales.Keys.Any(k => k.Path != "RootNode/Left/Shared") ||
            scales.Keys.Select(k => k.FbxGuid).Distinct().Count() != 2 ||
            !scales.Values.Contains(new(1.05f, .9f, null)) || !scales.Values.Contains(new(1, .9f, -1)) ||
            File.ReadAllText(wrapper) != original)
            throw new Exception("Model scales must fold individual axes per occurrence, retain explicit one and skip model root placement.");
        if (avatar.ModelObjectPoses.Count != 2 || avatar.ModelObjectPoses.Any(entry =>
                entry.Key.Path != "RootNode/Left/Shared" || entry.Value.Position.Count != 1 ||
                entry.Value.Position[2] != .15f || entry.Value.Rotation.Count != 1 || entry.Value.Rotation[3] != .8f))
            throw new Exception("Partial child translations and rotations must retain their target occurrence and axes.");
        Console.WriteLine("PASS: nested model scale overrides preserve axes, stripped references and occurrence scope");
    }
}
