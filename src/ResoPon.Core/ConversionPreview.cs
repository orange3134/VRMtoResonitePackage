using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

public static class ConversionPreview
{
    public static IReadOnlyList<VrchatAvatarChoice> ListPackageAvatars(string path)
    {
        using var profile = ConversionProfile.Start("avatar-list");
        try
        {
            using Unity.UnityPackage package = Unity.UnityPackage.Open(path);
            profile?.Mark("package-open");
            return Vrchat.VrchatAvatarParser.ListAvatars(package);
        }
        catch
        {
            // If listing fails, fall through to a normal (auto-select) conversion.
            return Array.Empty<VrchatAvatarChoice>();
        }
    }

    public static IReadOnlyList<string> ListMtoonTransparentMaterials(string path)
    {
        AvatarModel model = VrmParser.Parse(path);
        return model.Materials.Values
            .Where(material => material.IsMToon && material.AlphaMode == "blend")
            .Select(material => material.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<string> ListUnityTransparentMaterials(string path, AvatarCandidateId id)
    {
        using Unity.UnityPackage package = Unity.UnityPackage.Open(path);
        Vrchat.VrchatAvatar avatar = Vrchat.VrchatAvatarParser.Parse(package, null, id);
        return Vrchat.VrchatMaterialBuilder.ListTransparentMaterials(avatar, package);
    }
}
