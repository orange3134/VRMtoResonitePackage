using Vec4 = System.Numerics.Vector4;
using System.Text.RegularExpressions;
using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal static class EditorMaterials
{
    internal static IReadOnlyDictionary<string, int> TransparentChoices(string directory, IReadOnlyList<AvatarMaterial> materials)
    {
        var sources = ReadMaterials(directory, materials);
        var choices = new Dictionary<string, int>();
        for (int i = 0; i < materials.Count; i++)
        {
            var material = materials[i];
            if (!VrchatMaterialBuilder.IsAlphaMaterial(sources[i].Info)) continue;
            string path = string.IsNullOrEmpty(material.Path) ? "" : $" ({material.Path})";
            choices.Add($"{i + 1}. {material.Name}{path}", i);
        }
        return choices;
    }

    internal static MaterialInput Project(string directory, List<AvatarMaterial> materials,
        IReadOnlyList<int[]> bindings, MeshRenderer[] renderers)
    {
        if (bindings.Count != renderers.Length ||
            bindings.Any(ids => ids == null || ids.Any(id => id < -1 || id >= materials.Count)))
            throw new InvalidDataException("Unity のマテリアル参照が不正です。");

        var textures = ReadTextures(directory, materials);
        var sources = ReadMaterials(directory, materials);
        var targets = bindings.Select((ids, i) => new MaterialBinding(renderers[i], ids.Length,
            ids.Select((id, index) => id < 0 ? MaterialSlot.Clear(index) : new MaterialSlot(index, id)).ToArray())).ToArray();
        return MaterialInput.FromEditor(sources, targets, textures);
    }

    internal static Dictionary<string, UnityAsset> ReadTextures(string directory, List<AvatarMaterial> materials)
    {
        var assets = new Dictionary<string, UnityAsset>(StringComparer.Ordinal);
        foreach (var property in materials.SelectMany(material => material.Textures))
        {
            var image = property.Image;
            if (string.IsNullOrEmpty(image?.File) || assets.ContainsKey(image.File)) continue;
            if (!Regex.IsMatch(image.File, @"\Atexture-[0-9]+\.[a-zA-Z0-9]+\z"))
                throw new InvalidDataException($"Unity の画像ファイル名が不正です: {image.File}");
            var asset = new UnityAsset
            {
                Guid = image.File,
                LogicalPath = image.Name + Path.GetExtension(image.File),
                DiskPath = Path.Combine(directory, image.File),
                Texture = image
            };
            if (!asset.IsRenderTexture && !asset.HasContent)
                throw new FileNotFoundException($"Unity の画像がありません: {image.File}", asset.DiskPath);
            assets.Add(image.File, asset);
        }
        return assets;
    }

    internal static MaterialSource[] ReadMaterials(string directory, IReadOnlyList<AvatarMaterial> materials)
    {
        var shaders = new Dictionary<string, string>(StringComparer.Ordinal);
        return materials.Select(material =>
        {
            string file = material.ShaderFile;
            string source = null;
            if (!string.IsNullOrEmpty(file) && !shaders.TryGetValue(file, out source))
            {
                if (!Regex.IsMatch(file, @"\Ashader-[0-9]+\.shader\z"))
                    throw new InvalidDataException($"Unity のシェーダーファイル名が不正です: {file}");
                source = File.ReadAllText(Path.Combine(directory, file));
                shaders.Add(file, source);
            }
            return new MaterialSource(material.Guid, material.Path, Parse(material, source));
        }).ToArray();
    }

    internal static LilToonInfo Parse(AvatarMaterial material, string shaderSource = null)
    {
        ArgumentNullException.ThrowIfNull(material.Keywords);
        var shaderName = string.IsNullOrEmpty(material.ShaderName)
            ? LilToonShaders.NameForGuid(material.ShaderGuid) : material.ShaderName;
        var numbers = new Dictionary<string, float?>(StringComparer.Ordinal);
        foreach (var p in material.Numbers) numbers[p.Name] = p.Value;
        var colors = new Dictionary<string, Vec4?>(StringComparer.Ordinal);
        foreach (var p in material.Vectors) colors[p.Name] = new Vec4(p.X, p.Y, p.Z, p.W);
        var textures = new Dictionary<string, MaterialTexture>(StringComparer.Ordinal);
        foreach (var p in material.Textures)
            textures[p.Name] = new MaterialTexture(string.IsNullOrEmpty(p.Image?.File) ? null : p.Image.File,
                new(p.ScaleX, p.ScaleY), new(p.OffsetX, p.OffsetY));
        var properties = new MaterialProperties(material.Name ?? "", material.ShaderGuid ?? "", material.ShaderFileId,
            material.RenderQueue, material.Keywords, numbers, numbers, colors, textures);
        return VrchatMaterialBuilder.ParseMaterial(properties, shaderName, shaderSource: shaderSource);
    }
}
