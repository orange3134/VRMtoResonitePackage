using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal enum LilToonShadowMaskType { Normal, Flat, Sdf }

/// <summary>Engine-independent Unity material properties, normalized for XiexeToon conversion.</summary>
public sealed class LilToonInfo
{
    public string Name { get; set; }
    public bool IsLilToon { get; set; } = true;
    internal (string Guid, long FileId) ShaderReference { get; set; }
    internal string LilToonShaderName { get; set; }
    public bool IsLilToonLite { get; set; }
    public bool IsToonStandard { get; set; }
    public bool IsMobileToonLit { get; set; }
    public bool IsUnityChanToon2 { get; set; }
    public bool IsUts2NoOutlineTransparent { get; set; }
    internal bool IsBuiltInStandard { get; set; }
    public bool UsesStandardKeywords { get; set; }
    public bool UsesUrpKeywords { get; set; }
    public bool IsFakeShadow { get; set; }

    public Vec4 Color { get; set; } = new(1f, 1f, 1f, 1f);
    public string MainTexGuid { get; set; }
    public Vec2 MainTexScale { get; set; } = Vec2.One;
    public Vec2 MainTexOffset { get; set; }
    public Vec4 MainTexHSVG { get; set; } = new(0, 1, 1, 1);
    public string MainColorAdjustMaskGuid { get; set; }
    public string MainGradationTexGuid { get; set; }
    public float MainGradationStrength { get; set; }
    public string AlphaMaskGuid { get; set; }
    public int AlphaMaskMode { get; set; }
    public float AlphaMaskScale { get; set; } = 1f;
    public float AlphaMaskValue { get; set; }
    public Vec2 AlphaMaskTexScale { get; set; } = Vec2.One;
    public Vec2 AlphaMaskTexOffset { get; set; }
    public LilToonMainLayer Main2nd { get; set; } = new();
    public LilToonMainLayer Main3rd { get; set; } = new();
    public string NormalMapGuid { get; set; }
    public bool UseNormalMap { get; set; } = true;
    public Vec2 NormalMapScale { get; set; } = Vec2.One;
    public Vec2 NormalMapOffset { get; set; }
    public float NormalScale { get; set; } = 1f;

    // opaque / cutout / transparent / premultiply / additive / multiply.
    public string AlphaMode { get; set; } = "opaque";
    public int? SrcBlend { get; set; }
    public int? DstBlend { get; set; }
    internal bool? AlphaToMask { get; set; }
    internal string ReplaceBlendMode { get; set; }
    public float Cutoff { get; set; } = 0.5f;
    public bool ZWrite { get; set; } = true;
    public int RenderQueue { get; set; } = -1;
    public int Cull { get; set; } = 2; // 0 = off (double sided), 1 = front, 2 = back
    public bool UseVertexColors { get; set; }

    public bool UseShadow { get; set; }
    public string ShadowRampGuid { get; set; }
    internal static readonly Vec4 DefaultShadowColor = new(0.82f, 0.76f, 0.85f, 1f);
    internal static readonly Vec4 DefaultShadow2ndColor = new(0.68f, 0.66f, 0.79f, 1f);
    public Vec4 ShadowColor { get; set; } = Vec4.One;
    public float ShadowBorder { get; set; } = 0.5f;
    public float ShadowBlur { get; set; } = 0.1f;
    public Vec4 Shadow2ndColor { get; set; } = DefaultShadow2ndColor;
    public float Shadow2ndBorder { get; set; } = 0.15f;
    public float Shadow2ndBlur { get; set; } = 0.1f;
    public Vec4 ShadowBorderColor { get; set; } = new(1f, 0.1f, 0f, 1f);
    public float ShadowBorderRange { get; set; } = 0.08f;
    public float ShadowStrength { get; set; } = 1f;
    internal LilToonShadowMaskType ShadowMaskType { get; set; }
    public string ShadowColorTexGuid { get; set; }
    public string ShadowStrengthMaskGuid { get; set; }
    public Vec2 ShadowStrengthMaskScale { get; set; } = Vec2.One;
    public Vec2 ShadowStrengthMaskOffset { get; set; }
    public string ShadowBorderMaskGuid { get; set; }
    public Vec2 ShadowBorderMaskScale { get; set; } = Vec2.One;
    public Vec2 ShadowBorderMaskOffset { get; set; }

    public bool UseOutline { get; set; }
    public float OutlineWidth { get; set; }
    public Vec4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public bool OutlineLit { get; set; } = true;
    public bool OutlineAlbedoTint { get; set; }
    public string OutlineMaskGuid { get; set; }
    public bool OutlineDeleteMesh { get; set; }
    public int OutlineVertexR2Width { get; set; }
    public string OutlineVectorTexGuid { get; set; }

    public bool UseMatcap { get; set; }
    public Vec4 MatcapColor { get; set; } = new(1f, 1f, 1f, 1f);
    public float MatcapBlend { get; set; } = 1f;
    public int MatcapBlendMode { get; set; } = 1; // 1 = add
    public string MatcapGuid { get; set; }
    public string MatcapBlendMaskGuid { get; set; }

    public bool UseEmission { get; set; }
    public Vec4 EmissionColor { get; set; } = new(0f, 0f, 0f, 1f);
    public float EmissionBlend { get; set; } = 1f;
    public float EmissionFluorescence { get; set; }
    public string EmissionMapGuid { get; set; }
    public int EmissionMapUVMode { get; set; }
    public Vec2 EmissionMapScale { get; set; } = Vec2.One;
    public Vec2 EmissionMapOffset { get; set; }
    public string EmissionBlendMaskGuid { get; set; }
    public Vec2 EmissionBlendMaskScale { get; set; } = Vec2.One;
    public Vec2 EmissionBlendMaskOffset { get; set; }
    public float EmissionMainStrength { get; set; }
    public float EmissionStrength { get; set; } = 1f;

    public bool UseReflection { get; set; }
    public float Metallic { get; set; }
    public float Reflectance { get; set; }
    public bool ApplySpecular { get; set; }
    public bool ApplyReflection { get; set; }
    public bool SpecularToon { get; set; }
    public float Smoothness { get; set; }
    public float SmoothnessWithoutMap { get; set; }
    public float SmoothnessWithMap { get; set; } = 1f;
    public bool SmoothnessFromAlbedoAlpha { get; set; }
    public bool IsSpecularWorkflow { get; set; }
    public Vec4 SpecularColor { get; set; } = new(0.5f, 0.5f, 0.5f, 1f);
    public float SpecularBorder { get; set; }
    public string MetallicGlossMapGuid { get; set; }
    public bool UseMetallicGlossMap { get; set; } = true;
    public Vec2 MetallicGlossMapScale { get; set; } = Vec2.One;
    public Vec2 MetallicGlossMapOffset { get; set; }
    public string MetallicMapGuid { get; set; }
    public int MetallicMapChannel { get; set; }
    public Vec2 MetallicMapScale { get; set; } = Vec2.One;
    public Vec2 MetallicMapOffset { get; set; }
    public string GlossMapGuid { get; set; }
    public int GlossMapChannel { get; set; } = 3;
    public Vec2 GlossMapScale { get; set; } = Vec2.One;
    public Vec2 GlossMapOffset { get; set; }
    public string SpecGlossMapGuid { get; set; }
    public bool UseSpecGlossMap { get; set; }
    public Vec2 SpecGlossMapScale { get; set; } = Vec2.One;
    public Vec2 SpecGlossMapOffset { get; set; }

    public string OcclusionMapGuid { get; set; }
    public bool UseOcclusionMap { get; set; } = true;
    public Vec2 OcclusionMapScale { get; set; } = Vec2.One;
    public Vec2 OcclusionMapOffset { get; set; }
    public int OcclusionMapChannel { get; set; }
    public float OcclusionStrength { get; set; } = 1f;

    public bool UseRim { get; set; }
    public Vec4 RimColor { get; set; } = Vec4.One;
    public float RimIntensity { get; set; }
    public float RimRange { get; set; }
    public float RimSharpness { get; set; }
    public float RimAlbedoTint { get; set; }

    public int OutlineMaskChannel { get; set; }

    public int ColorMask { get; set; } = 15;

    // For maps sampled at lilToon's uvMain. Other converters supply transforms on mesh UVs.
    internal (Vec2 Scale, Vec2 Offset) MapFromMainUv(Vec2 scale, Vec2 offset) =>
        IsLilToon ? (MainTexScale * scale, MainTexOffset * scale + offset) : (scale, offset);
}

/// <summary>
/// Parses a liltoon .mat (Unity YAML) into <see cref="LilToonInfo"/>. liltoon ships many shader
/// variants. Use the shader declaration when available and recognize characteristic saved properties
/// in packages that omit the shader.
/// </summary>
public static class LilToonConverter
{
    public static bool IsLilToon(YamlDocument material) =>
        IsLilToon(material, LilToonShaders.NameForGuid(material?.Root?["m_Shader"]?.Guid));

    internal static bool IsLilToon(YamlDocument material, string shaderName)
    {
        if (shaderName == "lilToon" || shaderName?.StartsWith("Hidden/lilToon", StringComparison.Ordinal) == true ||
            shaderName?.StartsWith("_lil/lilToon", StringComparison.Ordinal) == true ||
            shaderName?.StartsWith("_lil/[Optional] lilToon", StringComparison.Ordinal) == true)
            return true;
        // Unity retains unused saved properties after switching shaders.
        if (MobileToonLitConverter.IsMobileToonLit(material, shaderName) ||
            ToonStandardConverter.IsToonStandard(material, shaderName) ||
            material?.Root?["m_Shader"]?.Guid == "0000000000000000f000000000000000" ||
            ShaderPropertyFallbackConverter.IsUnityChanShader(shaderName, material?.Root?["m_Shader"]?.Guid))
            return false;
        YamlNode floats = FlattenProps(material?.Root?["m_SavedProperties"]?["m_Floats"]);
        // _lilToonVersion is serialized even by minimal special variants such as FakeShadow,
        // which omit the regular lighting properties. The other properties keep compatibility
        // with older lilToon materials that predate that version marker.
        return floats != null && (floats["_lilToonVersion"] != null ||
            floats["_ShadowBorder"] != null || floats["_LightMinLimit"] != null);
    }

    public static LilToonInfo Parse(YamlDocument material, LilToonInfo parent = null,
        bool isOutlineShader = false, bool isFakeShadowShader = false)
        => Parse(material, parent, isOutlineShader, isFakeShadowShader,
            LilToonShaders.NameForGuid(material.Root?["m_Shader"]?.Guid));

    internal static LilToonInfo Parse(YamlDocument material, LilToonInfo parent,
        bool isOutlineShader, bool isFakeShadowShader, string shaderName)
    {
        YamlNode root = material.Root;
        if (root?["m_Shader"]?.Guid == null) shaderName ??= parent?.LilToonShaderName;
        var defaults = LilToonShaders.DefaultsForName(shaderName);
        YamlNode props = root?["m_SavedProperties"];
        YamlNode floats = FlattenProps(props?["m_Floats"]);
        YamlNode colors = FlattenProps(props?["m_Colors"]);
        YamlNode texEnvs = FlattenProps(props?["m_TexEnvs"]);

        float F(string name, float fallback = 0f) => floats?[name]?.AsFloat(fallback) ?? fallback;
        bool B(string name, bool fallback = false) => floats?[name] != null ? F(name) >= 0.5f : fallback;
        Vec4 C(string name, Vec4 fallback) => colors?[name] != null ? ReadColor(colors[name], fallback) : fallback;
        string Tex(string name) => texEnvs?[name]?["m_Texture"]?.Guid is string g && g != "0000000000000000f000000000000000" ? g : null;
        bool HasTex(string name) => texEnvs?.Map?.ContainsKey(name) == true;
        string TexOrParent(string name, string parentGuid) => HasTex(name) ? Tex(name) : parentGuid;
        string TexAnyOrParent(string parentGuid, params string[] names)
        {
            string name = names.FirstOrDefault(HasTex);
            return name == null ? parentGuid : Tex(name);
        }
        Vec2 TexScale(string name, Vec2 fallback) => ReadVector2(texEnvs?[name]?["m_Scale"], fallback);
        Vec2 TexOffset(string name, Vec2 fallback) => ReadVector2(texEnvs?[name]?["m_Offset"], fallback);

        LilToonMainLayer Layer(string suffix, LilToonMainLayer inherited)
        {
            inherited ??= new();
            string prefix = "_Main" + suffix;
            string tex = prefix + "Tex";
            // Features depending on mesh attributes, time or viewing direction cannot be
            // represented by a static UV0 image. Keep their reason for a conversion warning.
            string[] unsupported = { tex + "IsDecal", tex + "IsLeftOnly",
                tex + "IsRightOnly", tex + "ShouldCopy", tex + "ShouldFlipMirror",
                tex + "ShouldFlipCopy", tex + "IsMSDF", tex + "_Cull", "_AudioLink2Main" + suffix };
            var features = new HashSet<string>(inherited.UnsupportedFeatures);
            foreach (string property in unsupported)
                if (floats?[property] != null)
                {
                    if (F(property) != 0) features.Add(property); else features.Remove(property);
                }
            foreach (var (property, active) in new[] {
                (prefix + "DissolveParams", C(prefix + "DissolveParams", Vec4.Zero).X != 0),
                (prefix + "DistanceFade", C(prefix + "DistanceFade", Vec4.Zero).Z != 0),
                (tex + "_ScrollRotate", C(tex + "_ScrollRotate", Vec4.Zero) != Vec4.Zero) })
                if (colors?[property] != null)
                {
                    if (active) features.Add(property); else features.Remove(property);
                }
            return new LilToonMainLayer
            {
                Enabled = B("_UseMain" + suffix + "Tex", inherited.Enabled),
                TextureGuid = TexOrParent(tex, inherited.TextureGuid),
                UVMode = (int)F(tex + "_UVMode", inherited.UVMode),
                MaskGuid = TexOrParent(prefix + "BlendMask", inherited.MaskGuid),
                Color = C("_Color" + suffix, inherited.Color),
                Scale = TexScale(tex, inherited.Scale), Offset = TexOffset(tex, inherited.Offset),
                Angle = F(tex + "Angle", inherited.Angle),
                BlendMode = (int)F(tex + "BlendMode", inherited.BlendMode),
                AlphaMode = (int)F(tex + "AlphaMode", inherited.AlphaMode),
                Lighting = F(prefix + "EnableLighting", inherited.Lighting),
                UnsupportedFeatures = features.ToArray(),
            };
        }

        // Regular shaders also declare outline properties. Use those as evidence only
        // when the actual shader defaults are unknown.
        bool hasOutlineProperties = floats?["_OutlineWidth"] != null ||
            floats?["_OutlineEnableLighting"] != null || floats?["_OutlineLitApplyTex"] != null ||
            colors?["_OutlineColor"] != null || texEnvs?["_OutlineWidthMask"] != null;
        bool outlineShader = isOutlineShader || shaderName?.Contains("Outline", StringComparison.OrdinalIgnoreCase) == true;
        bool useOutline = outlineShader || B("_UseOutline",
            parent?.UseOutline == true || (defaults == null && hasOutlineProperties));

        int customRenderQueue = root?["m_CustomRenderQueue"]?.AsInt(-1) ?? -1;
        string replaceBlendMode = defaults?.ReplaceBlendMode;
        if (shaderName is "_lil/lilToonMulti" or "Hidden/lilToonMultiOutline")
        {
            // Both the Cutout and Transparent fragment variants discard pixels below the cutoff.
            bool clipsAlpha = ShaderPropertyFallbackConverter.HasAnyKeyword(root, "UNITY_UI_ALPHACLIP", "UNITY_UI_CLIP_RECT")
                ?? (floats?["_TransparentMode"] != null ? F("_TransparentMode") is 1 or 2 or 4 or 5
                    : parent?.ReplaceBlendMode == "cutout");
            replaceBlendMode = clipsAlpha ? "cutout" : "opaque";
        }

        bool lite = shaderName?.Contains("lilToonLite", StringComparison.OrdinalIgnoreCase)
            ?? (parent?.IsLilToonLite ?? HasTex("_TriMask"));
        Vec4 defaultOutlineColor = defaults == null ? new Vec4(0, 0, 0, 1) :
            lite ? new Vec4(0.8f, 0.85f, 0.9f, 1) : new Vec4(0.6f, 0.56f, 0.73f, 1);
        var info = new LilToonInfo
        {
            Name = root?["m_Name"]?.AsString(),
            IsLilToonLite = lite,
            LilToonShaderName = shaderName,
            IsFakeShadow = isFakeShadowShader || shaderName == "_lil/[Optional] lilToonFakeShadow" || parent?.IsFakeShadow == true,
            Color = C("_Color", parent?.Color ?? new Vec4(1f, 1f, 1f, 1f)),
            MainTexGuid = TexAnyOrParent(parent?.MainTexGuid, "_MainTex", "_BaseMap", "_BaseColorMap"),
            Main2nd = Layer("2nd", parent?.Main2nd),
            Main3rd = Layer("3rd", parent?.Main3rd),
            MainTexScale = TexScale("_MainTex", parent?.MainTexScale ?? Vec2.One),
            MainTexOffset = TexOffset("_MainTex", parent?.MainTexOffset ?? Vec2.Zero),
            MainTexHSVG = C("_MainTexHSVG", parent?.MainTexHSVG ?? new Vec4(0, 1, 1, 1)),
            MainColorAdjustMaskGuid = TexOrParent("_MainColorAdjustMask", parent?.MainColorAdjustMaskGuid),
            MainGradationTexGuid = TexOrParent("_MainGradationTex", parent?.MainGradationTexGuid),
            MainGradationStrength = F("_MainGradationStrength", parent?.MainGradationStrength ?? 0f),
            AlphaMaskGuid = TexOrParent("_AlphaMask", parent?.AlphaMaskGuid),
            AlphaMaskMode = (int)F("_AlphaMaskMode", parent?.AlphaMaskMode ?? 0),
            AlphaMaskScale = F("_AlphaMaskScale", parent?.AlphaMaskScale ?? 1f),
            AlphaMaskValue = F("_AlphaMaskValue", parent?.AlphaMaskValue ?? 0f),
            AlphaMaskTexScale = TexScale("_AlphaMask", parent?.AlphaMaskTexScale ?? Vec2.One),
            AlphaMaskTexOffset = TexOffset("_AlphaMask", parent?.AlphaMaskTexOffset ?? Vec2.Zero),
            UseNormalMap = B("_UseBumpMap", parent?.UseNormalMap ?? false),
            NormalMapGuid = TexOrParent("_BumpMap", parent?.NormalMapGuid),
            NormalMapScale = TexScale("_BumpMap", parent?.NormalMapScale ?? Vec2.One),
            NormalMapOffset = TexOffset("_BumpMap", parent?.NormalMapOffset ?? Vec2.Zero),
            NormalScale = F("_BumpScale", parent?.NormalScale ?? 1f),
            Cull = (int)F("_Cull", parent?.Cull ?? defaults?.Cull ?? 2),
            Cutoff = F("_Cutoff", parent?.Cutoff ?? 0.5f),
            ZWrite = B("_ZWrite", parent?.ZWrite ?? defaults?.ZWrite ?? true),
            RenderQueue = customRenderQueue >= 0 ? customRenderQueue : parent?.RenderQueue ?? defaults?.Queue ?? -1,
            SrcBlend = floats?["_SrcBlend"] != null ? (int)F("_SrcBlend") : parent?.SrcBlend ?? defaults?.SrcBlend,
            DstBlend = floats?["_DstBlend"] != null ? (int)F("_DstBlend") : parent?.DstBlend ?? defaults?.DstBlend,
            AlphaToMask = floats?["_AlphaToMask"] != null ? B("_AlphaToMask") : parent?.AlphaToMask ?? defaults?.AlphaToMask,
            ReplaceBlendMode = replaceBlendMode,
            ColorMask = (int)F("_ColorMask", parent?.ColorMask ?? 15f),

            UseShadow = B("_UseShadow", parent?.UseShadow ?? false),
            ShadowColor = C("_ShadowColor", parent?.ShadowColor ?? (lite ? Vec4.One : LilToonInfo.DefaultShadowColor)),
            ShadowBorder = F("_ShadowBorder", parent?.ShadowBorder ?? 0.5f),
            ShadowBlur = F("_ShadowBlur", parent?.ShadowBlur ?? 0.1f),
            Shadow2ndColor = C("_Shadow2ndColor", parent?.Shadow2ndColor ?? (lite ? Vec4.Zero : LilToonInfo.DefaultShadow2ndColor)),
            Shadow2ndBorder = F("_Shadow2ndBorder", parent?.Shadow2ndBorder ?? 0.15f),
            Shadow2ndBlur = F("_Shadow2ndBlur", parent?.Shadow2ndBlur ?? 0.1f),
            ShadowBorderColor = C("_ShadowBorderColor", parent?.ShadowBorderColor ?? new Vec4(1f, 0.1f, 0f, 1f)),
            ShadowBorderRange = F("_ShadowBorderRange", parent?.ShadowBorderRange ?? 0.08f),
            ShadowStrength = F("_ShadowStrength", parent?.ShadowStrength ?? 1f),
            ShadowMaskType = lite ? LilToonShadowMaskType.Normal :
                (LilToonShadowMaskType)(int)F("_ShadowMaskType", (int)(parent?.ShadowMaskType ?? LilToonShadowMaskType.Normal)),
            ShadowColorTexGuid = TexOrParent("_ShadowColorTex", parent?.ShadowColorTexGuid),
            ShadowStrengthMaskGuid = TexOrParent("_ShadowStrengthMask", parent?.ShadowStrengthMaskGuid),
            ShadowStrengthMaskScale = TexScale("_ShadowStrengthMask", parent?.ShadowStrengthMaskScale ?? Vec2.One),
            ShadowStrengthMaskOffset = TexOffset("_ShadowStrengthMask", parent?.ShadowStrengthMaskOffset ?? Vec2.Zero),
            ShadowBorderMaskGuid = TexOrParent("_ShadowBorderMask", parent?.ShadowBorderMaskGuid),
            ShadowBorderMaskScale = TexScale("_ShadowBorderMask", parent?.ShadowBorderMaskScale ?? Vec2.One),
            ShadowBorderMaskOffset = TexOffset("_ShadowBorderMask", parent?.ShadowBorderMaskOffset ?? Vec2.Zero),

            UseOutline = useOutline,
            OutlineWidth = F("_OutlineWidth", parent?.OutlineWidth ?? (defaults != null && lite ? 0.05f : 0.08f)),
            OutlineColor = C("_OutlineColor", parent?.OutlineColor ?? defaultOutlineColor),
            OutlineLit = F("_OutlineEnableLighting", parent?.OutlineLit == false ? 0f : 1f) > 0,
            OutlineAlbedoTint = B("_OutlineLitApplyTex", parent?.OutlineAlbedoTint ?? false),
            OutlineMaskGuid = TexOrParent("_OutlineWidthMask", parent?.OutlineMaskGuid),
            OutlineDeleteMesh = B("_OutlineDeleteMesh", parent?.OutlineDeleteMesh ?? false),
            OutlineVertexR2Width = (int)F("_OutlineVertexR2Width", parent?.OutlineVertexR2Width ?? 0),
            OutlineVectorTexGuid = TexOrParent("_OutlineVectorTex", parent?.OutlineVectorTexGuid),

            UseMatcap = B("_UseMatCap", parent?.UseMatcap ?? false),
            MatcapColor = C("_MatCapColor", parent?.MatcapColor ?? new Vec4(1f, 1f, 1f, 1f)),
            MatcapBlend = F("_MatCapBlend", parent?.MatcapBlend ?? 1f),
            MatcapBlendMode = (int)F("_MatCapBlendMode", parent?.MatcapBlendMode ?? 1f),
            MatcapGuid = TexAnyOrParent(parent?.MatcapGuid, "_MatCapTex", "_MatCap"),
            MatcapBlendMaskGuid = TexOrParent("_MatCapBlendMask", parent?.MatcapBlendMaskGuid),

            UseEmission = B("_UseEmission", parent?.UseEmission ?? false),
            EmissionColor = C("_EmissionColor", parent?.EmissionColor ?? new Vec4(0f, 0f, 0f, 1f)),
            EmissionBlend = F("_EmissionBlend", parent?.EmissionBlend ?? 1f),
            EmissionFluorescence = F("_EmissionFluorescence", parent?.EmissionFluorescence ?? 0f),
            EmissionMapGuid = TexOrParent("_EmissionMap", parent?.EmissionMapGuid),
            EmissionMapScale = TexScale("_EmissionMap", parent?.EmissionMapScale ?? Vec2.One),
            EmissionMapOffset = TexOffset("_EmissionMap", parent?.EmissionMapOffset ?? Vec2.Zero),
            EmissionMapUVMode = (int)F("_EmissionMap_UVMode", parent?.EmissionMapUVMode ?? 0),
            EmissionBlendMaskGuid = TexOrParent("_EmissionBlendMask", parent?.EmissionBlendMaskGuid),
            EmissionBlendMaskScale = TexScale("_EmissionBlendMask", parent?.EmissionBlendMaskScale ?? Vec2.One),
            EmissionBlendMaskOffset = TexOffset("_EmissionBlendMask", parent?.EmissionBlendMaskOffset ?? Vec2.Zero),
            EmissionMainStrength = F("_EmissionMainStrength", parent?.EmissionMainStrength ?? 0f),

            UseReflection = B("_UseReflection", parent?.UseReflection ?? false),
            Metallic = F("_Metallic", parent?.Metallic ?? 0f),
            MetallicMapGuid = TexOrParent("_MetallicGlossMap", parent?.MetallicMapGuid),
            MetallicMapScale = TexScale("_MetallicGlossMap", parent?.MetallicMapScale ?? Vec2.One),
            MetallicMapOffset = TexOffset("_MetallicGlossMap", parent?.MetallicMapOffset ?? Vec2.Zero),
            GlossMapGuid = TexOrParent("_SmoothnessTex", parent?.GlossMapGuid),
            GlossMapScale = TexScale("_SmoothnessTex", parent?.GlossMapScale ?? Vec2.One),
            GlossMapOffset = TexOffset("_SmoothnessTex", parent?.GlossMapOffset ?? Vec2.Zero),
            GlossMapChannel = 0,
            Reflectance = F("_Reflectance", parent?.Reflectance ?? (lite ? 0f : 0.04f)),
            ApplySpecular = B("_ApplySpecular", parent?.ApplySpecular ?? !lite),
            ApplyReflection = B("_ApplyReflection", parent?.ApplyReflection ?? false),
            SpecularToon = B("_SpecularToon", parent?.SpecularToon ?? !lite),
            Smoothness = F("_Smoothness", parent?.Smoothness ?? (lite ? 0f : 1f)),
            SpecularBorder = F("_SpecularBorder", parent?.SpecularBorder ?? 0.5f),
        };

        info.AlphaMode = DetermineAlphaMode(info, customRenderQueue >= 0, parent?.AlphaMode);
        return info;
    }

    private static string DetermineAlphaMode(LilToonInfo info, bool renderQueueSpecified, string parentAlphaMode)
    {
        // UnityEngine.Rendering.BlendMode: Zero=0, One=1, DstColor=2, OneMinusSrcAlpha=10.
        if (info.DstBlend == 0)
        {
            if (info.SrcBlend == 2) return "multiply";
            if (info.SrcBlend == 1 && info.ReplaceBlendMode != null) return info.ReplaceBlendMode;
            return info.AlphaToMask == true ? "cutout" : "opaque";
        }
        if (info.DstBlend == 1)
        {
            return info.SrcBlend == 2 ? "multiply" : "additive";
        }
        if (info.DstBlend == 10)
        {
            if (info.SrcBlend == 2)
            {
                return "multiply";
            }
            // lilToon transparent passes premultiply internally. The source texture remains straight alpha.
            return "transparent";
        }
        if (info.AlphaToMask == true || info.RenderQueue == 2450)
        {
            return "cutout";
        }
        if (info.RenderQueue >= 2451)
        {
            return "transparent";
        }
        if (!renderQueueSpecified && parentAlphaMode != null)
        {
            return parentAlphaMode;
        }
        return "opaque";
    }

    /// <summary>
    /// Flattens a sequence of single-key maps (Unity's m_Floats/m_Colors/m_TexEnvs serialization,
    /// where each entry is "- _Prop: value") into one lookup map.
    /// </summary>
    internal static YamlNode FlattenProps(YamlNode seq)
    {
        if (seq?.Seq == null)
        {
            return seq;
        }
        var map = new Dictionary<string, YamlNode>();
        foreach (YamlNode item in seq.Seq)
        {
            if (item?.Map != null)
            {
                foreach ((string key, YamlNode value) in item.Map)
                {
                    map[key] = value;
                }
            }
        }
        return new YamlNode { Map = map };
    }

    internal static Vec4 ReadColor(YamlNode node, Vec4 fallback)
    {
        if (node == null || !node.IsMap)
        {
            return fallback;
        }
        return new Vec4(node.Vec("r"), node.Vec("g"), node.Vec("b"), node["a"] != null ? node.Vec("a") : 1f);
    }

    internal static Vec2 ReadVector2(YamlNode node, Vec2 fallback)
    {
        if (node == null || !node.IsMap)
        {
            return fallback;
        }
        return new Vec2(node["x"]?.AsFloat(fallback.X) ?? fallback.X,
            node["y"]?.AsFloat(fallback.Y) ?? fallback.Y);
    }
}
