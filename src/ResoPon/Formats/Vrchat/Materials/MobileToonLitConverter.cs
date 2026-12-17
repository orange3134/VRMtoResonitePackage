using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace VrmToResonitePackage.Vrchat;

/// <summary>Parses VRChat's legacy Quest-compatible Mobile/Toon Lit shader.</summary>
internal static class MobileToonLitConverter
{
    private const string ShaderName = "VRChat/Mobile/Toon Lit";
    private const string ShaderGuid = "affc81f3d164d734d8f13053effb1c5c";

    public static bool IsMobileToonLit(MaterialProperties material, string shaderName)
    {
        string guid = material.ShaderGuid;
        return string.Equals(guid, ShaderGuid, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(shaderName, ShaderName, StringComparison.Ordinal);
    }

    public static LilToonInfo Parse(MaterialProperties material, LilToonInfo parent = null)
    {
        bool hasMainTex = material.Textures.TryGetValue("_MainTex", out var mainTex);
        int renderQueue = material.RenderQueue;

        return new LilToonInfo
        {
            Name = material.Name ?? parent?.Name,
            IsLilToon = false,
            IsMobileToonLit = true,

            // Toon Lit only declares _MainTex. Unity can retain stale Standard-shader values
            // such as _Color when a material changes shader; the source shader never reads them.
            Color = Vec4.One,
            MainTexGuid = hasMainTex
                ? mainTex.AssetGuid
                : parent?.MainTexGuid,
            MainTexScale = hasMainTex
                ? mainTex.Scale.Resolve(Vec2.One)
                : parent?.MainTexScale ?? Vec2.One,
            MainTexOffset = hasMainTex
                ? mainTex.Offset.Resolve(Vec2.Zero)
                : parent?.MainTexOffset ?? Vec2.Zero,

            AlphaMode = "opaque",
            ZWrite = true,
            RenderQueue = renderQueue >= 0 ? renderQueue : parent?.RenderQueue ?? -1,
            Cull = 2,
            UseVertexColors = false,

            // The VRChat shader applies direct and indirect light without N.L shading. A
            // constant-white toon ramp keeps XiexeToon's light response flat across the mesh.
            UseShadow = true,
            ShadowColor = Vec4.One,
            ShadowStrength = 1f,
            ShadowBorder = 0.5f,
            ShadowBlur = 0f,

            UseNormalMap = false,
            UseReflection = false,
            UseEmission = false,
            UseOcclusionMap = false,
            UseRim = false,
            UseOutline = false,
        };
    }
}
