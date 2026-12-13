using System.Globalization;
using System.Text.RegularExpressions;
using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal static class EditorMaterials
{
    internal static async Task Apply(string directory, List<AvatarMaterial> materials, List<int[]> bindings,
        MeshRenderer[] renderers, Slot assetsSlot, ConversionOptions options)
    {
        using var profile = ConversionProfile.Start("materials");
        if (bindings.Count != renderers.Length ||
            bindings.Any(ids => ids == null || ids.Any(id => id < -1 || id >= materials.Count)))
            throw new InvalidDataException("Unity のマテリアル参照が不正です。");

        using var package = UnityPackage.FromAssets(ReadTextures(directory, materials));
        var textures = new Dictionary<string, StaticTexture2D>();
        var metallicGloss = new Dictionary<string, VrchatMaterialBuilder.MetallicGlossResult>();
        var outlines = new Dictionary<XiexeToonMaterial, LilToonInfo>();
        var converted = new IAssetProvider<Material>[materials.Count];
        for (int i = 0; i < materials.Count; i++)
        {
            var source = materials[i];
            var shaderName = string.IsNullOrEmpty(source.ShaderName)
                ? LilToonShaders.NameForGuid(source.ShaderGuid) : source.ShaderName;
            var info = VrchatMaterialBuilder.ParseMaterial(MaterialDocument(source), shaderName);
            converted[i] = await VrchatMaterialBuilder.BuildMaterial(assetsSlot, info, package, textures, metallicGloss);
            if (converted[i] is XiexeToonMaterial toon)
            {
                VrchatMaterialBuilder.ApplyCutout(toon, info, source.Guid, source.Path, options.TransparentCutoutMaterials);
                if (info.IsLilToon && info.UseOutline) outlines.Add(toon, info);
            }
        }
        for (int i = 0; i < renderers.Length; i++)
        {
            var slots = renderers[i].Materials;
            slots.Clear();
            foreach (int id in bindings[i])
            {
                slots.Add();
                slots[slots.Count - 1] = id < 0 ? null : converted[id];
            }
        }
        await VrchatMaterialBuilder.ApplyOutlineExclusions(assetsSlot.Parent, assetsSlot, package, outlines);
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

    private static YamlDocument MaterialDocument(AvatarMaterial material)
    {
        static YamlNode Value(object value) => new() { ScalarValue = Convert.ToString(value, CultureInfo.InvariantCulture) };
        static YamlNode Map(params (string Key, YamlNode Node)[] entries) =>
            new() { Map = entries.ToDictionary(e => e.Key, e => e.Node) };
        static YamlNode Vector(float x, float y) => Map(("x", Value(x)), ("y", Value(y)));

        var numbers = material.Numbers.ToDictionary(p => p.Name, p => Value(p.Value));
        var colors = material.Vectors.ToDictionary(p => p.Name, p => Map(
            ("r", Value(p.X)), ("g", Value(p.Y)), ("b", Value(p.Z)), ("a", Value(p.W))));
        var textures = material.Textures.ToDictionary(p => p.Name, p => Map(
            ("m_Texture", string.IsNullOrEmpty(p.Image?.File) ? null : Map(("guid", Value(p.Image.File)))),
            ("m_Scale", Vector(p.ScaleX, p.ScaleY)), ("m_Offset", Vector(p.OffsetX, p.OffsetY))));
        return new YamlDocument
        {
            Root = Map(
                ("m_Name", Value(material.Name)),
                ("m_Shader", Map(("guid", Value(material.ShaderGuid)), ("fileID", Value(material.ShaderFileId)))),
                ("m_CustomRenderQueue", Value(material.RenderQueue)),
                ("m_ValidKeywords", new YamlNode { Seq = material.Keywords.Select(Value).ToList() }),
                ("m_SavedProperties", Map(
                    ("m_Floats", new YamlNode { Map = numbers }),
                    ("m_Colors", new YamlNode { Map = colors }),
                    ("m_TexEnvs", new YamlNode { Map = textures }))))
        };
    }
}
