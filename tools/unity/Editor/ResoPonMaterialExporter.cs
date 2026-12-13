#if UNITY_EDITOR_WIN
using System.Collections.Generic;
using System.IO;
using ResoPon.Contracts;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

internal sealed class ResoPonMaterialExporter
{
    private readonly string directory;
    private readonly Dictionary<Material, int> ids = new Dictionary<Material, int>();
    private readonly Dictionary<Texture, AvatarTexture> images = new Dictionary<Texture, AvatarTexture>();
    internal List<AvatarMaterial> Materials { get; } = new List<AvatarMaterial>();

    internal ResoPonMaterialExporter(string directory)
    {
        this.directory = directory;
    }

    internal int[] Add(Renderer renderer) => System.Array.ConvertAll(renderer.sharedMaterials, Add);

    internal int Add(Material material)
    {
        if (!material) return -1;
        if (ids.TryGetValue(material, out int id)) return id;
        Shader shader = material.shader;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string shaderGuid, out long shaderFileId);
        string path = AssetDatabase.GetAssetPath(material);
        var result = new AvatarMaterial
        {
            Name = material.name,
            Guid = AssetDatabase.AssetPathToGUID(path),
            Path = path,
            ShaderName = shader.name,
            ShaderGuid = shaderGuid,
            ShaderFileId = shaderFileId,
            RenderQueue = material.renderQueue,
            Keywords = material.shaderKeywords
        };
        for (int i = 0; i < shader.GetPropertyCount(); i++)
        {
            string name = shader.GetPropertyName(i);
            var type = shader.GetPropertyType(i);
            switch (type)
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                case ShaderPropertyType.Int:
                    result.Numbers.Add(new AvatarMaterial.NumberProperty
                    {
                        Name = name,
                        Value = type == ShaderPropertyType.Int ? material.GetInteger(name) : material.GetFloat(name)
                    });
                    break;
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Vector:
                    Vector4 value = type == ShaderPropertyType.Color ? (Vector4)material.GetColor(name) : material.GetVector(name);
                    result.Vectors.Add(new AvatarMaterial.VectorProperty
                    {
                        Name = name, X = value.x, Y = value.y, Z = value.z, W = value.w
                    });
                    break;
                case ShaderPropertyType.Texture:
                    var texture = material.GetTexture(name);
                    var scale = material.GetTextureScale(name);
                    var offset = material.GetTextureOffset(name);
                    if (!texture && scale == Vector2.one && offset == Vector2.zero) break;
                    result.Textures.Add(new AvatarMaterial.TextureProperty
                    {
                        Name = name, Image = texture ? ExportTexture(texture) : null,
                        ScaleX = scale.x, ScaleY = scale.y, OffsetX = offset.x, OffsetY = offset.y
                    });
                    break;
            }
        }
        id = Materials.Count;
        Materials.Add(result);
        ids.Add(material, id);
        return id;
    }

    private AvatarTexture ExportTexture(Texture texture)
    {
        if (images.TryGetValue(texture, out var image)) return image;
        var name = "texture-" + images.Count;
        image = new AvatarTexture
        {
            Name = texture.name,
            SRgb = texture.isDataSRGB,
            AlphaUsage = (int)TextureImporterAlphaSource.FromInput,
            WrapU = (int)texture.wrapModeU,
            WrapV = (int)texture.wrapModeV,
            FilterMode = (int)texture.filterMode
        };
        images.Add(texture, image);
        if (texture is RenderTexture)
        {
            image.File = name + ".renderTexture";
            return image;
        }
        if (!(texture is Texture2D source)) return image;

        string path = AssetDatabase.GetAssetPath(source);
        if (AssetImporter.GetAtPath(path) is TextureImporter importer && File.Exists(path) &&
            AssetDatabase.IsMainAsset(source))
        {
            image.File = name + Path.GetExtension(path);
            image.SRgb = importer.sRGBTexture;
            image.AlphaUsage = (int)importer.alphaSource;
            File.Copy(path, Path.Combine(directory, image.File), true);
        }
        else
        {
            image.File = name + ".png";
            File.WriteAllBytes(Path.Combine(directory, image.File), ReadPng(source));
        }
        return image;
    }

    private static byte[] ReadPng(Texture2D source)
    {
        var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, !source.isDataSRGB);
        var previous = RenderTexture.active;
        RenderTexture target = null;
        try
        {
            if (source.isReadable)
                copy.SetPixels32(source.GetPixels32());
            else
            {
                target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32,
                    source.isDataSRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            }
            return copy.EncodeToPNG();
        }
        finally
        {
            RenderTexture.active = previous;
            if (target) RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(copy);
        }
    }
}
#endif
