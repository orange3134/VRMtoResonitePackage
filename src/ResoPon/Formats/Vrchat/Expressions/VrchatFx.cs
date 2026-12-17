using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal readonly record struct FxController(string Guid, long? FileId)
{
    internal static IEnumerable<FxController> FromDescriptor(YamlNode descriptor)
    {
        foreach (var layer in descriptor?["baseAnimationLayers"]?.Seq ?? new())
        {
            if (layer["type"]?.AsInt() != 5 || layer["isDefault"]?.AsBool() == true) continue;
            var reference = layer["animatorController"];
            if (reference?.Guid is string guid) yield return new(guid, reference.FileID);
        }
    }
}
