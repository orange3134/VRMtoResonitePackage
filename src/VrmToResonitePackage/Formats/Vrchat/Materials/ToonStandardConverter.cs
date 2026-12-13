using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace VrmToResonitePackage.Vrchat;

/// <summary>Parses VRChat's mobile Toon Standard shaders into XiexeToon-compatible properties.</summary>
internal static class ToonStandardConverter
{
    private const string ShaderName = "VRChat/Mobile/Toon Standard";
    private const string ShaderGuid = "e765db0afa7ecfc44ade2e4e2491f65a";
    private const string OutlineShaderGuid = "051a0ed2f2aedd741aa8186ae92f97e0";

    public static bool IsToonStandard(MaterialProperties material, string shaderName)
    {
        string guid = material.ShaderGuid;
        return string.Equals(guid, ShaderGuid, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(guid, OutlineShaderGuid, StringComparison.OrdinalIgnoreCase) ||
            shaderName?.StartsWith(ShaderName, StringComparison.Ordinal) == true;
    }

    public static bool IsOutline(MaterialProperties material, string shaderName)
        => string.Equals(material.ShaderGuid, OutlineShaderGuid,
               StringComparison.OrdinalIgnoreCase) ||
           string.Equals(shaderName, $"{ShaderName} (Outline)", StringComparison.Ordinal);

    public static LilToonInfo Parse(MaterialProperties material, LilToonInfo parent, bool isOutline)
    {
        var textures = material.Textures;
        string Tex(string name) => textures.GetValueOrDefault(name).AssetGuid;
        string TexOrParent(string name, string parentGuid) =>
            textures.TryGetValue(name, out var texture) ? texture.AssetGuid : parentGuid;
        float F(string name, float fallback) =>
            ShaderPropertyFallbackConverter.Float(material.FloatsAndInts, fallback, name);
        Vec4 C(string name, Vec4 fallback) =>
            ShaderPropertyFallbackConverter.ReadColor(material.Colors, fallback, name);
        Vec2 TexScale(string name, Vec2 fallback) => textures.GetValueOrDefault(name).Scale.Resolve(fallback);
        Vec2 TexOffset(string name, Vec2 fallback) => textures.GetValueOrDefault(name).Offset.Resolve(fallback);
        bool Feature(string keyword, bool fallback) => material.HasAnyKeyword(keyword) ?? fallback;

        string rampGuid = TexOrParent("_Ramp", parent?.ShadowRampGuid);
        bool useNormalMap = Feature("USE_NORMAL_MAPS",
            parent?.UseNormalMap ?? Tex("_BumpMap") != null);
        bool useSpecular = Feature("USE_SPECULAR", parent?.UseReflection ?? false);
        bool useMatcap = Feature("USE_MATCAP", parent?.UseMatcap ?? false);
        bool useOcclusion = Feature("USE_OCCLUSION_MAP",
            parent?.UseOcclusionMap ?? Tex("_OcclusionMap") != null);
        bool useRim = Feature("USE_RIMLIGHT", parent?.UseRim ?? false);
        float parentMatcapType = parent == null || parent.MatcapBlendMode == 1 ? 0f : 1f;
        int matcapType = (int)F("_MatcapType", parentMatcapType);
        string matcapMaskGuid = TexOrParent("_MatcapMask", parent?.MatcapBlendMaskGuid);

        string metallicMapGuid = TexOrParent("_MetallicMap", parent?.MetallicMapGuid);
        string glossMapGuid = TexOrParent("_GlossMap", parent?.GlossMapGuid);
        Vec2 metallicMapScale = TexScale("_MetallicMap", parent?.MetallicMapScale ?? Vec2.One);
        Vec2 metallicMapOffset = TexOffset("_MetallicMap", parent?.MetallicMapOffset ?? Vec2.Zero);
        Vec2 glossMapScale = TexScale("_GlossMap", parent?.GlossMapScale ?? Vec2.One);
        Vec2 glossMapOffset = TexOffset("_GlossMap", parent?.GlossMapOffset ?? Vec2.Zero);

        Vec4 emissionColor = C("_EmissionColor", parent?.EmissionColor ?? new Vec4(0f, 0f, 0f, 1f));
        float emissionStrength = F("_EmissionStrength", parent?.EmissionStrength ?? 1f);
        string emissionMapGuid = TexOrParent("_EmissionMap", parent?.EmissionMapGuid);
        string occlusionMapGuid = TexOrParent("_OcclusionMap", parent?.OcclusionMapGuid);
        int renderQueue = material.RenderQueue;

        return new LilToonInfo
        {
            Name = material.Name ?? parent?.Name,
            IsLilToon = false,
            IsToonStandard = true,
            Color = C("_Color", parent?.Color ?? Vec4.One),
            MainTexGuid = TexOrParent("_MainTex", parent?.MainTexGuid),
            MainTexScale = TexScale("_MainTex", parent?.MainTexScale ?? Vec2.One),
            MainTexOffset = TexOffset("_MainTex", parent?.MainTexOffset ?? Vec2.Zero),
            NormalMapGuid = TexOrParent("_BumpMap", parent?.NormalMapGuid),
            UseNormalMap = useNormalMap,
            NormalMapScale = TexScale("_BumpMap", parent?.NormalMapScale ?? Vec2.One),
            NormalMapOffset = TexOffset("_BumpMap", parent?.NormalMapOffset ?? Vec2.Zero),
            NormalScale = F("_BumpScale", parent?.NormalScale ?? 1f),
            AlphaMode = "opaque",
            ZWrite = true,
            RenderQueue = renderQueue >= 0 ? renderQueue : parent?.RenderQueue ?? -1,
            Cull = (int)F("_Culling", parent?.Cull ?? 2f),
            UseVertexColors = F("_VertexColor", parent?.UseVertexColors == true ? 1f : 0f) >= 0.5f,

            UseShadow = rampGuid != null,
            ShadowRampGuid = rampGuid,

            UseReflection = useSpecular,
            Metallic = F("_MetallicStrength", parent?.Metallic ?? 0f),
            Smoothness = F("_GlossStrength", parent?.Smoothness ?? 0.5f),
            Reflectance = F("_Reflectance", parent?.Reflectance ?? 0.5f),
            ApplySpecular = useSpecular,
            ApplyReflection = useSpecular,
            MetallicMapGuid = metallicMapGuid,
            MetallicMapChannel = (int)F("_MetallicMapChannel", parent?.MetallicMapChannel ?? 0f),
            MetallicMapScale = metallicMapScale,
            MetallicMapOffset = metallicMapOffset,
            GlossMapGuid = glossMapGuid,
            GlossMapChannel = (int)F("_GlossMapChannel", parent?.GlossMapChannel ?? 3f),
            GlossMapScale = glossMapScale,
            GlossMapOffset = glossMapOffset,

            UseMatcap = useMatcap,
            MatcapGuid = TexOrParent("_Matcap", parent?.MatcapGuid),
            MatcapBlend = F("_MatcapStrength", parent?.MatcapBlend ?? 1f),
            MatcapColor = Vec4.One,
            MatcapBlendMode = matcapType == 0 ? 1 : 0,
            MatcapBlendMaskGuid = matcapMaskGuid,

            UseRim = useRim,
            RimColor = C("_RimColor", parent?.RimColor ?? Vec4.One),
            RimIntensity = F("_RimIntensity", parent?.RimIntensity ?? 0.5f),
            RimRange = 1f - F("_RimRange", parent != null ? 1f - parent.RimRange : 0.3f),
            RimSharpness = F("_RimSharpness", parent?.RimSharpness ?? 0.1f),
            RimAlbedoTint = F("_RimAlbedoTint", parent?.RimAlbedoTint ?? 0f),

            // Both shader variants evaluate emission unconditionally in the base pass.
            UseEmission = emissionStrength > 0f && HasVisibleRgb(emissionColor),
            EmissionColor = emissionColor,
            EmissionStrength = emissionStrength,
            EmissionMapGuid = emissionMapGuid,
            EmissionMapUVMode = (int)F("_EmissionUV", parent?.EmissionMapUVMode ?? 0),
            EmissionMapScale = TexScale("_EmissionMap", parent?.EmissionMapScale ?? Vec2.One),
            EmissionMapOffset = TexOffset("_EmissionMap", parent?.EmissionMapOffset ?? Vec2.Zero),

            OcclusionMapGuid = occlusionMapGuid,
            UseOcclusionMap = useOcclusion,
            OcclusionMapScale = TexScale("_OcclusionMap", parent?.OcclusionMapScale ?? Vec2.One),
            OcclusionMapOffset = TexOffset("_OcclusionMap", parent?.OcclusionMapOffset ?? Vec2.Zero),
            OcclusionMapChannel = (int)F("_OcclusionMapChannel", parent?.OcclusionMapChannel ?? 1f),
            OcclusionStrength = F("_OcclusionStrength", parent?.OcclusionStrength ?? 1f),

            UseOutline = isOutline,
            OutlineWidth = F("_OutlineThickness", parent?.OutlineWidth ?? 0.05f),
            OutlineColor = C("_OutlineColor", parent?.OutlineColor ?? new Vec4(0f, 0f, 0f, 1f)),
            // Toon Standard's outline pass is not multiplied by scene lighting.
            OutlineLit = false,
            OutlineAlbedoTint = F("_OutlineFromAlbedo", parent?.OutlineAlbedoTint == true ? 1f : 0f) >= 0.5f,
            OutlineMaskGuid = TexOrParent("_OutlineMask", parent?.OutlineMaskGuid),
            OutlineMaskChannel = (int)F("_OutlineMaskChannel", parent?.OutlineMaskChannel ?? 0f),
        };
    }

    private static bool HasVisibleRgb(Vec4 color)
        => color.X != 0f || color.Y != 0f || color.Z != 0f;
}
