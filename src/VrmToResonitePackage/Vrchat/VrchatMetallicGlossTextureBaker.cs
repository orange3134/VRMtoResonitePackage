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
    private static async Task<MetallicGlossResult> GetMetallicGlossTexture(Slot assets,
        UnityPackage package, LilToonInfo info, BakeSampler sampler, Dictionary<string, StaticTexture2D> textures,
        Dictionary<string, MetallicGlossResult> cache)
    {
        if (info.IsLilToon || info.IsToonStandard || info.SmoothnessFromAlbedoAlpha || info.GlossMapGuid != null)
            return await BakeMetallicGlossTexture(assets, package, info, sampler, cache, info.MetallicMapGuid, info.GlossMapGuid);

        string guid = info.UseMetallicGlossMap ? info.MetallicGlossMapGuid : null;
        if (guid == null) return default;
        var importer = ReadTextureImporter(package.ByGuid(guid));
        // Standard samples R and A with the mask's sampler; Xiexe samples both with the albedo sampler.
        var source = ReadSampler(importer);
        if (info.IsBuiltInStandard && (source.Point != sampler.Point ||
            source.WrapU != sampler.WrapU || source.WrapV != sampler.WrapV))
        {
            var baked = await BakeMetallicGlossTexture(assets, package, info, sampler, cache, guid, guid);
            if (baked.Texture != null) return baked;
        }
        return new(await GetTexture(assets, package, guid, textures, "MetallicGlossMap", importer: importer), null);
    }

    private static async Task<MetallicGlossResult> BakeMetallicGlossTexture(Slot assets,
        UnityPackage package, LilToonInfo info, BakeSampler sampler, Dictionary<string, MetallicGlossResult> cache,
        string metalGuid, string glossGuid)
    {
        string specularGuid = info.IsSpecularWorkflow && info.UseSpecGlossMap ? info.SpecGlossMapGuid : null;
        if (metalGuid == null && glossGuid == null && specularGuid == null) return default;
        int metalChannel = info.IsLilToon ? 0 : Math.Clamp(info.MetallicMapChannel, 0, 3);
        int glossChannel = info.IsLilToon ? 0 : Math.Clamp(info.GlossMapChannel, 0, 3);
        string key = $"metallic-gloss|{metalGuid}|{metalChannel}|{info.MetallicMapScale}|{info.MetallicMapOffset}" +
            $"|{glossGuid}|{glossChannel}|{info.GlossMapScale}|{info.GlossMapOffset}|{info.IsLilToon}|{sampler}" +
            $"|{specularGuid}|{info.SpecGlossMapScale}|{info.SpecGlossMapOffset}";
        if (cache.TryGetValue(key, out var cached)) return cached;

        var engine = assets.Engine;
        await default(ToBackground);
        BakeTexture metallic = null, gloss = null;
        float? reflectance = null;
        foreach (string guid in new[] { metalGuid, glossGuid, specularGuid }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var (bitmap, sampling) = ReadBakeImage(package, guid, info.IsLilToon ? sampler : null);
                if (bitmap == null) continue;
                BakeTexture Read(BakeChannels channels) => new(bitmap, bitmap.Profile == ColorProfile.sRGB, sampling, channels);
                bool isMetal = string.Equals(guid, metalGuid, StringComparison.OrdinalIgnoreCase);
                if (isMetal) metallic = Read((BakeChannels)metalChannel);
                if (string.Equals(guid, glossGuid, StringComparison.OrdinalIgnoreCase))
                    gloss = isMetal && metalChannel == glossChannel ? metallic : Read((BakeChannels)glossChannel);
                if (string.Equals(guid, specularGuid, StringComparison.OrdinalIgnoreCase))
                    reflectance = AverageSpecularReflectance(Read(BakeChannels.Rgba), info.SpecGlossMapScale, info.SpecGlossMapOffset);
            }
            catch (Exception ex)
            {
                UniLog.Warning($"Could not read reflection texture {guid} on {info.Name}: {ex.Message}");
            }
        }
        if (metallic == null && gloss == null)
        {
            await default(ToWorld);
            if (!reflectance.HasValue) return default;
            var specularOnly = new MetallicGlossResult(null, reflectance);
            cache[key] = specularOnly;
            return specularOnly;
        }
        (float Scale, float Offset, float MetalScale, float GlossScale) SplitAxis(
            int metalPixels, float metalScale, float metalOffset, int glossPixels, float glossScale, float glossOffset,
            int wrap, int? metalWrap, int? glossWrap)
        {
            // With incompatible addressing, preserve both sources over mesh UV 0..1.
            if ((metalPixels > 1 && metalScale != 0 && metalWrap != wrap) ||
                (glossPixels > 1 && glossScale != 0 && glossWrap != wrap))
                return (1, 0, metalScale, glossScale);
            if (gloss == null && metalScale != 0) return (metalScale, metalOffset, 1, 1);
            if (metallic == null && glossScale != 0) return (glossScale, glossOffset, 1, 1);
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
            gloss?.VaryingWidth ?? 0, info.GlossMapScale.X, info.GlossMapOffset.X, sampler.WrapU,
            metallic?.Sampler.WrapU, gloss?.Sampler.WrapU);
        var v = SplitAxis(metallic?.VaryingHeight ?? 0, info.MetallicMapScale.Y, info.MetallicMapOffset.Y,
            gloss?.VaryingHeight ?? 0, info.GlossMapScale.Y, info.GlossMapOffset.Y, sampler.WrapV,
            metallic?.Sampler.WrapV, gloss?.Sampler.WrapV);
        Vector2 maskScale = new(u.Scale, v.Scale);
        Vector2 maskOffset = new(u.Offset, v.Offset);
        Vector2 metalScale = new(u.MetalScale, v.MetalScale);
        Vector2 glossScale = new(u.GlossScale, v.GlossScale);
        Vector2 metalOffset = info.MetallicMapOffset - metalScale * maskOffset;
        Vector2 glossOffset = info.GlossMapOffset - glossScale * maskOffset;
        Uri uri = null;
        try
        {
            var pixels = PackMetallicGloss(metallic, metalScale, metalOffset, gloss, glossScale, glossOffset, sampler, out var gridOffset);
            maskOffset += gridOffset;
            uri = await engine.LocalDB.SaveAssetAsync(pixels);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to bake metallic/gloss masks on {info.Name}: {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null) return new MetallicGlossResult(null, reflectance);
        var texture = assets.AddSlot($"MetallicGlossMap: {info.Name}").AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.PreferredProfile.Value = ColorProfile.Linear;
        sampler.Apply(texture);
        var result = new MetallicGlossResult(texture, reflectance, maskScale, maskOffset);
        cache[key] = result;
        return result;
    }

    private static float AverageSpecularReflectance(BakeTexture specular, Vector2 scale, Vector2 offset)
    {
        double total = 0;
        for (int y = 0; y < specular.Height; y++)
            for (int x = 0; x < specular.Width; x++)
            {
                var uv = new Vector2((x + 0.5f) / specular.Width, (y + 0.5f) / specular.Height);
                var rgb = specular.Sample(uv * scale + offset);
                total += Math.Max(rgb.X, Math.Max(rgb.Y, rgb.Z));
            }
        return (float)(total / ((double)specular.Width * specular.Height));
    }

    private static Bitmap2D PackMetallicGloss(BakeTexture metallic, Vector2 metalScale, Vector2 metalOffset,
        BakeTexture gloss, Vector2 glossScale, Vector2 glossOffset, BakeSampler sampler, out Vector2 gridOffset)
    {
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
