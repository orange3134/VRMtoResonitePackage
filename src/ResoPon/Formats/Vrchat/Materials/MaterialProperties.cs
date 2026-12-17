using System.Globalization;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal readonly record struct MaterialUv(float? X, float? Y)
{
    public Vec2 Resolve(Vec2 fallback) => new(X ?? fallback.X, Y ?? fallback.Y);
}

internal readonly record struct MaterialTexture(string Guid, MaterialUv Scale, MaterialUv Offset)
{
    public string AssetGuid => string.IsNullOrEmpty(Guid) || Guid == "0000000000000000f000000000000000" ? null : Guid;
}

internal sealed record MaterialProperties(
    string Name, string ShaderGuid, long? ShaderFileId, int RenderQueue, string[] Keywords,
    IReadOnlyDictionary<string, float?> Floats, IReadOnlyDictionary<string, float?> FloatsAndInts,
    IReadOnlyDictionary<string, Vec4?> Colors, IReadOnlyDictionary<string, MaterialTexture> Textures)
{
    public bool? HasAnyKeyword(params string[] keywords) => Keywords?.Any(keywords.Contains);

    public static MaterialProperties FromYaml(YamlDocument document)
    {
        var root = document?.Root;
        var shader = root?["m_Shader"];
        var saved = root?["m_SavedProperties"];
        var keywords = root?["m_ValidKeywords"]?.Seq?.Select(item => item.AsString()).ToArray()
            ?? root?["m_ShaderKeywords"]?.AsString()?.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        static float? Number(YamlNode node) =>
            float.TryParse(node?.AsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                ? value : null;

        static MaterialUv Uv(YamlNode node) => new(Number(node?["x"]), Number(node?["y"]));

        var floats = Read(saved?["m_Floats"], Number);
        var numbers = Read(saved?["m_Ints"], Number);
        foreach (var (name, value) in floats) numbers[name] = value;
        var colors = Read<Vec4?>(saved?["m_Colors"], node => node?.IsMap == true
            ? new Vec4(node.Vec("r"), node.Vec("g"), node.Vec("b"), node["a"] != null ? node.Vec("a") : 1f)
            : null);
        var textures = Read(saved?["m_TexEnvs"], node => new MaterialTexture(
            node?["m_Texture"]?.Guid, Uv(node?["m_Scale"]), Uv(node?["m_Offset"])));
        return new MaterialProperties(root?["m_Name"]?.AsString(), shader?.Guid, shader?.FileID,
            root?["m_CustomRenderQueue"]?.AsInt(-1) ?? -1, keywords, floats, numbers, colors, textures);
    }

    private static Dictionary<string, T> Read<T>(YamlNode properties, Func<YamlNode, T> convert)
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        if (properties == null) return result;
        foreach (var item in properties.Seq ?? [properties])
        {
            if (item?.Map == null) continue;
            foreach (var (name, node) in item.Map) result[name] = convert(node);
        }
        return result;
    }
}
