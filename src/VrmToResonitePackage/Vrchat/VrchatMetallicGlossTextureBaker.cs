using System.Numerics;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Unity;
using ColorProfile = Renderite.Shared.ColorProfile;
using TextureFormat = Renderite.Shared.TextureFormat;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    private static async Task<MetallicGlossResult> GetLilToonMetallicGlossTexture(Slot assets,
        UnityPackage package, LilToonInfo info, BakeSampler sampler, Dictionary<string, MetallicGlossResult> cache)
    {
        string metalGuid = info.MetallicMapGuid, glossGuid = info.GlossMapGuid;
        if (metalGuid == null && glossGuid == null) return default;
        string key = $"lil-metallic-gloss|{metalGuid}|{glossGuid}|{info.MetallicMapScale}|{info.MetallicMapOffset}" +
            $"|{info.GlossMapScale}|{info.GlossMapOffset}|{sampler}";
        MetallicGlossResult WithMainUV(MetallicGlossResult result) => result with
        {
            Scale = result.Scale * info.MainTexScale,
            Offset = result.Scale * info.MainTexOffset + result.Offset
        };
        if (cache.TryGetValue(key, out var cached)) return WithMainUV(cached);

        var engine = assets.Engine;
        await default(ToBackground);
        BakeTexture ReadMask(string guid)
        {
            try { return ReadBakeTexture(package, guid, sampler: sampler, bottomUp: true); }
            catch (Exception ex)
            {
                UniLog.Warning($"Could not read metallic/gloss mask {guid} on {info.Name}: {ex.Message}");
                return null;
            }
        }
        var metallic = ReadMask(metalGuid);
        var gloss = glossGuid == metalGuid ? metallic : ReadMask(glossGuid);
        if (metallic == null && gloss == null)
        {
            await default(ToWorld);
            return default;
        }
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
        Vector2 metalScale = new(u.MetalScale, v.MetalScale);
        Vector2 glossScale = new(u.GlossScale, v.GlossScale);
        Vector2 metalOffset = metallic == null ? Vector2.Zero : info.MetallicMapOffset - maskOffset;
        Vector2 glossOffset = gloss == null ? Vector2.Zero : info.GlossMapOffset - maskOffset;
        Uri uri = null;
        try
        {
            var pixels = PackLilToonMetallicGloss(metallic, metalScale, metalOffset, gloss, glossScale, glossOffset);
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
        sampler.Apply(texture);
        var result = new MetallicGlossResult(texture, null, maskScale, maskOffset);
        cache[key] = result;
        return WithMainUV(result);
    }

    private static Bitmap2D PackLilToonMetallicGloss(BakeTexture metallic, Vector2 metalScale, Vector2 metalOffset,
        BakeTexture gloss, Vector2 glossScale, Vector2 glossOffset)
    {
        int Dimension(int metalSize, float metalScale, float metalOffset, int glossSize, float glossScale, float glossOffset)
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
            int minimum = (int)Math.Ceiling(size);
            if (!(metallic ?? gloss).Sampler.Point) return minimum;
            // Point boundaries occur at (k / sourceSize - offset) / scale.
            // Both their spacing and their phase must be whole output texels.
            static bool Aligned(int n, int sourceSize, double scale, double offset)
            {
                if (sourceSize <= 1 || scale == 0) return true;
                double spacing = n / (sourceSize * Math.Abs(scale));
                double phase = n * offset / scale;
                return Math.Abs(spacing - Math.Round(spacing)) * Math.Max(1, sourceSize * Math.Abs(scale)) < 0.001 &&
                    Math.Abs(phase - Math.Round(phase)) < 0.001;
            }
            for (int n = minimum; n <= 8192; n++)
                if (Aligned(n, metalSize, metalScale, metalOffset) && Aligned(n, glossSize, glossScale, glossOffset))
                    return n;
            UniLog.Warning("Point mask boundaries do not fit an exact texel grid up to 8192; approximating this axis.");
            return Math.Min(8192, minimum * 4);
        }
        int width = Dimension(metallic?.Width ?? 0, metalScale.X, metalOffset.X, gloss?.Width ?? 0, glossScale.X, glossOffset.X);
        int height = Dimension(metallic?.Height ?? 0, metalScale.Y, metalOffset.Y, gloss?.Height ?? 0, glossScale.Y, glossOffset.Y);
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
