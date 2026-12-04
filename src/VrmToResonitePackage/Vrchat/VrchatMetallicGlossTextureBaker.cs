using System.Numerics;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Unity;
using ColorProfile = Renderite.Shared.ColorProfile;
using TextureFormat = Renderite.Shared.TextureFormat;
using TextureWrapMode = Renderite.Shared.TextureWrapMode;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    private static async Task<MetallicGlossResult> GetLilToonMetallicGlossTexture(Slot assets,
        UnityPackage package, LilToonInfo info, Dictionary<string, MetallicGlossResult> cache)
    {
        string StaticMap(string guid) => package.ByGuid(guid) is { HasContent: true, IsRenderTexture: false }
            ? guid : null;
        string metallic = StaticMap(info.MetallicMapGuid);
        string gloss = StaticMap(info.GlossMapGuid);
        if (metallic == null && gloss == null) return default;

        BakeSampler sampler = ReadSampler(ReadTextureImporter(package.ByGuid(info.MainTexGuid)));
        (float Scale, float Offset, float MetalScale, float GlossScale) SplitAxis(
            float metalScale, float metalOffset, float glossScale, float glossOffset, int wrap)
        {
            if (gloss == null) return (metalScale, metalOffset, 1, 1);
            if (metallic == null) return (glossScale, glossOffset, 1, 1);
            if (metalScale == glossScale)
            {
                if (metalOffset == glossOffset) return (metalScale, metalOffset, 1, 1);
                // With Repeat a phase shift has the same period as the unshifted input.
                if (wrap <= 0 && metalScale != 0) return (metalScale, 0, 1, 1);
            }
            return (1, 0, metalScale, glossScale);
        }
        var u = SplitAxis(info.MetallicMapScale.X, info.MetallicMapOffset.X,
            info.GlossMapScale.X, info.GlossMapOffset.X, sampler.WrapU);
        var v = SplitAxis(info.MetallicMapScale.Y, info.MetallicMapOffset.Y,
            info.GlossMapScale.Y, info.GlossMapOffset.Y, sampler.WrapV);
        Vector2 maskScale = new(u.Scale, v.Scale);
        Vector2 maskOffset = new(u.Offset, v.Offset);
        Vector2 scale = info.MainTexScale * maskScale;
        Vector2 offset = info.MainTexOffset * maskScale + maskOffset;
        Vector2 metalScale = new(u.MetalScale, v.MetalScale);
        Vector2 glossScale = new(u.GlossScale, v.GlossScale);
        Vector2 metalOffset = metallic == null ? Vector2.Zero : info.MetallicMapOffset - maskOffset;
        Vector2 glossOffset = gloss == null ? Vector2.Zero : info.GlossMapOffset - maskOffset;
        string key = $"lil-metallic-gloss|{metallic}|{gloss}|{metalScale}|{metalOffset}|{glossScale}|{glossOffset}|{sampler}";
        if (cache.TryGetValue(key, out var cached)) return cached with { Scale = scale, Offset = offset };

        var engine = assets.Engine;
        Uri uri = null;
        try
        {
            await default(ToBackground);
            var metalTexture = ReadBakeTexture(package, metallic, sampler: sampler, bottomUp: true);
            var glossTexture = gloss == metallic ? metalTexture : ReadBakeTexture(package, gloss, sampler: sampler, bottomUp: true);
            var pixels = PackLilToonMetallicGloss(metalTexture, metalScale, metalOffset, glossTexture, glossScale, glossOffset);
            uri = await engine.LocalDB.SaveAssetAsync(pixels);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to bake metallic/gloss masks on {info.Name}: {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null) return default;
        var texture = assets.AddSlot($"MetallicGlossMap: {info.Name}").AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.PreferredProfile.Value = ColorProfile.Linear;
        texture.WrapModeU.Value = (TextureWrapMode)Math.Clamp(sampler.WrapU, 0, 3);
        texture.WrapModeV.Value = (TextureWrapMode)Math.Clamp(sampler.WrapV, 0, 3);
        if (sampler.Point) texture.FilterMode.Value = Renderite.Shared.TextureFilterMode.Point;
        var result = new MetallicGlossResult(texture, null, scale, offset);
        cache[key] = result;
        return result;
    }

    private static Bitmap2D PackLilToonMetallicGloss(BakeTexture metallic, Vector2 metalScale, Vector2 metalOffset,
        BakeTexture gloss, Vector2 glossScale, Vector2 glossOffset)
    {
        static int Dimension(int metalSize, float metalScale, int glossSize, float glossScale)
        {
            double size = Math.Max(1, Math.Max(metalSize * Math.Abs((double)metalScale),
                glossSize * Math.Abs((double)glossScale)));
            if (!double.IsFinite(size))
                throw new InvalidDataException("Non-finite metallic/gloss texture scale.");
            if (size > 8192)
            {
                UniLog.Warning($"Metallic/gloss mask resolution reduced from {size} to 8192 on one axis.");
                return 8192;
            }
            return (int)Math.Ceiling(size);
        }
        int width = Dimension(metallic?.Width ?? 0, metalScale.X, gloss?.Width ?? 0, glossScale.X);
        int height = Dimension(metallic?.Height ?? 0, metalScale.Y, gloss?.Height ?? 0, glossScale.Y);
        var output = new Bitmap2D(width, height, TextureFormat.RGBA32, mipmaps: false, ColorProfile.Linear);
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                Vector2 uv = new((x + 0.5f) / width, (y + 0.5f) / height);
                float metal = metallic?.Sample(uv * metalScale + metalOffset).X ?? 1f;
                float smoothness = gloss?.Sample(uv * glossScale + glossOffset).X ?? 1f;
                var pixel = new color(metal, metal, metal, smoothness);
                // Sampling uses bottom-origin Unity UVs; Bitmap2D row zero is the image top.
                output.SetPixel(x, height - 1 - y, in pixel);
            }
        });
        return output;
    }
}
