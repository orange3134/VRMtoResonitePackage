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

        // Both masks use uvMain, followed by their own texture transform. Keep a common
        // transform live (also for a single mask); differing transforms bake one main-UV tile.
        bool sharedTransform = metallic == null || gloss == null ||
            (info.MetallicMapScale == info.GlossMapScale && info.MetallicMapOffset == info.GlossMapOffset);
        Vector2 maskScale = metallic != null ? info.MetallicMapScale : info.GlossMapScale;
        Vector2 maskOffset = metallic != null ? info.MetallicMapOffset : info.GlossMapOffset;
        Vector2 scale = sharedTransform ? info.MainTexScale * maskScale : info.MainTexScale;
        Vector2 offset = sharedTransform ? info.MainTexOffset * maskScale + maskOffset : info.MainTexOffset;
        Vector2 metalScale = sharedTransform ? Vector2.One : info.MetallicMapScale;
        Vector2 metalOffset = sharedTransform ? Vector2.Zero : info.MetallicMapOffset;
        Vector2 glossScale = sharedTransform ? Vector2.One : info.GlossMapScale;
        Vector2 glossOffset = sharedTransform ? Vector2.Zero : info.GlossMapOffset;
        BakeSampler sampler = ReadSampler(ReadTextureImporter(package.ByGuid(info.MainTexGuid)));
        string key = $"lil-metallic-gloss|{metallic}|{gloss}|{metalScale}|{metalOffset}|{glossScale}|{glossOffset}|{sampler}";
        if (cache.TryGetValue(key, out var cached)) return cached with { Scale = scale, Offset = offset };

        var engine = assets.Engine;
        Uri uri = null;
        try
        {
            await default(ToBackground);
            var metalTexture = ReadBakeTexture(package, metallic, sampler: sampler);
            var glossTexture = gloss == metallic ? metalTexture : ReadBakeTexture(package, gloss, sampler: sampler);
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
            if (!double.IsFinite(size) || size > 8192)
                throw new InvalidDataException($"Metallic/gloss bake dimension {size} exceeds the supported range.");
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
                output.SetPixel(x, y, in pixel);
            }
        });
        return output;
    }
}
