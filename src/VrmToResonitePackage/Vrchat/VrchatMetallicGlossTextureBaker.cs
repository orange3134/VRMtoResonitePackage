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
        var metallic = ReadOptionalBakeTexture(package, metalGuid, info.Name, "metallic mask", sampler);
        var gloss = glossGuid == metalGuid ? metallic : ReadOptionalBakeTexture(package, glossGuid, info.Name, "gloss mask", sampler);
        if (metallic == null && gloss == null)
        {
            await default(ToWorld);
            return default;
        }
        (float Scale, float Offset, float MetalScale, float GlossScale) SplitAxis(
            int metalPixels, float metalScale, float metalOffset, int glossPixels, float glossScale, float glossOffset, int wrap)
        {
            if (gloss == null) return (metalScale, metalOffset, 1, 1);
            if (metallic == null) return (glossScale, glossOffset, 1, 1);
            if (metalScale == glossScale && metalOffset == glossOffset && metalScale != 0)
                return (metalScale, metalOffset, 1, 1);
            bool metalVaries = metalPixels > 1 && metalScale != 0;
            bool glossVaries = glossPixels > 1 && glossScale != 0;
            if (!metalVaries && !glossVaries) return (1, 0, 0, 0);
            if (!metalVaries) return (glossScale, glossOffset, 0, 1);
            if (!glossVaries) return (metalScale, metalOffset, 1, 0);
            double density = Math.Max(metalPixels * Math.Abs((double)metalScale), glossPixels * Math.Abs((double)glossScale));
            double budget = Math.Min(8192, Math.Max(64, density * 4));
            if (wrap == (int)Renderite.Shared.TextureWrapMode.Clamp)
            {
                // Outside the union of these intervals both channels hold their edge color.
                static (double Start, double End) Interval(double scale, double offset) =>
                    scale > 0 ? (-offset / scale, (1 - offset) / scale) : ((1 - offset) / scale, -offset / scale);
                var metalRange = Interval(metalScale, metalOffset);
                var glossRange = Interval(glossScale, glossOffset);
                double start = Math.Min(metalRange.Start, glossRange.Start);
                double span = Math.Max(metalRange.End, glossRange.End) - start;
                float scale = (float)(1 / span), offset = (float)(-start / span);
                if (span * density <= budget && scale > 0 && float.IsFinite(scale) && float.IsFinite(offset))
                    return (scale, offset, metalScale / scale, glossScale / scale);
                UniLog.Warning($"Metallic/gloss clamp intervals on {info.Name} exceed the bake budget or UV precision; approximating one main UV tile.");
            }
            if (wrap <= 0 && float.IsFinite(metalScale) && float.IsFinite(glossScale))
            {
                if (metalScale == glossScale) return (metalScale, 0, 1, 1);
                // One output tile must contain a whole number of cycles of both Repeat inputs.
                // Finite binary floats have an exact common divisor, but it can be impractically small.
                double common = Math.Abs((double)metalScale), divisor = Math.Abs((double)glossScale);
                while (divisor != 0) (common, divisor) = (divisor, common % divisor);
                if (common >= 1 || density / common <= budget)
                    return ((float)common, 0, (float)(metalScale / common), (float)(glossScale / common));
                UniLog.Warning($"Metallic/gloss masks on {info.Name} exceed the common-period bake budget " +
                    $"at tilings {metalScale} and {glossScale}; approximating one main UV tile.");
            }
            return (1, 0, metalScale, glossScale);
        }
        var u = SplitAxis(metallic?.Width ?? 0, info.MetallicMapScale.X, info.MetallicMapOffset.X,
            gloss?.Width ?? 0, info.GlossMapScale.X, info.GlossMapOffset.X, sampler.WrapU);
        var v = SplitAxis(metallic?.Height ?? 0, info.MetallicMapScale.Y, info.MetallicMapOffset.Y,
            gloss?.Height ?? 0, info.GlossMapScale.Y, info.GlossMapOffset.Y, sampler.WrapV);
        Vector2 maskScale = new(u.Scale, v.Scale);
        Vector2 maskOffset = new(u.Offset, v.Offset);
        Vector2 metalScale = new(u.MetalScale, v.MetalScale);
        Vector2 glossScale = new(u.GlossScale, v.GlossScale);
        Vector2 metalOffset = info.MetallicMapOffset - metalScale * maskOffset;
        Vector2 glossOffset = info.GlossMapOffset - glossScale * maskOffset;
        Uri uri = null;
        try
        {
            var pixels = PackLilToonMetallicGloss(metallic, metalScale, metalOffset, gloss, glossScale, glossOffset,
                out var gridOffset);
            maskOffset += gridOffset;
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
        BakeTexture gloss, Vector2 glossScale, Vector2 glossOffset, out Vector2 gridOffset)
    {
        var sampler = (metallic ?? gloss).Sampler;
        (int Size, float Offset) Grid(int metalSize, float metalScale, float metalOffset,
            int glossSize, float glossScale, float glossOffset, int wrap)
        {
            // A single texel is constant on this axis, whatever its tiling.
            double metalDensity = metalSize > 1 ? metalSize * Math.Abs((double)metalScale) : 0;
            double glossDensity = glossSize > 1 ? glossSize * Math.Abs((double)glossScale) : 0;
            double size = Math.Max(metalDensity, glossDensity);
            if (size == 0) return (1, 0);
            if (!double.IsFinite(size))
                throw new InvalidDataException("Non-finite metallic/gloss texture scale.");
            if (size > 8192)
            {
                UniLog.Warning($"Metallic/gloss mask resolution reduced from {size} to 8192 on one axis.");
                return (8192, 0);
            }
            int minimum = (int)Math.Ceiling(size);
            // Point changes at texel edges. Linear changes slope at texel centers.
            double center = sampler.Point ? 0 : 0.5;
            bool Varies(int count, float scale) => count > 1 && scale != 0;
            double Phase(int n, int count, double scale, double offset) =>
                n * (center / count - offset) / scale - center;
            bool Aligned(int n, int sourceSize, float scale, float offset, double shift)
            {
                if (!Varies(sourceSize, scale)) return true;
                double density = sourceSize * Math.Abs((double)scale);
                double spacing = n / density;
                double phase = Phase(n, sourceSize, scale, offset) + shift;
                return Math.Abs(spacing - Math.Round(spacing)) * Math.Max(1, density) < 0.001 &&
                    Math.Abs(phase - Math.Round(phase)) < 0.001;
            }
            // Moving the origin of a periodic output preserves its seam. Clamp and mirror must keep their origin.
            bool movable = wrap <= 0 &&
                (!Varies(metalSize, metalScale) || metalScale == MathF.Truncate(metalScale)) &&
                (!Varies(glossSize, glossScale) || glossScale == MathF.Truncate(glossScale));
            double Shift(int n)
            {
                if (!movable) return 0;
                double phase = metalDensity >= glossDensity ? Phase(n, metalSize, metalScale, metalOffset)
                    : Phase(n, glossSize, glossScale, glossOffset);
                return Math.Round(phase) - phase;
            }
            // A tiny phase difference can require thousands of output texels for a two-texel
            // source. Bound the extra resolution spent on alignment independently of source density.
            int alignmentLimit = Math.Min(8192, Math.Max(64, minimum * 4));
            for (int n = minimum; n <= alignmentLimit; n++)
            {
                double shift = Shift(n);
                if (Aligned(n, metalSize, metalScale, metalOffset, shift) && Aligned(n, glossSize, glossScale, glossOffset, shift))
                    return (n, (float)(shift / n));
            }
            UniLog.Warning($"Metallic/gloss mask samples do not align within {alignmentLimit} texels; approximating this axis.");
            int width = Math.Min(8192, minimum * 4);
            // With whole Repeat cycles, minimum is the denser input's integer texel count.
            // Keep its edges/centers aligned even when the other input needs approximation.
            if (movable) width -= width % minimum;
            return (width, (float)(Shift(width) / width));
        }
        var (width, uShift) = Grid(metallic?.Width ?? 0, metalScale.X, metalOffset.X, gloss?.Width ?? 0,
            glossScale.X, glossOffset.X, sampler.WrapU);
        var (height, vShift) = Grid(metallic?.Height ?? 0, metalScale.Y, metalOffset.Y, gloss?.Height ?? 0,
            glossScale.Y, glossOffset.Y, sampler.WrapV);
        Vector2 shift = new(uShift, vShift);
        gridOffset = shift;
        var output = new Bitmap2D(width, height, TextureFormat.RGBA32, mipmaps: false, ColorProfile.Linear);
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                Vector2 uv = new((x + 0.5f) / width, (y + 0.5f) / height);
                uv -= shift;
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
