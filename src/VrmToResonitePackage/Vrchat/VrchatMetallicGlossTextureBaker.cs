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
        var metallic = ReadOptionalBakeTexture(package, metalGuid, info.Name, "metallic mask", sampler, BakeChannels.Red);
        var gloss = glossGuid == metalGuid ? metallic
            : ReadOptionalBakeTexture(package, glossGuid, info.Name, "gloss mask", sampler, BakeChannels.Red);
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
        var u = SplitAxis(metallic?.VaryingWidth ?? 0, info.MetallicMapScale.X, info.MetallicMapOffset.X,
            gloss?.VaryingWidth ?? 0, info.GlossMapScale.X, info.GlossMapOffset.X, sampler.WrapU);
        var v = SplitAxis(metallic?.VaryingHeight ?? 0, info.MetallicMapScale.Y, info.MetallicMapOffset.Y,
            gloss?.VaryingHeight ?? 0, info.GlossMapScale.Y, info.GlossMapOffset.Y, sampler.WrapV);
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
        var layout = new TextureBakeLayout();
        layout.Include(metallic, metalScale, metalOffset);
        layout.Include(gloss, glossScale, glossOffset);
        var grid = layout.Resolve("Metallic/gloss mask", sampler, reduceOversized: true);
        gridOffset = grid.Offset;
        var output = new Bitmap2D(grid.Width, grid.Height, TextureFormat.RGBA32, mipmaps: false, ColorProfile.Linear);
        Parallel.For(0, grid.Height, y =>
        {
            for (int x = 0; x < grid.Width; x++)
            {
                var uv = grid.SourceUV(x, y);
                float metal = metallic?.Sample(uv * metalScale + metalOffset).X ?? 1f;
                float smoothness = gloss?.Sample(uv * glossScale + glossOffset).X ?? 1f;
                var pixel = new color(metal, metal, metal, smoothness);
                // Sampling uses bottom-origin Unity UVs; Bitmap2D row zero is the image top.
                output.SetPixel(x, grid.Height - 1 - y, in pixel);
            }
        });
        return output;
    }
}
