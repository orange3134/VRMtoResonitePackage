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
    private readonly Dictionary<Shader, string> shaders = new Dictionary<Shader, string>();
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
        string path = AssetDatabase.GetAssetPath(material);
        var result = new AvatarMaterial
        {
            Name = material.name,
            Guid = string.IsNullOrEmpty(path) ? null : AssetDatabase.AssetPathToGUID(path),
            Path = path,
            RenderQueue = material.renderQueue,
            Keywords = material.shaderKeywords
        };
        if (!shader || shader.name == "Hidden/InternalErrorShader")
            ReadSavedProperties(material, result);
        else
            ReadShaderProperties(material, shader, result);

        id = Materials.Count;
        Materials.Add(result);
        ids.Add(material, id);
        return id;
    }

    private void ReadShaderProperties(Material material, Shader shader, AvatarMaterial result)
    {
        result.ShaderName = shader.name;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out result.ShaderGuid, out result.ShaderFileId);
        string path = AssetDatabase.GetAssetPath(shader);
        if (path.EndsWith(".shader", System.StringComparison.OrdinalIgnoreCase))
        {
            if (!shaders.TryGetValue(shader, out var file))
            {
                file = "shader-" + shaders.Count + ".shader";
                File.Copy(FileUtil.GetPhysicalPath(path), Path.Combine(directory, file), true);
                shaders.Add(shader, file);
            }
            result.ShaderFile = file;
        }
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
                    AddVector(result, name, value);
                    break;
                case ShaderPropertyType.Texture:
                    AddTexture(result, name, material.GetTexture(name),
                        material.GetTextureScale(name), material.GetTextureOffset(name));
                    break;
            }
        }
    }

    // The error shader exposes none of the original properties. A variant saves only its overrides.
    private void ReadSavedProperties(Material material, AvatarMaterial result)
    {
        var seen = new HashSet<string>();
        result.RenderQueue = -1;
        for (var current = material; current; current = current.parent)
        {
            using var serialized = new SerializedObject(current);
            if (result.RenderQueue < 0)
                result.RenderQueue = serialized.FindProperty("m_CustomRenderQueue").intValue;
            int shaderId = serialized.FindProperty("m_Shader").objectReferenceInstanceIDValue;
            if (shaderId != 0 && (!current.shader || current.shader.GetInstanceID() != shaderId))
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shaderId, out result.ShaderGuid, out result.ShaderFileId);

            var saved = serialized.FindProperty("m_SavedProperties");
            foreach (var (name, property) in Entries("m_Floats"))
                result.Numbers.Add(new AvatarMaterial.NumberProperty { Name = name, Value = property.floatValue });
            foreach (var (name, property) in Entries("m_Ints"))
                result.Numbers.Add(new AvatarMaterial.NumberProperty { Name = name, Value = property.intValue });
            foreach (var (name, property) in Entries("m_Colors"))
                AddVector(result, name, property.colorValue);
            foreach (var (name, property) in Entries("m_TexEnvs"))
                AddTexture(result, name, property.FindPropertyRelative("m_Texture").objectReferenceValue as Texture,
                    property.FindPropertyRelative("m_Scale").vector2Value, property.FindPropertyRelative("m_Offset").vector2Value);

            IEnumerable<(string, SerializedProperty)> Entries(string field)
            {
                var entries = saved.FindPropertyRelative(field);
                if (entries == null) yield break;
                for (int i = entries.arraySize - 1; i >= 0; i--)
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    string name = entry.FindPropertyRelative("first").stringValue;
                    if (seen.Add(name)) yield return (name, entry.FindPropertyRelative("second"));
                }
            }
        }
    }

    private static void AddVector(AvatarMaterial result, string name, Vector4 value)
    {
        result.Vectors.Add(new AvatarMaterial.VectorProperty
        {
            Name = name, X = value.x, Y = value.y, Z = value.z, W = value.w
        });
    }

    private void AddTexture(AvatarMaterial result, string name, Texture texture, Vector2 scale, Vector2 offset)
    {
        if (!texture && scale == Vector2.one && offset == Vector2.zero) return;
        result.Textures.Add(new AvatarMaterial.TextureProperty
        {
            Name = name, Image = texture ? ExportTexture(texture) : null,
            ScaleX = scale.x, ScaleY = scale.y, OffsetX = offset.x, OffsetY = offset.y
        });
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
        if (File.Exists(path) && AssetDatabase.IsMainAsset(source) &&
            AssetImporter.GetAtPath(path) is TextureImporter importer)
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
